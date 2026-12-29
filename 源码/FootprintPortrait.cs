using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static Journal.UI;

namespace Journal
{
    // This view uses the same filtered entries and creator identities as the
    // overview and the annual report. It does not reopen the library.
    internal sealed class TrailPortrait
    {
        readonly TrailGroup[][] groups;
        readonly Dictionary<TrailGroup, string[]> terms = new Dictionary<TrailGroup, string[]>();
        internal readonly TrailGroup[] ByHigh;
        internal readonly int[] Mix;
        internal TrailGroup[] Groups(int mode) => groups[mode];

        internal TrailPortrait(TrailSummary s)
        {
            var works = s.Entries.GroupBy(x => x.Work).ToArray();
            var eras = works.GroupBy(g => TasteData.WorkYear(g.Key) / 10 * 10)
                .OrderByDescending(g => g.Key)
                .Select(g => new TrailGroup(g.Key == 0 ? "年份不明" : g.Key + "年代", null, g.SelectMany(x => x))).ToArray();
            var years = s.Year == TrailSummary.All
                ? s.Entries.GroupBy(x => s.Date(x).Year).OrderByDescending(g => g.Key)
                    .Select(g => new TrailGroup(g.Key == 0 ? "未定年份" : g.Key + "年", null, g)).ToArray()
                : Array.Empty<TrailGroup>();
            groups = new[] { eras, s.Forms, years };
            ByHigh = TrailSummary.ByHigh(s.Creators).ToArray();
            if (s.Kind == null)
            {
                Mix = new int[Data.Kinds.Length];
                foreach (var e in TrailEntry.LastRatings(works))
                    if (e.High) Mix[Array.IndexOf(Data.Kinds, e.Kind)]++;
            }
            else Mix = new[] { s.HighWorks, s.RatedWorks - s.HighWorks, s.WorkCount - s.RatedWorks };

            foreach (var group in s.Creators)
            {
                var names = group.Spellings.Concat(new[] { group.Name });
                var known = Catalog.KnownCreator(group.Name, group.Kind);
                if (known != null && Catalog.CreatorLabel(known) == group.Name) names = names.Concat(known.Names());
                terms[group] = names.Concat(group.Rows.Select(e => e.Work.Title)).Where(Data.Filled)
                    .Distinct().Select(SearchText.TitleKey).Where(Data.Filled).Distinct().ToArray();
            }
        }

        internal bool Matches(TrailGroup g, SearchText query) => query.Key.Length == 0 || query.Rank(terms[g]) > 0;
    }

    sealed partial class FootprintPage
    {
        void DrawPortrait()
        {
            var profile = summary.Portrait.Value;
            var headline = HeadingText($"{summary.WorkCount}部作品里，有{summary.HighWorks}部高分", 24);
            var rule = T($"{summary.RatedWorks}部已评分。每部取所选时段内最后一次有效评分，高于{TrailEntry.CutoffText}分计为高分。", 12, Muted);
            var intro = V(headline, Gap(rule, 0, 7));
            intro.VerticalAlignment = VerticalAlignment.Center;
            FrameworkElement hero = intro;
            int total = profile.Mix.Sum();
            if (total > 0)
            {
                bool all = summary.Kind == null;
                var caption = T(all ? "高分作品构成" : "评分构成", 12, GreenText, true);
                var names = all ? Data.Kinds : new[] { "高分", "其余评分", "未评分" };
                var bar = new Grid { Height = 8 };
                var labels = new WrapPanel();
                for (int i = 0; i < profile.Mix.Length; i++)
                {
                    var n = profile.Mix[i];
                    var color = Shade(Data.Kinds[i]);
                    bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(n, GridUnitType.Star) });
                    At(bar, new Border { Background = B(color) }, i);
                    var dot = new Border { Background = B(color), Width = 7, Height = 7, CornerRadius = new CornerRadius(4) };
                    labels.Children.Add(Gap(H(dot, Gap(T(names[i] + " " + n, 12, Ink), 5)), 0, 0, 15));
                }
                var mix = V(caption, Gap(bar, 0, 7, 0, 7), labels);
                mix.VerticalAlignment = VerticalAlignment.Center;
                hero = PairAt(intro, mix, 695, 1.5, 1);
            }
            body.Children.Add(Card(hero, Night ? "#203732" : "#EBF1E9", 18, null));
            body.Children.Add(Gap(PairAt(WorkDistribution(profile), People(profile), 754, 1, 1.05), 0, 14));
        }

        // Pagination state is kept in TrailState, independent of the record list
        // opened from a bar or creator. A changed filter may empty the last page.
        static FrameworkElement PortraitList(string title, int size, Func<int> count,
            Func<int, FrameworkElement> row, Func<int> page, Action<int> save,
            Func<string> empty, FrameworkElement controls, out Action update)
        {
            var list = V();
            var position = T("", 12, Muted);
            var prev = Name(Small("‹", null), title + "上一页");
            var next = Name(Small("›", null), title + "下一页");
            var pager = H(prev, Gap(position, 8, 0, 8), next);
            void Fill()
            {
                int n = count();
                int pages = Math.Max(1, (n + size - 1) / size);
                int p = Math.Max(0, Math.Min(page(), pages - 1));
                save(p);
                pager.Visibility = pages > 1 ? Visibility.Visible : Visibility.Collapsed;
                prev.IsEnabled = p > 0;
                next.IsEnabled = p + 1 < pages;
                position.Text = $"{p + 1} / {pages}";
                list.Children.Clear();
                if (n == 0) list.Children.Add(Gap(T(empty(), 13, Muted), 0, 8));
                for (int i = p * size; i < Math.Min((p + 1) * size, n); i++)
                {
                    if (i > p * size) list.Children.Add(new Border { Height = 1, Background = B(UI.Line) });
                    list.Children.Add(row(i));
                }
            }
            prev.Click += (o, e) => { save(page() - 1); Fill(); };
            next.Click += (o, e) => { save(page() + 1); Fill(); };
            update = Fill;
            Fill();
            return Card(V(Ends(T(title, 17, Ink, true), pager), Gap(controls, 0, 10), Gap(list, 0, 9)));
        }

        FrameworkElement WorkDistribution(TrailPortrait portrait)
        {
            var options = new List<string> { "作品年代", "作品类型" };
            if (summary.Year == TrailSummary.All)
                options.Add(summary.ByExperience ? "体验年份" : "记录年份");
            if (state.GroupMode >= options.Count) state.GroupMode = state.GroupPage = 0;
            var mode = Name(Combo(options.ToArray(), options[state.GroupMode]), "画像分组");
            mode.HorizontalAlignment = HorizontalAlignment.Left;
            mode.MinWidth = 114;
            var guide = T("", 12, Muted);
            int max = 1;
            var groups = portrait.Groups(state.GroupMode);
            void Prepare()
            {
                groups = portrait.Groups(state.GroupMode);
                max = groups.Length > 0 ? groups.Max(g => g.Works) : 1;
                guide.Text = state.GroupMode == 0 ? "按作品资料中的年份分组，书籍采用所选版本的出版年。" :
                    state.GroupMode == 1 ? "按作品库中的细分类分组，未分类作品单列。" :
                    "同一作品跨年时分别计入，每年取当年最后一次有效评分。";
            }
            Prepare();
            FrameworkElement Row(int i)
            {
                var group = groups[i];
                var bar = new Grid { Height = 9, VerticalAlignment = VerticalAlignment.Center };
                foreach (int value in new[] { group.HighWorks, group.Works - group.HighWorks, max - group.Works })
                    bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(value, GridUnitType.Star) });
                var baseBar = new Border { Background = B(Night ? "#49635B" : "#CBDCD4"), CornerRadius = new CornerRadius(5) };
                Grid.SetColumnSpan(baseBar, 2);
                At(bar, baseBar, 0);
                At(bar, new Border { Background = B(Night ? "#9FD7BA" : "#347A65"), CornerRadius = new CornerRadius(5) }, 0);
                var cells = Columns("102", "*", "81");
                string caption = group.Name == WorkTypes.Unknown ? group.Kind + " · " + group.Name : group.Name;
                var figure = T($"{group.HighWorks} / {group.Works}", 13, GreenText, true);
                figure.TextAlignment = TextAlignment.Right;
                At(cells, Line(caption), 0); At(cells, bar, 1); At(cells, figure, 2);
                int series = state.GroupMode;
                var b = Plain("查看分布 · " + caption, cells, () => Inspect(TrailFilter.Distribution(series, group.Name, group.Kind)));
                b.ToolTip = $"{caption} · {group.HighWorks}部高分，共{group.Works}部作品";
                b.Padding = new Thickness(3, 11, 3, 11);
                return b;
            }
            var controls = V(Ends(mode, T("高分 / 总数", 12, Muted)), Gap(guide, 0, 8));
            var card = PortraitList("作品分布", 8, () => groups.Length, Row, () => state.GroupPage, n => state.GroupPage = n,
                () => "当前范围没有作品。", controls, out var draw);
            mode.SelectionChanged += (o, e) =>
            {
                if (mode.SelectedIndex < 0) return;
                state.GroupMode = mode.SelectedIndex;
                state.GroupPage = 0;
                Prepare();
                draw();
            };
            return card;
        }

        FrameworkElement People(TrailPortrait portrait)
        {
            var order = Name(Combo(new[] { "按高分作品数", "按接触数量" },
                state.ByTotal ? "按接触数量" : "按高分作品数"), "创作者排行方式");
            order.MinWidth = 128;
            var combine = Name(new CheckBox { Content = "合并同一人的署名", IsChecked = state.JoinCredits,
                VerticalAlignment = VerticalAlignment.Center, Foreground = B(Ink), FontSize = 12 }, "合并同一人的署名");
            combine.ToolTip = "只合并同类中已核对的署名。悬停可看原署名，取消勾选可分开查看。";
            void ApplyCombination(object sender, RoutedEventArgs args)
            {
                if (stopped || state.Filter != null) return;
                state.JoinCredits = combine.IsChecked == true;
                state.Scroll = scroll.VerticalOffset;
                state.CreatorPage = 0;
                Refresh();
            }
            combine.Checked += ApplyCombination;
            combine.Unchecked += ApplyCombination;
            var filter = Name(Box(state.CreatorText), "筛选偏爱的创作者");
            filter.MaxLength = 100;
            filter.ToolTip = "按姓名、原署名或作品名查找，保留原排名。按Esc清空。";
            var rule = T("", 12, Muted);
            var controls = V(Ends(combine, order), Gap(rule, 0, 8), Gap(Desk.TasteCreditField(filter), 0, 8));
            TrailGroup[] ranked = null;
            int[] indices = null;
            void Match()
            {
                ranked = state.ByTotal ? summary.Creators : portrait.ByHigh;
                var q = new SearchText(state.CreatorText);
                indices = Enumerable.Range(0, ranked.Length).Where(i => portrait.Matches(ranked[i], q)).ToArray();
                rule.Text = state.ByTotal ? "按不同作品数排序，含未评分作品。合作者分别计入。" :
                    "高分作品同数时，已评分作品多的在前。合作者分别计入。";
            }
            Match();
            FrameworkElement Row(int i)
            {
                int index = indices[i];
                var person = ranked[index];
                string name = person.Name, kind = person.Kind;
                var cells = Columns(index < 99 ? "30" : "50", "*", "15");
                At(cells, T((index + 1).ToString("D2"), 12, index < 3 ? Rust : Muted, true), 0);
                string details = state.ByTotal ? $"{person.Works}部作品 · {person.Rows.Length}次体验" :
                    $"{person.HighWorks}部高分 · {person.RatedWorks}部已评分";
                bool pending = state.JoinCredits && PersonalCredits.Unconfirmed(kind, name);
                if (pending) details = "待核对 · " + details;
                var desc = H(Icon(kind, KindInk(kind), 13), Gap(Line(kind + " · " + details, 12, Muted), 6));
                At(cells, V(Line(name, 15, Ink, true), Gap(desc, 0, 3)), 1);
                At(cells, T("›", 16, GreenText), 2);
                var b = Plain(Role(kind) + " · " + name, cells, () => Inspect(TrailFilter.Credits(kind, name)));
                b.ToolTip = $"{name} · {person.Works}部作品，{person.RatedWorks}部已评分，{person.HighWorks}部高分";
                if (person.Spellings.Any(n => n != name)) b.ToolTip += "\n原署名 · " + string.Join(" / ", person.Spellings);
                if (pending) b.ToolTip += "\n" + PersonalCredits.Note;
                b.Padding = new Thickness(4, 7, 4, 7);
                return b;
            }
            var card = PortraitList("偏爱的创作者", 5, () => indices.Length, Row, () => state.CreatorPage, n => state.CreatorPage = n,
                () => Data.Filled(state.CreatorText) ? "没有匹配的创作者，可缩短姓名或改用作品名。" :
                    state.ByTotal ? "还没有创作者署名。" : "暂无高分作品，可切换到“按接触数量”。", controls, out var draw);
            filter.TextChanged += (o,e) =>
            {
                state.CreatorText = filter.Text;
                state.CreatorPage = 0;
                Match();
                draw();
            };
            order.SelectionChanged += (o, e) =>
            {
                if (order.SelectedIndex < 0) return;
                state.ByTotal = order.SelectedIndex == 1;
                state.CreatorPage = 0;
                Match();
                draw();
            };
            return card;
        }
    }
}
