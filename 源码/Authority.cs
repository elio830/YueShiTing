using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace Journal
{
    [DataContract]
    public class Reference
    {
        [DataMember]
        public string Site, Label, Url;
    }

    static partial class Catalog
    {
        const string PollUrl = "https://www.bfi.org.uk/sight-and-sound/greatest-films-all-time";
        static IEnumerable<string> Titles(MatchItem m)
        {
            return new[]
            {
                m.Name,
                m.Original, m.ChineseName
            }.Concat(m.Aliases ?? new string[0]).Where(Data.Filled).Distinct();
        }

        internal static string QueryTitle(string q, out string year)
        {
            var x = Regex.Match((q ?? "").Trim(), @"^(.+?)(?:\s*[（(]((?:18|19|20)\d{2})[）)]|\s+((?:18|19|20)\d{2}))$");
            year = x.Success ? First(x.Groups[2].Value, x.Groups[3].Value) : null;
            return x.Success ? x.Groups[1].Value.Trim() : q;
        }

        static bool Both(Snapshot p)
        {
            return p.Reviews.Any(x => x.Kind == "短评") && p.Reviews.Any(x => x.Kind == "长评");
        }



        static void LinkRef(Snapshot p, string site, string label, string url)
        {
            if (!Data.Link(url))
                return;
            if (p.References == null)
                p.References = new List<Reference>();
            if (!p.References.Any(x => x.Url == url && x.Site == site))
                p.References.Add(new Reference { Site = site, Label = label, Url = url });
        }

        static async Task<string> Html(string url, CancellationToken t)
        {
            return Encoding.UTF8.GetString(await Bytes(url, t, null, 12, 3600000).ConfigureAwait(false));
        }

        static string E(string s)
        {
            return Uri.EscapeDataString(s ?? "");
        }

        static string CreditKey(string s)
        {
            return string.Concat(Regex.Split((s ?? "").Normalize(NormalizationForm.FormKC).ToLowerInvariant(), @"[\s,·]+").OrderBy(x => x, StringComparer.Ordinal));
        }

        static bool SamePerson(string names, string by)
        {
            return (names ?? "").Split('、').Any(n => Data.Filled(n) && CreditKey(n) == CreditKey(by));
        }

        static string Slug(string s)
        {
            return Regex.Replace((s ?? "").Trim().ToLowerInvariant(), @"[^\p{L}\p{Nd}]+", "-").Trim('-');
        }

        static IEnumerable<Json> Entities(Json j)
        {
            return (Obj(j, "entities") ?? new Json()).Values.OfType<Json>();
        }

        static IEnumerable<string> Claims(Json j, string prop)
        {
            return Rows(Obj(j, "claims"), prop).Where(c => S(c, "rank") != "deprecated").Select(c => Obj(Obj(c, "mainsnak"), "datavalue")).Select(v => Obj(v, "value") != null ? S(Obj(v, "value"), "id") : S(v, "value")).Where(Data.Filled);
        }

        static async Task<List<Json>> Wd(IEnumerable<string> ids, CancellationToken t, bool aliases = false)
        {
            var safe = ids.Where(i => Is(i, @"^Q[1-9]\d{0,12}$")).Distinct().Take(8).ToList();
            if (!safe.Any())
                return new List<Json>();
            var url = "https://www.wikidata.org/w/api.php?action=wbgetentities&format=json&props=claims%7Clabels%7Csitelinks" + (aliases ? "%7Caliases%7Cdescriptions" : "") + "&languages=en%7Cmul%7Czh%7Czh-hans%7Czh-hant%7Czh-tw%7Czh-hk&sitefilter=enwiki&ids=" + E(string.Join("|", safe));
            return Entities(await Get(url, t).ConfigureAwait(false)).ToList();
        }

        static string WikiTitle(Json wd)
        {
            return S(Obj(Obj(wd, "sitelinks"), "enwiki"), "title");
        }

        static async Task<string> WikiHtml(Json wd, CancellationToken t)
        {
            var title = WikiTitle(wd);
            return Data.Filled(title) ? await Html("https://en.wikipedia.org/api/rest_v1/page/html/" + E(title.Replace(' ', '_')), t).ConfigureAwait(false) : "";
        }

        static IEnumerable<string> ArticleUrls(string html, string allowedPattern)
        {
            return Regex.Matches(html, @"\bhref\s*=\s*[""'](https://[^""'\s<>]+)[""']", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)).Cast<Match>().Select(x => WebUtility.HtmlDecode(x.Groups[1].Value)).Where(u => Is(u, allowedPattern)).Distinct();
        }

        static IEnumerable<Json> Structured(string html)
        {
            foreach (Match mt in Regex.Matches(html, @"<script\b[^>]*type=[""']application/ld\+json[""'][^>]*>(.*?)</script>", RegexOptions.Singleline | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)))
            {
                Json j = null;
                try
                {
                    j = Parse(mt.Groups[1].Value);
                }
                catch (ArgumentException)
                {
                }
                catch (InvalidOperationException)
                {
                }

                if (j != null)
                    yield return j;
            }
        }

        static string Preview(string text)
        {
            var words = Plain(text).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return words.Length <= 16 ? Plain(text) : string.Join(" ", words.Take(16)) + "…";
        }

        static readonly Lazy<string[]> PollRows = new Lazy<string[]>(() =>
        {
            using (var r = new System.IO.StreamReader(Assets.Open("BFI2022")))
                return r.ReadToEnd().Split('\n');
        });


        internal static Reference PollMatch(MatchItem m, IEnumerable<string[]> rows, IEnumerable<string> directors)
        {
            var hits = rows.Where(r => r.Length == 5 && r[2] == m.Year && Exact(m, r[1]) && directors.Any(who => SamePerson(who, r[3]))).ToList();
            if (hits.Count != 1)
                return null;
            var rank = hits[0][0];
            return new Reference
            {
                Site = "Sight and Sound",
                Label = "2022 影评人票选 · " + (rank.StartsWith("=") ? "并列第 " : "第 ") + rank.TrimStart('=') + " 名",
                Url = PollUrl + "#rank-" + rank.TrimStart('=')
            };
        }

        static async Task FilmPoll(Snapshot p, Task<Json> film, CancellationToken t)
        {
            var m = p.Item;
            var rows = PollRows.Value.Where(x => !x.StartsWith("#")).Select(x => x.TrimEnd('\r').Split('\t')).Where(r => r.Length == 5 && r[2] == m.Year && Exact(m, r[1])).ToList();
            if (!rows.Any())
                return;
            var rnk = PollMatch(m, rows, new[] { m.Who });
            if (rnk == null)
            {
                var wd = await film.ConfigureAwait(false);
                if (wd == null)
                    return;
                var people = await Wd(Claims(wd, "P57"), t).ConfigureAwait(false);
                rnk = PollMatch(m, rows, people.SelectMany(d => (Obj(d, "labels") ?? new Json()).Values.OfType<Json>().Select(a => S(a, "value"))));
            }

            if (rnk != null)
                LinkRef(p, rnk.Site, rnk.Label, rnk.Url);
        }



        static void EditorialLink(Snapshot p, string site, string url, string title, string label)
        {
            if (!Data.Link(url) || p.Reviews.Any(r => r.Url == url))
                return;
            p.Reviews.Add(new Clip { Site = site, Url = url, Kind = "长评", Title = title, Author = null, Text = label, LinkOnly = true });
        }

        static async Task<string> WorkId(MatchItem m, CancellationToken t)
        {
            if (Is(m.Ol, @"^OL\d+W$"))
                return m.Ol;
            if (Is(m.Ol, @"^OL\d+M$"))
            {
                var e = await Get("https://openlibrary.org/books/" + m.Ol + ".json", t).ConfigureAwait(false);
                return G(S(Rows(e, "works").FirstOrDefault(), "key"), @"^/works/(OL\d+W)$");
            }

            if (Is(m.Isbn, @"^(?:\d{13}|\d{9}[\dX])$"))
            {
                var j = await Get("https://openlibrary.org/search.json?isbn=" + m.Isbn + "&fields=key&limit=2", t).ConfigureAwait(false);
                if (Num(S(j, "numFound")) == 1)
                    return G(S(Rows(j, "docs").FirstOrDefault(), "key"), @"^/works/(OL\d+W)$");
            }

            return "";
        }

        static async Task BookRatings(Snapshot p, Task<string> ol, CancellationToken t)
        {
            var id = await ol.ConfigureAwait(false);
            if (!Is(id, @"^OL\d+W$"))
                return;
            string url = "https://openlibrary.org/works/" + id;
            var r = Obj(await Get(url + "/ratings.json", t).ConfigureAwait(false), "summary");
            var avg = Num(S(r, "average"));
            if (Num(S(r, "count")) > 0 && avg > 0 && avg <= 5)
                p.Scores.Add(new Rating { Site = "Open Library", Value = decimal.Round(avg.Value, 2), Scale = 5, Votes = Count(S(r, "count")), Date = Data.Today, Url = url, Edition="作品综合分" });
        }

        static async Task<Json> BookEntity(MatchItem m, Task<string> ol, CancellationToken t)
        {
            var ids = new List<string>();
            if (Is(m.Wikidata, @"^Q\d+$"))
                ids.Add(m.Wikidata);
            else
            {
                foreach(var term in new[]{m.Name,ChineseQuery(m.Name,true),ChineseQuery(m.Name,false),m.Original}.Where(Data.Filled).Distinct().Take(3))
                {
                    var j=await DirectoryJson("https://www.wikidata.org/w/api.php?action=wbsearchentities&format=json&language="+
                        (ChineseTitles.Chinese(term)?"zh":"en")+"&limit=6&search="+E(term),t,5).ConfigureAwait(false);
                    ids.AddRange(Rows(j,"search").Select(x=>S(x,"id")));
                    if(ids.Count>0)break;
                }
            }

            var all = await Wd(ids, t).ConfigureAwait(false);
            string work = "";
            try
            {
                work = await ol.ConfigureAwait(false);
            }
            catch
            {
                t.ThrowIfCancellationRequested();
            }

            var db = G(DbPage(m,m.Douban), @"/subject/(\d+)/$");
            var exact = all.Where(x => Data.Filled(db) && Claims(x,"P6442").Contains(db) || Data.Filled(work) && Claims(x, "P648").Contains(work) || Data.Filled(m.Goodreads) && Claims(x, "P2969").Contains(m.Goodreads) || Data.Filled(m.Isbn) && Claims(x, "P212").Any(a => a.Replace("-", "") == m.Isbn)).ToList();
            if (exact.Count == 1)
                return exact[0];
            var books = all.Where(x => Claims(x,"P50").Any() && EntityNames(x).Any(n=>QueryExact(m,n))).ToList();
            if (!books.Any())
                return null;
            var authors = await Wd(books.SelectMany(x => Claims(x, "P50")), t,aliases:true).ConfigureAwait(false);
            var credit=PersonKey(m.Who);
            var people=authors.Where(a=>EntityNames(a).Any(n=>SamePerson(m.Who,n) ||
                Data.Filled(credit) && credit==PersonKey(n))).Select(a=>S(a,"id")).ToList();
            var hits = books.Where(b => Claims(b, "P50").Any(people.Contains) && Data.Filled(WikiTitle(b))).ToList();
            return hits.Count == 1 ? hits[0] : null;
        }

        static readonly SemaphoreSlim kirkusLock = new SemaphoreSlim(1, 1);
        static DateTime lastKirkus = DateTime.MinValue;
        static async Task BookPress(Snapshot p, Task<Json> book, CancellationToken t)
        {
            var title = EnglishTitle(p.Item);
            var authorSlug = Slug(p.Item.Who);
            if (p.Item.Key.StartsWith("/ebook/"))
                title = Regex.Replace(title, @"(?i): (?:a (?:GMA |Reese.s )?book club pick|a novel)$", "");
            if (Is(Slug(title), @"^[a-z0-9-]+$") && Is(authorSlug, @"^[a-z0-9-]+$"))
            {
                var direct = "https://www.kirkusreviews.com/book-reviews/" + authorSlug + "/" + Slug(title) + "/";
                try { await Kirkus(p,direct,new List<string>{Norm(title)},null,t).ConfigureAwait(false); }
                catch (System.Net.Http.HttpRequestException) { t.ThrowIfCancellationRequested(); }
                if (p.Reviews.Any(c=>!c.LinkOnly)) return;
            }
            var wd = await book.ConfigureAwait(false);
            var h = wd == null ? "" : await WikiHtml(wd, t).ConfigureAwait(false);
            var titles = Titles(p.Item).Concat(new[] { S(Obj(Obj(wd, "labels"), "en"), "value"), Regex.Replace(WikiTitle(wd), @" \([^()]*\)$", "") }).Where(Data.Filled).Select(Norm).Distinct().ToList();
            var u = ArticleUrls(h, @"^https://www\.kirkusreviews\.com/book-reviews/[a-z0-9-]+/[a-z0-9-]+/?$").FirstOrDefault(x => titles.Contains(Norm(x.TrimEnd('/').Split('/').Last())));
            if (u == null)
                return;
            await Kirkus(p,u,titles,wd,t).ConfigureAwait(false);
        }

        static async Task Kirkus(Snapshot p, string u, List<string> titles, Json wd, CancellationToken t)
        {
            await kirkusLock.WaitAsync(t).ConfigureAwait(false);
            string article;
            try
            {
                var wait = lastKirkus.AddSeconds(10) - DateTime.UtcNow;
                if (wait > TimeSpan.Zero)
                    await Task.Delay(wait, t).ConfigureAwait(false);
                lastKirkus = DateTime.UtcNow;
                article = await Html(u, t).ConfigureAwait(false);
            }
            finally
            {
                kirkusLock.Release();
            }

            foreach (var ld in Structured(article))
            {
                if (S(ld, "@type") != "Book" || Obj(ld, "review") == null || !titles.Contains(Norm(S(ld, "name"))) ||
                    S(ld,"url").TrimEnd('/') != u.TrimEnd('/'))
                    continue;
                var author = S(Obj(ld, "author"), "name");
                if (!SamePerson(p.Item.Who, author) && !(Data.Filled(p.Item.Isbn) && S(ld, "isbn").Replace("-", "") == p.Item.Isbn))
                {
                    var writers = await Wd(Claims(wd, "P50"), t).ConfigureAwait(false);
                    if (!writers.Any(w => (Obj(w, "labels") ?? new Json()).Values.OfType<Json>().Any(a => CreditKey(S(a, "value")) == CreditKey(author))))
                        continue;
                }

                var review = Obj(ld, "review");
                var body = S(review, "reviewBody");
                if (Data.Filled(body))
                    Review(p, "Kirkus Reviews", u, "长评", First(S(Obj(review, "author"), "name"), "Kirkus Reviews"), S(ld, "name"), Preview(body));
                else
                    EditorialLink(p, "Kirkus Reviews", u, S(ld, "name"), "专业书评 · 英文原文");
                break;
            }
        }

        static readonly SemaphoreSlim mbLock = new SemaphoreSlim(1, 1);
        static DateTime lastMb = DateTime.MinValue;
        static async Task<Json> MusicBrainz(string suffix, CancellationToken t)
        {
            await mbLock.WaitAsync(t).ConfigureAwait(false);
            try
            {
                var wait = lastMb.AddMilliseconds(1100) - DateTime.UtcNow;
                if (wait > TimeSpan.Zero)
                    await Task.Delay(wait, t).ConfigureAwait(false);
                lastMb = DateTime.UtcNow;
                return await Get("https://musicbrainz.org/ws/2/" + suffix, t).ConfigureAwait(false);
            }
            finally
            {
                mbLock.Release();
            }
        }





        static async Task MorePosts(Snapshot p, CancellationToken t)
        {
            string url = Neo + "/api/item/" + p.Item.Key.Split('/').Last() + "/posts/";
            bool responded = false;
            try
            {
                NeoPosts(p, await Get(url, t).ConfigureAwait(false));
                responded = true;
            }
            catch
            {
                t.ThrowIfCancellationRequested();
            }

            if (Both(p))
                return;
            foreach (var type in new[]
            {
                "review",
                "comment"
            }

            )
            {
                string kind = type == "review" ? "长评" : "短评";
                if (p.Reviews.Any(c => c.Kind == kind))
                    continue;
                for (int page = 1; page <= 2; page++)
                {
                    Json j;
                    try
                    {
                        j = await Get(url + "?type=" + type + "&page=" + page, t).ConfigureAwait(false);
                        responded = true;
                    }
                    catch
                    {
                        t.ThrowIfCancellationRequested();
                        break;
                    }

                    NeoPosts(p, j);
                    if (p.Reviews.Any(c => c.Kind == kind) || !(Num(S(j, "pages")) > page))
                        break;
                }
            }

            Data.Check(responded, "NeoDB 评论未能加载。");
        }

        static async Task<Json> FilmEntity(MatchItem m, CancellationToken t)
        {
            var db = G(DbPage(m,m.Douban), @"/subject/(\d+)/$");
            var q = Is(m.Wikidata, @"^Q\d+$") ? m.Wikidata : await FilmEntityId(m.Imdb, db, t).ConfigureAwait(false);
            if (!Data.Filled(q))
                return null;
            var wd = (await Wd(new[] { q }, t).ConfigureAwait(false)).FirstOrDefault();
            return wd != null && (Data.Filled(m.Imdb) ? Claims(wd, "P345").Contains(m.Imdb) : Data.Filled(db) && Claims(wd,"P4529").Contains(db)) ? wd : null;
        }

        static async Task FilmEssay(Snapshot p, Task<Json> film, CancellationToken t)
        {
            var m = p.Item;
            var wd = await film.ConfigureAwait(false);
            if (wd == null)
                return;
            var h = await WikiHtml(wd, t).ConfigureAwait(false);
            var names = Titles(m).Concat(new[] { S(Obj(Obj(wd, "labels"), "en"), "value") }).Select(Slug).Where(x => x.Length > 1).ToList();
            var url = ArticleUrls(h, @"^https://www\.criterion\.com/current/posts/\d+-[a-z0-9-]+/?$").FirstOrDefault(u => names.Any(n => Regex.IsMatch(u, @"/posts/\d+-" + Regex.Escape(n) + @"(?:/|$)")));
            if (url != null)
                EditorialLink(p, "Criterion Collection", url, WikiTitle(wd), "影片随笔 · 英文原文");
            await FilmCritics(p, h, names, t).ConfigureAwait(false);
        }

        static void AlbumReferences(Snapshot p, Json wd)
        {
            var path = RefId(wd, "P8392");
            var url = RymPage("https://rateyourmusic.com/release/" + path.TrimEnd('/') + "/");
            if (url != null)
                LinkRef(p, "Rate Your Music", "专辑评分与评论", url);
            PressScores(p, wd);
        }

        static async Task MusicPress(Snapshot p, CancellationToken t, bool reviews = true)
        {
            try
            {
                await MusicPressByGroup(p, t, reviews).ConfigureAwait(false);
            }
            catch
            {
                t.ThrowIfCancellationRequested();
                if (!Is(p.Item.Discogs, @"^\d+$"))
                    throw;
                if(!p.Scores.Any(r=>r.Site=="MusicBrainz"))p.Status="乐评目录 暂不可用";
            }

            if (p.Reviews.Any(r => r.Site == "Pitchfork") && SourcePage(p, "Rate Your Music") != null || !Is(p.Item.Discogs, @"^\d+$"))
                return;
            var m = p.Item;
            var title = First(m.Original, m.Name);
            if (!Data.Filled(title) || title.Contains("|") || !Data.Filled(m.Who))
                return;
            var page = await Get("https://en.wikipedia.org/w/api.php?action=query&format=json&prop=pageprops&redirects=1&titles=" + E(title + "|" + title + " (album)"), t).ConfigureAwait(false);
            var ids = (Obj(Obj(page, "query"), "pages") ?? new Json()).Values.OfType<Json>().Select(r => S(Obj(r, "pageprops"), "wikibase_item"));
            var albums = (await Wd(ids, t).ConfigureAwait(false)).Where(w => Claims(w, "P1954").Contains(m.Discogs) && Claims(w, "P436").Any()).ToList();
            if (albums.Count != 1)
                return;
            var wd = albums[0];
            AlbumReferences(p, wd);
            var group = RefId(wd, "P436");
            if (reviews && Is(group, @"^[a-f0-9-]{36}$") && !p.Reviews.Any(c => c.Site == "BBC Music" || c.Site == "CritiqueBrainz"))
                await OptionalCritique(p, group, t).ConfigureAwait(false);
            if (!p.Reviews.Any(r => r.Site == "Pitchfork"))
            {
                var wiki = await WikiHtml(wd, t).ConfigureAwait(false);
                await PitchLinks(p, ArticleUrls(wiki, PitchUrl), wiki, "https://en.wikipedia.org/wiki/" + E(WikiTitle(wd).Replace(' ', '_')), Titles(m).ToArray(), m.Who.Split('、'), t).ConfigureAwait(false);
            }
        }

        static async Task MusicPressByGroup(Snapshot p, CancellationToken t, bool reviews)
        {
            var m = p.Item;
            string group = Guid.TryParseExact(m.MusicGroup,"D",out var gid)?gid.ToString("D"):null;
            if (group == null && Data.Filled(m.Who))
            {
                string query = "releasegroup:\"" + First(m.Original,m.Name).Replace("\\", " ").Replace("\"", " ") + "\" AND artist:\"" + m.Who.Split('、')[0].Replace("\\", " ").Replace("\"", " ") + "\"";
                var hits = await MusicBrainz("release-group/?query=" + E(query) + "&limit=6&fmt=json", t).ConfigureAwait(false);
                var exact = Rows(hits, "release-groups").Where(r => S(r,"primary-type")=="Album" && Exact(m, S(r, "title")) && Rows(r, "artist-credit").Any(a => SamePerson(m.Who, S(a, "name")) || SamePerson(m.Who, S(Obj(a, "artist"), "name"))) && (!Data.Filled(m.Year) || S(r, "first-release-date").StartsWith(m.Year))).ToList();
                if (exact.Count == 1)
                    group = S(exact[0], "id");
            }

            if (!Is(group, @"^[a-f0-9-]{36}$"))
                return;
            if (reviews)
                await OptionalCritique(p, group, t).ConfigureAwait(false);
            var data = await MusicBrainz("release-group/" + group + "?inc=artist-credits+ratings&fmt=json", t).ConfigureAwait(false);
            if (S(data, "id") != group || !GroupFits(m,data))return;
            var rating = Obj(data, "rating");
            var value = Num(S(rating, "value"));
            var votes = Count(S(rating, "votes-count"));
            if (votes>0 && value > 0 && value <= 5)
                p.Scores.Add(new Rating { Site = "MusicBrainz", Value = value.Value, Scale = 5, Votes = votes, Date = Data.Today, Url = "https://musicbrainz.org/release-group/" + group });
            p.Item.MusicGroup=group;
            LinkRef(p,"MusicBrainz","专辑资料","https://musicbrainz.org/release-group/"+group);
        }
        static async Task PitchLinks(Snapshot p, IEnumerable<string> urls, string wiki, string via, string[] names, IEnumerable<string> artist, CancellationToken t)
        {
            var footnotes = PitchTable(wiki);
            var choices = urls.Distinct().OrderByDescending(u => footnotes.ContainsKey(u.TrimEnd('/'))).Where(u => names.Any(n => PitchName(u.Split('/').Where(Data.Filled).Last()).Contains(PitchName(PitchBaseTitle(n))))).Take(4);
            foreach (var u in choices)
            {
                bool read=false, fetched=false;
                try { var page=await Html(u,t).ConfigureAwait(false); fetched=true; read=ReadPitch(p,u,page,names,artist); }
                catch { t.ThrowIfCancellationRequested(); }
                if (read)
                {
                    decimal v;
                    if (!p.Scores.Any(r => r.Site == "Pitchfork") && footnotes.TryGetValue(u.TrimEnd('/'), out v))
                    {
                        Rate(p, "Pitchfork", u, v);
                        p.Scores.Last().Via = via;
                    }

                    break;
                }
                if (!fetched && footnotes.TryGetValue(u.TrimEnd('/'),out var observed))
                {
                    MergeScore(p,new Rating {Site="Pitchfork",Url=u,Via=via,Date=Data.Today,Value=observed,Scale=10,Edition="转引评分 · 评测版本待核实"});
                    LinkRef(p,"Pitchfork","转引所列乐评",u);
                    EditorialLink(p,"Pitchfork",u,p.Item.Name,"原文暂未读取，可打开 Pitchfork 阅读。");
                }
            }
        }

        const string PitchUrl = @"^https://pitchfork\.com/reviews/albums/[a-z0-9-]+/?$";
        // Bind public table scores to the original review via its footnote, never to a neighbouring reissue.
        internal static Dictionary<string, decimal> PitchTable(string h)
        {
            var result = new Dictionary<string, decimal>();
            foreach (Match m in Regex.Matches(h, @"<tr\b[^>]*>(.*?)</tr>", RegexOptions.Singleline | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)))
            {
                var row = m.Groups[1].Value;
                if (!Regex.IsMatch(row, @">\s*Pitchfork\s*</a>", RegexOptions.IgnoreCase))
                    continue;
                var n = Num(G(row, @"<td[^>]*>\s*(\d{1,2}(?:\.\d+)?)\s*/\s*10\b"));
                var id = G(row, @"href=[""'][^""']*#(cite_note-[^""'<>]+)[""']");
                if (!n.HasValue || n < 0 || n > 10 || id == "")
                    continue;
                var ix = h.IndexOf("id=\"" + id + "\"", StringComparison.Ordinal);
                if (ix < 0)
                    continue;
                var end = h.IndexOf("</li>", ix, StringComparison.OrdinalIgnoreCase);
                if (end < ix || end - ix > 24000)
                    continue;
                var urls = ArticleUrls(h.Substring(ix, end - ix), PitchUrl).ToList();
                if (urls.Count == 1)
                    result[urls[0].TrimEnd('/')] = n.Value;
            }

            return result;
        }

        internal static bool ReadPitch(Snapshot p, string url, string h, IEnumerable<string> albums, IEnumerable<string> artists)
        {
            if (!Is(url, PitchUrl))
                return false;
            var titles=albums.Where(Data.Filled).ToArray();
            var people=artists.Where(Data.Filled).ToArray();
            var pageData=PitchPageData(h);
            var versions=Rows(Obj(pageData,"multiReviewHeaderProps"),"itemsReviewed")
                .Where(item=>titles.Any(n=>PitchTitle(n,S(item,"dangerousHed")))).ToList();
            var sameYear=versions.Where(v=>S(v,"releaseYear")==p.Item.Year).ToList();
            if(sameYear.Count==1)versions=sameYear;
            if(versions.Count>1)return false;
            var version=versions.SingleOrDefault();
            var headerArtists=Arr(Obj(pageData,"headerProps"),"artists").OfType<Json>().Select(a=>S(a,"name")).ToArray();
            foreach (var ld in Structured(h).SelectMany(PitchReviews))
            {
                var canonical=S(ld,"url");
                if(!Is(canonical,PitchUrl))continue;
                var reviewed=S(Obj(ld,"itemReviewed"),"name");
                int colon=reviewed.IndexOf(':');
                if(colon<1 || !people.Any(a=>PitchArtist(a,reviewed.Substring(0,colon))))continue;
                bool exact=titles.Any(n=>PitchTitle(n,reviewed.Substring(colon+1)));
                if(!exact && (version==null || !headerArtists.Any(a=>people.Any(n=>PitchArtist(a,n)))))continue;
                if(headerArtists.Length>0 && !headerArtists.Any(a=>people.Any(n=>PitchArtist(a,n))))continue;
                var author=First(S(Obj(ld,"author"),"name"),Rows(ld,"author").Select(a=>S(a,"name")).FirstOrDefault());
                var heading=version==null ? S(ld,"headline") : Plain(S(version,"dangerousHed"));
                var summary=First(S(ld,"alternativeHeadline"),S(ld,"description"));
                var release=S(version,"releaseYear");
                string edition=null;
                bool changed=Data.Filled(p.Item.Year) && Data.Filled(release) && release!=p.Item.Year;
                bool suffix=titles.Any(n=>PitchName(n)!=PitchName(heading) && PitchTitle(n,heading));
                bool reissue=S(Obj(version,"musicRating"),"isBestNewReissue").Equals("true",StringComparison.OrdinalIgnoreCase) ||
                    Regex.IsMatch(heading+" "+summary,@"\b(reissu\w*|remaster\w*|anniversary|deluxe|expanded)\b",RegexOptions.IgnoreCase);
                if(changed && !reissue && Is(release,@"^\d{4}$"))
                    reissue=Regex.IsMatch(S(ld,"reviewBody"),@"\b"+release+@"\s+(?:remasters?|reissues?|remastered edition)\b",RegexOptions.IgnoreCase);
                if((changed || suffix) && !reissue) {
                    if(changed && exact && Is(release,@"^\d{4}$"))
                        LinkRef(p,"Pitchfork","其他年份评测 · "+release,canonical);
                    return false;
                }
                if(changed || suffix)edition="再版评测"+(Data.Filled(release)?" · "+release:"");
                else if(!Data.Filled(p.Item.Year) && Data.Filled(release))edition="评测版本 · "+release;
                var rr=Obj(ld,"reviewRating");
                var score=version!=null ? Num(S(Obj(version,"musicRating"),"score")) :
                    Num(S(rr,"bestRating"))==10 ? Num(S(rr,"ratingValue")) : null;
                if(score.HasValue && score>=0 && score<=10)
                    MergeScore(p,new Rating{Site="Pitchfork",Url=canonical,Value=score.Value,Scale=10,Date=Data.Today,Edition=edition});
                LinkRef(p,"Pitchfork",edition ?? "专辑乐评原文",canonical);
                if(edition!=null)heading+=" · "+edition;
                var body=S(ld,"reviewBody");
                if(Data.Filled(body) && S(ld,"isAccessibleForFree").Equals("true",StringComparison.OrdinalIgnoreCase))
                    Review(p,"Pitchfork",canonical,"长评",author,heading,Excerpt(body,240));
                else if(Data.Filled(author)&&Data.Filled(summary))
                    Review(p,"Pitchfork",canonical,"长评",author,heading+" · 公开摘要",Excerpt(summary,240));
                else EditorialLink(p,"Pitchfork",canonical,heading,"专业乐评 · 原文");
                return true;
            }
            return false;
        }
    }
}
