using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using static Journal.UI;
using Json=System.Collections.Generic.Dictionary<string,object>;
namespace Journal {
 static partial class Catalog {
    static string[] Strings(Json row,string key)=>Arr(row,key).Select(v=>Convert.ToString(v)).Where(Data.Filled).ToArray();
    internal static MatchItem Edition(Json row,MatchItem parent=null,string wanted=null){
        var key=G(S(row,"key"),@"^/books/(OL[1-9]\d{0,12}M)$");
        var title=S(row,"title");
        if(key=="" || !Data.Filled(title))return null;
        var numbers=Strings(row,"isbn_13").Concat(Strings(row,"isbn_10")).Select(EditionIsbn).Where(Data.Filled).Distinct().ToArray();
        if(wanted!=null&&!numbers.Contains(wanted))return null;
        var works=Rows(row,"works").Select(w=>G(S(w,"key"),@"^/works/(OL[1-9]\d*W)$")).Where(Data.Filled).Distinct().ToArray();
        if(parent!=null&&works.Length!=0&&!works.Contains(parent.Ol))return null;
        var cover=Strings(row,"covers").FirstOrDefault(x=>Is(x,@"^[1-9]\d*$"));
        return new MatchItem{Kind="书籍",Form="书籍",Key="/edition/"+key,Name=title,Original=parent?.Original??title,Who=parent?.Who,
            Year=G(S(row,"publish_date"),@"\b(\d{4})\b"),Publisher=string.Join("、",Strings(row,"publishers").Take(2)),Binding=S(row,"physical_format"),
            Isbn=wanted??numbers.FirstOrDefault(),Ol=parent?.Ol??(works.Length==1?works[0]:null),
            Translator=string.Join("、",Rows(row,"contributors").Where(c=>Is(S(c,"role"),"(?i)translat|译者")).Select(c=>S(c,"name")).Where(Data.Filled)),
            Pic=cover==null?null:"https://covers.openlibrary.org/b/id/"+cover+"-M.jpg"};
    }
    static async Task<List<MatchItem>> IsbnLookup(string isbn,CancellationToken t){
        var r=await Get("https://openlibrary.org/isbn/"+isbn+".json",t).ConfigureAwait(false);
        var m=Edition(r,null,isbn);if(m==null)return new List<MatchItem>();
        var author=Rows(r,"authors").Select(a=>G(S(a,"key"),@"^/authors/(OL[1-9]\d*A)$")).FirstOrDefault(Data.Filled);
        if(!Data.Filled(author)&&Data.Filled(m.Ol))try{
            var work=await Get("https://openlibrary.org/works/"+m.Ol+".json",t).ConfigureAwait(false);
            author=Rows(work,"authors").Select(a=>G(S(a.ContainsKey("author")?a["author"] as Json:a,"key"),@"^/authors/(OL[1-9]\d*A)$")).FirstOrDefault(Data.Filled);
        }catch{t.ThrowIfCancellationRequested();}
        if(author!=null)try{m.Who=S(await Get("https://openlibrary.org/authors/"+author+".json",t).ConfigureAwait(false),"name");}catch{t.ThrowIfCancellationRequested();}
        return new List<MatchItem>{m};
    }
    // Merged Open Library works may return 404 for the editions route while
    // their work page records a canonical id. Never follow a URL from a record.
    internal static string OpenWorkRedirect(Json row,string current){
        if(!Is(current,@"^OL[1-9]\d{0,12}W$") || S(row,"key")!="/works/"+current ||
           S(Obj(row,"type"),"key")!="/type/redirect")return null;
        var next=G(S(row,"location"),@"^/works/(OL[1-9]\d{0,12}W)\z");
        return Data.Filled(next) && next!=current ? next : null;
    }
    internal static string EditionFailure(Exception e)=>SourceFailure("Open Library",e);
    internal static async Task<List<MatchItem>> Editions(MatchItem parent,int offset,CancellationToken t,Action<bool,int?> more=null){
        Data.Check(Is(parent.Ol,@"^OL[1-9]\d{0,12}W$") && offset>=0,"缺少原作编号。");
        var seen=new HashSet<string>{parent.Ol};
        Json r;
        while(true){
            t.ThrowIfCancellationRequested();
            string path="https://openlibrary.org/works/"+parent.Ol;
            try{
                r=await DirectoryJson(path+"/editions.json?limit=20&offset="+offset,t,10).ConfigureAwait(false);
                break;
            }catch(MissingPageException){
                if(offset!=0 || seen.Count>=3)throw;
                var entry=await DirectoryJson(path+".json",t,6).ConfigureAwait(false);
                var next=OpenWorkRedirect(entry,parent.Ol);
                if(next==null || !seen.Add(next))throw;
                parent=CopyCandidate(parent);
                parent.Ol=next;
                parent.Key="/ol/"+next;
            }
        }
        int count=Arr(r,"entries").Count();
        int? total=Count(S(r,"size"));
        more?.Invoke(count>0 && (total.HasValue ? (long)offset+20<total.Value : count==20),total);
        return Rows(r,"entries").Select(x=>Edition(x,parent)).Where(x=>x!=null).ToList();
    }
    static async Task<List<MatchItem>> MusicMatches(string query,CancellationToken t){
        var response=await MusicBrainz("release-group/?query="+E("releasegroup:\""+query.Replace("\""," ").Replace("\\"," ")+"\"")+"&limit=12&fmt=json",t).ConfigureAwait(false);
        var list=new List<MatchItem>();
        foreach(var row in Rows(response,"release-groups")){
            var type=S(row,"primary-type"); var name=S(row,"title");var artist=string.Join("、",Rows(row,"artist-credit").Select(a=>S(a,"name")));
            if(!Data.Filled(artist)||!Data.Filled(name)||!(new[]{"Album","Single","EP"}).Contains(type))continue;
            var found=LocalItem(new Pick{Kind="音乐",Form=type=="Album"?"专辑":type=="Single"?"单曲":"EP",Title=name,By=artist,Year=G(S(row,"first-release-date"),@"^(\d{4})")});
            if(Guid.TryParseExact(S(row,"id"),"D",out var id) && id!=Guid.Empty)found.MusicGroup=id.ToString("D");
            list.Add(found);
        }
        return list;
    }
 }
 partial class Lens {
    async void EditionPage(MatchItem parent,int offset){
        var token=Next();
        ChoosingBook=true;
        status.Text="正在查询出版版本…";
        Button Back()=>Small("返回搜索",()=>Search(query,kind,creator,true,seed:editionHint));
        Buttons(Back());
        try{
            bool more=false;
            int? size=null;
            var items=await Catalog.Editions(parent,offset,token,(value,n)=>{more=value;size=n;});
            if(token.IsCancellationRequested)return;
            if(items.Count==0){
                status.Text="这组没有可核对的版本，已保留原来的列表。可选其他条目或查 ISBN。";
                return;
            }
            // Reuse the verified work id for subsequent pages; leave the original
            // search result intact for the back button and for existing records.
            var work=Data.Copy(parent);
            work.Ol=items[0].Ol;
            work.Key="/ol/"+work.Ol;
            heading.Text="选书的版本";
            var before=Small("上一组",()=>EditionPage(work,offset-20));
            var after=Small("下一组",()=>EditionPage(work,offset+20));
            before.IsEnabled=offset>0;after.IsEnabled=more;
            status.Text="Open Library  ·  "+(size.HasValue?"共"+size.Value+"条  ·  ":"")+
                "第 "+(offset/20+1)+" 组  ·  每组最多20条，筛选范围为本组。";
            body.Children.Clear();
            if(offset>0 || more)body.Children.Add(Gap(Desk.Wrap(before,after),0,0,0,6));
            editionPage=0;editionFilter="";
            EditionChoices(items,false);
            heading.BringIntoView();
        }catch(Exception ex){
            if(token.IsCancellationRequested)return;
            status.Text=Catalog.EditionFailure(ex)+"，已保留原来的列表。可重试或选择其他条目。";
            Buttons(Back(),Small("重试",()=>EditionPage(parent,offset)));
        }finally{if(!token.IsCancellationRequested)Working=false;}
    }
    internal FrameworkElement ExternalChoices(MatchItem m){
        var q=Uri.EscapeDataString(m.Name??"");var links=new List<FrameworkElement>();
        void Add(string label,string url)=>links.Add(Small(label+" ↗",()=>Browse(owner,url)));
        if(m.Kind=="书籍"){Add("豆瓣读书","https://search.douban.com/book/subject_search?search_text="+q);Add("Goodreads","https://www.goodreads.com/search?q="+q);Add("Open Library","https://openlibrary.org/search?q="+q);}
        else if(m.Kind=="影视"){Add("IMDb","https://www.imdb.com/find/?q="+q);Add("豆瓣电影","https://search.douban.com/movie/subject_search?search_text="+q);Add("影评 · Roger Ebert","https://www.rogerebert.com/search?query="+q);}
        else if(WorkTypes.FromMatch(m)!="专辑"){Add("MusicBrainz","https://musicbrainz.org/search?type=release_group&query="+q);Add("豆瓣音乐","https://search.douban.com/music/subject_search?search_text="+q);Add("乐评 · Pitchfork","https://pitchfork.com/search/?types=reviews&q="+q);}
        try{foreach(var row in PersonalLinks.Read().Where(x=>x[0]==m.Kind)){
            var url=PersonalLinks.Expand(row[2],m.Name);var host=new Uri(url).IdnHost;
            links.Add(Small(row[1]+" ↗",()=>{if(!PublicOptions.Offline&&Confirm(owner,"将作品名交给浏览器打开以下站点？\n"+host+"\n"+url))Browse(owner,url);}));
        }}catch(Exception){links.Add(T("自定义入口异常，请在 AI 协作中心检查格式。",12,Muted));}
        if(links.Count==0)return new StackPanel();
        return V(T("去原站查找 · 使用浏览器打开",12,Muted),Desk.Wrap(links.ToArray()));
    }
 }
}
