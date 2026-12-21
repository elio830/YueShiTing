using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Json = System.Collections.Generic.Dictionary<string,object>;

namespace Journal
{
    static partial class Catalog
    {
        static readonly CreatorHit hitchcock = new CreatorHit { Id="Q7374", Kind="影视", Name="阿尔弗雷德·希区柯克", Original="Alfred Hitchcock", Info="英国电影导演 · 1899–1980" };
        static readonly CreatorHit jay = new CreatorHit { Id="300117743", Kind="音乐", Name="周杰伦", Original="Jay Chou", Info="歌手、词曲创作者" };
        static readonly CreatorHit kubrick = new CreatorHit { Id="Q2001", Kind="影视", Name="斯坦利·库布里克", Original="Stanley Kubrick", Info="电影导演 · 1928–1999",
            Aliases = new[]{"库布里克", "史丹利·库布里克", "史丹利·寇比力克", "寇比力克", "史丹利·古碧力克", "古碧力克", "Kubrick"} };
        static readonly CreatorHit[] knownCreators = { hitchcock, jay, kubrick };
        static IEnumerable<CreatorHit> AllKnownCreators() => knownCreators.Concat(bookAuthors.Value.Keys).Concat(DirectoryPeople()).GroupBy(h=>h.Kind+"|"+h.Id).Select(g=>g.First());
        internal static CreatorHit KnownCreatorId(string id,string kind) => AllKnownCreators().FirstOrDefault(h=>h.Kind==kind &&
            (h.Id==id || (h.OpenLibraryIds??Array.Empty<string>()).Contains(id)));
        static readonly Lazy<ILookup<string,CreatorHit>> creatorAliases = new Lazy<ILookup<string,CreatorHit>>(() =>
            AllKnownCreators().SelectMany(h => h.Names().Concat(h == hitchcock ? new[] { "希区柯克", "Hitchcock", "希治阁", "亚弗列希治阁" } : Array.Empty<string>()),
                (h,n) => new { Key = PersonKey(n), Hit = h }).ToLookup(x => x.Key, x => x.Hit));
        internal static CreatorHit KnownCreator(string query)
        {
            var matches = creatorAliases.Value[PersonKey(query)].Distinct().Take(2).ToList();
            return matches.Count==1 ? matches[0] : null;
        }
        internal static string[] CreatorKeys(string name)
        {
            var key = PersonKey(name);
            var candidates=creatorAliases.Value[key].Distinct().Take(2).ToList();
            var hit=candidates.Count==1?candidates[0]:null;
            return hit == null ? new[] { key } : creatorAliases.Value.Where(g => g.Contains(hit)).Select(g => g.Key).ToArray();
        }

        static async Task<List<Json>> AppleRows(string request,CancellationToken t)
        {
            try { return Rows(await Get("https://itunes.apple.com/"+request,t).ConfigureAwait(false),"results").ToList(); }
            catch { t.ThrowIfCancellationRequested(); return new List<Json>(); }
        }

        static IEnumerable<Pick> ArtistRows(IEnumerable<Json> rows, string artistId, string store)
        {
            foreach(var r in rows.Where(r=>S(r,"artistId")==artistId))
            {
                bool song=S(r,"kind")=="song" && S(r,"wrapperType")=="track";
                if (!song && (S(r,"wrapperType")!="collection" || S(r,"collectionType")!="Album")) continue;
                var id=S(r,song ? "trackId" : "collectionId");
                var name=S(r,song ? "trackName" : "collectionName");
                if (!Is(id,@"^[1-9]\d{0,12}$") || !Data.Filled(name)) continue;
                var m=new MatchItem { Kind="音乐", Key=(song?"/song/":"/apple/")+id, Name=name, Who=S(r,"artistName"),
                    Form=song || Is(name,@"(?i) - single$") ? "单曲" : Is(name,@"(?i) - EP$") ? "EP" : "音乐专辑",
                    Pic=S(r,"artworkUrl100"), Storefront=store, Year=G(S(r,"releaseDate"),@"^(\d{4})") };
                if (song) SetCollection(m,r,store);
                yield return Pick.From(m);
            }
        }

        static readonly Lazy<List<Pick>> jayArchive=new Lazy<List<Pick>>(()=>{
            using(var reader=new StreamReader(Assets.Open("JayDirectory")))
                return ArtistRows(Rows(Parse(reader.ReadToEnd()),"results"),jay.Id,"tw").ToList();
        });

        static async Task<List<Pick>> ArtistCredits(CreatorHit h,CancellationToken t)
        {
            return await MusicDirectory(h,null,t).ConfigureAwait(false);
        }
        internal static async Task<List<Pick>> MoreArtistSongs(CreatorHit h,string title,CancellationToken t){
            if(!Data.Filled(title))return new List<Pick>();
            var mb=Within(14,t,ct=>MusicDirectory(h,title,ct));
            var neo=Within(10,t,ct=>SignedCatalog(h,title,ct));
            var songs=(await Task.WhenAll(mb,neo).ConfigureAwait(false)).SelectMany(x=>x);
            return songs.Concat(PriorWorks(h).Where(p=>SearchKey(p.Title)==SearchKey(title)))
                .Where(p=>p.Track).GroupBy(p=>p.Item?.Key ?? p.Url ?? p.Title).Select(g=>g.First()).ToList();
        }
        static async Task<List<Pick>> MusicDirectory(CreatorHit h,string title,CancellationToken t){
            var result=new List<Pick>();
            if(!PublicOptions.Enabled("musicbrainz.org")||h==null||h.Kind!="音乐")return result;
            string Quote(string v)=>"\""+v.Replace("\\"," ").Replace("\""," ")+"\"";
            var artist=First(h.Original,h.Name);if(!Data.Filled(artist))return result;
            var track=Data.Filled(title);var key=track?"recording":"release-group";
            var identified=h.Id!=null && h.Id.StartsWith("MB") && h.Id.Length==34;
            var idFilter=identified ? Guid.ParseExact(h.Id.Substring(2),"N").ToString("D") : null;
            var q=(identified ? "arid:"+idFilter : "artist:"+Quote(artist))+(track?" AND recording:"+Quote(title):"");
            var response=await MusicBrainz(key+"/?query="+E(q)+"&limit=50&fmt=json",t).ConfigureAwait(false);
            var names=new HashSet<string>(h.Names().Where(Data.Filled).Select(PersonKey));
            string Id(Json r)=>S(Obj(Rows(r,"artist-credit").First(),"artist"),"id");
            var rows=Rows(response,key+"s").Where(r=>Rows(r,"artist-credit").Count()==1 &&
                (identified ? Id(r)==idFilter : names.Contains(PersonKey(S(Rows(r,"artist-credit").First(),"name"))))).ToList();
            if(rows.Select(Id).Where(Data.Filled).Distinct().Count()!=1)return result;
            foreach(var r in rows){var type=S(r,"primary-type");var name=S(r,"title");var id=S(r,"id");
                if(!Data.Filled(name)||!Is(id,@"^[a-f0-9-]{36}$")||(!track&&!new[]{"Album","EP","Single"}.Contains(type))||(track&&!SearchKey(name).Contains(SearchKey(title))))continue;
                result.Add(new Pick{Title=name,By=artist,Kind="音乐",Form=track||type=="Single"?"单曲":type=="Album"?"专辑":"EP",Year=G(S(r,"first-release-date"),@"^(\d{4})"),Url="https://musicbrainz.org/"+key+"/"+id});
            }
            return result;
        }

        internal static async Task<MatchItem> AppleEdition(MatchItem m,CancellationToken t)
        {
            if(m==null || !Is(m.Key,@"^/apple/[1-9]\d{0,12}$")) return m;
            var saved=KnownAlbumEdition(m);
            if(saved!=null)
            {
                try { return await Detail(saved,t).ConfigureAwait(false); }
                catch { t.ThrowIfCancellationRequested(); return saved; }
            }
            try
            {
                var data=await Get(Neo+"/api/catalog/search?category=music&query="+E(m.Name),t).ConfigureAwait(false);
                var id=m.Key.Substring(7);
                var matches=Rows(data).Where(r=>Rows(r,"external_resources").Any(x=>
                    G(S(x,"url"),@"^https://music\.apple\.com/(?:[a-z]{2}/)?album/(?:[^/?#]+/)?(\d+)/?(?:[?#].*)?$")==id))
                    .Select(FromNeo).Where(n=>n!=null && n.Kind=="音乐").GroupBy(n=>n.Key).ToList();
                if(matches.Count==1) return matches[0].First();
            }
            catch { t.ThrowIfCancellationRequested(); }
            return m;
        }

        static async Task AppleAlbumReviews(Snapshot part,CancellationToken t)
        {
            var linked=await AppleEdition(part.Item,t).ConfigureAwait(false);
            if(!NeoKey(linked.Key,"音乐")) return;
            part.Item=linked;
            Rate(part,"NeoDB",linked.Page,linked.Community,linked.SourceDay,linked.CommunityVotes);
            try { await MorePosts(part,t).ConfigureAwait(false); }
            catch { t.ThrowIfCancellationRequested(); }
            if(Data.Filled(linked.Douban)) await ReadDouban(part,t,true).ConfigureAwait(false);
        }

        // Public cross-references listed on each NeoDB album, kept for catalog outages.
        static MatchItem KnownAlbumEdition(MatchItem m)
        {
            string neo, douban;
            switch(m.Key)
            {
                case "/apple/535739206": neo="7BLjxRO9D5RnjacAird0Ee"; douban="1403307"; break;
                case "/apple/536285027": neo="4xYlCiI2pQAZ6PTs5ozRBN"; douban="2210561"; break;
                default: return null;
            }
            var linked=Data.Copy(m);
            linked.Key="/album/"+neo;
            linked.Douban="https://music.douban.com/subject/"+douban+"/";
            return linked;
        }

        internal static List<Pick> LocalCredits(CreatorHit h)
        {
            if(h.Id==jay.Id && h.Kind==jay.Kind) return OrderCredits(h,PriorWorks(h),jayArchive.Value.Select(p=>Data.Copy(p)).ToList());
            var known = KnownCreatorId(h.Id,h.Kind) ?? h;
            var names = new HashSet<string>(h.Names().Concat(known.Names()).Select(PersonKey));
            var subjects = bookAuthors.Value.TryGetValue(known,out var books) ? books : OfflineWorks(known);
            return Shelves.All.Where(s=>s.Kind==h.Kind).SelectMany(s=>s.Rows.Select(r=>r.Value))
                .Where(p=>Data.Filled(p.By) && (names.Contains(PersonKey(p.By)) || KnownCreator(p.By)==known))
                .Concat(subjects).Concat(PriorWorks(h)).Select(p=>Data.Copy(p)).ToList();
        }

        internal const string HitchcockProjectsSource="https://www.bfi.org.uk/lists/10-best-films-alfred-hitchcock-never-made";
        internal static string ProjectStatus(Pick p)
        {
            if(p.Kind!="影视" || KnownCreator(p.By)!=hitchcock) return null;
            return p.Title=="The Short Night" ? "未拍摄的计划" : p.Title=="Number 13" && p.Year=="1922" ? "未完成影片" : null;
        }

        internal static List<Pick> OrderCredits(CreatorHit h,IEnumerable<Pick> online,List<Pick> local)
        {
            if(h.Kind=="音乐")
            {
                var distinct=online.Concat(local).GroupBy(p=>p.Item?.Key ?? p.Url ?? p.Title).Select(g=>g.First()).ToList();
                // Keep actual recordings ahead of single releases in existing local catalogs.
                var tracks=distinct.Where(p=>p.Track).OrderByDescending(p=>p.Item?.Key?.StartsWith("/song/")==true).ToList();
                var represented=tracks.Where(p=>p.Item!=null).ToLookup(p=>p.Item.CollectionId);
                var albums=distinct.Where(p=>p.Album).OrderByDescending(p=>
                    p.Item?.Key?.StartsWith("/apple/")==true ? represented[p.Item.Key.Substring(7)].Count() : 0).ToList();
                var first=albums.Take(3).Concat(tracks.Take(5)).ToList();
                return first.Concat(distinct.Except(first)).ToList();
            }
            if(h.Kind=="书籍")
            {
                var books=new List<Pick>();
                var keys=new Dictionary<Pick,HashSet<string>>();
                HashSet<string> TitlesFor(Pick p){
                    if(!keys.TryGetValue(p,out var titles))keys[p]=titles=new HashSet<string>(new[]{p.Title,p.Local,p.Item?.Original,p.Item?.ChineseName}.Where(Data.Filled).Select(SearchKey).Where(Data.Filled));
                    return titles;
                }
                foreach(var p in local.OrderByDescending(p=>Data.Filled(p.Item?.Ol)).ThenByDescending(p=>ChineseTitles.Chinese(p.Local)).Concat(online))
                {
                    var existing=books.FirstOrDefault(b=>
                        Data.Filled(b.Item?.Wikidata) && Data.Filled(p.Item?.Wikidata) ? b.Item.Wikidata==p.Item.Wikidata :
                        Data.Filled(b.Item?.Ol) && Data.Filled(p.Item?.Ol) ? b.Item.Ol==p.Item.Ol : TitlesFor(b).Overlaps(TitlesFor(p)));
                    if(existing==null) books.Add(p);
                    else
                    {
                        if(existing.Item==null && p.Item!=null && Data.Filled(p.Item.Wikidata)) { existing.Item=Data.Copy(p.Item); if(!Data.Filled(existing.Url))existing.Url=p.Url; }
                        if(existing.Initial==null && (Data.Filled(p.Item?.Ol) && existing.Item?.Ol==p.Item.Ol || Data.Filled(p.Item?.Key) && existing.Item?.Key==p.Item.Key)) existing.Initial=p.Initial;
                        if(Data.Filled(existing.Item?.Ol) && existing.Item.Ol==p.Item?.Ol && !Data.Filled(existing.Item.Wikidata)) existing.Item.Wikidata=p.Item.Wikidata;
                        if(!ChineseTitles.Chinese(existing.Local) && ChineseTitles.Chinese(p.Local)){existing.Local=p.Local; keys.Remove(existing);}
                        if(!Data.Filled(existing.Local) && Data.Filled(p.Local)){existing.Local=p.Local;keys.Remove(existing);}
                        if (Data.Filled(existing.Item?.Ol) && existing.Item.Ol==p.Item?.Ol && !AllowedCover(existing.Item.Pic) && AllowedCover(p.Item.Pic))
                            existing.Item.Pic=p.Item.Pic;
                    }
                }
                return books;
            }
            var films=new List<Pick>();
            foreach(var film in local.OrderByDescending(p=>p.Initial!=null).Concat(online))
            {
                var known=films.FirstOrDefault(p=>Data.Filled(film.Url) && film.Url.StartsWith("https://www.wikidata.org/wiki/Q") && film.Url==p.Url || film.Same(p) || h==kubrick && (!Data.Filled(film.Imdb) || !Data.Filled(p.Imdb)) &&
                    (SearchKey(p.Title)==SearchKey(film.Title) || Data.Filled(p.Local) && SearchKey(p.Local)==SearchKey(film.Local)));
                if(known==null) { films.Add(film); continue; }
                if(!Data.Filled(known.Imdb)) known.Imdb=film.Imdb;
                if(!ChineseTitles.Chinese(known.Local)&&ChineseTitles.Chinese(film.Local))known.Local=film.Local;
                if(!Data.Filled(known.Year)&&film.Url==known.Url&&Data.Filled(film.Url))known.Year=film.Year;
            }
            return films.OrderBy(p=>ProjectStatus(p)!=null).ThenByDescending(p=>p.Initial!=null).ThenByDescending(p=>Data.Filled(p.Imdb) && Data.Filled(p.Year))
                .ThenByDescending(p=>Data.Filled(p.Year)).ToList();
        }
    }
}
