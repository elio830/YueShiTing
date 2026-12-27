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
    internal static async Task<List<MatchItem>> Editions(MatchItem parent,int offset,CancellationToken t){
        Data.Check(Is(parent.Ol,@"^OL[1-9]\d*W$"),"缺少原作编号。");
        var r=await DirectoryJson("https://openlibrary.org/works/"+parent.Ol+"/editions.json?limit=20&offset="+offset,t,10).ConfigureAwait(false);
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
        var token=Next();Working=true;status.Text="正在查询出版版本…";
        try{
            var items=await Catalog.Editions(parent,offset,token); if(token.IsCancellationRequested)return;
            body.Children.Clear();heading.Text="选择出版版本";status.Text=items.Count==0?"本页没有可核对的版本。":"按出版社、年份或 ISBN 核对。封面可能缺失。";
            body.Children.Add(Desk.Wrap(Small("返回搜索",()=>Search(query,kind,creator,true)),Small("上一页",()=>EditionPage(parent,Math.Max(0,offset-20))),Small("下一页",()=>EditionPage(parent,offset+20))));
            var term=Box();term.ToolTip="筛选本页书名、出版社、年份、译者或 ISBN";body.Children.Add(Gap(term,0,5));
            var box=V();body.Children.Add(box);
            foreach(var row in items){
                var button=Btn(row.Name,()=>Select(row));button.Content=V(T(row.Name,15,Ink,true),T(row.Line,12,Muted));button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                var panel=Columns("Auto","*");At(panel,button,1);box.Children.Add(Gap(panel,0,3));
                term.TextChanged+=(o,e)=>panel.Visibility=(row.Name+" "+row.Line).IndexOf(term.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0?Visibility.Visible:Visibility.Collapsed;
                if(Data.Filled(row.Pic)){
                    var preview=Small("看封面",null);At(panel,preview,0);
                    preview.Click+=async(o,e)=>{preview.IsEnabled=false;try{var pic=await Catalog.BookThumbnail(row,true,token); if(token.IsCancellationRequested)return;
                        if(pic==null){preview.Content="无封面";return;}preview.Content=Pictures.Safe(pic,120)==null?(object)"无封面":new Image{Source=Pictures.Safe(pic,120),Height=84,Width=62};
                    }catch{preview.Content="未加载";}finally{preview.IsEnabled=true;}};
                }
            }
        }catch(Exception ex){if(!token.IsCancellationRequested)status.Text="版本查询未完成。"+ex.Message;}finally{if(!token.IsCancellationRequested)Working=false;}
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
