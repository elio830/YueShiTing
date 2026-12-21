using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace Journal
{
    [DataContract]
    public class MatchItem
    {
        [DataMember]
        public string Key, Name, Original, Kind, Form, Who, Year, Pic, Bgm, Imdb, Douban, SourceDay;
        [DataMember]
        public decimal? Community;
        [DataMember(EmitDefaultValue = false)]
        public int? CommunityVotes;
        [DataMember(EmitDefaultValue = false)]
        public string[] Aliases;
        [DataMember(EmitDefaultValue = false)]
        public string ChineseName;
        [DataMember(EmitDefaultValue=false)] public string MusicGroup;
        [DataMember(EmitDefaultValue=false)] public string NeoWork;
        [DataMember(EmitDefaultValue = false)]
        public string Wikidata, Discogs, Goodreads, Ol, Isbn, Rym;
        [DataMember(EmitDefaultValue = false)]
        public string Anilist;
        [DataMember(EmitDefaultValue = false)] public string Publisher, Translator, Binding, BookWork, NeoBook;
        [DataMember(EmitDefaultValue = false)]
        public string CollectionName, CollectionId, Storefront, CollectionArtist;
        internal string TranslatorCredit => !Data.Filled(Translator) ? null :
            Regex.IsMatch(Translator,@"(译|譯|校注|注释|编|編|校|注|绘|繪)$") ? Translator : Translator+" 译";
        public string Line
        {
            get
            {
                return string.Join("   ·   ", new[] { Year, Form, Who, Publisher, Binding, TranslatorCredit, Kind=="书籍" && Data.Filled(Isbn)?"ISBN "+Isbn:null, Data.Filled(CollectionName) ? "收录于《" + CollectionName + "》" : null, Original == Name ? null : Original }.Where(Data.Filled));
            }
        }

        public string Page
        {
            get
            {
                if (Key.StartsWith("/edition/")) return "https://openlibrary.org/books/"+Key.Substring(9);
                if (Key.StartsWith("/wd/")) return "https://www.wikidata.org/wiki/"+Wikidata;
                if (Key.StartsWith("/local/")) return null;
                if (Key.StartsWith("/ol/")) return "https://openlibrary.org/works/"+Ol;
                if (Key.StartsWith("/imdb/")) return "https://www.imdb.com/title/"+Imdb+"/";
                if (Key.StartsWith("/song/")) return "https://music.apple.com/"+(Storefront == "tw" ? "tw" : "us")+"/song/"+Key.Substring(6);
                if (Key.StartsWith("/ebook/")) return "https://books.apple.com/us/book/id"+Key.Substring(7);
                if (Key.StartsWith("/douban/")) return Catalog.DbPage(this, Douban);
                if (Key.StartsWith("/apple/")) return "https://music.apple.com/"+(Storefront=="tw" ? "tw" : "us")+"/album/" + Key.Substring(7);
                return Key.StartsWith("/bgm/") ? "https://bgm.tv/subject/" + Bgm : "https://neodb.social" + Key;
            }
        }

        public void Validate(string kind)
        {
            Data.Check(Catalog.ValidKey(Key, kind) && (!Key.StartsWith("/bgm/") || Key == "/bgm/" + Bgm) && Kind == kind && Data.Filled(Name), "资料卡的来源标识或类别不正确。");
            if (Key.StartsWith("/douban/"))
                Data.Check(Page != null && new Uri(Page).Segments.Last().TrimEnd('/') == Key.Split('/').Last(), "豆瓣作品标识不一致。");
            if(Data.Filled(MusicGroup))Data.Check(Kind=="音乐" && Guid.TryParseExact(MusicGroup,"D",out _),"专辑目录编号无效。");
            if (Key.StartsWith("/wd/")) Data.Check(Key=="/wd/"+Wikidata,"Wikidata 作品标识不一致。");
            if (Key.StartsWith("/ol/")) Data.Check(Key=="/ol/"+Ol,"Open Library 作品标识不一致。");
            if (Key.StartsWith("/imdb/")) Data.Check(Key=="/imdb/"+Imdb,"IMDb 作品标识不一致。");
        }
    }

    [DataContract]
    public class Snapshot
    {
        [DataMember]
        public bool Pending;
        [DataMember(EmitDefaultValue = false)]
        public bool ChartChecked, ReferenceEdition;
        [DataMember(EmitDefaultValue = false)]
        public int SourcesVersion;
        [DataMember(EmitDefaultValue = false)]
        public int DirectoryLookupVersion;
        [DataMember(EmitDefaultValue = false)]
        public List<Reference> References;
        [DataMember]
        public MatchItem Item;
        [DataMember]
        public string Date, Status;
        [DataMember(EmitDefaultValue = false)]
        public SortedDictionary<string, string> CheckedSources;
        [DataMember]
        public List<Rating> Scores = new List<Rating>();
        [DataMember]
        public List<Clip> Reviews = new List<Clip>();
        public byte[] Thumbnail;
        [DataMember(Name = "Thumbnail", EmitDefaultValue = false)]
        byte[] LegacyThumbnail { get => Data.CompactLibrary ? null : Thumbnail; set { if (value != null) Thumbnail = value; } }
        [DataMember(EmitDefaultValue = false)]
        string ThumbnailBase64
        {
            get => Data.CompactLibrary && Thumbnail != null ? Convert.ToBase64String(Thumbnail) : null;
            set { if (value != null) Thumbnail = Convert.FromBase64String(value); }
        }
        public void Validate(string kind)
        {
            Data.Check(Item != null && Data.Day(Date) && Scores != null && Reviews != null && (Thumbnail == null || Thumbnail.Length <= 120000), "资料卡数据不完整。");
            Item.Validate(kind);
            Data.Check(CheckedSources == null || CheckedSources.Count <= 80 && CheckedSources.All(p => Data.Filled(p.Key) && p.Key.Length <= 100 && Data.Filled(p.Value) && p.Value.Length <= 3000), "来源核查信息无效。");
            if (References != null)
                foreach (var item in References)
                    Data.Check(item != null && Data.Filled(item.Site) && Data.Filled(item.Label) && Data.Link(item.Url), "资料出处无效。");
            foreach (var r in Scores)
                Data.Validate(r);
            foreach (var c in Reviews)
                Data.Validate(c);
        }
    }

    static partial class Catalog
    {
        const string Neo = "https://neodb.social", BgmApi = "https://api.bgm.tv";
        static readonly HttpClient http = Client();
        static HttpClient Client()
        {
            var c = new HttpClient(new PublicCatalogHandler(new HttpClientHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate }))
            {
                Timeout = TimeSpan.FromSeconds(50),
                MaxResponseContentBufferSize = 24 * 1024 * 1024
            };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("YueShiTing/1.29.0 (https://github.com/elio830/YueShiTing)");
            c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("zh-CN,zh;q=0.9");
            return c;
        }

        internal static string CacheDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "资料缓存");
        static readonly SemaphoreSlim wikiSlots=new SemaphoreSlim(2);
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string,long> wikiResume=new System.Collections.Concurrent.ConcurrentDictionary<string,long>();
        static bool WikiRequest(string u)=>Is(u,@"^https://(?:[a-z-]+\.wikipedia\.org|(?:www|query)\.wikidata\.org)/");
        static async Task<byte[]> Bytes(string u, CancellationToken t, string post = null, int seconds = 10, int limit = 2400000)
        {
            var report=searchReport.Value;
            try {var result=await CatalogBytes(u,t,post,seconds,limit).ConfigureAwait(false);report?.Record(u,true);return result;}
            catch(Exception ex) {report?.Failure(u,ex);throw;}
        }
        static async Task<byte[]> CatalogBytes(string u,CancellationToken t,string post,int seconds,int limit)
        {
            if(!WikiRequest(u))return await ReadWithRetry(u,t,post,seconds,limit).ConfigureAwait(false);
            await wikiSlots.WaitAsync(t).ConfigureAwait(false);
            try{ if(wikiResume.TryGetValue(new Uri(u).Host,out var until) && until>DateTime.UtcNow.Ticks)throw new AccessRestrictedException();
                return await ReadWithRetry(u,t,post,seconds,limit).ConfigureAwait(false); } finally{wikiSlots.Release();}
        }
        static async Task<byte[]> ReadWithRetry(string u,CancellationToken t,string post,int seconds,int limit)
        {
            // A busy public catalog can time out while another source has already returned.
            bool retry = post == null && (u.StartsWith("https://neodb.social/api/", StringComparison.Ordinal) || Is(u, @"^https://(?:musicbrainz\.org|critiquebrainz\.org|en\.wikipedia\.org|www\.wikidata\.org|pitchfork\.com|www\.kirkusreviews\.com)/"));
            try { return await ReadResponse(u,t,post,seconds,limit).ConfigureAwait(false); }
            catch (OperationCanceledException) when (retry && !t.IsCancellationRequested) { }
            catch (TemporaryGatewayException) when (retry) { }
            catch (MusicBusyException busy) when(retry) {
                await Task.Delay(busy.Wait,t).ConfigureAwait(false);
                return await ReadResponse(u,t,post,seconds+4,limit).ConfigureAwait(false);
            }
            await Task.Delay(1400,t).ConfigureAwait(false);
            return await ReadResponse(u,t,post,seconds+4,limit).ConfigureAwait(false);
        }

        sealed class TemporaryGatewayException : IOException { }
        internal sealed class AccessRestrictedException : IOException { }
        sealed class MissingPageException : HttpRequestException { }

        static async Task<byte[]> ReadResponse(string u, CancellationToken t, string post, int seconds, int limit)
        {
            using (var limitTime = CancellationTokenSource.CreateLinkedTokenSource(t))
            {
                limitTime.CancelAfter(TimeSpan.FromSeconds(seconds));
                using (var req = new HttpRequestMessage(post == null ? HttpMethod.Get : HttpMethod.Post, u))
                {
                    if(BookImage(u)!=null && new Uri(u).AbsolutePath.StartsWith("/view/subject/"))
                        req.Headers.Referrer=new Uri("https://book.douban.com/");
                    if (post != null)
                        req.Content = new StringContent(post, Encoding.UTF8, "application/json");
                    using (var r = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limitTime.Token).ConfigureAwait(false))
                    {
                        var location = r.Headers.Location;
                        if((int)r.StatusCode==429 && WikiRequest(u)){
                            var when=r.Headers.RetryAfter?.Date?.UtcDateTime ?? DateTime.UtcNow.Add(r.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(15));
                            wikiResume.AddOrUpdate(new Uri(u).Host,when.Ticks,(_,old)=>Math.Max(old,when.Ticks));
                        }
                        if ((int)r.StatusCode==503 && req.RequestUri.Host=="musicbrainz.org" && r.Headers.RetryAfter!=null)
                        {
                            var delay=r.Headers.RetryAfter.Delta ?? (r.Headers.RetryAfter.Date.Value-DateTimeOffset.UtcNow);
                            if(delay.TotalSeconds<=5) throw new MusicBusyException(delay);
                        }
                        if ((int)r.StatusCode==404) throw new MissingPageException();
                        if (r.Headers.Contains("x-amzn-waf-action") && (int)r.StatusCode==202)throw new AccessRestrictedException();
                        if ((int)r.StatusCode == 401 || (int)r.StatusCode == 403 || (int)r.StatusCode == 429 ||
                            ((int)r.StatusCode / 100 == 3 && location != null && location.IsAbsoluteUri && location.Host == "sec.douban.com"))
                            throw new AccessRestrictedException();
                        if (r.Headers.RetryAfter==null && ((int)r.StatusCode==502 || (int)r.StatusCode==503 || (int)r.StatusCode==504))
                            throw new TemporaryGatewayException();
                        r.EnsureSuccessStatusCode();
                        Data.Check(!(r.Content.Headers.ContentLength > limit), "来源响应过大");
                        using (var s = await r.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var m = new MemoryStream())
                        {
                            var buf = new byte[32768];
                            int n;
                            while ((n = await s.ReadAsync(buf, 0, buf.Length, limitTime.Token).ConfigureAwait(false)) > 0)
                            {
                                Data.Check(m.Length + n <= limit, "来源响应过大");
                                m.Write(buf, 0, n);
                            }

                            return m.ToArray();
                        }
                    }
                }
            }
        }

        static async Task<Json> Get(string url, CancellationToken t, string payload = null)
        {
            var b = await Bytes(url, t, payload).ConfigureAwait(false);
            return Parse(Encoding.UTF8.GetString(b));
        }

        internal static Json Parse(string s)
        {
            return new JavaScriptSerializer
            {
                MaxJsonLength = 3000000
            }.Deserialize<Json>(s);
        }

        static object Val(Json d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) ? v : null;
        }

        static string S(Json d, string k)
        {
            return Convert.ToString(Val(d, k), CultureInfo.InvariantCulture) ?? "";
        }

        static Json Obj(Json d, string k)
        {
            return Val(d, k) as Json;
        }

        static IEnumerable<object> Arr(Json d, string k)
        {
            var a = Val(d, k) as System.Collections.IList;
            return a == null ? Enumerable.Empty<object>() : a.Cast<object>();
        }

        static IEnumerable<Json> Rows(Json d, string k = "data")
        {
            return Arr(d, k).OfType<Json>();
        }

        static string First(params string[] ss)
        {
            return ss.FirstOrDefault(Data.Filled) ?? "";
        }

        static decimal? Num(string s)
        {
            decimal n;
            return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out n) ? (decimal? )n : null;
        }

        static bool Is(string s, string pattern)
        {
            return s != null && Regex.IsMatch(s, pattern, RegexOptions.CultureInvariant);
        }

        static string G(string text, string pat)
        {
            return Regex.Match(text ?? "", pat, RegexOptions.Singleline | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(450)).Groups[1].Value;
        }

        static string Plain(string s)
        {
            return Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(s ?? "", "<[^<>]{1,1024}>", " ")), @"\s+", " ").Trim();
        }

        static string Excerpt(string s, int limit = 110)
        {
            s = Plain(s);
            return s.Length > limit ? s.Substring(0, limit) + "…" : s;
        }

        internal static bool ValidKey(string k, string kind)
        {
            return NeoKey(k, kind) || Data.Kinds.Contains(kind) && (Is(k, @"^/bgm/[1-9]\d{0,9}$") ||
                Is(k, @"^/douban/" + SiteHost(kind) + @"/[1-9]\d{0,11}$") || Is(k, @"^/local/[0-9a-f]{64}$") ||
                kind == "音乐" && Is(k, @"^/(?:song|apple)/[1-9]\d{0,12}$") ||
                kind == "影视" && Is(k, @"^/imdb/tt\d{6,12}$") || kind=="书籍" && Is(k,@"^(?:/edition/OL[1-9]\d{0,12}M|/ebook/[1-9]\d{0,12}|/ol/OL[1-9]\d*W|/wd/Q[1-9]\d{0,12})$"));
        }

        internal static bool NeoKey(string k, string kind)
        {
            string section = kind == "书籍" ? "book" : kind == "音乐" ? "album" : kind == "影视" ? "(?:movie|tv(?:/season)?)" : "(?!)";
            return Is(k, "^/" + section + "/[a-zA-Z0-9]{15,32}$");
        }

        static string SiteHost(string kind)
        {
            return kind == "音乐" ? "music" : kind == "书籍" ? "book" : "movie";
        }

        static string Person(Json d, string k)
        {
            return string.Join("、", Arr(d, k).OfType<string>().Take(2));
        }

        internal static MatchItem FromNeo(Json d)
        {
            var type = S(d, "type");
            var kind = type == "Edition" ? "书籍" : type == "Album" ? "音乐" : new[]
            {
                "TVSeason",
                "TVShow",
                "Movie"
            }.Contains(type) ? "影视" : null;
            var key = S(d, "url").TrimEnd('/');
            if (kind == null || !NeoKey(key, kind))
                return null;
            var m = new MatchItem
            {
                Key = key,
                SourceDay = Data.Today,
                Kind = kind,
                Name = First(S(d, "display_title"), S(d, "title")),
                Original = First(S(d, "orig_title"), Rows(d, "localized_title").Where(i => S(i, "lang") == "en").Select(i => S(i, "text")).FirstOrDefault()),
                Form = type == "Album" ? MusicForm(d) : type == "Edition" ? "书籍" : type == "Movie" ? "电影" : "剧集 / 动画",
                Who = First(Person(d, "director"), Person(d, "author"), Person(d, "artist")),
                Year = G(First(S(d, "year"), S(d, "pub_year"), S(d, "release_date"), S(d, "first_air_date")), @"^([12]\d{3})"),
                Pic = S(d, "cover_image_url")
            };
            var genres=Arr(d,"genre").OfType<string>().ToArray();
            if (kind=="书籍") { m.Form=WorkTypes.BookGenre(genres) ?? m.Form; m.Publisher=First(S(d,"pub_house"),Person(d,"publisher")); m.Translator=Person(d,"translator"); }
            if (kind=="影视" && genres.Any(g=>Is(g,@"(?i)^(Animation|动画|動漫|动漫)$"))) m.Form="动画";
            else if (kind=="影视" && genres.Any(g=>Is(g,@"(?i)^(Documentary|纪录片|紀錄片)$"))) m.Form="纪录片";
            if (kind != "音乐")
            {
                var zh = Rows(d, "localized_title").Where(a => Is(S(a, "lang"), @"(?i)^zh(?:[-_].*)?$") && ChineseTitles.Chinese(S(a, "text"))).OrderBy(a => Is(S(a, "lang"), @"(?i)hans|[-_]cn$") ? 0 : S(a, "lang") == "zh" ? 1 : 2).FirstOrDefault();
                m.ChineseName = S(zh, "text");
            }

            m.Aliases = Rows(d, "localized_title").Select(a => S(a, "text")).Where(Data.Filled).Distinct().Take(75).ToArray();
            if(kind=="书籍" && Is(S(d,"parent_uuid"),"^[A-Za-z0-9]{15,32}$"))m.NeoWork=S(d,"parent_uuid");
            m.Isbn = Regex.Replace(S(d, "isbn"), @"[-\s]", "");
            m.CommunityVotes = Count(S(d, "rating_count"));
            m.Community = Num(S(d, "rating_count")) > 0 ? Num(S(d, "rating")) : null;
            foreach (var x in Rows(d, "external_resources"))
            {
                var u = S(x, "url");
                if (!Data.Filled(m.Wikidata))
                    m.Wikidata = G(u, @"^https://www\.wikidata\.org/wiki/(Q[1-9]\d*)/?$");
                if (kind=="音乐" && !Data.Filled(m.MusicGroup) &&
                    Guid.TryParseExact(G(u,@"^https://musicbrainz[.]org/release-group/([a-fA-F0-9-]{36})/?$"),"D",out var groupId))
                    m.MusicGroup=groupId.ToString("D");
                if (!Data.Filled(m.Discogs))
                    m.Discogs = G(u, @"^https://(?:www\.)?discogs\.com/master/(\d+)(?:-[^/?#]+)?/?$");
                if (!Data.Filled(m.Goodreads))
                    m.Goodreads = G(u, @"^https://(?:www\.)?goodreads\.com/book/show/(\d+)(?:[-.][^/?#]+)?/?$");
                if (!Data.Filled(m.Ol))
                    m.Ol = G(u, @"^https://openlibrary\.org/(?:books|works)/(OL\d+[MW])(?:/[^?#]*)?$");
                if (!Data.Filled(m.Douban))
                    m.Douban = DbPage(m, u);
                if (kind == "音乐" && !Data.Filled(m.Rym))
                    m.Rym = RymPage(u);
                if (!Data.Filled(m.Bgm))
                    m.Bgm = G(u, @"^https://(?:bgm\.tv|bangumi\.tv)/subject/([1-9]\d{0,9})/?$");
                if (!Data.Filled(m.Imdb))
                    m.Imdb = G(u, @"^https://(?:www\.)?imdb\.com/title/(tt\d{6,12})/?$");
            }

            return Data.Filled(m.Name) ? m : null;
        }

        static string Norm(string s)
        {
            return Regex.Replace((s ?? "").Normalize(NormalizationForm.FormKC).ToLowerInvariant(), @"[\s\p{P}]", "");
        }

        internal static bool Exact(MatchItem m, string q)
        {
            return Titles(m).Any(v => Norm(v) == Norm(q));
        }

        internal static MatchItem Auto(List<MatchItem> ms, string q, string who)
        {
            string year = null;
            if (!ms.Any(m => Exact(m, q)))
                q = QueryTitle(q, out year);
            var exact = ms.Where(m => QueryExact(m, q) && (year == null || m.Year == year)).ToList();
            if (year != null && ms.Any(m => QueryExact(m, q) && !Data.Filled(m.Year)))
                return null;
            if (Data.Filled(who))
                exact = exact.Where(m => Data.Filled(m.Who) && Norm(m.Who).Contains(Norm(who))).ToList();
            var linked=exact.Where(m=>!DirectoryOnly(m)).ToList();
            if(linked.Count>0) exact=linked;
            return exact.Count == 1 && !DirectoryOnly(exact[0]) && !exact[0].Key.StartsWith("/bgm/") ? exact[0] : null;
        }



        static async Task EnrichYear(MatchItem m, CancellationToken t)
        {
            try
            {
                var v = await Detail(m, t).ConfigureAwait(false);
                m.Year = v.Year;
            }
            catch
            {
                t.ThrowIfCancellationRequested();
            }
        }

        internal static async Task<List<MatchItem>> Search(string q, string kind, CancellationToken t, Action<List<MatchItem>> firstOnline = null, SearchReport report = null)
        {
            if(PublicOptions.Offline)return LocalSearch(q,kind);
            var previousReport=searchReport.Value;searchReport.Value=report ?? previousReport;
            try { return await SearchRequest(q,kind,t,firstOnline).ConfigureAwait(false); }
            finally {searchReport.Value=previousReport;}
        }

        static async Task<List<MatchItem>> SearchRequest(string q, string kind, CancellationToken t, Action<List<MatchItem>> firstOnline)
        {
            q = LookupTitle(q);
            Data.Check(q.Length > 0 && q.Length <= 200, "作品名请输入 1–200 个字符。");
            if((kind==null || kind=="书籍") && QueryIsbn(q) is string isbn)
            {
                var books=Within(14,t,ct=>IsbnLookup(isbn,ct));
                var community=Within(7,t,ct=>NeoMatches(isbn,"书籍",ct));
                var exact=(await Task.WhenAll(books,community).ConfigureAwait(false)).SelectMany(g=>g).Where(x=>EditionIsbn(x.Isbn)==isbn).ToList();
                if(exact.Count>0){ RememberSearch(isbn,"书籍",null,exact); return exact; }
                q=isbn; kind="书籍";
            }
            string year;
            var baseName = QueryTitle(q, out year);
            if (year != null && !q.EndsWith(")") && !q.EndsWith("）"))
            {
                // A year can be part of the official title, e.g. Blade Runner 2049.
                var literal = await SearchCore(q, kind, null, t, firstOnline).ConfigureAwait(false);
                if (literal.Any(m => Exact(m, q)))
                    return literal;
            }

            return await SearchCore(baseName, kind, year, t, firstOnline).ConfigureAwait(false);
        }

        internal static bool SameResult(MatchItem a,MatchItem b)
        {
            if (a==null || b==null || a.Kind!=b.Kind || !Data.Filled(a.Key) || !Data.Filled(b.Key)) return false;
            if (a.Kind=="音乐" && Data.Filled(a.MusicGroup) && Data.Filled(b.MusicGroup))return a.MusicGroup==b.MusicGroup;
            if (a.Kind=="书籍" && (a.Key?.StartsWith("/wd/")==true || a.Key?.StartsWith("/ol/")==true) !=
                (b.Key?.StartsWith("/wd/")==true || b.Key?.StartsWith("/ol/")==true))return false;
            var forms=new[]{WorkTypes.FromMatch(a),WorkTypes.FromMatch(b)};
            if (WorkTypes.ConflictingForms(a.Kind,forms[0],forms[1])) return false;
            if (a.Kind=="书籍" && DoubanBook(a) && DoubanBook(b))return DbPage(a,a.Douban)==DbPage(b,b.Douban);
            if (a.Key==b.Key) return true;
            if (a.Key.StartsWith("/edition/") && b.Key.StartsWith("/edition/"))return false;
            if (forms.Contains(WorkTypes.Musical) || a.Kind=="音乐" && forms.All(Data.Filled) && forms[0]!=forms[1]) return false;
            var ids=new[]{new[]{a.Imdb,b.Imdb},new[]{a.Douban,b.Douban},new[]{a.Bgm,b.Bgm},new[]{a.Anilist,b.Anilist},
                new[]{a.Isbn,b.Isbn},new[]{a.Ol,b.Ol},new[]{a.Wikidata,b.Wikidata},new[]{a.Rym,b.Rym},new[]{a.Discogs,b.Discogs}};
            var sameIdentifier=ids.Any(pair=>Data.Filled(pair[0]) && pair[0]==pair[1]);
            if(a.Kind=="书籍" && !a.Key.StartsWith("/ol/") && !a.Key.StartsWith("/wd/") && !b.Key.StartsWith("/ol/") && !b.Key.StartsWith("/wd/") &&
                !a.Key.StartsWith("/local/") && !b.Key.StartsWith("/local/"))
            {
                // Reprints with different covers can share one ISBN.
                return Data.Filled(a.Isbn) && a.Isbn==b.Isbn || EditionIsbn(a.Isbn) is string isbn && isbn==EditionIsbn(b.Isbn);
            }
            if(ids.Any(pair=>pair.All(Data.Filled) && pair[0]!=pair[1])) return false;
            if(sameIdentifier) return true;
            if(!(a.Key?.StartsWith("/local/")==true || b.Key?.StartsWith("/local/")==true) || !Data.Filled(a.Year) || a.Year!=b.Year ||
                !CreatorKeys(a.Who).Where(Data.Filled).Intersect(CreatorKeys(b.Who)).Any()) return false;
            return Titles(a).Select(SearchKey).Intersect(Titles(b).Select(SearchKey)).Any();
        }

        static async Task<List<MatchItem>> SearchCore(string q, string kind, string year, CancellationToken t, Action<List<MatchItem>> firstOnline=null)
        {
            var list = new List<MatchItem>();
            var query = new SearchText(q);
            if(query.Key.Length==0)return list;
            var people=new List<CreatorHit>();
            int Rank(MatchItem m) => QueryRankWithPeople(query,m,people);
            int MusicSupport(MatchItem m) => kind=="音乐" && QueryExact(m,q) && Data.Filled(m.Who)
                ? m.CommunityVotes.GetValueOrDefault() : 0;
            var lookups=new List<Task<List<MatchItem>>>();
            if(PublicOptions.Enabled("www.wikidata.org"))lookups.Add(Within(14,t,ct=>PublicWorks(q,kind,ct)));
            if((kind==null||kind=="书籍")&&PublicOptions.Enabled("openlibrary.org"))lookups.Add(OpenBooks(q,t));
            if((kind==null||kind=="音乐")&&PublicOptions.Enabled("musicbrainz.org"))lookups.Add(Within(12,t,ct=>MusicMatches(q,ct)));
            var types = kind == "书籍" ? new[]{1} : kind == "音乐" ? new[]{3} : kind == "影视" ? new[]{2,6} : new[]{1,2,3,6};
            var payload = new JavaScriptSerializer().Serialize(new { keyword=q, filter=new { type=types, nsfw=false } });
            Task<List<MatchItem>> neoSearch=null;
            if(PublicOptions.Enabled("neodb.social")){
                neoSearch=Within(16,t,ct=>NeoMatches(q,kind,ct,10));
                lookups.Add(neoSearch);
            }
            if(PublicOptions.Enabled("api.bgm.tv"))lookups.Add(BangumiMatches());
            var subjectIndex=new Dictionary<string,int>();
            foreach (var m in await Task.Run(()=>LocalSearch(q,kind,year),t).ConfigureAwait(false)) Merge(m);
            bool expanded=false;
            var isbnSearch=kind=="书籍" && QueryIsbn(q)!=null;

            Task<List<MatchItem>> editions=null;
            string family=null;
            while (lookups.Count>0)
            {
                var done=await Task.WhenAny(lookups).ConfigureAwait(false);
                lookups.Remove(done);
                var found=await done.ConfigureAwait(false);
                t.ThrowIfCancellationRequested();
                if(!isbnSearch && editions==null && (kind==null || kind=="书籍") &&
                    PublicOptions.Enabled("neodb.social") && (done==neoSearch || expanded) &&
                    FamilySeed(found,q) is MatchItem seed){
                    var copy=Data.Copy(seed);
                    family=copy.NeoWork;
                    editions=BookFamily(copy,t);
                    lookups.Add(editions);
                }
                foreach(var m in found) Merge(m);
                if(lookups.Count==0 && !expanded && !isbnSearch && !list.Any(m=>QueryExact(m,q) && Evidence(m)>0)){
                    expanded=true;
                    if(PublicOptions.Enabled("neodb.social") || kind=="音乐" && PublicOptions.Enabled("musicbrainz.org")){
                        lookups.Add(RecallOnline(q,kind,list.ToList(),t));
                        if(PublicOptions.Enabled("neodb.social") && PublicOptions.Enabled("www.wikidata.org") && !list.Any(m=>Rank(m)>=4))
                            lookups.Add(Within(9,t,ct=>TranslatedWorks(q,kind,ct)));
                    }
                    lookups.Add(ExpandPeople());
                }
                if (firstOnline!=null && lookups.Count>0 && found.Any(m=>Rank(m)>0))
                {
                    firstOnline(list.Where(m=>Rank(m)>0).OrderByDescending(m=>year!=null && m.Year==year)
                        .ThenByDescending(MusicSupport).ThenByDescending(m=>kind=="音乐" && QueryExact(m,q) && Data.Filled(m.MusicGroup)).ThenByDescending(Rank).ThenByDescending(Evidence).Take(20).Select(m=>Data.Copy(m)).ToList());
                }
            }
            async Task<List<MatchItem>> ExpandPeople()
            {
                people=await QueryPeople(q,kind,list.ToList(),t).ConfigureAwait(false);
                foreach(var h in people)RememberCredits(h,new List<Pick>(),identityOnly:true);
                return new List<MatchItem>();
            }
            async Task<List<MatchItem>> BangumiMatches()
            {
                var rows=new List<MatchItem>();
                try
                {
                    var bg = Parse(Encoding.UTF8.GetString(await Bytes(BgmApi + "/v0/search/subjects?limit=8", t, payload,4).ConfigureAwait(false)));
                    foreach (var d in Rows(bg))
                    {
                        var id = S(d,"id");
                        var ty = S(d,"type");
                        if (!Is(id,@"^[1-9]\d{0,9}$") || !types.Any(n=>n.ToString()==ty)) continue;
                        var m=new MatchItem { Key="/bgm/"+id, Bgm=id, Name=First(S(d,"name_cn"),S(d,"name")), Original=S(d,"name"),
                            ChineseName=ty=="3"?null:S(d,"name_cn"), Kind=ty=="1"?"书籍":ty=="3"?"音乐":"影视",
                            Form=ty=="2"?"动画":ty=="6"?"影视":ty=="1"?"书籍":"音乐", Year=G(S(d,"date"),@"^(\d{4})"), Pic=S(Obj(d,"images"),"common") };
                        if (Rank(m)>0) rows.Add(m);
                    }
                }
                catch { t.ThrowIfCancellationRequested(); }
                return rows;
            }
            void Merge(MatchItem m)
            {
                var subject=DoubanBook(m)?DbPage(m,m.Douban):null;
                int idx;
                if(subject==null || !subjectIndex.TryGetValue(subject,out idx))
                    idx=list.FindIndex(old=>SameResult(old,m));
                if(subject!=null)subjectIndex[subject]=idx<0?list.Count:idx;
                if (idx<0)
                {
                    if(subject!=null && m.Key.StartsWith("/douban/"))m.Pic=BookImage(m.Pic);
                    list.Add(m); return;
                }
                var prior=list[idx];
                bool book=DoubanBook(m) || DoubanBook(prior);
                if (book ? DoubanBook(m) && (!DoubanBook(prior) || m.Key.StartsWith("/douban/") &&
                    (!prior.Key.StartsWith("/douban/") || Data.Filled(m.BookWork) || Data.Filled(m.Publisher))) :
                    !NeoKey(prior.Key,prior.Kind) && NeoKey(m.Key,m.Kind) || prior.Key.StartsWith("/local/") && !m.Key.StartsWith("/local/"))
                { list[idx]=m; m=prior; prior=list[idx]; }
                prior.Who=First(prior.Who,m.Who);prior.Year=First(prior.Year,m.Year);
                prior.Imdb=First(prior.Imdb,m.Imdb); prior.Douban=First(prior.Douban,m.Douban);
                prior.Bgm=First(prior.Bgm,m.Bgm); prior.Anilist=First(prior.Anilist,m.Anilist);
                prior.Ol=First(prior.Ol,m.Ol); prior.Wikidata=First(prior.Wikidata,m.Wikidata);
                prior.Rym=First(prior.Rym,m.Rym); prior.Discogs=First(prior.Discogs,m.Discogs);
                prior.MusicGroup=First(prior.MusicGroup,m.MusicGroup);
                var aliases=Titles(prior).Concat(Titles(m)).Where(Data.Filled).Distinct().Take(100).ToArray();
                prior.Aliases=aliases; prior.ChineseName=First(prior.ChineseName,m.ChineseName);
                if(book || prior.Kind=="书籍" && prior.Key==m.Key) MergeBook(prior,m);
                else if(!AllowedCover(prior.Pic)) prior.Pic=m.Pic;
            }
            var same = list.Where(m => QueryExact(m, q)).ToList();
            t.ThrowIfCancellationRequested();
            RememberSearch(q, kind, year, list.Where(m=>Rank(m)>0).OrderByDescending(Rank)
                .ThenByDescending(Evidence));
            if (same.Count > 1 || year != null)
                await Task.WhenAll(same.Where(m => m.Kind == "影视" && !Data.Filled(m.Year)).Take(5).Select(m => EnrichYear(m, t))).ConfigureAwait(false);
            var queryKey = query.Key;
            var singles = list.Where(m => m.Form == "单曲" && NeoKey(m.Key,"音乐")).ToList();
            var regional = list.FirstOrDefault(m=>m.Storefront=="tw" && Exact(m,q));
            bool knownAlbum = list.Any(m=>m.Form=="音乐专辑" && (NeoKey(m.Key,"音乐") || m.Key.StartsWith("/local/")) && Exact(m,q));
            bool HasConfirmedAlternative(MatchItem m) => m.Form=="单曲" && m.Key.StartsWith("/local/") && Data.Filled(m.CollectionName) &&
                singles.Any(n=>Exact(n,m.Name) && PerformerMatches(n.Who,m.Who) && (year==null || year==n.Year));
            bool Related(MatchItem m) => family!=null && m.Kind=="书籍" && m.NeoWork==family;
            var relevant = list.Where(m=>(Rank(m)>0 || Related(m)) && (!isbnSearch || EditionIsbn(m.Isbn)==q)).ToList();
            var top = relevant.OrderByDescending(m => year != null && m.Year == year && Exact(m, q))
                .ThenByDescending(m => m.Form == "单曲" && !HasConfirmedAlternative(m) &&
                    (SearchKey(m.Name+m.Who)==queryKey || SearchKey(m.Who+m.Name)==queryKey ||
                    m==regional && !knownAlbum && Data.Filled(m.CollectionName)))
                .ThenByDescending(m => !HasConfirmedAlternative(m))
                .ThenByDescending(m => QueryExact(m, q))
                .ThenByDescending(MusicSupport)
                .ThenByDescending(m => kind=="音乐" && WorkTypes.FromMatch(m)=="专辑" && Data.Filled(m.MusicGroup))
                .ThenByDescending(Rank)
                .ThenByDescending(Evidence).ThenByDescending(m=>m.CommunityVotes.GetValueOrDefault())
                .ThenByDescending(m=>ChineseTitles.Chinese(q) && ChineseTitles.Chinese(m.Name)).Take(30).ToList();
            return top.Concat(relevant.Where(EditionCandidate)).Distinct().ToList();
        }

        static int? Count(string v)
        {
            int n;
            return int.TryParse(v, out n) && n > 0 ? (int? )n : null;
        }

        static void Rate(Snapshot s, string site, string url, decimal? value, string day = null, int? votes = null, int scale = 10)
        {
            if (value.HasValue && value >= 0 && value <= scale)
                s.Scores.Add(new Rating { Site = site, Url = url, Value = value.Value, Scale = scale, Votes = votes, Date = day ?? Data.Today });
        }

        static void Review(Snapshot s, string site, string url, string kind, string author, string title, string body)
        {
            var txt = Excerpt(body, kind == "长评" ? 240 : 140);
            if (!Data.Link(url) || !Data.Filled(txt) || s.Reviews.Any(x => x.Site == site && !x.LinkOnly && (x.Text == txt || (kind == "长评" && x.Url == url))) || s.Reviews.Count(x => !x.LinkOnly && x.Site == site && x.Kind == kind) >= 2)
                return;
            s.Reviews.RemoveAll(x => x.LinkOnly && x.Site == site && x.Url == url);
            s.Reviews.Add(new Clip { Site = site, Url = url, Kind = kind, Author = Plain(author), Title = Plain(title), Text = txt });
        }

        internal static void NeoPosts(Snapshot s, Json j)
        {
            foreach (var p in Rows(j).OrderByDescending(post => Num(S(post, "favourites_count")) ?? 0))
            {
                if (S(p, "visibility") != "public" || Val(p, "sensitive") as bool? == true || Data.Filled(S(p, "spoiler_text")))
                    continue;
                var ac = Obj(p, "account");
                foreach (var r in Rows(Obj(p, "ext_neodb"), "relatedWith"))
                {
                    var ty = S(r, "type");
                    if ((ty != "Review" && ty != "Comment") || S(r, "withRegardTo").TrimEnd('/') != s.Item.Page)
                        continue;
                    Review(s, "NeoDB", First(S(r, "href"), S(p, "url")), ty == "Review" ? "长评" : "短评", First(S(ac, "display_name"), S(ac, "username")), S(r, "name"), S(r, "content"));
                }
            }
        }



        static readonly SemaphoreSlim imdbLock = new SemaphoreSlim(1, 1);
        static async Task Imdb(Snapshot s, CancellationToken t)
        {
            var a = await ImdbMany(new[] { s.Item.Imdb }, t).ConfigureAwait(false);
            s.Scores.AddRange(a.Values);
        }

        internal static async Task<Dictionary<string, Rating>> ImdbMany(IEnumerable<string> ids, CancellationToken t)
        {
            var wanted = new HashSet<string>(ids.Where(v => Is(v, @"^tt\d{6,12}$")));
            var found = new Dictionary<string, Rating>();
            if (wanted.Count == 0)
                return found;
            await imdbLock.WaitAsync(t).ConfigureAwait(false);
            try
            {
                var file = Path.Combine(CacheDir, "imdb-ratings.tsv.gz");
                // Only read an existing local ratings snapshot. No download is configured.
                if(!File.Exists(file))return found;
                await Task.Run(() =>
                {
                    using (var f = File.OpenRead(file))
                    using (var gz = new GZipStream(f, CompressionMode.Decompress))
                    using (var rd = new StreamReader(gz))
                    {
                        string row;
                        int n = 0;
                        var day = File.GetLastWriteTime(file).ToString("yyyy-MM-dd");
                        while (wanted.Count > 0 && (row = rd.ReadLine()) != null)
                        {
                            if ((++n % 2048) == 0)
                                t.ThrowIfCancellationRequested();
                            int split = row.IndexOf('\t');
                            if (split < 0)
                                continue;
                            var id = row.Substring(0, split);
                            if (!wanted.Remove(id))
                                continue;
                            var cols = row.Split('\t');
                            decimal? value = cols.Length == 3 ? Num(cols[1]) : null;
                            if (value >= 0 && value <= 10)
                                found[id] = new Rating
                                {
                                    Site = "IMDb",
                                    Url = "https://www.imdb.com/title/" + id + "/",
                                    Value = value.Value,
                                    Scale = 10,
                                    Date = day,
                                    Votes = Count(cols[2])
                                };
                        }
                    }
                }, t).ConfigureAwait(false);
            }
            finally
            {
                imdbLock.Release();
            }

            return found;
        }

        static async Task<Json> CheckedBgm(string id, string kind, CancellationToken t)
        {
            var j = await Get(BgmApi + "/v0/subjects/" + id, t).ConfigureAwait(false);
            var ty = S(j, "type");
            Data.Check(S(j, "id") == id && (kind == "书籍" ? ty == "1" : kind == "音乐" ? ty == "3" : ty == "2" || ty == "6"), "关联条目不符");
            return j;
        }





        static async Task<MatchItem> Detail(MatchItem m, CancellationToken t)
        {
            if (!NeoKey(m.Key, m.Kind))
                return m;
            var v = FromNeo(await Get(Neo + "/api" + m.Key, t).ConfigureAwait(false));
            Data.Check(v != null && v.Key == m.Key && v.Kind == m.Kind, "平台返回了不一致的条目");
            if(DoubanBook(m))
            {
                if(!SameBookEdition(m,v))return m;
                var selected=Data.Copy(m);
                MergeBook(selected,v);
                selected.Community=v.Community; selected.CommunityVotes=v.CommunityVotes;
                selected.SourceDay=v.SourceDay;
                return selected;
            }
            if (WorkTypes.FromMatch(v)=="专辑" && WorkTypes.FromMatch(m)=="专辑")
            {
                PreserveAlbumNames(v,m);v.MusicGroup=m.MusicGroup;
                // Older snapshots sometimes only kept the translated credit.
                if (NeedsAlbumCredit(v))
                {
                    try {
                        var candidates=await NeoMatches(EnglishTitle(v),"音乐",t).ConfigureAwait(false);
                        PreserveAlbumNames(v,candidates.FirstOrDefault(x=>x.Key==v.Key));
                    } catch { t.ThrowIfCancellationRequested(); }
                }
            }
            v.Douban = First(DbPage(m,m.Douban), v.Douban);
            if (v.Form==m.Form) v.Rym = First(v.Rym, m.Rym);
            v.Anilist = First(v.Anilist,m.Anilist);
            v.Wikidata = First(v.Wikidata, m.Wikidata);
            v.Imdb = First(v.Imdb, m.Imdb);
            v.Discogs = First(v.Discogs, m.Discogs);
            v.Year = First(v.Year, m.Year);
            return v;
        }

        internal static void DoubanPage(Snapshot s, string h)
        {
            var m = s.Item;
            if (Is(G(h, @"<title[^>]*>(.*?)</title>"), "登录跳转|访问验证|安全验证|访问受限"))
                throw new AccessRestrictedException();
            CheckDbIdentity(s, h);
            var score = Num(G(h, @"property=[""']v:average[""'][^>]*>\s*([\d.]+)"));
            var votes = Count(G(h, @"property=[""']v:votes[""'][^>]*>\s*(\d+)"));
            foreach (var ld in Structured(h).Where(x => new[] { "Book", "Movie", "TVSeries", "TVSeason", "MusicAlbum" }.Contains(S(x, "@type"))))
            {
                var r = Obj(ld, "aggregateRating");
                if (r == null || Data.Filled(S(r, "bestRating")) && Num(S(r, "bestRating")) != 10)
                    continue;
                score = score ?? Num(S(r, "ratingValue"));
                votes = votes ?? Count(First(S(r, "ratingCount"), S(r, "reviewCount")));
            }

            if (score > 0)
                Rate(s, "豆瓣", m.Douban, score, null, votes);
            var blocks = Regex.Split(h, @"<(?:li|div)\s+class=[""']comment-item[""']", RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(550));
            foreach (var b in blocks.Skip(1).Take(6))
            {
                var part = b.Substring(0, Math.Min(b.Length, 8000));
                var cid = G(part, @"data-cid=[""'](\d+)");
                var author = G(part, @"class=[""']comment-info[""'][^>]*>\s*<a[^>]+>(.*?)</a>");
                var txt = G(part, @"<span class=[""']short[""'][^>]*>(.*?)</span>");
                if (cid != "")
                    Review(s, "豆瓣", m.Douban + "?comment_id=" + cid, "短评", author, "", txt);
            }

            DoubanLong(s, h);
            Data.Check(s.Scores.Count > 0 || s.Reviews.Count > 0 || DbPage(m, Meta(h, "og:url")) != null, "豆瓣暂未公开此页");
        }

        internal static async Task<Snapshot> Collect(MatchItem picked, CancellationToken t, Action<Snapshot> progress = null)
        {
            picked=Data.Copy(picked);
            picked.Validate(picked.Kind);
            var result = new Snapshot
            {
                Item = picked,
                Date = Data.Today,
                SourcesVersion = WorkTypes.FromMatch(picked)=="专辑" ? AlbumCheckVersion : PublicSourcesVersion
            };
            var issues = new List<string>();
            var m = picked;
            if (m.Key.StartsWith("/local/") && WorkTypes.FromMatch(m) == "专辑" && !Data.Filled(m.Year) && Data.Filled(m.Who))
            {
                var years = KnownAlbumYears(m);
                if (years.Length > 1)
                {
                    result.Status = "榜单没有标明这个同名专辑的发行年；请先点「换个版本」";
                    progress?.Invoke(Data.Copy(result));
                    return result;
                }
                try
                {
                    var year = years.Length == 1 ? years[0] : await UnlistedAlbumYear(m, t).ConfigureAwait(false);
                    if (Data.Filled(year))
                    {
                        m = Data.Copy(m);
                        m.Year = year;
                        result.Item = m;
                    }
                    else issues.Add("未核实原版发行年");
                }
                catch (AccessRestrictedException) { issues.Add("发行目录访问受限"); }
                catch { t.ThrowIfCancellationRequested(); issues.Add("发行目录暂不可用"); }
            }
            bool neo = NeoKey(picked.Key, picked.Kind);
            if (neo)
            {
                try
                {
                    if(PublicOptions.Enabled("neodb.social"))m = await Detail(picked, t).ConfigureAwait(false);
                    result.Item = m;
                }
                catch
                {
                    t.ThrowIfCancellationRequested();
                    issues.Add("NeoDB 条目未刷新");
                }

                Rate(result, "NeoDB", m.Page, m.Community, Data.Day(m.SourceDay) ? m.SourceDay : null, m.CommunityVotes);
            }

            if (!neo && DoubanBook(m) && CommunityScore(m) is Rating cachedCommunity)
                MergeScore(result,cachedCommunity);
            if (RymPage(m.Rym) != null)
                LinkRef(result, "Rate Your Music", "专辑评分与评论", RymPage(m.Rym));
            AddChartScores(result);
            AddRymArchive(result);
            if (neo) LinkRef(result,"NeoDB","作品与评论",m.Page);
            if (m.Key.StartsWith("/edition/")) LinkRef(result,"Open Library","查看出版版本",m.Page);
            if (Is(m.Wikidata,@"^Q[1-9]\d*$")) LinkRef(result,"Wikidata","核对作品目录","https://www.wikidata.org/wiki/"+m.Wikidata);
            if (!Data.Filled(m.Douban) && SourcePage(result,"豆瓣") is string chartPage)
            {
                m = Data.Copy(m);
                m.Douban = chartPage;
                result.Item = m;
            }
            progress?.Invoke(Data.Copy(result));
            var jobs = new List<Task<Snapshot>>();
            async Task<Snapshot> Load(string label, Func<Snapshot, Task> read)
            {
                var part = new Snapshot
                {
                    Item = m,
                    Date = Data.Today
                };
                try
                {
                    await read(part).ConfigureAwait(false);
                }
                catch (AccessRestrictedException)
                {
                    t.ThrowIfCancellationRequested();
                    part.Status = label + " 访问受限";
                }
                catch
                {
                    t.ThrowIfCancellationRequested();
                    part.Status = label + " 暂不可用";
                }

                if(label=="乐评目录" && part.Scores.Any(r=>r.Site=="MusicBrainz") && Data.Filled(part.Status))
                    part.Status="部分关联乐评未能读取";
                part.CheckedSources = new SortedDictionary<string,string> { [label] = SourceOutcome(part, label) };
                return part;
            }

            // Only approved public endpoints are queried. Other sites remain explicit reference links.
            var verifiedEdition=Task.FromResult(m);
            Task<MatchItem> communityBook=null;
            if(m.Kind=="书籍"){
                if(!neo && PublicOptions.Enabled("neodb.social") && (DoubanBook(m)||EditionIsbn(m.Isbn)!=null)){
                    communityBook=CommunityEdition(verifiedEdition,m,t);
                    jobs.Add(Load(BookCommunitySource,async p=>AddBookCommunity(p,await communityBook.ConfigureAwait(false))));
                }
                if(PublicOptions.Enabled("openlibrary.org") && (Data.Filled(m.Ol)||EditionIsbn(m.Isbn)!=null))
                    jobs.Add(Load("Open Library",p=>BookRatings(p,WorkId(m,t),t)));
            }
            if(WorkTypes.FromMatch(m)=="专辑" && Data.Filled(m.Who)){
                if(!neo && PublicOptions.Enabled("neodb.social"))jobs.Add(Load("NeoDB 专辑",p=>ReadAlbumCommunity(p,FindOriginalAlbum(m,t),t)));
                if(PublicOptions.Enabled("musicbrainz.org"))jobs.Add(Load("MusicBrainz 评分",async p=>{
                    p.Item=Data.Copy(m);await MusicPressByGroup(p,t,false).ConfigureAwait(false);
                }));
            }
            if(PublicOptions.Enabled("api.bgm.tv") && Is(m.Bgm,@"^[1-9]\d{0,9}$"))jobs.Add(Load("Bangumi 评分",async p=>{
                var data=await CheckedBgm(m.Bgm,m.Kind,t).ConfigureAwait(false);
                var rating=Obj(data,"rating");var page="https://bgm.tv/subject/"+m.Bgm;
                LinkRef(p,"Bangumi","条目与评论",page);
                if(Num(S(rating,"total"))>0)Rate(p,"Bangumi",page,Num(S(rating,"score")),Data.Today,Count(S(rating,"total")));
            }));
            if(PublicOptions.Enabled("www.wikidata.org") && (Is(m.Wikidata,@"^Q[1-9]\d*$") || m.Kind=="影视"&&Is(m.Imdb,@"^tt\d{6,12}$")))
                jobs.Add(Load("Wikidata 评分转引",async p=>{
                    var entity=m.Kind=="影视" && Data.Filled(m.Imdb) ? await FilmEntity(m,t).ConfigureAwait(false) :
                        (await Wd(new[]{m.Wikidata},t).ConfigureAwait(false)).FirstOrDefault(x=>S(x,"id")==m.Wikidata);
                    if(entity==null || !EntityNames(entity).Any(name=>QueryExact(m,name)) && !(m.Kind=="影视" && Data.Filled(m.Imdb) && Claims(entity,"P345").Contains(m.Imdb)))return;
                    if(m.Kind=="音乐" && (!Data.Filled(m.MusicGroup)||!Claims(entity,"P436").Contains(m.MusicGroup)))return;
                    PressScores(p,entity);
                }));
            if (ArtworkCanRetry(m))
                jobs.Add(Load("封面", async p =>
                {
                    using (var artwork = CancellationTokenSource.CreateLinkedTokenSource(t))
                    {
                        artwork.CancelAfter(TimeSpan.FromSeconds(19));
                        if (m.Kind == "书籍" && (AllowedCover(m.Pic) || EditionIsbn(m.Isbn) != null))
                        {
                            var selected=await verifiedEdition.ConfigureAwait(false);
                            p.Item=Data.Copy(selected);
                            var cover = await BookEditionCover(selected, artwork.Token).ConfigureAwait(false);
                            p.Thumbnail = cover.Bytes;
                            p.Item.Isbn = First(cover.Isbn, selected.Isbn);
                            p.Item.Pic = First(cover.Url, selected.Pic);
                            if (cover.Url != null && cover.Url.StartsWith("https://covers.openlibrary.org/b/isbn/",StringComparison.Ordinal))
                                LinkRef(p, "Open Library 封面", "同一出版版本 · ISBN " + cover.Isbn, "https://openlibrary.org/isbn/" + cover.Isbn);
                        }
                        else p.Thumbnail = await FindCover(Pick.From(m), m, artwork.Token, confirmedOnly:true).ConfigureAwait(false);
                    }
                    if (p.Thumbnail == null) p.Status = "封面 暂不可用";
                }));
            while (jobs.Count > 0)
            {
                var done = await Task.WhenAny(jobs).ConfigureAwait(false);
                jobs.Remove(done);
                var part = await done.ConfigureAwait(false);
                foreach (var r in part.References ?? Enumerable.Empty<Reference>())
                    LinkRef(result, r.Site, r.Label, r.Url);
                foreach (var r in part.Scores)
                {
                    if(r.Site=="NeoDB" && part.CheckedSources?.ContainsKey(BookCommunitySource)==true)
                        result.Scores.RemoveAll(x=>x.Site=="NeoDB" && !x.Selected && string.CompareOrdinal(x.Date,r.Date)<=0);
                    MergeScore(result, r);
                }
                foreach (var c in part.Reviews)
                {
                    if (!c.LinkOnly) result.Reviews.RemoveAll(old=>old.LinkOnly && old.Url==c.Url && old.Site==c.Site);
                    if (!result.Reviews.Any(old=>old.Site==c.Site && old.Url==c.Url && old.Kind==c.Kind && old.ContextLabel==c.ContextLabel && (c.Kind=="长评" || old.Text==c.Text)))
                        result.Reviews.Add(c);
                }
                if (part.Thumbnail != null)
                    result.Thumbnail = part.Thumbnail;
                if (part.Item != m && part.Item.Key == m.Key && part.CheckedSources?.ContainsKey("封面") == true)
                    result.Item = part.Item;
                if(Data.Filled(part.Item.MusicGroup))result.Item.MusicGroup=part.Item.MusicGroup;
                if(communityBook?.Status==TaskStatus.RanToCompletion && communityBook.Result!=null && DoubanBook(result.Item) &&
                    (part.CheckedSources?.ContainsKey(BookCommunitySource)==true || part.CheckedSources?.ContainsKey("封面")==true))
                {
                    result.Item=Data.Copy(result.Item);
                    AttachCommunity(result.Item,communityBook.Result);
                }
                if (part.CheckedSources != null)
                {
                    if (result.CheckedSources == null) result.CheckedSources = new SortedDictionary<string,string>();
                    foreach (var entry in part.CheckedSources) result.CheckedSources[entry.Key] = entry.Value;
                }
                if (Data.Filled(part.Status))
                    issues.Add(part.Status);
                ReconcileAlbumChecks(result,issues);
                result.Status = string.Join("；", issues);
                progress?.Invoke(Data.Copy(result));
            }

            result.Status = string.Join("；", issues);
            return result;
        }

        internal static IEnumerable<string> MissingPublicFields(Snapshot s)
        {
            if (s?.Thumbnail == null) yield return "封面";
            if (s == null || s.Scores.Count == 0) yield return "评分";
            if (s == null || !s.Reviews.Any(c => c.Kind == "长评" && !c.LinkOnly)) yield return "长评";
            if (s == null || !s.Reviews.Any(c => c.Kind == "短评" && !c.LinkOnly)) yield return "短评";
        }

        internal static Snapshot KeepPrevious(Snapshot current, Snapshot old)
        {
            if (old == null || !SameSnapshotIdentity(old.Item,current.Item))
                return current;
            bool correctedSingle = old.Item.Form!="单曲" && current.Item.Form=="单曲";
            bool sameEntry(string site) => !correctedSingle || site=="NeoDB" || site=="豆瓣" && Data.Filled(current.Item.Douban) && current.Item.Douban==old.Item.Douban;
            foreach (var r in (old.References ?? Enumerable.Empty<Reference>()).Where(r=>sameEntry(r.Site)))
                LinkRef(current, r.Site, r.Label, r.Url);
            if (current.Thumbnail == null)
                current.Thumbnail = old.Thumbnail;
            foreach (var r in old.Scores.Where(r=>r.Selected || sameEntry(r.Site)))
                if (r.Site != "Pitchfork" || r.Selected || !current.Scores.Any(n=>n.Site=="Pitchfork"))
                    MergeScore(current, r);
            if(current.CheckedSources!=null && current.CheckedSources.TryGetValue("Pitchfork",out var checkedPitch)
                && !checkedPitch.Contains("已取得") && !checkedPitch.Contains("沿用") &&
                current.Scores.FirstOrDefault(r=>r.Site=="Pitchfork") is Rating retained &&
                old.Scores.Any(r=>r.Site=="Pitchfork" && r.Date==retained.Date && r.Url==retained.Url))
                current.CheckedSources["Pitchfork"]=checkedPitch+"，沿用 "+retained.Date+" 的评分";
            var fresh = current.Reviews.ToList();
            foreach (var c in old.Reviews.Where(c=>c.Selected || sameEntry(c.Site)))
            {
                if (current.Reviews.Any(n => n.Site == c.Site && n.Url == c.Url && n.Text == c.Text && n.ContextLabel==c.ContextLabel))
                    continue;
                if (c.Selected || !fresh.Any(n => n.Site == c.Site && n.Kind == c.Kind && n.ContextLabel==c.ContextLabel && (!n.LinkOnly || c.LinkOnly)))
                    current.Reviews.Add(c);
            }

            return current;
        }

    }
}
