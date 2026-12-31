using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Journal
{
    static partial class Catalog
    {
        // Work names, individual editions and related collections are different facts.
        // Never transfer a collection's ISBN, cover or score to a work it contains.
        sealed class TranslatedBook
        {
            internal string Name, Author, Original;
            internal bool Reference;
            internal string[] Names, Authors, Ids;
            internal readonly List<MatchItem> Editions = new List<MatchItem>();
            internal readonly List<MatchItem> Collections = new List<MatchItem>();
        }

        sealed class TranslationIndex
        {
            readonly Dictionary<string,TranslatedBook> byId = new Dictionary<string,TranslatedBook>();
            readonly Dictionary<string,TranslatedBook> byName = new Dictionary<string,TranslatedBook>();
            internal readonly List<MatchItem> Editions = new List<MatchItem>();
            static void Register(Dictionary<string,TranslatedBook> keys, string key, TranslatedBook book)
            {
                if (!Data.Filled(key)) return;
                if (!keys.TryGetValue(key,out var old)) keys.Add(key,book);
                else if(old!=book) keys[key]=null;
            }

            internal TranslationIndex()
            {
                string[] authors = null;
                TranslatedBook book = null;
                using(var source = new StreamReader(typeof(Catalog).Assembly.GetManifestResourceStream("BookTranslations")))
                {
                    string line;
                    while((line=source.ReadLine())!=null)
                    {
                        if(line.Length==0 || line[0]=='#') continue;
                        var a=line.Split('\t');
                        if(a[0]=="@") { authors=new[]{a[1]}.Concat(a[2].Split('|')).ToArray(); continue; }
                        if(a[0]=="W")
                        {
                            book = new TranslatedBook { Author=authors[0], Authors=authors, Name=a[5], Original=a[4],
                                Ids=a[1].Split('|').Concat(a[2].Split('|')).Where(Data.Filled).ToArray(),
                                Names=new[]{a[4],a[5]}.Concat(a[6].Split('|')).Where(Data.Filled).Distinct().ToArray(),
                                Reference=a[7]=="ref" };
                            foreach(var id in book.Ids) Register(byId,id,book);
                            foreach(var name in book.Names) Register(byName,SearchKey(name),book);
                            continue;
                        }
                        if(a[0]!="E") continue;
                        bool collection=a[1].EndsWith("收录",StringComparison.Ordinal);
                        bool foreign=a[1].StartsWith("英",StringComparison.Ordinal);
                        bool douban=Data.Filled(a[7]);
                        var item=new MatchItem { Kind="书籍", Form="书籍", Who=book.Author,
                            Name=a[2], ChineseName=foreign?null:a[2], Publisher=a[3], Year=a[4], Translator=a[5],
                            NeoBook=a.ElementAtOrDefault(8), Pic=a.ElementAtOrDefault(9),
                            Binding=foreign || collection ? a[1] : null, Isbn=a[6],
                            Key=douban ? "/douban/book/"+a[7] : "/local/"+SearchHash("ISBN\t"+a[6]).ToLowerInvariant(),
                            Douban=douban ? "https://book.douban.com/subject/"+a[7]+"/" : null };
                        if(collection) { book.Collections.Add(item); continue; }
                        item.Original=book.Original;
                        item.SearchAliases=book.Names.Select(SearchKey).Distinct().ToArray();
                        book.Editions.Add(item);
                        Editions.Add(item);
                        Register(byId,item.Key,book);
                        Register(byId,item.NeoBook,book);
                        Register(byId,item.Isbn,book);
                        Register(byName,SearchKey(item.Name),book);
                    }
                }
            }

            internal TranslatedBook Find(MatchItem m,string title,string by,string url=null)
            {
                TranslatedBook result=null;
                bool Accept(string id)
                {
                    if(!Data.Filled(id) || !byId.TryGetValue(id,out var row)) return true;
                    if(row==null || result!=null && result!=row) return false;
                    result=row;
                    return true;
                }
                if(!Accept(m?.Wikidata) || !Accept(m?.Ol) || !Accept(m?.Key) || !Accept(m?.Isbn)) return null;
                bool wikiLink=url?.StartsWith("https://www.wikidata.org/wiki/",StringComparison.Ordinal)==true;
                bool olLink=url?.StartsWith("https://openlibrary.org/works/",StringComparison.Ordinal)==true;
                if(wikiLink || olLink)
                {
                    var linked=url.Substring(url.LastIndexOf('/')+1);
                    var own=wikiLink?m?.Wikidata:m?.Ol;
                    if(Data.Filled(own) && own!=linked || !Accept(linked) || result==null || !result.Ids.Contains(linked))return null;
                }
                if(result!=null)
                {
                    if(Data.Filled(m?.Wikidata) && !result.Ids.Contains(m.Wikidata) ||
                       Data.Filled(m?.Ol) && !result.Ids.Contains(m.Ol)) return null;
                    if(Data.Filled(m?.Isbn) && byId.ContainsKey(m.Key??"") && !result.Editions.Any(x=>(x.Key==m.Key || x.NeoBook==m.Key) && x.Isbn==m.Isbn)) return null;
                    return result;
                }
                // A bare title may be a homonym. Only use an unambiguous full title
                // with a confirmed writer when a provider hasn't supplied a work ID.
                if(Data.Filled(m?.Wikidata) || Data.Filled(m?.Ol) || !Data.Filled(by) || !Data.Filled(title)) return null;
                if(!byName.TryGetValue(SearchKey(title),out var named) || named==null) return null;
                var key=PersonKey(by);
                return named.Authors.Any(n=>PersonKey(n)==key) ? named : null;
            }
        }

        static readonly Lazy<TranslationIndex> translatedBooks = new Lazy<TranslationIndex>(()=>new TranslationIndex());
        static TranslatedBook BookRow(Pick p) => p?.Kind=="书籍"
            ? translatedBooks.Value.Find(p.Item,p.Title,p.By,p.Url) : null;
        internal static string BookTitle(Pick p)
        {
            var b=BookRow(p);
            return b!=null && !b.Reference ? b.Name : null;
        }
        internal static IEnumerable<MatchItem> VerifiedBookEditions(MatchItem hint,string title)
        {
            if(hint?.Kind!="书籍") return Enumerable.Empty<MatchItem>();
            var b=translatedBooks.Value.Find(hint,title,hint.Who);
            return b==null ? Enumerable.Empty<MatchItem>() : b.Editions.Select(CopyCandidate);
        }
        internal static IEnumerable<MatchItem> CollectedBookEditions(Pick p) =>
            BookRow(p)?.Collections.Select(CopyCandidate) ?? Enumerable.Empty<MatchItem>();

        internal static bool SameCatalogBook(Pick a,Pick b)
        {
            var x=BookRow(a);
            return x!=null && x==BookRow(b);
        }
        internal static void AttachBookName(Pick p)
        {
            var row=BookRow(p);
            if(row==null)return;
            var aliases=WorkAliases(p).Concat(row.Names).Concat(row.Editions.SelectMany(m=>new[]{m.Name,m.Isbn,m.Translator,m.Publisher}))
                .Where(Data.Filled).Distinct().ToArray();
            if(!WorkAliases(p).SequenceEqual(aliases))p.DirectoryAliases=aliases;
            if(row.Reference || ChineseTitles.Chinese(p.Local)) return;
            p.Local=row.Name;
            p.PublishedLocalTitle=true;
            if(p.Item!=null && !ChineseTitles.Chinese(p.Item.ChineseName)) p.Item.ChineseName=row.Name;
        }
    }
}
