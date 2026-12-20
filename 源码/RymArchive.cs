using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace Journal
{
    static partial class Catalog
    {
        // OSF Study 2 / Level 1, v1. This is the file's archive date, not a live reading.
        internal const string RymStudyUrl = "https://osf.io/cauph/";
        internal const string RymStudyDate = "2023-03-09";
        internal const string RymChartUrl = "https://github.com/okanitobe/RateYourMusic/blob/c861a2027b77faebe7e5a116301ac025733e1aca/Kaggle%20uploads/rym_clean1.csv";
        internal const string RymChartDate = "2022-03-14";
        internal static string RymArchiveLabel(Rating r) => r?.Via == RymStudyUrl ? "研究快照" : r?.Via == RymChartUrl ? "榜单快照" : null;
        static string AlbumField(string s) => Regex.Replace(s.Trim().Normalize(NormalizationForm.FormKC).Replace('’', '\''), @"\s+", " ");
        static string ArchiveTokens(string s) => Regex.Replace(AlbumField(s), @"[\p{P}\s]+", " ").Trim();
        static string AlbumKey(string who, string title, string year, bool tokens = false) =>
            (tokens ? ArchiveTokens(who) : AlbumField(who)) + "\t" + (tokens ? ArchiveTokens(title) : AlbumField(title)) + "\t" + year;
        static Lazy<ILookup<string, string[]>> Archive(string resource, int columns) => new Lazy<ILookup<string, string[]>>(() =>
        {
            using (var rd = new StreamReader(Assets.Open(resource)))
                return rd.ReadToEnd().Split('\n').Select(s => s.TrimEnd('\r').Split('\t')).Where(a => a.Length == columns)
                    .ToLookup(a => AlbumKey(a[0], a[1], a[2]), StringComparer.OrdinalIgnoreCase);
        });
        static readonly Lazy<ILookup<string, string[]>> RymStudy = Archive("RYMStudy2", 4), RymChart = Archive("RYMChart", 5);

        static Lazy<ILookup<string, string[]>> ArchiveAliases(Lazy<ILookup<string, string[]>> source) => new Lazy<ILookup<string,string[]>>(() =>
            source.Value.SelectMany(g => g).ToLookup(a => AlbumKey(a[0], a[1], a[2], true), StringComparer.OrdinalIgnoreCase));
        static readonly Lazy<ILookup<string,string[]>> RymStudyAliases = ArchiveAliases(RymStudy), RymChartAliases = ArchiveAliases(RymChart);

        // The archive calls the untitled 1971 release “Led Zeppelin [IV]”.
        static bool ZeppelinFour(MatchItem m) => SearchKey(m.Who)=="ledzeppelin" &&
            Titles(m).Any(n=>new[]{"iv","ledzeppeliniv","four symbols","four symbols iv","zoso"}.Select(SearchKey).Contains(SearchKey(n)));

        static string[][] ArchiveMatch(MatchItem m, ILookup<string,string[]> exact, ILookup<string,string[]> aliases)
        {
            var hits = exact[AlbumKey(m.Who,m.Name,m.Year)].Take(2).ToArray();
            if (hits.Length != 0) return hits;
            // Treat punctuation as a boundary, not as different editions. Never remove words, numerals or the release year.
            var titles = Titles(m).Take(12);
            if (m.Year=="1971" && ZeppelinFour(m)) titles = titles.Concat(new[]{"Led Zeppelin [IV]"});
            return titles.SelectMany(title => aliases[AlbumKey(m.Who,title,m.Year,true)]).Distinct().Take(2).ToArray();
        }

        static readonly Lazy<ILookup<string,string>> AlbumArchiveYears = new Lazy<ILookup<string,string>>(() =>
            RymStudy.Value.Concat(RymChart.Value).SelectMany(g => g)
                .ToLookup(row => AlbumKey(row[0], row[1], "", true), row => row[2], StringComparer.OrdinalIgnoreCase));

        internal static string[] ArchivedAlbumYears(MatchItem m) => Data.Filled(m.Who) ? Titles(m).Take(12)
            .SelectMany(n => AlbumArchiveYears.Value[AlbumKey(m.Who,n,"",true)]).Concat(ZeppelinFour(m) ? new[]{"1971"} : Array.Empty<string>()).Distinct().ToArray() : Array.Empty<string>();

        internal static void AddRymArchive(Snapshot p)
        {
            var m = p.Item;
            if (m.Kind != "音乐" || WorkTypes.Normalize(m.Kind,m.Form) != "专辑" || !Data.Filled(m.Who) || !Data.Filled(m.Name) || !Is(m.Year, @"^\d{4}$"))
                return;
            var page = SourcePage(p, "Rate Your Music");
            // The study covers original studio albums, not singles or edition-specific URLs.
            if (page != null && !Is(new Uri(page).AbsolutePath, @"^/release/album/[^/]+/[^/]+/$"))
                return;
            var matches = ArchiveMatch(m,RymStudy.Value,RymStudyAliases.Value);
            string day = RymStudyDate, via = RymStudyUrl;
            if (matches.Length == 0)
            {
                matches = ArchiveMatch(m,RymChart.Value,RymChartAliases.Value);
                if (matches.Length == 0 && LennonAlbum(m))
                    matches = RymChart.Value[AlbumKey("John Lennon / Plastic Ono Band", "John Lennon / Plastic Ono Band", "1970")].Take(2).ToArray();
                day = RymChartDate;
                via = RymChartUrl;
            }
            if (matches.Length != 1)
                return;
            var value = Num(matches[0][3]);
            if (value > 0 && value <= 5)
                MergeScore(p, new Rating { Site = "Rate Your Music", Scale = 5, Value = value.Value,
                    Date = day, Via = via, Votes = matches[0].Length == 5 ? Count(matches[0][4]) : null, Url = page ?? via });
        }

        static long rymRestrictedUntil;
        internal static async Task ReadRymOriginal(Snapshot part, string page, CancellationToken t)
        {
            if (DateTime.UtcNow.Ticks < Interlocked.Read(ref rymRestrictedUntil)) throw new AccessRestrictedException();
            try
            {
                var raw = await Bytes(page, t, seconds:5, limit:2200000).ConfigureAwait(false);
                ReadRymRating(part,page,Encoding.UTF8.GetString(raw));
            }
            catch (AccessRestrictedException)
            {
                Interlocked.Exchange(ref rymRestrictedUntil,DateTime.UtcNow.AddMinutes(5).Ticks);
                throw;
            }
        }

        internal static void ReadRymRating(Snapshot part, string page, string html)
        {
            // Accept only a rating attached to the canonical release, not reviews or recommended records.
            if (page==null || RymPage(page)!=page || RymPage(Meta(html,"og:url"))!=page) return;
            foreach (Match tag in Regex.Matches(html, @"<script\b[^>]{0,1000}type=['""]application/ld\+json['""][^>]{0,1000}>(.*?)</script\s*>",
                         RegexOptions.Singleline | RegexOptions.IgnoreCase,TimeSpan.FromSeconds(1)).Cast<Match>().Take(10))
            {
                Json release;
                try { release=Parse(tag.Groups[1].Value); } catch (ArgumentException) { continue; } catch (InvalidOperationException) { continue; }
                if (!Is(S(release,"@type"),@"^(MusicAlbum|MusicRecording|MusicRelease)$") || RymPage(S(release,"url"))!=page) continue;
                var rating=Obj(release,"aggregateRating");
                var value=Num(S(rating,"ratingValue"));
                var votes=Count(S(rating,"ratingCount"));
                if (Num(S(rating,"bestRating"))==5 && value>0 && value<=5 && votes.HasValue)
                {
                    Rate(part,"Rate Your Music",page,value,votes:votes,scale:5);
                    return;
                }
            }
        }

        // Refresh public statements by an exact external ID, independently of reviews.
        internal static async Task LinkedRym(Snapshot p, CancellationToken t)
        {
            var m = p.Item;
            var page = RymPage(m.Rym);
            var q = m.Wikidata;
            if (!Is(q, @"^Q[1-9]\d{0,12}$"))
            {
                string property, id;
                if (page != null)
                {
                    property = "P8392";
                    id = new Uri(page).AbsolutePath.Substring("/release/".Length).TrimEnd('/');
                }
                else if (Is(m.Discogs, @"^[1-9]\d{0,9}$"))
                {
                    property = "P1954";
                    id = m.Discogs;
                }
                else return;
                var query = "SELECT DISTINCT ?w WHERE { ?w wdt:" + property + " \"" + id + "\"; wdt:P8392 ?r. } LIMIT 2";
                var json = await Get("https://query.wikidata.org/sparql?format=json&query=" + E(query), t).ConfigureAwait(false);
                var hits = Rows(Obj(json, "results"), "bindings").Select(r => G(S(Obj(r,"w"),"value"), @"/(Q[1-9]\d*)$")).Where(Data.Filled).Distinct().ToArray();
                if (hits.Length != 1) return;
                q = hits[0];
            }
            var entity = (await Wd(new[]{q}, t).ConfigureAwait(false)).SingleOrDefault();
            var linked = RymPage("https://rateyourmusic.com/release/" + RefId(entity, "P8392").TrimEnd('/') + "/");
            if (linked == null || (page != null && linked != page)) return;
            if (page == null)
            {
                if (Is(m.Discogs, @"^[1-9]\d{0,9}$"))
                {
                    if (!Claims(entity, "P1954").Contains(m.Discogs)) return;
                }
                else if (!Claims(entity, "P436").Any() ||
                    !(Obj(entity, "labels") ?? new Json()).Values.OfType<Json>().Any(l => Exact(m, S(l, "value"))))
                    return;
            }
            AlbumReferences(p, entity);
        }
    }
}
