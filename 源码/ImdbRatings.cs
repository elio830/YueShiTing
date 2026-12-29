using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Journal
{
    static partial class Catalog
    {
        // The public build only reads an existing local ratings file.
        static readonly SemaphoreSlim imdbRead = new SemaphoreSlim(1, 1);
        static readonly Dictionary<string, Rating> recentImdb = new Dictionary<string, Rating>();
        static string recentImdbPath;
        static long recentImdbSize;
        static DateTime recentImdbStamp;

        static async Task Imdb(Snapshot s, CancellationToken t)
        {
            var a = await ImdbMany(new[] { s.Item.Imdb }, t).ConfigureAwait(false);
            s.Scores.AddRange(a.Values);
        }

        // Never pass cached objects to snapshots that can be edited independently.
        static Rating ImdbRow(Rating row)=>new Rating {
            Site=row.Site,Url=row.Url,Date=row.Date,Scale=row.Scale,Value=row.Value,Votes=row.Votes
        };

        static long ImdbNumber(string id)
        {
            long value=1;
            for(int i=2;i<id.Length;i++)value=value*10+id[i]-'0';
            return value;
        }

        static void ScanImdb(FileInfo info,Dictionary<long,string> wanted,
            Dictionary<string,Rating> found,CancellationToken t)
        {
            var day=info.LastWriteTime.ToString("yyyy-MM-dd");
            using(var f=info.OpenRead())
            using(var gz=new GZipStream(f,CompressionMode.Decompress))
            {
                var buf=new byte[65536];
                int carry=0;
                while(wanted.Count>0)
                {
                    t.ThrowIfCancellationRequested();
                    int read=gz.Read(buf,carry,buf.Length-1-carry);
                    if(read==0 && carry==0)break;
                    int size=carry+read;
                    if(read==0)buf[size++]=(byte)'\n';
                    int start=0;
                    for(int i=0;i<size;i++)
                    {
                        if(buf[i]!='\n')continue;
                        int p=start;
                        start=i+1;
                        if(i-p<12 || buf[p]!='t' || buf[p+1]!='t')continue;
                        long number=1;
                        p+=2;
                        int end=p+12;
                        while(p<i && p<end && buf[p]>='0' && buf[p]<='9')
                            number=number*10+buf[p++]-'0';
                        if(p>=i || buf[p]!='\t' || !wanted.TryGetValue(number,out string id))continue;
                        string[] fields=Encoding.ASCII.GetString(buf,p+1,i-p-1).Split('\t');
                        decimal? value=fields.Length==2 ? Num(fields[0]) : null;
                        if(!(value>=0 && value<=10))continue;
                        found[id]=new Rating {
                            Site="IMDb",Url="https://www.imdb.com/title/"+id+"/",
                            Value=value.Value,Scale=10,Date=day,Votes=Count(fields[1])
                        };
                        wanted.Remove(number);
                        if(wanted.Count==0)return;
                    }
                    carry=size-start;
                    Data.Check(carry<buf.Length-1,"评分行过长");
                    if(carry>0)Buffer.BlockCopy(buf,start,buf,0,carry);
                }
            }
        }

        internal static async Task<Dictionary<string, Rating>> ImdbMany(IEnumerable<string> ids, CancellationToken t)
        {
            t.ThrowIfCancellationRequested();
            var found=new Dictionary<string, Rating>();
            var wanted=ids.Where(v=>Is(v,@"\Att[0-9]{6,12}\z")).Distinct().ToDictionary(ImdbNumber);
            if(wanted.Count==0)return found;
            var file=Path.Combine(CacheDir,"imdb-ratings.tsv.gz");
            await imdbRead.WaitAsync(t).ConfigureAwait(false);
            try
            {
                var info=new FileInfo(file);
                if(!info.Exists)return found;
                if(recentImdbPath!=info.FullName || recentImdbSize!=info.Length || recentImdbStamp!=info.LastWriteTimeUtc)
                {
                    recentImdb.Clear();
                    recentImdbPath=info.FullName;
                    recentImdbSize=info.Length;
                    recentImdbStamp=info.LastWriteTimeUtc;
                }
                foreach(var pair in wanted.ToArray())
                {
                    if(!recentImdb.TryGetValue(pair.Value,out var hit))continue;
                    if(hit!=null)found[pair.Value]=ImdbRow(hit);
                    wanted.Remove(pair.Key);
                }
                if(wanted.Count==0)return found;
                var missing=wanted.Values.ToArray();
                await Task.Run(()=>ScanImdb(info,wanted,found,t),t).ConfigureAwait(false);
                t.ThrowIfCancellationRequested();
                foreach(string id in missing)
                {
                    if(recentImdb.Count>=512)recentImdb.Clear();
                    recentImdb[id]=found.TryGetValue(id,out var hit)?ImdbRow(hit):null;
                }
                return found;
            }
            finally { imdbRead.Release(); }
        }
    }
}
