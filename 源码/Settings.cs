using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using static Journal.UI;
namespace Journal {
 static class PublicOptions {
    internal const string Version="1.29.0-preview.24";
    internal static string Root=AppDomain.CurrentDomain.BaseDirectory;
    static string FileName=>Path.Combine(Root,"阅视听设置.txt");
    static volatile string[] values=Array.Empty<string>();
    internal static bool Has(string key)=>values.Contains(key);
    internal static bool Offline=>Has("offline");
    internal static bool Enabled(string host)=>!Offline && !Has(host) && !(host=="lain.bgm.tv" && Has("api.bgm.tv")) && !(host=="query.wikidata.org"&&Has("www.wikidata.org"));
    internal static string Folder=>values.FirstOrDefault(x=>x.StartsWith("dir="))?.Substring(4)??Path.Combine(Root,"我的资料");
    internal static void Load(){values=File.Exists(FileName)?File.ReadAllLines(FileName):Array.Empty<string>();}
    internal static void Save(IEnumerable<string> flags){
        var temp=Data.PendingFile(FileName);var lines=flags.ToArray();
        try{File.WriteAllLines(temp,lines,Encoding.UTF8);if(File.Exists(FileName))File.Replace(temp,FileName,null);else File.Move(temp,FileName);values=lines;SourceTraffic.Clear();}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal static string Protect(string path,Library lib,string why){
        var dir=Path.Combine(Path.GetDirectoryName(path),"安全备份");Directory.CreateDirectory(dir);
        var file=Path.Combine(dir,why+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,5)+".ystbackup");
        JournalBackup.Export(file,path,lib);return file;
    }
    internal static void GuardVersion(string path,Library lib){
        if(!File.Exists(path))return;
        string marker=Path.Combine(Path.GetDirectoryName(path),"上次启动版本.txt");
        if(File.Exists(marker)&&File.ReadAllText(marker)==Version)return;
        Protect(path,lib,"升级前");File.WriteAllText(marker,Version);
    }
 }
 partial class Desk {
    void FolderOpen(string folder){try{Directory.CreateDirectory(folder);System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder){UseShellExecute=true});}catch(Exception ex){Warn(this,ex);}}
    Window PublicDialog(string title,int height){return new Window{Title=title+" · 阅视听",Owner=this,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=595,Height=Math.Min(SystemParameters.WorkArea.Height-30,height),Background=B(Paper)};}
    internal static Expander ConnectionSummary()
    {
        var lines=V();
        var panel=new Expander { Header="查看本次连接情况", Content=lines };
        panel.Expanded+=(sender,args)=>
        {
            lines.Children.Clear();
            void Row(string site,string host)
            {
                var entry=Columns("142","*");
                At(entry,T(site,12,Ink,true),0);
                string result=SourceTraffic.LastResult(host);
                At(entry,T(result,12,SourceTraffic.Notice(host)!=null && PublicOptions.Enabled(host) ? Rust : Muted),1);
                lines.Children.Add(Gap(entry,4,3,4,3));
            }
            lines.Children.Add(Gap(T("只读本次运行的最近状态，不会联网测速。收到响应后，仍要核对作品和评分。",12,Muted),4,4,4,7));
            Row("NeoDB","neodb.social");
            Row("Bangumi","api.bgm.tv");
            Row("Wikidata","www.wikidata.org");
            Row("Wikidata作品关系","query.wikidata.org");
            Row("Open Library","openlibrary.org");
            Row("图书封面","covers.openlibrary.org");
            Row("MusicBrainz","musicbrainz.org");
            lines.Children.Add(Gap(T("重新展开可更新显示。更改来源开关后，请先保存设置。",11,Muted),4,5));
        };
        return panel;
    }
    internal Window OptionsWindow(){
        var w=PublicDialog("资料来源与关于",730);var panel=V(T("阅视听",25,Ink,true),T("v"+PublicOptions.Version+"   ·   晃膀子的loafer   ·   Windows",13,Muted));
        panel.Children.Add(Gap(T("联系作者 · loafer21@163.com",14,Ink,true),0,8));panel.Children.Add(Gap(Btn("AI 协作中心",()=>{w.Close();AssistWindow().ShowDialog();}),0,12));
        var flags=new Dictionary<string,CheckBox>();
        void Option(string key,string label,bool inverse=false){var b=new CheckBox{Content=label,IsChecked=inverse?!PublicOptions.Has(key):PublicOptions.Has(key),Tag=inverse};flags[key]=b;panel.Children.Add(Gap(b,0,5));}
        panel.Children.Add(Gap(T("联网与隐私",17,Ink,true),0,18,0,4));Option("offline","完全离线（停止新请求、原站跳转与更新查询）");
        Option("www.wikidata.org","Wikidata · 作品、别名与创作者",true);Option("openlibrary.org","Open Library · 书目、出版版本与作品综合分",true);Option("covers.openlibrary.org","Open Library Covers · 书籍封面",true);Option("musicbrainz.org","MusicBrainz · 专辑目录与社区分",true);
        Option("neodb.social","NeoDB API · 书影音条目、同版信息、封面及社区评分",true);
        Option("api.bgm.tv","Bangumi API · 作品检索、封面与评分",true);
        panel.Children.Add(T(Assets.Loaded?"已载入本地配套目录，排名以本地快照为准。":"可在发现页查看原榜入口，或导入自己的榜单。",12,Muted));
        panel.Children.Add(T("查询可能发送题名、创作者、年份或作品编号。离线优先于各来源设置。已发出的请求无法收回。手机传入需另行开启，使用局域网明文传输。",12,Muted));
        foreach(var status in SourceTraffic.ActiveNotices())
            panel.Children.Add(Gap(T(status,12,Rust),0,5));
        panel.Children.Add(Gap(ConnectionSummary(),0,7));
        panel.Children.Add(Gap(T("更新与资料",17,Ink,true),0,15));Option("stable","只检查正式版");Option("startup","启动时查询 GitHub，有新版本时提醒");
        var folder=Box(PublicOptions.Folder);folder.ToolTip="留空使用程序旁的“我的资料”";
        panel.Children.Add(T("资料文件夹 · 修改后重启生效，不自动搬移文件",13,Ink,true));panel.Children.Add(folder);
        panel.Children.Add(Wrap(Small("打开当前资料夹",()=>FolderOpen(Path.GetDirectoryName(path))),Small("打开缓存目录",()=>FolderOpen(Catalog.CacheDir)),Small("隔离旧缓存",()=>{
            try{var dir=Catalog.CacheDir;if(!Directory.Exists(dir)){MessageBox.Show(w,"没有缓存目录。");return;}
            if(!Confirm(w,"将资料缓存改名并保留在原处。重启后使用新缓存，确认无误再自行删除旧目录。继续？"))return;
            var dest=dir+"-旧-"+DateTime.Now.ToString("yyyyMMddHHmmss");Directory.Move(dir,dest);MessageBox.Show(w,"旧缓存已移至 "+dest+"。请重启程序。");}catch(Exception ex){Warn(w,ex);}})));
        panel.Children.Add(Wrap(Small("检查更新",()=>{w.Close();CheckRelease();}),Small("使用说明",()=>OpenDoc("使用说明.txt")),Small("隐私说明",()=>OpenDoc("PRIVACY.md")),Small("反馈问题 ↗",()=>Browse(w,"https://github.com/elio830/YueShiTing/issues/new/choose"))));
        panel.Children.Add(Gap(Btn("保存设置",()=>{try{
            var list=flags.Where(x=>(x.Value.IsChecked==true)!=(bool)x.Value.Tag).Select(x=>x.Key).ToList();var dir=folder.Text.Trim();
            if(dir!=""){
                Data.Check(System.Text.RegularExpressions.Regex.IsMatch(dir,@"^[a-zA-Z]:[\\/]"),"请填写本地绝对路径，例如 D:\\手记。");dir=Path.GetFullPath(dir);
                Data.Check(!dir.StartsWith(Catalog.CacheDir,StringComparison.OrdinalIgnoreCase)&&!File.Exists(dir),"请选择缓存以外的资料文件夹。");
                if(!string.Equals(dir,PublicOptions.Folder,StringComparison.OrdinalIgnoreCase)){
                    Data.Check(Directory.Exists(dir),"请先创建目标目录，避免误填路径。");
                    if(!Confirm(w,"重启后打开该目录的作品库。程序不会复制或合并记录，请先导出完整备份。继续？"))return;
                }
                if(dir!=Path.Combine(PublicOptions.Root,"我的资料"))list.Add("dir="+dir);
            }
            PublicOptions.Save(list);w.Close();Notify("设置已保存。重启后切换资料目录。");
        }catch(Exception ex){Warn(w,ex);}},true),0,9));w.Content=Scroll(Gap(panel,23));return w;
    }
    void OriginalSites(){var w=PublicDialog("原榜单出处",620);var p=V(T("原榜单出处",22,Ink,true),T("打开原站查看。原站当前排名可能与历史快照不同。",13,Muted));
        void Link(string name,string url)=>p.Children.Add(Gap(Small(name+" ↗",()=>Browse(w,url)),0,4));
        Link("影史最佳电影 · 影评人票选","https://www.bfi.org.uk/sight-and-sound/greatest-films-all-time");
        Link("IMDb Top 250 · 全球影迷评分","https://www.imdb.com/chart/top/");
        Link("豆瓣电影 Top 250","https://movie.douban.com/top250");
        Link("豆瓣读书 Top 250","https://book.douban.com/top250");
        Link("滚石 · 史上最伟大的 500 张专辑","https://www.rollingstone.com/music/music-lists/best-albums-of-all-time-1062063/");
        Link("滚石 · 史上最伟大的 500 首歌曲","https://www.rollingstone.com/music/music-lists/best-songs-of-all-time-1224767/");
        Link("RYM 史上最佳专辑 · 前 500","https://rateyourmusic.com/charts/top/album/all-time/");
        Link("RYM 史上最佳单曲 · 前 100","https://rateyourmusic.com/charts/top/single/all-time/");
        Link("AFI 影史百佳电影 · 2007 修订版","https://www.afi.com/afis-100-years-100-movies-10th-anniversary-edition/");
        Link("现代图书馆百佳小说","https://sites.prh.com/modern-library-top-100");
        Link("现代图书馆百佳非虚构作品","https://sites.prh.com/modern-library-top-100");
        Link("世界图书馆百部经典","https://www.bokklubben.no/side.do?dokId=636734");
        Link("NME 史上最伟大的 500 张专辑","https://www.nme.com/photos/the-500-greatest-albums-of-all-time-100-1-1426116");
        Link("Pitchfork · 1980年代最佳200张专辑","https://pitchfork.com/features/lists-and-guides/the-200-best-albums-of-the-1980s/");
        Link("Pitchfork · 1990年代最佳150张专辑","https://pitchfork.com/features/lists-and-guides/the-best-albums-of-the-1990s/");
        Link("Pitchfork · 2000年代最佳200张专辑","https://pitchfork.com/features/lists-and-guides/7710-the-top-200-albums-of-the-2000s-20-1/");
        Link("Pitchfork · 2010年代最佳200张专辑","https://pitchfork.com/features/lists-and-guides/the-200-best-albums-of-the-2010s/");
        Link("Pitchfork · 过去25年最佳200张专辑（读者榜）","https://pitchfork.com/features/lists-and-guides/peoples-list-25th-anniversary/");
        Link("Pitchfork · 史上最佳100张独立摇滚专辑","https://pitchfork.com/story/the-100-best-indie-rock-albums-of-all-time/");
        w.Content=Scroll(Gap(p,22));w.ShowDialog();}
    void OpenDoc(string name){try{var file=Path.Combine(name.StartsWith("扩展")?PublicOptions.Root:Materials,name);Data.Check(File.Exists(file),"请从完整发行包中打开说明。");System.Diagnostics.Process.Start("notepad.exe","\""+file+"\"");}catch(Exception ex){Warn(this,ex);}}
    internal static string ListText(string title,string category,string lines){
        Data.Check(Data.Filled(title)&&!title.Any(char.IsControl),"请填写榜单标题。");
        var rows=lines.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Where(Data.Filled).Select(line=>{
            var cols=line.Split('|').Select(x=>x.Trim()).ToArray();Data.Check(cols.Length<=3&&!line.Contains('\t')&&Data.Filled(cols[0]),"每行请按 作品名 | 主创 | 年份 填写。");
            return string.Join("\t",cols[0],"",cols.ElementAtOrDefault(1)??"",cols.ElementAtOrDefault(2)??"","","");}).ToArray();
        Data.Check(rows.Length>0,"至少填写一部作品。");
        return string.Join("\t","阅视听榜单",title.Trim(),"自建选集",category,category,Data.Today,"https://github.com/elio830/YueShiTing#personal")+"\n"+string.Join("\n",rows);
    }
    internal Window ListWindow(Selection current=null){
        var w=PublicDialog("我的选集",565);var title=Box(current?.Name??"");var kind=Combo(Data.Kinds,current?.Kind);title.IsEnabled=kind.IsEnabled=current==null;
        var items=Box(current==null?"":string.Join(Environment.NewLine,current.Rows.Select(r=>r.Value.Title+" | "+r.Value.By+" | "+r.Value.Year)),238);items.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        var panel=V(T(current==null?"新建选集":"编辑选集",23,Ink,true),Gap(T("选集名称",13),0,10),title,Gap(kind,0,8),T("每行一部，按行排列。主创和年份可省略。",13),T("例：千与千寻 | 宫崎骏 | 2001",12,Muted),Gap(items,0,8));
        panel.Children.Add(Btn("保存选集",()=>{
            var tmp=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".tsv");
            try{File.WriteAllText(tmp,ListText(title.Text,Val(kind),items.Text),Encoding.UTF8);var set=Shelves.ReadImported(tmp);
                if(Shelves.All.Any(s=>s.Id==set.Id)&&!Confirm(w,"更新同名选集并保留收藏？已记录的作品不会更改。"))return;
                Shelves.InstallImported(path,tmp,set);w.Close();Discovery();Notify("选集已保存");
            }catch(Exception ex){Warn(w,ex);}finally{if(File.Exists(tmp))File.Delete(tmp);}
        },true));w.Content=Scroll(Gap(panel,22));return w;
    }
 }
}
