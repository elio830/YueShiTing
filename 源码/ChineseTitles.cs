using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace Journal
{
    static class ChineseTitles
    {
        // Keep the original Han, kana and Hangul ranges. Do one pass over
        // each title while loading the embedded work and creator indexes.
        public static bool Chinese(string s)
        {
            if(string.IsNullOrEmpty(s))return false;
            bool han=false;
            foreach(char c in s)
            {
                if(c>='\u3400' && c<='\u9fff')han=true;
                else if(c>='\u3040' && c<='\u30ff' || c>='\uac00' && c<='\ud7af')return false;
            }
            return han;
        }
        static readonly object shelfLock = new object();
        static volatile ShelfNames shelfNames;
        static int revision;
        internal static int Revision => Volatile.Read(ref revision);
        static readonly ConcurrentDictionary<string, string> originals = new ConcurrentDictionary<string, string>();
        static readonly ConcurrentDictionary<string, string> cached = new ConcurrentDictionary<string, string>();
        static readonly ConcurrentDictionary<string, DateTime> retry = new ConcurrentDictionary<string, DateTime>();
        static readonly SemaphoreSlim gate = new SemaphoreSlim(2, 2);
        static string Identity(Pick p) => p.Kind + "|" + p.Imdb + "|" + p.Url + "|" + p.Title + "|" + p.By + "|" + p.Year;
        static string FileName(string k)
        {
            using (var sha = SHA256.Create())
                return Path.Combine(Catalog.CacheDir, "中文参考译名", BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(k))).Replace("-", "") + ".txt");
        }

        static string Reference(string s) => s + "（参考译名）";
        // A match must share an ID, URL or normalized title. The index is a shortlist,
        // never evidence by itself. Same still decides, in the original shelf order.
        sealed class ShelfNames
        {
            internal readonly IEnumerable<Selection> Imported;
            readonly ILookup<string,(int Order, Pick Work)> candidates;
            internal ShelfNames(IEnumerable<Selection> imported)
            {
                Imported = imported;
                candidates = Shelves.Builtin.Concat(imported).SelectMany(a => a.Rows).Select(r => r.Value)
                    .Where(p => p.Kind != "音乐" && Chinese(p.Local))
                    .Select((p,i) => (Order:i, Work:p))
                    .SelectMany(row => row.Work.MatchKeys().Distinct(), (row,key) => (row,key))
                    .ToLookup(pair => pair.key, pair => pair.row);
            }
            internal string Find(Pick p)
            {
                int first = int.MaxValue;
                Pick match = null;
                foreach (var key in p.MatchKeys())
                    foreach (var candidate in candidates[key])
                    {
                        if (candidate.Order >= first) break;
                        if (!candidate.Work.Same(p)) continue;
                        match = candidate.Work;
                        first = candidate.Order;
                        break;
                    }
                return match == null ? null : match.ReferenceTitle ? Reference(match.Local) : match.Local;
            }
        }

        static string BuiltName(Pick p)
        {
            var index = shelfNames;
            if (index == null || index.Imported != Shelves.Imported)
                lock (shelfLock)
                {
                    index = shelfNames;
                    var current = Shelves.Imported;
                    if (index == null || index.Imported != current)
                        shelfNames = index = new ShelfNames(current);
                }
            return index.Find(p);
        }

        public static Pick For(Work w)
        {
            var p = Pick.From(w);
            // An explicitly stored Chinese title, e.g. a user's corrected translation, takes precedence.
            if (w.Kind != "音乐" && Chinese(w.Title) && !string.Equals(w.Title, p.Local, StringComparison.Ordinal))
                return new Pick
                {
                    Kind = w.Kind,
                    Title = p.Title,
                    Local = w.Title,
                    By = p.By,
                    Year = p.Year,
                    Imdb = p.Imdb,
                    Item = p.Item
                };
            if (w.Kind == "音乐")
                return new Pick
                {
                    Kind = w.Kind,
                    Title = w.Title, Local = w.Title, By = w.Creator ?? p.By, Form = p.Form,
                    Item = p.Item ?? w.External?.Item, Year = p.Year, Url = p.Url
                };
            if (w.Discovered != null && w.External?.Item != null && p.Same(Pick.From(w.External.Item)))
                FromMatch(p, w.External.Item);
            return p;
        }

        public static void FromMatch(Pick p, MatchItem m)
        {
            if (p == null || m == null || p.Kind == "音乐" || m.Kind != p.Kind)
                return;
            var real = Chinese(m.ChineseName) ? m.ChineseName : Chinese(m.Name) ? m.Name : null;
            if (real == null)
                return;
            var key = Identity(p);
            if (originals.TryGetValue(key, out var prior) && prior == real) return;
            originals[key] = real;
            Interlocked.Increment(ref revision);
        }

        public static string Known(Pick p)
        {
            if (p.Kind == "音乐")
                return Data.Filled(p.Local) ? p.Local : p.Title;
            if (Chinese(p.Item?.ChineseName) && (p.ReferenceTitle || !Chinese(p.Local)))
                return p.Item.ChineseName;
            if (!p.ReferenceTitle && (Chinese(p.Local) || p.PublishedLocalTitle && Data.Filled(p.Local)))
                return p.Local;
            if (Chinese(p.Title))
                return p.Title;
            string k = Identity(p);
            if (originals.TryGetValue(k, out var known)) return known;
            var indexed = p.Kind=="影视" ? Catalog.LocalFilmTitle(p) : Catalog.BookTitle(p);
            if (indexed != null) return indexed;
            if (p.ReferenceTitle && Chinese(p.Local)) return Reference(p.Local);
            var exact = BuiltName(p);
            if (exact != null) return exact;
            string tr = cached.GetOrAdd(k, _ =>
            {
                try
                {
                    string f = FileName(k);
                    if (File.Exists(f) && new FileInfo(f).Length <= 2048)
                    {
                        string z = File.ReadAllText(f);
                        if (Chinese(z))
                            return z;
                    }
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }

                return "";
            });
            return tr.Length > 0 ? tr : null;
        }

        internal static string Suggested(Pick p)
        {
            var text = Catalog.TitleHint(p);
            return text == null ? null : Reference(text);
        }
        // Filtering a whole directory must not start network or disk lookups for every row.
        internal static string SearchName(Pick p)
        {
            if(p.Kind=="音乐")return null;
            string key=Identity(p);
            if(originals.TryGetValue(key,out var found))return found;
            if(cached.TryGetValue(key,out var saved) && Data.Filled(saved))return saved.Replace("（参考译名）","");
            if(Chinese(p.Local))return p.Local;
            var anchored=p.Kind=="影视" ? Catalog.LocalFilmTitle(p) : Catalog.BookTitle(p);
            return anchored ?? Catalog.TitleHint(p);
        }
        public static string Caption(Pick p) => Known(p) ?? Suggested(p) ?? (Data.Filled(p.Local) ? p.Local : p.Title);
        // A hand-entered title, even when it looks like a published work, is
        // private. A generic list URL does not establish a public catalog item.
        internal static bool PublicTitle(Pick p) =>
            Data.Filled(p.Imdb) || Data.Filled(p.SubjectKey()) ||
            p.Item!=null && (!Catalog.DirectoryOnly(p.Item) || Data.Filled(p.Item.Wikidata));

        public static async Task<string> Get(Pick p, CancellationToken t,bool explicitPublicTitle=false)
        {
            var k = Identity(p);
            var known = Known(p);
            if (known != null)
                return known;
            if(PublicOptions.Offline || !explicitPublicTitle && !PublicTitle(p))return null;
            // Query a linked public edition only.
            if (string.IsNullOrWhiteSpace(p.Title) || Encoding.UTF8.GetByteCount(p.Title) > 500)
                return null;
            await gate.WaitAsync(t).ConfigureAwait(false);
            try
            {
                known = Known(p);
                if (known != null)
                    return known;
                DateTime after;
                if (!explicitPublicTitle && retry.TryGetValue(k, out after) && after > DateTime.UtcNow)
                    return null;
                var z = await Catalog.EditionName(p, t).ConfigureAwait(false);
                if (Chinese(z) && z.Length <= 300)
                {
                    cached[k] = z;
                    Interlocked.Increment(ref revision);
                    try
                    {
                        string file = FileName(k);
                        Directory.CreateDirectory(Path.GetDirectoryName(file));
                        if (!File.Exists(file))
                        {
                            using (var f = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                            using (var wr = new StreamWriter(f))
                                wr.Write(z);
                        }
                    }
                    catch (IOException)
                    {
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }

                    return z;
                }
            }
            catch
            {
                t.ThrowIfCancellationRequested();
            }
            finally
            {
                gate.Release();
            }

            retry[k] = DateTime.UtcNow.AddMinutes(3);
            return null;
        }

        public static TextBlock Label(Pick p, bool online, int size, string color, bool bold = true)
        {
            var b = UI.T(Caption(p), size, color, bold);
            void SourceHint()
            {
                var shown = b.Text;
                b.ToolTip = p.Kind == "音乐" ? p.Title : (p.Title == shown ? "名称：" : "原名：") + p.Title +
                    (shown.Contains("（参考译名）") ? "\n参考译名，不代表发行或出版用名。" : p.PublishedLocalTitle || Chinese(p.Item?.ChineseName) && shown == p.Item.ChineseName ? "\n中文名来自条目或出版/发行目录。" : "");
            }
            SourceHint();
            if (p.Kind == "音乐" || Known(p) != null || !PublicTitle(p))
                return b;
            CancellationTokenSource c = null;
            b.Loaded += async (o, e) =>
            {
                c?.Cancel();
                var mine = new CancellationTokenSource();
                c = mine;
                try
                {
                    var z = online ? await Get(p, mine.Token) : Known(p);
                    if (!mine.IsCancellationRequested)
                    {
                        b.Text = Known(p) ?? z ?? Suggested(p) ?? p.Title;
                        SourceHint();
                    }
                }
                catch (OperationCanceledException)
                {
                }
                finally
                {
                    if (c == mine)
                        c = null;
                    mine.Dispose();
                }
            };
            b.Unloaded += (o, e) => c?.Cancel();
            return b;
        }
    }

    static partial class Catalog
    {
        internal static async Task<string> EditionName(Pick p, CancellationToken t)
        {
            if (p.Kind=="影视") return await FilmTitleById(p,t).ConfigureAwait(false);
            var id = First(p.Item?.Wikidata, G(p.Url, @"^https://www\.wikidata\.org/wiki/(Q\d+)$"));
            if (Is(id, @"^Q[1-9]\d{0,12}$") && PublicOptions.Enabled("www.wikidata.org"))
            try
            {
                var wd = (await Wd(new[] { id }, t).ConfigureAwait(false)).FirstOrDefault(x => S(x, "id") == id);
                if (wd != null && (!Data.Filled(p.Imdb) || Claims(wd, "P345").Contains(p.Imdb)))
                {
                    var labels = Obj(wd, "labels");
                    var label = new[] { "zh-hans", "zh-cn", "zh", "zh-hant", "zh-tw", "zh-hk" }.Select(l => S(Obj(labels, l), "value")).FirstOrDefault(ChineseTitles.Chinese);
                    if (label != null)
                        return label;
                }
            }
            catch { t.ThrowIfCancellationRequested(); } // An unavailable WD label must not suppress an independent edition lookup.

            var work = First(G(p.Url, @"^https://openlibrary\.org/works/(OL\d+W)$"), p.Item?.Ol);
            if (p.Kind != "书籍" || !Is(work, @"^OL\d+W$"))
                return null;
            var parent = p.Item ?? new MatchItem { Kind="书籍", Name=p.Title, Who=p.By, Key="/ol/"+work, Ol=work };
            var edition = await ChineseOpenEdition(parent,t).ConfigureAwait(false);
            return ChineseTitles.Chinese(edition?.Name) ? edition.Name : null;
        }
    }
}
