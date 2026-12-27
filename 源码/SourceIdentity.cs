using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Json = System.Collections.Generic.Dictionary<string,object>;

namespace Journal
{
    static partial class Catalog
    {
        // A single community page can point at several IMDb titles. Keep the page
        // and its own reviews, but never pick a different site's ID by position.
        internal static bool FilmEvidence(MatchItem item, Json entity)
        {
            if (entity == null || item?.Kind != "影视" || !Is(S(entity,"id"),@"^Q[1-9]\d*$")) return false;
            if (Data.Filled(item.Wikidata) && S(entity,"id") != item.Wikidata) return false;
            var db = G(DbPage(item,item.Douban), @"/subject/(\d+)/$");
            var imdb = RefId(entity,"P345");
            bool dbMatches = Data.Filled(db) && RefId(entity,"P4529") == db;
            if (Data.Filled(db) && Claims(entity,"P4529").Any() && !dbMatches) return false;
            if (Data.Filled(item.Imdb)) return item.Imdb == imdb;
            if (item.ImdbChoices != null)
                return item.ImdbChoices.Contains(imdb) && (dbMatches ||
                    item.Wikidata == S(entity,"id") && EntityNames(entity).Any(n=>QueryExact(item,n)));
            return dbMatches || item.Wikidata == S(entity,"id") && EntityNames(entity).Any(n=>QueryExact(item,n));
        }

        internal static bool ApplyFilmEvidence(MatchItem item, Json entity)
        {
            if (item?.ImdbChoices == null || !FilmEvidence(item,entity)) return false;
            item.Imdb = RefId(entity,"P345");
            item.ImdbChoices = null;
            item.VerifiedFilm = entity;
            return true;
        }

        static async Task CheckFilmLinks(MatchItem v, MatchItem previous, CancellationToken token)
        {
            if (v.ImdbChoices == null)
            {
                if (v.Kind != "影视" || (!Data.Filled(v.Douban) || !Data.Filled(previous.Douban) || v.Douban == previous.Douban)
                    && (!Data.Filled(v.Wikidata) || !Data.Filled(previous.Wikidata) || v.Wikidata == previous.Wikidata))
                    v.Imdb = First(v.Imdb,previous.Imdb);
                return;
            }
            v.Imdb = null;
            if (!PublicOptions.Enabled("www.wikidata.org") || !Is(v.Wikidata,@"^Q[1-9]\d*$")) return;
            using (var deadline=CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(5));
                try { ApplyFilmEvidence(v,await FilmEntity(v,deadline.Token).ConfigureAwait(false)); }
                catch { token.ThrowIfCancellationRequested(); }
            }
        }

        internal static string SavedSiteName(string value)
        {
            var name = value?.Trim();
            if (string.Equals(name, "Bangumi 番组计划", StringComparison.OrdinalIgnoreCase)) return "Bangumi";
            if (string.Equals(name, "RYM", StringComparison.OrdinalIgnoreCase)) return "Rate Your Music";
            if (string.Equals(name, "Discogs", StringComparison.OrdinalIgnoreCase)) return DiscogsSite;
            return name;
        }

        internal static bool ObservationDay(string date) =>
            Data.Day(date) && string.CompareOrdinal(date,Data.Today)<=0;

        // If the user already picked a film with independent, stable IDs, a
        // delayed NeoDB response should not hold up the other sources.
        static bool IndependentLinks(MatchItem m)=>m.Kind=="影视" && (Is(m.Bgm,@"^[1-9]\d{0,9}$") ||
            Is(m.Imdb,@"^tt\d{6,12}$") || DbPage(m,m.Douban)!=null || Is(m.Wikidata,@"^Q[1-9]\d*$"));

        static async Task<MatchItem> TimedDetail(MatchItem item,CancellationToken token)
        {
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(9));
                return await Detail(item,deadline.Token).ConfigureAwait(false);
            }
        }

        // A custom rating remains editable in the journal. To promote it to a
        // platform tile we also need that site's scale and matching source page.
        internal static bool RatingBelongsTo(MatchItem item,Rating rating,string site,string page=null)
        {
            if(item==null || rating==null || !ObservationDay(rating.Date) || !Data.Link(rating.Url) ||
                rating.Scale<=0 || rating.Value<0 || rating.Value>rating.Scale)return false;
            var url=rating.Url;
            switch(site)
            {
                case "豆瓣":
                    var db=DbPage(item,url);
                    var selected=DbPage(item,item.Douban) ?? DbPage(item,page);
                    return rating.Scale==10 && db!=null && (selected==null || selected==db);
                case "Rate Your Music":
                    if(item.Kind!="音乐" || rating.Scale!=5)return false;
                    var rym=RymPage(url);
                    var release=RymPage(item.Rym) ?? RymPage(page);
                    if(rym==null)return RymArchiveLabel(rating)!=null && url==rating.Via &&
                        WorkTypes.FromMatch(item)=="专辑" && release==null;
                    var form=WorkTypes.FromMatch(item) ?? (item.Key?.StartsWith("/song/")==true ? "单曲" : null);
                    if(form=="单曲" && !rym.Contains("/release/single/") || form=="EP" && !rym.Contains("/release/ep/"))return false;
                    if(rym.Contains("/release/album/") && (form=="EP" || form=="单曲") ||
                       rym.Contains("/release/ep/") && (form=="专辑" || form=="单曲") ||
                       rym.Contains("/release/single/") && (form=="专辑" || form=="EP"))return false;
                    return release==null || release==rym;
                case "Bangumi":
                    var bgm=G(url,@"^https?://(?:bgm[.]tv|bangumi[.]tv)/subject/([1-9]\d{0,9})/?(?:[?#].*)?$");
                    return rating.Scale==10 && Data.Filled(bgm) && (!Data.Filled(item.Bgm) || item.Bgm==bgm);
                case "NeoDB":
                    var community=CommunityPage(item);
                    return rating.Scale==10 && url.StartsWith(Neo+"/",StringComparison.Ordinal) &&
                        NeoKey(url.Substring(Neo.Length).TrimEnd('/'),item.Kind) &&
                        (community==null || community==url.TrimEnd('/'));
                case "IMDb":
                    var imdb=G(url,@"^https?://(?:www[.])?imdb[.]com/title/(tt\d{6,12})/?(?:[?#].*)?$");
                    return item.Kind=="影视" && rating.Scale==10 && Data.Filled(imdb) &&
                        (!Data.Filled(item.Imdb) || item.Imdb==imdb);
                case "MusicBrainz":
                    if (RecordingUrl(item) is string recording)
                        return rating.Scale==5 && recording==url.TrimEnd('/');
                    var group=G(url,@"^https?://musicbrainz[.]org/release-group/([a-fA-F0-9-]{36})/?$");
                    return item.Kind=="音乐" && rating.Scale==5 && Guid.TryParseExact(group,"D",out _) &&
                        (!Data.Filled(item.MusicGroup) || string.Equals(item.MusicGroup,group,StringComparison.OrdinalIgnoreCase));
                case DiscogsSite:return item.Kind=="音乐" && rating.Scale==5 && Is(url,@"^https?://(?:www[.])?discogs[.]com/release/[1-9]\d*(?:[-/].*)?$");
                case "Goodreads":return item.Kind=="书籍" && rating.Scale==5 && GoodreadsPage(url)!=null;
                case "Open Library":
                    var work=G(url,@"^https://openlibrary[.]org/works/(OL[1-9]\d*W)(?:/.*)?$");
                    return item.Kind=="书籍" && rating.Scale==5 && Data.Filled(work) &&
                        (!Is(item.Ol,@"^OL[1-9]\d*W$") || item.Ol==work);
                case "Pitchfork":return item.Kind=="音乐" && rating.Scale==10 && Is(url,@"^https://pitchfork[.]com/reviews/");
                case "Metacritic":case "烂番茄 · 好评率":return rating.Scale==100;
                default:return true;
            }
        }

        // A link changing underneath an unchanged catalog key cannot identify a saved rating.
        internal static bool LinkConflict(MatchItem a, MatchItem b)
        {
            bool differs(string x,string y) => Data.Filled(x) && Data.Filled(y) && x!=y;
            if(WorkTypes.ConflictingForms(a.Kind,WorkTypes.FromMatch(a),WorkTypes.FromMatch(b)))return true;
            if(differs(a.Bgm,b.Bgm) || differs(a.Anilist,b.Anilist))return true;
            if(a.Kind=="音乐" && (differs(a.Recording?.ToLowerInvariant(),b.Recording?.ToLowerInvariant()) ||
                Data.Filled(a.Recording) && !Data.Filled(b.Recording) && Data.Filled(b.MusicGroup) ||
                Data.Filled(b.Recording) && !Data.Filled(a.Recording) && Data.Filled(a.MusicGroup)))return true;
            if(a.Kind=="音乐" && (differs(RymPage(a.Rym),RymPage(b.Rym)) || differs(a.Discogs,b.Discogs) ||
                differs(a.MusicGroup?.ToLowerInvariant(),b.MusicGroup?.ToLowerInvariant())))return true;
            if (a.Kind=="影视" && (differs(a.Imdb,b.Imdb) || differs(a.Wikidata,b.Wikidata))) return true;
            if (a.Kind=="书籍" && differs(EditionIsbn(a.Isbn),EditionIsbn(b.Isbn))) return true;
            return differs(DbPage(a,a.Douban),DbPage(b,b.Douban));
        }
    }
}

