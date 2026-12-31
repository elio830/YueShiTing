using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static Journal.UI;

namespace Journal
{
    // A visit is a dated experience. A second screening of one film is a new visit,
    // and re-releases only count when the viewer explicitly tagged the screening.
    internal sealed class CinemaYear
    {
        internal readonly int Year, FilmCount, ReReleaseCount, RepeatFilms, Days, Rated;
        internal readonly int[] Months = new int[12], ReReleases = new int[12];
        internal readonly TrailEntry[] Rows, Undated, Best;
        internal readonly decimal? Average;

        internal CinemaYear(IEnumerable<TrailEntry> entries, int year)
        {
            Year = year;
            var visits = new List<TrailEntry>();
            var missing = new List<TrailEntry>();
            foreach (var row in entries)
            {
                if (!row.Cinema) continue;
                var date = row.Experienced;
                if (!date.Exact) { missing.Add(row); continue; }
                if (date.Year != year) continue;
                visits.Add(row);
                Months[date.Month - 1]++;
                if (row.ReRelease) ReReleases[date.Month - 1]++;
            }
            Rows = visits.OrderByDescending(e => e.Experienced.SortKey)
                .ThenByDescending(e => e.Recorded.SortKey).ThenByDescending(e => e.Ordinal).ToArray();
            Undated = missing.OrderByDescending(e => e.Recorded.SortKey).ToArray();
            Days = Rows.Select(e => e.Experienced.SortKey).Distinct().Count();
            ReReleaseCount = ReReleases.Sum();
            Rated = Rows.Count(e => e.Score.HasValue);
            Average = Rows.Average(e => e.Score);
            var films = Rows.GroupBy(e => e.Work.Id).ToArray();
            FilmCount = films.Length;
            RepeatFilms = films.Count(g => g.Skip(1).Any());
            Best = films.Select(group => group.FirstOrDefault(e => e.Score.HasValue))
                .Where(e => e != null).OrderByDescending(e => e.Score)
                .ThenByDescending(e => e.Experienced.SortKey).Take(3).ToArray();
        }

        internal string Chapter => $"按实际观影日期，{Year}年我有{Days}天去了电影院，看了{Rows.Length}场、{FilmCount}部电影，其中{ReReleaseCount}场是重映。" +
            (Rated > 0 ? $"我为{Rated}场打了分，均分{YearReview.Number(Average)}。" : "");

        internal static string Title(TrailEntry e) => ChineseTitles.Caption(ChineseTitles.For(e.Work));
    }

    static partial class YearReview
    {
        internal static void OpenCinema(Window owner, List<TrailEntry> entries, TrailSummary current,
            Action<TrailEntry> open = null, int initialYear = 0) =>
            OpenVisit(owner, ShowCinema(owner, entries, initialYear > 0 ? initialYear : current?.Year ?? 0), open);

        static void OpenVisit(Window owner, TrailEntry selected, Action<TrailEntry> open)
        {
            if (selected == null) return;
            if (open != null) open(selected);
            else if (owner is Desk desk) desk.ShowDetail(selected.Work.Id);
        }

        static TrailEntry ShowCinema(Window owner, List<TrailEntry> entries, int requested)
        {
            var tickets = entries.Where(x => x.Cinema).ToArray();
            var dated = tickets.Where(x => x.Experienced.Exact).Select(x => x.Experienced.Year).Distinct().ToArray();
            int chosen = requested > 0 ? requested : dated.Length > 0 ? dated.Max() : DateTime.Today.Year;
            var years = dated.Concat(new[] { chosen, DateTime.Today.Year }).Distinct().OrderByDescending(y => y).ToArray();
            var window = new Window
            {
                Title = "年度影院总结 · 阅视听", Owner = owner, ShowInTaskbar = false, Background = B(Paper),
                WindowStartupLocation = WindowStartupLocation.CenterOwner, MinWidth = 625, MinHeight = 395,
                Width = Math.Min(980, SystemParameters.WorkArea.Width),
                Height = Math.Min(825, SystemParameters.WorkArea.Height)
            };
            var root = new DockPanel { Margin = new Thickness(21, 16, 15, 14) };
            window.Content = root;
            var year = Name(Combo(years.Select(y => y + "年").ToArray(), chosen + "年"), "影院年份");
            year.MinWidth = 100;
            year.MaxDropDownHeight = 280;
            CinemaYear summary = null;
            TrailEntry selected = null;
            var poster = Btn("制作海报", () =>
            {
                try { CinemaPoster.Open(window, summary); }
                catch (Exception ex) { Warn(window, ex); }
            }, true);
            var close = Small("关闭", () => window.Close());
            Desk.DockTop(root, Gap(Ends(HeadingText("年度影院总结", 25),
                H(year, Gap(poster, 8), Gap(close, 8))), 0, 0, 6, 14));
            var page = V();
            var scroll = Scroll(Gap(page, 0, 0, 6));
            root.Children.Add(scroll);
            void Visit(TrailEntry entry) { selected = entry; window.Close(); }

            void Render()
            {
                if (year.SelectedIndex < 0) return;
                var s = summary = new CinemaYear(tickets, years[year.SelectedIndex]);
                page.Children.Clear();
                scroll.ScrollToTop();
                poster.IsEnabled = s.Rows.Length > 0;
                if (s.Rows.Length == 0)
                {
                    string message = "记录电影时点选“影院”，再点“今天”或填写观影日期，例如" + s.Year.ToString("0000") + "-01-15。";
                    if (dated.Length > 0) message = "切换年份可查看其他年份的影院片单。";
                    page.Children.Add(Card(V(Icon("影视", GreenText, 34),
                        Gap(Centered($"{s.Year}年还没有影院场次", 21, Ink, true), 0, 12),
                        Gap(Centered(message, 14, Muted), 0, 8)), Soft, 28, null));
                }
                else
                {
                    page.Children.Add(CinemaHeader(s));
                    var sheet = new CinemaSheet(s, Visit);
                    page.Children.Add(Gap(sheet.Calendar(), 0, 12));
                    var columns = Columns("61*", "12", "39*");
                    At(columns, sheet.List(), 0);
                    At(columns, FavoriteFilms(s, Visit), 2);
                    page.Children.Add(Gap(columns, 0, 12));
                }
                if (s.Undated.Length > 0)
                {
                    var missing = new CinemaSheet(s, Visit, true);
                    var fold = Name(new Expander
                    {
                        Header = T($"待补观影日期  ·  {s.Undated.Length}场暂未计入任何年份", 13, Rust, true),
                        Margin = new Thickness(0, 11, 0, 0), IsExpanded = s.Rows.Length == 0
                    }, "待补观影日期");
                    void Fill() { if (fold.Content == null) fold.Content = missing.List(); }
                    if (fold.IsExpanded) Fill();
                    fold.Expanded += (o,e) => Fill();
                    page.Children.Add(fold);
                }
            }
            year.SelectionChanged += (o,e) => Render();
            window.PreviewKeyDown += (o,e) =>
            {
                if (e.Key != Key.Escape || year.IsDropDownOpen) return;
                e.Handled = true;
                window.Close();
            };
            Render();
            window.ShowDialog();
            return selected;
        }

        static TextBlock Centered(string text, double size, string color, bool strong = false)
        {
            var b = T(text, size, color, strong);
            b.TextAlignment = TextAlignment.Center;
            return b;
        }

        static Border CinemaHeader(CinemaYear s)
        {
            var stats = Columns("*", "*", "*");
            void Metric(int i, string stat, string note)
            {
                At(stats, V(Centered(stat, 18, i == 1 ? Rust : GreenText, true),
                    Gap(Centered(note, 12, Muted), 0, 4)), i);
            }
            Metric(0, $"{s.FilmCount}部电影", "同一部只计一次");
            Metric(1, $"{s.ReReleaseCount}场重映", "已含在总场次中");
            Metric(2, Number(s.Average), s.Rated > 0 ? $"均分 · {s.Rated}场已评分" : "暂无个人评分");
            var hero = Columns("36*", "64*");
            At(hero, V(H(Icon("影视", GreenText, 18), Gap(T($"{s.Year}年  ·  按观影日期", 13, GreenText, true), 8)),
                Gap(HeadingText($"{s.Rows.Length}场观影", 29), 0, 5),
                Gap(T($"{s.Days}个观影日  ·  分布在{s.Months.Count(n => n > 0)}个月", 13, Muted), 0, 3)), 0);
            stats.VerticalAlignment = VerticalAlignment.Center;
            At(hero, stats, 1);
            return Card(hero, Soft, 17, null);
        }

        static Button Movie(TrailEntry row, Action<TrailEntry> open, string label, string suffix, bool showTag)
        {
            string title = CinemaYear.Title(row);
            var text = T(title, 14, Ink, true);
            text.TextWrapping = TextWrapping.NoWrap;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            var name = V(text);
            if (Data.Filled(suffix)) name.Children.Add(Gap(T(suffix, 12, Muted), 0, 2));
            var grid = Columns("Auto", "*", "Auto", "Auto");
            At(grid, Gap(T(label, 13, GreenText, true), 0, 0, 10), 0);
            At(grid, name, 1);
            if (showTag && row.ReRelease)
                At(grid, Gap(Card(T("重映", 11, Rust, true), "#F4EAD8", 4, null), 6, 0, 1), 2);
            string score = row.Score.HasValue ? Data.ScoreText(row.Score) : "未评分";
            At(grid, Gap(T(score, row.Score.HasValue ? 15 : 12, row.Score.HasValue ? Rust : Muted, true), 9), 3);
            var b = Small($"查看《{title}》第{row.Ordinal + 1}次体验", () => open(row));
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.Background = Brushes.Transparent;
            b.Content = grid;
            b.Padding = new Thickness(4, 6, 4, 6);
            b.ToolTip = $"{title}  ·  第{row.Ordinal + 1}次体验" +
                (row.Experienced.Exact ? "  ·  " + row.Experienced.Label : "") + (row.ReRelease ? "  ·  重映" : "");
            return b;
        }

        static Border FavoriteFilms(CinemaYear s, Action<TrailEntry> open)
        {
            bool rated = s.Best.Length > 0;
            var list = V(T(rated ? "影院评分榜" : "最早看的电影", 17, Ink, true),
                Gap(T(rated ? "每部取年内最近一次影院评分" : "从年初开始，按观影日期排列", 12, Muted), 0, 4, 0, 8));
            var picks = rated ? s.Best : s.Rows.Reverse().GroupBy(x => x.Work.Id).Select(g => g.First()).Take(3).ToArray();
            for (int i = 0; i < picks.Length; i++)
            {
                var row = picks[i];
                list.Children.Add(Movie(row, open, (i + 1).ToString("00"),
                    row.Experienced.Label + (row.ReRelease ? "  ·  重映" : ""), false));
            }
            if (s.RepeatFilms > 0)
                list.Children.Add(Gap(T($"这一年，有{s.RepeatFilms}部电影在影院看了不止一场。", 12, GreenText), 0, 9));
            return Card(list);
        }

        // Only materialize the visible titles. A large journal still creates
        // at most six visit rows and three rated films on each page.
        sealed class CinemaSheet
        {
            readonly CinemaYear summary;
            readonly Action<TrailEntry> open;
            readonly bool missing;
            readonly StackPanel list = V();
            readonly Button[] monthButtons = new Button[12];
            readonly StackPanel paging = H();
            readonly TextBlock heading = T("", 17, Ink, true);
            readonly TextBlock position = T("", 12, Muted);
            readonly Button previous, next, reset, reruns;
            const int PageSize = 6;
            int month, page;
            bool onlyReruns;

            internal CinemaSheet(CinemaYear year, Action<TrailEntry> open, bool missing = false)
            {
                summary = year;
                this.open = open;
                this.missing = missing;
                previous = Small("上一页", () => { page--; Draw(); });
                next = Small("下一页", () => { page++; Draw(); });
                paging.Children.Add(previous);
                paging.Children.Add(Gap(position, 8, 0, 8));
                paging.Children.Add(next);
                reset = Small("全年", () => { month = 0; page = 0; Draw(); });
                reruns = Small("只看重映", () => { onlyReruns = !onlyReruns; page = 0; Draw(); });
            }

            internal Border Calendar()
            {
                int peak = summary.Months.Max();
                var bars = new UniformGrid { Rows = 1, Columns = 12 };
                for (int i = 0; i < 12; i++)
                {
                    int number = i + 1;
                    int count = summary.Months[i], repeats = summary.ReReleases[i];
                    var column = V();
                    column.HorizontalAlignment = HorizontalAlignment.Center;
                    column.VerticalAlignment = VerticalAlignment.Bottom;
                    column.Children.Add(Centered(count == 0 ? "" : count.ToString(), 12, Ink, count == peak));
                    void Bar(int n, string color)
                    {
                        if (n > 0) column.Children.Add(new Border
                            { Height = 62d * n / peak, Width = 19, Background = B(color) });
                    }
                    Bar(repeats, Rust);
                    Bar(count - repeats, GreenText);
                    var slot = new Grid { Height = 84, Children = { column } };
                    var b = monthButtons[i] = Small(number + "月观影片单", () =>
                    {
                        month = month == number ? 0 : number; page = 0; Draw();
                    });
                    b.Background = Brushes.Transparent;
                    b.IsEnabled = count > 0;
                    b.Padding = new Thickness(0, 3, 0, 4);
                    b.Content = V(slot, Gap(Centered(number + "月", 12, Muted), 0, 4));
                    b.ToolTip = $"{number}月{count}场，其中重映{repeats}场";
                    bars.Children.Add(b);
                }
                var label = H(T("每月场次", 16, Ink, true), Gap(T("点击月份筛选片单", 12, Muted), 11));
                return Card(V(Ends(label, H(T("● 其他场次", 12, GreenText), Gap(T("● 重映", 12, Rust), 12))), Gap(bars, 0, 6)), padding:13);
            }

            internal Border List()
            {
                var layout = V();
                if (missing) layout.Children.Add(Gap(T("打开对应记录，补填完整的观影日期后即可归入当年。", 13, Muted), 0, 0, 0, 7));
                else layout.Children.Add(Gap(Ends(heading, H(reset, Gap(reruns, 6))), 0, 0, 0, 7));
                layout.Children.Add(list);
                Draw();
                return Card(layout);
            }

            void Draw()
            {
                var rows = missing ? summary.Undated : summary.Rows.Where(x =>
                    (month == 0 || x.Experienced.Month == month) && (!onlyReruns || x.ReRelease)).ToArray();
                if (!missing)
                {
                    for (int i = 0; i < 12; i++)
                        monthButtons[i].Background = month == i + 1 ? B(Soft) : Brushes.Transparent;
                    reset.Visibility = month == 0 ? Visibility.Collapsed : Visibility.Visible;
                    reruns.Content = onlyReruns ? "✓ 重映" : "只看重映";
                    reruns.Background = B(onlyReruns ? "#F4EAD8" : Soft);
                    reruns.Foreground = B(onlyReruns ? Rust : Ink);
                    reruns.Visibility = summary.ReReleaseCount == 0 ? Visibility.Collapsed : Visibility.Visible;
                    heading.Text = (month == 0 ? "影院片单" : month + "月片单") + $" · {rows.Length}场";
                }
                int pages = (rows.Length + PageSize - 1) / PageSize;
                page = Math.Max(0, Math.Min(page, pages - 1));
                list.Children.Clear();
                foreach (var row in rows.Skip(PageSize * page).Take(PageSize))
                {
                    string label = missing ? "待补" : row.Experienced.Label.Substring(5).Replace('-', '/');
                    var movie = Movie(row, open, label, missing ? "体验时间  ·  " + Experience.TimeLabel(row.When) : null, true);
                    list.Children.Add(movie);
                }
                if (rows.Length == 0) list.Children.Add(Gap(T("这个月没有重映场。取消筛选可查看其他场次。", 13, Muted), 0, 8));
                if (pages < 2) return;
                previous.IsEnabled = page > 0;
                next.IsEnabled = page + 1 < pages;
                position.Text = (page + 1) + " / " + pages;
                list.Children.Add(Gap(paging, 0, 10));
            }
        }
    }
}
