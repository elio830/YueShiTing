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

        // A link changing underneath an unchanged catalog key cannot identify a saved rating.
        static bool LinkConflict(MatchItem a, MatchItem b)
        {
            bool differs(string x,string y) => Data.Filled(x) && Data.Filled(y) && x!=y;
            if (a.Kind=="影视" && (differs(a.Imdb,b.Imdb) || differs(a.Wikidata,b.Wikidata))) return true;
            if (a.Kind=="书籍" && differs(EditionIsbn(a.Isbn),EditionIsbn(b.Isbn))) return true;
            return differs(DbPage(a,a.Douban),DbPage(b,b.Douban));
        }
    }
}

