using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Collections.Concurrent;
namespace Journal {
 sealed class PublicCatalogHandler : DelegatingHandler {
    static readonly ConcurrentDictionary<string,SemaphoreSlim> queues = new ConcurrentDictionary<string,SemaphoreSlim>();
    public PublicCatalogHandler(HttpMessageHandler inner) : base(inner) {}
    internal static bool Allowed(Uri u) {
        if (u.Scheme!="https" || !u.IsDefaultPort || u.UserInfo!="") return false;
        var p=u.AbsolutePath;
        switch(u.Host){
            case "neodb.social": return p=="/api/catalog/search" || System.Text.RegularExpressions.Regex.IsMatch(p,@"^/api/book/[a-zA-Z0-9]{15,32}/sibling/$") || System.Text.RegularExpressions.Regex.IsMatch(p,@"^/api/(book|album|movie|tv(?:/season)?)/[a-zA-Z0-9]{15,32}$") || (p.StartsWith("/m/",StringComparison.Ordinal) && Catalog.AllowedCover(u.AbsoluteUri));
            case "api.bgm.tv": return p=="/v0/search/subjects" || System.Text.RegularExpressions.Regex.IsMatch(p,@"^/v0/subjects/[1-9]\d{0,9}$");
            case "lain.bgm.tv": return p.StartsWith("/r/",StringComparison.Ordinal) && p.Contains("/pic/cover/");
            case "musicbrainz.org": return p.StartsWith("/ws/2/",StringComparison.Ordinal);
            case "covers.openlibrary.org": return Catalog.AllowedCover(u.AbsoluteUri);
            case "openlibrary.org": return p.EndsWith(".json",StringComparison.Ordinal);
            case "www.wikidata.org": return p=="/w/api.php";
            case "query.wikidata.org": return p=="/sparql";
            default: return false;
        }
    }
    internal static bool AllowedMethod(Uri u,HttpMethod method) =>
        u.Host=="api.bgm.tv" && u.AbsolutePath=="/v0/search/subjects" ? method==HttpMethod.Post : method==HttpMethod.Get;
    internal static bool CoverTarget(Uri u,int hop){
        if(u.Scheme!="https"||!u.IsDefaultPort||u.UserInfo!=""||u.Fragment!="")return false;
        if(hop==0)return u.Host=="archive.org" && System.Text.RegularExpressions.Regex.IsMatch(u.PathAndQuery,@"^/download/[sml]_covers_\d+/[sml]_covers_\d+_\d+\.zip/\d+-[SML]\.jpg$");
        return hop==1 && System.Text.RegularExpressions.Regex.IsMatch(u.Host,@"^ia\d+\.us\.archive\.org$") && System.Text.RegularExpressions.Regex.IsMatch(u.PathAndQuery,@"^/view_archive\.php\?archive=/\d+/items/[sml]_covers_\d+/[sml]_covers_\d+_\d+\.zip&file=\d+-[SML]\.jpg$");
    }
    async Task<HttpResponseMessage> SendOnce(HttpRequestMessage req,CancellationToken ct){
        SourceTraffic.Check(req.RequestUri.Host);
        HttpResponseMessage response;
        SourceTraffic.BeforeSend(req);
        try { response=await base.SendAsync(req,ct).ConfigureAwait(false); }
        catch(HttpRequestException ex) when (!ct.IsCancellationRequested) {
            SourceTraffic.ConnectionError(req.RequestUri.Host,ex);
            throw;
        }
        SourceTraffic.Observe(req.RequestUri,response);
        return response;
    }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
        var uri=req.RequestUri;
        if(!PublicOptions.Enabled(uri.Host) || !Allowed(uri) || !AllowedMethod(uri,req.Method))throw new HttpRequestException("未开启此来源，请手动记录或在浏览器查看原站。");
        if(uri.Host=="openlibrary.org" || uri.Host=="covers.openlibrary.org"){
            req.Headers.UserAgent.Clear();
            req.Headers.UserAgent.ParseAdd("YueShiTing/"+PublicOptions.Version+" (mailto:loafer21@163.com)");
        }
        if(uri.Host=="api.bgm.tv" || uri.Host=="lain.bgm.tv"){
            req.Headers.UserAgent.Clear();req.Headers.TryAddWithoutValidation("User-Agent","elio830/YueShiTing/"+PublicOptions.Version+" (Windows) (https://github.com/elio830/YueShiTing)");
        }
        SourceTraffic.Check(uri.Host);
        bool sent=false;
        var gate=queues.GetOrAdd(SourceTraffic.Origin(uri.Host),k=>new SemaphoreSlim(1,1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try {
            if(!PublicOptions.Enabled(uri.Host))throw new HttpRequestException("资料来源已关闭");
            if(req.Method==HttpMethod.Get && SourceTraffic.AnonymousRequest(req) && SourceTraffic.Read(uri,int.MaxValue) is byte[] hit){
                var cached=new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new SourceTraffic.ReplayContent(hit)};
                cached.Headers.CacheControl=new System.Net.Http.Headers.CacheControlHeaderValue{NoStore=true};
                return cached;
            }
            SourceTraffic.Check(uri.Host);
            ct.ThrowIfCancellationRequested();
            sent=true;
            var r=await SendOnce(req,ct).ConfigureAwait(false);
            if(uri.Host=="covers.openlibrary.org")for(int hop=0;hop<2 && (int)r.StatusCode/100==3 && r.Headers.Location!=null;hop++){
                var target=new Uri(uri,r.Headers.Location);r.Dispose();
                if(!CoverTarget(target,hop)||!PublicOptions.Enabled(uri.Host))throw new HttpRequestException("不支持的封面地址");
                using(var next=new HttpRequestMessage(HttpMethod.Get,target)){next.Headers.UserAgent.ParseAdd("YueShiTing/1.29.0 (https://github.com/elio830/YueShiTing)");r=await SendOnce(next,ct).ConfigureAwait(false);}
            }
            if(uri.Host=="openlibrary.org" && uri.AbsolutePath.StartsWith("/isbn/") && (int)r.StatusCode/100==3 && r.Headers.Location!=null){
                var target=new Uri(uri,r.Headers.Location);r.Dispose();
                if(!Allowed(target)||target.Host!=uri.Host||!System.Text.RegularExpressions.Regex.IsMatch(target.AbsolutePath,@"^/books/OL[1-9]\d*M\.json$"))throw new HttpRequestException("不支持的版本地址");
                await Task.Delay(1100,ct).ConfigureAwait(false);
                if(!PublicOptions.Enabled(uri.Host))throw new HttpRequestException("资料来源已关闭");
                using(var next=new HttpRequestMessage(HttpMethod.Get,target)){next.Headers.UserAgent.ParseAdd("YueShiTing/1.29.0 (https://github.com/elio830/YueShiTing)");return await SendOnce(next,ct).ConfigureAwait(false);}
            }
            return r;
        }
        finally { if(sent) _ = ReleaseAfterDelay(gate,uri.Host); else gate.Release(); }
    }
    static async Task ReleaseAfterDelay(SemaphoreSlim gate,string host){await Task.Delay(host=="covers.openlibrary.org"?3200:1100).ConfigureAwait(false);gate.Release();}
 }
 partial class Desk {
    const string Releases="https://github.com/elio830/YueShiTing/releases";
    internal sealed class ReleaseInfo { public string tag_name {get;set;} public bool draft {get;set;} public bool prerelease {get;set;} public string body {get;set;} }
    internal static Version BuildNumber(string tag){
        var match=System.Text.RegularExpressions.Regex.Match(tag??"",@"^v(\d+\.\d+\.\d+)(?:-preview\.(\d{1,4}))?$");
        Version result;
        return match.Success && Version.TryParse(match.Groups[1].Value+"."+(match.Groups[2].Success?match.Groups[2].Value:"10000"),out result)?result:null;
    }
    internal static ReleaseInfo Latest(string json){return new JavaScriptSerializer().Deserialize<ReleaseInfo[]>(json).Where(x=>x?.tag_name!=null&&!x.draft&&(!PublicOptions.Has("stable")||(!x.prerelease&&!x.tag_name.Contains("-")))&&BuildNumber(x.tag_name)!=null).OrderByDescending(x=>BuildNumber(x.tag_name)).FirstOrDefault();}
    bool checking;
    internal async void CheckRelease(bool silent=false){
        if(PublicOptions.Offline){if(!silent)Notify("离线模式已开启");return;}
        if(checking)return;
        checking=true;
        const string tag="v"+PublicOptions.Version;bool newer=false;
        string msg;
        try{
            using(var c=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromSeconds(10),MaxResponseContentBufferSize=1024*1024}){
                c.DefaultRequestHeaders.UserAgent.ParseAdd("YueShiTing/1.29.0");
                var r=Latest(await c.GetStringAsync("https://api.github.com/repos/elio830/YueShiTing/releases?per_page=20"));
                if(r==null)msg="暂未找到可用版本。";
                else if(BuildNumber(r.tag_name)>BuildNumber(tag)){
                    newer=true;string note=(r.body??"").Trim();
                    msg="可更新至 "+r.tag_name+"\n"+note.Substring(0,Math.Min(note.Length,360))+"\n更新前请导出完整备份。";
                }else msg="暂未发现更新版本。";
            }
        }catch(Exception){msg="暂时无法查询版本，仍可继续记录。";}
        finally{checking=false;}
        if(!PublicOptions.Offline && (!silent||newer) && IsVisible && UI.Confirm(this,"当前版本 "+tag+"\n"+msg+"\n\n在浏览器中打开 GitHub 发布页？"))UI.Browse(this,Releases);
    }
 }
}
namespace Journal {
 static partial class Catalog {
    static async Task<System.Collections.Generic.List<MatchItem>> PublicWorks(string q,string kind,CancellationToken t){
        if(!PublicOptions.Enabled("www.wikidata.org"))return new System.Collections.Generic.List<MatchItem>();
        var works=await NamedEntities(q,t,false).ConfigureAwait(false);
        var matches=works.Where(w=>EntityNames(w).Any(n=>SearchKey(n)==SearchKey(q))).Select(w=>new {w,
            role=Claims(w,"P57").Any()?"P57":Claims(w,"P50").Any()?"P50":Claims(w,"P175").Any()?"P175":null})
            .Where(x=>x.role!=null).Select(x=>new{x.w,x.role,k=x.role=="P57"?"影视":x.role=="P50"?"书籍":"音乐"}).Where(x=>kind==null||kind==x.k).Take(5).ToList();
        var people=await Partial(()=>Wd(matches.SelectMany(x=>Claims(x.w,x.role).Take(1)),t),t).ConfigureAwait(false);
        var result=new System.Collections.Generic.List<MatchItem>();
        foreach(var x in matches){
            var w=x.w;var id=Claims(w,x.role).First();var person=people.FirstOrDefault(p=>S(p,"id")==id);
            var by=person==null?null:x.k=="音乐"?EntityName(person,"en","zh-hans","zh","zh-hant"):EntityName(person,"zh-hans","zh","en");
            var types=Claims(w,"P31").ToArray();
            var form=x.k=="音乐" && types.Any(v=>v=="Q482994"||v=="Q208569")?"音乐专辑":x.k=="影视" && types.Contains("Q11424")?"电影":x.k;
            var localName=EntityName(w,"zh-hans","zh","zh-hant");
            var item=LocalItem(new Pick{Title=x.k=="音乐" && ChineseTitles.Chinese(q)?First(localName,q):First(EntityName(w,"en"),q),Local=EntityName(w,"zh-hans","zh","zh-hant"),By=by,Kind=x.k,Form=form,Year=ReleaseYears(w).OrderBy(v=>v).FirstOrDefault()});
            item.Wikidata=S(w,"id");item.Aliases=EntityNames(w).Take(75).ToArray();
            if(x.k=="书籍"){item.Key="/wd/"+item.Wikidata;var ol=RefId(w,"P648");if(Is(ol,@"^OL[1-9]\d*W$"))item.Ol=ol;}
            if(form=="音乐专辑" && Guid.TryParseExact(RefId(w,"P436"),"D",out var group))item.MusicGroup=group.ToString("D");
            if(x.k=="影视" && Is(RefId(w,"P345"),@"^tt\d{6,12}$"))item.Imdb=RefId(w,"P345");
            item.Validate(x.k);result.Add(item);
        }
        return result;
    }
 }
}
