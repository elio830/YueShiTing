using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Journal
{
    [DataContract]
    public partial class Pick
    {
        [DataMember]
        public string Title, Kind, Form, By, Year, Local, Imdb, Url;
        [DataMember(EmitDefaultValue = false)]
        public MatchItem Item;
        internal string ImportedScore, ImportedSource;
        internal string[] DirectoryAliases; // Search hints only, excluded from identity, ratings and persistence.
        public Rating Initial; // public preview from the creator directory; not persisted
        [DataMember(EmitDefaultValue = false)]
        public bool ReferenceTitle;
        [DataMember(EmitDefaultValue = false)]
        public bool PublishedLocalTitle;
        public string Display => ChineseTitles.Caption(this);

        public static Pick From(MatchItem m) => new Pick
        {
            Title = Data.Filled(m.Original) ? m.Original : m.Name,
            Local = m.Kind != "音乐" && Data.Filled(m.ChineseName) ? m.ChineseName : m.Name,
            Kind = m.Kind,
            Form = m.Form,
            By = m.Who,
            Year = m.Year,
            Imdb = m.Imdb,
            Url = Catalog.RecordingUrl(m) ?? m.Page,
            Item = m
        };
        public static Pick From(Work w)
        {
            var p = w.Discovered ?? (w.External?.Item != null ? From(w.External.Item) : new Pick
                { Title = w.Title, Kind = w.Kind, By = w.Creator });
            var form = WorkTypes.Normalize(w.Kind, w.Form);
            if (form == WorkTypes.Musical && WorkTypes.Normalize(p.Kind, p.Form) != WorkTypes.Musical)
                return new Pick { Title = w.Title, Kind = w.Kind, Form = form, By = w.Creator };
            if (form == null || form == WorkTypes.Normalize(p.Kind, p.Form)) return p;
            var corrected = (Pick)p.MemberwiseClone();
            corrected.Form = form;
            return corrected;
        }
        public void Validate()
        {
            Data.Check(Data.Kinds.Contains(Kind) && Data.Filled(Title) && (!Data.Filled(Imdb) || Regex.IsMatch(Imdb, @"^tt\d{6,12}$")) && (!Data.Filled(Url) || Data.Link(Url)), "发现条目不完整。");
            Item?.Validate(Kind);
        }

        public static string Norm(string s) => Regex.Replace(Data.NormalizeText(s, NormalizationForm.FormKD).ToLowerInvariant(), @"[\p{M}\p{P}\p{Z}\s]", "");
        static string Creator(string s)
        {
            var k = Norm(s);
            return new[]
            {
                "吕美特",
                "卢梅特",
                "西德尼吕美特",
                "西德尼卢梅特",
                "西德尼鲁迈特"
            }.Contains(k) ? "sidneylumet" : k;
        }

        public bool Track => Form == "单曲";
        public bool Album => Form == "专辑" || Form == "音乐专辑";

        internal string ReleaseGroup
        {
            get
            {
                if (Kind != "音乐") return null;
                const string prefix = "https://musicbrainz.org/release-group/";
                var value = Item?.MusicGroup;
                if (value == null && (Album || Track || Form == "EP") && Url?.StartsWith(prefix, StringComparison.Ordinal) == true)
                    value = Url.Substring(prefix.Length).TrimEnd('/');
                return Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty ? id.ToString("D") : null;
            }
        }

        internal IEnumerable<string> MatchKeys()
        {
            if (Data.Filled(Item?.Key)) yield return "k:" + Item.Key;
            var subject = SubjectKey();
            if (subject != null && subject != Item?.Key) yield return "k:" + subject;
            foreach (var id in OtherIds())
                if (Data.Filled(id) && id != subject && id != Item?.Key) yield return "k:" + id;
            foreach (var title in new[] { Title, Local }.Concat(Item?.Aliases ?? new string[0]).Where(Data.Filled))
                yield return "t:" + Norm(title);
        }

        public bool Same(Pick b)
        {
            if (b == null || Kind != b.Kind || WorkTypes.ConflictingForms(Kind, Form, b.Form))
                return false;
            if (ByIdentity(b) is bool same) return same;
            if (Kind == "影视" && Data.Filled(Year) && Data.Filled(b.Year) && Year != b.Year)
                return false;
            var titles = new[]
            {
                Title,
                Local
            }.Concat(Item?.Aliases ?? new string[0]).Where(Data.Filled).Select(Norm);
            bool name = titles.Intersect(new[] { b.Title, b.Local }.Concat(b.Item?.Aliases ?? new string[0]).Where(Data.Filled).Select(Norm)).Any();
            return name && Data.Filled(By) && Data.Filled(b.By) && (Creator(By) == Creator(b.By) ||
                Kind=="音乐" && Catalog.PerformerMatches(By,b.By));
        }
    }

    class Selection
    {
        public string Id, Kind, Form, Name, Site, Edition, Rule, Url, ArchiveUrl;
        public bool Featured;
        internal string ImportedDigest;
        public List<KeyValuePair<string, Pick>> Rows = new List<KeyValuePair<string, Pick>>();
        public string Label => Site + " · " + Edition + " · " + Name;
    }

    static partial class Shelves
    {
        static readonly List<Selection> builtin = Read();
        static volatile Selection[] imported = Array.Empty<Selection>();
        public static IEnumerable<Selection> All => builtin.Concat(imported);
        internal static IEnumerable<Selection> Imported => imported;
        internal static IEnumerable<Selection> Builtin => builtin;
        static string ImportDirectory(string libraryPath) => Path.Combine(Path.GetDirectoryName(libraryPath), "导入榜单");
        public static IEnumerable<Selection> Public => All.Where(x => x.Featured);
        public static IEnumerable<Selection> Gallery(bool onlyFavorites, ICollection<string> favorites) =>
            onlyFavorites ? All.Where(s => s.Id != "lumet" && favorites.Contains(s.Id)) : Public;
        public static Selection Lumet => All.First(x => x.Id == "lumet");

        static List<Selection> Read()
        {
            var a = new List<Selection>();
            foreach (var resource in new[] { "Selections", "ClassicCharts" })
            using (var r = new StreamReader(Assets.Open(resource)))
            {
                string l;
                Selection s = null;
                while ((l = r.ReadLine()) != null)
                {
                    var x = l.Split('\t');
                    if (x[0] == "@")
                    {
                        s = new Selection
                        {
                            Id = x[1],
                            Kind = x[2],
                            Form = x[3],
                            Name = x[4],
                            Site = x[5],
                            Edition = x[6],
                            Rule = x[7],
                            Url = x[8],
                            ArchiveUrl = x.Length > 9 ? x[9] : null,
                            Featured = resource == "ClassicCharts" || x[1] == "bfi22"
                        };
                        a.Add(s);
                    }
                    else if (x[0] == "+")
                    {
                        var pick = new Pick { Kind = s.Kind, Form = s.Form, Title = x[2], By = x[3], Year = x[4], Local = x[5], Imdb = x[6], Url = x[7], ReferenceTitle = x.Length > 8 && x[8] == "参考译名", PublishedLocalTitle = resource == "ClassicCharts" && Data.Filled(x[5]) };
                        if (x.Length == 12)
                        {
                            string via = s.ArchiveUrl ?? s.Url;
                            pick.Initial = new Rating { Site = s.Id == "imdb250" ? "IMDb" : "豆瓣", Scale = 10,
                                Value = decimal.Parse(x[9], System.Globalization.CultureInfo.InvariantCulture),
                                Votes = int.TryParse(x[10], out var votes) ? (int?)votes : null, Date = x[11],
                                Url = Data.Filled(pick.Url) ? pick.Url : via, Via = via };
                        }
                        s.Rows.Add(new KeyValuePair<string, Pick>(x[1], pick));
                    }
                }
            }

            return a;
        }

        internal static Selection ReadImported(string path)
        {
            var fi = new FileInfo(path);
            Data.Check(fi.Exists && fi.Length <= 1024 * 1024, "请选择一份不超过 1 MiB 的榜单 TSV。");
            byte[] bytes = File.ReadAllBytes(path);
            Data.Check(bytes.Length <= 1024 * 1024, "请选择一份不超过 1 MiB 的榜单 TSV。");
            string[] lines;
            using (var stream = new MemoryStream(bytes))
            using (var reader = new StreamReader(stream, new UTF8Encoding(false, true)))
            {
                var rows = new List<string>();
                string line;
                while ((line = reader.ReadLine()) != null && rows.Count <= 2001) rows.Add(line);
                lines = rows.ToArray();
            }
            Data.Check(lines.Length > 1 && lines.Length <= 2001, "榜单需包含表头和 1–2000 部作品。");
            var h = lines[0].Split('\t');
            Data.Check(h.Length == 7 && h[0] == "阅视听榜单" && Data.Filled(h[1]) && Data.Filled(h[2]) &&
                Data.Kinds.Contains(h[3]) && (h[4] == h[3] || WorkTypes.Options(h[3]).Contains(h[4])) && Data.Day(h[5]) && Data.Link(h[6]) &&
                h.All(v => v.Length <= 1000), "表头无效：应为标记、榜名、来源、类别、细分类、快照日期、来源网址。");
            string id, digest;
            using (var hash = SHA256.Create())
            {
                id = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(h[3] + "\t" + h[1] + "\t" + h[6]))).Replace("-", "");
                digest = Convert.ToBase64String(hash.ComputeHash(bytes));
            }
            var set = new Selection { Id = "import-" + id, ImportedDigest = digest, Name = h[1], Site = h[2], Kind = h[3], Form = h[4],
                Edition = h[5] + " 导入快照", Rule = "本地导入，保留文件原序；日期和来源由制作者提供。", Url = h[6], Featured = true };
            for (var i = 1; i < lines.Length; i++)
            {
                var v = lines[i].Split('\t');
                Data.Check((v.Length == 6 || v.Length == 7 || v.Length == 10) && Data.Filled(v[0]) && v.All(f => f.Length <= 1000) &&
                    (v[3].Length == 0 || Regex.IsMatch(v[3], @"^\d{4}$")), "榜单第 " + (i + 1) + " 行格式无效。");
                var pick = new Pick { Kind = set.Kind, Form = set.Form, Title = v[0], Local = v[1], By = v[2], Year = v[3], Imdb = v[4], Url = v[5] };
                pick.Validate();
                set.Rows.Add(new KeyValuePair<string, Pick>(ImportedRank(v,i,pick), pick));
            }
            return set;
        }

        internal static void InstallImported(string libraryPath, string source, Selection set)
        {
            var dir = ImportDirectory(libraryPath);
            Directory.CreateDirectory(dir);
            string dest = Path.Combine(dir, set.Id + ".tsv");
            string pending = Data.PendingFile(dest);
            try
            {
                File.Copy(source, pending);
                var verified = ReadImported(pending);
                Data.Check(verified.ImportedDigest == set.ImportedDigest, "榜单在确认后发生变化，请重新导入。");
                if (File.Exists(dest)) {
                    var current=Imported.FirstOrDefault(x=>x.Id==set.Id);
                    Data.Check(current!=null,"目标榜单文件异常，请先备份并检查导入目录。");
                    CheckedFile(libraryPath,current);
                    var history=History(dir,set.Id);File.Copy(dest,history,false);
                    Data.Check(ReadImported(history).ImportedDigest==current.ImportedDigest,"历史备份校验失败。");
                    File.Replace(pending,dest,null);
                } else File.Move(pending, dest);
                imported = imported.Where(s => s.Id != set.Id).Concat(new[] { verified }).ToArray();
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
        }

        internal static void LoadImported(string libraryPath)
        {
            var found = new List<Selection>();
            var dir = ImportDirectory(libraryPath);
            if (!Directory.Exists(dir)) { imported = Array.Empty<Selection>(); return; }
            foreach (var file in Directory.EnumerateFiles(dir, "import-*.tsv"))
            {
                try
                {
                    var set = ReadImported(file);
                    if (Path.GetFileNameWithoutExtension(file) == set.Id) found.Add(set);
                }
                catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) { }
            }
            imported = found.ToArray();
        }

        internal static ILookup<string, Pick> Index(IEnumerable<Pick> items) =>
            items.SelectMany(p => p.MatchKeys().Distinct(), (p, key) => new { p, key }).ToLookup(x => x.key, x => x.p);

        internal static bool Contains(ILookup<string, Pick> index, Pick p) =>
            p.MatchKeys().Any(key => index[key].Any(p.Same));

        public static List<Pick> Common(IEnumerable<Selection> ss)
        {
            var l = ss.ToList();
            if (l.Count == 0) return new List<Pick>();
            var others = l.Skip(1).Select(s => Index(s.Rows.Select(r => r.Value))).ToList();
            return l[0].Rows.Select(r => r.Value).Where(p => others.All(index => Contains(index, p))).ToList();
        }

        public static string Position(string r) => !Data.Filled(r) ? "入选" : r=="获奖" || r=="决选" || r=="提名" ? r : (r.StartsWith("=") ? "并列 #" : "#") + r.TrimStart('=');
    }
}
