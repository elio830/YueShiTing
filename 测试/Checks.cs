using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Journal {
    static partial class Catalog
    {
        internal static void CheckCreditLoading(Action<bool,string> check)
        {
            var people=DirectoryPeople().ToArray();
            var before=people.Select(h=>h.Info).ToArray();
            check(people.Length>0 && people.All(h=>Data.Filled(h.Info)) &&
                creatorAliases.Value.Count>0 && !international.IsValueCreated,
                "作品库检索能读取创作者别名和代表作，无需先展开全部内置作品");
            var all=international.Value;
            check(people.SequenceEqual(all.Keys) && before.SequenceEqual(people.Select(h=>h.Info)) &&
                all.Any(pair=>pair.Value.Count>1 && pair.Key.Info.Contains("离线署名 ")) &&
                all.Where(pair=>pair.Key.Info.Contains("离线署名 ")).All(pair=>
                    pair.Key.Info.EndsWith("离线署名 "+pair.Value.Count+" 条 · "+
                    string.Join("、",pair.Value.Take(2).Select(p=>"《"+First(p.Local,p.Title)+"》")),StringComparison.Ordinal)),
                "按需展开作品后人物身份、离线署名数和代表作保持一致");
        }
    }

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
        static void CheckLibraryView(Action<bool,string> check)
        {
            var a=new Work{Kind="书籍",Form="随笔",Title="离线海岸",Creator="测试署名",Date="某个暑假",Score=8m,
                Experiences=new List<Experience>{new Experience{Notes="旧时木桥",Attachments=new List<JournalAttachment>{
                    new JournalAttachment{Name="票根.jpg",Caption="窗台黄昏",GroupCaption="旅行图集"}}}}};
            var b=new Work{Kind="影视",Form="动画",Title="回声",Date="",Score=8m};
            var c=new Work{Kind="音乐",Form="音乐专辑",Title="回声",Date=""};
            var lib=new Library{Works=new List<Work>{a,b,c}};
            var view=new LibraryView(lib);
            check(view.Find(null,"",0,WorkTypes.All).SequenceEqual(new[]{c,b,a}) &&
                view.Find(null,"",1,WorkTypes.All).SequenceEqual(new[]{b,a,c}) &&
                view.Find(null,"",2,WorkTypes.All).Where(w=>w.Title=="回声").SequenceEqual(new[]{c,b}),
                "按时间、评分、名称排序时，旧记录和同名作品的次序稳定");
            check(view.Find("书籍","海岸 木橋 黄昏",0,"散文 / 随笔").Single()==a &&
                view.Find(null,"旅行图集",1,WorkTypes.All).Single()==a &&
                view.Find(null,"回声",0,"动漫").Single()==b && !view.Find("音乐","海岸",2,WorkTypes.All).Any(),
                "历史体验、附件说明、繁简转换与旧细分类可组合搜索");
            bool cancelled=false;
            try {view.Find(null,"替换",0,WorkTypes.All,new System.Threading.CancellationToken(true));}
            catch(OperationCanceledException){cancelled=true;}
            var next=lib.Next();
            next.Works[0]=new Work{Id=a.Id,Title="新标题",Kind=a.Kind,Date=""};
            check(cancelled && !new LibraryView(next).Find(null,"旅行图集",0,WorkTypes.All).Any() &&
                view.Find(null,"旧时木桥",0,WorkTypes.All).Single()==a,"取消搜索或替换同ID作品不串用旧结果");
            var item=new MatchItem{Aliases=new[]{"原别名"},SearchAliases=new[]{"临时检索词"},
                ImdbChoices=new[]{"临时候选"},Publisher="示例出版",Translator="测试译者"};
            var copy=Catalog.LibraryItemCopy(item);
            item.Aliases[0]="变更";
            check(copy.Aliases.Single()=="原别名" && copy.Translator==item.Translator && copy.Publisher==item.Publisher &&
                copy.SearchAliases==null && copy.ImdbChoices==null,"发现目录独立复制元数据并排除临时识别字段");
            int made=0;
            var rows=new HomeItems<Row>(5000,i=>{made++;return new Row(a);});
            var last=rows[4999];
            check(made==1 && rows[4999]==last && rows.IndexOf(last)==4999 && made==1,
                "虚拟列表访问尾部不会实例化中间作品，已显示的行可复用");
        }

        internal static void WaitForLibrary(FrameworkElement root, Func<bool> ready)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!ready())
            {
                if (watch.Elapsed.TotalSeconds > 12)
                    throw new TimeoutException("等待本地检索显示结果超时");
                var frame = new System.Windows.Threading.DispatcherFrame();
                var tick = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.ApplicationIdle)
                    {Interval = TimeSpan.FromMilliseconds(10)};
                tick.Tick += (s,e) => {tick.Stop(); frame.Continue = false;};
                tick.Start();
                System.Windows.Threading.Dispatcher.PushFrame(frame);
                root.UpdateLayout();
            }
        }

        static void CheckEditionPaths()
        {
            var hint=new MatchItem{Kind="书籍",Name="水边",Year="1982",Who="南竹"};
            var neo=Catalog.FromNeo(Catalog.Parse(@"{'type':'Edition','url':'/book/abcdefghijklmnop','title':'水边',
                'parent_uuid':'abcdefghijklmnqr','author':['南竹'],'pub_year':2018,'isbn':'9787020125562',
                'pub_house':'城南出版社','cover_image_url':'https://neodb.social/m/book/abc.jpg',
                'external_resources':[{'url':'https://book.douban.com/subject/7138103/'}]}".Replace('\'','"')));
            Require(neo!=null && neo.NeoWork=="abcdefghijklmnqr" && Catalog.LibraryItemCopy(neo).NeoWork==neo.NeoWork &&
                Catalog.EditionCandidate(neo) && Catalog.EditionSource(neo)=="NeoDB" && Catalog.NeoBookImage(neo) &&
                Catalog.DoubanBook(neo),"书籍保留原目录的同作编号、来源及封面，即使附有跨站编号");
            var other=Data.Copy(neo);
            other.Key="/book/aaaaaaaaaaaaaaaa";other.Who="北川";other.Year="1982";other.NeoWork="qqqqqqqqqqqqqqqq";
            other.CommunityVotes=10000;other.Douban=null;other.Isbn=null;
            var same=Data.Copy(neo);
            same.Key="/book/bbbbbbbbbbbbbbbb";same.Year="1982";same.Isbn=null;same.Douban=null;
            var rows=new List<MatchItem>{other,neo,same};
            Require(Catalog.FamilySeed(rows,"水边",hint)?.Who=="南竹" &&
                Catalog.OrderEditions(rows,"水边",null,hint).SequenceEqual(new[]{same,neo,other}),
                "优先原作者和榜上年份，同名其他作者即使更热门也不抢位");
            Require(Catalog.OrderEditions(rows,"水边","2018",hint).First()==neo &&
                Catalog.OrderEditions(rows,"水边",null,neo).First()==neo,"显式年份和已选版本优先");
            var dup=Data.Copy(neo);dup.Publisher="旧缓存";dup.Pic=null;
            var kept=Catalog.KeepEditionChoices(new List<MatchItem>{neo},new[]{dup,other,same,same});
            Require(kept.SequenceEqual(new[]{neo,other,same}) && kept[0].Publisher=="城南出版社" &&
                Catalog.KeepEditionChoices(new List<MatchItem>(),rows).Count==3,"目录返回不完整时补齐缓存，不用旧记录覆盖同条新信息");
            var work=new MatchItem{Kind="书籍",Name="水边",Key="/ol/OL552W",Ol="OL552W",Who="南竹、东石"};
            var wrong=Data.Copy(work);wrong.Who="北川";wrong.Ol="OL553W";wrong.Key="/ol/OL553W";
            var part=Data.Copy(work);part.Name="水边外传";part.Ol="OL554W";part.Key="/ol/OL554W";
            var books=new[]{part,wrong,work,work};
            Require(Catalog.OpenEditionSeeds(books,hint,"水边").SequenceEqual(new[]{work}) &&
                !Catalog.OpenEditionSeeds(books,hint,"9787020002207").Any() &&
                !Catalog.OpenEditionSeeds(books,null,"水边").Any(),"只补查同名同作者的原作，ISBN 搜索与普通检索不额外展开");
            var merged=Catalog.Parse(@"{'key':'/works/OL552W','type':{'key':'/type/redirect'},
                'location':'/works/OL566W'}".Replace('\'','"'));
            Require(Catalog.OpenWorkRedirect(merged,"OL552W")=="OL566W" &&
                Catalog.OpenWorkRedirect(merged,"OL553W")==null,"仅跟随对应原作的正式合并编号");
            foreach(var invalid in new[]{"/works/OL552W","https://example.org/works/OL566W","/books/OL566M",
                "/works/OL566W/other","/works/OL566W?x=1","/works/OL566W\n"}){
                merged["location"]=invalid;
                Require(Catalog.OpenWorkRedirect(merged,"OL552W")==null,"忽略非原作、外链和循环合并记录");
            }
            merged["location"]="/works/OL566W";merged.Remove("type");
            Require(Catalog.OpenWorkRedirect(merged,"OL552W")==null &&
                !Catalog.EditionFailure(new InvalidOperationException("内部异常内容")).Contains("内部异常"),
                "排除无合并标记的记录，版本页异常信息不泄露内部细节");
            var root=Data.Copy(work);root.Key="/ol/OL555W";root.Ol="OL555W";root.Year="1920";
            work.Year="2011";
            Require(Catalog.OpenEditionSeeds(new[]{work,root},hint,"水边").First()==root &&
                Catalog.OpenEditionSeeds(new[]{root},work,"水边").First()==work,
                "同名同作者优先补查原作，明确指定的原作仍然在前");
            var raw=Catalog.Parse(@"{'key':'/books/OL871M','works':[{'key':'/works/OL552W'}],'title':'水边',
                'isbn_13':['9787020002207'],'publish_date':'1982','publishers':['星辰社'],'covers':[310]}".Replace('\'','"'));
            var edition=Catalog.Edition(raw,work);
            Require(Catalog.OpenEdition(edition) && Catalog.EditionCandidate(edition) &&
                Catalog.EditionSource(edition)=="Open Library" && !Catalog.HasOpenWork(edition) &&
                Catalog.Edition(raw,wrong)==null && Catalog.Edition(raw,work,"9787020125562")==null,
                "出版版本不能跨原作或 ISBN 混入，也不会循环展开展示");
            var another=Data.Copy(edition);another.Key="/edition/OL872M";
            Require(!Catalog.SameBookEdition(edition,another) && Catalog.SameBookEdition(edition,Data.Copy(edition)) &&
                Catalog.RelatedBook(edition,another),"同原作同号的不同出版页仍保留各自版次");
            Require(Catalog.RelatedBook(hint,neo) && !Catalog.RelatedBook(hint,other) &&
                !Catalog.RelatedBook(hint,part) && Catalog.RelatedBook(neo,same),"输入 ISBN 换版时核对原书，区分同名异书和不同作品");
            Require(Catalog.QueryIsbn("ISBN 7-02-000220-X")=="9787020002207" &&
                Catalog.QueryIsbn("978-7-02-000220-7")=="9787020002207" && Catalog.QueryIsbn("9787020002209")==null,
                "ISBN-10 和 ISBN-13 可带连字符，校验位错误不外查");
        }

        static void CheckScoreSlices()
        {
            Work Item(string role, string name, decimal? score, int id, decimal? community = null)
            {
                var w = new Work { Kind = role, Date = "2025-07-15", Title = "样书" + id, Creator = name, Score = score };
                if (community.HasValue)
                {
                    var source = role == "书籍" ? "book" : "movie";
                    var subject = "https://" + source + ".douban.com/subject/" + id + "/";
                    w.External = new Snapshot { Item = new MatchItem { Key = "/douban/" + source + "/" + id,
                        Douban = subject, Kind = role, Name = w.Title, Form = role == "书籍" ? "书籍" : "电影" },
                        Scores = new List<Rating> { new Rating { Site="豆瓣", Url=subject, Scale=10,
                            Value=community.Value, Votes=20, Date="2025-01-01" } } };
                }
                return w;
            }
            var book = Item("书籍", "海棠", 9, 7102101, 8);
            book.Experiences = new List<Experience>();
            book.Experiences.Add(new Experience { Score = 1m, Date = "2024-04-01" });
            book.Experiences.Add(new Experience { Score = 0m, Date = "2025-05-01" });
            var entries = TrailEntry.Read(new[] { book, Item("书籍", "海棠", 7, 7102102),
                Item("书籍", "林间", 9.8m, 7102103), Item("书籍", "风铃", 8m, 7102104),
                Item("书籍", "潮汐", 0, 7102105), Item("书籍", "无分", null, 7102106),
                Item("书籍", "溪流", 7.9m, 7102107), Item("影视", "Charles Chaplin", 5m, 7102108, 8),
                Item("音乐", "Coldplay", null, 7102109) });
            var s = new TrailSummary(entries, true, 2025, null);
            var books = s.ScoresFor("书籍");
            Require(books.Rated == 7 && books.Count == 8 && books.Median == 7.9m && books.RatedWorks == 6 &&
                books.Points[0] == 2 && books.Bands[4] == 3 && books.Average == 41.7m / 7 &&
                s.ScoresByKind.Sum(c => c.Rated) == s.Rated && s.ScoresFor("音乐").Average == null,
                "分项保留年内历次打分，零分、未打分和跨年复读互不混用");
            Require(s.Comparisons.Single().MeanDifference == -1 && books.Comparisons.Single().MeanDifference == 1 &&
                s.ScoresFor("影视").Comparisons.Single().MeanDifference == -3 && !s.ScoresFor("音乐").Comparisons.Any() &&
                TrailFilter.Compare("豆瓣","书籍").Apply(s).Single().Score == 9 &&
                TrailFilter.Compare("豆瓣","影视").Apply(s).Single().Score == 5,
                "同一平台在不同类别独立算分差，分项明细每部作品取最后一次打分");
            Require(TrailFilter.Band(4,"书籍").Apply(s).Length == 3 &&
                TrailFilter.Point(5,"影视").Apply(s).Length == 1 && TrailFilter.Point(5,"书籍").Apply(s).Length == 0 &&
                TrailFilter.Unrated("音乐").Apply(s).Single().Kind == "音乐" &&
                TrailFilter.Unrated("书籍").Apply(s).Single().Kind == "书籍", "分数段、细分、未评分明细只显示所选类别");
            Require(s.Favorites("书籍",false).Select(x => x.Name).SequenceEqual(new[]{"海棠","林间"}) &&
                s.Favorites("书籍",true).Count() == 6 && s.Favorites("书籍",false).First().HighWorks == 1 &&
                !s.Favorites("影视",false).Any() && s.Favorites("影视",true).Single().Name == "查理·卓别林",
                "高分数相同看已评分作品数，零高分创作者可切换到接触量查看");
            var poster = YearPoster.Choices(s).Single(x => x.Creators);
            var named = System.Net.WebUtility.HtmlDecode(ReportDocument.Html(s,true));
            Require(poster.Rows[0].Name == "海棠" && poster.Rows[0].Caption == "1 部" && named.Contains("分项评分") &&
                named.Contains("海棠（1部高分，2部已评分）") && !named.Contains("8分及以上") &&
                !System.Net.WebUtility.HtmlDecode(ReportDocument.Html(s,false)).Contains("查理·卓别林"),
                "年报与海报共用高分作品数，默认汇总保持匿名");
            foreach (var kind in Data.Kinds)
            {
                var part = s.ScoresFor(kind);
                var whole = new TrailSummary(entries, true, 2025, kind);
                Require(part.Count == whole.Entries.Length && part.Average == whole.Average && part.Median == whole.Median &&
                    part.Bands.SequenceEqual(whole.Bands) && part.Points.SequenceEqual(whole.Points) && part.RatedWorks == whole.RatedWorks &&
                    part.Comparisons.Select(c => c.MeanDifference).SequenceEqual(whole.Comparisons.Select(c => c.MeanDifference)),
                    "局部评分卡和整页类别筛选一致 · " + kind);
            }
        }

        static void CheckHighCredits()
        {
            foreach (var kind in Data.Kinds)
            {
                int i=0;
                Work Item(string name,decimal? score,decimal? previous=null) => new Work {
                    Kind=kind, Creator=name, Title="样例"+(++i), Date="2026-02-05", Score=score,
                    Experiences=previous.HasValue ? new List<Experience>{new Experience{Score=previous,Date="2026-01-01"}} : null };
                var records=new[]{Item("甲",10m),Item("乙",8.6m),Item("乙",8.7m,9.9m),Item("丙",8.5m,10m),
                    Item("丁",8.4m),Item("戊",null),Item("己",null,8.6m),Item("己",0m,10m)};
                var view=new TrailSummary(TrailEntry.Read(records),true,2026,kind);
                var top=view.Favorites(kind,false).ToArray();
                Require(top.Select(g=>g.Name).SequenceEqual(new[]{"乙","己","甲"}) && top[0].HighWorks==2 &&
                    top[1].HighWorks==1 && top[1].RatedWorks==2 && view.HighWorks==4,
                    kind+"高分按部数排名，严格排除8.5，重评与未打分的复读分别处理");
                var high=TrailFilter.Credits(kind,"乙");
                Require(high.Apply(view).Length==3 && high.Apply(view,true).Length==2 &&
                    high.Apply(view,true).All(x=>x.Score>8.5m && x.Score<9m) &&
                    TrailFilter.Credits(kind,"己").Apply(view,true).Single().Score==8.6m &&
                    !TrailFilter.Credits(kind,"丙").Apply(view,true).Any() && view.Favorites(kind,true).Count()==6,
                    kind+"明细精确回查年内每部最后一次评分，接触数量保留全部创作者");
                var named=System.Net.WebUtility.HtmlDecode(ReportDocument.Html(view,true));
                var share=YearPoster.Choices(view).Single(x=>x.Creators);
                Require(share.Detail.Contains("超过8.5分") && share.Rows.First().Caption=="2 部" &&
                    share.Rows.Select(x=>x.Name).SequenceEqual(top.Select(g=>g.Name)) &&
                    named.Contains("乙（2部高分，2部已评分）") && !named.Contains("丙（") && !named.Contains("按作品均分"),
                    kind+"年报和海报的门槛、排序与榜单一致");
                var low=new TrailSummary(TrailEntry.Read(new[]{Item("边界",8.5m),Item("未评分",null)}),true,2026,kind);
                Require(!low.Favorites(kind,false).Any() && low.Favorites(kind,true).Count()==2 &&
                    YearPoster.Choices(low).All(x=>!x.Creators),kind+"零高分时不生成空白创作者海报");
            }
            var repeated=new Work{Title="跨年",Kind="书籍",Creator="样例作家",Date="2026-04-01",Score=8.5m,
                Experiences=new List<Experience>{new Experience{Date="2025-04-01",Score=9.0m}}};
            var dates=TrailEntry.Read(new[]{repeated});
            Require(new TrailSummary(dates,true,2025,null).HighWorks==1 &&
                new TrailSummary(dates,true,2026,null).HighWorks==0 &&
                new TrailSummary(dates,true,0,null).Creators.Single().HighWorks==0,
                "同一作品按当前时段取最后一次打分，年份之间不串分");
        }

        static void CheckCreditSources()
        {
            const string author="奥斯卡·王尔德", by="王尔德 著 【英】查尔斯·罗宾逊 等绘", pair=author+" & Jin Bo";
            var person=Catalog.KnownCreator("王尔德","书籍");
            CreatorCredit[] Read(string raw) => Catalog.Byline(raw,"书籍").ToArray();
            var names=new[]{author,"王尔德","王爾德","Oscar Wilde","[英] 王尔德 著",by,"奥斯卡·王尔德（Oscar Wilde）"};
            Require(person?.Id=="Q30875" && names.All(n=>Read(n).Single().Person==person &&
                Catalog.MatchesCreator(person,n) && Catalog.CreditHeading(n,"书籍")==author),
                "简称、繁体、英文、国籍和附绘者署名指向同一位作家");
            Require(Read(pair).Select(x=>x.Heading).SequenceEqual(new[]{author,"Jin Bo"}) &&
                Read("王尔德＆Jin Bo").Length==2 && Read("王尔德、[英] 王尔德 译").Length==1 &&
                Catalog.CreditHeading(pair,"书籍")==author+"、Jin Bo","书籍合作者各自保留，译者不冒充作者");
            Require(Catalog.Byline("Simon & Garfunkel","音乐").Count()==1 && Catalog.Byline("AC/DC","音乐").Count()==1 &&
                Read("Wilde, Oscar").Length==1 && Read("张译").Single().Heading=="张译",
                "乐队、姓在前的名字和姓名中的译字不误拆");
            var other=new CreatorHit{Kind="书籍",Name=author,Original="Oscar Wilde",Id="Q999999998"};
            Require(!Catalog.SamePerson(person,other) && !Catalog.MatchesCreator(other,"王尔德") &&
                !Catalog.CreditMatches(other,by) && Catalog.CreditMatches(person,pair),
                "其他编号的同名人物不接收仅凭署名找到的书目");
            Require(new[]{"王尔德 译","译者：王尔德","[绘] 王尔德","王尔德 编著","王尔德 插画","查尔斯·罗宾逊 著 王尔德 绘"}.All(
                n=>!Catalog.MatchesCreator(person,n) && !Catalog.CreditMatches(person,n)) &&
                Catalog.LookupNames("王尔德 译","书籍").Length==0,"补查和本地检索均跳过明确标注的译、编、绘者");
            Require(Catalog.LookupNames(by,"书籍").Contains(Catalog.PersonKey("Oscar Wilde")) &&
                !Catalog.LookupNames(by,"书籍").Contains(Catalog.PersonKey("查尔斯·罗宾逊")) &&
                Read("王尔德（Gustave Flaubert）").Single().Person==null,"跨语言补查按作者匹配，冲突的中英文不认定为一人");
            var w=new Work{Kind="书籍",Title="示例",Creator="  ",Discovered=new Pick{By=" ",Item=new MatchItem{Who=" "}},
                External=new Snapshot{Item=new MatchItem{Who=by}},Score=9m,Date="2026-04-01"};
            Require(Catalog.WrittenCredit(w)==by && new TrailSummary(TrailEntry.Read(new[]{w}),true,2026,null)
                .Creators.Single().Name==author,"空书目字段继续查保存的平台作者，检索与足迹使用相同来源");
            w.Discovered.Item.Who="福楼拜"; w.Discovered.By="王尔德"; w.Creator="自填作者";
            Require(Catalog.WrittenCredit(w)=="自填作者" && new TrailSummary(TrailEntry.Read(new[]{w}),true,2026,null)
                .Creators.Single().Name=="自填作者" && w.External.Item.Who==by,"手填优先且保留平台原文");
            var prior=person.DirectCredits;
            var book=new Pick{Kind="书籍",Title="书目甲",By=by};
            var hint=new CreatorHit{Kind="书籍",Name=author,Id="NB"+new string('A',24),ByTitle=true,
                DirectCredits=new List<Pick>{book,book}};
            List<CreatorHit> Cards(params CreatorHit[] hits) => Catalog.MarkNamesakes(hits.ToList());
            var card=Cards(hint,person).Single();
            Require(card.Id==person.Id && !card.Ambiguous && !Catalog.SamePerson(hint,person) &&
                card.SignedBooks?.Single().Title==book.Title && person.SignedBooks==null &&
                person.DirectCredits==prior && Data.Copy(card).SignedBooks==null,
                "仅有书目署名的在线候选并入唯一作者卡，去重且不写入编号缓存");
            Require(Cards(person,hint,other).Count==3 && Cards(other,person).All(h=>h.Ambiguous) &&
                Cards(other,hint).Count==2 && Cards(hint).Count==1,"多个真实编号或缺少可靠对应时保持独立候选");
            hint.DirectCredits.Add(new Pick{Kind="书籍",Title="书目乙",By="王尔德 译"});
            Require(Cards(person,hint).Count==2,"候选中有不匹配署名时不整批并入");
            var collab=new Work{Kind="书籍",Title="合著",Creator=pair+"、Oscar Wilde",Score=8.6m,Date="2026-04-01"};
            var authors=new TrailSummary(TrailEntry.Read(new[]{collab}),true,2026,null);
            Require(authors.Creators.Length==2 && authors.Creators.All(g=>g.HighWorks==1) &&
                authors.HighWorks==1 && collab.Creator==pair+"、Oscar Wilde","高分合著各记一次，重复署名不重复计数");
        }

        static void CheckBookSignatures()
        {
            const string full="费奥多尔·陀思妥耶夫斯基", shortName="陀思妥耶夫斯基", tagged="(俄罗斯) "+shortName;
            string Label(string by) => Catalog.CreditHeading(by,"书籍");
            var books=new[]{6m,9m,8m,9.5m,8m}.Select((score,i)=>new Work {
                Kind="书籍", Title="测试书目"+i, Creator=i==0?tagged:full, Score=score, Date="2026-02-03" }).ToArray();
            var entries=TrailEntry.Read(books);
            var year=new TrailSummary(entries,true,2026,"书籍");
            var author=year.Favorites("书籍",false).Single();
            Require(year.Creators.Length==1 && author.Name==full && author.Works==5 &&
                author.RatedWorks==5 && author.HighWorks==2 && author.Spellings.Length==2,
                "带国籍的出版简称与全名按作品合并统计高分数");
            Require(TrailFilter.Credits("书籍",full).Apply(year).Length==5 && books.All(w=>year.CreatorCaption(w)==full),
                "统一后的作者名可回查所有原始作品");
            var split=new TrailSummary(entries,true,2026,"书籍",joinCredits:false);
            Require(split.Creators.Length==2 && split.Creators.Single(g=>g.Name==tagged).Works==1 &&
                split.Creators.Single(g=>g.Name==full).Works==4 && split.CreatorCaption(books[0])==tagged &&
                books[0].Creator==tagged && split.Average==year.Average, "关闭合并后按原署名分别统计，记录保持原样");
            var report=System.Net.WebUtility.HtmlDecode(ReportDocument.Html(year,true));
            var poster=YearPoster.Choices(year).Single(g=>g.Creators).Rows.Single();
            Require(report.Contains(full+"（2部高分，5部已评分）") && !report.Contains(tagged) &&
                poster.Name==full && poster.Caption=="2 部" && !System.Net.WebUtility.HtmlDecode(ReportDocument.Html(year,false)).Contains(full),
                "具名年报和海报同用合并后的高分数，仅统计报告不显示作者");
            var variants=new[]{shortName,"（俄罗斯）"+shortName,"[俄] "+shortName,"陀思妥也夫斯基","陀思陀耶夫斯基",
                "陀斯妥耶夫斯基","费奥多尔·米哈伊洛维奇·陀思妥耶夫斯基",shortName+"（Fyodor Dostoevsky）"};
            Require(variants.All(n=>Label(n)==full), "核对过的作家简称、异体译名、完整姓名与双语署名归到同一人");
            var marked=new[]{tagged+" 著",shortName+"著",shortName+"（著）","[俄] "+shortName+" 原著",shortName+" 著者"};
            var index=new CandidateIndex<Work>();
            Require(marked.All(n=>Label(n)==full && index.Matches(new SearchText(full),new Work{Kind="书籍",Title="测试书",Creator=n})),
                "署名末尾带著作标记时，足迹和按作者搜索均能找回作品");
            const string borges="豪尔赫·路易斯·博尔赫斯";
            Require(Label("[阿根廷] 豪·路·博尔赫斯")==borges && Label("博尔赫斯")==borges && Label("Jorge Luis Borges")==borges,
                "带国籍的名字缩写和常用出版简称可从目录核对全名");
            var separate=new[]{"托尔斯泰","陀翁","Dostoevsky","小"+shortName,shortName+" 译",shortName+" 编著",
                "[译] "+shortName,"〔编〕"+shortName,shortName+"（William Faulkner）","未登记作家 著"};
            Require(separate.All(n=>Label(n)==n) && Catalog.CreditHeading(tagged,"影视")==tagged &&
                Catalog.CreditHeading(tagged,"音乐")==tagged, "保留未核对的姓氏、昵称、译编署名、冲突姓名和其他类别原文");
            var shared=new Work{Kind="书籍",Title="合著样例",Creator=tagged+"、"+full+"、刘慈欣",Score=8m,Date="2026-02-03"};
            var coauthors=new TrailSummary(TrailEntry.Read(new[]{shared}),true,2026,"书籍");
            Require(coauthors.Creators.Length==2 && coauthors.Creators.Single(g=>g.Name==full).Rows.Length==1 &&
                coauthors.CreatorCaption(shared)==full+"、刘慈欣", "同书多个写法只计一次，另一位合作者单独计算");
        }

        static void CheckCreatorLabels()
        {
            Work Entry(string kind,string creator,decimal score=9m) => new Work {
                Kind=kind,Creator=creator,Title="样例"+score,Score=score,Date="2026-02-03" };
            var sample=new[]{
                Entry("书籍","William Faulkner"),Entry("书籍","Virginia Woolf",8.8m),
                Entry("书籍","Fyodor Dostoyevsky",8.7m),Entry("影视","Denis Villeneuve"),
                Entry("影视","Quentin Tarantino",8.8m),Entry("影视","Akira Kurosawa",8.7m),
                Entry("音乐","平克·弗洛伊德"),Entry("音乐","披头士乐队",8.8m),Entry("音乐","酷玩乐队",8.7m)
            };
            var entries=TrailEntry.Read(sample);
            var year=new TrailSummary(entries,true,2026,null);
            string[] Favorite(string kind) => year.Favorites(kind,false).Select(x=>x.Name).ToArray();
            Require(Favorite("书籍").SequenceEqual(new[]{"威廉·福克纳","弗吉尼亚·伍尔夫","费奥多尔·陀思妥耶夫斯基"}) &&
                Favorite("影视").SequenceEqual(new[]{"丹尼斯·维伦纽瓦","昆汀·塔伦蒂诺","黑泽明"}) &&
                Favorite("音乐").SequenceEqual(new[]{"Coldplay","Pink Floyd","The Beatles"}),
                "每位创作者只有一种原始署名时也按类别统一显示");
            var split=new TrailSummary(entries,true,2026,null,joinCredits:false);
            Require(split.Creators.Select(x=>x.Name).OrderBy(x=>x).SequenceEqual(sample.Select(w=>w.Creator).OrderBy(x=>x)) &&
                year.Creators.All(g=>g.Spellings.Single()==g.Rows.Single().Work.Creator) &&
                sample[0].Creator=="William Faulkner" && year.Average==split.Average,
                "原署名完整保留，切换显示不修改作品或评分");
            var named=System.Net.WebUtility.HtmlDecode(ReportDocument.Html(year,true));
            var stats=System.Net.WebUtility.HtmlDecode(ReportDocument.Html(year,false));
            Require(year.Creators.All(g=>named.Contains(g.Name) && !stats.Contains(g.Name)) &&
                !sample.Any(w=>named.Contains(w.Creator)) && YearPoster.Choices(year).Single(g=>g.Creators).Rows
                    .Select(r=>r.Name).SequenceEqual(new[]{"威廉·福克纳","丹尼斯·维伦纽瓦","Coldplay"}),
                "年报和海报共用榜单主名，仅统计导出不含姓名");
            string Label(string raw,string kind="音乐") => new TrailSummary(
                TrailEntry.Read(new[]{Entry(kind,raw)}),true,2026,kind).Creators.Single().Name;
            Require(Label("Eason Chan")=="陈奕迅" && Label("Jay Chou")=="周杰伦" &&
                Label("Faye Wong")=="王菲" && Label("Ryuichi Sakamoto")=="坂本龙一" &&
                Label("宇多田ヒカル")=="宇多田光" && Label("Sigur Rós")=="诗格洛丝" &&
                Label("Björk")=="比约克" && Label("Joe Hisaishi")=="久石让" && Label("IU")=="李知恩",
                "音乐人英文别名和罗马字转写不能代替非英文原名");
            Require(Label("Beyond")=="Beyond" && Label("AC/DC")=="AC/DC" && Label("泰勒·斯威夫特")=="Taylor Swift" &&
                Label("披头士")=="The Beatles" && Label("平克弗洛伊德")=="Pink Floyd" &&
                Label("比莉·艾利什")=="Billie Eilish" && Label("U2")=="U2",
                "英文艺名、乐队大小写、符号和数字保留原写法");
            Require(Label("【美】William Faulkner","书籍")=="威廉·福克纳" &&
                Label("丹尼斯·维伦纽瓦（Denis Villeneuve）","影视")=="丹尼斯·维伦纽瓦" &&
                Label("Fyodor Dostoevsky","书籍")=="费奥多尔·陀思妥耶夫斯基" &&
                Label("黑澤明","影视")=="黑泽明" && Label("村上春樹","书籍")=="村上春树",
                "带国别、繁简、完整的双语署名和可靠的全名异写");
            Require(Label("略萨","书籍")=="略萨" && Label("Dostoevsky","书籍")=="Dostoevsky" &&
                Label("E神")=="E神" && Label("Denis Villeneuve","书籍")=="Denis Villeneuve" &&
                Label("Coldplay（披头士乐队）")=="Coldplay（披头士乐队）" &&
                Label("Nova of the Quiet Sky")=="Nova of the Quiet Sky",
                "短称、不同类别、冲突署名或未知创作者不猜测身份");
            Require(Label("甲壳虫乐队")=="The Beatles" && Label("披頭四樂隊")=="The Beatles" &&
                Label("酷玩乐团")=="Coldplay" && Label("无线电头")=="Radiohead" &&
                Label("Adonis","书籍")=="阿多尼斯" && Label("Ye Si","书籍")=="也斯" &&
                Label("霉霉")=="霉霉" && Label("爵士信使乐团")=="爵士信使乐团",
                "完整译名可以统一，昵称和合作乐团不自动并给个人");
            var jane=new TrailSummary(TrailEntry.Read(new[]{"Jane Austen","简·奥斯汀","简·奥斯丁","简奥斯丁"}
                .Select(n=>Entry("书籍",n))),true,2026,"书籍");
            Require(jane.Creators.Single().Name=="简·奥斯汀" && jane.Creators.Single().Works==4 &&
                jane.Creators.Single().Spellings.Length==4, "新旧译名、原名和省略间隔号的写法归入相同的作家");
            Require(Label("Лев Толстой","书籍")=="列夫·托尔斯泰" && Label("Cixin Liu","书籍")=="刘慈欣" &&
                Label("Федор Достоевский","书籍")=="费奥多尔·陀思妥耶夫斯基",
                "俄文原名和国际出版署名显示中文名");
            // An extra local index can supply an alternate primary name. Compare
            // against the shared headers, not just the names on the merged hit.
            using (var reader = new System.IO.StreamReader(typeof(Catalog).Assembly.GetManifestResourceStream("PersonCredits")))
            {
                var consistent=true;
                string line;
                while ((line=reader.ReadLine())!=null)
                {
                    if (!line.StartsWith("@\t", StringComparison.Ordinal)) continue;
                    var cells=line.Split('\t');
                    var preferred=cells.ElementAtOrDefault(8)=="en"?cells[4]:cells[3];
                    var variants=(cells.ElementAtOrDefault(9)??"").Split('|');
                    if (new[]{cells[3],cells[4]}.Concat(variants).Where(Data.Filled)
                        .Any(n=>Catalog.CreditHeading(n,cells[2])!=preferred)){consistent=false;break;}
                }
                Require(consistent, "附加索引不得改变共用目录中主名、原名或完整译名的显示结果");
            }
            var directory=Catalog.DirectoryPeople().ToArray();
            Require(directory.All(h=>(h.Kind=="音乐" || ChineseTitles.Chinese(Catalog.CreatorLabel(h))) &&
                (h.FullNameAliases==null || h.FullNameAliases.All(n=>h.Aliases.Contains(n))) &&
                new[]{h.Name,h.Original}.Where(Data.Filled).All(n=>Catalog.CreditHeading(n,h.Kind)==Catalog.CreatorLabel(h))),
                "内置作家和导演均有中文主名，每条首选署名可从原名和本名稳定取得");
            var filter = new CandidateIndex<Work>();
            Require(year.Creators.All(g => filter.Matches(new SearchText(g.Name), g.Rows.Single().Work) &&
                filter.Matches(new SearchText(g.Spellings.Single()), g.Rows.Single().Work)) &&
                !filter.Matches(new SearchText("威廉·福克纳"), sample[1]) &&
                !filter.Matches(new SearchText("丹尼斯·维伦纽瓦"), Entry("书籍","Denis Villeneuve")),
                "足迹明细能按榜单主名和原署名单独查找，跨类别或不同人物不误命中");
            Require(Label("Russo brothers","影视")=="罗素兄弟" &&
                Label("Joe Russo","影视")=="乔·罗素" && Label("Anthony Russo","影视")=="安东尼·罗素" &&
                Catalog.KnownCreator("罗素兄弟","影视")==null,
                "组合独立署名与两位成员分开，歧义查询仍须选择");
            var pair=new TrailSummary(TrailEntry.Read(new[]{
                Entry("音乐","Pink Floyd、平克·弗洛伊德 / The Beatles"),Entry("音乐","平克弗洛伊德",7m),
                Entry("音乐","披头士乐队",8m)
            }),true,2026,null);
            var pink=pair.Creators.Single(g=>g.Name=="Pink Floyd");
            Require(pair.Creators.Length==2 && pink.Works==2 && pink.RatedWorks==2 && pink.HighWorks==1 &&
                pink.Spellings.Length==3 && TrailFilter.Credits("音乐","Pink Floyd").Apply(pair).Length==2 &&
                pair.Favorites("音乐",true).All(g=>g.Works==2),
                "双语同署去重，合作者分开，按显示名回查原记录");
        }

        static void CheckOrganization()
        {
            void Bad(Action action,string label)
            {
                try { action(); }
                catch(InvalidDataException) { Require(true,label);return; }
                throw new InvalidOperationException(label);
            }
            {
                var edition=Lens.ManualRecord("样书","https://book.douban.com/subject/1234567/?from=sample","作者","样例社","1997","9787020002207");
                Require(edition.Key=="/douban/book/1234567" && edition.Douban=="https://book.douban.com/subject/1234567/" &&
                    edition.Isbn=="9787020002207","手动关联图书保留版次和ISBN，移除链接跟踪参数");
                Bad(()=>Lens.ManualRecord("样书","https://example.org/subject/1234567/","","","",""),"拒绝错误的图书页域名");
                const string link="https://movie.douban.com/subject/1300056/";
                var film=new MatchItem { Kind="影视",Form="电影",Key="/movie/0NYpHcF5aLePO6mT9c7RR7",Name="四百击",Original="Les Quatre Cents Coups",Who="François Truffaut",Year="1959",Imdb="tt0053198",Douban=link,Wikidata="Q162331" };
                var stub=new MatchItem { Kind="影视",Form="影视",Key="/douban/movie/1300056",Name="四百击",Original="Les quatre cents coups",Year="1959",Douban=link };
                List<MatchItem> Resolve(params MatchItem[] input) { var items=input.ToList(); Catalog.CollapseFilmStubs(items); return items; }
                Require(Resolve(film,stub).Single()==film && Resolve(stub,film).Single()==film,"late duplicate film detail resolved in either order");
                stub.Year="2000";Require(Resolve(film,stub).Count==2,"different year preserved");
                stub.Year="1959";stub.Imdb="tt0123456";Require(Resolve(film,stub).Count==2,"conflicting film ID preserved");
                stub.Imdb=null;stub.Form="电视剧";Require(Resolve(film,stub).Count==2,"TV and film kept apart");
                stub.Form="影视";stub.Douban="https://movie.douban.com/subject/1300057/";stub.Key="/douban/movie/1300057";
                Require(Resolve(film,stub).Count==2,"similar title with a separate page stays visible");
            }
            var temp=AppDomain.CurrentDomain.BaseDirectory;
            var folder=Path.Combine(temp,"yst-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var file=Path.Combine(folder,"library.json");
                File.WriteAllText(file,"{\"Version\":1,\"Works\":[]}",new UTF8Encoding(false));
                var drafts=new EntryDraftStore(file,"new");
                var id=drafts.NewId();
                var doc=new EntryDocument{Title="虚构书名",Notes="unfinished notes",Media=new List<JournalAttachment>()};
                drafts.Write(id,doc);
                var restoredDraft=new EntryDraftStore(file,"new");
                Require(restoredDraft.Matches(id) && restoredDraft.Read(id).Notes==doc.Notes &&
                    !new EntryDraftStore(file,"edit").Matches(id),"未完成的录入可从同一入口重开，不覆盖已有记录");
                Require(!Encoding.UTF8.GetString(File.ReadAllBytes(Directory.GetFiles(drafts.Root,"*.ystdraft").Single())).Contains(doc.Notes),
                    "未完成的手记不保存为明文");
                drafts.Delete(id);
                Require(!drafts.List().Any(),"删除草稿不留下记录");
                if(Directory.Exists(drafts.Root))Directory.Delete(drafts.Root);
                var draftDir=Path.Combine(folder,"手记草稿");
                if(Directory.Exists(draftDir))Directory.Delete(draftDir);
                var l=Data.Read(file);
                Require(l.Shelves.Count==0 && l.Plans.Count==0,"旧版空库兼容");
                var a=new Work{Title="雾与路",Kind="书籍",Date="大二",Score=8.6m,Notes="不进入公开选集的私密文字",
                    Experiences=new List<Experience>{new Experience{Date="大一",Score=8.5m,Notes="旧手记"}}};
                var b=new Work{Title="另一册",Kind="书籍",Date="",Score=null};
                var pick=new Pick{Title="题名",Kind="影视",Imdb="tt1234567",Year="1959"};
                var similar=new Pick{Title="题名",Kind="影视",Imdb="tt7654321",Year="2019"};
                l.Works.AddRange(new[]{a,b});l.Wishes.AddRange(new[]{pick,similar});
                l.Plan(pick,true,"周六再看");
                Require(l.Plan(similar)==null && l.Plan(pick).First,"待体验标记不串同名重拍");
                var first=l.NewShelf("雨天读物");
                first.Entries.AddRange(new[]{b.Id,a.Id});
                Bad(()=>l.NewShelf("  雨天读物 "),"防止重复命名");
                Bad(()=>l.Plan(pick,true,new string('字',241)),"备注长度上限");
                l.NineBoards["书籍"]=new List<string>{b.Id,a.Id};
                l.NineCovers[a.Id]=new byte[]{7,2,1};
                var copy=l.Next();copy.Shelves[0].Entries.Clear();copy.RemoveWishes(x=>x==pick);
                Require(copy.Plans.Count==0 && l.Plans.Count==1 && l.Shelves[0].Entries.Count==2,"保存失败可保留原库和备注");
                Data.Write(file,l,true,true);
                var zip=Path.Combine(folder,"roll.ystbackup");
                JournalBackup.Export(zip,file,l);
                var check=JournalBackup.Read(zip);
                Require(check.Plan(check.Wishes[0])?.Reason=="周六再看" && check.Shelves[0].Entries.SequenceEqual(first.Entries),"选集与备注随备份往返");
                var item=RemovedWork.Capture(l,a.Id);
                var bin=new LocalTrash(file);
                string ticket=bin.Keep(item);
                Require(bin.Items().Single().Id==ticket,"回收记录落盘并重新校验");
                var encrypted=File.ReadAllBytes(Directory.GetFiles(file+".最近删除").Single());
                Require(!Encoding.UTF8.GetString(encrypted).Contains(a.Notes),"回收记录不留明文");
                var next=item.Without(l);
                Require(next.Works.Single().Id==b.Id && l.Works.Count==2 && next.NineBoards["书籍"].Count==1 && next.NineCovers.Count==0,"只移除目标记录和相关位置");
                var inserted=new Work{Title="删后新作品",Kind="书籍",Date=Data.Today};
                next.Works.Add(inserted);
                var restored=bin.Read(ticket).Restored(next,out var skipped);
                var w=restored.Works.First();
                Require(skipped==0 && w.Id==a.Id && w.Notes==a.Notes && w.Experiences.Single().Score==8.5m &&
                    restored.Works.Last().Id==inserted.Id && restored.Shelves.Single().Entries.Last()==a.Id &&
                    restored.NineBoards["书籍"].Last()==a.Id && restored.NineCovers[a.Id][0]==7,"逐条还原保留较新记录、历史和自定义封面");
                Bad(()=>item.Restored(restored,out _),"不能覆盖库内同一记录");
                next.NineBoards["书籍"].Insert(0,inserted.Id);
                next.Shelves.Clear();
                var changed=item.Restored(next,out skipped);
                Require(skipped==2 && changed.Shelves.Count==0 && changed.NineBoards["书籍"].First()==inserted.Id,"尊重删除后修改的九宫格和选集");
                Bad(()=>bin.Discard("../outside"),"拒绝异常回收路径");
                bin.Discard(ticket);
                Require(!bin.Items().Any(),"只清理选中的回收记录");
                var report=new SearchReport();
                report.Record("https://neodb.social/api/catalog/search?query=fixture",true,cached:true);
                Require(LookupSummary.Brief(report)=="复用缓存" && report.Responded=="","纯缓存不标联网");
                report.Record("https://neodb.social/api/catalog/search?query=fixture",true);
                report.Record("https://openlibrary.org/search.json?q=fixture",false,denied:true);
                Require(report.Responded=="NeoDB" && report.Reused=="" && report.Note.Contains("受限"),"实收响应单列并保留未成功来源");
                using(var gzip=new System.IO.Compression.GZipStream(
                    new MemoryStream(SharePackage.LibraryBytes(l)),System.IO.Compression.CompressionMode.Decompress))
                using(var text=new StreamReader(gzip))
                {
                    var json=text.ReadToEnd();
                    Require(!json.Contains("Plans") && !json.Contains("Shelves") && !json.Contains("周六再看") && !json.Contains(first.Name),"分享不带待体验和选集结构");
                }
                var picture=new byte[]{1,2,3,4,5};
                string mediaId=JournalMedia.Hash(new MemoryStream(picture))+".png";
                var clip=new JournalAttachment{Name="图.png",File=mediaId,Bytes=picture.Length};
                Directory.CreateDirectory(JournalMedia.Root(file));
                var stored=JournalMedia.Stored(file,clip);
                File.WriteAllBytes(stored,picture);
                a.Attachments=new List<JournalAttachment>{clip};
                a.Experiences[0].Attachments=new List<JournalAttachment>{clip};
                string mediaTicket=bin.Keep(RemovedWork.Capture(l,a.Id));
                var storedWork=bin.Read(mediaTicket);
                Require(!storedWork.MissingFiles(file).Any() && Experience.AllMedia(storedWork.Work).Count()==2,"跨次体验附件不丢失");
                File.WriteAllBytes(stored,new byte[]{1,2,3,4,7});
                var missingFiles=storedWork.MissingFiles(file);
                Require(missingFiles.Count==1,"同长但损坏的附件仍可识别");
                storedWork.SkipMissing(missingFiles);
                Require(!Experience.AllMedia(storedWork.Work).Any() && Experience.AllMedia(bin.Read(mediaTicket).Work).Count()==2,"脱离损坏附件保留完整回收副本");
                File.Delete(stored);
                Directory.Delete(JournalMedia.Root(file));
                Require(bin.Read(mediaTicket).MissingFiles(file).Count==1,"附件被移动时可恢复文字");
                bin.Discard(mediaTicket);
                string truncated=bin.Keep(RemovedWork.Capture(l,b.Id));
                File.WriteAllBytes(Directory.GetFiles(file+".最近删除").Single(),Array.Empty<byte>());
                Bad(()=>bin.Read(truncated),"损坏回收记录不恢复");
                bin.Discard(truncated);
                var confirmed=new MatchItem{Kind="影视",Name="重名",Key="/imdb/tt0123456",Imdb="tt0123456",Year="1959"};
                var later=new MatchItem{Kind="影视",Name="重名",Key="/imdb/tt6543210",Imdb="tt6543210",Year="1979"};
                var local=new List<MatchItem>{confirmed};
                var visible=Lens.KeepVisibleChoices(new List<MatchItem>(),local,"重名");
                Require(visible.Count==1 && visible[0].Imdb=="tt0123456","联网零返回，保留匹配版本");
                var alternate=Lens.KeepVisibleChoices(new List<MatchItem>{later},local,"重名");
                Require(alternate.Count==2 && Catalog.Auto(alternate,"重名",null)==null,"同名新片不能挤掉本地候选或触发自动选片");
                var stable=Lens.KeepVisibleChoices(new List<MatchItem>{Data.Copy(confirmed)},local,"重名");
                Require(stable.Count==1 && local.Count==1,"跨来源一致结果只显示一次");
                Require(Row.Stars(6.1m).SequenceEqual(new[]{1d,1d,1d,.05d,0d}) ||
                    Math.Abs(Row.Stars(6.1m).ElementAt(3)-.05d)<.00001,"6.1分显示三颗整星加第四颗5%");
                var savedOnly=new Snapshot{Item=confirmed};
                savedOnly.Scores.Add(new Rating());
                Require(LookupSummary.Ratings(new SearchReport(),savedOnly).Contains("本地资料"),"未确认新响应时不暗示本机评分刚刚联网取得");
                var wishes=new Library();
                var pickOne=Data.Copy(pick);var pickTwo=Data.Copy(pick);
                wishes.Wishes.AddRange(new[]{pickOne,pickTwo});
                wishes.Plan(pickTwo,true,"仅第二条");
                Require(wishes.Plan(pickOne)==null && wishes.Plan(pickTwo).First,"相同目录编号不串私人备注");
                var saved=wishes.Next();
                saved.Wishes.Reverse();
                saved.Wishes[0].Local="稍后更新的题名";
                var roundtrip=Data.Copy(saved);
                Require(roundtrip.Plan(roundtrip.Wishes[0])?.Reason=="仅第二条" && roundtrip.Plan(roundtrip.Wishes[1])==null,"清单重排和改名后保留正确条目");
                roundtrip.RemoveWishes(p=>!roundtrip.Plans.ContainsKey(p));
                Require(roundtrip.Wishes.Count==1 && roundtrip.Plan(roundtrip.Wishes[0])?.First==true,"删除同名另一版不损失计划");
                Bad(()=>roundtrip.Plan(pickTwo,false,"失效"),"失效编辑不覆盖另一版本");
                var shortList=new Library();
                shortList.Works.Add(new Work{Title="山中",Kind="书籍"});
                shortList.Works.Add(new Work{Title="山中来信",Kind="书籍"});
                shortList.Works.Add(new Work{Title="深山中",Kind="书籍"});
                for(int j=0;j<9;j++)shortList.Works.Add(new Work{Title="文集 "+j,Kind="书籍",Notes="山中风景"});
                var indexed=new LibraryView(shortList);
                var top=indexed.Shortlist("山中",default);
                Require(top.Count==12 && top.Rows.Length==6 && top.Rows[0].Title=="山中" && top.Rows[1].Title=="山中来信" &&
                    top.Rows[2].Title=="深山中","快捷查找按正题、前缀、包含、手记排序");
                var aborted=new System.Threading.CancellationTokenSource();
                aborted.Cancel();
                try{indexed.Shortlist("山中",aborted.Token);throw new Exception("快捷搜索未响应取消");}
                catch(OperationCanceledException){Require(true,"快捷查找取消后终止排序");}
                aborted.Dispose();
                var bare=new Work{Title="私人题名",Kind="影视",Date="",Discovered=new Pick{Title="私人题名",Kind="影视",Url="https://example.org/lists"}};
                var linked=new Work{Title="已关联",Kind="影视",Creator="作者",Date="初三",Score=9.8m,Notes="私人文字",External=new Snapshot{Item=confirmed,Date=Data.Today}};
                var clash=Data.Copy(linked);clash.Id=Guid.NewGuid().ToString("N");clash.Discovered=new Pick{Title="未核对",Kind="影视",Imdb="tt9999999"};
                var suggested=Data.Copy(linked);suggested.Id=Guid.NewGuid().ToString("N");suggested.External.ReferenceEdition=true;
                var pending=new Library{Works=new List<Work>{bare,linked,clash,suggested}};
                var idle=pending.Next();
                var allIds=new HashSet<string>(pending.Works.Select(w=>w.Id));
                Require(Desk.MarkLookups(idle,allIds)==1 && idle.Works.Single(w=>w.ChartLookupQueued).Id==linked.Id,
                    "批量补查排除纯题名、一般清单链接、参考版本、冲突编号");
                Require(Desk.MarkLookups(idle,allIds)==0 && !linked.ChartLookupQueued && idle.Works[1].External==linked.External,
                    "队列去重，不改旧清单和原始快照");
                var returned=idle.Works[1].WithLookup(false,new Snapshot{Item=confirmed,Date=Data.Today});
                Require(!returned.ChartLookupQueued && returned.Score==9.8m && returned.Notes=="私人文字" &&
                    returned.Date=="初三" && returned.External!=linked.External,"更新结果仅影响资料和排队标记");
                Require(Desk.MarkLookups(pending.Next(),new HashSet<string>{bare.Id,clash.Id})==0,"只补查已选中的已关联作品");
                Require(!ChineseTitles.PublicTitle(Pick.From(bare)) && !ChineseTitles.PublicTitle(bare.Discovered)
                    && ChineseTitles.PublicTitle(Pick.From(linked)),"纯手填题名不视为可外发的公开作品");
            }
            finally
            {
                if(Path.GetFullPath(folder)==folder && Path.GetDirectoryName(folder)==temp.TrimEnd(Path.DirectorySeparatorChar) &&
                    (File.GetAttributes(folder)&FileAttributes.ReparsePoint)==0)
                {
                    foreach(string name in new[]{"library.json","library.json.bak","roll.ystbackup"})
                        File.Delete(Path.Combine(folder,name));
                    var binPath=Path.Combine(folder,"library.json.最近删除");
                    if(Directory.Exists(binPath) && !Directory.EnumerateFileSystemEntries(binPath).Any())Directory.Delete(binPath);
                    if(!Directory.EnumerateFileSystemEntries(folder).Any())Directory.Delete(folder);
                }
            }
        }

        static void CheckTrailPortrait()
        {
            var book = new Work { Title="纸风车", Kind="书籍", Form="小说", Creator="王尔德", Score=null,
                RecordedOn="2026-05-01", Date="大二", Discovered=new Pick{Kind="书籍",Title="纸风车",By="王尔德",Year="1996"},
                Experiences=new List<Experience>{
                    new Experience{Date="2022-04-01",RecordedOn="2024-10-11",Score=8.5m},
                    new Experience{Date="2023-04-01",RecordedOn="2025-09-15",Score=9.2m,Impression="星光"} }};
            var film = new Work { Title="相框",Kind="影视",Form="电影",Creator="王家卫",Score=8.5m,
                RecordedOn="2025-09-15", Date="2023-03-01",
                Discovered=new Pick{Kind="影视",Title="相框",By="王家卫",Year="1997"} };
            var album = new Work { Title="蓝调",Kind="音乐",Form="专辑",Creator="Pink Floyd",Score=8.6m,
                RecordedOn="2026-02-10", Date="2024-04-01" };
            var works = new[]{book,film,album};
            var events = TrailEntry.Read(works);
            var summary = new TrailSummary(events,false,0,null);
            Require(!summary.Portrait.IsValueCreated && summary.HighWorks==2,"概览不预先生成画像");
            var portrait = summary.Portrait.Value;
            Require(portrait.Mix.SequenceEqual(new[]{1,0,1}) && portrait.ByHigh.Length==2 &&
                portrait.Groups(0).Single(g=>g.Name=="1990年代").Works==2 &&
                portrait.Groups(0).Single(g=>g.Name=="年份不明").Works==1,"画像从作品资料取年代，8.5分不算高分");
            var author=portrait.ByHigh.Single(g=>g.Kind=="书籍");
            Require(portrait.Matches(author,new SearchText("Oscar Wilde"))&&portrait.Matches(author,new SearchText("纸风车"))&&
                !portrait.Matches(author,new SearchText("相框")),"创作者榜按异名、作品名筛选，不混入其他作品");
            var pick=TrailFilter.Distribution(0,"1990年代",null);
            Require(pick.Apply(summary).Length==2 && pick.Apply(summary,true).Single().Ordinal==1 &&
                pick.Apply(summary,true).Single().Score==9.2m,"分组只取作品最后一次有效评分，未评分重读不覆盖旧评");
            var byRecord=new TrailSummary(events,false,2026,"书籍");
            var byExperience=new TrailSummary(events,true,2023,"书籍");
            Require(byRecord.WorkCount==1 && byRecord.Portrait.Value.Mix.SequenceEqual(new[]{0,0,1}) &&
                byExperience.Portrait.Value.Mix.SequenceEqual(new[]{1,0,0}) &&
                pick.Apply(byExperience,true).Single().Score==9.2m && pick.Apply(byRecord).Single().Score==null,
                "年份和类别共同生效，时段外的评分不会串进来");
            Require(TrailFilter.Writing.Apply(summary).Single().Ordinal==1 &&
                TrailFilter.Stage("大二").Apply(summary).Single().When=="大二" &&
                !TrailFilter.Undated.Apply(new TrailSummary(events,true,0,null)).Any(),
                "仅回看写过短评的那次记录，文字阶段未强行推断年份");
            foreach (bool experience in new[]{false,true})
                foreach (int year in new[]{0,-1,2023,2024,2025,2026})
                    foreach (string kind in new string[]{null,"书籍","影视","音乐"})
                    {
                        var v=new TrailSummary(events,experience,year,kind);
                        var p=v.Portrait.Value;
                        Require((kind==null?p.Mix.Sum()==v.HighWorks:p.Mix.Sum()==v.WorkCount && p.Mix[0]==v.HighWorks)
                            && p.ByHigh.SequenceEqual(TrailSummary.ByHigh(v.Creators)),"高分构成和创作者排行与筛选范围一致");
                        for(int mode=0;mode<3;mode++)
                            foreach(var group in p.Groups(mode))
                            {
                                var f=TrailFilter.Distribution(mode,group.Name,group.Kind);
                                Require(f.Apply(v).Length==group.Works && f.Apply(v,true).Length==group.HighWorks &&
                                    f.Apply(v,true).All(e=>e.High && group.HighRows.Contains(e)),"画像分组数与点击后作品一一对应");
                            }
                    }
            var empty=new TrailSummary(Array.Empty<TrailEntry>(),false,0,null).Portrait.Value;
            Require(!empty.ByHigh.Any() && !empty.Groups(0).Any() && empty.Mix.Sum()==0,"空库画像不会虚构作品");
            var journal = new Work { Kind="书籍",Title="样书",Impression="短评",Notes=new string('甲',190)+"🌊"+new string('乙',9)+"月夜泛舟" };
            var row = TrailEntry.Read(new[]{journal}).Single();
            var quote = TrailQuery.Excerpt(row,"月夜");
            Require(quote.Contains("月夜泛舟") && quote.StartsWith("…🌊",StringComparison.Ordinal) &&
                TrailQuery.Excerpt(row,"")=="短评" && TrailQuery.Excerpt(row,"短评")=="短评",
                "长感想命中时展示上下文，截取不拆分成对字符，未指定搜索词仍预览短评");
            var unknown=new CreatorHit { Name="王尔德", Kind="书籍", LocalOnly=true, Ambiguous=true };
            Require(!new TasteData(works,unknown,default).CanLink,"创作者档案不替未确认的同名人匹配手记");
            var person=Catalog.KnownCreator("Oscar Wilde","书籍");
            Require(person!=null && !person.LocalOnly,"使用目录中已核对的王尔德身份");
            var mine=new TasteData(works,person,default);
            Require(mine.High==1 && mine.Rated==1 && mine.Records.Single().Ordinal==1,"创作者档案保留上次有效评价");
            var wait=new Pick{Kind="书籍",Title="高塔",By="王尔德"};
            var next=new Pick{Kind="书籍",Title="茶杯",By="王尔德"};
            Require(ProfileWork.Find("书籍",works,new[]{wait},new[]{book.Discovered,wait,next,next},default).Single().Pick==next,
                "在创作者档案里过滤已记录、待体验和重复项目");
        }

        static void CheckMonthlyTrails()
        {
            var book = new Work { Kind="书籍",Title="春风两次",Date="2024-02-28",RecordedOn="2027-01-01",
                Experiences = new List<Experience>{new Experience { Date="2024-02-29",RecordedOn="2026-12-31" }} };
            var film = new Work { Kind="影视",Title="月光",Date="大三上",RecordedOn="2027-01-01" };
            var album = new Work { Kind="音乐",Title="夏日",Date="",RecordedOn="2027-01-02" };
            var year = new Work { Kind="书籍",Title="归途",Date="2025年",RecordedOn="2026-12-31" };
            var entries = TrailEntry.Read(new[] { book,film,album,year });
            var recorded = new TrailSummary(entries,false,0,null);
            var experienced = new TrailSummary(entries,true,0,null);
            var feb = experienced.Timeline.Single(t=>t.Year==2024);
            Require(feb.ByExperience && feb.WorkCount==1 && feb.Months[1]==2 && feb.Exact==2 &&
                feb.Days.Count==2 && feb.Days[new DateTime(2024,2,29)]==1 && feb.Frequency(2)=="2次体验",
                "同作两次完整日期的体验都计入二月，闰日日历仅计当天");
            Require(recorded.Timeline.First().Frequency(3)=="3条记录" &&
                TrailFilter.Month(2026,12).Apply(recorded).Length==2 &&
                TrailFilter.Month(2027,1).Apply(recorded).Length==3 &&
                !TrailFilter.Month(2027,1).Apply(experienced).Any() &&
                TrailFilter.Month(2024,2).Apply(experienced).Length==2 &&
                !TrailFilter.Month(2024,2).Apply(recorded).Any(),"跨年补记时两个视图按各自的月份查找");
            Require(TrailFilter.Day(new DateTime(2024,2,29)).Apply(experienced).Single().Ordinal==0 &&
                TrailFilter.Day(new DateTime(2027,1,1)).Apply(recorded).Length==2,
                "点日历只命中属于该视图该日的体验");
            Require(experienced.Years.SequenceEqual(new[]{0,2024}) && experienced.Entries.Length==2 &&
                experienced.KindCounts.SequenceEqual(new[]{1,0,0}) && !experienced.Stages.Any() &&
                experienced.MonthCount==2 && experienced.Unplaced==0 && experienced.ExactCount==2 &&
                recorded.Stages.Single().Name=="大三上" && recorded.Entries.Length==5,
                "阶段、留空和只写年份的手记只保留在记录足迹");
            string[] invalid = { null,"","高中时","今天","2024","2024-02","2024年2月29日","2024.02.29",
                "2024/02/29","2024-2-29","2024-02-9","２０２４-０２-２９","2024-02-29T12:00","2024-02-29 ",
                "2024-02-29\\0","2023-02-29","2024-02-30","1900-02-29","2024-13-01","0000-01-01" };
            foreach (var text in invalid)
                Require(!TrailDate.Experienced(text).Exact,"非标准体验日期不参与统计 "+text);
            var excluded = invalid.Select((text,i) => new Work {Title="无精确日期"+i,Kind="音乐",Creator="样例",
                Date=text,Score=10m,RecordedOn="2024-02-29"}).ToArray();
            var partial = TrailEntry.Read(excluded);
            var noDates = new TrailSummary(partial,true,0,null);
            Require(noDates.Entries.Length==0 && noDates.WorkCount==0 && !noDates.Years.Skip(1).Any() &&
                noDates.Average==null && noDates.Creators.Length==0 && noDates.Timeline.Length==0 &&
                noDates.Portrait.Value.Mix.Sum()==0 && new TrailSummary(partial,false,0,null).Entries.Length==invalid.Length,
                "无有效体验日期时没有年份、创作者或评分，不回填记录日期");
            var mixed = new Work { Title="重复体验",Kind="书籍",Date="2024/02/29",Score=10m,
                Experiences=new List<Experience> {
                    new Experience{Date="2023年",Score=9m}, new Experience{Date="2023-12-31",Score=0m},
                    new Experience{Date="2024-02-29",Score=7m} } };
            var scoped = new TrailSummary(TrailEntry.Read(new[]{mixed}),true,2024,null);
            Require(scoped.Rated==1 && scoped.Average==7m && scoped.HighWorks==0 && scoped.PreviousCount==1 &&
                scoped.PreviousAverage==0m && scoped.Highlights.Single().Ordinal==2 && mixed.Date=="2024/02/29",
                "按每次体验独立过滤，混写日期不覆盖最近有效评分，也不影响上一年对照");
            var state=new TrailState { Year=2027, Calendar=2027, Kind="书籍" };
            state.SwitchBasis(true);
            state.Year=2024; state.Calendar=2024;
            Require(state.SwitchBasis(false) && state.Year==2027 && state.Calendar==2027 && !state.SwitchBasis(false)
                && state.SwitchBasis(true) && state.Year==2024 && state.Calendar==2024 && state.Kind=="书籍",
                "切换视图分别记住两个年份，保留作品类别");
        }

        static void CheckTrails()
        {
            CheckMonthlyTrails();
            CheckCreatorLabels();
            CheckBookSignatures();
            CheckHighCredits();
            CheckCreditSources();
            CheckEditionPaths();
            CheckScoreSlices();
            int Parsed(string s) => TrailDate.Flexible(s).SortKey;
            Require(Parsed("2024年")==20240000 && Parsed("2024")==20240000 && Parsed("2024 年 ３ 月")==20240300 &&
                Parsed(" ２０２４ ／ ２ ／ ２９ ")==20240229 && Parsed("2024.02.29")==20240229 &&
                Parsed("2024年2月29日")==20240229 && Parsed("2000-02-29")==20000229, "检索继续识别不同精度的日期和闰日");
            Require(new[]{"",null,"不记得","大三上","2023-2-29","1900/2/29","2024/0","2024/12/0","2025年12月32日",
                "2023-2024","20241","2024年1月2日至3日","2024.2/9","2 024","2019年冬","0000","9999年13月"}
                .All(t=>Parsed(t)==0), "无效日期与人生阶段不猜测年份");
            var stamp = new DateTimeOffset(2024,1,1,0,5,0,TimeSpan.FromHours(14));
            Require(TrailDate.Recorded(stamp.ToString("o"),"2010-01-01").CalendarDay==stamp.LocalDateTime.Date &&
                TrailDate.Recorded(null,"2020-02-29").SortKey==20200229 && !TrailDate.Recorded(null,null).Exact,
                "足迹记录时间使用本地日历日，兼容旧日期");
            var a = new Work { Title="海岸", Kind="书籍", Form="小说", Score=10, Creator="甲、乙、甲",
                RecordedOn="2025-01-01", Date="大三上", Notes="不出现在海报里",
                Experiences=new List<Experience>{
                    new Experience{Date="2024",RecordedOn="2024-12-31",Score=0},
                    new Experience{Date="2024年2月",RecordedOn="2025-01-01",Score=6.5m} } };
            var b = new Work { Title="海岸", Kind="影视", Form="电影", Score=8, Creator="甲",
                RecordedOn="2025-01-02", Date="2024-02-29" };
            var c = new Work { Title="雨", Kind="音乐", Creator="AC/DC", Date="2023/2/29" };
            var d = new Work { Title="树", Kind="书籍", Creator="乙", Date="2024-03-01", Score=null, RecordedOn="2025-01-03" };
            var works = new[]{ a,b,c,d };
            var entries = TrailEntry.Read(works);
            var all = new TrailSummary(entries,false,0,null);
            Require(all.WorkCount==4 && all.Entries.Length==6 && all.Rated==4 && all.AgainCount==2 &&
                all.Average==6.125m && all.WithText==1 && all.Bands.SequenceEqual(new[]{1,0,0,1,2}),
                "同名不同作品分开，历史和当前每次计入，零分与未评分分开");
            Require(all.Days.Count==4 && all.LongestStreak==4 && all.ExactCount==5 &&
                all.Days[new DateTime(2025,1,1)]==2 && all.Unplaced==1,"同日多次、跨年连续天数与未定年份");
            var y = new TrailSummary(entries,false,2025,null);
            Require(y.WorkCount==3 && y.KindCounts.SequenceEqual(new[]{2,1,0}) && y.Entries.Length==4 &&
                y.PreviousCount==1 && y.LongestStreak==3 && y.AgainCount==2 && y.Days.Count==3, "年度记录与去年计数互相独立");
            var x = new TrailSummary(entries,true,2024,null);
            Require(x.Entries.Length==2 && x.MonthCount==2 && x.ExactCount==2 && x.Days.Count==2 &&
                x.LongestStreak==2 && x.Highlights.Length==1 && x.Highlights[0].Work==b &&
                x.KindCounts.SequenceEqual(new[]{1,1,0}) && x.Average==8m,
                "按体验筛选时不回填，仅完整日期进入统计、评分和日历");
            Require(all.Stages.Any(g=>g.Name=="大三上") && all.Creators.Any(g=>g.Name=="AC/DC") &&
                !x.Years.Contains(TrailSummary.Undated),"记录足迹保留文字体验时间和组合名称");
            var books = new TrailSummary(entries,false,0,"书籍");
            Require(books.WorkCount==2 && books.Average==5.5m && books.Creators.Single(g=>g.Name=="乙").Works==2 &&
                books.Creators.Single(g=>g.Name=="甲").Rows.Length==3 && all.Creators.Count(g=>g.Name=="甲")==2,
                "按类别统计，合著者每部一次，同名不同媒介分开");
            var empty = new TrailSummary(TrailEntry.Read(new Work[0]),true,0,null);
            Require(empty.WorkCount==0 && empty.Average==null && empty.Bands.Sum()==0 && empty.LongestStreak==0 &&
                empty.Years.SequenceEqual(new[]{0}),"空库无假均分或虚构年份");
            string imdb="https://www.imdb.com/title/tt1234567/";
            Rating Score(string site,string url,decimal n,decimal scale,string day) =>
                new Rating { Site=site, Url=url, Value=n, Scale=scale, Date=day };
            var film = new MatchItem{Kind="影视",Form="电影",Imdb="tt1234567",Key="/imdb/tt1234567",Name="海岸"};
            b.External=new Snapshot{Item=film,Date="2024-01-01",Scores=new List<Rating>{
                Score("IMDb",imdb,7.5m,10,"2024-01-01"),Score("IMDb",imdb,9,10,"2023-01-01"),
                Score("IMDb",imdb,4,5,"2025-02-01"),Score("IMDb",imdb,4,10,"2099-01-01"),
                Score("IMDb",imdb+"other",5,10,"2025-01-02"), Score("好评率",imdb,90,100,"2025-01-01") }};
            var diff=TrailComparison.From(entries.Where(e=>e.Work==b),"2025-12-31");
            Require(diff.Length==1 && diff[0].MeanDifference==0.5m,"口碑对照只用同页有效评分，忽略好评率、错误分制、未来日期");
            b.External.Scores.Add(Score("IMDb",imdb,6,10,"2024-01-01"));
            Require(!TrailComparison.From(entries.Where(e=>e.Work==b),"2025-12-31").Any(),
                "同一平台同日分数冲突时不比较");
            b.External.ReferenceEdition=true;
            b.External.Scores.RemoveAt(b.External.Scores.Count-1);
            Require(!TrailComparison.From(entries.Where(e=>e.Work==b),"2025-12-31").Any(),
                "参考版次不纳入评分差距");
            Require(all.Median==7.25m && all.Points[0]==1 && all.Points[8]==1 && all.Points[10]==1 &&
                all.Points.Sum()==all.Rated && y.Median==8 && y.PreviousAverage==0 && y.PreviousWorks==1 &&
                empty.Median==null && empty.PreviousAverage==null, "偶数和奇数中位数、分数细分、上一年零分");
            Require(Catalog.CreditNames("甲/乙、丙、乙").SequenceEqual(new[]{"甲","乙","丙"}) &&
                Catalog.CreditNames("AC/DC；Simon & Garfunkel ; Kubrick, Stanley").Length==3 &&
                all.Favorites("音乐",false).Count()==0 && all.Favorites("音乐",true).Count()==1,
                "创作者拆分与作品库一致，未评分不标为偏爱");
            b.External.ReferenceEdition=false;
            b.Ratings.Add(Score("imdb","https://imdb.com/title/tt1234567",9,10,"2024-12-16"));
            b.Ratings.Add(Score("IMDb","https://www.imdb.com/title/tt7654321/",1,10,"2024-12-17"));
            b.Ratings.Add(Score("豆瓣","https://movie.douban.com/subject/12345/",7,10,"2024-12-18"));
            var other = new Work { Title="灯塔", Kind="影视", Form="电影", Score=7, Creator="乙", Date="2024" };
            other.External=new Snapshot { Item=new MatchItem { Kind="影视",Form="电影",Imdb="tt2345678",Key="/imdb/tt2345678",Name="灯塔" },
                Scores=new List<Rating> { Score("IMDb","https://www.imdb.com/title/tt2345678/",6,10,"2024-10-02") } };
            var paired=TrailComparison.From(TrailEntry.Read(new[]{b,other}),"2025-12-31").Single();
            Require(paired.Site=="IMDb" && paired.Rows.Count==2 && paired.Higher==1 && paired.Lower==1 && paired.Tied==0 &&
                paired.MeanDifference==0 && paired.MeanDistance==1 && paired.Manual.SetEquals(new[]{b.Id}),
                "同页手填和抓取评分取最新一条，其他页面、无绑定的平台不混用，正负抵消后仍显示绝对差距");
            var album=new Work{ Title="雨季",Kind="音乐",Form="专辑",Score=9 };
            var mbid="13980000-0000-0000-0000-000000000000";
            album.External=new Snapshot{Item=new MatchItem{Kind="音乐",Form="专辑",Key="/album/1234567890123456",MusicGroup=mbid,Name="雨季"},
                Scores=new List<Rating>{Score("MusicBrainz","https://musicbrainz.org/release-group/"+mbid,4.2m,5,"2025-01-01")}};
            Require(TrailComparison.From(TrailEntry.Read(new[]{album}),"2025-12-31").Single().MeanDifference==.6m,
                "MusicBrainz发行组一致时将五分制折算至十分");
            album.External.Pending=true;
            Require(!TrailComparison.From(TrailEntry.Read(new[]{album}),"2025-12-31").Any(),
                "待核对资料不进入统计");
            Pick Release(string code)
            {
                var entry = new Pick { Kind="音乐",Form="专辑",Title="越过海峡",By="候鸟乐队",Year="2001",
                    Url="https://musicbrainz.org/release-group/"+code };
                return Pick.From(Catalog.LocalItem(entry));
            }
            var firstAlbum=Release("11111111-bbbb-cccc-dddd-123456789123");
            var secondAlbum=Release("22222222-bbbb-cccc-dddd-123456789123");
            Require(!Desk.SameChartRecord(firstAlbum,secondAlbum,false) && !firstAlbum.Same(secondAlbum),
                "同名、同年、同署名且不同发行组的两张专辑独立记录");
            var translatedAlbum=Data.Copy(firstAlbum);
            translatedAlbum.Item.Key="/album/1234567890123456";
            translatedAlbum.Title=translatedAlbum.Local="Cross the Strait";
            Require(Desk.SameChartRecord(firstAlbum,translatedAlbum,false) &&
                firstAlbum.MatchKeys().Intersect(translatedAlbum.MatchKeys()).Any(),"同一发行组不同语言标题可以回查");
            Pick BookId(string id) => Pick.From(new MatchItem { Key="/wd/"+id, Wikidata=id, Kind="书籍",Form="书籍", Name="南方来风",Who="小羽" });
            Require(!Desk.SameChartRecord(BookId("Q998811"),BookId("Q998812"),false),
                "两个独立的原作目录编号不能只按书名合并");
            var signatureRows = TrailEntry.Read(new[]{
                new Work{Kind="书籍",Title="晨航",Creator="[秘鲁]马里奥·巴尔加斯·略萨",Score=9},
                new Work{Kind="书籍",Title="飞鸟",Creator="Mario Vargas Llosa",Score=8},
                new Work{Kind="书籍",Title="岛",Creator="马里奥·巴尔加斯·略萨、Mario Vargas Llosa",Score=7},
                new Work{Kind="书籍",Title="缩写",Creator="略萨",Score=10}
            });
            var joined=new TrailSummary(signatureRows,false,0,null);
            var split=new TrailSummary(signatureRows,false,0,null,joinCredits:false);
            var authorGroup=joined.Creators.First();
            Require(authorGroup.Works==3 && authorGroup.RatedWorks==3 && authorGroup.HighWorks==1 && authorGroup.Rows.Length==3 &&
                authorGroup.Spellings.Length==3 && joined.Creators.Length==2 && split.Creators.Length==4 &&
                joined.WorkCount==split.WorkCount && signatureRows[1].Work.Creator=="Mario Vargas Llosa",
                "同一原名与本名可合并，双语同署只计一次，短称分开，可恢复原始署名");
            var workRatings = new Work{Kind="书籍",Form="小说",Title="露台",Score=9};
            var ol = Score("Open Library","https://openlibrary.org/works/OL887755W",4.12m,5,"2024-06-01");
            var gr = Score("Goodreads","https://www.goodreads.com/book/show/504811.title",4.5m,5,"2024-06-01");
            ol.Edition = gr.Edition = "作品综合分";
            var copy = new MatchItem{Kind="书籍",Form="书籍",Name="露台",Key="/ol/OL887755W",Ol="OL887755W",Goodreads="504811"};
            workRatings.External=new Snapshot{Item=copy,Scores=new List<Rating>{ol,gr}};
            var bookData=TrailEntry.Read(new[]{workRatings});
            var bookScore=TrailComparison.From(bookData,"2025-12-31");
            Require(bookScore.Length==2 && bookScore.All(g=>g.WorkWide && g.Label.Contains("全书")) &&
                bookScore.First(g=>g.Site=="Open Library").MeanDifference==.76m && bookScore.First(g=>g.Site=="Goodreads").Tied==1,
                "书籍综合评分须明确标注汇总各版，按平台分别对照");
            copy.Key="/ol/OL887754W";
            copy.Goodreads="50481";
            Require(TrailComparison.From(bookData,"2025-12-31").Length==0,
                "不关联另一个原作的分数，页面编号须完整匹配");
            copy.Key="/ol/OL887755W"; copy.Goodreads=null;
            ol.Edition="相似版本";ol.Votes=0;
            Require(TrailComparison.From(bookData,"2025-12-31").Length==0,
                "零人、相似版本或无对应编号的全书评分不采信");
            var scale = new TrailSummary(TrailEntry.Read(Enumerable.Range(0,102).Select(i=>new Work{
                Kind=Data.Kinds[i%3],Title="分数校准"+i,Date="2012-01-01",Score=i>100?(decimal?)null:i/10m
            })),true,2012,null);
            Require(scale.Points.SequenceEqual(new[]{10,10,10,10,10,10,10,10,10,10,1}) &&
                scale.Bands.SequenceEqual(new[]{20,20,20,20,21}) && scale.Average==5 && scale.Median==5 &&
                scale.Entries.Length==102 && scale.RatedWorks==101, "0至10分的101个刻度与未评分各自归入正确区间");
            var localFilter=new CandidateIndex<Pick>();
            var localTitle=new Pick{Kind="书籍",Form="小说",Title="小河入海",Local="小河入海",By="江帆",
                Item=new MatchItem{Key="/local/fiction",Kind="书籍",Form="小说",Name="小河入海",Translator="微雨",Isbn="9787111111111",Publisher="海边示例社"}};
            localFilter.Prepare(1,250);
            Require(localFilter.Matches(new SearchText("微雨"),localTitle) &&
                localFilter.Matches(new SearchText("江帆 小河"),localTitle) && localFilter.Matches(new SearchText("示例社"),localTitle) &&
                localFilter.Matches(new SearchText("9787111111111"),localTitle) && !localFilter.Matches(new SearchText("不存在的人名"),localTitle),
                "大型目录支持署名带题名、译者、出版方、编号联合检索");
            localTitle.Item.Publisher="纸船出版社";
            localFilter.Prepare(2,250);
            Require(localFilter.Matches(new SearchText("纸船"),localTitle) && !localFilter.Matches(new SearchText("示例社"),localTitle),
                "目录信息更新后筛选索引同步失效");
            var cartoon=new Work{Kind="影视",Form="动漫",Title="茶屋",Score=8,Date="2024-09-01",
                External=new Snapshot{Item=new MatchItem{Kind="影视",Form="动漫",Name="茶屋",Key="/bgm/901003",Bgm="901003"}}};
            string bgm="https://bgm.tv/subject/901003";
            var bgSaved=Score("Bangumi 番组计划",bgm,9,10,"2025-04-02");
            cartoon.External.Scores.Add(Score("Bangumi",bgm,7,10,"2025-04-01"));
            cartoon.Ratings.Add(bgSaved);
            var animeData=TrailEntry.Read(new[]{cartoon});
            var bgPair=TrailComparison.From(animeData,"2025-12-31").Single();
            Require(bgPair.Site=="Bangumi" && bgPair.Lower==1 && bgPair.Manual.Contains(cartoon.Id),
                "表单里的Bangumi长站名与原站同页，较新的手填评分有效");
            bgSaved.Date="2025-04-01";
            Require(!TrailComparison.From(animeData,"2025-12-31").Any(),"同一平台长短站名冲突时不计算分差");
            bgSaved.Date="2025-04-03"; bgSaved.Value=7.999m;
            var bgStory=YearReview.Chapters(new TrailSummary(animeData,true,2024,null),false).Single(ch=>ch.Key=="我与大众评分");
            Require(bgStory.Value.Contains("不足0.01")&&!bgStory.Value.Contains("持平"),
                "微小非零分差保留方向，避免四舍五入造成矛盾");
            var single=new Work{Kind="音乐",Form="单曲",Score=8,Title="旧唱片",
                External=new Snapshot{Item=new MatchItem{Kind="音乐",Name="旧唱片",Key="/song/901002"}}};
            bool CompareRelease(string type)
            {
                var page="https://rateyourmusic.com/release/"+type+"/sample/title/";
                single.External.Item.Rym=page;
                single.External.Scores=new List<Rating>{Score("RYM",page,3.2m,5,"2025-01-01")};
                return TrailComparison.From(TrailEntry.Read(new[]{single}),"2025-12-31").Any();
            }
            Require(!CompareRelease("album")&&!CompareRelease("comp")&&CompareRelease("single"),
                "旧资料卡缺少细分类时，单曲也不会混入专辑和合集的评分");
            var bad = new Work{Kind="书籍",Creator="舟\ud800者\uffff",Title="旧书",Date="2003-11-01",Score=8};
            var legacyData=new TrailSummary(TrailEntry.Read(new[]{bad}),true,2003,null);
            Require(legacyData.WorkCount==1 && legacyData.Creators.Length==1 && Catalog.LookupCredit(bad.Creator)==null &&
                Catalog.SearchKey(bad.Creator).Length>0 && bad.Creator=="舟\ud800者\uffff" && Data.DisplayText("𠮷野")== "𠮷野",
                "一条旧署名含孤立代理项时，其余记录和合法增补字符仍可用，原文不改写");
            var songA=Pick.From(new MatchItem{Kind="音乐",Form="单曲",Name="两棵树",Who="顾怀",Year="1995",Key="/song/91177001"});
            var songB=Data.Copy(songA);
            songB.Item.Key="/song/91177002";songB.Url=songB.Item.Page;
            Require(!songA.Same(songB)&&!Desk.SameChartRecord(songA,songB,false)&&songA.PreviewKey()!=songB.PreviewKey(),
                "同名同年同署名单曲的不同编号保留独立记录和预览");
            songB.Item.Key=songA.Item.Key; songB.Item.Storefront="tw";songB.Url=songB.Item.Page;
            songB.Title=songB.Local="Two Trees";
            Require(Desk.SameChartRecord(songA,songB,false),"同一首单曲在不同商店和语言下仍可回查");
            var shared=new Pick{Kind="书籍",Title="小楼",By="青花",Url="https://example.org/list/demo"};
            var another=Data.Copy(shared);another.Title="窗口";another.By="波纹";
            Require(!shared.Same(another)&&shared.PreviewKey()!=another.PreviewKey(),"两本书共用榜单链接不能认作同一作品");
            var localA=Catalog.LocalItem(new Pick{Kind="影视",Form="电影",Title="黑屏",By="陶源",Year="2001",Imdb="tt9833301"});
            var localB=Data.Copy(localA);localB.Imdb="tt9833302";
            Require(!Catalog.SameResult(localA,localB)&&Catalog.CandidateKey(localA)!=Catalog.CandidateKey(localB),
                "本地标题、年份和署名相同也不得合并两个已知不同的IMDb条目");
            var early=new MatchItem{Kind="书籍",Form="书籍",Key="/ol/OL887754W",Name="露台",Ol="OL887754W",Goodreads="504812"};
            copy.Goodreads="504811";ol.Edition="作品综合分";ol.Votes=50;
            workRatings.Discovered=Pick.From(early);
            Require(!TrailComparison.From(bookData,"2025-12-31").Any(),"原始发现记录与资料卡的图书编号冲突时不引用相应评分");
            Pick Link(string kind,string form,string page) => new Pick {Title="深夜航线",By="墨青",Year="2012",
                Kind=kind, Form=form, Url=page};
            var directMovie=Link("影视","电影","https://m.imdb.com/title/tt8812345/?ref=demo");
            var neoMovie=Pick.From(new MatchItem{Key="/movie/1234567890987654",Name="深夜航线",Who="墨青",
                Year="2012",Form="电影",Kind="影视",Imdb="tt8812346"});
            Require(!Desk.SameChartRecord(directMovie,neoMovie,false) && !Desk.SameChartRecord(neoMovie,directMovie,false),
                "仅有链接的榜单与另一平台保存的同名电影按实际编号分开");
            neoMovie.Title=neoMovie.Local="Night routes";
            neoMovie.Imdb=neoMovie.Item.Imdb="tt8812345";
            Require(directMovie.Same(neoMovie) && neoMovie.Same(directMovie) &&
                directMovie.MatchKeys().Intersect(neoMovie.MatchKeys()).Any(),"译名不同仍可凭已知IMDb号和榜单链接互查");
            directMovie.Url="https://www.imdb.com/title/tt8812346/";
            Require(!directMovie.Same(neoMovie),"修改作品原页后不继续使用上次认定的编号");
            var linkedBook=Catalog.ChartSeed(Link("书籍","书籍","https://openlibrary.org/books/OL919182M/edition"));
            var linkedSong=Catalog.ChartSeed(Link("音乐","单曲","https://music.apple.com/jp/album/title/9918034?i=9918042"));
            linkedBook.Validate("书籍");linkedSong.Validate("音乐");
            Require(linkedBook.Key=="/edition/OL919182M" && linkedSong.Key=="/song/9918042" &&
                linkedSong.Page=="https://music.apple.com/jp/song/9918042","按作品链接保留书籍版次、歌曲与收录专辑的区别及商店地区");
            var directRec=Link("音乐","单曲","https://musicbrainz.org/recording/"+mbid);
            var recCopy=Data.Copy(Catalog.ChartSeed(directRec));
            recCopy.Validate("音乐");
            var altRec=Data.Copy(recCopy);
            altRec.Recording="23980000-0000-0000-0000-000000000000";
            var recScore=Score("MusicBrainz",directRec.Url,3.6m,5,"2024-11-08");
            var recJournal=new Work{Title="深夜航线",Kind="音乐",Form="单曲",Score=8.5m,Date="2024",
                External=new Snapshot{Item=recCopy,Scores=new List<Rating>{recScore}}};
            Require(recCopy.Recording==mbid && !Data.Filled(recCopy.MusicGroup) &&
                Catalog.LibraryItemCopy(recCopy).Recording==mbid &&
                Pick.From(recCopy).Url==directRec.Url && !Catalog.SameResult(recCopy,altRec) &&
                !Pick.From(recCopy).Same(Pick.From(altRec)), "MusicBrainz录音和发行组分开，复制后保留录音编号");
            Require(Catalog.RatingBelongsTo(recCopy,recScore,"MusicBrainz") &&
                !Catalog.RatingBelongsTo(altRec,recScore,"MusicBrainz") &&
                TrailComparison.From(TrailEntry.Read(new[]{recJournal}),"2025-12-31").Single().MeanDifference==1.3m,
                "只用同一录音的有效社区分与个人评分比较");
            Require(Catalog.ReferenceKey("https://music.apple.com/us/album/test/123?i=4&i=5")=="" &&
                Catalog.ReferenceKey("https://music.apple.com.example.org/us/album/123")=="" &&
                Catalog.ReferenceKey("https://musicbrainz.org/recording/00000000-0000-0000-0000-000000000000")=="",
                "拒绝多重单曲编号、仿冒域名和无效录音号");
            var memoir=new Work{Kind="书籍",Title="虚构读本",Date="2024年2月29日",RecordedOn="2025-05-06",
                Impression="初夏再读",Notes="海边的花",Attachments=new List<JournalAttachment>{
                    new JournalAttachment{Name="book.jpg",Caption="花园",GroupCaption="封面组"},
                    new JournalAttachment{Name="back.jpg",Caption="河流"}}};
            memoir.Experiences=new List<Experience>{new Experience{Date="大三上",RecordedOn="2024-02-29",
                Impression="初冬初读",Notes="海岸短笺"}};
            var datedEntries=TrailEntry.Read(new[]{memoir}).ToArray();
            int CountArea(TrailArea area,string value)=>datedEntries.Count(new TrailQuery(area,value).Matches);
            Require(CountArea(TrailArea.ExperienceTime,"大三")==1 && CountArea(TrailArea.ExperienceTime,"２０２４／２／２９")==1 &&
                CountArea(TrailArea.ExperienceTime,"2024")==1 && CountArea(TrailArea.ExperienceTime,"2024-02-28")==0 &&
                new TrailQuery(TrailArea.RecordTime,"2024年2月").Matches(datedEntries[0]) &&
                !new TrailQuery(TrailArea.ExperienceTime,"2024年2月").Matches(datedEntries[0]),"体验时间、阶段和记录时间分开检索，支持按年月或完整日期定位");
            Require(CountArea(TrailArea.Writing,"初冬 短笺")==1 && CountArea(TrailArea.Writing,"初冬 海边")==0 &&
                CountArea(TrailArea.Media,"BOOK.jpg 封面组 花园")==1 && CountArea(TrailArea.Media,"封面组 河流")==0 &&
                CountArea(TrailArea.Writing,"封面组")==0,"只匹配同次体验的短评与感想、同一附件的名称与说明，不跨次拼接");
            var privateReport=new TrailSummary(datedEntries,false,2025,null);
            var publicText=ReportDocument.Html(privateReport,true);
            Require(!new[]{"book.jpg","初夏再读","海边的花","花园","封面组","河流","back.jpg"}.Any(publicText.Contains),
                "检索到的附件文字和手记不进入具名年报");
            Require(a.Notes=="不出现在海报里" && a.Experiences.Count==2 && a.Date=="大三上" && a.Score==10 &&
                c.RecordedOn==null, "统计过程不改写作品或手记");
        }

        static void CheckReadingCopy()
        {
            var w=new Work{Title="年报标本<img src=x>",Kind="书籍",Creator="样例署名",Date="2024-02-29",
                RecordedOn="2025-01-01",Score=9,Notes="不应出现在报告",Impression="避免导出私人短评"};
            var x=new TrailSummary(TrailEntry.Read(new[]{w}),true,2024,null);
            var plain=ReportDocument.Html(x,false);
            var named=ReportDocument.Html(x,true);
            Require(!plain.Contains(w.Creator)&&!plain.Contains("年报标本")&&named.Contains(w.Creator)&&
                named.Contains("年报标本&lt;img")&&!named.Contains("<img")&&!named.Contains(w.Notes)&&!named.Contains(w.Impression)&&
                !plain.Contains("<script")&&!named.Contains("https://"),"仅统计和具名年报均不携带原始手记，名称按纯文本转义");
            foreach(bool vinyl in new[]{ false,true })
            {
                var pic=YearPoster.Picture(x,false,false,vinyl);
                Require(pic.PixelWidth==1680 && pic.PixelHeight==2240 && pic.IsFrozen,
                    "离线生成年度海报 "+(vinyl?"唱片":"晨光"));
            }
            var book = new Work { Title="带封面",Kind="书籍",Date="2026-02-15",RecordedOn="2026-02-20",
                Score=null,External=new Snapshot{Item=new MatchItem{Key="/test/book",Kind="书籍",Name="带封面"}},
                Experiences=new List<Experience>{new Experience{Date="2026-01-12",RecordedOn="2026-01-14",Score=8.5m}} };
            using(var stream=new MemoryStream())
            {
                var cover=BitmapSource.Create(60,90,96,96,PixelFormats.Bgra32,null,
                    Enumerable.Repeat((byte)220,60*90*4).ToArray(),240);
                NineWorks.WritePng(stream,cover);
                book.External.Thumbnail=stream.ToArray();
            }
            var all=TrailEntry.Read(new[]{book,new Work{Title="未评",Kind="书籍",Date="2026-05-01"},
                new Work{Title="跨年",Kind="书籍",Date="2025-12-15",Score=10m},
                new Work{Title="其他",Kind="影视",Date="2026-05-02",Score=10m}});
            var scope=new TrailSummary(all,true,2026,"书籍");
            var wall=YearReview.Gallery(scope);
            Require(wall.Length==2 && wall[0].Work==book && wall[0].Score==8.5m && wall[1].Score==null &&
                scope.HighWorks==0 && !YearPoster.Choices(scope).Any(c=>c.Creators),
                "封面墙按年份、种类和最后有效评分取作品，未评分排后且8.5分不计高分");
            Require(ReportDocument.Html(scope,true,null,true).Contains("data:image/png;base64,") &&
                !ReportDocument.Html(scope,true).Contains("data:image") && !ReportDocument.Html(scope,false,null,true).Contains("<img") &&
                !ReportDocument.Html(scope,false,null,true).Contains("带封面"),"仅在具名且选择封面时内嵌图片");
            book.External.Thumbnail=new byte[]{1,2,3};
            Require(!ReportDocument.Html(scope,true,null,true).Contains("<img") &&
                YearPoster.Picture(scope,true,YearPoster.Gallery,false).IsFrozen,"坏图回退后年报和海报仍可用");
            var cal=new FootprintCalendar(x.Timeline.Single(),_=>{},_=>{});
            cal.Measure(new Size(770,140)); cal.Arrange(new Rect(0,0,770,140));
            Require(cal.IndexAt(new Point(21,17))==0&&cal.IndexAt(new Point(21,5))==-1&&
                cal.IndexAt(new Point(1,17))==-1, "日历格与表头、星期标签的命中范围互斥");
            // Cover all combinations of weekday and leap day, including the
            // 54th Monday-first column of 2012. Padding must never select a day.
            bool correct=true;
            foreach (int yr in Enumerable.Range(2000,28))
            {
                var day=new DateTime(yr,1,1);
                var year=new TrailYear(yr,Array.Empty<TrailEntry>(),true);
                var view=new FootprintCalendar(year,_=>{},_=>{});
                int first=((int)day.DayOfWeek+6)%7;
                int days=DateTime.IsLeapYear(yr)?366:365, weeks=(first+days+6)/7;
                foreach (int width in new[]{425,960})
                {
                    view.Measure(new Size(width,150));view.Arrange(new Rect(0,0,width,150));
                    for (int j=0;j<weeks*7;j++)
                    {
                        int k=j-first;
                        correct &= view.IndexAt(new Point(20+(j/7+.5)*(width-20)/weeks,16+(j%7+.5)*(150-16)/7))==
                            (k<0 || k>=days ? -1 : k);
                    }
                }
            }
            Require(correct,"28年间每个日期和空白格在宽窄两种布局均可准确定位");
            var timeline = new TrailSummary(TrailEntry.Read(new[]{
                new Work{Kind="书籍",Title="首日",Date="2012-01-01"},
                new Work{Kind="影视",Title="闰日",Date="2012-02-29"},
                new Work{Kind="音乐",Title="除夕",Date="2012-12-31"}
            }),true,2012,null);
            var keyboard = new FootprintCalendar(timeline.Timeline.Single(),_=>{},_=>{});
            var peer=System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(keyboard);
            Require(peer.GetName()=="2012年足迹日历" && keyboard.Move(0,System.Windows.Input.Key.PageDown)==59 &&
                keyboard.Move(59,System.Windows.Input.Key.PageDown)==365 && keyboard.Move(365,System.Windows.Input.Key.PageUp)==59 &&
                keyboard.Move(59,System.Windows.Input.Key.Home)==0 && keyboard.Move(0,System.Windows.Input.Key.End)==365 &&
                keyboard.Move(365,System.Windows.Input.Key.Right)==365,"日历对辅助功能可见，键盘可跨空日期定位闰日及年末");
            var ranked=new TrailSummary(TrailEntry.Read(new[]{
                new Work{Kind="书籍",Title="海棠",Date="2001-04-05",Creator="岚如",Score=9.6m},
                new Work{Kind="书籍",Title="月色",Date="2001-04-05",Creator="岚如",Score=9.5m},
                new Work{Kind="影视",Title="河谷",Date="2001-04-05",Creator="米兰",Score=8.8m},
                new Work{Kind="音乐",Title="时针",Date="2001-04-05",Creator="渡舟",Score=8.7m}
            }),true,2001,null);
            var choices=YearPoster.Choices(ranked);
            Require(!YearPoster.Choices(timeline).Any() && choices.Length==3 &&
                choices.First(g=>g.Creators).Rows.Select(v=>v.Name).SequenceEqual(new[]{"岚如","米兰","渡舟"}) &&
                choices.First(g=>g.Heading=="个人评分榜").Rows.Select(v=>v.Name).SequenceEqual(new[]{"海棠","月色","河谷"}) &&
                choices.First(g=>g.Heading=="各类最高分").Rows.Select(v=>v.Name).SequenceEqual(new[]{"海棠","河谷","时针"}),
                "年度个人榜、分类最高分和创作者榜彼此独立，无评分时只显示统计");
            Work RatedMovie(string id, decimal score, decimal community) => new Work{
                Title="不公开的试映"+id, Creator="虚构影人", Date="2002-05-06", Kind="影视", Form="电影", Score=score,
                External=new Snapshot{Item=new MatchItem{Key="/imdb/"+id,Imdb=id,Kind="影视",Name="短片",Form="电影"},
                    Scores=new List<Rating>{new Rating{Site="IMDb",Value=community,Scale=10,Votes=33,
                        Date="2002-12-01",Url="https://www.imdb.com/title/"+id+"/"}}}};
            var compared=new TrailSummary(TrailEntry.Read(new[]{
                RatedMovie("tt9999801",8,6),RatedMovie("tt9999802",8,8),RatedMovie("tt9999803",7,8)}),true,2002,null);
            var comparison=YearPoster.Choices(compared).Single(q=>q.Compares);
            string safeCopy=ReportDocument.Html(compared,false);
            Require(comparison.Rows.Length==1 && comparison.Rows[0].Name=="IMDb" &&
                comparison.Counts[0]==(1,1,1) && comparison.Rows[0].Caption=="+0.33" && comparison.Rows[0].Rank=="3 部" &&
                !safeCopy.Contains("不公开的试映") && !safeCopy.Contains("虚构影人") && !safeCopy.Contains("tt99998") &&
                safeCopy.Contains("平均相差 1.00分") && safeCopy.Contains("我更高 1") && safeCopy.Contains("+0.33"),
                "评分对照海报和匿名年报只显示平台、计数与分差，区分有向差和绝对差");
            Require(YearReview.Delta(-.0005m)=="低不足0.01" && YearReview.Delta(0m)=="持平" &&
                YearReview.Delta(.0005m)=="高不足0.01" && YearReview.Delta(-1.235m)=="−1.24",
                "分享海报和HTML对极小分差与四舍五入的说明一致");
            var worker=new CandidateFilter();
            var candidates=Enumerable.Range(1,180).Select(i=>new Pick{Kind="书籍",Form="书籍",Title="岛屿"+i+"号",By="云山"}).ToList();
            int draws=0, errors=0;
            var oldContext=System.Threading.SynchronizationContext.Current;
            System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            try
            {
                bool Search(string text) => worker.Ready(candidates,text,default,()=>draws++,()=>errors++);
                var old=candidates[0];
                Search("山谷");
                Search("岛屿1号");
                candidates[0]=new Pick{Kind="书籍",Form="书籍",Title="山谷",By="陶然"};
                Search("岛屿1号");
                WaitForLibrary(cal,()=>draws+errors>0);
                Require(draws==1 && errors==0 && Search("岛屿1号") && !worker.Contains(old) &&
                    !worker.Contains(candidates[0]) && Search("") && worker.Contains(candidates[0]),
                    "连续输入时隔离等长的新旧目录，清空可见最新条目");
                Search("合入的新译名");
                WaitForLibrary(cal,()=>draws+errors>=2);
                bool beforeAlias=worker.Contains(candidates[0]);
                candidates[0].DirectoryAliases=new[]{"合入的新译名"};
                bool pending=!Search("合入的新译名");
                if (pending) WaitForLibrary(cal,()=>draws+errors>=3);
                Require(!beforeAlias && errors==0 && worker.Contains(candidates[0]),"目录保留同一对象时，新补的译名也能立即搜到");
            }
            finally { System.Threading.SynchronizationContext.SetSynchronizationContext(oldContext); }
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

        static void CheckShortTitles(Action<bool,string> check)
        {
            var entries=new List<Work>();
            foreach(string title in new[]{"?", "??", "-", "( )", "&", "and", "同一年"})
                entries.Add(new Work{Title=title,Kind="音乐",Form="专辑",Creator="海岸乐团"});
            entries.Add(new Work{Title="?",Kind="音乐",Form="专辑",Creator="北山乐团"});
            var lib=new Library{Works=entries};
            var view=new LibraryView(lib);
            var all=new CandidateIndex<Work>();
            bool Exact(string q,params int[] indexes)
            {
                var expected=new HashSet<Work>(indexes.Select(i=>entries[i]));
                var query=new SearchText(q);
                return expected.SetEquals(view.Find(null,q,0,WorkTypes.All)) &&
                    expected.SetEquals(entries.Where(w=>all.Matches(query,w)));
            }
            check(Exact("？",0,7) && Exact("??",1) && Exact("《－》",2) && Exact("（）",3) && Exact("&",4),
                "作品库和足迹精确区分纯标点题名、全角符号和相近拼写");
            check(Exact("海岸乐团《？》",0) && Exact("《-》北山乐团") && Exact("北山乐团《?》",7),
                "查找纯符号作品时仍核对创作者，不能只命中姓名");
            check(Catalog.LocalSearch("陈奕迅《?》","音乐").Any(m=>m.MusicGroup=="f9a5860a-dd8d-4d9e-9f74-f8a29a2f250f") &&
                Catalog.LocalSearch("诗格洛丝《( )》","音乐").Any(m=>m.MusicGroup=="950a650b-1e8d-3097-92af-9f7686bba4f1") &&
                Catalog.LocalSearch("艾德·希兰《－》","音乐").Any(m=>m.MusicGroup=="d5101629-37e2-4a85-b4d5-9df087767e88"),
                "独立发行组可以通过音乐人与符号题名共同发现");
            check(Catalog.LocalSearch("罗素兄弟《Pieces》","影视").Any(m=>m.Imdb=="tt0163151") &&
                Catalog.PickSearchRank(new SearchText("罗素兄弟《虚构电影》"),
                    new Pick{Kind="影视",By="Anthony Russo",Title="虚构电影",Form="电影"})==0,
                "组合本身可按中外文全名查询，单独成员不会自动继承组合署名");
            check(Catalog.LocalSearch("艾米莉·狄金森《Because I could not stop for Death》","书籍")
                .Any(m=>m.Wikidata=="Q4878480" && m.Name!="？" && Data.Filled(m.Name)),
                "译名栏只有问号的书目仍能展示可辨认的原题");
            var music=new CreatorHit{Kind="音乐",Name="甲"};
            var songs=Catalog.OrderCredits(music,Array.Empty<Pick>(),new List<Pick>{
                new Pick{Kind="音乐",Form="单曲",Title="明天",By="甲"},
                new Pick{Kind="音乐",Form="单曲",Title="明天",Year="1999",By="甲"},
                new Pick{Kind="音乐",Form="单曲",Title="明天",Year="2001",By="甲"}});
            check(songs.Count==2 && songs.Any(p=>p.Year=="1999") && songs.Any(p=>p.Year=="2001"),
                "目录里的无年份单曲可补回年份，并保留另一年的同名发行");
            check(Catalog.LocalSearch("《何典》题记","书籍").Any(m=>m.Wikidata=="Q18824002") &&
                Catalog.LocalSearch("读《山海经》","书籍").Any(m=>m.Wikidata=="Q18901833") &&
                Catalog.LocalSearch("1976年版的《犬神家的一族》","影视").Any(m=>m.Imdb=="tt0074691"),
                "书名号前后的文字可以是题名本身，完整题名按原有标点命中");
            var credited=new Pick{Title="北山来信",Kind="书籍",Form="小说",By="南川"};
            var named=new SearchText("北山《来信》");
            check(Catalog.PickSearchRank(named,credited)==0 &&
                Catalog.PickSearchRank(named,new Pick{Title="北山《来信》",Kind="书籍",By="南川"})==8 &&
                Catalog.PickSearchRank(named,new Pick{Title="来信",Kind="书籍",By="北山"})==8,
                "精确识别带书名号的题名，同时保持外部署名约束");
            check(new[]{"?","( )","陈奕迅 ?","陈奕迅《?》","诗格洛丝 ( )","陶渊明 读《山海经》"}
                .All(SearchText.ExplicitWork),"综合检索保留题名标点，按照作品显示候选");
            check(!new[]{"陈奕迅","陈奕迅？","陈奕迅有哪些专辑？","陈奕迅有哪些专辑 ？","王家卫拍过哪些电影？"}
                .Any(SearchText.ExplicitWork),"输入创作者全名和作品问句仍可进入创作者目录");
            var nova=Catalog.LocalSearch("Pizzicato Five Bossa Nova 2001","音乐").FirstOrDefault();
            check(nova?.MusicGroup=="42e01b2f-e278-3672-94e4-6123ae2559ce" && nova.Year=="1993" &&
                Catalog.LocalSearch("Pizzicato Five 的 Bossa Nova 2001","音乐").FirstOrDefault()?.MusicGroup==nova.MusicGroup,
                "作者与题名合查时区分题名中的年份和实际发行年份");
            check(!Catalog.LocalSearch("Pizzicato Five Bossa Nova（2001）","音乐").Any(m=>m.MusicGroup==nova.MusicGroup) &&
                !Catalog.LocalSearch("Pizzicato Five Bossa Nova 2002","音乐").Any(m=>m.MusicGroup==nova.MusicGroup) &&
                !Catalog.LocalSearch("另一位乐手 Bossa Nova 2001","音乐").Any(m=>m.MusicGroup==nova.MusicGroup),
                "明确的版本年份、错年份或错署名不能命中相邻发行组");
            check(Catalog.LocalSearch("1975乐团 The 1975","音乐").FirstOrDefault()?.MusicGroup=="cbbe5df6-08b8-4181-8aae-461a6ae9790d" &&
                Catalog.LocalSearch("Nico June 1, 1974","音乐").FirstOrDefault()?.MusicGroup=="999eb05a-f6c4-34f8-abba-56dfd24e8b3d",
                "人名和题名可同时带数字，联合署名也能识别完整日期");
            check(Catalog.LocalSearch("奥威尔 1984","书籍").Any(m=>m.Wikidata=="Q208460" || m.Ol=="OL1168083W") &&
                Catalog.LocalSearch("Taylor Swift 1989","音乐").FirstOrDefault()?.Year=="2014" &&
                Catalog.LocalSearch("泰坦尼克号（1997）","影视").FirstOrDefault()?.Year=="1997",
                "数字别名和发行年份均能检索");
            check(Catalog.LocalSearch("陈奕迅 ？","音乐").FirstOrDefault()?.MusicGroup=="f9a5860a-dd8d-4d9e-9f74-f8a29a2f250f" &&
                Catalog.LocalSearch("诗格洛丝 ( )","音乐").FirstOrDefault()?.MusicGroup=="950a650b-1e8d-3097-92af-9f7686bba4f1" &&
                Catalog.LocalSearch("滨崎步 &","音乐").FirstOrDefault()?.MusicGroup=="8e5b30ed-a82d-3a29-9b70-03583d422c0c" &&
                Catalog.LocalSearch("艾德·希兰 -","音乐").FirstOrDefault()?.MusicGroup=="d5101629-37e2-4a85-b4d5-9df087767e88",
                "空格分隔的全角问号、括号和标点作品可直达原发行组");
            check(!Catalog.LocalSearch("陈奕迅 !","音乐").Any(m=>m.MusicGroup=="f9a5860a-dd8d-4d9e-9f74-f8a29a2f250f") &&
                !Catalog.LocalSearch("虚构姓名戊寅乙 ？","音乐").Any(m=>m.MusicGroup=="f9a5860a-dd8d-4d9e-9f74-f8a29a2f250f"),
                "标点和署名均需匹配");
            check(Catalog.LocalSearch("陶渊明 读《山海经》","书籍").FirstOrDefault()?.Wikidata=="Q18901833" &&
                Catalog.LocalSearch("市川昆 1976年版的《犬神家的一族》","影视").FirstOrDefault()?.Imdb=="tt0074691" &&
                !Catalog.LocalSearch("杜甫 读《山海经》","书籍").Any(m=>m.Wikidata=="Q18901833"),
                "作者加自带书名号的完整题名不会拆错署名");
            check(Catalog.LocalSearch("披头士乐队 摘录自电影《艰难的夜晚》","音乐").FirstOrDefault()?.MusicGroup=="686638a8-29d9-3f07-9f70-6ae7686ade89" &&
                Catalog.LocalSearch("披头士乐队 摘录自专辑《艰难的夜晚》","音乐").FirstOrDefault()?.MusicGroup=="7b07f9f1-677f-386a-a321-80b32b73f4b0",
                "人名结合限定词仍区分电影与专辑的发行组");
            var collections=Catalog.LocalSearch("Greatest Hits","音乐");
            check(collections.Count>16 && collections.Count<=48 &&
                collections.Skip(16).All(m=>Catalog.SearchRank("Greatest Hits",m)==8) &&
                Catalog.LocalSearch("reatest Hi","音乐").Count<=16,
                "多位音乐人的同名作品可以继续翻页，宽泛片段保持原来的候选上限");
            check(Catalog.LocalSearch("摘录自电影《艰难的夜晚》","音乐").Any(m=>m.MusicGroup=="686638a8-29d9-3f07-9f70-6ae7686ade89") &&
                Catalog.LocalSearch("摘录自专辑《艰难的夜晚》","音乐").Any(m=>m.MusicGroup=="7b07f9f1-677f-386a-a321-80b32b73f4b0"),
                "相近的作品题名保留书名号前的限定词");
            var director=new CreatorHit{Kind="影视",Name="甲"};
            var films=Catalog.OrderCredits(director,Array.Empty<Pick>(),new List<Pick>{
                new Pick{Kind="影视",Form="电影",Title="第一部",Local="虚构系列",Imdb="tt1234567",Year="2005"},
                new Pick{Kind="影视",Form="影视",Title="虚构系列",Url="https://www.wikidata.org/wiki/Q12"},
                new Pick{Kind="影视",Form="影视",Title="虚构系列",Url="https://www.wikidata.org/wiki/Q13"}});
            check(films.Count==3,"同名且无年份的独立编号不会被单部电影覆盖");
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
                new[]{"三里塚","三里冢第二道防线的人们"}.All(q=>Catalog.LocalSearch(q,"影视").Any(m=>
                    m.Name=="三里冢第二道防线的人们" && m.Original==ogawa.Title && m.Original.Contains("第二砦") &&
                    m.Key.StartsWith("/local/") && !Data.Filled(m.Imdb) && !Data.Filled(m.Wikidata))),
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
            {
                var co17=Catalog.LocalSearch("艾萨克·阿西莫夫 罗伯特·西尔柏格 《正子人》","书籍").FirstOrDefault();
                Require(co17?.Ol=="OL46375W" && co17.Who.Contains("阿西莫夫") && co17.Who.Contains("西尔柏格")
                    && !Catalog.LocalSearch("虚构姓名戊寅乙 罗伯特·西尔柏格 《正子人》","书籍").Any(m=>m.Ol=="OL46375W"),"按合著双方查作品，排除错误合作者");
                Require(Catalog.LocalCreators("諾蘭執導過哪些電影？","影视").FirstOrDefault()?.Id=="Q25191" &&
                    Catalog.LocalSearch("罗素兄弟《Avengers: Infinity War》","影视").Any(m=>m.Imdb=="tt4154756"),"问句与共同署名别名");
                var by17=Catalog.LocalSearch("奥尔加·托卡尔丘克《Czuly narrator》","书籍").FirstOrDefault();
                Require(by17?.Ol=="OL24165129W" && !Catalog.QueryExact(by17,"Czuly narrator"),"拉丁转写仅参与检索");
                var other17=new MatchItem{Kind="音乐",Form="音乐专辑",Name="Winter Pears",Who="Bryan Adams",Key="/album/abcdefgh12345678"};
                Require(Catalog.SearchRank("Ryan Adams《Winter Pears》",other17)==0,"显式姓名不能由另一人姓名的子串代替");
                const string ep17="e9b89622-1f6b-3919-8353-de8dfe5230fa";
                Require(Catalog.LocalSearch("https://musicbrainz.org/release-group/"+ep17,"音乐").Any(m=>m.Form=="EP" && m.MusicGroup==ep17) &&
                    Catalog.LocalSearch("Tricot 3","音乐").Any(m=>m.MusicGroup=="751a69b5-7a44-49d3-a1c2-fc620e6d4df9"),"独立EP发行组与数字专辑名");
                other17.Who="甲乙、丙丁";
                Require(!Catalog.AlbumTracks(other17,"1. 一束未眠的光").Any(),"不推断合署专辑中单曲的独唱归属");
                var author17=new CreatorHit{Kind="书籍",Name="示例作者",Id="Q98776545"};
                Pick Edition17(string id)=>Pick.From(new MatchItem{Kind="书籍",Form="书籍",Name="同名书",Who=author17.Name,
                    Key="/edition/"+id,Ol="OL98765W",Year="2003"});
                Require(Catalog.OrderCredits(author17,new[]{Edition17("OL98701M")},new List<Pick>{Edition17("OL98702M")}).Count==2,
                    "同名同年同原作的不同版本保留独立目录项");
            }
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
                var external=new Uri("https://itunes.apple.com/search?country=us&limit=30&entity=song&term=fixture");
                SourceTraffic.Store(external,response,bytes);
                Require(!SourceTraffic.CanShare(external) && SourceTraffic.Read(external,8)==null,
                    "公开目录范围外的请求不进入合并和短期缓存");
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
            var changedPage=Data.Copy(item);
            changedPage.Bgm="110111";
            var alternatePage=Data.Copy(changedPage);
            alternatePage.Bgm="110112";
            Require(!Catalog.SameSnapshotIdentity(changedPage,alternatePage),"Bangumi subject changed despite the same catalog key");
            var future=Data.Copy(item);
            future.SourceDay=DateTime.Today.AddDays(1).ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
            Require(Catalog.CommunityScore(future)==null,"future observations cannot supply current ratings");
            var mismatch=Data.Copy(old);
            mismatch.Scores[0].Scale=5;mismatch.Scores[0].Value=4.2m;
            Require(!Catalog.KeepPrevious(new Snapshot{Item=item},mismatch).Scores.Any(),"wrong Douban scale not used as fallback");
            var edition=new MatchItem{Kind="书籍",Form="书籍",Name="参考版样书",Key="/douban/book/3579",Douban="https://book.douban.com/subject/3579/"};
            var reference=new Snapshot{Item=edition,Date=old.Date,ReferenceEdition=true};
            reference.Scores.Add(new Rating{Site="豆瓣",Value=6.4m,Scale=10,Url=edition.Douban,Date=old.Date});
            Require(!Catalog.KeepPrevious(new Snapshot{Item=edition},reference).Scores.Any() &&
                Catalog.KeepPrevious(new Snapshot{Item=edition,ReferenceEdition=true},reference).Scores.Single().Date==old.Date,
                "reference ratings remain within the suggested edition");
            var ambiguous=Catalog.FromNeo(Catalog.Parse(@"{'type':'Movie','url':'/movie/aaaaaaaaaaaaaaaa','title':'雨夜空站','external_resources':[
                {'url':'https://movie.douban.com/subject/135790/'},{'url':'https://movie.douban.com/subject/135791/'}]}".Replace((char)39,(char)34)));
            Require(!Data.Filled(ambiguous.Douban),"do not choose a Douban subject by link order");
            using(var partialResponse=new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK))
            {
                SourceTraffic.Store(uri,partialResponse,new byte[]{123,91});
                Require(SourceTraffic.Read(uri,8)==null,"truncated search response cannot poison the next query");
            }
            var partialPage = new Snapshot { Status = "豆瓣 访问受限" };
            partialPage.Reviews.Add(new Clip { Kind = "长评", Site = "豆瓣", Text = "摘录示例" });
            var statusLine = Catalog.SourceOutcome(partialPage, "豆瓣");
            Require(Catalog.SourcePage(partialPage, "豆瓣")==null && statusLine.Contains("长评摘录 1") &&
                statusLine.Contains("访问受限"), "资料卡未就绪时保留先返回的评论和来源状态");
        }
        static void CheckPhoneTransfer()
        {
            // Synthetic network identities only. No physical interface is queried or contacted.
            System.Net.IPAddress IP(string address) => System.Net.IPAddress.Parse(address);
            PhoneNetwork Adapter(string id, string address, string gateway) => new PhoneNetwork {
                AdapterId=id, Address=IP(address), Mask=IP("255.255.255.0"), Gateway=IP(gateway), IsWifi=true
            };
            var first=Adapter("alpha","10.23.1.2","10.23.1.1");
            var wifi=Adapter("beta","10.23.2.2","10.23.2.1");
            var refreshed=Adapter("beta","10.23.2.2","10.23.2.1");
            var moved=Adapter("beta","10.23.2.2","10.23.2.254");
            Require(PhoneNetwork.Select(new List<PhoneNetwork>{first,refreshed},wifi)==1,
                "刷新网卡列表后保留用户选择");
            Require(!wifi.SameLink(moved) && PhoneNetwork.Select(new List<PhoneNetwork>{first,moved},wifi)==1,
                "网关变化时重新识别原网卡");
            Require(PhoneNetwork.HotspotCandidate(new[]{wifi},new[]{first,moved},false)==null,
                "出现多个新无线连接时不自动切换");

            var pairing=new PhonePairing(wifi);
            var now=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);
            var local=IP("10.23.2.9");
            var remote=IP("10.23.3.9");
            var another=IP("10.23.3.10");
            Require(pairing.Allowed(local) && !pairing.MayOpen(remote,now) &&
                pairing.OtherSubnet && pairing.Ask(remote,now)==null,"默认不接收其他网段的请求");
            pairing.Begin(now);
            Require(!pairing.MayOpen(IP("192.0.2.1"),now) && !pairing.MayOpen(System.Net.IPAddress.Loopback,now),
                "配对期间仍排除非局域网来源和本机回环");
            var pending=pairing.Ask(remote,now);
            Require(pending!=null && pending.Digits.Length==4 && pending.Digits.All(char.IsDigit) &&
                pairing.MayOpen(remote,now) && !pairing.Allowed(remote) && !pairing.MayOpen(another,now),
                "核对期间只接受一个配对请求，等待确认时不能上传");
            pairing.Cancel();
            Require(pairing.Pending(now)==null && !pairing.Approve(pending,now) && !pairing.Allowed(remote),
                "取消后原配对请求失效");
            pairing.Begin(now);
            var expired=pairing.Ask(remote,now);
            now=now.AddSeconds(60);
            Require(!pairing.Approve(expired,now) && !pairing.MayOpen(remote,now),"到期的配对请求不能获准");
            pairing.Begin(now);
            var current=pairing.Ask(remote,now);
            Require(!pairing.Approve(expired,now) && pairing.Approve(current,now) &&
                pairing.Allowed(remote) && pairing.Allowed(local) && !pairing.Allowed(another) &&
                !new PhonePairing(wifi).Allowed(remote),"只为当前会话允许经核对的额外设备");

            // Bind only to loopback, even when exercising the retry ports.
            var loop=new PhoneNetwork { Address=System.Net.IPAddress.Loopback, Mask=IP("255.0.0.0") };
            PhoneTransfer Open(int previous) => new PhoneTransfer(loop,(s,file)=>"未预期的文件",(s,text)=>{},60,previous);
            int oldPort;
            string oldKey;
            using(var old=Open(0))
            {
                oldPort=old.Port;
                oldKey=new Uri(old.Url).Fragment.Substring(1);
                Require(old.CheckLocal().GetAwaiter().GetResult() && !old.PageOpened && !old.Connected && !old.Reached,
                    "接收端自检不会误报手机已连接");
            }
            using(var retry=Open(oldPort))
            using(var http=new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler {
                UseProxy=false, AllowAutoRedirect=false, UseCookies=false
            }) { Timeout=TimeSpan.FromSeconds(5) })
            {
                var link=new Uri(retry.Url);
                Require(retry.Port!=oldPort && retry.Endpoint==link.Authority &&
                    link.Host==loop.Address.ToString(),"同网重试切换端口，界面只显示接收地址");
                var root=link.GetLeftPart(UriPartial.Authority);
                Require(http.GetStringAsync(root+"/?from=scanner").GetAwaiter().GetResult().Contains("选择照片") &&
                    !retry.Connected,"打开上传页及附加查询参数不会完成配对");
                int Ready(string key)
                {
                    using(var request=new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get,root+"/ready"))
                    {
                        request.Headers.Add("X-Session",key);
                        using(var response=http.SendAsync(request).GetAwaiter().GetResult())
                            return (int)response.StatusCode;
                    }
                }
                Require(Ready(oldKey)==403 && !retry.Connected,"新会话拒绝旧二维码");
                Require(Ready(link.Fragment.Substring(1))==200 &&
                    System.Threading.SpinWait.SpinUntil(()=>retry.Connected,2000) && !retry.InvalidLink,
                    "重试后可以用新二维码配对");
                using(var other=Open(oldPort))
                    Require(other.Port!=retry.Port && retry.CheckLocal().GetAwaiter().GetResult(),
                        "常用端口冲突时保留已有接收会话");
            }
        }

        static void CheckChineseCatalog()
        {
            var title=new Pick{Kind="书籍",Title="By Night in Chile",By="Roberto Bolaño",
                Item=new MatchItem{Kind="书籍",Ol="OL712021W",Wikidata="Q432236"}};
            Catalog.AttachBookName(title);
            Require(title.Local=="智利之夜" && title.PublishedLocalTitle,"按同一原作归并中外文题名");
            Require(Catalog.VerifiedBookEditions(title.Item,title.Title).Any(x=>x.Isbn=="9787208131033" &&
                x.Translator=="徐泉" && x.Year=="2018"),"原作和译本分别保留出版信息");
            Require(Catalog.BookTitle(new Pick{Kind="书籍",Title=title.Title,By="同名异作"})==null,
                "同名异作者不套用译名");
            title.Item.Wikidata="Q4777474";
            Require(Catalog.BookTitle(title)==null,"两个作品编号冲突时拒绝自动关联");
            var film=new Pick{Kind="影视",Title="Inception",Item=new MatchItem{Kind="影视",Wikidata="Q25188",Imdb="tt1375666"}};
            Require(Catalog.LocalFilmTitle(film)=="盗梦空间","影视按同一影片编号取中文名");
            film.Item.Imdb="tt0468569";
            Require(Catalog.LocalFilmTitle(film)==null,"拒绝冲突的影片编号");
            var hint=new Pick{Kind="影视",Title="Sample",Item=new MatchItem{Kind="影视",Wikidata="Q124819520",Imdb="tt6386412"}};
            Require(Catalog.TitleHint(hint)=="盗窃" && !hint.PublishedLocalTitle,"参考译名不冒充正式片名");
            hint.Kind="音乐";
            Require(Catalog.TitleHint(hint)==null,"音乐保留原题名");
        }
        static void CheckCinema()
        {
            string root = Path.Combine(Path.GetTempPath(),"journal-cinema-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                Work Film(string date, decimal? score, bool replay=false) => new Work {
                    Title="样片", Kind="影视", Form="电影", Cinema=true, ReRelease=replay,
                    Date=date, RecordedOn="2026-02-01", Score=score };
                bool Invalid(Work w)
                {
                    try { Data.Validate(w); return false; }
                    catch(InvalidDataException) { return true; }
                }
                var input=new TextBox();
                var picker=new CinemaPicker(input);
                picker.UpdateKind("影视","电影");
                Require(!picker.Cinema && !picker.ReRelease,"新记录默认不勾选影院和重映");
                picker.Replay.IsChecked=true;
                Require(picker.Cinema && picker.ReRelease,"重映一键联动影院");
                picker.Replay.IsChecked=false;
                Require(picker.Cinema && !picker.ReRelease,"取消重映保留影院");
                picker.Replay.IsChecked=true;
                picker.Theater.IsChecked=false;
                Require(!picker.Cinema && !picker.ReRelease,"取消影院同时取消重映");
                picker.Set(true,true);
                foreach(string kind in new[]{"书籍","音乐"})
                {
                    picker.UpdateKind(kind,null);
                    Require(!picker.Cinema && !picker.ReRelease && picker.Visibility==Visibility.Collapsed,kind+"不显示或保存影院标签");
                }
                foreach(string excluded in new[]{"电视剧","动画剧集","综艺",WorkTypes.Musical})
                    Require(!CinemaVisit.Eligible("影视",excluded),excluded+"不会误计观影场次");
                picker.UpdateKind("影视","电影");
                var first=Film("2024-02-29",8m);
                picker.Apply(first);
                Require(first.Cinema && first.ReRelease,"暂时切换识别结果后能还原勾选");
                first.ReRelease=false;
                var repeat=Experience.Again(first);
                Require(!repeat.Cinema && !repeat.ReRelease && repeat.Experiences.Single().Cinema &&
                    !repeat.Experiences[0].ReRelease && first.Experiences==null,"再记一次保留旧标记，新场次独立");
                repeat.Date="2024-12-31";repeat.Score=9m;repeat.RecordedAt=null;repeat.RecordedOn="2026-02-01";
                picker.Apply(repeat);
                var home=Experience.Again(repeat);
                home.Date="2024-12-31";home.Score=10;home.RecordedAt=null;home.RecordedOn="2026-02-01";
                Require(CinemaVisit.Summary(home)=="影院2场 · 重映1场" && !home.Cinema,"最近一次在家，作品库仍显示历史影院场次");
                var other=Film("2024-02-29",null);
                var later=Film("2025-01-01",0m,true);
                var book=new Work{Title="读本",Kind="书籍",Date="2024-03-01"};
                var lib=new Library{Works=new List<Work>{home,other,later,book,
                    Film("2024-3-12",8m),Film("2024年",7m),Film("",9m,true),Film("2024-02-30",6m)}};
                var rows=TrailEntry.Read(lib.Works);
                var year=new CinemaYear(rows,2024);
                Require(year.Rows.Length==3 && year.FilmCount==2 && year.Days==2 && year.RepeatFilms==1,"同名异片、多刷、闰日同日两场及居家记录分别统计");
                Require(year.ReReleaseCount==1 && year.ReReleases[11]==1 && year.Months[1]==2 && year.Months[11]==1,"按实际日期归月，重映计入影院总数且不重复");
                Require(year.Best.Single().Score==9m && year.Rated==2 && year.Average==8.5m,"均分排除未评场次，佳片按每部最后一次有效观影评分");
                Require(year.Undated.Length==4 && new CinemaYear(rows,2026).Rows.Length==0,"非完整日期进入待补，不借用记录日期");
                Require(new CinemaYear(rows,2025).Average==0m && new CinemaYear(rows,2023).Average==null,"区分零分和无评分");
                Require(new TrailSummary(rows,false,2026,"影视").Entries.Length==9,"原记录足迹仍保留所有体验");
                var view=new TrailSummary(rows,true,2024,null);
                Require(YearReview.Chapters(view,true,year).Single(x=>x.Key=="年度影院总结").Value==year.Chapter,"普通年报展示独立观影摘要");
                Require(!YearReview.Chapters(new TrailSummary(rows,true,2024,"书籍"),true,year).Any(x=>x.Key=="年度影院总结"),"书籍年报不混入影院");
                var library=new LibraryView(lib);
                Require(library.Find("影视","影院",0,WorkTypes.All).Count()==7 &&
                    library.Find(null,"重映",0,WorkTypes.All).Contains(home),"作品库可检索历史影院与重映");
                Require(rows.Count(new TrailQuery(TrailArea.Screenings,"重映").Matches)==3 &&
                    rows.Count(new TrailQuery(TrailArea.Screenings,"待补日期").Matches)==4,"观影标签搜索精确到场次");
                string path=Path.Combine(root,"library.json"), backup=Path.Combine(root,"all.ystbackup"),
                    html=Path.Combine(root,"notes.html"), share=Path.Combine(root,"work.ystshare");
                Data.Write(path,new Library{Works=new List<Work>{book}},false,true);
                Require(!File.ReadAllText(path).Contains("\"Cinema\"") && !Data.Read(path).Works.Single().Cinema,"旧记录缺少可选字段时仍兼容");
                Data.Write(path,lib,false,true);
                bool Roundtrip(Library sample) => sample.Works.First().Experiences[1].ReRelease &&
                    !sample.Works.First().Cinema && sample.Works[2].ReRelease &&
                    new CinemaYear(TrailEntry.Read(sample.Works),2024).Rows.Length==3;
                Require(Roundtrip(Data.Read(path)),"当前与历史影院标签写入后读回一致");
                JournalBackup.Export(backup,path,lib);
                Require(Roundtrip(JournalBackup.Read(backup)),"完整备份保留观影记录");
                PersonalArchive.Export(html,path,lib);
                Require(System.Net.WebUtility.HtmlDecode(File.ReadAllText(html)).Contains("影院 · 重映"),"私人手记归档保留重映标签");
                File.WriteAllBytes(share,SharePackage.LibraryBytes(lib));
                var shared=SharePackage.ReadFile(share);
                Require(!TrailEntry.Read(shared.Works).Any(e=>e.Cinema || e.ReRelease) &&
                    shared.Works.First().Experiences.Count==2 && Roundtrip(lib),"普通分享不传递观影标签，也不改动原记录");
                var malformed=Data.Copy(home);
                malformed.Experiences[1].Cinema=false;
                Require(Invalid(malformed),"历史重映必须同时标为影院");
                malformed=Data.Copy(home); malformed.Kind="书籍";malformed.Form=null;
                Require(Invalid(malformed),"分类不适用时拒绝残留观影记录");
                CinemaVisit.ClearInvalid(malformed);
                Require(!Invalid(malformed) && malformed.Experiences[1].Score==9m && Roundtrip(lib),"确认更改分类后只清除副本中的观影标签");
            }
            finally { Directory.Delete(root,true); }
        }

        static void CheckLibraryViews() {
            var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            UI.Resources(app);
            CheckCinema();
            System.Threading.SynchronizationContext.SetSynchronizationContext(
                new System.Windows.Threading.DispatcherSynchronizationContext(app.Dispatcher));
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
            Require(lines.SelectMany(x=>x).Take(rows.Length).SequenceEqual(rows) && lines.Count>1 &&
                lines.SelectMany(x=>x).Skip(rows.Length).All(x=>x==null), "cover grid retains works and order");
            int visible = Elements<Button>(list).Count(x=>x.Tag is string);
            Require(visible>0 && visible<rows.Length, "cover grid renders a limited viewport");
            Layout(765);
            Require(list.Items.Count>lines.Count, "cover grid reflows in a narrow window");
            Elements<TextBox>(root).First().Text=data.Works[37].Title;
            WaitForLibrary(root,()=>list.Items.Count==1 && list.Items[0] is List<Row> line &&
                line[0]?.Id==data.Works[37].Id && line.Skip(1).All(x=>x==null));
            Layout(765);
            void CheckStars(string view) {
                var rating=(DrawingImage)CardArtwork.Rating(6.1m);
                var stars=((DrawingGroup)rating.Drawing).Children.OfType<DrawingGroup>()
                    .Select(g=>g.Children.OfType<GeometryDrawing>().Single().Brush).ToArray();
                Require(rating.IsFrozen && Elements<Image>(root).Any(i=>i.Source==rating) &&
                    stars.Length==5 && stars.Take(3).All(b=>b==stars[0]) && stars[0]!=stars[4] &&
                    stars[3] is LinearGradientBrush partial && partial.GradientStops.Count==2 &&
                    partial.GradientStops.All(point=>Math.Abs(point.Offset-.05)<1e-9) &&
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
            Click("我的足迹");
            Layout(765);
            WaitForLibrary(root,()=>
            {
                Layout(765);
                return Elements<Button>(root).Any(b=>AutomationProperties.GetName(b)=="审美画像" && b.IsEnabled);
            });
            Click("审美画像");
            Button Distribution() => Elements<Button>(root).FirstOrDefault(b=>AutomationProperties.GetName(b).StartsWith("查看分布 · "));
            WaitForLibrary(root,()=>{ Layout(765);return Distribution()!=null; });
            Require(!Elements<Button>(root).Any(b=>AutomationProperties.GetName(b)=="查看明细"),"画像内按分组进入记录");
            Click(AutomationProperties.GetName(Distribution()));
            WaitForLibrary(root,()=>{ Layout(765);return Elements<Button>(root).Any(b=>AutomationProperties.GetName(b).StartsWith("查看足迹 · ")); });
            Click("‹  返回画像");
            WaitForLibrary(root,()=>{ Layout(765);return Distribution()!=null; });
            Click("记录足迹");
            bool Selected(string name) => Elements<Button>(root).Any(b=>AutomationProperties.GetName(b)==name &&
                AutomationProperties.GetItemStatus(b)=="已选择");
            WaitForLibrary(root,()=>{ Layout(765);return Selected("记录足迹"); });
            Click("体验足迹");
            WaitForLibrary(root,()=>{ Layout(765);return Selected("体验足迹"); });
            Require(!Selected("记录足迹") && !Selected("审美画像"), "体验足迹单独切换");
            Click("记录足迹");
            WaitForLibrary(root,()=>{ Layout(765);return Selected("记录足迹"); });
            Layout(765);
            Click("全部作品");
            Layout(765);
            Require(Elements<ListBox>(root).Any(),"从足迹回到作品库");
            CheckReadingCopy();
            desk.Close();
            UI.Resources(app,true);
            Require(UI.NightArt.Value.IsFrozen && UI.NightArt.Value.ImageSource.Width>0, "offline night illustration");
            app.Shutdown();
        }
        [STAThread] static void Main(string[] args) {
            try { Run(args); }
            catch (Exception ex)
            {
                for(var e=ex;e!=null;e=e.InnerException)
                    Console.Error.WriteLine(e.GetType().Name+" "+e.Message+"\n"+e.StackTrace);
                Environment.ExitCode=1;
            }
        }
        static void Run(string[] args) {
            if (!args.Contains("--nine-model")) Catalog.CheckCreditLoading(Require);
            CheckNineModel();
            if (args.Contains("--nine-model")) return;
            CheckPhoneTransfer();
            CheckChineseCatalog();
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
            CheckOrganization();
            CheckTrailPortrait();
            CheckTrails();
            CheckLibraryView(Require);
            CheckSearchAndCredits();
            CheckShortTitles(Require);
            CheckSourceContinuity();
            CheckLibraryViews();
        }
    }
}
