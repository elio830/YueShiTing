using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using WorkLookup = System.Threading.Tasks.Task<System.Collections.Generic.List<Journal.MatchItem>>;

namespace Journal
{
    static partial class Catalog
    {
        static async Task EnrichYear(MatchItem m, CancellationToken t)
        {
            try
            {
                var v = await Detail(m, t).ConfigureAwait(false);
                m.Year = v.Year;
            }
            catch
            {
                t.ThrowIfCancellationRequested();
            }
        }

        internal static async Task<List<MatchItem>> Search(string q, string kind, CancellationToken t, Action<List<MatchItem>> firstOnline = null, SearchReport report = null)
        {
            t.ThrowIfCancellationRequested();
            if(PublicOptions.Offline)return LocalSearch(q,kind,token:t);
            var previousReport=searchReport.Value;searchReport.Value=report ?? previousReport;
            try { return await SearchRequest(q,kind,t,firstOnline).ConfigureAwait(false); }
            finally {searchReport.Value=previousReport;}
        }

        static async Task<List<MatchItem>> SearchRequest(string q, string kind, CancellationToken t, Action<List<MatchItem>> firstOnline)
        {
            if(ReferenceKey(q) is string key)return await ResolveReference(key,kind,t,firstOnline,searchReport.Value?.LocalCopy(q,kind)).ConfigureAwait(false);
            q = LookupTitle(q);
            Data.Check(q.Length > 0 && q.Length <= 200, "作品名请输入 1–200 个字符。");
            var baseName=SearchTitle(q,out var year,out var marked);
            ReleaseMatches release=null;
            if(year!=null && !marked)
            {
                release=new ReleaseMatches(baseName,year,t);
                var literal=await SearchCore(q,kind,null,t,firstOnline,release).ConfigureAwait(false);
                if(LiteralYearTitle(literal,q,year))return literal;
            }
            return await SearchCore(baseName,kind,year,t,firstOnline,release).ConfigureAwait(false);
        }

        // A provider can match "title year" yet omit that release for "title"
        // alone. Keep exact dated hits separate until literal-title resolution is
        // finished. They never suppress alternate lookups or certify an identity.
        sealed class ReleaseMatches
        {
            readonly SearchText title;
            readonly string year;
            internal readonly List<MatchItem> Rows=new List<MatchItem>();
            internal ReleaseMatches(string q,string year,CancellationToken token)
            { title=new SearchText(q,token);this.year=year; }
            internal bool Matches(MatchItem m) => m.Year==year && QueryRank(title,m)>=8;
        }

        // A single source often tries several spellings through a rate-limited queue.
        // Its first useful batch is display-only. Keep the full, original order for
        // deduplication, family expansion, disk writes and any automatic selection.
        static async Task<List<MatchItem>[]> OrderedBatches(List<WorkLookup> jobs,string q,CancellationToken t,
            Action<List<MatchItem>> preview)
        {
            if(preview!=null && jobs.Count>1)
            {
                var pending=jobs.ToList();
                var text=new SearchText(q,t);
                while(pending.Count>1)
                {
                    var done=await Task.WhenAny(pending).ConfigureAwait(false);
                    pending.Remove(done);
                    if(!pending.Any(task=>!task.IsCompleted))break;
                    if(done.Status!=TaskStatus.RanToCompletion || !done.Result.Any(m=>QueryRank(text,m)>0))continue;
                    preview(done.Result.Select(CopyCandidate).ToList());
                    break;
                }
            }
            return await Task.WhenAll(jobs).ConfigureAwait(false);
        }

        // Only the main search loop publishes previews. Background readers never
        // mutate its ranking, and a completed group replaces its own preview.
        sealed class SearchPreviews
        {
            readonly Dictionary<WorkLookup,WorkLookup> owners=new Dictionary<WorkLookup,WorkLookup>();
            readonly Dictionary<WorkLookup,List<MatchItem>> visible=new Dictionary<WorkLookup,List<MatchItem>>();
            readonly List<WorkLookup> pending;
            internal SearchPreviews(List<WorkLookup> pending) { this.pending=pending; }

            internal WorkLookup Start(Func<Action<List<MatchItem>>,WorkLookup> start)
            {
                if(pending==null)return start(null);
                var first=new TaskCompletionSource<List<MatchItem>>(TaskCreationOptions.RunContinuationsAsynchronously);
                var group=start(rows=>first.TrySetResult(rows));
                if(!group.IsCompleted)
                {
                    owners.Add(first.Task,group);
                    pending.Add(first.Task);
                }
                return group;
            }

            internal bool IsPreview(WorkLookup done,List<MatchItem> rows)
            {
                if(owners.TryGetValue(done,out var group))
                {
                    visible[group]=rows;
                    owners.Remove(done);
                    return true;
                }
                visible.Remove(done);
                if(owners.Count>0)
                {
                    var first=owners.FirstOrDefault(pair=>pair.Value==done).Key;
                    if(first!=null){owners.Remove(first);pending.Remove(first);}
                }
                return false;
            }
            internal IEnumerable<MatchItem> Combine(List<MatchItem> final)
            {
                if(visible.Count==0)return final;
                var extra=new List<MatchItem>();
                foreach(var item in visible.Values.SelectMany(rows=>rows))
                    if(!final.Any(m=>SameResult(m,item)) && !extra.Any(m=>SameResult(m,item)))extra.Add(item);
                return final.Concat(extra);
            }
        }

        // Separate providers can first attach to different provisional hits.
        // After enrichment an otherwise empty subject stub may now have exactly
        // one complete counterpart. Drop only the stub, never transplant IDs.
        internal static void CollapseFilmStubs(List<MatchItem> rows)
        {
            if (rows.Count < 2) return;
            HashSet<MatchItem> remove = null;
            foreach (var stub in rows)
            {
                if (stub.Kind!="影视" || stub.Form!="影视" || Data.Filled(stub.Who) ||
                    stub.Key?.StartsWith("/douban/movie/", StringComparison.Ordinal)!=true ||
                    !Data.Filled(stub.Year) || !Data.Filled(stub.Douban) || ReferenceKey(stub.Douban)!=stub.Key ||
                    Data.Filled(stub.Imdb) || Data.Filled(stub.Wikidata) || Data.Filled(stub.Bgm) ||
                    Data.Filled(stub.Anilist) || stub.Community.HasValue) continue;
                var verified = rows.Where(m=>m!=stub && m.Kind=="影视" && m.Form=="电影" &&
                    Data.Filled(m.Imdb) && m.Year==stub.Year && m.Douban==stub.Douban &&
                    (m.Name==stub.Name || Data.Filled(m.Original) &&
                    string.Equals(m.Original,stub.Original,StringComparison.OrdinalIgnoreCase)) &&
                    SameResult(m,stub)).Take(2).Count();
                if (verified==1)
                {
                    if (remove==null) remove=new HashSet<MatchItem>();
                    remove.Add(stub);
                }
            }
            if (remove!=null) rows.RemoveAll(remove.Contains);
        }

        static async Task<List<MatchItem>> SearchCore(string q, string kind, string year, CancellationToken t, Action<List<MatchItem>> firstOnline, ReleaseMatches release)
        {
            bool probing=year==null && release!=null;
            var list = new List<MatchItem>();
            var query = new SearchText(q,t);
            if(query.Key.Length==0)return list;
            var term=WorkTerm(q,kind);
            var fresh=new List<MatchItem>();
            var people=new List<CreatorHit>();
            int Rank(MatchItem m) => QueryRankWithPeople(query,m,people);
            int MusicSupport(MatchItem m) => kind=="音乐" && QueryExact(m,q) && Data.Filled(m.Who)
                ? m.CommunityVotes.GetValueOrDefault() : 0;
            var lookups=new List<WorkLookup>();
            var previews=new SearchPreviews(firstOnline!=null?lookups:null);
            if(PublicOptions.Enabled("www.wikidata.org"))lookups.Add(Within(14,t,ct=>PublicWorks(term,kind,ct)));
            if((kind==null||kind=="书籍")&&PublicOptions.Enabled("openlibrary.org"))lookups.Add(OpenBooks(term,t));
            if((kind==null||kind=="音乐")&&PublicOptions.Enabled("musicbrainz.org"))lookups.Add(Within(12,t,ct=>MusicMatches(term,ct)));
            var types = kind == "书籍" ? new[]{1} : kind == "音乐" ? new[]{3} : kind == "影视" ? new[]{2,6} : new[]{1,2,3,6};
            var payload = new JavaScriptSerializer().Serialize(new { keyword=term, filter=new { type=types, nsfw=false } });
            Task<List<MatchItem>> neoSearch=null;
            if(PublicOptions.Enabled("neodb.social")){
                // Deliver a film match immediately even if the sibling TV page stalls.
                if(kind=="影视")
                    foreach(var category in new[]{"movie","tv"})
                        lookups.Add(Within(16,t,ct=>NeoPage(term,kind,category,ct,12)));
                else{
                    neoSearch=Within(16,t,ct=>NeoMatches(term,kind,ct,12));
                    lookups.Add(neoSearch);
                }
            }
            if(PublicOptions.Enabled("api.bgm.tv"))lookups.Add(BangumiMatches());
            var subjectIndex=new Dictionary<string,int>();
            var seedRows=year==null ? searchReport.Value?.LocalCopy(q,kind) : null;
            var local=seedRows ?? await Task.Run(()=>LocalSearch(q,kind,year,t),t).ConfigureAwait(false);
            t.ThrowIfCancellationRequested();
            foreach (var m in local) Merge(m);
            bool expanded=false;

            Task<List<MatchItem>> editions=null;
            string family=null;
            while (lookups.Count>0)
            {
                var done=await Task.WhenAny(lookups).ConfigureAwait(false);
                lookups.Remove(done);
                var found=await done.ConfigureAwait(false);
                t.ThrowIfCancellationRequested();
                if(previews.IsPreview(done,found))
                {
                    if(found.Count>0)Publish();
                    continue;
                }
                // Only direct catalog responses may suggest an alternate spelling, never the library or cached editions.
                if(!expanded && done!=editions)fresh.AddRange(found.Where(m=>m.Key!=null && !m.Key.StartsWith("/local/")));
                if(editions==null && (kind==null || kind=="书籍") &&
                    PublicOptions.Enabled("neodb.social") && (done==neoSearch || expanded) &&
                    FamilySeed(found,q,searchReport.Value?.BookHint) is MatchItem seed){
                    var copy=Data.Copy(seed);
                    family=copy.NeoWork;
                    editions=NeoFamily(copy,t,searchReport.Value?.FirstEditions);
                    lookups.Add(editions);
                }
                foreach(var m in found)
                {
                    if(probing && release.Matches(m))release.Rows.Add(CopyCandidate(m));
                    Merge(m);
                }
                if(lookups.Count==0 && !expanded && !list.Any(m=>Rank(m)>=7 && Evidence(m)>0 && (year==null||m.Year==year))){
                    expanded=true;
                    lookups.Add(previews.Start(first=>RecallOnline(q,kind,fresh,t,first)));
                    if(SearchAvailable("www.wikidata.org") && SearchAvailable("neodb.social") && !list.Any(m=>Rank(m)>=4))
                        lookups.Add(Within(9,t,ct=>TranslatedWorks(term,kind,ct)));
                    lookups.Add(ExpandPeople());
                }
                if(firstOnline!=null && (lookups.Count>0 || probing && release.Rows.Count>0) && found.Any(m=>PreviewRank(m)>0)) Publish();
            }
            int PreviewRank(MatchItem m) => probing && release.Matches(m) ? Math.Max(7,Rank(m)) : Rank(m);
            void Publish()
            {
                var batch=previews.Combine(list).Where(m=>PreviewRank(m)>0).OrderByDescending(m=>year!=null && m.Year==year)
                    .ThenByDescending(PreviewRank).ThenByDescending(MusicSupport)
                    .ThenByDescending(m=>kind=="音乐" && QueryExact(m,q) && Data.Filled(m.MusicGroup))
                    .ThenByDescending(Evidence).Take(20).Select(CopyCandidate).ToList();
                if(batch.Count>0)firstOnline?.Invoke(batch);
            }
            async Task<List<MatchItem>> ExpandPeople()
            {
                people=await Within(8,t,ct=>QueryPeople(q,kind,list.ToList(),ct)).ConfigureAwait(false);
                foreach(var h in people)RememberCredits(h,new List<Pick>(),identityOnly:true);
                return new List<MatchItem>();
            }
            async Task<List<MatchItem>> BangumiMatches()
            {
                var rows=new List<MatchItem>();
                try
                {
                    var bg = Parse(Encoding.UTF8.GetString(await Bytes(BgmApi + "/v0/search/subjects?limit=8", t, payload,4).ConfigureAwait(false)));
                    foreach (var d in Rows(bg))
                    {
                        var m=BangumiItem(d);
                        if(m!=null && types.Any(n=>n.ToString()==S(d,"type")) && Rank(m)>0)rows.Add(m);
                    }
                }
                catch { t.ThrowIfCancellationRequested(); }
                return rows;
            }
            void Merge(MatchItem m)
            {
                var subject=DoubanBook(m)?DbPage(m,m.Douban):null;
                int idx;
                if(subject==null || !subjectIndex.TryGetValue(subject,out idx) || !SameResult(list[idx],m))
                    idx=list.FindIndex(old=>SameResult(old,m));
                if(subject!=null)subjectIndex[subject]=idx<0?list.Count:idx;
                if (idx<0)
                {
                    if(subject!=null && m.Key.StartsWith("/douban/"))m.Pic=BookImage(m.Pic);
                    list.Add(m); return;
                }
                var prior=list[idx];
                bool book=DoubanBook(m) || DoubanBook(prior);
                if (book ? DoubanBook(m) && (!DoubanBook(prior) || m.Key.StartsWith("/douban/") &&
                    (!prior.Key.StartsWith("/douban/") || Data.Filled(m.BookWork) || Data.Filled(m.Publisher))) :
                    !NeoKey(prior.Key,prior.Kind) && NeoKey(m.Key,m.Kind) || prior.Key.StartsWith("/local/") && !m.Key.StartsWith("/local/"))
                { list[idx]=m; m=prior; prior=list[idx]; }
                if(m.SearchAliases!=null)
                    prior.SearchAliases=prior.SearchAliases==null?m.SearchAliases:prior.SearchAliases.Union(m.SearchAliases).ToArray();
                prior.Who=First(prior.Who,m.Who);prior.Year=First(prior.Year,m.Year);
                prior.Imdb=First(prior.Imdb,m.Imdb); prior.Douban=First(prior.Douban,m.Douban);
                prior.Bgm=First(prior.Bgm,m.Bgm); prior.Anilist=First(prior.Anilist,m.Anilist);
                prior.Ol=First(prior.Ol,m.Ol); prior.Wikidata=First(prior.Wikidata,m.Wikidata);
                prior.Rym=First(prior.Rym,m.Rym); prior.Discogs=First(prior.Discogs,m.Discogs);
                prior.MusicGroup=First(prior.MusicGroup,m.MusicGroup);
                if(!Data.Filled(prior.Recording) && Data.Filled(m.Recording) && WorkTypes.FromMatch(prior)=="单曲")
                    prior.Recording=m.Recording;
                var aliases=Titles(prior).Concat(Titles(m)).Where(Data.Filled).Distinct().Take(100).ToArray();
                prior.Aliases=aliases; prior.ChineseName=First(prior.ChineseName,m.ChineseName);
                if(book || prior.Kind=="书籍" && prior.Key==m.Key) MergeBook(prior,m);
                else if(!AllowedCover(prior.Pic)) prior.Pic=m.Pic;
            }
            if(!probing && release!=null)foreach(var m in release.Rows)Merge(m);
            CollapseFilmStubs(list);
            var same = list.Where(m => QueryExact(m, q)).ToList();
            t.ThrowIfCancellationRequested();
            RememberSearch(q, kind, year, list.Where(m=>Rank(m)>0).OrderByDescending(Rank)
                .ThenByDescending(Evidence));
            if (same.Count > 1 || year != null)
                await Task.WhenAll(same.Where(m => m.Kind == "影视" && !Data.Filled(m.Year)).Take(5).Select(m => EnrichYear(m, t))).ConfigureAwait(false);
            var queryKey = query.Key;
            var singles = list.Where(m => m.Form == "单曲" && NeoKey(m.Key,"音乐")).ToList();
            var regional = list.FirstOrDefault(m=>m.Storefront=="tw" && Exact(m,q));
            bool knownAlbum = list.Any(m=>m.Form=="音乐专辑" && (NeoKey(m.Key,"音乐") || m.Key.StartsWith("/local/")) && Exact(m,q));
            bool HasConfirmedAlternative(MatchItem m) => m.Form=="单曲" && m.Key.StartsWith("/local/") && Data.Filled(m.CollectionName) &&
                singles.Any(n=>Exact(n,m.Name) && PerformerMatches(n.Who,m.Who) && (year==null || year==n.Year));
            bool Related(MatchItem m) => family!=null && m.Kind=="书籍" && m.NeoWork==family;
            var relevant = list.Where(m=>Rank(m)>0 || Related(m)).ToList();
            var top = relevant.OrderByDescending(m => year != null && m.Year == year && (Exact(m, q) || EditionForYear(m,q,year)))
                .ThenByDescending(m => m.Form == "单曲" && !HasConfirmedAlternative(m) &&
                    (SearchKey(m.Name+m.Who)==queryKey || SearchKey(m.Who+m.Name)==queryKey ||
                    m==regional && !knownAlbum && Data.Filled(m.CollectionName)))
                .ThenByDescending(m => !HasConfirmedAlternative(m))
                .ThenByDescending(m => QueryExact(m, q))
                .ThenByDescending(Rank)
                .ThenByDescending(MusicSupport)
                .ThenByDescending(m => kind=="音乐" && WorkTypes.FromMatch(m)=="专辑" && Data.Filled(m.MusicGroup))
                .ThenByDescending(Evidence).ThenByDescending(m=>m.CommunityVotes.GetValueOrDefault())
                .ThenByDescending(m=>ChineseTitles.Chinese(q) && ChineseTitles.Chinese(m.Name)).Take(30).ToList();
            return top.Concat(relevant.Where(EditionCandidate)).Distinct().ToList();
        }

    }
}
