using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
        static void CheckNineModel()
        {
            Work Entry(string kind, string form, string title) => new Work { Kind=kind, Form=form, Title=title, Creator="示例创作者" };
            var films=Enumerable.Range(1,10).Select(i=>Entry("影视","电影","试片"+i)).ToArray();
            var duplicate=Entry("影视","电影",films[0].Title);
            var doc=Entry("影视","纪录片","山野");
            doc.Id="a0123456789abcdef0123456789abcde";
            var anime=Entry("影视","动画电影","云朵");
            var old=Entry("影视","影视","旧记录");
            var album=Entry("音乐","音乐专辑","潮声");
            var song=Entry("音乐","单曲","潮声");
            var lib=new Library();
            lib.Works.AddRange(new[]{films[0],duplicate,doc,anime,old,album,song});
            var ids=new[]{doc.Id.ToUpperInvariant(),"missing",anime.Id,duplicate.Id,old.Id,films[0].Id,song.Id};
            lib.NineBoards["电影"]=ids.ToList();
            Require(NineWorks.Selected(lib,"电影").SequenceEqual(new[]{doc,duplicate,old}) && lib.NineBoards["电影"].SequenceEqual(ids),
                "旧九宫格保留入选顺序和首个版本，跳过失效ID及已改分类的作品，读取不回写");
            Require(!NineWorks.Selected(lib,"书籍").Any() && NineWorks.Fits(Entry("书籍","小说","远方"),"书籍") &&
                NineWorks.Fits(anime,"动漫") && !NineWorks.Fits(anime,"电影") && NineWorks.Fits(doc,"电影"), "空主题与书影音分类");
            Require(NineWorks.Unclassified(old,"电影") && !NineWorks.Fits(old,"电影") && !NineWorks.Unclassified(old,"专辑") &&
                NineWorks.Fits(album,"专辑") && NineWorks.Fits(song,"单曲") && !NineWorks.Same(album,song), "未分类只限同类，同名单曲和专辑分开");
            var full=films.Take(9).ToList();
            var draft=films.Take(3).ToList();
            Require(NineWorks.ValidBoard("电影",full.Select(w=>w.Id).ToList()) &&
                !NineWorks.ValidBoard("电影",films.Select(w=>w.Id).ToList()) &&
                !NineWorks.ValidBoard("电影",new List<string>{doc.Id,doc.Id.ToUpperInvariant()}), "保存时限制九项并按ID去重");
            Require(NineWorks.Arrange(draft,films[3]).SequenceEqual(films.Take(4)) &&
                NineWorks.Arrange(full,films[9],4).SequenceEqual(films.Take(9).Select((w,i)=>i==4?films[9]:w)),
                "追加及满九原位替换，其他位置不变");
            Require(NineWorks.Arrange(full,films[9])==null && NineWorks.Arrange(draft,duplicate)==null &&
                NineWorks.Arrange(draft,films[0],0)==null && NineWorks.Arrange(draft,duplicate,2)==null, "满九拒绝追加，禁止重复加入或重复替换");
            Require(NineWorks.Arrange(draft,null)==null && NineWorks.Arrange(draft,null,1)==null &&
                NineWorks.Arrange(draft,films[4],-2)==null && NineWorks.Arrange(draft,films[4],3)==null, "拒绝空作品及越界替换");
            Require(NineWorks.Move(draft,0,2).SequenceEqual(new[]{films[1],films[2],films[0]}) &&
                NineWorks.Move(draft,2,0).SequenceEqual(new[]{films[2],films[0],films[1]}), "首尾双向移动按插入顺序排列");
            Require(NineWorks.Move(draft,1,1)==null && NineWorks.Move(draft,-1,0)==null && NineWorks.Move(draft,0,-1)==null &&
                NineWorks.Move(draft,3,0)==null && NineWorks.Move(draft,0,3)==null, "同位及越界移动无效");
            Require(full.SequenceEqual(films.Take(9)) && draft.SequenceEqual(films.Take(3)), "编辑不改变原列表");

            byte[] Png(int width)
            {
                using (var stream=new System.IO.MemoryStream())
                {
                    NineWorks.WritePng(stream,BitmapSource.Create(width,1,96,96,PixelFormats.Bgra32,null,new byte[width*4],width*4));
                    return stream.ToArray();
                }
            }
            doc.External=new Snapshot { Thumbnail=Png(2) };
            lib.NineCovers[doc.Id]=Png(3);
            Require((NineWorks.Cover(lib,doc) as BitmapSource)?.PixelWidth==3, "九宫格专用封面优先");
            lib.NineCovers[doc.Id]=new byte[]{0};
            Require((NineWorks.Cover(lib,doc) as BitmapSource)?.PixelWidth==2 && NineWorks.Cover(lib,old)==null,
                "无效封面回退缩略图，无图时保留空位");
        }

        static void CheckSearchAndCredits()
        {
            var releases=Catalog.LocalCredits(Catalog.LocalCreatorReference("Q26876","音乐").Single());
            Require(releases.Any(p=>p.Year=="2014" && p.Title=="1989" && p.Url?.EndsWith("/4d9ec1c2-58ec-48a4-aa0a-916718adead0")==true)
                && releases.Any(p=>p.Year=="2023" && p.Url?.EndsWith("/1c4770b3-b7a3-4d44-a7a9-8e2dbb74b85a")==true),
                "original and re-recording retain separate release group IDs");
            Require(Catalog.LocalSearch("1989","音乐").FirstOrDefault()?.Year=="2014" &&
                Catalog.LocalSearch("1989（2023）","音乐").FirstOrDefault()?.Year=="2023" &&
                Catalog.LocalSearch("王家卫 2046","影视").FirstOrDefault()?.Year=="2004" &&
                Catalog.LocalSearch("1984","书籍").Any(m=>m.Wikidata=="Q208460" || m.Ol=="OL1168083W"),
                "numeric titles, explicit reissue year and numeric spelling remain searchable");
            var ogawa=Catalog.LocalCredits(Catalog.LocalCreatorReference("Q7497768","影视").Single()).FirstOrDefault(p=>p.Title.Contains("三里塚"));
            Require(ogawa!=null && !Data.Filled(ogawa.Url) && !Data.Filled(ogawa.Imdb) &&
                Catalog.LocalSearch("三里塚","影视").Any(m=>m.Name.Contains("第二砦") && !Data.Filled(m.Imdb) && !Data.Filled(m.Wikidata)),
                "a documentary without a verified external ID has no borrowed link");
            var altay=Catalog.LocalCredits(Catalog.LocalCreatorReference("Q98079078","书籍").Single()).FirstOrDefault(p=>p.Title=="我的阿勒泰");
            Require(altay!=null && altay.Item.Key.StartsWith("/local/") && !Data.Filled(altay.Url) &&
                !Data.Filled(altay.Item.Wikidata) && !Data.Filled(altay.Item.Ol),
                "title-only credit has no borrowed series link or fabricated edition ID");
            Require(Catalog.LocalSearch("宫崎骏的千与千寻","影视").Any(m=>m.Imdb=="tt0245429"),
                "a specific media role resolves the work of a multi-role creator");
            var authorPage=Catalog.LocalCreatorReference("https://openlibrary.org/authors/OL11286746A?ref=private","书籍");
            Require(authorPage.Count==1 && authorPage[0].Name=="陈春成" &&
                Catalog.LocalCredits(authorPage[0]).Any(p=>p.Item?.Ol=="OL30855430W" && !Data.Filled(p.Item.Wikidata)),
                "author and work can be identified solely by their original Open Library keys");
            Require(Catalog.LocalCreatorReference("Q10865158","音乐").Any(x=>x.Name=="万能青年旅店") &&
                !Catalog.LocalCreatorReference("Q10865158","书籍").Any(),
                "music creator can be reached by a verified Wikidata key without crossing roles");
            Require(Catalog.LocalSearch("我与地坛","书籍").Any(x=>x.Ol=="OL20334965W") &&
                Catalog.LocalSearch("Wo yu di tan","书籍").Any(x=>x.Ol=="OL20334965W"),
                "the catalog spelling and Chinese title lead to the same credited work");
            Require(Catalog.LocalSearch("双峰 第三季","影视").Any(x=>x.Imdb=="tt4093826" && x.Year=="2017"),
                "the return and the earlier television series remain distinct");
            var refFilm=Catalog.LocalSearch("https://www.imdb.com/title/tt21357150/?ref_=private#test","影视");
            Require(refFilm.Count>0 && refFilm.All(m=>m.Imdb=="tt21357150") &&
                !Catalog.LocalSearch("tt21357150","书籍").Any() &&
                Catalog.LocalSearch("https://www.wikidata.org/wiki/Q7766907","书籍").Any(m=>m.Wikidata=="Q7766907"),
                "canonical film and book identifiers ignore tracking and respect the requested category");
            Require(Catalog.ReferenceInput("https://unsupported.invalid/path?q=private") &&
                !Catalog.LocalSearch("https://www.imdb.com.evil.invalid/title/tt21357150/","影视").Any() &&
                !Catalog.LocalSearch("https://user@www.imdb.com/title/tt21357150/","影视").Any() &&
                !Catalog.LocalSearch("https://www.imdb.com:8443/title/tt21357150/","影视").Any() &&
                !Catalog.ReferenceInput("4 Non Blondes What's Up"),
                "unsupported links and invalid hosts never become title searches");
            var refAlbum=new MatchItem{Kind="音乐",Name="岛岸",Who="林舟远",Key="/album/1234567890123456"};
            Require(Catalog.Auto(new List<MatchItem>{refAlbum},"岛岸","林舟")==null &&
                Catalog.Auto(new List<MatchItem>{refAlbum},"岛岸","林舟远")==refAlbum,
                "partial artist matches are suggestions and cannot establish identity");
            var film5=new MatchItem{Kind="影视",Form="电影",Name="The Last Ferry V",Original="The Last Ferry V",Aliases=new[]{"渡船故事5：靠岸"},Key="/movie/abcdefgh12345678"};
            var film4=new MatchItem{Kind="影视",Name="渡船故事4",Key="/movie/defghijk12345678"};
            Require(Catalog.SearchRank("渡船故事第五部",film5)>0 && Catalog.SearchRank("渡船故事5",film4)==0 &&
                Catalog.SearchRank("渡船故事5",new MatchItem{Name="渡船故事50",Kind="影视"})==0,"numbered sequels respect whole numbers and ordinal forms");
            var rareFilm=new MatchItem{Kind="影视",Name="海边的信箱",Who="林汀",Aliases=new[]{"海上来信","Post við sjóinn"},Key="/movie/xyzabcde12345678"};
            var namesake=Catalog.LocalItem(new Pick{Kind="影视",Title="海边的信箱",By="石舟",Year="2008"});
            Require(Catalog.SearchRank("林汀的《海上来信》",rareFilm)==8 && Catalog.SearchRank("石舟 海上来信",rareFilm)==0 &&
                Catalog.SearchRank("海边的信箱",rareFilm)>Catalog.SearchRank("海边的信箱",new MatchItem{Kind="影视",Name="海边的信箱外传",CommunityVotes=100000}),
                "credit and unrated exact aliases take precedence over popular near matches");
            Require(Catalog.Auto(new List<MatchItem>{rareFilm,namesake},"海边的信箱",null)==null,
                "a directory-only namesake prevents automatic binding");
            Require(Catalog.SearchRank("三体2",new MatchItem{Kind="书籍",Name="三体Ⅱ：黑暗森林"})>0 &&
                Catalog.SearchRank("Dune 2",new MatchItem{Kind="影视",Name="Dune: Part Two"})>0,
                "Roman numerals and part numbers are considered for suggestions");
            Require(Catalog.LocalSearch("tt21357150","影视").Any(m=>m.Imdb=="tt21357150") &&
                Catalog.LocalSearch("雾中怪屋","书籍").Any(m=>m.Wikidata=="Q7766907"),
                "offline film identifier and traditional book title in published credits");
            var mixed=Catalog.KnownCreator("北野武","影视");
            Require(mixed!=null && Catalog.KnownCreator("北野武","书籍")!=null && Catalog.KnownCreator("北野武")==null,"区分同一人的导演和作家目录");
            Require(Catalog.LocalCreators("王家衛的電影","影视").Any(h=>Catalog.CreatorPreview(h).Count>0),"繁体姓名、问题句和代表作");
            Require(Catalog.LocalCreators("希治閣","影视").Any(h=>h.Id=="Q7374") && !Catalog.MatchesCreator(Catalog.KnownCreator("库布里克"),"库步里克"),"明确别名可搜，近似名不自动归属");
            var chart=new CreatorHit{Kind="音乐",Id="MB11111111111111111111111111111111",Name="第一组"};
            var duo=new CreatorHit{Kind="音乐",Id="7012345",MusicBrainzId=chart.Id,Name="第一组"};
            var merged=Catalog.MergePerson(chart,duo);
            Require(merged.Id==duo.Id && merged.MusicBrainzId==chart.Id && Catalog.SamePerson(chart,duo),"保留两种音乐人编号");
            var items=new[]{"甲","乙","乙"}.Select(t=>new Pick{Kind="音乐",Title=t,By=chart.Name,Url="",Form="专辑"}).ToList();
            items.Add(new Pick{Kind="音乐",Title="乙",By=chart.Name,Url="",Form="单曲"});
            Require(Catalog.OrderCredits(chart,Array.Empty<Pick>(),items).Count==3,"空网址不吞掉专辑，单曲和专辑分开");
            var records=Catalog.Parse(@"{'docs':[{'author_name':['虚构甲','虚构乙'],'author_key':['OL11A','/authors/OL12A'],'title':'合著样本','key':'/works/OL20W'},{'author_name':['虚构乙','虚构甲'],'author_key':['OL13A'],'title':'错位署名','key':'/works/OL21W'}]}".Replace((char)39,(char)34));
            var found=Catalog.AuthorsFromWorks("虚构乙",records);
            Require(found.Count==1 && found[0].Id=="OL12A" && found[0].DirectCredits.Count==1,"按实际作者位置保留合著，拒绝错位数组");
            var featureIds="tt0045758 tt0048254 tt0049406 tt0050825 tt0054331 tt0056193 tt0057012 tt0062622 tt0066921 tt0072684 tt0081505 tt0093058 tt0120663".Split(' ');
            var credits=Catalog.LocalCredits(Catalog.KnownCreator("库布里克"));
            Require(featureIds.All(id=>credits.Count(p=>p.Imdb==id)==1),"库布里克全部13部长片各一次，允许补充独立短片");
            Require(Catalog.DirectoryPeople().Count()>=900 && Catalog.DirectoryPeople().Any(p=>p.Kind=="音乐"),
                "substantial embedded book, film and music coverage without optional files");
            Require(Catalog.LocalSearch("Jeanne Dielman","影视").Any(x=>x.Imdb=="tt0073198"),
                "a multilingual title resolves to the correct film");
            Require(Catalog.LocalSearch("黄泥街","书籍").Any(x=>x.Ol=="OL44527387W" && !Data.Filled(x.Wikidata)),
                "Open Library work without a Wikidata number has a stable work ID");
        }
        static void CheckSourceContinuity()
        {
            var j=Catalog.Parse(@"{'type':'Movie','url':'/movie/aaaaaaaaaaaaaaaa','title':'雨夜空站','rating_count':1,'rating':7.2,'external_resources':[
                {'url':'https://www.imdb.com/title/tt1111111/'},
                {'url':'https://movie.douban.com/subject/135790/'},
                {'url':'https://www.imdb.com/title/tt2222222/'}]}".Replace((char)39,(char)34));
            var item=Catalog.FromNeo(j);
            Require(item.ImdbChoices?.Length==2 && !Data.Filled(item.Imdb),"conflicting film IDs never picked by link order");
            var entity=Catalog.Parse(@"{'id':'Q123','claims':{
                'P4529':[{'mainsnak':{'datavalue':{'value':'135790'}}}],
                'P345':[{'mainsnak':{'datavalue':{'value':'tt2222222'}}}]}}".Replace((char)39,(char)34));
            Require(Catalog.ApplyFilmEvidence(item,entity) && item.Imdb=="tt2222222" && Data.Copy(item).VerifiedFilm==null,
                "independent evidence resolves a film link without exporting response data");
            var old=new Snapshot{Item=item,Date="2025-04-12"};
            old.Scores.Add(new Rating{Site="豆瓣",Value=6.4m,Scale=10,Url=item.Douban,Date=old.Date});
            var fresh=new Snapshot{Item=Data.Copy(item),Date=Data.Today,CheckedSources=new SortedDictionary<string,string>{{"豆瓣","豆瓣 访问受限"}}};
            Catalog.KeepPrevious(fresh,old);
            Require(fresh.Scores.Single().Date==old.Date && fresh.CheckedSources["豆瓣"].Contains(old.Date),"dated last-known score survives a failed refresh");
            var library=new[]{new Work{Kind="影视",Score=9.9m,External=old}};
            var another=Data.Copy(item);
            another.Key="/imdb/"+item.Imdb;
            Require(Catalog.RecordedSourceScore(library,"豆瓣",another)?.Value==6.4m,"the same page can display its stored platform score");
            another.Imdb="tt1111111";
            Require(Catalog.RecordedSourceScore(library,"豆瓣",another)==null,"a conflicting film cannot reuse an old score");
            another=Data.Copy(item);
            another.Douban="https://movie.douban.com/subject/135791/";
            Require(!Catalog.SameSnapshotIdentity(item,another) && !Catalog.ChartLink(item,another),"a shared key cannot override conflicting subject links");
            var undated=Data.Copy(item);
            undated.SourceDay=null;
            Require(Catalog.CommunityScore(undated)==null && Catalog.CommunityScore(item)?.Votes==1,"preserve one vote and do not redate an old score");
            var uri=new Uri("https://neodb.social/api/catalog/search?query=fixture");
            var bytes=new byte[]{123,125};
            using(var response=new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK))
            {
                response.Headers.CacheControl=new System.Net.Http.Headers.CacheControlHeaderValue{NoStore=true};
                SourceTraffic.Store(uri,response,bytes);
                Require(SourceTraffic.Read(uri,8)==null,"no-store catalog responses are not retained");
                response.Headers.CacheControl.NoStore=false;
                SourceTraffic.Store(uri,response,bytes);
                Require(SourceTraffic.Read(uri,8)?.Length==2 && SourceTraffic.Read(uri,1)==null,"short-term catalog cache honors caller limits");
                SourceTraffic.Clear();
            }
            SourceTraffic.ConnectionError("query.wikidata.org",
                new System.Net.Http.HttpRequestException("user-private-value",
                    new System.Net.WebException("user-private-query",System.Net.WebExceptionStatus.NameResolutionFailure)));
            var summary=SourceTraffic.LastResult("query.wikidata.org");
            Require(summary.Contains("域名解析失败") && !summary.Contains("user-private"),
                "connection status reports only the failure category");
            using(var response=new System.Net.Http.HttpResponseMessage((System.Net.HttpStatusCode)429))
            {
                response.Headers.RetryAfter=new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(30));
                SourceTraffic.Observe(new Uri("https://example.org/quota"),response);
                bool paused=false;
                try{SourceTraffic.Check("example.org");} catch(Catalog.AccessRestrictedException){paused=true;}
                Require(paused && SourceTraffic.Notice("neodb.social")==null,"Retry-After pauses the affected host only");
            }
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
            var books=data.Works.Where(w=>w.Kind=="书籍").Take(10).ToArray();
            data.NineBoards["书籍"]=books.Take(9).Select(w=>w.Id).ToList();
            Click("构成我的九部");
            Layout(1200);
            Button Cell(int number) => Elements<Button>(root).Single(b=>AutomationProperties.GetAutomationId(b)=="NineCell"+number);
            bool Shows(int number,Work work) => AutomationProperties.GetName(Cell(number)).Contains("《"+work.Title+"》");
            Require(Enumerable.Range(1,9).All(i=>Cell(i).IsEnabled && Shows(i,books[i-1])),"九个格子按已有顺序显示并可直接点选");
            Elements<TextBox>(root).Single(t=>AutomationProperties.GetName(t)=="搜索入选作品").Text=books[9].Title;
            Layout(765);
            Click("替换为《"+books[9].Title+"》");
            Layout(765);
            Require(Shows(4,books[3]) && !System.IO.File.Exists(path),"选满后等待指定格子，不提前写入");
            Click("取消替换");
            Layout(765);
            Require(Shows(4,books[3]) && !System.IO.File.Exists(path),"取消替换时保留原有九格");
            Click("替换为《"+books[9].Title+"》");
            Layout(765);
            Cell(4).RaiseEvent(new RoutedEventArgs(Button.ClickEvent,Cell(4)));
            Layout(765);
            Require(Shows(4,books[9]) && Data.Read(path).NineBoards["书籍"].SequenceEqual(
                books.Take(9).Select((w,i)=>i==3 ? books[9].Id : w.Id)),"替换仅写入目标位置，其他作品顺序不变");
            Click("撤销");
            Layout(1200);
            Require(Shows(4,books[3]) && Data.Read(path).NineBoards["书籍"].SequenceEqual(data.NineBoards["书籍"]),
                "撤销后恢复原有九格并保存");
            desk.Close();
            UI.Resources(app,true);
            Require(UI.NightArt.Value.IsFrozen && UI.NightArt.Value.ImageSource.Width>0, "offline night illustration");
            app.Shutdown();
        }
        [STAThread] static void Main(string[] args) {
            CheckNineModel();
            if (args.Contains("--nine-model")) return;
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
            CheckSearchAndCredits();
            CheckSourceContinuity();
            CheckLibraryViews();
        }
    }
}
