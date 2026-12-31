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
        internal const string ChartUnmatched = "尚未核实平台条目，可点「换个版本」核对候选";
        internal const int DirectoryLookupVersion = 1;
        internal static bool BookWorkDirectory(MatchItem m) => m?.Kind == "书籍" && m.Key!=null &&
            !Data.Filled(m.Douban) && !Data.Filled(m.Isbn) &&
            (m.Key.StartsWith("/local/") || m.Key.StartsWith("/wd/") || m.Key.StartsWith("/ol/") && m.Key.EndsWith("W"));
        // Work-level entries may have a translated display name but no publication.
        // Keep identifiers and the original title intact when searching Chinese editions.
        internal static MatchItem BookLookupSeed(Pick pick)
        {
            var seed=ChartSeed(pick);
            seed.Who=First(seed.Who,pick.By);
            var translated=BookTitle(pick);
            if(!Data.Filled(translated) && !pick.ReferenceTitle && ChineseTitles.Chinese(pick.Local))translated=pick.Local;
            if(!Data.Filled(translated))
            {
                // Reuse a Chinese label resolved after this card was created.
                // Reference translations never establish edition identity.
                var resolved=ChineseTitles.Known(pick);
                if(ChineseTitles.Chinese(resolved) && !resolved.EndsWith("（参考译名）",StringComparison.Ordinal))
                    translated=resolved;
            }
            if(pick.ReferenceTitle && Data.Filled(pick.Title))
            {
                if(seed.Name==pick.Local)seed.Name=pick.Title;
                if(seed.ChineseName==pick.Local)seed.ChineseName=null;
            }
            if(Data.Filled(translated))seed.ChineseName=translated;
            return seed;
        }

        internal static MatchItem ChartSeed(Pick pick)
        {
            var m = WithListLink(pick, Data.Copy(pick.Item ?? ChartItem(pick) ?? LocalItem(pick)));
            m.Douban = First(m.Douban, DbPage(m, pick.Url));
            m = CompleteChartFilm(pick,m);
            if (!m.Key.StartsWith("/local/")) return m;
            if (m.Kind == "影视") m.Imdb = First(m.Imdb, G(pick.Url, @"^https://(?:www\.)?imdb\.com/title/(tt\d{6,12})/?$"));
            if (Data.Filled(m.Douban)) m.Key = "/douban/" + SiteHost(m.Kind) + "/" + new Uri(m.Douban).Segments.Last().TrimEnd('/');
            else if (Is(m.Imdb, @"^tt\d{6,12}$")) m.Key = "/imdb/" + m.Imdb;
            else if (G(pick.Url, @"^https://(?:www\.)?(?:bgm\.tv|bangumi\.tv)/subject/([1-9]\d{0,9})/?$") is string bgm && Data.Filled(bgm))
            {
                m.Bgm = bgm;
                m.Key = "/bgm/" + bgm;
            }
            else if (m.Kind == "书籍" && G(pick.Url, @"^https://openlibrary\.org/works/(OL[1-9]\d*W)(?:/[^?#]*)?$") is string work && Data.Filled(work))
            {
                m.Ol = work;
                m.Key = "/ol/" + work;
            }
            else if (G(pick.Url, @"^https://neodb\.social(/[^?#]+?)/?$") is string neo && NeoKey(neo,m.Kind)) m.Key = neo;
            if (m.Kind == "音乐" && RymPage(pick.Url) is string rym &&
                (pick.Album && rym.Contains("/release/album/") || pick.Track && rym.Contains("/release/single/"))) m.Rym = rym;
            return m;
        }

        static IEnumerable<string> ChartTitles(Pick p) =>
            new[] { p.Title, p.Local }.Concat(p.Item == null ? Enumerable.Empty<string>() : Titles(p.Item))
                .Where(Data.Filled).Select(SearchKey).Distinct();

        internal static bool ChartLink(MatchItem a, MatchItem b)
        {
            if (a.Kind != b.Kind || LinkConflict(a,b) || WorkTypes.ConflictingForms(a.Kind,WorkTypes.FromMatch(a),WorkTypes.FromMatch(b))) return false;
            if (Data.Filled(a.Douban) && Data.Filled(b.Douban) && a.Douban != b.Douban) return false;
            if (a.Key == b.Key) return true;
            if (Data.Filled(a.Imdb) && a.Imdb == b.Imdb) return true;
            if (a.Key.StartsWith("/local/") || b.Key.StartsWith("/local/"))
                return Data.Filled(a.Douban) && a.Douban == b.Douban;
            return SameResult(a, b);
        }

        internal static MatchItem ChartCandidate(Pick pick, MatchItem seed, IEnumerable<MatchItem> candidates, IEnumerable<string> names,
            IEnumerable<string> transliteratedSurnames = null)
        {
            var pool = candidates.Where(m => m.Kind == pick.Kind && !m.Key.StartsWith("/local/") &&
                !WorkTypes.ConflictingForms(pick.Kind,pick.Form,WorkTypes.FromMatch(m))).ToList();
            if (pool.Count == 0) return null;
            var linked = pool.Where(m => ChartLink(seed, m) && !(BookWorkDirectory(seed) && BookWorkDirectory(m))).ToList();
            if (linked.Count > 0)
                return linked.OrderByDescending(m => NeoKey(m.Key, m.Kind)).ThenByDescending(Evidence).First();
            if (!seed.Key.StartsWith("/local/") && !BookWorkDirectory(seed)) return null;

            var titles = ChartTitles(pick).ToArray();
            var credit = new HashSet<string>(names.Where(Data.Filled).Select(PersonKey));
            var surnames = new HashSet<string>(transliteratedSurnames ?? Enumerable.Empty<string>());
            bool TitleMatch(MatchItem m) => Titles(m).Select(SearchKey).Intersect(titles).Any();
            bool Credited(MatchItem m) => (m.Who ?? "").Split('、').Any(by => credit.Contains(PersonKey(by)) ||
                pick.Kind == "书籍" && !ChineseTitles.Chinese(pick.Title) && SurnameTitleMatch(m, pick) && surnames.Contains(PersonKey(by)) ||
                pick.Kind == "音乐" && PerformerMatches(pick.By, by));
            var verified = pool.Where(m => TitleMatch(m) && Credited(m)).ToList();
            if (pick.Kind == "书籍")
                return verified.Where(m => NeoKey(m.Key, m.Kind) || m.Key.StartsWith("/douban/") || m.Key.StartsWith("/ebook/"))
                    .OrderByDescending(m => ChineseTitles.Chinese(pick.Local) && Titles(m).Any(n => ChineseTitles.Chinese(n) && titles.Contains(SearchKey(n))))
                    .ThenByDescending(m => NeoKey(m.Key,m.Kind)).ThenByDescending(m => Data.Filled(m.Douban))
                    .ThenByDescending(Evidence).ThenByDescending(m => m.CommunityVotes).FirstOrDefault();
            if (pick.Kind == "影视")
            {
                if (!Is(pick.Year, @"^\d{4}$")) return null;
                var films = verified.Where(m => m.Year == pick.Year && (Data.Filled(m.Imdb) || Data.Filled(m.Douban) || NeoKey(m.Key, m.Kind))).ToList();
                return films.Count == 1 ? films[0] : null;
            }
            if (!pick.Track) return null; // Album archive and press use the existing original-release checks.
            var songs = verified.Where(m => m.Key.StartsWith("/song/") && (!Data.Filled(pick.Year) || m.Year == pick.Year)).ToList();
            // Without a track ID, avoid choosing among live versions, re-recordings or different releases.
            return songs.Count == 1 && Is(pick.Year, @"^\d{4}$") ? songs[0] : null;
        }

        static bool SurnameTitleMatch(MatchItem candidate, Pick pick) => Data.Filled(pick.Local) && Data.Filled(candidate.Original) &&
            SearchKey(candidate.Original) == SearchKey(pick.Title) && SearchKey(candidate.Name) == SearchKey(pick.Local);

        static async Task<List<string>> BookWorkCredits(MatchItem seed, CancellationToken t)
        {
            if (!BookWorkDirectory(seed) || !Is(seed.Wikidata,@"^Q[1-9]\d*$")) return new List<string>();
            var entry=(await Wd(new[]{seed.Wikidata},t).ConfigureAwait(false)).SingleOrDefault();
            // An exact work identifier proves authorship even when its translated author spelling differs.
            if (entry == null || !(seed.Key=="/wd/"+S(entry,"id") ||
                Data.Filled(seed.Ol) && Claims(entry,"P648").Contains(seed.Ol))) return new List<string>();
            var authors=await Wd(Claims(entry,"P50"),t,aliases:true).ConfigureAwait(false);
            return authors.SelectMany(a=>EntityNames(a).Concat(KnownCreatorId(S(a,"id"),"书籍")?.Names() ?? Enumerable.Empty<string>()))
                .Where(Data.Filled).Select(PersonKey).Distinct().ToList();
        }

        static async Task<MatchItem> LocalBookReference(Pick pick, MatchItem seed, MatchItem found, IEnumerable<string> credits, CancellationToken t)
        {
            if (!BookWorkDirectory(seed) || found == null || ChineseTitles.Chinese(found.Name) ||
                !Data.Filled(found.Original) || ChartTitles(pick).Contains(SearchKey(found.Original))) return found;
            // The matched edition supplies its original title; never use an unverified machine translation to bind a book.
            var aliases=Data.Copy(pick);
            aliases.Item=Data.Copy(seed);
            aliases.Item.Aliases=(aliases.Item.Aliases ?? Array.Empty<string>()).Concat(new[]{found.Original}).ToArray();
            try
            {
                var hits=await Within(5,t,ct=>NeoMatches(found.Original,"书籍",ct)).ConfigureAwait(false);
                var local=ChartCandidate(aliases,seed,hits.Where(m=>ChineseTitles.Chinese(m.Name)),credits);
                return local ?? found;
            }
            catch (OperationCanceledException) { return found; } // Keep the verified edition if the optional alias lookup times out.
        }

        static async Task<MatchItem> FindChartEntry(Pick pick, MatchItem seed, CancellationToken t)
        {
            if (DoubanBook(seed) || pick.Album || NeoKey(seed.Key, seed.Kind) || seed.Key.StartsWith("/song/") || seed.Key.StartsWith("/apple/")) return null;
            if (pick.Track && (!Data.Filled(pick.Year) || Data.Filled(RecordingId(pick)))) return null;
            var queries = new[] { LookupTitle(pick.Local), LookupTitle(pick.Title) }.Where(Data.Filled).Distinct(StringComparer.OrdinalIgnoreCase);
            var hits = new List<MatchItem>();
            if (Data.Filled(seed.Imdb))
                hits.AddRange(await AdditionalSearch(seed.Imdb, "影视", t).ConfigureAwait(false));
            foreach (var query in queries)
            {
                var jobs = new List<Task<List<MatchItem>>>
                {
                    Within(5, t, ct => NeoMatches(query, pick.Kind, ct)),
                    DirectSearch(query, pick.Kind, t)
                };
                if (pick.Kind == "音乐" && pick.Track)
                    jobs.Add(AdditionalSearch(query + " " + pick.By, pick.Kind, t));
                var found = (await Task.WhenAll(jobs).ConfigureAwait(false)).SelectMany(v => v).Concat(LocalSearch(query, pick.Kind));
                hits.AddRange(found);
            }
            hits = hits.GroupBy(m => m.Key).Select(g => g.First()).ToList();
            var credits = new HashSet<string>(DirectoryCreatorKeys(pick.By,pick.Kind));
            var result = ChartCandidate(pick, seed, hits, credits);
            if (!Data.Filled(pick.By) || (result != null && NeoKey(result.Key, result.Kind)) || pick.Kind != "书籍" ||
                !BookWorkDirectory(seed) || !hits.Any(m => Data.Filled(m.Who)))
                return await LocalBookReference(pick,seed,result,credits,t).ConfigureAwait(false);

            foreach (var key in await Within(6,t,ct=>BookWorkCredits(seed,ct)).ConfigureAwait(false)) credits.Add(key);
            result = ChartCandidate(pick, seed, hits, credits) ?? result;
            if (result != null) return await LocalBookReference(pick,seed,result,credits,t).ConfigureAwait(false);

            // Verify the original credit before accepting a translated author name from that same identity.
            var people = await Within(8, t, ct => WikiPeople(pick.By, "书籍", ct)).ConfigureAwait(false);
            var authors = people.Where(p => p.Names().Any(n => credits.Contains(PersonKey(n)))).Take(2).ToList();
            if (authors.Count == 1)
            {
                var aliases = authors[0].Names().ToArray();
                var surnames = new List<string>();
                foreach (var name in aliases)
                {
                    credits.Add(PersonKey(name));
                    // Some publishing records use just the transliterated surname.
                    var last = Regex.Split(name, @"[·・•‧]").Last().Trim();
                    if (last.Length >= 3 && Regex.IsMatch(last, @"^[\u3400-\u9fff]+$") && last != name)
                        surnames.Add(PersonKey(last));
                }
                result = ChartCandidate(pick, seed, hits, credits, surnames) ?? result;
            }
            return await LocalBookReference(pick,seed,result,credits,t).ConfigureAwait(false);
        }

        static string RecordingId(Pick pick) => pick.Track ? G(pick.Url, @"^https://musicbrainz\.org/recording/([0-9a-f-]{36})/?$") : null;

        internal static void ChartRecordingRating(Snapshot result, Pick pick, Json recording)
        {
            var id = RecordingId(pick);
            if (!Data.Filled(id) || S(recording, "id") != id || !ChartTitles(pick).Contains(SearchKey(S(recording, "title"))) ||
                !Rows(recording, "artist-credit").Any(r => PerformerMatches(pick.By, S(r, "name")))) return;
            var rating = Obj(recording, "rating");
            var votes = Count(S(rating, "votes-count"));
            if (votes > 0) Rate(result, "MusicBrainz", "https://musicbrainz.org/recording/" + id, Num(S(rating, "value")), votes: votes, scale: 5);
        }

        static async Task<Snapshot> ChartRecording(Pick pick, CancellationToken t)
        {
            var source = new Snapshot();
            var id = RecordingId(pick);
            if (!Guid.TryParse(id, out var uuid) || uuid.ToString() != id) return source;
            var url = "https://musicbrainz.org/recording/" + id;
            LinkRef(source, "MusicBrainz", "榜单关联录音", url);
            using (var time = CancellationTokenSource.CreateLinkedTokenSource(t))
            {
                time.CancelAfter(TimeSpan.FromSeconds(17));
                try
                {
                    var recording = await MusicBrainz("recording/" + id + "?inc=artist-credits%2Bratings&fmt=json", time.Token).ConfigureAwait(false);
                    ChartRecordingRating(source, pick, recording);
                }
                catch
                {
                    t.ThrowIfCancellationRequested();
                    source.Status = "MusicBrainz 录音评分暂不可用";
                }
            }
            return source;
        }

        internal static async Task<Snapshot> CollectChart(Pick pick, Snapshot old, CancellationToken t, Action<Snapshot> preview = null)
        {
            var chart = ChartSeed(pick);
            var seed = old?.Item ?? chart;
            if (seed.Key.StartsWith("/local/") && !chart.Key.StartsWith("/local/")) seed = chart;
            var recording = pick.Track && seed.Key.StartsWith("/local/") ? ChartRecording(pick, t) : Task.FromResult(new Snapshot());
            var start = old ?? new Snapshot { Item = seed, Date = Data.Today };
            var item = seed;
            bool reference = start.ReferenceEdition;
            using (var lookup = CancellationTokenSource.CreateLinkedTokenSource(t))
            {
                lookup.CancelAfter(TimeSpan.FromSeconds(19));
                MatchItem linked = null;
                try
                {
                    if (reference && start.Thumbnail == null && !ArtworkCanRetry(seed))
                    {
                        var better = await FindChartEntry(pick, chart, lookup.Token).ConfigureAwait(false);
                        if (better != null && NeoKey(better.Key, better.Kind) && AllowedCover(better.Pic)) linked = better;
                    }
                    else if (!reference) linked = await FindChartEntry(pick, seed, lookup.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!t.IsCancellationRequested) { }
                if (linked != null)
                {
                    reference |= BookWorkDirectory(seed) && !ChartLink(seed, linked);
                    item = linked;
                    if (Data.Filled(seed.Imdb) && seed.Imdb == item.Imdb && !AllowedCover(item.Pic) && AllowedCover(seed.Pic)) item.Pic = seed.Pic;
                }
            }

            Snapshot current = null;
            using (var collect = CancellationTokenSource.CreateLinkedTokenSource(t))
            {
                collect.CancelAfter(TimeSpan.FromSeconds(45));
                try
                {
                    current = await Collect(item, collect.Token, part =>
                    {
                        current = part;
                        // A suggested edition still needs the final identity and edition checks.
                        if (!reference) preview?.Invoke(part);
                    }).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!t.IsCancellationRequested)
                {
                    if (current != null) current.Status = string.Join("；", new[] { current.Status, "部分来源读取超时" }.Where(Data.Filled));
                }
            }
            t.ThrowIfCancellationRequested();
            if (current == null)
            {
                current = Data.Copy(start);
                current.Status = "资料读取超时，可重试";
            }
            else
            {
                var oldItem = start.Item;
                // IMDb and Douban IDs can survive a change from a local source key to a platform key.
                if (current.Item.Key != oldItem.Key && ChartLink(oldItem, current.Item))
                {
                    start = Data.Copy(start);
                    start.Item = current.Item;
                }
                bool lostReferenceData = start.ReferenceEdition && current.Item.Key != oldItem.Key &&
                    (start.Scores.Count > 0 && current.Scores.Count == 0 || start.Reviews.Count > 0 && current.Reviews.Count == 0);
                if (lostReferenceData)
                {
                    current = Data.Copy(start);
                    current.Date = Data.Today;
                    current.Status = "参考出版版本仍缺部分资料，可再次补查";
                }
                else
                {
                    current.ReferenceEdition = reference;
                    current = KeepPrevious(current, start);
                }
            }
            current.Pending = false;
            current.ChartChecked = true;
            current.DirectoryLookupVersion = DirectoryLookupVersion;
            var track = await recording.ConfigureAwait(false);
            foreach (var score in track.Scores) MergeScore(current, score);
            foreach (var link in track.References ?? Enumerable.Empty<Reference>()) LinkRef(current, link.Site, link.Label, link.Url);
            if (Data.Filled(track.Status))
                current.Status = string.Join("；", new[] { current.Status, track.Status }.Where(Data.Filled));
            if (DirectoryOnly(current.Item) && current.Scores.Count == 0 && current.Reviews.Count == 0 &&
                !Data.Filled(current.Status) && track.References?.Count != 1)
                current.Status = ChartUnmatched;
            if (current.Thumbnail != null && current.CheckedSources?.ContainsKey("封面") == true)
                current.CheckedSources["封面"] = "已取得封面";
            return current;
        }
    }
}
