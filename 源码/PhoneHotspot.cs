using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using static Journal.UI;

namespace Journal
{
    sealed partial class AttachmentEditor
    {
        DateTime hotspotDeadline;
        int transferGeneration;

        Button UsbButton()
        {
            var usb=Small("从手机取文件",null);
            usb.ToolTip="用USB数据线连接并解锁手机，选择“文件传输”，再从“此电脑”选取照片或短视频。";
            usb.Click+=async (s,e)=>{
                if(preparing || transfer?.Busy==true)return;
                try
                {
                    usb.IsEnabled=false;
                    await ImportPhoneFiles();
                }
                catch(Exception ex){if(IsLoaded)Warn(Window.GetWindow(this)??owner,ex);}
                finally {usb.IsEnabled=true;}
            };
            return usb;
        }

        static WrapPanel PhoneButtons(params Button[] buttons)
        {
            var row=new WrapPanel();
            foreach(var button in buttons)row.Children.Add(Gap(button,0,0,6,4));
            return row;
        }

        void RevealTransfer(FrameworkElement view)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
                if(IsLoaded && view.IsVisible)view.BringIntoView();
            }));
        }

        void HotspotOptions(Func<List<PhoneNetwork>> scan,IList<PhoneNetwork> original)
        {
            if(transfer?.Busy==true || preparing)return;
            EndTransfer();
            receiver.Visibility=Visibility.Visible;
            phone.Content="收起";Name(phone,"收起");
            void Return()=>OpenReceiver(scan,null);
            var page=V(
                Ends(T("热点直连",16,Ink,true),Small("返回扫码",Return)),
                Gap(T("旧码已停用，手记和已收到的附件都会保留。",12,Muted),0,3,0,10));
            var mobile=Small("等我切换网络",()=>WaitForHotspot(scan,original,false,false));
            mobile.Background=B(Green);mobile.Foreground=B("#FFFFFF");
            page.Children.Add(Card(V(T("手机开热点",14,GreenText,true),
                Gap(T("打开手机的个人热点，再让电脑连接它。检测到新网络后会自动显示新码。",12,Ink),0,4,0,9),
                PhoneButtons(mobile,Small("打开 Wi-Fi 设置",()=>WaitForHotspot(scan,original,false,true)))),Soft,11,null));
            page.Children.Add(Gap(Card(V(T("电脑开热点",14,GreenText,true),
                Gap(T("想保留电脑原来的网络，可以打开 Windows 移动热点，让手机连接这个热点再扫码。",12,Ink),0,4,0,9),
                PhoneButtons(Small("打开移动热点设置",()=>WaitForHotspot(scan,original,true,true)),
                    Small("热点已开",()=>WaitForHotspot(scan,original,true,false)))),Rail,11,null),0,8));
            page.Children.Add(Gap(T("不能开热点？用USB数据线连接，解锁手机并选“文件传输”。",12,Muted),0,10,0,6));
            page.Children.Add(UsbButton());
            receiver.Children.Add(Gap(Card(page,White,12),0,4,0,7));
            RevealTransfer(page);
        }

        // Keep the receiver closed while waiting. Bind only once, after two
        // consistent observations of a new Wi-Fi address, never a VPN tunnel.
        void WaitForHotspot(Func<List<PhoneNetwork>> scan,IList<PhoneNetwork> before,bool host,bool openSettings)
        {
            EndTransfer();
            int generation=transferGeneration;
            receiver.Visibility=Visibility.Visible;
            phone.Content="收起";Name(phone,"收起");
            var clock=T("",12,Muted);
            var status=T(host?"正在查找电脑的移动热点…":"等待电脑连上手机热点…",14,GreenText,true);
            var note=T(host?"在 Windows 设置中开启移动热点，让手机连上它。":"在手机打开个人热点，再从电脑的 Wi-Fi 列表连接它。",12,Ink);
            var resume=Small("返回扫码",()=>OpenReceiver(scan,null));
            var again=Small("重新选择",()=>HotspotOptions(scan,before));
            var page=V(Ends(status,clock),Gap(note,0,6),
                Gap(T("找到合适的地址后自动换码。已经连好却没变化时，点“返回扫码”手动选择网络。",12,Muted),0,6,0,9),
                PhoneButtons(resume,again));
            receiver.Children.Add(Gap(Card(page,White,12),0,4,0,7));
            RevealTransfer(page);
            hotspotDeadline=DateTime.UtcNow.AddMinutes(2);
            bool checking=false;
            PhoneNetwork last=null;
            async Task Poll()
            {
                if(generation!=transferGeneration || checking || preparing)return;
                int seconds=(int)Math.Ceiling((hotspotDeadline-DateTime.UtcNow).TotalSeconds);
                if(seconds<=0)
                {
                    countdown.Stop();refreshTransfer=null;
                    status.Text="还没检测到热点";clock.Text="";
                    note.Text="等待已结束，未开启接收。请确认热点已打开，或用数据线从手机取文件。";
                    page.Children.Add(UsbButton());
                    return;
                }
                clock.Text=(seconds/60)+":"+(seconds%60).ToString("00");
                checking=true;
                PhoneNetwork next=null;
                try{next=await Task.Run(()=>PhoneNetwork.HotspotCandidate(before,scan(),host));}
                catch(Exception){last=null;}
                finally{checking=false;}
                if(generation!=transferGeneration || !IsLoaded || DateTime.UtcNow>=hotspotDeadline)return;
                if(next!=null && next.SameLink(last))
                {
                    OpenReceiver(scan,next,true);
                    return;
                }
                last=next;
            }
            refreshTransfer=()=>{_=Poll();};
            refreshTransfer();countdown.Start();
            if(!openSettings)return;
            try
            {
                var uri=host?"ms-settings:network-mobilehotspot":"ms-settings:network-wifi";
                using(Process.Start(new ProcessStartInfo(uri){UseShellExecute=true})){}
            }
            catch(Exception)
            {
                note.Text=host?"请从 Windows 设置的“网络和 Internet”进入“移动热点”并打开。":
                    "请在电脑任务栏选择 Wi-Fi 图标，连接手机的个人热点。";
            }
        }
    }
}
