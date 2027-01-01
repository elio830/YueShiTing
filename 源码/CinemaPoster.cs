using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Journal.UI;

namespace Journal
{
    internal static class CinemaPoster
    {
        internal static void Open(Window owner, CinemaYear year)
        {
            if (year == null || year.Rows.Length == 0) return;
            AnnualPoster.Show(owner,true,$"{year.Year}年 · 我的影院年报",new[]{"仅统计","含片名与评分","影院封面墙"},
                (choice,mode)=>Draw(year,choice!=0,mode==1,choice==2));
        }

        // 3:4 cinema ticket. The public default draws from counters only.
        internal static BitmapSource Picture(CinemaYear s, bool names, bool dark) => Draw(s,names,dark,false);

        static BitmapSource Draw(CinemaYear s, bool names, bool dark, bool wall)
        {
            const int width = 840, height = 1120;
            Brush paper = B(dark ? "#223647" : "#FFF2D9"), ink = B(dark ? "#FFF2D9" : "#173742");
            Brush accent = B(dark ? "#FFBA78" : "#AD4723"), muted = B(dark ? "#AFCCC0" : "#536A60");
            Brush backing = B(dark ? "#101923" : "#202C36"), lime = B("#FAD7A3"), cream = B("#FFF2DA");
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.HighQuality);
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
                var print=YearPrint.For("影院",dark);
                Box(B(print.Paper),38,138,764,216);
                dc.DrawRectangle(print.Art,null,new Rect(274,138,528,216));
                Text("这一年，在电影院",81,163,32,cream,340,true,true);
                Text(s.Rows.Length+" 场",80,209,s.Rows.Length>999?48:60,lime,290,true,true);
                Text($"{s.Days} 个观影日   /   {s.FilmCount} 部电影",83,297,20,cream,370);
                void Metric(int col, string n, string detail)
                {
                    Middle(n, 76 + col * 230, 382, 41, col == 0 ? accent : ink, 228, true);
                    Middle(detail, 76 + col * 230, 448, 18, muted, 228);
                }
                Metric(0, s.ReReleaseCount + " 场", "其中重映");
                Metric(1, s.Months.Count(n => n > 0) + " 个月", "去过影院");
                Metric(2, YearReview.Number(s.Average), s.Rated == 0 ? "暂未评分" : $"{s.Rated}场个人均分");
                Perforate(505);
                if (wall)
                {
                    // Select one visit per film. Rows are ordered by actual viewing date, newest first.
                    var films=s.Rows.GroupBy(e=>e.Work.Id).Select(g=>g.FirstOrDefault(e=>e.Score.HasValue) ?? g.First())
                        .OrderByDescending(e=>e.Score).ThenByDescending(e=>e.Experienced.SortKey).Take(6).ToArray();
                    bool two=films.Length>3;
                    for(int i=0;i<films.Length;i++)
                    {
                        var e=films[i];
                        double cell=684d/Math.Min(3,films.Length-i/3*3);
                        double left=78+i%3*cell;
                        double y=two ? 534+(i/3)*246 : 554;
                        double h=two ? 166 : 352;
                        YearPoster.PrintImage(dc,e.Work,new Rect(left+16,y,cell-32,h));
                        Middle(YearPoster.Caption(CinemaYear.Title(e)),left+6,y+h+10,18,ink,cell-12);
                        Middle(e.Score.HasValue ? Data.ScoreText(e.Score)+" 分" : "未评分",left+6,y+h+38,17,accent,cell-12);
                    }
                    Middle("年度影院片单    /    按观影日期，每部取最近一次影院评分",76,1029,15,muted,688);
                }
                else
                {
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
                            YearPoster.PrintImage(dc,top[i].Work,new Rect(135,y-7,34,42));
                            Text(YearPoster.Caption(CinemaYear.Title(top[i])),188,y-2,22,ink,462,true);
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
            }
            var bitmap = new RenderTargetBitmap(width * 2, height * 2, 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }
    }
}
