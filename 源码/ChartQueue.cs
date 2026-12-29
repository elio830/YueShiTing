using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using static Journal.UI;

namespace Journal
{
    partial class Desk
    {
        readonly Dictionary<string, Task<Snapshot>> chartRequests = new Dictionary<string, Task<Snapshot>>();
        bool chartQueueRunning, chartQueuePaused;
        internal static bool NeedsDirectoryRepair(Work w) => HasPublicSource(w) && Catalog.BookWorkDirectory(w.External?.Item) &&
            (w.External.DirectoryLookupVersion < Catalog.DirectoryLookupVersion ||
                string.CompareOrdinal(w.External.Date,Data.Today)<0) && Catalog.MissingPublicFields(w.External).Any();

        internal static bool ResumeLookup(Work w) => !w.ChartLookupQueued &&
            (NeedsDirectoryRepair(w) || w.External?.Pending==true && HasPublicSource(w));

        async void QueueDirectoryRepairs()
        {
            if(!online || PublicOptions.Offline)return;
            int generation=libraryGeneration;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if(coverStop.IsCancellationRequested || generation!=libraryGeneration)return;
            try { await QueueLookups(null); }
            catch(Exception ex) { Notify("待补全任务未保存：" + ex.Message); }
        }

        internal static bool HasPublicSource(Work w) => !WorkTypes.IsMusical(w) &&
            !WorkTypes.ConflictingForms(w.Kind,WorkTypes.Of(w),WorkTypes.FromMatch(w.External?.Item)) &&
            (w.Discovered != null || w.External?.Item != null && (!Catalog.DirectoryOnly(w.External.Item) || Catalog.BookWorkDirectory(w.External.Item)));

        internal static bool NeedsChartLookup(Work w) =>
            HasPublicSource(w) &&
            (w.External == null || w.External.Pending || w.External.SourcesVersion < Catalog.PublicSourcesVersion ||
             Catalog.MissingPublicFields(w.External).Any());

        // A catalog row with only a typed title or a general list URL does
        // not authorize contacting a provider in a batch.
        internal static bool BatchLinked(Work w)
        {
            if(!HasPublicSource(w) || w.External?.ReferenceEdition==true)return false;
            var p=w.Discovered;
            var m=w.External?.Item;
            if(p!=null)
            {
                if(p.Kind!=w.Kind || WorkTypes.ConflictingForms(w.Kind,WorkTypes.Of(w),p.Form))return false;
                if(m!=null && (p.Item!=null && Catalog.LinkConflict(m,p.Item) ||
                    Data.Filled(p.Imdb) && Data.Filled(m.Imdb) && p.Imdb!=m.Imdb))return false;
                if(Data.Filled(p.SubjectKey()) || Data.Filled(p.Imdb))return true;
            }
            m=m??p?.Item;
            return m!=null && m.Kind==w.Kind && (!Catalog.DirectoryOnly(m) || Data.Filled(m.Wikidata));
        }

        internal static int MarkLookups(Library next,ISet<string> ids)
        {
            int scheduled=0;
            for(int i=0;i<next.Works.Count;i++)
            {
                var w=next.Works[i];
                if(w.ChartLookupQueued || !(ids==null ? ResumeLookup(w) : ids.Contains(w.Id) && BatchLinked(w)))continue;
                next.Works[i]=w.WithLookup(true);
                scheduled++;
            }
            return scheduled;
        }

        internal Task<int> ScheduleCare(ISet<string> ids) =>
            ids==null || ids.Count==0 ? Task.FromResult(0) : QueueLookups(ids);

        async Task<int> QueueLookups(ISet<string> ids)
        {
            int generation=libraryGeneration;
            bool Allowed()=>online && !PublicOptions.Offline && generation==libraryGeneration && !coverStop.IsCancellationRequested;
            for(int attempt=0;attempt<4 && Allowed();attempt++)
            {
                if(ids==null && !lib.Works.Any(ResumeLookup))return 0;
                var next=lib.Next();
                int scheduled=MarkLookups(next,ids);
                if(scheduled==0)return 0;
                if(!await SaveInBackground(next,ids!=null,Allowed))continue;
                StartChartQueue();
                return scheduled;
            }
            if(Allowed())throw new InvalidOperationException("资料正在变化，请稍后重新检查。");
            return 0;
        }

        int WaitingCount() => lib.Works.Count(w=>w.ChartLookupQueued && HasPublicSource(w));

        async void StartChartQueue()
        {

            if (!online || PublicOptions.Offline || chartQueueRunning || chartQueuePaused || coverStop.IsCancellationRequested) return;
            chartQueueRunning = true;
            int checkedCount = 0;
            try
            {
                await Dispatcher.Yield(DispatcherPriority.Background);
                while (!chartQueuePaused && !PublicOptions.Offline && !coverStop.IsCancellationRequested)
                {
                    var work = lib.Works.FirstOrDefault(w => w.ChartLookupQueued && HasPublicSource(w));
                    if (work == null) break;
                    if (await RefreshChartWork(work.Id) != null) checkedCount++;

                    await Task.Delay(350, coverStop.Token);
                }
                if (!chartQueuePaused && checkedCount > 0)
                    Notify("已补查 " + checkedCount + " 部作品 · 缺少部分来源的作品可重试");
            }
            catch (OperationCanceledException) when (coverStop.IsCancellationRequested) { }
            catch (Exception ex)
            {
                chartQueuePaused = true;
                Notify("已暂停补查 · " + ex.Message);
            }
            finally { chartQueueRunning = false;  }
        }

        internal Task<Snapshot> RefreshChartWork(string id)
        {
            int generation=libraryGeneration;
            var key=generation+"|"+id;
            if (!chartRequests.TryGetValue(key, out var running))
                chartRequests[key] = running = Refresh();
            return running;

            async Task<Snapshot> Refresh()
            {
                await Dispatcher.Yield(DispatcherPriority.Background);
                try
                {
                    if (generation!=libraryGeneration)return null;
                    var before = lib.Works.FirstOrDefault(w => w.Id == id);
                    if (before == null || !HasPublicSource(before)) return null;
                    var original = before.External;
                    var pick = before.Discovered ?? Pick.From(original.Item);
                    // A queued refresh and an open details page share one request. Keep
                    // interim results out of the journal, even when the view is switched.
                    Snapshot latest=null;
                    void Report(Snapshot part)
                    {
                        if (Volatile.Read(ref openId)!=id || coverStop.IsCancellationRequested ||
                            part?.Item==null || part.Scores.Count==0 || Dispatcher.HasShutdownStarted) return;
                        if (Interlocked.Exchange(ref latest,Data.Copy(part))!=null) return;
                        Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>
                        {
                            var ready=Interlocked.Exchange(ref latest,null);
                            if (ready==null || details==null || generation!=libraryGeneration || openId!=id ||
                                coverStop.IsCancellationRequested || !chartRequests.ContainsKey(key)) return;
                            var still=lib.Works.FirstOrDefault(w=>w.Id==id);
                            if (still==null || still.External!=original || still.Title!=before.Title ||
                                still.Creator!=before.Creator || still.Kind!=before.Kind || WorkTypes.DifferentMedium(still,before)) return;
                            details.ShowChartPreview(ready);
                        }));
                    }
                    Snapshot current;
                    try
                    {
                        current = await Task.Run(() => Catalog.CollectChart(pick, original, coverStop.Token, Report), coverStop.Token);
                    }
                    catch (OperationCanceledException) when (coverStop.IsCancellationRequested) { return null; }
                    catch
                    {
                        current = Data.Copy(original ?? EmbeddedChartSnapshot(pick));
                        current.ChartChecked = true;
                        current.Pending = false;
                        current.Date = Data.Today;
                        current.Status = "公开资料暂时无法更新，可重试";
                        current.DirectoryLookupVersion = Catalog.DirectoryLookupVersion;
                    }

                    // If an edit won the race, recheck identity and merge onto the latest record.
                    // Never repeat a network request just because a cover arrived during the write.
                    for (int attempt=0; ; attempt++)
                    {
                        if (generation!=libraryGeneration || coverStop.IsCancellationRequested) return null;
                        var next = lib.Next();
                        int index = next.Works.FindIndex(w => w.Id == id);
                        if (index < 0) return null;
                        var live = next.Works[index];
                        if (!HasPublicSource(live) || live.Kind != before.Kind ||
                            live.Title != before.Title || live.Creator != before.Creator ||
                            live.External != original)
                            return live.External;

                        if(WorkTypes.ConflictingForms(live.Kind,WorkTypes.Of(live),WorkTypes.FromMatch(current.Item)))
                        {
                            current=Data.Copy(original ?? EmbeddedChartSnapshot(pick));
                            current.Pending=false;
                            current.Status="返回的资料类型与记录不符，已保留原资料。请核对版本。";
                        }
                        current = Catalog.KeepPrevious(current, live.External);
                        var updated = live.WithLookup(false,current);
                        next.Works[index] = updated;
                        if (attempt>=2) SaveLibrary(next,false);
                        else if (!await TrySaveAutomatic(next)) continue;
                        if (openId == null)
                            UpdateHomeCover(updated);
                        return current;
                    }
                }
                finally { chartRequests.Remove(key); }
            }
        }
    }
}
