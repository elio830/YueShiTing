using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static Journal.UI;

namespace Journal
{
    sealed partial class FootprintPage
    {
        FrameworkElement Rhythm()
        {
            var years = summary.Timeline;
            var content = V();
            if (years.Length == 0)
            {
                content.Children.Add(T("还没有明确的年份", 17, Ink, true));
                content.Children.Add(Gap(T("可以切换顶部时间依据，或在作品详情里补充体验年份。现有内容仍计入全部时间。", 13, Muted), 0, 9));
                return Card(content);
            }
            var panel = new ContentControl();
            var year = years.FirstOrDefault(y => y.Year == state.Calendar) ?? years[0];
            var picker = Name(Combo(years.Select(y => y.Year + "年").ToArray(), year.Year + "年"), "回看日历年份");
            picker.Visibility = years.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
            picker.MinWidth = 98;
            picker.MaxDropDownHeight = 300;
            var heading = T("年度足迹", 17, Ink, true);
            var note = Line("", 12, Muted);
            var only = Small("只看这一年", () => { state.Year = year.Year; Refilter(); });
            only.Visibility = summary.Year == TrailSummary.All && (years.Length > 1 || summary.Unplaced > 0) ?
                Visibility.Visible : Visibility.Collapsed;
            var legend = H();
            foreach (var kind in Data.Kinds.Where(k => summary.Kind == null || summary.Kind == k))
            {
                var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4),
                    Background = B(Shade(kind)), VerticalAlignment = VerticalAlignment.Center };
                legend.Children.Add(Gap(H(dot, Gap(T(kind, 12, Muted), 5)), 10));
            }
            var toolbar = H(picker, Gap(only, 7), legend);
            content.Children.Add(PairAt(V(heading, Gap(note, 0, 4)), toolbar, 660, sizeToRight:true));
            content.Children.Add(Gap(panel, 0, 10));
            void Show()
            {
                state.Calendar = year.Year;
                heading.Text = year.Year + "年 · 月度足迹";
                string total = $"{year.WorkCount} 部作品，{year.Count} 次体验";
                note.Text = total + (year.Days.Count > 0 ? $"，有足迹的日子共 {year.Days.Count} 天" : "");
                note.ToolTip = total;
                var chart = V();
                if (year.KnownMonth > 0) chart.Children.Add(Months(year));
                if (year.Days.Count > 0)
                {
                    string usual = $"足迹日历  ·  {year.Exact} 次有完整日期";
                    var tip = Line(usual, 12, Muted);
                    var calendar = new FootprintCalendar(year, text =>
                    {
                        tip.Text = text ?? usual;
                        tip.Foreground = B(text == null ? Muted : GreenText);
                    }, day => Inspect(TrailFilter.Day(day)));
                    chart.Children.Add(Gap(Ends(tip, calendar.Legend()), 0, 12, 0, 6));
                    chart.Children.Add(calendar);
                }
                if (year.Exact != year.Count)
                {
                    string msg = year.KnownMonth == 0 ? "这些体验只填写了年份，未分配到具体月份。" :
                        $"有 {year.Count - year.KnownMonth} 次只记到年，{year.KnownMonth - year.Exact} 次只记到月。";
                    chart.Children.Add(Gap(T(msg, 12, Muted), 0, 8));
                }
                panel.Content = chart;
            }
            picker.SelectionChanged += (o, e) =>
            {
                if (picker.SelectedIndex < 0) return;
                year = years[picker.SelectedIndex];
                Show();
            };
            Show();
            if (years.Length > 1)
            {
                var archive = new WrapPanel();
                foreach (var y in years.Take(12))
                {
                    var jump = Small($"{y.Year} 年 · {y.Count} 次", () => { state.Year = y.Year; Refilter(); });
                    jump.ToolTip = $"只看{y.Year}年 · {y.WorkCount} 部作品";
                    archive.Children.Add(Gap(jump, 0, 7, 7));
                }
                var expand = new Expander { Header = years.Length > 12 ? "近12个有记录的年份" : "历年体验次数", Content = archive };
                content.Children.Add(Gap(expand, 0, 10));
            }
            return Card(content);
        }

        FrameworkElement Months(TrailYear year)
        {
            var bars = new UniformGrid { Rows = 1, Columns = 12 };
            int max = year.Peak;
            for (int m = 0; m < 12; ++m)
            {
                int count = year.Months[m], month = m + 1;
                var plot = new Grid { Height = 72.0 * count / max, MaxWidth = 35, Margin = new Thickness(3, 1, 3, 0) };
                var description = new List<string>();
                for (int k = 2; k >= 0; k--)
                {
                    int n = year.Counts[m, k];
                    if (n == 0) continue;
                    var block = new Border { Background = B(Shade(Data.Kinds[k])),
                        CornerRadius = description.Count == 0 ? new CornerRadius(4, 4, 0, 0) : new CornerRadius(0) };
                    Grid.SetRow(block, plot.RowDefinitions.Count);
                    plot.RowDefinitions.Add(new RowDefinition { Height = new GridLength(n, GridUnitType.Star) });
                    plot.Children.Add(block);
                    description.Insert(0, Data.Kinds[k] + " " + n);
                }
                var tick = T(month + "月", 11, Muted);
                tick.TextAlignment = TextAlignment.Center;
                var number = Line(count > 0 ? count.ToString() : "", 12, count == max ? GreenText : Muted, count == max);
                number.Height = 18;
                if (count > 999) number.FontSize = count > 99999 ? 9 : 10;
                number.TextAlignment = TextAlignment.Center;
                string label = $"{year.Year}年{month}月 · {count}次体验";
                var area = new Grid { Height = 94 };
                var stack = V(number, plot);
                stack.VerticalAlignment = VerticalAlignment.Bottom;
                area.Children.Add(stack);
                var hit = Plain(label, V(area, new Border { Height = 1, Background = B(UI.Line) },
                    Gap(tick, 0, 4)), () => Inspect(TrailFilter.Month(year.Year, month)));
                hit.ToolTip = label + (count > 0 ? "\n" + string.Join(" · ", description) : "");
                hit.IsTabStop = count > 0;
                if (count == 0) { hit.Cursor = Cursors.Arrow; hit.IsHitTestVisible = false; }
                bars.Children.Add(hit);
            }
            return bars;
        }
    }

    // One drawing surface for the full calendar. The same cell calculation powers
    // the pointer, keyboard focus and rendering including leap years and a 54th week.
    sealed class FootprintCalendar : FrameworkElement
    {
        sealed class CalendarPeer : FrameworkElementAutomationPeer
        {
            internal CalendarPeer(FootprintCalendar owner) : base(owner) { }
            protected override string GetClassNameCore() => nameof(FootprintCalendar);
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Calendar;
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new CalendarPeer(this);

        readonly TrailYear year;
        readonly DateTime first;
        readonly int days, start, weeks;
        readonly Action<string> describe;
        readonly Action<DateTime> select;
        readonly Brush[] scale;
        readonly Pen focus;
        readonly FormattedText[] labels, months;
        int hover = -1, keyboard;
        const double Left = 20, Top = 16;
        double Pitch => Math.Max(1, (ActualWidth - Left) / weeks);
        internal FootprintCalendar(TrailYear year, Action<string> describe, Action<DateTime> select)
        {
            this.year = year;
            this.describe = describe;
            this.select = select;
            first = new DateTime(year.Year, 1, 1);
            start = ((int)first.DayOfWeek + 6) % 7;
            days = DateTime.IsLeapYear(year.Year) ? 366 : 365;
            weeks = (start + days + 6) / 7;
            keyboard = year.Days.Count == 0 ? 0 : (year.Days.Keys.Min() - first).Days;
            scale = (Night ? new[] { "#2B3C38", "#395C50", "#4B8671", "#76B497", "#B6DEC2" } :
                new[] { "#EDF0E9", "#CEE3D2", "#91C0A6", "#4C9277", "#225C4D" }).Select(B).ToArray();
            focus = new Pen(B(Rust), 1.6);
            labels = new[] { "一", "三", "五", "日" }.Select(s => new FormattedText(s,
                CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), 10,
                B(Muted), VisualTreeHelper.GetDpi(this).PixelsPerDip)).ToArray();
            months = Enumerable.Range(1, 12).Select(m => new FormattedText(m + "月",
                CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), 10,
                B(Muted), VisualTreeHelper.GetDpi(this).PixelsPerDip)).ToArray();
            Focusable = true;
            AutomationProperties.SetName(this, year.Year + "年足迹日历");
            const string help = "点选有颜色的日期查看明细。方向键按天或周移动，Page Up、Page Down跳到有记录的日期，回车打开。";
            AutomationProperties.SetHelpText(this, help);
            AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
            ToolTip = help;
            SnapsToDevicePixels = true;
        }
        internal FrameworkElement Legend()
        {
            var row = H(Gap(T("少", 11, Muted), 0, 0, 3));
            foreach (var color in scale)
                row.Children.Add(Gap(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = color }, 3));
            row.Children.Add(Gap(T("多", 11, Muted), 6));
            return row;
        }
        protected override Size MeasureOverride(Size available)
        {
            double width = double.IsInfinity(available.Width) ? 730 : available.Width;
            return new Size(width, Math.Max(7, Math.Min(16, (width - Left) / weeks)) * 7 + 3 + Top);
        }
        internal int IndexAt(Point p)
        {
            if (p.X < Left || p.X >= ActualWidth || p.Y < Top || p.Y >= ActualHeight || ActualHeight <= Top) return -1;
            int index = (int)((p.X - Left) / Pitch) * 7 + (int)((p.Y - Top) * 7 / (ActualHeight - Top)) - start;
            return index < 0 || index >= days ? -1 : index;
        }
        int Count(int index) => year.Days.TryGetValue(first.AddDays(index), out int n) ? n : 0;
        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            if (ActualHeight <= Top) return;
            double dy = (ActualHeight - Top) / 7;
            double dx = Pitch;
            for (int i = 0; i < 12; i++)
            {
                var date = new DateTime(year.Year, i + 1, 1);
                int column = ((date - first).Days + start) / 7;
                dc.DrawText(months[i], new Point(Left + column * dx + 1, 0));
            }
            for (int i = 0; i < 4; i++)
                dc.DrawText(labels[i], new Point(0, Top + (2 * i + .5) * dy - labels[i].Height / 2));
            int current = hover >= 0 ? hover : IsKeyboardFocused ? keyboard : -1;
            for (int i = 0; i < days; ++i)
            {
                int n = Count(i);
                double x = Left + (i + start) / 7 * dx, y = Top + (i + start) % 7 * dy;
                int level = n == 0 ? 0 : n == 1 ? 1 : n <= 3 ? 2 : n <= 6 ? 3 : 4;
                dc.DrawRoundedRectangle(scale[level], current == i ? focus : null,
                    new Rect(x + 1, y + 1, Math.Max(1, dx - 2.4), Math.Max(1, dy - 2.4)), 2, 2);
            }
        }
        void Hint()
        {
            int index = hover >= 0 ? hover : IsKeyboardFocused ? keyboard : -1;
            string text = index < 0 ? null : first.AddDays(index).ToString("yyyy年M月d日", CultureInfo.InvariantCulture) +
                "  ·  " + Count(index) + " 次体验";
            describe(text);
            Cursor = hover >= 0 && Count(hover) > 0 ? Cursors.Hand : Cursors.Arrow;
            AutomationProperties.SetName(this, text ?? year.Year + "年足迹日历");
            if (IsKeyboardFocused && hover < 0 && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
                UIElementAutomationPeer.CreatePeerForElement(this)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            InvalidateVisual();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = IndexAt(e.GetPosition(this));
            if (i != hover) { hover = i; Hint(); }
        }
        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e); hover = -1; Hint();
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            int i = IndexAt(e.GetPosition(this));
            if (i >= 0 && Count(i) > 0) { keyboard = i; select(first.AddDays(i)); e.Handled = true; }
        }
        protected override void OnIsKeyboardFocusedChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnIsKeyboardFocusedChanged(e); Hint();
        }
        internal int Move(int index, Key key)
        {
            if (key == Key.Home) return year.Days.Count == 0 ? 0 : (year.Days.Keys.Min() - first).Days;
            if (key == Key.End) return year.Days.Count == 0 ? days - 1 : (year.Days.Keys.Max() - first).Days;
            if (key == Key.PageUp || key == Key.PageDown)
            {
                int step = key == Key.PageUp ? -1 : 1;
                for (int i = index + step; i >= 0 && i < days; i += step)
                    if (Count(i) != 0) return i;
                return index;
            }
            int delta = key == Key.Left ? -7 : key == Key.Right ? 7 : key == Key.Up ? -1 : key == Key.Down ? 1 : 0;
            return delta == 0 ? -1 : Math.Max(0, Math.Min(days - 1, index + delta));
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key == Key.Enter || e.Key == Key.Space)
            {
                e.Handled = true;
                hover = -1;
                if (Count(keyboard) > 0) select(first.AddDays(keyboard));
                else Hint();
                return;
            }
            int next = Move(keyboard, e.Key);
            if (next < 0) return;
            hover = -1;
            keyboard = next;
            e.Handled = true; Hint();
        }
    }
}
