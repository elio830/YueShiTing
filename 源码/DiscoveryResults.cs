using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static Journal.UI;

namespace Journal
{
    partial class Desk
    {
        Dictionary<string, Rating> Scores(Pick x)
        {
            var k = PickKey(x);
            Dictionary<string, Rating> a;
            if (!ratings.TryGetValue(k, out a))
            {
                a = new Dictionary<string, Rating>();
                ratings[k] = a;
                var preview = new Snapshot { Item = x.Item ?? Catalog.ChartItem(x) ?? new MatchItem { Key = "", Kind = x.Kind, Imdb = x.Imdb, Douban = Catalog.DbPage(new MatchItem { Kind = x.Kind }, x.Url) } };
                Catalog.AddChartScores(preview);
                if (x.Initial != null) Catalog.MergeScore(preview, x.Initial);
                var old = Experienced(x)?.External;
                if (old != null)
                    foreach (var r in old.Scores)
                        Catalog.MergeScore(preview, r);
                foreach (var r in preview.Scores) a[r.Site] = r;
                var m = x.Item;
                if(Catalog.CommunityScore(m) is Rating community &&
                    (!a.TryGetValue("NeoDB",out var prior) || string.CompareOrdinal(community.Date,prior.Date)>0))
                    a["NeoDB"]=community;
            }

            return a;
        }

        static string RateText(Rating r) => r.Site=="烂番茄 · 好评率"?r.Site+" "+Catalog.DisplayRating(r):r.Site + (Data.Filled(r.Edition)?"（"+r.Edition+"）":"") + " " + (r.Scale == 10 ? r.Value.ToString("0.0###", System.Globalization.CultureInfo.InvariantCulture) : Data.F(r.Value)) + "/" + Data.F(r.Scale) + (r.Votes.HasValue ? "（" + r.Votes.Value.ToString("N0") + "人）" : "") + (Catalog.ArchiveLabel(r) is string label ? "（" + label + " " + r.Date + "）" : "");
        async Task Quick(Pick x, CancellationToken t, Func<Pick,Task<MatchItem>> resolve)
        {
            var key = PickKey(x);
            if (previewsDone.Contains(key))
                return;
            MatchItem m;
            if (!matched.TryGetValue(key, out m))
                try
                {
                    m = await resolve(x);
                }
                catch
                {
                    t.ThrowIfCancellationRequested();
                    if (x.Kind != "书籍")
                        throw;
                }

            t.ThrowIfCancellationRequested();
            if (m != null)
            {
                matched[key] = m;
                ChineseTitles.FromMatch(x, m);
                var a = Scores(x);
                if(Catalog.CommunityScore(m) is Rating community &&
                    (!a.TryGetValue("NeoDB",out var prior) || string.CompareOrdinal(community.Date,prior.Date)>0))
                    a["NeoDB"]=community;
            }

            var rates = await Catalog.QuickRates(x, m, t);
            t.ThrowIfCancellationRequested();
            foreach (var r in rates)
                Scores(x)[r.Site] = r;
            if (!Data.Filled(x.Imdb) && Data.Filled(m?.Imdb) && !Scores(x).ContainsKey("IMDb"))
            {
                var ids = await Catalog.ImdbMany(new[] { m.Imdb }, t);
                t.ThrowIfCancellationRequested();
                Rating r;
                if (ids.TryGetValue(m.Imdb, out r))
                    Scores(x)["IMDb"] = r;
            }

            previewsDone.Add(key);
        }

        // In-memory only. Returning from a creator must not repeat a submitted search.
        internal sealed class ResultPosition
        {
            public string Filter, Draft, Kind, Music, Sort, Status, Anchor;
            public bool Hide;
            public int Page;
            public double Offset;
        }

        internal void RowsPage(string title, string sub, List<Pick> all, Action back, int tab, Selection set = null, CreatorHit creator=null, string searchTerm=null, CreatorHit creatorHint=null, Func<CancellationToken,Action<List<MatchItem>>,Task<List<MatchItem>>> searchRefresh=null, SearchReport searchReport=null, string searchCategory=null, ResultPosition position=null, DockPanel preparedPage=null, Button profileButton=null)
        {
            bool canFetch = online && !PublicOptions.Offline && creator?.LocalOnly!=true;
            bool awaiting = searchRefresh!=null || creator!=null && canFetch;
            bool updating = false;
            var category = searchCategory=="全部" ? null : searchCategory ?? (searchKind=="全部" ? null : searchKind);
            var originalCredits = creator==null ? null : all.ToList();
            var p = preparedPage ?? DiscoverFrame(title, sub, tab);
            var t = discoveryJobs.Token;
            var listBack = Small(back==BackToTrailList ? "‹  返回足迹明细" : "‹  返回", back);
            var top = Wrap(listBack);
            var lucky=tab==2 ? Small("随机挑一部",null):null;
            var priority=tab==2?new CheckBox{Content="只看优先",VerticalAlignment=VerticalAlignment.Center}:null;
            List<Pick> options=null;
            if(lucky!=null)
            {
                lucky.ToolTip="在当前筛选结果中随机定位一部作品。";
                top.Children.Add(Gap(lucky,6));
                top.Children.Add(Gap(priority,11));
            }
            if (creator!=null)
            {
                bool typed = Data.Filled(searchText) && !Catalog.ReferenceInput(searchText) && Catalog.PersonRank(new SearchText(Catalog.PersonQuery(searchText)),creator)>0;
                var name = typed ? searchText : creator.Name;
                if (!creator.LocalOnly) top.Children.Add(Small("其他同名候选",()=>FindResults(name,"创作者",creator.Kind,true,back==BackToTrailList ? back : null)));
                if (typed)
                    top.Children.Add(Gap(LimitedAction(Small("按作品名搜「"+name+"」",()=>RunSearch(name,"作品",creator.Kind))),6));
            }
            TextBox edit = null;
            Button openPerson = null;
            if (searchTerm!=null)
            {
                bool byId = Catalog.TryCreatorReference(searchTerm,out _,out _);
                if (byId || !Catalog.ReferenceInput(searchTerm))
                {
                    openPerson = LimitedAction(Small(byId ? "按创作者编号查" : creatorHint==null ? "按创作者搜「"+searchTerm+"」" : "查看创作者："+Catalog.CreatorLabel(creatorHint),null));
                    top.Children.Add(Gap(openPerson, 6, 0));
                }
                edit = Name(Box(position?.Draft ?? (Catalog.ReferenceKey(searchTerm)=="" ? "" : searchTerm)),"编辑作品搜索关键词");
                edit.Width = 144;
                edit.ToolTip = "修改关键词，按回车重新查找。";
                void Rerun()
                {
                    var entered=edit.Text.Trim();
                    if(!ValidSearchLength(entered)) { Notify("请输入 1–160 个字。"); return; }
                    searchText=entered;
                    RunSearch(entered,"作品",category);
                }
                edit.KeyDown+=(o,e)=>{ if(e.Key==Key.Enter){e.Handled=true;Rerun();} };
                top.Children.Add(Gap(H(edit,Gap(Small("搜新关键词",Rerun),6)),4));
            }
            if (set != null)
            {
                top.Children.Add(Gap(Btn("批量收藏打分", () =>
                {
                    var receipt = BatchRate(set);
                    if (receipt != null)
                    {
                        kind = set.Kind;
                        typeFilter = WorkTypes.All;
                        term = "";
                        order = 0;
                        ShowHome();
                        Notify(receipt);
                        StartChartQueue();
                    }
                }, true), 0, 2, 7));
                if(Shelves.Imported.Contains(set))top.Children.Add(Gap(Small("管理个人榜单",()=>ManageChart(set)),0,2,7));
                if(set.Url!="https://github.com/elio830/YueShiTing#personal")top.Children.Add(Gap(Small("查看原始出处 ↗", () => Browse(this, set.Url)), 0, 2, 7));
                if (Data.Link(set.ArchiveUrl))
                    top.Children.Add(Gap(Small("查看收录版本 ↗", () => Browse(this, set.ArchiveUrl)), 0, 2, 7));
                if (set.Id != "lumet")
                {
                    Button save = null;
                    save = Small(lib.Favorites.Contains(set.Id) ? "已收藏整单" : "收藏整单", () =>
                    {
                        try
                        {
                            ToggleFavorite(set);
                            save.Content = lib.Favorites.Contains(set.Id) ? "已收藏整单" : "收藏整单";
                        }
                        catch (Exception ex)
                        {
                            Warn(this, ex);
                        }
                    });
                    top.Children.Add(save);
                }

                if (set.Id == "olweekly" && canFetch)
                {
                    Button refresh = null;
                    refresh = Small("刷新周榜", null);
                    top.Children.Add(refresh);
                    async void update()
                    {
                        refresh.IsEnabled = false;
                        refresh.Content = "读取周榜…";
                        try
                        {
                            var newer = await Catalog.WeeklyBooks(t);
                            if (t.IsCancellationRequested)
                                return;
                            if (page.Content != p) { refresh.IsEnabled = true; refresh.Content = "刷新周榜"; return; }
                            set.Rows = newer;
                            set.Rule = "按来源本周趋势原序，非读者评分榜。联网读取：" + Data.Today + "。";
                            refreshed.Add(set.Id);
                            OpenList(set);
                        }
                        catch
                        {
                            if (!t.IsCancellationRequested)
                            {
                                refresh.IsEnabled = true;
                                refresh.Content = "暂不可用 · 重试";
                            }
                        }
                    }

                    refresh.Click += (o, e) => update();
                    if (!refreshed.Contains(set.Id))
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (!t.IsCancellationRequested)
                                update();
                        }));
                }
            }

            DockTop(p, top);
            var within = Name(Box(position?.Filter ?? ""), "榜内搜索");
            if(tab==2)
            {
                Name(within,"搜索待体验与备注");
                within.MaxLength=160;
                var field=DirectoryInput(within,"搜待体验、创作者或备注");
                field.Width=234;
                top.Children.Add(Gap(field,12));
                p.Tag=within;
            }
            Button beyond=null;
            if (set != null)
            {
                within.Width = 210;
                beyond=Small("搜榜外作品",null);
                beyond.ToolTip="用当前关键词搜索同类作品和其他版本（Ctrl+Enter），返回时保留榜内筛选";
                beyond.IsEnabled=ValidSearchLength(within.Text.Trim());
                within.TextChanged+=(o,e)=>beyond.IsEnabled=ValidSearchLength(within.Text.Trim());
                DockTop(p, Wrap(T("榜内搜索 · 作品名或创作者", 12, Muted), within,Gap(beyond,6)));
            }
            var hide = new CheckBox
            {
                Content = "隐藏已体验",
                VerticalAlignment = VerticalAlignment.Center
            };
            var kindBox = Combo(new[] { "全部类别", "影视", "书籍", "音乐" });
            bool artistDirectory=creator?.Kind=="音乐";
            var musicForm = Combo(artistDirectory ? new[] { "全部音乐类型", "专辑", "单曲", "单曲发行", "EP" } :
                new[] { "全部音乐类型", "单曲", "专辑", "EP" });
            string listForm(Pick x) => artistDirectory && x.Track &&
                (x.Url?.StartsWith("https://musicbrainz.org/release-group/", StringComparison.Ordinal)==true ||
                 x.Item?.Key?.StartsWith("/apple/", StringComparison.Ordinal)==true) ?
                "单曲发行" : WorkTypes.Normalize(x.Kind,x.Form);
            bool HasMedium(string medium) => creator?.Kind == medium || searchTerm != null && category == medium ||
                all.Any(x => x.Kind == medium);
            musicForm.Visibility = tab==0 && set==null && HasMedium("音乐") ? Visibility.Visible : Visibility.Collapsed;
            kindBox.Visibility=creator==null && (searchTerm==null || category==null) ? Visibility.Visible : Visibility.Collapsed;
            var findSongs=Small("联网补查歌曲",null);
            var sites = new List<string>
            {
                searchTerm!=null ? "相关度优先" : tab==2?"优先在前":creator==null ? "原单顺序" :
                    creator.Kind=="影视" && all.Any(r=>r.Initial!=null) ? "榜单收录优先" : "目录顺序"
            };
            if (HasMedium("影视"))
                sites.Add("IMDb");
            sites.Add("豆瓣");
            sites.Add("NeoDB");
            if (HasMedium("书籍"))
                sites.Add("Open Library");
            if (HasMedium("音乐"))
                sites.Add("Pitchfork");
            if(creator!=null || searchTerm!=null)sites.InsertRange(1,new[]{"年份从早到晚","年份从晚到早"});
            var sorts = new System.Collections.ObjectModel.ObservableCollection<string>(sites);
            var orderBy = Name(new ComboBox { ItemsSource = sorts, SelectedIndex = 0 }, "作品排序");
            void SyncSearchOptions()
            {
                // An initially empty local search can gain its first album or
                // book after a provider replies. Keep the current sort selected.
                if (searchTerm == null) return;
                if (!sorts.Contains("IMDb") && HasMedium("影视")) sorts.Add("IMDb");
                if (!sorts.Contains("Open Library") && HasMedium("书籍")) sorts.Add("Open Library");
                if (HasMedium("音乐"))
                {
                    if (!sorts.Contains("Pitchfork")) sorts.Add("Pitchfork");
                    if (tab == 0 && set == null) musicForm.Visibility = Visibility.Visible;
                }
            }
            bool ByYear()=>Val(orderBy)=="年份从早到晚" || Val(orderBy)=="年份从晚到早";
            var fetch = Small("补查整单评分", null);
            if (creator!=null || !canFetch) fetch.Visibility=Visibility.Collapsed;
            if (set!=null || searchTerm!=null || creator!=null) p.Tag = within;
            var filters = Wrap(Gap(hide,0,0,7), kindBox, musicForm, H(Gap(T("排序",12,Muted),0,0,5),orderBy),fetch);
            if (searchTerm!=null || creator!=null)
            {
                Name(within, creator!=null?"在作品中查找":"筛选搜索结果");
                string hint = creator==null ? "筛选作品、署名、年份" :
                    creator.Kind=="书籍" ? "书名、译者、年份" : creator.Kind=="音乐" ? "歌曲、专辑、年份" : "片名、年份";
                var field = DirectoryInput(within,hint);
                within.ToolTip = "用空格组合标题、署名、年份、专辑或出版信息。Esc 清空。";
                field.Width = 163;
                filters.Children.Insert(0,Gap(field,0,2,12,2));
                if (artistDirectory && canFetch) top.Children.Add(findSongs);
            }
            DockTop(p, Gap(filters, 0, 6, 0, 3));
            var summary = T("", 12, Muted);
            summary.ToolTip = "未取得平台评分的作品仍可查看、收藏或记录。Ctrl+PageUp / PageDown 翻页。";
            var prog = T("", 12, Rust);
            prog.Visibility = Visibility.Collapsed;
            var prev = Small("上一页", null);
            var next = Small("下一页", null);
            var jump = Name(new ComboBox { FontSize=12, MaxDropDownHeight=210 },"跳转到页");
            jump.ToolTip = "选择页码";
            var sourceStatus = T("",12,Muted);
            sourceStatus.MaxHeight = 38;
            sourceStatus.TextTrimming = TextTrimming.CharacterEllipsis;
            sourceStatus.SetBinding(ToolTipProperty,new System.Windows.Data.Binding("Text"){Source=sourceStatus});
            var pager = H(prev,Gap(jump,6),Gap(next,6));

            sourceStatus.Visibility = canFetch && (creator!=null || searchRefresh!=null) ? Visibility.Visible : Visibility.Collapsed;
            var box = V();
            var sc = Scroll(box);
            var reading=new ReadingGuard(sc);
            DockTop(p, Gap(Ends(V(summary,sourceStatus,prog), H(reading.Reveal,pager)),0,3,0,7));
            p.Children.Add(sc);
            var cards=new System.Windows.Controls.Primitives.UniformGrid {Columns=p.ActualWidth>=760 ? 2 : 1,HorizontalAlignment=HorizontalAlignment.Stretch};
            if(creator!=null) sc.SizeChanged+=(o,e)=>cards.Columns=e.NewSize.Width>=760 ? 2 : 1;
            const int size = 8;
            int num = position?.Page ?? 0;
            double? creatorOffset = creator==null ? null : position?.Offset;
            if (creator!=null && profileButton!=null)
                profileButton.Click += (o,e)=>OpenCreatorProfile(creator,all,back,new ResultPosition {
                    Filter=within.Text, Kind=Val(kindBox), Music=Val(musicForm), Sort=Val(orderBy),
                    Hide=hide.IsChecked==true, Page=num, Offset=sc.VerticalOffset
                });
            if (position!=null)
            {
                kindBox.SelectedItem=position.Kind;
                musicForm.SelectedItem=position.Music;
                if (orderBy.Items.Contains(position.Sort)) orderBy.SelectedItem=position.Sort;
                hide.IsChecked=position.Hide;
                sourceStatus.Text=position.Status;
                if (Data.Filled(position.Status)) sourceStatus.Visibility=Visibility.Visible;
            }
            if(beyond!=null)
            {
                void SearchOutside()
                {
                    var input=within.Text.Trim();
                    if(!ValidSearchLength(input))return;
                    var state=new ResultPosition{ Filter=within.Text, Kind=Val(kindBox), Music=Val(musicForm),
                        Sort=Val(orderBy), Hide=hide.IsChecked==true, Page=num, Offset=sc.VerticalOffset };
                    string previousText=searchText, previousMode=searchMode, previousKind=searchKind;
                    string medium=Data.Kinds.Contains(state.Kind) ? state.Kind :
                        Data.Kinds.Contains(set.Kind) ? set.Kind : null;
                    searchText=input; searchMode="作品"; searchKind=medium ?? "全部";
                    FindResults(input,"作品",medium,false,()=>{
                        searchText=previousText; searchMode=previousMode; searchKind=previousKind;
                        RowsPage(title,sub,all,back,tab,set,position:state);
                    });
                }
                beyond.Click+=(o,e)=>SearchOutside();
                within.PreviewKeyDown+=(o,e)=>{
                    if(e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.Control && beyond.IsEnabled)
                    { e.Handled=true; SearchOutside(); }
                };
            }
            void Explore(string name, string medium, double offset, Pick row=null)
            {
                if (!ValidSearchLength(name)) { Notify("请输入 1–160 个字。"); return; }
                var previous = new ResultPosition {
                    Filter=within.Text, Draft=edit.Text, Kind=Val(kindBox), Music=Val(musicForm), Sort=Val(orderBy),
                    Hide=hide.IsChecked==true, Page=num, Offset=offset, Anchor=row==null ? null : PickKey(row),
                    Status=awaiting ? "已保留离开前找到的作品，可在关键词框按回车重新搜索。" : sourceStatus.Text
                };
                string query=searchText, mode=searchMode, scope=searchKind;
                void Resume()
                {
                    searchText=query; searchMode=mode; searchKind=scope;
                    RowsPage(title,sub,all,back,tab,searchTerm:searchTerm,creatorHint:creatorHint,
                        searchCategory:category ?? "全部",position:previous);
                }
                searchText=name; searchMode="创作者"; searchKind=medium ?? "全部";
                if (row==null && creatorHint!=null) CreatorPage(creatorHint,Resume);
                else FindResults(name,"创作者",medium,false,Resume);
            }
            if (openPerson!=null) openPerson.Click+=(o,e)=>Explore(searchTerm,category,sc.VerticalOffset);
            bool bulk = false;
            var busy = new HashSet<string>();
            var active = new SemaphoreSlim(2, 2);
            var visible = new Dictionary<Pick, TextBlock>();
            var titles = new Dictionary<Pick, TextBlock>();
            var rowButtons = new Dictionary<Pick, Button>();
            var artwork=new Dictionary<string,Task<System.Windows.Media.ImageSource>>();
            var artSlots=new SemaphoreSlim(3);
            // An online batch may replace a visible row with a new object for the same edition.
            Pick CurrentRow(Pick x)
            {
                if (visible.ContainsKey(x)) return x;
                var key=PickKey(x);
                return visible.Keys.FirstOrDefault(r=>PickKey(r)==key);
            }
            // The poster and score on one card must use the very same provider match.
            var resolving=new Dictionary<string,Task<MatchItem>>();
            Task<MatchItem> resolve(Pick x){
                var key=PickKey(x);
                if(matched.TryGetValue(key,out var saved))return Task.FromResult(saved);
                if(!resolving.TryGetValue(key,out var task) || task.IsFaulted || task.IsCanceled)
                    resolving[key]=task=Catalog.ResolvePick(x,t);
                return task;
            }
            async Task<System.Windows.Media.ImageSource> picture(Pick x)
            {
                try
                {
                    await artSlots.WaitAsync(t);
                    try
                    {
                        if (CurrentRow(x)==null) return null;
                        MatchItem resolved=null;
                        if(x.Kind=="影视" && !Catalog.UsablePoster(x.Item?.Pic))resolved=await resolve(x);
                        var bytes = await Catalog.DirectoryArtwork(x,t,resolved);
                        if (bytes != null && !t.IsCancellationRequested) directoryCovers[PickKey(x)] = bytes;
                        return Pictures.Safe(bytes);
                    }
                    finally { artSlots.Release(); }
                }
                catch { return null; }
            }
            async void showArt(Pick x, Image image, TextBlock hint)
            {
                var key=PickKey(x);
                if(!directoryCovers.TryGetValue(key,out var prior))prior=Experienced(x)?.External?.Thumbnail ?? Catalog.CachedPoster(x);
                if(Pictures.Safe(prior) is System.Windows.Media.ImageSource cached){image.Source=cached;return;}
                if(!canFetch) return;
                if(x.Kind=="影视" && !PublicOptions.Enabled("neodb.social") && !Catalog.UsablePoster(x.Item?.Pic)){
                    hint.Text="来源已关";hint.ToolTip="可在资料来源与关于开启 NeoDB";return;
                }
                hint.Text="加载中…";
                var k=key+"|"+x.Item?.Pic;
                if(!artwork.TryGetValue(k,out var task)) artwork[k]=task=picture(x);
                var src=await task;
                if (!visible.ContainsKey(x))
                {
                    if (src==null && artwork.TryGetValue(k,out var old) && old==task) artwork.Remove(k);
                    return;
                }
                if(t.IsCancellationRequested)return;
                if(src==null){
                    hint.Text="暂无封面";
                    if(x.Kind=="影视")hint.ToolTip="未取得匹配海报，可点刷新导演目录重试";
                    return;
                }
                hint.Text="";
                image.Source=src;
            }
            Action draw = null;
            bool pendingDraw = false;
            string anchor = position?.Anchor;
            Button firstRow = null;
            void RestoreList(Pick pick, double offset)
            {
                if (t.IsCancellationRequested) return;
                page.Content = p;
                anchor = PickKey(pick);
                draw();
                p.UpdateLayout();
                if (CurrentRow(pick) is Pick current && rowButtons.TryGetValue(current,out var row)) row.Focus();
                else if (prev.IsEnabled) prev.Focus();
                else listBack.Focus();
                sc.ScrollToVerticalOffset(offset);
            }
            var failedPreviews=new HashSet<string>();
            Func<Pick, string> rateLine = x =>
            {
                var rs = Scores(x).Values.OrderBy(r => r.Site == "豆瓣" ? 0 : r.Site == "IMDb" ? 1 : 2).Select(RateText).ToArray();
                if(rs.Length==0 && failedPreviews.Contains(PickKey(x)))return "评分暂不可用，可点开作品重试";
                if(searchTerm!=null && !canFetch && rs.Length==0) return "";
                if(creator!=null) return Catalog.ProjectStatus(x) ?? string.Join("    ·    ",Scores(x).Values
                    .OrderBy(r=>r.Site=="豆瓣"?0:r.Site=="IMDb"?1:2).Take(2).Select(r=>r.Site+" "+Data.F(r.Value)+"/"+Data.F(r.Scale)+(Catalog.ArchiveLabel(r)!=null ? " 快照" : "")));
                if (rs.Length > 0)
                {
                    var wanted = x.Kind == "影视" ? new[]
                    {
                        "IMDb",
                        "豆瓣"
                    }

                    : x.Kind == "书籍" ? new[]
                    {
                        "豆瓣",
                        "Open Library"
                    }

                    : x.Track ? new[]
                    {
                        "豆瓣"
                    }

                    : new[]
                    {
                        "豆瓣",
                        "Pitchfork"
                    };
                    return string.Join("   ·   ", rs.Concat(wanted.Where(site => !Scores(x).ContainsKey(site)).Select(site => site + " —")));
                }

                return canFetch && !previewsDone.Contains(PickKey(x)) ? "等待核对平台评分…" : "暂无可核验评分";
            };
            // Auto previews share a rate-limited catalog with the chooser.
            // Yield to the selected book. Leaving the list must not enqueue all
            // eight visible rows ahead of it. Explicit batch jobs keep their own token.
            CancellationTokenSource previews=null;
            void PauseListRatings()
            {
                var prior=previews;
                previews=null;
                if(prior!=null){prior.Cancel();prior.Dispose();}
            }
            async Task AutoRate(Pick item)
            {
                if(!canFetch || t.IsCancellationRequested || page.Content!=p)return;
                if(previews==null)previews=CancellationTokenSource.CreateLinkedTokenSource(t);
                var token=previews.Token;
                try
                {
                    await Task.Delay(450,token);
                    if(!token.IsCancellationRequested && page.Content==p && !bulk && CurrentRow(item)!=null)
                        await load(item,token);
                }
                catch(OperationCanceledException) when(token.IsCancellationRequested){}
            }
            p.Unloaded+=(o,e)=>PauseListRatings();
            p.Loaded+=(o,e)=>{
                if(previews==null && !bulk && !t.IsCancellationRequested)
                    foreach(var item in visible.Keys.ToList())
                        if(!previewsDone.Contains(PickKey(item))) _=AutoRate(item);
            };
            async Task load(Pick x,CancellationToken request)
            {
                var key = PickKey(x);
                if (!canFetch || Catalog.ProjectStatus(x)!=null || previewsDone.Contains(key) || !busy.Add(key))
                    return;
                try
                {
                    await active.WaitAsync(request);
                    try
                    {
                        if (!bulk && (CurrentRow(x)==null || page.Content!=p)) return;
                        await Quick(x, request, resolve);
                        failedPreviews.Remove(key);
                        await Task.Delay(280, request);
                    }
                    finally
                    {
                        active.Release();
                    }
                }
                catch { if(!request.IsCancellationRequested)failedPreviews.Add(key); }
                finally
                {
                    busy.Remove(key);
                    if (!request.IsCancellationRequested && CurrentRow(x) is Pick current)
                    {
                        visible[current].Text = rateLine(x);
                        visible[current].Visibility = Data.Filled(visible[current].Text)?Visibility.Visible:Visibility.Collapsed;
                        visible[current].Foreground = B(Scores(x).Count>0?Rust:Muted);
                        visible[current].ToolTip=string.Join("\n",Scores(x).Values.Select(RateText));
                        var known = ChineseTitles.Known(current);
                        if (known != null)
                            titles[current].Text = known;
                    }

                    if (!request.IsCancellationRequested && !bulk && !ByYear() && orderBy.SelectedIndex > 0 && !pendingDraw && previewsDone.Contains(key))
                    {
                        pendingDraw = true;
                        _ = Dispatcher.BeginInvoke(new Action(() =>
                        {
                            pendingDraw = false;
                            if (!request.IsCancellationRequested)
                                DrawWhenReady();
                        }));
                    }
                }
            }

            // Background changes may update the backing data and metadata immediately.
            // Explicit pagination, sorting and filtering always use the newest data.
            void DrawWhenReady()
            {
                if(!t.IsCancellationRequested)reading.Present(draw,box.IsEnabled && rowButtons.Count!=0);
            }
            var original = all;
            var directoryText = new CandidateFilter();
            void ReplaceCandidates(IEnumerable<Pick> items)
            {
                directoryText.Invalidate();
                all.Clear();
                all.AddRange(items);
                SyncSearchOptions();
            }
            Func<List<Pick>> filtered = () =>
            {
                var term = CandidateFilter.Inline(original.Count) ? new SearchText(within.Text) : null;
                // RowsPage receives the same Pick objects as the wishlist snapshot.
                // Use a set here instead of doing a full identity scan for each row.
                var wishes=tab==2 ? new HashSet<Pick>(lib.Wishes):null;
                var noteQuery=wishes!=null && lib.Plans.Count>0 && Data.Filled(within.Text) ? term??new SearchText(within.Text):null;
                return original.Where(x => (wishes==null || wishes.Contains(x) && (priority.IsChecked!=true || lib.Plan(x)?.First==true)) && (hide.IsChecked!=true || Experienced(x)==null)
                    && (Val(kindBox) == "全部类别" || x.Kind == Val(kindBox))
                    && (musicForm.SelectedIndex<=0 || listForm(x)==Val(musicForm))
                    && (noteQuery!=null && Data.Filled(lib.Plan(x)?.Reason) && noteQuery.Matches(lib.Plan(x).Reason) ||
                        (term == null ? directoryText.Contains(x) : term.Key.Length==0 || term.Matches(new[]{x.Title,x.Local,ChineseTitles.SearchName(x),x.By,x.Year,x.Item?.Original,x.Item?.ChineseName,
                        x.Item?.CollectionName,x.Item?.Publisher,x.Item?.Translator,x.Item?.Isbn}.Concat(Catalog.WorkAliases(x)).ToArray())
                        || Catalog.PickSearchRank(term,x)>0))).ToList();
            };
            draw = () =>
            {
                if (t.IsCancellationRequested)
                    return;
                reading.Reset();
                if (!directoryText.Ready(original, within.Text, t, DrawWhenReady, () =>
                    { summary.Text = "筛选未完成，可清空关键词重试。"; }))
                {
                    summary.Visibility = Visibility.Visible;
                    summary.Text = "正在筛选目录…";
                    fetch.IsEnabled = prev.IsEnabled = next.IsEnabled = jump.IsEnabled = box.IsEnabled = false;
                    firstRow = null;
                    if(lucky!=null)lucky.IsEnabled=false;
                    return;
                }
                jump.IsEnabled = box.IsEnabled = true;
                box.Children.Clear();
                cards.Children.Clear();
                firstRow=null;
                rowButtons.Clear();
                visible.Clear();
                titles.Clear();
                var f = filtered();
                findSongs.Visibility=Data.Filled(within.Text) && !Catalog.ReferenceInput(within.Text) ? Visibility.Visible : Visibility.Collapsed;
                string site = Val(orderBy);
                if(ByYear())f=f.OrderBy(x=>int.TryParse(x.Year,out var y)?(site=="年份从早到晚"?y:-y):int.MaxValue).ToList();
                else if (orderBy.SelectedIndex > 0)
                    f = f.OrderByDescending(x => Scores(x).ContainsKey(site) ? (decimal? )Scores(x)[site].Value : null).ThenByDescending(x => Scores(x).ContainsKey(site) ? Scores(x)[site].Votes : null).ToList();
                if(lucky!=null)
                {
                    if(orderBy.SelectedIndex==0 && lib.Plans.Count>0) f=f.OrderByDescending(x=>lib.Plan(x)?.First==true).ToList();
                    options=f;
                    lucky.IsEnabled=f.Count>0;
                }
                if (anchor!=null)
                {
                    int index=f.FindIndex(x=>PickKey(x)==anchor);
                    if (index>=0) num=index/size;
                    anchor=null;
                }
                int pages = Math.Max(1, (f.Count + size - 1) / size);
                num = Math.Max(0, Math.Min(num, pages - 1));
                summary.Text = f.Count + (creator?.Kind=="书籍"?" 条书目   ·   第 ":" 项作品   ·   第 ") + (num + 1) + " / " + pages + " 页" + (!ByYear() && orderBy.SelectedIndex > 0 ? "   ·   已取得 " + f.Count(x => Scores(x).ContainsKey(site)) + " 个" + site + "评分，缺分排后" : "");
                pager.Visibility=pages>1 || tab!=0 ? Visibility.Visible : Visibility.Collapsed;
                summary.Visibility=f.Count>0 || tab!=0 ? Visibility.Visible : Visibility.Collapsed;
                prev.IsEnabled = num > 0;
                next.IsEnabled = num + 1 < pages;
                jump.Visibility = pages > 2 ? Visibility.Visible : Visibility.Collapsed;
                if (pages>2)
                {
                    if (jump.Items.Count!=pages) jump.ItemsSource=Enumerable.Range(1,pages).Select(i=>"第 "+i+" 页").ToArray();
                    jump.SelectedIndex=num;
                }
                fetch.IsEnabled = canFetch && f.Count > 0 && !bulk;
                if (f.Count==0)
                {
                    if (original.Count>0 && (tab!=2 || lib.Wishes.Count>0))
                    {
                        var reset = Small("重置筛选", () => {
                            updating = true;
                            within.Clear();
                            hide.IsChecked = false;
                            if(priority!=null)priority.IsChecked=false;
                            kindBox.SelectedIndex = musicForm.SelectedIndex = 0;
                            updating = false;
                            FirstPage();
                            within.Focus();
                        });
                        var choices = Wrap(reset);
                        if (creator!=null && Data.Filled(within.Text) && within.Text.Trim().Length<=160)
                        {
                            if (!creator.LocalOnly)
                                choices.Children.Add(Gap(Small(canFetch?"联网搜作品名":"按作品名搜",
                                    ()=>RunSearch(within.Text.Trim(),"作品",creator.Kind)),0,2,7,2));
                            choices.Children.Add(ManualRecord(creator.Kind,within.Text.Trim(),creator.Name));
                        }
                        box.Children.Add(Card(V(T("没有符合当前筛选条件的作品。",14,Muted),Gap(choices,0,7))));
                    }
                    else if (tab==2)
                        box.Children.Add(Card(T("待体验清单还是空的。在作品或选集旁点「想读／想看／想听」即可加入。",14,Muted)));
                    else if (creator!=null || searchTerm!=null)
                    {
                        var message = creator!=null ? "目录里暂时没有这位"+CreditRole(creator.Kind)+"的作品。" : "暂未找到可确认的作品。";
                        var tip = awaiting ? "正在补查在线目录，也可以先手动记录。" :
                            canFetch ? "试试原文标题或更少的关键词。没有平台评分也能记录。" :
                            creator?.LocalOnly==true ? "这里只显示本地署名。可返回用全名或原文查询其他候选。" :
                            "当前只查本地。可在「资料来源与关于」开启在线目录后再搜。";
                        if (Catalog.ReferenceKey(searchTerm) is string key)
                        {
                            message = key.Length==0 ? "暂不支持这个链接或编号。" : awaiting ? "正在核对作品编号…" : "未找到与编号一致的作品。";
                            tip = "仅核对可用来源的准确编号。未收录时，请改用题名和创作者检索。";
                        }
                        var add = ManualRecord(creator?.Kind ?? category,searchTerm,creator?.Name);
                        box.Children.Add(Card(V(T(message,15,Ink,true),Gap(T(tip,13,Muted),0,5),Gap(Wrap(add),0,9))));
                    }
                    else box.Children.Add(Card(T("没有符合条件的作品。请放宽筛选或换一份选集。",14,Muted)));
                }
                bool showOrigin = searchTerm != null || creator != null;
                var similar = showOrigin ? SimilarLabels(f) : null;
                if (showOrigin && similar.Count > 0)
                    summary.Text += "   ·   同名请核对版本";
                var shown = f.Skip(num * size).Take(size).ToList();
                if(creator!=null && shown.Count>0) box.Children.Add(cards);
                foreach (var x in shown)
                {
                    var w = Experienced(x);
                    var alias = creator!=null && Data.Filled(within.Text) ?
                        Catalog.WorkAliases(x).FirstOrDefault(n=>Catalog.SearchKey(n)==Catalog.SearchKey(within.Text)) : null;
                    var label = set == null || set.Id == "lumet" ? x.Kind : Shelves.Position(set.Rows.First(r => r.Value == x).Key);
                    bool distinguish = similar?.Contains(x) == true;
                    bool headingTag = searchTerm != null || distinguish;
                    string format = listForm(x) ?? x.Kind;
                    string origin = showOrigin ? DirectoryOrigin(x, distinguish) : null;
                    var meta = string.Join("   ·   ", new[] { set!=null && set.Id!="lumet" ? label : null, x.ImportedScore, headingTag ? null : format,
                        headingTag ? null : x.Year, creator==null ? x.By : null,
                        alias!=null && alias!=x.Title && alias!=x.Display ? "匹配别名「"+alias+"」" : null, x.Item?.Publisher,
                        x.Item?.TranslatorCredit,
                        Catalog.DoubanBook(x.Item) ? "豆瓣读书" : null,
                        x.Kind=="书籍" && Data.Filled(x.Item?.Isbn) ? "ISBN "+x.Item.Isbn : null, x.Track ? x.Item?.CollectionName : null,
                        x.Kind!="音乐" && x.Display!=x.Title ? x.Title : null, origin }.Where(Data.Filled).Distinct());
                    var rt = T(rateLine(x), 12, Scores(x).Count>0?Rust:Muted, true);
                    rt.ToolTip=string.Join("\n",Scores(x).Values.Select(RateText));
                    visible[x] = rt;
                    var info = Btn(x.Display, () =>
                    {
                        var offset = sc.VerticalOffset;
                        Action<string> explore = null;
                        if (searchTerm!=null && Data.Filled(x.By))
                            explore = name => Explore(name,x.Kind,offset,x);
                        PauseListRatings();
                        Preview(x, () => RestoreList(x, offset), set, creator?.LocalOnly==true, explore);
                    });
                    rowButtons[x] = info;
                    if (firstRow==null) firstRow=info;
                    info.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                    info.Background = B(White);
                    info.Padding = new Thickness(8,7,10,7);
                    titles[x] = ChineseTitles.Label(x, canFetch, 16, Ink);
                    titles[x].MaxHeight=47;
                    titles[x].TextTrimming=TextTrimming.CharacterEllipsis;
                    var detailsLine=T(meta,12,Muted);
                    detailsLine.ToolTip=meta;
                    detailsLine.MaxHeight=38;
                    detailsLine.TextTrimming=TextTrimming.CharacterEllipsis;
                    if(!Data.Filled(rt.Text))rt.Visibility=Visibility.Collapsed;
                    if (!Data.Filled(meta)) detailsLine.Visibility = Visibility.Collapsed;
                    var heading = headingTag ? CandidateHeading(titles[x], x, format, distinguish, meta) : titles[x];
                    if (showOrigin) System.Windows.Automation.AutomationProperties.SetHelpText(info,
                        string.Join(" · ", new[] { x.Year, format, meta }.Where(Data.Filled)));
                    info.Content = V(heading, Gap(detailsLine,0,3), Gap(rt,0,5));
                    if(tab==2 && lib.Plan(x) is WishPlan plan)
                        ((StackPanel)info.Content).Children.Add(Gap(WishLabel(plan),0,4));
                    if (w != null && Data.Filled(WorkTimes(w)))
                    {
                        var time = T(WorkTimes(w), 11, Muted);
                        time.ToolTip = WorkTimes(w);
                        time.MaxHeight = 34; time.TextTrimming = TextTrimming.CharacterEllipsis;
                        ((StackPanel)info.Content).Children.Add(Gap(time, 0, 5));
                    }
                    if(creator!=null || Catalog.DoubanBook(x.Item))
                    {
                        var tile=new Grid { Width=52, Height=x.Kind=="音乐" ? 52 : 72, Background=B(Tint(x.Kind)), ClipToBounds=true };
                        var icon=Icon(x.Kind,Accent(x.Kind),20);
                        icon.HorizontalAlignment=HorizontalAlignment.Center;
                        icon.VerticalAlignment=VerticalAlignment.Center;
                        tile.Children.Add(icon);
                        var image=new Image { Stretch=System.Windows.Media.Stretch.Uniform };
                        tile.Children.Add(image);
                        var labels=(FrameworkElement)info.Content;
                        info.Content=null;
                        var content=Columns("64","*");
                        At(content,tile,0);
                        At(content,labels,1);
                        tile.HorizontalAlignment=HorizontalAlignment.Left;
                        labels.VerticalAlignment=VerticalAlignment.Center;
                        info.Content=content;
                        Name(image,"作品封面 "+PickKey(x));
                        var hint=T("",10,Muted);
                        hint.HorizontalAlignment=HorizontalAlignment.Center;
                        hint.VerticalAlignment=VerticalAlignment.Bottom;
                        hint.Margin=new Thickness(0,0,0,2);
                        tile.Children.Add(hint);
                        showArt(x,image,hint);
                    }
                    FrameworkElement right;
                    void Record()
                    {
                        var offset = sc.VerticalOffset;
                        PauseListRatings();
                        RecordDiscovered(x, null, () => RestoreList(x, offset), set);
                    }
                    if (w != null)
                    {
                        right = Small("✓ " + Done(x.Kind) + (w.Score.HasValue ? " · " + Data.ScoreText(w.Score) : ""), Record);
                        right.ToolTip = "编辑评分和手记，保存后返回这里";
                    }
                    else
                    {
                        var wish = Small(Wished(x) ? "移出待体验" : "＋ " + Want(x.Kind), () =>
                        {
                            ToggleWish(x);
                            draw();
                        });
                        var record = Small("＋ " + Done(x.Kind), Record);
                        record.ToolTip = "收藏到作品库，可评分或稍后补写";
                        right = V(wish, Gap(record, 0, 5));
                    }
                    if(w==null && recordedWorks.SameTitles(x) is List<Work> other && other.Count>0)
                    {
                        var review=Small("库内同名 "+other.Count,()=>CompareBeforeAdding(x,other,draw));
                        review.ToolTip="核对已有记录的创作者、年份和版本。不会自动合并。";
                        right=V(right,Gap(review,0,5));
                    }
                    if(tab==2)
                    {
                        var editPlan=Small("备注与优先",()=>{if(PlanWish(x)){anchor=PickKey(x);draw();}});
                        if(w!=null)
                            right=V(right,Gap(Small("移出待体验",()=>{ToggleWish(x);draw();}),0,5));
                        right=V(right,Gap(editPlan,0,5));
                    }
                    var container=creator!=null ? (Panel)cards : box;
                    if(creator!=null) right.VerticalAlignment=VerticalAlignment.Center;
                    container.Children.Add(Gap(Card(Ends(info, right), White, creator==null ? 9 : 6), 0, 0, 6, 6));
                }

                if (shown.Count>0 && num+1==pages && !awaiting && (creator!=null || searchTerm!=null))
                    box.Children.Add(Gap(Wrap(T("没找到要记录的作品或版本？",12,Muted),
                        ManualRecord(creator?.Kind ?? category,searchTerm,creator?.Name)),0,5));
                // Long directories finish filtering asynchronously. Restore once, after the first completed draw.
                if (creatorOffset.HasValue)
                {
                    sc.ScrollToVerticalOffset(creatorOffset.Value);
                    creatorOffset=null;
                }
                if (!bulk)
                    foreach (var x in shown)
                        if (!previewsDone.Contains(PickKey(x)))
                        {
                            _ = AutoRate(x);
                        }
            };
            within.TextChanged += (o,e) => FirstPage();
            within.PreviewKeyDown += (o,e) =>
            {
                if (firstRow!=null && (e.Key==Key.Down || e.Key==Key.Enter))
                { e.Handled=true; firstRow.Focus(); }
            };
            p.KeyDown += (o,e) =>
            {
                if (e.Key==Key.Escape)
                {
                    e.Handled=true;
                    if (within.Text.Length>0) { within.Clear(); within.Focus(); }
                    else back();
                }
            };
            Button retryDirector=null;
            var moreBooks=Small("继续加载书目",null);
            int bookOffset=0;
            Catalog.BookBatch firstPage=null;
            if(canFetch && creator?.Kind=="书籍" && PublicOptions.Enabled("openlibrary.org") && creator.OpenLibraryIds?.Length>0){
                moreBooks.Visibility=Visibility.Collapsed;
                top.Children.Add(Gap(moreBooks,6));
            }
            void ShowMore(Catalog.BookBatch page){
                bool retry=page.Backup || page.Rows.Count==0;
                moreBooks.Content=retry?"重试作者目录":"继续加载书目"; Name(moreBooks,(string)moreBooks.Content);
                moreBooks.Visibility=retry || page.Next>0 ? Visibility.Visible:Visibility.Collapsed;
                moreBooks.ToolTip=retry?"保留已有结果，重新查询当前批次。":"按作者编号继续查询，每次最多 100 条，可能含译本和合著。";
            }
            moreBooks.Click+=async(o,e)=>{
                moreBooks.IsEnabled=false;
                sourceStatus.Text="正在查询书目，已有结果可以继续使用…";
                try{
                    var page=await Catalog.AuthorBatch(creator,bookOffset,t);
                    if(t.IsCancellationRequested)return;
                    if(page.Rows.Count==0){sourceStatus.Text="本次未取到书目，已保留已有结果。可稍后重试。";ShowMore(page);return;}
                    var merged=Catalog.OrderCredits(creator,page.Rows,all);
                    int added=merged.Count-all.Count;
                    ReplaceCandidates(merged);
                    Catalog.KeepBookPage(creator,page.Rows);
                    bookOffset=page.Next;ShowMore(page);draw();
                    sourceStatus.Text="已补充 "+Math.Max(0,added)+" 条书目，可能含合著和不同译本。";
                }catch{if(!t.IsCancellationRequested)sourceStatus.Text="未能补查，已保留已有目录。请稍后重试。";}
                finally{moreBooks.IsEnabled=true;}
            };

            var extraSongs=new List<Pick>();
            if(creator?.Kind=="影视" && canFetch){
                var retry=Small("刷新导演目录",null);
                retry.Click+=async (o,e)=>{
                    foreach(var x in visible.Keys){
                        var key=PickKey(x);var artKey=key+"|"+x.Item?.Pic;
                        if(!artwork.TryGetValue(artKey,out var failed) || failed.Status!=TaskStatus.RanToCompletion || failed.Result!=null)continue;
                        artwork.Remove(artKey);resolving.Remove(key);
                        if(matched.TryGetValue(key,out var prior) && !Catalog.UsablePoster(prior.Pic))matched.Remove(key);
                    }
                    sourceStatus.Text="正在按导演署名核对…";await refreshDirectory();
                };
                top.Children.Add(Gap(retry,6));
                retryDirector=retry;
            }
            findSongs.Click+=async (o,e)=>
            {
                var q=within.Text.Trim();
                if (Catalog.ReferenceInput(q)) return;
                findSongs.IsEnabled=false;
                findSongs.Content="正在补查…";
                try
                {
                    var results=await Catalog.MoreArtistSongs(creator,q,t);
                    if(t.IsCancellationRequested || within.Text.Trim()!=q) return;
                    directoryText.Invalidate();
                    foreach(var song in results)
                        if(!all.Any(pick=>PickKey(pick)==PickKey(song))) { extraSongs.Add(song); all.Add(song); }
                    musicForm.SelectedItem="单曲";
                    sourceStatus.Text=results.Count>0 ? "找到 "+results.Count+" 条署名匹配的歌曲，请核对版本。" : "暂未找到这位音乐人的匹配歌曲。";
                    draw();
                }
                catch { if(!t.IsCancellationRequested) sourceStatus.Text="歌曲目录暂不可用，可重试。"; }
                finally { findSongs.IsEnabled=true; findSongs.Content="联网补查歌曲"; }
            };
            void GoTo(int index)
            {
                num = index;
                sc.ScrollToTop();
                draw();
            }
            void FirstPage()
            {
                if (!updating) GoTo(0);
            }
            musicForm.SelectionChanged += (o,e) => FirstPage();
            prev.Click += (o,e) => GoTo(num-1);
            next.Click += (o,e) => GoTo(num+1);
            jump.SelectionChanged += (o,e) =>
            {
                if (jump.SelectedIndex>=0 && jump.SelectedIndex!=num) GoTo(jump.SelectedIndex);
            };
            if(lucky!=null)
            {
                priority.Click+=(o,e)=>FirstPage();
                lucky.Click+=(o,e)=>{
                    if(options==null || options.Count==0 || t.IsCancellationRequested)return;
                    int index=wishChooser.Next(options.Count);
                    var pick=options[index];
                    GoTo(index/size);
                    if(rowButtons.TryGetValue(pick,out var hit))
                    {
                        hit.Focus();
                        hit.BringIntoView();
                        Notify("这次选中《"+pick.Display+"》");
                    }
                };
            }
            hide.Click += (o,e) => FirstPage();
            kindBox.SelectionChanged += (o,e) => FirstPage();
            orderBy.SelectionChanged += (o,e) => FirstPage();
            p.PreviewKeyDown += (o,e) =>
            {
                if (e.Key==Key.Up && e.Source==firstRow && p.Tag==within)
                { e.Handled=true; within.Focus(); return; }
                if (Keyboard.Modifiers==ModifierKeys.Control && (e.Key==Key.PageUp || e.Key==Key.PageDown))
                {
                    e.Handled=true;
                    if (e.Key==Key.PageUp && prev.IsEnabled) GoTo(num-1);
                    else if (e.Key==Key.PageDown && next.IsEnabled) GoTo(num+1);
                }
                if (Keyboard.Modifiers==ModifierKeys.Alt && (e.Key==Key.System?e.SystemKey:e.Key)==Key.Left)
                { e.Handled=true; back(); }
            };
            fetch.Click += async (o, e) =>
            {
                if (bulk)
                    return;
                bulk = true;
                prog.Visibility=Visibility.Visible;
                fetch.IsEnabled = false;
                var items = filtered();
                int done = 0;
                prog.Text = "正在补查 0 / " + items.Count + "，离开本页会停止。";
                foreach (var x in items)
                {
                    if (t.IsCancellationRequested)
                        return;
                    while (busy.Contains(PickKey(x)) && !t.IsCancellationRequested)
                        await Task.Delay(70);
                    if (t.IsCancellationRequested)
                        return;
                    await load(x,t);
                    if (t.IsCancellationRequested)
                        return;
                    prog.Text = "正在补查 " + (++done) + " / " + items.Count + "，离开本页会停止。";
                }

                bulk = false;
                prog.Text = "已补查；没公开或不能确认版本的平台不计入排序。";
                draw();
            };
            if (creator==null)
            {
                draw();
                if (searchTerm!=null) FocusLookup(within);
                if (position!=null)
                {
                    p.UpdateLayout();
                    sc.ScrollToVerticalOffset(position.Offset);
                }
                if (searchRefresh!=null) _=UpdateSearchResults();
            }
            else
            {
                // Let WPF present the filters and process keyboard input before laying out the cards.
                prev.IsEnabled = next.IsEnabled = jump.IsEnabled = fetch.IsEnabled = false;
                summary.Text = "正在排版…";
                FocusLookup(within);
                _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(()=>{
                    if (t.IsCancellationRequested) return;
                    try
                    {
                        draw();
                        sourceStatus.Text=canFetch ? (all.Count>0 ? "已显示本地目录，正在更新…" : "正在读取作品目录…") :
                            all.Count>0 ? "本地收录" : "本地暂无收录";
                        if (canFetch) _=refreshDirectory();
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Trace.TraceWarning("作品列表 " + ex.GetType().Name);
                        summary.Text = "未能显示作品，请返回后重试。";
                    }
                }));
            }
            async Task UpdateSearchResults()
            {
                sourceStatus.Text=all.Count>0 ? "已显示本地结果，正在补查在线目录…" : "正在搜多个在线目录…";
                var local = all.ToList();
                bool complete = false;
                void Display(List<MatchItem> found,bool final)
                {
                    if(t.IsCancellationRequested || complete) return;
                    complete=final;
                    awaiting=!final;

                    var merged=found.Select(Pick.From).ToList();
                    foreach (var item in local)
                        if (!merged.Any(other=>other.Item!=null && item.Item!=null
                            ? Catalog.SameResult(other.Item,item.Item) : item.Same(other))) merged.Add(item);
                    ReplaceCandidates(merged);
                    sourceStatus.Text=!final ? "已找到匹配，可先查看。正在合并更多目录…" :
                        merged.Count>0 ? (local.Count>0 ? "本地 "+local.Count+" 项 · " : "")+LookupSummary.Brief(searchReport)+" · 合计 "+merged.Count+" 项" :
                        "未找到可确认的作品。可试原名、年份或去掉部分关键词。";
                    if(final && searchReport!=null)sourceStatus.ToolTip=LookupSummary.Detail(searchReport);
                    if(final && Data.Filled(searchReport?.Note))sourceStatus.Text+="\n"+searchReport.Note;
                    DrawWhenReady();
                }
                try
                {
                    var found=await Task.Run(()=>searchRefresh(t, first=>
                        Dispatcher.BeginInvoke(new Action(()=>Display(first,false)))),t);
                    Display(found,true);
                    if(!t.IsCancellationRequested && canFetch)BatchImdb();
                }
                catch (Exception) when (t.IsCancellationRequested) { }
                catch
                {
                    complete=true;
                    awaiting=false;
                    DrawWhenReady();
                    sourceStatus.Text=all.Count==0 ? "在线目录暂不可用，本地也没有匹配。请稍后重试。" : "部分在线目录不可用，已保留找到的作品。";
                }
            }
            async Task refreshDirectory()
            {
                if(retryDirector!=null)retryDirector.IsEnabled=false;
                bool retry = !awaiting;
                awaiting=true;
                if (retry) draw();
                try
                {
                    var fresh=await Catalog.Credits(creator,t,page=>Dispatcher.InvokeAsync(()=>{
                        if(t.IsCancellationRequested)return;
                        if (creator.Kind=="书籍" && (page.Next>0 || page.Backup)) firstPage=page;
                        if(page.Rows.Count>0){
                            var now=Catalog.OrderCredits(creator,page.Rows,all);
                            ReplaceCandidates(now);DrawWhenReady();
                            sourceStatus.Text="已载入 "+page.Rows.Count+(creator.Kind=="书籍"?" 条书目":" 部作品")+"，正在核对其他来源…";
                        }
                    }).Task);
                    if(t.IsCancellationRequested) return;

                    if(creator.Kind=="书籍" && firstPage!=null){
                        bookOffset=firstPage.Next;
                        ShowMore(firstPage);
                    }
                    if (fresh.Count==0)
                    {
                        sourceStatus.Text = (Data.Filled(creator.DirectoryStatus)?creator.DirectoryStatus:"在线目录未返回作品。") +
                            (all.Count>0 ? " 已保留已有结果。" : "");
                        return;
                    }
                    awaiting=false;
                    var merged=Catalog.OrderCredits(creator,fresh.Concat(extraSongs),creator.Kind=="影视"?all:originalCredits);
                    ReplaceCandidates(merged);
                    sourceStatus.Text=creator.DirectoryStatus+" · 已合并本地结果，目录可能有缺项";
                    DrawWhenReady();
                    if(creator.Kind=="影视") BatchImdb();
                }
                catch
                {
                    if (t.IsCancellationRequested) return;
                    if (creator.Kind=="书籍")
                    {
                        bookOffset = firstPage?.Next ?? 0;
                        ShowMore(firstPage ?? new Catalog.BookBatch());
                    }
                    sourceStatus.Text=all.Count>0 ? "部分目录未响应，已保留找到的作品。" : "未能读取目录，请返回重试。";
                }
                finally
                {
                    bool redraw = awaiting;
                    awaiting=false;
                    if(retryDirector!=null) retryDirector.IsEnabled=true;
                    if (!t.IsCancellationRequested && redraw) DrawWhenReady();
                }
            }
            if (canFetch) BatchImdb();
            async void BatchImdb()
            {
                try
                {
                    if(!System.IO.File.Exists(System.IO.Path.Combine(Catalog.CacheDir,"imdb-ratings.tsv.gz")))return;
                    // A search can begin with no local films and acquire new IDs
                    // as online rows arrive. Snapshot IDs before leaving the UI.
                    if(t.IsCancellationRequested || !all.Any(x=>Data.Filled(x.Imdb) && !Scores(x).ContainsKey("IMDb")))return;
                    var ids=all.Select(x=>x.Imdb).Where(Data.Filled).Distinct().ToArray();
                    var a = await Task.Run(()=>Catalog.ImdbMany(ids,t),t);
                    if (t.IsCancellationRequested)
                        return;
                    bool changed=false;
                    foreach (var x in all)
                    {
                        if (Data.Filled(x.Imdb) && a.TryGetValue(x.Imdb, out var row) &&
                            (!Scores(x).TryGetValue("IMDb",out var prior) || !prior.Selected && string.CompareOrdinal(row.Date,prior.Date)>0))
                        {
                            Scores(x)["IMDb"] = row;
                            changed=true;
                        }
                    }
                    if(changed)
                    {
                        // A score arriving is not a reason to recreate eight cards or
                        // to enqueue eight more previews. Only score sorting moves rows.
                        foreach(var row in visible)
                        {
                            if(!Data.Filled(row.Key.Imdb) || !a.ContainsKey(row.Key.Imdb))continue;
                            row.Value.Text=rateLine(row.Key);
                            row.Value.Visibility=Data.Filled(row.Value.Text)?Visibility.Visible:Visibility.Collapsed;
                            row.Value.ToolTip=string.Join("\n",Scores(row.Key).Values.Select(RateText));
                            row.Value.Foreground=B(Scores(row.Key).Count>0?Rust:Muted);
                        }
                        if(Val(orderBy)=="IMDb")DrawWhenReady();
                    }
                }
                catch
                {
                    if (!t.IsCancellationRequested)
                    {
                        prog.Visibility=Visibility.Visible;
                        prog.Text = "本地 IMDb 评分表读取失败，已保留其他来源。";
                    }
                }
            }
        }
    }
}
