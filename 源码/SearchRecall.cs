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
        // Local ranking only. Never send an imported author, notes or shelf to another source.
        internal MatchItem BookHint;

        // One search owns this seed. Only reuse the identical, unmodified title request.
        // Explicit years and alternate spellings still run their own lookup.
        // An ID lookup only reuses rows matched from the exact same input.
        string localTerm, localKind;
        List<MatchItem> localRows;
        internal void Seed(string term,string kind,List<MatchItem> rows)
        {
            // A preview can be filtered, edited or cleared while an online request
            // is waiting for its debounce gate. Preserve the exact local snapshot.
            localTerm=term; localKind=kind; localRows=rows?.Select(Catalog.CopyCandidate).ToList();
        }
        internal List<MatchItem> LocalCopy(string term,string kind)
        {
            if(term!=localTerm || kind!=localKind || localRows==null)return null;
            return localRows.Select(Catalog.CopyCandidate).ToList();
        }
        internal Action<List<MatchItem>> FirstEditions;
        readonly HashSet<string> good=new HashSet<string>(), reused=new HashSet<string>();
        // Successful HTTP responses and in-memory replays are distinct. A live response
        // takes precedence if a source supplied both during the same search.
        internal string Responded {get{lock(gate)return string.Join("、",good.OrderBy(x=>x));}}
        internal string Reused {get{lock(gate)return string.Join("、",reused.Except(good).OrderBy(x=>x));}}
        readonly Dictionary<string,string> issues=new Dictionary<string,string>();
        readonly List<string> errors=new List<string>();
        static string Site(string url)
        {
            if(!Uri.TryCreate(url,UriKind.Absolute,out var uri) || !PublicOptions.Enabled(uri.Host))return null;
            if(!PublicCatalogHandler.Allowed(uri))return null;
            switch(SourceTraffic.Origin(uri.Host))
            {
                case "neodb.social":return "NeoDB";
                case "douban.com":return "豆瓣";
                case "itunes.apple.com":return "Apple";
                case "v3.sg.media-imdb.com":case "www.imdb.com":return "IMDb";
                case "api.discogs.com":case "www.discogs.com":return "Discogs";
                case "graphql.anilist.co":return "AniList";
                case "rateyourmusic.com":return "Rate Your Music";
                case "www.goodreads.com":return "Goodreads";
                case "www.rottentomatoes.com":return "烂番茄";
                case "www.metacritic.com":return "Metacritic";
                case "www.kirkusreviews.com":return "Kirkus";
                case "pitchfork.com":return "Pitchfork";
                case "critiquebrainz.org":return "CritiqueBrainz";
                case "www.rogerebert.com":return "RogerEbert";
                case "www.theguardian.com":return "卫报";
                case "www.publishersweekly.com":return "出版人周刊";
                case "www.bfi.org.uk":return "BFI";
                case "api.bgm.tv":case "next.bgm.tv":case "lain.bgm.tv":return "Bangumi";
                case "musicbrainz.org":return "MusicBrainz";
                case "openlibrary.org":case "covers.openlibrary.org":return "Open Library";
                case "www.wikidata.org":return "Wikidata";
                case "query.wikidata.org":return "Wikidata 查询服务";
                case "zh.wikipedia.org":case "en.wikipedia.org":return "维基百科";
                default:return null;
            }
        }
        static bool Transient(string reason)=>reason=="未响应" || reason=="等待超时" || reason=="暂不可用";
        internal void Failure(string url,Exception error,bool? cancelled=null)
        {
            if(error==null || cancelled==true || !cancelled.HasValue && error is OperationCanceledException)return;
            var site=Site(url);
            if(site==null)return;
            var reason=Catalog.SearchIssue(error);
            if(reason==null)return;
            lock(gate)
            {
                if(!issues.TryGetValue(site,out var earlier) || Transient(earlier) || !Transient(reason))issues[site]=reason;
                if(errors.Count<20)errors.Add(site+" "+error.GetType().Name+" "+reason);
            }
        }
        internal string Diagnostics {get{lock(gate)return string.Join(" | ",errors);}}
        internal void Record(string url,bool success,bool denied=false,bool cached=false)
        {
            var site=Site(url);
            if(site==null)return;
            lock(gate)
            {
                if(success)(cached?reused:good).Add(site);
                if(denied)issues[site]="部分请求受限";
                else if(!success && !issues.ContainsKey(site))issues[site]="未响应";
            }
        }
        internal string Note
        {
            get
            {
                lock(gate)return string.Concat(issues.Where(x=>!good.Contains(x.Key) || !Transient(x.Value))
                    .OrderBy(x=>x.Key).GroupBy(x=>x.Value)
                    .Select(g=>string.Join("、",g.Select(x=>x.Key))+g.Key+"。"));
            }
        }
    }

    static partial class Catalog
    {
        // Report only a known status. Exception messages may contain the original query or a private path.
        internal static string SearchIssue(Exception error)
        {
            if(error is MissingPageException)return null;
            if(error is OperationCanceledException)return "等待超时";
            if(error is TemporaryGatewayException)return "暂不可用";
            if(error is MusicBusyException)return "暂时繁忙";
            if(error is AccessRestrictedException restricted)
            {
                switch(restricted.Reason)
                {
                    case "需原站验证":return "需原站验证";
                    case "请求过快":return "请求过快，已暂停查询";
                    case "来源繁忙":return "暂时繁忙";
                    case "原站拒绝访问":return "拒绝访问";
                    default:return "部分请求受限";
                }
            }
            return "未响应";
        }

        static readonly AsyncLocal<SearchReport> searchReport=new AsyncLocal<SearchReport>();
        static readonly object searchIndexLock=new object();
        static MatchItem[] librarySearch=Array.Empty<MatchItem>();
        static string searchIndexLocation;
        static MatchItem[] searchIndex;
        // Keep validated pages for the active directory only. A new query replaces at most one page.
        static Dictionary<string,Tuple<long,DateTime,MatchItem[]>> searchFiles=new Dictionary<string,Tuple<long,DateTime,MatchItem[]>>();

        internal static void IndexLibrary(IEnumerable<Work> works)
        {
            // Only catalog metadata enters the search index. Personal notes, scores and attachments stay out.
            var entries=works.Where(w=>!WorkTypes.IsMusical(w)).Select(w=>w.External?.Item ?? w.Discovered?.Item)
                .Where(m=>m!=null).GroupBy(CandidateKey).Select(g=>LibraryItemCopy(g.First())).ToArray();
            // Publish an immutable snapshot without blocking the UI on unrelated disk cache reads.
            Volatile.Write(ref librarySearch,entries);
        }

        static IEnumerable<MatchItem> RecalledSearch(CancellationToken token=default,bool publicOnly=false)
        {
            lock(searchIndexLock)
            {
                var dir=Path.Combine(CacheDir,"作品检索");
                if(searchIndexLocation!=dir || searchIndex==null)
                {
                    if(searchIndexLocation!=dir)searchFiles.Clear();
                    var loaded=new Dictionary<string,Tuple<long,DateTime,MatchItem[]>>();
                    var entries=new List<MatchItem>();
                    try {if(Directory.Exists(dir))foreach(var f in new DirectoryInfo(dir).EnumerateFiles("*.json").OrderByDescending(f=>f.LastWriteTimeUtc).Take(180))
                        try {
                            token.ThrowIfCancellationRequested();
                            if(f.Length>192*1024)continue;
                            if(!searchFiles.TryGetValue(f.FullName,out var page) || page.Item1!=f.Length || page.Item2!=f.LastWriteTimeUtc)
                            {
                                var rows=new JavaScriptSerializer().Deserialize<List<MatchItem>>(File.ReadAllText(f.FullName));
                                if(rows==null || rows.Count>30)continue;
                                var valid=new List<MatchItem>();
                                foreach(var m in rows.Where(m=>m!=null))
                                    try {m.Validate(m.Kind);valid.Add(m);} catch(InvalidDataException) { /* Ignore a stale entry only. */ }
                                page=Tuple.Create(f.Length,f.LastWriteTimeUtc,valid.ToArray());
                            }
                            loaded[f.FullName]=page;
                            entries.AddRange(page.Item3);
                        } catch(Exception ex) when(ex is IOException || ex is FormatException || ex is ArgumentException || ex is InvalidOperationException || ex is UnauthorizedAccessException) { }
                    } catch(IOException){} catch(UnauthorizedAccessException){}
                    searchFiles=loaded;
                    searchIndexLocation=dir;
                    searchIndex=entries.GroupBy(CandidateKey).Select(g=>g.First()).ToArray();
                }
                return publicOnly?searchIndex:Volatile.Read(ref librarySearch).Concat(searchIndex).ToArray();
            }
        }
        static void InvalidateSearchIndex(string file){lock(searchIndexLock){searchFiles.Remove(file);searchIndex=null;}}

        // A marked year is an explicit edition/release request. Bare trailing
        // digits are different: the full query can be a literal title such as
        // Blade Runner 2049, or a credit plus a numeric title like 王家卫 2046.
        const string ReleaseNumber=@"(?<year>(?:18|19|20)[0-9]{2})";
        const string ReleaseLabel=ReleaseNumber+@"\s*(?:年\s*版?|版)?";
        static readonly Regex markedYear=new Regex(
            @"(?:\(\s*"+ReleaseLabel+@"\)|\[\s*"+ReleaseLabel+@"\]|【\s*"+ReleaseLabel+@"】|"+
            @"(?<=》)\s*"+ReleaseLabel+@"|\s+"+ReleaseNumber+@"(?:年版?|版))\z");
        static string SearchTitle(string q,out string year) => SearchTitle(q,out year,out _);
        static string SearchTitle(string q,out string year,out bool marked)
        {
            var normalized=Data.NormalizeText((q??"").Trim(), NormalizationForm.FormKC);
            marked=false;
            if(normalized.Length>=5 && normalized.Length<=200 && normalized.Any(char.IsDigit))
            {
                var suffix=markedYear.Match(normalized);
                if(suffix.Success && suffix.Index>0)
                {
                    var name=LookupTitle(normalized.Substring(0,suffix.Index));
                    if(Data.Filled(name))
                    {
                        marked=true;
                        year=suffix.Groups["year"].Value;
                        return name;
                    }
                }
            }
            var title=QueryTitle(normalized,out year);
            return year==null?q:title;
        }
        internal static int SearchRank(string query,MatchItem m)
        {
            if(query?.Any(char.IsDigit)!=true)return QueryRank(new SearchText(query),m);
            var title=SearchTitle(query,out var year,out var marked);
            // Discovery filters these scores again after LocalSearch. A literal
            // title ending in the same digits cannot satisfy a marked year.
            if(marked)return m.Year==year ? QueryRank(new SearchText(title),m) : 0;
            int rank=QueryRank(new SearchText(query),m);
            return rank<8 && year!=null && year==m.Year ? Math.Max(rank,QueryRank(new SearchText(title),m)) : rank;
        }
        internal static (string[] Titles,string[] Creators,string[] Hints) PickSearchKeys(Pick p,Func<string,string,string[]> lookup=null,Func<string,string> normalize=null)
        {
            var names=new[]{p.Title,p.Local}.Concat(p.Item==null?Array.Empty<string>():Titles(p.Item)).Where(Data.Filled);
            var by=p.By??p.Item?.Who;
            var creators=lookup==null?LookupNames(by,p.Kind,true):lookup(by,p.Kind);
            var keys=names.Select(n=>SearchText.TitleKey(n,normalize==null?SearchKey(n):normalize(n))).Distinct().ToArray();
            return (keys,creators,p.Item?.SearchAliases ?? HintKeys(p,keys));
        }

        internal static int PickSearchRank(SearchText query,Pick p) =>
            PickSearchRank(query,p,query.Key.Length==0 || query.Reference!=null?default:PickSearchKeys(p));
        internal static int PickSearchRank(SearchText query,Pick p,(string[] Titles,string[] Creators,string[] Hints) keys)
        {
            if(query.Key.Length==0)return 0;
            if(query.Reference!=null)return ReferenceMatch(query.Reference,p.Item) ||
                Data.Filled(p.Imdb) && query.Reference=="/imdb/"+p.Imdb ||
                Data.Filled(p.Url) && query.Reference!="" && p.Url==ReferencePage(query.Reference) ? 12:0;
            return query.ListedRank(p,keys.Titles,keys.Creators,keys.Hints);
        }

        static string ChineseQuery(string query,bool traditional)
        {
            if(!ChineseTitles.Chinese(query))return query;
            var dest=new StringBuilder(query.Length*2+1);
            return LCMapStringEx(traditional?"zh-TW":"zh-CN",traditional?0x04000000u:0x02000000u,query,-1,dest,dest.Capacity,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero)>0?dest.ToString():query;
        }

        // Use only an explicit title or a portion of the query when removing a creator credit.
        internal static string WorkTerm(string q,string kind)
        {
            var quote=Regex.Match(q,@"《([^《》]+)》|“([^“”]+)”|""([^""]+)""");
            if(quote.Success){
                var name=quote.Groups.Cast<Group>().Skip(1).First(g=>g.Success).Value.Trim();
                if(Data.Filled(name))return name;
            }
            var parts=Regex.Split(q.Trim(),@"\s+");
            if(parts.Length>=2 && parts.Length<=12 && KnownCreator(q,kind)==null)
            {
                for(int n=Math.Min(4,parts.Length-1);n>=1;n--)
                {
                    bool Creator(string text)=>KnownCreator(text,kind)!=null;
                    if(Creator(string.Join(" ",parts.Take(n))))return string.Join(" ",parts.Skip(n));
                    if(Creator(string.Join(" ",parts.Skip(parts.Length-n))))return string.Join(" ",parts.Take(parts.Length-n));
                }
            }
            var possessive=Regex.Match(q,@"^(.{2,24}?)的(.{2,})$");
            if(possessive.Success && KnownCreator(possessive.Groups[1].Value,kind)!=null)
                return possessive.Groups[2].Value;
            var part=SearchPart.Parse(q);
            return part!=null && ChineseTitles.Chinese(q)?ChineseQuery(part.Term,false):q;
        }

        internal static List<string> RecallQueries(string q,IEnumerable<MatchItem> candidates,string kind=null)
        {
            var text=new SearchText(q);
            var result=new List<string>();
            void Add(string s){
                if(Data.Filled(s) && s.Length>=2 && s.Length<=200 && !string.Equals(s,q,StringComparison.OrdinalIgnoreCase) &&
                    !result.Contains(s,StringComparer.OrdinalIgnoreCase))result.Add(s);
            }
            foreach(var hit in candidates)
                if(Data.Filled(hit.Name) && text.Near(SearchKey(hit.Name))==1){Add(hit.Name);break;}
            Add(WorkTerm(q,kind));
            if(text.Part!=null)
            {
                Add(ChineseQuery(text.Part.Term,false));
                Add(text.Part.Stem);
            }
            var words=Regex.Split(q.Trim(),@"\s+");
            if(words.Length>1)
            {
                if(Regex.IsMatch(words.Last(),@"^(?:18|19|20)\d\d$"))Add(words.Last());
                if(words.Length>2){
                    Add(string.Join(" ",words.Skip(2)));
                    Add(string.Join(" ",words.Take(words.Length-2)));
                }
                var known=new HashSet<string>(candidates.SelectMany(Titles).Select(SearchKey));
                foreach(var word in words.OrderByDescending(w=>known.Contains(SearchKey(w))).ThenByDescending(w=>w.Length).Take(2))Add(word);
            }
            var possessive=Regex.Match(q,@"^(.{2,24}?)的(.{2,})$");
            // WorkTerm already resolved unambiguous credits. Do not guess a role for a known namesake.
            if(possessive.Success && !creatorAliases.Value[PersonKey(possessive.Groups[1].Value)].Any())
                Add(LookupTitle(possessive.Groups[2].Value));
            if(text.Part==null && Regex.IsMatch(q,@"^[\u3400-\u9fff]{4,16}$"))
            {
                int n=q.Length/2;
                Add(q.Substring(0,1)+" "+q.Substring(q.Length-n));
                Add(q.Substring(0,n)+" "+q.Substring(q.Length-1));
            }
            Add(ChineseQuery(q,false));Add(ChineseQuery(q,true));
            return result.Take(3).ToList();
        }

        static async Task<List<CreatorHit>> QueryPeople(string q,string kind,List<MatchItem> found,CancellationToken t)
        {
            var text=new SearchText(q);
            if(text.Part!=null || !PublicOptions.Enabled("www.wikidata.org"))return new List<CreatorHit>();
            if(found.Any(m=>text.Rank(Titles(m).Select(SearchKey).ToArray())>0 || text.Near(Titles(m).Select(SearchKey).ToArray())>0))return new List<CreatorHit>();
            var pieces=Regex.Matches(q,@"[\p{L}\p{M}\p{N}]+").Cast<Match>().Select(m=>m.Value).Where(s=>s.Length>=2).Distinct().ToArray();
            if(pieces.Length<2 || pieces.Length>4 || pieces.All(p=>!ChineseTitles.Chinese(p)) && !q.Contains("《"))return new List<CreatorHit>();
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
            if(people.Count==0)return QueryRank(text,m);
            var aliases=people.Where(h=>h.Kind==m.Kind && h.Names().Any(n=>(m.Who??"").Split('、').SelectMany(CreatorKeys).Contains(PersonKey(n))))
                .SelectMany(h=>h.Names()).Select(PersonKey).Distinct().ToArray();
            return aliases.Length==0?QueryRank(text,m):Math.Max(QueryRank(text,m),text.WorkRank(Titles(m).Select(SearchKey).ToArray(),aliases,m.SearchAliases));
        }

        static bool SearchAvailable(string host) => PublicOptions.Enabled(host) && SourceTraffic.Notice(host)==null;

        static async Task<List<MatchItem>> RecallOnline(string q,string kind,List<MatchItem> candidates,CancellationToken t,Action<List<MatchItem>> preview)
        {
            var term=WorkTerm(q,kind);
            var queries=RecallQueries(q,candidates,kind).Select(x=>x==term?q:x)
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(kind=="影视"?1:2).ToArray();
            var jobs=queries.Where(_=>SearchAvailable("neodb.social"))
                .Select(x=>Within(7,t,ct=>NeoMatches(x,kind,ct,6))).ToList();
            if(queries.Length>0 && (kind=="书籍" || kind==null && !SearchAvailable("neodb.social")) && SearchAvailable("openlibrary.org"))
                jobs.Add(Within(6,t,ct=>OpenBooks(queries[0],ct)));
            if(queries.Length>0 && (kind=="音乐" || kind==null && !SearchAvailable("neodb.social")) && SearchAvailable("musicbrainz.org"))
                jobs.Add(Within(8,t,ct=>MusicMatches(queries[0],ct)));
            var results=(await OrderedBatches(jobs,q,t,preview).ConfigureAwait(false)).SelectMany(x=>x);
            t.ThrowIfCancellationRequested();
            return results.ToList();
        }

        internal static CreatorHit MergePerson(CreatorHit a,CreatorHit b)
        {
            if(ReferenceEquals(a,b) || !SamePerson(a,b))return a;
            var preferred=a.ByTitle && !b.ByTitle || a.Id==b.Id && b.BookCount>a.BookCount && !b.ByTitle ? b : a;
            if(a.Kind=="音乐" && !Is(a.Id,@"^\d+$") && Is(b.Id,@"^\d+$") ||
               a.Kind=="音乐" && a.Id?.StartsWith("Q")==true && MusicArtistId(b)!=null ||
               a.Kind=="书籍" && a.Id?.StartsWith("Q")!=true && b.Id?.StartsWith("Q")==true)preferred=b;
            var copy=Data.Copy(preferred);
            copy.LocalOnly=preferred.LocalOnly;
            copy.Ambiguous=a.Ambiguous || b.Ambiguous;
            copy.MusicBrainzId=MusicArtistId(preferred)??MusicArtistId(a)??MusicArtistId(b);
            copy.WikidataId=preferred.WikidataId??a.WikidataId??b.WikidataId;
            copy.ByReference=a.ByReference || b.ByReference;
            copy.ByTitle=preferred.ByTitle;
            copy.BookCount=Math.Max(a.BookCount,b.BookCount);
            copy.Aliases=a.Names().Concat(b.Names()).Distinct().Take(100).ToArray();
            var known=KnownCreatorId(copy.Id,copy.Kind)??KnownCreatorId(copy.MusicBrainzId,copy.Kind);
            if(known!=null && SamePerson(known,copy))copy.Name=known.Name;
            copy.Original=First(known?.Original,preferred.Original,a.Original,b.Original);
            if (!copy.Ambiguous && !copy.ByReference)
                copy.SignedBooks=b.SignedBooks==null ? a.SignedBooks : CombineBookRows(a.SignedBooks,b.SignedBooks);
            copy.DirectCredits=(a.DirectCredits??new List<Pick>()).Concat(b.DirectCredits??new List<Pick>())
                .Where(p=>p!=null).GroupBy(p=>p.PreviewKey()).Select(g=>g.First()).ToList();
            copy.OpenLibraryIds=(a.OpenLibraryIds??Array.Empty<string>()).Concat(b.OpenLibraryIds??Array.Empty<string>()).Distinct().ToArray();
            return copy;
        }
        internal static List<CreatorHit> LocalCreators(string query,string kind,CancellationToken token=default)
        {
            token.ThrowIfCancellationRequested();
            if(TryCreatorReference(query,out _,out _) || CreatorLink(query))return LocalCreatorReference(query,kind);
            var q=PersonQuery(query);var text=new SearchText(q);
            if(kind==null && CreatorQuestionName(query,out var category)!=null)kind=category;
            if(text.Key.Length==0)return new List<CreatorHit>();
            int Rank(CreatorHit h)
            {
                token.ThrowIfCancellationRequested();
                return PersonRank(text,h);
            }
            var ranked=AllKnownCreators().Concat(PriorCreators(q,kind)).Concat(SignatureIndexes(kind,token).SelectMany(index=>index.People.Values))
                .Where(h=>kind==null || h.Kind==kind).Select(h=>new{Hit=h,Rank=Rank(h)}).Where(x=>x.Rank>0)
                .OrderByDescending(x=>x.Rank).ThenBy(x=>x.Hit.LocalOnly).Select(x=>x.Hit);
            var people=new List<CreatorHit>();
            foreach(var hit in ranked)
            {
                int index=people.FindIndex(h=>SamePerson(h,hit));
                if(index>=0)people[index]=MergePerson(people[index],hit);
                else if(people.Count<30)people.Add(hit);
                else break;
            }
            return MarkNamesakes(people);
        }
    }
}
