using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace Journal
{
    static partial class Catalog
    {
        // Some lists use the short title and omit the band from the album credit.
        static bool LennonAlbum(MatchItem m) => m.Year == "1970" &&
            new[] { "johnlennon", "johnlennonplasticonoband" }.Contains(SearchKey(m.Who)) &&
            Titles(m).Any(n => new[] { "plasticonoband", "johnlennonplasticonoband" }.Contains(SearchKey(n)));

        static string AlbumSearchTitle(MatchItem m) => LennonAlbum(m) ? "John Lennon/Plastic Ono Band" : First(m.Original, m.Name);
        static string[] AlbumNames(MatchItem m) => Titles(m).Concat(new[] { AlbumSearchTitle(m) }).Distinct().ToArray();

        static bool AlbumArtistMatches(string a, string b) => PerformerMatches(a, b) ||
            PerformerMatches(Regex.Replace(a ?? "", "^the ", "", RegexOptions.IgnoreCase),
                             Regex.Replace(b ?? "", "^the ", "", RegexOptions.IgnoreCase));

        internal static bool SameOriginalAlbum(MatchItem source, MatchItem match) =>
            match != null && source?.Kind=="音乐" && match.Kind=="音乐" && !LinkConflict(source,match) &&
            WorkTypes.FromMatch(source) == "专辑" && WorkTypes.FromMatch(match) == "专辑" &&
            Is(source.Year, @"^\d{4}$") && source.Year == match.Year &&
            (LennonAlbum(source) && LennonAlbum(match) ||
             Titles(match).Select(SearchKey).Intersect(AlbumNames(source).Select(SearchKey)).Any() &&
             (match.Who ?? "").Split('、').Any(by => AlbumArtistMatches(source.Who, by)));

        static async Task<Json> FindMusicGroup(MatchItem m, CancellationToken t)
        {
            string safe(string s) => s.Replace("\\", " ").Replace("\"", " ");
            var artist = LennonAlbum(m) ? "John Lennon" : m.Who.Split('、')[0];
            string query = "releasegroup:\"" + safe(AlbumSearchTitle(m)) + "\" AND artist:\"" + safe(artist) + "\"";
            var hits = await MusicBrainz("release-group/?query=" + E(query) + "&limit=12&fmt=json", t).ConfigureAwait(false);
            var rows = Rows(hits, "release-groups").Where(r =>
                AlbumNames(m).Any(n => SearchKey(n) == SearchKey(S(r, "title"))) &&
                Rows(r,"artist-credit").Any(a => AlbumArtistMatches(artist, S(a,"name")) || AlbumArtistMatches(artist, S(Obj(a,"artist"),"name"))) &&
                (!Data.Filled(m.Year) || S(r,"first-release-date").StartsWith(m.Year))).Take(2).ToArray();
            return rows.Length == 1 ? rows[0] : null;
        }

        internal static string[] KnownAlbumYears(MatchItem m) => ArchivedAlbumYears(m)
            .Concat(Shelves.Public.SelectMany(s => s.Rows).Select(r => r.Value)
                .Where(p => p.Album && Is(p.Year, @"^\d{4}$") && AlbumArtistMatches(m.Who, p.By) &&
                    AlbumNames(m).Any(n => SearchKey(n) == SearchKey(p.Title)))
                .Select(p => p.Year)).Distinct().ToArray();

        static async Task<string> UnlistedAlbumYear(MatchItem m, CancellationToken t)
        {
            // Do not infer from the most popular result: a same-name re-recording might be the chart entry.
            string year = "";
            try { year = G(S(await FindMusicGroup(m, t).ConfigureAwait(false), "first-release-date"), @"^(\d{4})(?:-|$)"); }
            catch { t.ThrowIfCancellationRequested(); }
            if (Data.Filled(year)) return year;
            var title = AlbumSearchTitle(m);
            if (!Data.Filled(title) || title.Contains("|")) return null;
            var pages = await AlbumWikiPages(title, t).ConfigureAwait(false);
            var matches = pages.Where(p => AlbumNames(m).Any(n => SearchKey(n) == SearchKey(S(p, "title"))))
                .Select(p => Regex.Match(S(Obj(p,"pageprops"),"wikibase-shortdesc"), @"^(\d{4}) (?:[a-z]+ )?album by (.+)$", RegexOptions.IgnoreCase))
                .Where(x => x.Success && AlbumArtistMatches(m.Who, x.Groups[2].Value))
                .Select(x => x.Groups[1].Value).Distinct().ToArray();
            if (matches.Length == 1) return matches[0];
            var wd = await FindAlbumEntity(m, t).ConfigureAwait(false);
            return AlbumEntityYears(wd).OrderBy(y => y, StringComparer.Ordinal).FirstOrDefault();
        }

        internal static MatchItem SelectOriginalAlbum(MatchItem source, IEnumerable<MatchItem> items)
        {
            var hits = items.Where(m => SameOriginalAlbum(source, m)).GroupBy(m => m.Key).Select(g => g.First()).ToArray();
            if (hits.Length == 1) return hits[0];
            // References are for a specific catalog entry. All candidates already match artist, title and original year.
            var linked = hits.Where(m => DbPage(m, m.Douban) != null)
                .OrderByDescending(m => m.CommunityVotes ?? 0).Take(2).ToArray();
            return linked.Length == 1 || linked.Length == 2 && linked[0].CommunityVotes.GetValueOrDefault() > linked[1].CommunityVotes.GetValueOrDefault()
                ? linked[0] : null;
        }

        static async Task<MatchItem> FindOriginalAlbum(MatchItem m, CancellationToken t)
        {
            if (!Is(m.Year, @"^\d{4}$") || !Data.Filled(m.Who)) return null;
            var candidates=new List<MatchItem>();
            bool responded=false;
            foreach(var query in new[]{AlbumSearchTitle(m),AlbumSearchTitle(m)+" "+m.Who}.Distinct())
            {
                try
                {
                    var url=Neo+"/api/catalog/search?category=music&query="+E(query);
                    var json=await Get(url,t).ConfigureAwait(false);
                    responded=true;
                    candidates.AddRange(Rows(json).Select(FromNeo).Where(x=>x!=null));
                    var match=SelectOriginalAlbum(m,candidates);
                    if(match!=null)return match;
                    if(Num(S(json,"pages"))>1)
                    {
                        var more=await Get(url+"&page=2",t).ConfigureAwait(false);
                        candidates.AddRange(Rows(more).Select(FromNeo).Where(x=>x!=null));
                        match=SelectOriginalAlbum(m,candidates);
                        if(match!=null)return match;
                    }
                }
                catch(AccessRestrictedException){throw;}
                catch { t.ThrowIfCancellationRequested(); }
            }
            if(!responded)throw new System.IO.IOException("专辑目录暂不可用");
            return null;
        }

        static async Task ReadAlbumCommunity(Snapshot p, Task<MatchItem> match, CancellationToken t)
        {
            var album = await match.ConfigureAwait(false);
            if (album == null) { p.Status = "NeoDB 未核实同年专辑"; return; }
            Rate(p, "NeoDB", album.Page, album.Community, album.SourceDay, album.CommunityVotes);
            LinkRef(p, "NeoDB", "同年专辑与评论", album.Page);
            if(DbPage(album,album.Douban) is string db) LinkRef(p,"豆瓣","同年专辑原页",db);
        }

        static async Task ReadAlbumDouban(Snapshot p, Task<MatchItem> match, CancellationToken t)
        {
            var album = await match.ConfigureAwait(false);
            var page = album == null ? null : DbPage(album, album.Douban);
            if (page == null) { p.Status = "豆瓣未核实同年专辑"; return; }
            LinkRef(p, "豆瓣", "同年专辑原页", page);
            var part = new Snapshot { Item = album };
            try { await ReadDouban(part, t, true).ConfigureAwait(false); }
            finally
            {
                p.Scores.AddRange(part.Scores);
                p.Reviews.AddRange(part.Reviews);
                p.Status = part.Status;
            }
        }

        static IEnumerable<string> AlbumEntityYears(Json wd) => Rows(Obj(wd,"claims"),"P577")
            .Where(c => S(c,"rank") != "deprecated")
            .Select(c => G(S(Obj(Obj(Obj(c,"mainsnak"),"datavalue"),"value"),"time"), @"^\+(\d{4})-"))
            .Where(Data.Filled).Distinct();

        static async Task<IEnumerable<Json>> AlbumWikiPages(string titles, CancellationToken t)
        {
            var page = await Get("https://en.wikipedia.org/w/api.php?action=query&format=json&prop=pageprops&redirects=1&titles=" + E(titles), t).ConfigureAwait(false);
            return (Obj(Obj(page, "query"), "pages") ?? new Json()).Values.OfType<Json>();
        }

        static async Task<Json> FindAlbumEntity(MatchItem m, CancellationToken t)
        {
            var title = AlbumSearchTitle(m);
            if (!Data.Filled(title) || title.Contains("|") || !Data.Filled(m.Who)) return null;
            var pages = await AlbumWikiPages(title + "|" + title + " (album)" + (m.Who.Contains("|") ? "" : "|" + title + " (" + m.Who + " album)"), t).ConfigureAwait(false);
            var ids = pages.Select(r => S(Obj(r,"pageprops"), "wikibase_item"));
            var names = AlbumNames(m).Select(SearchKey).ToArray();
            var albums = (await Wd(ids, t).ConfigureAwait(false)).Where(w => Claims(w,"P436").Any() &&
                new[] { WikiTitle(w), S(Obj(Obj(w,"labels"),"en"),"value") }.Any(s => names.Contains(SearchKey(Regex.Replace(s, @" \(album\)$", "")))) &&
                (Data.Filled(m.Year) ? AlbumEntityYears(w).Contains(m.Year) : AlbumEntityYears(w).Any())).ToList();
            if (albums.Count == 0) return null;
            var artists = await Wd(albums.SelectMany(w => Claims(w,"P175")), t).ConfigureAwait(false);
            var matches = albums.Where(w => artists.Any(a => Claims(w,"P175").Contains(S(a,"id")) &&
                AlbumArtistMatches(LennonAlbum(m) ? "John Lennon" : m.Who, S(Obj(Obj(a,"labels"),"en"),"value")))).Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        static async Task AlbumEditorial(Snapshot p, Task<Json> entity, CancellationToken t)
        {
            var wd = await entity.ConfigureAwait(false);
            if (wd == null) return;
            AlbumReferences(p, wd);
            var html = await WikiHtml(wd, t).ConfigureAwait(false);
            var via = "https://en.wikipedia.org/wiki/" + E(WikiTitle(wd).Replace(' ', '_'));
            var names = AlbumNames(p.Item);
            var artists = LennonAlbum(p.Item) ? new[] { "John Lennon" } : new[] { p.Item.Who };
            await PitchLinks(p, ArticleUrls(html, PitchUrl), html, via, names, artists, t).ConfigureAwait(false);
        }

        static async Task ReadAlbumDiscogs(Snapshot p, Task<Json> entity, CancellationToken t)
        {
            var id = RefId(await entity.ConfigureAwait(false), "P1954");
            if (!Is(id, @"^[1-9]\d{0,9}$")) return;
            p.Item = Data.Copy(p.Item);
            p.Item.Discogs = id;
            p.Item.Aliases = AlbumNames(p.Item);
            if (LennonAlbum(p.Item)) p.Item.Who = "John Lennon";
            await Discogs(p, t).ConfigureAwait(false);
        }
    }
}
