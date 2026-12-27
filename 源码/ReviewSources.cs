using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace Journal
{
    static partial class Catalog
    {
        internal const int PublicSourcesVersion = 13;
        // A failed prerequisite is not a refusal by every downstream platform.
        // Use a fixed vocabulary, never an exception message or a query URL.
        static string SourceFailure(string label,Exception error)
        {
            string name(string host)=>host=="www.wikidata.org" || host=="query.wikidata.org" ? "Wikidata" :
                host=="neodb.social" ? "NeoDB" : host=="openlibrary.org" ? "Open Library" :
                host=="douban.com" ? "豆瓣" : null;
            if(error is DisabledSourceException)return label+" 自动查询已关闭";
            if(error is AccessRestrictedException denied)
            {
                var site=name(denied.Origin);
                string reason=denied.Reason==null ? "" : "（"+denied.Reason+"）";
                if(site!=null && !label.StartsWith(site,StringComparison.Ordinal))
                    return label+" 未核实，"+site+" 关联查询受限"+reason;
                return label+" 访问受限"+reason;
            }
            if(error is OperationCanceledException)return label+" 等待超时";
            if(error is MissingPageException absent)
            {
                var site=name(absent.Origin);
                if(site!=null && !label.StartsWith(site,StringComparison.Ordinal))
                    return label+" 未核实，"+site+" 未找到关联条目";
                return label+" 条目未找到";
            }
            if(error is MusicBusyException || error is TemporaryGatewayException)return label+" 来源繁忙";
            if(error is System.IO.InvalidDataException)return label+" 资料未通过核对";
            return label+" 暂不可用";
        }
        internal static string SourceOutcome(Snapshot part, string label)
        {
            if (Data.Filled(part.Status) && part.Scores.Count == 0 && part.Reviews.Count == 0) return part.Status;
            var findings = new List<string>();
            if(label=="豆瓣" && part.Scores.Count==0 && SourcePage(part,"豆瓣")!=null && !Data.Filled(part.Status))
                findings.Add("已核对原页，未显示公开评分");
            if((label=="Bangumi 评分" || label=="NeoDB 条目") && part.Scores.Count==0)
                findings.Add("已核对条目，未显示公开评分");
            if(label=="Wikidata 评分转引" && part.Scores.Count==0)
                findings.Add("未找到可核实作品、日期和分制的转引评分");
            if (part.Scores.Count > 0)
                findings.Add(string.Join("、", part.Scores.Select(r => r.Site + (ArchiveLabel(r) != null ? "「" + ArchiveLabel(r) + "」" : Data.Filled(r.Via) ? "（转引）" : "（源数据）")).Distinct()));
            foreach (var group in part.Reviews.GroupBy(c => c.LinkOnly ? "仅原文入口" : c.Kind + "摘录")) findings.Add(group.Key + " " + group.Count());
            if (part.Thumbnail != null) findings.Add("已取得封面");
            if (Data.Filled(part.Status)) findings.Add(part.Status);
            if (findings.Count == 0)
                return label == "豆瓣" && SourcePage(part, "豆瓣") == null ? "未匹配到确定的作品版本" :
                    (part.References?.Count > 0 ? "仅有出处入口" : "未取得可展示数据");
            return string.Join(" · ", findings);
        }

        internal static string DbPage(MatchItem m, string url)
        {
            if (m == null || !Data.Filled(url)) return null;
            var id = G(url, @"^https?://" + SiteHost(m.Kind) + @"\.douban\.com/subject/([1-9]\d{0,11})(?:/)?(?:[?#][^\s]*)?$");
            if (id == "")
                id = G(url, @"^https?://m\.douban\.com/" + SiteHost(m.Kind) + @"/subject/([1-9]\d{0,11})/?(?:[?#][^\s]*)?$");
            return id == "" ? null : "https://" + SiteHost(m.Kind) + ".douban.com/subject/" + id + "/";
        }

        internal static string RymPage(string url)
        {
            if (!Data.Filled(url)) return null;
            var path = G(url, @"^https?://(?:www\.)?rateyourmusic\.com(/release/(?:album|ep|single|comp|mixtape|unauth|video|classical)/[a-z0-9_%.-]+/[a-z0-9_%().-]+(?:/[a-z0-9_%.-]+)?)/?$");
            return path != "" ? "https://rateyourmusic.com" + path + "/" : null;
        }

        internal static string Meta(string html, string key)
        {
            foreach (Match x in Regex.Matches(html, @"<meta\b[^>]{0,2500}>", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)))
            {
                if (Regex.IsMatch(x.Value, @"\b(?:name|property)\s*=\s*[""']" + Regex.Escape(key) + @"[""']", RegexOptions.IgnoreCase))
                    return WebUtility.HtmlDecode(First(G(x.Value, @"\bcontent\s*=\s*""([^""]*)"""), G(x.Value, @"\bcontent\s*=\s*'([^']*)'")));
            }

            return "";
        }

        internal static void DoubanLong(Snapshot s, string h)
        {
            foreach (var part in Regex.Split(h, @"<(?:header|div)\b[^>]*class=[""'][^""']*\bmain-hd\b[^""']*[""'][^>]*>", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)).Skip(1).Take(5))
            {
                var block = part.Substring(0, Math.Min(part.Length, 16000));
                var link = G(block, @"<h2[^>]*>\s*<a\b[^>]*href=[""']([^""']+)");
                Uri u;
                if (!Uri.TryCreate(new Uri(s.Item.Douban), WebUtility.HtmlDecode(link), out u) || u.Scheme != "https" || u.Host != new Uri(s.Item.Douban).Host || !Is(u.AbsolutePath, @"^/review/\d+/?$"))
                    continue;
                var title = G(block, @"<h2[^>]*>\s*<a\b[^>]*>(.*?)</a>");
                var txt = G(block, @"<(?<box>div|span|p)\b[^>]*class=[""'][^""']*\bshort-content\b[^""']*[""'][^>]*>(.*?)(?:<a\b|</\k<box>\s*>)").TrimEnd(' ', '(', '（');
                if (Data.Filled(Plain(txt)))
                    Review(s, "豆瓣", u.GetLeftPart(UriPartial.Path), "长评", G(block, @"class=[""']name[""'][^>]*>(.*?)</a>"), title, txt);
                else if (Data.Filled(Plain(title)))
                    EditorialLink(s, "豆瓣", u.GetLeftPart(UriPartial.Path), Plain(title), "此页只公开标题，打开原文阅读。");
            }
        }

        internal static bool CheckDbIdentity(Snapshot p, string h)
        {
            var canon = Meta(h, "og:url");
            var m = p.Item;
            var expected=DbPage(m,m.Douban);
            var edition=m.Kind=="书籍" ? EditionIsbn(m.Isbn) : null;
            bool matched=false;
            if (Data.Filled(canon))
            {
                Data.Check(expected!=null && DbPage(m,canon)==expected, "豆瓣返回的条目与当前作品不匹配");
                matched=true;
            }
            void VerifyIsbn(string raw)
            {
                if(edition==null || !Data.Filled(raw))return;
                Data.Check(EditionIsbn(raw)==edition,"图书版本不符");
                matched=true;
            }
            if(edition!=null)VerifyIsbn(Meta(h,"book:isbn"));
            foreach (var ld in Structured(h))
            {
                var subject = S(ld, "url");
                if (Data.Filled(DbPage(m, subject)))
                {
                    Data.Check(DbPage(m, subject)==expected, "豆瓣作品标识不符");
                    matched=true;
                }
                if(S(ld,"@type")=="Book")VerifyIsbn(S(ld,"isbn"));
            }
            return expected!=null && matched;
        }

        internal static async Task ReadDouban(Snapshot p, CancellationToken t, bool more, Task<string> subjectPage = null)
        {
            var url = DbPage(p.Item, p.Item.Douban);
            if (url == null)
                return;
            var h = await (subjectPage ?? Html(url, t)).ConfigureAwait(false);
            DoubanPage(p, h);
            if(more && NeedsDoubanReviews(p,h))await DoubanReviews(p,url,t).ConfigureAwait(false);
        }

        static bool NeedsDoubanReviews(Snapshot page,string html) =>
            !page.Reviews.Any(c=>c.Site=="豆瓣" && c.Kind=="长评" && !c.LinkOnly) &&
            (page.Scores.Any(r=>r.Site=="豆瓣") || page.Reviews.Any(c=>c.Site=="豆瓣") ||
                Is(html,@"href=[""'][^""']*/(?:reviews|review/\d+)/?[""']"));

        static async Task DoubanReviews(Snapshot p,string url,CancellationToken t)
        {
            if (!p.Reviews.Any(c => c.Site == "豆瓣" && c.Kind == "长评"))
            {
                // The work page can omit the reviews link while the public reviews listing remains available.
                var listing = url + "reviews";
                try
                {
                    var lh = await Html(listing, t).ConfigureAwait(false);
                    DoubanLong(p, lh);
                }
                catch (AccessRestrictedException ex)
                {
                    t.ThrowIfCancellationRequested();
                    p.Status = SourceFailure("豆瓣长评",ex);
                    return;
                }
                catch(Exception ex)
                {
                    t.ThrowIfCancellationRequested();
                    p.Status = SourceFailure("豆瓣长评列表",ex);
                }
            }
            if (p.Reviews.Any(c=>c.Site=="豆瓣" && c.Kind=="长评" && !c.LinkOnly)) return;
            foreach (var clip in p.Reviews.Where(c=>c.Site=="豆瓣" && c.LinkOnly).Take(3).ToList())
            {
                try
                {
                    var article=await Html(clip.Url,t).ConfigureAwait(false);
                    if (!ReadDoubanArticle(p, clip, article) && !Data.Filled(p.Status)) p.Status = "豆瓣长评 仅有原文索引";
                }
                catch (AccessRestrictedException ex) { t.ThrowIfCancellationRequested(); p.Status = SourceFailure("豆瓣长评",ex); break; }
                catch (Exception ex){ t.ThrowIfCancellationRequested(); if (!Data.Filled(p.Status)) p.Status = SourceFailure("豆瓣长评原文",ex); }
                if (p.Reviews.Count(c => c.Site == "豆瓣" && c.Kind == "长评" && !c.LinkOnly) >= 2) break;
            }
        }

        internal static bool ReadDoubanArticle(Snapshot p, Clip index, string html)
        {
            var canonical=Meta(html,"og:url").TrimEnd('/');
            if (canonical!=index.Url.TrimEnd('/') || !Is(canonical,@"^https://(?:movie|music|book)\.douban\.com/review/[1-9]\d*$")) return false;
            var box = G(html, @"(<(?:div|article)\b[^>]*\bclass=[""'][^""']*\breview-content\b[^""']*[""'][^>]*>.*?)(?:</(?:div|article)>|$)");
            var paragraph = Regex.Matches(box, @"<p\b[^>]*>(.*?)</p>", RegexOptions.Singleline | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1))
                .Cast<Match>().Select(m => Plain(m.Groups[1].Value)).FirstOrDefault(t => t.Length >= 20);
            var by=First(Meta(html,"author"), Plain(G(html,@"<(?:span|a)\b[^>]*property=[""']v:reviewer[""'][^>]*>(.*?)</(?:span|a)>")));
            if (!Data.Filled(paragraph)) return false;
            Review(p,"豆瓣",index.Url,"长评",by,index.Title,Excerpt(paragraph,100));
            return true;
        }

        static async Task<string> FilmEntityId(string imdb, string db, CancellationToken t)
        {
            string claim = Is(imdb, @"^tt\d{6,12}$") ? "P345 \"" + imdb + "\"" :
                Is(db, @"^[1-9]\d{0,11}$") ? "P4529 \"" + db + "\"" : null;
            if (claim == null) return "";
            var q = "SELECT DISTINCT ?w WHERE {?w wdt:" + claim + "} LIMIT 2";
            var j = await Get("https://query.wikidata.org/sparql?format=json&query=" + E(q), t).ConfigureAwait(false);
            var a = Rows(Obj(j, "results"), "bindings").Select(x => G(S(Obj(x, "w"), "value"), @"/(Q\d+)$")).Where(Data.Filled).ToList();
            return a.Count == 1 ? a[0] : "";
        }

        static string RefId(Json wd, string k)
        {
            var values = Claims(wd, k).Distinct().Take(2).ToList();
            return values.Count == 1 ? values[0] : "";
        }

        static string QualId(Json claim, string k)
        {
            var ids=Rows(Obj(claim,"qualifiers"),k).Select(row=>S(Obj(Obj(row,"datavalue"),"value"),"id"))
                .Where(Data.Filled).Distinct().Take(2).ToList();
            return ids.Count==1 ? ids[0] : "";
        }
        internal static void PressScores(Snapshot p, Json wd)
        {
            var q = S(wd, "id");
            if (!Is(q, @"^Q\d+$"))
                return;
            var observations=new List<Rating>();
            foreach (var c in Rows(Obj(wd, "claims"), "P444").Where(c => S(c, "rank") != "deprecated"))
            {
                string provider = QualId(c, "P447"), method = QualId(c, "P459");
                string val = S(Obj(Obj(c, "mainsnak"), "datavalue"), "value").Trim();
                string site, url, pattern;
                int scale;
                if (p.Item.Kind == "书籍" && provider != "Q5299559")
                    continue;
                if (provider == "Q150248" && method == "Q106515043")
                {
                    var id = RefId(wd, "P1712");
                    if (!Is(id, @"^(movie|tv|music)/[a-z0-9-]+(?:/[a-z0-9-]+)?$"))
                        continue;
                    site = "Metacritic";
                    url = "https://www.metacritic.com/" + id + "/";
                    pattern = @"^(\d+(?:\.\d+)?)\s*/\s*100$";
                    scale = 100;
                }
                else if (provider == "Q105584" && method == "Q108403393")
                {
                    var id = RefId(wd, "P1258");
                    if (!Is(id, @"^(m|tv)/[a-z0-9_-]+$"))
                        continue;
                    site = "烂番茄 · 好评率";
                    url = "https://www.rottentomatoes.com/" + id;
                    pattern = @"^(\d+(?:\.\d+)?)%$";
                    scale = 100;
                }
                else if (provider == "Q5299559" && (p.Item.Kind == "影视" || p.Item.Kind == "书籍"))
                {
                    bool book = p.Item.Kind == "书籍";
                    var id = RefId(wd, book ? "P6442" : "P4529");
                    var exact = DbPage(p.Item, "https://" + SiteHost(p.Item.Kind) + ".douban.com/subject/" + id + "/");
                    if (book && (exact == null || (exact != DbPage(p.Item,p.Item.Douban) || Data.Filled(p.Item.Isbn)) &&
                        !Claims(wd, "P212").Any(n => Data.Filled(p.Item.Isbn) && n.Replace("-", "") == p.Item.Isbn)))
                        continue;
                    url = DbPage(p.Item, p.Item.Douban) ?? exact;
                    if(url==null || exact!=null && url!=exact || exact==null && (book ||
                        Claims(wd,"P4529").Any() || !Data.Filled(p.Item.Imdb) || !FilmEvidence(p.Item,wd)))
                        continue;
                    site = "豆瓣";
                    pattern = @"^(\d+(?:\.\d+)?)\s*/\s*10$";
                    scale = 10;
                }
                else if (provider == "Q1145963" && p.Item.Kind == "音乐")
                {
                    var path = RefId(wd, "P8392");
                    url = RymPage("https://rateyourmusic.com/release/" + path + "/");
                    if (url == null || (SourcePage(p, "Rate Your Music") != null && SourcePage(p, "Rate Your Music") != url))
                        continue;
                    site = "Rate Your Music";
                    pattern = @"^(\d+(?:\.\d+)?)\s*/\s*5$";
                    scale = 5;
                }
                else
                    continue;
                var dates=Rows(Obj(c,"qualifiers"),"P585").Take(2).ToList();
                if(dates.Count!=1)continue;
                var date=Obj(Obj(dates[0],"datavalue"),"value");
                var day = G(S(date, "time"), @"^\+(\d{4}-\d{2}-\d{2})T");
                var score = Num(G(val, pattern));
                if (Num(S(date,"precision"))<11 || !ObservationDay(day) || !score.HasValue || score < 0 || score > scale)
                    continue;
                observations.Add(new Rating { Site=site, Value=score.Value, Scale=scale, Date=day, Url=url, Via="https://www.wikidata.org/wiki/"+q+"#P444" });
            }
            foreach(var group in observations.GroupBy(r=>r.Site))
            {
                var newest=group.OrderByDescending(r=>r.Date,StringComparer.Ordinal).First();
                if(group.Any(r=>r.Date==newest.Date && r.Value!=newest.Value))continue;
                var old=p.Scores.FirstOrDefault(r=>r.Site==newest.Site);
                if(old!=null && (!Data.Filled(old.Via) || string.CompareOrdinal(old.Date,newest.Date)>=0))continue;
                MergeScore(p,newest);
            }
        }

        internal static string DisplayRating(Rating r) => r.Site == "烂番茄 · 好评率" ? Data.F(r.Value) + "%" : Data.F(r.Value) + " / " + Data.F(r.Scale);
        internal static string DisplayVotes(Rating r) => r.Votes.Value.ToString("N0") + (r.Site == "烂番茄 · 好评率" ? " 篇影评" : " 人评分");

        static async Task RottenTomatoes(Snapshot p, Json wd, CancellationToken t)
        {
            var id = RefId(wd, "P1258"); // FilmEntity already verified the IMDb ID.
            if (!Is(id, @"^m/[a-z0-9_-]+$"))
                return;
            var url = "https://www.rottentomatoes.com/" + id;
            var years = Rows(Obj(wd, "claims"), "P577").Where(c => S(c, "rank") != "deprecated")
                .Select(c => G(S(Obj(Obj(Obj(c, "mainsnak"), "datavalue"), "value"), "time"), @"^\+(\d{4})-"));
            ReadRotten(p, url, await Html(url, t).ConfigureAwait(false), years);
        }

        internal static void ReadRotten(Snapshot p, string url, string h, IEnumerable<string> years)
        {
            var movie = Structured(h).FirstOrDefault(x => S(x, "@type") == "Movie" && S(x, "url").TrimEnd('/') == url && Exact(p.Item, S(x, "name")));
            if (movie == null)
                return;
            var year = G(S(movie, "dateCreated"), @"^(\d{4})(?:-|$)");
            bool dateMatch = Data.Filled(year) && (year == p.Item.Year || years.Contains(year));
            bool directorMatch = Rows(movie, "director").Any(d => SamePerson(p.Item.Who, S(d, "name")));
            if (!dateMatch && (!directorMatch || Data.Filled(year) && Data.Filled(p.Item.Year)))
                return;
            var r = Obj(movie, "aggregateRating");
            if (S(r, "name") == "Tomatometer" && Num(S(r, "bestRating")) == 100 && Count(S(r, "reviewCount")).HasValue)
                Rate(p, "烂番茄 · 好评率", url, Num(S(r, "ratingValue")), null, Count(S(r, "reviewCount")), 100);
            foreach (Match card in Regex.Matches(h, @"<review-card-(critic|audience)\b[^>]*>(.*?)</review-card-\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(1)))
            {
                var block = card.Groups[2].Value;
                string Slot(string name) => Plain(G(block, @"\bslot=[""']" + name + @"[""'][^>]*>(.*?)</"));
                var by = Slot("name");
                if (!Data.Filled(by))
                    continue;
                if (card.Groups[1].Value == "audience")
                {
                    Review(p, "烂番茄 · 观众", url, "短评", by, "", Preview(First(Slot("content"), Slot("review"))));
                    continue;
                }
                var tag = G(block, @"(<(?:rt-link|a)\b[^>]*\bslot=[""']review-link[""'][^>]*>)");
                var article = WebUtility.HtmlDecode(G(tag, @"\bhref=[""']([^""']+)"));
                var text = Slot("review");
                if (Data.Link(article) && Data.Filled(text))
                    Review(p, "Rotten Tomatoes", article, "长评", by, Slot("publication"), Preview(text));
            }
        }

        internal const string DiscogsSite = "Discogs · 主发行版";
        static async Task Discogs(Snapshot p, CancellationToken t)
        {
            var master = await Get("https://api.discogs.com/masters/" + p.Item.Discogs, t).ConfigureAwait(false);
            var id = S(master, "main_release");
            if (S(master, "id") != p.Item.Discogs || !Is(id, @"^[1-9]\d{0,9}$") || !DiscogsMatches(p.Item, master))
                return;
            var release = await Get("https://api.discogs.com/releases/" + id, t).ConfigureAwait(false);
            ReadDiscogs(p, id, release);
        }

        static bool DiscogsMatches(MatchItem m, Json data) => Exact(m, S(data, "title")) &&
            Rows(data, "artists").Any(a => SamePerson(m.Who, S(a, "name")) || SamePerson(m.Who, S(a, "anv"))) &&
            (!Data.Filled(m.Year) || S(data, "year") == m.Year);

        internal static void ReadDiscogs(Snapshot p, string id, Json release)
        {
            if (S(release, "id") != id || S(release, "master_id") != p.Item.Discogs || !DiscogsMatches(p.Item, release))
                return;
            var rating = Obj(Obj(release, "community"), "rating");
            var votes = Count(S(rating, "count"));
            if (votes.HasValue && Num(S(rating, "average")) > 0)
                Rate(p, DiscogsSite, "https://www.discogs.com/release/" + id, Num(S(rating, "average")), null, votes, 5);
        }

        static async Task Publishers(Snapshot p, Task<string> ol, CancellationToken t)
        {
            var m = p.Item;
            async Task<bool> TryEdition(string isbn)
            {
                var url = "https://www.publishersweekly.com/" + isbn;
                try
                {
                    var h = await Html(url, t).ConfigureAwait(false);
                    return ReadPW(p, h, url);
                }
                catch (AccessRestrictedException) { throw; }
                catch
                {
                    t.ThrowIfCancellationRequested();
                    return false;
                }
            }
            if (Is(m.Isbn, @"^97[89]\d{10}$") && !m.Isbn.StartsWith("9787") && await TryEdition(m.Isbn).ConfigureAwait(false))
                return;
            var work = await ol.ConfigureAwait(false);
            if (!Is(work, @"^OL\d+W$"))
                return;
            var j = await Get("https://openlibrary.org/works/" + work + "/editions.json?limit=50", t).ConfigureAwait(false);
            var editions = Rows(j, "entries").Where(r => Rows(r, "works").Any(w => S(w, "key") == "/works/" + work) && Rows(r, "languages").Any(l => S(l, "key") == "/languages/eng"));
            foreach (var isbn in editions.OrderByDescending(r => Is(S(r, "physical_format"), "(?i)hardcover|hardback")).SelectMany(r => Arr(r, "isbn_13").OfType<string>()).Where(v => v != m.Isbn && Is(v, @"^97[89]\d{10}$")).Distinct().Take(2))
                if (await TryEdition(isbn).ConfigureAwait(false))
                    return;
        }

        internal static bool ReadPW(Snapshot p, string h, string url)
        {
            if (!Is(url, @"^https://www\.publishersweekly\.com/97[89]\d{10}$") || Meta(h, "og:url").TrimEnd('/') != url || !Is(h, @"(?i)<article\b[^>]*\breview-body\b"))
                return false;
            var body = G(h, @"<article\b[^>]*\breview-body\b[^>]*>(.*?)</article>");
            var text = First(G(body, @"<div\b[^>]*class=[""'][^""']*\btext-body\b[^""']*[""'][^>]*>(.*?)</div>"), Meta(h, "og:description"));
            if (!Data.Filled(text))
                return false;
            var heading = Meta(h, "og:title");
            if (Data.Filled(p.Item.Isbn) && !url.EndsWith("/" + p.Item.Isbn, StringComparison.Ordinal))
                heading = heading + " · 同一原著的英文版书评";
            Review(p, "Publishers Weekly", url, "长评", "Publishers Weekly", heading, Preview(text));
            return true;
        }

        static async Task Critique(Snapshot p, string group, CancellationToken t)
        {
            var api = "https://critiquebrainz.org/ws/1/review/?entity_type=release_group&entity_id=" + group + "&limit=20";
            ReadCritique(p, group, await Get(api, t).ConfigureAwait(false));
        }

        internal static void ReadCritique(Snapshot p, string group, Json j)
        {
            foreach (var x in Rows(j, "reviews").OrderByDescending(r => Data.Filled(S(r, "source"))))
            {
                if (S(x, "entity_type") != "release_group" || S(x, "entity_id") != group || !(Val(x, "is_draft")is bool draft) || draft || !(Val(x, "is_hidden")is bool hidden) || hidden)
                    continue;
                var id = S(x, "id");
                Guid parsed;
                if (!Guid.TryParseExact(id, "D", out parsed))
                    continue;
                var license = S(x, "license_id");
                if (!Is(license, @"^CC BY(?:-NC)?(?:-SA)? [234]\.0$") && license != "CC0 1.0")
                    continue;
                var txt = First(S(x, "text"), S(Obj(x, "last_revision"), "text"));
                if (!Data.Filled(txt))
                    continue;
                var url = "https://critiquebrainz.org/review/" + id;
                bool bbc = S(x, "source") == "BBC" && Is(S(x, "source_url"), @"^https?://(?:www\.)?bbc\.co\.uk/music/reviews/[a-z0-9]+/?$");
                var site = bbc ? "BBC Music" : "CritiqueBrainz";
                var by = S(Obj(x, "user"), "display_name");
                if (!Data.Filled(by))
                    continue;
                Review(p, site, url, bbc || Plain(txt).Length >= 280 ? "长评" : "短评", by, (bbc ? "BBC 乐评 · CritiqueBrainz 收录" : "CritiqueBrainz 读者评论") + " · " + license, Preview(txt));
                var rights = license == "CC0 1.0" ? "https://creativecommons.org/publicdomain/zero/1.0/" : "https://creativecommons.org/licenses/" + license.Split(' ')[1].ToLowerInvariant() + "/" + license.Split(' ')[2] + "/";
                LinkRef(p, site, "摘录许可 · " + license, rights);
                if (bbc)
                    LinkRef(p, "BBC Music", "乐评首发出处（历史页面）", S(x, "source_url").Replace("http://", "https://"));
            }
        }

        static async Task OptionalCritique(Snapshot p, string group, CancellationToken t)
        {
            try
            {
                await Critique(p, group, t).ConfigureAwait(false);
            }
            catch
            {
                t.ThrowIfCancellationRequested();
            }
        }

        static async Task ReadLinkedDouban(Snapshot p, Json wd, CancellationToken t)
        {
            bool book = p.Item.Kind == "书籍";
            if (book && (!Data.Filled(p.Item.Isbn) || !Claims(wd, "P212").Any(i => i.Replace("-", "") == p.Item.Isbn)))
                return;
            var id = RefId(wd, book ? "P6442" : "P4529");
            if (!Is(id, @"^[1-9]\d{0,11}$"))
                return;
            var page = "https://" + SiteHost(p.Item.Kind) + ".douban.com/subject/" + id + "/";
            LinkRef(p, "豆瓣", "作品评分与评论", page);
            p.Item = Data.Copy(p.Item);
            p.Item.Douban = page;
            await ReadDouban(p, t, true).ConfigureAwait(false);
        }

        static async Task FilmCritics(Snapshot p, string wiki, List<string> names, CancellationToken t)
        {
            var year = p.Item.Year;
            foreach (var url in ArticleUrls(wiki, @"^https://(?:www\.rogerebert\.com/reviews/[a-z0-9-]+|www\.theguardian\.com/film/(?:article/)?\d{4}/[a-z]{3}/\d{2}/[a-z0-9-]+)/?$"))
            {
                var slug = url.TrimEnd('/').Split('/').Last();
                bool ebert = url.StartsWith("https://www.rogerebert.com/");
                if (!names.Any(n => ebert ? (slug == n + "-" + year || slug == "great-movie-" + n + "-" + year || slug == n + "-movie-review-" + year) : slug.StartsWith(n + "-review-") || slug == n + "-review"))
                    continue;
                if (p.Reviews.Any(c => c.Url.TrimEnd('/') == url.TrimEnd('/')))
                    continue;
                var site = ebert ? "RogerEbert.com" : "The Guardian";
                if (p.Reviews.Count(c => c.Site == site) >= 2)
                    continue;
                try
                {
                    var h = await Html(url, t).ConfigureAwait(false);
                    var deck = Meta(h, "og:description");
                    var title = Meta(h, "og:title");
                    var canonical = Meta(h, "og:url").TrimEnd('/');
                    if (canonical == url.TrimEnd('/') && Data.Filled(title) && Data.Filled(deck))
                    {
                        Review(p, site, url, "长评", First(Meta(h, "author"), site), title, Preview(deck));
                        continue;
                    }
                }
                catch
                {
                    t.ThrowIfCancellationRequested();
                }

                EditorialLink(p, site, url, p.Item.Name + " · 影评", "打开原文阅读");
            }
        }

        internal static string SourcePage(Snapshot s, string site)
        {
            // A review can arrive before the source card is available.
            if (s?.Item == null) return null;
            if(site!="豆瓣" && site!="Goodreads" && site!="Rate Your Music")return null;
            var refs = (s.References ?? new List<Reference>()).Where(r => r.Site == site).Select(r => r.Url);
            var verified = refs.Concat(s.Scores.Where(r => r.Site==site && RatingBelongsTo(s.Item,r,site)).Select(r => r.Url));
            string Unique(Func<string,string> normalize)
            {
                var links=verified.Select(normalize).Where(Data.Filled).Distinct().Take(2).ToList();
                return links.Count==1 ? links[0] : null;
            }
            if (site == "豆瓣")
                return DbPage(s.Item,s.Item.Douban) ?? Unique(u=>DbPage(s.Item,u));
            if(site=="Goodreads" && s.Item.Kind=="书籍")
                return Unique(GoodreadsPage);
            if (site == "Rate Your Music" && s.Item.Kind == "音乐")
                return RymPage(s.Item.Rym) ?? Unique(RymPage);
            return null;
        }

        internal static void MergeScore(Snapshot p, Rating r)
        {
            var existing = p.Scores.FirstOrDefault(n => n.Site == r.Site);
            if (existing != null)
            {
                // Prefer the requested edition over a clearly labelled related reissue.
                if (r.Site == "Pitchfork" && Data.Filled(existing.Edition) != Data.Filled(r.Edition))
                {
                    if (Data.Filled(r.Edition)) return;
                    p.Scores.Remove(existing);
                    p.Scores.Add(r);
                    return;
                }
                // The research archive is a fallback, not a replacement for an observed platform score.
                if (ArchiveLabel(r) != null && (!Data.Filled(existing.Via) || existing.Selected))
                    return;
                int date = string.CompareOrdinal(existing.Date, r.Date);
                // An explicit correction takes precedence over an automatic read from the same day.
                if (date==0 && existing.Selected!=r.Selected)
                {
                    if (r.Selected) { p.Scores.Remove(existing); p.Scores.Add(r); }
                    return;
                }
                if (!(ArchiveLabel(existing) != null && (!Data.Filled(r.Via) || r.Selected)) &&
                    (date > 0 || (date == 0 && (!Data.Filled(existing.Via) || Data.Filled(r.Via)))))
                    return;
                p.Scores.Remove(existing);
            }

            p.Scores.Add(r);
        }

        internal static void AddSelection(Snapshot s, string site, string page, string kind, string selected)
        {
            var canonical = SourcePage(s, site);
            Uri from;
            Data.Check(Uri.TryCreate(page, UriKind.Absolute, out from) && canonical != null, "此来源尚未匹配到当前作品。");
            var target = new Uri(canonical);
            var path = from.AbsolutePath.TrimEnd('/');
            var basis = target.AbsolutePath.TrimEnd('/');
            Data.Check(from.Scheme == "https" && from.IsDefaultPort && from.UserInfo == "" && from.Host == target.Host && (path == basis || path == basis + "/reviews" || path == basis + "/comments"), "请选择当前作品原页上的内容。");
            var text = (selected ?? "").Trim();
            if (kind == "评分" || kind == "原页总分")
            {
                var scale = site == "豆瓣" ? 10 : 5;
                var value = Num(G(text, @"^(\d{1,2}(?:\.\d{1,2})?)(?:\s*/\s*" + scale + @")?$"));
                Data.Check(value.HasValue && value >= 0 && value <= scale, "请只选中平台总评分的数字，满分为 " + scale + "。");
                if (kind=="原页总分")
                {
                    Data.Check(path==basis && value>0, "只读取该作品详情页的总分。");
                    var previous=s.Scores.FirstOrDefault(r=>r.Site==site);
                    if (previous!=null && (previous.Selected || !Data.Filled(previous.Via) && previous.Date==Data.Today && previous.Value==value)) return;
                }
                s.Scores.RemoveAll(r => r.Site == site);
                s.Scores.Add(new Rating { Site = site, Url = canonical, Date = Data.Today, Scale = scale, Value = value.Value,
                    Edition=site=="Goodreads"?"作品综合分":null, Selected = kind=="评分" });
                return;
            }

            Data.Check(kind == "短评" || kind == "长评", "请选择长评或短评。");
            Data.Check(text.Length >= 2 && text.Length <= 240, "请选中 2 到 240 个字符的评论摘录。");
            if (!s.Reviews.Any(r => r.Site == site && r.Text == text && r.Kind == kind))
                s.Reviews.Add(new Clip { Site = site, Kind = kind, Text = text, Url = from.GetLeftPart(UriPartial.Path), Selected = true });
        }
    }
}
