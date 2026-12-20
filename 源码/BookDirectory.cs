using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Json = System.Collections.Generic.Dictionary<string,object>;

namespace Journal
{
    static partial class Catalog
    {
        static readonly Lazy<Dictionary<CreatorHit,List<Pick>>> bookAuthors = new Lazy<Dictionary<CreatorHit,List<Pick>>>(() =>
        {
            var entries = new Dictionary<CreatorHit,List<Pick>>();
            using (var reader = new StreamReader(Assets.Open("BookAuthors")))
            {
                string line;
                CreatorHit current = null;
                while ((line = reader.ReadLine()) != null)
                {
                    var x = line.Split('\t');
                    if (x.Length != 6 || !Is(x[1],@"^Q[1-9]\d*$")) continue;
                    if (x[0] == "@")
                    {
                        current = new CreatorHit { Id = x[1], Kind = "书籍", Name = x[3], Original = x[4],
                            Info = "作家 · 代表作与作者署名目录", Aliases = x[5].Split('|'), OpenLibraryIds = x[2].Split('|').Where(AuthorId).ToArray() };
                        entries.Add(current,new List<Pick>());
                    }
                    else if (x[0] == "+" && current != null)
                        entries[current].Add(AuthorPick(current,x[1],x[2],x[3],x[4],x[5]));
                }
            }
            AddAuthorAnchors(entries);
            return entries;
        });

        static bool AuthorId(string id) => Is(id,@"^OL[1-9]\d*A$");
        internal static string PersonQuery(string name) => Regex.Replace((name ?? "").Trim(), @"^(?:[\[［【〔(（][^\]］】〕)）]{1,20}[\]］】〕)）]\s*)+", "");
        internal static string PersonKey(string name) => SearchKey(PersonQuery(name));
        static Pick AuthorPick(CreatorHit creator,string wikidata,string ol,string title,string cn,string year)
        {
            var p = new Pick { Title=title, Local=cn, By=creator.Name, Year=Is(year,@"^\d{4}$")?year:null, Form="书籍", Kind="书籍",
                Url="https://www.wikidata.org/wiki/"+wikidata, PublishedLocalTitle=ChineseTitles.Chinese(cn) };
            var item = LocalItem(p);
            item.Key="/wd/"+wikidata; item.Wikidata=wikidata;
            item.ChineseName=cn;
            if (Is(ol,@"^OL[1-9]\d*W$")) { item.Ol=ol; item.Key="/ol/"+ol; }
            p.Item=item;
            return p;
        }

        internal static MatchItem OpenLibraryWork(Json row)
        {
            var id = G(S(row,"key"),@"^(?:/works/)?(OL[1-9]\d*W)$");
            var title = Decoded(S(row,"title"));
            if (id.Length==0 || !Data.Filled(title)) return null;
            var cover = S(row,"cover_i");
            var year = S(row,"first_publish_year");
            return new MatchItem { Kind="书籍", Form="书籍", Name=title, Original=title, Key="/ol/"+id, Ol=id,
                Who=System.Net.WebUtility.HtmlDecode(Person(row,"author_name")), Year=Is(year,@"^\d{4}$")?year:null,
                
                ChineseName=ChineseTitles.Chinese(title)?title:null,
                Pic=Is(cover,@"^[1-9]\d*$") ? "https://covers.openlibrary.org/b/id/"+cover+"-M.jpg" : null };
        }

        const string BookFields="key,title,author_name,author_key,first_publish_year,cover_i";
        static async Task<List<MatchItem>> OpenBooks(string query,CancellationToken t)
        {
            try
            {
                var j = Parse(Encoding.UTF8.GetString(await Bytes("https://openlibrary.org/search.json?q="+E(query)+"&limit=14&fields="+BookFields,t,seconds:5,limit:250000).ConfigureAwait(false)));
                var text = new SearchText(query);
                return Rows(j,"docs").Select(OpenLibraryWork).Where(m=>m!=null &&
                    QueryRank(text,m)>0).ToList();
            }
            catch { t.ThrowIfCancellationRequested(); return new List<MatchItem>(); }
        }

        static CreatorHit OpenAuthor(Json row)
        {
            var id = S(row,"key");
            if (!AuthorId(id) || !Data.Filled(S(row,"name"))) return null;
            return KnownCreatorId(id,"书籍") ?? new CreatorHit { Id=id, Name=Decoded(S(row,"name")), Kind="书籍", OpenLibraryIds=new[]{id},BookCount=Count(S(row,"work_count"))??0,
                Aliases=Arr(row,"alternate_names").OfType<string>().Select(Decoded).ToArray(), Info="Open Library · "+First(Decoded(S(row,"top_work")),"作者目录") };
        }

        // Only use published, built-in title credits as hints. Never send library or imported list data.
        internal static string SingleAuthorId(string title,Json result)
        {
            var rows=Rows(result,"docs").Where(r=>SearchKey(S(r,"title"))==SearchKey(title)).ToList();
            if(rows.Any(r=>Arr(r,"author_key").Count()>1))return null;
            var ids=rows.SelectMany(r=>Arr(r,"author_key").OfType<string>()).Where(AuthorId).Distinct().ToList();
            return ids.Count==1 ? ids[0] : null;
        }

        static async Task<List<CreatorHit>> AuthorByCredit(string query,CancellationToken token)
        {
            var hits=new List<CreatorHit>();
            var key=PersonKey(query);
            if(key.Length<2 || !ChineseTitles.Chinese(query))return hits;
            var credits=Shelves.Builtin.Where(s=>s.Kind=="书籍").SelectMany(s=>s.Rows.Select(r=>r.Value))
                .Where(p=>PersonKey(p.By).Contains(key) && p.Title.Length>=10 && Is(p.Title,@"[a-zA-Z]"))
                .GroupBy(p=>PersonKey(p.By)).OrderByDescending(g=>g.Key==key).ThenByDescending(g=>g.Count()).Take(2);
            foreach(var g in credits)
            {
                var book=g.First();
                try
                {
                    var docs=await DirectoryJson("https://openlibrary.org/search.json?limit=5&fields=key,title,author_key,author_name&title="+E(book.Title),token,4).ConfigureAwait(false);
                    var author=SingleAuthorId(book.Title,docs);
                    if(author==null)continue;
                    var info=await DirectoryJson("https://openlibrary.org/authors/"+author+".json",token,4).ConfigureAwait(false);
                    var name=S(info,"name");var wd=S(Obj(info,"remote_ids"),"wikidata");
                    if(S(info,"key")!="/authors/"+author || !Data.Filled(name))continue;
                    hits.Add(new CreatorHit{Kind="书籍",Name=name,Original=name,Aliases=new[]{book.By},OpenLibraryIds=new[]{author},
                        Id=Is(wd,@"^Q[1-9]\d{0,12}$")?wd:author,ByTitle=true,
                        Info="Open Library · 按"+book.By+"《"+book.Title+"》署名找到的候选，请核对"});
                }
                catch { token.ThrowIfCancellationRequested(); }
            }
            return hits;
        }

        static string CleanBookAuthor(string name)
        {
            var s = PersonQuery(Plain(name));
            s = Regex.Replace(s, @"\s+(?:著|作者|作家|译|译者|编|编者|编著|主编)$", "").Trim();
            return s;
        }

        static async Task<List<CreatorHit>> NeoBookCreators(string query, CancellationToken token)
        {
            try
            {
                var j = await DirectoryJson(Neo + "/api/catalog/search?query=" + E(query) + "&category=book", token, 5).ConfigureAwait(false);
                var key = PersonKey(query);
                var rows = Rows(j).Select(row => new
                {
                    Row = row,
                    Item = FromNeo(row),
                    Authors = Arr(row, "author").OfType<string>().Concat(new[] { S(row, "author") })
                        .Select(CleanBookAuthor).Where(Data.Filled).Distinct().ToArray()
                }).Where(x => x.Item != null).ToList();
                var names = rows.SelectMany(x => x.Authors).Where(name =>
                {
                    var candidate = PersonKey(name);
                    return candidate.Contains(key) || key.Contains(candidate);
                }).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                // Prefer the complete credited name when the provider exposes both
                // “略萨” and “马里奥·巴尔加斯·略萨”.
                names = names.Where(name => !names.Any(other => !String.Equals(other, name, StringComparison.OrdinalIgnoreCase) &&
                    PersonKey(other).Length > PersonKey(name).Length && PersonKey(other).Contains(PersonKey(name)))).Take(8).ToList();
                return names.Select(name => new CreatorHit
                {
                    Kind = "书籍", Id = "NB" + StableId(name), Name = name, Original = name,
                    Aliases = new[] { query }, ByTitle = true,
                    DirectCredits = rows.Where(x => x.Authors.Any(author => PersonKey(author) == PersonKey(name)))
                        .Select(x => Pick.From(x.Item)).GroupBy(p => p.Item?.Key ?? p.Title).Select(g => g.First()).ToList(),
                    Info = "NeoDB · 按书籍署名找到的候选，请核对"
                }).ToList();
            }
            catch { token.ThrowIfCancellationRequested(); return new List<CreatorHit>(); }
        }

        static string StableId(string value)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value ?? ""))).Replace("-", "").Substring(0, 24);
        }

        internal static async Task<List<CreatorHit>> BookCreators(string query,CancellationToken token,Task<List<Json>> shared=null)
        {

            async Task<List<CreatorHit>> Open(string term)
            {
                try
                {
                    var json=Parse(Encoding.UTF8.GetString(await Bytes("https://openlibrary.org/search/authors.json?limit=20&q="+E(term), token, seconds:8).ConfigureAwait(false)));
                    return Rows(json,"docs").Select(OpenAuthor).Where(h=>h!=null).ToList();
                }
                catch { token.ThrowIfCancellationRequested(); return new List<CreatorHit>(); }
            }
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            var primary=await Task.WhenAll(PeopleWithRole(query,"书籍",token,shared),Open(query),NeoBookCreators(query,token)).ConfigureAwait(false);
            var neo=primary[2];
            var expanded=new List<CreatorHit>();
            // Chinese abbreviations such as “略萨” are often absent from Wikidata and
            // Open Library. NeoDB carries the full credited name on many book records;
            // use it as a recall bridge, then verify the identity through public IDs.
            var primaryBooks=primary.Take(2).SelectMany(x=>x).ToList();
            if(elapsed.Elapsed.TotalSeconds<9 && !primaryBooks.Any(h=>h.BookCount>1 && PersonRank(new SearchText(query),h)>=4)){
                var term=neo.Select(x=>x.Name).Concat(primaryBooks.Select(h=>h.Original)).FirstOrDefault(x=>Data.Filled(x)&&PersonKey(x)!=PersonKey(query)&&x.Length<=100);
                if(term!=null){
                    var groups=await Task.WhenAll(Within(5,token,ct=>WikiPeople(term,"书籍",ct)),Within(5,token,async ct=>{
                        var j=await DirectoryJson("https://openlibrary.org/search/authors.json?limit=20&q="+E(term),ct,5).ConfigureAwait(false);
                        return Rows(j,"docs").Select(OpenAuthor).Where(h=>h!=null).ToList();
                    })).ConfigureAwait(false);
                    foreach(var hit in groups.SelectMany(x=>x).Where(h=>h.Names().Any(n=>PersonKey(n)==PersonKey(term))))expanded.Add(hit);
                }
            }
            var all=primary.Take(2).SelectMany(x=>x).Concat(neo).Concat(expanded).ToList();
            var text=new SearchText(query);
            if(elapsed.Elapsed.TotalSeconds<7 && !expanded.Any() && neo.Count==0 && !primaryBooks.Any(h=>Data.Filled(h.Original)) && !all.Any(h=>PersonRank(text,h)>=4) && !LocalCreators(query,"书籍").Any(h=>PersonRank(text,h)>=4))
                all.AddRange(await Within(7,token,ct=>AuthorByCredit(query,ct)).ConfigureAwait(false));
            var peopleCombined=new List<CreatorHit>();
            foreach (var hit in all)
            {
                int index=peopleCombined.FindIndex(h=>SameBookPerson(h,hit));
                if(index<0)peopleCombined.Add(hit);
                else peopleCombined[index]=MergeBookPerson(peopleCombined[index],hit);
            }
            return peopleCombined;
        }

        static CreatorHit MergeBookPerson(CreatorHit a, CreatorHit b)
        {
            var preferred=a.ByTitle && !b.ByTitle || a.Id==b.Id && b.BookCount>a.BookCount && !b.ByTitle ? b : a;
            var copy=Data.Copy(preferred);
            copy.ByTitle=preferred.ByTitle;
            copy.BookCount=Math.Max(a.BookCount,b.BookCount);
            copy.Aliases=a.Names().Concat(b.Names()).Distinct().Take(100).ToArray();
            copy.Original=First(preferred.Original,a.Original,b.Original);
            copy.DirectCredits=(a.DirectCredits??new List<Pick>()).Concat(b.DirectCredits??new List<Pick>())
                .Where(p=>p!=null).GroupBy(p=>p.Item?.Key??p.Title).Select(g=>g.First()).ToList();
            copy.OpenLibraryIds=(a.OpenLibraryIds??Array.Empty<string>()).Concat(b.OpenLibraryIds??Array.Empty<string>()).Distinct().ToArray();
            return copy;
        }

        static bool SameBookPerson(CreatorHit a, CreatorHit b)
        {
            if (a!=null && b!=null && SamePerson(a,b)) return true;
            if (a == null || b == null || a.Kind != "书籍" || b.Kind != "书籍") return false;
            // A surname typed by the user is not independent evidence of identity.
            if(!a.ByTitle && !b.ByTitle)return false;
            var seed=a.ByTitle?a:b;var target=a.ByTitle?b:a;
            var name=PersonKey(seed.Name);
            return name.Length>=5 && target.Names().Any(x=>PersonKey(x)==name);
        }

        internal static bool SamePerson(CreatorHit a,CreatorHit b) => a.Kind==b.Kind &&
            (a.Id==b.Id || a.Kind=="书籍" && (a.OpenLibraryIds??Array.Empty<string>()).Intersect(b.OpenLibraryIds??Array.Empty<string>()).Any());

        static async Task<List<Pick>> BookCredits(CreatorHit h,CancellationToken token,Func<BookBatch,Task> first)
        {
            async Task<List<Pick>> Wiki()
            {
                if (!Is(h.Id,@"^Q[1-9]\d*$") || bookAuthors.Value.Keys.Any(old=>old.Id==h.Id)) return new List<Pick>();
                using (var time=CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    time.CancelAfter(TimeSpan.FromSeconds(8));
                    try
                    {
                        var entry=(await Wd(new[]{h.Id},time.Token).ConfigureAwait(false)).SingleOrDefault();
                        var j=await Wd(Claims(entry,"P800").Where(q=>Is(q,@"^Q[1-9]\d*$")).Distinct().Take(20),time.Token).ConfigureAwait(false);
                        return j.Select(w=>
                        {
                            var l=Obj(w,"labels");
                            var cn=First(S(Obj(l,"zh-hans"),"value"),S(Obj(l,"zh"),"value"));
                            return AuthorPick(h,S(w,"id"),RefId(w,"P648"),First(S(Obj(l,"en"),"value"),cn),cn,
                                ReleaseYears(w).FirstOrDefault());
                        }).Where(p=>Data.Filled(p.Title)).ToList();
                    }
                    catch { token.ThrowIfCancellationRequested(); return new List<Pick>(); }
                }
            }
            var signed=SignedDirectory(h,token);
            var page=await AuthorBatch(h,0,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if(first!=null)await first(page).ConfigureAwait(false);
            var lists=new[]{page.Rows,await signed.ConfigureAwait(false)};
            if(lists[0].Count>0)h.DirectoryStatus=string.Join(" ／ ",new[]{h.DirectoryStatus,(page.Backup?"Open Library 备用目录 ":"Open Library ")+lists[0].Count+" 条"}.Where(Data.Filled));
            if(lists.All(x=>x.Count==0))
            {
                var few=await Wiki().ConfigureAwait(false);
                if(few.Count>0)h.DirectoryStatus="署名目录暂不可用，当前收录 Wikidata 部分代表作";
                var direct=h.DirectCredits??new List<Pick>();
                if(direct.Count>0)h.DirectoryStatus=string.Join(" ／ ",new[]{h.DirectoryStatus,"NeoDB 署名目录 "+direct.Count+" 项"}.Where(Data.Filled));
                return direct.Concat(few).GroupBy(p=>p.Item?.Key??p.Title).Select(g=>g.First()).ToList();
            }
            return (h.DirectCredits??new List<Pick>()).Concat(lists.SelectMany(x=>x)).GroupBy(p=>p.Item?.Key??p.Title).Select(g=>g.First()).ToList();
        }
    }
}
