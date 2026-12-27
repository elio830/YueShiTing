using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
namespace Journal {
    static class Checks {
        static void Require(bool ok, string label) {
            if (!ok) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
        }
        static IEnumerable<T> Elements<T>(DependencyObject root) where T : DependencyObject {
            if (root is T match) yield return match;
            for (int i=0; i<VisualTreeHelper.GetChildrenCount(root); ++i)
                foreach (var child in Elements<T>(VisualTreeHelper.GetChild(root,i))) yield return child;
        }
        static void CheckLibraryViews() {
            var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            UI.Resources(app);
            var data = new Library();
            for (int i=0; i<61; ++i)
                data.Works.Add(new Work { Kind=Data.Kinds[i%3], Title="海岸手记"+i, Date="" });
            data.Works[37].Title="山谷回声";
            data.Works[37].Score=6.1m;
            Require(Row.Stars(null)==null && Row.Stars(0m).SequenceEqual(new double[5]) &&
                    Row.Stars(10m).SequenceEqual(Enumerable.Repeat(1d,5)), "unrated, zero and ten are distinct");
            Require(Enumerable.Range(0,101).All(i => {
                var fills=Row.Stars(i/10m).ToArray();
                return fills.Length==5 && fills.All(v=>v>=0 && v<=1) &&
                    fills.SequenceEqual(fills.OrderByDescending(v=>v)) && fills.Count(v=>v>0 && v<1)<=1 &&
                    Math.Abs(fills.Sum()-i/20d)<1e-9;
            }), "all 101 personal scores fill five stars from left to right");
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"), "library.json");
            var desk = new Desk(path, data, false);
            var root = (FrameworkElement)desk.Content;
            void Layout(int width) {
                root.Measure(new Size(width,720));
                root.Arrange(new Rect(0,0,width,720));
                root.UpdateLayout();
            }
            void Click(string label) {
                var b = Elements<Button>(root).First(x=>AutomationProperties.GetName(x)==label);
                b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
            }
            Layout(1200);
            var list = Elements<ListBox>(root).Single();
            var rows = list.Items.Cast<Row>().ToArray();
            Click("封面视图");
            Layout(1200);
            var lines = list.Items.Cast<List<Row>>().ToList();
            Require(lines.SelectMany(x=>x).SequenceEqual(rows) && lines.Count>1, "cover grid retains works and order");
            int visible = Elements<Button>(list).Count(x=>x.Tag is string);
            Require(visible>0 && visible<rows.Length, "cover grid renders a limited viewport");
            Layout(765);
            Require(list.Items.Count>lines.Count, "cover grid reflows in a narrow window");
            Elements<TextBox>(root).First().Text=data.Works[37].Title;
            Layout(765);
            void CheckStars(string view) {
                var stars=Elements<System.Windows.Shapes.Path>(root).Select(x=>x.Fill).OfType<LinearGradientBrush>()
                    .Where(b=>b.GradientStops.Count==2 && b.GradientStops[0].Offset==b.GradientStops[1].Offset);
                Require(stars.Select(b=>b.GradientStops[0].Offset).SequenceEqual(new[]{1d,1d,1d,.05d,0d}) &&
                        Elements<TextBlock>(root).Any(t=>t.Text=="6.1"), view+" shows 6.1 with 5% of the fourth star");
            }
            CheckStars("shelf");
            Click("列表视图");
            Layout(765);
            Require(list.Items.Count==1 && ((Row)list.Items[0]).Id==data.Works[37].Id, "filter persists across views");
            CheckStars("list");
            Click(data.Works[37].Title);
            Layout(765);
            Require(Elements<TextBlock>(root).Any(t=>t.Text=="我的手记"), "record click opens journal");
            CheckStars("details");
            desk.Close();
            UI.Resources(app,true);
            Require(UI.NightArt.Value.IsFrozen && UI.NightArt.Value.ImageSource.Width>0, "offline night illustration");
            app.Shutdown();
        }
        [STAThread] static void Main(string[] args) {
            MatchItem Edition(string id,string parent,string year) => new MatchItem {
                Name="同名书",Kind="书籍",Who="测试作者",Year=year,Publisher="样例社",
                Key="/book/"+id,NeoWork=parent,Pic="https://neodb.social/m/item/book/test.jpg"
            };
            var a=Edition("aaaaaaaaaaaaaaaa","WWWWWWWWWWWWWWWW","2012");
            var b=Edition("bbbbbbbbbbbbbbbb",a.NeoWork,"2026");
            var c=Edition("cccccccccccccccc","XXXXXXXXXXXXXXXX","2020");
            c.Who="另一位作者";
            Require(Catalog.EditionCandidate(a) && !Catalog.DoubanBook(a),"unlinked edition");
            Require(Catalog.EditionId(a)!=Catalog.EditionId(b) && Catalog.FamilyId(a)==Catalog.FamilyId(b),"distinct editions");
            var sorted=Catalog.OrderEditions(new[]{c,a,b}.ToList(),"同名书",null);
            Require(sorted.SequenceEqual(new[]{b,a,c}),"group before sorting editions");
            Require(Catalog.OrderEditions(sorted,"同名书","2012").First()==a,"requested year");
            Require(Catalog.NeoBookImage(a),"new cover path");
            b.Pic="https://neodb.social/m/item/doubanbook/test.jpg";
            Require(Catalog.NeoBookImage(b),"linked cover path");
            c.Pic="https://neodb.social/m/movie/test.jpg";
            Require(!Catalog.NeoBookImage(c),"reject unrelated art");
            var singer=new CreatorHit{Kind="音乐",Name="乐队甲",Original="Band A"};
            Require(Catalog.CreditMatches(singer,"乐队甲 Band A") && !Catalog.CreditMatches(singer,"乐队甲乙"),"artist identity");
            var album=new MatchItem{Kind="音乐",Form="音乐专辑",Name="示例",Who="乐队甲",Key="/album/abc"};
            var songs=Catalog.AlbumTracks(album,"01 一首歌 3:05\n2. 第二首\n03 一首歌\n未编号\n4. CD 2");
            Require(songs.Count==2 && songs[0].Title=="一首歌" && songs.All(p=>p.Track && p.Item.CollectionName=="示例" && p.Item.Key!=album.Key && p.Url==null),"album tracks without inherited identity");
            album.Who="群星";
            Require(!Catalog.AlbumTracks(album,"1. 合唱").Any(),"no credit guess for compilations");
            var cover = UI.LibraryArt.Value;
            Require(cover.IsFrozen && cover.ImageSource.Width > 0 && cover.Stretch == System.Windows.Media.Stretch.UniformToFill, "offline library cover");
            var list = Shelves.ReadImported(args[0]);
            Require(list.Rows.Count == 2 && list.Rows[0].Value.Title == "末班车经过春天", "sample import and order");
            Require(Catalog.DirectoryPeople().Any(h => h.Id == "Q25191"), "embedded director credits");
            Require(!Assets.Loaded, "clean install without optional charts");
            Require(Desk.BuildNumber("v1.29.0-preview.10") > Desk.BuildNumber("v1.29.0-preview.9"), "numeric preview ordering");
            Require(!PublicCatalogHandler.Allowed(new Uri("https://example.org/private")), "unknown data host blocked");
            Require(Sharing.BlueskyText("示例", new[]{"https://neodb.social/book/6HEM4B7Qn0zt5Qb1eZpzag?private=1"}) == "示例", "no private query in share text");
            CheckLibraryViews();
        }
    }
}
