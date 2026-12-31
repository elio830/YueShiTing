using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static Journal.UI;

namespace Journal
{
    internal static class CinemaPoster
    {
        internal static void Open(Window owner, CinemaYear year)
        {
            if (year == null || year.Rows.Length == 0) return;
            var window = new Window
            {
                Title = "影院海报 · 阅视听", Owner = owner, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = B(Paper),
                Width = Math.Min(690, SystemParameters.WorkArea.Width), MinWidth = 455,
                Height = Math.Min(920, SystemParameters.WorkArea.Height), MinHeight = 395
            };
            var layout = new DockPanel { Margin = new Thickness(16) };
            window.Content = layout;
            var choice = Name(Combo(new[] { "仅统计", "含片名与评分" }), "影院海报内容");
            choice.MinWidth = 133;
            var image = Name(new Image { Stretch = Stretch.Uniform }, "年度影院海报");
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            var status = T("", 12, Muted);
            BitmapSource preview = null;
            void Copy()
            {
                if (preview == null) return;
                try { Clipboard.SetImage(preview); status.Text = "已复制影院海报。"; }
                catch (Exception ex) { status.Text = "复制失败，请改用保存海报。" + ex.Message; }
            }
            void Save()
            {
                if (preview == null) return;
                var bitmap = preview;
                try
                {
                    var dialog = new SaveFileDialog { Filter = "PNG 图片 (*.png)|*.png", DefaultExt = ".png",
                        AddExtension = true, FileName = $"{year.Year}年 · 我的影院年报（{Val(choice)}）.png" };
                    if (dialog.ShowDialog(window) != true) return;
                    Data.AtomicExport(dialog.FileName, file => NineWorks.WritePng(file, bitmap), ".png");
                    status.Text = "已保存 " + Path.GetFileName(dialog.FileName);
                }
                catch (Exception ex) { status.Text = "保存失败，" + ex.Message; }
            }
            var copy = Small("复制海报", Copy);
            var save = Btn("保存海报", Save, true);
            Desk.DockTop(layout, Gap(Ends(HeadingText("影院海报", 22), Small("关闭", () => window.Close())), 0, 0, 0, 10));
            var footer = V(Gap(Ends(choice, H(copy, Gap(save, 6))), 0, 10), Gap(status, 0, 5));
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);
            layout.Children.Add(Card(image, Rail, 8, null));
            void Draw()
            {
                preview = null;
                image.Source = null;
                copy.IsEnabled = save.IsEnabled = false;
                bool names = choice.SelectedIndex == 1;
                try
                {
                    preview = Picture(year, names, Night);
                    image.Source = preview;
                    copy.IsEnabled = save.IsEnabled = true;
                    status.Foreground = B(names ? Rust : Muted);
                    status.Text = names ? "海报含片名和已有的个人评分，请在分享前确认。" :
                        "海报仅含全年统计，不含片名、手记、照片或具体观影日期。";
                }
                catch (Exception ex) { status.Text = "生成失败，" + ex.Message; }
            }
            choice.SelectionChanged += (o,e) => Draw();
            window.PreviewKeyDown += (o,e) =>
            {
                if (e.Key != Key.Escape || choice.IsDropDownOpen) return;
                e.Handled = true;
                window.Close();
            };
            Draw();
            window.ShowDialog();
        }

        // 3:4 cinema ticket. The public default draws from counters only.
        internal static BitmapSource Picture(CinemaYear s, bool names, bool dark)
        {
            const int width = 840, height = 1120;
            Brush paper = B(dark ? "#173734" : "#FFF2D9"), ink = B(dark ? "#FFF2D9" : "#173734");
            Brush accent = B(dark ? "#FFBA78" : "#AD4723"), muted = B(dark ? "#AFCCC0" : "#536A60");
            Brush backing = B(dark ? "#102423" : "#18483F"), lime = B("#FAD7A3"), cream = B("#FFF2DA");
            Brush baseInk = B("#183E38"), stripe = B("#BC502B");
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                void Box(Brush fill, double x, double y, double w, double h) =>
                    dc.DrawRectangle(fill, null, new Rect(x,y,w,h));
                void Text(string text, double x, double y, double size, Brush color, double room,
                    bool strong = false, bool serif = false, TextAlignment align = TextAlignment.Left)
                {
                    var face = new Typeface(serif ? new FontFamily("Cambria, Source Han Serif SC Heavy, STZhongsong, SimSun, Microsoft YaHei UI") :
                        new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, strong ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
                    var line = new FormattedText(text, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                        face, size, color, 2) { MaxTextWidth = room, MaxLineCount = 1, TextAlignment = align, Trimming = TextTrimming.CharacterEllipsis };
                    dc.DrawText(line, new Point(x,y));
                }
                void Middle(string text, double x, double y, double size, Brush color, double room, bool serif = false) =>
                    Text(text, x, y, size, color, room, true, serif, TextAlignment.Center);
                void Perforate(double y)
                {
                    for (int i = 0; i < 43; i++) Box(muted, 79 + i * 16, y, 8, 1.5);
                    dc.DrawEllipse(backing, null, new Point(38, y), 21, 21);
                    dc.DrawEllipse(backing, null, new Point(802, y), 21, 21);
                }
                Box(backing, 0, 0, width, height);
                dc.DrawRoundedRectangle(paper, null, new Rect(38, 44, 764, 1032), 16, 16);
                Text("阅视听     /     年度影院总结", 83, 78, 22, ink, 410, true);
                Text("CINEMA     /     " + s.Year.ToString("0000"), 478, 76, 24, accent, 276, true, true, TextAlignment.Right);
                Box(baseInk, 38, 138, 764, 212);
                for (int i = 0; i < 23; i++)
                {
                    Box(cream, 59 + i * 32, 151, 16, 11);
                    Box(cream, 59 + i * 32, 326, 16, 11);
                }
                Text("这一年，在电影院", 82, 182, 42, cream, 444, true, true);
                Text($"我去了{s.Days}天，看了{s.FilmCount}部电影。", 84, 255, 22, lime, 438);
                Box(stripe, 534, 182, 225, 125);
                Middle(s.Rows.Length + " 场", 544, 209, s.Rows.Length > 999 ? 42 : 54, cream, 205, true);
                void Metric(int col, string n, string detail)
                {
                    Middle(n, 76 + col * 230, 382, 41, col == 0 ? accent : ink, 228, true);
                    Middle(detail, 76 + col * 230, 448, 18, muted, 228);
                }
                Metric(0, s.ReReleaseCount + " 场", "其中重映");
                Metric(1, s.Months.Count(n => n > 0) + " 个月", "去过影院");
                Metric(2, YearReview.Number(s.Average), s.Rated == 0 ? "暂未评分" : $"{s.Rated}场个人均分");
                Perforate(505);
                Text("观影日历", 82, 537, 28, ink, 275, true, true);
                Text("每月场次   /   橙色为重映", 398, 546, 19, muted, 360, false, false, TextAlignment.Right);
                int peak = Math.Max(1, s.Months.Max());
                for (int i = 0; i < 12; i++)
                {
                    int n = s.Months[i];
                    double left = 78 + i * 57, y = 731 - n * 106.0 / peak;
                    if (n > 0)
                    {
                        Box(ink, left + 11, y, 34, 731 - y);
                        Box(accent, left + 11, y, 34, s.ReReleases[i] * 106.0 / peak);
                        Middle(n.ToString(), left, y - 31, n > 999 ? 14 : 19, ink, 56);
                    }
                    Middle((i + 1) + "月", left, 745, 16, muted, 56);
                }
                Box(muted, 81, 731, 678, 1);
                Perforate(799);
                if (names)
                {
                    var top = s.Best.Length > 0 ? s.Best : s.Rows.Reverse().GroupBy(e => e.Work.Id).Select(g => g.First()).Take(3).ToArray();
                    Text(s.Best.Length > 0 ? "影院评分榜" : "最早看的几部电影", 82, 831, 25, ink, 341, true, true);
                    if (s.Best.Length > 0) Text("每部取年内最近一次影院评分", 407, 838, 17, muted, 352, false, false, TextAlignment.Right);
                    for (int i = 0; i < top.Length; i++)
                    {
                        double y = 888 + i * 48;
                        Text("0" + (i + 1), 82, y, 20, accent, 53, true);
                        Text(YearPoster.Caption(CinemaYear.Title(top[i])), 142, y - 2, 23, ink, 517, true);
                        Text(top[i].Score.HasValue ? Data.ScoreText(top[i].Score) : "—", 660, y - 2, 24, accent, 98, true, true, TextAlignment.Right);
                    }
                }
                else
                {
                    Text("全年票根", 82, 841, 27, ink, 300, true, true);
                    string note = s.RepeatFilms > 0 ? $"有{s.RepeatFilms}部电影看了不止一场。" :
                        s.Rows.Length > 1 ? "每一场，都看了不同的电影。" : "这一场，留在我的年度片单里。";
                    Text(note, 82, 899, 21, muted, 410);
                    Text($"按观影日期统计  ·  {s.Year}年", 82, 980, 18, muted, 367);
                    // Decorative stripes encode only the selected year.
                    for (int i = 0; i < 45; i++)
                        Box(ink, 492 + i * 6, 850, 1 + ((s.Year + i * 13) % 7) * .6, 116);
                    Middle("Y S T    /    " + s.Year.ToString("0000"), 490, 980, 19, accent, 270);
                }
            }
            var bitmap = new RenderTargetBitmap(width * 2, height * 2, 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }
    }
}
