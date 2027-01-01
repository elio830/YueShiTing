using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Journal
{
    // A printable 3:4 poster. Both the preview and PNG use this same drawing.
    // Text is from the selected period's aggregates; names are drawn only after the user selects a list.
    static class YearPoster
    {
        internal static string Caption(string title)
        {
            string cut = title.Length > 160 ? title.Substring(0, char.IsHighSurrogate(title[159]) ? 159 : 160) : title;
            return new string(cut.Where(c => !char.IsControl(c)).ToArray());
        }

        internal sealed class Listing
        {
            internal readonly string Heading, Detail;
            internal readonly (string Rank, string Name, string Caption)[] Rows;
            internal readonly bool Creators;
            internal readonly (int Higher, int Tied, int Lower)[] Counts;
            internal bool Compares => Counts != null;
            internal Listing(string heading, string detail,
                (string Rank, string Name, string Caption)[] rows, bool creators = false,
                (int Higher, int Tied, int Lower)[] counts = null)
            {
                Heading = heading;
                Detail = detail;
                Rows = rows;
                Creators = creators;
                Counts = counts;
            }
        }

        // A choice is built afresh for the selected year and category. Only the
        // selected lines are drawn, so an opt-in name cannot leak into a different list.
        static Listing TopScores(TrailSummary s) => new Listing("个人评分榜", "每部取年内最后一次评分",
            s.Highlights.Select((x, i) => ("0" + (i + 1), x.Work.Title, Data.ScoreText(x.Score))).ToArray());

        static Listing Comparison(TrailSummary s)
        {
            // Retain only aggregates. The rendering input has no journal entries,
            // personal titles or per-work ratings, even after switching layouts.
            var sites = s.Comparisons.Take(3).ToArray();
            return new Listing("我与大众评分", "平均分差 · 我 − 平台",
                sites.Select(c => (c.Rows.Count + " 部", c.Label.Replace("（全书各版）", "（全书）"), YearReview.Delta(c.MeanDifference))).ToArray(),
                counts:sites.Select(c => (c.Higher, c.Tied, c.Lower)).ToArray());
        }

        internal static readonly Listing Gallery = new Listing("封面墙","年度作品",
            Array.Empty<(string Rank,string Name,string Caption)>());
        internal static Listing[] Choices(TrailSummary s)
        {
            var choices = new System.Collections.Generic.List<Listing>();
            if (s.Highlights.Any()) choices.Add(TopScores(s));
            if (s.HighlightsByKind.Length > 1)
                choices.Add(new Listing("各类最高分", "并列时取日期较晚的作品",
                    s.HighlightsByKind.Select(x => (x.Kind, x.Work.Title, Data.ScoreText(x.Score))).ToArray()));
            var groups = Data.Kinds.SelectMany(k => s.Favorites(k, false).Take(s.Kind == null ? 1 : 3)).ToArray();
            if (groups.Length > 0)
                choices.Add(new Listing("偏爱创作者", (s.Kind == null ? "每类一位 · " : "") + $"超过{TrailEntry.CutoffText}分的作品数",
                    groups.Select((g, i) => (s.Kind == null ? g.Kind : "0" + (i + 1), g.Name, g.HighWorks + " 部")).ToArray(), true));
            if (s.Comparisons.Any()) choices.Add(Comparison(s));
            return choices.ToArray();
        }

        internal static void PrintImage(DrawingContext dc,Work work,Rect field)
        {
            // Only called for explicit cover or named-work layouts, never for stats or creator lists.
            var photo=YearReview.Art(work,540) ?? CardArtwork.MissingCover(work.Kind);
            double scale=Math.Min(field.Width/photo.Width,field.Height/photo.Height);
            double w=photo.Width*scale, h=photo.Height*scale;
            var r=new Rect(field.X+(field.Width-w)/2,field.Y+(field.Height-h)/2,w,h);
            dc.DrawRectangle(UI.B("#18142727"),null,new Rect(r.X+3,r.Y+5,r.Width,r.Height));
            dc.DrawImage(photo,r);
        }

        static void Banner(DrawingContext dc,TrailSummary s,bool dark,bool vinyl)
        {
            var print=YearPrint.For(s.Kind,dark);
            dc.DrawRectangle(UI.B(print.Paper),null,new Rect(0,0,840,250));
            dc.DrawRectangle(print.Art,null,new Rect(230,0,610,250));
            void Label(string label,double x,double y,double size,string color,bool title)
            {
                var face=new Typeface(title?new FontFamily("Cambria, Source Han Serif SC Heavy, STZhongsong, SimSun, Microsoft YaHei UI"):
                    new FontFamily("Segoe UI, Microsoft YaHei UI"),FontStyles.Normal,FontWeights.Bold,FontStretches.Normal);
                dc.DrawText(new FormattedText(label,CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,
                    face,size,UI.B(color),2),new Point(x,y));
            }
            dc.DrawRectangle(UI.B(print.Accent),null,new Rect(52,51,26,3));
            Label(vinyl?"阅视听    /    年度唱片":"阅视听    /    年度手记",92,38,18,print.Accent,false);
            Label(s.Year.ToString("0000",CultureInfo.InvariantCulture),49,59,81,print.Ink,true);
            Label(YearReview.Title(s),52,167,33,print.Ink,true);
        }

        internal static BitmapSource Picture(TrailSummary s, bool dark, bool showTitles, bool vinyl = false) =>
            Picture(s, dark, showTitles && s.Highlights.Length > 0 ? TopScores(s) : null, vinyl);

        internal static BitmapSource Picture(TrailSummary s, bool dark, Listing listing, bool vinyl)
        {
            if (vinyl) dark = false;
            var year = s.Timeline.Single();
            const int width = 840, height = 1120;
            const double margin = 52, inner = width - 2 * margin;
            Brush Paint(string hex) => (Brush)new BrushConverter().ConvertFromString(hex);
            var paper = Paint(dark ? "#132525" : "#FCF7EC");
            var ink = Paint(dark ? "#F6EEDC" : "#233F36");
            var muted = Paint(dark ? "#AEBCB4" : "#566D62");
            var rule = Paint(dark ? "#395250" : "#D9D8C6");
            var coast = Paint(dark ? "#ADE0C0" : "#21644F");
            var sun = Paint(dark ? "#F6B676" : "#AB4A2D");
            var sea = Paint(dark ? "#89B2D8" : "#577C9A");
            var media = new[] { coast, sun, sea };
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            var covers = listing?.Heading=="各类最高分" ? s.HighlightsByKind :
                listing?.Heading=="个人评分榜" ? s.Highlights : null;
            using (var dc = visual.RenderOpen())
            {
                void Words(string text, double x, double y, double size, Brush color, double space,
                    bool strong = false, bool serif = false, TextAlignment align = TextAlignment.Left)
                {
                    var face = new Typeface(serif ? new FontFamily("Cambria, Source Han Serif SC Heavy, STZhongsong, SimSun, Microsoft YaHei UI")
                        : new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal,
                        strong ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
                    var label = new FormattedText(text, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                        face, size, color, 2) { MaxTextWidth = space, MaxLineCount = 1,
                        Trimming = TextTrimming.CharacterEllipsis, TextAlignment = align };
                    dc.DrawText(label, new Point(x, y));
                }
                void Rule(double y) => dc.DrawRectangle(rule, null, new Rect(margin, y, inner, 1.3));
                void Section(string title, string detail, int y)
                {
                    Words(title, margin, y, 25, ink, 280, true, true);
                    Words(detail, 310, y + 6, 16, muted, 478, false, false, TextAlignment.Right);
                }
                void PlatformRows(bool compact, Brush text, Brush sub, Brush positive, Brush same, Brush negative)
                {
                    var palette = new[] { positive, same, negative };
                    var names = new[] { "我更高", "持平", "我更低" };
                    var headerY = compact ? 855 : 790;
                    Words(listing.Heading, margin, headerY, compact ? 21 : 25, text, 207, true, true);
                    int markerY = headerY + (compact ? 8 : 10);
                    var markers = new[] { 273, 378, 463 };
                    for (int j = 0; j < markers.Length; j++)
                    {
                        dc.DrawEllipse(palette[j], null, new Point(markers[j], markerY + 8), 6, 6);
                        Words(names[j], markers[j] + 13, markerY - 5, 17, sub, 80, true);
                    }
                    Words(listing.Detail, 560, markerY - 5, 17, sub, 228, true, false, TextAlignment.Right);
                    int n = listing.Rows.Length;
                    for (int i = 0; i < n; i++)
                    {
                        var row = listing.Rows[i];
                        var (higher, tied, lower) = listing.Counts[i];
                        var portions = new[] { higher, tied, lower };
                        int total = higher + tied + lower;
                        double y = (compact ? 896 : 852) + (i + (3 - n) * .26) * (compact ? 43 : 57);
                        Words(row.Name, margin, y, compact ? 18.5 : 20, text, 212, true);
                        Words(row.Rank, 258, y + 2, compact ? 16 : 17, sub, 81, false, false, TextAlignment.Right);
                        double left = 360;
                        for (int j = 0; j < portions.Length; j++)
                        {
                            double w = 281.0 * portions[j] / total;
                            if (w > 0) dc.DrawRectangle(palette[j], null, new Rect(left, y + 8, w, 11));
                            left += w;
                        }
                        Words(row.Caption, 646, y - 2, row.Caption.Length > 6 ? 17 : compact ? 20 : 22,
                            row.Caption == "持平" ? sub : row.Caption[0] == '−' || row.Caption[0] == '低' ? negative : positive,
                            142, true, true, TextAlignment.Right);
                    }
                    if (n < 3) Words("按已保存的社区评分对照，统一换算为10分。", margin,
                        compact ? 991 : 978, 16, sub, inner);
                }
                void Vinyl()
                {
                    var baseColor = Paint("#F3E7CA");
                    var black = Paint("#172F2D");
                    var teal = Paint("#27665B");
                    var mint = Paint("#ADDBBC");
                    var coral = Paint("#C14D2D");
                    var gold = Paint("#EEA851");
                    var groove = new Pen(Paint("#33514A"), 1.2);
                    var center = new Point(420, 411);
                    dc.DrawRectangle(baseColor, null, new Rect(0, 0, width, height));
                    dc.DrawRectangle(black, null, new Rect(0, 0, width, 110));
                    Words(YearReview.Title(s), margin, 31, 34, baseColor, 460, true, true);
                    Words("阅视听　/　年度唱片", 495, 43, 20, mint, 293, true, false, TextAlignment.Right);
                    dc.DrawEllipse(black, null, center, 226, 226);
                    for (int r = 86; r <= 219; r += 6) dc.DrawEllipse(null, groove, center, r, r);
                    Point AtAngle(double theta, double radius) => new Point(center.X + radius * Math.Cos(theta),
                        center.Y + radius * Math.Sin(theta));
                    for (int m = 0; m < 12; ++m)
                    {
                        int count = year.Months[m];
                        double angle = (m - 2) * Math.PI / 6;
                        for (int i = -3; i <= 3; i++)
                        {
                            double theta = angle + i * .066;
                            var brush = count == year.Peak ? gold : mint;
                            double span = year.Peak == 0 ? 0 : count * 104.0 / year.Peak;
                            if (count > 0)
                                dc.DrawLine(new Pen(brush, 4.3), AtAngle(theta, 100), AtAngle(theta, 104 + span));
                        }
                        var label = AtAngle(angle, 265);
                        Words((m + 1) + "月", label.X - 54, label.Y - 22, 15, teal, 108, false, false, TextAlignment.Center);
                        Words(count == 0 ? "·" : count.ToString(), label.X - 54, label.Y - 3,
                            23, count == year.Peak && count > 0 ? coral : black, 108, true, true, TextAlignment.Center);
                    }
                    dc.DrawEllipse(coral, null, center, 83, 83);
                    Words(s.Year.ToString("0000"), 338, 365, 38, baseColor, 164, true, true, TextAlignment.Center);
                    dc.DrawEllipse(baseColor, null, center, 5, 5);
                    Words(s.Kind ?? "书影音", 347, 430, 18, baseColor, 146, true, false, TextAlignment.Center);
                    void Stat(int slot, string n, string caption)
                    {
                        double left = margin + slot * inner / 3;
                        Words(n, left, 724, n.Length > 6 ? 36 : 47, slot == 2 ? coral : black, inner / 3, true, true, TextAlignment.Center);
                        Words(caption, left, 784, 17, teal, inner / 3, true, false, TextAlignment.Center);
                    }
                    void LineAt(double y) => dc.DrawRectangle(black, null, new Rect(margin, y, inner, 1.5));
                    LineAt(710);
                    Stat(0, s.WorkCount.ToString(), "部作品");
                    Stat(1, s.Entries.Length.ToString(), "次体验");
                    Stat(2, YearReview.Number(s.Average), "个人均分");
                    LineAt(833);
                    if (listing?.Compares == true) PlatformRows(true, black, teal, teal, Paint("#A09B7A"), coral);
                    else if (listing != null)
                    {
                        Words(listing.Heading, margin, 855, 19, coral, 220, true);
                        Words(listing.Detail, 273, 858, 15, teal, 515, false, false, TextAlignment.Right);
                        for (int i = 0; i < listing.Rows.Length; i++)
                        {
                            var row = listing.Rows[i];
                            var y = 898 + 43 * i;
                            Words(row.Rank, margin, y, 17, teal, 57, true, true);
                            if(covers!=null) PrintImage(dc,covers[i].Work,new Rect(116,y-5,33,36));
                            Words(Caption(row.Name),covers==null?116:162,y-2,20,black,covers==null?538:491,true);
                            Words(row.Caption, 664, y - 2, 21, coral, 124, true, true, TextAlignment.Right);
                        }
                    }
                    else
                    {
                        var title = s.Kind == null ? "书影音收藏" : "这一年";
                        Words(title, margin, 861, 20, coral, 268, true);
                        var labels = s.Kind == null ? Data.Kinds : new[] { "再记一次", "留下文字", "已评分" };
                        var counts = s.Kind == null ? s.KindCounts : new[] { s.AgainCount, s.WithText, s.Rated };
                        var colors = new[] { teal, coral, Paint("#47698B") };
                        for (int i = 0; i < 3; i++)
                        {
                            var left = margin + i * 252;
                            dc.DrawRectangle(colors[i], null, new Rect(left, 921, 7, 63));
                            Words(labels[i], left + 22, 914, 18, teal, 187);
                            Words(counts[i] + (s.Kind == null ? " 部" : " 次"), left + 20, 947,
                                counts[i] > 99999 ? 23 : 29, black, 190, true, true);
                        }
                    }
                    LineAt(1034);
                    Words("每月体验次数   /   按" + s.Basis, margin, 1057, 17, teal, 405, true);
                    Words(s.MonthCount + " 次有明确月份", 469, 1057, 17, teal, 319, true, false, TextAlignment.Right);
                }
                void Wall()
                {
                    var entries=YearReview.Gallery(s);
                    int rows=entries.Length>3 ? 2:1;
                    var color=vinyl?Paint("#BA492C"):sun;
                    dc.DrawRectangle(vinyl?Paint("#F3E7CA"):paper,null,new Rect(0,0,width,height));
                    Banner(dc,s,dark,vinyl);
                    if(vinyl)
                    {
                        var center=new Point(720,288);
                        dc.DrawEllipse(Paint("#132E2D"),null,center,68,68);
                        for(int j=29;j<68;j+=6) dc.DrawEllipse(null,new Pen(Paint("#516F66"),1),center,j,j);
                        dc.DrawEllipse(color,null,center,24,24);
                        dc.DrawEllipse(paper,null,center,5,5);
                    }
                    Words("年度作品",margin,291,32,ink,219,true,true);
                    Words(s.WorkCount+" 部作品    /    "+s.Entries.Length+" 次体验    /    均分 "+YearReview.Number(s.Average),
                        240,303,18,muted,vinyl?400:548,false,false,vinyl?TextAlignment.Left:TextAlignment.Right);
                    Rule(361);
                    for(int i=0;i<entries.Length;i++)
                    {
                        var e=entries[i];
                        int col=i%3, n=Math.Min(3,entries.Length-3*(i/3));
                        double cell=inner/n, x=margin+col*cell, y=rows==1?422:390+(i/3)*317;
                        double h=rows==1?388:206;
                        PrintImage(dc,e.Work,new Rect(x+16,y,cell-32,h));
                        Words(Caption(e.Work.Title),x+8,y+h+16,21,ink,cell-16,true,false,TextAlignment.Center);
                        string label=e.Kind+"    /    "+(e.Score.HasValue?Data.ScoreText(e.Score)+" 分":"未评分");
                        Words(label,x+8,y+h+54,17,color,cell-16,true,false,TextAlignment.Center);
                    }
                    Rule(1030);
                    Words("阅视听    /    我的足迹",margin,1055,18,coast,265,true);
                    Words("按"+s.Basis+"   ·   每部取年内最后一次评分",327,1055,17,muted,461,false,false,TextAlignment.Right);
                }
                if(listing==Gallery) Wall();
                else if (vinyl) Vinyl();
                else
                {
                    dc.DrawRectangle(paper, null, new Rect(0, 0, width, height));
                    Banner(dc,s,dark,false);

                    void Metric(int index, string number, string caption, Brush brush)
                    {
                        double left = margin + 253 * index;
                        Words(number, left, 291, number.Length > 6 ? 39 : 53, brush, 229, true, true);
                        Words(caption, left + 1, 363, 18, muted, 229);
                    }
                    Metric(0, s.WorkCount.ToString(), "部作品", ink);
                    Metric(1, s.Entries.Length.ToString(), "次体验", ink);
                    Metric(2, YearReview.Number(s.Average), "个人均分  /  10", sun);

                    if (s.Kind == null)
                    {
                        double x = margin;
                        for (int k = 0; k < 3; k++)
                        {
                            double w = inner * s.KindCounts[k] / s.WorkCount;
                            if (w > 0) dc.DrawRectangle(media[k], null, new Rect(x, 414, w, 8));
                            x += w;
                            double label = margin + 253 * k;
                            dc.DrawEllipse(media[k], null, new Point(label + 5, 455), 5, 5);
                            Words(Data.Kinds[k] + "   " + s.KindCounts[k] + " 部", label + 20, 441, 19, ink, 208, true);
                        }
                    }
                    else
                    {
                        Rule(414);
                        Words($"再次体验 {s.AgainCount} 次      留下文字 {s.WithText} 次      已评分 {s.Rated} 次",
                            margin, 441, 18, ink, inner, true);
                    }
                    Rule(494);
                    Section("一年的节奏", "按" + s.Basis + "  ·  共 " + s.MonthCount + " 次有明确月份", 518);
                    if (s.MonthCount > 0)
                    {
                        for (int m = 0; m < 12; ++m)
                        {
                            int n = year.Months[m];
                            double x = margin + m * inner / 12;
                            double w = inner / 12;
                            double y = 696;
                            for (int k = 0; k < 3; ++k)
                            {
                                double h = 101.0 * year.Counts[m, k] / year.Peak;
                                if (h <= 0) continue;
                                y -= h;
                                dc.DrawRectangle(media[k], null, new Rect(x + 12, y, w - 24, h + .2));
                            }
                            if (n != 0) Words(n.ToString(), x, y - 28, n > 999 ? 13 : 16, ink, w, n == year.Peak, false, TextAlignment.Center);
                            Words((m + 1) + "月", x, 708, 15, muted, w, false, false, TextAlignment.Center);
                        }
                        Rule(696);
                    }
                    else
                    {
                        Words("有些回忆，只需记住是哪一年。", margin, 599, 29, coast, inner, true, true);
                        Words("只写下年份的体验保留在年度合计中。", margin, 661, 18, muted, inner);
                    }
                    Rule(765);
                    if (listing?.Compares == true) PlatformRows(false, ink, muted, coast, dark ? Paint("#729193") : Paint("#9EA89A"), sun);
                    else if (listing != null)
                    {
                        Section(listing.Heading, listing.Detail, 790);
                        for (int i = 0; i < listing.Rows.Length; i++)
                        {
                            var row = listing.Rows[i];
                            int y = 856 + 58 * i;
                            Words(row.Rank, margin, y, 18, sun, 54, true, true);
                            if(covers!=null) PrintImage(dc,covers[i].Work,new Rect(margin+65,y-15,42,48));
                            Words(Caption(row.Name),margin+(covers==null?64:123),y-4,22,ink,covers==null?545:486,true);
                            Words(row.Caption, 670, y - 6, 24, coast, 118, true, true, TextAlignment.Right);
                        }
                    }
                    else
                    {
                        Section("我的评分", $"已评分 {s.Rated} 次  ·  未评分 {s.Entries.Length - s.Rated} 次", 790);
                        int max = Math.Max(1, s.Bands.Max());
                        for (int i = 4; i >= 0; i--)
                        {
                            int y = 845 + (4 - i) * 35;
                            Words(TrailSummary.BandNames[i], margin, y - 3, 17, muted, 110);
                            var track = new Rect(margin + 115, y + 6, 530, 10);
                            dc.DrawRoundedRectangle(rule, null, track, 5, 5);
                            if (s.Bands[i] > 0)
                            {
                                track.Width *= s.Bands[i] / (double)max;
                                dc.DrawRoundedRectangle(i == 4 ? sun : coast, null, track, 5, 5);
                            }
                            Words(s.Bands[i] + " 次", 703, y - 4, 17, ink, 85, true, false, TextAlignment.Right);
                        }
                    }
                    Rule(1034);
                    Words("阅视听    /    我的足迹", margin, 1058, 16, coast, 310, true);
                    Words(s.Period + "   ·   按" + s.Basis, 402, 1058, 16, muted, 386, false, false, TextAlignment.Right);
                }
            }
            var bitmap = new RenderTargetBitmap(width * 2, height * 2, 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }
    }
}
