using System;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace Journal
{
    // Off by default. The QR secret is still required. The four digits only
    // identify the pending request on the two screens, never authorize a POST.
    internal sealed class PhonePairing
    {
        internal sealed class Request
        {
            internal readonly IPAddress Address;
            internal readonly string Digits;
            internal readonly DateTime Until;
            internal Request(IPAddress address, DateTime until)
            {
                Address=address;
                Until=until;
                var bytes=new byte[2];
                using(var random=RandomNumberGenerator.Create())random.GetBytes(bytes);
                Digits=(BitConverter.ToUInt16(bytes,0)%10000).ToString("D4",CultureInfo.InvariantCulture);
            }
        }

        readonly object gate=new object();
        readonly PhoneNetwork network;
        DateTime window;
        Request request;
        IPAddress approved;
        internal volatile bool OtherSubnet;
        internal PhonePairing(PhoneNetwork network) { this.network=network; }
        internal void Begin(DateTime now)
        {
            lock(gate)
            {
                if(approved!=null)return;
                window=now.AddSeconds(60);
                request=null;
            }
        }
        internal Request Pending(DateTime now)
        {
            lock(gate)return now<window?request:null;
        }
        internal int Remaining(DateTime now)
        {
            lock(gate)return (int)Math.Ceiling(Math.Max(0,(window-now).TotalSeconds));
        }
        internal void Cancel()
        {
            lock(gate){window=DateTime.MinValue;request=null;}
        }
        internal bool Approve(Request displayed,DateTime now)
        {
            lock(gate)
            {
                if(displayed==null || !ReferenceEquals(displayed,request) || now>=window || now>=displayed.Until)return false;
                approved=displayed.Address;request=null;window=DateTime.MinValue;
                return true;
            }
        }
        internal bool AlternateActive { get { lock(gate)return approved!=null; } }
        internal bool Allowed(IPAddress ip)
        {
            if(network.Accepts(ip))return true;
            lock(gate)return approved!=null && approved.Equals(ip);
        }
        bool Candidate(IPAddress ip) => !IPAddress.IsLoopback(network.Address) &&
            PhoneNetwork.Local(network.Address) && ip.AddressFamily==AddressFamily.InterNetwork &&
            PhoneNetwork.Local(ip) && !network.Accepts(ip);
        internal bool MayOpen(IPAddress ip, DateTime now)
        {
            if(Allowed(ip))return true;
            if(!Candidate(ip))return false;
            OtherSubnet=true;
            lock(gate)return now<window && (request==null || request.Address.Equals(ip));
        }
        // Called only after validating the Host, Origin and the full session secret.
        internal Request Ask(IPAddress ip,DateTime now)
        {
            if(!Candidate(ip))return null;
            lock(gate)
            {
                if(now>=window || approved!=null)return null;
                if(request==null)request=new Request(ip,window);
                return request.Address.Equals(ip)?request:null;
            }
        }
    }
}
