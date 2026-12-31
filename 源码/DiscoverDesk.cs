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
            Data.Filled(w.Date) ? "体验于 " + w.Date : null, includeTime ? null : CinemaVisit.Label(w.Cinema,w.ReRelease) }.Where(Data.Filled));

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
        EntryDraft recordDraft;
        Func<bool> editionChanged;
        bool EditingRecord => recordEditor != null && page.Content == recordEditor;
        internal bool HasDraft => EditingRecord && (recordDraft.Changed || editionChanged());
        bool MayLeaveRecord()
        {
            if (!EditingRecord) return true;
            if (editionChanged() && !Confirm(this, "草稿保留手记和附件，选中的版本需要重新确认。仍要离开吗？")) return false;
            return recordDraft.Leave(this);
        }

        void RecordDiscovered(Pick pick, Snapshot snapshot, Action restoreList, Selection set = null, Func<Snapshot> latest = null)
            => OpenDiscoveredEditor(pick, snapshot, restoreList, set, latest, false, false);

        void OpenDiscoveredEditor(Pick pick, Snapshot snapshot, Action restoreList, Selection set, Func<Snapshot> latest,
            bool again, bool separate)
        {
            var origin = page.Content;
            if (snapshot == null) previewSnapshots.TryGetValue(PickKey(pick), out snapshot);
            var identity = Catalog.EditionCandidate(snapshot?.Item) ? Pick.From(snapshot.Item) : pick;
            var matches = EntryMatches(identity);
            var existing = !separate && matches.Count == 1 && Experienced(pick)?.Id == matches[0].Id ? matches[0] : null;
            var initialSnapshot = existing?.External;
            var work = existing == null ? NewChartWork(pick, snapshot == null ? BatchSnapshot(pick) : Data.Copy(snapshot)) :
                again ? Experience.Again(existing) : Data.Copy(existing);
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
            void Switch(bool repeat, bool another)
            {
                if (page.Content != root || !MayLeaveRecord()) return;
                Cancel();
                OpenDiscoveredEditor(pick, snapshot, restoreList, set, latest, repeat, another);
            }
            var headerText = existing == null ? "标记为" + Done(pick.Kind) : again ? "再记一次" : "编辑我的记录";
            var heading = V(HeadingText(headerText, 25), Gap(ChineseTitles.Label(pick, online, 19, Ink), 0, 8),
                T(again ? "沿用作品资料，原手记和附件保留在历史中。其他版本请另存为新作品。" : "评分和感想可以以后再补。", 12, Muted));
            FrameworkElement title = heading;
            if (existing != null) title = Ends(heading, Wrap(
                Small(again ? "编辑原记录" : "再记一次", () => Switch(!again, false)),
                Small("另存为新作品", () => Switch(false, true))));
            DockTop(root, Gap(title, 0, 0, 0, 12));
            Lens editions=null;
            bool changedEdition=false;
            string context = existing == null ? EntryMatch.DiscoveryKey(pick) : NoteContext(work);
            var fields = Forms.ExperienceFields(this, work, out var apply, out var draft, context, "发现 · " + headerText);
            if(work.Kind=="书籍" && !again)
            {
                var originalEdition=snapshot ?? work.External;
                var m=originalEdition?.Item;
                var choice=V();
                Grid header=null;
                bool hasEdition=Catalog.EditionCandidate(m);
                var known=hasEdition ? new List<MatchItem>() : Catalog.VerifiedBookEditions(Catalog.BookLookupSeed(pick),pick.Title).ToList();
                var choose=Small(hasEdition ? "换个版本" : known.Count>0 ? "选择版本" : "查找版本",()=>{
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
                        if(hasEdition)editions.ChooseBook(m);
                        else editions.SearchBook(pick);
                    }
                    choice.Visibility=Visibility.Visible;
                    choice.BringIntoView();
                });
                var description=hasEdition ? Catalog.EditionSource(m)+" · "+m.Line : "请核对作品名称和作者";
                if(known.Count>0)
                    description="可选版本  ·  "+string.Join("  ·  ",new[]{known[0].Publisher,known[0].Year,known[0].Binding,
                        known.Count>1 ? "共 "+known.Count+" 版" : "ISBN "+known[0].Isbn}.Where(Data.Filled));
                var summary=V(T(description,12,Muted));
                header=Ends(summary,choose);
                if(hasEdition)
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
            recordEditor = root;
            recordDraft = draft;
            editionChanged = () => changedEdition;
            root.Unloaded += (s,e) => {
                if (recordEditor == root && page.Content != root) { recordEditor = null; recordDraft = null; editionChanged = null; }
            };
            fields.MaxWidth = 760;
            fields.HorizontalAlignment = HorizontalAlignment.Stretch;
            var error = T("", 12, Rust);
            error.Visibility = Visibility.Collapsed;
            var save = Btn(existing == null ? "保存到作品库" : again ? "保存本次体验" : "保存修改", () =>
            {
                if (page.Content != root) return;
                try
                {
                    if (!apply()) return;
                    if (existing == null)
                    {
                        work.ChartLookupQueued = online && NeedsChartLookup(work);
                    }
                    var selected = editions?.Current ?? latest?.Invoke() ?? snapshot;
                    if(editions!=null && (editions.Picked==null || editions.ChoosingBook))
                    {
                        error.Text="请先选一个版本，或收起选版继续保存原记录。";
                        error.Visibility=Visibility.Visible;
                        return;
                    }
                    // A late preview can supplement this edition, but it
                    // cannot change a previous entry to another cut or release.
                    if (existing != null)
                    {
                        var live = lib.Works.FirstOrDefault(w => w.Id == existing.Id);
                        Data.Check(live != null, "原记录已不在作品库。请返回列表核对，手记可保留在草稿中。");
                        if (changedEdition && selected?.Item != null)
                            Data.Check(!EntryMatches(Pick.From(selected.Item)).Any(w => w.Id != existing.Id),
                                "这版书已在作品库里，请核对后再保存。");
                        else if (again || selected == initialSnapshot || selected?.Item == null ||
                            WorkTypes.DifferentMedium(live, work) || !EntryMatch.Possible(Pick.From(selected.Item), live))
                            selected = null;
                    }
                    else if (!changedEdition && snapshot?.Item != null && selected != snapshot &&
                        (selected?.Item == null || !EntryMatch.Possible(Pick.From(selected.Item), work)))
                        selected = snapshot;
                    var candidate = work;
                    if (existing == null && changedEdition && Catalog.EditionCandidate(selected?.Item))
                    {
                        // Returning from duplicate review must not leave this
                        // edition's name behind if the user retracts the choice.
                        candidate = Data.Copy(work);
                        candidate.Attachments = work.Attachments;
                        candidate.Title = Catalog.RelatedBook(Catalog.BookLookupSeed(pick),selected.Item) ?
                            NewBookTitle(pick,selected.Item,work.Title) : selected.Item.Name;
                        candidate.Creator = Data.Filled(selected.Item.Who) ? selected.Item.Who : work.Creator;
                    }
                    var chosen = candidate;
                    if (existing == null && !separate && !EntryMatch.Prepare(this, candidate, out chosen,
                        selected?.Item == null ? null : Pick.From(selected.Item))) return;
                    if (chosen.Id != work.Id) selected = null;
                    // A new entry is dated when confirmed, including a session left open overnight.
                    if (existing == null || again) chosen.RecordedAt = Experience.Now;
                    SaveWork(chosen, false, selected);
                    draft.Saved(this);
                    if(changedEdition && selected!=null && Catalog.EditionCandidate(selected.Item))
                        RememberPreview(pick,selected,null);
                    StopPreview();
                    Sidebar();
                    restoreList();
                    StartChartQueue();
                }
                catch (Exception ex) { error.Text = ex.Message; error.Visibility = Visibility.Visible; }
            }, true);
            var foot = V(error, Gap(Wrap(Btn("取消", () => { if (MayLeaveRecord()) Cancel(); }), save), 0, 6));
            DockPanel.SetDock(foot, Dock.Bottom); root.Children.Add(foot);
            root.Children.Add(Scroll(Card(fields)));
            root.PreviewKeyDown += (o,e) =>
            {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
                { e.Handled = true; save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, save)); }
                else if (e.Key == Key.Escape || Keyboard.Modifiers == ModifierKeys.Alt && (e.Key == Key.System ? e.SystemKey : e.Key) == Key.Left)
                { e.Handled = true; if (MayLeaveRecord()) Cancel(); }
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
                if(lib.Plans.Count!=0 && lib.Wishes.Any(x=>SameChartRecord(p,x,false) && Data.Filled(lib.Plan(x)?.Reason)) &&
                    !Confirm(this,"移出待体验也会移除该条私人备注。继续吗？"))return;
                ChangeDiscovery(n =>
                {
                    if (Wished(p))
                        n.RemoveWishes(x=>SameChartRecord(p,x,false));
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
                    if (stored?.Item != null && !Catalog.BookWorkDirectory(stored.Item) && !Catalog.DirectoryOnly(stored.Item) &&
                        !(recorded==null && x.Kind=="书籍" && stored.ReferenceEdition))
                    {
                        lens.Visibility = Visibility.Visible; status.Visibility = Visibility.Collapsed;
                        ShowSelectedCover(stored);
                        lens.Bind(x.Display,x.Kind,x.By,stored);
                        if(!lens.Working && recorded?.External==stored)remembered=lens.Current;
                        return;
                    }
                    // A background score look-up can return a reference edition.
                    // Opening the list must still let the reader choose their printing.
                    if(x.Kind=="书籍" && recorded==null && (x.Item==null || Catalog.BookWorkDirectory(x.Item)))
                    {
                        lens.Visibility=Visibility.Visible;
                        status.Visibility=Visibility.Collapsed;
                        lens.SearchBook(x);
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
