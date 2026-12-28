using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using static Journal.UI;

namespace Journal
{
    partial class Desk
    {
        readonly HashSet<string> refreshed = new HashSet<string>();
        bool discovering;
        CancellationTokenSource discoveryJobs;
        string galleryKind = "全部", searchMode = "综合", searchKind = "全部", searchText = "";
        bool favOnly;
        string shelfQuery = "", shelfSite = "全部渠道", shelfType=WorkTypes.All;
        readonly HashSet<string> compare = new HashSet<string>();
        readonly Dictionary<string, Dictionary<string, Rating>> ratings = new Dictionary<string, Dictionary<string, Rating>>();
        readonly Dictionary<string, MatchItem> matched = new Dictionary<string, MatchItem>();
        readonly Dictionary<string, Snapshot> previewSnapshots = new Dictionary<string, Snapshot>();
        readonly Dictionary<string, byte[]> directoryCovers = new Dictionary<string, byte[]>();
        readonly HashSet<string> previewsDone = new HashSet<string>();
        static string PickKey(Pick p) => p.PreviewKey();
        Action closePreview;
        void StopPreview()
        {
            var stop = closePreview;
            closePreview = null;
            stop?.Invoke();
        }

        void StopDiscovery()
        {
            StopPreview();
            discovering = false;
            recordedLibrary = null;
            recordedWorks = null;
            if (discoveryJobs != null)
            {
                discoveryJobs.Cancel();
                discoveryJobs.Dispose();
                discoveryJobs = null;
            }
        }

        DockPanel DiscoverFrame(string title, string desc, int tab, FrameworkElement actions = null)
        {
            appearancePage = false;
            StopNine();
            details?.Stop();
            details = null;
            openId = null;
            StopDiscovery();
            discovering = true;
            discoveryJobs = new CancellationTokenSource();
            Sidebar();
            var p = BasePage();
            page.Content = p;
            var heading = HeadingText(title, 29);
            if (tab==0) DirectoryLine(heading);
            DockTop(p, actions == null ? (FrameworkElement)heading : Ends(heading, actions));
            var subtitle = T(desc,13,Muted);
            if (tab==0) DirectoryLine(subtitle);
            if (Data.Filled(desc)) DockTop(p,Gap(subtitle,0,5));
            var tabs = new WrapPanel();
            string[] labels =
            {
                "搜作品与创作者",
                "榜单与选集",
                "待体验"
            };
            for (int i = 0; i < labels.Length; i++)
            {
                int j = i;
                var link = Btn(labels[i], () =>
                {
                    if (j == 0)
                        SearchPage();
                    else if (j == 1)
                        Discovery();
                    else
                        Wishes();
                });
                if (i == 0) link.Content = H(Gap(Icon("search",GreenText,15),0,0,6),T(labels[i],14,GreenText,i==tab));
                link.Background = System.Windows.Media.Brushes.Transparent;
                link.Foreground = B(i == tab ? GreenText : Muted);
                link.FontWeight = i == tab ? FontWeights.SemiBold : FontWeights.Normal;
                link.Padding = new Thickness(3, 6, 3, 7);
                tabs.Children.Add(Gap(new Border
                {
                    Child = link,
                    BorderBrush = i == tab ? B(GreenText) : null,
                    BorderThickness = new Thickness(0, 0, 0, 2)
                }, 0, 0, 24));
            }

            var strip = new Grid();
            strip.Children.Add(new Border { Background = B(Line), Height = 1, VerticalAlignment = VerticalAlignment.Bottom });
            strip.Children.Add(tabs);
            DockTop(p, Gap(strip, 0, 8, 0, 14));
            return p;
        }

        void ChangeDiscovery(Action<Library> edit)
        {
            var n = lib.Next();
            edit(n);
            SaveLibrary(n);
        }

        bool Wished(Pick p) => lib.Wishes.Any(x=>SameChartRecord(p,x,false));
        // SaveLibrary replaces the library on every save, including edits made from a directory.
        Library recordedLibrary;
        RecordedWorks recordedWorks;
        Work Experienced(Pick p)
        {
            if (!ReferenceEquals(lib,recordedLibrary))
            {
                recordedWorks = new RecordedWorks(lib.Works);
                recordedLibrary = lib;
            }
            return recordedWorks.Find(p);
        }
        static string Want(string k) => k == "影视" ? "想看" : k == "音乐" ? "想听" : "想读";
        static string Done(string k) => k == "影视" ? "看过" : k == "音乐" ? "听过" : "读过";
        static string WorkTimes(Work w, bool includeTime = false) => string.Join("   ·   ", new[] {
            Data.Filled(w.RecordedAt ?? w.RecordedOn) ? "记录于 " + (includeTime ? Experience.When(w.RecordedAt ?? w.RecordedOn) : Experience.RecordedDay(w.RecordedAt ?? w.RecordedOn)) : null,
            Data.Filled(w.Date) ? "体验于 " + w.Date : null }.Where(Data.Filled));

        // These snapshots come from the version selected in Lens, not from a fuzzy title match.
        void RememberPreview(Pick pick, Snapshot snapshot, Work original)
        {
            if (snapshot?.Item == null || snapshot.Item.Kind != pick.Kind ||
                WorkTypes.ConflictingForms(pick.Kind,pick.Form,WorkTypes.FromMatch(snapshot.Item))) return;
            snapshot = Data.Copy(snapshot);
            var key = PickKey(pick);
            if(Catalog.EditionCandidate(pick.Item) && Catalog.EditionCandidate(snapshot.Item) && !Catalog.SameBookEdition(pick.Item,snapshot.Item))
                key=PickKey(Pick.From(snapshot.Item));
            previewSnapshots[key] = snapshot;
            matched[key] = snapshot.Item;
            ratings[key] = snapshot.Scores.GroupBy(r=>r.Site).ToDictionary(g=>g.Key,g=>g.First());
            if (original == null) return;
            var live = lib.Works.FirstOrDefault(w=>w.Id==original.Id);
            if (live == null || live.Title!=original.Title || live.Creator!=original.Creator || live.Kind!=original.Kind ||
                WorkTypes.DifferentMedium(live,original)) return;
            var updated = Data.Copy(live);
            ApplyPreview(updated, snapshot);
            var next = lib.Next();
            next.Works[next.Works.FindIndex(w=>w.Id==updated.Id)] = updated;
            SaveLibrary(next, false);
            UpdateHomeCover(updated);
        }

        static void ApplyPreview(Work work, Snapshot snapshot)
        {
            Data.Check(snapshot.Item.Kind==work.Kind && !WorkTypes.ConflictingForms(work.Kind,WorkTypes.Of(work),WorkTypes.FromMatch(snapshot.Item)),
                "所选资料与作品类别不一致，请重新选择。");
            work.External = Catalog.KeepPrevious(Data.Copy(snapshot), work.External);
            if (work.Discovered != null)
            {
                work.Discovered = Data.Copy(work.Discovered);
                if(Catalog.EditionCandidate(snapshot.Item) && (Catalog.DbPage(snapshot.Item,work.Discovered.Url)!=null || work.Discovered.Url==work.Discovered.Item?.Page))
                    work.Discovered.Url=Catalog.DoubanBook(snapshot.Item)?snapshot.Item.Douban:snapshot.Item.Page;
                work.Discovered.Item = Data.Copy(work.External.Item);
            }
            work.ChartLookupQueued = work.External.Pending;
        }

        FrameworkElement recordEditor;
        Func<bool> changedRecord;
        bool EditingRecord => recordEditor!=null && page.Content==recordEditor;
        internal bool HasDraft => EditingRecord && changedRecord();
        bool MayLeaveRecord() => !HasDraft || Confirm(this,"这次修改还没保存。放弃修改并离开吗？");
        void RecordDiscovered(Pick pick, Snapshot snapshot, Action restoreList, Selection set = null, Func<Snapshot> latest = null)
        {
            var origin = page.Content;
            var existing = Experienced(pick);
            var initialSnapshot=existing?.External;
            if (snapshot == null) previewSnapshots.TryGetValue(PickKey(pick), out snapshot);
            var work = existing == null ? NewChartWork(pick, snapshot == null ? BatchSnapshot(pick) : Data.Copy(snapshot)) : Data.Copy(existing);
            if (existing == null && snapshot == null && work.External != null)
                foreach (var score in Scores(pick).Values) Catalog.MergeScore(work.External, Data.Copy(score));
            if (existing == null && set != null && Data.Link(set.Url))
                work.ChartOrigin = new Reference { Site = set.Site ?? set.Name, Label = set.Name, Url = set.Url };
            var root = BasePage();
            void Cancel()
            {
                if (page.Content != root) return;
                page.Content = origin;
                ((FrameworkElement)origin).UpdateLayout();
            }
            var back = Small("‹  返回", ()=>{if(MayLeaveRecord())Cancel();});
            back.HorizontalAlignment = HorizontalAlignment.Left;
            DockTop(root, Gap(back, 0, 0, 0, 12));
            DockTop(root, Gap(V(HeadingText(existing == null ? "标记为" + Done(pick.Kind) : "编辑我的记录", 25),
                Gap(ChineseTitles.Label(pick, online, 19, Ink), 0, 8), T("评分和感想可以以后再补。", 12, Muted)), 0, 0, 0, 12));
            Lens editions=null;
            bool changedEdition=false;
            var fields = Forms.ExperienceFields(this, work, out var apply, out var changed);
            if(work.Kind=="书籍" && online)
            {
                var originalEdition=snapshot ?? work.External;
                var m=originalEdition?.Item;
                var choice=V();
                Grid header=null;
                var choose=Small(Catalog.EditionCandidate(m) ? "换个版本" : "查找版本",()=>{
                    if(editions==null)
                    {
                        editions=new Lens(this,online);
                        header.Visibility=Visibility.Collapsed;
                        choice.Children.Add(Small("收起选版，保留原记录",()=>{
                            editions.Stop();
                            editions=null;
                            changedEdition=false;
                            choice.Children.Clear();
                            header.Visibility=Visibility.Visible;
                        }));
                        choice.Children.Add(new ScrollViewer {Content=editions,MaxHeight=420,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                            VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
                        editions.MatchChanged+=value=>changedEdition=value!=null && value.Key!=m?.Key;
                        if(Catalog.EditionCandidate(m))
                        {
                            editions.ChooseBook(m);
                        }
                        else editions.Search(Catalog.LookupTitle(Data.Filled(pick.Local)?pick.Local:pick.Title),"书籍",pick.By,true,seed:Catalog.ChartSeed(pick));
                    }
                    choice.Visibility=Visibility.Visible;
                    choice.BringIntoView();
                });
                var summary=V(T(Catalog.EditionCandidate(m) ? Catalog.EditionSource(m)+" · "+m.Line : "请核对作品名称和作者",12,Muted));
                header=Ends(summary,choose);
                if(Catalog.EditionCandidate(m))
                {
                    var cover=originalEdition.Thumbnail;
                    if(cover==null && Catalog.SameBookEdition(m,pick.Item))directoryCovers.TryGetValue(PickKey(pick),out cover);
                    var line=Columns("70","*");
                    At(line,Pictures.Preview(this,Pick.From(m),m,cover,online,58,76),0);At(line,header,1);
                    header=line;
                }
                var container=V(header,choice);
                fields.Children.Insert(0,Gap(container,0,0,0,10));
                root.Unloaded+=(s,e)=>editions?.Stop();
            }
            recordEditor=root;changedRecord=()=>changedEdition || changed();
            root.Unloaded+=(s,e)=>{if(recordEditor==root && page.Content!=root){recordEditor=null;changedRecord=null;}};
            fields.MaxWidth = 760;
            fields.HorizontalAlignment = HorizontalAlignment.Stretch;
            var error = T("", 12, Rust);
            error.Visibility = Visibility.Collapsed;
            var save = Btn(existing == null ? "保存到作品库" : "保存修改", () =>
            {
                if (page.Content != root) return;
                try
                {
                    apply();
                    if (existing == null)
                    {
                        Data.Check(Experienced(pick) == null, "这部作品已记录，请返回列表查看。");
                        work.RecordedAt = Experience.Now;
                        work.ChartLookupQueued = online && NeedsChartLookup(work);
                    }
                    var selected = editions?.Current ?? latest?.Invoke() ?? snapshot;
                    if(editions!=null && (editions.Picked==null || editions.ChoosingBook))
                    {
                        error.Text="请先选一个版本，或收起选版继续保存原记录。";
                        error.Visibility=Visibility.Visible;
                        return;
                    }
                    if(existing==null && Catalog.EditionCandidate(selected?.Item))
                    {
                        Data.Check(Experienced(Pick.From(selected.Item))==null,"这版书已经在作品库里了。");
                        if(changedEdition)
                        {
                            work.Title=selected.Item.Name;
                            work.Creator=selected.Item.Who;
                        }
                    }
                    if(changedEdition && existing!=null && selected!=null &&
                        Experienced(Pick.From(selected.Item)) is Work duplicate && duplicate.Id!=existing.Id)
                        throw new InvalidOperationException("这版书已在作品库里，请核对后再保存。");
                    if(!changedEdition && existing!=null && selected==initialSnapshot)selected=null;
                    SaveWork(work, false, selected);
                    if(changedEdition && selected!=null && Catalog.EditionCandidate(selected.Item))
                        RememberPreview(pick,selected,null);
                    StopPreview();
                    Sidebar();
                    restoreList();
                    StartChartQueue();
                }
                catch (Exception ex) { error.Text = ex.Message; error.Visibility = Visibility.Visible; }
            }, true);
            var foot = V(error, Gap(Wrap(Btn("取消", Cancel), save), 0, 6));
            DockPanel.SetDock(foot, Dock.Bottom); root.Children.Add(foot);
            root.Children.Add(Scroll(Card(fields)));
            root.PreviewKeyDown += (o,e) =>
            {
                if (e.Key == Key.Escape || Keyboard.Modifiers == ModifierKeys.Alt && (e.Key == Key.System ? e.SystemKey : e.Key) == Key.Left)
                { e.Handled = true; if(MayLeaveRecord())Cancel(); }
            };
            page.Content = root;
        }
        void ToggleFavorite(Selection set)
        {
            ChangeDiscovery(n =>
            {
                if (!n.Favorites.Remove(set.Id)) n.Favorites.Add(set.Id);
            });
            Notify((lib.Favorites.Contains(set.Id) ? "已收藏《" : "已取消收藏《") + set.Name + "》");
        }

        void ToggleWish(Pick p)
        {
            try
            {
                ChangeDiscovery(n =>
                {
                    if (Wished(p))
                        n.Wishes.RemoveAll(x=>SameChartRecord(p,x,false));
                    else
                        n.Wishes.Add(Data.Copy(p));
                });
                Notify("《" + p.Display + "》" + (Wished(p) ? "已加入待体验" : "已移出待体验"));
            }
            catch (Exception ex)
            {
                Warn(this, ex);
            }
        }

        internal static WrapPanel Wrap(params FrameworkElement[] v)
        {
            var w = new WrapPanel();
            foreach (var e in v)
                w.Children.Add(Gap(e, 0, 2, 7, 2));
            return w;
        }

        void ImportChart()
        {
            try
            {
                var picker = new OpenFileDialog { Title = "导入榜单快照", Filter = "阅视听榜单 TSV (*.tsv)|*.tsv" };
                if (picker.ShowDialog(this) != true) return;
                var set = Shelves.ReadImported(picker.FileName);
                bool replace = Shelves.All.Any(s => s.Id == set.Id);
                if (!Confirm(this, (replace ? "更新已有快照并保留历史副本" : "导入新榜单") + "：" + set.Name + "\n" + set.Site + " · " + set.Edition + " · " + set.Rows.Count + " 项\n来源：" + set.Url + "\n不会改变已记录的作品和评分。")) return;
                Shelves.InstallImported(path, picker.FileName, set);
                OpenList(Shelves.All.First(s => s.Id == set.Id));
                Notify(replace ? "已更新榜单快照，保留原收藏" : "已导入榜单快照");
            }
            catch (Exception ex) { Warn(this, ex); }
        }

        internal static readonly Selection[] SiteCards = new Selection[]{new Selection{Id="bfi22",Kind="影视",Form="电影",Name="影史最佳电影 · 影评人票选",Site="BFI《视与听》",Edition="2022",Url="https://www.bfi.org.uk/sight-and-sound/greatest-films-all-time",Rule="原站入口"},
new Selection{Id="imdb250",Kind="影视",Form="电影",Name="IMDb Top 250 · 全球影迷评分",Site="IMDb",Edition="2026-07 仓库存档",Url="https://www.imdb.com/chart/top/",Rule="原站入口"},
new Selection{Id="dbfilm250",Kind="影视",Form="电影",Name="豆瓣电影 Top 250",Site="豆瓣电影",Edition="2026-03-21 快照",Url="https://movie.douban.com/top250",Rule="原站入口"},
new Selection{Id="dbbook250",Kind="书籍",Form="书籍",Name="豆瓣读书 Top 250",Site="豆瓣读书",Edition="2026-11-26 榜页快照",Url="https://book.douban.com/top250",Rule="原站入口"},
new Selection{Id="rs500albums",Kind="音乐",Form="专辑",Name="滚石 · 史上最伟大的 500 张专辑",Site="Rolling Stone《滚石》",Edition="2020 版",Url="https://www.rollingstone.com/music/music-lists/best-albums-of-all-time-1062063/",Rule="原站入口"},
new Selection{Id="rs500songs",Kind="音乐",Form="单曲",Name="滚石 · 史上最伟大的 500 首歌曲",Site="Rolling Stone《滚石》",Edition="2021 版",Url="https://www.rollingstone.com/music/music-lists/best-songs-of-all-time-1224767/",Rule="原站入口"},
new Selection{Id="rym500albums",Kind="音乐",Form="专辑",Name="RYM 史上最佳专辑 · 前 500",Site="Rate Your Music",Edition="2025-06-19 快照",Url="https://rateyourmusic.com/charts/top/album/all-time/",Rule="原站入口"},
new Selection{Id="rym100singles",Kind="音乐",Form="单曲",Name="RYM 史上最佳单曲 · 前 100",Site="Rate Your Music",Edition="2021-06 转录快照",Url="https://rateyourmusic.com/charts/top/single/all-time/",Rule="原站入口"},
new Selection{Id="afi100",Kind="影视",Form="电影",Name="AFI 影史百佳电影 · 2007 修订版",Site="美国电影学会 AFI",Edition="2007",Url="https://www.afi.com/afis-100-years-100-movies-10th-anniversary-edition/",Rule="原站入口"},
new Selection{Id="modern100novels",Kind="书籍",Form="小说",Name="现代图书馆百佳小说",Site="Modern Library · Random House",Edition="1998",Url="https://sites.prh.com/modern-library-top-100",Rule="原站入口"},
new Selection{Id="modern100nonfiction",Kind="书籍",Form="纪实 / 非虚构",Name="现代图书馆百佳非虚构作品",Site="Modern Library · Random House",Edition="1999",Url="https://sites.prh.com/modern-library-top-100",Rule="原站入口"},
new Selection{Id="worldlibrary100",Kind="书籍",Form="书籍",Name="世界图书馆百部经典",Site="挪威书友会 Bokklubben",Edition="2002",Url="https://www.bokklubben.no/side.do?dokId=636734",Rule="原站入口"},
new Selection{Id="nme500albums",Kind="音乐",Form="专辑",Name="NME 史上最伟大的 500 张专辑",Site="NME",Edition="2013",Url="https://www.nme.com/photos/the-500-greatest-albums-of-all-time-100-1-1426116",Rule="原站入口"},
new Selection{Id="pf1980s",Kind="音乐",Form="专辑",Name="Pitchfork · 1980年代最佳200张专辑",Site="Pitchfork",Edition="2018 年版",Url="https://pitchfork.com/features/lists-and-guides/the-200-best-albums-of-the-1980s/",Rule="原站入口"},
new Selection{Id="pf1990s",Kind="音乐",Form="专辑",Name="Pitchfork · 1990年代最佳150张专辑",Site="Pitchfork",Edition="2022 年版",Url="https://pitchfork.com/features/lists-and-guides/the-best-albums-of-the-1990s/",Rule="原站入口"},
new Selection{Id="pf2000s",Kind="音乐",Form="专辑",Name="Pitchfork · 2000年代最佳200张专辑",Site="Pitchfork",Edition="2009 年版",Url="https://pitchfork.com/features/lists-and-guides/7710-the-top-200-albums-of-the-2000s-20-1/",Rule="原站入口"},
new Selection{Id="pf2010s",Kind="音乐",Form="专辑",Name="Pitchfork · 2010年代最佳200张专辑",Site="Pitchfork",Edition="2019 年版",Url="https://pitchfork.com/features/lists-and-guides/the-200-best-albums-of-the-2010s/",Rule="原站入口"},
new Selection{Id="pfreaders25",Kind="音乐",Form="专辑",Name="Pitchfork · 过去25年最佳200张专辑（读者榜）",Site="Pitchfork",Edition="2021 年读者票选 · 1996—2021",Url="https://pitchfork.com/features/lists-and-guides/peoples-list-25th-anniversary/",Rule="原站入口"},
new Selection{Id="pfindie100",Kind="音乐",Form="专辑",Name="Pitchfork · 史上最佳100张独立摇滚专辑",Site="Pitchfork",Edition="2026 年编辑评选",Url="https://pitchfork.com/story/the-100-best-indie-rock-albums-of-all-time/",Rule="原站入口"}};
        internal void Discovery()
        {
            var create = Small("新建选集", () => ListWindow().ShowDialog());
            create.Background = B(Green);
            create.Foreground = B("#FFFFFF");
            var actions = H(Small("历史版本", () => FolderOpen(Shelves.HistoryDir(path))),
                Gap(Small("导入榜单快照…", ImportChart), 8, 0, 8), create);
            var intro = Assets.Loaded ? "已载入本地榜单。勾选两份或更多选集，查看共同收录的作品。" :
                (PublicOptions.Offline ? "原站链接需联网，所列期次供参考。" : "原站榜单仅提供链接，所列期次供参考。") +
                "导入或自建榜单后可收藏和比较。";
            var p = DiscoverFrame("榜单与选集", intro, 1, actions);
            IEnumerable<Selection> Gallery() => Shelves.Gallery(favOnly, lib.Favorites).Concat(favOnly || Shelves.Builtin.Any() ? Array.Empty<Selection>() : SiteCards);
            var seenWorks = Shelves.Index(lib.Works.Select(Pick.From));
            var category = Name(Combo(new[] { "全部", "影视", "书籍", "音乐" }, galleryKind), "筛选作品类别");
            string[] ShelfTypes() => new[]{WorkTypes.All}.Concat(Gallery().Where(s=>galleryKind=="全部" || s.Kind==galleryKind)
                .Select(s=>WorkTypes.Normalize(s.Kind,s.Form)).Where(Data.Filled).Distinct()).ToArray();
            var typeBox=Name(Combo(ShelfTypes(),shelfType),"筛选选集细分类");
            var bySite = Name(Combo(new[] { "全部渠道" }.Concat(Gallery().Select(s => s.Site).Distinct()).ToArray(), shelfSite), "来源渠道");
            var queryBox = Name(Box(shelfQuery), "搜选集、年份或类型");
            queryBox.ToolTip = "搜选集名称、渠道、年份、单曲或专辑";
            p.Tag = queryBox;
            var search = DirectoryInput(queryBox,"搜选集、年份或类型");
            var fav = new CheckBox
            {
                Content = "只看已收藏",
                IsChecked = favOnly,
                VerticalAlignment = VerticalAlignment.Center
            };
            var compareBtn = Small("查看共同收录（" + compare.Count + "）", () =>
            {
                var sets = Shelves.All.Where(x => compare.Contains(x.Id)).ToList();
                if (sets.Count > 1)
                    RowsPage("共同收录", string.Join("  ∩  ", sets.Select(s => s.Label)), Shelves.Common(sets), () => Discovery(), 1);
            });
            compareBtn.IsEnabled = compare.Count >= 2;
            var filters = Columns("1.6*", "86", "136", "*");
            At(filters, search, 0);
            At(filters, Gap(category, 8), 1);
            At(filters, Gap(typeBox, 8), 2);
            At(filters, Gap(bySite, 8), 3);
            DockTop(p, filters);
            var count = T("", 13, Muted);
            var compareTools = H(compareBtn, Gap(Small("清空勾选", () =>
            {
                compare.Clear();
                Discovery();
            }), 8));
            if (!Shelves.All.Any() && compare.Count == 0)
                compareTools.Visibility = Visibility.Collapsed;
            DockTop(p, Gap(Ends(H(count, Gap(fav, 18)), compareTools), 0, 12, 0, 12));
            var box = V();
            p.Children.Add(Scroll(box));
            Action draw = null;
            draw = () =>
            {
                box.Children.Clear();
                var a = Gallery().Where(s => (galleryKind == "全部" || s.Kind == galleryKind) && (shelfType==WorkTypes.All || shelfType==WorkTypes.Normalize(s.Kind,s.Form)) && (shelfSite == "全部渠道" || shelfSite == s.Site) && Pick.Norm(s.Label + s.Edition + s.Kind + s.Form + s.Rule).Contains(Pick.Norm(shelfQuery))).ToList();
                count.Text = "共 " + a.Count + " 份";
                if (a.Count == 0)
                {
                    var empty = V(T("没有匹配的选集。试试其他关键词，或放宽筛选条件。",14,Muted));
                    if (Data.Filled(shelfQuery))
                        empty.Children.Add(Gap(Wrap(Small("转到作品与创作者搜索",() => {
                            searchText = shelfQuery.Trim();
                            searchKind = galleryKind;
                            searchMode = "综合";
                            SearchPage();
                        })),0,7));
                    box.Children.Add(Card(empty));
                }
                foreach (var s in a)
                {
                    if (SiteCards.Contains(s))
                    {
                        var link = Small("原站查看 ↗", () => Browse(this, s.Url));
                        link.VerticalAlignment = VerticalAlignment.Center;
                        link.IsEnabled = !PublicOptions.Offline;
                        link.ToolTip = PublicOptions.Offline ? "离线中，联网后可访问" : "仅链接，未附排名";
                        ToolTipService.SetShowOnDisabled(link, true);
                        var symbol = Card(Icon(s.Kind, Accent(s.Kind), 21), Tint(s.Kind), 0, null);
                        symbol.Width = symbol.Height = 44;
                        symbol.HorizontalAlignment = HorizontalAlignment.Left;
                        var info = V(T(s.Name, 16, Ink, true), Gap(T(s.Site + "  ·  " + s.Form, 12, Muted), 0, 4));
                        info.VerticalAlignment = VerticalAlignment.Center;
                        var row = Columns("59", "2.5*", "*", "Auto");
                        At(row, symbol, 0);
                        At(row, Gap(info, 0, 0, 12), 1);
                        At(row, Gap(T(s.Edition, 12, Muted), 0, 0, 12), 2);
                        At(row, link, 3);
                        box.Children.Add(Gap(Card(row, White, 14), 0, 0, 4, 8));
                        continue;
                    }
                    var cb = new CheckBox
                    {
                        Content = "比较",
                        IsChecked = compare.Contains(s.Id),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    cb.Click += (o, e) =>
                    {
                        if (cb.IsChecked == true)
                            compare.Add(s.Id);
                        else
                            compare.Remove(s.Id);
                        compareBtn.Content = "查看共同收录（" + compare.Count + "）";
                        compareBtn.IsEnabled = compare.Count >= 2;
                    };
                    var star = Small(lib.Favorites.Contains(s.Id) ? "已收藏" : "收藏整单", () =>
                    {
                        try
                        {
                            ToggleFavorite(s);
                            drawGallery();
                        }
                        catch (Exception ex)
                        {
                            Warn(this, ex);
                        }
                    });
                    var entry = Btn(s.Name, () => OpenList(s));
                    entry.HorizontalContentAlignment = HorizontalAlignment.Left;
                    entry.Content = V(T(s.Site + "   ·   " + s.Edition, 12, Accent(s.Kind)),
                        Gap(T(s.Name, 19, Ink, true), 0, 3), Gap(T(s.Rule, 12, Muted), 0, 3));
                    entry.Background = B(White);
                    int seen = seenWorks.Count == 0 ? 0 : s.Rows.Count(r => Shelves.Contains(seenWorks, r.Value));
                    var unit = s.Kind == "书籍" ? "本书" : s.Kind == "影视" ? "部影视" : s.Form == "单曲" ? "首单曲" : "张专辑";
                    var number = T(s.Rows.Count.ToString(), 25, Accent(s.Kind), true);
                    number.HorizontalAlignment = HorizontalAlignment.Center;
                    var tile = Card(V(Icon(s.Kind, Accent(s.Kind), 19), Gap(number, 0, 4), T(unit, 12, Accent(s.Kind))), Tint(s.Kind), 8, null);
                    ((StackPanel)tile.Child).HorizontalAlignment = HorizontalAlignment.Center;
                    tile.VerticalAlignment = VerticalAlignment.Stretch;
                    var layout = Columns("76", "*");
                    At(layout, tile, 0);
                    var progress = T("已体验 " + seen + " / " + s.Rows.Count, 12, Muted);
                    At(layout, Gap(V(entry, Gap(Wrap(progress, cb, star, Shelves.CanEdit(s) ? Small("编辑选集",()=>ListWindow(s).ShowDialog()) : Small("打开选集  ›", () => OpenList(s))), 9, 2)), 8), 1);
                    box.Children.Add(Gap(Card(layout, White, 10), 0, 0, 4, 8));
                }
            };
            void drawGallery()
            {
                draw();
            }

            queryBox.TextChanged += (o, e) =>
            {
                shelfQuery = queryBox.Text.Trim();
                draw();
            };
            bySite.SelectionChanged += (o, e) =>
            {
                shelfSite = Val(bySite);
                draw();
            };
            category.SelectionChanged += (o, e) =>
            {
                galleryKind = Val(category);
                typeBox.ItemsSource=ShelfTypes();
                typeBox.SelectedItem=WorkTypes.All;
            };
            typeBox.SelectionChanged += (o,e)=>{ shelfType=Val(typeBox) ?? WorkTypes.All; draw(); };
            fav.Click += (o, e) =>
            {
                favOnly = fav.IsChecked == true;
                shelfSite = "全部渠道";
                shelfType = WorkTypes.All;
                Discovery();
            };
            draw();
        }

        void OpenList(Selection s)
        {
            var a = s.Rows.Select(r => r.Value).ToList();
            RowsPage(s.Name, s.Site + "   /   " + s.Edition + "   ·   " + s.Rule, a, Discovery, 1, s);
        }

        internal void Wishes()
        {
            RowsPage("待体验", "这里只放想读、想看、想听的作品。写下手记后，它才进入已体验的作品库。", lib.Wishes.ToList(), Discovery, 2);
        }

        internal static Button CreatorButton(string raw,string kind,Action<string> choose)
        {
            var names=Catalog.Byline(raw,kind).Select(c=>c.Heading).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if(names.Length==0)return null;
            if(names.Length==1)return Small("探索创作者",()=>choose(names[0]));
            var button=Small("探索创作者",null);
            var menu=new ContextMenu { PlacementTarget=button, MaxHeight=360, MaxWidth=420,
                Placement=System.Windows.Controls.Primitives.PlacementMode.Top };
            foreach(var name in names)
            {
                var text=new TextBlock { Text=name, MaxWidth=340, TextTrimming=TextTrimming.CharacterEllipsis };
                var item=Name(new MenuItem { Header=text, ToolTip=name },name);
                item.Click+=(s,e)=>choose(name);
                menu.Items.Add(item);
            }
            button.ContextMenu=menu;
            button.ToolTip="选择要查看的创作者（"+names.Length+"位）";
            button.Click+=(s,e)=>menu.IsOpen=true;
            return button;
        }

        void DiscoveryCreator(string kind, string who)
        {
            searchMode = "创作者";
            searchKind = kind;
            searchText = who;
            SearchPage(true);
        }

        static TextBlock DirectoryLine(TextBlock t)
        {
            t.TextWrapping = TextWrapping.NoWrap;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.ToolTip = t.Text;
            return t;
        }

        static Grid DirectoryInput(TextBox input, string placeholder)
        {
            var field = new Grid();
            field.Children.Add(input);
            input.Padding = new Thickness(32, 5, 8, 5);
            var icon = Icon("search", Muted, 14);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            icon.IsHitTestVisible = false;
            field.Children.Add(Gap(icon, 10));
            var hint = DirectoryLine(T(placeholder, 12, Muted));
            hint.IsHitTestVisible = false;
            field.Children.Add(Gap(hint, 33, 0, 5));
            void Update() => hint.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            input.TextChanged += (o,e) => Update();
            input.PreviewKeyDown += (o,e) =>
            {
                if (e.Key == Key.Escape && input.Text.Length > 0) { e.Handled = true; input.Clear(); }
            };
            Update();
            return field;
        }

        static Button LimitedAction(Button action)
        {
            var text = (string)action.Content;
            action.MaxWidth = 183;
            action.ToolTip = text;
            action.Content = DirectoryLine(T(text,12));
            return action;
        }

        // A Wikidata ID can identify either a creator or a work. In combined search,
        // only route to a person automatically when the local directory confirms it.
        static List<CreatorHit> CreatorMatches(string text, string mode, string category, out string id, out string medium)
        {
            if (!Catalog.TryCreatorReference(text,out id,out medium)) return null;
            var people = Catalog.LocalCreatorReference(text,medium ?? category);
            if (medium!=null || mode=="创作者" || !Data.Filled(Catalog.ReferenceKey(text))) return people;
            return mode=="综合" && people.Count>0 ? people : null;
        }

        static bool ValidSearchLength(string text) => text.Length>0 &&
            (text.Length<=160 || text.Length<=2048 && Catalog.ReferenceInput(text));

        Button ManualRecord(string category, string title, string by)
        {
            var button = Small(Data.Filled(by) ? "手动补录作品" : "手动记录", () =>
            {
                var work = new Work { Kind=category ?? kind ?? Data.Kinds[0],
                    Title=Catalog.ReferenceInput(title) ? "" : title ?? "",
                    Creator=Catalog.ReferenceInput(by) ? "" : by ?? "", Date="", RecordedAt=Experience.Now };
                Forms.WorkEdit(this,work,true,w => {
                    SaveWork(w,false);
                    term = "";
                    typeFilter = WorkTypes.All;
                    ShowHome();
                });
            });
            button.ToolTip = "可以修改类别和署名。只填作品名即可保存，无需评分。";
            return button;
        }

        static string CreditInfo(CreatorHit h)
        {
            string info = h.LocalOnly ? h.Info : Catalog.AuthorInfo(h);
            if (!Data.Filled(info)) return null;
            string role = CreditRole(h.Kind) + " · ";
            if (info.StartsWith(role)) info = info.Substring(role.Length);
            int sample = info.IndexOf(" · 《",StringComparison.Ordinal);
            return sample>0 ? info.Substring(0,sample) : info;
        }

        static string CreditRole(string kind) => kind == "书籍" ? "作者" : kind == "影视" ? "导演" : "音乐人";

        // Personal credits stay in this window. Never add them to the shared people or search indexes.
        List<CreatorHit> PersonalCredits(SearchText query, string kind)
        {
            var found = new Dictionary<string,CreatorHit>();
            var credits = lib.Works.Where(w=>(kind==null || w.Kind==kind) && !WorkTypes.IsMusical(w))
                .GroupBy(w=>new { w.Kind, Creator=Catalog.WrittenCredit(w) });
            foreach (var group in credits)
            {
                var w = group.Key;
                foreach (var credit in Catalog.Byline(w.Creator,w.Kind))
                {
                    var names = credit.Forms;
                    var keys = credit.Keys;
                    if (keys.Length == 0 || query.Rank(keys) == 0 && query.Near(keys) == 0) continue;
                    var known = Catalog.SignedCreator(w.Kind,credit);
                    var key = w.Kind + "|" + (known?.Id ?? keys.Last());
                    if (!found.TryGetValue(key, out var h))
                    {
                        h = known ?? new CreatorHit { Kind=w.Kind, Name=names[0], Original=names.Length>1?names[1]:null,
                            Aliases=names, LocalOnly=true, Info="我的作品库 · 按署名匹配", DirectCredits=new List<Pick>() };
                        found.Add(key,h);
                    }
                    if (h.LocalOnly && h.Id==null && h.DirectCredits!=null)
                        h.DirectCredits.AddRange(group.Take(3-h.DirectCredits.Count).Select(Pick.From));
                }
            }
            return found.Values.OrderByDescending(h=>Catalog.PersonRank(query,h)).Take(12).ToList();
        }

        static IEnumerable<CreatorHit> PeopleResults(SearchText query, List<CreatorHit> local, List<CreatorHit> personal,
            IEnumerable<CreatorHit> remote = null)
        {
            var people = new List<CreatorHit>();
            foreach (var h in (remote ?? Enumerable.Empty<CreatorHit>()).Concat(local))
                if (!people.Any(x=>Catalog.SamePerson(x,h))) people.Add(h);
            foreach (var h in personal)
                if (!people.Any(x=>x.Kind == h.Kind && !x.ByTitle && (h.Id != null ? Catalog.SamePerson(h,x) : x.LocalOnly && Catalog.MatchesCreator(x,h.Name))))
                    people.Add(h);
            return Catalog.MarkNamesakes(people).OrderByDescending(h=>Catalog.PersonRank(query,h))
                .ThenByDescending(h=>h.LocalOnly && h.Id==null);
        }

        void FocusLookup(TextBox field)
        {
            if (!field.Focus())
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(()=>
                {
                    if (field.IsVisible && !page.IsKeyboardFocusWithin) field.Focus();
                }));
        }

        static void NavigatePeople(StackPanel list, TextBox field = null)
        {
            list.PreviewKeyDown += (o,e) =>
            {
                if (Keyboard.Modifiers!=ModifierKeys.None) return;
                if (e.Key==Key.Escape && field!=null) { e.Handled=true; field.Focus(); return; }
                if (e.Key!=Key.Up && e.Key!=Key.Down) return;
                var buttons = list.Children.OfType<Button>().Where(b=>b.Tag is CreatorHit).ToList();
                int index = buttons.IndexOf(e.Source as Button);
                if (index<0) return;
                int next = index + (e.Key==Key.Up?-1:1);
                if (next<0 && field!=null) { e.Handled=true; field.Focus(); }
                else if (next>=0 && next<buttons.Count) { e.Handled=true; buttons[next].Focus(); }
            };
        }

        static void RestorePersonFocus(Panel choices, CreatorHit selected)
        {
            if (selected!=null) choices.Children.OfType<Button>()
                .FirstOrDefault(b=>b.Tag is CreatorHit h && Catalog.SamePerson(h,selected))?.Focus();
        }

        Button PersonButton(CreatorHit h, SearchText query, DockPanel host, ScrollViewer scroll,
            Action prepare=null, Action resumed=null, bool compact=false)
        {
            var (primary, secondary) = CreatorNamesForDisplay(h);
            var button = Btn(primary, null);
            button.Tag = h;
            button.Click += (o,e) =>
            {
                prepare?.Invoke();
                double offset = scroll.VerticalOffset;
                CreatorPage(h,()=>
                {
                    // Return to the exact candidate list, without submitting the user's search again.
                    StopDiscovery();
                    discovering = true;
                    discoveryJobs = new CancellationTokenSource();
                    Sidebar();
                    resumed?.Invoke();
                    page.Content = host;
                    host.UpdateLayout();
                    button.Focus();
                    scroll.ScrollToVerticalOffset(offset);
                });
            };
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Background = B(White);
            button.Padding = new Thickness(14,11,14,11);
            var role = Card(T(CreditRole(h.Kind),12,Accent(h.Kind),true),Tint(h.Kind),8,null);
            role.VerticalAlignment = VerticalAlignment.Center;
            var lines = V(DirectoryLine(T(primary,16,Ink,true)));
            string info = string.Join(" · ",new[]{secondary,CreditInfo(h)}.Where(Data.Filled).Distinct());
            if (h.Ambiguous && Data.Filled(h.Id)) info = string.Join(" · ",new[]{info,h.Id}.Where(Data.Filled));
            System.Windows.Automation.AutomationProperties.SetHelpText(button,
                string.Join(" · ",new[]{CreditRole(h.Kind),info}.Where(Data.Filled)));
            if (Data.Filled(info)) lines.Children.Add(Gap(DirectoryLine(T(info,12,Muted)),0,2));
            if (!compact)
            {
                var titles = Catalog.CreatorPreview(h).Select(x=>Data.Filled(x.Local)?x.Local:x.Title).Where(Data.Filled).ToArray();
                if (titles.Length > 0)
                    lines.Children.Add(Gap(DirectoryLine(T(string.Join("   /   ",titles),13,GreenText)),0,4));
            }
            var action = h.Ambiguous ? T("同名 · 核对 ›",12,Rust) :
                Catalog.PersonRank(query,h)==1 ? T("近似姓名 · 核对 ›",12,Rust) : T("查看作品  ›",13,GreenText,true);
            var row = Columns("Auto","*","Auto");
            At(row,role,0);
            At(row,Gap(lines,13,0,10),1);
            At(row,action,2);
            button.Content=row;
            return Gap(button,0,0,0,6);
        }

        internal void SearchPage(bool go = false)
        {
            var net = online && !PublicOptions.Offline;
            var p = DiscoverFrame("搜作品与创作者", net ? "输入时只查本地。提交搜索后再补查在线目录，手动记录无需评分。" :
                "离线搜索作品库、本地目录和已收录的榜单。", 0);
            var mode = Name(Combo(new[] { "综合", "作品", "创作者" }, searchMode),"搜索对象");
            mode.ToolTip = "综合模式下，输入已确认的人名直接看作品目录，其他关键词按作品查找。";
            var cls = Name(Combo(new[] { "全部", "影视", "书籍", "音乐" }, searchKind),"搜索类别");
            var input = Name(Box(searchText), "发现搜索关键词");
            input.MinHeight = 38;
            input.ToolTip = "支持作品名、创作者姓名、ISBN 和目录链接。↓ 选择候选，回车查看，Esc 清空。";
            p.Tag = input;
            var box = V();
            var sc = Scroll(box);
            var results = V();
            box.Children.Add(results);

            void Start(string role = null)
            {
                searchText = input.Text.Trim();
                if (!Data.Filled(searchText) && role != null)
                {
                    mode.SelectedItem = "创作者";
                    cls.SelectedItem = role;
                    input.Focus();
                    return;
                }
                if (!ValidSearchLength(searchText))
                {
                    Notify("请输入 1–160 个字的作品名或创作者姓名。");
                    return;
                }
                if (Catalog.ReferenceInput(searchText) && !Catalog.TryCreatorReference(searchText,out _,out _)) role = null;
                searchMode = Val(mode);
                searchKind = Val(cls);
                RunSearch(searchText, role == null ? searchMode : "创作者", role ?? (searchKind == "全部" ? null : searchKind));
            }
            var controls = H(Gap(mode,8), Gap(cls,6), Gap(Btn("搜索", () => Start(), true),8));
            DockTop(p, Gap(Ends(DirectoryInput(input,"作品名、人名、链接或编号"), controls),0,0,0,8));
            DockTop(p, Gap(Wrap(Gap(T("按署名查作品",12,Muted),0,0,6),
                Small("查作者",()=>Start("书籍")), Small("查导演",()=>Start("影视")), Small("查音乐人",()=>Start("音乐"))),0,0,0,10));
            var examples = V(Gap(T("从一位创作者开始",14,Ink,true),0,10,0,9));
            bool showingExamples = false;
            async Task Examples()
            {
                if (showingExamples) return;
                var t = discoveryJobs.Token;
                showingExamples = true;
                try
                {
                    var names = new[]{"莱姆","王家卫","万能青年旅店"};
                    var suggested = await Task.Run(()=>names.Select(Catalog.KnownCreator).Where(h=>h!=null).ToList(),t);
                    if (t.IsCancellationRequested || input.Text.Length>0) return;
                    foreach (var h in suggested)
                    {
                        var link = PersonButton(h,new SearchText(h.Name),p,sc,()=>{
                            searchText=h.Name;searchMode="创作者";searchKind=h.Kind;
                        });
                        examples.Children.Add(link);
                    }
                }
                catch (Exception) when (t.IsCancellationRequested) { }
                catch { examples.Children.Add(T("输入中文译名、原文或常用别名查找作品。",13,Muted)); }
                finally { showingExamples=false; }
            }
            box.Children.Add(examples);
            NavigatePeople(results,input);
            NavigatePeople(examples,input);
            p.Children.Add(sc);

            int generation = 0;
            async void SuggestPeople()
            {
                if (page.Content!=p || discoveryJobs==null) return;
                var t = discoveryJobs.Token;
                int current = ++generation;
                results.Children.Clear();
                sc.ScrollToTop();
                string term = input.Text.Trim(), kind = Val(cls)=="全部" ? null : Val(cls);
                examples.Visibility = term.Length==0 ? Visibility.Visible : Visibility.Collapsed;
                if (term.Length==0)
                {
                    if (examples.Children.Count==1) _=Examples();
                    return;
                }
                if (!ValidSearchLength(term)) return;
                void Prepare()
                {
                    searchText = term;
                    searchKind = Val(cls);
                    searchMode = Val(mode);
                }
                var identified = CreatorMatches(term,Val(mode),kind,out var id,out var medium);
                if (identified!=null)
                {
                    string caption = medium==null ? "创作者" : CreditRole(medium);
                    string text = identified.Count>0 ? caption+"编号匹配 · "+id :
                        net ? "按回车核对"+caption+"编号，链接附带的参数会被忽略。" : "本地未收录此"+caption+"编号。可改用姓名查找。";
                    results.Children.Add(Gap(T(text,13,Muted),0,1,0,7));
                    foreach (var h in identified)
                        results.Children.Add(PersonButton(h,new SearchText(h.Name),p,sc,Prepare));
                    return;
                }
                if (Catalog.ReferenceInput(term))
                {
                    results.Children.Add(T(Catalog.ReferenceKey(term)=="" ? "暂不支持这个链接或编号。可改用作品名和创作者查找。" :
                        Data.Filled(id) ? "按回车查作品编号。若是人物，请选择「创作者」后搜索。" :
                        "按回车核对作品链接或编号，只显示准确匹配。",13,Muted));
                    return;
                }
                if(Val(mode)!="创作者" && SearchText.ExplicitWork(term))
                {
                    results.Children.Add(T("按回车查找完整题名。要浏览创作者的作品，请选择上方的署名类别。",13,Muted));
                    return;
                }
                var query = new SearchText(Catalog.PersonQuery(term));
                if (query.Key.Length == 0) return;
                var known = Catalog.KnownCreator(Catalog.PersonQuery(term),kind);
                if (known!=null)
                    results.Children.Add(PersonButton(known,query,p,sc,Prepare,compact:true));
                try
                {
                    await Task.Delay(100,t);
                    if (current!=generation) return;
                    var local = await Task.Run(()=>Catalog.LocalCreators(term,kind),t);
                    if (t.IsCancellationRequested || current!=generation) return;
                    var people = PeopleResults(query,local,PersonalCredits(query,kind)).Take(7).ToList();
                    var selected = results.IsKeyboardFocusWithin ? (Keyboard.FocusedElement as Button)?.Tag as CreatorHit : null;
                    results.Children.Clear();
                    if (people.Count>0) results.Children.Add(Gap(T("本地创作者",13,Muted),0,0,0,7));
                    foreach (var h in people.Take(6)) results.Children.Add(PersonButton(h,query,p,sc,Prepare));
                    RestorePersonFocus(results,selected);
                    if (people.Count>6)
                        results.Children.Add(Wrap(Small("查看更多创作者",()=>{mode.SelectedItem="创作者";Start();})));
                    if (people.Count==0)
                        results.Children.Add(T(Val(mode)=="创作者" ? (net ? "本地未命中。按回车联网查找这位创作者。" : "本地未命中。可试全名、原文或切换类别。") :
                            (net ? "按回车联网查作品。若是人名，请点上方的「查作者」「查导演」或「查音乐人」。" :
                            "按回车查作品。找人时也可以选择上面的署名类别。"),13,Muted));
                }
                catch (Exception) when (t.IsCancellationRequested || current!=generation) { }
                catch { results.Children.Add(T("暂时无法显示本地建议，仍可以提交搜索。",13,Muted)); }
            }
            input.PreviewKeyDown += (o,e) =>
            {
                if (e.Key==Key.Enter) { e.Handled=true; Start(); }
                var choices = examples.Visibility==Visibility.Visible ? examples : results;
                if (e.Key==Key.Down && choices.Children.OfType<Button>().FirstOrDefault() is Button first)
                { e.Handled=true; first.Focus(); }
            };
            input.TextChanged += (o,e)=>SuggestPeople();
            cls.SelectionChanged += (o,e)=>SuggestPeople();
            mode.SelectionChanged += (o,e)=>SuggestPeople();
            if (go) Start();
            else { SuggestPeople(); FocusLookup(input); input.SelectAll(); }
        }

        void RunSearch(string q,string mode,string k)=>FindResults(q,mode,k,false);
        async void FindResults(string q,string mode,string k,bool allCandidates,Action returnToWorks=null)
        {
            var referenceKey = Catalog.ReferenceKey(q);
            var identified = CreatorMatches(q,mode,k,out var id,out var medium);
            bool reference = referenceKey!=null || identified!=null;
            if (!reference && (mode=="创作者" ? Catalog.SearchKey(Catalog.PersonQuery(q)) : SearchText.TitleKey(q)).Length==0)
            { Notify(mode=="创作者" ? "请输入创作者姓名或人物编号。" : "请输入作品名或创作者姓名。"); return; }
            if (!reference && mode=="综合" && SearchText.ExplicitWork(q))mode="作品";
            if (identified!=null) { mode = "创作者"; k = medium ?? k; }
            else if (reference) mode = "作品";
            bool explicitCreator = Catalog.CreatorQuestionName(q,out var category)!=null;
            if(!reference && mode!="作品" && k==null && explicitCreator)k=category;
            var personQuery = reference ? null : Catalog.PersonQuery(q);
            var person = identified?.Count==1 ? identified[0] : reference ? null : Catalog.KnownCreator(personQuery,k);
            var net = online && !PublicOptions.Offline;
            if (referenceKey=="" && identified==null) net=false;
            bool smart = mode=="综合";
            if (smart)
            {
                bool byName = explicitCreator ||
                    q.Length>personQuery.Length && q.Contains("的") && q.StartsWith(personQuery,StringComparison.Ordinal);
                mode = person!=null || byName ? "创作者" : "作品";
            }
            if (!allCandidates && mode=="创作者" && person != null && (identified!=null || person.Id!="Q51559"))
            {
                CreatorPage(person,returnToWorks);
                return;
            }
            var query = reference ? null : new SearchText(mode=="创作者"?personQuery:q);
            var label = identified!=null ? "按编号查创作者" : reference ? "链接或编号" : q;
            var p = DiscoverFrame(label, mode + "检索   /   " + (k ?? "全部类别"), 0);
            Action leave = returnToWorks ?? (()=>SearchPage());
            var editSearch = Small(returnToWorks==null ? "‹  修改搜索" :
                returnToWorks==BackToTrailList ? "‹  返回足迹明细" : "‹  返回作品列表", leave);
            var actions = Wrap(editSearch);
            if (mode=="创作者" && !reference) actions.Children.Add(Small("按作品名搜",()=>RunSearch(q,"作品",k)));
            if (identified!=null && medium==null && Data.Filled(referenceKey))
                actions.Children.Add(Small("按作品编号查",()=>RunSearch(q,"作品",k)));
            DockTop(p,actions);
            var b = V();
            var sc = Scroll(b);
            p.Children.Add(sc);
            NavigatePeople(b);
            p.KeyDown += (o,e) =>
            {
                if (e.Key==Key.Escape || Keyboard.Modifiers==ModifierKeys.Alt && (e.Key==Key.System?e.SystemKey:e.Key)==Key.Left)
                { e.Handled=true; leave(); }
            };
            editSearch.Focus();
            var t = discoveryJobs.Token;
            try
            {
                if (mode == "作品")
                {
                    b.Children.Add(Gap(T("正在查找本地作品…",13,Muted),0,8));
                    if (smart)
                    {
                        var credits = await Task.Run(()=>Catalog.LocalCreators(q,k),t);
                        if (t.IsCancellationRequested) return;
                        var name = new SearchText(personQuery);
                        if (credits.Concat(PersonalCredits(name,k)).Any(h=>Catalog.PersonRank(name,h)>=8))
                        {
                            FindResults(q,"创作者",k,true);
                            return;
                        }
                    }
                    var report=new SearchReport();
                    var own = reference ? new List<Pick>() : lib.Works.Where(w => k==null || w.Kind==k).Select(ChineseTitles.For)
                        .Where(x=>Catalog.PickSearchRank(query,x)>0).ToList();
                    var a = referenceKey=="" ? new List<Pick>() :
                        (await Task.Run(()=>Catalog.LocalSearch(q,k,token:t),t)).Select(Pick.From).ToList();
                    if (t.IsCancellationRequested) return;
                    foreach (var x in own) if (!a.Any(y=>SameChartRecord(x,y,false))) a.Add(x);
                    RowsPage("作品搜索 · " + label, (k ?? "全部类别") + " · 核对同名作品的年份、类型和创作者。", a,
                        leave, 0, searchTerm:q, creatorHint:person,
                        searchRefresh: net ? (Func<CancellationToken,Action<List<MatchItem>>,Task<List<MatchItem>>>)((ct, first) => Catalog.Search(q,k,ct,first,report)) : null, searchReport:report, searchCategory:k ?? "全部");
                    return;
                }

                var creatorReport = new SearchReport();
                if (identified!=null)
                {
                    var status = T("正在核对创作者编号…",13,Muted);
                    b.Children.Add(Gap(status,0,5,0,10));
                    if (identified.Count==0 && net)
                    {
                        identified = await Task.Run(()=>Catalog.CreatorReference(q,k,t,creatorReport),t);
                        if (t.IsCancellationRequested) return;
                    }
                    if (identified.Count==1 && !allCandidates)
                    {
                        CreatorPage(identified[0],returnToWorks);
                        return;
                    }
                    if (identified.Count>0)
                    {
                        status.Text="编号匹配 · "+id+"   请选择作品类别";
                        foreach (var h in identified)
                            b.Children.Add(PersonButton(h,new SearchText(h.Name),p,sc));
                        return;
                    }
                    status.Text = net ? "暂未确认此创作者编号，可改用创作者姓名查找。" :
                        "本地未收录此创作者编号。可改用姓名，或开启在线目录后重试。";
                    status.Text = id + "  ·  " + status.Text;
                    if (Data.Filled(creatorReport.Note)) b.Children.Add(Gap(T(creatorReport.Note,12,Muted),0,0,0,9));
                    var options = Wrap();
                    if (medium==null && k!=null)
                        options.Children.Add(Gap(Small("查全部类别",()=>FindResults(q,"创作者",null,true,returnToWorks)),0,0,6));
                    options.Children.Add(ManualRecord(k,null,null));
                    b.Children.Add(options);
                    return;
                }
                var personal = PersonalCredits(query,k);
                var local = new List<CreatorHit>();
                bool lumet = (k==null || k=="影视") && new[]{"吕美特","卢梅特","魯梅特","鲁迈特","Sidney Lumet"}.Any(s=>query.Matches(s))
                    && Shelves.All.Any(x=>x.Id=="lumet");
                int shown = 12;
                void Draw(List<CreatorHit> hits, string message, bool complete=false)
                {
                    var selected = b.IsKeyboardFocusWithin ? (Keyboard.FocusedElement as Button)?.Tag as CreatorHit : null;
                    b.Children.Clear();
                    if (lumet) b.Children.Add(Gap(Btn("西德尼·吕美特  /  Sidney Lumet   ·   执导长片  ›", () => OpenCreatorSet(Shelves.Lumet)), 0, 0, 0, 8));
                    var people = PeopleResults(query,local,personal,hits).ToList();

                    var status = T(message,13,Muted);
                    if (message!=null) b.Children.Add(Gap(status,0,5,0,9));
                    void Resumed()
                    {
                        if (complete) return;
                        complete = true;
                        status.Text = message = "已保留离开前找到的候选。";
                        actions.Children.Add(Gap(Small("继续查找",()=>FindResults(q,mode,k,allCandidates,returnToWorks)),6));
                    }
                    foreach (var h in people.Take(shown)) b.Children.Add(PersonButton(h,query,p,sc,resumed:Resumed));
                    RestorePersonFocus(b,selected);
                    if (people.Count>shown)
                        b.Children.Add(Wrap(Small("查看更多创作者",()=>{ shown+=12; Draw(hits,message,complete); })));
                    if (complete && !lumet)
                    {
                        var manual = ManualRecord(k,null,personQuery);
                        if (people.Count==0)
                        {
                            var tip = net ? "试试原文全名，或改搜一部已知作品。也可以只记作品名和署名。" :
                                "可改搜作品名，或在「资料来源与关于」开启在线目录后重试。";
                            var alternatives = Wrap(manual);
                            if (k!=null)
                                alternatives.Children.Insert(0,Gap(Small("查全部类别",()=>FindResults(q,mode,null,true,returnToWorks)),0,2,8,2));
                            b.Children.Add(Gap(Card(V(T("没有找到匹配的创作者",15,Ink,true),Gap(T(tip,13,Muted),0,4),Gap(alternatives,0,7))),0,7));
                        }
                        else b.Children.Add(Gap(Wrap(T("没有合适的同名人物？",12,Muted),manual),0,6));
                    }
                }
                Draw(null,"正在查找本地署名…");
                local = await Task.Run(()=>Catalog.LocalCreators(q,k),t);
                if (t.IsCancellationRequested) return;
                Draw(null, net ? "正在补查在线人物目录，可以先查看本地结果。" : null, !net);
                if (net)
                {
                    var hits = new List<CreatorHit>();
                    var categories = k==null ? Data.Kinds : new[]{k};
                    var shared = Catalog.PeopleLookup(q,t,creatorReport);
                    int finished = 0;
                    bool incomplete = false;
                    async Task Lookup(string category)
                    {
                        using (var budget = CancellationTokenSource.CreateLinkedTokenSource(t))
                        {
                            budget.CancelAfter(TimeSpan.FromSeconds(16));
                            void Replace(List<CreatorHit> batch)
                            {
                                hits.RemoveAll(h=>h.Kind==category);
                                hits.AddRange(batch);
                            }
                            Task First(List<CreatorHit> batch) => Dispatcher.InvokeAsync(() =>
                            {
                                if (budget.IsCancellationRequested) return;
                                Replace(batch);
                                Draw(hits,"已有在线匹配，正在查询其他来源…");
                            }).Task;
                            try
                            {
                                var batch = await Task.Run(()=>Catalog.Creators(q,category,budget.Token,shared,creatorReport,First),t);
                                if (t.IsCancellationRequested) return;
                                Replace(batch);
                            }
                            catch { t.ThrowIfCancellationRequested(); incomplete=true; }
                            if (++finished<categories.Length && hits.Count>0)
                                Draw(hits,"其他类别仍在查询，可先打开已有结果。");
                        }
                    }
                    await Task.WhenAll(categories.Select(Lookup));
                    if (!t.IsCancellationRequested)
                        Draw(hits,Data.Filled(creatorReport.Note)?creatorReport.Note:incomplete?"部分目录未响应，已保留找到的人物。":null,true);
                }
            }
            catch (Exception) when (t.IsCancellationRequested) { }
            catch (Exception ex)
            {
                b.Children.Add(T("在线目录暂不可用：" + ex.Message, 13, Muted));
                b.Children.Add(Small("重试", () => FindResults(q,mode,k,allCandidates,returnToWorks)));
                if (mode=="作品" && !reference) b.Children.Add(Small("按创作者搜「"+q+"」",()=>RunSearch(q,"创作者",k)));
            }
        }

        static List<Pick> Unique(IEnumerable<Pick> all)
        {
            var a = new List<Pick>();
            foreach (var x in all)
                if (!a.Any(x.Same))
                    a.Add(x);
            return a;
        }

        void OpenCreatorSet(Selection s)
        {
            RowsPage(s.Name, s.Rule, s.Rows.Select(x => x.Value).ToList(), () => SearchPage(), 0, s);
        }

        static (string, string) CreatorNamesForDisplay(CreatorHit h)
        {
            string primary = Catalog.CreatorLabel(h);
            string other = new[] { h.Name, h.Original }.FirstOrDefault(n => Data.Filled(n) &&
                !string.Equals(n, primary, StringComparison.OrdinalIgnoreCase));
            return (primary, other);
        }

        internal void CreatorPage(CreatorHit h, Action back=null)
        {
            var local = h.ByTitle ? Data.Copy(h.DirectCredits ?? new List<Pick>()) :
                h.LocalOnly && h.Id==null ? new List<Pick>() : Catalog.LocalCredits(h);
            if (!h.ByTitle && !h.ByReference && !h.Ambiguous && (h.LocalOnly || Catalog.KnownCreatorId(h.Id,h.Kind)!=null || Catalog.KnownCreatorId(h.MusicBrainzId,h.Kind)!=null))
            {
                var personal = lib.Works.Where(w=>w.Kind==h.Kind && WorkTypes.Of(w)!=WorkTypes.Musical &&
                    Catalog.MatchesCreator(h,Catalog.WrittenCredit(w))).Select(Pick.From).ToList();
                if (personal.Count>0)
                {
                    local.AddRange(Data.Copy(personal));
                    local=Catalog.OrderCredits(h,Array.Empty<Pick>(),local);
                }
            }
            var (primary, secondary) = CreatorNamesForDisplay(h);
            var desc = string.Join("   ·   ",new[]{ CreditRole(h.Kind), secondary,
                h.ByReference ? "编号匹配" : null, CreditInfo(h) }.Where(Data.Filled).Distinct());
            RowsPage(primary,desc,local,back ?? (()=>SearchPage()),0,creator:h);
        }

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

        internal void RowsPage(string title, string sub, List<Pick> all, Action back, int tab, Selection set = null, CreatorHit creator=null, string searchTerm=null, CreatorHit creatorHint=null, Func<CancellationToken,Action<List<MatchItem>>,Task<List<MatchItem>>> searchRefresh=null, SearchReport searchReport=null, string searchCategory=null, ResultPosition position=null)
        {
            bool canFetch = online && !PublicOptions.Offline && creator?.LocalOnly!=true;
            bool awaiting = searchRefresh!=null || creator!=null && canFetch;
            bool updating = false;
            var category = searchCategory=="全部" ? null : searchCategory ?? (searchKind=="全部" ? null : searchKind);
            var originalCredits = creator==null ? null : all.ToList();
            var p = DiscoverFrame(title, sub, tab);
            var t = discoveryJobs.Token;
            var listBack = Small(back==BackToTrailList ? "‹  返回足迹明细" : "‹  返回", back);
            var top = Wrap(listBack);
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
            string listForm(Pick x) => artistDirectory && x.Track && x.Item?.Key?.StartsWith("/apple/")==true ?
                "单曲发行" : WorkTypes.Normalize(x.Kind,x.Form);
            bool HasMedium(string medium) => creator?.Kind == medium || searchTerm != null && category == medium ||
                all.Any(x => x.Kind == medium);
            musicForm.Visibility = tab==0 && set==null && HasMedium("音乐") ? Visibility.Visible : Visibility.Collapsed;
            kindBox.Visibility=creator==null && (searchTerm==null || category==null) ? Visibility.Visible : Visibility.Collapsed;
            var findSongs=Small("联网补查歌曲",null);
            var sites = new List<string>
            {
                searchTerm!=null ? "相关度优先" : creator==null ? "原单顺序" :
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
            DockTop(p, Gap(Ends(V(summary, sourceStatus, prog), pager),0,3,0,7));
            sourceStatus.Visibility = canFetch && (creator!=null || searchRefresh!=null) ? Visibility.Visible : Visibility.Collapsed;
            var box = V();
            var sc = Scroll(box);
            p.Children.Add(sc);
            var cards=new System.Windows.Controls.Primitives.UniformGrid {Columns=1,HorizontalAlignment=HorizontalAlignment.Stretch};
            if(creator!=null) sc.SizeChanged+=(o,e)=>cards.Columns=e.NewSize.Width>=760 ? 2 : 1;
            const int size = 8;
            int num = position?.Page ?? 0;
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
                                draw();
                        }));
                    }
                }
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
                return original.Where(x => (tab != 2 || Wished(x)) && (hide.IsChecked!=true || Experienced(x)==null)
                    && (Val(kindBox) == "全部类别" || x.Kind == Val(kindBox))
                    && (musicForm.SelectedIndex<=0 || listForm(x)==Val(musicForm))
                    && (term == null ? directoryText.Contains(x) : term.Key.Length==0 || term.Matches(new[]{x.Title,x.Local,x.By,x.Year,x.Item?.Original,x.Item?.ChineseName,
                        x.Item?.CollectionName,x.Item?.Publisher,x.Item?.Translator,x.Item?.Isbn}.Concat(Catalog.WorkAliases(x)).ToArray())
                        || Catalog.PickSearchRank(term,x)>0)).ToList();
            };
            draw = () =>
            {
                if (t.IsCancellationRequested)
                    return;
                if (!directoryText.Ready(original, within.Text, t, draw, () =>
                    { summary.Text = "筛选未完成，可清空关键词重试。"; }))
                {
                    summary.Visibility = Visibility.Visible;
                    summary.Text = "正在筛选目录…";
                    fetch.IsEnabled = prev.IsEnabled = next.IsEnabled = jump.IsEnabled = box.IsEnabled = false;
                    firstRow = null;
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
                    if (original.Count>0 && (tab!=2 || original.Any(Wished)))
                    {
                        var reset = Small("重置筛选", () => {
                            updating = true;
                            within.Clear();
                            hide.IsChecked = false;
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
                    var container=creator!=null ? (Panel)cards : box;
                    if(creator!=null) right.VerticalAlignment=VerticalAlignment.Center;
                    container.Children.Add(Gap(Card(Ends(info, right), White, creator==null ? 9 : 6), 0, 0, 6, 6));
                }

                if (shown.Count>0 && num+1==pages && !awaiting && (creator!=null || searchTerm!=null))
                    box.Children.Add(Gap(Wrap(T("没找到要记录的作品或版本？",12,Muted),
                        ManualRecord(creator?.Kind ?? category,searchTerm,creator?.Name)),0,5));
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
            draw();
            if (creator!=null || searchTerm!=null) FocusLookup(within);
            if (position!=null)
            {
                p.UpdateLayout();
                sc.ScrollToVerticalOffset(position.Offset);
            }
            if (searchRefresh != null) _=UpdateSearchResults();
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
                    sourceStatus.Text=!final ? "已有在线匹配，可先查看；正在合并更多目录…" : all.Count>0 ? "已合并本地与在线目录 · "+all.Count+" 项" : "未找到可确认的作品。可试原名、年份或去掉部分关键词。";
                    if(final && Data.Filled(searchReport?.Note))sourceStatus.Text+="\n"+searchReport.Note;
                    draw();
                }
                try
                {
                    var found=await searchRefresh(t, first=>Dispatcher.BeginInvoke(new Action(()=>Display(first,false))));
                    Display(found,true);
                }
                catch (Exception) when (t.IsCancellationRequested) { }
                catch
                {
                    complete=true;
                    awaiting=false;
                    draw();
                    sourceStatus.Text=all.Count==0 ? "在线目录暂不可用，本地也没有匹配。请稍后重试。" : "部分在线目录不可用，已保留找到的作品。";
                }
            }
            if(creator!=null)
            {
                sourceStatus.Text=canFetch ? (all.Count>0 ? "已显示本地目录，正在更新…" : "正在读取作品目录…") :
                    all.Count>0 ? "本地收录" : "本地暂无收录";
                if(canFetch) _=refreshDirectory();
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
                            ReplaceCandidates(now);draw();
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
                    draw();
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
                    if (!t.IsCancellationRequested && redraw) draw();
                }
            }
            if (canFetch && all.Any(x => Data.Filled(x.Imdb) && !Scores(x).ContainsKey("IMDb")))
                BatchImdb();
            async void BatchImdb()
            {
                try
                {
                    if(!System.IO.File.Exists(System.IO.Path.Combine(Catalog.CacheDir,"imdb-ratings.tsv.gz")))return;
                    var a = await Catalog.ImdbMany(all.Select(x => x.Imdb), t);
                    if (t.IsCancellationRequested)
                        return;
                    foreach (var x in all)
                    {
                        Rating r;
                        if (Data.Filled(x.Imdb) && a.TryGetValue(x.Imdb, out r))
                            Scores(x)["IMDb"] = r;
                    }

                    draw();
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

        void Preview(Pick x, Action restoreList, Selection set = null, bool localOnly = false, Action<string> explore = null)
        {
            bool canFetch = online && !PublicOptions.Offline && !localOnly;
            var root = BasePage();
            void back()
            {
                if (page.Content != root) return;
                StopPreview();
                restoreList();
            }
            var backButton = Small("‹  返回作品列表", back);
            backButton.ToolTip = "返回刚才浏览的位置（Alt + ←）";
            DockTop(root, Gap(Wrap(backButton, Gap(T("发现  /  作品资料", 13, Muted), 12, 0)), 0, 0, 0, 12));
            root.PreviewKeyDown += (o, e) =>
            {
                if (e.Key==Key.Escape || Keyboard.Modifiers == ModifierKeys.Alt && (e.Key == Key.System ? e.SystemKey : e.Key) == Key.Left)
                { e.Handled = true; back(); }
            };
            var body = V();
            var footer = Gap(Wrap(), 0, 10, 0, 0);
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);
            root.Children.Add(Scroll(body));
            var heading = ChineseTitles.Label(x, canFetch, 23, Ink);
            var head=V(T(WorkTypes.Normalize(x.Kind,x.Form) ?? x.Kind,12,Accent(x.Kind),true),Gap(heading,0,3),
                T(string.Join("  ·  ", new[] { x.Year, x.By, x.Item?.CollectionName }.Where(Data.Filled).Distinct()),13,Muted));
            if(x.Display!=x.Title) head.Children.Add(T(x.Title,13,Muted));
            var recorded = Experienced(x);
            if (recorded != null && Data.Filled(WorkTimes(recorded))) head.Children.Add(Gap(T(WorkTimes(recorded), 12, Muted), 0, 5));
            if (Data.Link(x.ImportedSource))head.Children.Add(Small(x.ImportedScore+" · 查看出处 ↗",()=>Browse(this,x.ImportedSource)));
            if (Data.Link(x.Url))
                head.Children.Add(Gap(Wrap(Small("作品资料原页 ↗", () => Browse(this, x.Url))),0,6));
            var hero=Columns("Auto","*");
            At(hero,head,1);
            var coverImage=new Image {Width=76,Height=x.Kind=="音乐" ? 76 : 104,
                Stretch=System.Windows.Media.Stretch.Uniform,Visibility=Visibility.Collapsed};
            At(hero,Gap(coverImage,0,0,14),0);
            body.Children.Add(Card(hero,Tint(x.Kind),16,null));
            var project=Catalog.ProjectStatus(x);
            if(project!=null) body.Children.Add(Gap(Card(V(T(project,16,Ink,true),
                Wrap(Small("英国电影协会（BFI）项目资料 ↗",()=>Browse(this,Catalog.HitchcockProjectsSource)))),White,12),0,10));
            var memberships = Shelves.Public.Select(s => new { s, r = s.Rows.FirstOrDefault(y => x.Same(y.Value)) }).Where(a => a.r.Value != null).ToList();
            if (memberships.Count != 0)
            {
                var tags = Wrap();
                foreach (var a in memberships)
                    tags.Children.Add(Gap(Small(a.s.Label + " · " + Shelves.Position(a.r.Key), () =>
                    {
                        OpenList(a.s);
                    }), 0, 2, 5));
                body.Children.Add(Gap(tags, 0, 7));
            }

            var scores=Wrap();
            foreach (var r in Scores(x).Values)
                scores.Children.Add(Gap(Small(RateText(r) + "  ↗", () => Browse(this, r.Url)),0,3,5));
            body.Children.Add(scores);
            var status = T("正在核对作品版本…", 12, Muted);
            body.Children.Add(Gap(status, 0, 9));
            void ShowSelectedCover(Snapshot snapshot)
            {
                var image=Pictures.Safe(snapshot?.Thumbnail);
                if(image!=null){coverImage.Source=image;coverImage.Visibility=Visibility.Visible;}
            }
            Snapshot remembered=null;
            var lens = new Lens(this, canFetch, snap => { RememberPreview(x, snap, recorded); remembered=snap; ShowSelectedCover(snap); });
            if(x.Kind=="书籍")lens.MatchChanged+=m=>{
                if(m==null || Catalog.SameBookEdition(m,x.Item))return;
                coverImage.Visibility=Visibility.Collapsed;
                scores.Visibility=Visibility.Collapsed;
            };
            lens.MediumFilter = x.Form;
            body.Children.Add(lens);
            lens.Visibility = Visibility.Collapsed;
            var ct = new CancellationTokenSource();
            var token = ct.Token;
            async Task loadCover()
            {
                try
                {
                    var key=PickKey(x);
                    matched.TryGetValue(key,out var entry);
                    if(!directoryCovers.TryGetValue(key,out var bytes))bytes=Catalog.CachedPoster(x) ?? await Catalog.DirectoryArtwork(x,token,entry);
                    var picture=Pictures.Safe(bytes);
                    if (bytes!=null && !token.IsCancellationRequested) directoryCovers[PickKey(x)]=bytes;
                    if(picture!=null && !token.IsCancellationRequested && lens.Current==null)
                    { coverImage.Source=picture; coverImage.Visibility=Visibility.Visible; }
                }
                catch { }
            }
            int generation=libraryGeneration;
            closePreview = () =>
            {
                try
                {
                    var current=recorded==null ? null : lib.Works.FirstOrDefault(w=>w.Id==recorded.Id)?.External?.Item;
                    bool replaced=Catalog.DoubanBook(current) && current.Douban!=recorded?.External?.Item?.Douban &&
                        current.Douban!=lens.Current?.Item?.Douban;
                    if(!replaced && generation==libraryGeneration && lens.Current!=remembered)
                        RememberPreview(x,lens.Current,recorded);
                }
                catch (Exception ex) { Notify("资料保存失败：" + ex.Message); }
                finally { ct.Cancel(); lens.Stop(); ct.Dispose(); StartChartQueue(); }
            };
            var seen = Experienced(x);
            if (seen == null)
            {
                Button wish = null;
                wish = Small(Wished(x) ? "移出待体验" : "＋ " + Want(x.Kind), () =>
                {
                    ToggleWish(x);
                    wish.Content = Wished(x) ? "移出待体验" : "＋ " + Want(x.Kind);
                });
                footer.Children.Add(wish);
                footer.Children.Add(Gap(Btn("＋ " + Done(x.Kind), () =>
                {
                    var snap = lens.Current;
                    RecordDiscovered(x, snap, restoreList, set, () => lens.Current);
                }, true), 6));
            }
            else
                footer.Children.Add(Btn("编辑我的记录", () =>
                {
                    RecordDiscovered(x, lens.Current, restoreList, set, () => lens.Current);
                }, true));
            if (CreatorButton(x.By,x.Kind,explore??(name=>DiscoveryCreator(x.Kind,name))) is Button exploreButton)
                footer.Children.Add(Gap(exploreButton,6));
            async Task load()
            {
                if(project!=null) { status.Text="BFI 将本作收录于希区柯克未完成项目。"; return; }
                if(canFetch && !(x.Kind=="书籍" && set!=null && x.Item==null)) _=loadCover();
                try
                {
                    var stored = Experienced(x)?.External;
                    if (stored == null) previewSnapshots.TryGetValue(PickKey(x), out stored);
                    if (stored?.Item != null && !Catalog.BookWorkDirectory(stored.Item) && !Catalog.DirectoryOnly(stored.Item))
                    {
                        lens.Visibility = Visibility.Visible; status.Visibility = Visibility.Collapsed;
                        ShowSelectedCover(stored);
                        lens.Bind(x.Display,x.Kind,x.By,stored);
                        if(!lens.Working && recorded?.External==stored)remembered=lens.Current;
                        return;
                    }
                    // A background score look-up can return a reference edition.
                    // Opening the list must still let the reader choose their printing.
                    if(canFetch && x.Kind=="书籍" && set!=null && recorded==null &&
                        (x.Item==null || Catalog.BookWorkDirectory(x.Item)))
                    {
                        var seed=Catalog.ChartSeed(x);
                        lens.Visibility=Visibility.Visible;
                        status.Visibility=Visibility.Collapsed;
                        lens.Search(Catalog.LookupTitle(Data.Filled(x.Local)?x.Local:x.Title),"书籍",x.By,true,seed:seed);
                        return;
                    }
                    matched.TryGetValue(PickKey(x), out var m);
                    if(m==null && x.Kind=="书籍" && x.Item==null) m=Catalog.ChartItem(x) ?? Catalog.LocalItem(x);
                    if (m == null && canFetch)
                    {
                        try { m = await Catalog.ResolvePick(x, token); }
                        catch when (!token.IsCancellationRequested && (x.Item!=null || Catalog.ChartItem(x)!=null)) { }
                    }
                    if (m==null) m=x.Item ?? Catalog.ChartItem(x);
                    if (token.IsCancellationRequested)
                        return;
                    if (m != null)
                    {
                        matched[PickKey(x)] = m;
                        ChineseTitles.FromMatch(x, m);
                        heading.Text = ChineseTitles.Caption(x);
                        lens.Visibility = Visibility.Visible;
                        status.Visibility = Visibility.Collapsed;
                        lens.Inspect(m);
                    }
                    else
                        status.Text = "未取得能确认是同一版本的公开评论。仍可加入待体验或写手记。";
                }
                catch
                {
                    if (!token.IsCancellationRequested)
                        status.Text = "在线目录暂不可用，没有用相似作品的评分代替。";
                }
            }
            page.Content = root;
            root.UpdateLayout();
            backButton.Focus();
            _ = load();
        }
    }
}
