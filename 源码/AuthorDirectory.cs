using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Json=System.Collections.Generic.Dictionary<string,object>;
namespace Journal {
 static partial class Catalog {
    // Verified identity and work keys. Localized titles identify works, not ISBNs or editions.
    static void AddAuthorAnchors(Dictionary<CreatorHit,List<Pick>> entries) {
        var h=new CreatorHit{Id="Q6530",Kind="书籍",Name="斯坦尼斯瓦夫·莱姆",Original="Stanisław Lem",
            Info="波兰科幻作家 · 《索拉里斯星》《机器人大师》",OpenLibraryIds=new[]{"OL29655A"},
            Aliases=new[]{"莱姆","斯塔尼斯瓦夫·莱姆","斯坦尼斯拉夫·莱姆","斯坦尼斯瓦夫·莱姆","斯坦尼丝瓦夫·莱姆","Stanislaw Lem","Stanisław Lem","Stanislas Lem"}};
        Pick Book(string id,string ol,string title,string cn)=>AuthorPick(h,id,ol,title,cn,null);
        entries[h]=new List<Pick>{
            Book("Q261281","OL109524W","Solaris","索拉里斯星"),
            Book("Q1048615","OL2683553W","The Cyberiad","机器人大师"),
            Book("Q1198633","OL2683552W","The Futurological Congress","未来学大会"),
            Book("Q1197675","OL109498W","The Invincible","无敌号"),
            Book("Q650297","OL109520W","His Master's Voice","其主之声"),
            Book("Q1283523","OL109515W","Eden","伊甸"),
            Book("Q727159","OL2683630W","Fiasco","惨败")
        };
    }

    static string Decoded(string s)=>System.Net.WebUtility.HtmlDecode(s??"").Trim();
    internal static int DirectoryWeight(CreatorHit h) {
        if(h.Kind!="书籍")return 0;
        if(h.BookCount>1)return 4;
        if(h.Id?.StartsWith("Q")==true)return 3;
        if(h.OpenLibraryIds?.Length>0 && h.BookCount==0)return 2;
        return h.ByTitle?0:1;
    }
    internal static string AuthorInfo(CreatorHit h) {
        if(h.Kind!="书籍")return h.Info;
        string s=Decoded(h.Info);
        if(h.BookCount>0)s+=" · 约 "+h.BookCount+" 条书目";
        if(h.BookCount==1 || h.ByTitle && (h.DirectCredits?.Count??0)<=1)s+=" · 仅部分署名";
        return s;
    }
    static string[] ShelfIds(CreatorHit h)=>(h.OpenLibraryIds??Array.Empty<string>()).Concat(new[]{h.Id})
        .Where(AuthorId).Distinct().Take(5).ToArray();
    internal sealed class BookBatch {
        public List<Pick> Rows=new List<Pick>();
        public int Next,Total;
        public bool Backup;
    }
    internal static BookBatch ParseBookBatch(Json json,string[] ids,int offset){
        var page=new BookBatch();var rows=Rows(json,"docs").ToArray();
        if(offset>0 && S(json,"start")!=offset.ToString())return page;
        page.Total=Count(S(json,"numFound"))??Count(S(json,"num_found"))??0;
        var authors=new HashSet<string>(ids.Select(AuthorKey).Where(AuthorId));
        var seen=new HashSet<string>();
        foreach(var row in rows){
            if(!Arr(row,"author_key").OfType<string>().Select(AuthorKey).Any(authors.Contains))continue;
            var m=OpenLibraryWork(row);if(m==null || !seen.Add(m.Ol) || m.Name=="__None__")continue;
            var p=Pick.From(m);AttachBookName(p);var n=Num(S(row,"ratings_average"));
            if(n>0 && n<=5)p.Initial=new Rating{Site="Open Library",Url=m.Page,Date=Data.Today,Value=decimal.Round(n.Value,2),Scale=5,Votes=Count(S(row,"ratings_count"))};
            page.Rows.Add(p);
        }
        if(rows.Length>0 && offset+rows.Length<page.Total)page.Next=offset+rows.Length;
        return page;
    }
    static BookBatch BackupBooks(Json json,string id,CreatorHit h) {
        var page=new BookBatch{Backup=true};
        foreach(var row in Rows(json,"entries")){
            if(!Rows(row,"authors").Any(a=>S(Obj(a,"author"),"key")=="/authors/"+id && !Data.Filled(S(a,"role"))))continue;
            var m=OpenLibraryWork(row);if(m==null)continue;
            m.Who=h.Name;
            var cover=Strings(row,"covers").FirstOrDefault(x=>Is(x,@"^[1-9]\d*$"));
            if(cover!=null)m.Pic="https://covers.openlibrary.org/b/id/"+cover+"-M.jpg";
            page.Rows.Add(Pick.From(m));
        }
        return page;
    }
    internal static async Task<BookBatch> AuthorBatch(CreatorHit h,int offset,CancellationToken token){
        var ids=ShelfIds(h);var empty=new BookBatch();
        if(h.LocalOnly || ids.Length==0 || !PublicOptions.Enabled("openlibrary.org"))return empty;
        try{
            var url="https://openlibrary.org/search.json?q="+E(string.Join(" OR ",ids.Select(id=>"author_key:"+id)))+"&fields="+BookFields+",ratings_average,ratings_count&limit=100";
            if(offset>0)url+="&offset="+offset;
            var batch=ParseBookBatch(await DirectoryJson(url,token,14).ConfigureAwait(false),ids,offset);
            if(batch.Rows.Count!=0 || batch.Next>0 || offset>0)return batch;
        }catch(AccessRestrictedException){return empty;}catch{token.ThrowIfCancellationRequested();if(offset>0)return empty;}
        try{
            var j=await DirectoryJson("https://openlibrary.org/authors/"+ids[0]+"/works.json?limit=50",token,10).ConfigureAwait(false);
            return BackupBooks(j,ids[0],h);
        }catch{token.ThrowIfCancellationRequested();return empty;}
    }
    internal static void KeepBookPage(CreatorHit h,List<Pick> rows){
        if(!h.ByTitle)RememberCredits(h,rows);
    }
 }
}
