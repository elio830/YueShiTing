using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using static Journal.UI;

namespace Journal
{
    partial class Desk
    {
        FrameworkElement TrashPanel(Window win)
        {
            var root=new DockPanel();
            var list=new OrganizerList();
            var state=T("仅本机当前 Windows 账户可恢复。回收记录不进备份或分享，不自动清空。原附件仍在资料夹。",12,Muted);
            DockTop(root,Gap(state,0,1,0,7));
            root.Children.Add(list);
            var trash=new LocalTrash(path);
            int version=0;
            var working=false;

            async void Restore(string ticket)
            {
                if(working)return;
                working=true;
                list.IsEnabled=false;
                int turn=version;
                try
                {
                    state.Text="正在核对手记和附件…";
                    await System.Windows.Threading.Dispatcher.Yield();
                    var record=await Task.Run(()=>trash.Read(ticket));
                    if(!root.IsLoaded || turn!=version)return;
                    var missing=await Task.Run(()=>record.MissingFiles(path));
                    if(!root.IsLoaded || turn!=version)return;
                    if(missing.Count>0)
                    {
                        if(!Confirm(win,"有 "+missing.Count+" 个附件缺失或损坏。要先恢复文字、评分和可用附件吗？\n原回收记录会保留。"))
                        {state.Text="已取消恢复。";return;}
                        record.SkipMissing(missing);
                    }
                    if(!root.IsLoaded || turn!=version)return;
                    var next=record.Restored(lib,out int skipped);
                    SaveLibrary(next);
                    string note=skipped>0?" · "+skipped+" 个已更改的选集或九宫格保持现状":"";
                    if(missing.Count==0)
                    {
                        try { trash.Discard(ticket); }
                        catch(Exception) { note+=" · 回收副本未能清除"; }
                    }
                    else note+=" · 缺失附件的原始引用仍保留在回收记录中";
                    state.Text="已恢复《"+record.Work.Title+"》"+note;
                    ShowHome();
                    list.Redraw();
                }
                catch(Exception ex)
                {
                    if(root.IsLoaded){state.Text="未能恢复，原回收记录已保留。";Warn(win,ex);}
                }
                finally {list.IsEnabled=true;working=false;}
            }

            void Clear(string ticket,string title)
            {
                if(working || !Confirm(win,"从最近删除中永久移除《"+title+"》的回收记录？\n此操作不可撤销，不影响作品库、已有备份和附件原文件。"))return;
                try
                {
                    trash.Discard(ticket);
                    state.Text="已清除该回收记录。";
                    list.Redraw();
                }
                catch(Exception ex){Warn(win,ex);}
            }

            async void Draw()
            {
                int turn=++version;
                try
                {
                    await System.Windows.Threading.Dispatcher.Yield();
                    var rows=await Task.Run(()=>trash.Items().ToList());
                    if(turn!=version || !root.IsLoaded)return;
                    var displayed=list.Show(rows,"最近删除里没有作品。",rows.Count==0?null:
                        "回收记录共 "+(rows.Sum(x=>x.Bytes)/1024d).ToString("N1")+" KB").ToList();
                    foreach(var entry in displayed)
                    {
                        RemovedWork data=null;
                        try { data=await Task.Run(()=>trash.Read(entry.Id)); }
                        catch(Exception) { /* One unreadable receipt must not hide the rest. */ }
                        if(turn!=version || !root.IsLoaded)return;
                        var w=data?.Work;
                        if(w==null)
                        {
                            list.Rows.Children.Add(Gap(Card(T(entry.Removed.ToString("yyyy-MM-dd HH:mm")+" · 无法读取该条回收记录，请核对 Windows 账户或备份。",12,Rust)),0,0,0,7));
                            continue;
                        }
                        bool exists=lib.Works.Any(x=>string.Equals(x.Id,w.Id,StringComparison.OrdinalIgnoreCase));
                        var restore=Small(exists?"已在库中":"恢复",()=>Restore(entry.Id));
                        restore.IsEnabled=!exists;
                        var clear=Small("清除",()=>Clear(entry.Id,w.Title));
                        clear.ToolTip="永久清除这条回收记录";
                        var info=OrganizerList.Info(w.Title,EntryLine(w),entry.Removed.ToString("yyyy-MM-dd HH:mm")+
                            " 移除  ·  "+((w.Experiences?.Count??0)+1)+" 次体验  ·  "+Experience.AllMedia(w).Count()+" 个附件",Muted);
                        list.AddRow(info,H(restore,Gap(clear,7)));
                    }
                }
                catch(Exception ex){if(turn==version && root.IsLoaded)state.Text="未能读取最近删除 · "+ex.Message;}
            }
            list.Redraw=Draw;
            root.Loaded+=(s,e)=>Draw();
            root.Unloaded+=(s,e)=>++version;
            return root;
        }
    }
}
