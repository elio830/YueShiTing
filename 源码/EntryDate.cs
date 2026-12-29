using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using static Journal.UI;

namespace Journal
{
    static class EntryDate
    {
        // Use the same field as typing, undo and draft recovery. A shortcut
        // stores a calendar day once, never a moving label such as "今天".
        internal static WrapPanel Shortcuts(TextBox field, Work entry = null)
        {
            field.ToolTip = "点日期按钮，或按 yyyy-MM-dd 填写，例如 2026-12-29。其他写法保留在手记里，不计入体验足迹。";
            var recorded = TrailDate.Recorded(entry?.RecordedAt, entry?.RecordedOn);
            string Day(int offset) => DateTime.Today.AddDays(offset).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            void Set(string value)
            {
                if (field.Text != value)
                {
                    field.SelectAll();
                    field.SelectedText = value;
                    field.Select(value.Length, 0);
                }
                field.Focus();
            }
            Button Choice(string label, Func<string> value)
            {
                var button = Small(label, () => Set(value()));
                button.Padding = new Thickness(6, 5, 6, 5);
                button.ToolTip = label;
                button.ToolTipOpening += (s,e) => button.ToolTip = "体验日期 · " + value();
                return button;
            }
            var today = Choice("今天", () => Day(0));
            var yesterday = Choice("昨天", () => Day(-1));
            var earlier = Choice("前天", () => Day(-2));
            var clear = Name(Small("×", () => Set("")), "清空体验时间");
            clear.ToolTip = "清空体验时间";
            clear.MinWidth = 26;
            clear.Padding = new Thickness(5);
            var bar = Desk.Wrap(today, yesterday, H(earlier, Gap(clear, 4)));
            if (recorded.Exact && recorded.Label != Data.Today)
                bar.Children.Insert(0, Choice("同记录日", () => recorded.Label));
            foreach (FrameworkElement element in bar.Children)
                element.Margin = new Thickness(0, 2, 4, 2);
            var hint = T("未计入体验足迹，需填 yyyy-MM-dd", 11, Muted);
            bar.Children.Add(hint);
            void Refresh()
            {
                clear.IsEnabled = field.Text.Length > 0;
                var value = field.Text.Trim();
                hint.Visibility = value.Length > 0 && !TrailDate.Experienced(value).Exact ?
                    Visibility.Visible : Visibility.Collapsed;
            }
            field.TextChanged += (s,e) => Refresh();
            Refresh();
            return bar;
        }

        internal static FrameworkElement UnderField(TextBox field, Work entry = null) =>
            Gap(Shortcuts(field, entry), 0, -6, 0, 8);
    }
}
