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
        internal static bool PerformerMatches(string a, string b)
        {
            if (!Data.Filled(a) || !Data.Filled(b)) return false;
            if (SearchKey(a)==SearchKey(b)) return true;
            var known=KnownCreator(a,"音乐");
            if (known?.Kind=="音乐" && known==KnownCreator(b,"音乐")) return true;
            // Some catalogs append a Latin spelling to the Chinese artist name.
            const string bilingual = @"^([\p{IsCJKUnifiedIdeographs}·]+)\s+([A-Za-z][A-Za-z .'-]+)$";
            return new[]{G(a,bilingual),G(b,bilingual)}.Where(Data.Filled)
                .Any(part => SearchKey(part)==SearchKey(a) || SearchKey(part)==SearchKey(b));
        }

        internal static bool ReadTrackReview(Snapshot p, string url, string html)
        {
            var m = p.Item;
            if (m.Form!="单曲" || !Is(url,@"^https://pitchfork\.com/reviews/tracks/[a-z0-9-]+/$")) return false;
            foreach (var ld in Structured(html))
            {
                var item=Obj(ld,"itemReviewed");
                if (S(ld,"@type")!="Review" || S(ld,"url").TrimEnd('/')!=url.TrimEnd('/') || S(item,"@type")!="MusicRecording" ||
                    !Titles(m).Any(n=>Norm(S(item,"name"))==Norm(m.Who+":"+n))) continue;
                var by=First(S(Obj(ld,"author"),"name"),Rows(ld,"author").Select(r=>S(r,"name")).FirstOrDefault());
                var excerpt=First(S(ld,"alternativeHeadline"),S(ld,"description"));
                if (excerpt=="" && S(ld,"isAccessibleForFree").Equals("true",StringComparison.OrdinalIgnoreCase))
                    excerpt=S(ld,"reviewBody");
                if (Data.Filled(by) && Data.Filled(excerpt)) Review(p,"Pitchfork",url,"长评",by,S(ld,"headline"),Preview(excerpt));
                else EditorialLink(p,"Pitchfork",url,S(ld,"headline"),"单曲乐评原文");
                return true;
            }
            return false;
        }

        static async Task TrackPress(Snapshot p,CancellationToken t)
        {
            var slug=Slug(p.Item.Who)+"-"+Slug(EnglishTitle(p.Item));
            if (!Is(slug,@"^[a-z0-9]+(?:-[a-z0-9]+)+$")) return;
            var url="https://pitchfork.com/reviews/tracks/"+slug+"/";
            try { ReadTrackReview(p,url,await Html(url,t).ConfigureAwait(false)); }
            catch (MissingPageException) { }
        }

        static async Task<MatchItem> SongWithCollection(MatchItem song,CancellationToken t)
        {
            if (Is(song.CollectionId,@"^[1-9]\d{0,12}$") && Data.Filled(song.CollectionName)) return song;
            var store=song.Storefront=="tw" || !song.Key.StartsWith("/song/") && ChineseTitles.Chinese(song.Name) ? "tw" : "us";
            if (song.Key.StartsWith("/song/"))
            {
                var id=song.Key.Substring(6);
                var data=await Get("https://itunes.apple.com/lookup?country="+store+"&id="+id,t).ConfigureAwait(false);
                var row=Rows(data,"results").FirstOrDefault(r=>S(r,"trackId")==id && S(r,"kind")=="song" &&
                    SearchKey(S(r,"trackName"))==SearchKey(song.Name) && PerformerMatches(song.Who,S(r,"artistName")));
                if (row==null) return null;
                var linked=Data.Copy(song);
                SetCollection(linked,row,store);
                return linked;
            }
            var hits=await AdditionalSearch(song.Name+" "+song.Who,"音乐",t,store).ConfigureAwait(false);
            var albums=hits.Where(m=>SearchKey(m.Name)==SearchKey(song.Name) && PerformerMatches(m.Who,song.Who) &&
                (!Data.Filled(song.Year) || m.Year==song.Year) && AlbumCollection(m))
                .GroupBy(m=>SearchKey(m.CollectionName)).ToList();
            return albums.Count==1 ? albums[0].First() : null;
        }

        static bool AlbumCollection(MatchItem m) => m!=null && Data.Filled(m.CollectionName) && Data.Filled(m.CollectionArtist) &&
            Is(m.CollectionId,@"^[1-9]\d{0,12}$") && !Is(m.CollectionName,@"(?i)\s-\s(?:Single|EP)$");

        internal static void CopyContextReviews(Snapshot song, Snapshot source, bool album)
        {
            foreach (var clip in source.Reviews.Where(c=>c.Kind=="长评").OrderBy(c=>c.LinkOnly).Take(4))
            {
                var copy=Data.Copy(clip);
                if (album) copy.ContextAlbum=source.Item.Name;
                else copy.ContextSingle=source.Item.Name;
                song.Reviews.Add(copy);
            }
        }

        static async Task SongAlbumReviews(Snapshot p,CancellationToken t)
        {
            var song=await SongWithCollection(p.Item,t).ConfigureAwait(false);
            if (!AlbumCollection(song)) return;
            var album=new MatchItem { Kind="音乐", Form="音乐专辑", Name=song.CollectionName, Who=song.CollectionArtist,
                Key="/apple/"+song.CollectionId };
            var edition=new Snapshot { Item=album };
            var albumUrl="https://music.apple.com/"+(song.Storefront=="tw"?"tw":"us")+"/album/"+song.CollectionId;
            LinkRef(p,"Apple Music","所属专辑《"+album.Name+"》",albumUrl);
            try
            {
                var data=await Get(Neo+"/api/catalog/search?category=music&query="+E(album.Name),t).ConfigureAwait(false);
                var verified=Rows(data).Select(row=>new { row, m=FromNeo(row) })
                    .Where(x=>x.m?.Form=="音乐专辑" && Titles(x.m).Any(n=>SearchKey(n)==SearchKey(album.Name)) &&
                        PerformerMatches(album.Who,x.m.Who) &&
                        (Rows(x.row,"external_resources").Any(link=>Is(S(link,"url"),@"^https://music\.apple\.com/[^/?]+/album/(?:[^/?]+/)?"+song.CollectionId+@"/?(?:\?.*)?$")) ||
                        (x.m.Year==song.Year && Data.Filled(song.Year) && S(x.row,"track_list").Split('\n').Any(line=>
                            SearchKey(Regex.Replace(line.Trim(),@"^(?:\d{1,2}[-.])?\d{1,3}[.)、\s]+",""))==SearchKey(song.Name)))))
                    .Select(x=>x.m).FirstOrDefault();
                if (verified!=null)
                {
                    edition.Item=verified;
                    try { await MorePosts(edition,t).ConfigureAwait(false); } catch { t.ThrowIfCancellationRequested(); }
                    if (!edition.Reviews.Any(c=>c.Kind=="长评" && !c.LinkOnly) && Data.Filled(verified.Douban))
                        await ReadDouban(edition,t,true).ConfigureAwait(false);
                }
            }
            catch { t.ThrowIfCancellationRequested(); }
            if (!edition.Reviews.Any(c=>c.Kind=="长评" && !c.LinkOnly))
            {
                try { await MusicPress(edition,t).ConfigureAwait(false); } catch { t.ThrowIfCancellationRequested(); }
            }
            CopyContextReviews(p,edition,true);
        }
    }
}
