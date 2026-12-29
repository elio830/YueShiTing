using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static Journal.UI;

namespace Journal
{
    // The text field is authoritative. Stars and fine-tuning use that same value.
    static class EntryRating
    {
        internal static FrameworkElement For(TextBox score)
        {
            var image = new Image { Width = 135, Height = 24, Stretch = Stretch.Fill };
            var hits = new UniformGrid { Rows = 1, Columns = 10 };
            var stars = new Grid { Width = 135, Height = 30, VerticalAlignment = VerticalAlignment.Center };
            stars.Children.Add(image);
            stars.Children.Add(hits);
            var help = "每半颗星代表1分。在评分框按↑或↓可微调0.1分。";
            score.ToolTip = help;

            decimal? Value()
            {
                if (!Data.Filled(score.Text)) return null;
                try
                {
                    decimal value = Data.Number(score.Text, "我的评分");
                    return Data.OwnScore(value) ? (decimal?)value : null;
                }
                catch (System.IO.InvalidDataException) { return null; }
            }
            void Show() => image.Source = CardArtwork.Rating(Value() ?? 0m);
            void Set(decimal? value)
            {
                score.Text = value?.ToString("0.0", CultureInfo.InvariantCulture) ?? "";
                score.CaretIndex = score.Text.Length;
                Show();
            }
            void Step(decimal delta)
            {
                var value = Value();
                if (!value.HasValue && Data.Filled(score.Text)) { score.Focus(); score.SelectAll(); return; }
                Set(Math.Max(0m, Math.Min(10m, (value ?? 0m) + delta)));
            }
            for (int i = 1; i <= 10; ++i)
            {
                int point = i;
                var hit = Name(new Button {
                    Background = Brushes.Transparent, MinHeight = 0, Padding = new Thickness(0),
                    IsTabStop = false, Focusable = false, ToolTip = point + "分 · " + help
                }, "评" + point + "分");
                hit.MouseEnter += (s,e) => image.Source = CardArtwork.Rating(point);
                hit.Click += (s,e) => Set(point);
                hits.Children.Add(hit);
            }
            stars.MouseLeave += (s,e) => Show();
            score.TextChanged += (s,e) => Show();
            score.PreviewKeyDown += (s,e) => {
                if (Keyboard.Modifiers != ModifierKeys.None || (e.Key != Key.Up && e.Key != Key.Down)) return;
                e.Handled = true;
                Step(e.Key == Key.Up ? 0.1m : -0.1m);
            };
            Show();
            var clear = Name(Small("清空", () => Set(null)), "清空评分");
            clear.ToolTip = "清空后按未评分保存";
            var bar = Desk.Wrap(stars, Name(Small("−0.1", () => Step(-0.1m)), "评分减0.1"),
                Name(Small("+0.1", () => Step(0.1m)), "评分加0.1"), clear);
            foreach (FrameworkElement item in bar.Children)
            {
                item.Margin = new Thickness(0, 2, 4, 2);
                if (item is Button button) button.Padding = new Thickness(6, 5, 6, 5);
            }
            return Gap(bar, 0, -6, 0, 8);
        }
    }
}
