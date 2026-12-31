using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Json = System.Collections.Generic.Dictionary<string,object>;

namespace Journal
{
    static partial class Catalog
    {
        static async Task<Json> DirectoryJson(string url,CancellationToken t,int seconds=6) =>
            Parse(Encoding.UTF8.GetString(await Bytes(url,t,seconds:seconds,limit:3500000).ConfigureAwait(false)));
        static async Task<List<T>> Partial<T>(Func<Task<List<T>>> run,CancellationToken t)
        {
            try { return await run().ConfigureAwait(false); }
            catch { t.ThrowIfCancellationRequested(); return new List<T>(); }
        }

        // A timeout belongs to the slow source, not its healthy siblings. Navigation cancellation still propagates.
        static async Task<List<T>> Within<T>(int seconds,CancellationToken parent,Func<CancellationToken,Task<List<T>>> run)
        {
            using(var b=CancellationTokenSource.CreateLinkedTokenSource(parent)) { b.CancelAfter(TimeSpan.FromSeconds(seconds));
                return await Partial(()=>run(b.Token),parent).ConfigureAwait(false); }
        }
        static readonly char[] nameSeparators={' ','.','\t','\u00a0','\u3000'};
        static readonly char[] givenSeparators=nameSeparators.Concat(new[]{'-'}).ToArray();
        // Never match "K. Kurosawa" on the K inside the surname itself. Only a
        // spelled-out surname and the ordered initials of the given names count.
        // A suggestion scores below 4 so online name checks remain available.
        static int InitialRank(SearchText query,CreatorHit hit,NameTerms terms)
        {
            string family=query.InitialSurname;
            if(Array.IndexOf(terms.Keys,query.Key)>=0)return 8;
            bool alias=Array.IndexOf(terms.Keys,family)>=0;
            // Do not initialize fuzzy spelling indexes just to test initials.
            bool possible=alias;
            foreach(var key in terms.Keys)
            {
                if(key.Length<=family.Length)continue;
                if(key.StartsWith(family,StringComparison.Ordinal) || key.EndsWith(family,StringComparison.Ordinal) ||
                    SearchText.LatinSpelling(key).EndsWith(family,StringComparison.Ordinal)){possible=true;break;}
            }
            if(!possible)return 0;
            int count=query.Key.Length-family.Length;
            bool Matches(string name,bool original)
            {
                int split=name.LastIndexOfAny(nameSeparators);
                if(split<=0)return false;
                string last=PersonKey(name.Substring(split+1));
                if(last!=family && SearchText.LatinSpelling(last)!=family &&
                    // A verified alternative surname can differ by a spelling
                    // variant, e.g. Dostoevsky and Dostoyevsky.
                    !(alias && original && new SearchText(family).Near(last)>0))return false;
                var words=name.Substring(0,split).Split(givenSeparators,StringSplitOptions.RemoveEmptyEntries);
                if(words.Length<count)return false;
                for(int i=0;i<count;i++)if(PersonKey(words[i]).FirstOrDefault()!=query.Key[i])return false;
                return true;
            }
            foreach(var raw in hit.Names())
            {
                var name=UnlabelledName(raw);
                int comma=name.IndexOf(',');
                if(comma>0 && name.IndexOf(',',comma+1)<0)
                    name=name.Substring(comma+1)+" "+name.Substring(0,comma);
                if(Matches(name,raw==hit.Original))return 3;
                if(raw==hit.Original && PublishedDirectorSpelling(hit)!=null)
                {
                    int first=name.IndexOf(' ');
                    if(first>0 && Matches(name.Substring(first+1)+" "+name.Substring(0,first),false))return 3;
                }
            }
            return 0;
        }
        internal static int PersonRank(SearchText query,CreatorHit h)
        {
            if(query.Key.Length==0)return 0;
            var terms=CreatorNames(h);
            if(query.InitialSurname!=null && (h.Kind=="影视" || h.Kind=="书籍"))
                return InitialRank(query,h,terms);
            int rank=2*query.Rank(terms.Keys);
            if(rank==8)return rank;
            var suggestions=terms.Suggestions.Value;
            if(suggestions.Hints.Length>0)rank=Math.Max(rank,Math.Min(7,2*query.Rank(suggestions.Hints)));
            return rank>0?rank:query.Near(suggestions.Parts);
        }
        // Preserve original spellings for people whose page has no English or Chinese label.
        static async Task<List<Json>> PersonEntities(IEnumerable<string> ids,string language,CancellationToken token)
        {
            var safe=ids.Where(id=>Is(id,@"^Q[1-9][0-9]{0,12}$")).Distinct().Take(7).ToArray();
            if(safe.Length==0 || !PublicOptions.Enabled("www.wikidata.org"))return new List<Json>();
            var languages=new[]{language,"zh","zh-hans","zh-hant","zh-hk","zh-tw","en","mul","ja","ko","fr","de","es","ru","it","pt","ar","hu","pl","th","hi"}.Distinct();
            var url="https://www.wikidata.org/w/api.php?action=wbgetentities&format=json&props=claims%7Clabels%7Caliases%7Cdescriptions&languages="+E(string.Join("|",languages))+"&ids="+E(string.Join("|",safe));
            return Entities(await DirectoryJson(url,token,8).ConfigureAwait(false)).Where(e=>safe.Contains(S(e,"id"))).ToList();
        }

        // Wikibase name lookup can miss a surname in the middle of a title. Wikipedia title search supplies IDs, not inferred names.
        static async Task<List<Json>> NamedEntities(string query,CancellationToken t,bool people)
        {
            if(!PublicOptions.Enabled("www.wikidata.org"))return new List<Json>();
            var lang=people?PersonLanguage(query):ChineseTitles.Chinese(query)?"zh":"en";
            var forms=new[]{query,people?System.Text.RegularExpressions.Regex.Replace(query,@"(?<=[\u3400-\u9fff])\s+(?=[\u3400-\u9fff])","·"):query}.Distinct();
            if(people)
            {
                var signatures=Signatures(query).Take(2).ToList();
                if(signatures.Count==1 && signatures[0].Length>1)forms=signatures[0].Take(2);
            }
            var nameGroups=await Task.WhenAll(forms.Select(form=>Within(6,t,async ct=>Rows(await DirectoryJson("https://www.wikidata.org/w/api.php?action=wbsearchentities&format=json&limit=7&language="+(people?PersonLanguage(form):lang)+"&uselang="+lang+"&search="+E(form),ct).ConfigureAwait(false),"search").ToList()))).ConfigureAwait(false);
            var names=nameGroups.SelectMany(g=>g).GroupBy(n=>S(n,"id")).Select(g=>g.First()).Take(7).ToList();
            var ids=names.Select(n=>S(n,"id")).ToList();
            // Search reports the matching alias even when that language variant is absent from wbgetentities.
            void AddMatch(Json e,string text){if(Data.Filled(text))e["matchedName"]=text;}
            var entries=await Within(8,t,ct=>people?PersonEntities(ids,lang,ct):Wd(ids.Take(7),ct,aliases:true)).ConfigureAwait(false);
            foreach(var e in entries)
            {
                var hit=names.FirstOrDefault(n=>S(n,"id")==S(e,"id"));
                AddMatch(e,First(S(Obj(hit,"match"),"text"),people?S(hit,"label"):null));
                if(people && Data.Filled(S(hit,"description")))e["matchedDescription"]=S(hit,"description");
            }
            // Preserve an explicitly described creator if only the heavier entity request failed.
            // The directory will query by this ID, never by a guessed spelling.
            if(people)foreach(var n in names.Where(n=>entries.All(e=>S(e,"id")!=S(n,"id")))){
                var e=new Json{{"id",S(n,"id")},{"labels",new Json{{lang,new Json{{"value",S(n,"label")}}}}},{"descriptions",new Json{{lang,new Json{{"value",S(n,"description")}}}}},{"fromNameIndex",true}};
                AddMatch(e,S(Obj(n,"match"),"text"));entries.Add(e); }
            return entries;
        }
        static string EntityName(Json w,params string[] langs)=>langs.SelectMany(l=>l=="en"?new[]{"en","mul"}:new[]{l}).Select(l=>S(Obj(Obj(w,"labels"),l),"value")).FirstOrDefault(Data.Filled);
        static IEnumerable<string> EntityNames(Json e) => (Obj(e,"labels")??new Json()).Values.OfType<Json>().Select(x=>S(x,"value"))
            .Concat(new[]{S(e,"matchedName")}).Concat((Obj(e,"aliases")??new Json()).Keys.SelectMany(k=>Rows(Obj(e,"aliases"),k).Select(a=>S(a,"value")))).Where(Data.Filled).Distinct();

        internal static async Task<List<Json>> PeopleLookup(string q,CancellationToken t,SearchReport report=null)
        {
            var previous=searchReport.Value;searchReport.Value=report??previous;
            try{
                t.ThrowIfCancellationRequested();
                if(!PublicOptions.Enabled("www.wikidata.org") || !Data.Filled(PersonKey(q)) || CreatorLink(q) || TryCreatorReference(q,out _,out _))return new List<Json>();
                return await Within(10,t,ct=>NamedEntities(PersonQuery(q),ct,true)).ConfigureAwait(false);
            }
            finally{searchReport.Value=previous;}
        }
        static List<CreatorHit> WikiCreators(IEnumerable<Json> candidates,string kind)
        {
            var a=new List<CreatorHit>();
            foreach(var p in candidates)
            {
                var roles=Claims(p,"P106").ToArray(); var id=S(p,"id"); var apple=RefId(p,"P2850");
                var desc=EntityDescription(p); var human=Claims(p,"P31").Contains("Q5") || p.ContainsKey("fromNameIndex");
                if(kind=="影视" && (!human || !DirectorOccupation(roles,desc))) continue;
                if(kind=="书籍" && (!human || !roles.Intersect(new[]{"Q36180","Q482980","Q6625963","Q49757","Q214917"}).Any() && !Is(desc,@"(?i)\b(?:writer|author|novelist|poet|playwright|essayist|mangaka)\b|作家|诗人|詩人|小说家|小說家|漫画家|漫畫家|散文家|小説家|著作家|소설가|작가|писатель|écrivain|romancier"))) continue;
                string music=null;
                if(kind=="音乐")
                {
                    if(Guid.TryParseExact(RefId(p,"P434"),"D",out var artistId))music="MB"+artistId.ToString("N");
                    if(!Is(apple,@"^[1-9]\d{0,12}$"))apple=music;
                    if(!Data.Filled(apple))
                    {
                        if(!human && !Claims(p,"P31").Intersect(new[]{"Q215380","Q2088357","Q5741069"}).Any())continue;
                        if(!Is(id,@"^Q[1-9]\d{0,12}$") || !roles.Intersect(new[]{"Q177220","Q639669"}).Any() && !Is(desc,@"(?i)\b(?:singer|musician|rapper|musical group|rock band|pop band|pianist|guitarist)\b|歌手|音乐人|音樂人|乐队|樂隊|歌唱家|音乐家|音樂家|バンド|가수|음악가"))continue;
                        apple=id;
                    }
                }
                var key=kind=="音乐"?apple:id;
                var hit=new CreatorHit{Id=key,Kind=kind,Name=First(EntityName(p,"zh-hans","zh","zh-hant","en","ja","ko","fr","de","es"),S(p,"matchedName"),EntityNames(p).FirstOrDefault()),MusicBrainzId=music,WikidataId=id,
                    Original=EntityName(p,"en","ja","ko"),Info=First(desc,"Wikidata · "+kind+"创作者"),Aliases=EntityNames(p).Take(100).ToArray(),
                    OpenLibraryIds=kind=="书籍"?Claims(p,"P648").Where(AuthorId).ToArray():null};
                var known=KnownCreatorId(key,kind)??KnownCreatorId(music,kind);
                if(known!=null)
                {
                    if(!SamePerson(known,hit))continue;
                    hit=MergePerson(known,hit);
                }
                if(Data.Filled(hit.Name))a.Add(hit);
            }
            return a;
        }
        static async Task<List<CreatorHit>> WikiPeople(string query,string kind,CancellationToken t,Task<List<Json>> shared=null)
        {
            return WikiCreators(await (shared??PeopleLookup(query,t)).ConfigureAwait(false),kind);
        }
        static string EntityDescription(Json p)
        {
            var labels=Obj(p,"descriptions")??new Json();
            return First(S(Obj(labels,"zh"),"value"),S(Obj(labels,"en"),"value"),S(p,"matchedDescription"),
                labels.Values.OfType<Json>().Select(x=>S(x,"value")).FirstOrDefault(Data.Filled));
        }

        // Start from the creator ID and the credit property, not P800 (a small selection of notable works).
        static async Task<List<Pick>> SignedWorks(CreatorHit h,CancellationToken t)
        {
            var a=new List<Pick>();
            if(!Is(h.Id,@"^Q[1-9]\d{0,12}$")) return a;
            bool books=h.Kind=="书籍"; string prop=books?"P50":"P57", external=books?"P648":"P345";
            var q="SELECT ?w ?label ?cn (SAMPLE(?native) AS ?original) (MIN(YEAR(?date)) AS ?year) (IF(COUNT(DISTINCT ?ext)=1,SAMPLE(?ext),\"\") AS ?id) WHERE { { SELECT DISTINCT ?w ?links WHERE { ?w wdt:"+prop+" wd:"+h.Id+" . OPTIONAL{?w wikibase:sitelinks ?links} } ORDER BY DESC(?links) ?w LIMIT 300 } OPTIONAL{?w wdt:P1476 ?native} OPTIONAL{?w wdt:P577 ?date} OPTIONAL{?w wdt:"+external+" ?ext "+(books?"FILTER(STRENDS(?ext,\"W\"))":"")+"} SERVICE wikibase:label {bd:serviceParam wikibase:language \"en,es,de,fr,it,ja,ru,zh,mul\" . ?w rdfs:label ?label .} OPTIONAL{?w rdfs:label ?z FILTER(LANG(?z)=\"zh\")} OPTIONAL{?w rdfs:label ?s FILTER(LANG(?s)=\"zh-hans\")} OPTIONAL{?w rdfs:label ?v FILTER(LANG(?v)=\"zh-hant\")} BIND(COALESCE(?s,?z,?v) AS ?cn) } GROUP BY ?w ?label ?cn ?links ORDER BY DESC(?links) ?w";
            var data=await DirectoryJson("https://query.wikidata.org/sparql?format=json&query="+E(q),t,14).ConfigureAwait(false);
            foreach(var row in Rows(Obj(data,"results"),"bindings"))
            {
                string V(string k)=>S(Obj(row,k),"value"); string id=G(V("w"),@"/(Q[1-9]\d*)$");
                var title=First(V("label")==id?null:V("label"),V("original"),V("cn")); if(!Data.Filled(id)||!Data.Filled(title)) continue;
                a.Add(books?AuthorPick(h,id,V("id"),title,V("cn"),V("year")):new Pick{Kind="影视",Form="影视",Title=title,Local=V("cn"),PublishedLocalTitle=ChineseTitles.Chinese(V("cn")),By=First(h.Original,h.Name),
                    Imdb=Is(V("id"),@"^tt\d{6,12}$")?V("id"):null,Year=V("year"),Url="https://www.wikidata.org/wiki/"+id});
                OriginalTitle(a[a.Count-1],V("original"));
            }
            return a;
        }

        // Independent Wikidata API path when the SPARQL service is unavailable. A title snippet is not a label:
        // first fetch IDs by the exact statement, then request their typed labels in batches of at most 50.
        static async Task<List<Pick>> StatementIndex(CreatorHit h,CancellationToken t)
        {
            if(!Is(h.Id,@"^Q[1-9]\d{0,12}$"))return new List<Pick>();
            bool book=h.Kind=="书籍"; var api="https://www.wikidata.org/w/api.php?format=json&";
            var j=await DirectoryJson(api+"action=query&list=search&srnamespace=0&srprop=&srlimit=150&srsearch="+E("haswbstatement:"+(book?"P50":"P57")+"="+h.Id),t).ConfigureAwait(false);
            var ids=Rows(Obj(j,"query"),"search").Select(row=>S(row,"title")).Where(id=>Is(id,@"^Q[1-9]\d*$")).Distinct().ToArray();
            var locales=book ? "zh%7Czh-hans%7Czh-hant" : E(string.Join("|",filmLanguages));
            var portions=Enumerable.Range(0,(ids.Length+49)/50).Select(i=>Partial(async ()=>{
                var entities=Entities(await DirectoryJson(api+"action=wbgetentities&props=labels&languages=en%7C"+locales+"%7Ces%7Cfr%7Cde%7Cit%7Cja%7Cru&ids="+E(string.Join("|",ids.Skip(i*50).Take(50))),t).ConfigureAwait(false));
                var picks=new List<Pick>(); foreach(var w in entities){ var id=S(w,"id"); var cn=book?EntityName(w,"zh-hans","zh","zh-hant"):FilmLabel(w);
                    var title=EntityName(w,"en","es","fr","de","it","ja","ru","zh-hans","zh","zh-hant")??cn;
                    if(!ids.Contains(id)||!Data.Filled(title)) continue;
                    picks.Add(book?AuthorPick(h,id,null,title,cn,null):new Pick{Kind="影视",Form="影视",Title=title,Local=cn,PublishedLocalTitle=ChineseTitles.Chinese(cn),By=First(h.Original,h.Name),Url="https://www.wikidata.org/wiki/"+id}); }
                return picks;
            },t)); return (await Task.WhenAll(portions).ConfigureAwait(false)).SelectMany(x=>x).ToList();
        }
        static async Task<List<Pick>> SignedDirectory(CreatorHit h,CancellationToken t)
        {
            if(h.LocalOnly || !Is(h.Id,@"^Q[1-9]\d{0,12}$") || !PublicOptions.Enabled("www.wikidata.org"))return new List<Pick>();
            var main=PublicOptions.Enabled("query.wikidata.org") ? await Within(10,t,ct=>SignedWorks(h,ct)).ConfigureAwait(false) : new List<Pick>();
            if(main.Count>0){h.DirectoryStatus="Wikidata 署名目录 "+main.Count+" 项（单次上限 300）";return main;}
            var backup=await Within(9,t,ct=>StatementIndex(h,ct)).ConfigureAwait(false);
            h.DirectoryStatus=backup.Count>0?"Wikidata 署名索引 "+backup.Count+" 项（备用目录，单次上限 150）":null;
            return backup;
        }
        static IEnumerable<string> ReleaseYears(Json w) => Rows(Obj(w,"claims"),"P577").Where(c=>S(c,"rank")!="deprecated")
            .Select(c=>Obj(Obj(Obj(c,"mainsnak"),"datavalue"),"value")).Where(v=>int.TryParse(S(v,"precision"),out var p)&&p>=9)
            .Select(v=>G(S(v,"time"),@"^\+(\d{4})-")).Where(Data.Filled);
        static bool AliasIdentity(Json w,MatchItem m)
        {
            if(m.Kind=="书籍")return true; // Shared title alias only, not an assertion that editions or their scores are interchangeable.
            if(m.Kind=="影视")
            {
                if(m.ImdbChoices!=null || Data.Filled(m.Wikidata) && S(w,"id")!=m.Wikidata)return false;
                if(Data.Filled(m.Imdb) && Claims(w,"P345").Any() ||
                    Data.Filled(m.Douban) && Claims(w,"P4529").Any())return FilmEvidence(m,w);
            }
            if(!Data.Filled(m.Year)||!ReleaseYears(w).Contains(m.Year))return false;
            if(m.Kind=="影视")return true;
            var types=Claims(w,"P31").ToArray(); var form=WorkTypes.FromMatch(m);
            return form=="专辑" && (types.Contains("Q482994") || types.Contains("Q208569")) || form=="单曲" && (types.Contains("Q7366") || types.Contains("Q7302866") || types.Contains("Q134556"));
        }
        internal static bool DirectoryOnly(MatchItem m) => m!=null && m.Key!=null && (m.Key.StartsWith("/local/") || m.Key.StartsWith("/wd/")) &&
            !new[]{m.Douban,m.Imdb,m.Ol,m.Isbn,m.Rym,m.Bgm,m.MusicGroup}.Any(Data.Filled);
        internal static string SourceLabel(MatchItem m) => Data.Filled(m?.MusicGroup)?"MusicBrainz 发行组目录": m?.Key?.StartsWith("/edition/")==true?"Open Library 出版版本": m?.Key?.StartsWith("/local/")==true && Data.Filled(m.Wikidata) ? "Wikidata 作品目录" : DirectoryOnly(m)?(m.Key.StartsWith("/wd/")?"Wikidata 原作书目":"本地目录")+" · 未确认平台版本":
            string.Join(" · ",new[]{NeoKey(m.Key,m.Kind)?"NeoDB":null,Data.Filled(m.Douban)?"豆瓣条目":null,
                Data.Filled(m.Imdb)?"IMDb":null,Data.Filled(m.Ol)?"Open Library 原作":null,Data.Filled(m.Bgm)?"Bangumi":null,
                Data.Filled(m.Anilist)?"AniList":null, Data.Filled(m.Rym)?"RYM 条目":null, m.Key.StartsWith("/ebook/")?"Apple Books":m.Key.StartsWith("/song/")||m.Key.StartsWith("/apple/")?"Apple Music":null,
                m.Community.HasValue && m.CommunityVotes>0?"NeoDB "+Data.F(m.Community.Value)+"/10":null}.Where(Data.Filled));
        internal static int Evidence(MatchItem m) => (DirectoryOnly(m)?0:4)+(Data.Filled(m.Douban)?3:0)+(m.CommunityVotes>0?3:0)+(AllowedCover(m.Pic)?1:0);
        internal static string LookupTitle(string title)
        {
            var s=(title??"").Trim(); return s.Length>=2 && s.StartsWith("《") && s.EndsWith("》")?s.Substring(1,s.Length-2).Trim():s;
        }
        internal static bool QueryExact(MatchItem m,string q)
        {
            if(!Data.Filled(q))return false;
            var key=SearchKey(q);
            return key.Length>0 && Titles(m).Any(n=>SearchKey(n)==key);
        }
        static int QueryRank(SearchText text,MatchItem m)
        {
            if(text.Key.Length==0)return 0;
            if(text.Reference!=null)return ReferenceMatch(text.Reference,m)?12:0;
            var titles=Titles(m).Select(SearchText.TitleKey).ToArray();
            if(Array.IndexOf(titles,text.Key)>=0 && (!text.HasCredit || Titles(m).Any(text.LiteralTitle)))return 8;
            return ScoreTerms(text,m,titles,WorkCreators(m),SearchHints(m.SearchAliases,titles));
        }
        static string[] WorkCreators(MatchItem m)
        {
            var creators=LookupNames(m.Who,m.Kind,true);
            return m.Kind=="书籍" ? creators.Concat(new[]{m.Publisher,m.Translator}.Where(Data.Filled).Select(SearchKey)).ToArray() : creators;
        }
        static int ScoreTerms(SearchText text,MatchItem m,string[] titles,string[] creators,string[] hints)
        {
            if(text.HasCredit && Titles(m).Any(name=>text.SpacedQuote(name,creators)))return 8;
            return text.WorkRank(titles,creators,hints);
        }
        static async Task<List<MatchItem>> NeoPage(string q,string kind,string category,CancellationToken t,int seconds)
        {
            var param=category==null?"":"&category="+category;
            var j=await DirectoryJson(Neo+"/api/catalog/search?query="+E(q)+param,t,seconds).ConfigureAwait(false);
            return Rows(j).Select(FromNeo).Where(m=>m!=null && (kind==null||kind==m.Kind)).Take(24).ToList();
        }
        static async Task<List<MatchItem>> NeoMatches(string q,string kind,CancellationToken t,int seconds=5)
        {
            if(kind=="影视")
            {
                var groups=await Task.WhenAll(new[]{"movie","tv"}.Select(category=>
                    Partial(()=>NeoPage(q,kind,category,t,seconds),t))).ConfigureAwait(false);
                return groups.SelectMany(group=>group).ToList();
            }
            return await NeoPage(q,kind,kind=="书籍"?"book":kind=="音乐"?"music":null,t,seconds).ConfigureAwait(false);
        }
        // An alias requires a matching title and a creator match or an exact film ID.
        static async Task<List<MatchItem>> TranslatedWorks(string q,string kind,CancellationToken t)
        {
            var entities=await NamedEntities(q,t,false).ConfigureAwait(false);
            var queryKey=SearchKey(q);
            var works=entities.Where(w=>EntityNames(w).Any(n=>SearchKey(n)==queryKey)).Select(w=>new {w,
                Kind=Claims(w,"P57").Any()?"影视":Claims(w,"P50").Any()?"书籍":Claims(w,"P175").Any()?"音乐":null})
                .Where(x=>x.Kind!=null && (kind==null||kind==x.Kind)).Take(3).ToList();
            var authors=await Wd(works.SelectMany(x=>Claims(x.w,x.Kind=="书籍"?"P50":x.Kind=="影视"?"P57":"P175").Take(2)),t,aliases:true).ConfigureAwait(false);
            var groups=await Task.WhenAll(works.Select(async x=>{
                var w=x.w; var labels=EntityNames(w).Take(75).ToArray();
                var ids=Claims(w,x.Kind=="书籍"?"P50":x.Kind=="影视"?"P57":"P175").ToArray(); var by=authors.Where(p=>ids.Contains(S(p,"id"))).ToList();
                var cn=x.Kind=="影视"?FilmLabel(w):EntityName(w,"zh-hans","zh","zh-hant");
                if(x.Kind=="影视")
                {
                    // A regional release name can be absent from the current
                    // Wikidata labels. Only borrow it from a verified paired ID.
                    if(cn==null && !Claims(w,"P345").Distinct().Skip(1).Any())
                        cn=FindFilmName(RefId(w,"P345"),S(w,"id"))?.Name;
                    if(Data.Filled(cn) && !labels.Contains(cn))labels=new[]{cn}.Concat(labels).Take(75).ToArray();
                }
                var names=labels.Select(SearchKey).ToArray();
                var en=EntityName(w,"en"); string alt=ChineseTitles.Chinese(q)?en:cn;
                var results=new List<MatchItem>();
                if(Data.Filled(alt) && SearchKey(alt)!=queryKey && SearchAvailable("neodb.social"))
                {
                    var sources=await Partial(()=>NeoMatches(alt,x.Kind,t),t).ConfigureAwait(false);
                    var credits=new HashSet<string>(by.SelectMany(EntityNames).Select(PersonKey));
                    foreach(var m in sources.Where(m=>Titles(m).Any(n=>names.Contains(SearchKey(n))) && AliasIdentity(w,m)))
                    {
                        bool exactFilm=x.Kind=="影视" && FilmEvidence(m,w);
                        if(!exactFilm && !(m.Who??"").Split('、').Any(c=>credits.Contains(PersonKey(c))))continue;
                        if(exactFilm && cn!=null && !ChineseTitles.Chinese(m.ChineseName) && !ChineseTitles.Chinese(m.Name))
                            m.ChineseName=cn;
                        m.Aliases=Titles(m).Concat(labels).Distinct().Take(100).ToArray(); results.Add(m);
                    }
                }
                // A work ID identifies the work, not an arbitrary translation / reissue. Keep it distinct from editions.
                if(x.Kind=="书籍" && by.Any())
                {
                    var author=new CreatorHit{Name=EntityName(by[0],"zh-hans","zh","en")};
                    var p=AuthorPick(author,S(w,"id"),RefId(w,"P648"),First(en,cn,q),cn,null);
                    p.Item.Aliases=labels; results.Add(p.Item);
                }
                else if(x.Kind=="影视" && Is(RefId(w,"P345"),@"^tt\d{6,12}$"))
                {
                    var id=RefId(w,"P345"); results.Add(new MatchItem{Kind="影视",Form="影视",Name=First(cn,en,q),Original=en,ChineseName=cn,Aliases=labels,
                        Year=ReleaseYears(w).OrderBy(y=>y).FirstOrDefault(),
                        Imdb=id,Key="/imdb/"+id,Wikidata=S(w,"id"),Who=by.Any()?EntityName(by[0],"zh-hans","zh","en"):null});
                }
                return results;
            })).ConfigureAwait(false);
            return groups.SelectMany(g=>g).ToList();
        }
    }
}
