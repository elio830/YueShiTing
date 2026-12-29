using System;

namespace Journal
{
    static partial class Catalog
    {
        // A local key describes the title, creator, form and year. It can be
        // shared by unrelated provider IDs. Keep those IDs until SameResult
        // has had a chance to decide whether the two candidates agree.
        internal static string CandidateKey(MatchItem m) =>
            string.Join("\u001f", m.Kind, m.Key, m.Form, m.Imdb, m.Wikidata, m.Douban,
                m.Bgm, m.Anilist, m.MusicGroup, m.Recording, m.Rym, m.Discogs, m.Ol, m.Isbn,
                m.BookWork, m.NeoBook, m.Goodreads);

        // The only persistent key types here already exist in validated
        // journals. Store a recording on its own, never as a release group.
        internal static string RecordingUrl(MatchItem m) =>
            m?.Kind == "音乐" && WorkTypes.FromMatch(m) == "单曲" && Guid.TryParseExact(m.Recording, "D", out var id) && id != Guid.Empty
                ? "https://musicbrainz.org/recording/" + id.ToString("D") : null;

        internal static string StoreRegion(string region) => Is(region, @"\A[a-z]{2}\z") ? region : "us";

        static string StoreRegionFromLink(string input)
        {
            var text = LookupTitle(input);
            if (!text.Contains("://")) text = "https://" + text.TrimStart('/');
            return Uri.TryCreate(text, UriKind.Absolute, out var uri) &&
                (uri.Host == "music.apple.com" || uri.Host == "books.apple.com")
                    ? StoreRegion(G(uri.AbsolutePath, @"^/([a-z]{2})/").ToLowerInvariant()) : "us";
        }

        static string AppleReference(Uri uri, string path)
        {
            var page = System.Text.RegularExpressions.Regex.Match(path,
                @"^/[a-z]{2}/(song|album)/(?:[^/?#]+/)?([1-9][0-9]{0,12})$");
            if (!page.Success) return "";
            var id = page.Groups[2].Value;
            string song = null;
            foreach (var arg in uri.Query.TrimStart('?').Split('&'))
            {
                if (!arg.StartsWith("i=", StringComparison.Ordinal)) continue;
                if (song != null || page.Groups[1].Value != "album" || !Is(arg.Substring(2), @"^[1-9][0-9]{0,12}$")) return "";
                song = arg.Substring(2);
            }
            if (song != null) return "/song/" + song;
            return (page.Groups[1].Value == "song" ? "/song/" : "/apple/") + id;
        }

        static bool AcceptListLink(Pick p, string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (key.StartsWith("/wd/") || key.StartsWith("/bgm/")) return true;
            if (key.StartsWith("/imdb/")) return p.Kind == "影视" && (!Data.Filled(p.Imdb) || key == "/imdb/" + p.Imdb);
            if (key.StartsWith("/ebook/") || key.StartsWith("/isbn/") || key.StartsWith("/ol/") || key.StartsWith("/edition/")) return p.Kind == "书籍";
            if (key.StartsWith("/douban/")) return key.StartsWith("/douban/" + SiteHost(p.Kind) + "/");
            if (p.Kind == "音乐")
            {
                if (key.StartsWith("/mb/")) return true;
                if (key.StartsWith("/recording/") || key.StartsWith("/song/")) return !p.Album && p.Form != "EP";
                if (key.StartsWith("/apple/")) return !p.Track;
                if (key.StartsWith("/rym/"))
                {
                    bool album = key.Contains("/release/album/");
                    bool single = key.Contains("/release/single/");
                    bool ep = key.Contains("/release/ep/");
                    return p.Album ? album : p.Track ? single : p.Form == "EP" ? ep : album || single || ep;
                }
                if (p.Track) return false;
            }
            return NeoKey(key, p.Kind);
        }

        internal static string ListLink(Pick p)
        {
            if (!Data.Filled(p.Url)) return null;
            var key = p.PageReference();
            return AcceptListLink(p, key) ? key : null;
        }

        // Imported TSVs can have an empty IMDb column and only a link. Use
        // the very same typed reference for list previews and title search.
        // An explicit source already on a saved item always has priority.
        static MatchItem WithListLink(Pick p, MatchItem m)
        {
            if (m?.Key == null || !m.Key.StartsWith("/local/", StringComparison.Ordinal)) return m;
            string key = ListLink(p);
            if (key == null) return m;
            var parts = key.Split('/');
            var id = parts[parts.Length - 1];
            bool Other(string value) => Data.Filled(value) && !string.Equals(id, value, StringComparison.OrdinalIgnoreCase);
            switch (parts[1])
            {
                case "imdb": if (Other(m.Imdb)) return m; m.Imdb = id; break;
                case "bgm": if (Other(m.Bgm)) return m; m.Bgm = id; break;
                case "wd": if (Other(m.Wikidata)) return m; m.Wikidata = id; if (p.Kind != "书籍") return m; break;
                case "ol": if (Other(m.Ol)) return m; m.Ol = id; break;
                case "isbn": if (!Data.Filled(m.Isbn)) m.Isbn = id; return m;
                case "douban":
                    var page = ReferencePage(key);
                    if (Data.Filled(m.Douban) && DbPage(m, m.Douban) != page) return m;
                    m.Douban = page;
                    break;
                case "mb":
                    if (!Data.Filled(m.MusicGroup) && !Data.Filled(m.Recording)) m.MusicGroup = id;
                    return m;
                case "recording":
                    if (!Data.Filled(m.Recording) && !Data.Filled(m.MusicGroup)) { m.Recording = id; m.Form = "单曲"; }
                    return m;
                case "rym": if (!Data.Filled(m.Rym)) m.Rym = key.Substring(5); return m;
                case "song": case "apple": case "ebook":
                    if (parts[1] == "song") m.Form = "单曲";
                    m.Storefront = StoreRegionFromLink(p.Url);
                    break;
            }
            if (ValidKey(key, p.Kind)) m.Key = key;
            return m;
        }

        static MatchItem ListCandidate(Pick p) =>
            WithListLink(p, p.Item == null ? LocalItem(p) : LibraryItemCopy(p.Item));

        internal static bool ConflictingKeys(string a, string b, string kind)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b) || a == b ||
                a.StartsWith("/local/", StringComparison.Ordinal) || b.StartsWith("/local/", StringComparison.Ordinal)) return false;
            int i = a.IndexOf('/', 1);
            if (i > 0 && b.IndexOf('/', 1) == i && string.CompareOrdinal(a, 0, b, 0, i) == 0) return true;
            if (kind == "音乐")
            {
                bool Recording(string value) => value.StartsWith("/recording/", StringComparison.Ordinal);
                bool Group(string value) => value.StartsWith("/mb/", StringComparison.Ordinal);
                if (Recording(a) && Group(b) || Group(a) && Recording(b)) return true;
                bool Song(string value) => value.StartsWith("/song/", StringComparison.Ordinal);
                bool Album(string value) => value.StartsWith("/apple/", StringComparison.Ordinal) ||
                    value.StartsWith("/album/", StringComparison.Ordinal);
                if (Song(a) && Album(b) || Album(a) && Song(b)) return true;
            }
            return kind == "影视" && NeoKey(a, kind) && NeoKey(b, kind);
        }
    }

    public partial class Pick
    {
        // Imported lists may repeat a general chart URL for many unrelated
        // works. Only a recognized subject page counts as its own identifier.
        internal string SubjectKey()
        {
            if (Data.Filled(Item?.Key) && !Item.Key.StartsWith("/local/", StringComparison.Ordinal)) return Item.Key;
            if (Catalog.RecordingUrl(Item) is string recording) return "/recording/" + recording.Substring(recording.LastIndexOf('/') + 1);
            return Catalog.ListLink(this);
        }

        internal string PreviewKey()
        {
            if (Item != null && Data.Filled(Item.Key)) return Catalog.CandidateKey(Item) + "\u001f" + Imdb + "\u001f" +
                (Item.Key.StartsWith("/local/", StringComparison.Ordinal) ? SubjectKey() : null);
            var subject = SubjectKey();
            string key = Data.Filled(Imdb) ? "/imdb/" + Imdb : subject ??
                string.Join("\u001f", Form, Norm(Title), Norm(By), Year, Url);
            return Kind + "\u001f" + key;
        }

        // Cache only the parsed URL. Form, kind and the saved IDs can be
        // corrected later, so check compatibility on every use.
        volatile Tuple<string, string> parsedPage;
        internal string PageReference()
        {
            string url = Url;
            if (!Data.Filled(url)) return null;
            var last = parsedPage;
            if (last != null && last.Item1 == url) return last.Item2;
            var key = Catalog.ReferenceKey(url);
            parsedPage = Tuple.Create(url, key);
            return key;
        }

        // A list row can hold only a URL while the saved record uses a
        // different provider and keeps the same ID in a secondary field.
        // Use these IDs for both indexed lookup and final equality.
        System.Collections.Generic.IEnumerable<string> OtherIds()
        {
            var m = Item;
            string film = Data.Filled(Imdb) ? Imdb : m?.Imdb;
            if (Kind == "影视" && Data.Filled(film)) yield return "/imdb/" + film;
            if (ReleaseGroup is string group) yield return "/mb/" + group;
            if (m == null) yield break;
            if (Data.Filled(m.Bgm)) yield return "/bgm/" + m.Bgm;
            if (Data.Filled(m.Wikidata) && (Kind == "影视" || m.Key?.StartsWith("/wd/") == true))
                yield return "/wd/" + m.Wikidata;
            if (Data.Filled(m.Douban) && Catalog.DbPage(m, m.Douban) is string db)
                yield return Catalog.ReferenceKey(db);
            if (Kind == "音乐" && Data.Filled(m.Rym) && Catalog.RymPage(m.Rym) is string page)
                yield return "/rym/" + page;
            if (Kind == "书籍" && Data.Filled(m.Isbn) && Catalog.EditionIsbn(m.Isbn) is string isbn)
                yield return "/isbn/" + isbn;
        }

        bool? CompareLink(string key)
        {
            if (key == null || Item == null && !Data.Filled(Imdb) && Kind != "音乐") return null;
            foreach (var id in OtherIds())
            {
                if (key == id) return true;
                if (Catalog.ConflictingKeys(key, id, Kind)) return false;
            }
            return null;
        }

        // null means no shared authority decided; keep the legacy spelling
        // fallback for a record that predates catalog links.
        bool? ByIdentity(Pick other)
        {
            var movie = Data.Filled(Imdb) ? Imdb : Item?.Imdb;
            var second = Data.Filled(other.Imdb) ? other.Imdb : other.Item?.Imdb;
            if (Kind == "影视" && Data.Filled(movie) && Data.Filled(second)) return movie == second;
            if (Kind == "音乐" && ReleaseGroup is string group && other.ReleaseGroup is string otherGroup)
                return group == otherGroup;
            var a = Item;
            var b = other.Item;
            if (a != null && b != null)
            {
                if (Catalog.LinkConflict(a, b)) return false;
                if (Kind == "书籍")
                {
                    if (Data.Filled(a.Ol) && Data.Filled(b.Ol) && a.Ol != b.Ol ||
                        Data.Filled(a.Wikidata) && Data.Filled(b.Wikidata) && a.Wikidata != b.Wikidata) return false;
                    if (Catalog.DoubanBook(a) && Catalog.DoubanBook(b)) return Catalog.SameBookEdition(a, b);
                }
            }
            var left = SubjectKey();
            var right = other.SubjectKey();
            if (left != null && left == right) return true;
            if (Catalog.ConflictingKeys(left, right, Kind)) return false;
            var direct = other.CompareLink(left);
            var reverse = CompareLink(right);
            if (direct == false || reverse == false) return false;
            if (direct == true || reverse == true) return true;
            if (a != null && b != null)
            {
                if (Data.Filled(a.Key) && a.Key == b.Key) return true;
                if (Kind == "影视" && Data.Filled(a.Wikidata) && a.Wikidata == b.Wikidata) return true;
                if (Data.Filled(a.Bgm) && a.Bgm == b.Bgm) return true;
            }
            return null;
        }
    }
}
