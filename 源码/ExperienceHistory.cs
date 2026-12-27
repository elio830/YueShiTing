using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using static Journal.UI;

namespace Journal
{
    partial class Desk
    {
        internal FrameworkElement CompactStars(decimal? score)
        {
            var row = new ContentPresenter
            {
                Content = Row.Stars(score),
                ContentTemplate = (DataTemplate)FindResource("RatingStars")
            };
            return new Viewbox { Width = 78, Height = 14, Child = row, IsHitTestVisible = false };
        }

        // Decode attachments for one page of earlier records at a time. Keep edit
        // indices in journal order even though the screen shows newest first.
        FrameworkElement ExperienceHistory(Work work, int selected)
        {
            const int size = 6;
            int count = work.Experiences.Count;
            int pageIndex = selected >= 0 && selected < count ? (count - 1 - selected) / size : 0;
            int last = (count - 1) / size;
            var stream = V();
            var heading = T("以前的记录 · " + count + " 次", 16, Ink, true);
            var actions = H();
            var panel = V(heading, actions, stream);
            void Reveal(FrameworkElement target)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                {
                    if (target.IsLoaded && openId == work.Id)
                        target.BringIntoView(new Rect(0, 0, 1, Math.Min(210, target.ActualHeight)));
                }));
            }
            void Page(int index, bool first)
            {
                pageIndex = Math.Min(Math.Max(index, 0), last);
                stream.Children.Clear();
                actions.Children.Clear();
                if (last != 0)
                {
                    var newer = Small("较新的记录", () => Page(pageIndex - 1, false));
                    var older = Small("更早的记录", () => Page(pageIndex + 1, false));
                    newer.IsEnabled = pageIndex > 0;
                    older.IsEnabled = pageIndex < last;
                    var pageNumber = T($"{pageIndex + 1} / {last + 1}", 12, Muted);
                    actions.Children.Add(Gap(newer, 0, 8));
                    actions.Children.Add(Gap(pageNumber, 9, 8, 9));
                    actions.Children.Add(Gap(older, 0, 8));
                }
                for (int offset = pageIndex * size; offset < Math.Min((pageIndex + 1) * size, count); ++offset)
                {
                    int entryIndex = count - offset - 1;
                    var entry = work.Experiences[entryIndex];
                    bool focused = entryIndex == selected;
                    var indicator = $"第{entryIndex + 1}次" + (focused ? "  ·  来自足迹" : "");
                    var time = "体验于 " + Experience.TimeLabel(entry.Date) + "  ·  记录于 " +
                        Experience.When(entry.RecordedAt ?? entry.RecordedOn);
                    var label = T(indicator, 13, GreenText, true);
                    var score = T("我的评分 · " + Data.ScoreText(entry.Score), 13, Rust, true);
                    FrameworkElement rated = entry.Score.HasValue ?
                        (FrameworkElement)H(Gap(CompactStars(entry.Score), 0, 2, 7), score) : score;
                    var card = V(Ends(label, rated), Gap(T(time, 12, Muted), 0, 5));
                    if (Data.Filled(entry.Impression)) card.Children.Add(Gap(T(entry.Impression, 16, Ink, true), 0, 9));
                    if (Data.Filled(entry.Notes)) card.Children.Add(Gap(T(entry.Notes, 14), 0, 7));
                    if (entry.Attachments?.Count > 0) card.Children.Add(JournalMedia.Display(this, path, entry.Attachments));
                    var edit = Small("编辑这次记录", () =>
                        Experience.Edit(this, lib.Works.First(z => z.Id == work.Id), entryIndex, SaveWork));
                    edit.HorizontalAlignment = HorizontalAlignment.Left;
                    card.Children.Add(Gap(edit, 0, 9));
                    var block = Card(card, focused ? Rail : White, 13, focused ? GreenText : UI.Line);
                    stream.Children.Add(Gap(block, 0, 10));
                    if (first && focused) Reveal(block);
                }
                if (!first) Reveal(heading);
            }
            Page(pageIndex, true);
            return panel;
        }
    }
}
