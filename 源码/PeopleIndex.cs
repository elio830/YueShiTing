using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Json=System.Collections.Generic.Dictionary<string,object>;
namespace Journal {
 static partial class Catalog {
    static readonly Lazy<Dictionary<CreatorHit,List<Pick>>> international=new Lazy<Dictionary<CreatorHit,List<Pick>>>(()=>{
        var map=new Dictionary<CreatorHit,List<Pick>>();
        using(var r=new StreamReader(typeof(Catalog).Assembly.GetManifestResourceStream("PersonCredits"))){
            CreatorHit h=null;string line;
            while((line=r.ReadLine())!=null){
                var a=line.Split('\t');
                if(a[0]=="@"){
                    h=knownCreators.FirstOrDefault(person=>person.Id==a[1] && person.Kind==a[2]) ?? new CreatorHit{Id=a[1],Kind=a[2],Name=a[3],Original=a[4],Aliases=a[5].Split('|').Where(Data.Filled).ToArray(),OpenLibraryIds=a[6].Split('|').Where(AuthorId).ToArray()};
                    map[h]=new List<Pick>();continue;
                }
                if(h.Kind=="影视"){
                    map[h].Add(new Pick{Kind=h.Kind,Form="影视",Title=a[4],Local=a[5],PublishedLocalTitle=true,By=h.Original,Year=a[3],Imdb=a[2],Url="https://www.wikidata.org/wiki/"+a[1]});
                }else map[h].Add(AuthorPick(h,a[1],a[2],a[4],a[5],a[3]));
            }
        }
        foreach(var pair in map){
            var list=pair.Value;
            if(!Data.Filled(pair.Key.Info))pair.Key.Info=(pair.Key.Kind=="书籍"?"作者":"导演")+" · "+(list.Count>0?"离线署名 "+list.Count+" 条 · "+string.Join("、",list.Take(2).Select(x=>"《"+x.Local+"》")):"在线目录");
        }
        return map;
    });
    internal static IEnumerable<CreatorHit> DirectoryPeople()=>international.Value.Keys;
    static IEnumerable<Pick> OfflineWorks(CreatorHit h)=>international.Value.TryGetValue(h,out var rows)?rows:Enumerable.Empty<Pick>();
    // Search by indexed occupation when a family name didn't retrieve a useful entity by prefix.
    static async Task<List<CreatorHit>> RoleLookup(string q,string kind,CancellationToken t){
        var text=PersonQuery(q);
        if(text.Length<2 || text.Length>70 || !Is(text,@"^[\p{L}\p{M} ·・.'’-]+$") || !PublicOptions.Enabled("www.wikidata.org"))return new List<CreatorHit>();
        string filter=kind=="影视"?"haswbstatement:P106=Q2526255":"haswbstatement:P106=Q36180";
        string url="https://www.wikidata.org/w/api.php?action=query&format=json&list=search&srnamespace=0&srprop=&srlimit=10&srsearch="+E(text+" "+filter);
        var hits=Rows(Obj(await DirectoryJson(url,t,6).ConfigureAwait(false),"query"),"search")
            .Select(r=>S(r,"title")).Where(s=>Is(s,@"^Q[1-9]\d{0,12}$")).Distinct().ToArray();
        if(hits.Length==0)return new List<CreatorHit>();
        var json=await DirectoryJson("https://www.wikidata.org/w/api.php?action=wbgetentities&format=json&props=labels%7Caliases%7Cdescriptions&languages=zh%7Czh-hans%7Czh-hant%7Czh-hk%7Czh-tw%7Cen%7Cja%7Cfr%7Cde%7Ces&ids="+E(string.Join("|",hits)),t,6).ConfigureAwait(false);
        var result=new List<CreatorHit>();
        foreach(var e in Entities(json)){
            var id=S(e,"id");if(!hits.Contains(id))continue;
            var h=KnownCreatorId(id,kind)??new CreatorHit{Id=id,Kind=kind,Name=EntityName(e,"zh-hans","zh","zh-hant","en","ja","fr","es","de"),
                Original=EntityName(e,"en"),Aliases=EntityNames(e).ToArray(),Info=First(EntityDescription(e),"Wikidata · "+(kind=="影视"?"导演":"作家"))};
            if(Data.Filled(h.Name)&&PersonRank(new SearchText(text),h)>0)result.Add(h);
        }
        return result;
    }
    static async Task<List<CreatorHit>> PeopleWithRole(string q,string kind,CancellationToken t,Task<List<Json>> shared){
        var first=await Within(7,t,ct=>WikiPeople(q,kind,ct,shared)).ConfigureAwait(false);
        var match=new SearchText(q);
        if(!first.Any(h=>PersonRank(match,h)>=4))
            first.AddRange(await Within(5,t,ct=>RoleLookup(q,kind,ct)).ConfigureAwait(false));
        return first;
    }
 }
}
