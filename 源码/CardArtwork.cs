using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using static Journal.UI;

namespace Journal
{
    // The list, shelf, detail and history all show the same tiny drawings.
    // Only cache immutable artwork, never rows, user images, controls or bindings.
    static class CardArtwork
    {
        static readonly Dictionary<(bool night,decimal score),ImageSource> ratings =
            new Dictionary<(bool,decimal),ImageSource>();
        static readonly Dictionary<(bool night,string mark),ImageSource> covers =
            new Dictionary<(bool,string),ImageSource>();

        static ImageSource Draw(Action<DrawingContext> paint)
        {
            var group = new DrawingGroup();
            using (var dc = group.Open()) paint(dc);
            var image = new DrawingImage(group);
            image.Freeze();
            return image;
        }

        static Geometry Star()
        {
            var shape = Geometry.Parse("M10,0 L13,6.6 20,7.5 14.8,12.4 16.1,19.6 10,16.1 3.9,19.6 5.2,12.4 0,7.5 7,6.6 Z");
            shape.Freeze();
            return shape;
        }
        static readonly Geometry star = Star();

        internal static ImageSource Rating(decimal? score)
        {
            if (!score.HasValue) return null;
            var key = (Night,score.Value);
            lock (ratings)
            {
                if (ratings.TryGetValue(key,out var image)) return image;
                image = Draw(dc=>{
                    dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,90,16));
                    var on = (SolidColorBrush)B(Amber);
                    var off = (SolidColorBrush)B("#ADBDAD");
                    int i = 0;
                    foreach (var fraction in Row.Stars(score))
                    {
                        Brush fill = fraction==1 ? on : off;
                        if (fraction>0 && fraction<1)
                            fill = new LinearGradientBrush {
                                StartPoint=new Point(0,0), EndPoint=new Point(1,0),
                                GradientStops={ new GradientStop(on.Color,fraction), new GradientStop(off.Color,fraction) }
                            };
                        dc.PushTransform(new MatrixTransform(.8,0,0,.8,1+18*i++,.16));
                        dc.DrawGeometry(fill,null,star);
                        dc.Pop();
                    }
                });
                // Preserve extra precision on old imports without growing a permanent cache.
                if (score>=0 && score<=10 && decimal.Round(score.Value,1)==score) ratings.Add(key,image);
                return image;
            }
        }

        internal static ImageSource MissingCover(string kind)
        {
            string mark = Mark(kind);
            var key = (Night,mark);
            lock (covers)
            {
                if (covers.TryGetValue(key,out var image)) return image;
                return covers[key] = Draw(dc=>{
                    bool album = mark=="听";
                    var ink = B(Accent(kind));
                    var tint = B(Tint(kind));
                    dc.DrawRoundedRectangle(tint,null,new Rect(0,0,60,album ? 60 : 86),2,2);
                    if (album)
                    {
                        var center = new Point(30,30);
                        dc.DrawEllipse(B("#253330"),null,center,26,26);
                        var groove = new Pen(B("#667168"),.6);
                        foreach (int r in new[]{22,19,16}) dc.DrawEllipse(null,groove,center,r,r);
                        dc.DrawEllipse(B("#C1643E"),null,center,12,12);
                    }
                    else
                    {
                        dc.DrawEllipse(B(Amber),null,new Point(42,42),6,6);
                        dc.PushOpacity(.38);
                        dc.DrawGeometry(ink,null,Geometry.Parse("M0,46 L9,49 17,45 30,50 40,55 51,54 60,60 60,86 0,86 Z"));
                        dc.Pop();
                        dc.PushOpacity(.70);
                        dc.DrawGeometry(ink,null,Geometry.Parse("M0,63 L18,58 22,59 35,55 44,49 53,52 60,50 60,86 0,86 Z"));
                        dc.Pop();
                        dc.DrawGeometry(null,new Pen(tint,1),Geometry.Parse("M0,67 L60,67 M19,70 H41 M28,73 H34"));
                        if (mark=="视")
                            dc.DrawGeometry(null,new Pen(ink,2.5){ DashStyle=new DashStyle(new[]{1.6,1.2},0) },
                                Geometry.Parse("M3,1 V86 M57,1 V86"));
                        else
                        {
                            dc.PushOpacity(.35);
                            dc.DrawRectangle(ink,null,new Rect(3,0,2,86));
                            dc.Pop();
                        }
                    }
                    var glyph = new FormattedText(mark,CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,
                        new Typeface("STZhongsong, SimSun"),album?13:18,album ? B("#FFFDF6") : ink,1);
                    dc.DrawGeometry(album ? B("#FFFDF6") : ink,null,
                        glyph.BuildGeometry(new Point((60-glyph.Width)/2,album ? (60-glyph.Height)/2 : 12)));
                });
            }
        }
    }
}
