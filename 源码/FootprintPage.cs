using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static Journal.UI;

namespace Journal
{
    partial class Desk
    {
        FootprintPage footprints;
        TrailState trailState;
        string trailDetailId;
        int trailOrdinal = -1;
        int trailGeneration;

        void ShowFootprints() => OpenFootprints(false);
        void BackToTrailList() => OpenFootprints(true);

        internal void MoreByCreator(string role, string name)
        {
            if (footprints == null || !ValidSearchLength(name)) return;
            // A statistics group is not proof of identity. Preserve the medium and
            // reuse the candidate chooser for short, ambiguous or unknown spellings.
            var known = Catalog.KnownCreator(name, role);
            bool fullName = known != null && (string.Equals(name, known.Name, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, known.Original, StringComparison.OrdinalIgnoreCase));
            FindResults(name, "创作者", role, !fullName, BackToTrailList);
        }

        void OpenFootprints(bool resume)
        {
            appearancePage = false;
            StopDiscovery();
            StopNine();
            details?.Stop();
            details = null;
            openId = trailDetailId = null;
            footprints?.Stop();
            if (trailGeneration != libraryGeneration || trailState == null) trailState = new TrailState();
            if (!resume) trailState.ResetSelection();
            trailGeneration = libraryGeneration;
            var root = BasePage();
            page.Content = root;
            footprints = new FootprintPage(this, root, trailState, lib.Works.ToArray(), entry =>
            {
                var id = entry.Work.Id;
                trailOrdinal = entry.Ordinal;
                if (!lib.Works.Any(w => w.Id == id)) { OpenFootprints(true); return; }
                trailDetailId = id;
                ShowDetail(id);
            }, Add);
            DrawSidebar(true);
            footprints.Start();
        }
    }

    // Retain only filters and scroll position while a work is open, never a stale
    // reference to a journal or the controls from a previous page.
    sealed class TrailState
    {
        internal bool Experience, ByTotal, DetailedScores, HighOnly;
        internal bool JoinCredits = true;
        internal readonly int[] CreatorPages = new int[3];
        internal int Polarity, StagePage, TypePage;
        internal TrailArea Scope;
        internal int Year, Page, Calendar;
        internal string Kind, ScoreKind, Search = "";
        internal TrailFilter Filter;
        internal double Scroll;
        internal void ResetSelection()
        {
            Page = 0;
            Scroll = 0;
            Filter = null;
            Search = "";
            Polarity = 0;
            HighOnly = false;
            Scope = TrailArea.Works;
        }
    }

    sealed class TrailFilter
    {
        internal readonly string Title, Source, CreatorKind, ScoreKind;
        readonly Func<TrailSummary, IEnumerable<TrailEntry>> select;
        internal TrailFilter(string title, Func<TrailSummary, IEnumerable<TrailEntry>> select, string source = null, string creatorKind = null, string scoreKind = null)
        {
            Title = title;
            this.select = select;
            Source = source;
            CreatorKind = creatorKind;
            ScoreKind = scoreKind;
        }
        internal TrailGroup Creator(TrailSummary summary) => CreatorKind == null ? null :
            summary.Creators.FirstOrDefault(x => x.Kind == CreatorKind && x.Name == Title);
        internal TrailEntry[] Apply(TrailSummary summary, bool highOnly = false)
        {
            var group = Creator(summary);
            var rows = CreatorKind == null ? select(summary) :
                (highOnly ? group?.HighRows : group?.Rows) ?? Array.Empty<TrailEntry>();
            if (ScoreKind != null) rows = rows.Where(x => x.Kind == ScoreKind);
            if (Source != null) return rows.ToArray();
            return rows.OrderByDescending(x => summary.Date(x).SortKey).ThenByDescending(x => x.Ordinal).ToArray();
        }
        internal static TrailFilter Compare(string site, string kind = null) => new TrailFilter("与" + site + "对照", s =>
        {
            var c = s.ScoresFor(kind).Comparisons.FirstOrDefault(v => v.Site == site);
            return c == null ? Enumerable.Empty<TrailEntry>() :
                c.Rows.OrderByDescending(x => Math.Abs(c.Difference(x)));
        }, site, scoreKind: kind);
        internal static TrailFilter Credits(string kind, string name) =>
            new TrailFilter(name, null, creatorKind: kind);
        internal static TrailFilter Type(string kind, string form) => new TrailFilter(form, s =>
            s.Entries.Where(x => x.Kind == kind && TrailSummary.Form(x.Work) == form));
        internal static TrailFilter Stage(string name) => new TrailFilter(name, s =>
            s.Entries.Where(x => x.When == name && x.Experienced.Year == 0));
        internal static TrailFilter Month(int year, int month) => new TrailFilter(year + "年" + month + "月", s =>
            s.Entries.Where(x => s.Date(x).Year == year && s.Date(x).Month == month));
        internal static TrailFilter Day(DateTime day) => new TrailFilter(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), s =>
            s.Entries.Where(x => s.Date(x).Exact && s.Date(x).CalendarDay == day));
        internal static TrailFilter Band(int i, string kind = null) => new TrailFilter(TrailSummary.BandNames[i] + "分", s =>
            s.Entries.Where(x => x.Band == i), scoreKind: kind);
        internal static TrailFilter Point(int i, string kind = null) => new TrailFilter(TrailSummary.PointName(i) + "分", s =>
            s.Entries.Where(x => x.Point == i), scoreKind: kind);
        internal static TrailFilter Unrated(string kind) => new TrailFilter("未评分", s =>
            s.Entries.Where(x => !x.Score.HasValue), scoreKind: kind);
        internal static TrailFilter All => new TrailFilter("全部明细", s => s.Entries);
    }

    sealed partial class FootprintPage
    {
        readonly Desk owner;
        readonly DockPanel root;
        readonly TrailState state;
        readonly Work[] works;
        readonly Action<TrailEntry> open;
        readonly Action add;
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        readonly StackPanel body = V();
        readonly ScrollViewer scroll;
        readonly ContentControl header = new ContentControl();
        readonly TextBlock status = T("正在整理足迹…", 13, Muted);
        List<TrailEntry> index;
        TrailSummary summary;
        TextBox query;
        CancellationTokenSource job, listing;
        bool stopped;

        internal FootprintPage(Desk owner, DockPanel root, TrailState state, Work[] works, Action<TrailEntry> open, Action add)
        {
            this.owner = owner;
            this.root = root;
            this.state = state;
            this.works = works;
            this.open = open;
            this.add = add;
            Desk.DockTop(root, header);
            Desk.DockTop(root, Gap(status, 0, 0, 0, 10));
            scroll = Scroll(Gap(body, 0, 0, 5, 4));
            root.Children.Add(scroll);
            root.SizeChanged += (sender, e) =>
            {
                bool small = e.NewSize.Width + root.Margin.Left + root.Margin.Right < 735;
                root.Margin = small ? new Thickness(17, 16, 15, 10) : new Thickness(32, 25, 26, 14);
            };
            root.PreviewKeyDown += (sender, e) =>
            {
                bool back = Keyboard.Modifiers == ModifierKeys.Alt && (e.Key == Key.System ? e.SystemKey : e.Key) == Key.Left;
                if (state.Filter == null || !back && e.Key != Key.Escape) return;
                e.Handled = true;
                if (!back && query?.Text.Length > 0) query.Clear();
                else Overview();
            };
        }

        internal void Stop()
        {
            if (stopped) return;
            stopped = true;
            lifetime.Cancel();
            lifetime.Dispose();
        }

        internal void Search()
        {
            if (stopped || summary == null || job != null) return;
            if (state.Filter == null) Inspect(TrailFilter.All);
            query?.Focus();
            query?.SelectAll();
        }

        internal async void Start()
        {
            header.Content = Gap(HeadingText("我的足迹", 28), 0, 0, 0, 12);
            try
            {
                var token = lifetime.Token;
                index = await Task.Run(() => TrailEntry.Read(works, token), token);
                if (!stopped) Refresh();
            }
            catch (OperationCanceledException) when (stopped) { }
            catch (Exception ex) { Failure(ex); }
        }

        void Failure(Exception ex)
        {
            if (stopped) return;
            status.Text = "整理足迹时出现问题，请重新打开本页。" + ex.Message;
            status.Visibility = Visibility.Visible;
        }

        async void Refresh()
        {
            if (stopped || index == null) return;
            job?.Cancel();
            var active = job = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            try
            {
                var token = active.Token;
                bool experience = state.Experience, joinCredits = state.JoinCredits;
                int year = state.Year;
                string kind = state.Kind;
                if (summary != null)
                {
                    body.IsEnabled = false;
                    status.Text = "正在整理足迹…";
                    status.Visibility = Visibility.Visible;
                }
                var view = await Task.Run(() => new TrailSummary(index, experience, year, kind, token, joinCredits), token);
                if (token.IsCancellationRequested || stopped || job != active) return;
                summary = view;
                state.Year = summary.Year;
                status.Visibility = Visibility.Collapsed;
                body.IsEnabled = true;
                if (state.Filter == null) Overview();
                else Inspect(state.Filter, true);
            }
            catch (OperationCanceledException) when (active.IsCancellationRequested) { }
            catch (Exception ex) { Failure(ex); }
            finally
            {
                if (job == active) job = null;
                active.Dispose();
            }
        }

        static TextBlock Line(string s, double size = 13, string color = Ink, bool bold = false)
        {
            var t = NineWorks.LineText(s, size, color, bold);
            t.ToolTip = s;
            return t;
        }

        static Button Plain(string label, object content, Action click)
        {
            var b = Btn(label, click);
            b.Content = content;
            b.MinHeight = 0;
            b.Padding = new Thickness(0);
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.Background = Brushes.Transparent;
            return b;
        }

        static Grid PairAt(FrameworkElement a, FrameworkElement b, double minWidth, double left = 1, double right = 1,
            bool sizeToRight = false)
        {
            var grid = Columns("*", "14", "*");
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            At(grid, a, 0); At(grid, b, 2);
            bool? stacked = null;
            grid.SizeChanged += (sender, e) =>
            {
                bool small = e.NewSize.Width < minWidth;
                if (small == stacked) return;
                stacked = small;
                grid.ColumnDefinitions[0].Width = new GridLength(left, GridUnitType.Star);
                grid.ColumnDefinitions[1].Width = new GridLength(small ? 0 : 14);
                grid.ColumnDefinitions[2].Width = small ? new GridLength(0) :
                    sizeToRight ? GridLength.Auto : new GridLength(right, GridUnitType.Star);
                Grid.SetRow(b, small ? 1 : 0); Grid.SetColumn(b, small ? 0 : 2);
                b.Margin = new Thickness(0, small ? 12 : 0, 0, 0);
            };
            return grid;
        }

        static string Mean(decimal? value) => value.HasValue ?
            decimal.Round(value.Value, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture) : "—";
        static string Delta(decimal value)
        {
            if (value != 0 && Math.Abs(value) < 0.01m) return (value > 0 ? "高" : "低") + "<0.01";
            decimal n = decimal.Round(value, 2, MidpointRounding.AwayFromZero);
            return (n > 0 ? "+" : "") + n.ToString("0.00", CultureInfo.InvariantCulture);
        }
        static string KindName(string kind) => kind ?? "全部";
        static string Role(string kind) => kind == "书籍" ? "作家" : kind == "影视" ? "导演与主创" : "音乐人";
        static string KindInk(string kind) => kind == "书籍" ? GreenText : kind == "影视" ? Rust : Night ? "#A9CFE9" : "#345E80";
        static string Shade(string kind) => kind == "书籍" ? Night ? "#74BEA1" : "#327867" :
            kind == "影视" ? Night ? "#E7A576" : "#C57649" : Night ? "#91B2D2" : "#6486AF";

        void Refilter()
        {
            state.ResetSelection();
            state.Calendar = state.TypePage = state.StagePage = 0;
            Array.Clear(state.CreatorPages, 0, state.CreatorPages.Length);
            Refresh();
        }

        FrameworkElement Toolbar()
        {
            var basis = Name(Combo(new[] { "按记录时间", "按体验时间" }, state.Experience ? "按体验时间" : "按记录时间"), "足迹时间依据");
            basis.MinWidth = 120;
            basis.ToolTip = "按记录时间使用写下手记的日期，按体验时间使用你填的年、月、日。两者互不补填。";
            var years = summary.Years;
            var year = Name(Combo(years.Select(TrailSummary.YearText).ToArray(), summary.Period), "足迹年份");
            year.MinWidth = 106;
            year.MaxDropDownHeight = 300;
            bool canReport = years.Any(n => n > 0);
            var report = Btn("年度报告", () =>
            {
                if (job == null && !stopped)
                    try { YearReview.Open(owner, index, summary); }
                    catch (Exception ex) { Warn(owner, ex); }
            }, true);
            report.IsEnabled = canReport;
            report.ToolTip = canReport ? "阅读年度回顾，制作分享海报" : "请先补充年份或切换时间依据";
            ToolTipService.SetShowOnDisabled(report, true);
            var top = PairAt(HeadingText("我的足迹", 29), H(basis, Gap(year, 7), Gap(report, 8)), 510, sizeToRight:true);
            basis.SelectionChanged += (o, e) =>
            {
                if (basis.SelectedIndex < 0 || stopped) return;
                state.Experience = basis.SelectedIndex == 1;
                Refilter();
            };
            year.SelectionChanged += (o, e) =>
            {
                if (year.SelectedIndex < 0 || stopped) return;
                state.Year = years[year.SelectedIndex];
                Refilter();
            };
            var tabs = H();
            for (int j = -1; j < Data.Kinds.Length; ++j)
            {
                string kind = j < 0 ? null : Data.Kinds[j];
                int count = j < 0 ? summary.KindCounts.Sum() : summary.KindCounts[j];
                bool active = kind == state.Kind;
                var name = KindName(kind);
                var tab = Small("足迹 · " + name, () =>
                {
                    if (state.Kind == kind) return;
                    state.Kind = kind;
                    state.ScoreKind = null;
                    Refilter();
                });
                tab.Content = H(T(name, 13, active ? GreenText : Muted, active),
                    Gap(T(count.ToString(), 12, active ? GreenText : Muted), 6));
                tab.ToolTip = $"{name} · {count}部作品";
                tab.Background = active ? B(Soft) : Brushes.Transparent;
                tab.Padding = new Thickness(8, 4, 8, 4);
                tabs.Children.Add(Gap(tab, 0, 0, 3));
            }
            var details = Small("查看明细", () => Inspect(TrailFilter.All));
            details.ToolTip = "查看当前范围的作品与历次体验（Ctrl+F）";
            details.IsEnabled = summary.Entries.Length > 0;
            var sub = Ends(tabs, details);
            sub.SizeChanged += (o, e) =>
            {
                bool narrow = e.NewSize.Width < 575;
                foreach (Button tab in tabs.Children)
                {
                    tab.Padding = new Thickness(narrow ? 5 : 8, 4, narrow ? 5 : 8, 4);
                    ((StackPanel)tab.Content).Children[1].Visibility = e.NewSize.Width < 495 ? Visibility.Collapsed : Visibility.Visible;
                }
            };
            return V(top, Gap(sub, 0, 12, 0, 12));
        }

        void Overview()
        {
            if (summary == null || stopped) return;
            state.Filter = null;
            body.IsEnabled = true;
            listing?.Cancel();
            query = null;
            header.Content = Toolbar();
            body.Children.Clear();
            if (summary.Entries.Length == 0)
            {
                var empty = index.Count == 0;
                string help = empty ? "每次写下的书影音手记都会在这里留下足迹。" :
                    "当前范围没有记录。可以换一个年份或查看全部类别。";
                var action = empty ? Btn("记一部作品", add, true) :
                    Btn("查看全部足迹", () => { state.Kind = state.ScoreKind = null; state.Year = 0; Refilter(); }, true);
                action.HorizontalAlignment = HorizontalAlignment.Left;
                body.Children.Add(Card(V(HeadingText(empty ? "从第一部作品开始" : "暂时没有足迹", 22),
                    Gap(T(help, 14, Muted), 0, 10), Gap(action, 0, 18)), Rail, 24, null));
                return;
            }
            body.Children.Add(Hero());
            if (summary.Year != TrailSummary.Undated) body.Children.Add(Gap(Rhythm(), 0, 14));
            body.Children.Add(Gap(ScoreSection(), 0, 14));
            body.Children.Add(Gap(People(), 0, 14));
            body.Children.Add(Gap(TypesAndStages(), 0, 14));
            var explain = T("统计只在本机进行。作品按作品库条目去重，体验包含历史手记与当前记录。"
                + "个人均分按每次已评分的体验计算，0分有效，未评分不参与。"
                + "按体验时间支持年、年月和完整日期。只有精确到日的记录进入日历。", 12, Muted);
            body.Children.Add(Gap(explain, 4, 14, 8, 8));
            var offset = state.Scroll;
            scroll.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!stopped && state.Filter == null) scroll.ScrollToVerticalOffset(offset);
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        FrameworkElement Hero()
        {
            var s = summary;
            var art = new Border { CornerRadius = new CornerRadius(14), HorizontalAlignment = HorizontalAlignment.Right };
            var coast = (Night ? NightArt : LibraryArt).Value.Clone();
            coast.AlignmentX = AlignmentX.Right;
            art.Background = coast;
            art.OpacityMask = new LinearGradientBrush(Colors.Transparent, Colors.Black, new Point(0.23, 0), new Point(0.68, 0));
            RenderOptions.SetBitmapScalingMode(art, BitmapScalingMode.HighQuality);
            var banner = new Grid { MinHeight = 138 };
            banner.Children.Add(new Border { Background = B(Night ? "#102627" : "#FAEBD4"), CornerRadius = art.CornerRadius });
            banner.Children.Add(art);
            var words = V();
            var stats = new UniformGrid { Rows = 1, Columns = 3, HorizontalAlignment = HorizontalAlignment.Left };
            FrameworkElement Metric(string name, string value, string tint)
            {
                var number = T(value, value.Length > 5 ? 25 : 33, tint, true);
                number.FontFamily = new FontFamily("Cambria, Segoe UI, Microsoft YaHei UI");
                System.Windows.Documents.Typography.SetNumeralStyle(number, FontNumeralStyle.Lining);
                return V(number, Gap(T(name, 13, Night ? "#C6D7CF" : "#4F554F"), 0, 3));
            }
            stats.Children.Add(Metric("作品数", s.WorkCount.ToString(), Ink));
            stats.Children.Add(Metric("体验次数", s.Entries.Length.ToString(), Ink));
            stats.Children.Add(Metric("我的均分", Mean(s.Average), Rust));
            words.Children.Add(stats);
            var links = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left };
            void Chip(string name, TrailFilter f)
            {
                var b = Plain(name, T(name, 12, GreenText, true), () => Inspect(f));
                b.Padding = new Thickness(3, 4, 3, 4);
                links.Children.Add(Gap(b, 0, 0, 9));
            }
            Chip($"再记 {s.AgainCount} 次", new TrailFilter("再记一次", v => v.Entries.Where(x => x.Again)));
            Chip($"有文字 {s.WithText} 次", new TrailFilter("有短评或感想", v => v.Entries.Where(x => x.HasText)));
            Chip($"已评分 {s.Rated} 次", new TrailFilter("已评分", v => v.Entries.Where(x => x.Score.HasValue)));
            if (s.Year == TrailSummary.All && s.Unplaced > 0)
                Chip($"未定年份 {s.Unplaced} 次", new TrailFilter("未定年份", v => v.Entries.Where(x => v.Date(x).Year == 0)));
            words.Children.Add(Gap(links, -3, 11));
            words.VerticalAlignment = VerticalAlignment.Center;
            banner.Children.Add(words);
            banner.SizeChanged += (o, e) =>
            {
                double w = e.NewSize.Width;
                bool compact = w < 670;
                art.Width = Math.Max(0, Math.Min(w - 205, e.NewSize.Height * 3.5));
                art.Opacity = compact ? 0.32 : 1;
                stats.Width = Math.Min(465, Math.Max(330, w * 0.57));
                links.MaxWidth = Math.Max(330, Math.Min(w - 38, 484));
                words.Margin = new Thickness(compact ? 18 : 25, 15, 5, 15);
            };
            return banner;
        }

        static FrameworkElement Meter(double fraction, string color, double height = 8)
        {
            var grid = new Grid { Height = height, VerticalAlignment = VerticalAlignment.Center };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(fraction, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - fraction, GridUnitType.Star) });
            var bg = new Border { Background = B(Soft), CornerRadius = new CornerRadius(height / 2) };
            Grid.SetColumnSpan(bg, 2); grid.Children.Add(bg);
            if (fraction > 0)
                grid.Children.Add(new Border { Background = B(color), CornerRadius = bg.CornerRadius });
            return grid;
        }

        FrameworkElement ScoreSection()
        {
            FrameworkElement Cards(TrailScores view) =>
                PairAt(Distribution(view), Differences(view), 700);
            if (summary.Kind != null) return Cards(summary.Scores);

            // Keep the year, the calendar and creator rankings in place when comparing media.
            var strip = new UniformGrid { Columns = 4 };
            var cards = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
            var controls = new List<(Button Tab, TrailScores View, TextBlock Title, TextBlock Mean, TextBlock Count)>();
            void Choose(TrailScores view)
            {
                state.ScoreKind = view.Kind;
                foreach (var row in controls)
                {
                    bool active = row.View == view;
                    string color = row.View.Kind == null ? GreenText : KindInk(row.View.Kind);
                    row.Tab.Background = active ? B(row.View.Kind == null ? Soft : Tint(row.View.Kind)) : B(White);
                    row.Tab.BorderBrush = B(active ? color : UI.Line);
                    row.Title.Foreground = row.Mean.Foreground = B(active ? color : Ink);
                    row.Title.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
                    AutomationProperties.SetItemStatus(row.Tab, active ? "已选择" : "");
                }
                cards.Content = Cards(view);
            }
            foreach (var view in new[] { summary.Scores }.Concat(summary.ScoresByKind))
            {
                var title = T(KindName(view.Kind), 13, Ink, true);
                var average = T(Mean(view.Average), 16, Ink, true);
                var count = T(view.Rated + "次", 12, Muted);
                var tab = Small("评分 · " + title.Text, () => Choose(view));
                var line = H(title, Gap(average, 10), Gap(count, 9));
                line.HorizontalAlignment = HorizontalAlignment.Center;
                tab.Content = line;
                tab.Margin = new Thickness(strip.Children.Count == 0 ? 0 : 4, 0, strip.Children.Count == 3 ? 0 : 4, 0);
                tab.Padding = new Thickness(3, 7, 3, 7);
                tab.BorderThickness = new Thickness(1);
                tab.ToolTip = $"{title.Text} · {view.Rated}次评分 · 均分 {average.Text} · 中位数 {Mean(view.Median)}。仅切换下方两项统计。";
                controls.Add((tab, view, title, average, count));
                strip.Children.Add(tab);
            }
            strip.SizeChanged += (o, e) =>
            {
                strip.Columns = e.NewSize.Width < 420 ? 2 : 4;
                foreach (var row in controls)
                {
                    row.Count.Visibility = e.NewSize.Width / strip.Columns < 184 ? Visibility.Collapsed : Visibility.Visible;
                    row.Tab.Margin = strip.Columns == 2 ? new Thickness(2, 2, 2, 2) :
                        new Thickness(row.View == summary.Scores ? 0 : 4, 0, row.View == summary.ScoresByKind.Last() ? 0 : 4, 0);
                }
            };
            Choose(summary.ScoresFor(state.ScoreKind));
            return V(strip, Gap(cards, 0, 8));
        }

        FrameworkElement Distribution(TrailScores s)
        {
            var content = V();
            var bands = V();
            var toggle = Small("切换评分分组", null);
            content.Children.Add(Ends(T("个人评分分布", 17, Ink, true), toggle));
            content.Children.Add(Gap(T($"{s.Rated} 次评分   ·   均分 {Mean(s.Average)}   ·   中位数 {Mean(s.Median)}", 12, Muted), 0, 5));
            content.Children.Add(bands);
            void Draw()
            {
                bool fine = state.DetailedScores;
                var counts = fine ? s.Points : s.Bands;
                int max = Math.Max(1, counts.Max());
                toggle.Content = fine ? "合并分段" : "细分到1分";
                toggle.ToolTip = fine ? "每2分一组" : "每1分一组，满分单列";
                bands.Children.Clear();
                for (int i = counts.Length - 1; i >= 0; i--)
                {
                    string band = fine ? TrailSummary.PointName(i) : TrailSummary.BandNames[i];
                    var line = Columns("65", "*", "55", "60");
                    At(line, T(band, 13, Ink), 0);
                    At(line, Meter((double)counts[i] / max, i >= (fine ? 8 : 4) ? Amber : Shade("书籍")), 1);
                    var n = T(counts[i].ToString(), 13, Ink, true);
                    n.TextAlignment = TextAlignment.Right;
                    At(line, n, 2);
                    var percent = s.Rated == 0 ? "—" : (100.0 * counts[i] / s.Rated).ToString("0.#",CultureInfo.InvariantCulture) + "%";
                    var portion = T(percent, 12, Muted);
                    portion.TextAlignment = TextAlignment.Right;
                    At(line, portion, 3);
                    int index = i;
                    var button = Plain(band + "分 · " + counts[i] + "次", line,
                        () => Inspect(fine ? TrailFilter.Point(index, s.Kind) : TrailFilter.Band(index, s.Kind)));
                    button.ToolTip = s.Rated == 0 ? "还没有评分" : band + "分，占已评分体验的" + percent;
                    button.Padding = new Thickness(2, 5, 4, 5);
                    if (counts[i] == 0) { button.IsTabStop = false; button.Cursor = Cursors.Arrow; button.IsHitTestVisible = false; }
                    bands.Children.Add(Gap(button, 0, i == counts.Length - 1 ? 11 : 1));
                }
            }
            toggle.Click += (o, e) => { state.DetailedScores = !state.DetailedScores; Draw(); };
            Draw();
            int unrated = s.Count - s.Rated;
            var details = Plain("查看未评分体验", T($"未评分 {unrated} 次  ›", 12, GreenText),
                () => Inspect(TrailFilter.Unrated(s.Kind)));
            details.Padding = new Thickness(2, 4, 2, 4);
            details.HorizontalAlignment = HorizontalAlignment.Left;
            content.Children.Add(Gap(details, 0, 7));
            return Card(content);
        }

        FrameworkElement Differences(TrailScores scores)
        {
            var lines = V(Ends(T("我与大众评分", 17, Ink, true), T("平均分差 · 我 − 平台", 12, Muted)));
            var rows = scores.Comparisons;
            if (rows.Length == 0)
            {
                var note = T("暂时没有可对照的评分", 14, Ink, true);
                lines.Children.Add(Gap(note, 0, 24));
                string help = scores.Count == 0 ? "这个类别在当前时段没有记录。" : scores.RatedWorks == 0 ? "先为作品打个分，再关联平台资料。" :
                    $"已给{scores.RatedWorks}部作品打分。可以在作品详情里核对平台版本，或为已关联的原站页面补录社区评分。";
                lines.Children.Add(Gap(T(help, 13, Muted), 0, 8));
            }
            foreach (var item in rows)
            {
                string site = item.Site;
                var diff = item.MeanDifference;
                var row = Columns("*", "Auto", "74");
                At(row, Line(item.WorkWide ? site + " · 全书" : site, 14, Ink, true), 0);
                At(row, T(item.Rows.Count + " 部", 12, Muted), 1);
                var number = T(Delta(diff), 16, diff > 0 ? Rust : diff < 0 ? GreenText : Muted, true);
                number.TextAlignment = TextAlignment.Right;
                At(row, number, 2);
                var compare = Line($"高 {item.Higher}  ·  持平 {item.Tied}  ·  低 {item.Lower}    平均相差 {YearReview.Distance(item.MeanDistance)} 分", 12, Muted);
                var b = Plain("对照" + site, V(row, Gap(compare, 0, 2)), () => Inspect(TrailFilter.Compare(site, scores.Kind)));
                b.Padding = new Thickness(2, 3, 4, 3);
                b.ToolTip = (item.WorkWide ? "此平台汇总同一作品的各版评分。\n" : "") + $"按差值绝对值查看作品和评分日期，其中{item.Manual.Count}部用了手动记录。";
                lines.Children.Add(Gap(b, 0, 7));
            }
            string scope = rows.Any(c => c.WorkWide) ? "标有“全书”的平台汇总各版评分。" : "";
            lines.Children.Add(Gap(T("每部取所选范围内最后一次打分，对照本机保存的社区评分，统一折合为10分。" + scope +
                "平均分差保留正负，平均相差取绝对值。", 12, Muted), 0, 12));
            return Card(lines);
        }

        FrameworkElement People()
        {
            var people = new StackPanel();
            var order = Name(Combo(new[] { "按高分作品数", "按接触数量" },
                state.ByTotal ? "按接触数量" : "按高分作品数"), "创作者排行方式");
            order.MinWidth = 128;
            var combine = Name(new CheckBox { Content = "合并同一人的署名", IsChecked = state.JoinCredits,
                VerticalAlignment = VerticalAlignment.Center, Foreground = B(Ink), FontSize = 12 }, "合并同一人的署名");
            combine.ToolTip = "作家和导演显示中文名。音乐人使用英文原名，非英文原名优先显示中文。同类别中已核对的全名和简称合并，合著分别计入。悬停可核对原署名，取消勾选可分开查看。";
            void ApplyCombination(object sender, RoutedEventArgs args)
            {
                if (stopped || state.Filter != null) return;
                state.JoinCredits = combine.IsChecked == true;
                state.Scroll = scroll.VerticalOffset;
                Array.Clear(state.CreatorPages, 0, state.CreatorPages.Length);
                Refresh();
            }
            combine.Checked += ApplyCombination;
            combine.Unchecked += ApplyCombination;
            var rule = T("", 12, Muted);
            void Rank()
            {
                people.Children.Clear();
                rule.Text = state.ByTotal ? "按不同作品数排序，包含未评分作品。合作者分别计入。" :
                    $"只计个人评分超过{TrailEntry.CutoffText}分的作品。每部取所选时段内最后一次打分。高分作品数相同，已评分作品多的在前。";
                var kinds = Data.Kinds.Where(k => state.Kind == null || state.Kind == k).ToArray();
                var grid = new Grid();
                for (int i = 0; i < kinds.Length; ++i)
                {
                    grid.ColumnDefinitions.Add(new ColumnDefinition());
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                }
                foreach (var kind in kinds)
                {
                    var list = summary.Favorites(kind, state.ByTotal).ToArray();
                    int k = Array.IndexOf(Data.Kinds, kind);
                    const int limit = 3;
                    int max = Math.Max(0, (list.Length - 1) / limit);
                    var group = V();
                    void Fill()
                    {
                        int page = state.CreatorPages[k] = Math.Min(state.CreatorPages[k], max);
                        group.Children.Clear();
                        var title = H(Icon(kind, KindInk(kind), 16), Gap(T(Role(kind), 14, KindInk(kind), true), 8),
                            Gap(T(list.Length.ToString(), 12, Muted), 6));
                        group.Children.Add(Gap(title, 4, 4, 0, 7));
                        if (list.Length == 0)
                            group.Children.Add(Gap(T(state.ByTotal ? "还没有创作者署名" : "暂无高分作品，可切换到“按接触数量”。", 12, Muted), 4, 8));
                        for (int i = page * limit; i < Math.Min(list.Length, (page + 1) * limit); ++i)
                        {
                            var person = list[i];
                            string name = person.Name;
                            var item = Columns(i < 99 ? "26" : "50", "*");
                            var rank = T((i + 1).ToString("00"), 12, i == 0 ? Rust : Muted, true);
                            rank.FontFamily = new FontFamily("Cambria");
                            At(item, rank, 0);
                            string description = state.ByTotal ? person.Works + " 部 · " + person.Rows.Length + " 次体验" :
                                $"{person.HighWorks} 部高分 · {person.RatedWorks} 部已评分";
                            var who = V(Line(name, 14, Ink, true), Gap(Line(description, 12, Muted), 0, 3));
                            At(item, who, 1);
                            var b = Plain(Role(kind) + " · " + name, item, () => Inspect(TrailFilter.Credits(kind, name)));
                            b.ToolTip = $"{name} · {person.Works}部作品，{person.RatedWorks}部已评分，{person.HighWorks}部超过{TrailEntry.CutoffText}分";
                            if (person.Spellings.Any(n => n != name)) b.ToolTip += "\n原署名 · " + string.Join(" / ", person.Spellings);
                            b.Padding = new Thickness(4, 6, 4, 6);
                            group.Children.Add(b);
                        }
                        if (max == 0) return;
                        var prev = Small("上一组" + Role(kind), () => { state.CreatorPages[k]--; Fill(); });
                        var next = Small("下一组" + Role(kind), () => { state.CreatorPages[k]++; Fill(); });
                        prev.Content = "‹"; next.Content = "›";
                        prev.IsEnabled = page > 0; next.IsEnabled = page < max;
                        var count = T((page + 1) + " / " + (max + 1), 12, Muted);
                        group.Children.Add(Gap(H(prev, Gap(count, 10, 0, 10), next), 3, 5));
                    }
                    Fill();
                    group.Margin = new Thickness(3, 0, 8, 7);
                    At(grid, group, grid.Children.Count);
                }
                bool? single = null;
                grid.SizeChanged += (o, e) =>
                {
                    bool narrow = e.NewSize.Width < 645;
                    if (narrow == single) return;
                    single = narrow;
                    for (int i = 0; i < kinds.Length; ++i)
                    {
                        grid.ColumnDefinitions[i].Width = narrow && i > 0 ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
                        Grid.SetRow(grid.Children[i], narrow ? i : 0);
                        Grid.SetColumn(grid.Children[i], narrow ? 0 : i);
                    }
                };
                people.Children.Add(grid);
            }
            order.SelectionChanged += (o, e) =>
            {
                state.ByTotal = order.SelectedIndex == 1;
                Array.Clear(state.CreatorPages, 0, state.CreatorPages.Length);
                Rank();
            };
            Rank();
            return Card(V(Ends(T("偏爱的创作者", 17, Ink, true), H(combine, Gap(order, 13))), Gap(rule, 0, 5, 0, 14), people));
        }

        FrameworkElement GroupLinks(bool stages)
        {
            var groups = stages ? summary.Stages : summary.Forms;
            int size = stages ? 10 : 18;
            int last = Math.Max(0, (groups.Length - 1) / size);
            var title = T(stages ? "写在体验时间里的片段" : "作品类型", stages ? 15 : 17, Ink, true);
            var list = new WrapPanel();
            var line = T("", 12, Muted);
            var previous = Small("上一组", null);
            var next = Small("下一组", null);
            string section = stages ? "体验时间" : "作品类型";
            Name(previous, section + "上一组");
            Name(next, section + "下一组");
            void Render(int page)
            {
                page = Math.Max(0, Math.Min(page, last));
                if (stages) state.StagePage = page;
                else state.TypePage = page;
                previous.IsEnabled = page > 0;
                next.IsEnabled = page < last;
                line.Text = $"{page + 1} / {last + 1}";
                list.Children.Clear();
                foreach (var group in groups.Skip(page * size).Take(size))
                {
                    string name = group.Name, kind = group.Kind;
                    string caption = stages ? name + "  " + group.Rows.Length + " 次" :
                        (name == WorkTypes.Unknown ? kind + " · " : "") + name + "  " + group.Works;
                    var b = Small(stages ? "回看 · " + name : caption,
                        () => Inspect(stages ? TrailFilter.Stage(name) : TrailFilter.Type(kind, name)));
                    b.Content = Line(caption, 12, stages ? GreenText : KindInk(kind), !stages);
                    b.MaxWidth = stages ? 208 : 195;
                    if (!stages) b.Background = B(Tint(kind));
                    b.ToolTip = (stages ? "" : kind + " · ") + $"{name} · {group.Works}部作品 · {group.Rows.Length}次体验";
                    list.Children.Add(Gap(b, 0, 0, 6, 7));
                }
            }
            int Current() => stages ? state.StagePage : state.TypePage;
            previous.Click += (o, e) => Render(Current() - 1);
            next.Click += (o, e) => Render(Current() + 1);
            Render(Current());
            var bar = last == 0 ? (FrameworkElement)title :
                Ends(title, H(previous, Gap(line, 10, 6, 10), next));
            return V(bar, Gap(list, 0, 10));
        }

        FrameworkElement TypesAndStages()
        {
            var box = V(GroupLinks(false));
            if (summary.Stages.Length > 0)
                box.Children.Add(Gap(GroupLinks(true), 0, 12));
            if (summary.Unplaced > 0)
            {
                var missing = Small($"查看未定年份的 {summary.Unplaced} 次体验", () =>
                {
                    if (state.Year == TrailSummary.Undated) Inspect(TrailFilter.All);
                    else { state.Year = TrailSummary.Undated; Refilter(); }
                });
                missing.HorizontalAlignment = HorizontalAlignment.Left;
                box.Children.Add(Gap(missing, 0, 10));
            }
            return Card(box);
        }
    }
}
