using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace Journal
{
    static partial class Catalog
    {
        internal static bool ReferenceInput(string q) => ReferenceKey(q)!=null;

        // null means a normal title. An unrecognised link is never forwarded as a title to another site.
        internal static string ReferenceKey(string q)
        {
            if(string.IsNullOrWhiteSpace(q))return null;
            var text=Data.NormalizeText(LookupTitle(q), NormalizationForm.FormKC).Trim();
            if(text.Length>2048)return "";
            if(text.Length<4 && text.StartsWith("Q",StringComparison.OrdinalIgnoreCase) && TryCreatorReference(text,out _,out _))return "";
            if((text.Contains("?") || text.Contains("#")) &&
                Is(text,@"(?i)^(?:OL\d+[AWM]|Q\d+|MB[a-f0-9-]{32,}|tt\d{6,}|(?:bgm|bangumi)[\s:#]*\d+|(?:ISBN(?:-1[03])?[\s:]*)?[0-9X -]{10,})[?#]"))return "";
            if(text.StartsWith("MB",StringComparison.OrdinalIgnoreCase) &&
                (Guid.TryParseExact(text.Substring(2),"N",out _) || Guid.TryParseExact(text.Substring(2),"D",out _)) ||
                text.StartsWith("OL",StringComparison.OrdinalIgnoreCase) && Is(text,@"(?i)^OL[1-9][0-9]{0,12}A$"))return "";
            if(!text.Any(char.IsDigit) && !text.Contains("/") && !text.StartsWith("www.",StringComparison.OrdinalIgnoreCase))return null;
            if(text.Contains("://") || Is(text,@"(?i)^(?:www\.|//|(?:[a-z0-9-]+\.)+[a-z]{2,}/)"))
            {
                if(!text.Contains("://"))text="https://"+text.TrimStart('/');
                if(!Uri.TryCreate(text,UriKind.Absolute,out var uri) || !uri.IsDefaultPort || uri.UserInfo!="" ||
                    (uri.Scheme!="https" && uri.Scheme!="http") || text.Contains("\\"))return "";
                var path=uri.AbsolutePath.TrimEnd('/');
                switch(uri.Host)
                {
                    case "www.imdb.com":case "imdb.com":case "m.imdb.com":
                        return Is(path,@"^/title/tt[0-9]{6,12}$")?"/imdb/"+path.Substring(7):"";
                    case "www.wikidata.org":case "wikidata.org":
                        return Is(path,@"^/(?:wiki|entity)/Q[1-9][0-9]{0,12}$")?"/wd/"+path.Split('/')[2]:"";
                    case "bgm.tv":case "bangumi.tv":case "chii.in":
                        return Is(path,@"^/subject/[1-9][0-9]{0,9}$")?"/bgm/"+path.Substring(9):"";
                    case "openlibrary.org":
                        if(Is(path,@"^/works/OL[1-9][0-9]{0,12}W(?:/[^/]+)?$"))return "/ol/"+path.Split('/')[2];
                        if(Is(path,@"^/books/OL[1-9][0-9]{0,12}M(?:/[^/]+)?$"))return "/edition/"+path.Split('/')[2];
                        return path.StartsWith("/isbn/") && QueryIsbn(path.Substring(6)) is string number?"/isbn/"+number:"";
                    case "m.douban.com":
                        return Is(path,@"^/(?:movie|book|music)/subject/[1-9][0-9]{0,11}$")?"/douban"+path.Replace("/subject/","/"):"";
                    case "movie.douban.com":case "book.douban.com":case "music.douban.com":
                        return Is(path,@"^/subject/[1-9][0-9]{0,11}$")?"/douban/"+uri.Host.Split('.')[0]+"/"+path.Substring(9):"";
                    case "musicbrainz.org":
                        if(path.StartsWith("/recording/") && Guid.TryParseExact(path.Substring(11),"D",out var rec) && rec!=Guid.Empty)
                            return "/recording/"+rec.ToString("D");
                        return path.StartsWith("/release-group/") && Guid.TryParseExact(path.Substring(15),"D",out var id) && id!=Guid.Empty ? "/mb/"+id.ToString("D"):"";
                    case "music.apple.com":return AppleReference(uri,path);
                    case "books.apple.com":
                        var book=G(path,@"^/[a-z]{2}/book/(?:[^/?#]+/)?id([1-9][0-9]{0,12})$");
                        return Data.Filled(book)?"/ebook/"+book:"";
                    case "rateyourmusic.com":case "www.rateyourmusic.com":
                        return RymPage("https://rateyourmusic.com"+path) is string release ? "/rym/"+release : "";
                    case "neodb.social":
                        return Data.Kinds.Any(kind=>NeoKey(path,kind))?path:"";
                    default:return "";
                }
            }
            if(Is(text,@"(?i)^tt[0-9]{6,12}$"))return "/imdb/"+text.ToLowerInvariant();
            if(Is(text,@"(?i)^Q[1-9][0-9]{2,12}$"))return "/wd/"+text.ToUpperInvariant();
            if(Is(text,@"(?i)^OL[1-9][0-9]{0,12}[WM]$"))return (text.ToUpperInvariant().EndsWith("M")?"/edition/":"/ol/")+text.ToUpperInvariant();
            var bgm=G(text,@"(?i)^(?:bgm|bangumi)[\s:#]*([1-9][0-9]{0,9})$");
            if(Data.Filled(bgm))return "/bgm/"+bgm;
            if(QueryIsbn(text) is string isbn)return "/isbn/"+isbn;
            return Is(text,@"(?i)^isbn(?:-1[03])?[\s:]*[0-9X -]+$")?"":null;
        }

        static string ReferencePage(string key)
        {
            if(key.StartsWith("/wd/"))return "https://www.wikidata.org/wiki/"+key.Substring(4);
            if(key.StartsWith("/mb/"))return "https://musicbrainz.org/release-group/"+key.Substring(4);
            if(!key.StartsWith("/douban/"))return null;
            var parts=key.Split('/');
            return "https://"+parts[2]+".douban.com/subject/"+parts[3]+"/";
        }

        static bool ReferenceMatch(string key,MatchItem m)
        {
            if(m==null || string.IsNullOrEmpty(key))return false;
            if(key==m.Key)return true;
            switch(key.Split('/')[1])
            {
                case "bgm":return m.Bgm==key.Substring(5);
                case "imdb":return m.Kind=="影视" && m.Imdb==key.Substring(6);
                case "wd":return m.Wikidata==key.Substring(4);
                case "ol":return m.Kind=="书籍" && m.Ol==key.Substring(4) && !m.Key.StartsWith("/edition/");
                case "isbn":return m.Kind=="书籍" && Data.Filled(m.Isbn) && EditionIsbn(m.Isbn)==key.Substring(6);
                case "douban":return Data.Filled(m.Douban) && DbPage(m,m.Douban)==ReferencePage(key);
                case "mb":return m.Kind=="音乐" && string.Equals(m.MusicGroup,key.Substring(4),StringComparison.OrdinalIgnoreCase);
                case "recording":return m.Kind=="音乐" && string.Equals(m.Recording,key.Substring(11),StringComparison.OrdinalIgnoreCase);
                case "rym":return m.Kind=="音乐" && RymPage(m.Rym)==key.Substring(5);
                default:return false;
            }
        }

        static List<MatchItem> LocalReference(string key,string kind,CancellationToken t)
        {
            var result=new List<MatchItem>();
            if(key=="")return result;
            void Add(MatchItem item)
            {
                if(item!=null && (kind==null || kind==item.Kind) && !result.Any(old=>SameResult(old,item)))
                    result.Add(CopyCandidate(item));
            }
            foreach(var m in RecalledSearch(t))if(ReferenceMatch(key,m))Add(m);
            if(key.StartsWith("/bgm/") && (kind==null || kind=="影视"))
                foreach(var m in AnimeTitles.Value.Where(m=>m.Key==key))Add(m);
            string imdb=key.StartsWith("/imdb/")?key.Substring(6):null;
            var needle=key.StartsWith("/rym/") ? "/release/" : key.StartsWith("/isbn/") ? "/isbn/" :
                key.Substring(key.LastIndexOf('/')+1);
            var imported=Shelves.Imported.SelectMany(s=>s.Rows).Select(r=>r.Value);
            var picks=imported.Concat(PriorTitleIndex().Select(x=>x.Item1)).Concat(LocalTitles.Value);
            foreach(var p in picks)
            {
                t.ThrowIfCancellationRequested();
                if(kind!=null && p.Kind!=kind)continue;
                // Only parse a URL when it could contain this reference. Large
                // installed catalogs contain thousands of unrelated URLs.
                if(!(imdb!=null && imdb==p.Imdb || ReferenceMatch(key,p.Item) ||
                    p.Url?.IndexOf(needle,StringComparison.OrdinalIgnoreCase)>=0)) continue;
                var m=ListCandidate(p);
                if(m.Kind=="影视" && Data.Filled(m.Imdb) && localFilmCredits.Value.TryGetValue(m.Imdb,out var by))m.Who=by;
                if(ReferenceMatch(key,m))Add(m);
            }
            return result;
        }

        internal static bool LocalLinkOnly(string key) => key.StartsWith("/rym/") ||
            key.StartsWith("/ebook/") || key.StartsWith("/apple/") || key.StartsWith("/song/");

        static async Task<List<MatchItem>> ResolveReference(string key,string kind,CancellationToken t,Action<List<MatchItem>> firstOnline,List<MatchItem> local)
        {
            var result=local ?? await Task.Run(()=>LocalReference(key,kind,t),t).ConfigureAwait(false);
            t.ThrowIfCancellationRequested();
            if(key=="" || PublicOptions.Offline || result.Count>0 && !key.StartsWith("/isbn/"))return result;
            var parts=key.Split('/');
            var id=parts.Last();
            var jobs=new List<Task<List<MatchItem>>>();
            bool Accept(string k)=>kind==null || kind==k;
            void Source(string host,Func<CancellationToken,Task<List<MatchItem>>> lookup)
            {
                if(PublicOptions.Enabled(host))jobs.Add(Within(12,t,lookup));
            }
            if(parts[1]=="isbn" && Accept("书籍"))
            {
                Source("openlibrary.org",ct=>IsbnLookup(id,ct));
                Source("neodb.social",ct=>NeoMatches(id,"书籍",ct,7));
            }
            else if(parts[1]=="imdb" && Accept("影视"))
            {
                Source("neodb.social",ct=>NeoMatches(id,"影视",ct,7));
                Source("query.wikidata.org",ct=>WikiReference(key,id,ct));
            }
            else if(key.StartsWith("/douban/movie/") && Accept("影视"))Source("query.wikidata.org",ct=>WikiReference(key,id,ct));
            else if(parts[1]=="wd")Source("www.wikidata.org",ct=>WikiReference(key,id,ct));
            else if((parts[1]=="edition" || parts[1]=="ol") && Accept("书籍"))Source("openlibrary.org",ct=>DirectItem(ct));
            else if(parts[1]=="bgm")Source("api.bgm.tv",ct=>DirectItem(ct));
            else if((parts[1]=="mb" || parts[1]=="recording") && Accept("音乐"))Source("musicbrainz.org",ct=>DirectItem(ct));
            else if(Data.Kinds.Any(k=>Accept(k) && NeoKey(key,k)))Source("neodb.social",ct=>DirectItem(ct));

            // The URL, tracking parameters and fragments never leave this process. Only typed IDs reach the existing catalog APIs.
            async Task<List<MatchItem>> DirectItem(CancellationToken token)
            {
                MatchItem m;
                if(parts[1]=="bgm")m=BangumiItem(await Get(BgmApi+"/v0/subjects/"+id,token).ConfigureAwait(false));
                else if(parts[1]=="edition")m=Edition(await Get("https://openlibrary.org/books/"+id+".json",token).ConfigureAwait(false));
                else if(parts[1]=="ol")m=OpenLibraryWork(await Get("https://openlibrary.org/works/"+id+".json",token).ConfigureAwait(false));
                else if(parts[1]=="mb" || parts[1]=="recording"){
                    bool recording=parts[1]=="recording";
                    var row=await MusicBrainz((recording?"recording/":"release-group/")+id+"?inc=artist-credits&fmt=json",token).ConfigureAwait(false);
                    var title=S(row,"title");var form=recording?"Single":S(row,"primary-type");
                    var who=string.Join("、",Rows(row,"artist-credit").Select(c=>S(c,"name")).Where(Data.Filled).Take(32));
                    if(S(row,"id")!=id || !Data.Filled(title) || !Data.Filled(who) || !Is(form,@"^(?:Album|Single|EP)$"))return new List<MatchItem>();
                    m=LocalItem(new Pick{Kind="音乐",Title=title,By=who,Form=form=="Album"?"专辑":form=="Single"?"单曲":"EP",Year=G(S(row,"first-release-date"),@"^(\d{4})")});
                    if(recording)m.Recording=id;
                    else m.MusicGroup=id;
                }
                else m=FromNeo(await Get(Neo+"/api"+key,token).ConfigureAwait(false));
                if(m==null || !Accept(m.Kind) || !ReferenceMatch(key,m))return new List<MatchItem>();
                m.Validate(m.Kind);
                return new List<MatchItem>{m};
            }
            // An ISBN or IMDb ID must match exactly before it can appear. Show the
            // first verified hits while slower sources finish, keeping source priority
            // and deduplication identical for the final result and the saved page.
            if(firstOnline!=null && jobs.Count>1)
            {
                var pending=new List<Task<List<MatchItem>>>(jobs);
                var preview=result.Select(CopyCandidate).ToList();
                while(pending.Count>1)
                {
                    var done=await Task.WhenAny(pending).ConfigureAwait(false);
                    pending.Remove(done);
                    var rows=await done.ConfigureAwait(false);
                    t.ThrowIfCancellationRequested();
                    int count=preview.Count;
                    foreach(var m in rows)
                        if(Accept(m.Kind) && ReferenceMatch(key,m) && !preview.Any(old=>SameResult(old,m)))
                            preview.Add(CopyCandidate(m));
                    if(preview.Count!=count)firstOnline(preview.Select(CopyCandidate).ToList());
                }
            }
            foreach(var m in (await Task.WhenAll(jobs).ConfigureAwait(false)).SelectMany(items=>items))
                if(Accept(m.Kind) && ReferenceMatch(key,m) && !result.Any(old=>SameResult(old,m)))result.Add(m);
            t.ThrowIfCancellationRequested();
            if(result.Count>0)RememberSearch(key,kind,null,result,reference:true);
            return result;
        }

        static MatchItem BangumiItem(Json d)
        {
            var id=S(d,"id");var type=S(d,"type");var name=First(S(d,"name_cn"),S(d,"name"));
            if(!Is(id,@"^[1-9][0-9]{0,9}$") || !Data.Filled(name) || !Is(type,@"^[1236]$"))return null;
            return new MatchItem{Key="/bgm/"+id,Bgm=id,Name=name,Original=S(d,"name"),
                ChineseName=type=="3"?null:S(d,"name_cn"),Kind=type=="1"?"书籍":type=="3"?"音乐":"影视",
                Form=type=="2"?"动画":type=="6"?"影视":type=="1"?"书籍":"音乐",Year=G(S(d,"date"),@"^(\d{4})"),Pic=S(Obj(d,"images"),"common")};
        }

        static async Task<List<MatchItem>> WikiReference(string key,string id,CancellationToken t)
        {
            var result=new List<MatchItem>();Json w;
            if(key.StartsWith("/wd/"))
                w=(await Wd(new[]{id},t,true).ConfigureAwait(false)).FirstOrDefault(e=>S(e,"id")==id);
            else w=await FilmEntity(new MatchItem{Kind="影视",Imdb=key.StartsWith("/imdb/")?id:null,Douban=ReferencePage(key)},t).ConfigureAwait(false);
            if(w==null)return result;
            var role=Claims(w,"P57").Any()?"P57":Claims(w,"P50").Any()?"P50":Claims(w,"P175").Any()?"P175":null;
            var kind=role=="P57"?"影视":role=="P50"?"书籍":"音乐";
            var cn=EntityName(w,"zh-hans","zh","zh-hant");
            var title=First(EntityName(w,"en"),cn,EntityNames(w).FirstOrDefault());
            if(role==null || !Data.Filled(title))return result;
            var labels=await Partial(()=>Wd(Claims(w,role).Take(2),t),t).ConfigureAwait(false);
            var who=string.Join("、",labels.Where(p=>Claims(w,role).Contains(S(p,"id"))).Select(p=>EntityName(p,"zh-hans","zh","en")).Where(Data.Filled));
            var m=LocalItem(new Pick{Kind=kind,Form=kind,Title=title,Local=cn,By=who,Year=ReleaseYears(w).OrderBy(s=>s).FirstOrDefault()});
            m.Aliases=EntityNames(w).Take(75).ToArray();
            m.Wikidata=S(w,"id");
            if(kind=="书籍"){
                m.Key="/wd/"+m.Wikidata;
                var ol=RefId(w,"P648");if(Is(ol,@"^OL[1-9][0-9]{0,12}W$"))m.Ol=ol;
            }
            if(kind=="影视"){
                var imdb=RefId(w,"P345");
                if(Is(imdb,@"^tt[0-9]{6,12}$")){m.Imdb=imdb;m.Key="/imdb/"+imdb;}
                if(key.StartsWith("/douban/movie/") && RefId(w,"P4529")==id)m.Douban=ReferencePage(key);
            }
            if(ReferenceMatch(key,m)){m.Validate(kind);result.Add(m);}
            return result;
        }
    }
}
