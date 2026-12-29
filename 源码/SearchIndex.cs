using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using IndexedTitle = System.Tuple<Journal.Pick,string[],string[],string[]>;
using PriorRow = System.Tuple<Journal.Pick,string,string,string[]>;

namespace Journal
{
    static partial class Catalog
    {
        // Imported charts and cached credit pages are snapshots. Index each snapshot
        // once and let it go when the chart is replaced or the page is evicted.
        static readonly ConditionalWeakTable<Selection,Lazy<IndexedTitle[]>> importedTitles=
            new ConditionalWeakTable<Selection,Lazy<IndexedTitle[]>>();
        static readonly ConditionalWeakTable<PriorRow,IndexedTitle> priorTitles=
            new ConditionalWeakTable<PriorRow,IndexedTitle>();

        static IndexedTitle[] ImportedTitles(Selection s) =>
            importedTitles.GetValue(s,set=>new Lazy<IndexedTitle[]>(()=>IndexTitles(set.Rows.Select(r=>r.Value).ToList()))).Value;
        static IndexedTitle PriorTitle(PriorRow row) => priorTitles.GetValue(row,x=>{
            var names=new[]{SearchText.TitleKey(x.Item1.Title,x.Item2),SearchText.TitleKey(x.Item1.Local,x.Item3)};
            return Tuple.Create(x.Item1,names,x.Item4,HintKeys(x.Item1,names));
        });

        static IEnumerable<(Pick p,int rank)> RankedTitles(IEnumerable<IndexedTitle> rows,SearchText query)
        {
            foreach(var row in rows)
            {
                int rank=query.ListedRank(row.Item1,row.Item2,row.Item3,row.Item4);
                if(rank>0)yield return (row.Item1,rank);
            }
        }

        // Only embedded, immutable resources can reuse a ranking. Keep no typed text,
        // imported metadata or personal records here. Re-run the year tie-breaker,
        // identity checks, dynamic pages and final ordering on every request.
        sealed class EmbeddedRanks
        {
            internal (Pick p,int rank)[] Picks;
            internal (MatchItem m,int rank)[] Anime;
        }
        static readonly Dictionary<string,EmbeddedRanks> recentRanks=new Dictionary<string,EmbeddedRanks>();
        static readonly Queue<string> rankOrder=new Queue<string>();
        static EmbeddedRanks EmbeddedMatches(string q,string kind,SearchText query,CancellationToken token)
        {
            // Punctuation and spacing can change intent: hash the complete spelling.
            var key=(kind==null ? "*" : "|"+kind)+"|"+SearchHash(q);
            lock(recentRanks)if(recentRanks.TryGetValue(key,out var saved))return saved;
            if(!localIndex.IsValueCreated && Environment.ProcessorCount>=4 &&
                Interlocked.CompareExchange(ref warming,1,0)==0)
            {
                try { PrepareSearch(kind,token,false); }
                finally { Volatile.Write(ref warming,0); }
            }
            var rows=localIndex.Value.Where(g=>kind==null || g.Kind==kind).SelectMany(g=>g.Rows.Value);
            var ranked=new EmbeddedRanks {
                Picks=RankedTitles(rows,query).ToArray(),
                Anime=kind!=null && kind!="影视" ? Array.Empty<(MatchItem,int)>() :
                    animeIndex.Value.Select(a=>(m:a.Item1,rank:query.WorkRank(a.Item2,Array.Empty<string>())))
                        .Where(a=>a.rank>0).ToArray()
            };
            token.ThrowIfCancellationRequested();
            if(ranked.Picks.Length+ranked.Anime.Length<=512)
                lock(recentRanks)if(!recentRanks.ContainsKey(key))
                {
                    if(rankOrder.Count==32)recentRanks.Remove(rankOrder.Dequeue());
                    recentRanks.Add(key,ranked);
                    rankOrder.Enqueue(key);
                }
            return ranked;
        }

        // Only immutable library/index entries are retained. Replacing a page or the
        // library releases its terms; a new alias directory invalidates all creator keys.
        sealed class RecallTerms
        {
            internal readonly string[] Names, Credits, Hints;
            internal RecallTerms(MatchItem item)
            {
                Names=Titles(item).Select(SearchText.TitleKey).ToArray();
                Credits=WorkCreators(item);
                Hints=SearchHints(item.SearchAliases,Names);
            }
        }
        sealed class RecallTable
        {
            internal readonly ConditionalWeakTable<MatchItem,RecallTerms> Terms=new ConditionalWeakTable<MatchItem,RecallTerms>();
            internal readonly int Revision;
            internal RecallTable(int revision) { Revision=revision; }
        }

        static RecallTable recallTable;
        static RecallTable RecallKeys()
        {
            var current=Volatile.Read(ref recallTable);
            int rev=CreditRevision;
            if(current==null || current.Revision!=rev)
                Volatile.Write(ref recallTable,current=new RecallTable(rev));
            return current;
        }
        static RecallTerms CreateRecallTerms(MatchItem item)=>new RecallTerms(item);
        static int CachedRank(SearchText text,MatchItem m,RecallTable index)
        {
            if(text.Key.Length==0)return 0;
            if(text.Reference!=null)return ReferenceMatch(text.Reference,m)?12:0;
            var terms=index.Terms.GetValue(m,CreateRecallTerms);
            if(Array.IndexOf(terms.Names,text.Key)>=0 && (!text.HasCredit || Titles(m).Any(text.LiteralTitle)))return 8;
            return ScoreTerms(text,m,terms.Names,terms.Credits,terms.Hints);
        }

        // This preview reads only the few small cache pages addressed by the typed title.
        // No early result participates in automatic matching or grants identity to another record.
        internal static List<MatchItem> CachedTitle(string title,string kind,CancellationToken token)
        {
            var hits=new List<MatchItem>();
            if(title.Length>200 || ReferenceKey(title)!=null)return hits;
            var q=SearchTitle(title,out var year);
            if(year!=null || !Data.Filled(q))return hits;
            foreach(var scope in kind==null ? new string[]{null}.Concat(Data.Kinds) : new[]{kind,null})
            {
                token.ThrowIfCancellationRequested();
                foreach(var m in CachedSearch(q,scope,null))
                    if((kind==null || m.Kind==kind) && QueryExact(m,q) && !hits.Any(h=>SameResult(h,m)))
                        hits.Add(m);
            }
            return hits.OrderByDescending(Evidence).Take(6).ToList();
        }

        // The embedded catalog, animation index and verified cache pages are independent.
        // Limit concurrency, retain original ranking order, and never read a different
        // media index just to prepare the selected one.
        static void PrepareSearch(string kind,CancellationToken token,bool background)
        {
            void CacheTerms()
            {
                var cached=RecalledSearch(token);
                var index=RecallKeys();
                foreach(var m in cached)
                {
                    token.ThrowIfCancellationRequested();
                    if(kind==null || kind==m.Kind)_=index.Terms.GetValue(m,CreateRecallTerms);
                }
            }
            bool film=kind==null || kind=="影视";
            if(background)
            {
                // Avoid concurrent bursts of allocations while WPF lays out a new page.
                foreach(var group in localIndex.Value)if(kind==null || kind==group.Kind)_=group.Rows.Value;
                if(film)_=animeIndex.Value;
                CacheTerms();
                return;
            }
            var parallel=new ParallelOptions { MaxDegreeOfParallelism=3,
                CancellationToken=token,TaskScheduler=TaskScheduler.Default };
            if(!localIndex.IsValueCreated || film && !animeIndex.IsValueCreated)
                Parallel.Invoke(parallel,()=>{_=localIndex.Value;},()=>{if(film)_=animeIndex.Value;},CacheTerms);
            else CacheTerms();
            var needed=localIndex.Value.Where(g=>(kind==null || kind==g.Kind) && !g.Rows.IsValueCreated).ToArray();
            if(needed.Length>0)Parallel.ForEach(needed,parallel,g=>{_=g.Rows.Value;});
        }
        static int warming;
        // Run only after the user enters a search surface, never at normal program startup.
        // No network calls and no writes. Lazy resources remain shared with normal lookup.
        internal static void WarmSearch(string kind)
        {
            if(Interlocked.Exchange(ref warming,1)!=0)return;
            _=Task.Run(()=>{
                try
                {
                    PrepareSearch(kind,CancellationToken.None,true);
                    if(kind==null || kind=="影视")_=localFilmCredits.Value;
                }
                catch(Exception ex) { System.Diagnostics.Trace.TraceWarning("搜索预读 "+ex.GetType().Name); }
                finally { Volatile.Write(ref warming,0); }
            });
        }
    }
}
