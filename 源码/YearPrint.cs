using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Journal
{
    // The same print heads the reading view and the 3:4 export.  No network, cover or diary data.
    internal sealed class YearPrint
    {
        const string Cream = "#FFF0CB", Coal = "#112E32", Red = "#DB593A";
        readonly string kind, sky, ground, far, near, sea, light;
        readonly bool night;
        internal readonly string Paper, Ink, Label, Accent;
        internal readonly DrawingBrush Art;
        static readonly Dictionary<string,YearPrint> plates = new Dictionary<string,YearPrint>();
        static readonly Lazy<ImageBrush> grain = new Lazy<ImageBrush>(PaperGrain);

        internal static YearPrint For(string kind, bool dark)
        {
            string key = (kind ?? "全部") + (dark ? "夜" : "日");
            lock (plates)
            {
                if (!plates.TryGetValue(key, out var print))
                    plates.Add(key, print = new YearPrint(kind, dark));
                return print;
            }
        }

        YearPrint(string category, bool dark)
        {
            kind = category;
            bool cinema = kind == "影院";
            night = dark || cinema;
            Paper = cinema ? (dark ? "#101A2B" : "#192531") : dark ? "#152F36" :
                kind == "书籍" ? "#F1EBCD" : kind == "音乐" ? "#E3ECF0" :
                kind == "影视" ? "#F8E2C8" : "#F8EDD5";
            Ink = night ? "#FFF3DC" : "#193F39";
            Label = night ? "#C6D9D5" : "#435D54";
            Accent = night ? "#FFBD7F" : kind == "音乐" ? "#305782" : kind == "书籍" ? "#28664F" : "#A54027";
            sky = night ? "#254755" : kind == "书籍" ? "#E7E6BB" : kind == "音乐" ? "#BCD4DC" : "#FFDFAC";
            light = night ? "#FCE2A1" : kind == "音乐" ? "#F09B62" : "#F57C4D";
            far = night ? "#447079" : kind == "书籍" ? "#B1BD88" : kind == "音乐" ? "#90B0C5" : "#E6AE76";
            near = night ? "#2D5866" : kind == "书籍" ? "#649777" : kind == "影视" ? "#BC6E50" : "#669796";
            sea = night ? "#1C4754" : kind == "书籍" ? "#387864" : kind == "音乐" ? "#487D98" : "#357B79";
            ground = night ? "#0B252D" : kind == "影视" ? "#452F31" : "#133F3B";
            var art = new DrawingGroup();
            using (var dc = art.Open())
            {
                Rect frame = new Rect(0,0,600,240);
                dc.PushClip(new RectangleGeometry(frame));
                dc.DrawRectangle(Gradient(Paper,sky),null,frame);
                if (cinema) Theater(dc);
                else
                {
                    Landscape(dc);
                    if (kind == "书籍") Books(dc);
                    else if (kind == "影视") Projector(dc);
                    else if (kind == "音乐") Record(dc);
                    else Lighthouse(dc);
                }
                dc.DrawRectangle(grain.Value,null,frame);
                var wash = Gradient(Paper,Paper);
                wash.GradientStops[1].Color = Alpha(Paper,0);
                wash.GradientStops.Add(new GradientStop(Alpha(Paper,255),.20));
                wash.GradientStops.Add(new GradientStop(Alpha(Paper,226),.40));
                dc.DrawRectangle(wash, null, new Rect(-1,-1,cinema ? 238 : 222,242));
                dc.Pop();
            }
            Art = new DrawingBrush(art) { Stretch=Stretch.Fill };
            Art.Freeze();
        }

        static ImageBrush PaperGrain()
        {
            const int n=144;
            var pixels=new byte[n*n*4];
            var rand=new Random(742);
            for (int i=0;i<pixels.Length;i+=4)
            {
                byte v=rand.Next(2)==0 ? (byte)0 : (byte)255;
                pixels[i]=pixels[i+1]=pixels[i+2]=v;
                pixels[i+3]=(byte)rand.Next(15);
            }
            var img=BitmapSource.Create(n,n,96,96,PixelFormats.Bgra32,null,pixels,n*4);
            var brush=new ImageBrush(img) { TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,96,96) };
            brush.Freeze();
            return brush;
        }

        static Color Alpha(string hex,byte alpha)
        {
            var c=((SolidColorBrush)UI.B(hex)).Color;
            return Color.FromArgb(alpha,c.R,c.G,c.B);
        }
        static LinearGradientBrush Gradient(string a,string b) =>
            new LinearGradientBrush(Alpha(a,255),Alpha(b,255),0);
        static void Shape(DrawingContext d,string c,string path) =>
            d.DrawGeometry(UI.B(c),null,Geometry.Parse("F1 "+path));
        static void Box(DrawingContext d,string c,double x,double y,double w,double h,double r=0) =>
            d.DrawRoundedRectangle(UI.B(c),null,new Rect(x,y,w,h),r,r);
        static void Oval(DrawingContext d,string c,double x,double y,double r,double ry=0) =>
            d.DrawEllipse(UI.B(c),null,new Point(x,y),r,ry==0?r:ry);
        static void Stroke(DrawingContext d,string c,double w,double x,double y,double x2,double y2) =>
            d.DrawLine(new Pen(UI.B(c),w),new Point(x,y),new Point(x2,y2));

        void Landscape(DrawingContext d)
        {
            double x=kind=="音乐" ? 312 : 325;
            Oval(d,light,x,89,53);
            if(night)
            {
                Stars(d);
                Oval(d,sky,x+13,75,44);
            }
            else
            {
                Shape(d,"#ABFFF6DC","M142 80 Q160 73 204 73 Q213 62 231 67 Q256 44 277 70 Q301 67 313 76 Z M373 50 Q390 47 410 47 Q423 29 451 41 Q481 16 500 47 L572 52 Z");
                for(int i=0;i<4;i++) Box(d,"#88FFF2D1",360+i*8,66+i*4,140-i*31,1);
            }
            Shape(d,far,"M40 160 L126 136 169 137 229 104 256 113 282 104 306 117 349 126 393 107 412 109 454 91 480 96 511 82 541 87 575 67 607 76 V182 H40 Z");
            Shape(d,near,"M56 167 L120 145 182 120 203 124 241 140 300 153 364 134 409 130 444 111 480 138 518 134 588 112 610 128 V197 H56 Z");
            Box(d,sea,32,157,568,87);
            Box(d,"#88FFF5D4",185,157,369,1.5);
            var rand=new Random(142);
            for(int i=0;i<135;i++)
            {
                double a=rand.Next(96,599), b=rand.Next(158,239);
                Box(d,Math.Abs(a-x)<32 ? "#A8FFDA92" : i%4==0 ? "#4545645B" : "#49D5E4C9",a,b,rand.Next(3,34),i%4==0?1.3:.7);
            }
            for(int i=0;i<18;i++)
                Box(d,"#C2FFE0A1",x-rand.Next(0,32),160+i*3,rand.Next(8,37),1.5);
            Shape(d,ground,"M78 176 Q155 153 170 159 L209 169 221 182 248 187 281 192 273 197 173 201 154 221 92 238 Z");
            if (!night)
                foreach(var bird in new[]{(198,64,1.0),(225,47,.7),(247,54,.49),(171,79,.58)})
                {
                    d.PushTransform(new TranslateTransform(bird.Item1,bird.Item2));
                    d.PushTransform(new ScaleTransform(bird.Item3,bird.Item3));
                    Shape(d,Coal,"M-14 -6 Q-2 -6 0 0 Q7 -7 16 -4 Q4 -4 0 4 Q-6 -4 -14 -6Z");
                    d.Pop(); d.Pop();
                }
        }
        static void Stars(DrawingContext d)
        {
            var rnd=new Random(307);
            for(int i=0;i<54;i++)
            {
                int x=rnd.Next(130,590), y=rnd.Next(0,116);
                Oval(d,"#C7FFE6AF",x,y,i%4==1?1.15:.6);
                if(i%9==0)
                {
                    Stroke(d,Cream,.7,x-3,y,x+3,y);
                    Stroke(d,Cream,.7,x,y-4,x,y+4);
                }
            }
        }

        void Lighthouse(DrawingContext d)
        {
            Shape(d,ground,"M296 240 L339 228 370 222 385 203 411 191 425 168 463 146 480 149 523 131 555 143 572 164 614 157 V246 Z");
            Shape(d,near,"M392 209 L436 164 462 150 540 164 499 165 475 176 444 175 430 194 413 192 Z");
            Shape(d,"#D4B36F","M454 152 L476 142 510 141 544 161 500 155 478 159 Z");
            Shape(d,Cream,"M469 82 L486 82 494 148 461 152 Z");
            Shape(d,"#CE9E70","M481 82 L486 82 494 148 483 150 Z");
            Shape(d,Red,"M467 100 H488 L490 114 H465 Z M463 131 H492 L494 146 H461 Z");
            Box(d,Coal,464,79,27,5);
            Box(d,Coal,468,64,19,15);
            Box(d,"#FFCD69",471,67,12,10);
            Stroke(d,Coal,1.3,477,65,477,77);
            Shape(d,Red,"M463 65 L477 53 492 65 Z");
            Box(d,Coal,476,46,2,9);
            Box(d,Coal,473,119,3,7);
            var beam=Gradient("#FFF5BE","#FFF5BE");
            beam.GradientStops[0].Color=Alpha("#FFF5BE",0);
            beam.GradientStops[1].Color=Alpha("#FFF5BE",182);
            d.DrawGeometry(beam,null,Geometry.Parse("M471 67 L142 32 140 97 471 77 Z"));
            Box(d,Cream,500,129,29,20);
            Shape(d,Red,"M494 131 L505 118 H529 L537 131 Z");
            Box(d,Coal,510,135,6,14);
            Shape(d,Cream,"M288 149 L288 182 H264 Z M291 159 L303 181 H291 Z");
            Shape(d,Coal,"M258 185 H307 L300 190 H266 Z");
            for(int i=0;i<5;i++)
            {
                double px=549+i*15;
                Oval(d,ground,px,135-(i%3)*13,9,27+i*4);
                Stroke(d,ground,3,px,134,px,172);
            }
            Shape(d,Coal,"M400 227 L474 208 493 190 529 196 541 182 575 190 604 175 V245 H368Z");
            for(int i=0;i<22;i++)
            {
                double px=456+i*7,py=238-i*1.4;
                Stroke(d,i%3==1?"#B48954":"#537762",1.5,px,py,px+9,py-10-i%4*4);
            }
        }
        void Books(DrawingContext d)
        {
            Box(d,ground,172,212,445,30);
            Shape(d,"#AD5937","M162 213 L192 205 602 198 V216 Z");
            foreach(var i in new[]{0,1,2})
            {
                double x=381+i*17,y=189-i*26;
                var color=new[]{Coal,Red,"#D89B49"}[i];
                Box(d,color,x,y,184-i*12,26,5);
                Box(d,Cream,x+118,y+3,66-i*12,20,4);
                for(int a=1;a<4;a++) Box(d,"#CAB784",x+121,y+4+a*4,58-i*12,1);
                foreach(int a in new[]{11,15,98,102}) Box(d,Cream,x+a,y+3,1.2,20);
                Box(d,Cream,x+35,y+12,42,1.6);
            }
            d.PushTransform(new RotateTransform(-21,370,208));
            Box(d,ground,326,72,42,144,3);
            Box(d,"#EFBC66",334,90,26,92);
            Box(d,Red,336,92,22,88);
            Oval(d,Cream,347,137,5);
            for(int a=0;a<3;a++) Box(d,Cream,328,196+4*a,38,1);
            d.Pop();
            Shape(d,"#E9AB5E","M209 211 Q257 183 307 208 Q337 181 404 214 L406 222 211 224 Z");
            Shape(d,Cream,"M200 204 Q246 179 307 206 Q356 173 414 206 L406 218 Q348 210 307 221 Q258 215 212 221 Z");
            Shape(d,"#E5C48B","M307 206 Q354 180 407 206 Q353 195 307 217 Z");
            Stroke(d,Red,5,307,218,296,239);
            Shape(d,ground,"M531 137 Q495 117 511 93 L524 77 521 65 H551 L549 78 Q590 122 551 137 Z");
            for(int i=0;i<3;i++)
            {
                d.PushTransform(new RotateTransform(36*i-40,537,74));
                Stroke(d,ground,2,537,73,537,-17);
                for(int j=0;j<5;j++)
                {
                    d.PushTransform(new TranslateTransform(537,62-j*17));
                    d.PushTransform(new ScaleTransform(j%2==0?1:-1,1));
                    Shape(d,j%3==0 ? sea : ground,"M0 0 Q2 -23 33 -25 Q23 -4 0 0 Z");
                    d.Pop();d.Pop();
                }
                d.Pop();
            }
        }

        void Projector(DrawingContext d)
        {
            var beam=Gradient("#FFF5BE","#FFF5BE");
            beam.GradientStops[0].Color=Alpha("#FFF5BE",0);
            beam.GradientStops[1].Color=Alpha("#FFF5BE",220);
            d.DrawGeometry(beam,null,Geometry.Parse("M394 134 L112 22 V240 L394 166 Z"));
            Box(d,ground,247,229,375,16);
            Shape(d,ground,"M452 173 L413 232 H440 L474 184 521 232 H547 L498 170 Z");
            Box(d,ground,394,112,151,81,8);
            Box(d,"#703C32",412,124,119,57,5);
            for(int i=0;i<7;i++) Box(d,"#2A2828",465+i*8,134,4,32,2);
            Box(d,"#A64D30",374,132,36,37);
            Box(d,Coal,375,130,9,41);
            Box(d,"#FFF8CF",371,128,5,45);
            Oval(d,"#D8884C",435,152,13);
            Oval(d,ground,435,152,8);
            foreach(int x in new[]{427,524})
            {
                int y=x==427 ? 79:69;
                Oval(d,ground,x,y,49);
                Oval(d,"#DF8A52",x,y,45);
                Oval(d,ground,x,y,43);
                for(int a=0;a<6;a++)
                {
                    d.PushTransform(new RotateTransform(60*a+17,x,y));
                    Oval(d,near,x,y-28,10);
                    d.Pop();
                }
                Oval(d,"#FFC675",x,y,8);
                Oval(d,ground,x,y,4);
            }
            d.PushTransform(new RotateTransform(-10,484,206));
            Box(d,ground,303,205,317,37);
            for(int i=0;i<12;i++)
            {
                Box(d,"#B86440",306+i*28,212,25,22);
                foreach(int y in new[]{207,236})
                    for(int k=0;k<4;k++) Box(d,Cream,306+i*28+7*k,y,4,4);
            }
            d.Pop();
        }

        void Record(DrawingContext d)
        {
            Box(d,ground,295,215,309,34,3);
            Box(d,"#DB905B",299,211,304,13);
            Oval(d,"#DE7449",461,129,106);
            Oval(d,"#122D36",461,129,104);
            for(int i=44;i<103;i+=4)
                d.DrawEllipse(null,new Pen(UI.B("#426071"),1),new Point(461,129),i,i);
            Shape(d,"#306EA2B9","M461 129 L380 65 Q403 37 435 30 Z M461 129 L542 192 Q518 221 484 228 Z");
            Oval(d,Red,461,129,40);
            Oval(d,"#F9BE76",461,129,35);
            Shape(d,"#DA6439","M428 140 L447 119 461 134 470 127 493 141 Q462 184 428 140 Z");
            Oval(d,Cream,461,129,7);
            Oval(d,Coal,461,129,4);
            Oval(d,ground,566,59,23);
            Oval(d,"#95AFB4",566,59,16);
            Stroke(d,Cream,6,566,59,546,158);
            Stroke(d,Cream,6,547,156,513,184);
            d.PushTransform(new RotateTransform(-37,514,184));
            Box(d,"#E27E48",492,175,36,16,3);
            Box(d,Cream,488,177,6,12);
            d.Pop();
            for(int i=0;i<6;i++) Box(d,Cream,312+i*6,216,3,3);
        }

        void Theater(DrawingContext d)
        {
            Box(d,Paper,0,0,600,240);
            Stars(d);
            Shape(d,"#30D9B780","M110 0 L558 103 586 178 116 28 Z");
            Box(d,"#0E1924",219,31,356,166);
            Box(d,"#B8643E",226,38,342,152);
            var skyGlow=Gradient("#E38150","#FFCF7E");
            skyGlow.EndPoint=new Point(0,1);
            d.DrawRectangle(skyGlow,null,new Rect(228,40,338,148));
            Oval(d,"#FFF1BF",422,111,47);
            Shape(d,"#C96140","M228 116 L267 84 282 90 316 76 383 135 422 149 452 142 490 115 502 112 532 92 566 117 V189 H228 Z");
            Shape(d,"#864041","M228 113 L282 147 331 107 367 140 398 157 448 140 479 123 504 136 566 88 V189 H228Z");
            Shape(d,"#372D39","M228 128 L261 116 293 143 321 138 398 175 457 168 499 151 566 123 V189 H228 Z");
            Shape(d,"#F1A55D","M381 157 H455 L422 164 470 170 393 179 446 189 H361 L409 177 380 166 419 161 Z");
            Shape(d,"#472D31","M398 91 Q407 91 409 95 Q415 91 422 92 Q413 93 409 98 Q404 93 398 91 Z");
            Shape(d,"#43FFF9CE","M112 18 L566 40 V188 L102 24 Z");
            for(int i=0;i<5;i++)
            {
                double x=582+i*6;
                Box(d,i%2==0?"#702F32":"#A14535",x,16,7,183,2);
            }
            for(int j=0;j<3;j++)
                for(int i=0;i<14;i++)
                {
                    int x=140+i*37+(j%2)*18,y=184+j*20;
                    if((i*7+j)%5==1 || (j==1 && i==7))
                    {
                        Oval(d,"#111C27",x+17,y-4,10,12);
                        Oval(d,"#111C27",x+17,y+13,19,12);
                    }
                    Box(d,j==0?"#C76440":"#A14635",x,y,36,45,10);
                    Box(d,j==0?"#843539":j==1?"#602633":"#371F2B",x+1,y+2,34,43,10);
                }
        }
    }
}
