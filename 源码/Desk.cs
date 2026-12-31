using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Threading;
using Microsoft.Win32;
using static Journal.UI;

namespace Journal
{
    public class Row : System.ComponentModel.INotifyPropertyChanged
    {
        public string Id { get; set; }

        // A pixel-scrolling list with mixed row heights may ask for all item
        // identities. Resolve catalog titles and format dates only for bound rows.
        readonly Work work;
        readonly bool online;
        Pick source;
        string recordedDate, recordedTime, sub;
        string shown;
        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
        public string Title
        {
            get
            {
                if (source == null)
                {
                    source = ChineseTitles.For(work);
                    var known = ChineseTitles.Known(source);
                    shown = known ?? ChineseTitles.Suggested(source) ?? (Data.Filled(source.Local) ? source.Local : source.Title);
                    if (online && known == null && !stop.IsCancellationRequested) _ = Localize();
                }
                return shown;
            }
        }

        async System.Threading.Tasks.Task Localize()
        {
            string z;
            try { z = await ChineseTitles.Get(source, stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            if (!stop.IsCancellationRequested && z != null && z != shown)
            {
                shown = z;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs("Title"));
            }
        }

        public string Date { get; set; }
        public string ExperienceTime { get; set; }
        public bool HasExperienceTime => Data.Filled(ExperienceTime);
        public string RecordedDate
        {
            get => recordedDate ?? (recordedDate = Experience.RecordedDay(work.RecordedAt ?? work.RecordedOn));
            set => recordedDate = value;
        }
        public string RecordedLabel => HasRecordedDate ? "记录于 " + RecordedDate : "";
        public string RecordedTime
        {
            get
            {
                var at = work.RecordedAt ?? work.RecordedOn;
                return recordedTime ?? (recordedTime = Data.Filled(at) ? "记录于 " + Experience.When(at) : "");
            }
            set => recordedTime = value;
        }
        public bool HasRecordedDate => Data.Filled(RecordedDate);
        public bool HasTimes => HasRecordedDate || HasExperienceTime;
        public string Tint => UI.ColorFor(UI.Tint(work.Kind));
        public string Sub
        {
            get => sub ?? (sub = string.Join(" · ", new[] { WorkTypes.Of(work) ?? work.Kind, CinemaVisit.Summary(work), work.Creator }.Where(Data.Filled)));
            set => sub = value;
        }
        public string ShortReview { get; set; }
        public bool HasShortReview => Data.Filled(ShortReview);
        readonly decimal? score;
        public string Score => Data.ScoreText(score);
        public IEnumerable<double> StarFills => Stars(score);
        public ImageSource StarImage => CardArtwork.Rating(score);
        public ImageSource Jacket => Poster ?? CardArtwork.MissingCover(work.Kind);

        internal static IEnumerable<double> Stars(decimal? score)
        {
            if (!score.HasValue) return null;
            return Enumerable.Range(0, 5).Select(i => (double)Math.Max(0m, Math.Min(1m, score.Value / 2m - i)));
        }

        byte[] thumb;
        readonly HomePosters posters;
        readonly int position;
        readonly CancellationToken stop;
        Func<Work,Task<byte[]>> loadCover;
        ImageSource poster;
        public ImageSource Poster
        {
            get
            {
                if (posters == null && poster == null && thumb != null) poster = Pictures.Safe(thumb, 220);
                posters?.LookAhead(position);
                var image = posters == null ? poster : posters.Get(thumb);
                if (image == null && loadCover != null && !stop.IsCancellationRequested)
                {
                    var load = loadCover;
                    loadCover = null;
                    _ = ShowCover(load);
                }
                return image;
            }
        }

        async Task ShowCover(Func<Work,Task<byte[]>> load)
        {
            var prior = thumb;
            var bytes = await load(work);
            if (ReferenceEquals(thumb, prior) && !stop.IsCancellationRequested) UpdateCover(bytes);
        }

        internal void UpdateCover(byte[] bytes)
        {
            if (bytes == null) return;
            var image = posters == null ? Pictures.Safe(bytes, 220) : posters.Get(bytes);
            if (image == null) return;
            thumb = bytes;
            loadCover = null;
            if (posters == null) poster = image;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Poster)));
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Jacket)));
        }

        public Row(Work w, bool online = false, Func<Task<byte[]>> loadCover = null)
            : this(w, online, loadCover == null ? null : _ => loadCover(), null, CancellationToken.None) { }

        internal Row(Work w, bool online, Func<Work,Task<byte[]>> loadCover, HomePosters posters, CancellationToken stop, int position = -1)
        {
            this.posters = posters;
            this.position = position;
            this.stop = stop;
            Id = w.Id;
            thumb = w.External?.Thumbnail;
            this.loadCover = loadCover;
            work = w;
            this.online = online;
            Date = Experience.TimeLabel(w.Date);
            ExperienceTime = Data.Filled(w.Date) ? "体验于 " + w.Date : "";
            score = w.Score;
            ShortReview = w.Impression;
        }
    }

    partial class Desk : Window
    {
        Library lib;
        readonly string path;
        internal string LibraryPath => path;
        string kind = null, term = "", openId = null;
        string typeFilter = WorkTypes.All;
        int order = 0;
        readonly Grid frame = Columns("202", "*");
        readonly ContentControl rail = new ContentControl(), page = new ContentControl();
        readonly TextBlock noticeText = T("", 14, "#FFFFFF", true);
        readonly Border notice;
        readonly DispatcherTimer noticeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        TextBox finder;
        ListBox list;
        bool gallery;
        HomeItems<Row> shownRows;
        TextBlock resultText;
        string libraryStatus;
        void ShowLibraryStatus(string message = null)
        {
            libraryStatus = message;
            resultText.Text = message ?? shownRows.Count + (list.ActualWidth < 568 ? "部" : "部作品");
        }
        FrameworkElement blank;
        Lens details;
        readonly bool online;
        readonly CancellationTokenSource coverStop = new CancellationTokenSource();
        readonly SemaphoreSlim coverSlots = new SemaphoreSlim(3);
        readonly Dictionary<string,Task<byte[]>> coverRequests = new Dictionary<string,Task<byte[]>>();
        readonly Dictionary<string,DateTime> coverMisses = new Dictionary<string,DateTime>();
        public Desk(string path, Library l, bool online = true)
        {
            this.path = path;
            this.online = online;
            coverSave.Tick += (o,e) => SaveCoversInBackground();
            Closing += (o,e)=>{ if(!MayLeaveRecord())e.Cancel=true; };
            Loaded += (o, e) => { QueueDirectoryRepairs(); StartChartQueue(); StartScheduledBackup(); };
            Closed += (o, e) =>
            {
                scheduledBackupTimer.Stop();
                coverStop.Cancel();
                // Preparation never calls the dispatcher. Drain its uncommitted file before exit.
                try { preparing?.GetAwaiter().GetResult().Dispose(); }
                catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("取消自动保存 " + ex.GetType().Name); }
                FlushCovers();
                coverSave.Stop();
                noticeTimer.Stop();
                footprints?.Stop();
                details?.Stop();
                StopNine();
                StopDiscovery();
            };
            lib = l;
            Catalog.IndexLibrary(lib.Works);
            // Only embedded read-only tables, no network or private search results.
            if (lib.Works.Count>0)
                ContentRendered += StartDetailIndexes;
            LoadAppearance();
            Title = "阅视听 · " + PublicOptions.Version;
            Width = Math.Min(1216, SystemParameters.WorkArea.Width);
            Height = Math.Min(838, SystemParameters.WorkArea.Height);
            MinWidth = 765;
            MinHeight = 500;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Content = frame;
            At(frame, rail, 0);
            At(frame, new Border { Child = backdrop, ClipToBounds = true, IsHitTestVisible = false }, 1);
            At(frame, page, 1);
            var mark = T("✓", 17, "#C0E9D0", true);
            var message = new DockPanel();
            message.Children.Add(Gap(mark, 0, 0, 10));
            message.Children.Add(noticeText);
            notice = Card(message, "#24483E", 12, "#507A68");
            notice.Margin = new Thickness(16, 0, 16, 16);
            notice.MaxWidth = 490;
            notice.HorizontalAlignment = HorizontalAlignment.Center;
            notice.VerticalAlignment = VerticalAlignment.Bottom;
            notice.IsHitTestVisible = false;
            notice.Visibility = Visibility.Collapsed;
            AutomationProperties.SetLiveSetting(noticeText, AutomationLiveSetting.Polite);
            noticeTimer.Tick += (o, e) => { noticeTimer.Stop(); notice.Visibility = Visibility.Collapsed; };
            At(frame, notice, 1);
            ShowHome();
            PreviewKeyDown += (o, e) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.Control)
                    return;
                if(e.Key==Key.K)
                {
                    e.Handled=true;
                    QuickFind();
                    return;
                }
                if(EditingRecord && (e.Key==Key.N || e.Key==Key.F))
                {
                    e.Handled=true;
                    Notify("请先保存或取消当前记录。");
                    return;
                }
                if (e.Key == Key.N)
                {
                    e.Handled = true;
                    Add();
                }
                else if (e.Key == Key.F)
                {
                    e.Handled = true;
                    if (footprints != null) { footprints.Search(); return; }
                    if (discovering && page.Content is FrameworkElement current && current.Tag is TextBox field)
                    {
                        field.Focus();
                        field.SelectAll();
                        return;
                    }
                    if (openId != null || discovering || appearancePage)
                        ShowHome();
                    var search = nineSearch ?? finder;
                    search.Focus();
                    search.SelectAll();
                }
            };
        }

        void Notify(string text)
        {
            noticeTimer.Stop();
            noticeText.Text = text;
            notice.Visibility = Visibility.Visible;
            noticeTimer.Start();
            if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
                UIElementAutomationPeer.CreatePeerForElement(noticeText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        void StartDetailIndexes(object sender,EventArgs e)
        {
            ContentRendered -= StartDetailIndexes;
            if (!coverStop.IsCancellationRequested) _ = Task.Run(Catalog.PrepareDetailIndexes);
        }

        static readonly Lazy<ImageSource> appLogo = new Lazy<ImageSource>(() =>
        {
            var bitmap = new System.Windows.Media.Imaging.BitmapImage();
            using (var stream = typeof(Desk).Assembly.GetManifestResourceStream("AppLogo"))
            {
                bitmap.BeginInit();
                bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 144;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
            }
            bitmap.Freeze();
            return bitmap;
        });

        static Grid Logo()
        {
            var g = Columns("49", "*");
            At(g, new Image { Source = appLogo.Value, Width = 36, Height = 36, Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Left,
                Clip = new RectangleGeometry(new Rect(0, 0, 36, 36), 8, 8),
                ToolTip = "阅视听 · 晃膀子的loafer" }, 0);
            At(g, HeadingText("阅视听", 25), 1);
            return g;
        }

        void Sidebar() => DrawSidebar(false);

        void DrawSidebar(bool viewingFootprints)
        {
            if (!viewingFootprints)
            {
                footprints?.Stop();
                footprints = null;
                if (openId != trailDetailId) trailDetailId = null;
            }
            int books=0, films=0, music=0;
            foreach (var work in lib.Works)
            {
                if (work.Kind=="书籍") books++;
                else if (work.Kind=="影视") films++;
                else if (work.Kind=="音乐") music++;
            }
            // Buttons read the current window state. Rebuild only when their appearance changes.
            var state = (viewingFootprints,appearancePage,discovering,ninePage!=null,kind,Night,
                books,films,music,lib.Works.Count);
            if (Equals(rail.Tag,state)) return;
            rail.Tag = state;
            var box = new DockPanel();
            rail.Content = new Border { Background = B(Rail), BorderBrush = B(Line),
                BorderThickness = new Thickness(0, 0, 1, 0), Child = Scroll(box) };
            var bottom = V();
            bottom.Margin = new Thickness(15, 16, 15, 19);
            DockPanel.SetDock(bottom, Dock.Bottom);
            box.Children.Add(bottom);
            var backups = NavButton("backup", "备份与恢复", "", false, () => BackupMenu());
            bottom.Children.Add(NavButton("appearance", "外观设置", "", appearancePage, ShowAppearance));
            bottom.Children.Add(backups);
            bottom.Children.Add(NavButton("info", "资料来源与关于", "", false, ()=>OptionsWindow().ShowDialog()));
            bottom.Children.Add(NavButton("update", "检查更新", "", false, ()=>CheckRelease()));
            bottom.Children.Add(Gap(new Border { Height = 1, Background = B(Line) }, 10, 12, 10, 17));
            bottom.Children.Add(Gap(H(Icon("lock", Muted, 13), Gap(T("手记保存在本机", 12, Muted), 10)), 16));
            var col = V();
            col.Margin = new Thickness(15, 30, 15, 0);
            box.Children.Add(col);
            col.Children.Add(Gap(Logo(), 12, 0, 0, 18));
            var jump=Small("快捷查找",QuickFind);
            jump.Content=H(Icon("search",Muted,12),Gap(T("Ctrl K",11,Muted),5));
            jump.Padding=new Thickness(6,3,6,3);
            jump.ToolTip="快捷查找作品、手记和功能 (Ctrl+K)";
            col.Children.Add(Gap(Ends(T("我的记录",12,Muted),jump),14,0,5,6));
            foreach (var k in new string[] { null, "书籍", "影视", "音乐" })
            {
                var current = k;
                var count = k==null ? lib.Works.Count : k=="书籍" ? books : k=="影视" ? films : music;
                col.Children.Add(Gap(NavButton(k ?? "all", k ?? "全部作品", count.ToString(), !viewingFootprints && !appearancePage && !discovering && ninePage == null && kind == k, () =>
                {
                    kind = current;
                    typeFilter = WorkTypes.All;
                    term = "";
                    ShowHome();
                }), 0, 0, 0, 5));
            }

            col.Children.Add(Gap(new Border { Height = 1, Background = B(Line) }, 10, 11, 10, 14));
            col.Children.Add(NavButton("compass", "发现", "", discovering, Discovery));
            col.Children.Add(Gap(NavButton("trail", "我的足迹", "", viewingFootprints, ShowFootprints), 0, 5));
            col.Children.Add(Gap(NavButton("nine", "构成我的九部", "", ninePage != null, ShowNine), 0, 5));
            col.Children.Add(Gap(NavButton("receive", "接收分享", "", false, ReceiveShareMenu), 0, 5));
        }

        Button NavButton(string icon, string label, string num, bool active, Action click)
        {
            var b = Btn(label, () => {
                if(EditingRecord && (icon=="backup" || icon=="receive")){Notify("请先保存或取消当前记录。");return;}
                if(MayLeaveRecord())click();
            });
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            bool tool = icon=="appearance" || icon=="backup" || icon=="info" || icon=="update";
            b.Padding = new Thickness(10, 8, 14, 8);
            b.MinHeight = tool ? 37 : 42;
            b.Background = active ? B(Green) : Brushes.Transparent;
            var c = active ? "#FFFDF7" : tool ? Muted : Ink;
            var g = Columns("28", "6", "*", "Auto");
            At(g, Icon(icon, c, tool ? 15 : 17), 0);
            At(g, T(label, tool ? 13 : 14, c, active), 2);
            if (Data.Filled(num))
                At(g, T(num, 13, active ? "#DCEBE3" : Muted), 3);
            b.Content = g;
            return b;
        }

        static DockPanel BasePage()
        {
            return new DockPanel
            {
                Margin = new Thickness(32, 26, 32, 18), MaxWidth = 1280
            };
        }

        internal static void DockTop(DockPanel d, FrameworkElement e)
        {
            DockPanel.SetDock(e, Dock.Top);
            d.Children.Add(e);
        }

        string Heading()
        {
            return kind == null ? "我的作品库" : kind == "书籍" ? "我的书架" : kind == "影视" ? "我的片单" : "我的乐库";
        }

        string IndexTitle()
        {
            return kind == null ? "全部记录" : kind == "书籍" ? "阅读记录" : kind == "影视" ? "观影记录" : "聆听记录";
        }

        void Add()
        {
            Capture.Open(this, footprints != null ? trailState.Kind : ninePage == null ? kind : NineWorks.Kind(nineTheme), SaveWork, online);
        }

        FrameworkElement LibraryHeader(string stats)
        {
            var add = Btn("记一部作品", Add, true);
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.ToolTip = "Ctrl+N";
            add.Content = H(Icon("plus", "#FFFFFF", 13), Gap(T("记一部作品", 14, "#FFFFFF", true), 9));
            var name = HeadingText(Heading(), 34);
            var organize=Btn("整理作品库",()=>Organize());
            organize.ToolTip="检查资料、管理私人选集和恢复已删作品";
            var commands=H(add,Gap(organize,9));
            var words = V(name, Gap(T(stats, 13, Night ? "#C5D7CE" : "#525B50"), 1, 5, 0, 16), commands);
            words.VerticalAlignment = VerticalAlignment.Center;
            var art = new Border { CornerRadius = new CornerRadius(14), HorizontalAlignment = HorizontalAlignment.Right };
            var coast = (Night ? NightArt : LibraryArt).Value.Clone();
            coast.AlignmentX = AlignmentX.Right;
            art.Background = coast;
            RenderOptions.SetBitmapScalingMode(art, BitmapScalingMode.HighQuality);
            var header = new Grid { Height = 180 };
            header.Children.Add(new Border { Background = B(Night ? "#102627" : "#FAEBD4"), CornerRadius = art.CornerRadius });
            header.Children.Add(art);
            header.Children.Add(words);
            header.SizeChanged += (o,e) =>
            {
                double width = e.NewSize.Width;
                bool small = width < 680;
                name.FontSize = small ? 28 : 34;
                words.Margin = new Thickness(small ? 20 : 31, 0, 0, 0);
                art.Width = Math.Max(0, Math.Min(width - (small ? 106 : 66), e.NewSize.Height * 3.36));
                art.OpacityMask = new LinearGradientBrush(Colors.Transparent, Colors.Black,
                    new Point(small ? .23 : 0, 0), new Point(small ? .51 : .25, 0));
            };
            return header;
        }

        internal void ShowHome() => BuildHome(null);

        void BuildHome(string restoreId)
        {
            appearancePage = false;
            StopNine();
            StopDiscovery();
            details?.Stop();
            details = null;
            openId = null;
            Sidebar();
            var p = BasePage();
            page.Content = p;
            var entries = lib.Works.Where(w => kind == null || w.Kind == kind).ToList();
            var stats = entries.Count == 0 ? "读过、看过、听过，都可以记下" :
                "已记录" + entries.Count + "部作品   ·   已评分" + entries.Count(w => w.Score.HasValue) + "部";
            var hero = LibraryHeader(stats);
            DockTop(p, Gap(hero, 0, 0, 0, 22));
            finder = Name(Box(term), "搜索标题、创作者、感想");
            finder.Padding = new Thickness(35, 5, 31, 5);
            finder.MinHeight = 36;
            var search = new Grid { MaxWidth = 290, HorizontalAlignment = HorizontalAlignment.Stretch };
            search.Children.Add(finder);
            var sg = Icon("search", Muted, 14);
            sg.HorizontalAlignment = HorizontalAlignment.Left;
            sg.IsHitTestVisible = false;
            search.Children.Add(Gap(sg, 12));
            var placeholder = T("搜索标题、创作者、感想", 13, Muted);
            placeholder.TextWrapping = TextWrapping.NoWrap;
            placeholder.TextTrimming = TextTrimming.CharacterEllipsis;
            var shortcut = T("Ctrl + F", 11, Muted);
            var hint = Gap(Ends(placeholder, shortcut), 36, 0, 12);
            void FitInput()
            {
                bool narrow = search.ActualWidth<165 && finder.Text.Length>0;
                sg.Visibility = narrow?Visibility.Collapsed:Visibility.Visible;
                finder.Padding = new Thickness(narrow?9:35,5,31,5);
            }
            search.SizeChanged += (o,e) =>
            {
                FitInput();
                shortcut.Visibility = e.NewSize.Width >= 244 ? Visibility.Visible : Visibility.Collapsed;
                placeholder.Text = e.NewSize.Width < 184 ? "搜索" : "搜索标题、创作者、感想";
            };
            finder.ToolTip = "可用创作者别名，也可用空格组合标题、署名和感想。Ctrl+F 搜索，Esc 清空。";
            var clear = Name(Small("×", () => { finder.Clear(); finder.Focus(); }), "清空库内搜索");
            clear.FontSize = 17;
            clear.Padding = new Thickness(0);
            clear.Width = 26;
            clear.HorizontalAlignment = HorizontalAlignment.Right;
            clear.Background = Brushes.Transparent;
            clear.ToolTip = "清空关键词 (Esc)";
            clear.Visibility = term.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            search.Children.Add(Gap(clear, 0, 0, 3));
            hint.IsHitTestVisible = false;
            hint.Visibility = term.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            search.Children.Add(hint);
            var sort = Name(Combo(new[] { "按记录时间", "按我的评分", "按作品名称" }), "排序");
            sort.SelectedIndex = order;
            sort.MinWidth = 112;
            var types = new[]{WorkTypes.All}.Concat(WorkTypes.Options(kind))
                .Concat(lib.Works.Where(w=>kind==null || w.Kind==kind).Select(WorkTypes.Of).Where(Data.Filled))
                .Concat(new[]{WorkTypes.Unknown}).Distinct().ToArray();
            if (!types.Contains(typeFilter)) typeFilter=WorkTypes.All;
            var typeBox = Name(Combo(types,typeFilter),"筛选细分类");
            typeBox.MinHeight = sort.MinHeight = 36;
            typeBox.FontSize = sort.FontSize = 13;
            typeBox.MinWidth = 110;
            resultText = T("", 13, Muted);
            var title = HeadingText(IndexTitle(), 21);
            var section = H(title, resultText);
            var asList = Btn("列表视图", null);
            var asCovers = Btn("封面视图", null);
            void ViewStyle(Button b, string icon, bool selected)
            {
                b.ToolTip = AutomationProperties.GetName(b);
                b.Width = 36;
                b.MinHeight = 34;
                b.Padding = new Thickness(0);
                b.Background = selected ? B(Soft) : Brushes.Transparent;
                b.Content = Icon(icon, selected ? GreenText : Muted, 16);
            }
            ViewStyle(asList, "rows", !gallery);
            ViewStyle(asCovers, "all", gallery);
            var views = Card(H(asList, asCovers), White, 1);
            views.CornerRadius = new CornerRadius(9);
            var tools = Ends(search, H(Gap(typeBox,10), Gap(sort, 10), Gap(views, 14)));
            var toolbar = Ends(section, tools);
            p.SizeChanged += (o,e) =>
            {
                var compact = e.NewSize.Width < 735;
                bool narrow = e.NewSize.Width < 568;
                resultText.MaxWidth = narrow ? 49 : 78;
                resultText.TextTrimming = TextTrimming.CharacterEllipsis;
                typeBox.MinWidth = narrow ? 92 : 110;
                typeBox.MaxWidth = narrow ? 96 : 158;
                sort.MinWidth = narrow ? 102 : 112;
                typeBox.FontSize = sort.FontSize = narrow ? 12 : 13;
                asList.Width = asCovers.Width = narrow ? 32 : 36;
                title.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
                resultText.Margin = compact ? new Thickness() : new Thickness(11, 3, 0, 0);
                tools.Width = Math.Max(0, Math.Min(620, e.NewSize.Width - (narrow ? 51 : compact ? 79 : 172)));
                hero.Height = e.NewSize.Height < 580 ? 144 : Math.Max(158, Math.Min(222, e.NewSize.Width * .205));
            };
            DockTop(p, Gap(toolbar, 0, 0, 0, 12));
            var body = new Grid();
            p.Children.Add(body);
            var sheet = B(Paper).Clone();
            sheet.Opacity = .80;
            list = new ListBox
            {
                Background = backdrop.Source == null ? Brushes.Transparent : sheet,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                ItemTemplate = gallery ? null : (DataTemplate)Application.Current.FindResource("EntryRow")
            };
            shownRows = new HomeItems<Row>(0, null);
            VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel);
            VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
            VirtualizingPanel.SetCacheLengthUnit(list, VirtualizationCacheLengthUnit.Pixel);
            VirtualizingPanel.SetCacheLength(list, new VirtualizationCacheLength(64));
            var currentList = list;
            p.Unloaded += (o,e) =>
            {
                if (currentList == list && page.Content != p) CancelHomeSearch();
            };
            int ShelfColumns(double width) => Math.Max(2, (int)((width - 10) / 175));
            int FirstVisible()
            {
                var item = FirstCard(list);
                if (item == null) return 0;
                int columns = gallery ? list.Tag as int? ?? 1 : 1;
                int top = Math.Max(0, list.ItemContainerGenerator.IndexFromContainer(item)) * columns;
                return gallery && homeAnchor >= top && homeAnchor < top + columns ? homeAnchor : top;
            }
            list.SizeChanged += (o,e) =>
            {
                if (o == list && (e.NewSize.Width < 568) != (e.PreviousSize.Width < 568))
                    ShowLibraryStatus(libraryStatus);
                int columns = ShelfColumns(e.NewSize.Width);
                if (o == list && gallery && !Equals(list.Tag, columns))
                    BindShelf(columns, e.PreviousSize.Width<=0 ? homeAnchor : FirstVisible());
            };
            void SwitchView(bool covers)
            {
                if (covers == gallery) return;
                int first = FirstVisible();
                gallery = covers;
                ViewStyle(asList, "rows", !gallery);
                ViewStyle(asCovers, "all", gallery);
                list.ItemsSource = null;
                // A different template needs fresh height estimates, especially after a deep scroll.
                list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
                list.ItemTemplate = gallery ? null : (DataTemplate)Application.Current.FindResource("EntryRow");
                if (gallery) BindShelf(ShelfColumns(list.ActualWidth), first);
                else
                {
                    list.ItemsSource = shownRows;
                    PlaceCard(shownRows, first, false);
                }
            }
            asList.Click += (o,e) => SwitchView(false);
            asCovers.Click += (o,e) => SwitchView(true);
            var itemStyle = new Style(typeof(ListBoxItem));
            // Recycled rows can retain a wider arrange size after a live resize.
            itemStyle.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, new System.Windows.Data.Binding("ActualWidth") {
                RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor,typeof(ScrollContentPresenter),1) }));
            itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
            itemStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            itemStyle.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ListBoxItem)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) }));
            list.ItemContainerStyle = itemStyle;
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            list.AddHandler(Button.ClickEvent, new RoutedEventHandler((o, e) =>
            {
                var b = e.OriginalSource as Button;
                if (!HomeSearching && o == list && b != null && b.Tag is string)
                    ShowDetail((string)b.Tag);
            }));
            body.Children.Add(list);
            blank = new ContentControl
            {
                VerticalContentAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            body.Children.Add(blank);
            finder.PreviewKeyDown += (o,e) =>
            {
                if(e.Key==Key.Escape && finder.Text.Length>0){e.Handled=true;finder.Clear();}
            };
            finder.TextChanged += (o, e) =>
            {
                if (o != finder || page.Content != p) return;
                term = finder.Text;
                FitInput();
                clear.Visibility = term.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                hint.Visibility = term.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                RefreshRows();
            };
            sort.SelectionChanged += (o, e) =>
            {
                if (page.Content != p) return;
                order = sort.SelectedIndex;
                RefreshRows();
            };
            typeBox.SelectionChanged += (o,e) =>
            {
                if (page.Content != p) return;
                typeFilter = Val(typeBox);
                RefreshRows();
            };
            RefreshRows(restoreId);
        }

        void ShowRows(Work[] result, string restoreId)
        {
            homeUpdates.Clear();
            homePosters.Bind(result,coverStop.Token);
            var rows = new HomeItems<Row>(result.Length, i => HomeRow(result[i],i));
            shownRows = rows;
            int first = restoreId==null ? 0 : Math.Max(0,Array.FindIndex(result,w=>w.Id==restoreId));
            if (gallery) BindShelf(list.Tag as int? ?? 4,first);
            else
            {
                list.ItemsSource = rows;
                PlaceCard(rows,first,false);
            }
            ShowLibraryStatus();
            blank.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            list.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (rows.Count != 0)
                return;
            bool filtering = Data.Filled(term);
            if (typeFilter!=WorkTypes.All)
            {
                ((ContentControl)blank).Content=Card(V(T("当前细分类没有匹配的记录",17,Ink,true),Gap(Small("查看全部细分类",()=>{typeFilter=WorkTypes.All;ShowHome();}),0,9)));
                return;
            }
            var title = filtering ? "没有找到相关记录" : kind == null ? "从一部作品开始" : kind == "书籍" ? "这里还没有读书记录" : kind == "影视" ? "这里还没有观影记录" : "这里还没有聆听记录";
            bool lookup = filtering && online && !PublicOptions.Offline;
            bool reference = filtering && Catalog.ReferenceInput(term);
            void DiscoverTerm(string mode)
            {
                searchMode = mode;
                searchKind = kind ?? "全部";
                searchText = term.Trim();
                SearchPage();
            }
            var text = reference ? "可到「发现」核对作品或创作者的编号，也可以改用名字查找。" :
                lookup ? "「联网查找并记录」会发送当前关键词，请先确认其中没有私人内容。" :
                filtering ? "试试其他关键词，或直接用这个名字新建手记。" : "可以先记下名字，评分和感想留到以后慢慢写。";
            var go = Btn(reference ? "在发现中核对" : lookup ? "联网查找并记录" : filtering ? "用这个名字记录" : "写下第一条", () =>
            {
                if (Catalog.ReferenceInput(term)) DiscoverTerm("综合");
                else if (filtering)
                    Capture.Open(this, kind, SaveWork, online, term);
                else
                    Add();
            });
            var symbols = H();
            foreach (var k in Data.Kinds)
            {
                var stamp = Card(Icon(k, Accent(k), 21), Tint(k), 13, null);
                stamp.RenderTransformOrigin = new Point(.5, .5);
                stamp.RenderTransform = new RotateTransform((symbols.Children.Count - 1) * 10);
                symbols.Children.Add(Gap(stamp, 3, k == "影视" ? 0 : 8, 3));
            }
            FrameworkElement actions = go;
            if (filtering && !reference && term.Trim().Length<=160)
            {
                var people = Btn("查看创作者候选",()=>DiscoverTerm("创作者"));
                people.ToolTip = "带入关键词，先显示本地匹配的署名和作品。";
                actions = H(go, Gap(people,8));
            }
            var v = V(symbols, Gap(HeadingText(title, 22), 0, 20, 0, 9), T(text, 14, Muted), Gap(actions, 0, 20));
            foreach (FrameworkElement child in v.Children) child.HorizontalAlignment = HorizontalAlignment.Center;
            v.VerticalAlignment = VerticalAlignment.Center;
            var empty = Scroll(Gap(v, 8, 8, 8, 14));
            empty.VerticalContentAlignment = VerticalAlignment.Center;
            ((ContentControl)blank).Content = empty;
        }

        Task<byte[]> FetchCover(Pick pick, MatchItem item) => FetchCover(pick, item, coverStop.Token);

        async Task<byte[]> FetchCover(Pick pick, MatchItem item, CancellationToken token)
        {
            await coverSlots.WaitAsync(token);
            try
            {
                return await Task.Run(() => Catalog.FindCover(pick, item, token), token);
            }
            finally { coverSlots.Release(); }
        }

        async Task<byte[]> LibraryCover(Work work)
        {
            int generation=libraryGeneration;
            var item = work.External.Item;
            var key = item.Key;
            if (work.External.Thumbnail != null && Pictures.Safe(work.External.Thumbnail) != null)
                return work.External.Thumbnail;
            if(!online || PublicOptions.Offline || chartQueuePaused || !BatchLinked(work))return null;
            if (coverMisses.TryGetValue(key, out var until) && until > DateTime.UtcNow) return null;
            if (!coverRequests.TryGetValue(key, out var request))
                coverRequests[key] = request = FetchCover(Pick.From(work), item);
            try
            {
                var bytes = await request;
                if (generation!=libraryGeneration || coverStop.IsCancellationRequested) return null;
                if (bytes == null)
                {
                    coverMisses[key] = DateTime.UtcNow.AddMinutes(2);
                    return null;
                }
                var live = lib.Works.FirstOrDefault(w => w.Id == work.Id);
                if (live?.External?.Item?.Key != key) return null;
                if (live.External.Thumbnail == null || Pictures.Safe(live.External.Thumbnail) == null)
                {
                    live.External.Thumbnail = bytes;
                    saveRevision++;
                    coverSave.Start();
                }
                return live.External.Thumbnail;
            }
            catch (OperationCanceledException) when (coverStop.IsCancellationRequested) { return null; }
            catch
            {
                if(generation==libraryGeneration)coverMisses[key] = DateTime.UtcNow.AddMinutes(2);
                return null;
            }
            finally { if (coverRequests.TryGetValue(key, out var active) && active == request) coverRequests.Remove(key); }
        }

        // A translated label is for display only. Keep the stored edition,
        // original spelling and all identifiers available for lookup.
        internal static string RecordCaption(Work work) => work.Kind=="音乐" ? work.Title :
            ChineseTitles.Caption(ChineseTitles.For(work)) ?? work.Title;

        internal void SaveWork(Work v) => SaveWork(v, true);

        void SaveWork(Work v, bool openDetail, Snapshot selected = null)
        {
            if (!lib.Works.Any(w=>w.Id==v.Id) && v.RecordedAt==null && v.RecordedOn==null) v.RecordedAt=Experience.Now;
            v = JournalMedia.Commit(path, v);
            var next = lib.Next();
            int i = next.Works.FindIndex(w => w.Id == v.Id);
            int olderCount = i < 0 ? 0 : next.Works[i].Experiences?.Count ?? 0;
            if (i >= 0)
            {
                var live = next.Works[i];
                bool changed = v.Title != live.Title || v.Kind != live.Kind ||
                    (v.Creator ?? "") != (live.Creator ?? "") || WorkTypes.DifferentMedium(live,v);
                if (!changed && !WorkTypes.IsMusical(v))
                {
                    v.External = live.External;
                    v.Discovered = live.Discovered;
                    v.ChartLookupQueued = live.ChartLookupQueued;
                }
                else
                {
                    v.ChartLookupQueued = false;
                    if(changed)
                    {
                        v.External=null; v.Discovered=null; v.ChartOrigin=null;
                    }
                }
            }
            if (selected != null) ApplyPreview(v, selected);
            if(online && v.External?.Pending==true && HasPublicSource(v))v.ChartLookupQueued=true;
            var picked = Pick.From(v);
            next.RemoveWishes(p => SameChartRecord(p, picked, v.External?.ReferenceEdition==true));
            if (i < 0)
                next.Works.Add(v);
            else
                next.Works[i] = v;
            SaveLibrary(next);
            if (kind != null)
                kind = v.Kind;
            if (openDetail)
            {
                if (trailDetailId == v.Id && i >= 0 && (v.Experiences?.Count ?? 0) > olderCount)
                    trailOrdinal = v.Experiences.Count;
                ShowDetail(v.Id);
            }
            if(v.ChartLookupQueued)StartChartQueue();
            Notify("《" + RecordCaption(v) + "》" + (i < 0 ? "已加入作品库" : "的修改已保存"));
        }

        void Change(Work w, Action<Work> edit)
        {
            var copy = Data.Copy(w);
            edit(copy);
            SaveWork(copy);
        }

        internal string MoveToTrash(string id)
        {
            var removed=RemovedWork.Capture(lib,id);
            var next=removed.Without(lib);
            var trash=new LocalTrash(path);
            var receipt=trash.Keep(removed);
            SaveLibrary(next);
            return receipt;
        }

        void Delete(Work w)
        {
            if(!Confirm(this,"将《"+RecordCaption(w)+"》和全部体验记录移到“最近删除”？\n可以在“整理作品库”中单独恢复。原附件保留在本机。"))return;
            try
            {
                MoveToTrash(w.Id);
                ShowHome();
                Notify("已移到最近删除 · 在“整理作品库”中可恢复");
            }
            catch(Exception ex) { Warn(this,ex); }
        }

        static UIElement Section(string badge, string name, Button action = null)
        {
            var title = H(Gap(Eyebrow(badge, Rust), 0, 0, 9, 0), T(name, 18, Ink, true));
            return Gap(action == null ? (FrameworkElement)title : Ends(title, action), 0, 17, 0, 9);
        }

        internal void ShowDetail(string id)
        {
            appearancePage = false;
            StopNine();
            StopDiscovery();
            var resume = openId==id && page.Content is DockPanel previous
                ? previous.Tag as Func<bool> : CaptureHome(id);
            var w = lib.Works.First(v => v.Id == id);
            details?.Stop();
            details = null;
            openId = id;
            Sidebar();
            var root = BasePage();
            root.Tag = resume;
            var route=TakeDetailReturn(w,root);
            page.Content = root;
            bool fromTrail = trailDetailId == id && trailGeneration == libraryGeneration;
            void BackToList()
            {
                if(route!=null){route.Back();return;}
                if (fromTrail) OpenFootprints(true);
                else if (resume==null || !resume()) ShowHome();
            }
            root.PreviewKeyDown += (o,e) =>
            {
                if (Keyboard.Modifiers==ModifierKeys.Alt && (e.Key==Key.System ? e.SystemKey : e.Key)==Key.Left)
                { e.Handled=true; BackToList(); }
            };
            var back = Small(route!=null ? route.Label : fromTrail ? "‹  返回足迹明细" : "‹  返回作品库", BackToList);
            back.HorizontalAlignment = HorizontalAlignment.Left;
            DockTop(root, Gap(back, 0, 0, 0, 10));
            var v = V();
            root.Children.Add(Scroll(Gap(v, 0, 0, 6, 0)));
            var meta = string.Join("   ·   ", new[] { w.Kind, WorkTypes.Of(w) ?? WorkTypes.Unknown, w.Creator }.Where(Data.Filled));
            var rating = T(Data.ScoreText(w.Score), w.Score.HasValue ? 38 : 16, w.Score.HasValue ? Rust : Muted, true);
            rating.FontFamily = new FontFamily("Georgia, Microsoft YaHei UI");
            rating.HorizontalAlignment = HorizontalAlignment.Center;
            var label = T("我的评分 / 10", 12, Muted);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var scoreCard = V(label, Gap(rating, 0, 3, 0, w.Score.HasValue ? 5 : 0));
            if (w.Score.HasValue)
                scoreCard.Children.Add(new Image { Source=CardArtwork.Rating(w.Score), Width=90, Height=16 });
            scoreCard.VerticalAlignment = VerticalAlignment.Center;
            var name = ChineseTitles.Label(ChineseTitles.For(w), online, 32, Ink);
            name.FontFamily = UI.Serif;
            FrameworkElement category = T(meta, 13, Accent(w.Kind), true);
            if (w.Cinema)
            {
                var badge = Card(H(Icon("影视", GreenText, 14),
                    Gap(T(CinemaVisit.Label(w.Cinema,w.ReRelease), 12, GreenText, true), 5)), Soft, 0, null);
                badge.Padding = new Thickness(9,4,9,4);
                badge.CornerRadius = new CornerRadius(6);
                badge.VerticalAlignment = VerticalAlignment.Top;
                badge.ToolTip = TrailDate.Experienced(w.Date).Exact
                    ? "本次观影计入" + w.Date.Substring(0,4) + "年影院总结"
                    : "补全体验日期后，这次观影会计入年度影院总结。";
                category.VerticalAlignment = VerticalAlignment.Center;
                category = Ends(Gap(category,0,0,8),badge);
            }
            var title = V(category, Gap(name, 0, 5, 0, 8));
            var when = WorkTimes(w, includeTime:true);
            if (Data.Filled(when)) title.Children.Add(T(when, 13, Muted));
            var actions = Wrap(Btn("编辑作品", () => Forms.WorkEdit(this, lib.Works.First(v => v.Id == id), false, SaveWork), true),
                Small("再记一次",()=>Forms.LogExperience(this,Experience.Again(lib.Works.First(z=>z.Id==id)),SaveWork)),
                Small("加入选集",()=>ShelfPicker(w)),
                Small("分享给朋友", () => Sharing.Open(this, w, details?.Current, online)));
            actions.Children.Add(Gap(Small("查看封面", () => {
                var snap = details?.Current ?? w.External;
                Pictures.ShowCover(this, Pick.From(w), snap?.Item, snap?.Thumbnail, online);
            }), 0, 2, 7, 2));
            if (CreatorButton(Catalog.WrittenCredit(w),w.Kind,name=>DiscoveryCreator(w.Kind,name)) is Button exploreButton)
                actions.Children.Add(Gap(exploreButton,0,2,7,2));
            if (w.ChartOrigin != null)
                actions.Children.Add(Gap(Small(w.ChartOrigin.Label + " ↗", () => Browse(this, w.ChartOrigin.Url)), 0, 2, 7, 2));
            var delete = Small("删除作品", () => Delete(w));
            delete.Foreground = B(Rust);
            delete.Background = Brushes.Transparent;
            actions.Children.Add(Gap(delete, 0, 2, 0, 2));
            var cover = V(Ends(Gap(title, 0, 0, 12, 0), scoreCard), Gap(actions, 0, 15, 0, 0));
            v.Children.Add(Gap(cover, 1, 9, 9, 5));
            var personalTitle = HeadingText("我的手记", 21);
            var personal = V();
            if (Data.Filled(w.Impression))
            {
                var quote = HeadingText(w.Impression, 18);
                quote.LineHeight = 30;
                var excerpt = Card(V(T("一句话短评", 12, Rust, true), Gap(quote, 0, 4)), Rail, 14, null);
                personal.Children.Add(Gap(excerpt, 0, 4, 0, Data.Filled(w.Notes) ? 20 : 0));
            }

            if (Data.Filled(w.Notes))
            {
                personal.Children.Add(T(JournalMedia.Reflection(w.Kind), 13, GreenText, true));
                var notes = T(w.Notes, 15);
                notes.LineHeight = 27;
                personal.Children.Add(Gap(notes, 0, 7));
            }

            if (w.Attachments?.Count > 0)
                personal.Children.Add(JournalMedia.Display(this, path, w.Attachments));
            if (personal.Children.Count == 0)
                personal.Children.Add(T("还没有写下感想。点「编辑作品」，记住此刻最想留下的一句。", 13, Muted));
            var noteCard = Card(V(Gap(Ends(personalTitle, Small("写下感想", () => Forms.LogExperience(this, Data.Copy(lib.Works.First(z => z.Id == id)), SaveWork))), 0, 0, 0, 13), personal), White, 22);
            if (w.Experiences?.Count > 0)
                personal.Children.Add(Gap(ExperienceHistory(w, route?.Ordinal ?? (fromTrail ? trailOrdinal : -1)), 0, 18));
            bool stage = WorkTypes.IsMusical(w);
            var generation=libraryGeneration;
            if (!stage) details = new Lens(this, online, snap =>
            {
                if (generation!=libraryGeneration || openId != id || coverStop.IsCancellationRequested)
                    return;
                var live = lib.Works.FirstOrDefault(z => z.Id == id);
                if (live == null || live.Title != w.Title || live.Kind != w.Kind || live.Creator!=w.Creator || WorkTypes.DifferentMedium(live,w))
                    return;
                var updated = Data.Copy(live);
                if (snap.Thumbnail == null && live.External?.Item?.Key == snap.Item.Key) snap.Thumbnail = live.External.Thumbnail;
                updated.External = snap;
                updated.ChartLookupQueued = snap.Pending;
                if (updated.Discovered != null && !updated.Discovered.Same(Pick.From(snap.Item)) &&
                    !(live.External?.ReferenceEdition == true && live.External.Item.Key == snap.Item.Key))
                    updated.Discovered = null;
                if(updated.Discovered!=null && Catalog.EditionCandidate(snap.Item))
                {
                    updated.Discovered.Item=Data.Copy(snap.Item);
                    if(Catalog.DbPage(snap.Item,updated.Discovered.Url)!=null)updated.Discovered.Url=Catalog.DoubanBook(snap.Item)?snap.Item.Douban:snap.Item.Page;
                }
                var next = lib.Next();
                next.Works[next.Works.FindIndex(z => z.Id == id)] = updated;
                SaveLibrary(next, false);
                w.External = snap;
            });
            var spread = new Grid();
            spread.ColumnDefinitions.Add(new ColumnDefinition());
            spread.ColumnDefinitions.Add(new ColumnDefinition());
            spread.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            spread.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var press = Card(stage ? V(T("舞台音乐剧", 18, Ink, true), Gap(T("可在手记写下剧团、场次、卡司和观看方式。暂不自动套用同名电影或原声专辑的评分。", 13, Muted), 0, 7)) : (UIElement)details, White, 16);
            press.VerticalAlignment = VerticalAlignment.Top;
            noteCard.VerticalAlignment = VerticalAlignment.Top;
            spread.Children.Add(noteCard);
            spread.Children.Add(press);
            Action arrange = () =>
            {
                bool wide = spread.ActualWidth >= 880;
                spread.ColumnDefinitions[0].Width = new GridLength(wide ? 1.45 : 1, GridUnitType.Star);
                spread.ColumnDefinitions[1].Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
                Grid.SetColumn(press, wide ? 1 : 0);
                Grid.SetRow(press, wide ? 0 : 1);
                press.Margin = wide ? new Thickness(12, 0, 0, 0) : new Thickness(0, 12, 0, 0);
            };
            spread.SizeChanged += (o, e) => arrange();
            arrange();
            v.Children.Add(Gap(spread, 0, 13));
            var external = w.External ?? (w.Discovered == null ? null : EmbeddedChartSnapshot(w.Discovered));
            if(details!=null){details.MediumFilter=WorkTypes.Of(w);details.SavedRatings=w.Ratings;}
            if(external==null || w.External==null && !BatchLinked(w))details?.OfferMatch(w);
            else details?.Bind(w.Title, w.Kind, w.Creator, external,
                !HasPublicSource(w) ? (Func<Task<Snapshot>>)null : () => RefreshChartWork(id),
                online && NeedsChartLookup(w) && (w.ChartLookupQueued || external?.Pending == true ||
                    w.Discovered != null && external?.ChartChecked != true || external?.SourcesVersion < Catalog.PublicSourcesVersion));
            v.Children.Add(Gap(Wrap(Small("添加平台评分",()=>Forms.RateEdit(this,w,null,x=>Change(w,z=>z.Ratings.Add(x)))),
                Small("收藏一则评论",()=>Forms.ClipEdit(this,null,x=>Change(w,z=>z.Clips.Add(x)))),
                T("请核对版本和出处，仅保存有权使用的内容。",12,Muted)),0,12));
            if (w.Ratings.Count > 0)
                v.Children.Add(Section("+", "我收藏的平台评分"));
            for (int i = 0; i < w.Ratings.Count; i++)
            {
                int index = i;
                var r = w.Ratings[i];
                var left = V(T(r.Site, 15, Ink, true), Gap(T("记录于  " + r.Date, 12, Muted), 0, 3));
                var score = T(Data.F(r.Value) + " / " + Data.F(r.Scale), 18, Rust, true);
                var tools = SourceTools(r.Url, () => Forms.RateEdit(this, w, r, x => Change(w, z => z.Ratings[index] = x)), () => RemoveSource(w, z => z.Ratings.RemoveAt(index)));
                v.Children.Add(Gap(Card(V(Ends(left, score), Gap(tools, 0, 8)), White, 13), 0, 0, 0, 6));
            }

            if (w.Clips.Count > 0)
                v.Children.Add(Section("+", "我收藏的评论"));
            for (int i = 0; i < w.Clips.Count; i++)
            {
                int index = i;
                var c = w.Clips[i];
                var s = V(T(c.Kind + "  /  " + c.Site + "  ·  " + (Data.Filled(c.Author) ? c.Author : "作者未记"), 12, Rust, true));
                if (Data.Filled(c.Title))
                    s.Children.Add(Gap(T(c.Title, 16, Ink, true), 0, 5));
                s.Children.Add(Gap(T(c.Text, 14), 0, 6, 0, 10));
                s.Children.Add(SourceTools(c.Url, () => Forms.ClipEdit(this, c, x => Change(w, z => z.Clips[index] = x)), () => RemoveSource(w, z => z.Clips.RemoveAt(index))));
                v.Children.Add(Gap(Card(s), 0, 0, 0, 7));
            }
        }

        void RemoveSource(Work w, Action<Work> change)
        {
            if (!Confirm(this, "移除这条来源记录？作品和我的手记不会受影响。"))
                return;
            try
            {
                Change(w, change);
            }
            catch (Exception ex)
            {
                Warn(this, ex);
            }
        }

        FrameworkElement SourceTools(string url, Action edit, Action remove)
        {
            var link = Small("查看原文 ↗", () => Browse(this, url));
            link.ToolTip = url;
            return H(link, Gap(Small("编辑", edit), 7), Gap(Small("移除", remove), 7));
        }

        internal void ReceiveShareArgument(string argument)
        {
            try
            {
                if(EditingRecord || OwnedWindows.OfType<Window>().Any(w=>w.IsVisible))
                { Notify("请先完成当前操作，再从「接收分享」打开文件。"); return; }
                var payload = SharePackage.ReadArgument(argument);
                if (!PreviewReceivedShare(payload))
                    return;
                var next = lib.Next();
                var result = SharePackage.Merge(next, payload);
                if (result.Added > 0)
                    SaveLibrary(next);
                if (payload.Type == "work" && result.Opened != null)
                    ShowDetail(result.Opened.Id);
                else
                    ShowHome();
                Notify("分享导入完成 · 新增 " + result.Added + " 条，跳过 " + result.Skipped + " 条已有手记");
            }
            catch (Exception e)
            {
                Warn(this, e);
            }
        }

        bool PreviewReceivedShare(SharePayload payload)
        {
            var one = payload.Type == "work" ? payload.Works[0] : null;
            var d = new Window { Title = "朋友分享 · 阅视听", Owner = this, Style = Style, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Width = Math.Min(570,SystemParameters.WorkArea.Width), Height = Math.Min(610,SystemParameters.WorkArea.Height-20) };
            var box = new DockPanel { Margin = new Thickness(20) };
            d.Content = box;
            DockTop(box, Gap(V(T("来自朋友的分享", 24, Ink, true),
                Gap(T("只查看不会改变你的作品库。导入时不覆盖已有手记。", 13, Muted), 0, 6)), 0, 0, 0, 12));
            var close = Btn("关闭（不导入）", () => d.Close());
            close.IsCancel = true;
            var actions = Gap(Wrap(Btn(one != null ? "导入我的作品库" : "导入这批记录", () => d.DialogResult = true, true), close), 0, 12);
            DockPanel.SetDock(actions, Dock.Bottom);
            box.Children.Add(actions);
            if(one!=null) box.Children.Add(Scroll(SharedNote.Build(one, one.External, true, true, true).CardView()));
            else
            {
                var view=new ContentControl();
                var choices=Name(new ComboBox{ItemsSource=payload.Works.Select((w,i)=>(i+1)+" · "+w.Kind+" · "+w.Title+
                    (Data.Filled(w.Creator)?" / "+w.Creator:"")).ToArray(),MaxDropDownHeight=260},"选择分享中的作品");
                choices.SelectionChanged+=(s,e)=>{
                    if(choices.SelectedIndex<0)return;
                    var work=payload.Works[choices.SelectedIndex];
                    view.Content=Scroll(SharedNote.Build(work,work.External,true,true,true).CardView());
                };
                DockTop(box,Gap(V(T("共 "+payload.Works.Count+" 条，可逐条查看。导入时会加入整批记录。",13,Muted),choices),0,0,0,8));
                box.Children.Add(view);
                choices.SelectedIndex=0;
            }
            return d.ShowDialog() == true;
        }

        void ReceiveShareMenu()
        {
            var d = new Window { Title = "接收分享 · 阅视听", Owner = this, Style = Style, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Width = 488, SizeToContent = SizeToContent.Height };
            var open = Btn("选择 .ystshare 文件…", () =>
            {
                var file = new OpenFileDialog { Filter = "阅视听分享包 (*.ystshare)|*.ystshare" };
                if (file.ShowDialog(d) != true) return;
                d.Close();
                ReceiveShareArgument(file.FileName);
            }, true);
            var paste = Small("打开旧版链接（从剪贴板）", () =>
            {
                try
                {
                    var text = Clipboard.GetText().Trim();
                    Data.Check(SharePackage.IsLink(text), "请先复制朋友发来的整条旧版 yst://share/ 链接。");
                    d.Close();
                    ReceiveShareArgument(text);
                }
                catch (Exception ex) { Warn(d.IsVisible ? d : this, ex); }
            });
            d.Content = Gap(V(T("接收朋友的分享", 23, Ink, true),
                Gap(T("先把微信或 QQ 收到的 .ystshare 文件保存到电脑，再从这里选择。可以只看，不必导入。", 13, Muted), 0, 8, 0, 12),
                Wrap(open, paste)), 18);
            d.ShowDialog();
        }

        int libraryGeneration;
        internal void RestoreLibrary(Library next)
        {
            SaveLibrary(next);
            libraryGeneration++;
            coverRequests.Clear(); coverMisses.Clear();
            StopDiscovery();
            previewSnapshots.Clear(); matched.Clear(); ratings.Clear(); directoryCovers.Clear(); previewsDone.Clear();
            kind=null; typeFilter=WorkTypes.All; term="";
            ShowHome();
            chartQueuePaused=false;
            QueueDirectoryRepairs(); StartChartQueue();
        }

        void BackupMenu()
        {
            var dialog = new Window
            {
                Owner = this,
                Style = (Style)Application.Current.FindResource(typeof(Window)),
                Title = "备份与恢复 · 阅视听",
                Width = 535,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false
            };
            var body = Gap(V(Eyebrow("ARCHIVE   /   DATA CARE"), Gap(T("备份与恢复", 24, Ink, true), 0, 4, 0, 13), T("作品、感想与来源都保存在本机。导出完整备份，可在其他电脑上恢复。", 14), Gap(T("作品库位置", 12, Rust, true), 0, 15), new TextBox { Text = path, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 13) }, T("手动保存另留上一版（.bak）。建议定期把备份导出到其他磁盘。", 12, Muted)), 22, 20, 22, 20);
            Button export = null, import = null;
            var busy = T("", 12, Muted);
            export = Btn("导出完整备份…", async () =>
            {
                try
                {
                    var fd = new SaveFileDialog
                    {
                        Filter = "阅视听完整备份 (*.ystbackup)|*.ystbackup",
                        FileName = "阅视听备份-" + Data.Today + ".ystbackup",
                        DefaultExt = ".ystbackup",
                        AddExtension = true
                    };
                    if (fd.ShowDialog(dialog) != true)
                        return;
                    var dest = Path.GetFullPath(fd.FileName);
                    Data.Check(!string.Equals(dest, path, StringComparison.OrdinalIgnoreCase) && !string.Equals(dest, path + ".bak", StringComparison.OrdinalIgnoreCase), "请选择主库和自动备份以外的位置。");
                    body.IsEnabled = false;
                    busy.Text = "正在打包记录与原始附件，请稍候…";
                    var snapshot = Data.Copy(lib);
                    await Task.Run(() => JournalBackup.Export(dest, path, snapshot));
                    busy.Text = "备份已保存（含 " + JournalBackup.Files(snapshot).Count() + " 个原始附件）。";
                    MessageBox.Show(dialog, "已导出 " + snapshot.Works.Count + " 条手记、" + snapshot.Wishes.Count + " 个待体验条目、" + snapshot.Favorites.Count + " 张收藏选集及全部记录附件。", "备份完成");
                }
                catch (Exception e)
                {
                    busy.Text = "导出未完成。";
                    Warn(dialog, e);
                }
                finally { body.IsEnabled = true; }
            }, true);
            import = Btn("从备份恢复…", async () =>
            {
                try
                {
                    var fd = new OpenFileDialog
                    {
                        Filter = "阅视听备份 (*.ystbackup;*.json;*.bak)|*.ystbackup;*.json;*.bak"
                    };
                    if (fd.ShowDialog(dialog) != true)
                        return;
                    body.IsEnabled = false;
                    busy.Text = "正在检查备份…";
                    var next = await Task.Run(() => JournalBackup.Read(fd.FileName));
                    if (!Confirm(dialog, "备份含 " + next.Works.Count + " 条手记、" + next.Wishes.Count + " 个待体验条目和 " + next.Favorites.Count + " 张收藏选集，将替换当前的 " + lib.Works.Count + " 条手记、" + lib.Wishes.Count + " 个待体验条目和 " + lib.Favorites.Count + " 张收藏选集。\n恢复前将自动保存当前库到资料夹中的「安全备份」，备份失败则停止。继续？"))
                    { busy.Text = "已取消恢复。"; return; }
                    busy.Text = "正在备份当前库并校验附件…";
                    var prior=Data.Copy(lib);
                    await Task.Run(() => { if(File.Exists(path))PublicOptions.Protect(path,prior,"恢复前"); JournalBackup.Install(fd.FileName, path, next); });
                    RestoreLibrary(next);
                    body.IsEnabled = true;
                    dialog.Close();
                }
                catch (Exception e)
                {
                    busy.Text = "恢复未完成，当前作品库保留。";
                    Warn(dialog, e);
                }
                finally { body.IsEnabled = true; }
            });
            var shareAll = Btn("分享作品集…", () => { if (export.IsEnabled) SharePackage.ExportLibrary(dialog, lib); }, true);
            var importShare = Btn("接收分享…", () => { if (!export.IsEnabled) return; dialog.Close(); ReceiveShareMenu(); });
            var actions = new WrapPanel();
            actions.Children.Add(shareAll);
            actions.Children.Add(Gap(importShare, 9));
            actions.Children.Add(Gap(export, 9));
            actions.Children.Add(Gap(import, 9));
            body.Children.Add(Gap(actions, 0, 15));
            body.Children.Add(busy);
            body.Children.Add(BackupExtras(dialog,body,busy));
            dialog.Closing += (s,e) => { if (!body.IsEnabled) e.Cancel = true; };
            dialog.MaxHeight = SystemParameters.WorkArea.Height-40;
            dialog.Content = Scroll(body);
            dialog.ShowDialog();
        }
    }

    static class Program
    {
        static Library RecoverLibrary(string path, Exception error)
        {
            if (MessageBox.Show("无法读取主库，尚未修改任何资料。\n" + error.Message +
                "\n\n是否检查可用备份？取消将安全退出。", "阅视听 · 恢复作品库", MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return null;
            string backup = path + ".bak";
            while (true)
            {
                if (!File.Exists(backup))
                {
                    var picker = new OpenFileDialog { Title = "选择一份阅视听备份",
                        Filter = "阅视听备份 (*.ystbackup;*.json;*.bak)|*.ystbackup;*.json;*.bak" };
                    if (picker.ShowDialog() != true) return null;
                    backup = picker.FileName;
                }
                try
                {
                    var library = Data.Recover(path, backup, copy => MessageBox.Show(
                        "备份：" + backup + "\n含 " + copy.Works.Count + " 条记录和 " + copy.Wishes.Count +
                        " 个待体验条目。\n\n恢复不会修改所选备份；原主库若存在，将另存损坏副本。是否继续？",
                        "确认恢复", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes,
                        out var retained);
                    if (Data.Filled(retained)) MessageBox.Show("已恢复。原主库保存在：\n" + retained, "备份恢复");
                    return library;
                }
                catch (Exception ex)
                {
                    if (MessageBox.Show("未能恢复：" + ex.Message + "\n是否选择另一份备份？", "备份恢复",
                        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return null;
                    backup = null;
                }
            }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            using (var guard = new Mutex(false, "Local\\YueShiTing.PersonalJournal.v1"))
            {
                bool locked;
                try
                {
                    locked = guard.WaitOne(0);
                }
                catch (AbandonedMutexException)
                {
                    locked = true;
                }

                if (!locked)
                {
                    if (ShareProtocol.Forward(args))
                        return;
                    MessageBox.Show("阅视听已经打开，请从任务栏切回已有窗口。", "阅视听");
                    return;
                }

                try
                {
                    CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
                    var app = new Application();
                    string path = null;
                    try
                    {
                        PublicOptions.Load(); path=Path.Combine(PublicOptions.Folder, "作品库.json");
                        UI.Resources(app, Desk.SavedLook(path).night);
                        Library library;
                        try { library = Data.Load(path); }
                        catch (Exception ex)
                        {
                            library = RecoverLibrary(path, ex);
                            if (library == null) return;
                        }
                        PublicOptions.GuardVersion(path,library);
                        Shelves.LoadImported(path);
                        var win = new Desk(path, library);
                        // Keep existing file associations intact.
                        ShareProtocol.Start(win);
                        win.Closed += (o, e) => ShareProtocol.Stop();
                        var incoming = args == null ? null : args.FirstOrDefault(SharePackage.IsArgument);
                        if (Data.Filled(incoming))
                            win.Dispatcher.BeginInvoke(new Action(() => win.ReceiveShareArgument(incoming)));
                        if(PublicOptions.Has("startup"))win.Loaded+=(o,e)=>win.CheckRelease(true);
                        app.Run(win);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("无法打开作品库或窗口，未重建作品库。\n" + ex.Message + "\n\n资料位置：" + path + "\n若资料损坏，请先复制整个资料文件夹，再按使用说明从备份恢复。", "阅视听", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
                finally
                {
                    guard.ReleaseMutex();
                }
            }
        }
    }
}
