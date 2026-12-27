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
        static string UnlabelledName(string name)
        {
            var text=(name??"").Trim();
            if(text.Length==0 || "[［【〔(（".IndexOf(text[0])<0)return text;
            return Regex.Replace(text,@"^(?:[\[［【〔(（][^\]］】〕)）]{1,20}[\]］】〕)）]\s*)+","");
        }
        internal static string PersonKey(string name) => SearchKey(UnlabelledName(name));
        // Require an explicit question or a named catalog ("films by ...").
        // These hints only select a search category, never a person's identity.
        static readonly Regex CreatorQuestion=new Regex(
            @"^(?<who>.{1,140}?)\s*(?<all>都\s*)?(?:拍攝?|拍摄|执导|執導|导演|導演|写|寫|创作|創作|唱|演唱|发行|發行|出版|出|(?<![没沒])有)(?:过|過|了|的)?\s*" +
            @"(?:哪些|什么|什麼|哪几(?:部|本|首|张)|哪幾(?:部|本|首|張))\s*(?:代表)?(?:(?<film>电影|電影|影片|电视剧|電視劇|动画|動畫)|" +
            @"(?<book>书|書|书籍|書籍|小说|小說)|(?<music>歌|歌曲|专辑|專輯|唱片|音乐|音樂)|作品|代表作)(?:呢|啊)?$");
        static readonly Regex CreatorBy=new Regex(
            @"^(?:(?<film>films?|movies?)\s+(?:directed\s+)?|(?<book>books?|novels?)\s+(?:written\s+)?|(?<music>albums?|songs?|records?)\s+)by\s+(?<who>.{1,140})$",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static string CreatorQuestionName(string raw,out string kind)
        {
            kind=null;
            if(string.IsNullOrWhiteSpace(raw) || raw.Length>200 || raw.Contains("《"))return null;
            var text=raw.Trim().TrimEnd('?','？').TrimEnd();
            var m=CreatorQuestion.Match(text);
            if(!m.Success)m=CreatorBy.Match(text);
            if(!m.Success)return null;
            var who=m.Groups["who"].Value.Trim();
            if(who.Length==0 || who.EndsWith("没",StringComparison.Ordinal) || who.EndsWith("沒",StringComparison.Ordinal))return null;
            kind=m.Groups["film"].Success?"影视":m.Groups["book"].Success?"书籍":m.Groups["music"].Success?"音乐":null;
            // Keep an indexed full name when its last character could be read as an adverb.
            if(m.Groups["all"].Success && KnownCreator(who+"都",kind)!=null)who+="都";
            // A single glyph is a query only when it resolves to one indexed identity.
            if(who.Length==1 && KnownCreator(who,kind)==null){kind=null;return null;}
            return who;
        }
        // Intent words help retrieval only. They are never stripped from identity keys.
        internal static string PersonQuery(string name)
        {
            var q=UnlabelledName(name).TrimEnd('?','？').TrimEnd();
            q=Regex.Replace(q,@"^(?:查找|搜一下|帮我找|幫我找)\s*(?=.{2})","");
            q=Regex.Replace(q,@"(?i)^(?:director|author|writer|artist|musician|singer|band)\s*[:：]\s*(?=.{2})","");
            q=Regex.Replace(q,@"^(?:导演|導演|作家|作者|歌手|音乐人|音樂人|乐队|樂隊)[\s:：]*(?=.{2})","");
            var asked=CreatorQuestionName(q,out _);
            if(asked!=null)return asked;
            if(Regex.IsMatch(q,@"(?:没|沒)有(?:什么|什麼|哪些)"))return q;
            return Regex.Replace(q,@"(?<=.{2})\s*(?:(?:导演|導演|执导|執導|写|寫|创作|創作|演唱|唱)?的\s*(?:(?:所有|全部|代表|其他|其它)\s*)?(?:作品|电影|電影|影片|片子|书|書|书籍|書籍|小说|小說|歌|歌曲|专辑|專輯|音乐|音樂|唱片)|(?:全部|所有)?(?:作品集|作品|代表作|电影|電影|专辑|專輯))(?:有哪些)?$","").Trim();
        }
        static Pick AuthorPick(CreatorHit creator,string wikidata,string ol,string title,string cn,string year)
        {
            bool hasOl=Is(ol,@"^OL[1-9]\d*W$");
            bool hasWiki=Data.Filled(wikidata);
            var p = new Pick { Title=title, Local=cn, By=creator.Name, Year=Is(year,@"^\d{4}$")?year:null, Form="书籍", Kind="书籍",
                Url=hasWiki?"https://www.wikidata.org/wiki/"+wikidata:hasOl?"https://openlibrary.org/works/"+ol:null,
                PublishedLocalTitle=ChineseTitles.Chinese(cn) };
            // The verified provider key supersedes a local key. Avoid hashing every
            // embedded title at startup before immediately replacing that hash.
            var item=hasWiki || hasOl ? new MatchItem{Kind=p.Kind,Form=p.Form,Year=p.Year,Who=p.By,
                Name=First(p.Local,p.Title),Original=p.Title}:LocalItem(p);
            if(hasWiki){ item.Key="/wd/"+wikidata; item.Wikidata=wikidata; }
            item.ChineseName=cn;
            if(hasOl){ item.Ol=ol; item.Key="/ol/"+ol; }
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

        static string AuthorKey(string key)=>G(key,@"^(?:/authors/)?(OL[1-9]\d*A)$");
        static CreatorHit OpenAuthor(Json row)
        {
            var id = AuthorKey(S(row,"key"));
            if (!AuthorId(id) || !Data.Filled(S(row,"name"))) return null;
            var hit=new CreatorHit { Id=id, Name=Decoded(S(row,"name")), Kind="书籍", OpenLibraryIds=new[]{id},BookCount=Count(S(row,"work_count"))??0,
                Aliases=Arr(row,"alternate_names").OfType<string>().Select(Decoded).ToArray(), Info="Open Library · "+First(Decoded(S(row,"top_work")),"作者目录") };
            var known=KnownCreatorId(id,"书籍");
            return known==null?hit:MergePerson(known,hit);
        }

        // An author may have signed works but no result in the separate author index.
        // Pair names with their exact author keys. Misaligned arrays cannot identify a person.
        internal static List<CreatorHit> AuthorsFromWorks(string query,Json response)
        {
            var key=PersonKey(query);
            var candidates=new Dictionary<string,CreatorHit>();
            if(key.Length<2)return new List<CreatorHit>();
            foreach(var row in Rows(response,"docs"))
            {
                var names=Arr(row,"author_name").ToArray();
                var ids=Arr(row,"author_key").ToArray();
                if(names.Length!=ids.Length)continue;
                for(int i=0;i<names.Length;i++)
                {
                    var name=Decoded(names[i] as string);
                    var id=AuthorKey(ids[i] as string);
                    if(!AuthorId(id) || PersonKey(name)!=key)continue;
                    var work=OpenLibraryWork(row);if(work==null)continue;
                    if(!candidates.TryGetValue(id,out var hit))
                        candidates[id]=hit=new CreatorHit{Kind="书籍",Id=id,Name=name,OpenLibraryIds=new[]{id},
                            Info="Open Library · 按作品署名查到，请核对同名作者",DirectCredits=new List<Pick>()};
                    if(!hit.DirectCredits.Any(p=>p.Item.Ol==work.Ol))hit.DirectCredits.Add(Pick.From(work));
                }
            }
            return candidates.Values.OrderByDescending(h=>h.DirectCredits.Count).Take(8)
                .Select(h=>KnownCreatorId(h.Id,h.Kind) is CreatorHit known?MergePerson(known,h):h).ToList();
        }

        static async Task<List<CreatorHit>> AuthorByName(string q,CancellationToken token)
        {
            var url="https://openlibrary.org/search.json?author="+E(q)+"&fields="+BookFields+"&limit=30";
            return AuthorsFromWorks(q,await DirectoryJson(url,token,5).ConfigureAwait(false));
        }

        // Only use published, built-in title credits as hints. Never send library or imported list data.
        internal static string SingleAuthorId(string title,Json result)
        {
            var rows=Rows(result,"docs").Where(r=>SearchKey(S(r,"title"))==SearchKey(title)).ToList();
            if(rows.Any(r=>Arr(r,"author_key").Count()>1))return null;
            var ids=rows.SelectMany(r=>Arr(r,"author_key").OfType<string>()).Select(AuthorKey).Where(AuthorId).Distinct().ToList();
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
            var s = UnlabelledName(Plain(name));
            s = Regex.Replace(s, @"\s+(?:著|作者|作家|译|译者|编|编者|编著|主编)$", "").Trim();
            return s;
        }

        static async Task<List<CreatorHit>> NeoBookCreators(string query, CancellationToken token)
        {
            try
            {
                if(!PublicOptions.Enabled("neodb.social") || PersonKey(query).Length<2)return new List<CreatorHit>();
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
                    return candidate.Length>=2 && candidate.Contains(key);
                }).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                // Prefer the complete credited name when the provider exposes both
                // “略萨” and “马里奥·巴尔加斯·略萨”.
                names = names.Where(name => !names.Any(other => !String.Equals(other, name, StringComparison.OrdinalIgnoreCase) &&
                    PersonKey(other).Length > PersonKey(name).Length && PersonKey(other).Contains(PersonKey(name)))).GroupBy(PersonKey).Select(g=>g.First()).Take(8).ToList();
                return names.Select(name => new CreatorHit
                {
                    Kind = "书籍", Id = "NB" + StableId(name), Name = name, Original = name,
                    ByTitle = true,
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

        internal static async Task<List<CreatorHit>> BookCreators(string query,CancellationToken token,Task<List<Json>> shared=null,Func<List<CreatorHit>,Task> partial=null)
        {
            if(TryCreatorReference(query,out _,out _) || CreatorLink(query))return await CreatorReference(query,"书籍",token).ConfigureAwait(false);

            async Task<List<CreatorHit>> Open(string term)
            {
                try
                {
                    if(!PublicOptions.Enabled("openlibrary.org"))return new List<CreatorHit>();
                    var json=Parse(Encoding.UTF8.GetString(await Bytes("https://openlibrary.org/search/authors.json?limit=20&q="+E(term), token, seconds:8).ConfigureAwait(false)));
                    return Rows(json,"docs").Select(OpenAuthor).Where(h=>h!=null).ToList();
                }
                catch { token.ThrowIfCancellationRequested(); return new List<CreatorHit>(); }
            }
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            var text=new SearchText(query);
            bool openEnabled=PublicOptions.Enabled("openlibrary.org");
            var indexed=KnownCreator(query,"书籍");
            async Task<List<CreatorHit>> FindAuthor()
            {
                var hits=await Open(query).ConfigureAwait(false);
                if(openEnabled && text.Key.Length>=2 && elapsed.Elapsed.TotalSeconds<5 && indexed==null &&
                    !hits.Any(h=>PersonRank(text,h)>=4))
                    hits.AddRange(await Within(5,token,ct=>AuthorByName(query,ct)).ConfigureAwait(false));
                return hits;
            }
            var primary=await CreatorBatches(text,token,partial,PeopleWithRole(query,"书籍",token,shared),FindAuthor(),NeoBookCreators(query,token)).ConfigureAwait(false);
            var neo=primary[2];
            var expanded=new List<CreatorHit>();
            // Chinese abbreviations such as “略萨” are often absent from Wikidata and
            // Open Library. NeoDB carries the full credited name on many book records;
            // use it as a recall bridge, then verify the identity through public IDs.
            var primaryBooks=primary.Take(2).SelectMany(x=>x).ToList();
            if(elapsed.Elapsed.TotalSeconds<8 && !primaryBooks.Any(h=>(h.BookCount>1 || ShelfIds(h).Length>0) && PersonRank(text,h)>=4)){
                var term=neo.Select(x=>x.Name).Concat(primaryBooks.Select(h=>h.Original)).FirstOrDefault(x=>Data.Filled(x)&&PersonKey(x)!=PersonKey(query)&&x.Length<=100);
                if(term!=null && (openEnabled || PublicOptions.Enabled("www.wikidata.org"))){
                    var groups=await Task.WhenAll(Within(5,token,ct=>WikiPeople(term,"书籍",ct)),Within(5,token,async ct=>{
                        if(!openEnabled)return new List<CreatorHit>();
                        var j=await DirectoryJson("https://openlibrary.org/search/authors.json?limit=20&q="+E(term),ct,5).ConfigureAwait(false);
                        return Rows(j,"docs").Select(OpenAuthor).Where(h=>h!=null).ToList();
                    })).ConfigureAwait(false);
                    foreach(var hit in groups.SelectMany(x=>x).Where(h=>h.Names().Any(n=>PersonKey(n)==PersonKey(term))))expanded.Add(hit);
                }
            }
            var all=primaryBooks.Concat(expanded).Concat(neo).ToList();
            if(openEnabled && elapsed.Elapsed.TotalSeconds<7 && !expanded.Any() && neo.Count==0 && !primaryBooks.Any(h=>Data.Filled(h.Original)) && !all.Any(h=>PersonRank(text,h)>=4) && !LocalCreators(query,"书籍").Any(h=>PersonRank(text,h)>=4))
                all.AddRange(await Within(7,token,ct=>AuthorByCredit(query,ct)).ConfigureAwait(false));
            var peopleCombined=new List<CreatorHit>();
            foreach (var hit in all)
            {
                int index=peopleCombined.FindIndex(h=>SamePerson(h,hit));
                // A full text credit is still a candidate, not a cross-provider identifier.
                if(index<0)peopleCombined.Add(hit);
                else peopleCombined[index]=MergePerson(peopleCombined[index],hit);
            }
            return peopleCombined;
        }

        internal static bool SamePerson(CreatorHit a,CreatorHit b)
        {
            if(a==null || b==null || a.Kind!=b.Kind || a.LocalOnly!=b.LocalOnly)return false;
            if(ReferenceEquals(a,b))return true;
            if(a.Kind=="音乐" && MusicEntity(a) is string qa && MusicEntity(b) is string qb && qa!=qb)return false;
            if(Data.Filled(a.Id) && a.Id==b.Id)
                return a.Kind!="音乐" || MusicArtistId(a)==null || MusicArtistId(b)==null || MusicArtistId(a)==MusicArtistId(b);
            if(a.LocalOnly)return !Data.Filled(a.Id) && !Data.Filled(b.Id) && Data.Filled(a.Name) && PersonKey(a.Name)==PersonKey(b.Name);
            if(a.Kind=="音乐")
            {
                var left=MusicArtistId(a);var right=MusicArtistId(b);
                if(left!=null && right!=null && left!=right || Is(a.Id,@"^\d+$") && Is(b.Id,@"^\d+$"))return false;
                return left!=null && left==right || MusicEntity(a) is string key && key==MusicEntity(b);
            }
            if(a.Kind!="书籍" || a.Id?.StartsWith("Q")==true && b.Id?.StartsWith("Q")==true)return false;
            return ShelfIds(a).Intersect(ShelfIds(b)).Any();
        }

        static string MusicArtistId(CreatorHit h)=>Is(h.Id,@"^MB[a-f0-9]{32}$")?h.Id:Is(h.MusicBrainzId,@"^MB[a-f0-9]{32}$")?h.MusicBrainzId:null;

        static async Task<List<Pick>> BookCredits(CreatorHit h,CancellationToken token,Func<BookBatch,Task> first)
        {
            async Task<List<Pick>> Wiki()
            {
                if (!PublicOptions.Enabled("www.wikidata.org") || !Is(h.Id,@"^Q[1-9]\d*$") || bookAuthors.Value.Keys.Any(old=>old.Id==h.Id)) return new List<Pick>();
                using (var time=CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    time.CancelAfter(TimeSpan.FromSeconds(8));
                    try
                    {
                        var entry=(await Wd(new[]{h.Id},time.Token).ConfigureAwait(false)).SingleOrDefault();
                        var j=await Wd(Claims(entry,"P800").Where(q=>Is(q,@"^Q[1-9]\d*$")).Distinct().Take(20),time.Token).ConfigureAwait(false);
                        return j.Where(w=>Claims(w,"P50").Contains(h.Id)).Select(w=>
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
            var batch=AuthorBatch(h,0,token);
            if(first!=null && await Task.WhenAny(signed,batch).ConfigureAwait(false)==signed && !batch.IsCompleted)
            {
                var ready=await signed.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if(ready.Count>0)await first(new BookBatch{Rows=CopyCredits(ready)}).ConfigureAwait(false);
            }
            var page=await batch.ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if(first!=null && (page.Rows.Count>0 || page.Next>0))
                await first(new BookBatch{Rows=CopyCredits(page.Rows),Next=page.Next,Total=page.Total,Backup=page.Backup}).ConfigureAwait(false);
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
