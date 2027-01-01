using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
    // The summary window uses existing personal observations only. It never starts a lookup.
    static partial class YearReview
    {
        internal static string Title(TrailSummary s) => "我的" + (s.Kind ?? "书影音") + "年报";
        internal static string Number(decimal? d) => d.HasValue ?
            decimal.Round(d.Value, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture) : "—";

        internal static string Distance(decimal value) => value > 0 && value < 0.01m ? "不足0.01" : Number(value);

        internal static string Delta(decimal amount) => amount == 0 ? "持平" : Math.Abs(amount) < 0.01m ?
            (amount < 0 ? "低" : "高") + "不足0.01" : (amount < 0 ? "−" : "+") + Number(Math.Abs(amount));

        internal static IEnumerable<KeyValuePair<string, string>> Chapters(TrailSummary s, bool names, CinemaYear cinema = null)
        {
            var y = s.Timeline.Single();
            string subject = s.Kind == "书籍" ? "本书" : s.Kind == "影视" ? "部影视作品" :
                s.Kind == "音乐" ? "部音乐作品" : "部作品";
            string text = $"这一年，我记录了{s.WorkCount}{subject}，共{s.Entries.Length}次体验。";
            if (s.AgainCount > 0)
            {
                string revisit = s.Kind == "书籍" ? "重读" : s.Kind == "影视" ? "重看" : s.Kind == "音乐" ? "重听" : "重读、重看或重听";
                text += $"其中有{s.AgainCount}次是{revisit}。";
            }
            if (s.WithText > 0) text += $"我为其中{s.WithText}次体验写下了短评或感想。";
            yield return Pair("这一年", text);
            if (s.Kind == null)
                yield return Pair("书影音", $"书籍{s.KindCounts[0]}部，影视{s.KindCounts[1]}部，音乐{s.KindCounts[2]}部。");
            // A recording-year selection cannot identify when a film was seen.
            // The interactive report passes a separate visit-year snapshot.
            if (s.Kind == null || s.Kind == "影视")
            {
                if (cinema == null && s.ByExperience) cinema = new CinemaYear(s.Entries, s.Year);
                if (cinema != null && cinema.Year == s.Year && cinema.Rows.Length > 0)
                    yield return Pair("年度影院总结", cinema.Chapter);
            }
            if (s.Year > 1 && s.PreviousCount > 0)
            {
                int change = s.Entries.Length - s.PreviousCount;
                var amount = change == 0 ? "两年的体验次数相同" : $"{s.Year}年比上年{(change > 0 ? "多" : "少")}{Math.Abs(change)}次";
                string comparison = $"{s.Year - 1}年记下了{s.PreviousWorks}部作品，共{s.PreviousCount}次体验。{amount}。";
                if (s.PreviousAverage.HasValue && s.Average.HasValue)
                    comparison += $"个人均分从{Number(s.PreviousAverage)}分到{Number(s.Average)}分。";
                yield return Pair("和上一年相比", comparison);
            }
            if (s.MonthCount > 0)
            {
                string peaks = string.Join("、", Enumerable.Range(1,12).Where(i => y.Months[i-1] == y.Peak).Select(i => i + "月"));
                string rhythm = y.Months.All(m => m == y.Peak) ? $"每个月都有{y.Peak}次体验。" :
                    $"按{s.Basis}，{peaks}记录最多，" + (peaks.Contains("、") ? "各" : "共") + $"{y.Peak}次体验。";
                if (s.Days.Count > 0) rhythm += $"有足迹的日子共{s.Days.Count}天" +
                    (s.LongestStreak > 1 ? $"，最长连续{s.LongestStreak}天。" : "。");
                yield return Pair("每月足迹", rhythm);
            }
            if (s.ExactCount != s.Entries.Length)
                yield return Pair("日期说明", $"{s.Entries.Length - s.MonthCount}次只记到年，{s.MonthCount - s.ExactCount}次只记到月。连续天数只计算明确的日期。");
            string score = s.Rated == 0 ? "这一年没有打分记录。" :
                $"共有{s.Rated}次评分，均分{Number(s.Average)}分，中位数{Number(s.Median)}分。";
            if (s.RatedWorks > 0) score += $"按每部最后一次评分计算，有{s.HighWorks}部作品超过{TrailEntry.CutoffText}分。";
            if (s.Rated != 0 && s.Entries.Length > s.Rated) score += $"另有{s.Entries.Length - s.Rated}次未评分。";
            yield return Pair("我的评分", score);
            if (s.ScoresByKind.Count(x => x.Count > 0) > 1)
                yield return Pair("分项评分", string.Join("\n", s.ScoresByKind.Where(x => x.Count > 0)
                    .Select(x => x.Rated == 0 ? $"{x.Kind} · 暂未打分" :
                        $"{x.Kind} · {x.Rated}次评分，均分{Number(x.Average)}，中位数{Number(x.Median)}")));
            if (names)
            {
                for (int k = 0; k < Data.Kinds.Length; k++)
                {
                    var favorites = s.Favorites(Data.Kinds[k], false).Take(3)
                        .Select(g => $"{g.Name}（{g.HighWorks}部高分，{g.RatedWorks}部已评分）").ToList();
                    if (favorites.Count > 0)
                        yield return Pair("我偏爱的" + new[] { "作家", "导演与主创", "音乐人" }[k], string.Join("\n", favorites));
                }
                if (s.Highlights.Any()) yield return Pair("个人评分榜", string.Join("\n",
                    s.Highlights.Select(x => $"《{x.Work.Title}》  {Data.ScoreText(x.Score)}分")));
            }
            if (s.Comparisons.Length > 0)
                yield return Pair("我与大众评分", string.Join("\n",s.Comparisons.Select(c =>
                {
                    decimal n = c.MeanDifference;
                    var diff = n == 0 ? "持平" : (n > 0 ? "高" : "低") + Distance(Math.Abs(n)) + "分";
                    return $"与{c.Label}对照{c.Rows.Count}部，均分{diff}。{c.Higher}部偏高，{c.Tied}部相同，{c.Lower}部偏低，平均相差{Distance(c.MeanDistance)}分。";
                })));
            yield return Pair("统计说明", "作品按库内条目去重。均分包含历次个人评分。评分榜、创作者和平台对照每部取年内最后一次已评分记录。创作者按超过" + TrailEntry.CutoffText + "分的作品数排序，同数时已评分作品多的在前。" + (s.JoinCredits ? "同类别中可核对的中外文署名合并统计。" : "创作者按原署名统计。") + "平台分按本机保存值折合为10分，可能与体验当时不同。平均相差为分差绝对值的平均数。");
        }

        static KeyValuePair<string, string> Pair(string title, string text) =>
            new KeyValuePair<string, string>(title, text);

        internal static void Open(Window owner, List<TrailEntry> entries, TrailSummary current, Action<TrailEntry> open = null)
        {
            var years = current.Years.Where(y => y > 0).ToArray();
            if (years.Length == 0) return;
            int chosen = current.Year > 0 ? current.Year : current.Timeline.FirstOrDefault()?.Year ?? years[0];
            var window = new Window
            {
                Title = "年度报告 · 阅视听", Owner = owner, ShowInTaskbar = false, Background = B(Paper),
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = Math.Min(1060, SystemParameters.WorkArea.Width),
                Height = Math.Min(870, SystemParameters.WorkArea.Height),
                MinWidth = 670, MinHeight = 420
            };
            var root = new DockPanel { Margin = new Thickness(20,14,12,12) };
            window.Content = root;
            var heading = HeadingText("年度报告", 23);
            var year = Name(Combo(years.Select(y => y + "年").ToArray(), chosen + "年"), "报告年份");
            year.MinWidth = 96;
            year.MaxDropDownHeight = 290;
            var kind = Name(Combo(new[] { "全部类别" }.Concat(Data.Kinds).ToArray(), current.Kind ?? "全部类别"), "报告类别");
            kind.MinWidth = 107;
            var close = Small("关闭报告", () => window.Close());
            var export = Small("导出年报…", null);
            export.ToolTip = "保存可以离线打开的HTML年报";
            var poster = Btn("制作海报",null,true);
            poster.ToolTip="预览、复制或保存年度海报";
            void OpenTheater()
            {
                if (year.SelectedIndex < 0) return;
                var selected = ShowCinema(window, entries, years[year.SelectedIndex]);
                if (selected == null) return;
                window.Close();
                OpenVisit(owner, selected, open);
            }
            var cinema=Small("影院年报", OpenTheater);
            cinema.ToolTip = "按实际观影日期回看这一年的影院片单和重映场次";
            var toolbar = Ends(H(heading,Gap(year,15),Gap(kind,8)),
                H(cinema, Gap(export,7),Gap(poster,7),Gap(close,7)));
            toolbar.SizeChanged += (o,e) => heading.Visibility = e.NewSize.Width<695 ? Visibility.Collapsed : Visibility.Visible;
            Desk.DockTop(root, Gap(toolbar,0,0,9,14));
            var detail = V();
            var report = Scroll(Gap(detail,0,0,8));
            detail.MaxWidth=1160;
            var status = T("",13,Muted);
            var notice = Gap(status,0,8,0,0);
            DockPanel.SetDock(notice,Dock.Bottom);
            root.Children.Add(notice);
            root.Children.Add(report);
            TrailSummary view = null;
            CinemaYear cinemaView = null;
            CancellationTokenSource job = null;
            bool closed = false;
            async void Refresh()
            {
                if (closed || year.SelectedIndex < 0 || kind.SelectedIndex < 0) return;
                job?.Cancel();
                var pending = job = new CancellationTokenSource();
                try
                {
                    int y = years[year.SelectedIndex];
                    string k = kind.SelectedIndex == 0 ? null : Val(kind);
                    view = null;
                    cinemaView = null;
                    export.IsEnabled = poster.IsEnabled = false;
                    status.Visibility=Visibility.Visible;
                    status.Text = "正在整理年度报告…";
                    detail.Children.Clear();
                    var token = pending.Token;
                    var data = current.Year == y && current.Kind == k ? current :
                        await Task.Run(() => new TrailSummary(entries, current.ByExperience, y, k, token, current.JoinCredits), token);
                    if (closed || job != pending || pending.IsCancellationRequested) return;
                    report.ScrollToTop();
                    status.Text="";
                    status.Visibility=Visibility.Collapsed;
                    if (data.Entries.Length == 0)
                    {
                        detail.Children.Add(Cover(y,k,"按"+data.Basis,Title(data)));
                        detail.Children.Add(Gap(Centered("这一年还没有"+(k??"作品")+"记录",20,Ink,true),0,34));
                        detail.Children.Add(Gap(Centered("换个年份或类别，回看其他作品。",14,Muted),0,8));
                        return;
                    }
                    if (k == null || k == "影视") cinemaView = new CinemaYear(entries,y);
                    Compose(detail,data,cinemaView,OpenTheater);
                    view = data;
                    export.IsEnabled = poster.IsEnabled = true;
                }
                catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
                catch (Exception ex) { status.Visibility=Visibility.Visible; status.Text = "暂时无法显示报告，" + ex.Message; }
                finally
                {
                    if (job == pending) job = null;
                    pending.Dispose();
                }
            }
            window.PreviewKeyDown += (o,e) =>
            {
                if (e.Key != Key.Escape || year.IsDropDownOpen || kind.IsDropDownOpen) return;
                e.Handled = true;
                window.Close();
            };
            year.SelectionChanged += (o, e) => Refresh();
            kind.SelectionChanged += (o, e) => Refresh();
            poster.Click += (o,e) =>
            {
                if (view!=null)
                    try { AnnualPoster.Open(window,view); } catch (Exception ex) { Warn(window,ex); }
            };
            export.Click += (o, e) =>
            {
                if (view == null) return;
                var snapshot = view;
                var visits = cinemaView;
                var menu = new ContextMenu { PlacementTarget = export, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                void Choice(string label, bool names, bool covers=false)
                {
                    var option = new MenuItem { Header = label };
                    option.Click += (sender, args) =>
                    {
                        if (closed || view != snapshot) return;
                        try
                        {
                            var dialog = new SaveFileDialog { Filter = "HTML 年度报告 (*.html)|*.html", DefaultExt = ".html",
                                AddExtension = true, FileName = snapshot.Year + "年 · " + Title(snapshot) + (covers ? "（含封面）" : names ? "（含名称）" : "（仅统计）") + ".html" };
                            if (dialog.ShowDialog(window) != true) return;
                            ReportDocument.Save(snapshot, names, dialog.FileName, visits, covers);
                            status.Visibility=Visibility.Visible;
                            status.Text = "已导出" + (covers ? "含名称和可用封面的年报" : names ? "含作品和创作者名称的年报" : "仅含汇总数据的年报") + "，可离线打开。";
                        }
                        catch (Exception ex) { status.Visibility=Visibility.Visible; status.Text = "导出失败，" + ex.Message; }
                    };
                    menu.Items.Add(option);
                }
                Choice("仅导出统计 · 不含作品名和署名", false);
                Choice("导出含作品名、个人评分和创作者的年报", true);
                if (snapshot.Highlights.Any(e=>e.Work.External?.Thumbnail?.Length>0))
                    Choice("导出含名称、评分和本地封面的年报", true, true);
                menu.IsOpen = true;
            };
            window.Closed += (o, e) => { closed = true; job?.Cancel(); detail.Children.Clear(); };
            window.Loaded += (o, e) => Refresh();
            window.ShowDialog();
        }
    }
}
