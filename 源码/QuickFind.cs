using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using static Journal.UI;

namespace Journal
{
    partial class Desk
    {
        void QuickFind()
        {
            if(EditingRecord){ Notify("请先保存或取消当前记录。");return; }
            QuickWindow().ShowDialog();
        }

        internal Window QuickWindow()
        {
            var win=ToolWindow(this,"快捷查找",670,630,490);
            var root=new DockPanel();
            win.Content=new Border{Background=B(Paper),Padding=new Thickness(20),Child=root};
            var input=Name(Box(""),"快捷查找");
            input.MaxLength=2048;
            var close=Small("关闭",win.Close);
            close.IsCancel=true;
            var hint=T("在本机查找作品、手记或功能。",12,Muted);
            var jump=Btn(online && !PublicOptions.Offline?"提交到发现":"查离线目录",null,true);
            jump.IsEnabled=false;
            jump.ToolTip="Ctrl+Enter · 按当前关键词搜索"+(online && !PublicOptions.Offline?"本地与在线目录":"离线目录");
            var results=V();
            var list=Scroll(Gap(results,0,0,5));
            var footer=T("↑ ↓ 选择     Enter 打开     Ctrl+Enter 搜发现     Esc 关闭",12,Muted);
            DockTop(root,Gap(Ends(HeadingText("快捷查找",23),close),0,0,0,12));
            DockTop(root,Ends(DirectoryInput(input,"找作品、手记、创作者，或输入功能名"),Gap(jump,8)));
            DockTop(root,Gap(hint,0,9,0,9));
            DockPanel.SetDock(footer,Dock.Bottom);
            root.Children.Add(Gap(footer,0,11));
            root.Children.Add(list);

            CancellationTokenSource request=null;
            var choices=new List<Button>();
            int selected=0;
            bool waiting=false,openWhenReady=false,closed=false;

            void Run(Action command)
            {
                if(closed)return;
                win.Close();
                if(!coverStop.IsCancellationRequested)command();
            }

            void Search()
            {
                var term=input.Text.Trim();
                if(!ValidSearchLength(term))return;
                Run(()=>{
                    searchText=term;searchMode="综合";searchKind="全部";
                    RunSearch(term,searchMode,null);
                });
            }

            void ShowAll(string text)
            {
                kind=null;
                typeFilter=WorkTypes.All;
                term=text;
                ShowHome();
                finder.Focus();finder.SelectAll();
            }

            void FocusLine(int i)
            {
                if(choices.Count==0)return;
                selected=Math.Max(0,Math.Min(i,choices.Count-1));
                for(int j=0;j<choices.Count;j++)
                {
                    var item=choices[j];
                    item.Background=B(selected==j?Soft:White);
                    item.BorderBrush=B(selected==j?GreenText:Line);
                }
                choices[selected].BringIntoView();
            }

            void Choice(string label,string sub,Action command)
            {
                var line=Btn(label,()=>Run(command));
                var name=DirectoryLine(T(label,14,Ink,true));
                var caption=DirectoryLine(T(sub,12,Muted));
                line.Content=Ends(V(name,Gap(caption,0,2)),Gap(T("›",18,GreenText,true),12));
                line.ToolTip=label+" · "+sub;
                line.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                line.BorderThickness=new Thickness(1);
                line.Padding=new Thickness(11,7,11,7);
                line.GotKeyboardFocus+=(s,e)=>FocusLine(choices.IndexOf(line));
                choices.Add(line);
                results.Children.Add(Gap(line,0,0,0,5));
            }

            const string cinemaTitle="年度影院总结", cinemaHint="按观影日期回顾影院、重映和年度片单";
            bool CinemaShortcut(string term) => term=="影院" || term=="重映" || term=="年度影院" || term==cinemaTitle;

            void Commands(string term)
            {
                var q=Data.Filled(term)?new SearchText(term):null;
                void Item(string label,string desc,Action action)
                {
                    if(q==null || q.Matches(label,desc))Choice(label,desc,action);
                }
                Item("记一部作品","新建手记、打分、恢复草稿 · Ctrl+N",Add);
                Item("搜作品与创作者","打开搜索框，按标题、署名、ISBN 或链接查找",()=>SearchPage());
                Item("待体验","想读、想看、想听、优先和备注",Wishes);
                Item("整理作品库","缺封面、缺平台分、重复与批量补查",()=>Organize());
                Item("私人选集","建清单、挑作品和调整顺序",()=>Organize("私人选集"));
                Item("最近删除","恢复误删的作品与手记",()=>Organize("最近删除"));
                Item("我的足迹","年度报告、统计、个人评分和海报",ShowFootprints);
                if (q != null)
                {
                    if (!CinemaShortcut(term)) Item(cinemaTitle,cinemaHint,()=>ShowCinema());
                    Item("记录足迹","按手记日期查看月度记录和日历",()=>OpenFootprints(false, experience:false));
                    Item("体验足迹","按实际体验日期查看月度足迹和日历",()=>OpenFootprints(false, experience:true));
                }
                Item("审美画像","我的足迹 · 高分作品、年代与偏爱的创作者",ShowTaste);
                Item("榜单与选集","发现、收藏和导入榜单",Discovery);
                Item("构成我的九部","制作九宫格",ShowNine);
                Item("备份与恢复","备份作品库、恢复数据",BackupMenu);
                Item("外观设置","主题、夜间和背景",ShowAppearance);
            }

            void Activate()
            {
                if(waiting){openWhenReady=true;return;}
                if(selected>=0 && selected<choices.Count)
                    choices[selected].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }

            async void Find()
            {
                request?.Cancel();request?.Dispose();
                request=new CancellationTokenSource();
                var token=request.Token;
                string term=input.Text.Trim();
                bool valid=ValidSearchLength(term);
                jump.IsEnabled=valid;
                openWhenReady=false;waiting=valid;
                selected=0;
                results.Children.Clear();choices.Clear();
                list.ScrollToTop();
                if(term.Length==0)
                {
                    hint.Text="常用功能 · 输入时只查本机";
                    Commands(null);FocusLine(0);return;
                }
                if(!valid){hint.Text="请填写不超过160字的关键词，或粘贴作品链接。";return;}
                hint.Text="正在查找本机作品和手记…";
                try
                {
                    await Dispatcher.Yield(DispatcherPriority.Background);
                    await Task.Delay(85,token);
                    if(!ReferenceEquals(homeView?.Source,lib))homeView=new LibraryView(lib);
                    var view=homeView;
                    await homeWorker.WaitAsync(token);
                    (int Count,Work[] Rows) hits;
                    try
                    {
                        hits=await Task.Run(()=>view.Shortlist(term,token),token);
                    }
                    finally {homeWorker.Release();}
                    if(token.IsCancellationRequested || closed)return;
                    if(CinemaShortcut(term)) Choice(cinemaTitle,cinemaHint,()=>ShowCinema());
                    foreach(var row in hits.Rows)
                        Choice(RecordCaption(row),EntryLine(row),()=>{
                            if(lib.Works.Any(w=>w.Id==row.Id))ShowDetail(row.Id);
                            else Notify("这条记录已改变，请重新查找。");
                        });
                    if(hits.Count>hits.Rows.Length)
                        Choice("查看全部 "+hits.Count+" 部","带着关键词回到作品库 · Ctrl+F",()=>ShowAll(term));
                    if(!Catalog.ReferenceInput(term))Commands(term);
                    hint.Text=hits.Count>0 ? "本机匹配 "+hits.Count+" 部"+(hits.Count>6?" · 显示前6部，Ctrl+F 可查全部":"") :
                        choices.Count>0?"功能匹配 · 还没有找到本机作品":"没找到本机记录。可提交到发现继续查找。";
                    if(choices.Count==0)results.Children.Add(Card(T("支持作品名、创作者、原名和手记中的关键词。",13,Muted),Rail,16,null));
                    FocusLine(0);waiting=false;
                    if(openWhenReady)Activate();
                }
                catch(OperationCanceledException) { }
                catch(Exception) { if(!token.IsCancellationRequested){waiting=false;hint.Text="查找未完成，请重新输入。";} }
            }

            input.TextChanged+=(s,e)=>Find();
            jump.Click+=(s,e)=>Search();
            win.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.Escape){e.Handled=true;win.Close();return;}
                if(e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control)
                {
                    e.Handled=true;
                    var words=input.Text.Trim();
                    if(words.Length==0 || ValidSearchLength(words))Run(()=>ShowAll(words));
                    return;
                }
                if(e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;Search();return;}
                if(e.Key==Key.Up || e.Key==Key.Down)
                {
                    e.Handled=true;
                    input.Focus();
                    FocusLine(selected+(e.Key==Key.Down?1:-1));
                    return;
                }
                if(e.Key==Key.Enter && input.IsKeyboardFocusWithin && Keyboard.Modifiers==ModifierKeys.None)
                {e.Handled=true;Activate();}
            };
            win.Loaded+=(s,e)=>{input.Focus();Find();};
            win.Closed+=(s,e)=>{closed=true;request?.Cancel();request?.Dispose();};
            return win;
        }
    }
}
