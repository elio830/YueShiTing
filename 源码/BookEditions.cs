using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Json = System.Collections.Generic.Dictionary<string,object>;

namespace Journal
{
    static partial class Catalog
    {
        internal static bool DoubanBook(MatchItem m) => m?.Kind=="书籍" && DbPage(m,m.Douban)!=null;
        internal static bool NeoBookImage(MatchItem m) => (NeoKey(m.Key,"书籍")||NeoKey(m.NeoBook,"书籍")) &&
            AllowedCover(m.Pic) && Is(m.Pic,@"^https://neodb[.]social/m/(?:book|item/(?:book|doubanbook))/");
        internal static string BookImage(string url) => AllowedCover(url) &&
            Is(new Uri(url).Host,@"^img\d*\.doubanio\.com$") ? url : null;

        static MatchItem BookSubject(string id) => new MatchItem {
            Kind="书籍", Form="书籍", Key="/douban/book/"+id, Douban="https://book.douban.com/subject/"+id+"/"
        };

        // A label may be followed by a colon outside the span, several author links, or plain text.
        static void Publication(MatchItem m,string block)
        {
            string Field(string label)
            {
                var raw=G(block,@"<span\b[^>]*class=[""']pl[""'][^>]*>\s*(?:"+label+@")\s*[:：]?\s*</span>\s*[:：]?\s*(.{0,1800}?)(?=<br\b|</div>|$)");
                var value=Plain(raw).Trim(' ',':','：');
                return value.Length<=240 ? value : "";
            }
            m.Publisher=First(Field("出版社"),m.Publisher);
            m.Original=First(Field("原作名|原书名"),m.Original);
            m.Translator=First(Field("译者"),m.Translator);
            m.Who=First(Field("作者"),m.Who);
            m.Year=First(G(Field("出版时间|出版年|出版日期"),@"([12]\d{3})"),m.Year);
            m.Binding=First(Field("装帧"),m.Binding);
            m.Isbn=First(EditionIsbn(Field("ISBN")),m.Isbn);
        }

        internal static bool ReadBookSubject(MatchItem m,string html)
        {
            if(!DoubanBook(m) || DbPage(m,Meta(html,"og:url"))!=DbPage(m,m.Douban)) return false;
            CheckDbIdentity(new Snapshot{Item=m},html);
            var isbn=DoubanEditionIsbn(m,html);
            if(EditionIsbn(m.Isbn)!=null && EditionIsbn(Meta(html,"book:isbn"))!=null && isbn==null) return false;
            var info=G(html,@"<div\b[^>]*\bid=[""']info[""'][^>]*>(.{0,30000}?</div>)");
            Publication(m,info);
            m.Name=First(Meta(html,"og:title"),m.Name);
            m.Who=First(m.Who,Meta(html,"book:author"));
            m.Pic=First(BookImage(Meta(html,"og:image")),BookImage(m.Pic),NeoBookImage(m)?m.Pic:null);
            m.Isbn=First(isbn,m.Isbn);
            m.BookWork=First(G(html,@"href=[""'](?:https://book\.douban\.com)?/works/([1-9]\d{0,11})/?[""']"),m.BookWork);
            return Data.Filled(m.Name);
        }

        internal static List<MatchItem> ParseBookEditions(string html,string work,string anchor)
        {
            var items=new List<MatchItem>();
            var seen=new HashSet<string>();
            var blocks=Regex.Split(html,@"<div\b[^>]*class=[""']bkimg[""'][^>]*>",RegexOptions.IgnoreCase,TimeSpan.FromSeconds(1));
            foreach(var row in blocks.Skip(1))
            {
                var block=row.Substring(0,Math.Min(10000,row.Length));
                var id=G(block,@"^\s*<a\b[^>]*href=[""'](?:https://book\.douban\.com)?/subject/([1-9]\d{0,11})/?[""']");
                if(id=="" || seen.Contains(id))continue;
                var desc=G(block,@"<div\b[^>]*class=[""']bkdesc[""'][^>]*>(.{0,7000}?</div>)");
                var title=Plain(G(desc,@"<a\b[^>]*href=[""'](?:https://book\.douban\.com)?/subject/"+id+@"/?[""'][^>]*>(.*?)</a>"));
                if(title=="" || title.Length>300)continue;
                var m=BookSubject(id);
                m.Name=title;
                m.BookWork=work;
                m.Pic=BookImage(G(G(block,@"^(.*?)</a>"),@"<img\b[^>]*\bsrc=[""']([^""']+)"));
                Publication(m,desc);
                seen.Add(id);
                items.Add(m);
            }
            // Reject login/verification pages and unrelated lists, even for identical titles.
            return items.Any(x=>x.Douban==anchor) ? items : new List<MatchItem>();
        }

        internal static void MergeBook(MatchItem target,MatchItem other)
        {
            if(target.Kind=="书籍" && other.Kind=="书籍")
            {
                if(DoubanBook(target) && DoubanBook(other) && !SameBookEdition(target,other))return;
                AttachCommunity(target,other);
                if(NeoKey(other.Key,"书籍") && (target.Key==other.Key || target.NeoBook==other.Key))target.NeoWork=First(other.NeoWork,target.NeoWork);
            }
            target.Publisher=First(target.Publisher,other.Publisher);
            target.Translator=First(target.Translator,other.Translator);
            target.Binding=First(target.Binding,other.Binding);
            target.BookWork=First(target.BookWork,other.BookWork);
            target.Isbn=First(EditionIsbn(target.Isbn),EditionIsbn(other.Isbn));
            target.Original=First(target.Original,other.Original);
            target.Year=First(target.Year,other.Year);
            target.Who=First(target.Who,other.Who);
            // Prefer the photograph of the primary printing. A shared title or
            // ISBN cannot establish that a different printing has the same jacket.
            if(DoubanBook(target) && !NeoBookImage(target))
            {
                var pic=First(BookImage(target.Pic),BookImage(other.Pic));
                if(!Data.Filled(pic) && NeoBookImage(other) && SameBookEdition(target,other) &&
                    (target.Key==other.Key || target.NeoBook==other.Key) &&
                    (!Data.Filled(target.Year) || !Data.Filled(other.Year) || target.Year==other.Year))
                    pic=other.Pic;
                target.Pic=pic;
            }
        }

        static string EditionCache(string work,bool partial=false) => Path.Combine(CacheDir,
            WorkNumber(work)?"豆瓣版本":"NeoDB版本",work+(partial?".partial.json":".json"));
        static bool WorkNumber(string work)=>Is(work,@"^[1-9]\d{0,11}$");
        internal static List<MatchItem> CachedEditions(MatchItem anchor, bool fresh=false)
        {
            var rows=CachedFamily(anchor,false,fresh);
            if(rows.Count==0)return CachedFamily(anchor,true,fresh);
            return rows;
        }
        static List<MatchItem> CachedFamily(MatchItem anchor,bool neo,bool fresh=false)
        {
            if(neo ? !Is(anchor?.NeoWork,"^[a-zA-Z0-9]{15,32}$") :
                !DoubanBook(anchor) || !WorkNumber(anchor.BookWork))return new List<MatchItem>();
            try
            {
                var file=new FileInfo(EditionCache(neo ? anchor.NeoWork : anchor.BookWork));
                if(neo && !fresh)
                {
                    var incomplete=new FileInfo(EditionCache(anchor.NeoWork,true));
                    if(incomplete.Exists && (!file.Exists || incomplete.LastWriteTimeUtc>file.LastWriteTimeUtc))
                        file=incomplete;
                }
                if(file.Exists && file.Length<=3000000 && (!fresh || file.LastWriteTimeUtc>DateTime.UtcNow.AddDays(-2)))
                {
                    var rows=new JavaScriptSerializer{MaxJsonLength=3000000}.Deserialize<List<MatchItem>>(File.ReadAllText(file.FullName));
                    if(rows.Count<=3000 && (neo ?
                        rows.Any(x=>SameBookEdition(x,anchor) && (x.Key==anchor.Key || x.Key==anchor.NeoBook ||
                            DoubanBook(x) && DoubanBook(anchor))) &&
                        rows.All(x=>x.NeoWork==anchor.NeoWork && EditionCandidate(x) && (NeoKey(x.Key,"书籍") || DoubanBook(x))) :
                        rows.Any(x=>x.Douban==anchor.Douban && SameBookEdition(x,anchor)) && rows.All(x=>x.BookWork==anchor.BookWork && x.Key.StartsWith("/douban/book/"))))
                    {
                        foreach(var x in rows)x.Validate("书籍");
                        return rows;
                    }
                }
            }
            catch { /* Optional cache; invalid entries never replace online data. */ }
            return new List<MatchItem>();
        }

        static void CacheEditions(string work,List<MatchItem> items,bool partial=false)
        {
            if(!(WorkNumber(work) || Is(work,"^[a-zA-Z0-9]{15,32}$")) || items.Count==0)return;
            try
            {
                var path=EditionCache(work,partial);
                var dir=Directory.CreateDirectory(Path.GetDirectoryName(path));
                var text=new JavaScriptSerializer{MaxJsonLength=3000000}.Serialize(items);
                if(Encoding.UTF8.GetByteCount(text)>3000000)return;
                var pending=Data.PendingFile(path);
                File.WriteAllText(pending,text);
                if(File.Exists(path))File.Replace(pending,path,null);else File.Move(pending,path);
                foreach(var stale in dir.GetFiles("*.json").OrderByDescending(f=>f.LastWriteTimeUtc).Skip(80))stale.Delete();
            }
            catch { /* A read-only cache must not prevent selecting an edition. */ }
        }

        internal static bool OpenEdition(MatchItem m) => m?.Kind=="书籍" && Is(m.Key,@"^/edition/OL[1-9]\d{0,12}M$");
        static bool IsbnEdition(MatchItem m) => m?.Kind=="书籍" && Is(m.Key,@"^/local/[0-9a-f]{64}$") && EditionIsbn(m.Isbn)!=null;
        internal static bool EditionCandidate(MatchItem m) => DoubanBook(m) || OpenEdition(m) || IsbnEdition(m) ||
            (m?.Kind=="书籍" && NeoKey(m.Key,"书籍") &&
             (Data.Filled(m.Who) || Data.Filled(m.Publisher) || EditionIsbn(m.Isbn)!=null));

        internal static string EditionSource(MatchItem m) =>
            OpenEdition(m) ? "Open Library" : IsbnEdition(m) && !DoubanBook(m) ? "ISBN 书目" :
            NeoKey(m.Key,"书籍") ? "NeoDB" : "豆瓣读书";
        internal static string EditionId(MatchItem m) => DoubanBook(m) ? DbPage(m,m.Douban) : m.Key;
        internal static string FamilyId(MatchItem m) => WorkNumber(m.BookWork) ? "db:"+m.BookWork :
            Is(m.NeoWork,"^[a-zA-Z0-9]{15,32}$") ? "neo:"+m.NeoWork :
            OpenEdition(m) && Is(m.Ol,@"^OL[1-9]\d*W$") ? "ol:"+m.Ol : EditionId(m);

        // Author and date are ranking hints, never evidence for merging books or scores.
        static HashSet<string> BookCreditsForOrder(string by) => new HashSet<string>(
            BookWriters(by).Take(10)
                .SelectMany(CreatorKeys).Where(k=>k.Length>=2));
        static bool BookCredit(HashSet<string> authors,MatchItem m) =>
            authors.Count>0 && BookWriters(m.Who).Take(10).Any(n=>authors.Contains(PersonKey(n)) || CreatorKeys(n).Any(authors.Contains));

        internal static bool HasOpenWork(MatchItem m) =>
            m?.Kind=="书籍" && Is(m.Ol,@"^OL[1-9]\d*W$") && !OpenEdition(m);

        // An ISBN identifies a publication, but the reader may have pasted it into another book.
        internal static bool RelatedBook(MatchItem hint,MatchItem row)
        {
            if(hint?.Kind!="书籍" || row?.Kind!="书籍")return false;
            if(SameBookEdition(hint,row) ||
                WorkNumber(hint.BookWork) && hint.BookWork==row.BookWork ||
                Is(hint.NeoWork,"^[a-zA-Z0-9]{15,32}$") && hint.NeoWork==row.NeoWork ||
                Is(hint.Ol,@"^OL[1-9]\d*W$") && hint.Ol==row.Ol)return true;
            if(!Titles(hint).Select(SearchKey).Where(Data.Filled).Intersect(Titles(row).Select(SearchKey)).Any())return false;
            var authors=BookCreditsForOrder(hint.Who);
            return authors.Count==0 || !Data.Filled(row.Who) || BookCredit(authors,row);
        }

        internal static List<MatchItem> OrderEditions(List<MatchItem> rows,string title,string year,MatchItem hint=null)
        {
            if(rows.Count<=1)return rows;
            var authors=BookCreditsForOrder(hint?.Who);
            // The work's first publication year is not a request for that printing.
            // Keep explicit years and the reader's selection ahead of language preference.
            var preferChinese=!Data.Filled(year) && (ChineseTitles.Chinese(title) || HasOpenWork(hint) ||
                hint?.Key?.StartsWith("/wd/")==true);
            var requested=First(year,hint?.Year);
            var known=new HashSet<string>(VerifiedBookEditions(hint,title).Select(EditionId));
            var hits=rows.Select(m=>new {
                Item=m, Exact=QueryExact(m,title) || HasOpenWork(hint) && hint.Ol==m.Ol, Author=BookCredit(authors,m),
                Verified=!Data.Filled(year) && known.Contains(EditionId(m)),
                Chinese=preferChinese && (ChineseTitles.Chinese(m.Name) || m.Binding=="中文版"),
                Date=Data.Filled(requested) && m.Year==requested,
                Anchor=EditionCandidate(hint) && SameBookEdition(m,hint)
            });
            return hits.GroupBy(x=>FamilyId(x.Item))
                .OrderByDescending(g=>g.Any(x=>x.Anchor))
                .ThenByDescending(g=>g.Any(x=>x.Verified && x.Chinese))
                .ThenByDescending(g=>g.Any(x=>x.Exact && x.Author))
                .ThenByDescending(g=>g.Any(x=>x.Chinese && x.Exact && (authors.Count==0 || x.Author)))
                .ThenByDescending(g=>g.Any(x=>x.Verified))
                .ThenByDescending(g=>g.Any(x=>x.Exact && x.Date && (authors.Count==0 || x.Author)))
                .ThenByDescending(g=>g.Any(x=>x.Exact))
                .ThenByDescending(g=>g.Any(x=>x.Author))
                .ThenByDescending(g=>g.Any(x=>x.Date))
                .ThenByDescending(g=>g.Count()>1)
                .SelectMany(g=>g.OrderByDescending(x=>x.Anchor)
                    .ThenByDescending(x=>x.Verified && x.Chinese)
                    .ThenByDescending(x=>x.Exact && x.Author)
                    .ThenByDescending(x=>x.Chinese && (x.Exact || x.Author))
                    .ThenByDescending(x=>x.Date)
                    .ThenByDescending(x=>x.Exact)
                    .ThenByDescending(x=>x.Author)
                    .ThenByDescending(x=>ChineseTitles.Chinese(x.Item.Name))
                    .ThenByDescending(x=>AllowedCover(x.Item.Pic))
                    .ThenByDescending(x=>Data.Filled(x.Item.Publisher))
                    .ThenByDescending(x=>x.Item.CommunityVotes.GetValueOrDefault())
                    .ThenByDescending(x=>x.Item.Year,StringComparer.Ordinal)).Select(x=>x.Item).ToList();
        }

        internal static MatchItem FamilySeed(IEnumerable<MatchItem> hits,string q,MatchItem hint=null)
        {
            var authors=BookCreditsForOrder(hint?.Who);
            return hits.Where(m=>m.Kind=="书籍" && NeoKey(m.Key,"书籍") &&
                Is(m.NeoWork,"^[a-zA-Z0-9]{15,32}$") && Data.Filled(m.Who) && (QueryExact(m,q) || SearchRank(q,m)>=8))
                .OrderByDescending(m=>BookCredit(authors,m))
                .ThenByDescending(m=>QueryExact(m,q)).ThenByDescending(Evidence)
                .ThenByDescending(m=>m.CommunityVotes.GetValueOrDefault()).FirstOrDefault();
        }

        internal static List<MatchItem> KeepEditionChoices(List<MatchItem> current,IEnumerable<MatchItem> cached)
        {
            // Retain complete previously seen editions if this request only returned a few.
            // Never transfer ratings or covers between candidates during this union.
            var result=current.ToList();
            var index=new Dictionary<string,int>();
            for(int i=0;i<result.Count;i++)
                if(EditionCandidate(result[i]))index[EditionId(result[i])]=i;
            foreach(var item in cached.Where(EditionCandidate))
            {
                var id=EditionId(item);
                if(!index.TryGetValue(id,out var at))
                {
                    index[id]=result.Count;
                    result.Add(item);
                    continue;
                }
                // A live search snippet for this exact edition can omit its ISBN
                // even though the local bibliography already contains it.
                var row=result[at];
                if(ReferenceEquals(row,item) || EditionIsbn(row.Isbn)!=null || EditionIsbn(item.Isbn)==null || !SameBookEdition(row,item) ||
                    Data.Filled(row.Year) && Data.Filled(item.Year) && row.Year!=item.Year)continue;
                var copy=CopyCandidate(row);
                copy.Isbn=EditionIsbn(item.Isbn);
                copy.Publisher=First(copy.Publisher,item.Publisher);
                copy.Translator=First(copy.Translator,item.Translator);
                copy.Binding=First(copy.Binding,item.Binding);
                copy.Year=First(copy.Year,item.Year);
                copy.Who=First(copy.Who,item.Who);
                result[at]=copy;
            }
            return result;
        }

        internal static List<MatchItem> WithCachedEditions(List<MatchItem> hits,string title,MatchItem hint,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var verified=VerifiedBookEditions(hint,title).ToList();
            if(verified.Count>0)hits=KeepEditionChoices(hits,verified);
            var possible=new[]{hint}.Where(EditionCandidate).Concat(hits.Where(m=>EditionCandidate(m) &&
                (Data.Filled(m.BookWork) || Data.Filled(m.NeoWork)) && QueryExact(m,title))).ToList();
            var found=new List<MatchItem>();
            var opened=new HashSet<string>();
            foreach(var m in possible)
            {
                token.ThrowIfCancellationRequested();
                if(WorkNumber(m.BookWork) && opened.Add(m.BookWork))found.AddRange(CachedFamily(m,false));
                if(Is(m.NeoWork,"^[a-zA-Z0-9]{15,32}$") && opened.Add(m.NeoWork))found.AddRange(CachedFamily(m,true));
                if(opened.Count>=4)break;
            }
            return found.Count==0 ? hits : KeepEditionChoices(hits,found);
        }

        // Only expand an author's exact title, or the work explicitly opened.
        // Keep original-work cards for browsing deeper pages. Never substitute
        // an unrelated edition just because a publisher or year matches.
        internal static List<MatchItem> OpenEditionSeeds(IEnumerable<MatchItem> hits,MatchItem hint,string title)
        {
            if(hint?.Kind!="书籍" || ReferenceKey(title)!=null)return new List<MatchItem>();
            var authors=BookCreditsForOrder(hint.Who);
            bool Work(MatchItem m)=>HasOpenWork(m) && Is(m.Ol,@"^OL[1-9]\d{0,12}W$") &&
                (m.Key=="/ol/"+m.Ol || m==hint && !EditionCandidate(m) && (m.Key?.StartsWith("/wd/")==true || m.Key?.StartsWith("/local/")==true));
            return new[]{hint}.Concat(hits).Where(m=>Work(m) && (m==hint && QueryExact(m,title) ||
                QueryExact(m,title) && BookCredit(authors,m)))
                .GroupBy(m=>m.Ol).Select(g=>g.First()).OrderByDescending(m=>m==hint)
                .ThenByDescending(m=>Data.Filled(hint.Year) && m.Year==hint.Year)
                .ThenBy(m=>Is(m.Year,@"^\d{4}$") ? m.Year : "9999",StringComparer.Ordinal).Take(2).ToList();
        }

        // Request an edition filtered *inside* a known work. The first 20 unfiltered
        // printings often omit every Chinese translation of a widely published book.
        internal static MatchItem OpenChineseRecord(Json result,MatchItem parent)
        {
            if(!HasOpenWork(parent) || !Is(parent.Ol,@"^OL[1-9]\d{0,12}W$"))return null;
            foreach(var work in Rows(result,"docs").Where(w=>S(w,"key")=="/works/"+parent.Ol))
            foreach(var row in Rows(Obj(work,"editions"),"docs"))
            {
                if(!Strings(row,"language").Any(code=>code=="chi" || code=="zho" || code=="zh"))continue;
                var m=Edition(row,parent);
                if(m==null || m.Name.Length>300)continue;
                var numbers=Strings(row,"isbn").Select(EditionIsbn).Where(Data.Filled).Distinct().Take(2).ToList();
                var years=Strings(row,"publish_year").Where(y=>Is(y,@"^[12]\d{3}$")).Distinct().Take(2).ToList();
                var cover=S(row,"cover_i");
                m.Isbn=numbers.Count==1 ? numbers[0] : null;
                m.Year=years.Count==1 ? years[0] : null;
                m.Publisher=string.Join("、",Strings(row,"publisher").Take(2));
                m.Binding="中文版";
                m.Original=First(parent.Original,parent.Name,m.Name);
                // Some Chinese-language records use pinyin. Keep the actual printed
                // title available and never present a romanization as a translation.
                if(ChineseTitles.Chinese(m.Name))m.ChineseName=m.Name;
                if(Is(cover,@"^[1-9]\d{0,11}$"))m.Pic="https://covers.openlibrary.org/b/id/"+cover+"-M.jpg";
                return m;
            }
            return null;
        }

        internal static async Task<MatchItem> ChineseOpenEdition(MatchItem parent,CancellationToken t)
        {
            t.ThrowIfCancellationRequested();
            if(!HasOpenWork(parent) || !Is(parent.Ol,@"^OL[1-9]\d{0,12}W$") || !SearchAvailable("openlibrary.org"))return null;
            const string url="https://openlibrary.org/search.json?lang=zh&limit=1&fields=key,editions,editions.key,editions.title,"+
                "editions.language,editions.isbn,editions.publisher,editions.publish_year,editions.cover_i&q=";
            try
            {
                var data=await DirectoryJson(url+E("key:/works/"+parent.Ol+" language:chi"),t,6).ConfigureAwait(false);
                t.ThrowIfCancellationRequested();
                return OpenChineseRecord(data,parent);
            }
            catch { t.ThrowIfCancellationRequested(); return null; }
        }

        internal static async Task<List<MatchItem>> ExtraEditions(List<MatchItem> hits,MatchItem hint,string title,CancellationToken token,
            Action<List<MatchItem>> early=null)
        {
            if(hint==null || !SearchAvailable("openlibrary.org"))return hits;
            var seeds=OpenEditionSeeds(hits,hint,title);
            if(seeds.Count==0)return hits;
            var translations=hits.Where(m=>EditionCandidate(m) && (ChineseTitles.Chinese(m.Name) || m.Binding=="中文版") &&
                RelatedBook(hint,m)).Take(6).Count();
            if(translations>=6)return hits;
            async Task<List<MatchItem>> Chinese()
            {
                var match=await ChineseOpenEdition(seeds[0],token).ConfigureAwait(false);
                return match==null ? new List<MatchItem>() : new List<MatchItem>{match};
            }
            // Up to two ordinary first pages plus one language-filtered request.
            // Publish completed results without waiting for a slower sibling.
            var pending=new List<Task<List<MatchItem>>>();
            if(translations==0)pending.Add(Chinese());
            pending.AddRange(seeds.Select(seed=>Within(10,token,ct=>Editions(seed,0,ct))));
            while(pending.Count>0)
            {
                var first=await Task.WhenAny(pending).ConfigureAwait(false);
                pending.Remove(first);
                var page=await first.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if(page.Count==0)continue;
                hits=KeepEditionChoices(hits,page);
                early?.Invoke(hits);
            }
            return hits;
        }

        internal static async Task<byte[]> PublicationThumbnail(MatchItem m,bool online,CancellationToken t)
        {
            if(online && (IsbnEdition(m) || OpenEdition(m)) && !DoubanBook(m) && !Data.Filled(m.Pic) &&
                EditionIsbn(m.Isbn)!=null && PublicOptions.Enabled("covers.openlibrary.org"))
                return (await BookEditionCover(m,t).ConfigureAwait(false)).Bytes;
            return await BookThumbnail(m,online,t).ConfigureAwait(false);
        }

        // Match siblings by the catalog work identifier. A title alone is ambiguous.
        internal static async Task<List<MatchItem>> NeoFamily(MatchItem seed,CancellationToken t,Action<List<MatchItem>> early=null)
        {
            t.ThrowIfCancellationRequested();
            var cached=CachedFamily(seed,true,true);
            if(cached.Count>1)return cached;
            var rows=new List<MatchItem>();
            cached=CachedFamily(seed,true);
            if(!SearchAvailable("neodb.social") || !EditionCandidate(seed) || OpenEdition(seed))return cached;
            try{
                var anchor=NeoKey(seed.Key,"书籍")?seed:await CommunityEdition(Task.FromResult(seed),seed,t).ConfigureAwait(false);
                if(anchor==null||!SameBookEdition(seed,anchor)||!NeoKey(anchor.Key,"书籍"))return cached;
                if(!Data.Filled(anchor.NeoWork))anchor=await Detail(anchor,t).ConfigureAwait(false);
                if(!Is(anchor.NeoWork,"^[a-zA-Z0-9]{15,32}$"))return cached;
                // Cache only the source edition and its own siblings. Keep a
                // selected local printing separate from the source response.
                if(seed.NeoWork!=anchor.NeoWork)cached=CachedFamily(anchor,true);
                rows.Add(Data.Copy(anchor));
                var url=Neo+"/api"+anchor.Key+"/sibling/";
                // Bound the request budget and keep completed pages if a later request fails.
                var timer=System.Diagnostics.Stopwatch.StartNew();
                for(int page=1;page<=4 && timer.Elapsed.TotalSeconds<8;page++){
                    var json=await DirectoryJson(url+(page==1?"":"?page="+page),t,6).ConfigureAwait(false);
                    var batch=Rows(json).Select(FromNeo).Where(m=>m?.Kind=="书籍" &&
                        m.NeoWork==anchor.NeoWork && NeoKey(m.Key,"书籍") && EditionCandidate(m)).ToList();
                    rows.AddRange(batch);
                    var pages=Count(S(json,"pages")) ?? 1;
                    if(page==1 && pages>1 && batch.Count>0 && early!=null)
                        early(rows.Select(CopyCandidate).ToList());
                    if(page>=pages){
                        var full=rows.GroupBy(EditionId).Select(g=>g.First()).ToList();
                        if(full.Count>1)CacheEditions(anchor.NeoWork,full);
                        if(full.Count>1 || cached.Count==0)return full;
                        break;
                    }
                }
            }catch{t.ThrowIfCancellationRequested();}
            var partial=rows.Concat(cached).GroupBy(EditionId).Select(g=>g.First()).ToList();
            // A short or interrupted lookup can be reused offline, but cannot suppress
            // the next online request or replace the last complete directory.
            if(rows.Count>1 && partial.Count>1)CacheEditions(rows[0].NeoWork,partial,true);
            return partial;
        }

        internal static async Task<List<MatchItem>> BookFamily(MatchItem seed,CancellationToken t)
        {
            if(!EditionCandidate(seed))return new List<MatchItem>();
            if(OpenEdition(seed) || IsbnEdition(seed) && !DoubanBook(seed))return new List<MatchItem>{seed};
            var found=await NeoFamily(seed,t).ConfigureAwait(false);
            return new[]{seed}.Concat(found).GroupBy(EditionId).Select(g=>g.First()).ToList();
        }

        internal static string QueryIsbn(string q) => EditionIsbn(Regex.Replace(Data.NormalizeText(q, NormalizationForm.FormKC),
            @"(?i)^\s*ISBN(?:-1[03])?[\s:：]*",""));
        static async Task<List<MatchItem>> ByIsbn(string isbn,CancellationToken t)
        {
            var result=new List<MatchItem>();
            using(var time=CancellationTokenSource.CreateLinkedTokenSource(t))
            {
                time.CancelAfter(TimeSpan.FromSeconds(10));
                var url="https://book.douban.com/isbn/"+isbn+"/";
                using(var response=await http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,time.Token).ConfigureAwait(false))
                {
                    // Follow only a single canonical Douban book subject redirect.
                    if((int)response.StatusCode/100!=3 || response.Headers.Location==null)return result;
                    var page=DbPage(new MatchItem{Kind="书籍"},new Uri(new Uri(url),response.Headers.Location).AbsoluteUri);
                    if(page==null)return result;
                    var m=BookSubject(new Uri(page).Segments.Last().TrimEnd('/'));
                    if(ReadBookSubject(m,await Html(page,t).ConfigureAwait(false)) && m.Isbn==isbn)result.Add(m);
                }
            }
            return result;
        }
    }
}
