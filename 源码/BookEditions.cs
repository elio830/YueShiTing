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
            m.Pic=First(BookImage(Meta(html,"og:image")),BookImage(m.Pic));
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
            if(DoubanBook(target) && !NeoBookImage(target))
                target.Pic=NeoBookImage(other) && SameBookEdition(target,other)?other.Pic:First(BookImage(target.Pic),BookImage(other.Pic));
        }

        static string EditionCache(string work) => Path.Combine(CacheDir,WorkNumber(work)?"豆瓣版本":"NeoDB版本",work+".json");
        static bool WorkNumber(string work)=>Is(work,@"^[1-9]\d{0,11}$");
        internal static List<MatchItem> CachedEditions(MatchItem anchor, bool fresh=false)
        {
            var neo=Is(anchor?.NeoWork,"^[a-zA-Z0-9]{15,32}$");
            if(!neo && (!DoubanBook(anchor) || !WorkNumber(anchor.BookWork)))return new List<MatchItem>();
            try
            {
                var file=new FileInfo(EditionCache(neo ? anchor.NeoWork : anchor.BookWork));
                if(file.Exists && file.Length<=3000000 && (!fresh || file.LastWriteTimeUtc>DateTime.UtcNow.AddDays(-2)))
                {
                    var rows=new JavaScriptSerializer{MaxJsonLength=3000000}.Deserialize<List<MatchItem>>(File.ReadAllText(file.FullName));
                    if(rows.Count<=3000 && (neo ?
                        rows.Any(x=>SameBookEdition(x,anchor)) && rows.All(x=>x.NeoWork==anchor.NeoWork && EditionCandidate(x)) :
                        rows.Any(x=>x.Douban==anchor.Douban) && rows.All(x=>x.BookWork==anchor.BookWork && x.Key.StartsWith("/douban/book/"))))
                    {
                        foreach(var x in rows)x.Validate("书籍");
                        return rows;
                    }
                }
            }
            catch { /* Optional cache; invalid entries never replace online data. */ }
            return new List<MatchItem>();
        }

        static void CacheEditions(string work,List<MatchItem> items)
        {
            if(!(WorkNumber(work) || Is(work,"^[a-zA-Z0-9]{15,32}$")) || items.Count==0)return;
            try
            {
                var path=EditionCache(work);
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

        internal static bool EditionCandidate(MatchItem m) => DoubanBook(m) ||
            (m?.Kind=="书籍" && NeoKey(m.Key,"书籍") &&
             (Data.Filled(m.Who) || Data.Filled(m.Publisher) || EditionIsbn(m.Isbn)!=null));

        internal static string EditionId(MatchItem m) => DoubanBook(m) ? DbPage(m,m.Douban) : m.Key;
        internal static string FamilyId(MatchItem m) => Is(m.NeoWork,"^[a-zA-Z0-9]{15,32}$") ?
            "neo:"+m.NeoWork : WorkNumber(m.BookWork) ? "db:"+m.BookWork : EditionId(m);

        internal static List<MatchItem> OrderEditions(List<MatchItem> rows,string title,string year) =>
            rows.GroupBy(FamilyId)
                .OrderByDescending(g=>year!=null && g.Any(m=>m.Year==year))
                .ThenByDescending(g=>g.Any(m=>QueryExact(m,title)))
                .ThenByDescending(g=>g.Count()>1)
                .SelectMany(g=>g.OrderByDescending(m=>year!=null && m.Year==year)
                    .ThenByDescending(m=>QueryExact(m,title))
                    .ThenByDescending(m=>ChineseTitles.Chinese(m.Name))
                    .ThenByDescending(m=>AllowedCover(m.Pic))
                    .ThenByDescending(m=>Data.Filled(m.Publisher))
                    .ThenByDescending(m=>m.Year,StringComparer.Ordinal)).ToList();

        internal static MatchItem FamilySeed(IEnumerable<MatchItem> hits,string q) =>
            hits.Where(m=>m.Kind=="书籍" && NeoKey(m.Key,"书籍") && Data.Filled(m.NeoWork) &&
                Data.Filled(m.Who) && (QueryExact(m,q) || SearchRank(q,m)>=8))
                .OrderByDescending(m=>QueryExact(m,q)).ThenByDescending(Evidence)
                .ThenByDescending(m=>m.CommunityVotes.GetValueOrDefault()).FirstOrDefault();

        // Match siblings by the catalog work identifier. A title alone is ambiguous.
        internal static async Task<List<MatchItem>> BookFamily(MatchItem seed,CancellationToken t)
        {
            var cached=CachedEditions(seed);
            var rows=new List<MatchItem>();
            if(!PublicOptions.Enabled("neodb.social") || !EditionCandidate(seed))return cached;
            try{
                var anchor=NeoKey(seed.Key,"书籍")?seed:await CommunityEdition(Task.FromResult(seed),seed,t).ConfigureAwait(false);
                if(anchor==null||!SameBookEdition(seed,anchor)||!NeoKey(anchor.Key,"书籍"))return cached;
                if(!Data.Filled(anchor.NeoWork))anchor=await Detail(anchor,t).ConfigureAwait(false);
                if(!Is(anchor.NeoWork,"^[a-zA-Z0-9]{15,32}$"))return cached;
                var selected=Data.Copy(seed);
                selected.NeoWork=anchor.NeoWork;
                rows.Insert(0,selected);
                var url=Neo+"/api"+anchor.Key+"/sibling/";
                // Bound the request budget and keep completed pages if a later request fails.
                var timer=System.Diagnostics.Stopwatch.StartNew();
                for(int page=1;page<=4 && timer.Elapsed.TotalSeconds<8;page++){
                    var json=await DirectoryJson(url+(page==1?"":"?page="+page),t,6).ConfigureAwait(false);
                    var batch=Rows(json).Select(FromNeo).Where(m=>m?.Kind=="书籍" &&
                        m.NeoWork==anchor.NeoWork && EditionCandidate(m)).ToList();
                    rows.AddRange(batch);
                    if(page >= (Count(S(json,"pages")) ?? 1)){
                        if(rows.Count>1)CacheEditions(anchor.NeoWork,rows.GroupBy(EditionId).Select(g=>g.First()).ToList());
                        return rows.GroupBy(EditionId).Select(g=>g.First()).ToList();
                    }
                }
            }catch{t.ThrowIfCancellationRequested();}
            return rows.Concat(cached).GroupBy(EditionId).Select(g=>g.First()).ToList();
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
