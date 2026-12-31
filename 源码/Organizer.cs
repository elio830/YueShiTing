using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static Journal.UI;

namespace Journal
{
    // Lists in the organizer only create controls for the active page.
    internal sealed class OrganizerList : DockPanel
    {
        internal const int Size=8;
        internal readonly StackPanel Rows=V();
        internal readonly TextBlock Summary=T("",12,Muted);
        internal Action Redraw;
        internal int Page { get; private set; }
        readonly Button prev, next;
        readonly ScrollViewer scroller;

        internal OrganizerList()
        {
            prev=Small("上一页",()=>{Page--;Redraw();});
            next=Small("下一页",()=>{Page++;Redraw();});
            Desk.DockTop(this,Gap(Ends(Summary,H(prev,Gap(next,6))),0,8,0,8));
            scroller=Scroll(Gap(Rows,0,0,6));
            Children.Add(scroller);
        }

        internal void First() { Page=0;Redraw(); }

        internal IEnumerable<TItem> Show<TItem>(IList<TItem> items,string empty,string context=null)
        {
            int pages=Math.Max(1,(items.Count+Size-1)/Size);
            Page=Math.Max(0,Math.Min(Page,pages-1));
            prev.IsEnabled=Page>0;
            next.IsEnabled=Page<pages-1;
            prev.Visibility=next.Visibility=pages>1?Visibility.Visible:Visibility.Collapsed;
            Summary.Text=string.Join("  ·  ",new[]{items.Count+" 条",context,
                pages>1 ? "第 "+(Page+1)+" / "+pages+" 页" : null}.Where(Data.Filled));
            Rows.Children.Clear();
            scroller.ScrollToTop();
            if(items.Count==0)Rows.Children.Add(Card(T(empty,14,Muted),Rail,18,null));
            return items.Skip(Page*Size).Take(Size);
        }

        internal static StackPanel Info(string title,string meta,string hint,string accent)
        {
            var name=T(title,15,Ink,true);
            name.MaxHeight=46;
            name.TextTrimming=TextTrimming.CharacterEllipsis;
            name.ToolTip=title;
            var line=T(meta,12,Muted);
            line.MaxHeight=39;
            line.TextTrimming=TextTrimming.CharacterEllipsis;
            line.ToolTip=meta;
            var info=V(name);
            if(Data.Filled(meta))info.Children.Add(Gap(line,0,4));
            if(Data.Filled(hint))info.Children.Add(Gap(T(hint,12,accent,true),0,4));
            return info;
        }

        internal void AddRow(FrameworkElement content,FrameworkElement actions)
        {
            actions.VerticalAlignment=VerticalAlignment.Center;
            Rows.Children.Add(Gap(Card(Ends(content,Gap(actions,10)),White,12),0,0,0,7));
        }
    }

    partial class Desk
    {
        static Window ToolWindow(Window parent,string caption,double width,double height,double minWidth=580)
        {
            var area=SystemParameters.WorkArea;
            return new Window{
                Owner=parent, Title=caption+" · 阅视听",
                WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,
                Width=Math.Min(width,area.Width-18),Height=Math.Min(height,area.Height-18),
                MinWidth=Math.Min(minWidth,area.Width-18),MinHeight=Math.Min(430,area.Height-18),
                Style=(Style)Application.Current.FindResource(typeof(Window))
            };
        }

        void Organize(string section="资料检查")
        {
            if(EditingRecord){Notify("请先保存或取消当前记录。");return;}
            Organizer(section).ShowDialog();
        }

        internal Window Organizer(string section="资料检查")
        {
            var win=ToolWindow(this,"整理作品库",850,726);
            var root=new DockPanel();
            win.Content=new Border{Padding=new Thickness(24,19,24,18),Background=B(Paper),Child=root};
            var close=Small("关闭",win.Close);
            close.IsCancel=true;
            var tabs=H();
            var region=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
            DockTop(root,Gap(Ends(HeadingText("整理作品库",26),close),0,0,0,12));
            DockTop(root,Gap(tabs,0,0,0,13));
            root.Children.Add(region);
            void Open(string id)
            {
                win.Close();
                if(lib.Works.Any(x=>x.Id==id))ShowDetail(id);
            }
            var menu=new Dictionary<string,Button>();
            void Switch(string name)
            {
                if(!menu.ContainsKey(name))name="资料检查";
                foreach(var tab in menu)
                {
                    bool current=tab.Key==name;
                    tab.Value.Background=B(current?Green:Soft);
                    tab.Value.Foreground=B(current?"#FFFFFF":Ink);
                    tab.Value.FontWeight=current?FontWeights.Bold:FontWeights.Normal;
                }
                region.Content=name=="最近删除" ? TrashPanel(win) :
                    name=="私人选集" ? ShelfPanel(win,Open) : CarePanel(win,Open);
            }
            foreach(var name in new[]{"资料检查","私人选集","最近删除"})
            {
                var item=Btn(name,()=>Switch(name));
                menu[name]=item;
                tabs.Children.Add(Gap(item,0,0,8));
            }
            Switch(section);
            return win;
        }

        static string EntryLine(Work w)
        {
            return string.Join("  ·  ",new[]{WorkTypes.Of(w) ?? w.Kind,CinemaVisit.Summary(w),w.Creator,
                w.External?.Item?.Year,w.External?.Item?.Publisher,
                w.Score.HasValue ? "我评 "+Data.ScoreText(w.Score) : "未评分"}.Where(Data.Filled));
        }
    }
}
