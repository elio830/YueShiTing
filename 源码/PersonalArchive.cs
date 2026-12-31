using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Net;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using static Journal.UI;

namespace Journal
{
    sealed class BackupPlan
    {
        internal int Days, Keep=10;
        internal string Folder, Id=Guid.NewGuid().ToString("N");
        internal static string FilePath(string library)=>Path.Combine(Path.GetDirectoryName(library),"定期备份设置.txt");
        internal static BackupPlan Read(string library)
        {
            var p=new BackupPlan();var file=FilePath(library);
            if(!File.Exists(file))return p;
            var lines=File.ReadAllLines(file);
            Guid id;int days=0,keep=10;
            Data.Check(lines.Length==4 && int.TryParse(lines[0],out days) && new[]{0,1,7,30}.Contains(days) && int.TryParse(lines[1],out keep) && new[]{3,10,30}.Contains(keep) && Guid.TryParseExact(lines[2],"N",out id),"定期备份设置无效，请重新设置。");
            p.Days=days;p.Keep=keep;p.Id=lines[2];p.Folder=Encoding.UTF8.GetString(Convert.FromBase64String(lines[3]));
            return p;
        }
        internal void Save(string library)
        {
            if(Days>0)Data.Check(Data.Filled(Folder) && Path.IsPathRooted(Folder),"请选择备份位置。");
            Directory.CreateDirectory(Path.GetDirectoryName(library));
            var file=FilePath(library);var temp=file+".tmp";
            File.WriteAllLines(temp,new[]{Days.ToString(),Keep.ToString(),Id,Convert.ToBase64String(Encoding.UTF8.GetBytes(Folder??""))});
            if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
        }
        internal string[] History()=>!Data.Filled(Folder)||!Directory.Exists(Folder)?new string[0]:Directory.GetFiles(Folder,"yst-"+Id+"-*.ystbackup").Where(f=>System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f),"^yst-"+Id+@"-[0-9]{17}-[a-f0-9]{8}\.ystbackup$")).OrderByDescending(f=>Path.GetFileName(f),StringComparer.Ordinal).ToArray();
        internal bool Due(DateTime now)
        {
            if(Days==0)return false;
            var history=History();
            if(history.Length==0)return true;
            DateTime last;
            return !DateTime.TryParseExact(Path.GetFileName(history[0]).Substring(37,17),"yyyyMMddHHmmssfff",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out last)||now-last>=TimeSpan.FromDays(Days);
        }
        internal string Run(string library, Library snapshot)
        {
            Directory.CreateDirectory(Folder);
            Data.Check((File.GetAttributes(Folder)&FileAttributes.ReparsePoint)==0,"备份位置不可为链接目录。");
            var file=Path.Combine(Folder,"yst-"+Id+"-"+DateTime.Now.ToString("yyyyMMddHHmmssfff",System.Globalization.CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N").Substring(0,8)+".ystbackup");
            JournalBackup.Export(file,library,snapshot);
            JournalBackup.Verify(file);
            var read=JournalBackup.Read(file);
            Data.Check(read.Works.Count==snapshot.Works.Count,"备份验证未通过，未清理历史备份。");
            foreach(var old in History().Skip(Keep))
                if((File.GetAttributes(old)&FileAttributes.ReparsePoint)==0)File.Delete(old);
            return file;
        }
    }
    static class PersonalArchive
    {
        static string H(string s)=>WebUtility.HtmlEncode(s??"");
        internal static void Export(string destination,string library,Library snapshot)
        {
            Data.Validate(snapshot);
            var dest=Path.GetFullPath(destination);
            Data.Check(Path.GetExtension(dest).Equals(".html",StringComparison.OrdinalIgnoreCase),"导出文件请使用 .html 扩展名。");
            Data.Check(!dest.StartsWith(JournalMedia.Root(library)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),"请选择附件目录以外的位置。");
            var folder=Path.Combine(Path.GetDirectoryName(dest),"附件-"+Guid.NewGuid().ToString("N").Substring(0,8));
            Data.Check(!Directory.Exists(folder),"导出附件目录重名，请重试。");
            Directory.CreateDirectory(folder);
            try
            {
            var html=new StringBuilder("<!doctype html><html lang='zh-CN'><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'><title>我的阅视听手记</title><style>body{max-width:850px;margin:auto;padding:24px;background:#f6f5ef;color:#203a30;font:17px/1.7 system-ui}article{background:white;padding:24px;margin:20px 0;border-radius:12px}section{border-top:1px solid #ddd;margin-top:20px}p{white-space:pre-wrap;overflow-wrap:anywhere}figure{display:inline-block;margin:4px;vertical-align:top}img,video{width:150px;height:140px;object-fit:contain}figcaption{font-size:13px}small{color:#58685e}nav a{display:block}</style><h1>我的阅视听手记</h1><p>导出于 "+H(DateTime.Now.ToString("yyyy-MM-dd HH:mm"))+" · 请将本文件与配套附件文件夹一起保存。</p><nav>");
            foreach(var w in snapshot.Works)html.Append("<a href='#w").Append(w.Id).Append("'>").Append(H(w.Title)).Append("</a>");
            html.Append("</nav>");
            foreach(var file in JournalBackup.Files(snapshot))
            {
                var source=JournalMedia.Stored(library,file);
                Data.Check(JournalMedia.Verify(source,file),"附件缺失或损坏："+file.Name+"。未覆盖已有导出文件。");
                File.Copy(source,Path.Combine(folder,file.File));
                Data.Check(JournalMedia.Verify(Path.Combine(folder,file.File),file),"附件复制验证失败。");
            }
            foreach(var w in snapshot.Works)
            {
                html.Append("<article id='w").Append(w.Id).Append("'><h2>").Append(H(w.Title)).Append("</h2><small>").Append(H(w.Kind+" · "+w.Creator)).Append("</small>");
                foreach(var e in new[]{Experience.Current(w)}.Concat((w.Experiences??new List<Experience>()).AsEnumerable().Reverse()))
                {
                    html.Append("<section><p><small>");
                    if(e.Cinema) html.Append(H(CinemaVisit.Label(e.Cinema,e.ReRelease))).Append(" · ");
                    html.Append("体验时间：").Append(H(Experience.TimeLabel(e.Date))).Append(" · 记录于 ").Append(H(Experience.When(e.RecordedAt ?? e.RecordedOn))).Append("</small></p><p>我的评分：").Append(H(Data.ScoreText(e.Score))).Append("</p><h3>").Append(H(e.Impression)).Append("</h3><p>").Append(H(e.Notes)).Append("</p>");
                    foreach(var file in e.Attachments??new List<JournalAttachment>())
                    {
                        var url=Uri.EscapeDataString(Path.GetFileName(folder))+"/"+file.File;
                        html.Append("<figure>").Append(JournalMedia.Video(file.File)?"<video controls preload='metadata' src='"+url+"'></video>":"<a href='"+url+"'><img loading='lazy' src='"+url+"' alt='"+H(file.Name)+"'></a>")
                            .Append("<figcaption>").Append(" <a download href='").Append(url).Append("'>原文件</a></figcaption></figure>");
                    }
                    var note=JournalMedia.Caption(e.Attachments);
                    if(Data.Filled(note))html.Append("<p>").Append(H(note)).Append("</p>");
                    html.Append("</section>");
                }
                html.Append("</article>");
            }
            html.Append("</html>");
            var temp=Path.Combine(Path.GetDirectoryName(dest),Guid.NewGuid().ToString("N")+".tmp");
            try{File.WriteAllText(temp,html.ToString(),new UTF8Encoding(false));if(File.Exists(dest))File.Replace(temp,dest,null);else File.Move(temp,dest);}
            finally{if(File.Exists(temp))File.Delete(temp);}
            }
            catch
            {
                // This unique folder was created by this export; retain any unrelated file added meanwhile.
                try
                {
                    if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)==0)
                    {
                        foreach(var x in JournalBackup.Files(snapshot)){var file=Path.Combine(folder,x.File);if(File.Exists(file) && (File.GetAttributes(file)&FileAttributes.ReparsePoint)==0)File.Delete(file);}
                        if(!Directory.EnumerateFileSystemEntries(folder).Any())Directory.Delete(folder);
                    }
                }catch{}
                throw;
            }
        }
    }
    partial class Desk
    {
        readonly DispatcherTimer scheduledBackupTimer=new DispatcherTimer{Interval=TimeSpan.FromMinutes(2)};
        bool scheduledBackupBusy;
        DateTime backupRetry;
        void StartScheduledBackup()
        {
            scheduledBackupTimer.Tick+=(s,e)=>CheckScheduledBackup();scheduledBackupTimer.Start();CheckScheduledBackup();
        }
        async void CheckScheduledBackup()
        {
            if(scheduledBackupBusy||coverStop.IsCancellationRequested||DateTime.Now<backupRetry)return;
            scheduledBackupBusy=true;
            try
            {
                var plan=BackupPlan.Read(path);if(plan.Days==0 || !await Task.Run(()=>plan.Due(DateTime.Now)) || coverStop.IsCancellationRequested)return;
                var snapshot=Data.Copy(lib);await Task.Run(()=>plan.Run(path,snapshot));
                if(!coverStop.IsCancellationRequested)Notify("定期备份已完成");
            }
            catch(Exception ex){backupRetry=DateTime.Now.AddMinutes(30);if(!coverStop.IsCancellationRequested)Notify("定期备份未完成 · "+ex.Message);}
            finally{scheduledBackupBusy=false;}
        }
        FrameworkElement BackupExtras(Window owner,FrameworkElement body,TextBlock busy)
        {
            var status=T("",12,Muted);
            Action show=()=>{try{var p=BackupPlan.Read(path);status.Text=p.Days==0?"定期备份：未启用":"软件打开时每 "+p.Days+" 天备份，保留 "+p.Keep+" 份。位置："+p.Folder;}catch(Exception ex){status.Text=ex.Message;}};
            var settings=Small("设置定期备份…",()=>
            {
                if(scheduledBackupBusy){MessageBox.Show(owner,"备份正在进行，请稍候。","阅视听");return;}
                BackupPlan plan;try{plan=BackupPlan.Read(path);}catch{plan=new BackupPlan();}
                var interval=Combo(new[]{"关闭","每天","每周","每30天"});interval.SelectedIndex=Array.IndexOf(new[]{0,1,7,30},plan.Days);
                var keep=Combo(new[]{"3份","10份","30份"});keep.SelectedIndex=Array.IndexOf(new[]{3,10,30},plan.Keep);
                var location=Box(plan.Folder);
                var pick=Small("选择备份位置…",()=>{var fd=new SaveFileDialog{Title="选择备份目录，文件名无需修改",FileName="备份位置",CheckPathExists=true};if(fd.ShowDialog(owner)==true)location.Text=Path.GetDirectoryName(fd.FileName);});
                var ed=new Editor(owner,"定期备份","软件打开期间按周期检查；关闭期间错过的备份下次打开补做。只清理本设置创建、超过保留份数的备份。",()=>
                {
                    plan.Days=new[]{0,1,7,30}[interval.SelectedIndex];plan.Keep=new[]{3,10,30}[keep.SelectedIndex];plan.Folder=location.Text.Trim();plan.Save(path);backupRetry=DateTime.MinValue;show();CheckScheduledBackup();
                },500);
                ed.Fields.Children.Add(Field("备份周期",interval));ed.Fields.Children.Add(Field("保留份数",keep));ed.Fields.Children.Add(Field("备份文件夹（建议其他磁盘）",location));ed.Fields.Children.Add(pick);ed.ShowDialog();
            });
            var export=Small("导出个人手记 HTML＋原附件…",null);

            export.Click+=async(s,e)=>
            {
                var fd=new SaveFileDialog{FileName="我的阅视听手记.html",DefaultExt=".html",Filter="可独立阅读的网页|*.html"};if(fd.ShowDialog(owner)!=true)return;
                body.IsEnabled=false;
                busy.Text="正在导出手记与原始附件…";
                try{var snapshot=Data.Copy(lib);await Task.Run(()=>PersonalArchive.Export(fd.FileName,path,snapshot));busy.Text="手记导出完成。";MessageBox.Show(owner,"已导出。请把 HTML 和同目录配套的附件文件夹一起保存或搬迁。","导出完成");}
                catch(Exception ex){busy.Text="手记导出未完成。";Warn(owner,ex);}finally{body.IsEnabled=true;}
            };
            var history=Small("查看历史备份…",()=>
            {
                try
                {
                    var plan=BackupPlan.Read(path);var files=plan.History();
                    Data.Check(files.Length>0,"还没有定期备份。启用后会自动生成，也可以从备份恢复中选择手动导出的备份。");
                    var choice=new ComboBox{ItemsSource=files,SelectedIndex=0};
                    var state=T("请选择一份历史备份。恢复会替换当前库，建议先导出当前资料。",12,Muted);
                    var win=new Window{Owner=owner,Title="历史备份",Width=630,Height=300,WindowStartupLocation=WindowStartupLocation.CenterOwner,Style=(Style)Application.Current.FindResource(typeof(Window))};
                    var restore=Small("恢复所选备份",null);bool running=false;
                    restore.Click+=async(a,b)=>
                    {
                        if(running)return;
                        try
                        {
                            running=true;choice.IsEnabled=restore.IsEnabled=false;state.Text="正在检查备份…";
                            var file=(string)choice.SelectedItem;
                            var next=await Task.Run(()=>JournalBackup.Read(file));
                            if(!Confirm(win,"恢复这份备份的 "+next.Works.Count+" 部作品？将替换当前的 "+lib.Works.Count+" 部作品及其手记。"))
                            { state.Text="已取消恢复，当前作品库未变。"; return; }
                            state.Text="正在恢复并校验原附件…";
                            await Task.Run(()=>JournalBackup.Install(file,path,next));RestoreLibrary(next);
                            running=false;win.Close();owner.Close();
                        }
                        catch(Exception ex){state.Text="恢复未完成，原作品库保留。";Warn(win,ex);}
                        finally{running=false;choice.IsEnabled=restore.IsEnabled=true;}
                    };
                    win.Closing+=(a,b)=>{if(running)b.Cancel=true;};
                    win.Content=Gap(V(T("本设置保留的历史备份",20,Ink,true),choice,state,restore),20,20,20,20);win.ShowDialog();
                }
                catch(Exception ex){Warn(owner,ex);}
            });
            show();return Gap(V(status,Gap(settings,0,8),Gap(history,0,6),Gap(export,0,6)),0,12);
        }
    }
}
