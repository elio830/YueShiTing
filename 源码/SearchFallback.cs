using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Json = System.Collections.Generic.Dictionary<string, object>;
using IndexedTitle = System.Tuple<Journal.Pick,string[],string[],string[]>;

namespace Journal
{
    static partial class Catalog
    {
        static readonly Lazy<List<MatchItem>> AnimeTitles = new Lazy<List<MatchItem>>(() =>
        {
            using (var reader = new StreamReader(Assets.Open("AnimeTitles")))
                return reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r').Split('\t')).Where(a => a.Length >= 5 && Is(a[0], @"^[1-9]\d{0,9}$") &&
                        (a[1].Length == 0 || Is(a[1], @"^[1-9]\d{0,9}$")) && (a[2].Length == 0 || Is(a[2], @"^\d{4}$")) && Data.Filled(a[3]))
                    .Select(a => new MatchItem { Kind="影视", Form="动画", Key="/bgm/"+a[0], Bgm=a[0], Year=a[2],
                        Original=a[3], ChineseName=a[4], Name=First(a[4],a[3]), Aliases=a.Skip(5).ToArray(), Anilist=a[1] }).ToList();
        });
        static readonly Lazy<Tuple<MatchItem,string[]>[]> animeIndex=new Lazy<Tuple<MatchItem,string[]>[]>(()=>AnimeTitles.Value.Select(m=>Tuple.Create(m,Titles(m).Select(SearchKey).Distinct().ToArray())).ToArray());
        static string MusicForm(Json d)
        {
            var types = Arr(d, "album_type").OfType<string>().Concat(new[]{S(d,"album_type")}).ToArray();
            // A source can list several physical formats for the same EP.
            if (types.Any(v => Is(v, @"(?i)^ep$"))) return "EP";
            return types.Any(v => Is(v, @"(?i)^(?:CD[- ]?)?single$|^(单曲|單曲)$")) ? "单曲" : "音乐专辑";
        }

        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int LCMapStringEx(string locale, uint flags, string source, int length, StringBuilder dest, int capacity, IntPtr version, IntPtr reserved, IntPtr sort);

        internal static string SearchKey(string text)
        {
            if(string.IsNullOrEmpty(text))return "";
            bool ascii=true;
            foreach(char c in text)
            {
                if(c<128)continue;
                ascii=false;
                if(c<'\u3400' || c>'\u9fff')continue;
                var dest = new StringBuilder(text.Length*2+1);
                if (LCMapStringEx("zh-CN",0x02000000,text,-1,dest,dest.Capacity,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero)>0)
                    text = dest.ToString();
                break;
            }
            text=text.Replace("&"," and ");
            if(!ascii)
            {
                // Same decomposition and mark/punctuation removal as Pick.Norm.
                // Avoid a large volume of regex matches while building the index.
                text=Data.NormalizeText(text,NormalizationForm.FormKD).ToLowerInvariant();
                var clean=new char[text.Length];
                int used=0;
                foreach(char c in text)
                {
                    if(char.IsPunctuation(c) || char.IsWhiteSpace(c))continue;
                    var category=char.GetUnicodeCategory(c);
                    if(category!=UnicodeCategory.NonSpacingMark && category!=UnicodeCategory.SpacingCombiningMark &&
                        category!=UnicodeCategory.EnclosingMark)clean[used++]=c;
                }
                return used==text.Length?text:new string(clean,0,used);
            }
            // ASCII is already in compatibility-decomposed form. Match Pick.Norm without a regex per title.
            var key=new char[text.Length];
            int count=0;
            foreach(char c in text)
                if(!char.IsPunctuation(c) && !char.IsWhiteSpace(c))
                    key[count++]=c>='A' && c<='Z'?(char)(c+32):c;
            return new string(key,0,count);
        }

        internal static async Task<List<MatchItem>> AdditionalSearch(string q, string kind, CancellationToken t, string storefront = "us")
        {
            if(kind=="影视")
            {
                if(!Is(q,@"^tt\d{6,12}$") || !PublicOptions.Enabled("neodb.social"))return new List<MatchItem>();
                var hitsById=await Partial(()=>NeoMatches(q,"影视",t,14),t).ConfigureAwait(false);
                return hitsById.Where(m=>m.Imdb==q).ToList();
            }
            bool song = kind == "音乐";
            string url = "https://itunes.apple.com/search?country="+storefront+"&limit=30&entity=" + (song ? "song" : "ebook") + "&term=" + E(q);
            var hits = new List<MatchItem>();
            try
            {
                var json = Parse(Encoding.UTF8.GetString(await Bytes(url,t,seconds:5,limit:350000).ConfigureAwait(false)));
                foreach (var r in Rows(json,"results"))
                {
                    var id = S(r,"trackId");
                    if (!Is(id,@"^[1-9]\d{0,12}$") || S(r,"kind") != (song ? "song" : "ebook")) continue;
                    var m = new MatchItem { Kind=kind, Name=S(r,"trackName"), Form=song ? "单曲" : "书籍",
                        Year=G(S(r,"releaseDate"),@"^(\d{4})"), Who=S(r,"artistName"),
                        Key=(song ? "/song/" : "/ebook/")+id, Pic=S(r,"artworkUrl100") };
                    if (kind=="书籍") m.Form=WorkTypes.BookGenre(Arr(r,"genres").OfType<string>()) ?? m.Form;
                    if (song) SetCollection(m, r, storefront);
                    if (Data.Filled(m.Name)) hits.Add(m);
                }
            }
            catch { t.ThrowIfCancellationRequested(); }
            return hits;
        }

        // A single provider query is not a complete edition search: Douban's suggestion
        // endpoint is deliberately small and often returns only its first match. Keep the
        // provider routes independent, then merge only identical provider IDs.
        internal static Task<List<MatchItem>> DirectSearch(string query, string kind, CancellationToken token)
            => DirectSearch(query,kind,token,null);

        static async Task<List<MatchItem>> DirectSearch(string query,string kind,CancellationToken token,Action<List<MatchItem>> preview)
        {
            var terms = DirectQueryTerms(query, kind).ToArray();
            var jobs = terms.Select(term => DirectSearchOne(term, kind, token)).ToList();
            var groups = await OrderedBatches(jobs,query,token,preview).ConfigureAwait(false);
            var result = new List<MatchItem>();
            foreach (var m in groups.SelectMany(x => x).Where(x => x != null && Data.Filled(x.Key)))
            {
                // The same edition can be returned by several query forms. A different
                // Douban ID is intentionally never collapsed here.
                if (!result.Any(old => old.Key == m.Key)) result.Add(m);
                else
                {
                    var old = result.First(x => x.Key == m.Key);
                    old.Name = First(old.Name, m.Name);
                    old.Original = First(old.Original, m.Original);
                    old.Who = First(old.Who, m.Who);
                    old.Year = First(old.Year, m.Year);
                    old.Publisher = First(old.Publisher, m.Publisher);
                    old.Translator = First(old.Translator, m.Translator);
                    old.Isbn = First(old.Isbn, m.Isbn);
                    old.Pic = First(old.Pic, m.Pic);
                }
            }
            if (kind == "书籍" && !result.Any(x=>SearchRank(query,x)>=4 ||
                query.Contains(" ") && SearchKey(x.Name).Length>=2 && SearchKey(query).Contains(SearchKey(x.Name))))
            {
                foreach (var hit in await DoubanWebSearch(query,kind,token).ConfigureAwait(false))
                    if (!result.Any(m=>m.Key==hit.Key)) result.Add(hit);
            }
            return result;
        }


        static IEnumerable<string> DirectQueryTerms(string query, string kind)
        {
            var raw = (query ?? "").Trim();
            var values = new List<string> { raw, LookupTitle(raw) };
            // Preserve a useful title portion when the user enters "作者 作品". The
            // normal ranker still decides whether the returned work is relevant.
            var words = System.Text.RegularExpressions.Regex.Matches(raw, @"[\p{L}\p{M}\p{N}]+")
                .Cast<System.Text.RegularExpressions.Match>().Select(x => x.Value).Where(x => x.Length >= 2).ToArray();
            if (kind == "书籍" && words.Length > 1)
            {
                values.Add(words[0]);
                values.Add(string.Join(" ", words.Skip(1)));
                values.Add(words[words.Length - 1]);
            }
            // SearchKey removes punctuation and converts traditional Chinese through the
            // Windows locale map. It is useful as a provider query, but never becomes a
            // stored alias or identity.
            var normalized = SearchKey(raw);
            if (normalized.Length >= 2 && !String.Equals(normalized, raw, StringComparison.OrdinalIgnoreCase))
                values.Add(normalized);
            if (ChineseTitles.Chinese(raw))
            {
                values.Add(ChineseQuery(raw, false));
                values.Add(ChineseQuery(raw, true));
            }
            return values.Where(Data.Filled).Distinct(StringComparer.OrdinalIgnoreCase).Take(7);
        }

        static async Task<List<MatchItem>> DirectSearchOne(string query, string kind, CancellationToken token)
        {
            bool album = kind == "音乐";
            string url = album ? "https://itunes.apple.com/search?country=us&entity=album&limit=50&term=" + E(query)
                : "https://" + SiteHost(kind) + ".douban.com/j/subject_suggest?q=" + E(query);
            var result = new List<MatchItem>();
            try
            {
                var json = Encoding.UTF8.GetString(await Bytes(url, token, seconds: 5, limit: 300000).ConfigureAwait(false));
                var rows = album ? Rows(Parse(json), "results") : Rows(Parse("{\"data\":" + json + "}"));
                foreach (var row in rows)
                {
                    var m = new MatchItem { Kind = kind };
                    if (album)
                    {
                        var id = S(row, "collectionId");
                        if (!Is(id, @"^[1-9]\d{0,12}$") || S(row, "collectionType") != "Album") continue;
                        m.Key = "/apple/" + id;
                        m.Name = S(row, "collectionName");
                        m.Who = S(row, "artistName");
                        m.Pic = S(row, "artworkUrl100");
                        m.Year = G(S(row, "releaseDate"), @"^(\d{4})-");
                        m.Form = Is(m.Name, @"(?i) - Single$") ? "单曲" : Is(m.Name, @"(?i) - EP$") ? "EP" : "音乐专辑";
                    }
                    else
                    {
                        var id = S(row, "id");
                        m.Douban = DbPage(m, S(row, "url"));
                        if (m.Douban == null || id != new Uri(m.Douban).Segments.Last().TrimEnd('/')) continue;
                        m.Key = "/douban/" + SiteHost(kind) + "/" + id;
                        m.Name = S(row, "title");
                        m.Original = kind == "影视" ? First(S(row, "sub_title"), S(row, "original_title")) : null;
                        m.Who = First(S(row, "author_name"), S(row, "director"));
                        m.Pic = First(S(row, "img"), S(row, "pic"));
                        if(kind=="书籍") m.Pic=BookImage(m.Pic);
                        m.Year = G(S(row, "year"), @"^(\d{4})$");
                        m.Publisher = First(S(row, "publisher"), S(row, "pub_house"));
                        m.Translator = First(S(row, "translator"), S(row, "translator_name"));
                        m.Isbn = Regex.Replace(S(row, "isbn"), @"[-\s]", "");
                        m.Form = kind;
                    }
                    if (Data.Filled(m.Name)) result.Add(m);
                }
            }
            catch { token.ThrowIfCancellationRequested(); }
            return result;
        }

        // Douban's HTML search is a second recall route for editions. It is best effort:
        // when the site is blocked, JSON suggestions and the other catalogs remain usable.
        static async Task<List<MatchItem>> DoubanWebSearch(string query, string kind, CancellationToken token)
        {
            var result = new List<MatchItem>();
            var host = SiteHost(kind);
            var cat = kind == "书籍" ? "1001" : "1002";
            var urls = new[]
            {
                "https://www.douban.com/search?cat=" + cat + "&q=" + E(query),
                "https://search.douban.com/" + host + "/subject_search?search_text=" + E(query) + "&cat=" + cat
            };
            foreach (var url in urls)
            {
                try
                {
                    var html = Encoding.UTF8.GetString(await Bytes(url, token, seconds: 6, limit: 1800000).ConfigureAwait(false));
                    var subjectPattern = @"(?:https?:)?//" + Regex.Escape(host) + @"\.douban\.com/subject/([1-9]\d{0,11})/[^""\x27<> \t\r\n]*";
                    foreach (Match match in Regex.Matches(html, subjectPattern, RegexOptions.IgnoreCase))
                    {
                        var id = match.Groups[1].Value;
                        if (result.Any(x => x.Douban != null && x.Douban.EndsWith("/" + id + "/", StringComparison.Ordinal))) continue;
                        int center = match.Index;
                        string context = html.Substring(Math.Max(0, center - 900), Math.Min(html.Length - Math.Max(0, center - 900), 1800));
                        int anchorStart = html.LastIndexOf("<a", center, StringComparison.OrdinalIgnoreCase);
                        int anchorEnd = html.IndexOf("</a>", center, StringComparison.OrdinalIgnoreCase);
                        string anchor = anchorStart >= 0 && anchorEnd > anchorStart ? html.Substring(anchorStart, Math.Min(anchorEnd + 4 - anchorStart, 1200)) : "";
                        string title = Plain(G(anchor, @">([^<>]{1,300})</a>"));
                        if (!Data.Filled(title)) title = Plain(G(context, @"<h[1-4][^>]*>(.*?)</h[1-4]>"));
                        if (!Data.Filled(title)) continue;
                        var relevance = new SearchText(query);
                        if (relevance.Rank(title) == 0 && relevance.Rank(Plain(context)) == 0) continue;
                        var m = new MatchItem { Kind = kind, Form = kind, Name = title,
                            Key = "/douban/" + host + "/" + id,
                            Douban = "https://" + host + ".douban.com/subject/" + id + "/",
                             Who = G(Plain(context), @"(?:作者|导演|编剧)\s*[:：]?\s*([^|·\n]{2,120})"),
                             Year = G(context, @"(?<!\d)([12]\d{3})(?!\d)") };
                        if (kind == "书籍")
                        {
                            // Neighbouring results can contain a different author, year and ISBN.
                            if(!anchor.Contains("/subject/"+id+"/") || !Data.Filled(Plain(anchor)))continue;
                            m.Name=Plain(anchor);
                            m.Who=m.Year=null;
                        }
                        result.Add(m);
                    }
                    if (result.Count > 0) break;
                }
                catch { token.ThrowIfCancellationRequested(); }
            }
            return result;
        }

        static void SetCollection(MatchItem m, Json row, string storefront)
        {
            m.Storefront = storefront;
            var id = S(row,"collectionId");
            if (!Is(id, @"^[1-9]\d{0,12}$")) return;
            m.CollectionId = id;
            m.CollectionName = S(row,"collectionName");
            m.CollectionArtist = First(S(row,"collectionArtistName"), m.Who);
            if (Data.Filled(S(row,"collectionArtistId")) && S(row,"collectionArtistId") != S(row,"artistId") && !Data.Filled(S(row,"collectionArtistName")))
                m.CollectionArtist = null;
        }

        static readonly Lazy<List<Pick>> LocalTitles = new Lazy<List<Pick>>(() =>
            jayArchive.Value.Concat(international.Value.Values.SelectMany(list=>list)).Concat(bookAuthors.Value.Values.SelectMany(p=>p))
                .Concat(translatedBooks.Value.Editions.Select(m=>{var p=Pick.From(m);AttachBookName(p);return p;})).Concat(new[] {
                // Wikidata Q120971152: IMDb and Douban identifiers refer to this exact series.
                new Pick { Kind = "影视", Form = "电视剧", Title = "The Long Season", Local = "漫长的季节", By = "辛爽",
                    Year = "2023", Imdb = "tt27628576", Url = "https://movie.douban.com/subject/35588177/" }
            }).Concat(Shelves.Builtin.SelectMany(s => s.Rows.Select(r => r.Value))).Concat(
                RymStudy.Value.Concat(RymChart.Value).Select(g => g.First()).Select(r =>
                    new Pick { Kind = "音乐", Form = "音乐专辑", By = r[0], Title = r[1], Year = r[2] }))
                .ToList());

        // Search-only names from published bilingual credits. Never use them as proof of identity for a score.
        static readonly Lazy<Dictionary<string,string[]>> filmCreditAliases=new Lazy<Dictionary<string,string[]>>(()=>{
            var films=Shelves.Builtin.Where(s=>s.Kind=="影视").SelectMany(s=>s.Rows.Select(r=>r.Value)).ToArray();
            var originals=films.Where(p=>Data.Filled(p.Year) && Data.Filled(p.Imdb) && !ChineseTitles.Chinese(p.By))
                .ToLookup(p=>p.Year+"|"+SearchKey(p.Local));
            var groups=new List<string[]>();
            foreach(var p in films)
            {
                var pair=System.Text.RegularExpressions.Regex.Match(p.By??"", @"^([\u3400-\u9fff·・]{2,35})\s+([A-Za-zÀ-ÖØ-öø-ÿ.' -]{3,80})$");
                if(!pair.Success || !Is(pair.Groups[2].Value,@"[a-zA-Z]"))continue;
                var parts=pair.Groups[2].Value.Split(new[]{' ','-'},StringSplitOptions.RemoveEmptyEntries);
                var keys=new List<string>{PersonKey(pair.Groups[1].Value),PersonKey(pair.Groups[2].Value),PersonKey(p.By)};
                if(parts.Length>=2 && Data.Filled(p.Year) && Data.Filled(p.Local))
                {
                    var reordered=PersonKey(parts.Last()+string.Concat(parts.Take(parts.Length-1)));
                    if(originals[p.Year+"|"+SearchKey(p.Local)].Any(x=>PersonKey(x.By)==reordered &&
                        (!Data.Filled(p.Imdb) || x.Imdb==p.Imdb)))keys.Add(reordered);
                }
                groups.Add(keys.Distinct().ToArray());
            }
            return groups.SelectMany(names=>names.Select(key=>new{key,names})).GroupBy(r=>r.key)
                .Where(g=>g.Select(r=>r.names[0]).Distinct().Count()==1 && g.Select(r=>r.names[1]).Distinct().Count()==1)
                .ToDictionary(g=>g.Key,g=>g.SelectMany(r=>r.names).Distinct().ToArray());
        });
        internal static string[] LookupNames(string name,string kind,bool withCache=false)
        {
            if(!Data.Filled(name))return Array.Empty<string>();
            if(kind=="书籍")
                return Byline(name,kind).Take(32).SelectMany(c=>c.Forms.Concat(new[]{c.Heading})).Distinct()
                    .SelectMany(n=>LookupOneName(n,kind,withCache)).Distinct().ToArray();
            if(name.Contains(" / "))name=name.Replace(" / ","、");
            if(kind=="影视" && !name.Contains("、") && name.Contains(", ") && KnownCreator(name,kind)==null)
                name=name.Replace(", ","、");
            if(name.Contains("、"))
            {
                var parts=name.Split('、').Select(n=>n.Trim()).Where(Data.Filled).Distinct().Take(32).ToArray();
                var terms=parts.SelectMany(n=>LookupNames(n,kind,withCache));
                // A shared name is useful only when multiple credited identities use it.
                // Never add it to an individual creator's identity or saved aliases.
                var shared=parts.Select(n=>KnownCreator(n,kind)).Where(h=>h!=null).Distinct()
                    .SelectMany(h=>CreatorNames(h).Keys).Where(k=>k.Length>=3).GroupBy(k=>k)
                    .Where(g=>g.Skip(1).Any()).Select(g=>g.Key);
                return terms.Concat(shared).Distinct().ToArray();
            }
            return LookupOneName(name,kind,withCache);
        }

        static string[] LookupOneName(string name,string kind,bool withCache)
        {
            var primary=withCache ? DirectoryCreatorKeys(name,kind) : CreatorKeys(name);
            // One person may be both an author and a director. Use aliases unique within this candidate's role.
            if(kind!=null && KnownCreator(name,kind) is CreatorHit by)
            {
                if(primary.Length==1)
                    primary=primary.Concat(CreatorNames(by).Keys.Where(k=>UniqueCreator(creatorAliases.Value[k].Where(h=>h.Kind==kind))==by)).Distinct().ToArray();
                // The group may have its own entry and also be an alias of
                // individual members. Only the group owns its full name.
                var full=PersonKey(by.Name);
                if(full.Length>0 && !primary.Contains(full) &&
                    UniqueCreator(creatorAliases.Value[full].Where(h=>h.Kind==kind && PersonKey(h.Name)==full))==by)
                    primary=primary.Concat(new[]{full}).ToArray();
            }
            return kind=="影视" && filmCreditAliases.Value.TryGetValue(PersonKey(name),out var names)
                ? primary.Concat(names).Distinct().ToArray() : primary;
        }

        static readonly Lazy<HashSet<Pick>> signedTitles = new Lazy<HashSet<Pick>>(() =>
            new HashSet<Pick>(international.Value.Values.SelectMany(rows=>rows)));

        // Credits may share a film ID across several directors. A title alone is never a join key.
        static readonly Lazy<Dictionary<string,string>> localFilmCredits = new Lazy<Dictionary<string,string>>(() =>
        {
            var result=new Dictionary<string,string>();
            foreach(var group in LocalTitles.Value.Where(p=>p.Kind=="影视" && Data.Filled(p.By) &&
                Is(p.Imdb,@"^tt[0-9]{6,12}$")).GroupBy(p=>p.Imdb).Where(g=>g.Count()>1))
            {
                var saved=group.Where(p=>!signedTitles.Value.Contains(p)).Select(p=>p.By).Distinct().ToArray();
                var full=saved.FirstOrDefault(s=>s.Contains("、") || s.Contains(", ") || s.Contains(" / "));
                var verified=group.Where(signedTitles.Value.Contains).ToArray();
                var joint=verified.Select(p=>p.By).FirstOrDefault(by=>by.Contains("、"));
                if(joint!=null && verified.Select(p=>p.Url).Distinct().Count()==1){result[group.Key]=joint;continue;}
                if(full!=null){result[group.Key]=full;continue;}
                if(verified.Length==0 || verified.Select(p=>p.Url).Distinct().Count()!=1)continue;
                var names=verified.Select(p=>p.By).Distinct().ToArray();
                if(names.Length>1)result[group.Key]=string.Join(", ",names);
                else if(saved.Length>1 && saved.Contains(names[0]))result[group.Key]=names[0];
            }
            return result;
        });

        static string[] SearchHints(string[] hints,string[] titles)
        {
            List<string> extra=null;
            foreach(var title in titles)
            {
                if(title==null || title.Length<3)continue;
                var folded=SearchText.LatinSpelling(title);
                if(folded==title)continue;
                if(extra==null)extra=new List<string>(hints??Array.Empty<string>());
                if(!extra.Contains(folded))extra.Add(folded);
            }
            return extra==null?hints:extra.ToArray();
        }
        static string[] HintKeys(Pick p,string[] titles=null)
        {
            var hints=p.DirectoryAliases==null?null:WorkAliases(p).Select(SearchText.TitleKey).Where(Data.Filled).Distinct().ToArray();
            return SearchHints(hints,titles??new[]{SearchKey(p.Title),SearchKey(p.Local)});
        }
        internal static MatchItem CopyCandidate(MatchItem m)
        {
            var copy=LibraryItemCopy(m);
            copy.SearchAliases=(string[])m.SearchAliases?.Clone();
            return copy;
        }
        // Index only the requested media. Keep the original consecutive runs so mixed searches retain tie order.
        static readonly Lazy<List<(string Kind,Lazy<IndexedTitle[]> Rows)>> localIndex =
            new Lazy<List<(string,Lazy<IndexedTitle[]>)>>(()=>
        {
            var groups=new List<(string,Lazy<IndexedTitle[]>)>();
            var source=LocalTitles.Value;
            for(int i=0;i<source.Count;)
            {
                int first=i;
                var kind=source[i++].Kind;
                while(i<source.Count && source[i].Kind==kind)i++;
                int count=i-first;
                groups.Add((kind,new Lazy<IndexedTitle[]>(()=>IndexTitles(source.GetRange(first,count)))));
            }
            return groups;
        });
        static IndexedTitle[] IndexTitles(List<Pick> picks)
        {
            var credits=new Dictionary<string,string[]>();
            return picks.Select(p=>{
                var by=p.By??"";
                if(!credits.TryGetValue(by,out var aliases))credits[by]=aliases=LookupNames(p.By,p.Kind);
                return IndexTitle(p,aliases);
            }).ToArray();
        }
        static IndexedTitle IndexTitle(Pick p,string[] credits=null)
        {
            var titles=!Data.Filled(p.Local) || p.Local==p.Title ? new[]{SearchText.TitleKey(p.Title)} : new[]{SearchText.TitleKey(p.Title),SearchText.TitleKey(p.Local)};
            return Tuple.Create(p,titles,credits??LookupNames(p.By,p.Kind),HintKeys(p,titles));
        }

        static string SearchHash(string value)
        {
            using(var hash=SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-","");
        }
        static string SearchCacheFile(string query, string kind, string year) =>
            Path.Combine(CacheDir,"作品检索",SearchHash(string.Join("\t",SearchText.TitleKey(query),kind,year))+".json");

        static List<MatchItem> CachedSearch(string query, string kind, string year)
        {
            try
            {
                var file = new FileInfo(SearchCacheFile(query, kind, year));
                if (!file.Exists || file.Length > 192 * 1024) return new List<MatchItem>();
                var rows = new JavaScriptSerializer().Deserialize<List<MatchItem>>(File.ReadAllText(file.FullName));
                foreach (var m in rows) m.Validate(kind ?? m.Kind);
                return rows.Where(m => SearchRank(query,m)>0).ToList();
            }
            catch { return new List<MatchItem>(); }
        }

        internal static void RememberSearch(string query, string kind, string year, IEnumerable<MatchItem> rows,bool reference=false)
        {
            var verified = rows.Where(m => !m.Key.StartsWith("/local/") && (reference?ReferenceMatch(query,m):SearchRank(query,m)>0)).Take(12).ToList();
            if (verified.Count == 0) return;
            string pending = null;
            try
            {
                var path = SearchCacheFile(query, kind, year);
                var dir = Path.GetDirectoryName(path);
                Directory.CreateDirectory(dir);
                var merged = verified.Concat(CachedSearch(query, kind, year)).GroupBy(m => m.Key).Select(g => g.First()).Take(12).ToList();
                var text = new JavaScriptSerializer().Serialize(merged);
                if (Encoding.UTF8.GetByteCount(text) > 192 * 1024) return;
                var existing = new FileInfo(path);
                if(existing.Exists && existing.Length<=192*1024 && File.ReadAllText(path)==text) return;
                pending = Data.PendingFile(path);
                File.WriteAllText(pending, text);
                if (File.Exists(path)) File.Replace(pending, path, null); else File.Move(pending, path);
                InvalidateSearchIndex(path);
                foreach (var stale in new DirectoryInfo(dir).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).Skip(180)) stale.Delete();
            }
            catch { /* Search still works if the optional local cache is unavailable. */ }
            finally { try { if (pending != null && File.Exists(pending)) File.Delete(pending); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }

        // A version suffix can break a title tie for an explicit year. This affects
        // display order only. It never certifies that two releases are the same.
        static bool EditionForYear(MatchItem m,string query,string year)
        {
            if(!Data.Filled(year) || m.Year!=year || m.Kind!="音乐")return false;
            var key=SearchKey(query);
            if(key.Length==0)return false;
            foreach(var name in Titles(m))
            {
                if(!Data.Filled(name) || name.Length>240)continue;
                var suffix=Regex.Match(name,@"\s*[\(（\[][^()（）\[\]]{0,50}(?:版|remaster(?:ed)?|edition|version)(?:\s+\d{4})?[\)）\]]\s*$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
                if(suffix.Success && SearchKey(name.Substring(0,suffix.Index))==key)return true;
            }
            return false;
        }

        // Keep literal titles such as "Blade Runner 2049" and title/artist queries such as "Taylor Swift 1989".
        static bool LiteralYearTitle(IEnumerable<MatchItem> hits,string query,string year)
        {
            var key=SearchKey(query);
            bool explicitYear=query.EndsWith(")",StringComparison.Ordinal) || query.EndsWith("）",StringComparison.Ordinal);
            foreach(var m in hits)
            {
                if(QueryExact(m,query) || m.SearchAliases?.Contains(key)==true ||
                    Titles(m).Any(n=>SearchKey(n)==year) && SearchRank(query,m)>=6)return true;
                // "Pizzicato Five Bossa Nova 2001" includes the title's year.
                // Require the entire name plus an attested title, never a
                // partial match or a year supplied in parentheses.
                if(explicitYear || !Data.Filled(m.Who))continue;
                foreach(var title in Titles(m).Select(SearchKey).Concat(m.SearchAliases??Array.Empty<string>()))
                {
                    if(string.IsNullOrEmpty(title) || title.Length<year.Length || title.Length>=key.Length ||
                        !title.EndsWith(year,StringComparison.Ordinal) || !key.EndsWith(title,StringComparison.Ordinal))continue;
                    string by=key.Substring(0,key.Length-title.Length);
                    var names=LookupNames(m.Who,m.Kind,true);
                    if(names.Contains(by) || by.Length>=3 && by.EndsWith("的",StringComparison.Ordinal) &&
                        names.Contains(by.Substring(0,by.Length-1)))return true;
                }
            }
            return false;
        }

        internal static List<MatchItem> LocalSearch(string q, string kind, string year = null, CancellationToken token=default)
        {
            token.ThrowIfCancellationRequested();
            if(ReferenceKey(q) is string key)return LocalReference(key,kind,token);
            if(string.IsNullOrWhiteSpace(q) || q.Length>200)return new List<MatchItem>();
            if (year == null)
            {
                var baseName=SearchTitle(q,out year,out var marked);
                if(year!=null && !marked)
                {
                    var literal=LocalSearch(q,kind,"",token);
                    if(LiteralYearTitle(literal,q,year))return literal;
                }
                q=baseName;
            }
            var query = new SearchText(q,token);
            if (query.Key.Length == 0) return new List<MatchItem>();
            var builtIn=EmbeddedMatches(q,kind,query,token);
            var imported=Shelves.Imported.Where(s=>kind==null || s.Kind==kind).SelectMany(ImportedTitles);
            var prior=PriorTitleIndex().Where(x=>kind==null || x.Item1.Kind==kind).Select(PriorTitle);
            var hits = builtIn.Picks.Concat(RankedTitles(imported.Concat(prior),query))
                .OrderByDescending(h => h.rank)
                .ThenByDescending(h => Data.Filled(year) && h.p.Year==year)
                .ThenBy(h => signedTitles.Value.Contains(h.p))
                .GroupBy(h=>h.p.PreviewKey())
                // Additional exact matches have their own pages. For a broad
                // fragment, keep the original budget for building candidates.
                .TakeWhile((g,i)=>i<30 || i<64 && g.First().rank==8)
                .Select(g=>g.Select(h=>h.p));
            var items = new List<MatchItem>();
            var directory = new HashSet<MatchItem>();
            foreach (var group in hits)
            {
                var p = group.OrderByDescending(pick=>Data.Filled(pick.Imdb)).ThenByDescending(pick=>pick.Item!=null)
                    .ThenByDescending(pick=>pick.Kind=="音乐" && pick.Url?.StartsWith("https://musicbrainz.org/release-group/",StringComparison.Ordinal)==true).First();
                var m = ListCandidate(p);
                if(signedTitles.Value.Contains(p))directory.Add(m);
                if(p.Item==null && p.Kind=="影视" && Data.Filled(p.Imdb) && localFilmCredits.Value.TryGetValue(p.Imdb,out var credit))m.Who=credit;
                m.SearchAliases=HintKeys(p);
                // Localized directory titles can be in a third language. Keep them searchable
                // without treating a translated title as an official name or a version ID.
                if(!p.ReferenceTitle && Data.Filled(p.Local) && p.Local!=m.Name && !p.PublishedLocalTitle)
                    m.SearchAliases=(m.SearchAliases??Array.Empty<string>()).Concat(new[]{SearchKey(p.Local)}).Where(Data.Filled).Distinct().ToArray();
                if(p.PublishedLocalTitle && !p.ReferenceTitle && Data.Filled(p.Local) && p.Local!=m.Name)
                    m.ChineseName=First(m.ChineseName,p.Local);
                m.Douban = First(m.Douban, group.Where(x => Data.Filled(x.Url)).Select(x => DbPage(m, x.Url)).FirstOrDefault(Data.Filled));
                items.Add(m);
            }
            items.AddRange(builtIn.Anime.OrderByDescending(a=>a.rank).ThenByDescending(a=>a.m.Year==year)
                .Take(12).Select(a=>LibraryItemCopy(a.m)));
            var memory = RecalledSearch(token);
            var ranking = RecallKeys();
            var cached = memory.Where(m=>kind==null || m.Kind==kind).ToList();
            cached.AddRange(CachedSearch(q, kind, year));
            var others = kind == null ? Data.Kinds : new string[] { null };
            foreach (var mode in others) cached.AddRange(CachedSearch(q, mode, year).Where(m => kind == null || m.Kind == kind));
            var ordered=cached.Concat(items).Where(m=>kind==null || m.Kind==kind)
                .Select(m=>new{Item=m,Rank=CachedRank(query,m,ranking)}).Where(x=>x.Rank>0)
                .GroupBy(x=>CandidateKey(x.Item)).Select(g=>g.OrderByDescending(x=>x.Rank).First())
                .OrderByDescending(x=>Data.Filled(year) && x.Item.Year==year && (x.Rank>=7 || EditionForYear(x.Item,q,year)))
                .ThenByDescending(x=>x.Rank).ThenByDescending(x=>Data.Filled(year) && x.Item.Year==year)
                .ThenBy(x=>directory.Contains(x.Item)).ThenByDescending(x=>Evidence(x.Item));
            var result=new List<MatchItem>();
            foreach(var hit in ordered)
            {
                token.ThrowIfCancellationRequested();
                if(result.Count>=16 && hit.Rank<8)continue;
                var m=hit.Item;
                var duplicate=result.FindIndex(old=>SameResult(old,m));
                if(duplicate>=0)
                {
                    var old=result[duplicate];
                    // A local chart without a verified ID must not hide its exact directory hit.
                    // Select one complete card and never copy identifiers across a title match.
                    if(old.Key.StartsWith("/local/") && DirectoryOnly(old) && !Data.Filled(old.Wikidata) &&
                        (Data.Filled(m.Imdb) || Data.Filled(m.MusicGroup)))result[duplicate]=CopyCandidate(m);
                    continue;
                }
                result.Add(CopyCandidate(m));
                if(result.Count==48)break;
            }
            return result;
        }
        internal static MatchItem LocalItem(Pick p)
        {
            var form = p.Album ? "音乐专辑" : p.Form;
            return new MatchItem { Key = LocalKey(p, form), Kind = p.Kind, Form = form, Year = p.Year,
                MusicGroup=p.ReleaseGroup,
                Wikidata=p.Kind=="影视"?G(p.Url,@"^https://www\.wikidata\.org/wiki/(Q[1-9]\d*)$"):null,
                Who = p.By, Imdb = p.Imdb, Name = p.Kind == "音乐" ? p.Title : First(p.Local, p.Title), Original = p.Title };
        }

        static string LocalKey(Pick p, string form)
        {
            var identity = string.Join("\t", p.Kind, form, p.Title, p.By, p.Year);
            using (var hash = SHA256.Create())
                return "/local/" + BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(identity))).Replace("-", "").ToLowerInvariant();
        }
    }
}
