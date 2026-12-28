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
        // MusicBrainz IDs distinguish namesakes even when they have no Apple artist ID.
        static async Task<List<CreatorHit>> ArtistNames(string q,CancellationToken t)
        {
            var result=new List<CreatorHit>();
            var json=await MusicBrainz("artist/?query="+E("artist:\""+q.Replace("\\"," ").Replace("\""," ")+"\"")+"&limit=12&fmt=json",t).ConfigureAwait(false);
            foreach(var row in Rows(json,"artists")){
                if(!Guid.TryParseExact(S(row,"id"),"D",out var id) || !Data.Filled(S(row,"name")))continue;
                var names=Rows(row,"aliases").Select(x=>S(x,"name")).Where(Data.Filled).Distinct().Take(60).ToArray();
                var hit=new CreatorHit{Kind="音乐",Id="MB"+id.ToString("N"),Name=S(row,"name"),
                    Original=S(row,"sort-name"),Aliases=names,Info=string.Join(" · ",
                        new[]{"MusicBrainz",S(row,"type"),S(row,"country"),S(row,"disambiguation")}.Where(Data.Filled))};
                if(PersonRank(new SearchText(q),hit)>0)result.Add(hit);
            }
            return result;
        }

        internal static bool CreditMatches(CreatorHit h,string raw)
        {
            if(!Data.Filled(raw))return false;
            var name=raw.Trim();
            var aliases=h.Names().Where(Data.Filled).Select(PersonKey).Where(x=>x.Length>=2).Distinct().ToArray();
            // Never treat an abbreviated surname or a substring as independent evidence.
            if(aliases.Length==0)return false;
            if(h.Kind=="书籍")
            {
                foreach(var credit in Byline(Plain(name),h.Kind))
                {
                    if(credit.Person!=null && Data.Filled(h.Id) && !TextOnlyCreator(h))
                    {
                        if(SamePerson(h,credit.Person))return true;
                        continue;
                    }
                    var key=PersonKey(credit.Heading);
                    if(aliases.Contains(key) && (key.Length>=4 || key==PersonKey(h.Name) || key==PersonKey(h.Original)))return true;
                }
                return false;
            }
            if(aliases.Contains(PersonKey(name)))return true;
            if(h.Kind!="音乐")return false;
            var parts=Regex.Match(name,@"^([\u3400-\u9fff·・]+)\s+([a-zA-Z][a-zA-Z .'-]+)$");
            return parts.Success && aliases.Contains(PersonKey(parts.Groups[1].Value)) &&
                aliases.Contains(PersonKey(parts.Groups[2].Value));
        }

        internal static List<Pick> AlbumTracks(MatchItem album,string raw)
        {
            var result=new List<Pick>();
            if(album?.Kind!="音乐" || (album.Form!="音乐专辑" && album.Form!="EP") ||
                !Data.Filled(album.Who) || !Data.Filled(raw) || raw.Length>16000 ||
                Signatures(album.Who).Skip(1).Any() ||
                Is(album.Who,@"(?i)^(various( artists)?|群星|合辑|合輯|V\.?A\.?)$"))return result;
            var seen=new HashSet<string>();
            foreach(var line in raw.Split('\n')){
                var match=Regex.Match(line,@"^\s*[A-Za-z]?\d{1,3}(?:[.、:：)）\-]\s*|\s+)(.+?)\s*$");
                if(!match.Success)continue;
                var title=Regex.Replace(match.Groups[1].Value,@"\s+[\[(]?\d{1,2}:\d\d[\])]?$","").Trim();
                title=Regex.Replace(title,@"^\d{1,2}[.、]\s+","").Trim();
                var key=SearchKey(title);
                if(!Data.Filled(key) || title.Length>120 || Is(title,@"(?i)^(?:CD|disc|disk|side)\s*\w{1,3}$|https?://|[<>]") || !seen.Add(key))continue;
                var song=new Pick{Kind="音乐",Form="单曲",Title=title,By=album.Who,Year=album.Year};
                song.Item=LocalItem(song);
                song.Item.CollectionName=album.Name;
                song.Item.CollectionArtist=album.Who;
                song.Item.Pic=album.Pic;
                result.Add(song);
                if(result.Count>=60)break;
            }
            return result;
        }

        static async Task<List<Pick>> SignedCatalog(CreatorHit h,string track,CancellationToken t)
        {
            var hits=new List<Pick>();
            if(!PublicOptions.Enabled("neodb.social"))return hits;
            var field=h.Kind=="书籍"?"author":h.Kind=="影视"?"director":"artist";
            var category=h.Kind=="书籍"?"book":h.Kind=="影视"?"movie":"music";
            var names=Data.Filled(track) ? new[]{track} : new[]{h.Name,h.Original}.Where(Data.Filled).Distinct().ToArray();
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var songs=new Dictionary<string,Pick>();
            foreach(var name in names){
                var url=Neo+"/api/catalog/search?query="+E(name)+"&category="+category;
                for(int page=1;page<=(track==null?3:1);page++){
                    if(timer.Elapsed.TotalSeconds> (Data.Filled(track)?4:10))break;
                    Json data;
                    try{data=await DirectoryJson(url+(page==1?"":"&page="+page),t,5).ConfigureAwait(false);}
                    catch{t.ThrowIfCancellationRequested();break;}
                    var before=hits.Count;
                    foreach(var row in Rows(data)){
                        if(!Arr(row,field).OfType<string>().Any(n=>CreditMatches(h,n)))continue;
                        var item=FromNeo(row);
                        if(item==null || item.Kind!=h.Kind || hits.Any(x=>x.Item.Key==item.Key))continue;
                        if(h.Kind=="音乐" && Arr(row,field).OfType<string>().Count()==1){
                            foreach(var song in AlbumTracks(item,S(row,"track_list"))){
                                if(Data.Filled(track) && !QueryExact(song.Item,track))continue;
                                var key=SearchKey(song.Title);
                                if(!songs.ContainsKey(key))songs.Add(key,song);
                            }
                        }
                        if(Data.Filled(track) && (item.Form!="单曲" || !QueryExact(item,track)))continue;
                        hits.Add(Pick.From(item));
                    }
                    if(hits.Count==before || page >= (Count(S(data,"pages")) ?? 1))break;
                }
                if(hits.Count>=12)break;
            }
            var singles=new HashSet<string>(hits.Where(x=>x.Track).Select(x=>SearchKey(x.Title)));
            hits.AddRange(songs.Where(x=>!singles.Contains(x.Key)).Take(350).Select(x=>x.Value));
            return hits;
        }
    }
}
