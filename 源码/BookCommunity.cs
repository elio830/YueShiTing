using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Journal
{
    static partial class Catalog
    {
        internal const string BookCommunitySource="NeoDB 同版评分";

        // Preserve the selected Douban subject as the primary key. A second key
        // identifies the community page, never the edition artwork.
        internal static string CommunityPage(MatchItem m) =>
            m==null ? null : NeoKey(m.Key,m.Kind) ? m.Page :
            m.Kind=="书籍" && NeoKey(m.NeoBook,"书籍") ? Neo+m.NeoBook : null;

        internal static bool SameSnapshotIdentity(MatchItem a,MatchItem b)
        {
            if(a==null || b==null || a.Kind!=b.Kind || LinkConflict(a,b))return false;
            if(a.Kind=="音乐" && Data.Filled(a.MusicGroup) && Data.Filled(b.MusicGroup) && a.MusicGroup!=b.MusicGroup)return false;
            if(DoubanBook(a) && DoubanBook(b))return SameBookEdition(a,b);
            return Data.Filled(a.Key) && a.Key==b.Key;
        }

        internal static bool SameBookEdition(MatchItem a,MatchItem b)
        {
            if(a?.Kind!="书籍" || b?.Kind!="书籍")return false;
            var x=DbPage(a,a.Douban);var y=DbPage(b,b.Douban);
            if(x!=null && y!=null && x!=y)return false;
            var left=EditionIsbn(a.Isbn);var right=EditionIsbn(b.Isbn);
            if(left!=null && right!=null && left!=right)return false;
            if(x!=null && x==y)return true;
            if(NeoKey(a.Key,"书籍") && a.Key==b.Key)return true;
            return left!=null && left==right &&
                (!Data.Filled(a.Year) || !Data.Filled(b.Year) || a.Year==b.Year);
        }

        internal static void AttachCommunity(MatchItem target,MatchItem source)
        {
            if(!DoubanBook(target) || NeoKey(target.Key,"书籍") || !SameBookEdition(target,source))return;
            var key=NeoKey(source.Key,"书籍")?source.Key:source.NeoBook;
            if(!NeoKey(key,"书籍"))return;
            if(target.NeoBook!=key && Data.Filled(target.NeoBook))return;
            target.NeoBook=key;
            if(source.CommunityVotes>0 && source.Community>=0 && source.Community<=10 && Data.Day(source.SourceDay)
                && (!Data.Day(target.SourceDay) || string.CompareOrdinal(target.SourceDay,source.SourceDay)<=0))
            {
                target.Community=source.Community;
                target.CommunityVotes=source.CommunityVotes;
                target.SourceDay=source.SourceDay;
            }
            target.Goodreads=First(target.Goodreads,source.Goodreads);
            target.Ol=First(target.Ol,source.Ol);
            target.Wikidata=First(target.Wikidata,source.Wikidata);
        }

        internal static Rating CommunityScore(MatchItem m)
        {
            var url=CommunityPage(m);
            if(url==null || !(m.Community>=0 && m.Community<=10) || !Data.Day(m.SourceDay))return null;
            return new Rating{Site="NeoDB",Url=url,Value=m.Community.Value,Scale=10,Votes=m.CommunityVotes,Date=m.SourceDay};
        }

        internal static MatchItem MatchCommunityBook(MatchItem edition,IEnumerable<MatchItem> entries)
        {
            var hits=entries.Where(x=>x!=null && NeoKey(x.Key,"书籍") && SameBookEdition(edition,x))
                .GroupBy(x=>x.Key).Select(g=>g.First()).ToList();
            var direct=hits.Where(x=>DoubanBook(x) && DoubanBook(edition)).ToList();
            if(direct.Count>0) hits=direct;
            return hits.Count==1 ? hits[0] : null;
        }

        // Search by ID first if we already matched the edition in the picker.
        // A title only supplies candidates. Never infer a rating from a title.
        static async Task<MatchItem> CommunityEdition(Task<MatchItem> verified,MatchItem seed,CancellationToken t)
        {
            async Task<List<MatchItem>> Find(string query) =>
                await NeoMatches(query,"书籍",t).ConfigureAwait(false);
            async Task<List<MatchItem>> ByKey() => new List<MatchItem>{
                FromNeo(await DirectoryJson(Neo+"/api"+seed.NeoBook,t,6).ConfigureAwait(false))};
            bool known=NeoKey(seed.NeoBook,"书籍");
            Exception error=null;
            async Task<MatchItem> Read(Task<List<MatchItem>> request)
            {
                List<MatchItem> candidates;
                try { candidates=await request.ConfigureAwait(false); }
                catch(Exception ex) { t.ThrowIfCancellationRequested();error=ex;return null; }
                return MatchCommunityBook(await verified.ConfigureAwait(false),candidates);
            }
            var result=await Read(known ? ByKey() : Find(seed.Name)).ConfigureAwait(false);
            if(known && result?.Key!=seed.NeoBook)result=null;
            var book=await verified.ConfigureAwait(false);
            if(result==null && known && !(error is AccessRestrictedException))
                result=await Read(Find(book.Name)).ConfigureAwait(false);
            if(result==null && EditionIsbn(book.Isbn) is string isbn && !(error is AccessRestrictedException))
                result=await Read(Find(isbn)).ConfigureAwait(false);
            if(result==null && error!=null)throw error;
            return result;
        }

        internal static void AddBookCommunity(Snapshot part,MatchItem linked)
        {
            if(linked==null || !SameBookEdition(part.Item,linked) || !NeoKey(linked.Key,"书籍"))
            {
                part.Status="NeoDB 未匹配到同一版本";
                return;
            }
            var score=CommunityScore(linked);
            if(score!=null)MergeScore(part,score);
            else part.Status="NeoDB 这一版暂无评分";
            LinkRef(part,"NeoDB","同一出版版本",linked.Page);
            if(EditionIsbn(part.Item.Isbn)==null && Is(linked.Goodreads,@"^\d+$"))
                LinkRef(part,"Goodreads","查看书籍原页","https://www.goodreads.com/book/show/"+linked.Goodreads);
        }

        internal static bool MissingBookCommunity(Snapshot s) => PublicOptions.Enabled("neodb.social") && DoubanBook(s?.Item) &&
            !NeoKey(s.Item.Key,"书籍") && !s.Scores.Any(x=>x.Site=="NeoDB") && s.CheckedSources?.ContainsKey(BookCommunitySource)!=true;

        // One retry for an interrupted connection. Do not retry access restrictions.
        static async Task<string> BookRatingPage(string url,CancellationToken t)
        {
            try { return await Html(url,t).ConfigureAwait(false); }
            catch(OperationCanceledException) when (!t.IsCancellationRequested) { }
            catch(TemporaryGatewayException) { }
            await Task.Delay(750,t).ConfigureAwait(false);
            return await Html(url,t).ConfigureAwait(false);
        }

        const string GoodreadsBase="https://www.goodreads.com/book/";
        static readonly SemaphoreSlim goodreadsSlots=new SemaphoreSlim(2);
        internal static string GoodreadsPage(string url)
        {
            var slug=G(url,@"^https://www\.goodreads\.com/book/show/([1-9]\d{0,13}(?:[-.][a-zA-Z0-9_-]+)?)/?(?:[?#][^\s]*)?$");
            return Data.Filled(slug) ? GoodreadsBase+"show/"+slug : null;
        }

        internal static Rating GoodreadsScore(MatchItem m,string url,string html)
        {
            var isbn=EditionIsbn(m.Isbn);
            var page=GoodreadsPage(url);
            if(page==null || isbn==null)return null;
            // The canonical link can point at a different translation. Only trust
            // the Book document for this ISBN. The aggregate is work-wide.
            foreach(var entry in Structured(html))
            {
                if(S(entry,"@type")!="Book" || EditionIsbn(S(entry,"isbn"))!=isbn) continue;
                var summary=Obj(entry,"aggregateRating");
                var value=Num(S(summary,"ratingValue"));
                var votes=Count(S(summary,"ratingCount"));
                if(!(votes>0 && value>0 && value<=5) ||
                   Data.Filled(S(summary,"bestRating")) && Num(S(summary,"bestRating"))!=5)continue;
                return new Rating{Site="Goodreads",Url=page,Value=decimal.Round(value.Value,2),Scale=5,
                    Date=Data.Today,Votes=votes,Edition="作品综合分"};
            }
            return null;
        }

        static async Task<string> GoodreadsByIsbn(string isbn,CancellationToken t)
        {
            var uri=new Uri(GoodreadsBase+"isbn/"+isbn);
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(t))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                using(var response=await http.GetAsync(uri,System.Net.Http.HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false))
                {
                    var status=(int)response.StatusCode;
                    if(status==403 || status==429)throw new AccessRestrictedException();
                    if(status/100!=3 || response.Headers.Location==null)return null;
                    return GoodreadsPage(new Uri(uri,response.Headers.Location).AbsoluteUri);
                }
            }
        }

        static async Task ReadGoodreads(Snapshot p,CancellationToken t)
        {
            var m=p.Item;
            var isbn=EditionIsbn(m.Isbn);
            var link=Is(m.Goodreads,@"^[1-9]\d{0,13}$") ? GoodreadsBase+"show/"+m.Goodreads : null;
            if(isbn==null)
            {
                if(link!=null)LinkRef(p,"Goodreads","查看书籍原页",link);
                return;
            }
            await goodreadsSlots.WaitAsync(t).ConfigureAwait(false);
            try
            {
                async Task<bool> TryRating(string page)
                {
                    if(page==null)return false;
                    try
                    {
                        LinkRef(p,"Goodreads","查看书籍原页",page);
                        var score=GoodreadsScore(m,page,await BookRatingPage(page,t).ConfigureAwait(false));
                        if(score==null)
                        {
                            p.References.RemoveAll(r=>r.Site=="Goodreads" && r.Url==page);
                            return false;
                        }
                        MergeScore(p,score);
                        return true;
                    }
                    catch(MissingPageException){p.References.RemoveAll(r=>r.Site=="Goodreads" && r.Url==page);return false;}
                }
                if(await TryRating(link).ConfigureAwait(false))return;
                var found=await GoodreadsByIsbn(isbn,t).ConfigureAwait(false);
                if(found!=link)await TryRating(found).ConfigureAwait(false);
            }
            finally { goodreadsSlots.Release(); }
        }
    }
}
