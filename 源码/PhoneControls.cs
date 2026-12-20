using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using static Journal.UI;

namespace Journal
{
    sealed partial class AttachmentEditor
    {
        PhoneTransfer transfer;
        readonly StackPanel receiver=V();
        readonly DispatcherTimer countdown=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        TextBlock remaining,feedback;
        Button phone,showCode;
        Image qrImage;
        void AddTransferControls(Button add,Button paste)
        {
            phone=Small("手机传入",()=>{
                if(receiver.Visibility==Visibility.Visible){EndTransfer();return;}
                ShowTransfer();
            });
            var tools=new WrapPanel();
            tools.Children.Add(Gap(add,0,0,6,5));
            tools.Children.Add(Gap(phone,0,0,6,5));
            tools.Children.Add(Gap(paste,0,0,0,5));
            Children.Add(tools);
            receiver.Visibility=Visibility.Collapsed;
            Children.Add(receiver);Children.Add(summary);
            countdown.Tick+=(s,e)=>UpdateTime();
        }

        void EndTransfer()
        {
            var old=transfer;transfer=null;
            countdown.Stop();old?.Dispose();
            qrImage=null;showCode=null;
            receiver.Children.Clear();
            receiver.Visibility=Visibility.Collapsed;
            if(phone!=null){phone.Content="手机传入";Name(phone,"手机传入");}
        }
        void UpdateTime()
        {
            var active=transfer;
            if(active==null)return;
            int sec=(int)Math.Ceiling((active.Deadline-DateTime.UtcNow).TotalSeconds);
            if(sec<=0 || active.Closed)
            {
                EndTransfer();
                Message(sec<=0?"二维码已过期，已收到的文件仍在草稿里。":"接收已停止，请重新连接。");
                return;
            }
            remaining.Text="有效时间 "+(sec/60)+":"+(sec%60).ToString("00");
        }
        void Message(string text)
        {
            receiver.Visibility=Visibility.Visible;
            phone.Content="收起";Name(phone,"收起");
            receiver.Children.Add(Gap(Card(V(T(text,13,Ink),Gap(Small("重新连接",()=>ShowTransfer()),0,8)),White,12),0,3,0,7));
        }
        internal void ShowTransfer(List<PhoneNetwork> adapters=null,int index=0)
        {
            EndTransfer();
            if(items.Count>=JournalMedia.MaxCount){Message("本条记录已有 12 个附件，请先移除一些。");return;}
            try
            {
                var options=adapters??PhoneNetwork.Available();
                if(!options.Any()){Message("没有找到可用的局域网。请让电脑连接 Wi-Fi 或手机热点，再试一次。");return;}
                var selected=options[index];
                var active=transfer=new PhoneTransfer(selected,ReceiveFile,Progress);
                var code=qrImage=new Image{Source=PhoneTransfer.Code(active.Url),Width=184,Height=184,Stretch=Stretch.Uniform,
                    HorizontalAlignment=HorizontalAlignment.Center};
                RenderOptions.SetBitmapScalingMode(code,BitmapScalingMode.NearestNeighbor);
                var address=T(selected.ToString(),12,Muted);
                var panel=V(T("手机扫码，传到这条手记",15,Ink,true),
                    Gap(T("手机和电脑连接同一网络，用相机扫码后在浏览器中打开。",12,Muted),0,4,0,7));
                if(options.Count==1)panel.Children.Add(address);
                else
                {
                    var combo=new ComboBox{ItemsSource=options,SelectedIndex=index,MinHeight=30};
                    Name(combo,"接收网络");
                    combo.SelectionChanged+=(s,e)=>{
                        if(transfer==active && combo.SelectedIndex>=0 && combo.SelectedIndex!=index)
                            ShowTransfer(options,combo.SelectedIndex);
                    };
                    panel.Children.Add(combo);
                }
                remaining=T("",12,Muted); feedback=T("",12,Green,true);
                showCode=Small("显示二维码",()=>{
                    code.Visibility=Visibility.Visible;showCode.Visibility=Visibility.Collapsed;
                    code.BringIntoView();
                });
                showCode.Visibility=Visibility.Collapsed;
                var top=V(Gap(code,0,7,0,6),showCode,remaining,Gap(feedback,0,3,0,7));
                panel.Children.Add(top);
                var info=T("",12,Muted);
                var buttons=new WrapPanel();
                buttons.Children.Add(Gap(Small("复制地址",()=>{
                    try {Clipboard.SetText(active.Url);info.Text="地址已复制，别转发给其他人。";}
                    catch {info.Text="复制失败，请用手机直接扫码。";}
                }),0,0,5,3));
                buttons.Children.Add(Gap(Small("换个码",()=>ShowTransfer(options,index)),0,0,5,3));
                var help=T("若扫码打不开，试试系统浏览器。校园网或访客 Wi-Fi 可能隔离设备，可让电脑连手机热点。也可以把文件拖入下方附件区。",12,Muted);
                help.Visibility=Visibility.Collapsed;
                buttons.Children.Add(Small("连不上？",()=>help.Visibility=help.IsVisible?Visibility.Collapsed:Visibility.Visible));
                panel.Children.Add(buttons);
                panel.Children.Add(info);panel.Children.Add(help);
                panel.Children.Add(Gap(T("仅在可信网络使用。传输未加密，持码人可向此草稿发送文件。",11,Muted),0,5));
                receiver.Children.Add(Gap(Card(panel,White,12),0,4,0,7));
                phone.Content="停止接收";Name(phone,"停止接收");
                receiver.Visibility=Visibility.Visible;
                feedback.Text="等待手机连接…";
                UpdateTime();countdown.Start();
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
                    if(!IsLoaded || transfer!=active)return;
                    panel.UpdateLayout();
                    panel.BringIntoView();
                    Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{
                        if(IsLoaded && transfer==active)top.BringIntoView();
                    }));
                }));
            }
            catch(Exception ex)
            {
                EndTransfer();
                Message("无法开始接收。请确认电脑已联网，或直接拖入文件。"+ex.GetBaseException().Message);
            }
        }
        void Progress(PhoneTransfer session,string text)
        {
            if(Dispatcher.HasShutdownStarted)return;
            Dispatcher.BeginInvoke(new Action(()=>{
                if(session!=transfer || !IsLoaded)return;
                feedback.Text=text;
                if(text.StartsWith("手机已连接") && qrImage!=null)
                {
                    qrImage.Visibility=Visibility.Collapsed;
                    showCode.Visibility=Visibility.Visible;
                }
            }));
        }
        string ReceiveFile(PhoneTransfer session,JournalAttachment attachment)
        {
            return Dispatcher.Invoke<string>(()=>{
                if(session!=transfer || session.Closed || !IsLoaded || DateTime.UtcNow>=session.Deadline)return "请重新扫码";
                if(preparing)return "电脑正在添加附件，请稍后重试";
                if(items.Any(x=>x.File==attachment.File))return "这条手记已经有这个文件了";
                if(items.Count>=JournalMedia.MaxCount)return "附件已满，请在电脑移除部分附件后重试";
                items.Add(attachment);
                pasteFiles.Add(attachment.PendingPath);
                try
                {
                    Draw();
                    Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
                        if(IsLoaded && transfer==session && items.Contains(attachment))
                        {
                            var grid=list.Children.OfType<WrapPanel>().FirstOrDefault();
                            int i=items.IndexOf(attachment);
                            if(grid!=null && i<grid.Children.Count)((FrameworkElement)grid.Children[i]).BringIntoView();
                        }
                    }));
                }
                catch
                {
                    items.Remove(attachment);pasteFiles.Remove(attachment.PendingPath);
                    return "预览失败，请重新选择文件";
                }
                return null;
            });
        }
    }
}
