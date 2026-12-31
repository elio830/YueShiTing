using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Json=System.Collections.Generic.Dictionary<string,object>;
namespace Journal {
 static partial class Catalog {
    // A question mark in the translation column alone should not hide
    // a readable original book title. Keep the supplied spelling searchable.
    static bool MissingBookLabel(CreatorHit h,string[] a) => h.Kind=="书籍" &&
        (a[5]=="？" || a[5]=="?") && Data.Filled(a[4]) && a[4].Length>1;

    static readonly char[] creditColumns={'\t'};
    static readonly System.Text.RegularExpressions.Regex creditWikidataId=
        new System.Text.RegularExpressions.Regex(@"^Q[1-9][0-9]{0,12}$");
    static StreamReader ReadPersonCredits()=>new StreamReader(
        typeof(Catalog).Assembly.GetManifestResourceStream("PersonCredits"), System.Text.Encoding.UTF8,true,16384);

    // After the first two examples we need the count, not all six fields.
    // Require the same columns as the full reader and a visible title in
    // column 5 or 6. A seventh column of aliases cannot substitute for it.
    static bool HasCreditTitle(string row)
    {
        int column=0;
        bool visible=false;
        for(int i=1;i<row.Length;i++)
        {
            if(row[i]=='\t'){if(++column==6)break;}
            else if(!visible && column>=4 && !char.IsWhiteSpace(row[i]))visible=true;
        }
        return column>=5 && visible;
    }

    // A library search only needs names. Read the embedded headers and two
    // display examples without creating tens of thousands of Pick/MatchItem
    // objects. Keep one slot per header (including invalid ones) so the full
    // catalogue can replay this immutable resource with the same identities.
    static readonly Lazy<CreatorHit[]> creditHeaders=new Lazy<CreatorHit[]>(()=>{
        var headers=new List<CreatorHit>();
        var summaries=new Dictionary<CreatorHit,(int Count,string Examples)>();
        // Reuse the same object for a verified anchor. An ID may have independent work
        // lists in the regional directory, the book index and the international index.
        var anchors=knownCreators.Concat(bookAuthors.Value.Keys).ToDictionary(p=>p.Kind+"|"+p.Id);
        using(var r=ReadPersonCredits()){
            CreatorHit h=null;string line;
            while((line=r.ReadLine())!=null){
                if(line.Length==0)continue;
                if(line[0]=='@' && (line.Length==1 || line[1]=='\t')){
                    var a=line.Split(creditColumns);
                    headers.Add(null);
                    h=null;if(a.Length<5 || !Data.Filled(a[3]) || !Data.Kinds.Contains(a[2]))continue;
                    var id=a[1];var kind=a[2];var key=kind+"|"+id;
                    var mb=kind=="音乐" && Is(id,@"^MB[a-f0-9]{32}$")?id:null;
                    if(kind=="音乐" && mb==null && !Is(id,@"^[1-9]\d{0,12}$"))continue;
                    if(!anchors.TryGetValue(key,out h)){
                        h=mb!=null && PersonKey(a[3])==PersonKey(jay.Name) && PersonKey(a[4])==PersonKey(jay.Original)
                            ? jay : new CreatorHit{Id=id,Kind=kind,Name=a[3],Original=a[4]};
                        anchors[key]=h;
                    }
                    h.MusicBrainzId=mb??h.MusicBrainzId;
                    // Original can be a romanization, e.g. an East Asian name. Only an
                    // explicitly marked English artist credit takes priority over Name.
                    if(kind=="音乐")h.EnglishCredit=a.ElementAtOrDefault(8)=="en";
                    if(a.Length>9 && Data.Filled(a[9]))h.FullNameAliases=a[9].Split('|');
                    if(kind=="音乐" && Is(a.ElementAtOrDefault(7),@"^Q[1-9][0-9]{0,12}$"))h.WikidataId=a[7];
                    h.Aliases=(h.Aliases??Array.Empty<string>()).Concat(new[]{a[3],a[4]}).Concat((a.ElementAtOrDefault(5)??"").Split('|'))
                        .Where(n=>Data.Filled(n) && n!=h.Name && n!=h.Original).Distinct().ToArray();
                    h.OpenLibraryIds=(h.OpenLibraryIds??Array.Empty<string>()).Concat((a.ElementAtOrDefault(6)??"").Split('|')).Where(AuthorId).Distinct().ToArray();
                    headers[headers.Count-1]=h;
                    if(!summaries.ContainsKey(h))summaries.Add(h,(0,""));
                    continue;
                }
                if(h==null || !line.StartsWith("+\t",StringComparison.Ordinal) || Data.Filled(h.Info))continue;
                var sample=summaries[h];
                if(sample.Count<2)
                {
                    var fields=line.Split(creditColumns);
                    if(fields.Length<6)continue;
                    var title=MissingBookLabel(h,fields)?fields[4]:First(fields[5],fields[4]);
                    if(h.Kind=="影视" && !ChineseTitles.Chinese(title))
                        title=First(SupplementalFilmName(fields[2]),title);
                    if(!Data.Filled(title))continue;
                    sample.Examples+=(sample.Count==0?"":"、")+"《"+title+"》";
                }
                else if(!HasCreditTitle(line))continue;
                sample.Count++;
                summaries[h]=sample;
            }
        }
        foreach(var pair in summaries){
            var sample=pair.Value;
            if(!Data.Filled(pair.Key.Info))pair.Key.Info=(pair.Key.Kind=="书籍"?"作者":pair.Key.Kind=="音乐"?"音乐人":"导演")+" · "+
                (sample.Count>0?"离线署名 "+sample.Count+" 条 · "+sample.Examples:"在线目录");
        }
        return headers.ToArray();
    });
    static readonly Lazy<Dictionary<CreatorHit,List<Pick>>> international=new Lazy<Dictionary<CreatorHit,List<Pick>>>(()=>{
        var headers=creditHeaders.Value;
        var map=new Dictionary<CreatorHit,List<Pick>>();
        using(var r=ReadPersonCredits()){
            int index=0;
            CreatorHit h=null;string line,by=null;
            List<Pick> works=null;
            while((line=r.ReadLine())!=null){
                var a=line.Split(creditColumns);
                if(a[0]=="@"){
                    h=headers[index++];
                    if(h==null)continue;
                    by=First(h.Original,h.Name);
                    if(!map.TryGetValue(h,out works))map[h]=works=new List<Pick>();
                    continue;
                }
                if(h==null || a[0]!="+" || a.Length<6)continue;
                var title=Data.Filled(a[4])?a[4]:a[5];
                if(!Data.Filled(title))continue;
                Pick entry;
                if(h.Kind=="影视"){
                    entry=new Pick{Kind=h.Kind,Form="影视",Title=title,Local=a[5],PublishedLocalTitle=ChineseTitles.Chinese(a[5]),By=by,Year=a[3],Imdb=Data.Filled(a[2])?a[2]:null,
                        Url=creditWikidataId.IsMatch(a[1])?"https://www.wikidata.org/wiki/"+a[1]:null};
                }else if(h.Kind=="音乐"){
                    var group=Guid.TryParse(a[1],out var groupId)? "https://musicbrainz.org/release-group/"+groupId.ToString("D"):null;
                    entry=new Pick{Kind=h.Kind,Form=a[2]=="单曲" || a[2]=="EP"?a[2]:"专辑",Title=title,Local=a[5],PublishedLocalTitle=ChineseTitles.Chinese(a[5]),By=by,Year=a[3],Url=group};
                }else entry=AuthorPick(h,a[1],a[2],title,MissingBookLabel(h,a)?"":a[5],a[3]);
                if(a.Length>=7 && Data.Filled(a[6]))
                    entry.DirectoryAliases=a[6].Split('|').Where(Data.Filled).Distinct().ToArray();
                if(MissingBookLabel(h,a))
                    entry.DirectoryAliases=WorkAliases(entry).Concat(new[]{a[5]}).Distinct().ToArray();
                if(h.Kind=="书籍") AttachBookName(entry);
                if(h.Kind=="影视") AttachFilmName(entry);
                if(h.Kind!="音乐") AttachTitleHint(entry);
                works.Add(entry);
            }
        }
        CombineSignatures(map.Values);
        return map;
    });
    // Only the embedded, documented credits participate. No title matching and no new
    // identity links: two independent author IDs remain two independent directories.
    static void CombineSignatures(IEnumerable<List<Pick>> lists)
    {
        var first=new Dictionary<string,Pick>(StringComparer.Ordinal);
        var shared=new Dictionary<string,List<Pick>>(StringComparer.Ordinal);
        foreach(var list in lists)foreach(var p in list)
        {
            if(!Data.Filled(p.Url) || !Data.Filled(p.By))continue;
            if(!first.TryGetValue(p.Url,out var start)){first[p.Url]=p;continue;}
            if(!shared.TryGetValue(p.Url,out var rows))shared[p.Url]=rows=new List<Pick>{start};
            rows.Add(p);
        }
        foreach(var rows in shared.Values)
        {
            var a=rows[0];
            if(rows.Select(p=>p.Year).Where(Data.Filled).Distinct().Skip(1).Any() ||
                rows.Any(p=>p.Kind!=a.Kind || p.Form!=a.Form ||
                p.Imdb!=a.Imdb || p.Item?.Ol!=a.Item?.Ol || p.Title!=a.Title))continue;
            var names=rows.Select(p=>p.By).Distinct().Take(33).ToArray();
            if(names.Length<2 || names.Length>32)continue;
            var by=string.Join("、",names);
            foreach(var p in rows){p.By=by;if(p.Item!=null)p.Item.Who=by;}
        }
    }
    internal static string[] WorkAliases(Pick p)=>p?.DirectoryAliases??Array.Empty<string>();
    static void KeepAliases(Pick saved,Pick other)
    {
        if(ReferenceEquals(saved,other))return;
        if(saved.Kind=="音乐" && !ChineseTitles.Chinese(saved.Local) && ChineseTitles.Chinese(other.Local))
        {saved.Local=other.Local;saved.PublishedLocalTitle=other.PublishedLocalTitle;}
        if(other.DirectoryAliases==null && saved.Title==other.Title && saved.Local==other.Local)return;
        var names=WorkAliases(saved).Concat(WorkAliases(other)).Concat(new[]{other.Title,other.Local})
            .Where(n=>Data.Filled(n) && n!=saved.Title && n!=saved.Local).Distinct().ToArray();
        if(names.Length>0)saved.DirectoryAliases=names;
    }
    internal static IEnumerable<CreatorHit> DirectoryPeople()=>creditHeaders.Value.Where(h=>h!=null).Distinct();
    static IEnumerable<Pick> OfflineWorks(CreatorHit h)=>international.Value.TryGetValue(h,out var rows)?rows:Enumerable.Empty<Pick>();
    // Pick a language for the submitted script only. Never generate a translated identity.
    static string PersonLanguage(string text)
    {
        if(Is(text,@"[\u3040-\u30ff]"))return "ja";
        if(Is(text,@"[\uac00-\ud7af]"))return "ko";
        if(Is(text,@"[\u0400-\u04ff]"))return "ru";
        if(Is(text,@"[\u0370-\u03ff]"))return "el";
        if(Is(text,@"[\u0600-\u06ff]"))return "ar";
        if(Is(text,@"[\u0590-\u05ff]"))return "he";
        if(Is(text,@"[\u0e00-\u0e7f]"))return "th";
        return ChineseTitles.Chinese(text)?"zh":"en";
    }

    // Search by indexed occupation when a family name didn't retrieve a useful entity by prefix.
    static async Task<List<CreatorHit>> RoleLookup(string q,string kind,CancellationToken t){
        var text=PersonQuery(q);
        if(text.Length<2 || text.Length>70 || !Is(text,@"^[\p{L}\p{M} ·・.'’-]+$") || !PublicOptions.Enabled("www.wikidata.org"))return new List<CreatorHit>();
        string filter=kind=="影视"?"haswbstatement:P106=Q2526255":"haswbstatement:P106=Q36180";
        string url="https://www.wikidata.org/w/api.php?action=query&format=json&list=search&srnamespace=0&srprop=&srlimit=10&srsearch="+E(text+" "+filter);
        var hits=Rows(Obj(await DirectoryJson(url,t,6).ConfigureAwait(false),"query"),"search")
            .Select(r=>S(r,"title")).Where(s=>Is(s,@"^Q[1-9]\d{0,12}$")).Distinct().ToArray();
        if(hits.Length==0)return new List<CreatorHit>();
        var langs=new[]{"zh-hans","zh","zh-hant","zh-hk","zh-tw","en",PersonLanguage(text),"ja","fr","de","es"}.Distinct().ToArray();
        var json=await DirectoryJson("https://www.wikidata.org/w/api.php?action=wbgetentities&format=json&props=labels%7Caliases%7Cdescriptions&languages="+E(string.Join("|",langs))+"&ids="+E(string.Join("|",hits)),t,6).ConfigureAwait(false);
        var result=new List<CreatorHit>();var query=new SearchText(text);
        foreach(var e in Entities(json)){
            var id=S(e,"id");if(!hits.Contains(id))continue;
            var h=KnownCreatorId(id,kind)??new CreatorHit{Id=id,Kind=kind,Name=EntityName(e,langs),
                Original=EntityName(e,"en"),Aliases=EntityNames(e).ToArray(),Info=First(EntityDescription(e),"Wikidata · "+(kind=="影视"?"导演":"作家"))};
            if(Data.Filled(h.Name)&&PersonRank(query,h)>0)result.Add(h);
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
