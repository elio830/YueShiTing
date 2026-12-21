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
        internal static int PersonRank(SearchText query,CreatorHit h)
        {
            if(query.Key.Length==0)return 0;
            var keys=h.Names().Select(PersonKey).Where(Data.Filled).ToArray();
            var parts=h.Names().SelectMany(n=>System.Text.RegularExpressions.Regex.Split(n,@"[\s·・•‧]+"))
                .Select(PersonKey).Where(n=>n.Length>=3).ToArray();
            return Math.Max(2*query.Rank(keys),query.Near(keys.Concat(parts).ToArray()));
        }
        // Wikibase name lookup can miss a surname in the middle of a title. Wikipedia title search supplies IDs, not inferred names.
        static async Task<List<Json>> NamedEntities(string query,CancellationToken t,bool people)
        {
            var lang=ChineseTitles.Chinese(query)?"zh":"en";
            var forms=new[]{query,people?System.Text.RegularExpressions.Regex.Replace(query,@"(?<=[\u3400-\u9fff])\s+(?=[\u3400-\u9fff])","·"):query}.Distinct();
            var nameGroups=await Task.WhenAll(forms.Select(form=>Within(6,t,async ct=>Rows(await DirectoryJson("https://www.wikidata.org/w/api.php?action=wbsearchentities&format=json&limit=7&language="+lang+"&uselang="+lang+"&search="+E(form),ct).ConfigureAwait(false),"search").ToList()))).ConfigureAwait(false);
            var names=nameGroups.SelectMany(g=>g).GroupBy(n=>S(n,"id")).Select(g=>g.First()).Take(7).ToList();
            var ids=names.Select(n=>S(n,"id")).ToList();
            // Search reports the matching alias even when that language variant is absent from wbgetentities.
            void AddMatch(Json e,string text){if(Data.Filled(text))e["matchedName"]=text;}
            var entries=await Within(8,t,ct=>Wd(ids.Take(people?4:7),ct,aliases:true)).ConfigureAwait(false);
            foreach(var e in entries){var hit=names.FirstOrDefault(n=>S(n,"id")==S(e,"id")); AddMatch(e,S(Obj(hit,"match"),"text"));}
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
            try{return await Within(10,t,ct=>NamedEntities(PersonQuery(q),ct,true)).ConfigureAwait(false);}
            finally{searchReport.Value=previous;}
        }
        static async Task<List<CreatorHit>> WikiPeople(string query,string kind,CancellationToken t,Task<List<Json>> shared=null)
        {
            var a=new List<CreatorHit>();
            void AddPeople(IEnumerable<Json> candidates){foreach(var p in candidates)
            {
                var roles=Claims(p,"P106").ToArray(); var id=S(p,"id"); var apple=RefId(p,"P2850");
                var desc=EntityDescription(p); var human=Claims(p,"P31").Contains("Q5") || p.ContainsKey("fromNameIndex");
                if(kind=="影视" && (!human || !DirectorOccupation(roles,desc))) continue;
                if(kind=="书籍" && (!human || !roles.Intersect(new[]{"Q36180","Q482980","Q6625963","Q49757","Q214917"}).Any() && !Is(desc,@"(?i)writer|author|novelist|poet|playwright|作家|诗人|詩人|小说家|小說家"))) continue;
                if(kind=="音乐" && !Is(apple,@"^[1-9]\d{0,12}$")){
                    if(!Guid.TryParseExact(RefId(p,"P434"),"D",out var artistId))continue;
                    apple="MB"+artistId.ToString("N");
                }
                var key=kind=="音乐"?apple:id;
                var h=KnownCreatorId(key,kind) ?? new CreatorHit{Id=key, Kind=kind, Name=EntityName(p,"zh-hans","zh","zh-hant","en"),
                    Original=EntityName(p,"en"), Info=First(desc,"Wikidata · "+kind+"创作者"), Aliases=EntityNames(p).ToArray(), OpenLibraryIds=Claims(p,"P648").Where(AuthorId).ToArray()};
                if(Data.Filled(h.Name)) a.Add(h);
            }}
            AddPeople(await (shared??PeopleLookup(query,t)).ConfigureAwait(false));
            if(!a.Any(h=>PersonRank(new SearchText(query),h)>=4) && !t.IsCancellationRequested){
                var lang=ChineseTitles.Chinese(query)?"zh":"en"; var role=kind=="影视"?(lang=="zh"?"导演":"film director"):kind=="书籍"?(lang=="zh"?"作家":"writer"):(lang=="zh"?"音乐":"musician");
                var extra=await Partial(async ()=>{
                    var clean=System.Text.RegularExpressions.Regex.Replace(query,@"(?<=[\u3400-\u9fff])\s+(?=[\u3400-\u9fff])","·");
                    var js=await DirectoryJson("https://"+lang+".wikipedia.org/w/api.php?action=query&format=json&generator=search&gsrnamespace=0&gsrlimit=5&prop=pageprops%7Cpageterms%7Clanglinks%7Cextracts&exintro=1&explaintext=1&exsentences=1&exlimit=5&wbptterms=description%7Calias&lllang=en&lllimit=5&ppprop=wikibase_item&gsrsearch="+E(clean+" "+role),t,4).ConfigureAwait(false);
                    var pages=(Obj(Obj(js,"query"),"pages")??new Json()).Values.OfType<Json>().ToList();
                    var matches=pages.Where(v=>new SearchText(query).Suggest(new[]{S(v,"title")}.Concat(Arr(Obj(v,"terms"),"alias").OfType<string>()).ToArray())>0).ToList();
                    // Wikipedia exposes the same entity ID and description independently of wbgetentities.
                    var fallback=new List<Json>();
                    foreach(var page in matches)
                    {
                        var id=S(Obj(page,"pageprops"),"wikibase_item");if(!Is(id,@"^Q[1-9]\d*$"))continue;
                        var description=First(Arr(Obj(page,"terms"),"description").OfType<string>().FirstOrDefault(),Excerpt(S(page,"extract"),240));
                        var labels=new Json{{lang,new Json{{"value",S(page,"title")}}}};
                        var english=Rows(page,"langlinks").Where(l=>S(l,"lang")=="en").Select(l=>S(l,"*")).FirstOrDefault();
                        if(Data.Filled(english))labels["en"]=new Json{{"value",english}};
                        fallback.Add(new Json{{"id",id},{"labels",labels},{"descriptions",new Json{{lang,new Json{{"value",description}}}}},{"fromNameIndex",true},
                            {"aliases",new Json{{lang,Arr(Obj(page,"terms"),"alias").OfType<string>().Select(n=>new Json{{"value",n}}).ToArray()}}}});
                    }
                    if(kind!="音乐" && fallback.Any())return fallback;
                    return await Wd(matches.Select(v=>S(Obj(v,"pageprops"),"wikibase_item")),t,aliases:true).ConfigureAwait(false);
                },t).ConfigureAwait(false);AddPeople(extra);
            }
            return a;
        }
        static string EntityDescription(Json p)=>First(S(Obj(Obj(p,"descriptions"),"zh"),"value"),S(Obj(Obj(p,"descriptions"),"en"),"value"));

        // Start from the creator ID and the credit property, not P800 (a small selection of notable works).
        static async Task<List<Pick>> SignedWorks(CreatorHit h,CancellationToken t)
        {
            var a=new List<Pick>();
            if(!Is(h.Id,@"^Q[1-9]\d{0,12}$")) return a;
            bool books=h.Kind=="书籍"; string prop=books?"P50":"P57", external=books?"P648":"P345";
            var q="SELECT ?w ?label ?cn (MIN(YEAR(?date)) AS ?year) (IF(COUNT(DISTINCT ?ext)=1,SAMPLE(?ext),\"\") AS ?id) WHERE { { SELECT DISTINCT ?w ?links WHERE { ?w wdt:"+prop+" wd:"+h.Id+" . OPTIONAL{?w wikibase:sitelinks ?links} } ORDER BY DESC(?links) ?w LIMIT 300 } OPTIONAL{?w wdt:P577 ?date} OPTIONAL{?w wdt:"+external+" ?ext "+(books?"FILTER(STRENDS(?ext,\"W\"))":"")+"} SERVICE wikibase:label {bd:serviceParam wikibase:language \"en,es,de,fr,it,ja,ru,zh\" . ?w rdfs:label ?label .} OPTIONAL{?w rdfs:label ?z FILTER(LANG(?z)=\"zh\")} OPTIONAL{?w rdfs:label ?s FILTER(LANG(?s)=\"zh-hans\")} OPTIONAL{?w rdfs:label ?v FILTER(LANG(?v)=\"zh-hant\")} BIND(COALESCE(?s,?z,?v) AS ?cn) } GROUP BY ?w ?label ?cn ?links ORDER BY DESC(?links) ?w";
            var data=await DirectoryJson("https://query.wikidata.org/sparql?format=json&query="+E(q),t,14).ConfigureAwait(false);
            foreach(var row in Rows(Obj(data,"results"),"bindings"))
            {
                string V(string k)=>S(Obj(row,k),"value"); string id=G(V("w"),@"/(Q[1-9]\d*)$");
                var title=V("label")==id?V("cn"):V("label"); if(!Data.Filled(id)||!Data.Filled(title)) continue;
                a.Add(books?AuthorPick(h,id,V("id"),title,V("cn"),V("year")):new Pick{Kind="影视",Form="影视",Title=title,Local=V("cn"),By=First(h.Original,h.Name),
                    Imdb=Is(V("id"),@"^tt\d{6,12}$")?V("id"):null,Year=V("year"),Url="https://www.wikidata.org/wiki/"+id});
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
            var portions=Enumerable.Range(0,(ids.Length+49)/50).Select(i=>Partial(async ()=>{
                var entities=Entities(await DirectoryJson(api+"action=wbgetentities&props=labels&languages=en%7Czh%7Czh-hans%7Czh-hant%7Ces%7Cfr%7Cde%7Cit%7Cja%7Cru&ids="+E(string.Join("|",ids.Skip(i*50).Take(50))),t).ConfigureAwait(false));
                var picks=new List<Pick>(); foreach(var w in entities){ var id=S(w,"id"); var cn=EntityName(w,"zh-hans","zh","zh-hant"); var title=EntityName(w,"en","es","fr","de","it","ja","ru","zh-hans","zh","zh-hant");
                    if(!ids.Contains(id)||!Data.Filled(title)) continue;
                    picks.Add(book?AuthorPick(h,id,null,title,cn,null):new Pick{Kind="影视",Form="影视",Title=title,Local=cn,By=First(h.Original,h.Name),Url="https://www.wikidata.org/wiki/"+id}); }
                return picks;
            },t)); return (await Task.WhenAll(portions).ConfigureAwait(false)).SelectMany(x=>x).ToList();
        }
        static async Task<List<Pick>> SignedDirectory(CreatorHit h,CancellationToken t)
        {
            var main=await Within(10,t,ct=>SignedWorks(h,ct)).ConfigureAwait(false);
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
            if(m.Kind=="影视" && Data.Filled(m.Imdb) && Claims(w,"P345").Any())return Claims(w,"P345").Contains(m.Imdb);
            if(!Data.Filled(m.Year)||!ReleaseYears(w).Contains(m.Year))return false;
            if(m.Kind=="影视")return true;
            var types=Claims(w,"P31").ToArray(); var form=WorkTypes.FromMatch(m);
            return form=="专辑" && (types.Contains("Q482994") || types.Contains("Q208569")) || form=="单曲" && (types.Contains("Q7366") || types.Contains("Q7302866") || types.Contains("Q134556"));
        }
        internal static bool DirectoryOnly(MatchItem m) => m!=null && m.Key!=null && (m.Key.StartsWith("/local/") || m.Key.StartsWith("/wd/")) &&
            !new[]{m.Douban,m.Imdb,m.Ol,m.Isbn,m.Rym,m.Bgm,m.MusicGroup}.Any(Data.Filled);
        internal static string SourceLabel(MatchItem m) => Data.Filled(m?.MusicGroup)?"MusicBrainz 专辑目录": m?.Key?.StartsWith("/edition/")==true?"Open Library 出版版本": m?.Key?.StartsWith("/local/")==true && Data.Filled(m.Wikidata) ? "Wikidata 作品目录" : DirectoryOnly(m)?(m.Key.StartsWith("/wd/")?"Wikidata 原作书目":"本地目录")+" · 未确认平台版本":
            string.Join(" · ",new[]{NeoKey(m.Key,m.Kind)?"NeoDB":null,Data.Filled(m.Douban)?"豆瓣条目":null,
                Data.Filled(m.Imdb)?"IMDb":null,Data.Filled(m.Ol)?"Open Library 原作":null,Data.Filled(m.Bgm)?"Bangumi":null,
                Data.Filled(m.Anilist)?"AniList":null, Data.Filled(m.Rym)?"RYM 条目":null, m.Key.StartsWith("/ebook/")?"Apple Books":m.Key.StartsWith("/song/")||m.Key.StartsWith("/apple/")?"Apple Music":null,
                m.Community.HasValue && m.CommunityVotes>0?"NeoDB "+Data.F(m.Community.Value)+"/10":null}.Where(Data.Filled));
        internal static int Evidence(MatchItem m) => (DirectoryOnly(m)?0:4)+(Data.Filled(m.Douban)?3:0)+(m.CommunityVotes>0?3:0)+(AllowedCover(m.Pic)?1:0);
        internal static string LookupTitle(string title)
        {
            var s=(title??"").Trim(); return s.Length>=2 && s.StartsWith("《") && s.EndsWith("》")?s.Substring(1,s.Length-2).Trim():s;
        }
        internal static bool QueryExact(MatchItem m,string q) => Data.Filled(q) && Titles(m).Any(n=>SearchKey(n)==SearchKey(q));
        static bool IdentifierMatch(SearchText text,MatchItem m) =>
            Is(m.Isbn,@"^(?:[0-9]{13}|[0-9]{9}[0-9Xx])$") && (SearchKey(m.Isbn)==text.Key ||
                QueryIsbn(text.Key) is string isbn && isbn==EditionIsbn(m.Isbn)) || Data.Filled(m.Imdb) && m.Imdb==text.Key;
        static int QueryRank(SearchText text,MatchItem m)
        {
            var titles=Titles(m).Select(SearchKey).ToArray();
            if(text.Key.Length==0)return 0;
            if(IdentifierMatch(text,m))return 12;
            var creators=LookupNames(m.Who,m.Kind,true);
            if(m.Kind=="书籍")creators=creators.Concat(new[]{m.Publisher,m.Translator}.Where(Data.Filled).Select(SearchKey)).ToArray();
            int r=Math.Max(text.Rank(titles),titles.Select(n=>text.TitleRank(n,"",creators)).DefaultIfEmpty().Max());
            return r>0?r*2:Math.Max(text.Near(titles),text.NearCombined(titles,creators));
        }
        static async Task<List<MatchItem>> WorkExpansion(string q,string kind,CancellationToken t,bool translate=true)
        {
            using(var budget=CancellationTokenSource.CreateLinkedTokenSource(t))
            {
                budget.CancelAfter(TimeSpan.FromSeconds(9)); var ct=budget.Token;
                var pieces=System.Text.RegularExpressions.Regex.Matches(q,@"《([^《》]{1,100})》|[^\s《》]+")
                    .Cast<System.Text.RegularExpressions.Match>().Select(m=>m.Groups[1].Success?m.Groups[1].Value:m.Value)
                    .Where(v=>v.Length>=2 && v!=q).OrderByDescending(v=>v.Length).Distinct().Take(2).ToList();
                var jobs=new List<Task<List<MatchItem>>>();
                if(translate)jobs.Add(Partial(()=>TranslatedWorks(q,kind,ct),t));
                foreach(var piece in pieces) jobs.Add(Partial(()=>NeoMatches(piece,kind,ct),t));
                var parts=await Task.WhenAll(jobs).ConfigureAwait(false); t.ThrowIfCancellationRequested();
                return parts.SelectMany(x=>x).ToList();
            }
        }

        static async Task<List<MatchItem>> NeoMatches(string q,string kind,CancellationToken t,int seconds=5)
        {
            if(kind=="影视"){
                // A mixed catalog page can be crowded out by unrelated music and books.
                var groups=await Task.WhenAll(new[]{"movie","tv"}.Select(category=>Partial(async ()=>{
                    var page=await DirectoryJson(Neo+"/api/catalog/search?query="+E(q)+"&category="+category,t,seconds).ConfigureAwait(false);
                    return Rows(page).Select(FromNeo).Where(m=>m?.Kind=="影视").ToList();
                },t))).ConfigureAwait(false);
                return groups.SelectMany(group=>group).ToList();
            }
            var param=kind=="书籍"?"&category=book":kind=="音乐"?"&category=music":"";
            var j=await DirectoryJson(Neo+"/api/catalog/search?query="+E(q)+param,t,seconds).ConfigureAwait(false);
            return Rows(j).Select(FromNeo).Where(m=>m!=null && (kind==null||kind==m.Kind)).Take(24).ToList();
        }
        // Alternate-language recall: a provider result must match both the returned work title and its credited creator before inheriting aliases.
        static async Task<List<MatchItem>> TranslatedWorks(string q,string kind,CancellationToken t)
        {
            var entities=await NamedEntities(q,t,false).ConfigureAwait(false);
            var queryKey=SearchKey(q);
            var works=entities.Where(w=>EntityNames(w).Any(n=>SearchKey(n)==queryKey)).Select(w=>new {w,
                Kind=Claims(w,"P57").Any()?"影视":Claims(w,"P50").Any()?"书籍":Claims(w,"P175").Any()?"音乐":null})
                .Where(x=>x.Kind!=null && (kind==null||kind==x.Kind)).Take(3).ToList();
            var authors=await Wd(works.SelectMany(x=>Claims(x.w,x.Kind=="书籍"?"P50":x.Kind=="影视"?"P57":"P175").Take(2)),t,aliases:true).ConfigureAwait(false);
            var groups=await Task.WhenAll(works.Select(async x=>{
                var w=x.w; var labels=EntityNames(w).Take(75).ToArray(); var names=labels.Select(SearchKey).ToArray();
                var ids=Claims(w,x.Kind=="书籍"?"P50":x.Kind=="影视"?"P57":"P175").ToArray(); var by=authors.Where(p=>ids.Contains(S(p,"id"))).ToList();
                var cn=EntityName(w,"zh-hans","zh","zh-hant"); var en=EntityName(w,"en"); string alt=ChineseTitles.Chinese(q)?en:cn;
                var results=new List<MatchItem>();
                if(Data.Filled(alt) && SearchKey(alt)!=queryKey)
                {
                    var sources=await Partial(()=>NeoMatches(alt,x.Kind,t),t).ConfigureAwait(false);
                    var credits=new HashSet<string>(by.SelectMany(EntityNames).Select(PersonKey));
                    foreach(var m in sources.Where(m=>Titles(m).Any(n=>names.Contains(SearchKey(n))) && AliasIdentity(w,m) && (m.Who??"").Split('、').Any(c=>credits.Contains(PersonKey(c)))))
                    {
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
                        Imdb=id,Key="/imdb/"+id,Wikidata=S(w,"id"),Who=by.Any()?EntityName(by[0],"zh-hans","zh","en"):null});
                }
                return results;
            })).ConfigureAwait(false);
            return groups.SelectMany(g=>g).ToList();
        }
    }
}
