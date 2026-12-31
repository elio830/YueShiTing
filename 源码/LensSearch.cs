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
    partial class Lens
    {
        // A later directory can finish while the reader is typing in the first results.
        void RefreshCandidates(List<MatchItem> items,bool pending)
        {
            // Pending callbacks can contain the exact same local data. Keep live
            // controls, thumbnail requests and the local IMDb preview in that case.
            if(pending && renderedWave!=null && renderedWave.SequenceEqual(items))return;
            reader.Present(()=>{
                renderedWave=pending ? items.ToArray() : null;
                RenderCandidates(items,pending);
            },body.Children.Count>0);
        }

        MatchItem[] renderedWave;

        void RenderCandidates(List<MatchItem> items,bool pending)
        {
            bool focused=editionTerm?.IsKeyboardFocusWithin==true;
            int start=editionTerm?.SelectionStart??0, length=editionTerm?.SelectionLength??0;
            editionTerm=null;
            body.Children.Clear();
            Candidates(items,pending);
            var term=editionTerm;
            if(!focused || term==null)return;
            term.Loaded+=(o,e)=>{
                if(editionTerm!=term || !term.IsVisible)return;
                term.Focus();
                term.Select(start,length);
            };
        }

        // The final result from a slow source may be empty or trimmed to a small
        // top list. A valid, already displayed local row must remain selectable.
        // Use only the immutable local results of this very request. Never restore
        // partial network previews, past query terms or items filtered by medium.
        internal static List<MatchItem> KeepVisibleChoices(List<MatchItem> ranked,List<MatchItem> local,string title)
        {
            if(local.Count==0)return ranked;
            if(ranked.Count==0)return local.ToList();
            var result=ranked;
            foreach(var item in local.Take(8))
            {
                if(!Catalog.QueryExact(item,title) || result.Any(x=>Catalog.SameResult(x,item)))continue;
                if(ReferenceEquals(result,ranked))result=ranked.ToList();
                result.Add(item);
            }
            return result;
        }

        FrameworkElement matching;

        // Opening an unlinked personal record is not a search submission.
        internal void OfferMatch(Work work)
        {
            Stop();
            heading.Text="平台口碑";
            bool connected=online && !PublicOptions.Offline;
            status.Text=connected ? "未关联作品 · 确认关键词后再联网查找" : "未关联作品 · 仅查本地目录";
            var term=Name(Box(work.Title),"匹配公开作品的关键词");
            term.MaxLength=2048;
            term.ToolTip="可改用公开名称、ISBN 或作品详情页链接。修改这里不会更改手记标题。";
            var action=Btn(connected ? "联网查找" : "查本地目录",null,true);
            action.IsEnabled=Data.Filled(term.Text);
            term.TextChanged+=(s,e)=>{
                action.IsEnabled=Data.Filled(term.Text);
                if(Picked!=null)return;
                Stop();
                body.Children.Clear();
                Buttons();
                ChoosingBook=false;
                status.Text=connected ? "关键词已修改 · 提交后再联网" : "关键词已修改 · 仅查本地目录";
            };
            void Submit()
            {
                if(!action.IsEnabled)return;
                string words=term.Text.Trim();
                if(!Desk.ValidSearchLength(words))
                {
                    status.Text="可输入不超过160字的作品名、ISBN 或作品链接。";
                    return;
                }
                Search(words,work.Kind,options:true);
            }
            action.Click+=(s,e)=>Submit();
            term.KeyDown+=(s,e)=>{
                if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;Submit();}
            };
            body.Children.Clear();
            if(matching!=null)Children.Remove(matching);
            matching=Gap(Ends(term,Gap(action,8)),0,6,0,8);
            Children.Insert(Children.IndexOf(body),matching);
            body.Children.Add(Gap(T(connected ? "只用上面的关键词查找。选择对应版本后，才会关联平台资料。" :
                "可输入作品名、创作者或编号。选择对应版本后，才会关联目录资料。",12,Muted),0,9));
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
        internal void ManualEdition(string title, Action<string> applyTitle){
            var w=new Window{Title="关联豆瓣版本",Owner=owner,Width=510,Height=670,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var key=Catalog.ReferenceKey(title);
            var name=Box(key==null ? title : "");var url=Box(key!=null && key.StartsWith("/douban/book/") ?
                "https://book.douban.com/subject/"+key.Split('/').Last()+"/" : "");var author=Box();var press=Box();var year=Box();var isbn=Box();byte[] cover=null;
            var preview=new Image{Height=88,HorizontalAlignment=HorizontalAlignment.Left};
            var panel=V(T("按手中的纸书核对版次",21,Ink,true),T("只保存填写的资料，不读取网页。封面请选择有权使用的图片。",13,Muted),Field("书名",name),Field("豆瓣读书版本页链接（必填）",url),Field("作者",author),Field("出版社",press),Field("出版年",year),Field("ISBN",isbn));
            panel.Children.Add(Ends(Small("选择本地封面…",()=>{try{
                var file=new Microsoft.Win32.OpenFileDialog{Filter="封面图片|*.jpg;*.jpeg;*.png"};if(file.ShowDialog(w)!=true)return;
                Data.Check(new FileInfo(file.FileName).Length<=20*1024*1024,"封面不能超过 20 MiB。");
                var bytes=Pictures.Thumbnail(File.ReadAllBytes(file.FileName));Data.Check(bytes!=null,"请先缩小封面。");preview.Source=Pictures.Read(bytes);cover=bytes;
            }catch(Exception e){Warn(w,e);}}),preview));
            panel.Children.Add(Btn("使用这个版本",()=>{try{
                var m=ManualRecord(name.Text,url.Text,author.Text,press.Text,year.Text,isbn.Text);
                applyTitle(m.Name);
                UseManualRecord(m,cover);
                w.Close();
            }catch(Exception e){Warn(w,e);}},true));w.Content=Scroll(Gap(panel,20));w.ShowDialog();
        }


        public async void Search(string q, string k, string who = null, bool options = false, int debounce = 0, MatchItem seed = null)
        {
            var t = Next();
            if(matching!=null)matching.Visibility=Visibility.Visible;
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
                status.Text = "输入作品名，评分和评论会显示在这里。";
                return;
            }

            status.Text = reference!=null ? "正在按条目编号核对作品…" : k=="书籍" ? "正在查询图书目录，可先选已有版本…" : "正在按名称匹配作品…";
            var available = new List<MatchItem>();
            var connected=online && !PublicOptions.Offline;
            var trigger=submit=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            // Local lookups start after a short pause. The online gate starts at the
            // same time, so a slow cold index build does not add another full delay.
            int networkDelay=EntryDraft && query.Length>=3 ? Math.Min(460,debounce) : debounce;
            var gate=Task.WhenAny(trigger.Task,Task.Delay(networkDelay,t));
            if(connected)editionGate=gate;
            try
            {
                // The lens can be bound before Application.Run installs the WPF context.
                // Ensure every continuation updating controls is dispatched on the UI thread.
                if (!(SynchronizationContext.Current is System.Windows.Threading.DispatcherSynchronizationContext))
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                t.ThrowIfCancellationRequested();
                if (debounce > 0)
                    await Task.WhenAny(trigger.Task,Task.Delay(Math.Min(debounce,65),t));
                t.ThrowIfCancellationRequested();
                var title = query;
                var hint=editionHint;
                var report = new SearchReport { BookHint=hint };
                if(hint!=null && reference==null)
                {
                    // Do not make an identified edition wait for a cold title index.
                    available=FilterMusic(Catalog.VerifiedBookEditions(hint,title).ToList());
                    if(available.Count>0)
                    {
                        status.Text="本地出版资料 · 可先选择，正在核对其他版本…";
                        RefreshCandidates(available,true);
                    }
                }
                if(EntryDraft && reference==null && hint==null)
                {
                    var cached=await Task.Run(()=>Catalog.CachedTitle(title,k,t),t);
                    t.ThrowIfCancellationRequested();
                    var recent=FilterMusic(cached).Where(m=>m.Kind!="书籍" || Catalog.EditionCandidate(m)).ToList();
                    if(recent.Count!=0)
                    {
                        available=recent;
                        status.Text="本地缓存 · 可直接选择，正在核对其他条目…";
                        RefreshCandidates(recent,true);
                    }
                }
                var localTask=Task.Run(() => {
                    var hits=Catalog.LocalSearch(title,k,token:t);
                    if(connected)report.Seed(title,k,hits);
                    if(reference!=null || k!=null && k!="书籍")return hits;
                    return Catalog.WithCachedEditions(hits,title,hint,t);
                },t);
                var local=await localTask;
                t.ThrowIfCancellationRequested();
                local=FilterMusic(local);
                if(EntryDraft && local.Count==0 && available.Count>0 && reference==null)
                    local=available.Where(x=>Catalog.QueryExact(x,title)).ToList();
                available = local;
                if (connected && local.Count > 0)
                {
                    status.Text = "本地匹配 · 现在就可以选择";
                    RefreshCandidates(local,true);
                }
                if(connected)
                {
                    await gate;
                    t.ThrowIfCancellationRequested();
                    status.Text=local.Count>0 ? "本地匹配 · 可先选择，正在联网补查…" :
                        reference!=null ? "正在联网核对条目编号…" : "正在搜索在线目录…";
                }
                bool resultsDone = false;
                void ShowEarly(List<MatchItem> first,bool editionsOnly)
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (t.IsCancellationRequested || resultsDone || !Working) return;
                        var ready = FilterMusic(first);
                        if (ready.Count==0) return;
                        if(editionsOnly)
                        {
                            ready=Catalog.KeepEditionChoices(available,ready);
                            if(ready.SequenceEqual(available))return;
                        }
                        else if(reference==null)
                        {
                            ready=KeepVisibleChoices(ready,local,title);
                            if(k=="书籍")ready=Catalog.KeepEditionChoices(ready,available);
                        }
                        available = ready;
                        status.Text = "已有匹配，可先选择。正在核对其他目录…";
                        RefreshCandidates(ready,true);
                    }));
                }
                void ShowFirst(List<MatchItem> first)=>ShowEarly(first,false);
                Task<List<MatchItem>> openEditions=null;
                if(k=="书籍" && reference==null)
                {
                    report.FirstEditions=ShowFirst;
                    // An explicit work ID is already sufficient. Start this lookup
                    // alongside title search, after the same network/cancellation gate.
                    if(connected && Catalog.HasOpenWork(seed) && !Catalog.EditionCandidate(seed))
                        openEditions=Task.Run(()=>Catalog.ExtraEditions(local,seed,title,t,rows=>ShowEarly(rows,true)),t);
                }
                var list = connected ? await Task.Run(()=>Catalog.Search(title,k,t,ShowFirst,report),t) : local;
                if (t.IsCancellationRequested)
                    return;
                list = FilterMusic(list);
                if(connected && reference==null)
                    list=KeepVisibleChoices(list,local,title);
                if(reference==null && k=="书籍")
                {
                    list=Catalog.KeepEditionChoices(list,local);
                    if(connected && seed!=null && PublicOptions.Enabled("openlibrary.org") &&
                        (openEditions!=null || list.Any(Catalog.HasOpenWork)))
                    {
                        if(openEditions==null)
                        {
                            var hits=list;
                            openEditions=Task.Run(()=>Catalog.ExtraEditions(hits,seed,title,t,rows=>ShowEarly(rows,true)),t);
                        }
                        if(!openEditions.IsCompleted)
                        {
                            available=Catalog.KeepEditionChoices(list,available);
                            status.Text="正在核对 Open Library 出版版本…";
                            RefreshCandidates(available,true);
                        }
                        var expanded=await openEditions;
                        t.ThrowIfCancellationRequested();
                        list=Catalog.KeepEditionChoices(list,FilterMusic(expanded));
                    }
                }
                resultsDone=true;
                if(reference==null && seed!=null && Accepts(seed)){ if(!list.Any(m=>m.Key==seed.Key))list.Add(seed);
                    list=list.OrderByDescending(m=>!Catalog.DirectoryOnly(m) && m.Who!=null && Catalog.CreatorKeys(m.Who).Intersect(Catalog.CreatorKeys(who)).Any()).ToList(); }
                var best = options || reference!=null || reader.Reading && body.Children.Count>0 ? null : Catalog.Auto(list, query, who);
                if(best?.Kind=="书籍")best=null;
                if (best != null)
                {
                    Select(best);
                    return;
                }

                Working = false;
                status.Text = list.Count == 0 ? "还没找到匹配。可加上作者、年份或改用原名再搜。" :
                    list.All(m=>Catalog.SearchRank(title,m)==1) ? "找到几个近似名称，请核对作品和创作者后选择。" : "点选你体验的版本，评分和评论会自动展开。";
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
                if(!connected)status.Text="本地检索 · "+status.Text;
                else
                {
                    status.Text=LookupSummary.Brief(report)+" · "+status.Text;
                    status.ToolTip=LookupSummary.Detail(report);
                }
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
                status.Text = (available.Count>0 ? "已保留可用条目，补查未完成。" : "暂未匹配。")+
                    (Catalog.SearchIssue(ex)??"请稍后重试。");
                SearchAgain(seed);
            }
        }

        // A title match is only a suggestion. Display a local score on its own
        // row without selecting, writing a snapshot or making a network request.
        async Task PreviewImdb(Panel info, string id, CancellationToken token)
        {
            try
            {
                var rows=await Task.Run(()=>Catalog.ImdbMany(new[]{id},token),token);
                if(token.IsCancellationRequested || !rows.TryGetValue(id,out var rating))return;
                info.Children.Add(Gap(T("IMDb "+Data.F(rating.Value)+"/10  ·  本机数据 "+rating.Date,12,Green,true),0,3));
            }
            catch(OperationCanceledException) { }
            catch(Exception ex) { System.Diagnostics.Trace.TraceWarning("IMDb 预览 "+ex.GetType().Name); }
        }

        void Candidates(IEnumerable<MatchItem> list,bool pending=false)
        {
            ChoosingBook=false;
            var target=body;
            if(kind=="书籍")list=ShowCollections(list).ToList();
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
            // The full list is presented after ranking. Avoid repeatedly building dozens
            // of controls and launching translation requests for transient suggestions.
            if(pending && !ChoosingBook)list=list.Take(8);
            bool preview=EntryDraft && (pending || !online || PublicOptions.Offline) && active!=null;
            foreach (var m in list)
            {
                var b = Btn(m.Name, () => Select(m));
                b.Tag=m;
                b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                b.Background = B(White);
                b.BorderBrush = B(Line);
                b.BorderThickness = new Thickness(1);
                bool directory=Catalog.DirectoryOnly(m);
                if (pending && directory)
                {
                    if(!EntryDraft) b.IsEnabled=false;
                    b.ToolTip=EntryDraft ? "仅记录这条本地目录信息，稍后仍可更换版本。" : "正在补查平台条目，查询结束后也可选择本地目录。";
                }
                string source=(Catalog.SearchRank(query,m)==1?"近似名称 · 请核对  /  ":"")+Catalog.SourceLabel(m);
                var info=V(ChineseTitles.Label(Pick.From(m), online && !pending, 15, Ink),
                    T(string.Join(" · ", new[]{m.Line, source}.Where(Data.Filled)), 12, Muted));
                b.Content=Ends(info,T(directory && EntryDraft ? "选目录  ›" : "选择  ›",12,Rust,true));
                target.Children.Add(Gap(b, 0, 0, 0, 5));
                if(preview && m.Kind=="影视" && Data.Filled(m.Imdb) && Catalog.QueryExact(m,query))
                {
                    preview=false;
                    _=PreviewImdb(info,m.Imdb,active.Token);
                }
                if(online && Catalog.HasOpenWork(m) && PublicOptions.Enabled("openlibrary.org"))target.Children.Add(Gap(Small("查看出版版本与封面",()=>EditionPage(m,0)),0,0,0,9));
            }
        }
    }
}
