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
        static readonly CreatorHit hitchcock = new CreatorHit { Id="Q7374", Kind="影视", Name="阿尔弗雷德·希区柯克", Original="Alfred Hitchcock", Aliases=new[]{"希区柯克","Hitchcock","希治阁","亚弗列希治阁","希区考克"}, Info="英国电影导演 · 1899–1980" };
        static readonly CreatorHit jay = new CreatorHit { Id="300117743", Kind="音乐", Name="周杰伦", Original="Jay Chou", Aliases=new[]{"周董"}, Info="歌手、词曲创作者" };
        static readonly CreatorHit kubrick = new CreatorHit { Id="Q2001", Kind="影视", Name="斯坦利·库布里克", Original="Stanley Kubrick", Info="电影导演 · 1928–1999",
            Aliases = new[]{"库布里克", "史丹利·库布里克", "史丹利·寇比力克", "寇比力克", "史丹利·古碧力克", "古碧力克", "Kubrick"} };
        static readonly CreatorHit[] knownCreators = { hitchcock, jay, kubrick };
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
            if(h==null || h.LocalOnly || !Data.Filled(title) || title.Length>160)return new List<Pick>();
            var mb=Within(14,t,ct=>MusicDirectory(h,title,ct));
            var neo=h.ByReference || h.Ambiguous && !TextOnlyCreator(h)?Task.FromResult(new List<Pick>()):Within(10,t,ct=>SignedCatalog(ForCreditLookup(h),title,ct));
            var songs=(await Task.WhenAll(mb,neo).ConfigureAwait(false)).SelectMany(x=>x);
            return DistinctMusic(songs.Concat(PriorWorks(h).Where(p=>SearchKey(p.Title)==SearchKey(title))).Where(p=>p.Track));
        }
        static async Task<List<Pick>> MusicDirectory(CreatorHit h,string title,CancellationToken t)
        {
            if(h==null || h.LocalOnly || h.Kind!="音乐" || !PublicOptions.Enabled("musicbrainz.org"))return new List<Pick>();
            string Quote(string v)=>"\""+v.Replace("\\"," ").Replace("\""," ")+"\"";
            var artist=First(h.Original,h.Name);if(!Data.Filled(artist))return new List<Pick>();
            var mb=MusicArtistId(h);
            if(mb==null && (h.ByReference || h.Ambiguous || TextOnlyCreator(h) || h.Id?.StartsWith("Q")==true))return new List<Pick>();
            var key=Data.Filled(title)?"recording":"release-group";
            var q=(mb!=null?"arid:"+Guid.ParseExact(mb.Substring(2),"N").ToString("D"):"artist:"+Quote(artist))+
                (Data.Filled(title)?" AND recording:"+Quote(title):"");
            var response=await MusicBrainz(key+"/?query="+E(q)+"&limit=100&fmt=json",t).ConfigureAwait(false);
            return MusicResults(h,title,response);
        }

        internal static List<Pick> MusicResults(CreatorHit h,string title,Json response)
        {
            var result=new List<Pick>();var mb=MusicArtistId(h);
            var track=Data.Filled(title);var key=track?"recording":"release-group";
            var requested=track?new SearchText(title):null;
            string ArtistId(Json row)=>Guid.TryParseExact(S(Obj(row,"artist"),"id"),"D",out var id)?"MB"+id.ToString("N"):null;
            string Credit(Json row)=>First(S(row,"name"),S(Obj(row,"artist"),"name"));
            var rows=Rows(response,key+"s").Select(r=>new{Row=r,Credits=Rows(r,"artist-credit").ToArray()}).ToList();
            if(mb==null)
            {
                // A name search may return several artists. Only an unambiguous solo credit
                // can establish an ID, and a name match must never be cached as a verified link.
                var matches=rows.Where(x=>x.Credits.Length==1 && CreatorNames(h).Keys.Contains(PersonKey(Credit(x.Credits[0]))))
                    .Select(x=>ArtistId(x.Credits[0])).Where(Data.Filled).Distinct().Take(2).ToList();
                if(matches.Count!=1)return result;
                mb=matches[0];
            }
            var ids=new HashSet<Guid>();
            foreach(var x in rows.Where(x=>x.Credits.Any(a=>ArtistId(a)==mb)))
            {
                var r=x.Row;var type=S(r,"primary-type");var name=S(r,"title");
                if(!Data.Filled(name) || !Guid.TryParseExact(S(r,"id"),"D",out var id) ||
                    (!track && type!="Album" && type!="EP" && type!="Single") ||
                    (track && requested.WorkRank(new[]{SearchKey(name)},Array.Empty<string>())<4) || !ids.Add(id))continue;
                var by=string.Join("、",x.Credits.Select(Credit).Where(Data.Filled));
                result.Add(new Pick{Title=name,By=First(by,h.Original,h.Name),Kind="音乐",Form=track||type=="Single"?"单曲":type=="Album"?"专辑":"EP",
                    Year=G(S(r,"first-release-date"),@"^(\d{4})"),Url="https://musicbrainz.org/"+key+"/"+id.ToString("D")});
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

        internal const string HitchcockProjectsSource="https://www.bfi.org.uk/lists/10-best-films-alfred-hitchcock-never-made";
        internal static string ProjectStatus(Pick p)
        {
            if(p.Kind!="影视" || KnownCreator(p.By)!=hitchcock) return null;
            return p.Title=="The Short Night" ? "未拍摄的计划" : p.Title=="Number 13" && p.Year=="1922" ? "未完成影片" : null;
        }

        // Chart rows can share a list URL or have no URL at all. Only a release, recording
        // or provider key is an identifier. A title fallback must preserve the release type.
        static List<Pick> DistinctMusic(IEnumerable<Pick> source)
        {
            var ids=new Dictionary<string,Pick>();
            var rows=new List<Pick>();
            var names=new Dictionary<string,List<Pick>>();
            void KeepDetails(Pick saved,Pick other)
            {
                KeepAliases(saved,other);
                if(!Data.Filled(saved.Year) && Data.Filled(other.Year))saved.Year=other.Year;
            }
            bool Recording(string key)=>key!=null && (key.StartsWith("/song/",StringComparison.Ordinal) ||
                key.StartsWith("/recording/",StringComparison.Ordinal));
            string Stable(Pick p)
            {
                // Use the same validated subject as list lookup. A general chart
                // URL is never an ID. A song has its own ID even on a shared album.
                var subject=p.SubjectKey();
                if(p.Track && Recording(subject))return subject;
                if(Guid.TryParseExact(p.Item?.MusicGroup,"D",out var group) && group!=Guid.Empty)return "/mb/"+group.ToString("D");
                return subject ?? p.Item?.Key ?? "";
            }
            foreach(var p in source)
            {
                var id=Stable(p);
                if(id.Length!=0)id=(p.Album?"专辑":p.Form)+"|"+id;
                if(id.Length!=0 && ids.TryGetValue(id,out var prior))
                {
                    if(prior.Item==null && p.Item!=null && !WorkTypes.ConflictingForms(p.Kind,prior.Form,p.Form))prior.Item=Data.Copy(p.Item);
                    KeepDetails(prior,p);continue;
                }
                if(id.Length!=0)ids[id]=p;
                var key=(p.Album?"专辑":p.Form)+"|"+SearchKey(p.Title);
                if(!names.TryGetValue(key,out var group))names[key]=group=new List<Pick>();
                var other=group.FirstOrDefault(x=>(id.Length==0 || Stable(x).Length==0) &&
                    (!p.Track || Recording(x.SubjectKey())==Recording(p.SubjectKey())) &&
                    (!Data.Filled(x.Year) || !Data.Filled(p.Year) || x.Year==p.Year));
                if(other==null){group.Add(p);rows.Add(p);}
                else if(id.Length!=0)
                {
                    KeepDetails(p,other);
                    rows[rows.IndexOf(other)]=p;
                    group[group.IndexOf(other)]=p;
                }
                else KeepDetails(other,p);
            }
            return rows;
        }

        internal static List<Pick> OrderCredits(CreatorHit h,IEnumerable<Pick> online,List<Pick> local)
        {
            if(h.Kind=="音乐")
            {
                var distinct=DistinctMusic(online.Concat(local));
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
                var slots=new Dictionary<string,List<Pick>>();
                var keys=new Dictionary<Pick,HashSet<string>>();
                HashSet<string> TitlesFor(Pick p){
                    if(!keys.TryGetValue(p,out var titles))keys[p]=titles=new HashSet<string>(new[]{p.Title,p.Local,p.Item?.Original,p.Item?.ChineseName}.Where(Data.Filled).Select(SearchKey).Where(Data.Filled));
                    return titles;
                }
                bool SameBook(Pick a,Pick b)
                {
                    // A chart can store only the subject URL. Distinct editions
                    // must survive even if their title, author and year all match.
                    var left=a.SubjectKey();var right=b.SubjectKey();
                    if(ConflictingKeys(left,right,"书籍"))return false;
                    var x=a.Item ?? (left==null?null:ListCandidate(a));
                    var y=b.Item ?? (right==null?null:ListCandidate(b));
                    bool Edition(MatchItem m)=>m!=null && (m.Key?.StartsWith("/edition/")==true ||
                        DoubanBook(m) || NeoKey(m.Key,"书籍") || Data.Filled(m.Isbn));
                    bool Work(MatchItem m)=>m?.Key?.StartsWith("/ol/")==true || m?.Key?.StartsWith("/wd/")==true;
                    if(Edition(x) && Work(y) || Edition(y) && Work(x))return false;
                    if(Edition(x) && Edition(y))
                    {
                        if(x.Key?.StartsWith("/edition/")==true && y.Key?.StartsWith("/edition/")==true && x.Key!=y.Key)return false;
                        return x.Key==y.Key && SameSnapshotIdentity(x,y) || SameBookEdition(x,y);
                    }
                    bool wd=Data.Filled(x?.Wikidata) && Data.Filled(y?.Wikidata);
                    bool ol=Data.Filled(x?.Ol) && Data.Filled(y?.Ol);
                    if(wd && x.Wikidata!=y.Wikidata)return false;
                    if(ol && x.Ol!=y.Ol)return SameCatalogBook(a,b);
                    if(wd || ol)return true;
                    if(Data.Filled(a.Year) && Data.Filled(b.Year) && a.Year!=b.Year)return false;
                    return TitlesFor(a).Overlaps(TitlesFor(b));
                }
                IEnumerable<string> BookKeys(Pick p)
                {
                    if(p.SubjectKey() is string subject)yield return "id:"+subject;
                    if(Data.Filled(p.Item?.Wikidata))yield return "wd:"+p.Item.Wikidata;
                    if(Data.Filled(p.Item?.Ol))yield return "ol:"+p.Item.Ol;
                    foreach(var title in TitlesFor(p))yield return "n:"+title;
                }
                foreach(var p in local.OrderByDescending(p=>Data.Filled(p.Item?.Ol)).ThenByDescending(p=>ChineseTitles.Chinese(p.Local)).Concat(online))
                {
                    AttachBookName(p);
                    var aliases=BookKeys(p).ToArray();
                    var existing=aliases.Where(slots.ContainsKey).SelectMany(k=>slots[k]).FirstOrDefault(b=>SameBook(b,p));
                    if(existing==null) {existing=p;books.Add(p);}
                    else
                    {
                        KeepAliases(existing,p);
                        if(existing.Item==null && p.Item!=null && Data.Filled(p.Item.Wikidata)) { existing.Item=Data.Copy(p.Item); if(!Data.Filled(existing.Url))existing.Url=p.Url; }
                        if(existing.Initial==null && (Data.Filled(p.Item?.Ol) && existing.Item?.Ol==p.Item.Ol || Data.Filled(p.Item?.Key) && existing.Item?.Key==p.Item.Key)) existing.Initial=p.Initial;
                        if(Data.Filled(existing.Item?.Ol) && existing.Item.Ol==p.Item?.Ol && !Data.Filled(existing.Item.Wikidata)) existing.Item.Wikidata=p.Item.Wikidata;
                        if(!ChineseTitles.Chinese(existing.Local) && ChineseTitles.Chinese(p.Local)){existing.Local=p.Local; keys.Remove(existing);}
                        if(!Data.Filled(existing.Local) && Data.Filled(p.Local)){existing.Local=p.Local;keys.Remove(existing);}
                        if (Data.Filled(existing.Item?.Ol) && existing.Item.Ol==p.Item?.Ol && !AllowedCover(existing.Item.Pic) && AllowedCover(p.Item.Pic))
                            existing.Item.Pic=p.Item.Pic;
                    }
                    foreach(var key in aliases)
                    {
                        if(!slots.TryGetValue(key,out var matches))slots[key]=matches=new List<Pick>();
                        if(!matches.Contains(existing))matches.Add(existing);
                    }
                }
                return books;
            }
            var films=new List<Pick>();
            var seen=new Dictionary<string,List<Pick>>();
            IEnumerable<string> FilmKeys(Pick p)
            {
                if(p.SubjectKey() is string subject)yield return "id:"+subject;
                if(CreditFilmIds(p,out var imdb,out var wiki))
                {
                    if(imdb.Length!=0)yield return "i:"+imdb;
                    if(wiki.Length!=0)yield return "w:"+wiki;
                }
                // A machine translation is a display hint, never proof of identity.
                foreach(var title in new[]{p.Title,p.ReferenceTitle?null:p.Local}.Concat(p.Item?.Aliases??Array.Empty<string>()).Where(Data.Filled))
                    yield return "t:"+SearchKey(title);
            }
            MatchItem LinkedFilm(Pick p,string key)
            {
                if(p.Item!=null)return p.Item;
                return key!=null && (key.StartsWith("/douban/") || key.StartsWith("/bgm/")) ? ListCandidate(p) : null;
            }
            bool SameFilm(Pick x,Pick y,out bool linked)
            {
                linked=false;
                var left=x.SubjectKey();var right=y.SubjectKey();
                if(WorkTypes.ConflictingForms(x.Kind,x.Form,y.Form) ||
                    ConflictingKeys(left,right,"影视"))return false;
                if(LinkedFilm(x,left) is MatchItem a1 && LinkedFilm(y,right) is MatchItem b1 && LinkConflict(a1,b1))return false;
                if(!CreditFilmIds(x,out var xi,out var xw) || !CreditFilmIds(y,out var yi,out var yw))return false;
                bool imdb=xi.Length>0 && yi.Length>0, wiki=xw.Length>0 && yw.Length>0;
                if(imdb && xi!=yi || wiki && xw!=yw)return false;
                linked=imdb || wiki || left!=null && left==right;
                if(linked)return true;
                // Different versions may share a title, including an undated series.
                if(!Data.Filled(x.Year) || !Data.Filled(y.Year))return false;
                if(x.Year==y.Year)return true;
                // Festival and theatrical years can differ. Require the long original title,
                // the localized title and a single verified identifier before joining them.
                return Data.Filled(x.Imdb)!=Data.Filled(y.Imdb) && int.TryParse(x.Year,out var a) &&
                    int.TryParse(y.Year,out var b) && Math.Abs((long)a-b)==1 && SearchKey(x.Title).Length>=12 &&
                    SearchKey(x.Title)==SearchKey(y.Title) && !x.ReferenceTitle && !y.ReferenceTitle && ChineseTitles.Chinese(x.Local) && SearchKey(x.Local)==SearchKey(y.Local);
            }
            foreach(var film in local.OrderByDescending(p=>p.Initial!=null).Concat(online))
            {
                AttachFilmName(film,directory:true);
                var aliases=FilmKeys(film).Distinct().ToArray();
                bool linked=false;
                var known=aliases.Where(seen.ContainsKey).SelectMany(k=>seen[k]).FirstOrDefault(p=>SameFilm(p,film,out linked));
                if(known==null){films.Add(film);known=film;}
                else
                {
                    KeepAliases(known,film);
                    var page=known.SubjectKey();
                    if(linked && known.Item==null && Data.Filled(film.Item?.Key) && !DirectoryOnly(film.Item) &&
                        (page==null || page==film.Item.Key || page.StartsWith("/wd/") || page.StartsWith("/imdb/")))
                        known.Item=LibraryItemCopy(film.Item);
                    if(!Data.Filled(known.Imdb))known.Imdb=film.Imdb??film.Item?.Imdb;
                    if((known.ReferenceTitle || !ChineseTitles.Chinese(known.Local)) && !film.ReferenceTitle && ChineseTitles.Chinese(film.Local))
                    {
                        known.Local=film.Local;
                        known.PublishedLocalTitle=film.PublishedLocalTitle;
                        known.ReferenceTitle=false;
                    }
                    if(!Data.Filled(known.Year))known.Year=film.Year;
                }
                foreach(var key in aliases)
                {
                    if(!seen.TryGetValue(key,out var matches))seen[key]=matches=new List<Pick>();
                    if(!matches.Contains(known))matches.Add(known);
                }
            }
            return films.OrderBy(p=>ProjectStatus(p)!=null).ThenByDescending(p=>p.Initial!=null).ThenByDescending(p=>Data.Filled(p.Imdb) && Data.Filled(p.Year))
                .ThenByDescending(p=>Data.Filled(p.Year)).ToList();
        }
    }
}
