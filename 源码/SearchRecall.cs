using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Journal
{
    // Per request: concurrent searches and cancelled old queries must not share their status.
    sealed class SearchReport
    {
        readonly object gate=new object();
        readonly HashSet<string> good=new HashSet<string>(), bad=new HashSet<string>(), restricted=new HashSet<string>();
        readonly List<string> errors=new List<string>();
        internal void Failure(string url,Exception error)
        {
            Record(url,false,error is Catalog.AccessRestrictedException);
            lock(gate)if(errors.Count<20)errors.Add(new Uri(url).Host+" "+error.GetType().Name+" "+error.Message);
        }
        internal string Diagnostics {get{lock(gate)return string.Join(" | ",errors);}}
        internal void Record(string url,bool success,bool denied=false)
        {
            if(!PublicCatalogHandler.Allowed(new Uri(url)))return; var host=new Uri(url).Host;
            string site=host.Contains("douban.com")?"豆瓣":host.Contains("neodb")?"NeoDB":host.Contains("apple.com")?"Apple":
                host.Contains("imdb.com")?"IMDb":host.EndsWith(".bgm.tv")?"Bangumi":host.Contains("openlibrary")?"Open Library":
                host.Contains("wikidata") || host.Contains("wikipedia")?"维基目录":host;
            lock(gate){if(success)good.Add(site);else bad.Add(site);if(denied)restricted.Add(site);}
        }
        internal string Note
        {
            get {lock(gate){var unavailable=bad.Except(good).Except(restricted).OrderBy(s=>s).ToArray();
                return (restricted.Count==0?"":string.Join("、",restricted.OrderBy(s=>s))+"部分请求受限。")+
                    (unavailable.Length==0?"": "部分目录未响应："+string.Join("、",unavailable)+"。");}}
        }
    }

    static partial class Catalog
    {
        static readonly AsyncLocal<SearchReport> searchReport=new AsyncLocal<SearchReport>();
        static readonly object searchIndexLock=new object();
        static MatchItem[] librarySearch=Array.Empty<MatchItem>();
        static string searchIndexLocation;
        static MatchItem[] searchIndex;

        internal static void IndexLibrary(IEnumerable<Work> works)
        {
            // Only catalog metadata enters the search index. Personal notes, scores and attachments stay out.
            var entries=works.Where(w=>!WorkTypes.IsMusical(w)).Select(w=>w.External?.Item ?? w.Discovered?.Item)
                .Where(m=>m!=null).GroupBy(m=>m.Kind+"|"+m.Key).Select(g=>Data.Copy(g.First())).ToArray();
            lock(searchIndexLock)librarySearch=entries;
        }

        static IEnumerable<MatchItem> RecalledSearch()
        {
            lock(searchIndexLock)
            {
                var dir=Path.Combine(CacheDir,"作品检索");
                if(searchIndexLocation!=dir || searchIndex==null)
                {
                    searchIndexLocation=dir;
                    var entries=new List<MatchItem>();
                    try {if(Directory.Exists(dir))foreach(var f in new DirectoryInfo(dir).EnumerateFiles("*.json").OrderByDescending(f=>f.LastWriteTimeUtc).Take(180))
                        try {
                            if(f.Length>192*1024)continue;
                            var rows=new JavaScriptSerializer().Deserialize<List<MatchItem>>(File.ReadAllText(f.FullName));
                            if(rows==null || rows.Count>30)continue;
                            foreach(var m in rows.Where(m=>m!=null))
                                try {m.Validate(m.Kind);entries.Add(m);} catch(InvalidDataException) { /* Skip one stale entry, not the entire index. */ }
                        } catch(Exception ex) when(ex is IOException || ex is FormatException || ex is ArgumentException || ex is InvalidOperationException || ex is UnauthorizedAccessException) { }
                    } catch(IOException){} catch(UnauthorizedAccessException){}
                    searchIndex=entries.GroupBy(m=>m.Kind+"|"+m.Key).Select(g=>g.First()).ToArray();
                }
                return librarySearch.Concat(searchIndex).ToArray();
            }
        }
        static void InvalidateSearchIndex(){lock(searchIndexLock)searchIndex=null;}

        internal static int SearchRank(string query,MatchItem m)=>QueryRank(new SearchText(query),m);
        internal static int PickSearchRank(SearchText query,Pick p)
        {
            if(query.Key.Length==0)return 0;
            if(Data.Filled(p.Imdb) && query.Key==p.Imdb || p.Item!=null && IdentifierMatch(query,p.Item))return 12;
            var names=new[]{p.Title,p.Local}.Concat(p.Item==null?Array.Empty<string>():Titles(p.Item)).Where(Data.Filled).ToArray();
            var creators=LookupNames(p.By ?? p.Item?.Who,p.Kind,true);
            var keys=names.Select(SearchKey).ToArray();
            int rank=Math.Max(query.Rank(keys),keys.Select(n=>query.TitleRank(n,"",creators)).DefaultIfEmpty().Max());
            return rank>0?rank*2:Math.Max(query.Near(keys),query.NearCombined(keys,creators));
        }

        static string ChineseQuery(string query,bool traditional)
        {
            if(!ChineseTitles.Chinese(query))return query;
            var dest=new StringBuilder(query.Length*2+1);
            return LCMapStringEx(traditional?"zh-TW":"zh-CN",traditional?0x04000000u:0x02000000u,query,-1,dest,dest.Capacity,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero)>0?dest.ToString():query;
        }

        internal static List<string> RecallQueries(string q,IEnumerable<MatchItem> candidates)
        {
            var text=new SearchText(q);var result=new List<string>();
            void Add(string s){if(Data.Filled(s) && s!=q && s.Length>=2 && !result.Contains(s))result.Add(s);}
            // Re-query real candidate names; a misspelling is never attached as a source alias.
            foreach(var m in candidates.Where(m=>QueryRank(text,m)>0).OrderByDescending(m=>QueryRank(text,m)).Take(3))
                Add(ChineseTitles.Chinese(q)?First(m.ChineseName,m.Name):First(m.Original,m.Name));
            var words=Regex.Matches(q,@"[\p{L}\p{M}\p{N}]+").Cast<Match>().Select(m=>m.Value).Where(s=>s.Length>=2).ToList();
            if(words.Count>1)
            {
                // Title + creator: search the quoted title first, then substantial components.
                foreach(Match m in Regex.Matches(q,@"《([^《》]+)》"))Add(m.Groups[1].Value);
                foreach(var word in words.OrderByDescending(w=>w.Length).Take(2))Add(word);
            }
            else if(Regex.IsMatch(q,@"^[\u3400-\u9fff]{4,16}$"))
            {
                int n=Math.Max(2,q.Length/2);
                // Two separated anchors survive an internal typo without guessing a replacement character.
                Add(q.Substring(0,1)+" "+q.Substring(q.Length-n));
                Add(q.Substring(0,n)+" "+q.Substring(q.Length-1));
                Add(q.Substring(0,n));Add(q.Substring(q.Length-n));
            }
            Add(ChineseQuery(q,false));Add(ChineseQuery(q,true));
            return result.Take(4).ToList();
        }

        static async Task<List<CreatorHit>> QueryPeople(string q,string kind,List<MatchItem> found,CancellationToken t)
        {
            var text=new SearchText(q);
            if(found.Any(m=>text.Rank(Titles(m).Select(SearchKey).ToArray())>0 || text.Near(Titles(m).Select(SearchKey).ToArray())>0))return new List<CreatorHit>();
            var pieces=Regex.Matches(q,@"[\p{L}\p{M}\p{N}]+").Cast<Match>().Select(m=>m.Value).Where(s=>s.Length>=2).Distinct().ToArray();
            if(pieces.Length<2)return new List<CreatorHit>();
            var names=pieces.Where(piece=>!found.Any(m=>new SearchText(piece).Matches(Titles(m).ToArray()))).Take(1).ToArray();
            var hits=new List<CreatorHit>();
            foreach(var name in names)
            {
                var prior=PriorCreators(name,kind);hits.AddRange(prior);
                if(prior.Any(h=>PersonRank(new SearchText(name),h)>=4))continue;
                var identity=PeopleLookup(name,t);
                var categories=Data.Kinds.Where(k=>kind==null||k==kind);
                var groups=await Task.WhenAll(categories.Select(k=>Within(10,t,ct=>WikiPeople(name,k,ct,identity)))).ConfigureAwait(false);
                hits.AddRange(groups.SelectMany(g=>g));
                if(categories.Contains("影视") && ChineseTitles.Chinese(name) && !hits.Any(h=>h.Kind=="影视" && PersonRank(new SearchText(name),h)>=4))
                    hits.AddRange(await Within(5,t,ct=>CreditedPeople(name,"影视",ct)).ConfigureAwait(false));
            }
            return hits.Where(h=>names.Any(p=>PersonRank(new SearchText(p),h)>=4)).ToList();
        }

        static int QueryRankWithPeople(SearchText text,MatchItem m,List<CreatorHit> people)
        {
            var titles=Titles(m).Select(SearchKey).ToArray();
            var aliases=people.Where(h=>h.Kind==m.Kind && h.Names().Any(n=>(m.Who??"").Split('、').SelectMany(CreatorKeys).Contains(PersonKey(n))))
                .SelectMany(h=>h.Names()).Select(PersonKey).Distinct().ToArray();
            return aliases.Length==0?QueryRank(text,m):Math.Max(QueryRank(text,m),2*titles.Select(n=>text.TitleRank(n,"",aliases)).DefaultIfEmpty().Max());
        }

        static async Task<List<MatchItem>> RecallOnline(string q,string kind,List<MatchItem> candidates,CancellationToken t)
        {
            var queries=RecallQueries(q,candidates);var text=new SearchText(q);
            var jobs=queries.Where(_=>PublicOptions.Enabled("neodb.social")).Select(term=>Within(6,t,ct=>NeoMatches(term,kind,ct))).ToList();
            if(kind=="音乐" && PublicOptions.Enabled("musicbrainz.org") && queries.Count>0)
                jobs.Add(Within(8,t,ct=>MusicMatches(queries[0],ct)));
            var results=(await Task.WhenAll(jobs).ConfigureAwait(false)).SelectMany(x=>x);
            // Retain exact local identifiers for title components. The combined query still has to match the creator.
            var local=queries.Take(2).SelectMany(term=>LocalSearch(term,kind).Where(m=>QueryExact(m,term)));
            t.ThrowIfCancellationRequested();
            return results.Concat(local).ToList();
        }

        internal static CreatorHit MergePerson(CreatorHit a,CreatorHit b)
        {
            if(!SamePerson(a,b))return a;
            var preferred=a.ByTitle && !b.ByTitle || a.Id==b.Id && b.BookCount>a.BookCount && !b.ByTitle ? b : a;
            var copy=Data.Copy(preferred);
            copy.ByTitle=preferred.ByTitle;
            copy.BookCount=Math.Max(a.BookCount,b.BookCount);
            copy.Aliases=a.Names().Concat(b.Names()).Distinct().Take(100).ToArray();
            copy.Original=First(preferred.Original,a.Original,b.Original);
            copy.DirectCredits=(a.DirectCredits??new List<Pick>()).Concat(b.DirectCredits??new List<Pick>())
                .Where(p=>p!=null).GroupBy(p=>p.Item?.Key??p.Title).Select(g=>g.First()).ToList();
            copy.OpenLibraryIds=(a.OpenLibraryIds??Array.Empty<string>()).Concat(b.OpenLibraryIds??Array.Empty<string>()).Distinct().ToArray();
            return copy;
        }
        internal static List<CreatorHit> LocalCreators(string query,string kind)
        {
            var text=new SearchText(PersonQuery(query));
            return AllKnownCreators().Concat(PriorCreators(PersonQuery(query),kind))
                .Where(h=>(kind==null||h.Kind==kind) && PersonRank(text,h)>0).GroupBy(h=>h.Kind+"|"+h.Id)
                .Select(g=>g.Aggregate(MergePerson)).OrderByDescending(h=>PersonRank(text,h)).Take(30).ToList();
        }
    }
}
