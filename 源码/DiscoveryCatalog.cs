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
        internal bool ByTitle;
        internal List<Pick> DirectCredits;
        internal string DirectoryStatus; // Last successful public sources, not persisted.
        public IEnumerable<string> Names() => new[] {Name, Original}.Concat(Aliases ?? Array.Empty<string>()).Where(Data.Filled);
        public override string ToString() => Name + "   ·   " + Info;
    }

    static partial class Catalog
    {
        internal static async Task<List<CreatorHit>> Creators(string q, string kind, CancellationToken t,Task<List<Json>> shared=null, SearchReport report=null)
        {
            var previous=searchReport.Value;searchReport.Value=report??previous;
            try{return await CreatorSearch(q,kind,t,shared).ConfigureAwait(false);}finally{searchReport.Value=previous;}
        }
        static async Task<List<CreatorHit>> CreatorSearch(string q,string kind,CancellationToken t,Task<List<Json>> shared)
        {
            var a = new List<CreatorHit>();
            q = PersonQuery(q);
            Data.Check(q.Length > 0 && q.Length <= 160, "请输入创作者姓名（不超过 160 字）。");
            var known = KnownCreator(q);
            var query = new SearchText(q);
            a.AddRange(AllKnownCreators().Where(h=>h.Kind==kind && PersonRank(query,h)>0));
            a.AddRange(PriorCreators(q,kind));
            if (query.Key.Length == 0) return a;
            if (kind == "影视")
            {
                a.AddRange(await PeopleWithRole(q,kind,t,shared).ConfigureAwait(false));
            }
            else if (kind == "书籍")
            {
                a.AddRange(await BookCreators(q,t,shared).ConfigureAwait(false));
            }
            else
            {
                var linked=Within(8,t,ct=>WikiPeople(q,kind,ct,shared));
                var names=PublicOptions.Enabled("musicbrainz.org") ? Within(9,t,ct=>ArtistNames(q,ct)) : Task.FromResult(new List<CreatorHit>());
                // Prefer a linked multilingual identity over a name-only match at equal rank.
                a.InsertRange(0,await linked.ConfigureAwait(false));
                a.AddRange(await names.ConfigureAwait(false));
            }

            if(kind!="书籍" && query.Key.Length>=2 && PublicOptions.Enabled("neodb.social") && !a.Any(h=>PersonRank(query,h)>=4))
                a.AddRange(await Within(kind=="影视"?3:7,t,ct=>CreditedPeople(q,kind,ct)).ConfigureAwait(false));
            var merged=new List<CreatorHit>();
            foreach(var hit in a) {int i=merged.FindIndex(h=>SamePerson(h,hit));if(i<0)merged.Add(hit);else merged[i]=MergePerson(merged[i],hit);}
            var result=merged.Where(h=>PersonRank(query,h)>0)
                .OrderByDescending(h=>known!=null && SamePerson(h,known)).ThenByDescending(h=>kind=="书籍" && PersonRank(query,h)>=4 ? 4 : PersonRank(query,h))
                .ThenByDescending(h=>DirectoryWeight(h)).ThenByDescending(h=>PersonRank(query,h)).ThenByDescending(h=>h.BookCount).Take(30).ToList();
            foreach(var h in result.Where(x=>!x.ByTitle))RememberCredits(h,new List<Pick>(),identityOnly:true);
            return result;
        }

        static async Task<List<CreatorHit>> CreditedPeople(string q,string kind,CancellationToken t)
        {
            var url=Neo+"/api/catalog/search?query="+E(q)+"&category="+(kind=="影视"?"movie":"music");
            var result=await DirectoryJson(url,t,4).ConfigureAwait(false);
            if(kind=="影视")return DirectorsFromCredits(q,result);
            return Rows(result).SelectMany(r=>Arr(r,"artist").OfType<string>())
                .Where(n=>Data.Filled(n) && PersonKey(n).Contains(PersonKey(q))).Distinct().Take(8)
                .Select(n=>new CreatorHit{Kind="音乐", Name=n, Id="NM"+StableId(n),
                    Info="NeoDB · 按音乐署名检索，请核对同名音乐人"}).ToList();
        }

        internal static List<CreatorHit> DirectorsFromCredits(string q,Json result)
        {
            var people=new List<CreatorHit>(); var key=PersonKey(q);
            if(key.Length<2)return people;
            var rows=Rows(result).Where(r=>S(r,"type")=="Movie").Select(r=>new{Item=FromNeo(r),Names=Arr(r,"director").OfType<string>().Where(Data.Filled).ToList()})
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
            roles.Contains("Q2526255") || Is(description, @"(?i)\b(film director|filmmaker|television director|animation director)\b|导演|導演|監督");

        internal static async Task<List<Pick>> Credits(CreatorHit h, CancellationToken t,Func<BookBatch,Task> first=null)
        {
            List<Pick> a;
            var extra=PublicOptions.Enabled("neodb.social") && !h.ByTitle && !h.Id.StartsWith("ND")
                ? Within(16,t,ct=>SignedCatalog(h,null,ct)) : Task.FromResult(new List<Pick>());
            if(h.Kind=="书籍") a=await BookCredits(h,t,first).ConfigureAwait(false);
            else if(h.Kind=="影视") a=h.Id.StartsWith("ND") ? await DirectorList(h,t).ConfigureAwait(false) : await SignedDirectory(h,t).ConfigureAwait(false);
            else a=await Within(17,t,ct=>ArtistCredits(h,ct)).ConfigureAwait(false);
            var signed=await extra.ConfigureAwait(false);
            t.ThrowIfCancellationRequested();
            if(h.Kind=="音乐")h.DirectoryStatus=a.Count>0?"MusicBrainz "+a.Count+" 项":null;
            if(signed.Count>0){
                h.DirectoryStatus=string.Join(" ／ ",new[]{h.DirectoryStatus,"NeoDB 署名 "+signed.Count+" 项（请核对同名）"}.Where(Data.Filled));
                a=signed.Concat(a).ToList();
            }
            var fresh=OrderCredits(h,a,new List<Pick>());
            if(!h.ByTitle) RememberCredits(h,fresh);
            else
            {
                // A candidate's translated name must not become an automatic creator alias.
                var verified=new CreatorHit{Kind=h.Kind,Id=h.Id,Name=h.Original,Original=h.Original,OpenLibraryIds=h.OpenLibraryIds,Info="Open Library · 作者目录"};
                RememberCredits(verified,fresh);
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
