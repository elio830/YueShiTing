using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Journal
{
    static partial class Catalog
    {
        // Build surname fragments only for suggestions. They must never bind a work to a person.
        sealed class NameTerms
        {
            internal readonly string[] Keys,Parts,Hints;
            // Retrieval hints are intentionally absent from Keys, which also certify identity.
            static IEnumerable<string> Spellings(CreatorHit h,string[] keys)
            {
                foreach(var k in keys)
                {
                    var latin=SearchText.LatinSpelling(k);
                    if(latin!=k)yield return latin;
                }
                if(ChineseTitles.Chinese(h.Name) && Data.Filled(h.Original) && !ChineseTitles.Chinese(h.Original))
                    yield return PersonKey(h.Name+h.Original);
                foreach(var name in h.Names().Where(n=>n.Contains(",")))
                {
                    var halves=name.Split(',');
                    if(halves.Length==2 && halves.All(n=>n.Trim().Length>=2))
                        yield return PersonKey(halves[1]+halves[0]);
                }
            }
            internal NameTerms(CreatorHit h)
            {
                Keys=h.Names().Select(PersonKey).Where(Data.Filled).Distinct().ToArray();
                Hints=Spellings(h,Keys).Distinct().ToArray();
                Parts=Keys.Concat(h.Names().SelectMany(n=>Regex.Split(n,@"[\s·・•‧]+"))
                    .Where(n=>n.Length>=3).Select(PersonKey)).Distinct().ToArray();
            }
        }
        static readonly ConditionalWeakTable<CreatorHit,NameTerms> nameTerms=new ConditionalWeakTable<CreatorHit,NameTerms>();
        static NameTerms CreatorNames(CreatorHit h)=>nameTerms.GetValue(h,x=>new NameTerms(x));

        static readonly Lazy<CreatorHit[]> directory=new Lazy<CreatorHit[]>(()=>
            knownCreators.Concat(bookAuthors.Value.Keys).Concat(DirectoryPeople()).Distinct().ToArray());
        static IEnumerable<CreatorHit> AllKnownCreators()=>directory.Value;
        static readonly Lazy<ILookup<string,CreatorHit>> creatorIds = new Lazy<ILookup<string,CreatorHit>>(() =>
            AllKnownCreators().SelectMany(h=>new[]{h.Id,h.MusicBrainzId,h.WikidataId}.Concat(h.OpenLibraryIds??Array.Empty<string>()).Where(Data.Filled).Distinct(),
                (h,id)=>new {Key=h.Kind+"|"+id,Hit=h}).ToLookup(x=>x.Key,x=>x.Hit));
        static readonly Lazy<ILookup<string,CreatorHit>> creatorAliases = new Lazy<ILookup<string,CreatorHit>>(() =>
            AllKnownCreators().SelectMany(h=>CreatorNames(h).Keys,(h,key)=>new {Key=key, Hit=h}).ToLookup(x=>x.Key,x=>x.Hit));

        static CreatorHit UniqueCreator(IEnumerable<CreatorHit> matches)
        {
            CreatorHit found=null;
            foreach(var h in matches){if(found!=null && found!=h)return null;found=h;}
            return found;
        }
        internal static CreatorHit KnownCreatorId(string id,string kind)=>Data.Filled(id)?UniqueCreator(creatorIds.Value[kind+"|"+id]):null;
        internal static CreatorHit KnownCreator(string query)=>UniqueCreator(creatorAliases.Value[PersonKey(query)]);
        internal static CreatorHit KnownCreator(string query,string kind)=>kind==null ? KnownCreator(query) :
            UniqueCreator(creatorAliases.Value[PersonKey(query)].Where(h=>h.Kind==kind));
        internal static string[] CreatorKeys(string name)
        {
            var key=PersonKey(name);
            var h=UniqueCreator(creatorAliases.Value[key]);
            return h==null?new[]{key}:CreatorNames(h).Keys.Where(k=>UniqueCreator(creatorAliases.Value[k])==h).ToArray();
        }

        // A short Chinese author's romanized spelling alone is not an author ID.
        static bool ShortBookName(CreatorHit h)=>h?.Kind=="书籍" && Is(h.Name,@"^[\u3400-\u9fff]{2,4}$");
        internal static CreatorHit SignedCreator(string kind, CreatorCredit credit)
        {
            var hit = credit.Person;
            // Retrieval also recognizes an exact catalog alias. A bilingual
            // signature must have been verified as a pair, not just one half.
            if (hit == null && credit.Forms.Length == 1) hit = KnownCreator(credit.Forms[0], kind);
            if (ShortBookName(hit) && !credit.Keys.Any(ChineseTitles.Chinese) &&
                hit.FullNameAliases?.Any(n => credit.Keys.Contains(PersonKey(n))) != true) return null;
            return hit;
        }

        internal static bool MatchesCreator(CreatorHit h,string raw)
        {
            if(h==null || h.Ambiguous && !h.LocalOnly)return false;
            foreach(var credit in Byline(raw,h.Kind))
            {
                var keys=credit.Keys;
                var known=SignedCreator(h.Kind,credit);
                if(known!=null){if(SamePerson(known,h))return true;continue;}
                if((h.LocalOnly || !keys.Any(k=>creatorAliases.Value[k].Any(x=>x.Kind==h.Kind))) && CreatorNames(h).Keys.Intersect(keys).Any())return true;
            }
            return false;
        }

        // Only a complete, unambiguous signature may contribute to an embedded directory.
        // Raw metadata and source IDs stay local; this index never initiates a lookup.
        sealed class LocalSignatures
        {
            internal readonly object Version;
            internal readonly Dictionary<string,CreatorHit> People=new Dictionary<string,CreatorHit>();
            readonly Dictionary<string,List<Pick>> works=new Dictionary<string,List<Pick>>();

            internal LocalSignatures(object version,IEnumerable<Pick> rows,string caption)
            {
                Version=version;
                var parsed=new Dictionary<string,List<CreatorHit>>();
                foreach(var p in rows.Where(p=>Data.Filled(p.By)))
                {
                    string raw=p.Kind+"|"+p.By;
                    if(!parsed.TryGetValue(raw,out var signers))
                    {
                        parsed[raw]=signers=new List<CreatorHit>();
                        foreach(var credit in Byline(p.By,p.Kind))
                        {
                            var names=credit.Forms;
                            var keys=credit.Keys;
                            if(keys.Length==0)continue;
                            var hit=SignedCreator(p.Kind,credit);
                            if(hit==null)
                            {
                                string label=p.Kind+"|"+keys.Last();
                                if(!People.TryGetValue(label,out hit))
                                    People[label]=hit=new CreatorHit{LocalOnly=true,Kind=p.Kind,Id="L"+StableId(label),Name=names[0],
                                        Original=names.Length>1?names[1]:null,Aliases=names,Info=caption+" · 按署名归集，请核对同名"};
                            }
                            if(!signers.Contains(hit))signers.Add(hit);
                        }
                    }
                    foreach(var signer in signers)
                    {
                        var key=PageKey(signer);
                        if(!works.TryGetValue(key,out var list))works[key]=list=new List<Pick>();
                        list.Add(p);
                    }
                }
            }
            internal IEnumerable<Pick> Works(CreatorHit h)
            {
                if(h.LocalOnly && !Data.Filled(h.Id) && People.TryGetValue(h.Kind+"|"+PersonKey(h.Name),out var local))h=local;
                return works.TryGetValue(PageKey(h),out var rows)?rows:Enumerable.Empty<Pick>();
            }
        }
        static readonly Lazy<LocalSignatures> archiveSignatures=new Lazy<LocalSignatures>(()=>new LocalSignatures(null,
            RymStudy.Value.Concat(RymChart.Value).GroupBy(g=>g.Key,StringComparer.OrdinalIgnoreCase)
            .Select(g=>g.First().First()).Select(a=>new Pick{Kind="音乐",Form="音乐专辑",By=a[0],Title=a[1],Year=a[2]}),"专辑索引"));
        static LocalSignatures chartSignatures,cacheSignatures;
        static readonly object signatureLock=new object();
        static LocalSignatures CurrentSignatures(ref LocalSignatures current,object version,IEnumerable<Pick> rows,string caption)
        {
            lock(signatureLock)
            {
                if(current==null || !ReferenceEquals(version,current.Version))current=new LocalSignatures(version,rows,caption);
                return current;
            }
        }
        static IEnumerable<LocalSignatures> SignatureIndexes(string kind)
        {
            var imported=Shelves.Imported;
            yield return CurrentSignatures(ref chartSignatures,imported,Shelves.Builtin.Concat(imported).SelectMany(s=>s.Rows.Select(r=>r.Value)),"本地榜单");
            if(kind==null || kind=="音乐")yield return archiveSignatures.Value;
            var cached=RecalledSearch(publicOnly:true);
            yield return CurrentSignatures(ref cacheSignatures,cached,cached.Select(Pick.From),"作品检索缓存");
        }

        static IEnumerable<Pick> AvailableCredits(CreatorHit h)
        {
            var known=KnownCreatorId(h.Id,h.Kind)??KnownCreatorId(h.MusicBrainzId,h.Kind)??h;
            if(h.SignedBooks!=null && !h.Ambiguous && !h.ByReference)foreach(var p in h.SignedBooks)yield return p;
            if(h.DirectCredits!=null)foreach(var p in h.DirectCredits)yield return p;
            if(known==jay)foreach(var p in jayArchive.Value)yield return p;
            if(bookAuthors.Value.TryGetValue(known,out var books))foreach(var p in books)yield return p;
            if(!h.ByReference)foreach(var index in SignatureIndexes(h.Kind))foreach(var p in index.Works(known))yield return p;
            foreach(var p in OfflineWorks(known))yield return p;
            if(!h.LocalOnly)foreach(var p in PriorWorks(h))yield return p;
        }

        // The preview reads only the first distinct titles. Return independent objects: detail and
        // cover enrichment must not write back to the embedded catalog or a user's imported chart.
        internal static List<Pick> CreatorPreview(CreatorHit h,int limit=3)
        {
            var found=new HashSet<string>();var result=new List<Pick>();
            if(h==null || limit<=0)return result;
            foreach(var p in AvailableCredits(h))
            {
                if(!found.Add(SearchKey(First(p.Local,p.Title))))continue;
                result.Add(new Pick{Title=p.Title,Local=p.Local,By=p.By,Kind=p.Kind,Year=p.Year,Form=p.Form,PublishedLocalTitle=p.PublishedLocalTitle});
                if(result.Count>=limit)break;
            }
            return result;
        }

        // Ordering enriches display objects in place. Share no mutable rows between
        // a provisional page, a public cache page and the local journal merge.
        static List<Pick> CopyCredits(IEnumerable<Pick> source)
        {
            var originals=source.Distinct().ToList();
            var rows=Data.Copy(originals);
            for(int i=0;i<rows.Count;i++)
            {
                if(originals[i].Initial!=null)rows[i].Initial=Data.Copy(originals[i].Initial);
                rows[i].DirectoryAliases=originals[i].DirectoryAliases?.ToArray();
                rows[i].ImportedScore=originals[i].ImportedScore;
                rows[i].ImportedSource=originals[i].ImportedSource;
            }
            return rows;
        }

        internal static List<Pick> LocalCredits(CreatorHit h)=>
            OrderCredits(h,Array.Empty<Pick>(),CopyCredits(AvailableCredits(h)));
    }
}
