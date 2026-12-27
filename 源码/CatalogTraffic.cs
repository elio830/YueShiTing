using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Journal
{
    // A server's hold applies to queued calls as well as new ones. Other sites stay usable.
    static class SourceTraffic
    {
        sealed class Hold
        {
            internal DateTime Until;
            internal string Reason;
        }

        static readonly ConcurrentDictionary<string, Hold> holds = new ConcurrentDictionary<string, Hold>();
        internal static string Origin(string host)
        {
            switch (host)
            {
                case "movie.douban.com": case "music.douban.com": case "book.douban.com":
                case "search.douban.com": case "www.douban.com": return "douban.com";
                default: return host;
            }
        }

        // One observation per known catalog for this session. Never persist URLs,
        // search terms, exception messages, response bodies or user identifiers.
        sealed class ResponseState
        {
            internal readonly DateTime At=DateTime.Now;
            internal readonly string Summary;
            internal ResponseState(string summary) { Summary=summary; }
        }
        static readonly ConcurrentDictionary<string,ResponseState> responses=new ConcurrentDictionary<string,ResponseState>();
        static void Remember(string host,string summary)
        {
            switch (Origin(host))
            {
                case "douban.com": case "neodb.social": case "api.bgm.tv": case "next.bgm.tv":
                case "www.wikidata.org": case "query.wikidata.org":
                case "openlibrary.org": case "covers.openlibrary.org": case "musicbrainz.org":
                case "itunes.apple.com": case "rateyourmusic.com":
                    responses[Origin(host)]=new ResponseState(summary);
                    break;
            }
        }
        internal static string LastResult(string host)
        {
            if (PublicOptions.Offline) return "完全离线";
            if (!PublicOptions.Enabled(host)) return "来源已关闭";
            string hold=Notice(host);
            if (!responses.TryGetValue(Origin(host),out var state)) return hold ?? "本次未查询";
            string text=state.At.ToString(state.At.Date==DateTime.Today ? "HH:mm:ss" : "MM-dd HH:mm")+" · "+state.Summary;
            if (hold==null) return text;
            int split=hold.IndexOf('，');
            if(split>0 && text.EndsWith(hold.Substring(0,split),StringComparison.Ordinal)) hold=hold.Substring(split+1);
            return text+"\n"+hold;
        }
        internal static void ConnectionError(string host,Exception ex)
        {
            if (ex is OperationCanceledException) { Remember(host,"等待超时（含排队）"); return; }
            for (var e=ex;e!=null;e=e.InnerException)
            {
                if (e is System.Net.WebException web)
                {
                    switch (web.Status)
                    {
                        case System.Net.WebExceptionStatus.NameResolutionFailure:
                        case System.Net.WebExceptionStatus.ProxyNameResolutionFailure:
                            Remember(host,"域名解析失败"); return;
                        case System.Net.WebExceptionStatus.Timeout:
                            Remember(host,"连接超时"); return;
                        case System.Net.WebExceptionStatus.TrustFailure:
                        case System.Net.WebExceptionStatus.SecureChannelFailure:
                            Remember(host,"安全连接失败"); return;
                    }
                }
            }
            Remember(host,"连接未完成");
        }

        internal static string Notice(string host)
        {
            if (!holds.TryGetValue(Origin(host),out var hold) || hold.Until<=DateTime.UtcNow) return null;
            var until=hold.Until.ToLocalTime();
            string format=until.Date==DateTime.Today ? "HH:mm:ss" : "yyyy-MM-dd HH:mm";
            return hold.Reason+"，暂停自动查询至 "+until.ToString(format);
        }

        internal static IEnumerable<string> ActiveNotices()
        {
            foreach(var entry in holds.OrderBy(x=>x.Key))
            {
                var note=Notice(entry.Key);
                if(note==null || !PublicOptions.Enabled(entry.Key)) continue;
                var host=entry.Key;
                string name=host=="douban.com"?"豆瓣":host=="neodb.social"?"NeoDB":
                    host=="api.bgm.tv"?"Bangumi":host=="musicbrainz.org"?"MusicBrainz":
                    host=="openlibrary.org"?"Open Library":host=="www.wikidata.org"?"Wikidata":host;
                yield return name+" · "+note;
            }
        }

        internal static void Check(string host)
        {
            if (holds.TryGetValue(Origin(host), out var hold) && hold.Until > DateTime.UtcNow)
                throw new Catalog.AccessRestrictedException(hold.Reason,Origin(host));
        }

        static void Pause(string host, DateTime until, string reason)
        {
            var next = new Hold { Until = until, Reason = reason };
            holds.AddOrUpdate(Origin(host), next, (_, old) => old.Until > until ? old : next);
        }

        internal static void Verification(string host) =>
            Pause(host, DateTime.UtcNow.AddMinutes(5), "需原站验证");

        internal static void Observe(Uri uri, HttpResponseMessage response)
        {
            var code = (int)response.StatusCode;
            string outcome=code==404 ? "未找到该条目" : code==429 ? "请求过快" :
                code==401 || code==403 || code==418 ? "访问受限" :
                code==503 ? "来源繁忙" : code==504 ? "网关超时" :
                code>=500 ? "来源暂不可用" : code>=400 ? "请求未完成" :
                code>=300 ? "原站跳转" : "已收到响应";
            Remember(uri.Host,"HTTP "+code+" · "+outcome);
            var retry = response.Headers.RetryAfter;
            var now = DateTime.UtcNow;
            var delay = retry?.Delta ?? (retry?.Date?.UtcDateTime - now) ?? TimeSpan.Zero;
            if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
            if (delay > DateTime.MaxValue - now) delay = DateTime.MaxValue - now;
            if (code == 429 || (code==502 || code==503 || code==504) && retry!=null)
            {
                if (delay == TimeSpan.Zero) delay = TimeSpan.FromSeconds(code==429?60:1);
                Pause(uri.Host, now.Add(delay), code == 429 ? "请求过快" : "来源繁忙");
            }
            else if (code == 401 || code == 418 ||
                     code == 202 && response.Headers.Contains("x-amzn-waf-action") ||
                     code / 100 == 3 && response.Headers.Location != null &&
                     Uri.TryCreate(uri, response.Headers.Location, out var next) && Origin(uri.Host)=="douban.com" &&
                     (next.Host=="sec.douban.com" || next.Host=="accounts.douban.com" && next.AbsolutePath.StartsWith("/passport/")))
                Pause(uri.Host,delay.TotalMinutes>5 ? now+delay : now.AddMinutes(5),"需原站验证");
            else if (code == 403)
                Pause(uri.Host,delay.TotalMinutes>5 ? now+delay : now.AddMinutes(5),"原站拒绝访问");
        }

        // Only short-lived, anonymous catalog JSON. No cookies, pages, reviews, images or disk writes.
        sealed class Recent
        {
            internal DateTime Until;
            internal byte[] Data;
        }

        const int MaxEntries = 48, MaxBytes = 8 * 1024 * 1024;
        static readonly Dictionary<string, Recent> recent = new Dictionary<string, Recent>();
        static int size;
        internal static void Clear()
        {
            lock (recent) { recent.Clear(); size = 0; }
            Flight[] pending;
            lock (flights) { pending=flights.Values.ToArray(); flights.Clear(); }
            foreach (var flight in pending) flight.Cancel();
        }

        // Only merge simultaneous, anonymous catalog reads with identical budgets.
        // A cancelled subscriber must not cancel another window's request. Never
        // retain detail pages after completion, even for a very short interval.
        sealed class Flight
        {
            internal readonly CancellationTokenSource Stop=new CancellationTokenSource();
            internal readonly TaskCompletionSource<byte[]> Completion=
                new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal int Readers;
            internal void Cancel(){try { Stop.Cancel(); } catch(ObjectDisposedException){}}
        }
        static readonly Dictionary<string,Flight> flights=new Dictionary<string,Flight>();
        internal static bool CanShare(Uri u) => CatalogQuery(u) || u.Scheme=="https" && u.IsDefaultPort &&
            u.UserInfo=="" && u.Query=="" && u.Fragment=="" &&
            (u.Host=="neodb.social" && u.AbsolutePath.StartsWith("/api/") &&
                new[]{"影视","书籍","音乐"}.Any(kind=>Catalog.NeoKey(u.AbsolutePath.Substring(4),kind)) ||
             u.Host=="api.bgm.tv" && System.Text.RegularExpressions.Regex.IsMatch(u.AbsolutePath,@"^/v0/subjects/[1-9]\d{0,9}$"));

        // Some .NET Framework streams ignore cancellation during body reads.
        internal static async Task<T> WaitFor<T>(Task<T> request,CancellationToken token)
        {
            if (token.CanBeCanceled && !request.IsCompleted)
            {
                var stopped=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                using(token.Register(()=>stopped.TrySetResult(true)))
                {
                    if(await Task.WhenAny(request,stopped.Task).ConfigureAwait(false)!=request)
                    {
                        _=request.ContinueWith(t=>{var ignored=t.Exception;},CancellationToken.None,
                            TaskContinuationOptions.OnlyOnFaulted|TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
                        throw new OperationCanceledException(token);
                    }
                }
            }
            return await request.ConfigureAwait(false);
        }

        internal static async Task<byte[]> Share(Uri uri,int seconds,int limit,CancellationToken token,
            Func<CancellationToken,Task<byte[]>> read)
        {
            string key=seconds+"|"+limit+"|"+uri.AbsoluteUri;
            Flight flight;
            bool first;
            lock(flights)
            {
                first=!flights.TryGetValue(key,out flight);
                if(first)flights.Add(key,flight=new Flight());
                flight.Readers++;
            }
            void Remove()
            {
                if(flights.TryGetValue(key,out var current) && current==flight)flights.Remove(key);
            }
            async Task Run()
            {
                try
                {
                    var data=await read(flight.Stop.Token).ConfigureAwait(false);
                    lock(flights)Remove();
                    flight.Completion.TrySetResult(data);
                }
                catch(OperationCanceledException){lock(flights)Remove();flight.Completion.TrySetCanceled();}
                catch(Exception ex){lock(flights)Remove();flight.Completion.TrySetException(ex);}
                finally{flight.Stop.Dispose();}
            }
            if(first)_=Run();
            try
            {
                var data=await WaitFor(flight.Completion.Task,token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return data;
            }
            finally
            {
                bool stop;
                lock(flights)
                {
                    stop=--flight.Readers==0 && !flight.Completion.Task.IsCompleted;
                    if(stop)Remove();
                }
                if(stop)flight.Cancel();
            }
        }

        static bool CatalogQuery(Uri uri)
        {
            if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0) return false;
            var path = uri.AbsolutePath;
            switch (uri.Host)
            {
                case "neodb.social": return path == "/api/catalog/search" || path.StartsWith("/api/book/") && path.EndsWith("/sibling/");
                case "www.wikidata.org": return path == "/w/api.php";
                case "query.wikidata.org": return path == "/sparql";
                case "openlibrary.org": return path == "/search.json" || path == "/search/authors.json";
                case "musicbrainz.org": return path.StartsWith("/ws/2/") && !path.Contains("rating");
                default: return false;
            }
        }

        internal static byte[] Read(Uri uri, int limit)
        {
            if (!CatalogQuery(uri) || !PublicOptions.Enabled(uri.Host)) return null;
            lock (recent)
            {
                if (!recent.TryGetValue(uri.AbsoluteUri, out var r) || r.Until <= DateTime.UtcNow || r.Data.Length > limit)
                    return null;
                return r.Data;
            }
        }

        internal static void Store(Uri uri, HttpResponseMessage response, byte[] bytes)
        {
            if (!CatalogQuery(uri) || !PublicOptions.Enabled(uri.Host) || bytes.Length < 2 ||
                bytes.Length > 1024 * 1024 || bytes[0] != '{' || response.Headers.Contains("Set-Cookie") ||
                response.StatusCode != System.Net.HttpStatusCode.OK) return;
            int end=bytes.Length-1;
            while(end>0 && (bytes[end]==32 || bytes[end]==9 || bytes[end]==10 || bytes[end]==13))end--;
            if(bytes[end]!='}')return; // Do not replay a truncated JSON response.
            var rules = response.Headers.CacheControl;
            if (rules != null && (rules.NoStore || rules.NoCache || rules.Private) ||
                response.Headers.Vary.Contains("*") || response.Headers.Pragma.Any(p=>p.Name.Equals("no-cache",StringComparison.OrdinalIgnoreCase))) return;
            var now = DateTime.UtcNow;
            var ttl = TimeSpan.FromSeconds(60);
            // Parsing a search result assigns the local observation day. Never
            // replay yesterday's observation as a newly obtained score.
            var remaining=now.ToLocalTime().Date.AddDays(1).ToUniversalTime()-now;
            if(remaining<ttl)ttl=remaining;
            var max = rules?.MaxAge ?? (response.Content?.Headers.Expires?.UtcDateTime - now);
            if (max.HasValue && max.Value < ttl) ttl = max.Value;
            ttl -= response.Headers.Age ?? TimeSpan.Zero;
            if (ttl <= TimeSpan.Zero) return;
            lock (recent)
            {
                string key = uri.AbsoluteUri;
                if (recent.TryGetValue(key, out var old)) { size -= old.Data.Length; recent.Remove(key); }
                while (recent.Count >= MaxEntries || size + bytes.Length > MaxBytes)
                {
                    var item = recent.OrderBy(p => p.Value.Until).First();
                    recent.Remove(item.Key);
                    size -= item.Value.Data.Length;
                }
                recent.Add(key, new Recent { Data = bytes, Until = now + ttl });
                size += bytes.Length;
            }
        }
    }
}
