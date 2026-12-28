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
        internal static BitmapImage Read(byte[] bytes, int width = 100)
        {
            if (bytes == null)
                return null;
            var b = new BitmapImage();
            using (var f = new MemoryStream(bytes))
            {
                var header = BitmapDecoder.Create(f, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                int w = header.PixelWidth, h = header.PixelHeight;
                Data.Check(w > 0 && h > 0 && w <= 12000 && h <= 12000 && (long)w*h <= 48000000, "图片尺寸无效或过大。");
                f.Position = 0;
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
        readonly Window owner;
        readonly bool online;
        readonly Action<Snapshot> saved;
        readonly StackPanel actions = V(), body = V();
        readonly TextBlock heading = HeadingText("平台口碑", 21);
        readonly TextBlock status = T("", 12, Muted);
        CancellationTokenSource active;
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
            Children.Add(Ends(heading, actions));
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
            if (online && m.Kind=="书籍" && (Catalog.DirectoryOnly(m) || m.Key.StartsWith("/ol/")))
            { Search(Catalog.LookupTitle(FirstText(m.ChineseName,m.Name)),m.Kind,m.Who,true,seed:m); return; }
            actions.Visibility = m.Kind=="书籍" ? Visibility.Visible : Visibility.Collapsed;
            Select(m);
        }

        public void Stop()
        {
            chartUpdating=false;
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
            if (online && chartRefresh != null)
            {
                if (refreshNow || stale || Catalog.MissingBookCommunity(old) || Catalog.OldAlbumCheck(old)) RefreshChart();
                return;
            }
            if (online && (old.Pending || old.SourcesVersion < Catalog.PublicSourcesVersion || Catalog.OldAlbumCheck(old) || stale || Catalog.MissingBookCommunity(old)))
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
                var snapshot = await chartRefresh();
                if (token.IsCancellationRequested) return;
                if (snapshot != null)
                {
                    Data.Check(Accepts(snapshot.Item), "返回的版本与当前作品类型不符，已保留原资料。");
                    Working = false;
                    Current = previous = snapshot;
                    Picked = snapshot.Item;
                    chartUpdating=false;
                    Draw(snapshot);
                    status.Text = "最近补查 · " + snapshot.Date + Tail(snapshot);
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

        public async void Search(string q, string k, string who = null, bool options = false, int debounce = 0, MatchItem seed = null)
        {
            var t = Next();
            thumbnails.Clear();
            editionHint=k=="书籍" ? seed : null;
            editionTerm=null;
            editionFilter=""; editionPage=0;
            ChoosingBook=false;
            heading.Text=k=="书籍" ? "选书的版本" : "平台口碑";
            query = (q ?? "").Trim();
            kind = k;
            creator = who;
            Picked = null;
            MatchChanged?.Invoke(null);
            Current = null;
            body.Children.Clear();
            Buttons();
            string reference=query.Length<=2048 ? Catalog.ReferenceKey(query) : "";
            if(query.Length>2048 || reference==null && query.Length>200 || reference=="" ||
               query!="" && reference==null && Catalog.SearchKey(query).Length==0)
            {
                Working=false;
                status.Text=query.Length>2048 || reference==null && query.Length>200 ? "作品名限200个字符，条目链接限2048个字符。" :
                    reference=="" ? "未识别这个链接或编号。请粘贴作品详情页地址，或直接输入作品名称。" : "请输入作品名，不能只输入标点。";
                return;
            }
            if (query == "")
            {
                Working = false;
                status.Text = "输入作品名查找资料，也可以先写手记。";
                return;
            }

            status.Text = reference!=null ? "正在按条目编号核对作品…" : k=="书籍" ? "正在查询图书目录，可先选已有版本…" : "正在按名称匹配作品…";
            var available = new List<MatchItem>();
            try
            {
                // The lens can be bound before Application.Run installs the WPF context.
                // Ensure every continuation updating controls is dispatched on the UI thread.
                if (!(SynchronizationContext.Current is System.Windows.Threading.DispatcherSynchronizationContext))
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                t.ThrowIfCancellationRequested();
                if (debounce > 0)
                    await Task.Delay(debounce, t);
                var title = query;
                var local = await Task.Run(() => {
                    var hits=Catalog.LocalSearch(title,k,token:t);
                    if(reference!=null || k!=null && k!="书籍")return hits;
                    return Catalog.WithCachedEditions(hits,title,seed,t);
                },t);
                t.ThrowIfCancellationRequested();
                local=FilterMusic(local);
                available = local;
                if (online && local.Count > 0)
                {
                    status.Text = "可先选择本地匹配，正在补查在线目录…";
                    Candidates(local,true);
                }
                bool resultsDone = false;
                void ShowFirst(List<MatchItem> first)
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (t.IsCancellationRequested || resultsDone || !Working) return;
                        var ready = FilterMusic(first);
                        if (ready.Count==0) return;
                        if(k=="书籍" && reference==null)ready=Catalog.KeepEditionChoices(ready,available);
                        available = ready;
                        status.Text = "已有在线匹配，可先选择。正在合并更多目录…";
                        RefreshCandidates(ready,true);
                    }));
                }
                var report = new SearchReport { BookHint=editionHint };
                if(k=="书籍" && reference==null)report.FirstEditions=ShowFirst;
                var list = online ? await Catalog.Search(title, k, t, ShowFirst, report) : local;
                resultsDone = true;
                if (t.IsCancellationRequested)
                    return;
                list = FilterMusic(list);
                if(reference==null && k=="书籍")
                {
                    list=Catalog.KeepEditionChoices(list,local);
                    if(online && seed!=null && list.Count(Catalog.EditionCandidate)<6)
                    {
                        available=list;
                        status.Text="正在核对 Open Library 出版版本…";
                        RefreshCandidates(list,true);
                        list=await Catalog.ExtraEditions(list,seed,title,t);
                        t.ThrowIfCancellationRequested();
                        list=FilterMusic(list);
                    }
                }
                if(reference==null && seed!=null && Accepts(seed)){ if(!list.Any(m=>m.Key==seed.Key))list.Add(seed);
                    list=list.OrderByDescending(m=>!Catalog.DirectoryOnly(m) && m.Who!=null && Catalog.CreatorKeys(m.Who).Intersect(Catalog.CreatorKeys(who)).Any()).ToList(); }
                var best = options || reference!=null ? null : Catalog.Auto(list, query, who);
                if(best?.Kind=="书籍")best=null;
                if (best != null)
                {
                    Select(best);
                    return;
                }

                Working = false;
                status.Text = list.Count == 0 ? "还没找到匹配。可加上作者、年份或改用原名再搜。" :
                    list.All(m=>Catalog.SearchRank(title,m)==1) ? "找到几个近似名称，请核对作品和创作者后选择。" : "请选择你体验的作品，平台资料可能不完整。";
                if(reference!=null)
                    status.Text=list.Count>0 ? "已按编号匹配。请核对作品和创作者后选择。" :
                        (Catalog.LocalLinkOnly(reference) ? "此链接只查本地目录和导入榜单，未找到对应条目。" :
                            online ? "可用来源里没有核对到这个编号。" : "本地目录里没有这个编号。")+"试试作品名加创作者。";
                if(Data.Filled(report.Note))status.Text+="\n"+report.Note;
                if(reference==null && seed!=null)status.Text="请核对作品与创作者，原目录条目也保留在候选中。";
                if(list.Any(Catalog.EditionCandidate) && (kind=="书籍" || list.First().Kind=="书籍"))
                {
                    heading.Text="选书的版本";
                    status.Text=EditionStatus(list.Where(Catalog.EditionCandidate));
                    if(Data.Filled(report.Note))status.Text+="\n"+report.Note+"已保留其他可用版本。";
                }
                else if(reference==null && kind=="书籍" && list.Count>0)
                    status.Text="请核对书名与作者。未找到具体版次时仍可记录作品。"+report.Note;
                RefreshCandidates(list,false);
                SearchAgain(seed);
            }
            catch (Exception ex)
            {
                if (t.IsCancellationRequested)
                    return;
                Working = false;
                if(reference==null && seed!=null && Accepts(seed) && !available.Any(m=>m.Key==seed.Key)) available.Add(seed);
                RefreshCandidates(available,false);
                status.Text = "暂未匹配：" + ex.Message;
                SearchAgain(seed);
            }
        }

        void Candidates(IEnumerable<MatchItem> list,bool pending=false)
        {
            ChoosingBook=false;
            var target=body;
            var editions=list.Where(Catalog.EditionCandidate).GroupBy(Catalog.EditionId).Select(g=>g.First()).ToList();
            if(editions.Count>0 || kind=="书籍" && (!pending && editionHint!=null || Data.Filled(editionFilter)))
            {
                var other=list.Where(m=>!Catalog.EditionCandidate(m)).ToList();
                var first=other.Where(m=>m.Kind!="书籍" && Catalog.SearchRank(query,m)>=8).ToList();
                if(first.Count>0)Candidates(first,pending);
                target=V();
                EditionChoices(editions,pending,target);
                list=other.Except(first).ToList();
                if(list.Any())
                {
                    target.Children.Add(Gap(T("其他来源与条目",13,Muted,true),0,9,0,6));
                    body.Children.Add(target);
                }
            }
            foreach (var m in list)
            {
                var b = Btn(m.Name, () => Select(m));
                b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                b.Background = B(White);
                b.BorderBrush = B(Line);
                b.BorderThickness = new Thickness(1);
                if(pending && Catalog.DirectoryOnly(m) && !m.Key.StartsWith("/local/")){ b.IsEnabled=false; b.ToolTip="正在补查真实平台条目，查询结束后也可选择仅有目录的作品。"; }
                string source=(Catalog.SearchRank(query,m)==1?"近似名称 · 请核对  /  ":"")+Catalog.SourceLabel(m);
                b.Content = Ends(V(ChineseTitles.Label(Pick.From(m), online, 15, Ink), T(string.Join(" · ", new[]{m.Line, source}.Where(Data.Filled)), 12, Muted)), T("选择  ›", 12, Rust, true));
                target.Children.Add(Gap(b, 0, 0, 0, 5));
                if(online && Catalog.HasOpenWork(m) && PublicOptions.Enabled("openlibrary.org"))target.Children.Add(Gap(Small("查看出版版本与封面",()=>EditionPage(m,0)),0,0,0,9));
            }
        }

                internal static MatchItem ManualRecord(string name,string url,string author,string publisher,string year,string isbn)
        {
            var id=System.Text.RegularExpressions.Regex.Match(url.Trim(),@"\Ahttps://book\.douban\.com/subject/([0-9]{1,16})/?(?:[?#][^\s]*)?\z");
            Data.Check(id.Success,"请粘贴豆瓣读书版本页地址，例如 https://book.douban.com/subject/1234567/");
            Data.Check(Data.Filled(name) && name.Trim().Length<=200,"请填写书名，最多 200 字。");
            Data.Check(!Data.Filled(year)||System.Text.RegularExpressions.Regex.IsMatch(year.Trim(),@"^[0-9]{4}$"),"出版年请填四位数字或留空。");
            string number=Catalog.QueryIsbn(isbn);Data.Check(!Data.Filled(isbn)||Data.Filled(number),"请检查 ISBN 或留空。");
            string code=id.Groups[1].Value;
            var m=new MatchItem{Kind="书籍",Form="书籍",Name=name.Trim(),Key="/douban/book/"+code,Douban="https://book.douban.com/subject/"+code+"/",Who=author.Trim(),Publisher=publisher.Trim(),Year=year.Trim(),Isbn=number};
            m.Validate("书籍");return m;
        }
        internal void UseManualRecord(MatchItem m,byte[] cover){
            Next();Working=false;ChoosingBook=false;Picked=m;query=m.Name;kind=m.Kind;creator=m.Who;
            Current=new Snapshot{Item=m,Date=Data.Today,Thumbnail=cover};MatchChanged?.Invoke(m);
            Draw(Current);status.Text="手动关联 · 请核对版本并保存手记";ChooseButtons();
        }
        internal void ManualEdition(TextBox title){
            var w=new Window{Title="关联豆瓣版本",Owner=owner,Width=510,Height=670,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var key=Catalog.ReferenceKey(title.Text);
            var name=Box(key==null ? title.Text : "");var url=Box(key!=null && key.StartsWith("/douban/book/") ?
                "https://book.douban.com/subject/"+key.Split('/').Last()+"/" : "");var author=Box();var press=Box();var year=Box();var isbn=Box();byte[] cover=null;
            var preview=new Image{Height=88,HorizontalAlignment=HorizontalAlignment.Left};
            var panel=V(T("按手中的纸书核对版次",21,Ink,true),T("只保存填写的资料，不读取网页。封面请选择有权使用的图片。",13,Muted),Field("书名",name),Field("豆瓣读书版本页链接（必填）",url),Field("作者",author),Field("出版社",press),Field("出版年",year),Field("ISBN",isbn));
            panel.Children.Add(Ends(Small("选择本地封面…",()=>{try{
                var file=new Microsoft.Win32.OpenFileDialog{Filter="封面图片|*.jpg;*.jpeg;*.png"};if(file.ShowDialog(w)!=true)return;
                Data.Check(new FileInfo(file.FileName).Length<=20*1024*1024,"封面不能超过 20 MiB。");
                var bytes=Pictures.Thumbnail(File.ReadAllBytes(file.FileName));Data.Check(bytes!=null,"请先缩小封面。");preview.Source=Pictures.Read(bytes);cover=bytes;
            }catch(Exception e){Warn(w,e);}}),preview));
            panel.Children.Add(Btn("使用这个版本",()=>{try{
                var m=ManualRecord(name.Text,url.Text,author.Text,press.Text,year.Text,isbn.Text);title.Text=m.Name;UseManualRecord(m,cover);w.Close();
            }catch(Exception e){Warn(w,e);}},true));w.Content=Scroll(Gap(panel,20));w.ShowDialog();
        }


        public void Select(MatchItem m)
        {
            if(ChoosingBook && editionHint!=null && Catalog.QueryIsbn(query)!=null && !Catalog.RelatedBook(editionHint,m) &&
                !Confirm(owner,"这个 ISBN 查到的资料与原书不完全匹配。\n原书  《"+editionHint.Name+"》 "+editionHint.Who+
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
            initial.Pending = Working = online;
            initial.Status = null;
            Catalog.AddChartScores(initial);
            Catalog.AddRymArchive(initial);
            Current = initial;
            Draw(initial);
            if(online && saved!=null && Catalog.EditionCandidate(m) && previous?.Item!=null && !same)
            {
                try { saved(Data.Copy(initial)); }
                catch(Exception ex){Working=false;status.Text="版本未保存："+ex.Message;ChooseButtons();return;}
            }
            if (!online)
            {
                if(saved!=null && Catalog.EditionCandidate(m) && !same)
                {
                    try { saved(Current); previous=Current; }
                    catch(Exception ex){status.Text="版本未保存："+ex.Message;ChooseButtons();return;}
                }
                status.Text = "本地资料";
                ChooseButtons();
                return;
            }
            status.Text = Catalog.DirectoryOnly(m) ? "已选目录条目 · 尚未确认平台版本，正在查找来源…" : "已匹配 · 正在查询可用目录…";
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
                        s=await SourceTraffic.WaitFor(Catalog.Collect(m,deadline.Token,update),deadline.Token);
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
                status.Text = "最近补查 · " + s.Date + Tail(s);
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
            At(g, V(Eyebrow(identity, Rust), Gap(ChineseTitles.Label(Pick.From(m), online, 19, Ink), 0, 3, 0, 3), T(m.Line, 12, Muted)), 1);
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
            var info = V(T(name + "  ↗", 11, Ink, true), T(label, 10, Muted));
            if (score != null)
            {
                info.Children.Add(T(Catalog.DisplayRating(score), 19, Ink, true));
                if (Data.Filled(score.Edition)) info.Children.Add(T(score.Edition, 10, Rust));
                info.Children.Add(T((manual && SavedRatings?.Contains(score)==true ? "手动记录 · " : manual ? "库内快照 · " : Catalog.ArchiveLabel(score) != null ? Catalog.ArchiveLabel(score) + " · " : score.Selected ? "原站选存 · " : Data.Filled(score.Via) ? "转引 · " : "来源记录 · ") + score.Date, 10, Muted));
                if (score.Votes.HasValue) info.Children.Add(T(Catalog.DisplayVotes(score), 10, Muted));
            }
            else
            {
                info.Children.Add(T(missing, 13, Muted, true));
                info.Children.Add(T(hint, 10, Ink));
            }
            var button = Btn(name, open);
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
            var item = V(Ends(T(by, 12, Rust, true), Small("原文 ↗", () => Browse(owner, c.Url))));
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

    static class Capture
    {
        public static void Open(Window owner, string startKind, Action<Work> save, bool online, string initial = "")
        {
            var window = new Window
            {
                Owner = owner,
                Style = (Style)Application.Current.FindResource(typeof(Window)),
                Title = "发现与记录 · 阅视听",
                Width = Math.Min(975, SystemParameters.WorkArea.Width - 12),
                Height = Math.Min(730, SystemParameters.WorkArea.Height - 18),
                MinWidth = 660,
                MinHeight = 440,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false
            };
            var dock = new DockPanel
            {
                Margin = new Thickness(23, 17, 23, 16)
            };
            window.Content = dock;
            var title = Box();
            var kind = Combo(new[] { "自动识别", "书籍", "影视", "音乐" }, startKind ?? "自动识别");
            var score = Box();
            var impression = Box("", 55);
            var notes = Box("", 112);
            var attachments = new AttachmentEditor(window);
            var reflection = Field(JournalMedia.Reflection(startKind), notes);
            var date = Box();
            var lens = new Lens(window, online){EntryDraft=true};
            var form = new ComboBox();
            string activeKind = null;
            var lensCard = Card(lens, White, 13);
            var stageHint = Card(V(T("记录舞台音乐剧", 18, Ink, true), Gap(T("使用输入的剧名直接保存。演出版本、卡司和观看方式可写在手记里。", 13, Muted),0,7)), White, 13);
            var stageCreator = Box();
            var stageCreatorField = Field("主创 / 剧团（可留空）", stageCreator);
            stageCreatorField.Visibility = stageHint.Visibility = Visibility.Collapsed;
            bool stage() => Val(kind)=="影视" && Val(form)==WorkTypes.Musical;
            bool updatingType = false, manualType = false;
            void lookup(int delay = 650)
            {
                bool manual = stage();
                stageCreatorField.Visibility = stageHint.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
                lensCard.Visibility = lens.Visibility = manual ? Visibility.Collapsed : Visibility.Visible;
                if (manual) lens.Stop();
                else lens.Search(title.Text, Val(kind)=="自动识别" ? null : Val(kind), null, false, delay);
            }
            form.SelectionChanged += (o,e) =>
            {
                if (updatingType) return;
                manualType=Val(form)!=WorkTypes.Auto;
                var filter=Val(kind)=="音乐" && manualType ? Val(form) : null;
                var medium=Val(kind)=="影视" && manualType ? Val(form) : null;
                if (Val(form)==WorkTypes.Musical || lens.Visibility==Visibility.Collapsed)
                {
                    lens.MusicFilter=filter; lens.MediumFilter=medium;
                    lookup();
                    return;
                }
                if (filter==lens.MusicFilter && medium==lens.MediumFilter) return;
                lens.MusicFilter=filter;
                lens.MediumFilter=medium;
                if (Data.Filled(title.Text) && (lens.Picked==null || !lens.Accepts(lens.Picked)))
                    lens.Search(title.Text, Val(kind)=="自动识别" ? null : Val(kind), options:true);
            };
            void UpdateTypes(MatchItem m)
            {
                var k = m?.Kind ?? Val(kind);
                ((TextBlock)reflection.Children[0]).Text = JournalMedia.Reflection(k);
                System.Windows.Automation.AutomationProperties.SetName(notes, JournalMedia.Reflection(k));
                updatingType=true;
                if (k != activeKind || !manualType)
                {
                    if(k!=activeKind) lens.MusicFilter=lens.MediumFilter=null;
                    Forms.SetTypes(form,k,WorkTypes.FromMatch(m));
                    manualType=false;
                    activeKind=k;
                }
                updatingType=false;
                form.IsEnabled = Data.Kinds.Contains(k);
                form.ToolTip = WorkTypes.FromMatch(m) ?? "选择作品或类别后可指定细分类";
            }
            lens.MatchChanged += UpdateTypes;
            UpdateTypes(null);
            var intro = Gap(V(HeadingText("今天想记下哪部作品？", 26), Gap(T("输入作品名、编号或链接，也可以选择类别直接记录。纸质书可手动关联豆瓣版本。", 13, Muted), 0, 6)), 0, 0, 0, 16);
            DockPanel.SetDock(intro, Dock.Top);
            dock.Children.Add(intro);
            var search = Columns("*", "14", "110","12","140");
            At(search, Field("作品名称", title), 0);
            At(search, Field("类别", kind), 2);
            At(search, Field("细分类", form), 4);
            DockPanel.SetDock(search, Dock.Top);
            dock.Children.Add(search);
            var manualBook=Small("关联豆瓣版本…",()=>lens.ManualEdition(title));
            DockPanel.SetDock(manualBook,Dock.Top);dock.Children.Add(manualBook);
            void ShowBook()=>manualBook.Visibility=Val(kind)=="书籍"?Visibility.Visible:Visibility.Collapsed;
            ShowBook();kind.SelectionChanged+=(o,e)=>ShowBook();
            title.TextChanged += (o, e) => lookup();
            kind.SelectionChanged += (o, e) => { lens.MusicFilter=lens.MediumFilter=null; UpdateTypes(null); lookup(); };
            title.KeyDown += (o, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Enter)
                {
                    e.Handled = true;
                    lookup(0);
                }
            };
            var cancel = Btn("取消", () => window.Close());
            cancel.IsCancel = true;
            var saveBtn = Btn("保存到作品库", () =>
            {
                try
                {
                    Data.Check(Data.Filled(title.Text), "先写下作品名。");
                    var m = stage() ? null : lens.Picked;
                    var k = m == null ? Val(kind) : m.Kind;
                    Data.Check(m!=null || !Catalog.ReferenceInput(title.Text), "请先选择编号对应的作品，或把作品名称改成实际题名再保存。");
                    Data.Check(k != "自动识别", "请点选一个匹配版本；若要离线保存，从类别中选择书籍、影视或音乐即可。");
                    if(k=="书籍" && lens.ChoosingBook && !Confirm(window,"还没选定版本。只保存书名和手记，稍后再选封面？"))return;
                    var w = new Work
                    {
                        Title = m==null ? title.Text.Trim() : Catalog.ReferenceInput(title.Text) && Data.Filled(m.ChineseName) ? m.ChineseName : m.Name,
                        Kind = k,
                        Form = Val(form)==WorkTypes.Auto ? WorkTypes.FromMatch(m) : Val(form),
                        Creator = stage() ? stageCreator.Text.Trim() : m?.Who,
                        Date = date.Text.Trim(),
                        Score = string.IsNullOrWhiteSpace(score.Text) ? (decimal? )null : Data.Number(score.Text, "我的评分"),
                        Impression = impression.Text.Trim(),
                        Notes = notes.Text.Trim(),
                        RecordedAt = Experience.Now,
                        Attachments = attachments.Value(),
                        External = stage() || lens.Current == null ? null : Data.Copy(lens.Current)
                    };
                    Data.Check(m==null || !WorkTypes.ConflictingForms(k,w.Form,WorkTypes.FromMatch(m)), "所选版本与细分类不符，请换一个版本。");
                    Data.Validate(w);
                    save(w);
                    window.DialogResult = true;
                }
                catch (Exception ex)
                {
                    Warn(window, ex);
                }
            }, true);
            var foot = Ends(T("私人评分与感想只保存在本机。", 12, Muted), H(cancel, Gap(saveBtn, 8)));
            DockPanel.SetDock(foot, Dock.Bottom);
            dock.Children.Add(Gap(foot, 0, 10));
            var columns = Columns("1.04*", "13", "*");
            dock.Children.Add(columns);
            var personal = V(Eyebrow("MY NOTES    /    留下与你有关的记忆", Rust), Gap(T("我的手记", 21, Ink, true), 0, 3, 0, 12), Pair(Field("我的评分（0–10）", score), Field("体验时间（可留空）", date)), Field("一句话短评", impression), reflection, attachments);
            personal.Children.Insert(2, stageCreatorField);
            At(columns, Scroll(Card(personal, "#F1F1E6", 14)), 0);
            At(columns, Scroll(V(lensCard, stageHint)), 2);
            window.Loaded += (o, e) => title.Focus();
            window.Closed += (o, e) => lens.Stop();
            lens.Search("", startKind);
            title.Text = initial;
            window.ShowDialog();
        }
    }
}
