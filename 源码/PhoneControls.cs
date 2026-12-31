using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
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
        Button phone;
        Action refreshTransfer;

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
            countdown.Tick+=(s,e)=>refreshTransfer?.Invoke();
        }

        void EndTransfer()
        {
            transferGeneration++;
            var old=transfer;transfer=null;
            countdown.Stop();refreshTransfer=null;transferReport=null;old?.Dispose();
            receiver.Children.Clear();
            receiver.Visibility=Visibility.Collapsed;
            if(phone!=null){phone.Content="手机传入";Name(phone,"手机传入");}
        }
        void Message(string text, Action retry,Func<List<PhoneNetwork>> scan=null,IList<PhoneNetwork> previous=null)
        {
            EndTransfer();
            receiver.Visibility=Visibility.Visible;
            phone.Content="收起";Name(phone,"收起");
            var retryButtons=PhoneButtons(Small("重新连接",retry));
            if(scan!=null)
            {
                retryButtons.Children.Add(Gap(Small("热点直连",()=>HotspotOptions(scan,previous??new List<PhoneNetwork>())),0,0,6,4));
                retryButtons.Children.Add(UsbButton());
            }
            var card=Card(V(T(text,13,Ink),Gap(retryButtons,0,8)),White,12);
            receiver.Children.Add(Gap(card,0,3,0,7));RevealTransfer(card);
        }

        internal void ShowTransfer(List<PhoneNetwork> adapters=null,int index=0)
        {
            // Only tests supply a list. Never reuse a physical interface snapshot
            // when regenerating the code, switching networks or reconnecting.
            Func<List<PhoneNetwork>> scan=adapters==null ? (Func<List<PhoneNetwork>>)PhoneNetwork.Available :
                ()=>new List<PhoneNetwork>(adapters);
            OpenReceiver(scan,adapters!=null && index>=0 && index<adapters.Count ? adapters[index] : null);
        }

        void OpenReceiver(Func<List<PhoneNetwork>> scan,PhoneNetwork preferred,bool fromHotspot=false,int previousPort=0)
        {
            if(transfer?.Busy==true)return;
            EndTransfer();
            void Retry()=>OpenReceiver(scan,preferred);
            if(items.Count>=JournalMedia.MaxCount){Message("这条手记已有12个附件，请先移除一些。",Retry);return;}
            try
            {
                var options=scan();
                if(!options.Any()){Message("没有可用的局域网地址。可以连接手机热点，或用USB数据线取文件。",Retry,scan,options);return;}
                if(fromHotspot && !options.Any(preferred.SameLink))
                {Message("热点地址刚刚改变，请等连接稳定后重新连接。",Retry,scan,options);return;}
                int index=PhoneNetwork.Select(options,preferred);
                var selected=options[index];
                preferred=selected;
                var active=transfer=new PhoneTransfer(selected,ReceiveFile,Progress,600,previousPort);
                active.RemainingSlots=JournalMedia.MaxCount-items.Count;
                var code=new Image{Source=PhoneTransfer.Code(active.Url),Width=172,Height=172,Stretch=Stretch.Uniform,
                    HorizontalAlignment=HorizontalAlignment.Center};
                RenderOptions.SetBitmapScalingMode(code,BitmapScalingMode.NearestNeighbor);
                var time=T("",12,Muted);
                var panel=V(Ends(T("手机扫码传入",16,Ink,true),time),
                    Gap(T(fromHotspot?"已切换网络。手机连好热点后，请用系统相机扫下方新码。":
                        "同一网络下，用系统相机扫码并在浏览器中打开。",12,Muted),0,4,0,6));
                ComboBox combo=null;
                string addressText=(options.Count==1?selected.Name:"接收地址")+" · "+active.Endpoint;
                var endpoint=T(previousPort>0?"已换端口 · "+active.Endpoint+" · 请扫新码":addressText,
                    previousPort>0?13:12,GreenText,previousPort>0);
                panel.Children.Add(endpoint);
                if(options.Count!=1)
                {
                    combo=Name(new ComboBox{ItemsSource=options,SelectedIndex=index,MinHeight=30},"接收网络");
                    combo.SelectionChanged+=(s,e)=>{
                        if(transfer!=active || combo.SelectedIndex<0 || combo.SelectedIndex==index)return;
                        if(active.Busy){combo.SelectedIndex=index;return;}
                        OpenReceiver(scan,options[combo.SelectedIndex]);
                    };
                    panel.Children.Add(combo);
                }
                var show=Small("显示二维码",()=>{
                    code.Visibility=Visibility.Visible;
                    Reveal(code);
                });
                show.Visibility=Visibility.Collapsed;
                show.Click+=(s,e)=>{show.Visibility=Visibility.Collapsed;};
                var state=T("正在检查电脑接收端…",13,GreenText,true);
                var stage=V(Gap(code,0,5,0,5),show,Gap(state,0,4,0,6));
                panel.Children.Add(stage);

                var info=T("",12,Muted);
                var check=Small("检测连接",null);
                var retryLocal=Small("同网重试",()=>OpenReceiver(scan,selected,false,active.Port));
                retryLocal.ToolTip="保留所选网络，换一个接收端口和二维码。已收到的附件会保留。";
                var renew=Small("换个码",()=>OpenReceiver(scan,selected));
                var refresh=Small("刷新网络",Retry);
                var copy=Small("复制地址",()=>{
                    try {Clipboard.SetText(active.Url);info.Text="已复制完整地址，仅供你自己的手机打开。";}
                    catch {info.Text="复制失败，请用手机相机扫码。";}
                });
                refresh.ToolTip="重新获取所选网卡的地址并生成新码。";
                var hotspot=Small("热点直连",()=>HotspotOptions(scan,options));
                hotspot.ToolTip="停止旧码，切换到手机或电脑热点。已收到的附件会保留。";
                var usb=UsbButton();
                var tools=PhoneButtons(retryLocal,check,refresh,renew,copy,hotspot);
                var slots=T("",12,Muted);
                panel.Children.Add(tools);
                panel.Children.Add(info);

                var tip=T("",12,Ink);
                var networkHelp=T("",12,Muted);
                var alternate=Small("跨网段配对",null);
                var details=T("仅当双方连接同一可信网络却分属不同网段时使用。点配对后请在60秒内重新扫码。",12,Muted);
                var accept=Small("允许本次",null);
                var cancel=Small("取消配对",null);
                var actions=new WrapPanel();
                actions.Children.Add(Gap(alternate,0,0,5,0));actions.Children.Add(Gap(accept,0,0,5,0));actions.Children.Add(cancel);
                var assistance=Card(V(tip,Gap(networkHelp,0,5),Gap(details,0,6),Gap(actions,0,6)),Soft,10,null);
                assistance.Visibility=Visibility.Collapsed;
                panel.Children.Add(assistance);
                panel.Children.Add(Gap(Ends(H(T("USB",12,GreenText,true),Gap(usb,7)),slots),0,6));
                panel.Children.Add(Gap(T("局域网明文传输，请仅在可信网络使用。",11,Muted),0,5));
                receiver.Children.Add(Gap(Card(panel,White,12),0,4,0,7));
                phone.Content="停止接收";Name(phone,"停止接收");receiver.Visibility=Visibility.Visible;
                PhonePairing.Request displayed=null;
                bool checking=false,checkedOk=false,inspecting=false,connected=false,waiting=false;
                int failures=0;
                var nextScan=DateTime.UtcNow.AddSeconds(4);
                var hintAt=DateTime.UtcNow.AddSeconds(12);
                string pairedInfo=null, beforeQuiet=null;
                // Scroll once for a user action or a new pairing prompt, never
                // on every countdown tick while the user is editing the note.
                void Reveal(FrameworkElement target)
                {
                    Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
                        if(transfer==active && target.IsVisible)target.BringIntoView();
                    }));
                }
                void Explain()
                {
                    if(!checking && !checkedOk)
                        tip.Text="电脑自检未通过。请确认网络没有切换，点“刷新网络”后重新扫码。";
                    else if(active.Quiet)
                        tip.Text="这次已配对，最近没有收到手机响应。请回到手机页面重试。";
                    else if(active.Connected)
                        tip.Text="本次已配对。若手机页面断开，可在手机重试。更换了网络请刷新网络再扫码。";
                    else if(active.Pairing.OtherSubnet)
                        tip.Text="收到其他网段的连接。如果是你的手机，请点下方“跨网段配对”，再扫当前码。";
                    else if(active.InvalidLink || active.PageOpened)
                        tip.Text="电脑已收到访问请求。请用系统相机重新扫码，保留完整链接，再用浏览器打开。";
                    else if(active.HttpsAttempt)
                        tip.Text="浏览器尝试了HTTPS。请在可信网络中用系统浏览器打开二维码中的原始HTTP地址。";
                    else if(active.Reached)
                        tip.Text="有设备连到了电脑，尚未打开上传页。请用系统相机扫当前码，在浏览器打开。";
                    else if(checkedOk)
                        tip.Text="本机接收正常，尚未收到手机的页面请求。";
                    else tip.Text=checking?"正在检查这个地址的接收服务…":"本机接收检查未通过。请核对网络，点“刷新网络”后重新扫码。";
                }
                void DrawPairing()
                {
                    var now=DateTime.UtcNow;
                    var previous=displayed;
                    displayed=active.Pairing.Pending(now);
                    if(displayed!=null && displayed!=previous)Reveal(assistance);
                    int left=active.Pairing.Remaining(now);
                    if(waiting && left==0 && !active.Pairing.AlternateActive)pairedInfo="等待已结束，没有新增授权。";
                    waiting=left>0;
                    alternate.Visibility=!waiting && !active.Pairing.AlternateActive?Visibility.Visible:Visibility.Collapsed;
                    accept.Visibility=displayed!=null?Visibility.Visible:Visibility.Collapsed;
                    cancel.Visibility=waiting?Visibility.Visible:Visibility.Collapsed;
                    if(displayed!=null)
                        details.Text=$"核对码  {displayed.Digits}  ·  还剩{left}秒\n仅当你的手机显示相同数字时，允许这部设备传入。";
                    else if(waiting)details.Text=$"请重新扫码，等待手机显示核对码。还剩{left}秒。";
                    else details.Text=pairedInfo??"同一可信网络分配了不同网段时，可临时配对。仍需手机能访问电脑。";
                    networkHelp.Visibility=active.Connected || waiting || active.Pairing.OtherSubnet ||
                        active.Reached || active.PageOpened || !checkedOk ? Visibility.Collapsed : Visibility.Visible;
                    networkHelp.Text=previousPort==0?
                        "若提示地址不可达，请点“同网重试”再扫新码，无需开个人热点。":
                        "确认手机连的是同一个Wi-Fi，核对浏览器地址和上方端口。仍不可达时，请检查手机的局域网访问权限和网络是否允许设备互访。";
                    details.Foreground=B(displayed==null?Muted:GreenText);
                    details.FontWeight=displayed==null?FontWeights.Normal:FontWeights.Bold;
                    Explain();
                }
                void Help()
                {
                    bool opening=assistance.Visibility!=Visibility.Visible;
                    assistance.Visibility=Visibility.Visible;
                    DrawPairing();
                    if(opening && (active.InvalidLink || active.Pairing.OtherSubnet))Reveal(assistance);
                }
                alternate.Click+=(s,e)=>{
                    if(active!=transfer || active.Busy)return;
                    active.Pairing.Begin(DateTime.UtcNow);
                    code.Visibility=Visibility.Visible;show.Visibility=Visibility.Collapsed;
                    DrawPairing();Reveal(stage);
                };
                cancel.Click+=(s,e)=>{active.Pairing.Cancel();DrawPairing();};
                accept.Click+=(s,e)=>{
                    if(transfer==active && active.Pairing.Approve(displayed,DateTime.UtcNow))
                    {
                        pairedInfo="已允许这部手机，仅本次接收有效。";
                        state.Text="已确认，等待手机连接…";
                    }
                    DrawPairing();
                };
                async Task Inspect(bool explicitCheck)
                {
                    if(transfer!=active || checking)return;
                    checking=true;check.IsEnabled=false;
                    if(explicitCheck)Help();
                    var ok=await Task.Run(()=>active.CheckLocal());
                    if(transfer!=active)return;
                    checkedOk=ok;checking=false;check.IsEnabled=true;
                    if(!ok || explicitCheck){Help();Reveal(assistance);}
                    Render();
                }
                check.Click+=async(s,e)=>await Inspect(true);

                async Task VerifyNetwork()
                {
                    inspecting=true;
                    bool? valid=null;
                    try {valid=await Task.Run(()=>scan().Any(selected.SameLink));}
                    catch(Exception){/* Do not tear down a working connection on an enumeration failure. */}
                    inspecting=false;
                    if(transfer!=active || active.Busy || !valid.HasValue)return;
                    failures=valid.Value?0:failures+1;
                    if(failures>=2)
                        Message("电脑的网络地址已改变，旧码已停用。连好热点或 Wi-Fi 后重新连接，手记和附件仍在。",Retry,scan,options);
                }
                void Render()
                {
                    if(active!=transfer)return;
                    var now=DateTime.UtcNow;
                    int sec=(int)Math.Ceiling((active.Deadline-now).TotalSeconds);
                    if((sec<=0 && !active.Finishing) || active.Closed)
                    {
                        Message(sec<=0?"二维码已过期，已收到的文件仍在草稿里。":"接收已停止，请重新连接。",Retry,scan,options);
                        return;
                    }
                    bool busy=active.Busy;
                    int free=active.RemainingSlots=Math.Max(0,JournalMedia.MaxCount-items.Count);
                    slots.Text=free>0?"还可添加 "+free+" 个":"附件已满";
                    time.Text=active.Finishing?"正收尾，暂停新文件":
                        (active.Quiet?"等待手机返回 · ":"剩余 ")+(sec/60)+":"+(sec%60).ToString("00");
                    copy.IsEnabled=show.IsEnabled=!active.Finishing;
                    usb.IsEnabled=hotspot.IsEnabled=!busy && !preparing;
                    renew.IsEnabled=refresh.IsEnabled=retryLocal.IsEnabled=alternate.IsEnabled=!busy && !preparing;
                    if(combo!=null)combo.IsEnabled=!busy;
                    if(active.Connected && !connected)
                    {
                        connected=true;
                        endpoint.Text=addressText;
                        code.Visibility=Visibility.Collapsed;show.Visibility=Visibility.Visible;
                        if(!active.Busy)state.Text="手机已连接，请在手机上选择照片或视频。";
                        if(!waiting)assistance.Visibility=Visibility.Collapsed;
                    }
                    // A previous handshake is not an indication of current reachability.
                    // Restore the last receipt when the mobile page resumes polling.
                    if(connected && active.Quiet)
                    {
                        if(beforeQuiet==null)beforeQuiet=state.Text;
                        state.Text="手机暂时没有响应，请回到手机上传页。";
                        state.Foreground=B(Muted);
                    }
                    else if(beforeQuiet!=null)
                    {
                        state.Text=beforeQuiet;beforeQuiet=null;
                        state.Foreground=B(GreenText);
                    }
                    if(!connected)
                    {
                        if(active.InvalidLink)state.Text="手机链接无效，请重新扫码。";
                        else if(active.PageOpened)state.Text="已返回上传页，等待手机配对…";
                        else if(active.Pairing.OtherSubnet)state.Text="检测到其他网段的连接尝试";
                        else if(active.HttpsAttempt)state.Text="浏览器尝试了HTTPS，请检查地址";
                        else if(active.Reached)state.Text="连接已到达，等待打开上传页…";
                        else if(checking)state.Text="正在检查电脑接收端…";
                        else if(!checkedOk)state.Text="接收地址暂不可用";
                        else if(now>=hintAt)state.Text="电脑已就绪，尚未收到手机请求";
                        else state.Text="电脑已就绪，等待手机扫码…";
                        if(assistance.Visibility!=Visibility.Visible &&
                            (now>=hintAt || active.Pairing.OtherSubnet || active.InvalidLink || active.HttpsAttempt))Help();
                    }
                    if(assistance.Visibility==Visibility.Visible)DrawPairing();
                    if(!busy && !inspecting && now>=nextScan)
                    {
                        nextScan=now.AddSeconds(4);
                        _=VerifyNetwork();
                    }
                }
                refreshTransfer=Render;
                transferReport=(text)=>{
                    Render();
                    if(beforeQuiet==null)state.Text=text;
                    else beforeQuiet=text;
                };
                _=Inspect(false);Render();countdown.Start();
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
                    if(!IsLoaded || transfer!=active)return;
                    panel.UpdateLayout();
                    panel.BringIntoView();
                    Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{
                        if(IsLoaded && transfer==active)tools.BringIntoView();
                    }));
                }));
            }
            catch(Exception ex)
            {
                Message("暂时无法接收，请核对网络后重新连接。"+ex.GetBaseException().Message,Retry,scan);
            }
        }
        Action<string> transferReport;
        void Progress(PhoneTransfer session,string text)
        {
            if(Dispatcher.HasShutdownStarted)return;
            Dispatcher.BeginInvoke(new Action(()=>{
                if(session==transfer && IsLoaded)transferReport?.Invoke(text);
            }));
        }
        string ReceiveFile(PhoneTransfer session,JournalAttachment attachment)
        {
            return Dispatcher.Invoke<string>(()=>{
                if(session!=transfer || session.Closed || !IsLoaded)return "请重新扫码";
                if(preparing)return "电脑正在添加附件，请稍后重试";
                if(items.Any(x=>x.File==attachment.File))return "这条手记已经有这个文件了";
                if(items.Count>=JournalMedia.MaxCount)return "附件已满，请在电脑移除部分附件后重试";
                items.Add(attachment);
                session.RemainingSlots=JournalMedia.MaxCount-items.Count;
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
                    session.RemainingSlots=JournalMedia.MaxCount-items.Count;
                    return "预览失败，请重新选择文件";
                }
                return null;
            });
        }
    }
}
