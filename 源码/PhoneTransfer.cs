using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Journal
{
    // No system URL reservations, global listener, file browser, or remote downloads.
    internal sealed class PhoneNetwork
    {
        internal IPAddress Address,Mask;
        internal string Name;
        public override string ToString()=>Name+" · "+Address;
        internal static bool Local(IPAddress ip)
        {
            if(ip.AddressFamily!=AddressFamily.InterNetwork)return false;
            var b=ip.GetAddressBytes();
            return b[0]==10 || b[0]==192 && b[1]==168 || b[0]==172 && b[1]>=16 && b[1]<=31 ||
                b[0]==100 && b[1]>=64 && b[1]<=127;
        }
        internal bool Accepts(IPAddress ip)
        {
            if(IPAddress.IsLoopback(Address))return ip.Equals(Address);
            if(!Local(ip) || Mask==null || Mask.Equals(IPAddress.Any))return false;
            var a=Address.GetAddressBytes();var b=ip.GetAddressBytes();var m=Mask.GetAddressBytes();
            return Enumerable.Range(0,4).All(i=>(a[i]&m[i])==(b[i]&m[i]));
        }
        internal string AdapterId;
        internal IPAddress Gateway;
        internal int Priority;
        internal bool IsWifi, IsHosted;
        // Only an explicitly requested switch may follow a newly available
        // interface. A VPN or unrelated Ethernet change must not trigger it.
        internal static PhoneNetwork HotspotCandidate(IList<PhoneNetwork> before,
            IEnumerable<PhoneNetwork> current,bool computerHosts)
        {
            var matches=current.Where(n=>computerHosts ? n.IsHosted :
                n.IsWifi && !n.IsHosted && !before.Any(old=>n.SameLink(old))).ToList();
            return matches.Count==1 ? matches[0] : null;
        }
        internal bool SameLink(PhoneNetwork other) => other!=null && Address.Equals(other.Address) &&
            Mask.Equals(other.Mask) && AdapterId==other.AdapterId && Equals(Gateway,other.Gateway);
        internal static int Select(List<PhoneNetwork> options,PhoneNetwork previous)
        {
            if(previous==null)return 0;
            int same=options.FindIndex(x=>x.SameLink(previous));
            if(same>=0)return same;
            if(!string.IsNullOrEmpty(previous.AdapterId))
                return Math.Max(0,options.FindIndex(x=>x.AdapterId==previous.AdapterId));
            return 0;
        }
        internal static List<PhoneNetwork> Available()
        {
            var networks=new List<PhoneNetwork>();
            foreach(var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                try
                {
                    bool wifi=n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211;
                    if(n.OperationalStatus!=OperationalStatus.Up || (!wifi &&
                        n.NetworkInterfaceType!=NetworkInterfaceType.Ethernet &&
                        n.NetworkInterfaceType!=NetworkInterfaceType.GigabitEthernet &&
                        n.NetworkInterfaceType!=NetworkInterfaceType.FastEthernetT))continue;
                    var props=n.GetIPProperties();
                    var gateway=props.GatewayAddresses.Select(g=>g.Address).FirstOrDefault(ip=>
                        ip.AddressFamily==AddressFamily.InterNetwork && !ip.Equals(IPAddress.Any));
                    string label=(n.Name+" "+n.Description).ToLowerInvariant();
                    bool virtualAdapter=new[]{"virtual","vmware","vpn","tap-windows","hyper-v","tailscale","wintun","虚拟"}
                        .Any(label.Contains);
                    foreach(var a in props.UnicastAddresses)
                    {
                        if(!Local(a.Address) || a.IPv4Mask==null || a.IPv4Mask.Equals(IPAddress.Any))continue;
                        bool hosted=gateway==null && (label.Contains("wi-fi direct") ||
                            label.Contains("hosted network") || label.Contains("承载网络"));
                        networks.Add(new PhoneNetwork{ Name=n.Name,AdapterId=n.Id,Address=a.Address,Mask=a.IPv4Mask,
                            Gateway=gateway,IsWifi=wifi && !virtualAdapter,IsHosted=hosted,
                            Priority=(virtualAdapter?8:0)+(gateway!=null?0:4)+(wifi?0:2) });
                    }
                }
                catch(NetworkInformationException){}
            }
            // Keep manually selectable links, including Windows mobile hotspots.
            return networks.OrderBy(x=>x.Priority).GroupBy(x=>x.Address).Select(g=>g.First()).ToList();
        }
    }

    internal sealed class PhoneTransfer : IDisposable
    {
        static readonly Lazy<Assembly> qr=new Lazy<Assembly>(()=>{
            using(var s=typeof(PhoneTransfer).Assembly.GetManifestResourceStream("PhoneQrLibrary"))
            using(var b=new MemoryStream()){s.CopyTo(b);return Assembly.Load(b.ToArray());}
        });
        static readonly Lazy<string> page=new Lazy<string>(()=>{
            using(var s=typeof(PhoneTransfer).Assembly.GetManifestResourceStream("PhoneUpload"))
            using(var r=new StreamReader(s))return r.ReadToEnd();
        });
        internal static BitmapSource Code(string text)
        {
            // Load only when the editor is asked to receive. No QR data leaves this process.
            var lib=qr.Value;
            var writer=lib.GetType("ZXing.QrCode.QRCodeWriter",true);
            var format=lib.GetType("ZXing.BarcodeFormat",true);
            var method=writer.GetMethod("encode",new[]{typeof(string),format,typeof(int),typeof(int)});
            var matrix=method.Invoke(Activator.CreateInstance(writer),new object[]{text,Enum.Parse(format,"QR_CODE"),0,0});
            var index=matrix.GetType().GetProperty("Item",new[]{typeof(int),typeof(int)});
            int size=(int)matrix.GetType().GetProperty("Width").GetValue(matrix);
            int scale=Math.Max(4,420/size),width=size*scale;
            var pixels=new byte[width*width];
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
                if(!(bool)index.GetValue(matrix,new object[]{x,y}))
                    for(int row=0;row<scale;row++)for(int col=0;col<scale;col++)
                        pixels[(y*scale+row)*width+x*scale+col]=255;
            var image=BitmapSource.Create(width,width,96,96,PixelFormats.Gray8,null,pixels,width);
            image.Freeze();return image;
        }

        readonly TcpListener server;
        readonly PhoneNetwork network;
        readonly object gate=new object();
        readonly HashSet<TcpClient> clients=new HashSet<TcpClient>();
        readonly string host,secret;
        readonly Func<PhoneTransfer,JournalAttachment,string> receive;
        readonly Action<PhoneTransfer,string> report;
        readonly Timer expiry;
        internal readonly DateTime Deadline;
        internal string Endpoint=>host;
        internal readonly int Port;
        internal string Url=>"http://"+host+"/#"+secret;
        internal bool Closed=>closed;
        volatile bool closed;
        int sending;
        volatile bool finishing;
        long lastSeen;
        internal volatile int RemainingSlots=JournalMedia.MaxCount;
        internal bool Quiet => Connected && !Busy &&
            DateTime.UtcNow.Ticks-Interlocked.Read(ref lastSeen)>TimeSpan.FromSeconds(48).Ticks;
        internal bool Finishing => finishing || (Busy && DateTime.UtcNow>=Deadline);
        internal bool Busy=>Volatile.Read(ref sending)!=0;
        internal PhoneTransfer(PhoneNetwork address,Func<PhoneTransfer,JournalAttachment,string> receive,
            Action<PhoneTransfer,string> report, int seconds=600)
            :this(address,receive,report,seconds,0) {}

        // Keep one listener, bound to the selected interface only. On an explicit
        // same-network retry, try a different HTTP port without touching system settings.
        internal static TcpListener Bind(IPAddress address,int previousPort)
        {
            if(previousPort>0)
            {
                var ports=new[]{8080,8081,8888};
                int first=Array.IndexOf(ports,previousPort)+1;
                for(int i=0;i<ports.Length;i++)
                {
                    int candidate=ports[(first+i)%ports.Length];
                    if(candidate==previousPort)continue;
                    try {return ListenAt(candidate);}
                    catch(SocketException e) when(e.SocketErrorCode==SocketError.AddressAlreadyInUse ||
                        e.SocketErrorCode==SocketError.AccessDenied) { }
                }
            }
            return ListenAt(0);
            TcpListener ListenAt(int port)
            {
                var listener=new TcpListener(address,port);
                try
                {
                    listener.ExclusiveAddressUse=true;
                    listener.Start(8);
                    return listener;
                }
                catch { listener.Stop();throw; }
            }
        }
        internal PhoneTransfer(PhoneNetwork address,Func<PhoneTransfer,JournalAttachment,string> receive,
            Action<PhoneTransfer,string> report,int seconds,int previousPort)
        {
            this.receive=receive;this.report=report;
            network=address; Pairing=new PhonePairing(address);
            var bytes=new byte[24];
            using(var gen=RandomNumberGenerator.Create())gen.GetBytes(bytes);
            secret=Convert.ToBase64String(bytes).Replace('+','-').Replace('/','_');
            server=Bind(address.Address,previousPort);
            Port=((IPEndPoint)server.LocalEndpoint).Port;
            host=server.LocalEndpoint.ToString();
            Deadline=DateTime.UtcNow.AddSeconds(seconds);
            expiry=new Timer(_=>Expire(),null,seconds*1000,Timeout.Infinite);
            _=Listen();
        }
        // A ten-minute code cannot start a new transfer after its deadline.
        // Finish the single authenticated upload already in progress, bounded
        // by both the normal idle timeout and a hard five-minute cutoff.
        void Expire()
        {
            lock(gate)
            {
                if(closed)return;
                if(!Busy || finishing){Dispose();return;}
                finishing=true;
                server.Stop();
                expiry.Change(300000,Timeout.Infinite);
            }
        }
        public void Dispose()
        {
            lock(gate)
            {
                if(closed)return;
                closed=true;expiry?.Dispose();server.Stop();
                foreach(var c in clients)c.Close();
            }
        }

        // Test only this process's own bound endpoint. Do not follow redirects,
        // use the system proxy, or count this request as an incoming phone.
        internal async Task<bool> CheckLocal()
        {
            if(closed)return false;
            try
            {
                using(var client=new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler
                { UseProxy=false,AllowAutoRedirect=false,UseCookies=false }){Timeout=TimeSpan.FromSeconds(3)})
                using(var req=new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get,"http://"+host+"/check"))
                {
                    if(!IPAddress.IsLoopback(network.Address) &&
                        !PhoneNetwork.Available().Any(x=>x.SameLink(network)))return false;
                    using(var reply=await client.SendAsync(req).ConfigureAwait(false))
                        return !closed && reply.StatusCode==HttpStatusCode.OK &&
                            await reply.Content.ReadAsStringAsync().ConfigureAwait(false)=="yst-ready";
                }
            }
            catch(Exception) {return false;}
        }
        internal readonly PhonePairing Pairing;
        internal volatile bool PageOpened, InvalidLink, Connected, Reached, HttpsAttempt;
        void Paired()
        {
            Interlocked.Exchange(ref lastSeen,DateTime.UtcNow.Ticks);
            InvalidLink=false;
            if(Connected)return;
            Connected=true;
            report(this,"手机已连接，请在手机上选择照片或视频。");
        }
        int SecondsLeft => Math.Max(0,(int)Math.Ceiling((Deadline-DateTime.UtcNow).TotalSeconds));
        async Task Listen()
        {
            try
            {
                while(!closed && !finishing)
                {
                    TcpClient c;
                    try { c=await server.AcceptTcpClientAsync().ConfigureAwait(false); }
                    catch(SocketException e) when(!closed && (e.SocketErrorCode==SocketError.ConnectionReset ||
                        e.SocketErrorCode==SocketError.ConnectionAborted)) {continue;}
                    try
                    {
                        var peer=(c.Client.RemoteEndPoint as IPEndPoint)?.Address;
                        lock(gate)
                        {
                            if(closed || finishing || clients.Count>=8 || peer==null || !Pairing.MayOpen(peer,DateTime.UtcNow))
                            {c.Close();continue;}
                            if(!peer.Equals(network.Address))Reached=true;
                            clients.Add(c);
                        }
                        _=Task.Run(()=>Serve(c,peer));
                    }
                    catch(SocketException) { c.Close(); }
                    catch(ObjectDisposedException) { c.Close(); }
                }
            }
            catch { if(!finishing)Dispose(); }
        }
        static async Task Reply(NetworkStream stream,int status,string text,bool html=false,int seconds=-1,int slots=-1)
        {
            var bytes=Encoding.UTF8.GetBytes(text);
            var header=Encoding.ASCII.GetBytes("HTTP/1.1 "+status+(status==200?" OK":status==202?" Accepted":" Error")+
                "\r\nContent-Type: "+(html?"text/html":"text/plain")+"; charset=utf-8\r\nContent-Length: "+bytes.Length+
                (slots>=0?"\r\nX-Remaining-Slots: "+slots.ToString(System.Globalization.CultureInfo.InvariantCulture):"")+
                (seconds>=0?"\r\nX-Remaining-Seconds: "+seconds.ToString(System.Globalization.CultureInfo.InvariantCulture):"")+
                "\r\nCache-Control: no-store\r\nConnection: close\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff"+
                "\r\nContent-Security-Policy: default-src 'none'; connect-src 'self'; img-src blob: data:; media-src blob:; script-src 'unsafe-inline'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'\r\n\r\n");
            await stream.WriteAsync(header,0,header.Length).ConfigureAwait(false);
            await stream.WriteAsync(bytes,0,bytes.Length).ConfigureAwait(false);
        }
        async Task Serve(TcpClient c,IPAddress peer)
        {
            string temp=null;
            bool taken=false;
            try
            {
                using(var timeout=new Timer(_=>c.Close(),null,10000,Timeout.Infinite))
                using(var stream=c.GetStream())
                {
                    var buf=new byte[65536];int n=0,end=-1;
                    while(end<0 && n<12288)
                    {
                        int read=await stream.ReadAsync(buf,n,12288-n).ConfigureAwait(false);
                        if(read==0)return;
                        if(n+read>=3 && buf[0]==0x16 && buf[1]==0x03 && buf[2]<=0x04)
                        {
                            if(!peer.Equals(network.Address))HttpsAttempt=true;
                            return;
                        }
                        for(int i=Math.Max(0,n-3);i+3<n+read;i++)
                            if(buf[i]==13 && buf[i+1]==10 && buf[i+2]==13 && buf[i+3]==10){end=i+4;break;}
                        n+=read;
                    }
                    if(end<0)return;
                    var lines=Encoding.ASCII.GetString(buf,0,end-4).Split(new[]{"\r\n"},StringSplitOptions.None);
                    var fields=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                    foreach(var line in lines.Skip(1))
                    {
                        int pos=line.IndexOf(':');
                        if(pos<=0 || fields.ContainsKey(line.Substring(0,pos)))return;
                        fields.Add(line.Substring(0,pos),line.Substring(pos+1).Trim());
                    }
                    string Header(string key)=>fields.TryGetValue(key,out var v)?v:"";
                    if(Header("Host")!=host || fields.ContainsKey("Transfer-Encoding") ||
                        fields.ContainsKey("Origin") && Header("Origin")!="http://"+host)
                    {await Reply(stream,403,"连接无效").ConfigureAwait(false);return;}
                    if(lines[0]=="GET /check HTTP/1.1" && peer.Equals(network.Address))
                    {await Reply(stream,200,"yst-ready").ConfigureAwait(false);return;}
                    if(!Pairing.MayOpen(peer,DateTime.UtcNow) || closed || finishing || SecondsLeft<=0)
                    {await Reply(stream,410,"请重新扫码").ConfigureAwait(false);return;}
                    // Some in-app scanners append tracking parameters. Ignore
                    // them only for the landing page, never for authentication.
                    if(lines[0]=="GET / HTTP/1.1" || (lines[0].StartsWith("GET /?",StringComparison.Ordinal) &&
                        lines[0].EndsWith(" HTTP/1.1",StringComparison.Ordinal)))
                    {
                        await Reply(stream,200,page.Value,true).ConfigureAwait(false);
                        PageOpened=true;
                        return;
                    }
                    bool ready=lines[0]=="GET /ready HTTP/1.1";
                    if(!ready && lines[0]!="POST /media HTTP/1.1")
                    {await Reply(stream,404,"地址无效").ConfigureAwait(false);return;}
                    if(Header("X-Session")!=secret)
                    {
                        if(!Connected)InvalidLink=true;
                        await Reply(stream,403,"请重新扫码").ConfigureAwait(false);
                        return;
                    }
                    if(!Pairing.Allowed(peer))
                    {
                        var ask=ready?Pairing.Ask(peer,DateTime.UtcNow):null;
                        if(ask!=null)await Reply(stream,202,ask.Digits).ConfigureAwait(false);
                        else await Reply(stream,403,"请先在电脑允许本次连接，再重新扫码").ConfigureAwait(false);
                        return;
                    }
                    if(ready)
                    {
                        await Reply(stream,200,"ok",seconds:SecondsLeft,slots:RemainingSlots).ConfigureAwait(false);
                        Paired();
                        return;
                    }
                    var name=Uri.UnescapeDataString(Header("X-Filename"));
                    if(!Data.Filled(name) || name.Length>200 || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
                        name.Any(ch=>ch=='\u202e'||ch=='\u202d') || name!=name.Trim())
                    {await Reply(stream,400,"文件名无效，请改名后重试").ConfigureAwait(false);return;}
                    var ext=Path.GetExtension(name).ToLowerInvariant();
                    if(!JournalMedia.ValidFile(new string('a',64)+ext))
                    {await Reply(stream,415,"请选择 JPG、PNG、GIF、BMP、MP4、MOV 或 WMV").ConfigureAwait(false);return;}
                    bool video=JournalMedia.Video(name);
                    if(!int.TryParse(Header("Content-Length"),out int size) || size<=0 || n-end>size ||
                       size>(video?JournalMedia.VideoLimit:JournalMedia.ImageLimit))
                    {await Reply(stream,413,video?"视频不能超过 100 MB":"图片不能超过 20 MB").ConfigureAwait(false);return;}
                    if(Interlocked.CompareExchange(ref sending,1,0)!=0)
                    {await Reply(stream,409,"正在接收另一个文件，请稍后再试").ConfigureAwait(false);return;}
                    taken=true;
                    if(closed || finishing || SecondsLeft<=0)
                    {await Reply(stream,410,"请重新扫码").ConfigureAwait(false);return;}
                    Paired();
                    report(this,"正在接收 "+name);
                    timeout.Change(35000,Timeout.Infinite);
                    temp=Path.Combine(Path.GetTempPath(),"yst-phone-"+Guid.NewGuid().ToString("N")+ext);
                    using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
                    {
                        int total=n-end;
                        if(total>0)await file.WriteAsync(buf,end,total).ConfigureAwait(false);
                        int last=0;
                        while(total<size)
                        {
                            int read=await stream.ReadAsync(buf,0,Math.Min(buf.Length,size-total)).ConfigureAwait(false);
                            if(read==0)throw new EndOfStreamException();
                            timeout.Change(35000,Timeout.Infinite);
                            await file.WriteAsync(buf,0,read).ConfigureAwait(false);
                            total+=read;
                            if(total*100L/size>=last+5){last=(int)(total*100L/size);report(this,"正在接收 "+last+"% · "+name);}
                        }
                    }
                    JournalAttachment item;
                    try {item=JournalMedia.Prepare(temp);}
                    catch
                    {
                        report(this,"文件格式不支持或内容不完整。");
                        await Reply(stream,415,"文件格式不支持或已损坏").ConfigureAwait(false);return;
                    }
                    item.Name=name;
                    if(closed)return;
                    var error=receive(this,item);
                    if(error==null)temp=null;
                    Interlocked.Exchange(ref lastSeen,DateTime.UtcNow.Ticks);
                    // Do not leave the next small file competing with the
                    // previous connection's close after a completed upload.
                    lock(gate)
                    {
                        if(!finishing && SecondsLeft>1)
                        {
                            Interlocked.Exchange(ref sending,0);
                            taken=false;
                        }
                    }
                    report(this,error??"已收到 "+name+"，保存手记后会留在电脑上。");
                    await Reply(stream,error==null?200:409,error??"已加入电脑草稿",slots:RemainingSlots).ConfigureAwait(false);
                }
            }
            catch { if(taken && !closed)report(this,"传输中断，请在手机上重试。"); }
            finally
            {
                if(temp!=null)try {File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
                lock(gate)
                {
                    clients.Remove(c);
                    if(taken)
                    {
                        Interlocked.Exchange(ref sending,0);
                        if(finishing)Dispose();
                    }
                }
                c.Close();
            }
        }
    }
}
