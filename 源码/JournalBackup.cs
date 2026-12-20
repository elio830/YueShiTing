using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace Journal
{
    static class JournalBackup
    {
        const long MaxJson = 256L * 1024 * 1024;
        internal static IEnumerable<JournalAttachment> Files(Library lib) => lib.Works.SelectMany(Experience.AllMedia).GroupBy(x => x.File).Select(g => g.First());
        internal static bool Package(string file)
        {
            if (Path.GetExtension(file).Equals(".ystbackup", StringComparison.OrdinalIgnoreCase)) return true;
            using (var f = File.OpenRead(file)) return f.ReadByte() == 0x50 && f.ReadByte() == 0x4b && f.ReadByte() == 3 && f.ReadByte() == 4;
        }
        internal static void Export(string destination, string libraryPath, Library lib)
        {
            Data.Validate(lib);
            var dest = Path.GetFullPath(destination);
            Data.CheckExtension(dest,".ystbackup");
            Data.Check(!string.Equals(dest, Path.GetFullPath(libraryPath), StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(dest, Path.GetFullPath(libraryPath) + ".bak", StringComparison.OrdinalIgnoreCase) &&
                !dest.StartsWith(JournalMedia.Root(libraryPath) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), "请选择作品库和附件目录以外的备份位置。");
            var temp = Path.Combine(Path.GetDirectoryName(dest), Guid.NewGuid().ToString("N") + ".tmp");
            var json = Path.Combine(Path.GetTempPath(), "yst-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                Data.Write(json, lib, false, true);
                Data.Check(new FileInfo(json).Length <= MaxJson, "作品库文字和封面超过备份上限，请先整理资料。");
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    Add(zip, "library.json", json);
                    foreach (var x in Files(lib))
                    {
                        var source = JournalMedia.Stored(libraryPath, x);
                        Data.Check(JournalMedia.Verify(source, x), "附件缺失或损坏：" + x.Name + "。未生成不完整的备份；请先恢复附件或从记录中移除失效附件。");
                        Add(zip, "media/" + x.File, source);
                    }
                }
                // Verify the finished archive before replacing a previously good backup.
                Verify(temp);
                if (File.Exists(dest)) File.Replace(temp, dest, null); else File.Move(temp, dest);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); if (File.Exists(json)) File.Delete(json); }
        }
        static void Add(ZipArchive zip, string name, string path)
        {
            using (var input = File.OpenRead(path))
            using (var output = zip.CreateEntry(name, CompressionLevel.Fastest).Open()) input.CopyTo(output);
        }
        static void CopyBounded(Stream input, Stream output, long limit)
        {
            var buffer = new byte[81920]; long total = 0; int n;
            while ((n = input.Read(buffer, 0, buffer.Length)) != 0)
            { total += n; Data.Check(total <= limit, "备份条目超出大小限制。"); output.Write(buffer, 0, n); }
        }
        static Library ReadZip(ZipArchive zip)
        {
            Data.Check(zip.Entries.Count > 0 && zip.Entries.Count <= 20001, "备份文件数量无效。");
            Data.Check(zip.Entries.Select(x => x.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == zip.Entries.Count, "备份有重名条目。");
            foreach (var entry in zip.Entries)
                Data.Check(entry.FullName == "library.json" ? entry.Length <= MaxJson :
                    entry.FullName.StartsWith("media/", StringComparison.Ordinal) && JournalMedia.ValidFile(entry.FullName.Substring(6)) && entry.Length <= JournalMedia.VideoLimit, "备份含非法路径或过大附件。");
            var data = zip.GetEntry("library.json"); Data.Check(data != null, "备份缺少作品库。");
            var temp = Path.Combine(Path.GetTempPath(), "yst-backup-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                using (var input = data.Open()) using (var output = File.Create(temp)) CopyBounded(input, output, MaxJson);
                var lib = Data.Read(temp);
                var files = Files(lib).ToList();
                Data.Check(files.Count + 1 == zip.Entries.Count, "备份附件清单不一致。");
                foreach (var group in lib.Works.SelectMany(Experience.AllMedia).GroupBy(x => x.File))
                    Data.Check(group.Select(x => x.Bytes).Distinct().Count() == 1, "备份中相同附件的长度不一致。");
                foreach (var x in files) Data.Check(zip.GetEntry("media/" + x.File)?.Length == x.Bytes, "备份缺少附件或附件大小错误：" + x.Name);
                return lib;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        internal static void Verify(string file)
        {
            using(var f=File.OpenRead(file))using(var zip=new ZipArchive(f,ZipArchiveMode.Read))
            {
                var lib=ReadZip(zip);
                foreach(var x in Files(lib))using(var input=zip.GetEntry("media/"+x.File).Open())
                    Data.Check(JournalMedia.Hash(input)==x.File.Substring(0,64),"备份附件内容校验失败："+x.Name);
            }
        }
        internal static Library Read(string file)
        {
            if (!Package(file)) return Data.Read(file);
            using (var f = File.OpenRead(file)) using (var zip = new ZipArchive(f, ZipArchiveMode.Read)) return ReadZip(zip);
        }
        internal static void Install(string file, string libraryPath, Library expected)
        {
            if (!Package(file))
            {
                SameLibrary(Data.Read(file), expected);
                foreach (var x in Files(expected))
                {
                    var local = JournalMedia.Stored(libraryPath, x);
                    if (JournalMedia.Verify(local, x)) continue;
                    var besideBackup = JournalMedia.Stored(file, x);
                    Data.Check(JournalMedia.Verify(besideBackup, x), "JSON 备份不包含附件。请使用完整 .ystbackup 备份，或将对应的记忆附件文件夹与 JSON 放在一起。");
                    JournalMedia.Install(besideBackup, libraryPath, x);
                }
                return;
            }
            using (var f = File.OpenRead(file))
            using (var zip = new ZipArchive(f, ZipArchiveMode.Read))
            {
                var actual = ReadZip(zip);
                // Fail if the selected file was replaced after preview/confirmation.
                SameLibrary(actual, expected);
                foreach (var x in Files(actual))
                {
                    var temp = Path.Combine(Path.GetTempPath(), "yst-media-" + Guid.NewGuid().ToString("N") + ".tmp");
                    try
                    {
                        using (var input = zip.GetEntry("media/" + x.File).Open()) using (var output = File.Create(temp)) CopyBounded(input, output, x.Bytes);
                        Data.Check(JournalMedia.Verify(temp, x), "备份附件校验失败：" + x.Name);
                        JournalMedia.Install(temp, libraryPath, x);
                    }
                    finally { if (File.Exists(temp)) File.Delete(temp); }
                }
            }
        }
        static void SameLibrary(Library actual, Library expected)
        {
            using (var a = new MemoryStream()) using (var b = new MemoryStream())
            {
                var codec = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(Library), new System.Runtime.Serialization.Json.DataContractJsonSerializerSettings{MaxItemsInObjectGraph=int.MaxValue});
                codec.WriteObject(a, actual); codec.WriteObject(b, expected);
                a.Position = 0; b.Position = 0;
                Data.Check(JournalMedia.Hash(a) == JournalMedia.Hash(b), "备份在确认后发生变化，请重新选择。");
            }
        }
    }
}
