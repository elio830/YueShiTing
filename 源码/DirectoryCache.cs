using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace Journal
{
    static partial class Catalog
    {
        [DataContract] class CreditPage
        {
            [DataMember] public CreatorHit Person;
            [DataMember] public List<Pick> Works;
            internal Tuple<Pick,string,string,string[]>[] Titles;
            internal DateTime Day;
        }
        static readonly object creditLock=new object();
        static Dictionary<string,CreditPage> pages=new Dictionary<string,CreditPage>();
        static string creditLocation;
        static ILookup<string,CreditPage> cachedAliases;
        static int creditRevision;
        // A local search may run after the user imports or updates an alias.
        internal static int CreditRevision
        {
            get { lock (creditLock) { OpenCreditCache(); return creditRevision; } }
        }
        static string[] DirectoryCreatorKeys(string creator,string kind)
        {
            var primary=CreatorKeys(creator); if(!Data.Filled(creator))return primary;
            var key=PersonKey(creator);
            lock(creditLock){OpenCreditCache();
                if(cachedAliases==null)cachedAliases=pages.Values.Where(p=>!TextOnlyCreator(p.Person)).SelectMany(p=>p.Person.Names().Select(PersonKey).Distinct(),(p,n)=>new{p,n}).ToLookup(x=>x.n,x=>x.p);
                var hits=cachedAliases[key].Where(p=>p.Person.Kind==kind).Take(2).ToList();
                if(hits.Count!=1)return primary;
                var person=hits[0].Person;
                bool Unique(string k)=>creatorAliases.Value[k].Where(x=>x.Kind==kind).All(x=>SamePerson(x,person)) &&
                    cachedAliases[k].Where(x=>x.Person.Kind==kind).All(x=>SamePerson(x.Person,person));
                return Unique(key)?primary.Concat(CreatorNames(person).Keys.Where(Unique)).Distinct().ToArray():primary;
            }
        }
        static bool SafeCreator(CreatorHit h)
        {
            if(h==null || h.LocalOnly || !Data.Filled(h.Name) || !Data.Kinds.Contains(h.Kind))return false;
            if(Is(h.Id,@"^Q[1-9]\d{0,12}$"))return true;
            if(h.Kind=="书籍")return Is(h.Id,@"^(?:NB[A-F0-9]{24}|OL[1-9]\d{0,12}A)$");
            if(h.Kind=="影视")return Is(h.Id,@"^ND[A-F0-9]{24}$");
            return h.Kind=="音乐" && Is(h.Id,@"^(?:NM[A-F0-9]{24}|MB[a-f0-9]{32}|[1-9]\d{0,12})$");
        }
        static string PageKey(CreatorHit h)=>h.Kind+"-"+h.Id;
        static void IndexPage(CreditPage p)
        {
            var aliases=p.Person.Names().Select(PersonKey).Where(Data.Filled).Distinct().ToArray();
            p.Titles=p.Works.Select(w=>Tuple.Create(w,SearchKey(w.Title),SearchKey(w.Local),aliases)).ToArray();
            pages[PageKey(p.Person)]=p;cachedAliases=null;creditRevision++;
        }
        static void OpenCreditCache()
        {
            var dir=Path.Combine(CacheDir,"署名目录"); if(dir==creditLocation)return;
            creditLocation=dir; pages.Clear();cachedAliases=null; creditRevision++; if(!Directory.Exists(dir))return;
            try { foreach(var f in new DirectoryInfo(dir).EnumerateFiles("*.json").OrderByDescending(x=>x.LastWriteTimeUtc).Take(64)) try {
                if(f.Length>1800000)continue;
                using(var input=f.OpenRead()) {
                    var p=(CreditPage)new DataContractJsonSerializer(typeof(CreditPage)).ReadObject(input);
                    if(!SafeCreator(p?.Person)||p.Works==null||p.Works.Count>500 || p.Works.Any(w=>w==null || w.Kind!=p.Person.Kind))continue;
                    foreach(var w in p.Works)w.Validate(); p.Day=f.LastWriteTimeUtc; IndexPage(p);
                }
            } catch(Exception) { /* Optional public index; skip unreadable entries. */ } } catch(IOException){} catch(UnauthorizedAccessException){}
        }
        internal static List<CreatorHit> PriorCreators(string q,string kind)
        {
            var query=new SearchText(q);
            lock(creditLock){OpenCreditCache();return pages.Values.Select(p=>p.Person).Where(h=>(kind==null||kind==h.Kind)&&PersonRank(query,h)>0).ToList();}
        }
        static List<Pick> PriorWorks(CreatorHit h)
        {
            if(h.LocalOnly)return new List<Pick>();
            lock(creditLock)
            {
                OpenCreditCache();
                if(pages.TryGetValue(PageKey(h),out var p) && p.Works.Count>0)return p.Works.ToList();
                return pages.Values.Where(x=>SamePerson(x.Person,h)).SelectMany(x=>x.Works).ToList();
            }
        }
        static IEnumerable<Tuple<Pick,string,string,string[]>> PriorTitleIndex()
        {
            lock(creditLock){OpenCreditCache();return pages.Values.Select(p=>p.Titles).ToArray().SelectMany(rows=>rows);}
        }
        static void RememberCredits(CreatorHit h,List<Pick> fresh,bool identityOnly=false)
        {
            if(!SafeCreator(h)||fresh.Count==0 && !identityOnly)return;
            lock(creditLock) { OpenCreditCache(); string pending=null;
                try {
                    // A search for a name must never evict a populated directory or rewrite its age.
                    if(identityOnly && (pages.ContainsKey(PageKey(h)) || KnownCreatorId(h.Id,h.Kind)!=null ||
                        pages.Count>=64 && pages.Values.All(p=>p.Works.Count>0)))return;
                    var old=PriorWorks(h);
                    if(pages.TryGetValue(PageKey(h),out var cached))h=MergePerson(h,cached.Person);
                    var works=OrderCredits(h,fresh,old).Take(500).ToList();
                    var p=new CreditPage{Person=Data.Copy(h),Works=CopyCredits(works),Day=DateTime.UtcNow};
                    Directory.CreateDirectory(creditLocation); string file=Path.Combine(creditLocation,PageKey(h)+".json");
                    pending=Data.PendingFile(file);
                    using(var output=File.Create(pending)){new DataContractJsonSerializer(typeof(CreditPage)).WriteObject(output,p); if(output.Length>1800000)return;}
                    if(File.Exists(file))File.Replace(pending,file,null);else File.Move(pending,file); IndexPage(p);
                    foreach(var stale in pages.OrderByDescending(v=>v.Value.Works.Count>0).ThenByDescending(v=>v.Value.Day).Skip(64).Select(v=>v.Key).ToList()){File.Delete(Path.Combine(creditLocation,stale+".json"));pages.Remove(stale);}
                } catch(IOException){} catch(UnauthorizedAccessException){} catch(SerializationException){}
                finally {try {if(pending!=null && File.Exists(pending))File.Delete(pending);} catch(IOException){} catch(UnauthorizedAccessException){}}
            }
        }
    }
}
