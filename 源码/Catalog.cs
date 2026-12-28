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
        // Transient identity evidence. Never written to a journal or exported.
        internal string[] ImdbChoices;
        internal Json VerifiedFilm;
        [DataMember]
        public decimal? Community;
        [DataMember(EmitDefaultValue = false)]
        public int? CommunityVotes;
        [DataMember(EmitDefaultValue = false)]
        public string[] Aliases;
        internal string[] SearchAliases; // Normalized directory hints, excluded from serialization and source identity.
        [DataMember(EmitDefaultValue = false)]
        public string ChineseName;
        [DataMember(EmitDefaultValue=false)] public string MusicGroup;
        [DataMember(EmitDefaultValue=false)] public string Recording;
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
                if (Key.StartsWith("/song/")) return "https://music.apple.com/"+Catalog.StoreRegion(Storefront)+"/song/"+Key.Substring(6);
                if (Key.StartsWith("/ebook/")) return "https://books.apple.com/"+Catalog.StoreRegion(Storefront)+"/book/id"+Key.Substring(7);
                if (Key.StartsWith("/douban/")) return Catalog.DbPage(this, Douban);
                if (Key.StartsWith("/apple/")) return "https://music.apple.com/"+Catalog.StoreRegion(Storefront)+"/album/" + Key.Substring(7);
                return Key.StartsWith("/bgm/") ? "https://bgm.tv/subject/" + Bgm : "https://neodb.social" + Key;
            }
        }

        public void Validate(string kind)
        {
            Data.Check(Catalog.ValidKey(Key, kind) && (!Key.StartsWith("/bgm/") || Key == "/bgm/" + Bgm) && Kind == kind && Data.Filled(Name), "资料卡的来源标识或类别不正确。");
            if (Key.StartsWith("/douban/"))
                Data.Check(Page != null && new Uri(Page).Segments.Last().TrimEnd('/') == Key.Split('/').Last(), "豆瓣作品标识不一致。");
            if(Data.Filled(MusicGroup))Data.Check(Kind=="音乐" && Guid.TryParseExact(MusicGroup,"D",out _),"专辑目录编号无效。");
            if (Data.Filled(Recording)) Data.Check(Catalog.RecordingUrl(this)!=null,"录音编号无效。");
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
        static bool WikiRequest(string u)=>Is(u,@"^https://(?:[a-z-]+\.wikipedia\.org|(?:www|query)\.wikidata\.org)/");
        static async Task<byte[]> Bytes(string u, CancellationToken t, string post = null, int seconds = 10, int limit = 2400000)
        {
            var report=searchReport.Value;
            try {var result=await CatalogBytes(u,t,post,seconds,limit).ConfigureAwait(false);report?.Record(u,true);return result;}
            catch(Exception ex)
            {
                if(ex is OperationCanceledException && !t.IsCancellationRequested && Uri.TryCreate(u,UriKind.Absolute,out var uri))
                    SourceTraffic.ConnectionError(uri.Host,ex);
                report?.Failure(u,ex,t.IsCancellationRequested);
                throw;
            }
        }
        static async Task<byte[]> CatalogBytes(string u,CancellationToken t,string post,int seconds,int limit)
        {
            t.ThrowIfCancellationRequested();
            var uri=new Uri(u);
            if(!PublicOptions.Enabled(uri.Host))throw new DisabledSourceException();
            if(post==null && SourceTraffic.Read(uri,limit) is byte[] cached)return cached;
            SourceTraffic.Check(uri.Host);
            if(post==null && SourceTraffic.CanShare(uri))
                return await SourceTraffic.Share(uri,seconds,limit,t,
                    token=>ReadCatalogRequest(u,token,null,seconds,limit)).ConfigureAwait(false);
            return await ReadCatalogRequest(u,t,post,seconds,limit).ConfigureAwait(false);
        }
        static async Task<byte[]> ReadCatalogRequest(string u,CancellationToken t,string post,int seconds,int limit)
        {
            if(!WikiRequest(u))return await ReadWithRetry(u,t,post,seconds,limit).ConfigureAwait(false);
            await wikiSlots.WaitAsync(t).ConfigureAwait(false);
            try { return await ReadWithRetry(u,t,post,seconds,limit).ConfigureAwait(false); }
            finally { wikiSlots.Release(); }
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

        internal sealed class DisabledSourceException : HttpRequestException
        {
            internal DisabledSourceException() : base("资料来源已关闭") { }
        }
        sealed class TemporaryGatewayException : IOException { }
        internal sealed class AccessRestrictedException : IOException
        {
            internal readonly string Reason, Origin;
            internal AccessRestrictedException(string reason=null,string origin=null) : base(reason ?? "访问受限")
            { Reason=reason; Origin=origin; }
        }
        sealed class MissingPageException : HttpRequestException
        {
            internal readonly string Origin;
            internal MissingPageException(string host){Origin=SourceTraffic.Origin(host);}
        }

        static async Task<byte[]> ReadResponse(string u, CancellationToken t, string post, int seconds, int limit)
        {
            using (var limitTime = CancellationTokenSource.CreateLinkedTokenSource(t))
            {
                limitTime.CancelAfter(TimeSpan.FromSeconds(seconds));
                var token=limitTime.Token;
                try {return await SourceTraffic.WaitFor(ReadBody(u,token,post,limit),token).ConfigureAwait(false);}
                catch(Exception) when(token.IsCancellationRequested){throw new OperationCanceledException(token);}
            }
        }

        static async Task<byte[]> ReadBody(string u,CancellationToken token,string post,int limit)
        {
                using (var req = new HttpRequestMessage(post == null ? HttpMethod.Get : HttpMethod.Post, u))
                {
                    if(BookImage(u)!=null && new Uri(u).AbsolutePath.StartsWith("/view/subject/"))
                        req.Headers.Referrer=new Uri("https://book.douban.com/");
                    if (post != null)
                        req.Content = new StringContent(post, Encoding.UTF8, "application/json");
                    using (var r = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                    using (token.Register(()=>r.Dispose()))
                    {
                        token.ThrowIfCancellationRequested();
                        if ((int)r.StatusCode==503 && req.RequestUri.Host=="musicbrainz.org" && r.Headers.RetryAfter!=null)
                        {
                            var delay=r.Headers.RetryAfter.Delta ?? (r.Headers.RetryAfter.Date.Value-DateTimeOffset.UtcNow);
                            if(delay.TotalSeconds<=5) throw new MusicBusyException(delay);
                        }
                        if ((int)r.StatusCode==404) throw new MissingPageException(req.RequestUri.Host);
                        if(!r.IsSuccessStatusCode || (int)r.StatusCode==202)
                            SourceTraffic.Check(req.RequestUri.Host);
                        if((int)r.StatusCode==429)throw new AccessRestrictedException("请求过快",SourceTraffic.Origin(req.RequestUri.Host));
                        if (r.Headers.RetryAfter==null && ((int)r.StatusCode==502 || (int)r.StatusCode==503 || (int)r.StatusCode==504))
                            throw new TemporaryGatewayException();
                        r.EnsureSuccessStatusCode();
                        Data.Check(!(r.Content.Headers.ContentLength > limit), "来源响应过大");
                        using (var s = await r.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var m = new MemoryStream())
                        {
                            var buf = new byte[32768];
                            int n;
                            while ((n = await s.ReadAsync(buf, 0, buf.Length, token).ConfigureAwait(false)) > 0)
                            {
                                token.ThrowIfCancellationRequested();
                                Data.Check(m.Length + n <= limit, "来源响应过大");
                                m.Write(buf, 0, n);
                            }

                            token.ThrowIfCancellationRequested();
                            var data=m.ToArray();
                            if(post==null)SourceTraffic.Store(req.RequestUri,r,data);
                            return data;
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
            int limit=k=="director" || k=="author" || k=="author_name" || k=="artist"?32:2;
            return string.Join("、",Arr(d,k).OfType<string>().Where(Data.Filled).Select(n=>n.Trim())
                .Where(n=>n.Length<=160).Distinct().Take(limit));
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
            var titles = new HashSet<string>();
            var subjects=new HashSet<string>();
            var releases=new HashSet<string>();
            var bangumi=new HashSet<string>();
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
                if(DbPage(m,u) is string subject)subjects.Add(subject);
                if(kind=="音乐" && RymPage(u) is string release)releases.Add(release);
                var bgm=G(u, @"^https://(?:bgm\.tv|bangumi\.tv)/subject/([1-9]\d{0,9})/?$");
                if(Data.Filled(bgm))bangumi.Add(bgm);
                var id = G(u, @"^https://(?:www\.)?imdb\.com/title/(tt\d{6,12})/?$");
                if (Data.Filled(id)) titles.Add(id);
            }
            if(subjects.Count==1)m.Douban=subjects.First();
            if(releases.Count==1)m.Rym=releases.First();
            if(bangumi.Count==1)m.Bgm=bangumi.First();
            if (titles.Count == 1) m.Imdb = titles.First();
            else if (titles.Count > 1 && kind=="影视") m.ImdbChoices=titles.ToArray();

            return Data.Filled(m.Name) ? m : null;
        }

        static string Norm(string s)
        {
            return Regex.Replace(Data.NormalizeText(s, NormalizationForm.FormKC).ToLowerInvariant(), @"[\s\p{P}]", "");
        }

        internal static bool Exact(MatchItem m, string q)
        {
            return Titles(m).Any(v => Norm(v) == Norm(q));
        }

        internal static MatchItem Auto(List<MatchItem> ms, string q, string who)
        {
            string year = null;
            if (!ms.Any(m => Exact(m, q)))
                q = SearchTitle(q, out year);
            var exact = ms.Where(m => QueryExact(m, q) && (year == null || m.Year == year)).ToList();
            if (year != null && ms.Any(m => QueryExact(m, q) && !Data.Filled(m.Year)))
                return null;
            if (Data.Filled(who))
            {
                var wanted=Norm(who);
                if(!Data.Filled(wanted))return null;
                var split=new[]{"、"," / ",";","；"};
                exact=exact.Where(m=>Data.Filled(m.Who) && (Norm(m.Who)==wanted ||
                    m.Who.Split(split,StringSplitOptions.RemoveEmptyEntries).Any(n=>Norm(n)==wanted))).ToList();
            }
            var linked=exact.Where(m=>!DirectoryOnly(m)).ToList();
            // A less documented namesake must not silently select the best linked record.
            if(linked.Count!=1 || linked[0].Key.StartsWith("/bgm/"))return null;
            var key=SearchKey(q);
            if(ms.Any(m=>m.SearchAliases?.Contains(key)==true && (year==null || !Data.Filled(m.Year) || m.Year==year) && !SameResult(m,linked[0])))return null;
            var target=linked[0];
            // A single catalog recording can still have unrelated namesakes outside the local index.
            if(target.Kind=="音乐" && target.Key.StartsWith("/local/") && !Data.Filled(who))return null;
            bool BareBook(MatchItem m) => target.Kind=="书籍" && m.Kind=="书籍" && m.Key.StartsWith("/local/") &&
                EditionIsbn(target.Isbn)!=null && !new[]{m.Year,m.Publisher,m.Translator,m.Binding,m.BookWork,m.Wikidata}.Any(Data.Filled) &&
                Data.Filled(m.Who) && Norm(m.Who)==Norm(target.Who) && SearchKey(m.Name)==SearchKey(target.Name);
            return exact.All(m=>SameResult(m,target) || BareBook(m)) ? target : null;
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
            t.ThrowIfCancellationRequested();
            if(PublicOptions.Offline)return LocalSearch(q,kind,token:t);
            var previousReport=searchReport.Value;searchReport.Value=report ?? previousReport;
            try { return await SearchRequest(q,kind,t,firstOnline).ConfigureAwait(false); }
            finally {searchReport.Value=previousReport;}
        }

        static async Task<List<MatchItem>> SearchRequest(string q, string kind, CancellationToken t, Action<List<MatchItem>> firstOnline)
        {
            if(ReferenceKey(q) is string key)return await ResolveReference(key,kind,t).ConfigureAwait(false);
            q = LookupTitle(q);
            Data.Check(q.Length > 0 && q.Length <= 200, "作品名请输入 1–200 个字符。");
            string year;
            var baseName = SearchTitle(q, out year);
            if (year != null && !q.EndsWith(")") && !q.EndsWith("）"))
            {
                // A year can be part of the official title, e.g. Blade Runner 2049.
                var literal = await SearchCore(q, kind, null, t, firstOnline).ConfigureAwait(false);
                if (LiteralYearTitle(literal,q,year))
                    return literal;
            }

            return await SearchCore(baseName, kind, year, t, firstOnline).ConfigureAwait(false);
        }

        internal static bool SameResult(MatchItem a,MatchItem b)
        {
            if (a==null || b==null || a.Kind!=b.Kind || !Data.Filled(a.Key) || !Data.Filled(b.Key)) return false;
            if (a.Kind=="书籍" && (a.Key?.StartsWith("/wd/")==true || a.Key?.StartsWith("/ol/")==true) !=
                (b.Key?.StartsWith("/wd/")==true || b.Key?.StartsWith("/ol/")==true))return false;
            var forms=new[]{WorkTypes.FromMatch(a),WorkTypes.FromMatch(b)};
            if (WorkTypes.ConflictingForms(a.Kind,forms[0],forms[1])) return false;
            if (a.Kind=="音乐" && Data.Filled(a.Recording) && Data.Filled(b.Recording))
                return string.Equals(a.Recording,b.Recording,StringComparison.OrdinalIgnoreCase);
            if (a.Kind=="音乐" && Data.Filled(a.MusicGroup) && Data.Filled(b.MusicGroup))
                return string.Equals(a.MusicGroup,b.MusicGroup,StringComparison.OrdinalIgnoreCase);
            if (LinkConflict(a, b) || ConflictingKeys(a.Key, b.Key, a.Kind)) return false;
            // Local reading lists may link the same page for the original work and a later publication.
            if(a.Kind=="书籍" && a.Key.StartsWith("/local/") && b.Key.StartsWith("/local/") &&
               Data.Filled(a.Year) && Data.Filled(b.Year) && a.Year!=b.Year)return false;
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
                // An ISBN cannot overrule two distinct edition or work identifiers.
                if(NeoKey(a.Key,a.Kind) && NeoKey(b.Key,b.Kind))return false;
                if(Data.Filled(a.BookWork) && Data.Filled(b.BookWork) && a.BookWork!=b.BookWork)return false;
                if(Data.Filled(a.NeoWork) && Data.Filled(b.NeoWork) && a.NeoWork!=b.NeoWork)return false;
                return SameBookEdition(a,b);
            }
            if(ids.Any(pair=>pair.All(Data.Filled) && pair[0]!=pair[1])) return false;
            if(sameIdentifier) return true;
            // A dated store listing cannot establish the identity of an unlinked release group.
            if(a.Kind=="音乐" && (Data.Filled(a.MusicGroup) || Data.Filled(b.MusicGroup)) &&
               (!a.Key.StartsWith("/local/") || !b.Key.StartsWith("/local/")))return false;
            if(!(a.Key?.StartsWith("/local/")==true || b.Key?.StartsWith("/local/")==true) || !Data.Filled(a.Year) || a.Year!=b.Year ||
                !CreatorKeys(a.Who).Where(Data.Filled).Intersect(CreatorKeys(b.Who)).Any()) return false;
            return Titles(a).Select(SearchKey).Intersect(Titles(b).Select(SearchKey)).Any();
        }

        static async Task<List<MatchItem>> SearchCore(string q, string kind, string year, CancellationToken t, Action<List<MatchItem>> firstOnline=null)
        {
            var list = new List<MatchItem>();
            var query = new SearchText(q,t);
            if(query.Key.Length==0)return list;
            var term=WorkTerm(q,kind);
            var fresh=new List<MatchItem>();
            var people=new List<CreatorHit>();
            int Rank(MatchItem m) => QueryRankWithPeople(query,m,people);
            int MusicSupport(MatchItem m) => kind=="音乐" && QueryExact(m,q) && Data.Filled(m.Who)
                ? m.CommunityVotes.GetValueOrDefault() : 0;
            var lookups=new List<Task<List<MatchItem>>>();
            if(PublicOptions.Enabled("www.wikidata.org"))lookups.Add(Within(14,t,ct=>PublicWorks(term,kind,ct)));
            if((kind==null||kind=="书籍")&&PublicOptions.Enabled("openlibrary.org"))lookups.Add(OpenBooks(term,t));
            if((kind==null||kind=="音乐")&&PublicOptions.Enabled("musicbrainz.org"))lookups.Add(Within(12,t,ct=>MusicMatches(term,ct)));
            var types = kind == "书籍" ? new[]{1} : kind == "音乐" ? new[]{3} : kind == "影视" ? new[]{2,6} : new[]{1,2,3,6};
            var payload = new JavaScriptSerializer().Serialize(new { keyword=term, filter=new { type=types, nsfw=false } });
            Task<List<MatchItem>> neoSearch=null;
            if(PublicOptions.Enabled("neodb.social")){
                // Deliver a film match immediately even if the sibling TV page stalls.
                if(kind=="影视")
                    foreach(var category in new[]{"movie","tv"})
                        lookups.Add(Within(16,t,ct=>NeoPage(term,kind,category,ct,12)));
                else{
                    neoSearch=Within(16,t,ct=>NeoMatches(term,kind,ct,12));
                    lookups.Add(neoSearch);
                }
            }
            if(PublicOptions.Enabled("api.bgm.tv"))lookups.Add(BangumiMatches());
            var subjectIndex=new Dictionary<string,int>();
            foreach (var m in await Task.Run(()=>LocalSearch(q,kind,year,t),t).ConfigureAwait(false)) Merge(m);
            bool expanded=false;

            Task<List<MatchItem>> editions=null;
            string family=null;
            while (lookups.Count>0)
            {
                var done=await Task.WhenAny(lookups).ConfigureAwait(false);
                lookups.Remove(done);
                var found=await done.ConfigureAwait(false);
                t.ThrowIfCancellationRequested();
                // Only direct catalog responses may suggest an alternate spelling, never the library or cached editions.
                if(!expanded && done!=editions)fresh.AddRange(found.Where(m=>m.Key!=null && !m.Key.StartsWith("/local/")));
                if(editions==null && (kind==null || kind=="书籍") &&
                    PublicOptions.Enabled("neodb.social") && (done==neoSearch || expanded) &&
                    FamilySeed(found,q,searchReport.Value?.BookHint) is MatchItem seed){
                    var copy=Data.Copy(seed);
                    family=copy.NeoWork;
                    editions=NeoFamily(copy,t,searchReport.Value?.FirstEditions);
                    lookups.Add(editions);
                }
                foreach(var m in found) Merge(m);
                if(lookups.Count==0 && !expanded && !list.Any(m=>Rank(m)>=7 && Evidence(m)>0 && (year==null||m.Year==year))){
                    expanded=true;
                    lookups.Add(RecallOnline(q,kind,fresh,t));
                    if(SearchAvailable("www.wikidata.org") && SearchAvailable("neodb.social") && !list.Any(m=>Rank(m)>=4))
                        lookups.Add(Within(9,t,ct=>TranslatedWorks(term,kind,ct)));
                    lookups.Add(ExpandPeople());
                }
                if (firstOnline!=null && lookups.Count>0 && found.Any(m=>Rank(m)>0))
                {
                    firstOnline(list.Where(m=>Rank(m)>0).OrderByDescending(m=>year!=null && m.Year==year)
                        .ThenByDescending(Rank).ThenByDescending(MusicSupport).ThenByDescending(m=>kind=="音乐" && QueryExact(m,q) && Data.Filled(m.MusicGroup)).ThenByDescending(Evidence).Take(20).Select(CopyCandidate).ToList());
                }
            }
            async Task<List<MatchItem>> ExpandPeople()
            {
                people=await Within(8,t,ct=>QueryPeople(q,kind,list.ToList(),ct)).ConfigureAwait(false);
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
                        var m=BangumiItem(d);
                        if(m!=null && types.Any(n=>n.ToString()==S(d,"type")) && Rank(m)>0)rows.Add(m);
                    }
                }
                catch { t.ThrowIfCancellationRequested(); }
                return rows;
            }
            void Merge(MatchItem m)
            {
                var subject=DoubanBook(m)?DbPage(m,m.Douban):null;
                int idx;
                if(subject==null || !subjectIndex.TryGetValue(subject,out idx) || !SameResult(list[idx],m))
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
                if(m.SearchAliases!=null)
                    prior.SearchAliases=prior.SearchAliases==null?m.SearchAliases:prior.SearchAliases.Union(m.SearchAliases).ToArray();
                prior.Who=First(prior.Who,m.Who);prior.Year=First(prior.Year,m.Year);
                prior.Imdb=First(prior.Imdb,m.Imdb); prior.Douban=First(prior.Douban,m.Douban);
                prior.Bgm=First(prior.Bgm,m.Bgm); prior.Anilist=First(prior.Anilist,m.Anilist);
                prior.Ol=First(prior.Ol,m.Ol); prior.Wikidata=First(prior.Wikidata,m.Wikidata);
                prior.Rym=First(prior.Rym,m.Rym); prior.Discogs=First(prior.Discogs,m.Discogs);
                prior.MusicGroup=First(prior.MusicGroup,m.MusicGroup);
                if(!Data.Filled(prior.Recording) && Data.Filled(m.Recording) && WorkTypes.FromMatch(prior)=="单曲")
                    prior.Recording=m.Recording;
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
            var relevant = list.Where(m=>Rank(m)>0 || Related(m)).ToList();
            var top = relevant.OrderByDescending(m => year != null && m.Year == year && (Exact(m, q) || EditionForYear(m,q,year)))
                .ThenByDescending(m => m.Form == "单曲" && !HasConfirmedAlternative(m) &&
                    (SearchKey(m.Name+m.Who)==queryKey || SearchKey(m.Who+m.Name)==queryKey ||
                    m==regional && !knownAlbum && Data.Filled(m.CollectionName)))
                .ThenByDescending(m => !HasConfirmedAlternative(m))
                .ThenByDescending(m => QueryExact(m, q))
                .ThenByDescending(Rank)
                .ThenByDescending(MusicSupport)
                .ThenByDescending(m => kind=="音乐" && WorkTypes.FromMatch(m)=="专辑" && Data.Filled(m.MusicGroup))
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
            if (value.HasValue && value >= 0 && value <= scale && (day==null || ObservationDay(day)))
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
                PreserveAlbumNames(v,m);
                v.MusicGroup=First(v.MusicGroup,m.MusicGroup);
                // Older snapshots sometimes only kept the translated credit.
                if (NeedsAlbumCredit(v))
                {
                    try {
                        var candidates=await NeoMatches(EnglishTitle(v),"音乐",t).ConfigureAwait(false);
                        PreserveAlbumNames(v,candidates.FirstOrDefault(x=>x.Key==v.Key));
                    } catch { t.ThrowIfCancellationRequested(); }
                }
            }
            v.Douban = v.Kind=="影视" ? First(v.Douban,DbPage(m,m.Douban)) : First(DbPage(m,m.Douban),v.Douban);
            if (v.Form==m.Form) v.Rym = First(v.Rym, m.Rym);
            v.Anilist = First(v.Anilist,m.Anilist);
            v.Wikidata = First(v.Wikidata, m.Wikidata);
            await CheckFilmLinks(v,m,t).ConfigureAwait(false);
            v.Discogs = First(v.Discogs, m.Discogs);
            v.Year = First(v.Year, m.Year);
            return v;
        }

        internal static void DoubanPage(Snapshot s, string h)
        {
            var m = s.Item;
            if (Is(G(h, @"<title[^>]*>(.*?)</title>"), "登录跳转|访问验证|安全验证|访问受限|异常请求|安全检查"))
            {
                SourceTraffic.Verification("douban.com");
                throw new AccessRestrictedException("需原站验证","douban.com");
            }
            var verified=CheckDbIdentity(s,h);
            var score = Num(G(h, @"property=[""']v:average[""'][^>]*>\s*([\d.]+)"));
            var votes = Count(G(h, @"property=[""']v:votes[""'][^>]*>\s*(\d+)"));
            bool MatchesType(string type)=>m.Kind=="书籍" ? type=="Book" :
                m.Kind=="音乐" ? type=="MusicAlbum" || type=="MusicRecording" :
                type=="Movie" || type=="TVSeries" || type=="TVSeason";
            foreach (var ld in Structured(h).Where(x=>MatchesType(S(x,"@type"))))
            {
                var subject=S(ld,"url");
                if(Data.Filled(subject) && DbPage(m,subject)!=DbPage(m,m.Douban))continue;
                var r = Obj(ld, "aggregateRating");
                if (r == null || Data.Filled(S(r, "bestRating")) && Num(S(r, "bestRating")) != 10)
                    continue;
                score = score ?? Num(S(r, "ratingValue"));
                votes = votes ?? Count(First(S(r, "ratingCount"), S(r, "reviewCount")));
            }

            if (verified && score > 0)
                Rate(s, "豆瓣", DbPage(m,m.Douban), score, null, votes);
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
            Task<MatchItem> lateDetail=null;
            if (neo)
            {
                if(progress!=null && CommunityScore(picked) is Rating known)
                {
                    var preview=Data.Copy(result);
                    preview.Scores.Add(known);
                    progress(preview);
                }
                try
                {
                    if(PublicOptions.Enabled("neodb.social"))
                    {
                        var detail=TimedDetail(picked,t);
                        if(IndependentLinks(picked) && !detail.IsCompleted &&
                            await Task.WhenAny(detail,Task.Delay(800,t)).ConfigureAwait(false)!=detail)
                            lateDetail=detail;
                        else m=await detail.ConfigureAwait(false);
                    }
                    t.ThrowIfCancellationRequested();
                    result.Item = m;
                }
                catch(Exception ex)
                {
                    t.ThrowIfCancellationRequested();
                    issues.Add(SourceFailure("NeoDB 条目",ex));
                }

                if (CommunityScore(m) is Rating observed) MergeScore(result,observed);
                else if(SameSnapshotIdentity(picked,m) && CommunityScore(picked) is Rating earlier)
                {
                    MergeScore(result,earlier);
                    result.CheckedSources=new SortedDictionary<string,string>{
                        ["NeoDB 条目"]="详情未提供评分，沿用 "+earlier.Date+" 的评分"};
                }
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
            var coverLookups=new CoverLookups { NeoChecked=neo, LateDetail=lateDetail };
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
                catch(Exception ex)
                {
                    t.ThrowIfCancellationRequested();
                    part.Status=SourceFailure(label,ex);
                }

                if(label=="乐评目录" && part.Scores.Any(r=>r.Site=="MusicBrainz") && Data.Filled(part.Status))
                    part.Status="部分关联乐评未能读取";
                part.CheckedSources = new SortedDictionary<string,string> { [label] = SourceOutcome(part, label) };
                return part;
            }
            if(lateDetail!=null)jobs.Add(Load("NeoDB 条目",async p=>{
                var linked=await lateDetail.ConfigureAwait(false);
                Data.Check(SameSnapshotIdentity(p.Item,linked),"关联条目不符");
                p.Item=linked;
                if(CommunityScore(linked) is Rating score)MergeScore(p,score);
                else if(CommunityScore(picked) is Rating earlier)
                    p.Status="NeoDB 详情未提供评分，沿用 "+earlier.Date+" 的评分";
            }));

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
                coverLookups.Bangumi=CheckedBgm(m.Bgm,m.Kind,t);
                var data=await coverLookups.Bangumi.ConfigureAwait(false);
                var rating=Obj(data,"rating");var page="https://bgm.tv/subject/"+m.Bgm;
                LinkRef(p,"Bangumi","条目与评论",page);
                if(Num(S(rating,"total"))>0)Rate(p,"Bangumi",page,Num(S(rating,"score")),Data.Today,Count(S(rating,"total")));
            }));
            if(PublicOptions.Enabled("www.wikidata.org") && (Is(m.Wikidata,@"^Q[1-9]\d*$") || m.Kind=="影视" && (Is(m.Imdb,@"^tt\d{6,12}$") || DbPage(m,m.Douban)!=null)))
                jobs.Add(Load("Wikidata 评分转引",async p=>{
                    var entity=m.Kind=="影视" ? await FilmEntity(m,t).ConfigureAwait(false) :
                        (await Wd(new[]{m.Wikidata},t).ConfigureAwait(false)).FirstOrDefault(x=>S(x,"id")==m.Wikidata);
                    if(entity==null || m.Kind!="影视" && !EntityNames(entity).Any(name=>QueryExact(m,name)))return;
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
                        else p.Thumbnail = await FindCover(Pick.From(m), m, artwork.Token, confirmedOnly:true,lookups:coverLookups).ConfigureAwait(false);
                    }
                    if (p.Thumbnail == null) p.Status = "封面 暂不可用";
                }));
            while (jobs.Count > 0)
            {
                var done = await Task.WhenAny(jobs).ConfigureAwait(false);
                jobs.Remove(done);
                var part = await done.ConfigureAwait(false);
                if(part.CheckedSources?.ContainsKey("NeoDB 条目")==true && part.Item!=m &&
                    SameSnapshotIdentity(result.Item,part.Item))
                {
                    result.Item=Data.Copy(result.Item);
                    result.Item.Pic=First(result.Item.Pic,part.Item.Pic);
                    if(part.Scores.Any(x=>x.Site=="NeoDB"))
                    {
                        result.Item.SourceDay=part.Item.SourceDay;
                        result.Item.Community=part.Item.Community;
                        result.Item.CommunityVotes=part.Item.CommunityVotes;
                        result.Scores.RemoveAll(r=>r.Site=="NeoDB" && !r.Selected &&
                            string.CompareOrdinal(r.Date,part.Item.SourceDay)<=0);
                    }
                }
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
                if(part.Item!=m && part.CheckedSources?.ContainsKey("MusicBrainz 评分")==true &&
                    Data.Filled(part.Item.MusicGroup) && !Data.Filled(result.Item.MusicGroup))
                {
                    result.Item=Data.Copy(result.Item);
                    result.Item.MusicGroup=part.Item.MusicGroup;
                }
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
                {
                    const string dependency=" 未核实，";
                    int split=part.Status.IndexOf(dependency,StringComparison.Ordinal);
                    string issue=split<0 ? part.Status : part.Status.Substring(split+dependency.Length);
                    if(!issues.Contains(issue))issues.Add(issue);
                }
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
            if (old == null || Object.ReferenceEquals(old,current) || old.ReferenceEdition!=current.ReferenceEdition ||
                !SameSnapshotIdentity(old.Item,current.Item))
                return current;
            bool correctedSingle = old.Item.Form!="单曲" && current.Item.Form=="单曲";
            bool sameEntry(string site) => !correctedSingle || site=="NeoDB" || site=="豆瓣" && Data.Filled(current.Item.Douban) && current.Item.Douban==old.Item.Douban;
            foreach (var r in (old.References ?? Enumerable.Empty<Reference>()).Where(r=>sameEntry(r.Site)))
                LinkRef(current, r.Site, r.Label, r.Url);
            if (current.Thumbnail == null)
                current.Thumbnail = old.Thumbnail;
            foreach (var r in old.Scores.Where(r=>r.Selected || sameEntry(r.Site)))
                if (RatingBelongsTo(current.Item,r,r.Site,SourcePage(current,r.Site)) &&
                    (r.Site != "Pitchfork" || r.Selected || !current.Scores.Any(n=>n.Site=="Pitchfork")))
                    MergeScore(current, r);
            if (current.CheckedSources!=null)
                foreach (var retained in current.Scores.Where(r=>old.Scores.Contains(r) && Data.Day(r.Date)))
                {
                    string label = current.CheckedSources.Keys.FirstOrDefault(k=>k==retained.Site || k.StartsWith(retained.Site+" ",StringComparison.Ordinal));
                    if (label==null || !current.CheckedSources.TryGetValue(label,out var note) ||
                        !Data.Filled(note) || note.Contains("已取得") || note.Contains("沿用")) continue;
                    current.CheckedSources[label]=note+"，沿用 "+retained.Date+" 的评分";
                }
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
