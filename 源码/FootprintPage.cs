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
        void ShowTaste() => OpenFootprints(false, true);

        void ShowCinema(int year=0)
        {
            try { YearReview.OpenCinema(this, TrailEntry.Read(lib.Works), null, OpenCinemaEntry, year); }
            catch (Exception e) { Warn(this,e); }
        }

        internal void OpenCinemaEntry(TrailEntry entry)
        {
            string id=entry.Work.Id;
            int ordinal=entry.Ordinal, originalYear=entry.Experienced.Year;
            OpenEntryDetail(entry,libraryGeneration,"‹  返回年度影院",() =>
            {
                // A corrected or newly completed date can move the visit into
                // a different year. Follow the same entry across a save.
                var work=lib.Works.FirstOrDefault(w=>w.Id==id);
                int count=work?.Experiences?.Count ?? 0;
                var saved=ordinal<count ? work.Experiences[ordinal] :
                    work!=null && ordinal==count ? Experience.Current(work) : null;
                var date=TrailDate.Experienced(saved?.Date);
                OpenFootprints(true);
                ShowCinema(saved?.Cinema==true && date.Exact ? date.Year : originalYear);
            });
        }
        void BackToTrailList() => OpenFootprints(true);

        internal void MoreByCreator(string role, string name)
        {
            if (footprints != null) FindCredit(role, name, BackToTrailList);
        }

        void FindCredit(string role, string name, Action back)
        {
            if (!ValidSearchLength(name)) return;
            // A statistics group is not proof of identity. Preserve the medium and
            // reuse the candidate chooser for short, ambiguous or unknown spellings.
            var known = Catalog.KnownCreator(name, role);
            bool fullName = known != null && (string.Equals(name, known.Name, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, known.Original, StringComparison.OrdinalIgnoreCase));
            if (fullName && Journal.PersonalCredits.Unconfirmed(role, name)) fullName = false;
            FindResults(name, "创作者", role, !fullName, back);
        }

        void OpenFootprints(bool resume, bool portrait = false, bool? experience = null)
        {
            appearancePage = false;
            StopDiscovery();
            StopNine();
            details?.Stop();
            details = null;
            openId = trailDetailId = null;
            footprints?.Stop();
            if (trailGeneration != libraryGeneration || trailState == null) trailState = new TrailState();
            if (!resume)
            {
                trailState.ResetSelection();
                trailState.Portrait = portrait;
                if (experience.HasValue) trailState.SwitchBasis(experience.Value);
                trailState.CreatorText = "";
                trailState.CreatorPage = 0;
            }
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
        internal bool Portrait;
        internal string CreatorText = "";
        internal int Polarity, StagePage, GroupMode, GroupPage, CreatorPage;
        internal TrailArea Scope;
        internal int Year, Page, Calendar;
        // Backfilled entries can have entirely different ranges on the two timelines.
        // Retain each timeline's year filter and the year shown in its calendar.
        (int year, int calendar)? otherPeriod;
        internal bool SwitchBasis(bool experience)
        {
            if (Experience == experience) return false;
            var previous = (Year, Calendar);
            if (otherPeriod.HasValue) (Year, Calendar) = otherPeriod.Value;
            else
            {
                if (Year == TrailSummary.Undated) Year = TrailSummary.All;
                Calendar = 0;
            }
            otherPeriod = previous;
            Experience = experience;
            return true;
        }
        internal string Kind, Search = "";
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
        internal readonly bool PerWork;
        readonly Func<TrailSummary, IEnumerable<TrailEntry>> select;
        internal TrailFilter(string title, Func<TrailSummary, IEnumerable<TrailEntry>> select, string source = null, string creatorKind = null, string scoreKind = null, bool perWork = false)
        {
            Title = title;
            this.select = select;
            Source = source;
            CreatorKind = creatorKind;
            ScoreKind = scoreKind;
            PerWork = perWork;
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
            if (PerWork)
            {
                var items = rows.GroupBy(x => x.Work).Select(g => g.LastOrDefault(e => e.Score.HasValue) ?? g.Last());
                return items.Where(e => !highOnly || e.High).OrderByDescending(e => e.Score)
                    .ThenByDescending(e => summary.Date(e).SortKey).ThenBy(e => e.Work.Title, StringComparer.Ordinal).ToArray();
            }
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
        // Keep only the group key. An edit may move a work into a different bucket.
        internal static TrailFilter Distribution(int mode, string name, string kind) =>
            new TrailFilter(name, s => s.Portrait.Value.Groups(mode).FirstOrDefault(g =>
                g.Name == name && g.Kind == kind)?.Rows ?? Array.Empty<TrailEntry>(), scoreKind: kind, perWork: true);
        internal static TrailFilter Stage(string name) => new TrailFilter(name, s =>
            s.Entries.Where(x => x.When == name && x.SearchDate.Year == 0));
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
        internal static readonly TrailFilter Writing = new TrailFilter("有短评或感想", s => s.Entries.Where(e => e.HasText));
        internal static readonly TrailFilter Search = new TrailFilter("查找足迹", s => s.Entries);
        internal static TrailFilter Undated => new TrailFilter("未定年份", s => s.Entries.Where(e => s.Date(e).Year == 0));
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
        // Four common views of this page's fixed input, discarded with the page.
        readonly List<TrailSummary> recent = new List<TrailSummary>(4);
        int overviewVersion;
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
            if (state.Filter == null) Inspect(TrailFilter.Search);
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
            overviewVersion++;
            job?.Cancel();
            var active = job = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            try
            {
                var token = active.Token;
                bool experience = state.Experience, joinCredits = state.JoinCredits;
                int year = state.Year;
                string kind = state.Kind;
                var view = recent.FirstOrDefault(x => x.ByExperience==experience && x.Year==year &&
                    x.Kind==kind && x.JoinCredits==joinCredits);
                if (view==null)
                {
                    if (summary != null)
                    {
                        body.IsEnabled = false;
                        status.Text = "正在整理足迹…";
                        status.Visibility = Visibility.Visible;
                    }
                    view = await Task.Run(() => new TrailSummary(index, experience, year, kind, token, joinCredits), token);
                    if (token.IsCancellationRequested || stopped || job != active) return;
                    if (recent.Count==4) recent.RemoveAt(0);
                }
                else recent.Remove(view);
                recent.Add(view);
                if (state.Portrait && !view.Portrait.IsValueCreated)
                {
                    body.IsEnabled = false;
                    status.Text = "正在整理审美画像…";
                    status.Visibility = Visibility.Visible;
                    await Task.Run(() => view.Portrait.Value, token);
                    if (token.IsCancellationRequested || stopped || job != active) return;
                }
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

        internal static Grid PairAt(FrameworkElement a, FrameworkElement b, double minWidth, double left = 1, double right = 1,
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

        void Refilter(bool keepCalendar = false)
        {
            state.ResetSelection();
            if (!keepCalendar) state.Calendar = 0;
            state.GroupPage = state.StagePage = state.CreatorPage = 0;
            state.CreatorText = "";
            Refresh();
        }

        FrameworkElement Toolbar()
        {
            var basis = Name(Combo(new[] { "按记录时间", "按体验时间" }, state.Experience ? "按体验时间" : "按记录时间"), "足迹时间依据");
            basis.MinWidth = 120;
            basis.ToolTip = "记录足迹按写下手记的日期统计。体验足迹只统计用日期按钮或按 yyyy-MM-dd 填写的有效日期。";
            var years = summary.Years;
            var year = Name(Combo(years.Select(TrailSummary.YearText).ToArray(), summary.Period), "足迹年份");
            year.MinWidth = 106;
            year.MaxDropDownHeight = 300;
            bool canReport = years.Any(n => n > 0);
            var report = Btn("年度报告", () =>
            {
                if (job == null && !stopped)
                    try { YearReview.Open(owner, index, summary, owner.OpenCinemaEntry); }
                    catch (Exception ex) { Warn(owner, ex); }
            }, true);
            report.IsEnabled = canReport;
            report.ToolTip = canReport ? "阅读年度回顾，制作分享海报" : summary.ByExperience ? "请先填写完整的体验日期" : "请先补充记录日期";
            ToolTipService.SetShowOnDisabled(report, true);
            var cinema = Btn("年度影院", () =>
            {
                if (job != null || stopped) return;
                try { YearReview.OpenCinema(owner, index, summary, owner.OpenCinemaEntry); }
                catch (Exception ex) { Warn(owner, ex); }
            });
            cinema.ToolTip = "按观影日期回顾影院场次、重映和片单";
            cinema.Content = H(Icon("影视", GreenText, 16),Gap(T("年度影院",14,GreenText,true),7));
            AutomationProperties.SetName(cinema,"年度影院");
            // The two timelines have dedicated tabs. Only the portrait needs a basis picker.
            basis.Visibility = state.Portrait ? Visibility.Visible : Visibility.Collapsed;
            var top = PairAt(HeadingText("我的足迹", 29), H(basis, Gap(year, 7), Gap(cinema, 8), Gap(report, 8)), state.Portrait ? 680 : 540, sizeToRight:true);
            basis.SelectionChanged += (o, e) =>
            {
                if (basis.SelectedIndex < 0 || stopped) return;
                if (state.SwitchBasis(basis.SelectedIndex == 1)) Refilter(keepCalendar: true);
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
                    Refilter();
                });
                tab.Content = H(T(name, 13, active ? GreenText : Muted, active),
                    Gap(T(count.ToString(), 12, active ? GreenText : Muted), 6));
                var scores = summary.ScoresFor(kind);
                tab.ToolTip = $"{name} · {count}部作品" + (summary.Kind == null || active
                    ? $" · {scores.Rated}次评分 · 均分 {Mean(scores.Average)}" : "");
                tab.Background = active ? B(Soft) : Brushes.Transparent;
                tab.Padding = new Thickness(8, 4, 8, 4);
                tabs.Children.Add(Gap(tab, 0, 0, 3));
            }
            var sections = H();
            void Section(string label, bool? experience, string help)
            {
                bool selected = experience.HasValue ? !state.Portrait && state.Experience == experience.Value : state.Portrait;
                var button = Btn(label, () =>
                {
                    if (stopped) return;
                    bool portrait = !experience.HasValue;
                    bool changed = !portrait && state.SwitchBasis(experience.Value);
                    if (!changed && state.Portrait == portrait) return;
                    state.Portrait = portrait;
                    if (changed) Refilter(keepCalendar: true);
                    else { state.ResetSelection(); Refresh(); }
                });
                button.ToolTip = help;
                button.Background = Brushes.Transparent;
                button.Foreground = B(selected ? GreenText : Muted);
                button.FontSize = 14;
                button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
                button.Padding = new Thickness(3, 6, 3, 7);
                AutomationProperties.SetItemStatus(button, selected ? "已选择" : "");
                sections.Children.Add(Gap(new Border {
                    Child = button, BorderThickness = new Thickness(0, 0, 0, 2),
                    BorderBrush = selected ? B(GreenText) : Brushes.Transparent
                }, 0, 0, 18));
            }
            Section("记录足迹", false, "按每次写下手记的日期统计，包括后来补记的作品。");
            Section("体验足迹", true, "只统计用日期按钮或按 yyyy-MM-dd 填写的有效体验日期。");
            Section("审美画像", null, "查看作品年代、类型和你偏爱的创作者。");
            var line = new Grid();
            line.Children.Add(new Border { Background = B(UI.Line), Height = 1, VerticalAlignment = VerticalAlignment.Bottom });
            line.Children.Add(sections);
            var sub = PairAt(line, tabs, 594, sizeToRight: true);
            sub.SizeChanged += (o, e) =>
            {
                bool narrow = e.NewSize.Width < 655;
                foreach (Button tab in tabs.Children)
                {
                    tab.Padding = new Thickness(narrow ? 5 : 8, 4, narrow ? 5 : 8, 4);
                    ((StackPanel)tab.Content).Children[1].Visibility = e.NewSize.Width < 360 || (e.NewSize.Width >= 594 && e.NewSize.Width < 650) ? Visibility.Collapsed : Visibility.Visible;
                }
            };
            return V(top, Gap(sub, 0, 12, 0, 12));
        }

        void Overview()
        {
            if (summary == null || stopped) return;
            int generation = ++overviewVersion;
            state.Filter = null;
            body.IsEnabled = true;
            listing?.Cancel();
            query = null;
            header.Content = Toolbar();
            body.Children.Clear();
            if (summary.Entries.Length == 0)
            {
                var empty = index.Count == 0;
                bool needsDate = !empty && summary.ByExperience && summary.Years.Length == 1;
                string help = needsDate ? "写手记时点“今天”等日期按钮，或填写完整日期（如 2026-12-29）。其他写法保留在记录足迹里。" :
                    empty ? "每次写下的书影音手记都会在这里留下足迹。" :
                    "当前范围没有记录。可以换一个年份或查看全部类别。";
                var action = needsDate ? Btn("查看记录足迹", () =>
                {
                    state.Portrait = false;
                    state.SwitchBasis(false);
                    Refilter(keepCalendar: true);
                }, true) : empty ? Btn("记一部作品", add, true) :
                    Btn("查看全部足迹", () => { state.Kind = null; state.Year = 0; Refilter(); }, true);
                action.HorizontalAlignment = HorizontalAlignment.Left;
                body.Children.Add(Card(V(HeadingText(needsDate ? "还没有完整的体验日期" : empty ? "从第一部作品开始" : "暂时没有足迹", 22),
                    Gap(T(help, 14, Muted), 0, 10), Gap(action, 0, 18)), Rail, 24, null));
                return;
            }
            if (state.Portrait)
            {
                DrawPortrait();
                RestoreScroll(generation);
                return;
            }
            body.Children.Add(Hero());
            if (summary.Year != TrailSummary.Undated)
                body.Children.Add(Gap(Rhythm(), 0, 14));
            if (state.Scroll>0)
            {
                // Returning from a detail: preserve the full extent before restoring the offset.
                body.Children.Add(Gap(ScoreSection(), 0, 14));
                OverviewTail(generation);
                return;
            }
            // Give input and the first screen priority over the sections below the fold.
            void Later(Action render)
            {
                root.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
                {
                    if (stopped || generation!=overviewVersion || state.Filter!=null) return;
                    try { render(); }
                    catch (Exception ex) { Failure(ex); }
                }));
            }
            scroll.ScrollToTop();
            Later(() => {
                body.Children.Add(Gap(ScoreSection(), 0, 14));
                Later(()=>OverviewTail(generation));
            });
        }

        void OverviewTail(int generation)
        {
            if (summary.Stages.Length > 0)
                body.Children.Add(Gap(Card(Stages()), 0, 14));
            var explain = T("统计只在本机进行。作品按作品库条目去重，体验包含历史手记与当前记录。"
                + "个人均分按每次已评分的体验计算，0分有效，未评分不参与。"
                + "体验足迹只统计用日期按钮或按 yyyy-MM-dd 填写的有效日期。", 12, Muted);
            body.Children.Add(Gap(explain, 4, 14, 8, 8));
            RestoreScroll(generation);
        }

        void RestoreScroll(int generation)
        {
            var offset = state.Scroll;
            if (offset<=0) { if (state.Portrait) scroll.ScrollToTop(); return; }
            scroll.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!stopped && generation==overviewVersion && state.Filter==null) scroll.ScrollToVerticalOffset(offset);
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
            stats.Children.Add(Metric(s.ByExperience ? "体验次数" : "记录次数", s.Entries.Length.ToString(), Ink));
            stats.Children.Add(Metric("我的均分", Mean(s.Average), Rust));
            words.Children.Add(stats);
            var links = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left };
            void Chip(string name, TrailFilter f)
            {
                var b = Plain(name, T(name, 12, GreenText, true), () => Inspect(f));
                b.Padding = new Thickness(3, 4, 3, 4);
                links.Children.Add(Gap(b, 0, 0, 9));
            }
            if (s.AgainCount > 0) Chip($"再记 {s.AgainCount} 次", new TrailFilter("再记一次", v => v.Entries.Where(x => x.Again)));
            if (s.WithText > 0) Chip($"短评与感想 {s.WithText} 次", TrailFilter.Writing);
            if (s.Rated > 0 && s.Rated < s.Entries.Length) Chip($"已评分 {s.Rated} 次", new TrailFilter("已评分", v => v.Entries.Where(x => x.Score.HasValue)));
            if (!s.ByExperience && s.Year <= 0 && s.Unplaced > 0)
                Chip($"未定年份 {s.Unplaced} 次", TrailFilter.Undated);
            if (links.Children.Count > 0) words.Children.Add(Gap(links, -3, 11));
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

        // The pinned category filter drives the whole page. Retain the
        // side-by-side means without a second, independent set of tabs.
        FrameworkElement ScoreSection()
        {
            var cards = PairAt(Distribution(summary.Scores), Differences(summary.Scores), 700);
            if (summary.Kind != null) return cards;
            var rated = summary.ScoresByKind.Where(s => s.Rated > 0).ToArray();
            if (rated.Length < 2) return cards;
            var means = new WrapPanel();
            foreach (var s in rated)
            {
                var caption = H(Icon(s.Kind, KindInk(s.Kind), 14),
                    Gap(T(s.Kind, 13, KindInk(s.Kind), true), 6), Gap(T(Mean(s.Average), 14, Ink, true), 7));
                caption.ToolTip = $"{s.Rated}次评分 · 中位数 {Mean(s.Median)}";
                means.Children.Add(Gap(caption, 0, 0, 18, 3));
            }
            return V(Gap(H(T("分类均分", 13, Muted), Gap(means, 15)), 3, 1, 0, 8), cards);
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
            if (unrated == 0) return Card(content);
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

        FrameworkElement Stages()
        {
            var groups = summary.Stages;
            const int size = 10;
            int last = Math.Max(0, (groups.Length - 1) / size);
            var title = T("体验阶段", 16, Ink, true);
            var list = new WrapPanel();
            var line = T("", 12, Muted);
            var previous = Small("上一组", null);
            var next = Small("下一组", null);
            const string section = "体验阶段";
            Name(previous, section + "上一组");
            Name(next, section + "下一组");
            void Render(int page)
            {
                page = Math.Max(0, Math.Min(page, last));
                state.StagePage = page;
                previous.IsEnabled = page > 0;
                next.IsEnabled = page < last;
                line.Text = $"{page + 1} / {last + 1}";
                list.Children.Clear();
                foreach (var group in groups.Skip(page * size).Take(size))
                {
                    string name = group.Name;
                    var b = Small("回看 · " + name, () => Inspect(TrailFilter.Stage(name)));
                    b.Content = Line(name + "  " + group.Rows.Length + " 次", 12, GreenText);
                    b.MaxWidth = 208;
                    b.ToolTip = $"{name} · {group.Works}部作品 · {group.Rows.Length}次体验";
                    list.Children.Add(Gap(b, 0, 0, 6, 7));
                }
            }
            int Current() => state.StagePage;
            previous.Click += (o, e) => Render(Current() - 1);
            next.Click += (o, e) => Render(Current() + 1);
            Render(Current());
            var bar = last == 0 ? (FrameworkElement)title :
                Ends(title, H(previous, Gap(line, 10, 6, 10), next));
            return V(bar, Gap(list, 0, 10));
        }
    }
}
