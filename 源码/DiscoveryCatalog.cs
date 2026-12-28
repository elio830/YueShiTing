using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace Journal
{
    [System.Runtime.Serialization.DataContract]
    class CreatorHit
    {
        [System.Runtime.Serialization.DataMember] public string Id, Name, Info, Kind, Original;
        [System.Runtime.Serialization.DataMember] public string[] Aliases, OpenLibraryIds;
        [System.Runtime.Serialization.DataMember(EmitDefaultValue=false)] public int BookCount;
        [System.Runtime.Serialization.DataMember(EmitDefaultValue=false)] public string MusicBrainzId, WikidataId;
        internal bool LocalOnly, Ambiguous, ByReference;
        // Catalog display metadata only. Never rewrite an imported byline or a serialized identity.
        internal bool EnglishCredit;
        internal string[] FullNameAliases;
        internal bool ByTitle;
        internal List<Pick> DirectCredits;
        // Provisional bylines for this result only. Keep out of the author-ID cache.
        internal List<Pick> SignedBooks;
        internal string DirectoryStatus; // Last successful public sources, not persisted.
        public IEnumerable<string> Names() => new[] {Name, Original}.Concat(Aliases ?? Array.Empty<string>()).Where(Data.Filled);
        public override string ToString() => Name + "   ·   " + Info;
    }

    static partial class Catalog
    {
        internal static async Task<List<CreatorHit>> Creators(string q, string kind, CancellationToken t,Task<List<Json>> shared=null, SearchReport report=null,Func<List<CreatorHit>,Task> partial=null)
        {
            var previous=searchReport.Value;searchReport.Value=report??previous;
            try{return await CreatorSearch(q,kind,t,shared,partial).ConfigureAwait(false);}finally{searchReport.Value=previous;}
        }
        static async Task<List<CreatorHit>> CreatorSearch(string q,string kind,CancellationToken t,Task<List<Json>> shared,Func<List<CreatorHit>,Task> partial)
        {
            var a = new List<CreatorHit>();
            if(TryCreatorReference(q,out _,out _) || CreatorLink(q))return await CreatorReference(q,kind,t).ConfigureAwait(false);
            if(kind==null && CreatorQuestionName(q,out var media)!=null)kind=media;
            q = PersonQuery(q);
            Data.Check(q.Length > 0 && q.Length <= 160, "请输入创作者姓名（不超过 160 字）。");
            t.ThrowIfCancellationRequested();
            if(PublicOptions.Offline)return LocalCreators(q,kind);
            var known = KnownCreator(q,kind);
            var query = new SearchText(q);
            var local=LocalCreators(q,kind);
            a.AddRange(local.Where(h=>!h.LocalOnly));
            if (query.Key.Length == 0) return a;
            if(kind=="书籍")
                a.AddRange(await BookCreators(q,t,shared,partial).ConfigureAwait(false));
            else
            {
                bool unfamiliar=!a.Any(h=>PersonRank(query,h)>=4);
                var credits=unfamiliar && query.Key.Length>=2 && PublicOptions.Enabled("neodb.social")
                    ? Within(6,t,ct=>CreditedPeople(q,kind,ct)):Task.FromResult(new List<CreatorHit>());
                if(kind=="影视")
                {
                    var batches=await CreatorBatches(query,t,partial,PeopleWithRole(q,kind,t,shared),credits).ConfigureAwait(false);
                    a.AddRange(batches.SelectMany(hits=>hits));
                }
                else
                {
                    var linked=Within(8,t,ct=>WikiPeople(q,kind,ct,shared));
                    var artists=PublicOptions.Enabled("musicbrainz.org")?Within(9,t,ct=>ArtistNames(q,ct)):Task.FromResult(new List<CreatorHit>());
                    var batches=await CreatorBatches(query,t,partial,linked,artists,credits).ConfigureAwait(false);
                    a.AddRange(batches.SelectMany(hits=>hits));
                }
            }
            t.ThrowIfCancellationRequested();
            a.AddRange(local.Where(h=>h.LocalOnly));
            var result=RankPeople(a,query,known);
            foreach(var h in result.Where(x=>!x.LocalOnly && !x.ByTitle && !x.Ambiguous && PersonRank(query,x)>=4).Take(5))
                RememberCredits(h,new List<Pick>(),identityOnly:true);
            return result;
        }

        static bool TextOnlyCreator(CreatorHit h)=>Is(h.Id,@"^N[BMD][A-F0-9]{24}$");

        static List<CreatorHit> RankPeople(IEnumerable<CreatorHit> a,SearchText query,CreatorHit known)
        {
            var merged=new List<CreatorHit>();
            foreach(var hit in a) {int i=merged.FindIndex(h=>SamePerson(h,hit));if(i<0)merged.Add(hit);else merged[i]=MergePerson(merged[i],hit);}
            var result=merged.Where(h=>PersonRank(query,h)>0)
                .OrderByDescending(h=>known!=null && SamePerson(h,known)).ThenByDescending(h=>PersonRank(query,h))
                .ThenBy(h=>h.LocalOnly).ThenBy(TextOnlyCreator).ThenByDescending(DirectoryWeight).ThenByDescending(h=>h.BookCount).Take(30).ToList();
            return MarkNamesakes(result);
        }

        static List<Pick> CombineBookRows(List<Pick> prior, List<Pick> rows) =>
            (prior ?? new List<Pick>()).Concat(rows).GroupBy(p => p.PreviewKey()).Select(g => g.First()).ToList();

        // NeoDB search rows carry a byline, not an author ID. Show those books on an
        // existing card only for one verified author and individually matching credits.
        // Leave real identifiers and the cached objects separate, including on a retry.
        static void GroupSignedBooks(List<CreatorHit> people)
        {
            foreach (var hint in people.Where(h => h.Kind == "书籍" && !h.ByReference &&
                h.Id?.StartsWith("NB", StringComparison.Ordinal) == true && TextOnlyCreator(h)).ToArray())
            {
                var person = FullCredit(hint.Name, "书籍");
                if (person == null || ShortBookName(person) || ShelfIds(hint).Length != 0) continue;
                var matches = people.Where(h => h.Kind == "书籍" && !h.LocalOnly && !TextOnlyCreator(h) &&
                    (SamePerson(h, person) || h.Names().Any(n => FullCredit(n, "书籍") == person))).Take(2).ToArray();
                if (matches.Length != 1 || !SamePerson(matches[0], person) ||
                    matches[0].Ambiguous || matches[0].ByTitle || matches[0].ByReference) continue;
                var books = hint.DirectCredits?.Count > 0 ? hint.DirectCredits : PriorWorks(hint);
                if (books.Count == 0 || !books.All(p => p?.Kind == "书籍" &&
                    Byline(First(p.By, p.Item?.Who), "书籍").Any(c => c.Person == person))) continue;
                var anchor = matches[0];
                var card = Data.Copy(anchor);
                card.EnglishCredit = anchor.EnglishCredit;
                card.FullNameAliases = anchor.FullNameAliases;
                card.DirectCredits = anchor.DirectCredits;
                card.SignedBooks = CombineBookRows(anchor.SignedBooks, books);
                people[people.IndexOf(anchor)] = card;
                people.Remove(hint);
            }
        }

        internal static List<CreatorHit> MarkNamesakes(List<CreatorHit> result)
        {
            if(result.Count<2)return result;
            GroupSignedBooks(result);
            IEnumerable<string> FullNames(CreatorHit h)=>new[]{h.Name,h.Original}.Where(Data.Filled)
                .Select(n=>h.Kind+"|"+PersonKey(n)).Distinct();
            var identities=result.Where(h=>!h.LocalOnly && !TextOnlyCreator(h))
                .SelectMany(h=>FullNames(h),(h,name)=>new {h,name}).ToLookup(x=>x.name,x=>x.h);
            for(int i=0;i<result.Count;i++)
            {
                var hit=result[i];
                if(hit.Ambiguous || hit.LocalOnly || !FullNames(hit).Any(name=>identities[name].Any(other=>!SamePerson(hit,other))))continue;
                var marked=Data.Copy(hit);
                marked.ByTitle=hit.ByTitle;marked.DirectCredits=hit.DirectCredits;marked.Ambiguous=true;
                result[i]=marked;
            }
            return result;
        }

        // Deliver the first useful source without waiting for a slow sibling. The final list
        // is still assembled in source order so transient response times cannot change ranking.
        static async Task<List<CreatorHit>[]> CreatorBatches(SearchText query,CancellationToken token,
            Func<List<CreatorHit>,Task> partial,params Task<List<CreatorHit>>[] sources)
        {
            if(partial!=null)
            {
                var pending=sources.ToList();
                while(pending.Count>0)
                {
                    var completed=await Task.WhenAny(pending).ConfigureAwait(false);
                    pending.Remove(completed);
                    var hits=RankPeople(await completed.ConfigureAwait(false),query,null);
                    token.ThrowIfCancellationRequested();
                    if(hits.Count==0)continue;
                    if(pending.Any(task=>!task.IsCompleted))await partial(hits).ConfigureAwait(false);
                    break;
                }
            }
            return await Task.WhenAll(sources).ConfigureAwait(false);
        }

        static async Task<List<CreatorHit>> CreditedPeople(string q,string kind,CancellationToken t)
        {
            var url=Neo+"/api/catalog/search?query="+E(q)+"&category="+(kind=="影视"?"movie":"music");
            var result=await DirectoryJson(url,t,4).ConfigureAwait(false);
            if(kind=="影视")return DirectorsFromCredits(q,result);
            return ArtistsFromCredits(q,result);
        }

        static List<CreatorHit> ArtistsFromCredits(string q,Json result)
        {
            var key=PersonKey(q);
            var rows=Rows(result).Where(r=>S(r,"type")=="Album").Select(r=>new{Item=FromNeo(r),
                Names=Arr(r,"artist").OfType<string>().Where(Data.Filled).ToArray()}).Where(x=>x.Item!=null).ToList();
            return rows.SelectMany(x=>x.Names).Where(n=>PersonKey(n).Contains(key)).GroupBy(PersonKey).Take(8)
                .Select(g=>new CreatorHit{Kind="音乐",Name=g.First(),Id="NM"+StableId(g.First()),
                    Info="NeoDB · 按音乐署名检索，请核对同名音乐人",
                    DirectCredits=rows.Where(x=>x.Names.Any(n=>PersonKey(n)==g.Key)).Select(x=>Pick.From(x.Item))
                        .GroupBy(p=>p.Item.Key).Select(a=>a.First()).ToList()}).ToList();
        }

        internal static List<CreatorHit> DirectorsFromCredits(string q,Json result)
        {
            var people=new List<CreatorHit>(); var key=PersonKey(q);
            if(key.Length<2)return people;
            var rows=Rows(result).Where(r=>S(r,"type")=="Movie" || S(r,"type")=="TVSeason" || S(r,"type")=="TVShow").Select(r=>new{Item=FromNeo(r),Names=Arr(r,"director").OfType<string>().Where(Data.Filled).ToList()})
                .Where(r=>r.Item!=null).ToList();
            var indexed=Shelves.Builtin.Where(s=>s.Kind=="影视").SelectMany(s=>s.Rows.Select(r=>new{s.Site,r.Value.Imdb,r.Value.By}))
                .Where(p=>Data.Filled(p.Imdb) && Data.Filled(p.By) && !ChineseTitles.Chinese(p.By) && !Is(p.By,@"[,、/&;]| and ")).ToLookup(p=>p.Imdb);
            foreach(var name in rows.SelectMany(r=>r.Names).Where(n=>PersonKey(n).Contains(key)).Distinct().Take(8))
            {
                var signed=rows.Where(r=>r.Names.Contains(name)).ToList();
                // Require solo directing credits, identical IMDb IDs and agreement across films or sources.
                var by=signed.Where(r=>r.Names.Count==1 && Data.Filled(r.Item.Imdb)).Select(r=>r.Item.Imdb).Distinct()
                    .SelectMany(id=>indexed[id]).ToList();
                var corroborated=by.Select(p=>p.Imdb).Distinct().Count()>1 || by.Select(p=>p.Site).Where(Data.Filled).Distinct().Count()>1;
                string original=corroborated && by.Select(p=>PersonKey(p.By)).Distinct().Count()==1 ? by[0].By : null;
                string idKey;
                using(var sha=System.Security.Cryptography.SHA256.Create())
                    idKey="ND"+BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(name))).Replace("-","").Substring(0,24);
                people.Add(new CreatorHit{Kind="影视",Id=idKey,Name=name,Original=original,
                    Info="NeoDB · 按导演署名汇总，可能有同名导演",DirectCredits=signed.Select(r=>Pick.From(r.Item)).ToList()});
            }
            return people;
        }

        static async Task<List<Pick>> DirectorList(CreatorHit h,CancellationToken t)
        {
            var exact=await Within(6,t,async ct=>DirectorsFromCredits(h.Name,
                await DirectoryJson(Neo+"/api/catalog/search?query="+E(h.Name)+"&category=movie",ct,5).ConfigureAwait(false))
                .Where(d=>d.Id==h.Id).SelectMany(d=>d.DirectCredits).ToList()).ConfigureAwait(false);
            var list=exact.Concat(h.DirectCredits??new List<Pick>()).GroupBy(p=>p.Item.Key).Select(g=>g.First()).ToList();
            h.DirectoryStatus="NeoDB 导演署名 "+list.Count+" 项";
            return list;
        }

        internal static bool DirectorOccupation(IEnumerable<string> roles, string description) =>
            roles.Contains("Q2526255") || Is(description, @"(?i)\b(film director|filmmaker|television director|documentary director|animation director|cinema director|movie director)\b|导演|導演|監督|영화감독|кинорежисс[её]р|filmregisseur|director(?:a)? de cine|réalisat(?:eur|rice) de cinéma");

        static CreatorHit ForCreditLookup(CreatorHit h)
        {
            var copy=Data.Copy(h);
            if(ShortBookName(h) && !ChineseTitles.Chinese(h.Original))copy.Original=null;
            copy.Aliases=(h.Aliases??Array.Empty<string>()).Where(n=>(!ShortBookName(h) || ChineseTitles.Chinese(n)) && PersonKey(n).Length>=4 &&
                creatorAliases.Value[PersonKey(n)].Where(x=>x.Kind==h.Kind).All(x=>SamePerson(x,h))).ToArray();
            return copy;
        }

        internal static async Task<List<Pick>> Credits(CreatorHit h, CancellationToken t,Func<BookBatch,Task> first=null)
        {
            t.ThrowIfCancellationRequested();
            if(h.LocalOnly || !Data.Filled(h.Id) || PublicOptions.Offline)return LocalCredits(h);
            h.DirectoryStatus=null;
            var named=TextOnlyCreator(h);
            var useNeo=!h.ByReference && PublicOptions.Enabled("neodb.social") && !h.ByTitle && !h.Id.StartsWith("ND") && (!h.Ambiguous || named);
            var extra=useNeo ? Within(13,t,ct=>SignedCatalog(ForCreditLookup(h),null,ct)) : Task.FromResult(new List<Pick>());
            var byPerformer=h.Kind=="音乐" && Is(h.Id,@"^Q[1-9]\d{0,12}$");
            var main=h.Kind=="书籍"?BookCredits(h,t,first):h.Kind=="影视"?
                (h.Id.StartsWith("ND")?DirectorList(h,t):SignedDirectory(h,t)):
                byPerformer?Within(8,t,ct=>PerformerDirectory(h,ct)):Within(14,t,ct=>ArtistCredits(h,ct));
            bool sent=false;
            if(h.Kind!="书籍" && first!=null)
            {
                var completed=await Task.WhenAny(main,extra).ConfigureAwait(false);
                var rows=await completed.ConfigureAwait(false);
                t.ThrowIfCancellationRequested();
                if(rows.Count>0 && (!main.IsCompleted || !extra.IsCompleted))
                {
                    await first(new BookBatch{Rows=OrderCredits(h,CopyCredits(rows),new List<Pick>())}).ConfigureAwait(false);
                    sent=true;
                }
            }
            var a=await main.ConfigureAwait(false);
            var signed=await extra.ConfigureAwait(false);
            t.ThrowIfCancellationRequested();
            // A later catalog request can fail after the candidate search already returned
            // signed albums. Keep the original evidence without linking it to a different ID.
            if (h.SignedBooks != null && !h.Ambiguous && !h.ByReference)
                signed = CombineBookRows(signed, CopyCredits(h.SignedBooks));
            if(h.Id.StartsWith("NM") && h.DirectCredits!=null)
                signed=DistinctMusic(signed.Concat(h.DirectCredits));
            if(h.Kind=="音乐" && a.Count==0 && !byPerformer && PerformerAnchor(h)!=null)
            {
                if(!sent && signed.Count>0 && first!=null)
                    await first(new BookBatch{Rows=OrderCredits(h,CopyCredits(signed),new List<Pick>())}).ConfigureAwait(false);
                a=await Within(8,t,ct=>PerformerDirectory(h,ct)).ConfigureAwait(false);
                t.ThrowIfCancellationRequested();
                byPerformer=a.Count>0;
            }
            if(h.Kind=="音乐")h.DirectoryStatus=a.Count>0?byPerformer?"Wikidata 表演者署名 "+a.Count+" 项":"MusicBrainz "+a.Count+" 项":null;
            if(signed.Count>0)
                h.DirectoryStatus=string.Join(" ／ ",new[]{h.DirectoryStatus,"NeoDB 署名 "+signed.Count+" 项（请核对同名）"}.Where(Data.Filled));
            var primary=signed.Count>0 && !named?CopyCredits(a):a;
            var fresh=OrderCredits(h,primary.Concat(signed),new List<Pick>());
            if(fresh.Count==0 && h.Ambiguous && !named)
                h.DirectoryStatus="存在同名创作者，未合并仅有姓名的署名。可返回候选页逐项核对。";
            else if(h.Kind=="音乐" && a.Count==0 && MusicArtistId(h)!=null && PublicOptions.Enabled("musicbrainz.org"))
                h.DirectoryStatus=string.Join(" ／ ",new[]{"MusicBrainz 暂未返回作品",h.DirectoryStatus}.Where(Data.Filled));
            // Text-only supplemental credits are useful to inspect but cannot certify an ID.
            if(named)RememberCredits(h,fresh);
            else if(!h.ByTitle)RememberCredits(h,a);
            else
            {
                // A candidate's translated name must not become an automatic creator alias.
                var verified=new CreatorHit{Kind=h.Kind,Id=h.Id,Name=h.Original,Original=h.Original,OpenLibraryIds=h.OpenLibraryIds,Info="Open Library · 作者目录"};
                RememberCredits(verified,a);
            }
            return fresh;
        }

        internal static async Task<MatchItem> ResolvePick(Pick p, CancellationToken t)
        {
            if (p.Item != null)
                return await AppleEdition(p.Item,t).ConfigureAwait(false);
            if (p.Album && ChartItem(p) is MatchItem albumSeed)
                return albumSeed; // Attach providers in Collect, without replacing the original release with a reissue.
            MatchItem fallback=null;
            if (p.Kind=="影视" && Is(p.Imdb,@"^tt\d{6,12}$"))
            {
                fallback=ChartItem(p) ?? LocalItem(p);
                if (!Data.Filled(fallback.Douban)) fallback.Key="/imdb/"+p.Imdb;
                fallback.Wikidata=G(p.Url,@"^https://www\.wikidata\.org/wiki/(Q\d+)$");
                bool SameFilm(MatchItem m) => m.Kind=="影视" && m.Imdb==p.Imdb && NeoKey(m.Key,m.Kind) &&
                    (!Data.Filled(fallback.Douban) || !Data.Filled(m.Douban) || m.Douban==fallback.Douban);
                var prior=RecalledSearch().FirstOrDefault(m=>SameFilm(m) && UsablePoster(m.Pic));
                if(prior!=null && prior.SourceDay==Data.Today)return Data.Copy(prior);
                var byId=await AdditionalSearch(p.Imdb,"影视",t).ConfigureAwait(false);
                var verified=byId.FirstOrDefault(m=>SameFilm(m) && UsablePoster(m.Pic));
                if(verified!=null)return verified;
                if(prior!=null)return Data.Copy(prior);
            }
            List<MatchItem> candidates;
            try { candidates=await Search(p.Title,p.Kind,t).ConfigureAwait(false); }
            catch when (fallback!=null && !t.IsCancellationRequested) { return fallback; }
            if (fallback!=null)
            {
                var exact=candidates.FirstOrDefault(m=>m.Imdb==p.Imdb && NeoKey(m.Key,m.Kind) &&
                    (!Data.Filled(fallback.Douban) || !Data.Filled(m.Douban) || m.Douban==fallback.Douban));
                if(exact!=null) return exact;
                fallback.Pic=candidates.FirstOrDefault(m=>m.Imdb==p.Imdb && AllowedCover(m.Pic))?.Pic;
                return fallback;
            }
            var a = candidates.Where(m => p.Same(Pick.From(m))).GroupBy(m => m.Key).Select(g => g.First()).ToList();
            var subject = DbPage(new MatchItem { Kind = p.Kind }, p.Url);
            if (subject != null)
            {
                var linked = candidates.FirstOrDefault(m => m.Douban == subject && !m.Key.StartsWith("/local/"));
                if (linked != null) return linked;
                return new MatchItem { Kind = p.Kind, Form = p.Form, Name = First(p.Local, p.Title), Original = p.Title,
                    Who = p.By, Year = p.Year, Imdb = p.Imdb, Douban = subject,
                    Key = "/douban/" + SiteHost(p.Kind) + "/" + new Uri(subject).Segments.Last().TrimEnd('/') };
            }
            var catalogMatches = a.Where(m => !m.Key.StartsWith("/local/")).ToList();
            if (catalogMatches.Count == 1) return catalogMatches[0];
            if (a.Count == 1)
                return a[0];
            return null;
        }

        internal static async Task<List<KeyValuePair<string, Pick>>> WeeklyBooks(CancellationToken t)
        {
            var j = await Get("https://openlibrary.org/trending/weekly.json?limit=20", t).ConfigureAwait(false);
            var rows = Rows(j, "works").Take(20).Select((r, i) => new KeyValuePair<string, Pick>((i + 1).ToString(), new Pick { Title = S(r, "title"), By = Person(r, "author_name"), Kind = "书籍", Form = "书籍", Year = S(r, "first_publish_year"), Url = "https://openlibrary.org" + S(r, "key") })).ToList();
            Data.Check(rows.Count > 0 && rows.All(r => Data.Filled(r.Value.Title) && Is(r.Value.Url, @"^https://openlibrary\.org/works/OL\d+W$")), "周榜暂不可用");
            return rows;
        }

        internal static async Task<Rating> PublicBookScore(Pick p, CancellationToken t)
        {
            string id = G(p.Url, @"^https://openlibrary\.org/works/(OL\d+W)$");
            if (id == "")
            {
                if (!Data.Filled(p.By))
                    return null;
                var j = await Get("https://openlibrary.org/search.json?limit=8&fields=key,title,author_name,author_key,ratings_average,ratings_count&title=" + E(p.Title) + "&author=" + E(p.By), t).ConfigureAwait(false);
                var hits = new List<Json>();
                foreach (var r in Rows(j, "docs").Where(x => Pick.Norm(p.Title) == Pick.Norm(S(x, "title")) && Is(S(x, "key"), @"^/works/OL\d+W$")).Take(4))
                {
                    bool same = Arr(r, "author_name").OfType<string>().Any(n => Pick.Norm(p.By) == Pick.Norm(n));
                    if (!same)
                    {
                        var author = Arr(r, "author_key").OfType<string>().FirstOrDefault();
                        if (Is(author, @"^OL\d+A$"))
                        {
                            var info = await Get("https://openlibrary.org/authors/" + author + ".json", t).ConfigureAwait(false);
                            same = Arr(info, "alternate_names").OfType<string>().Any(n => Pick.Norm(n) == Pick.Norm(p.By));
                        }
                    }

                    if (same)
                        hits.Add(r);
                }

                if (hits.Count != 1)
                    return null;
                var hit = hits[0];
                var val = Num(S(hit, "ratings_average"));
                var count = Count(S(hit, "ratings_count"));
                if (val > 0 && val <= 5 && count.HasValue)
                    return new Rating
                    {
                        Site = "Open Library",
                        Value = decimal.Round(val.Value, 2),
                        Scale = 5,
                        Votes = count,
                        Url = "https://openlibrary.org" + S(hit, "key"),
                        Date = Data.Today
                    };
                id = S(hit, "key").Split('/').Last();
            }

            var snap = new Snapshot
            {
                Item = new MatchItem()
            };
            await BookRatings(snap, Task.FromResult(id), t).ConfigureAwait(false);
            return snap.Scores.FirstOrDefault();
        }

        internal static async Task<List<Rating>> QuickRates(Pick p, MatchItem m, CancellationToken t)
        {
            var s = new Snapshot
            {
                Item = m
            };
            if (m != null)
            {
                if(CommunityScore(m) is Rating community)MergeScore(s,community);
                AddChartScores(s);AddRymArchive(s);
                if (m.Kind == "书籍" || m.Kind == "音乐")
                    try
                    {
                        if (m.Kind == "书籍")
                            await BookRatings(s, WorkId(m, t), t).ConfigureAwait(false);
                        else if (!p.Track)
                            await MusicPressByGroup(s, t, false).ConfigureAwait(false);
                    }
                    catch
                    {
                        t.ThrowIfCancellationRequested();
                    }
            }

            if (p.Kind == "书籍" && !s.Scores.Any(r => r.Site == "Open Library") && p.Initial == null)
                try
                {
                    var r = await PublicBookScore(p, t).ConfigureAwait(false);
                    if (r != null)
                        s.Scores.Add(r);
                }
                catch
                {
                    t.ThrowIfCancellationRequested();
                }

            if (m != null && !p.Track)
                AddRymArchive(s);
            return s.Scores;
        }
    }
}
