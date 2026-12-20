using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Json = System.Collections.Generic.Dictionary<string,object>;

namespace Journal
{
    static partial class Catalog
    {
        internal static Json PitchPageData(string html)
        {
            var start=Regex.Match(html,@"window\.__PRELOADED_STATE__\s*=\s*\{",RegexOptions.None,TimeSpan.FromSeconds(1));
            if(!start.Success)return null;
            int first=start.Index+start.Length-1, depth=0;
            bool quoted=false, escape=false;
            for(int i=first;i<html.Length && i-first<2400000;i++)
            {
                char c=html[i];
                if(quoted)
                {
                    if(escape)escape=false;
                    else if(c=='\\')escape=true;
                    else if(c=='"')quoted=false;
                }
                else if(c=='"')quoted=true;
                else if(c=='{')depth++;
                else if(c=='}' && --depth==0)
                {
                    try { return Obj(Obj(Parse(html.Substring(first,i-first+1)),"transformed"),"review"); }
                    catch(ArgumentException){return null;}
                    catch(InvalidOperationException){return null;}
                }
            }
            return null;
        }

        internal static string PitchName(string name) => Pick.Norm(Regex.Replace(Plain(name ?? ""), @"\b(and)\b|&", "and", RegexOptions.IgnoreCase));
        static bool PitchArtist(string a,string b) => PitchName(a)==PitchName(b) ||
            PitchName(Regex.Replace(a ?? "", @"^the\s+", "", RegexOptions.IgnoreCase))==
            PitchName(Regex.Replace(b ?? "", @"^the\s+", "", RegexOptions.IgnoreCase));
        static string PitchBaseTitle(string name) => Regex.Replace(Plain(name ?? ""),
            @"\s*[\[(][^\])]*(?:deluxe|remaster|anniversary|reissue|expanded)[^\])]*[\])]\s*$", "", RegexOptions.IgnoreCase).Trim();
        static bool PitchTitle(string a,string b) => PitchName(a)==PitchName(b) || PitchName(PitchBaseTitle(a))==PitchName(PitchBaseTitle(b));

        internal static IEnumerable<string> PitchSearchLinks(string html,IEnumerable<string> names)
        {
            var keys=names.Where(Data.Filled).Select(n=>PitchName(PitchBaseTitle(n))).Where(Data.Filled).ToArray();
            return Regex.Matches(html,@"(?:https://pitchfork\.com)?(/reviews/albums/[a-z0-9-]+/)",RegexOptions.None,TimeSpan.FromSeconds(1))
                .Cast<Match>().Select(m=>"https://pitchfork.com"+m.Groups[1].Value).Distinct()
                .OrderByDescending(u=>keys.Any(k=>PitchName(u.Split('/').Where(Data.Filled).Last()).Contains(k))).Take(6);
        }

        static IEnumerable<Json> PitchReviews(Json data)
        {
            if(S(data,"@type")=="Review" || Arr(data,"@type").OfType<string>().Contains("Review"))yield return data;
            foreach(var item in Rows(data,"@graph"))
                if(S(item,"@type")=="Review" || Arr(item,"@type").OfType<string>().Contains("Review"))yield return item;
        }

        internal static async Task PitchforkAlbum(Snapshot p,CancellationToken t,bool separateEditorial=false)
        {
            if(WorkTypes.FromMatch(p.Item)!="专辑" || !Data.Filled(p.Item.Who))return;
            var names=AlbumNames(p.Item);
            var artists=new[]{p.Item.Who};
            bool Complete() => p.Scores.Any(r=>r.Site=="Pitchfork") && p.Reviews.Any(c=>c.Site=="Pitchfork"&&!c.LinkOnly);
            var attempted=new HashSet<string>();
            bool restricted=false, failed=false;
            void Failed(Exception e)
            {
                t.ThrowIfCancellationRequested();
                if(e is MissingPageException)return;
                if(e is AccessRestrictedException)restricted=true;
                else failed=true;
            }
            string artist=ReviewSlug(p.Item.Who), album=ReviewSlug(First(EnglishTitle(p.Item),AlbumSearchTitle(p.Item)));
            if(Is(artist,@"^[a-z0-9-]+$") && Is(album,@"^[a-z0-9-]+$"))
            {
                var direct="https://pitchfork.com/reviews/albums/"+artist+"-"+album+"/";
                attempted.Add(direct);
                try { ReadPitch(p,direct,await Html(direct,t).ConfigureAwait(false),names,artists); }
                catch(Exception e) { Failed(e); }
                if(Complete())return;
            }
            // Search accepts accents and non-Latin titles; only guessed URL slugs require ASCII.
            var title=PitchBaseTitle(First(EnglishTitle(p.Item),AlbumSearchTitle(p.Item)));
            foreach(var query in new[]{p.Item.Who+" "+title,title}.Distinct())
            {
                try
                {
                    var html=await Html("https://pitchfork.com/search/?types=reviews&q="+E(query),t).ConfigureAwait(false);
                    foreach(var link in PitchSearchLinks(html,names).Where(u=>LikelyReview(u,names,p.Item.Who)).Where(attempted.Add).Take(4))
                    {
                        try { ReadPitch(p,link,await Html(link,t).ConfigureAwait(false),names,artists); }
                        catch(Exception e) { Failed(e); }
                        if(Complete())return;
                    }
                }
                catch(Exception e) { Failed(e); }
            }
            if(!separateEditorial) try
            {
                var entity=await FindAlbumEntity(p.Item,t).ConfigureAwait(false);
                if(entity!=null)
                {
                    var page=await WikiHtml(entity,t).ConfigureAwait(false);
                    var via="https://en.wikipedia.org/wiki/"+E(WikiTitle(entity).Replace(' ','_'));
                    await PitchLinks(p,ArticleUrls(page,PitchUrl),page,via,names,artists,t).ConfigureAwait(false);
                }
            }
            catch(Exception e) { Failed(e); }
            if(!p.Scores.Any(r=>r.Site=="Pitchfork") && !p.Reviews.Any(c=>c.Site=="Pitchfork"))
                p.Status=p.References?.Any(r=>r.Site=="Pitchfork" && r.Label.StartsWith("其他年份"))==true ? "Pitchfork 评测年份不同，未套用分数" : restricted ? "Pitchfork 访问受限，尚未核实是否有乐评" : failed ? "Pitchfork 检索未完成，部分来源暂不可用" :
                    "Pitchfork 未匹配到对应乐评";
        }
    }
}
