using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Journal.UI;

namespace Journal
{
    static partial class Pictures
    {
        internal static BitmapSource Read(byte[] bytes, int width = 100)
        {
            if (bytes == null)
                return null;
            BitmapImage b;
            using (var f = new MemoryStream(bytes))
            {
                var header = BitmapDecoder.Create(f, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                int w = header.PixelWidth, h = header.PixelHeight;
                Data.Check(w > 0 && h > 0 && w <= 12000 && h <= 12000 && (long)w*h <= 48000000, "图片尺寸无效或过大。");
                // Home thumbnails are normally already 165 px. Materialize this checked
                // frame once and detach it from the stream instead of opening a second decoder.
                if (width==220 && Math.Max(w,h)<=width && header.Decoder is JpegBitmapDecoder)
                {
                    var cached = new WriteableBitmap(header);
                    cached.Freeze();
                    return cached;
                }
                f.Position = 0;
                b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                if (Math.Max(w,h) > width)
                {
                    if (w >= h) b.DecodePixelWidth = width;
                    else b.DecodePixelHeight = width;
                }
                b.StreamSource = f;
                b.EndInit();
            }

            b.Freeze();
            return b;
        }

        internal static byte[] Thumbnail(byte[] bytes, int width = 165)
        {
            var img = Read(bytes, width);
            Data.Check(img.PixelHeight < 800, "异常图片比例");
            var enc = new JpegBitmapEncoder
            {
                QualityLevel = 79
            };
            enc.Frames.Add(BitmapFrame.Create(img));
            using (var f = new MemoryStream())
            {
                enc.Save(f);
                return f.Length <= 120000 ? f.ToArray() : null;
            }
        }

        internal static ImageSource Safe(byte[] bytes, int width = 100)
        {
            try
            {
                return Read(bytes, width);
            }
            catch
            {
                return null;
            }
        }
    }

    // One search/preview component shared by the new-entry desk and existing records.
    partial class Lens : StackPanel
    {
        readonly ReadingGuard reader;
        readonly Window owner;
        readonly bool online;
        readonly Action<Snapshot> saved;
        readonly StackPanel actions = V(), body = V();
        readonly TextBlock heading = HeadingText("平台口碑", 21);
        readonly TextBlock status = T("", 12, Muted);
        CancellationTokenSource active;
        TaskCompletionSource<bool> submit;
        Task editionGate=Task.CompletedTask;

        // Enter advances the scheduled lookup, it must not cancel a result already on screen
        // or send the same query a second time while the first request is still in flight.
        internal bool SubmitPending(string text, string category)
        {
            if (!Working || query!=(text??"").Trim() || kind!=category) return false;
            submit?.TrySetResult(true);
            return true;
        }
        string query, kind, creator;
        Snapshot previous;
        public Snapshot Current { get; private set; }
        public MatchItem Picked { get; private set; }
        public event Action<MatchItem> MatchChanged;
        readonly ProgressBar activity = Name(new ProgressBar { Height = 3, Foreground = B(Green),
            Background = B("#DEE6DB"), BorderThickness = new Thickness(0), Visibility = Visibility.Collapsed }, "正在读取作品资料");
        public bool Working
        {
            get => activity.IsIndeterminate;
            private set
            {
                activity.IsIndeterminate = value;
                activity.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        public Lens(Window owner, bool online, Action<Snapshot> saved = null)
        {
            this.owner = owner;
            this.online = online;
            this.saved = saved;
            reader=new ReadingGuard(body);
            Children.Add(Ends(heading, H(reader.Reveal,actions)));
            Children.Add(Gap(status, 0, 4, 0, 8));
            Children.Add(Gap(activity, 0, 0, 0, 6));
            Children.Add(body);
        }

        internal void Inspect(MatchItem m)
        {
            chartRefresh = null;
            previous = null;
            query = m.Name;
            kind = m.Kind;
            creator = m.Who;
            if (Catalog.BookWorkDirectory(m)) { SearchBook(Pick.From(m)); return; }
            actions.Visibility = m.Kind=="书籍" ? Visibility.Visible : Visibility.Collapsed;
            Select(m);
        }

        public void Stop()
        {
            chartUpdating=false;
            reader.Reset();
            status.ToolTip=null;
            renderedWave=null;
            submit=null;
            editionGate=Task.CompletedTask;
            if (active != null)
            {
                active.Cancel();
                active.Dispose();
                active = null;
            }

            Working = false;
        }

        CancellationToken Next()
        {
            Stop();
            active = new CancellationTokenSource();
            Working = true;
            return active.Token;
        }

        void Buttons(params Button[] buttons)
        {
            actions.Children.Clear();
            var row = H();
            foreach (var b in buttons)
                row.Children.Add(Gap(b, 5));
            actions.Children.Add(row);
        }

        Func<Task<Snapshot>> chartRefresh;

        void ChooseButtons()
        {
            if(PublicOptions.Offline)
            {
                Buttons(Small("换个版本", SwitchEdition));
                return;
            }
            Buttons(Small("换个版本", SwitchEdition), Small("刷新", () =>
            {
                if (chartRefresh != null && online)
                    RefreshChart();
                else if (Picked != null)
                    SelectItem(Picked,Current?.ReferenceEdition==true);
                else
                    Search(query, kind, creator);
            }));
        }

        public void Bind(string q, string k, string who, Snapshot old, Func<Task<Snapshot>> refresh = null, bool refreshNow = false)
        {
            Stop();
            actions.Visibility = Visibility.Visible;
            if(old?.Item!=null && !Accepts(old.Item)){old=null;refresh=null;}
            chartRefresh = refresh;
            if (old != null)
            {
                old = Data.Copy(old);
                Catalog.AddChartScores(old);
                Catalog.AddRymArchive(old);
            }
            query = q;
            kind = k;
            creator = who;
            previous = old;
            SavedItem=old?.ReferenceEdition==true ? null : old?.Item;
            if (old == null)
            {
                Search(q, k, who);
                return;
            }

            Picked = old.Item;
            Current = old;
            Draw(old);
            ChooseButtons();
            status.Text = "本地快照 · " + old.Date + Tail(old);
            bool stale = string.CompareOrdinal(old.Date, DateTime.Today.AddDays(Data.Filled(old.Status) ? -1 : -7).ToString("yyyy-MM-dd")) <= 0;
            if (!online || PublicOptions.Offline)
            {
                LoadLocalScore(old);
                return;
            }
            if (chartRefresh != null)
            {
                if (refreshNow || stale || Catalog.MissingBookCommunity(old) || Catalog.OldAlbumCheck(old)) RefreshChart();
                return;
            }
            if (old.Pending || old.SourcesVersion < Catalog.PublicSourcesVersion || Catalog.OldAlbumCheck(old) || stale || Catalog.MissingBookCommunity(old))
                SelectItem(old.Item,old.ReferenceEdition);
        }

        bool chartUpdating;

        internal void ShowChartPreview(Snapshot part)
        {
            if (!chartUpdating || !Working || Current?.Item==null || part?.Item==null ||
                !Accepts(part.Item) || !Catalog.ChartLink(Current.Item,part.Item) || part.Scores.Count==0) return;
            part.Pending=true;
            var preview=Catalog.KeepPrevious(part,Current);
            Draw(preview);
            status.Text="已显示 "+preview.Scores.Count+" 项评分，正在核对其他来源…";
        }

        async void RefreshChart()
        {
            var token = Next();
            chartUpdating=true;
            Buttons(Small("换个版本", SwitchEdition));
            status.Text = "正在核对作品及平台资料…";
            try
            {
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                if (token.IsCancellationRequested) return;
                var sources=new SearchReport();
                var snapshot = await Catalog.WithSources(sources,chartRefresh);
                if (token.IsCancellationRequested) return;
                if (snapshot != null)
                {
                    Data.Check(Accepts(snapshot.Item), "返回的版本与当前作品类型不符，已保留原资料。");
                    Working = false;
                    Current = previous = snapshot;
                    Picked = snapshot.Item;
                    chartUpdating=false;
                    Draw(snapshot);
                    ShowLookup(sources,snapshot);
                }
                else status.Text = "资料尚未更新，可再次刷新。";
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested) status.Text = "资料更新未完成：" + ex.Message;
            }
            finally
            {
                if (!token.IsCancellationRequested)
                {
                    Working = false;
                    if (chartUpdating && Current!=null) Draw(Current);
                    chartUpdating=false;
                    ChooseButtons();
                }
            }
        }

        void ShowLookup(SearchReport report,Snapshot snapshot)
        {
            status.Text=LookupSummary.Ratings(report,snapshot)+Tail(snapshot);
            status.ToolTip=LookupSummary.Detail(report,snapshot.Date);
        }

        // An offline selection may reuse the public dataset already on disk.
        // Never start a refresh, change a manual rating or persist on a background read.
        async void LoadLocalScore(Snapshot target)
        {
            string id=target.Item.Imdb;
            if(target.Item.Kind!="影视" || !Data.Filled(id) ||
                target.Scores.Any(x=>x.Site=="IMDb") || SavedRating("IMDb",target.Item)!=null)return;
            if(active==null)active=new CancellationTokenSource();
            var token=active.Token;
            try
            {
                if(!(SynchronizationContext.Current is System.Windows.Threading.DispatcherSynchronizationContext))
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                var rows=await Catalog.ImdbMany(new[]{id},token);
                if(token.IsCancellationRequested || Current!=target || target.Item.Imdb!=id ||
                    !rows.TryGetValue(id,out var score) || !Catalog.RatingBelongsTo(target.Item,score,"IMDb"))return;
                if(target.Scores.Any(x=>x.Site=="IMDb"))return;
                Catalog.MergeScore(target,score);
                Draw(target);
                status.Text="本地资料 · 未联网"+Tail(target);
            }
            catch(OperationCanceledException) { }
            catch(Exception ex) { System.Diagnostics.Trace.TraceWarning("IMDb 本地评分 "+ex.GetType().Name); }
        }

        string Tail(Snapshot s)
        {
            int shown=body.Children.OfType<RatingTiles>().SelectMany(g=>g.Children.OfType<Button>()).Count(b=>b.Tag is bool empty && !empty);
            string count=shown==0 ? "" : "  ·  "+shown+" 项评分";
            if (!Data.Filled(s.Status)) return count;
            if (s.Status.Contains("受限")) return count+"  ·  部分来源需稍后核对";
            return count+"  ·  部分资料待补";
        }

        internal string MusicFilter;
        internal string MediumFilter;
        internal bool Accepts(MatchItem item) =>
            (!Data.Filled(MusicFilter) || item.Kind=="音乐" && WorkTypes.FromMatch(item)==MusicFilter) &&
            (!Data.Filled(MediumFilter) || !WorkTypes.ConflictingForms(item.Kind,MediumFilter,WorkTypes.FromMatch(item)));
        List<MatchItem> FilterMusic(List<MatchItem> list) => list.Where(Accepts).ToList();

        public void Select(MatchItem m)
        {
            if(ChoosingBook && editionHint!=null && m.Kind=="书籍" && m.Key!=editionHint.Key && !Catalog.RelatedBook(editionHint,m) &&
                !Confirm(owner,"这个版本的资料与原书不完全匹配。\n原书  《"+editionHint.Name+"》 "+editionHint.Who+
                    "\n查到  《"+m.Name+"》 "+m.Who+"\n仍要将这个版本用于原书吗？"))return;
            SelectItem(m,false);
        }

        // Refreshing a suggested edition never confirms it on the reader's behalf.
        async void SelectItem(MatchItem m,bool reference)
        {
            if(!Accepts(m)){status.Text="这个条目的作品类型与当前记录不同，请选择对应版本。";return;}
            var t = Next();
            if (m.Kind == "音乐" && Catalog.SameSnapshotIdentity(previous?.Item,m) && !Data.Filled(m.Rym))
            {
                m = Data.Copy(m);
                m.Rym = Catalog.SourcePage(previous, "Rate Your Music");
            }
            ChoosingBook=false;
            Picked = m;
            if(matching!=null)matching.Visibility=Visibility.Collapsed;
            MatchChanged?.Invoke(m);
            bool same=previous?.ReferenceEdition==reference && Catalog.SameSnapshotIdentity(previous.Item,m);
            var initial = same ? Data.Copy(previous) : new Snapshot
            {
                Item = m,
                Date = Data.Today
            };
            var thumb=ChoiceThumbnail(m);
            if(Catalog.DoubanBook(m) && same)
            {
                initial.Item=Data.Copy(m);
                Catalog.MergeBook(initial.Item,previous.Item);
            }
            if(Catalog.CommunityScore(initial.Item) is Rating community && community.Votes>0)
                Catalog.MergeScore(initial,community);
            if(thumb!=null) initial.Thumbnail=thumb;
            initial.ReferenceEdition=reference;
            bool fetch=online && !PublicOptions.Offline;
            initial.Pending = Working = fetch;
            initial.Status = null;
            Catalog.AddChartScores(initial);
            Catalog.AddRymArchive(initial);
            Current = initial;
            Draw(initial);
            if(fetch && saved!=null && Catalog.EditionCandidate(m) && previous?.Item!=null && !same)
            {
                try { saved(Data.Copy(initial)); }
                catch(Exception ex){Working=false;status.Text="版本未保存："+ex.Message;ChooseButtons();return;}
            }
            if (!fetch)
            {
                if(saved!=null && Catalog.EditionCandidate(m) && !same)
                {
                    try { saved(Current); previous=Current; }
                    catch(Exception ex){status.Text="版本未保存："+ex.Message;ChooseButtons();return;}
                }
                status.Text = "本地资料"+Tail(initial);
                LoadLocalScore(initial);
                ChooseButtons();
                return;
            }
            var sources=new SearchReport();
            status.Text = Catalog.DirectoryOnly(m) ? "已选目录条目 · 尚未确认平台版本，正在查找来源…" : "已匹配 · 正在分别读取平台，先到的先展示…";
            Buttons(Small("换个版本", SwitchEdition));
            try
            {
                if (!(SynchronizationContext.Current is System.Windows.Threading.DispatcherSynchronizationContext))
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                t.ThrowIfCancellationRequested();
                Snapshot s;
                using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(t))
                {
                    // Bound the whole detail panel, including wait queues, reviews
                    // and redirects. Keep what has already been drawn on timeout.
                    deadline.CancelAfter(TimeSpan.FromSeconds(30));
                    var update = RatingProgress(m,thumb,deadline.Token,reference);
                    try
                    {
                        s=await SourceTraffic.WaitFor(Catalog.ReadDetails(sources,m,deadline.Token,update),deadline.Token);
                    }
                    catch(OperationCanceledException) when(!t.IsCancellationRequested && deadline.IsCancellationRequested)
                    {
                        s=Data.Copy(Current);
                        s.Status=string.Join("；",new[]{s.Status,"部分来源超时，已保留查到的资料，可稍后刷新"}.Where(Data.Filled));
                    }
                }
                if (t.IsCancellationRequested)
                    return;
                Data.Check(Accepts(s.Item), "来源返回的作品类型与当前记录不同，未绑定该版本。请换个版本。");
                Working = false;
                if(s.Thumbnail==null && s.Item.Key==m.Key)s.Thumbnail=thumb;
                s.ReferenceEdition=reference;
                Current = Catalog.KeepPrevious(s, previous);
                Current.Pending = false;
                Current.ChartChecked = chartRefresh != null || Current.ChartChecked;
                Picked = Current.Item;
                Draw(Current);
                ChooseButtons();
                ShowLookup(sources,Current);
                if (saved != null)
                    saved(Current);
                previous = Current;
            }
            catch (Exception ex)
            {
                if (t.IsCancellationRequested)
                    return;
                Working = false;
                if (Current != null) Current.Pending = false;
                ChooseButtons();
                if (Current != null) Draw(Current);
                status.Text = "资料未能完全更新或保存：" + ex.Message;
            }
        }







        void Draw(Snapshot s)
        {
            body.Children.Clear();
            heading.Text="平台口碑";
            var m = s.Item;
            var scores=s.Scores.Where(r=>Catalog.RatingBelongsTo(m,r,r.Site)).ToList();
            var artwork = Pictures.Preview(owner, Pick.From(m), m, s.Thumbnail, online, 119, 144);
            var g = Columns("Auto", "*");
            At(g, Gap(artwork, 0, 0, 14, 0), 0);
            string identity = scores.Any(r => r.Site == "MusicBrainz") ? "MusicBrainz · 音乐资料" :
                Catalog.EditionCandidate(m) ? Catalog.EditionSource(m)+"  /  已选版本" :
                Catalog.DirectoryOnly(m) ? "目录条目  /  未确认平台版本" : "MATCHED RECORD   /   已匹配";
            var name=ChineseTitles.Label(Pick.From(m),online,19,Ink);
            var metadata=V(Eyebrow(identity,Rust),Gap(name,0,3,0,3));
            if(Catalog.EditionCandidate(m) && name.Text!=m.Name && !ChineseTitles.Chinese(m.Name))
                metadata.Children.Add(Gap(T("此版书名  ·  "+m.Name,12,Muted),0,0,0,3));
            metadata.Children.Add(T(m.Line,12,Muted));
            At(g,metadata,1);
            body.Children.Add(Gap(g, 0, 0, 0, 8));
            if(s.ReferenceEdition)
                body.Children.Add(Gap(T("参考出版版本 · 当前资料来自上方平台条目。可点「换个版本」选择你读过的版本。", 12, Muted), 0, 7));
            if(online && Catalog.DirectoryOnly(m))body.Children.Add(Small("查找有平台资料的版本",()=>Search(Catalog.LookupTitle(FirstText(m.ChineseName,m.Name)),m.Kind,m.Who,true,seed:m)));
            var tiles = new RatingTiles();
            string site = m.Kind == "音乐" ? "Rate Your Music" : "豆瓣";
            string page = Catalog.SourcePage(s, site);
            var primary = scores.FirstOrDefault(r => r.Site == site);
            var recorded=primary==null ? SavedRating(site,m) : null;
            bool manual=recorded!=null;
            primary=primary??recorded;
            string destination = page ?? primary?.Url;
            bool search = destination == null;
            if (search)
            {
                string query = Uri.EscapeDataString(m.Kind == "音乐" ? m.Name + " " + m.Who : m.Name);
                destination = m.Kind == "音乐" ? "https://rateyourmusic.com/search?searchtype=l&searchterm=" + query :
                    "https://search.douban.com/" + (m.Kind == "书籍" ? "book" : "movie") + "/subject_search?search_text=" + query;
            }

            var state = s.Status ?? "";
            if(s.CheckedSources?.TryGetValue(site,out string checkNote)==true && checkNote.Contains(" 未核实，"))
                state+="；"+checkNote;

            string missing = PublicOptions.Offline ? "离线 · 无快照" : page==null ? "原站查看" : "手动选取";
            missing=MissingLabel(site,state,missing);
            string action = search ? "搜索作品 ↗" : page!=null && primary==null && !PublicOptions.Offline ? "去原站核对 ↗" : page == null && Catalog.ArchiveLabel(primary) != null ? "查看快照出处 ↗" : "查看原站 ↗";
            tiles.Children.Add(ScoreTile(site, primary, destination, () =>
            {
                if (page != null) OpenOriginal(s, site, page);
                else Browse(owner, destination);
            }, missing, action,manual));
            if (WorkTypes.FromMatch(m)=="专辑")AlbumTiles(tiles,s);
            else {
            if (m.Kind == "音乐" && !scores.Any(x => x.Site == "豆瓣") && (Catalog.SourcePage(s, "豆瓣") != null || state.Contains("豆瓣 ")))
            {
                var url = Catalog.SourcePage(s, "豆瓣");
                var destinationUrl = url ?? "https://search.douban.com/music/subject_search?search_text=" + Uri.EscapeDataString(m.Name+" "+m.Who);
                var earlier=SavedRating("豆瓣",m);
                tiles.Children.Add(ScoreTile("豆瓣", earlier, earlier?.Url??destinationUrl, () => { if (url != null) OpenOriginal(s, "豆瓣", url); else Browse(owner,earlier?.Url??destinationUrl); },
                    MissingLabel("豆瓣",state,"暂无分数"), url == null ? "搜索作品 ↗" : "去原站核对 ↗", earlier!=null));
            }
            foreach (var r in scores.Where(x => x.Site != site).OrderBy(x => m.Kind=="书籍" && x.Site=="NeoDB" ? -1 : SourceOrder(x.Site)))
                tiles.Children.Add(ScoreTile(r.Site, r, r.Url, () => Browse(owner, r.Url)));
            }
            tiles.PlaceAvailableFirst();
            body.Children.Add(tiles);
            AddMissingRatingAction(s,site);
            if (m.Kind=="音乐") AddMissingRatingAction(s,"豆瓣");
            if(!PublicOptions.Offline)body.Children.Add(ExternalChoices(m));
            if(!s.Pending && Catalog.DoubanBook(m) && !s.Scores.Any(x=>x.Site=="NeoDB") &&
                s.CheckedSources!=null && s.CheckedSources.TryGetValue(Catalog.BookCommunitySource,out var outcome))
                body.Children.Add(Gap(T(outcome,12,Muted),0,3));
            if (site == "Rate Your Music" && (!Working || primary != null) && (primary == null || Data.Filled(primary.Via)))
                body.Children.Add(Gap(T(primary == null ? "请到原站核对评分。保存手记后可在详情页添加平台评分。" : "RYM 历史评分，来自存档或公开转引，日期见来源。" + (state.Contains("RYM 原站 访问受限") ? " 本次原站访问受限。" : ""), 12, Muted),0,2,0,4));
            if (site == "Rate Your Music" && page != null && online)
                body.Children.Add(Gap(Small("前往 RYM 原页选取评分 ↗", () => OpenOriginal(s,site,page)),0,0,0,5));
            var gaps = s.Pending ? Array.Empty<string>() : Catalog.MissingPublicFields(s).ToArray();
            if (s.CheckedSources?.Count>0 || Data.Filled(s.Status) || gaps.Length>0)
            {
                var checks=V();
                if (Data.Filled(s.Status))
                {
                    if (s.Status.Contains("受限"))
                        foreach(var notice in SourceTraffic.ActiveNotices())
                            checks.Children.Add(Gap(T(notice,12,Rust),4,2));
                    checks.Children.Add(Gap(T(s.Status,11,Muted),4,3));
                }
                if (gaps.Length>0) checks.Children.Add(Gap(T("待补充 · "+string.Join("、",gaps),11,Muted),4,3));
                if (s.CheckedSources!=null)
                    foreach(var check in s.CheckedSources)
                        checks.Children.Add(Gap(T(check.Key+" · "+check.Value,12,Muted),4,2));
                body.Children.Add(new Expander { Header="来源与核查详情 · "+s.Date, Content=checks });
            }
            var refs = new WrapPanel();
            foreach (var r in (s.References ?? new List<Reference>()).OrderBy(x => SourceOrder(x.Site)))
            {
                if (r.Site == site && r.Url == page || r.Site=="NeoDB" && m.Kind=="书籍" && s.Scores.Any(x=>x.Site=="NeoDB" && x.Url==r.Url))
                    continue;
                if(r.Site=="Goodreads" && Catalog.SourcePage(s,r.Site)==r.Url)
                {
                    if(!s.Scores.Any(x=>x.Site==r.Site))
                        refs.Children.Add(Small("前往 Goodreads 原页选取评分 ↗",()=>OpenOriginal(s,r.Site,r.Url)));
                    continue;
                }
                var btn = Small(r.Site + " · " + r.Label + " ↗", () => Browse(owner, r.Url));
                btn.ToolTip = r.Url;
                refs.Children.Add(Gap(btn, 0, 2, 5, 3));
            }

            foreach (var r in scores.Where(x => Data.Filled(x.Via)))
                refs.Children.Add(Small(Catalog.ArchiveLabel(r) != null ? (r.Site == "Rate Your Music" ? "RYM" : r.Site) + " · " + Catalog.ArchiveLabel(r) + "出处 ↗" : r.Site + " 分数转引出处 ↗", () => Browse(owner, r.Via)));
            if (refs.Children.Count > 0)
                body.Children.Add(refs);
            if (s.Reviews.Count==0)
            {
                body.Children.Add(Gap(T(Working ? "正在核对条目信息…" :
                    "暂无评论摘录。可以在作品详情中收藏喜欢的评论。",12,Muted),0,8));
                return;
            }
            foreach (var type in new[] { "长评", "短评" })
            {
                var clips = s.Reviews.Where(c => c.Kind == type && !Data.Filled(c.ContextLabel)).OrderBy(c => c.LinkOnly).ThenByDescending(c => c.Selected).ThenBy(c => SourceOrder(c.Site)).ToList();
                var count = clips.Count(c => !c.LinkOnly);
                var indices = clips.Count - count;
                var heading=m.Form=="单曲" ? "单曲"+type : type;
                body.Children.Add(Gap(T(heading + "  ·  " + count + " 篇摘录" + (indices > 0 ? "  /  " + indices + " 条原文索引" : ""), 15, Ink, true), 0, 7, 0, 4));
                if (count == 0)
                    body.Children.Add(T(indices > 0 ? "已找到原文入口，未取得可展示的摘录。" :
                        "暂无" + type + "摘录。可在作品详情手动收藏。", 12, Muted));
                foreach (var c in clips.Take(2))
                    body.Children.Add(ReviewCard(c));
                if (clips.Count > 2)
                {
                    var extra = V();
                    foreach (var c in clips.Skip(2))
                        extra.Children.Add(ReviewCard(c));
                    body.Children.Add(new Expander { Header = "其余 " + (clips.Count - 2) + " 条" + type, Content = extra });
                }
            }
            foreach (var group in s.Reviews.Where(c=>Data.Filled(c.ContextLabel)).GroupBy(c=>c.ContextLabel))
            {
                body.Children.Add(Gap(T(group.Key+"的长评",15,Ink,true),0,8,0,4));
                foreach (var clip in group) body.Children.Add(ReviewCard(clip));
            }
        }

        Button ScoreTile(string site, Rating score, string url, Action open, string missing = null, string hint = null,bool manual=false)
        {
            string name = site == "Rate Your Music" ? "RYM" : site==Catalog.DiscogsSite ? "Discogs" : site;
            string label = site == "Metacritic" ? "影评人综合分" : site == "烂番茄 · 好评率" ? "影评人好评率" : site == "Pitchfork" ? "专业乐评" : site==Catalog.DiscogsSite ? "主发行版评分" : "社区评分";
            bool offline=PublicOptions.Offline;
            var info = V(T(offline ? name : name+"  ↗", 11, Ink, true), T(label, 10, Muted));
            if (score != null)
            {
                info.Children.Add(T(Catalog.DisplayRating(score), 19, Ink, true));
                if (Data.Filled(score.Edition)) info.Children.Add(T(score.Edition, 10, Rust));
                info.Children.Add(T((manual && SavedRatings?.Contains(score)==true ? "手动记录 · " : manual ? "库内快照 · " : Catalog.ArchiveLabel(score) != null ? Catalog.ArchiveLabel(score) + " · " : score.Selected ? "原站选存 · " : Data.Filled(score.Via) ? "转引 · " : site=="IMDb" ? "本机数据 · " : "来源记录 · ") + score.Date, 10, Muted));
                if (score.Votes.HasValue) info.Children.Add(T(Catalog.DisplayVotes(score), 10, Muted));
            }
            else
            {
                info.Children.Add(T(missing, 13, Muted, true));
                if(!offline)info.Children.Add(T(hint, 10, Ink));
            }
            var button = Btn(name, offline ? null : open);
            if(offline)
            {
                button.IsEnabled=false;
                button.SetResourceReference(Control.TemplateProperty,"ReadOnlyRating");
                button.Cursor=System.Windows.Input.Cursors.Arrow;
                ToolTipService.SetShowOnDisabled(button,true);
                hint="完全离线 · 仅显示已有资料";
            }
            button.Content = info;
            button.ToolTip = (hint == null ? "" : hint + "\n") + url;
            if (site=="豆瓣" && score==null && SourceTraffic.Notice("douban.com") is string wait)
                button.ToolTip=wait+"\n"+button.ToolTip;
            button.Tag=score==null;
            button.MinHeight=score==null ? 76 : 96;
            button.VerticalContentAlignment=VerticalAlignment.Center;
            button.Background = B(score == null ? Rail : site == "IMDb" ? "#F4E5AA" : site == "豆瓣" ? "#DAEADA" : site == "Bangumi" ? "#F4DEE3" : "#DDE8E4");
            button.Padding = new Thickness(10, 8, 9, 8);
            button.MinWidth = 82;
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            return Gap(button, 0, 0, 7, 6);
        }

        FrameworkElement ReviewCard(Clip c)
        {
            var by = c.Selected ? c.Site + " · 个人选摘，署名见原页" : c.LinkOnly ? "原文索引 · " + c.Site : (IsPress(c.Site) ? "专业评论 · " : "") + FirstText(c.Author, "作者未署名") + (c.Author == c.Site ? "" : " · " + c.Site);
            var author=T(by, 12, Rust, true);
            var item=PublicOptions.Offline ? V(author) : V(Ends(author,Small("原文 ↗",()=>Browse(owner,c.Url))));
            if (Data.Filled(c.Title))
                item.Children.Add(T(c.Title, 14, Ink, true));
            item.Children.Add(Gap(T(c.Text, 13), 0, 3));
            return Gap(Card(item, Paper, 10, null), 0, 0, 0, 5);
        }

        void OpenOriginal(Snapshot s, string site, string page)
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "组件", "原站阅读器", "Yst.Reader.dll");
            if (PublicOptions.Offline || !File.Exists(path))
            {
                Browse(owner, page);
                return;
            }

            Action<string, string, string> keep = (kind, text, from) =>
            {
                Data.Check(Catalog.SameSnapshotIdentity(Current?.Item,s.Item), "当前作品已切换。");
                var next = Data.Copy(Current);
                Catalog.AddSelection(next, site, from, kind, text);
                saved?.Invoke(next);
                Current = previous = next;
                Draw(next);
                status.Text=site+"已选存 · "+Data.Today;
            };
            try
            {
                var reader = System.Reflection.Assembly.LoadFrom(path).GetType("SourceReader.Reader", true);
                reader.GetMethod("Open").Invoke(null, new object[] { owner, page, site, keep });
            }
            catch (Exception)
            {
                Browse(owner, page);
            }
        }

        static bool IsPress(string s)
        {
            return s == "Rotten Tomatoes" || s == "Pitchfork" || s == "Kirkus Reviews" || s == "Criterion Collection" || s == "The Guardian" || s == "RogerEbert.com" || s == "Publishers Weekly" || s == "BBC Music";
        }

        static int SourceOrder(string s)
        {
            return IsPress(s) || s == "Sight and Sound" ? 0 : s == "Rate Your Music" || s == "豆瓣" || s == "IMDb" || s == "Open Library" ? 1 : s == "Bangumi" ? 2 : 3;
        }

        static string FirstText(string a, string b)
        {
            return Data.Filled(a) ? a : b;
        }
    }
}
