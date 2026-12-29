using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using static Journal.UI;

namespace Journal
{
    partial class Desk
    {
        FrameworkElement CarePanel(Window win,Action<string> open)
        {
            var root=new DockPanel();
            var view=Name(Combo(LibraryIssue.Views),"整理项目");
            var medium=Name(Combo(new[]{"全部类别","书籍","影视","音乐"}),"整理类别");
            var query=Name(Box(""),"在待整理作品中搜索");
            query.ToolTip="按标题或创作者筛选，仅在本机查找。";
            query.MaxLength=160;
            var controls=Columns("Auto","Auto","*","Auto");
            At(controls,Gap(view,0,0,7),0);
            At(controls,Gap(medium,0,0,7),1);
            At(controls,DirectoryInput(query,"筛选标题或创作者"),2);
            var refresh=Btn("重新检查",null);
            At(controls,Gap(refresh,7),3);
            var caption=T("仅检查本机记录。补查会联网查询已有来源，疑似重复由你逐条核对。",12,Muted);
            var button=Small("补查筛选结果",null);
            var queue=Small("暂停补查",null);
            var state=T("",12,GreenText,true);
            var list=new OrganizerList();
            DockTop(root,Gap(controls,0,0,0,8));
            DockTop(root,Gap(caption,0,0,0,8));
            DockTop(root,Card(Ends(state,H(Gap(queue,0,0,7),button)),Rail,10,null));
            root.Children.Add(list);
            var rows=new List<LibraryIssue>();
            var ids=new HashSet<string>();
            bool connected()=>online && !PublicOptions.Offline;
            int revision=0,filter=0;
            long observed=saveRevision;
            bool started=false,saving=false;

            void UpdateQueue()
            {
                int count=WaitingCount();
                queue.Visibility=count>0 && connected()?Visibility.Visible:Visibility.Collapsed;
                queue.Content=chartQueuePaused?"继续补查":"暂停补查";
                queue.ToolTip="暂停到本次退出，当前一部会处理完。下次打开会继续。";
                button.IsEnabled=!saving && connected() && ids.Count>0 && refresh.IsEnabled && observed==saveRevision;
                button.ToolTip="只查已有公开条目，保留手记和个人评分。未关联的作品请在详情页手动匹配。";
                if(saving){ state.Text="正在保存补查清单…";return; }
                state.Text=!connected() ? "离线 · 仍可检查本机资料" : count>0 ?
                    (chartQueuePaused?"已暂停":"后台补查中")+" · 剩余 "+count+" 部" :
                    "可补查 "+ids.Count+" 部"+(observed!=saveRevision ? " · 资料已变动，可重新检查":"");
            }

            void Present(IList<LibraryIssue> visible)
            {
                ids=new HashSet<string>(visible.Where(x=>x.ShouldUpdate).Select(x=>x.Item.Id));
                UpdateQueue();
                var total=lib.Works.Count;
                string context="库内共 "+total+" 部";
                foreach(var entry in list.Show(visible,"当前筛选下没有待整理的作品。",context))
                {
                    var w=entry.Item;
                    string label=entry.Pair==null ? null : "同一来源编号 · "+entry.Pair;
                    string meta=EntryLine(w)+(Data.Day(w.External?.Date)?"  ·  资料 "+w.External.Date:"");
                    var info=OrganizerList.Info(w.Title,meta,string.Join("   /   ",entry.Flags),entry.Pair==null ? GreenText : Rust);
                    if(label!=null)info.Children.Add(Gap(T(label,12,Muted),0,3));
                    var show=Small(entry.Flags.Contains(LibraryIssue.Source)?"去匹配  ›":"查看  ›",()=>open(w.Id));
                    list.AddRow(info,show);
                }
            }

            async void Display()
            {
                int stamp=++filter;
                ids.Clear();
                button.IsEnabled=false;
                string term=query.Text.Trim();
                string by=Val(view),kind=Val(medium);
                var source=rows;
                try
                {
                    if(term.Length>0 || source.Count>=1500)await Dispatcher.Yield();
                    if(term.Length>0)
                    {
                        await Task.Delay(115);
                        if(stamp!=filter || !root.IsLoaded)return;
                    }
                    List<LibraryIssue> Filter()
                    {
                        var match=term.Length==0?null:new SearchText(term);
                        var result=source.Where(x=>(kind=="全部类别" || x.Item.Kind==kind) &&
                            (by==LibraryIssue.Views[0] || x.Flags.Contains(by)) &&
                            (match==null || match.Matches(x.Item.Title,x.Item.Creator,x.Item.External?.Item?.Original))).ToList();
                        return by==LibraryIssue.Duplicate ? result.OrderBy(x=>x.Pair).ToList() : result;
                    }
                    var filtered=term.Length==0 && source.Count<1500 ? Filter() : await Task.Run(Filter);
                    if(stamp==filter && root.IsLoaded)Present(filtered);
                }
                catch(Exception e) { if(stamp==filter && root.IsLoaded)state.Text="筛选失败 · "+e.Message; }
            }

            async void Scan()
            {
                int stamp=++revision;
                ++filter;
                ids.Clear();
                refresh.IsEnabled=button.IsEnabled=false;
                state.Text="正在检查本机记录…";
                var snapshot=lib.Works.ToArray();
                long version=saveRevision;
                try
                {
                    var result=await Task.Run(()=>LibraryIssue.Inspect(snapshot));
                    if(stamp!=revision || !root.IsLoaded)return;
                    observed=version;
                    rows=result;
                    list.First();
                }
                catch(Exception ex) { if(stamp==revision && root.IsLoaded)Warn(win,ex); }
                finally { if(stamp==revision){refresh.IsEnabled=true;UpdateQueue();} }
            }

            var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
            timer.Tick+=(s,e)=>{if(refresh.IsEnabled && observed!=saveRevision || chartQueueRunning)UpdateQueue();};
            root.Loaded+=(s,e)=>{timer.Start();if(!started){started=true;Scan();}};
            root.Unloaded+=(s,e)=>{timer.Stop();++revision;++filter;};
            list.Redraw=Display;
            query.TextChanged+=(s,e)=>list.First();
            view.SelectionChanged+=(s,e)=>list.First();
            medium.SelectionChanged+=(s,e)=>list.First();
            refresh.Click+=(s,e)=>Scan();
            queue.Click+=(s,e)=>{chartQueuePaused=!chartQueuePaused;if(!chartQueuePaused)StartChartQueue();UpdateQueue();};
            button.Click+=async (s,e)=>{
                if(saving || observed!=saveRevision){Scan();return;}
                var targets=new HashSet<string>(ids);
                if(targets.Count==0 || !Confirm(win,"联网补查当前筛选中有公开来源的 "+targets.Count+" 部作品？\n将依次核对公开资料。未关联的记录、手记和个人评分不会发送。关闭整理页后队列继续运行。"))return;
                try
                {
                    saving=true;
                    UpdateQueue();
                    int n=await ScheduleCare(targets);
                    if(root.IsLoaded)
                    {
                        caption.Text=n+" 部已加入补查。"+(chartQueuePaused?"队列已暂停，点“继续补查”恢复。":"完成后点“重新检查”查看。");
                        Scan();
                    }
                }
                catch(Exception ex){if(root.IsLoaded)Warn(win,ex);else if(IsLoaded)Notify("补查未保存 · "+ex.Message);}
                finally{saving=false;if(root.IsLoaded)UpdateQueue();}
            };
            return root;
        }
    }
}
