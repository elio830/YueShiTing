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
        internal static List<PhoneNetwork> Available()
        {
            var networks=new List<PhoneNetwork>();
            foreach(var n in NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up &&
                (n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211 || n.NetworkInterfaceType==NetworkInterfaceType.Ethernet ||
                 n.NetworkInterfaceType==NetworkInterfaceType.GigabitEthernet || n.NetworkInterfaceType==NetworkInterfaceType.FastEthernetT))
                .OrderByDescending(n=>n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211)
                .ThenBy(n=>n.Description.ToLowerInvariant().Contains("virtual")))
            {
                try
                {
                    foreach(var a in n.GetIPProperties().UnicastAddresses)
                        if(Local(a.Address) && a.IPv4Mask!=null && !a.IPv4Mask.Equals(IPAddress.Any) && !networks.Any(x=>x.Address.Equals(a.Address)))
                            networks.Add(new PhoneNetwork{Name=n.Name,Address=a.Address,Mask=a.IPv4Mask});
                }
                catch(NetworkInformationException){}
            }
            return networks;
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
        internal string Url=>"http://"+host+"/#"+secret;
        internal bool Closed=>closed;
        volatile bool closed;
        int sending;
        internal bool Busy=>Volatile.Read(ref sending)!=0;
        internal PhoneTransfer(PhoneNetwork address,Func<PhoneTransfer,JournalAttachment,string> receive,
            Action<PhoneTransfer,string> report, int seconds=600)
        {
            this.receive=receive;this.report=report;
            network=address;
            var bytes=new byte[24];
            using(var gen=RandomNumberGenerator.Create())gen.GetBytes(bytes);
            secret=Convert.ToBase64String(bytes).Replace('+','-').Replace('/','_');
            server=new TcpListener(address.Address,0);
            server.ExclusiveAddressUse=true;
            server.Start(8);
            host=server.LocalEndpoint.ToString();
            Deadline=DateTime.UtcNow.AddSeconds(seconds);
            expiry=new Timer(_=>Dispose(),null,seconds*1000,Timeout.Infinite);
            _=Listen();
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
        async Task Listen()
        {
            try
            {
                while(!closed)
                {
                    var c=await server.AcceptTcpClientAsync().ConfigureAwait(false);
                    lock(gate)
                    {
                        if(closed || clients.Count>=8 || !network.Accepts(((IPEndPoint)c.Client.RemoteEndPoint).Address))
                        {c.Close();continue;}
                        clients.Add(c);
                    }
                    _=Task.Run(()=>Serve(c));
                }
            }
            catch { Dispose(); }
        }
        static async Task Reply(NetworkStream stream,int status,string text,bool html=false)
        {
            var bytes=Encoding.UTF8.GetBytes(text);
            var header=Encoding.ASCII.GetBytes("HTTP/1.1 "+status+(status==200?" OK":" Error")+
                "\r\nContent-Type: "+(html?"text/html":"text/plain")+"; charset=utf-8\r\nContent-Length: "+bytes.Length+
                "\r\nCache-Control: no-store\r\nConnection: close\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff"+
                "\r\nContent-Security-Policy: default-src 'none'; connect-src 'self'; img-src blob: data:; media-src blob:; script-src 'unsafe-inline'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'\r\n\r\n");
            await stream.WriteAsync(header,0,header.Length).ConfigureAwait(false);
            await stream.WriteAsync(bytes,0,bytes.Length).ConfigureAwait(false);
        }
        async Task Serve(TcpClient c)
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
                    if(lines[0]=="GET / HTTP/1.1")
                    {await Reply(stream,200,page.Value,true).ConfigureAwait(false);return;}
                    if(Header("X-Session")!=secret || closed || DateTime.UtcNow>=Deadline)
                    {await Reply(stream,403,"请重新扫码").ConfigureAwait(false);return;}
                    if(lines[0]=="GET /ready HTTP/1.1")
                    {report(this,"手机已连接，请在手机上选择照片或视频。");await Reply(stream,200,"ok").ConfigureAwait(false);return;}
                    if(lines[0]!="POST /media HTTP/1.1"){await Reply(stream,404,"地址无效").ConfigureAwait(false);return;}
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
                    if(closed || DateTime.UtcNow>=Deadline)return;
                    var error=receive(this,item);
                    if(error==null)temp=null;
                    Interlocked.Exchange(ref sending,0);taken=false;
                    report(this,error??"已收到 "+name+"，保存手记后会留在电脑上。");
                    await Reply(stream,error==null?200:409,error??"已加入电脑草稿").ConfigureAwait(false);
                }
            }
            catch { if(taken && !closed)report(this,"传输中断，请在手机上重试。"); }
            finally
            {
                if(temp!=null)try {File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
                if(taken)Interlocked.Exchange(ref sending,0);
                lock(gate)clients.Remove(c);
                c.Close();
            }
        }
    }
}
