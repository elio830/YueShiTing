using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Json = System.Collections.Generic.Dictionary<string,object>;

namespace Journal
{
    static partial class Catalog
    {
        // P175 is the credited performer. Only a verified external ID or an exact entity ID
        // can select the artist. No submitted name or personal metadata enters the query.
        static string MusicEntity(CreatorHit h)=>Is(h.Id,@"^Q[1-9][0-9]{0,12}$")?h.Id:
            Is(h.WikidataId,@"^Q[1-9][0-9]{0,12}$")?h.WikidataId:null;

        static string PerformerAnchor(CreatorHit h)
        {
            if(h==null || h.LocalOnly || h.Kind!="音乐")return null;
            var entity=MusicEntity(h);
            if(entity!=null)return "VALUES ?artist { wd:"+entity+" }";
            var mb=MusicArtistId(h);
            if(mb!=null)return "?artist wdt:P434 \""+Guid.ParseExact(mb.Substring(2),"N").ToString("D")+"\" .";
            return Is(h.Id,@"^[1-9]\d{0,12}$")?"?artist wdt:P2850 \""+h.Id+"\" .":null;
        }

        static async Task<List<Pick>> PerformerDirectory(CreatorHit h,CancellationToken t)
        {
            var anchor=PerformerAnchor(h);
            if(anchor==null || !PublicOptions.Enabled("www.wikidata.org") || !PublicOptions.Enabled("query.wikidata.org"))
                return new List<Pick>();
            var query=@"SELECT ?artist ?w ?label ?cn ?type (SAMPLE(?native) AS ?original)
                (MIN(YEAR(?date)) AS ?year) (IF(COUNT(DISTINCT ?ext)=1,SAMPLE(?ext),"""") AS ?groupId) WHERE {
                { SELECT DISTINCT ?artist ?w ?type ?links WHERE { "+anchor+@"
                    ?w wdt:P175 ?artist; wdt:P31 ?type .
                    VALUES ?type { wd:Q482994 wd:Q208569 wd:Q169930 wd:Q107154516 wd:Q134556 wd:Q7366 }
                    OPTIONAL{?w wikibase:sitelinks ?links}
                } ORDER BY DESC(?links) ?w LIMIT 150 }
                OPTIONAL{?w wdt:P577 ?date} OPTIONAL{?w wdt:P1476 ?native} OPTIONAL{?w wdt:P436 ?ext}
                SERVICE wikibase:label {bd:serviceParam wikibase:language ""en,ja,ko,fr,de,es,ru,zh,mul"" . ?w rdfs:label ?label .}
                OPTIONAL{?w rdfs:label ?z FILTER(LANG(?z)=""zh"")} OPTIONAL{?w rdfs:label ?s FILTER(LANG(?s)=""zh-hans"")}
                BIND(COALESCE(?s,?z) AS ?cn)
              } GROUP BY ?artist ?w ?label ?cn ?type ?links ORDER BY DESC(?links) ?w";
            var data=await DirectoryJson("https://query.wikidata.org/sparql?format=json&query="+E(query),t,7).ConfigureAwait(false);
            return PerformerRows(h,data);
        }

        internal static List<Pick> PerformerRows(CreatorHit h,Json data)
        {
            var result=new List<Pick>();
            if(PerformerAnchor(h)==null)return result;
            string Value(Json r,string k)=>S(Obj(r,k),"value");
            string Entity(Json r,string k)=>G(Value(r,k),@"^https?://www\.wikidata\.org/entity/(Q[1-9]\d{0,12})$");
            var rows=Rows(Obj(data,"results"),"bindings").Where(r=>Data.Filled(Entity(r,"artist")) && Data.Filled(Entity(r,"w"))).ToList();
            var people=rows.Select(r=>Entity(r,"artist")).Distinct().Take(2).ToList();
            var expected=MusicEntity(h);
            if(people.Count!=1 || expected!=null && expected!=people[0])return result;
            foreach(var group in rows.GroupBy(r=>Entity(r,"w")))
            {
                var row=group.First();
                var types=group.Select(r=>Entity(r,"type")).ToArray();
                var form=types.Contains("Q169930") || types.Contains("Q107154516")?"EP":
                    types.Contains("Q482994") || types.Contains("Q208569")?"专辑":
                    types.Contains("Q134556") || types.Contains("Q7366")?"单曲":null;
                var title=First(Value(row,"label")==group.Key?null:Value(row,"label"),Value(row,"original"),Value(row,"cn"));
                if(form==null || !Data.Filled(title))continue;
                var linked=Guid.TryParseExact(Value(row,"groupId"),"D",out var id);
                var pick=new Pick{Kind="音乐",Form=form,By=First(h.Original,h.Name),Year=G(Value(row,"year"),@"^([12]\d{3})$"),
                    Title=title,Local=Value(row,"cn"),PublishedLocalTitle=ChineseTitles.Chinese(Value(row,"cn")),
                    Url=linked?"https://musicbrainz.org/release-group/"+id.ToString("D"):"https://www.wikidata.org/wiki/"+group.Key};
                OriginalTitle(pick,Value(row,"original"));
                result.Add(pick);
            }
            return result;
        }

        static void OriginalTitle(Pick pick,string original)
        {
            if(Data.Filled(original) && original!=pick.Title && original!=pick.Local)
                pick.DirectoryAliases=new[]{original};
        }
    }
}
