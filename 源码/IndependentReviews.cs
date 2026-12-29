using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Journal
{
    static partial class Catalog
    {
        internal static bool SameCatalogEdition(MatchItem a, MatchItem b)
        {
            if (b==null || a.Kind!=b.Kind) return false;
            bool match=false;
            foreach (var pair in new[]{new[]{a.Imdb,b.Imdb},new[]{a.Douban,b.Douban},new[]{a.Isbn,b.Isbn}})
            {
                if (!Data.Filled(pair[0]) || !Data.Filled(pair[1])) continue;
                if (pair[0]!=pair[1]) return false;
                match=true;
            }
            return match;
        }

        static async Task LinkedReviews(Snapshot p,CancellationToken t)
        {
            var m=p.Item;
            var category=m.Kind=="书籍"?"book":m.Kind=="音乐"?"music":"movie";
            var data=await Get(Neo+"/api/catalog/search?category="+category+"&query="+E(m.Name),t).ConfigureAwait(false);
            var rows=Rows(data).Select(r=>new {row=r,item=FromNeo(r)}).Where(x=>x.item!=null).ToList();
            var matches=rows.Select(x=>x.item).Where(x=>SameCatalogEdition(m,x))
                .GroupBy(x=>x.Key).Select(g=>g.First()).Take(2).ToList();
            if(matches.Count>1)return;
            var linked=matches.SingleOrDefault();
            bool related=linked==null;
            if (related)
            {
                if (m.Form!="单曲" || !Data.Filled(m.Year) || !Data.Filled(m.Who)) return;
                var singles=rows.Where(x=>x.item.Form=="单曲" && x.item.Year==m.Year &&
                    SearchKey(x.item.Name)==SearchKey(m.Name) && PerformerMatches(m.Who,x.item.Who) &&
                    S(x.row,"track_list").Split('\n').Select(line=>System.Text.RegularExpressions.Regex.Replace(
                        line.Trim(),@"^(?:[A-Z]?\d{1,3}[.)、\s]+)?(.+?)(?:\s+\d{1,2}:\d{2})?$","$1")).Any(line=>SearchKey(line)==SearchKey(m.Name)))
                    .Select(x=>x.item).GroupBy(x=>First(x.Douban,x.Key)).Select(g=>g.First()).Take(2).ToList();
                if (singles.Count!=1) return;
                linked=singles[0];
            }
            var edition=new Snapshot { Item=linked };
            try { await MorePosts(edition,t).ConfigureAwait(false); } catch { t.ThrowIfCancellationRequested(); }
            if (Data.Filled(linked.Douban) && linked.Douban!=m.Douban && !edition.Reviews.Any(c=>c.Kind=="长评" && !c.LinkOnly))
            {
                try { await ReadDouban(edition,t,true).ConfigureAwait(false); } catch { t.ThrowIfCancellationRequested(); }
            }
            LinkRef(p,"NeoDB",related ? "相关单曲发行 · "+linked.Year : "同一作品的评论",linked.Page);
            if (related) CopyContextReviews(p,edition,false);
            else p.Reviews.AddRange(edition.Reviews);
        }

        static string EnglishTitle(MatchItem m) => Titles(m).FirstOrDefault(n => Is(Slug(n), @"^[a-z0-9-]+$")) ?? "";

        static async Task DirectCritics(Snapshot p, CancellationToken token)
        {
            var m=p.Item;
            if (m.Kind=="音乐")
            {
                await PitchforkAlbum(p,token).ConfigureAwait(false);
                return;
            }
            var title=EnglishTitle(m);
            if (!Data.Filled(title)) return;
            if (!Is(m.Year,@"^\d{4}$") || m.Form=="剧集 / 动画" || m.Form=="电视剧" || WorkTypes.Normalize(m.Kind,m.Form)=="动漫") return;
            var slug=Slug(title).Replace('-','_');
            foreach (var path in new[]{System.Text.RegularExpressions.Regex.Replace(slug,@"^(?:the|an|a)_",""),slug}.Distinct())
            {
                var url="https://www.rottentomatoes.com/m/"+path;
                try
                {
                    var html=await Html(url,token).ConfigureAwait(false);
                    ReadRotten(p,url,html,new string[0]);
                    if (p.Reviews.Count>0 || p.Scores.Count>0) return;
                }
                catch (HttpRequestException) { token.ThrowIfCancellationRequested(); }
            }
        }

        static async Task AnimeReviews(Snapshot p, CancellationToken token)
        {
            string id=p.Item.Anilist;
            if (!Is(id,@"^[1-9]\d{0,8}$")) return;
            var query=new { query="query($id:Int!){Media(id:$id,type:ANIME){id averageScore reviews(perPage:3,sort:RATING_DESC){nodes{id summary body(asHtml:false) siteUrl user{name}}}}}", variables=new {id=int.Parse(id)} };
            var json=await Get("https://graphql.anilist.co",token,new JavaScriptSerializer().Serialize(query)).ConfigureAwait(false);
            var media=Obj(Obj(json,"data"),"Media");
            if (S(media,"id")!=id) return;
            var avg=Num(S(media,"averageScore"));
            if (avg>0 && avg<=100) Rate(p,"AniList","https://anilist.co/anime/"+id,avg,scale:100);
            foreach (var r in Rows(Obj(media,"reviews"),"nodes"))
            {
                var link=S(r,"siteUrl");
                if (!Is(S(r,"id"),@"^[1-9]\d*$") || link!="https://anilist.co/review/"+S(r,"id")) continue;
                var by=S(Obj(r,"user"),"name");
                if (Data.Filled(by) && Data.Filled(S(r,"body")))
                    Review(p,"AniList",link,"长评",by,"读者长评",Preview(First(S(r,"summary"),S(r,"body"))));
            }
        }
    }
}
