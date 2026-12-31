using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;

namespace Journal
{
    [DataContract]
    public partial class Library
    {
        [DataMember(IsRequired = true)]
        public int Version = 1;
        [DataMember(EmitDefaultValue = false)]
        public List<Pick> Wishes = new List<Pick>();
        [DataMember(EmitDefaultValue = false)]
        public List<string> Favorites = new List<string>();
        [DataMember(EmitDefaultValue = false)]
        public Dictionary<string, List<string>> NineBoards = new Dictionary<string, List<string>>();
        public Dictionary<string, byte[]> NineCovers = new Dictionary<string, byte[]>();
        [DataMember(Name = "NineCovers", EmitDefaultValue = false)]
        Dictionary<string, byte[]> LegacyNineCovers { get => Data.CompactLibrary ? null : NineCovers; set { if (value != null) NineCovers = value; } }
        [DataMember(EmitDefaultValue = false)]
        Dictionary<string, string> NineCoverBase64
        {
            get => Data.CompactLibrary && NineCovers.Count != 0 ? NineCovers.ToDictionary(x => x.Key, x => Convert.ToBase64String(x.Value)) : null;
            set { if (value != null) NineCovers = value.ToDictionary(x => x.Key, x => Convert.FromBase64String(x.Value)); }
        }
        [OnDeserializing]
        void Defaults(StreamingContext c)
        {
            Plans = new Dictionary<Pick,WishPlan>();
            Shelves = new List<PersonalShelf>();
            Wishes = new List<Pick>();
            Favorites = new List<string>();
            NineBoards = new Dictionary<string, List<string>>();
            NineCovers = new Dictionary<string, byte[]>();
        }

        public Library Next() => new Library
        {
            Works = Works.ToList(),
            Wishes = Wishes.ToList(),
            Plans = new Dictionary<Pick,WishPlan>(Plans),
            Shelves = Shelves.Select(x=>x.Copy()).ToList(),
            Favorites = Favorites.ToList(),
            NineBoards = NineBoards.ToDictionary(pair => pair.Key, pair => pair.Value.ToList()),
            NineCovers = new Dictionary<string, byte[]>(NineCovers)
        };
        [DataMember(IsRequired = true)]
        public List<Work> Works = new List<Work>();
    }

    [DataContract]
    public class Work
    {
        [DataMember(IsRequired = true)]
        public string Id = Guid.NewGuid().ToString("N");
        [DataMember(EmitDefaultValue = false)]
        public string ShareOriginId;
        [DataMember(IsRequired = true)]
        public string Kind, Title, Date;
        [DataMember(EmitDefaultValue=false)] public bool Cinema, ReRelease;
        [DataMember]
        public string Creator, Form, Impression, Notes;
        [DataMember(EmitDefaultValue = false)]
        public List<JournalAttachment> Attachments;
        [DataMember(EmitDefaultValue = false)] public string RecordedAt;
        [DataMember(EmitDefaultValue = false)] public string RecordedOn;
        [DataMember(EmitDefaultValue = false)] public List<Experience> Experiences;
        [DataMember]
        public decimal? Score;
        [DataMember(EmitDefaultValue = false)]
        public Snapshot External;
        [DataMember(EmitDefaultValue = false)]
        public bool ChartLookupQueued;
        [DataMember(EmitDefaultValue = false)]
        public Reference ChartOrigin;
        [DataMember(EmitDefaultValue = false)]
        public Pick Discovered;
        [DataMember(IsRequired = true)]
        public List<Rating> Ratings = new List<Rating>();
        [DataMember(IsRequired = true)]
        public List<Clip> Clips = new List<Clip>();

        // The queue publishes a new work and replaces only its own fields. Notes,
        // histories and media are shared like all unchanged entries in Library.Next.
        internal Work WithLookup(bool pending,Snapshot result=null)
        {
            var copy=(Work)MemberwiseClone();
            copy.ChartLookupQueued=pending;
            if(result!=null)copy.External=result;
            return copy;
        }
    }

    [DataContract]
    public class Rating
    {
        [DataMember(IsRequired = true)]
        public string Site, Url, Date;
        [DataMember(IsRequired = true)]
        public decimal Value, Scale;
        [DataMember(EmitDefaultValue = false)]
        public string Via;
        [DataMember(EmitDefaultValue = false)]
        public string Edition;
        [DataMember(EmitDefaultValue = false)]
        public int? Votes;
        [DataMember(EmitDefaultValue = false)]
        public bool Selected;
    }

    [DataContract]
    public class Clip
    {
        [DataMember(IsRequired = true)]
        public string Site, Url, Kind, Text;
        [DataMember]
        public string Author, Title;
        [DataMember(EmitDefaultValue = false)]
        public string ContextAlbum, ContextSingle;
        public string ContextLabel => Data.Filled(ContextAlbum) ? "所属专辑《"+ContextAlbum+"》" :
            Data.Filled(ContextSingle) ? "单曲发行《"+ContextSingle+"》" : null;
        [DataMember(EmitDefaultValue = false)]
        public bool LinkOnly;
        [DataMember(EmitDefaultValue = false)]
        public bool Selected;
    }

    static class Data
    {
        public static readonly string[] Kinds =
        {
            "书籍",
            "影视",
            "音乐"
        };
        public static string Today
        {
            get
            {
                return DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
        }

        public static void Check(bool ok, string msg)
        {
            if (!ok)
                throw new InvalidDataException(msg);
        }

        public static bool Filled(string s)
        {
            return !string.IsNullOrWhiteSpace(s);
        }

        public static bool Day(string s)
        {
            DateTime t;
            return DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out t);
        }

        public static bool Link(string s)
        {
            Uri u;
            return Uri.TryCreate(s, UriKind.Absolute, out u) && (u.Scheme == "https" || u.Scheme == "http") && u.Host.Length > 0 && u.UserInfo.Length == 0;
        }

        public static decimal Number(string s, string label)
        {
            decimal n;
            Check(decimal.TryParse(new string((s ?? "").Trim().Select(c=>c=='．'?'.':c>='０' && c<='９'?(char)('0'+c-'０'):c).ToArray()), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out n), label + "请填写数字，例如 8.5。");
            return n;
        }

        public static bool OwnScore(decimal? s)
        {
            return !s.HasValue || (s >= 0 && s <= 10 && decimal.Round(s.Value, 1) == s.Value);
        }

        // Some legacy JSON imports can hold an isolated UTF-16 surrogate. Never
        // modify the stored text or let one damaged spelling abort a whole index.
        internal static string DisplayText(string value)
        {
            if (string.IsNullOrEmpty(value)) return value;
            char[] copy = null;
            for (int i = 0; i < value.Length; ++i)
            {
                char c = value[i];
                if (!char.IsSurrogate(c) && c != '\ufffe' && c != '\uffff') continue;
                if (char.IsSurrogatePair(value, i)) { ++i; continue; }
                if (copy == null) copy = value.ToCharArray();
                copy[i] = '\ufffd';
            }
            return copy == null ? value : new string(copy);
        }

        internal static string NormalizeText(string value, System.Text.NormalizationForm form)
        {
            if (string.IsNullOrEmpty(value)) return "";
            try { return value.Normalize(form); }
            catch (ArgumentException)
            {
                var clean = DisplayText(value);
                return clean == value ? value : clean.Normalize(form);
            }
        }

        public static string F(decimal n)
        {
            return n.ToString("0.############################", CultureInfo.InvariantCulture);
        }

        public static string ScoreText(decimal? s)
        {
            return s.HasValue ? s.Value.ToString("0.0", CultureInfo.InvariantCulture) : "未评分";
        }

        public static void Validate(Rating r)
        {
            Check(r != null && Filled(r.Site), "请填写评分平台。");
            Check(Link(r.Url), "评分出处须为完整的 http 或 https 链接。");
            Check(r.Scale > 0 && r.Value >= 0 && r.Value <= r.Scale, "平台评分须介于 0 和该平台的满分之间。");
            Check(!Filled(r.Via) || Link(r.Via), "转引出处的网址无效。");
            Check(r.Edition == null || r.Edition.Length <= 180, "评分版本说明过长。");
            Check(Day(r.Date), "评分记录日期请使用 YYYY-MM-DD 格式。");
        }

        public static void Validate(Clip c)
        {
            Check(c != null && Filled(c.Site) && Filled(c.Text), "精选评论需要平台名和摘录或摘要。");
            Check(c.Kind == "长评" || c.Kind == "短评", "请选择长评或短评。");
            Check(Link(c.Url), "评论出处须为完整的 http 或 https 链接。");
        }

        public static void Validate(Work w)
        {
            Guid id;
            Check(w != null && Guid.TryParseExact(w.Id, "N", out id) && Kinds.Contains(w.Kind) &&
                (w.ShareOriginId == null || Guid.TryParseExact(w.ShareOriginId, "N", out id)), "作品标识或类别无效。");
            Check(Filled(w.Title), "请填写作品名称。");
            // Validate the saved classification, never a mutable online guess.
            CinemaVisit.Validate(w.Kind,w.Form,w.Cinema,w.ReRelease);
            Check(Experience.ValidTime(w.Date), "体验时间可留空，或填写不超过100字的单行文字。");
            Check(OwnScore(w.Score), "我的评分范围是 0.0–10.0，最多一位小数。");
            Check(w.Ratings != null && w.Clips != null, "作品的来源列表不完整。");
            JournalMedia.Validate(w.Attachments);
            Experience.Validate(w.RecordedAt);
            Check(w.RecordedOn == null || Day(w.RecordedOn), "记录日期格式无效。");
            if (w.Experiences != null)
            {
                Check(w.Experiences.Count <= 10000, "单部作品记录过多。");
                foreach (var entry in w.Experiences)
                {
                    Experience.Validate(entry);
                    CinemaVisit.Validate(w.Kind,w.Form,entry.Cinema,entry.ReRelease);
                }
            }
            if (w.ChartOrigin != null)
                Check(Filled(w.ChartOrigin.Label) && w.ChartOrigin.Label.Length <= 600 && Filled(w.ChartOrigin.Site) && Link(w.ChartOrigin.Url), "榜单出处无效。");
            if (w.Discovered != null)
            {
                w.Discovered.Validate();
                Check(w.Discovered.Kind == w.Kind, "发现作品类别不一致。");
            }

            if (w.External != null)
                w.External.Validate(w.Kind);
            foreach (var r in w.Ratings)
                Validate(r);
            foreach (var c in w.Clips)
                Validate(c);
        }

        public static void Validate(Library l)
        {
            Check(l != null && l.Version == 1 && l.Works != null, "作品库格式无效或备份版本暂不支持。");
            Check(l.Wishes != null && l.Favorites != null && l.Favorites.All(Filled), "发现收藏不完整。");
            Check(l.NineBoards != null && l.NineBoards.All(pair => NineWorks.ValidBoard(pair.Key, pair.Value)), "九宫格清单不完整。");
            Check(l.NineCovers != null && l.NineCovers.All(pair => Filled(pair.Key) && pair.Value?.Length > 0 && pair.Value.Length <= 120000), "九宫格封面数据无效。");
            foreach (var p in l.Wishes)
            {
                Check(p != null, "待体验条目无效。");
                p.Validate();
            }

            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var w in l.Works)
            {
                Validate(w);
                Check(ids.Add(w.Id), "备份含有重复的记录标识。");
            }
            l.ValidatePlanning(ids);
        }

        static DataContractJsonSerializer Codec<T>()
        {
            return new DataContractJsonSerializer(typeof(T), new DataContractJsonSerializerSettings { MaxItemsInObjectGraph = int.MaxValue });
        }

        public static T Copy<T>(T value)
        {
            using (var s = new MemoryStream())
            {
                var codec = Codec<T>();
                // In-memory copies need no legacy byte-array expansion (covers and posters).
                var prior=CompactLibrary;
                try { CompactLibrary=true; codec.WriteObject(s, value); }
                finally { CompactLibrary=prior; }
                s.Position = 0;
                return (T)codec.ReadObject(s);
            }
        }

        public static Library Read(string path)
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan))
            {
                var l = (Library)Codec<Library>().ReadObject(f);
                Validate(l);
                return l;
            }
        }

        public static Library Load(string path)
        {
            try
            {
                return Read(path);
            }
            catch (FileNotFoundException)
            {
                Check(!File.Exists(path + ".bak"), "主库缺失，但存在上一版备份；请先恢复备份。");
                return new Library();
            }
            catch (DirectoryNotFoundException)
            {
                return new Library();
            }
        }

        internal static Library Recover(string path, string source, Func<Library,bool> confirm, out string quarantine)
        {
            quarantine = null;
            var backup = JournalBackup.Read(source);
            if (!confirm(backup)) return null;
            JournalBackup.Install(source, path, backup);
            var previous = path + ".damaged-" + Guid.NewGuid().ToString("N") + ".json";
            WriteLibrary(path, backup, previous, true);
            if (File.Exists(previous)) quarantine = previous;
            return backup;
        }

        [ThreadStatic] internal static bool CompactLibrary;

        // Keep atomic writes on the same volume without appending 37 characters to long paths.
        internal static string PendingFile(string path) => Path.Combine(Path.GetDirectoryName(path),Guid.NewGuid().ToString("N")+".tmp");

        internal static void CheckExtension(string path,string extension)
        {
            Check(string.Equals(Path.GetExtension(path),extension,StringComparison.OrdinalIgnoreCase),
                "请使用 "+extension+" 扩展名，避免覆盖其他格式的文件。");
        }

        internal static void AtomicExport(string destination, Action<Stream> write, string extension=null)
        {
            var path=Path.GetFullPath(destination);
            if(extension!=null)CheckExtension(path,extension);
            var temp=PendingFile(path);
            try
            {
                using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                { write(file); file.Flush(true); }
                if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
            }
            finally { if(File.Exists(temp))File.Delete(temp); }
        }

        public static void Write(string path, Library l, bool backup, bool compact = false) =>
            WriteLibrary(path, l, backup ? path + ".bak" : null, compact);

        static void WriteLibrary(string path, Library l, string previous, bool compact)
        {
            using (var prepared = PrepareLibrary(path,l,compact)) prepared.Commit(previous);
        }

        // The worker may validate and flush only a unique sibling of the live file.
        // Replacing the library and rotating its backup remain a single, explicit operation.
        internal sealed class PreparedLibrary : IDisposable
        {
            readonly string path;
            string temp;
            internal PreparedLibrary(string path,string temp) { this.path=path; this.temp=temp; }
            internal void Commit(string previous)
            {
                if (temp==null) throw new ObjectDisposedException(nameof(PreparedLibrary));
                if (File.Exists(path)) File.Replace(temp,path,previous);
                else File.Move(temp,path);
                temp = null;
            }
            public void Dispose()
            {
                if (temp==null) return;
                File.Delete(temp);
                temp = null;
            }
        }

        internal static PreparedLibrary PrepareLibrary(string path, Library l, bool compact)
        {
            Validate(l);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = PendingFile(path);
            var output = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536);
            try
            {
                using (output)
                {
                    var prior = CompactLibrary;
                    try { CompactLibrary = compact; Codec<Library>().WriteObject(output,l); }
                    finally { CompactLibrary = prior; }
                    output.Flush(true);
                }
                return new PreparedLibrary(path,temp);
            }
            catch
            {
                File.Delete(temp);
                throw;
            }
        }

        public static IEnumerable<Work> Query(Library l, string kind, string text, int sort, string form = WorkTypes.All)
            => new LibraryView(l).Find(kind, text, sort, form);

        public static string Subject(string s)
        {
            var m = Regex.Match((s ?? "").Trim(), @"^(?:https?://(?:bgm\.tv|bangumi\.tv|chii\.in)/subject/)?([1-9][0-9]{0,9})/?(?:[?#][^\s]*)?$", RegexOptions.IgnoreCase);
            Check(m.Success, "请填写 Bangumi 作品页链接（…/subject/数字）或纯数字条目 ID。");
            return m.Groups[1].Value;
        }
    }
}
