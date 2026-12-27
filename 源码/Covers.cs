using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media.Imaging;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Journal
{
    static partial class Catalog
    {
        internal static bool AllowedCover(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https" ||
                !u.IsDefaultPort || u.UserInfo.Length != 0) return false;
            var path = u.AbsolutePath;
            return u.Host == "neodb.social" && path.StartsWith("/m/") || u.Host == "lain.bgm.tv" ||
                u.Host == "m.media-amazon.com" && path.StartsWith("/images/M/") ||
                Is(u.Host, @"^is\d+(-ssl)?\.mzstatic\.com$") && path.StartsWith("/image/thumb/") ||
                Is(u.Host, @"^img\d*\.doubanio\.com$") && Is(path, @"^/(view/|[sml]pic/)") ||
                u.Host == "covers.openlibrary.org" && (Is(path, @"^/b/id/[1-9]\d*-[SML]\.jpg$") ||
                    u.Query == "?default=false" && Is(path, @"^/b/isbn/(?:97[89]\d{10}|\d{9}[\dX])-[SML]\.jpg$"));
        }

        internal const int ArtworkLimit = 8 * 1024 * 1024;
        internal static string CoverSizeUrl(string url, bool large)
        {
            if (!AllowedCover(url)) return null;
            var u = new Uri(url);
            if (u.Host == "m.media-amazon.com")
                return Regex.Replace(url, @"\._V1(?:_[^./?]+)?_\.jpg(?=\?|$)", large ? "._V1_UX1200_.jpg" : "._V1_UX320_.jpg");
            if (large && u.Host.EndsWith(".mzstatic.com",StringComparison.Ordinal))
                return Regex.Replace(url, @"/\d+x\d+bb(?=\.[a-zA-Z]+(?:\?|$))", "/1200x1200bb");
            if (large && Is(u.Host,@"^img\d*\.doubanio\.com$"))
                return Regex.Replace(url,@"/view/subject/[sm]/public/","/view/subject/l/public/").Replace("/spic/","/lpic/");
            if (large && u.Host == "lain.bgm.tv") return Regex.Replace(url,@"/pic/cover/[scm]/","/pic/cover/l/");
            if (large && u.Host == "covers.openlibrary.org") return Regex.Replace(url,@"-[SM]\.jpg(?=\?|$)","-L.jpg");
            return url;
        }

        static async Task<byte[]> DownloadCover(string url, CancellationToken token, bool large = false)
        {
            if (!AllowedCover(url)) return null;
            var preferred = CoverSizeUrl(url,large);
            byte[] bytes;
            try { bytes = await Bytes(preferred, token, seconds:14, limit:large ? ArtworkLimit : 3500000).ConfigureAwait(false); }
            catch when (preferred != url && !token.IsCancellationRequested)
            { bytes = await Bytes(url, token, seconds:6, limit:large ? ArtworkLimit : 3500000).ConfigureAwait(false); }
            var image = Pictures.Read(bytes,1200);
            if (image.PixelWidth <= 1 || image.PixelHeight <= 1) return null;
            if (!large) return Pictures.Thumbnail(bytes);
            var encoder = new JpegBitmapEncoder { QualityLevel = 94 };
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var output = new MemoryStream()) { encoder.Save(output); return output.ToArray(); }
        }

        internal static string EditionIsbn(string raw)
        {
            if (!Data.Filled(raw)) return null;
            var isbn = Regex.Replace(raw, @"[-\s]", "").ToUpperInvariant();
            if (Is(isbn, @"^\d{9}[\dX]$") && isbn.Select((c,i) => (10-i) * (c=='X' ? 10 : c-'0')).Sum() % 11 == 0)
            {
                var prefix = "978" + isbn.Substring(0,9);
                return prefix + (10 - prefix.Select((c,i) => (i%2==0 ? 1 : 3) * (c-'0')).Sum() % 10) % 10;
            }
            return Is(isbn, @"^97[89]\d{10}$") && isbn.Select((c,i) => (i%2==0 ? 1 : 3) * (c-'0')).Sum() % 10 == 0 ? isbn : null;
        }

        internal static string DoubanEditionIsbn(MatchItem m, string html)
        {
            var page = DbPage(m, m.Douban);
            if (m.Kind != "书籍" || page == null || DbPage(m, Meta(html, "og:url")) != page) return null;
            var candidates = Structured(html).Where(x => DbPage(m, S(x,"url")) == page)
                .Select(x => S(x,"isbn")).Concat(new[] { Meta(html, "book:isbn") })
                .Select(EditionIsbn).Where(Data.Filled).Distinct().ToArray();
            return candidates.Length == 1 && (!Data.Filled(m.Isbn) || EditionIsbn(m.Isbn) == candidates[0]) ? candidates[0] : null;
        }

        static async Task<(byte[] Bytes, string Url, string Isbn)> BookEditionCover(MatchItem m, CancellationToken token,
            bool large = false, Task<string> doubanPage = null)
        {
            var seen = new HashSet<string>();
            var isbn = EditionIsbn(m.Isbn);
            async Task<byte[]> Try(string url)
            {
                if (!AllowedCover(url) || !seen.Add(url)) return null;
                try { return await DownloadCover(url, token, large).ConfigureAwait(false); }
                catch { token.ThrowIfCancellationRequested(); return null; }
            }
            if(NeoBookImage(m))return (await Try(m.Pic).ConfigureAwait(false),m.Pic,isbn);
            var db = DbPage(m,m.Douban);
            if(db!=null)
            {
                var url=BookImage(m.Pic);
                if(url==null && doubanPage==null)
                {
                    try
                    {
                        var copy=Data.Copy(m);
                        if(ReadBookSubject(copy,await Html(db,token).ConfigureAwait(false)))
                        {
                            url=BookImage(copy.Pic);
                            isbn=EditionIsbn(copy.Isbn);
                        }
                    }
                    catch { token.ThrowIfCancellationRequested(); }
                }
                // Never borrow another printing's cover, even if it shares an ISBN.
                if(url==null)return (null,null,isbn);
                var big=CoverSizeUrl(url,true);
                var image=await Try(big).ConfigureAwait(false) ?? await Try(url).ConfigureAwait(false);
                return (image,big,isbn);
            }
            var bytes=await Try(m.Pic).ConfigureAwait(false);
            if(bytes!=null)return (bytes,m.Pic,isbn);
            var fallback = isbn == null ? null : "https://covers.openlibrary.org/b/isbn/" + isbn + "-M.jpg?default=false";
            bytes = await Try(fallback).ConfigureAwait(false);
            return (bytes,bytes==null ? null : fallback,isbn);
        }


        internal static async Task<byte[]> BookThumbnail(MatchItem m,bool online,CancellationToken t)
        {
            if(NeoBookImage(m)){
                // Key by the complete URL so a new printing never reuses an earlier cover.
                string key;
                using(var hash=System.Security.Cryptography.SHA256.Create())
                    key=BitConverter.ToString(hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(m.Pic))).Replace("-","");
                var path=Path.Combine(CacheDir,"NeoDB书封",key+".jpg");
                try{
                    if(File.Exists(path) && new FileInfo(path).Length<=120000){
                        var saved=File.ReadAllBytes(path);
                        if(Pictures.Safe(saved)!=null)return saved;
                    }
                }catch(IOException){}catch(UnauthorizedAccessException){}
                if(!online || !PublicOptions.Enabled("neodb.social"))return null;
                var thumb=await DownloadCover(m.Pic,t).ConfigureAwait(false);
                if(thumb!=null)try{
                    var dir=Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllBytes(path,thumb);
                    foreach(var old in dir.GetFiles("*.jpg").OrderByDescending(f=>f.LastWriteTimeUtc).Skip(480))old.Delete();
                }catch(IOException){}catch(UnauthorizedAccessException){}
                return thumb;
            }
            if(online && m.Pic!=null && m.Pic.StartsWith("https://covers.openlibrary.org/"))return await DownloadCover(m.Pic,t).ConfigureAwait(false);
            if(NeoKey(m.Key,"书籍"))return null;
            var image=BookImage(m.Pic);
            var page=DbPage(m,m.Douban);
            if(page==null)return null;
            if(image==null && online)
            {
                var copy=Data.Copy(m);
                if(ReadBookSubject(copy,await Html(page,t).ConfigureAwait(false)))image=BookImage(copy.Pic);
            }
            if(image==null)return null;
            var name=G(new Uri(image).AbsolutePath,@"/(s\d+)\.(?:jpg|png|webp)$");
            var cache=name=="" ? null : Path.Combine(CacheDir,"豆瓣书封",new Uri(page).Segments.Last().TrimEnd('/')+"-"+name+".jpg");
            if(cache!=null)
            {
                try
                {
                    var file=new FileInfo(cache);
                    if(file.Exists && file.Length<=120000)
                    {
                        var saved=File.ReadAllBytes(cache);
                        if(Pictures.Safe(saved)!=null)return saved;
                    }
                }
                catch(IOException){} catch(UnauthorizedAccessException){}
            }
            if(!online)return null;
            var medium=Regex.Replace(image,@"/view/subject/[ls]/public/","/view/subject/m/public/");
            foreach(var url in new[]{medium,image}.Distinct())
            {
                byte[] bytes;
                try { bytes=await DownloadCover(url,t).ConfigureAwait(false); }
                catch { t.ThrowIfCancellationRequested();continue; }
                if(bytes==null)continue;
                if(cache!=null)
                {
                    try
                    {
                        var dir=Directory.CreateDirectory(Path.GetDirectoryName(cache));
                        File.WriteAllBytes(cache,bytes);
                        foreach(var old in dir.GetFiles("*.jpg").OrderByDescending(f=>f.LastWriteTimeUtc).Skip(480))old.Delete();
                    }
                    catch(IOException){} catch(UnauthorizedAccessException){}
                }
                return bytes;
            }
            return null;
        }

        internal static bool UsablePoster(string url) => AllowedCover(url) && PublicCatalogHandler.Allowed(new Uri(url));
        static string PosterFile(Pick p) => p.Kind=="影视" && Is(p.Imdb,@"^tt\d{6,12}$")
            ? Path.Combine(CacheDir,"影视缩略图",p.Imdb+".jpg") : null;
        internal static byte[] CachedPoster(Pick p)
        {
            var path=PosterFile(p);
            try {
                if(path!=null && File.Exists(path) && new FileInfo(path).Length<=120000){
                    var bytes=File.ReadAllBytes(path);
                    if(Pictures.Safe(bytes)!=null)return bytes;
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
            return null;
        }
        internal static async Task<byte[]> DirectoryArtwork(Pick p,CancellationToken t,MatchItem resolved=null)
        {
            t.ThrowIfCancellationRequested();
            if(p.Kind=="影视" && Data.Filled(p.Imdb) && Data.Filled(p.Item?.Imdb) && p.Item.Imdb!=p.Imdb)return null;
            var url=p.Item?.Pic;
            if(DoubanBook(p.Item))return await BookThumbnail(p.Item,true,t).ConfigureAwait(false);
            if(!UsablePoster(url) && resolved!=null && CoverMatch(p,resolved))url=resolved.Pic;
            if(!UsablePoster(url) && Is(p.Imdb,@"^tt\d{6,12}$") && (resolved==null || p.Item!=null))
                url=(await AdditionalSearch(p.Imdb,"影视",t).ConfigureAwait(false)).FirstOrDefault(m=>UsablePoster(m.Pic))?.Pic;
            if(!AllowedCover(url) && p.Kind=="书籍")url=await OpenLibraryArtwork(p.Item?.Ol,t).ConfigureAwait(false);
            if(!UsablePoster(url))return null;
            var bytes=await DownloadCover(url,t).ConfigureAwait(false);
            t.ThrowIfCancellationRequested();
            var path=PosterFile(p);
            if(bytes!=null && path!=null){
                try {
                    var dir=Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllBytes(path,bytes);
                    foreach(var old in dir.GetFiles("tt*.jpg").Where(f=>Is(f.Name,@"^tt\d{6,12}\.jpg$")).OrderByDescending(f=>f.LastWriteTimeUtc).Skip(480))old.Delete();
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
            return bytes;
        }

        static async Task<string> OpenLibraryArtwork(string id,CancellationToken t)
        {
            if (!Is(id,@"^OL[1-9]\d*[WM]$")) return null;
            var entry=Parse(System.Text.Encoding.UTF8.GetString(await Bytes("https://openlibrary.org/"+
                (id.EndsWith("W")?"works/":"books/")+id+".json",t,seconds:6).ConfigureAwait(false)));
            var cover=Arr(entry,"covers").Select(Convert.ToString).FirstOrDefault(n=>Is(n,@"^[1-9]\d*$"));
            return cover==null ? null : "https://covers.openlibrary.org/b/id/"+cover+"-M.jpg";
        }

        static readonly Lazy<ILookup<string,Pick>> filmCovers = new Lazy<ILookup<string,Pick>>(() =>
            Shelves.Index(Shelves.Public.SelectMany(s => s.Rows.Select(r => r.Value))
                .Where(p => p.Kind == "影视" && Data.Filled(p.Imdb))));

        internal static bool CoverMatch(Pick p, MatchItem candidate)
        {
            if (candidate.Kind != p.Kind) return false;
            if (Data.Filled(p.Imdb) && Data.Filled(candidate.Imdb)) return p.Imdb == candidate.Imdb;
            if (Data.Filled(p.Item?.Key) && p.Item.Key == candidate.Key) return true;
            if (Data.Filled(p.Item?.Douban) && Data.Filled(candidate.Douban)) return p.Item.Douban == candidate.Douban;
            if (p.Kind == "书籍" && (Data.Filled(p.Item?.Isbn) || Data.Filled(p.Item?.Douban)))
                return EditionIsbn(p.Item.Isbn) is string isbn && EditionIsbn(candidate.Isbn) == isbn;
            if (Data.Filled(p.Year) && Data.Filled(candidate.Year) && p.Year != candidate.Year) return false;
            return p.Same(Pick.From(candidate));
        }

        internal static bool ArtworkCanRetry(MatchItem m) => AllowedCover(m.Pic) || Data.Filled(m.Imdb) ||
            Data.Filled(m.Bgm) || Data.Filled(m.Ol) || DbPage(m,m.Douban) != null || EditionIsbn(m.Isbn) != null ||
            NeoKey(m.Key,m.Kind) || m.Key.StartsWith("/apple/") || m.Key.StartsWith("/song/") ||
            m.Kind=="音乐" && WorkTypes.FromMatch(m)=="专辑" && Is(m.Year,@"^\d{4}$") && Data.Filled(m.Who);

        // A detail panel already reads these pages. Share the verified, in-memory
        // results for this collection only, including failures and empty images.
        internal sealed class CoverLookups
        {
            internal Task<Dictionary<string,object>> Bangumi;
            internal bool NeoChecked;
            internal Task<MatchItem> LateDetail;
        }

        internal static async Task<byte[]> FindCover(Pick p, MatchItem item, CancellationToken token, bool large = false, bool confirmedOnly = false, CoverLookups lookups=null)
        {
            var attempted = new HashSet<string>();
            byte[] small = null;
            async Task<byte[]> TryImage(Func<Task<string>> locate)
            {
                try
                {
                    token.ThrowIfCancellationRequested();
                    var url = await locate().ConfigureAwait(false);
                    if (AllowedCover(url) && attempted.Add(url))
                    {
                        var hit = await DownloadCover(url, token, large).ConfigureAwait(false);
                        if (large && hit != null && Pictures.Safe(hit,1200) is BitmapSource b && Math.Max(b.PixelWidth,b.PixelHeight) < 450)
                        {
                            if (small == null || hit.Length > small.Length) small = hit;
                            return null;
                        }
                        return hit;
                    }
                }
                catch { token.ThrowIfCancellationRequested(); }
                return null;
            }

            bool exactBook = p.Kind == "书籍" && (Data.Filled(item.Isbn) || DbPage(item,item.Douban) != null);
            byte[] bytes;
            if (p.Kind == "书籍")
            {
                var edition = await BookEditionCover(item, token, large).ConfigureAwait(false);
                bytes = edition.Bytes;
                if(DoubanBook(item))return bytes;
                if (bytes != null) return bytes;
            }
            bytes = p.Kind == "书籍" ? null : await TryImage(() => Task.FromResult(item.Pic)).ConfigureAwait(false);
            if (bytes != null) return bytes;
            if (p.Kind == "影视")
            {
                var id = First(item.Imdb, p.Imdb);
                if (!Data.Filled(id) && !confirmedOnly)
                {
                    var ids = p.MatchKeys().SelectMany(key => filmCovers.Value[key]).Where(p.Same)
                        .Select(match => match.Imdb).Distinct().Take(2).ToList();
                    if (ids.Count == 1) id = ids[0];
                }
                if (Is(id, @"^tt\d{6,12}$"))
                {
                    bytes = await TryImage(async () => (await AdditionalSearch(id, "影视", token).ConfigureAwait(false))
                        .FirstOrDefault(m => m.Imdb == id)?.Pic).ConfigureAwait(false);
                    if (bytes != null) return bytes;
                }
            }
            if (Is(item.Bgm, @"^[1-9]\d{0,9}$"))
            {
                bytes = await TryImage(async () => S(Obj(await SourceTraffic.WaitFor(
                    lookups?.Bangumi ?? CheckedBgm(item.Bgm,item.Kind,token),token).ConfigureAwait(false),
                    "images"), large ? "large" : "common")).ConfigureAwait(false);
                if (bytes != null) return bytes;
            }
            if(lookups?.LateDetail!=null)
            {
                bytes=await TryImage(async ()=>{
                    var detail=await SourceTraffic.WaitFor(lookups.LateDetail,token).ConfigureAwait(false);
                    return SameSnapshotIdentity(item,detail) ? detail.Pic : null;
                }).ConfigureAwait(false);
                if(bytes!=null)return bytes;
            }
            else if (NeoKey(item.Key,item.Kind) && lookups?.NeoChecked!=true)
            {
                bytes = await TryImage(async () => FromNeo(await Get(Neo+"/api"+item.Key,token).ConfigureAwait(false))?.Pic).ConfigureAwait(false);
                if (bytes != null) return bytes;
            }
            var ol = First(item.Ol, G(p.Url, @"^https://openlibrary\.org/works/(OL\d+W)/?$"));
            if (p.Kind == "书籍" && Is(ol, exactBook ? @"^OL\d+M$" : @"^OL\d+[WM]$"))
            {
                bytes = await TryImage(() => OpenLibraryArtwork(ol,token)).ConfigureAwait(false);
                if (bytes != null) return bytes;
            }
            if (Is(item.Key, @"^/(song|apple|ebook)/[1-9]\d{0,12}$"))
            {
                var id = item.Key.Split('/').Last();
                bytes = await TryImage(async () =>
                {
                    var result = await Get("https://itunes.apple.com/lookup?country="+StoreRegion(item.Storefront)+"&id="+id,token).ConfigureAwait(false);
                    return S(Rows(result,"results").FirstOrDefault(r => S(r,item.Key.StartsWith("/apple/") ? "collectionId" : "trackId")==id),"artworkUrl100");
                }).ConfigureAwait(false);
                if (bytes != null) return bytes;
            }

            if (confirmedOnly || exactBook)
            {
                if (p.Album && Is(item.Year,@"^\d{4}$"))
                    return await TryImage(async () => (await FindOriginalAlbum(item,token).ConfigureAwait(false))?.Pic).ConfigureAwait(false);
                return small;
            }

            var title = First(p.Title, item.Original, item.Name);
            if (!Data.Filled(title)) return null;
            List<MatchItem> matches;
            if (p.Kind == "音乐")
            {
                var query = title + " " + p.By;
                matches = p.Track ? await AdditionalSearch(query,p.Kind,token).ConfigureAwait(false)
                    : await DirectSearch(query,p.Kind,token).ConfigureAwait(false);
                foreach (var m in matches.Where(m => CoverMatch(p,m)).OrderBy(m => m.Year))
                {
                    bytes = await TryImage(() => Task.FromResult(m.Pic)).ConfigureAwait(false);
                    if (bytes != null) return bytes;
                }
            }
            matches = await Search(p.Kind == "书籍" ? First(p.Local,title) : title, p.Kind, token).ConfigureAwait(false);
            foreach (var m in matches.Where(m => CoverMatch(p,m)))
            {
                bytes = await TryImage(() => Task.FromResult(m.Pic)).ConfigureAwait(false);
                if (bytes != null) return bytes;
            }
            return small;
        }
    }
}
