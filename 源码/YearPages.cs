using System;
using System.Collections.Generic;
using System.Windows.Media.Imaging;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static Journal.UI;

namespace Journal
{
    static partial class YearReview
    {
        static readonly FontFamily Figures = new FontFamily("Cambria, Georgia, Microsoft YaHei UI");
        static string Tint(string kind) => kind == "影视" ? (Night ? "#F3AC78" : "#BC613A") :
            kind == "音乐" ? (Night ? "#93BDD9" : "#4777A1") : (Night ? "#8EC9B5" : "#286D5C");

        static TextBlock Figure(string value, double size, string color)
        {
            var text = T(value, size, color, true);
            text.FontFamily = Figures;
            TextOptions.SetTextFormattingMode(text, TextFormattingMode.Ideal);
            return text;
        }

        static Border Leaf(UIElement child) => new Border
        {
            Child = child, Background = B(White), Padding = new Thickness(20, 17, 20, 18),
            BorderBrush = B(Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12)
        };

        static Grid Section(string title, string end = null)
        {
            var left = HeadingText(title, 19);
            return Gap(Ends(left, T(end, 12, Muted)), 0, 0, 0, 10);
        }

        // Fit the text and landscape independently. The print has a transparent-looking
        // wash on its left, so the figures never sit over the illustrated scene.
        static Border Cover(int year, string kind, string basis, string title, params (string Value,string Label)[] metrics)
        {
            var print = YearPrint.For(kind, Night);
            var spread = Columns("39*", "61*");
            var visual = new Border { Background = print.Art, IsHitTestVisible = false };
            At(spread, visual, 1);
            var mark = H(new Border { Background = B(print.Accent), Width = 24, Height = 2 },
                Gap(Figure(year.ToString("0000"), 18, print.Accent), 10), Gap(T("／  " + basis, 13, print.Label), 9));
            var h = HeadingText(title, 38);
            h.Foreground = B(print.Ink);
            var text = V(mark, Gap(h, -1, 11, 0, 4));
            if (metrics.Length != 0)
            {
                var numbers = Columns("*", "*", "*");
                for (int i=0; i<metrics.Length; ++i)
                {
                    var m = metrics[i];
                    At(numbers, V(Figure(m.Value, m.Value.Length > 6 ? 24 : 32, i == 2 ? print.Accent : print.Ink),
                        Gap(T(m.Label, 13, print.Label), 1, 5)), i);
                }
                text.Children.Add(Gap(numbers, 0, 17));
            }
            var fit = new Viewbox { Child = text, Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center };
            text.Width = 367;
            Grid.SetColumnSpan(fit, 2);
            At(spread, fit, 0);
            var frame = new Border { Background = B(print.Paper), CornerRadius = new CornerRadius(13), Child = spread };
            frame.SizeChanged += (o,e) =>
            {
                double width = e.NewSize.Width;
                if (e.WidthChanged)
                {
                    frame.Height = Math.Max(178, Math.Min(280, width * .245));
                    // Keep the sun circular even on narrow windows. Crop the far right of the print.
                    visual.Width = Math.Max(width * .61, frame.Height * 2.45);
                    visual.Margin = new Thickness(-(visual.Width-width*.61)*.65,0,0,0);
                    visual.HorizontalAlignment = HorizontalAlignment.Left;
                    fit.Width = Math.Max(1, width * .445);
                    fit.Margin = new Thickness(Math.Min(36, width * .039), 0, 0, 0);
                }
                frame.Clip = new RectangleGeometry(new Rect(e.NewSize),13,13);
            };
            frame.Height = 238;
            return frame;
        }

        static Grid Facing(UIElement left, UIElement right, int leftWidth = 57)
        {
            var pair = Columns(leftWidth + "*","16",(100-leftWidth) + "*");
            pair.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            pair.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            At(pair,left,0);
            var second = new Border { Child = right };
            At(pair,second,2);
            pair.SizeChanged += (o,e) =>
            {
                if (!e.WidthChanged) return;
                bool stack = e.NewSize.Width < 760;
                Grid.SetColumnSpan(left,stack ? 3 : 1);
                Grid.SetColumn(second,stack ? 0 : 2);
                Grid.SetColumnSpan(second,stack ? 3 : 1);
                Grid.SetRow(second,stack ? 1 : 0);
                second.Margin = new Thickness(0,stack ? 14 : 0,0,0);
            };
            return Gap(pair,0,16);
        }

        static TextBlock SingleLine(string text, double size=14, string color=Ink, bool strong=true)
        {
            var t = T(text,size,color,strong);
            t.TextWrapping = TextWrapping.NoWrap;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.ToolTip = text;
            return t;
        }

        static Border Divider(UIElement content, bool first) => new Border
        {
            Child=content, BorderBrush=B(Line), BorderThickness=new Thickness(0,first ? 0 : 1,0,0),
            Padding=new Thickness(0,8,0,8)
        };

        internal static ImageSource Art(Work w, int size)
        {
            var thumbnail = Pictures.Safe(w.External?.Thumbnail, size);
            if (thumbnail != null && size < 300) return thumbnail;
            var cached = string.IsNullOrEmpty(Catalog.CacheDir) ? null : Pictures.CachedArt(w.External?.Item);
            return cached != null && (!(thumbnail is BitmapSource small) || cached.PixelHeight > small.PixelHeight) ? cached : thumbnail;
        }

        static Image Jacket(Work work, double height, double width)
        {
            var art=Art(work,(int)(height*2));
            var photo=new Image { Source=art ?? CardArtwork.MissingCover(work.Kind),
                Height=height,Width=width,Stretch=Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(photo,BitmapScalingMode.HighQuality);
            return photo;
        }

        internal static TrailEntry[] Gallery(TrailSummary s)
        {
            // Select within the same period, never using a later rating from outside it.
            var perWork=s.Entries.GroupBy(e=>e.Work);
            return perWork.Select(g => g.LastOrDefault(e=>e.Score.HasValue) ?? g.Last())
                .OrderByDescending(e=>e.Score).ThenByDescending(e=>s.Date(e).SortKey)
                .ThenBy(e=>e.Work.Title,StringComparer.Ordinal).Take(6).ToArray();
        }

        static FrameworkElement PhotoTile(Work w,FrameworkElement tile,Image image)
        {
            if(image.Source is BitmapSource)
            {
                var button=Small("查看《"+w.Title+"》的封面",()=>Pictures.ShowCover(Window.GetWindow(tile),
                    ChineseTitles.For(w),w.External?.Item,w.External?.Thumbnail,false));
                button.Padding=new Thickness(4,5,4,3);
                button.Background=Brushes.Transparent;
                button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                button.Content=tile;
                return button;
            }
            return new Border{Child=tile,Padding=new Thickness(4,5,4,3)};
        }

        static Border Highlights(TrailSummary s)
        {
            var rows=Gallery(s);
            if(rows.Length==1)
            {
                var e=rows[0];
                var title=e.Work.Title;
                var credit=s.CreatorCaption(e.Work);
                var photo=Jacket(e.Work,110,102);
                var id=V(T(e.Kind+"   /   "+s.Date(e).Label,12,Tint(e.Kind),true),
                    Gap(HeadingText(title,21),0,5,0,5),T(credit,13,Muted));
                id.VerticalAlignment=VerticalAlignment.Center;
                var row=Columns("Auto","*","Auto");
                At(row,Gap(PhotoTile(e.Work,photo,photo),0,0,18),0);
                At(row,id,1);
                At(row,Gap(Figure(e.Score.HasValue?Data.ScoreText(e.Score):"未评分",e.Score.HasValue?26:14,Tint(e.Kind)),15),2);
                return Gap(Leaf(row),0,16);
            }
            var rack=new UniformGrid { Columns=6,HorizontalAlignment=HorizontalAlignment.Stretch };
            foreach(var e in rows)
            {
                var w=e.Work;
                var title=w.Title;
                var jacket=Jacket(w,115,112);
                var credit=s.CreatorCaption(w);
                var caption=SingleLine(title,13);
                caption.TextAlignment=TextAlignment.Center;
                var subtitle=T((e.Score.HasValue?Data.ScoreText(e.Score)+" 分":"未评分")+"  ·  "+e.Kind,12,Tint(e.Kind),true);
                subtitle.TextAlignment=TextAlignment.Center;
                var tile=V(jacket,Gap(caption,0,9),Gap(subtitle,0,3));
                string description=title+(Data.Filled(credit)?"  ·  "+credit:"");
                var face=PhotoTile(w,tile,jacket);
                face.ToolTip=description+(face is Button?"\n点击查看完整封面":"\n暂无本地封面");
                rack.Children.Add(face);
            }
            void Fit(double width)
            {
                int columns=width<735 && rows.Length>4 ? 3 : 6;
                rack.Columns=Math.Min(columns,rows.Length);
                rack.MaxWidth=rack.Columns*185;
            }
            var shelf=Leaf(V(Section(s.Rated==0 ? "年度作品" : "个人评分榜",
                s.Rated==0 ? "按"+s.Basis+"排列" : "每部取年内最后一次评分  ·  最多六部"),rack));
            Fit(940);
            shelf.SizeChanged+=(o,e)=>{ if(e.WidthChanged) Fit(e.NewSize.Width); };
            return Gap(shelf,0,16);
        }

        static Border Rhythm(TrailSummary s)
        {
            var y=s.Timeline.Single();
            var grid=new UniformGrid { Rows=1,Columns=12 };
            var header=Section("每月足迹", s.Days.Count==0 ? "按"+s.Basis : $"有足迹的日子  {s.Days.Count} 天"+
                (s.LongestStreak>1 ? $"    ·    最长连续 {s.LongestStreak} 天" : ""));
            var box=V(header);
            if (y.Peak>0)
            {
                for(int m=0;m<12;m++)
                {
                    var number=y.Months[m];
                    var slot=V(Centered(number==0?"":number.ToString(),number>999?10:12,number==y.Peak?Rust:Ink,true));
                    slot.VerticalAlignment=VerticalAlignment.Bottom;
                    slot.HorizontalAlignment=HorizontalAlignment.Center;
                    var tip=new List<string>();
                    for(int i=2;i>=0;i--)
                    {
                        int count=y.Counts[m,i];
                        if(count<=0) continue;
                        tip.Add(Data.Kinds[i]+" "+count+"次");
                        slot.Children.Add(new Border { Width=21,Height=81d*count/y.Peak, Background=B(Tint(Data.Kinds[i])) });
                    }
                    var item=V(new Grid { Height=108, Children={slot} },
                        new Border { Height=1, Background=B(Line) },Gap(Centered((m+1)+"月",12,Muted),0,6));
                    string label=(m+1)+"月 · "+number+"次";
                    Name(item,label);
                    item.ToolTip=label+"  "+string.Join("  ",tip);
                    item.Background=Brushes.Transparent;
                    grid.Children.Add(item);
                }
                box.Children.Add(grid);
            }
            else box.Children.Add(Gap(T("这一年的体验只记到了年份，未计入各月。",14,Muted),0,16));
            var extra=new WrapPanel();
            if(s.Kind==null)
                for(int i=0;i<3;i++)
                {
                    string k=Data.Kinds[i];
                    extra.Children.Add(Gap(new Border{Width=8,Height=8,CornerRadius=new CornerRadius(4),Background=B(Tint(k))},i>0?19:0));
                    extra.Children.Add(Gap(T(k+"  "+s.KindCounts[i]+(i==0?" 本":" 部"),13,Ink),7));
                }
            else extra.Children.Add(T($"再次体验 {s.AgainCount} 次     留下文字 {s.WithText} 次     已评分 {s.Rated} 次",13,Muted));
            box.Children.Add(Gap(extra,0,20));
            return Leaf(box);
        }

        static Border ScoreSheet(TrailSummary s)
        {
            var box=V(Section("我的评分",$"{s.Rated} 次评分   ·   中位数 {Number(s.Median)}"));
            if (s.Rated==0)
            {
                box.Children.Add(T("这一年没有打分记录，未评分的体验不计入均分。",13,Muted));
                return Leaf(box);
            }
            int max=s.Bands.Max();
            for(int i=4;i>=0;i--)
            {
                var row=Columns("66","*","65");
                At(row,T(TrailSummary.BandNames[i],13,Muted),0);
                var rail=Columns(s.Bands[i]+"*",(max-s.Bands[i])+"*");
                rail.Background=B(Soft);
                rail.Height=9;
                At(rail,new Border { Background=B(i==4 ? Tint("影视") : Tint("书籍")) },0);
                At(row,rail,1);
                var count=T(s.Bands[i]+" 次",13,Ink,true);
                count.HorizontalAlignment=HorizontalAlignment.Right;
                At(row,count,2);
                box.Children.Add(Gap(row,0,7,0,4));
            }
            string missing=s.Rated<s.Entries.Length ? $"    ·    {s.Entries.Length-s.Rated} 次未评分" : "";
            box.Children.Add(Gap(T($"高于{TrailEntry.CutoffText}分  {s.HighWorks} 部"+missing,12,Muted),0,9));
            return Leaf(box);
        }
        static Border People(TrailSummary s)
        {
            var list=V(Section("偏爱的创作者","按高分作品数"));
            for(int i=0;i<3;i++)
            {
                string k=Data.Kinds[i];
                var picks=s.Favorites(k,false).Take(3).ToArray();
                if(picks.Length==0) continue;
                var subtitle=new[] {"作家","导演与主创","音乐人"}[i];
                var items=V(T(subtitle,12,Tint(k),true));
                foreach(var p in picks)
                    items.Children.Add(Gap(Ends(SingleLine(p.Name),Gap(T($"{p.HighWorks}部高分  /  {p.RatedWorks}部已评",12,Muted),10)),0,6));
                list.Children.Add(Divider(items,list.Children.Count==1));
            }
            return Leaf(list);
        }

        static void Compose(StackPanel page,TrailSummary s,CinemaYear cinema,Action toCinema)
        {
            string unit=s.Kind=="书籍" ? "本书" : s.Kind=="影视" ? "部影视作品" : s.Kind=="音乐" ? "部音乐作品" : "部作品";
            page.Children.Add(Cover(s.Year,s.Kind,"按"+s.Basis,Title(s),
                (s.WorkCount.ToString(),unit),(s.Entries.Length.ToString(),"次体验"),(Number(s.Average),"个人均分")));
            page.Children.Add(Highlights(s));
            if (s.Rated>0) page.Children.Add(Facing(Rhythm(s),ScoreSheet(s)));
            if(cinema!=null && cinema.Rows.Length>0)
            {
                var button=Btn("年度影院总结",toCinema);
                button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                button.Padding=new Thickness(19,14,19,14);
                button.Background=B(Night?"#24384A":"#223745");
                button.Content=Ends(H(Icon("影视","#F4C78D",20),Gap(T("年度影院",16,"#FFEBCF",true),10),
                    Gap(T($"{cinema.Rows.Length} 场    /    {cinema.FilmCount} 部电影    /    {cinema.ReReleaseCount} 场重映",14,"#F4DFBF"),21)),
                    T("按观影日期查看   ›",13,"#F4C78D",true));
                page.Children.Add(Gap(button,0,16));
            }
            var notes=Chapters(s,false,cinema).ToDictionary(p=>p.Key,p=>p.Value);

            var story=V();
            foreach(var key in new[] { "这一年","和上一年相比","分项评分" })
                if(notes.TryGetValue(key,out var paragraph))
                {
                    if(story.Children.Count>0) story.Children.Add(Gap(T(key,13,GreenText,true),0,13,0,4));
                    var copy=T(paragraph,13,Ink);
                    copy.LineHeight=22;
                    story.Children.Add(copy);
                }
            var recap=Leaf(V(Section("这一年"),story));
            if(s.Rated==0) page.Children.Add(Facing(Rhythm(s),recap));
            else if(s.Creators.Any(p=>p.HighWorks>0)) page.Children.Add(Facing(recap,People(s)));
            else page.Children.Add(Gap(recap,0,16));
            if(s.Comparisons.Length>0)
            {
                var peers=V(Section("我与大众评分","平均分差  ·  我 − 平台"));
                foreach(var c in s.Comparisons)
                {
                    var line=V(T(c.Label+"   ·   "+c.Rows.Count+"部",14,Ink,true),
                        Gap(T($"高 {c.Higher}    持平 {c.Tied}    低 {c.Lower}      平均相差 {Distance(c.MeanDistance)} 分",12,Muted),0,4));
                    peers.Children.Add(Divider(Ends(line, Figure(Delta(c.MeanDifference),17,c.MeanDifference>0?Rust:GreenText)),peers.Children.Count==1));
                }
                page.Children.Add(Gap(Leaf(peers),0,16));
            }
            var note=T((notes.TryGetValue("日期说明",out var dates) ? dates+" " : "")+notes["统计说明"],12,Muted);
            note.LineHeight=21;
            page.Children.Add(Gap(new Expander { Header=T("统计说明",13,Muted,true),Content=note },0,12,0,8));
        }
    }
}
