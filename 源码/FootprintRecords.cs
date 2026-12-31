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
    internal enum TrailArea { Works, ExperienceTime, RecordTime, Writing, Media, Screenings }

    // A match must belong to the selected experience. Searching past notes on
    // a work must not also return its other reads, screenings or listens.
    internal sealed class TrailQuery
    {
        internal static readonly string[] Areas = { "作品与创作者", "体验时间", "记录时间", "短评和感想", "附件说明", "观影标签" };
        internal static readonly string[] Hints = { "搜索作品名或创作者", "如大三上、2024年3月", "如2025年或2025-03-06",
            "搜索短评或感想，多个词用空格分开", "搜索附件名、说明或分组文字", "输入影院、重映或待补日期" };
        readonly TrailArea area;
        readonly TrailDate date;
        readonly string[] terms;
        readonly string text;
        internal TrailQuery(TrailArea area, string query)
        {
            this.area = area;
            text = query.Trim();
            terms = text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (area == TrailArea.RecordTime || area == TrailArea.ExperienceTime) date = TrailDate.Flexible(text);
        }

        internal bool Matches(TrailEntry x)
        {
            if (area == TrailArea.RecordTime || area == TrailArea.ExperienceTime)
            {
                var actual = area == TrailArea.ExperienceTime ? x.SearchDate : x.Recorded;
                if (date.Year > 0) return actual.Year == date.Year &&
                    (date.Month == 0 || date.Month == actual.Month) && (date.Day == 0 || date.Day == actual.Day);
                if (text == "未定年份") return actual.Year == 0;
                if (area == TrailArea.RecordTime && (text == "未记录" || text == "未填写")) return actual.Year == 0;
                if (area == TrailArea.ExperienceTime && text == "未填写") return !Data.Filled(x.When);
                return ContainsAll(area == TrailArea.ExperienceTime ? x.When : actual.Label);
            }
            if (area == TrailArea.Screenings)
                return x.Cinema && ContainsAll("影院",x.ReRelease ? "重映" : null,x.Experienced.Exact ? null : "待补日期");
            if (area == TrailArea.Writing) return ContainsAll(x.Writing, x.Impression);
            if (area == TrailArea.Media && x.Media != null)
            {
                foreach (var file in x.Media)
                    if (file != null && ContainsAll(file.Name, file.Caption, file.GroupCaption)) return true;
            }
            return false;
        }

        // Show the matching part of the note, even when a short review exists.
        internal static string Excerpt(TrailEntry entry, string input)
        {
            string text = Data.Filled(entry.Impression) ? entry.Impression : entry.Writing;
            if (!Data.Filled(text)) return "";
            int hit = 0;
            if (Data.Filled(input))
            {
                string term = input.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                if (Data.Filled(term))
                {
                    foreach (var field in new[] { entry.Impression, entry.Writing })
                    {
                        int i = field?.IndexOf(term, StringComparison.OrdinalIgnoreCase) ?? -1;
                        if (i >= 0) { text = field; hit = i; break; }
                    }
                }
            }
            int start = Math.Max(0, hit - 10);
            if (start > 0 && char.IsLowSurrogate(text[start])) start--;
            int end = Math.Min(text.Length, start + 120);
            if (end < text.Length && char.IsHighSurrogate(text[end - 1])) end--;
            return (start > 0 ? "…" : "") + text.Substring(start, end - start).Replace('\r', ' ').Replace('\n', ' ')
                + (end < text.Length ? "…" : "");
        }

        bool ContainsAll(string a, string b = null, string c = null)
        {
            bool Has(string field, string word) => field?.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
            foreach (var word in terms)
                if (!Has(a, word) && !Has(b, word) && !Has(c, word)) return false;
            return true;
        }
    }

    sealed partial class FootprintPage
    {
        // Keep the current period and sort order. Match local spellings, original titles,
        // aliases and creator/title combinations without querying outside the journal.
        readonly CandidateIndex<Work> workIndex = new CandidateIndex<Work>();
        readonly SemaphoreSlim searchWorker = new SemaphoreSlim(1, 1);
        async Task<TrailEntry[]> FindAsync(TrailEntry[] rows, string text, TrailArea scope, TrailComparison site, int polarity,
            CancellationToken token)
        {
            await searchWorker.WaitAsync(token);
            try { return await Task.Run(() => Find(rows, text, scope, site, polarity, token), token); }
            finally { searchWorker.Release(); }
        }

        TrailEntry[] Find(TrailEntry[] rows, string text, TrailArea scope, TrailComparison site, int polarity,
            CancellationToken token)
        {
            if (text.Length == 0 && polarity == 0) return rows;
            var search = text.Length > 0 && scope == TrailArea.Works ? new SearchText(text, token) : null;
            var detail = text.Length > 0 && scope != TrailArea.Works ? new TrailQuery(scope, text) : null;
            bool cinema = search != null && text == "影院";
            bool reRelease = search != null && text == "重映";
            if (search != null) workIndex.Prepare(Catalog.CreditRevision, works.Length);
            var selected = new List<TrailEntry>();
            foreach (var x in rows)
            {
                token.ThrowIfCancellationRequested();
                if (polarity > 0 && site != null && Math.Sign(site.Difference(x)) != 2 - polarity) continue;
                if (search != null && !(cinema && x.Cinema || reRelease && x.ReRelease) && !workIndex.Matches(search, x.Work)) continue;
                if (detail != null && !detail.Matches(x)) continue;
                selected.Add(x);
            }
            return selected.ToArray();
        }

        void Inspect(TrailFilter filter, bool resume = false)
        {
            if (stopped || summary == null || body.IsEnabled == false) return;
            if (!resume)
            {
                state.ResetSelection();
                state.Scroll = scroll.VerticalOffset;
                state.HighOnly = state.Portrait && filter.CreatorKind != null && !state.ByTotal;
            }
            state.Filter = filter;
            body.Children.Clear();
            var back = Small(state.Portrait ? "‹  返回画像" : "‹  返回足迹", Overview);
            back.HorizontalAlignment = HorizontalAlignment.Left;
            var label = Line(filter.Title, 23, Ink, true);
            var actions = H();
            if (filter.CreatorKind != null && Catalog.LookupCredit(filter.Title) is string who)
            {
                var more = Small("去发现找更多作品", () => owner.MoreByCreator(filter.CreatorKind, who));
                more.ToolTip = $"在发现页查找“{who}”的{filter.CreatorKind}作品。允许联网时会向已启用的目录查询。";
                actions.Children.Add(Gap(more, 3, 0, 8));
            }
            actions.Children.Add(back);
            var name = Ends(label, actions);
            var info = T($"{summary.Period}  ·  {KindName(filter.CreatorKind ?? filter.ScoreKind ?? summary.Kind)}  ·  按{summary.Basis}", 13, Muted);
            var value = query = Name(Box(state.Search), "搜索足迹明细");
            var area = Name(Combo(TrailQuery.Areas, TrailQuery.Areas[(int)state.Scope]), "足迹搜索范围");
            area.Width = 124;
            area.ToolTip = "只在当前明细中查找。短评、感想和附件说明只在本机检索。";
            var guide = Line(TrailQuery.Hints[(int)state.Scope], 13, Muted);
            var hint = Gap(guide, 11, 0, 6);
            AutomationProperties.SetHelpText(value, guide.Text);
            hint.IsHitTestVisible = false;
            var input = Columns("Auto", "*");
            At(input, Gap(area, 0, 0, 7), 0);
            At(input, new Grid { Children = { value, hint } }, 1);
            var clear = Small("清空", () => { value.Clear(); value.Focus(); });
            value.MaxLength = 240;
            TrailEntry[] rows = null, showing = Array.Empty<TrailEntry>();
            var site = summary.ScoresFor(filter.ScoreKind).Comparisons.FirstOrDefault(c => c.Site == filter.Source);
            var pager = T("", 13, Muted);
            pager.TextAlignment = TextAlignment.Center;
            var previous = Small("上一页", null);
            var next = Small("下一页", null);
            var paging = Columns("Auto", "*", "Auto");
            At(paging, previous, 0); At(paging, pager, 1); At(paging, next, 2);
            FrameworkElement context = info;
            var creator = filter.Creator(summary);
            if (creator != null || filter.PerWork)
            {
                var high = Name(new CheckBox { Content = creator != null ? $"只看高分作品（{creator.HighWorks}）" : "只看高分作品",
                    IsChecked = state.HighOnly, Foreground = B(Ink), FontSize = 13,
                    ToolTip = $"每部只显示所选时段内最后一次打分超过{TrailEntry.CutoffText}分的记录。" }, "只看高分作品");
                void ApplyHighOnly(object sender, RoutedEventArgs args)
                {
                    if (stopped || query != value) return;
                    state.HighOnly = high.IsChecked == true;
                    state.Page = 0;
                    rows = null;
                    Update(false);
                }
                high.Checked += ApplyHighOnly;
                high.Unchecked += ApplyHighOnly;
                context = Ends(info, high);
            }
            var controls = V(name, Gap(context, 0, 4, 0, 12));
            if (site != null)
            {
                var choice = Name(Combo(new[] { $"全部 {site.Rows.Count}", $"我更高 {site.Higher}",
                    $"持平 {site.Tied}", $"我更低 {site.Lower}" }), "分差方向");
                choice.SelectedIndex = state.Polarity;
                choice.MinWidth = 115;
                choice.SelectionChanged += (o, e) =>
                {
                    if (choice.SelectedIndex < 0) return;
                    state.Polarity = choice.SelectedIndex;
                    state.Page = 0;
                    Update(false);
                };
                controls.Children.Add(Ends(input, H(Gap(clear, 7), Gap(choice, 8))));
            }
            else controls.Children.Add(Ends(input, Gap(clear, 7)));
            controls.Children.Add(Gap(paging, 0, 8, 0, 9));
            header.Content = controls;
            void Show()
            {
                const int step = 10;
                int max = Math.Max(0, (showing.Length - 1) / step);
                state.Page = Math.Max(0, Math.Min(state.Page, max));
                previous.Visibility = next.Visibility = max == 0 ? Visibility.Collapsed : Visibility.Visible;
                previous.IsEnabled = state.Page > 0;
                next.IsEnabled = state.Page < max;
                pager.Text = showing.Length + (site == null && !state.HighOnly && !filter.PerWork ? (summary.ByExperience ? " 次体验" : " 条记录") : " 部作品") +
                    (max == 0 ? "" : $"  ·  {state.Page + 1} / {max + 1} 页");
                body.Children.Clear();
                if (site != null)
                    body.Children.Add(Gap(T($"按差值绝对值排序。{(site.WorkWide ? "以下是全书各版的综合评分。" : "")}{site.Rows.Count}部作品的平均分差为 {Delta(site.MeanDifference)} 分，平均相差 {YearReview.Distance(site.MeanDistance)} 分。平台分为本机保存值，可能与体验当时不同。", 12, Muted), 0, 0, 0, 10));
                if (showing.Length == 0)
                    body.Children.Add(Gap(T(value.Text.Trim().Length == 0 ? "这组足迹暂时为空。" : "没有匹配的作品。", 14, Muted), 4, 20));
                foreach (var row in showing.Skip(state.Page * step).Take(step))
                {
                    var w = row.Work;
                    var caption = Desk.RecordCaption(w);
                    var bold = Line(caption, 16, Ink, true);
                    var byline = summary.CreatorCaption(w);
                    var detail = string.Join(" · ", new[] { w.Kind, CinemaVisit.Label(row.Cinema,row.ReRelease), byline, "第" + (row.Ordinal + 1) + "次" }.Where(Data.Filled));
                    var when = "体验于 " + (Data.Filled(row.When) ? row.When : "未填写") +
                        "   ·   记录于 " + row.Recorded.Label;
                    var title = V(bold, Gap(Line(detail, 12, Muted), 0, 3), Gap(Line(when, 12, Muted), 0, 3));
                    if (filter == TrailFilter.Writing || state.Scope == TrailArea.Writing && Data.Filled(value.Text))
                    {
                        var excerpt = TrailQuery.Excerpt(row, state.Scope == TrailArea.Writing ? value.Text : null);
                        if (Data.Filled(excerpt)) title.Children.Add(Gap(Line(excerpt, 13, GreenText), 0, 5));
                    }
                    string score = Data.ScoreText(row.Score);
                    var scoreText = T(score, row.Score.HasValue ? 19 : 13, row.Score.HasValue ? Rust : Muted, true);
                    scoreText.HorizontalAlignment = HorizontalAlignment.Right;
                    var right = V(scoreText);
                    if (site == null && row.Score.HasValue)
                        right.Children.Add(Gap(owner.CompactStars(row.Score), 0, 4));
                    if (site != null)
                    {
                        var rating = site.Ratings[w.Id];
                        var scaled = TrailComparison.Ten(rating);
                        string other = scaled == decimal.Round(scaled, 2) ? Mean(scaled) :
                            scaled.ToString("0.00####", CultureInfo.InvariantCulture);
                        var delta = Delta(site.Difference(row));
                        string label = site.Manual.Contains(w.Id) ? "手填" : Data.Filled(rating.Via) ? "转引" : "平台";
                        right.Children.Clear();
                        right.Children.Add(T("差值 " + delta, 15, GreenText, true));
                        right.Children.Add(Gap(T($"我 {score}  ·  {label} {other}", 12, Ink), 0, 4));
                        right.Children.Add(Gap(T($"{rating.Date}  ·  {Data.F(rating.Value)}/{Data.F(rating.Scale)}", 11, Muted), 0, 4));
                    }
                    right.VerticalAlignment = VerticalAlignment.Center;
                    var grid = Columns("29", "*");
                    At(grid, Icon(w.Kind, KindInk(w.Kind), 17), 0);
                    At(grid, Ends(Gap(title, 0, 0, 8), right), 1);
                    var button = Plain("查看足迹 · " + caption + " · 第" + (row.Ordinal + 1) + "次", grid, () => open(row));
                    button.ToolTip = $"打开《{caption}》第{row.Ordinal + 1}次记录";
                    if (byline != Catalog.WrittenCredit(w)) button.ToolTip += "\n原署名 · " + Catalog.WrittenCredit(w);
                    button.Padding = new Thickness(12, 11, 15, 11);
                    body.Children.Add(Gap(Card(button, White, 0), 0, 0, 0, 8));
                }
                scroll.ScrollToTop();
            }
            async void Update(bool typing)
            {
                if (stopped || query != value) return;
                listing?.Cancel();
                var active = listing = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                var token = active.Token;
                var text = value.Text.Trim();
                var sign = state.Polarity;
                var scope = state.Scope;
                try
                {
                    hint.Visibility = value.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                    clear.IsEnabled = value.Text.Length > 0;
                    previous.IsEnabled = next.IsEnabled = false;
                    body.IsEnabled = false;
                    pager.Text = "正在筛选…";
                    if (filter == TrailFilter.Search && text.Length == 0)
                    {
                        // Do not populate a second copy of the unfiltered library.
                        body.Children.Clear();
                        body.IsEnabled = true;
                        previous.Visibility = next.Visibility = Visibility.Collapsed;
                        pager.Text = "输入关键词，查找所选范围内的历次体验";
                        return;
                    }
                    if (typing && text.Length > 0) await Task.Delay(30, token);
                    if (token.IsCancellationRequested || query != value || stopped) return;
                    var source = rows;
                    if (source == null)
                    {
                        var view = summary;
                        bool highOnly = state.HighOnly;
                        source = view.Entries.Length < 1500 ? filter.Apply(view, highOnly) :
                            await Task.Run(() => filter.Apply(view, highOnly), token);
                        if (query != value || token.IsCancellationRequested) return;
                        rows = source;
                    }
                    var result = text.Length == 0 && (sign == 0 || source.Length < 1500) ?
                        Find(source, text, scope, site, sign, token) : await FindAsync(source, text, scope, site, sign, token);
                    if (stopped || query != value || token.IsCancellationRequested || listing != active) return;
                    showing = result;
                    body.IsEnabled = true;
                    Show();
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception)
                {
                    if (stopped || listing != active || query != value) return;
                    body.IsEnabled = true;
                    body.Children.Clear();
                    pager.Text = "暂时无法筛选，请清空关键词重试。";
                }
                finally
                {
                    if (listing == active) listing = null;
                    active.Dispose();
                }
            }
            previous.Click += (o, e) => { state.Page--; Show(); };
            next.Click += (o, e) => { state.Page++; Show(); };
            area.SelectionChanged += (o, e) =>
            {
                if (area.SelectedIndex < 0 || query != value || stopped) return;
                state.Scope = (TrailArea)area.SelectedIndex;
                guide.Text = TrailQuery.Hints[area.SelectedIndex];
                AutomationProperties.SetHelpText(value, guide.Text);
                value.ToolTip = guide.Text;
                state.Page = 0;
                Update(false);
            };
            value.ToolTip = guide.Text;
            value.TextChanged += (o, e) => { state.Page = 0; state.Search = value.Text; Update(true); };
            Update(false);
        }
    }
}
