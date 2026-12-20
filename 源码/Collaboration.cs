using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using static Journal.UI;
namespace Journal {
 static partial class Shelves {
    internal static string ImportedRank(string[] v, int line, Pick pick){
        if(v.Length==6)return line.ToString(CultureInfo.InvariantCulture);
        string rank=v[6];
        Data.Check(rank==""||Regex.IsMatch(rank,@"^=?[1-9][0-9]{0,6}$")||new[]{"获奖","决选","提名"}.Contains(rank),"第 "+(line+1)+" 行名次无效，请用 1、=2 或留空。");
        if(v.Length==10 && v.Skip(7).Any(Data.Filled)){
            decimal value,scale;
            Data.Check(decimal.TryParse(v[7],NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out value) && value>=0,"第 "+(line+1)+" 行历史评分无效。");
            Data.Check(decimal.TryParse(v[8],NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out scale)&&scale>0&&scale<=100&&value<=scale,"第 "+(line+1)+" 行评分超出量表。");
            Data.Check(Data.Link(v[9]),"第 "+(line+1)+" 行请填写历史评分的来源网址。");
            pick.ImportedScore="榜单快照 "+v[7]+" / "+v[8];pick.ImportedSource=v[9];
        }
        return rank;
    }
    internal static bool CanEdit(Selection s)=>Imported.Contains(s)&&s.Site=="自建选集"&&s.Url=="https://github.com/elio830/YueShiTing#personal"&&s.Kind==s.Form&&
        s.Rows.Select((r,i)=>r.Key==(i+1).ToString()&&!Data.Filled(r.Value.ImportedScore)&&!Data.Filled(r.Value.Local)&&!Data.Filled(r.Value.Imdb)&&!Data.Filled(r.Value.Url)&&!r.Value.Title.Contains("|")&&!r.Value.By.Contains("|")).All(x=>x);
    static string History(string dir,string id){
        var archive=Directory.CreateDirectory(Path.Combine(dir,"历史版本"));
        return Path.Combine(archive.FullName,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+id.Substring(7,8)+"-"+Guid.NewGuid().ToString("N").Substring(0,8)+".tsv");
    }
    internal static string HistoryDir(string library)=>Path.Combine(ImportDirectory(library),"历史版本");
    internal static string CheckedFile(string library,Selection s){
        Data.Check(Imported.Contains(s)&&Regex.IsMatch(s.Id,@"^import-[A-F0-9]{64}$"),"只能管理自行导入的清单。");
        var file=Path.Combine(ImportDirectory(library),s.Id+".tsv");
        Data.Check(ReadImported(file).ImportedDigest==s.ImportedDigest,"榜单已被外部修改，请重新启动再操作。");return file;
    }
    internal static void Archive(string library,Selection s){
        var file=CheckedFile(library,s);File.Move(file,History(ImportDirectory(library),s.Id));
        imported=imported.Where(x=>x.Id!=s.Id).ToArray();
    }
 }
 static class PersonalLinks {
    internal static string FileName=>Path.Combine(PublicOptions.Root,"扩展","搜索入口.tsv");
    internal static List<string[]> Parse(string text){
        var list=new List<string[]>();int n=0;
        foreach(var line in text.Split('\n')){
            n++;if(string.IsNullOrWhiteSpace(line)||line.StartsWith("#"))continue;
            var v=line.TrimEnd('\r').Split('\t');string msg="搜索入口第 "+n+" 行无效。请检查类别、名称和 HTTPS 搜索网址。";
            Data.Check(list.Count<20&&v.Length==3&&Data.Kinds.Contains(v[0])&&Data.Filled(v[1])&&v[1].Length<=24&&!v[1].Any(char.IsControl)&&v[2].Length<=1500,msg);
            Uri u;var url=v[2].Replace("{作品}","title");
            Data.Check(v[2].Split(new[]{"{作品}"},StringSplitOptions.None).Length==2&&v[2].IndexOf('?')>0&&v[2].IndexOf("{作品}",StringComparison.Ordinal)>v[2].IndexOf('?')&&!url.Any(char.IsWhiteSpace)&&!url.Contains("\\")&&Uri.TryCreate(url,UriKind.Absolute,out u)&&u.Scheme=="https"&&u.UserInfo==""&&u.IsDefaultPort&&u.Fragment==""&&u.HostNameType==UriHostNameType.Dns&&!u.IsLoopback&&u.Host.Contains("."),msg);
            list.Add(v);
        }
        return list;
    }
    internal static string Expand(string template,string title)=>template.Replace("{作品}",Uri.EscapeDataString(title??""));
    internal static List<string[]> Read(){var f=FileName;if(!File.Exists(f))return new List<string[]>();Data.Check(new FileInfo(f).Length<=65536,"搜索入口文件不能超过 64 KiB。");return Parse(File.ReadAllText(f,new UTF8Encoding(false,true)));}
 }
 partial class Desk {
    static string SystemBuild(){
        try{var b=Convert.ToString(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion","CurrentBuildNumber",null));if(Regex.IsMatch(b,@"^[0-9]{4,6}$"))return b;}catch{}
        return "未知";
    }
    internal static string Diagnostic(){
        return string.Join(Environment.NewLine,new[]{"阅视听 · "+PublicOptions.Version,"Windows 内部版本 "+SystemBuild()+"  ·  "+(Environment.Is64BitProcess?"64 位":"32 位"),"离线模式 "+(PublicOptions.Offline?"开":"关"),"原站阅读器组件 "+(File.Exists(Path.Combine(PublicOptions.Root,"组件","原站阅读器","Yst.Reader.dll"))?"存在":"未找到"),"本地配套选集 "+Shelves.Builtin.Count()+" 组","已开启目录 "+string.Join("、",new[]{"www.wikidata.org","openlibrary.org","covers.openlibrary.org","musicbrainz.org","neodb.social","api.bgm.tv"}.Where(PublicOptions.Enabled)),"","请用虚构作品补充以下信息，去掉姓名、路径和私人内容。","操作步骤：","预期结果：","实际结果：","是否可重复："});
    }
    internal static string Materials=>Directory.Exists(Path.Combine(PublicOptions.Root,"协作资料"))?Path.Combine(PublicOptions.Root,"协作资料"):PublicOptions.Root;
    internal Window AssistWindow(){
        var w=PublicDialog("AI 协作中心",705);
        var p=V(T("AI 协作中心",23,Ink,true),Gap(T("可提供公开源码、随包资料或核对过的报告。这里不连接 AI 服务，也不会自动上传任何文件。",13,Muted),0,9));
        void Copy(string text){try{Clipboard.SetText(text);MessageBox.Show(w,"已复制。请核对内容后再发送。");}catch(Exception ex){Warn(w,ex);}}
        void Save(string source,string name){try{var dlg=new SaveFileDialog{FileName=name,Filter="ZIP 文件|*.zip"};if(dlg.ShowDialog(w)==true){Data.Check(!File.Exists(dlg.FileName),"请选择新文件名，保留已有资料包。");File.Copy(source,dlg.FileName,false);}}catch(Exception ex){Warn(w,ex);}}
        p.Children.Add(Wrap(Small("阅读协作指南",()=>OpenDoc(@"docs\AI协作指南.md")),Small("另存给 AI 的资料包",()=>Save(Path.Combine(Materials,"给AI的资料.zip"),"给AI的资料.zip"))));
        p.Children.Add(Gap(T("用 AI 改进软件 · MIT 开源",16,Ink,true),0,16));
        p.Children.Add(T("下载对应版本的源码，在独立副本中修改。请勿提供用过的软件目录或私人手记。",13,Muted));
        p.Children.Add(Wrap(Small("获取本版源码 ↗",()=>Browse(w,"https://github.com/elio830/YueShiTing/tree/v"+PublicOptions.Version)),Small("复制开发要求",()=>Copy("请先阅读 AGENTS.md 和 BUILD.md，在独立副本中修改阅视听。我要改进的是【填写需求】。请保留原有功能和数据兼容性，用虚构数据复现并增加回归测试，编译后告诉我如何试用和回退。不要读取真实手记、绕过来源限制或替我发布。"))));
        p.Children.Add(Gap(T("制作自己的榜单",16,Ink,true),0,16));
        p.Children.Add(Wrap(Small("复制整理要求",()=>Copy("请按阅视听 AI 协作指南把我提供的清单转成 UTF-8 TSV，保留原顺序、并列、跳号和可核实的评分来源。缺失信息先问我，禁止补造。另存新文件并核对列数。")),Small("新建选集",()=>{w.Close();ListWindow().ShowDialog();}),Small("导入榜单",()=>{w.Close();ImportChart();})));
        p.Children.Add(Gap(T("自定义原站搜索",16,Ink,true),0,16));
        p.Children.Add(T("可请 AI 修改搜索网址模板。仅当你确认打开时，作品名才会交给浏览器。",12,Muted));
        p.Children.Add(Wrap(Small("编辑搜索入口",()=>{try{var file=PersonalLinks.FileName;Directory.CreateDirectory(Path.GetDirectoryName(file));if(!File.Exists(file))File.WriteAllText(file,"# 类别、名称、网址用制表符分隔。去掉示例行首的 # 后保存。\r\n#书籍\t书目查找\thttps://openlibrary.org/search?q={作品}\r\n",Encoding.UTF8);OpenDoc(@"扩展\搜索入口.tsv");}catch(Exception ex){Warn(w,ex);}}),Small("检查格式",()=>{try{MessageBox.Show(w,"有效入口 "+PersonalLinks.Read().Count+" 个。下次打开作品资料时生效。");}catch(Exception ex){Warn(w,ex);}})));
        p.Children.Add(Gap(T("脱敏故障报告",16,Ink,true),0,16));
        var report=Box(Diagnostic(),164);report.IsReadOnly=true;report.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;p.Children.Add(report);
        p.Children.Add(Wrap(Small("复制报告",()=>Copy(report.Text)),Small("导出报告…",()=>{try{var dlg=new SaveFileDialog{FileName="阅视听-故障报告.txt",Filter="文本文件|*.txt"};if(dlg.ShowDialog(w)==true)File.WriteAllText(dlg.FileName,report.Text,Encoding.UTF8);}catch(Exception ex){Warn(w,ex);}})));
        w.Content=Scroll(Gap(p,22));return w;
    }
    void ManageChart(Selection s){
        var w=PublicDialog("管理个人榜单",420);var p=V(T(s.Name,20,Ink,true),T(s.Site+" · "+s.Rows.Count+" 项",13,Muted));
        p.Children.Add(Gap(T("更新或移出前会保留原文件。要恢复时，从历史版本中重新导入所需的 TSV。不会改动手记。",13,Muted),0,13));
        p.Children.Add(Wrap(Small("导出原文件…",()=>{try{var fd=new SaveFileDialog{FileName="个人榜单.tsv",Filter="榜单 TSV|*.tsv"};if(fd.ShowDialog(w)==true)File.Copy(Shelves.CheckedFile(path,s),fd.FileName,false);}catch(Exception ex){Warn(w,ex);}}),Small("更新或恢复…",()=>{w.Close();ImportChart();}),Small("历史版本",()=>FolderOpen(Shelves.HistoryDir(path)))));
        p.Children.Add(Small("移出并保留副本",()=>{try{if(!Confirm(w,"从发现页移出这份清单并保留历史副本？"))return;Shelves.Archive(path,s);compare.Remove(s.Id);w.Close();Discovery();}catch(Exception ex){Warn(w,ex);}}));
        w.Content=Scroll(Gap(p,22));w.ShowDialog();
    }
 }
}
