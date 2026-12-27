using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using static Journal.UI;

namespace Journal
{
    static partial class Catalog
    {
        // Apply the one-time refresh only to albums the user opens.
        const int AlbumCheckVersion=14;
        internal static bool OldAlbumCheck(Snapshot s) => s?.Item!=null &&
            WorkTypes.FromMatch(s.Item)=="专辑" && s.SourcesVersion<AlbumCheckVersion;

        sealed class MusicBusyException : IOException
        {
            internal readonly TimeSpan Wait;
            internal MusicBusyException(TimeSpan delay) { Wait=TimeSpan.FromMilliseconds(Math.Max(1300,delay.TotalMilliseconds+150)); }
        }

        internal static bool NeedsAlbumCredit(MatchItem m) =>
            Data.Filled(EnglishTitle(m)) && !Is(m.Who,"[a-zA-Z]");

        internal static void PreserveAlbumNames(MatchItem detail,MatchItem picked)
        {
            if(picked==null || picked.Key!=detail.Key || WorkTypes.FromMatch(picked)!="专辑")return;
            detail.Aliases=Titles(detail).Concat(Titles(picked)).Distinct().Take(100).ToArray();
            detail.Original=First(detail.Original,picked.Original);
            if(!Data.Filled(detail.Who) || !Is(detail.Who,"[a-zA-Z]") && Is(picked.Who,"[a-zA-Z]"))
                detail.Who=First(picked.Who,detail.Who);
        }

        internal static string ReviewSlug(string text) =>
            Slug(Regex.Replace(Data.NormalizeText(text, NormalizationForm.FormD),@"\p{Mn}",""));

        internal static bool LikelyReview(string url,IEnumerable<string> names,string artist)
        {
            var stem=PitchName(url.TrimEnd('/').Split('/').Last());
            return names.Select(n=>PitchName(PitchBaseTitle(n))).Concat(new[]{PitchName(artist)})
                .Any(n=>Data.Filled(n) && stem.Contains(n));
        }

        internal static void ReconcileAlbumChecks(Snapshot result,List<string> issues)
        {
            if(WorkTypes.FromMatch(result.Item)!="专辑" || result.CheckedSources==null)return;
            if(result.Scores.Any(x=>x.Site=="Pitchfork")){
                issues.RemoveAll(x=>x.StartsWith("Pitchfork ") || x.Contains("相符的 Pitchfork 乐评"));
                result.CheckedSources["Pitchfork"]=result.Scores.Any(x=>x.Site=="Pitchfork" && Data.Filled(x.Via))
                    ? "已取得转引评分，见卡片出处" : "已取得编辑评分";
            }
        }

        internal static bool GroupFits(MatchItem m,Dictionary<string,object> data) =>
            WorkTypes.FromMatch(m)=="专辑" && S(data,"primary-type")=="Album" && QueryExact(m,S(data,"title")) &&
            (!Data.Filled(m.Year)||S(data,"first-release-date").StartsWith(m.Year)) &&
            Rows(data,"artist-credit").Any(a=>SamePerson(m.Who,S(a,"name"))||SamePerson(m.Who,S(Obj(a,"artist"),"name"))||SamePerson(m.Who,S(Obj(a,"artist"),"sort-name")));
        internal static string AlbumMissing(Snapshot s,string site,bool busy){
            if(PublicOptions.Offline)return "离线 · 无快照";
            if(site=="Pitchfork" && busy && s.CheckedSources?.ContainsKey(site)==true)return "查询中…";
            if(site==DiscogsSite && s.CheckedSources?.TryGetValue("Discogs",out var dc)==true && dc.Contains("访问受限"))return "访问受限";
            if(site=="MusicBrainz" && s.CheckedSources?.TryGetValue("乐评目录",out var mb)==true && mb.Contains("暂不可用"))return "暂不可用";
            if(site=="Pitchfork" && s.CheckedSources?.TryGetValue(site,out var pf)==true && pf.Contains("未匹配"))return "未匹配乐评";
            if(site=="NeoDB")return !PublicOptions.Enabled("neodb.social")?"来源已关闭":busy?"查询中…":(s.Status??"").Contains("NeoDB")?"暂未取得":"原站查看";
            if(site!="MusicBrainz")return "原站查看";
            if(!PublicOptions.Enabled("musicbrainz.org"))return "来源已关闭";
            if(busy)return "查询中…";
            return ((s.Status??"").Contains("MusicBrainz 评分暂不可用")||(s.Status??"").Contains("MusicBrainz 评分 暂不可用"))?"暂不可用":"未取得评分";
        }
    }

    partial class Lens
    {
        internal void AlbumTiles(WrapPanel tiles,Snapshot s)
        {
            var m=s.Item;
            string title=FirstText(m.Original,m.Name);
            var q=Uri.EscapeDataString((m.Who+" "+title).Trim());
            var links=new Dictionary<string,string>{
                {"Pitchfork","https://pitchfork.com/search/?types=reviews&q="+q},
                {"豆瓣","https://search.douban.com/music/subject_search?search_text="+Uri.EscapeDataString(m.Name+" "+m.Who)},
                {"NeoDB","https://neodb.social/search?q="+q},
                {"MusicBrainz","https://musicbrainz.org/search?type=release_group&query="+q},
                {Catalog.DiscogsSite,"https://www.discogs.com/search/?type=master&q="+q}
            };
            foreach(var pair in links)
            {
                var site=pair.Key;
                var rating=s.Scores.FirstOrDefault(x=>x.Site==site && Catalog.RatingBelongsTo(m,x,site));
                var saved=rating==null?SavedRating(site,m):null;
                rating=rating??saved;
                var page=site=="豆瓣" ? Catalog.SourcePage(s,site) :
                    site=="NeoDB" && Catalog.NeoKey(m.Key,"音乐") ? m.Page :
                    s.References?.FirstOrDefault(r=>r.Site==site)?.Url;
                if(site=="MusicBrainz" && page==null && Guid.TryParseExact(m.MusicGroup,"D",out var gid))page="https://musicbrainz.org/release-group/"+gid.ToString("D");
                var url=rating?.Url??page??pair.Value;
                tiles.Children.Add(ScoreTile(site,rating,url,()=>{
                    if(site=="豆瓣" && page!=null && rating==null)OpenOriginal(s,site,page);
                    else Browse(owner,url);
                },MissingLabel(site,s.Status??"",Catalog.AlbumMissing(s,site,Working)),rating!=null?null:page!=null?"打开原页 ↗":"原站搜索 ↗",saved!=null));
            }
            foreach(var r in s.Scores.Where(r=>r.Site!="Rate Your Music" && !links.ContainsKey(r.Site) && Catalog.RatingBelongsTo(m,r,r.Site)))
                tiles.Children.Add(ScoreTile(r.Site,r,r.Url,()=>Browse(owner,r.Url)));
            foreach(Button b in tiles.Children) { b.Width=122;b.Padding=new System.Windows.Thickness(8,6,8,7); }
        }
    }
}
