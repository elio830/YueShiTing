using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Journal
{
    // The encrypted manifest contains no catalog response, search URL or attachment path.
    [DataContract]
    sealed class EntryDocument
    {
        [DataMember] internal string Mode, Title, Kind, Creator, Form, Date, Score, Impression, Notes;
        [DataMember(EmitDefaultValue = false)] internal bool Cinema, ReRelease;
        [DataMember] internal List<JournalAttachment> Media;
        [DataMember] internal string[] Pending;
        internal string PreviewRoot; // runtime only, never serialized
        internal string[] Fields => new[] { Title, Kind, Creator, Form, Date, Score, Impression, Notes, Cinema ? "1" : null, ReRelease ? "1" : null };
    }

    // Per user and per library, outside both the journal and the attachment store. Only
    // the encrypted manifest commits an edit. Media blocks are immutable until removed.
    sealed class EntryDraftStore
    {
        internal const int MaxCount = 24, MaxMb = 160;
        const int Chunk = 512 * 1024, TextLimit = 2 * 1024 * 1024;
        const string Extension = ".ystdraft";
        static readonly object writes = new object();
        const string KeyPattern = @"[a-f0-9]{24}-[a-f0-9]{32}";
        static readonly Regex key = new Regex(@"\A" + KeyPattern + @"\z");
        static readonly Regex asset = new Regex(@"\A(" + KeyPattern + @")\.[a-f0-9]{24}\.asset\z");
        static readonly Regex scratch = new Regex(@"\A~yst-[a-f0-9]{32}\.writing\z");
        static readonly Regex preview = new Regex(@"\A([a-f0-9]{32})-[a-f0-9]{32}\.(jpg|jpeg|png|bmp|gif|mp4|mov|wmv)\z");
        static readonly string session = Guid.NewGuid().ToString("N");
        static string Marker(string value) => Path.Combine(Path.GetTempPath(), "~yst-note-" + value + ".active");
        // Windows drops the marker on process exit, including a crash. Its
        // lifetime also protects a preview open in another application session.
        static readonly Lazy<FileStream> live = new Lazy<FileStream>(() =>
            new FileStream(Marker(session), FileMode.CreateNew, FileAccess.Write, FileShare.Read, 4096, FileOptions.DeleteOnClose));
        internal readonly string Root, Previews;
        readonly string scope;
        internal static string Hash(params string[] fields)
        {
            using (var ms = new MemoryStream())
            using (var wr = new BinaryWriter(ms))
            {
                foreach (var field in fields) wr.Write(field ?? "");
                ms.Position = 0;
                return JournalMedia.Hash(ms).Substring(0, 24);
            }
        }

        internal EntryDraftStore(string libraryPath, string context)
        {
            var path = Path.GetFullPath(libraryPath);
            Root = Path.Combine(Path.GetDirectoryName(path), "手记草稿",
                Hash(Environment.UserDomainName, Environment.UserName, Path.GetFileName(path).ToUpperInvariant()));
            Previews = Path.Combine(Path.GetTempPath(), "yst-note-" +
                Hash(Environment.UserDomainName, Environment.UserName, path.ToUpperInvariant()));
            scope = Hash(context) + "-";
        }

        internal string NewId() => scope + Guid.NewGuid().ToString("N");
        internal bool Matches(string id) => id?.StartsWith(scope, StringComparison.Ordinal) == true && key.IsMatch(id);

        static bool Direct(FileSystemInfo item) => item.Exists && (item.Attributes & FileAttributes.ReparsePoint) == 0;
        static void CheckFolder(string folder, bool create = false)
        {
            var dir = new DirectoryInfo(folder);
            if (create && !dir.Exists) dir = Directory.CreateDirectory(folder);
            Data.Check(Direct(dir), "草稿目录不可用，不能使用链接或重定向目录。");
        }

        void CheckRoot(bool create = false)
        {
            CheckFolder(Path.GetDirectoryName(Root), create);
            CheckFolder(Root, create);
        }

        static bool Child(FileInfo file, string root) => string.Equals(file.DirectoryName, root, StringComparison.OrdinalIgnoreCase) &&
            Direct(file);

        string FileFor(string id, string media = null)
        {
            Data.Check(key.IsMatch(id) && (media == null || JournalMedia.ValidFile(media)), "草稿编号无效。");
            // A media name in the journal is a content digest. Do not expose
            // that digest, type or original file name in a draft directory.
            var path = Path.Combine(Root, id + (media == null ? Extension : "." + Hash(id, media) + ".asset"));
            Data.Check(!File.Exists(path) || Child(new FileInfo(path), Root), "草稿文件不能是链接。");
            return path;
        }

        internal List<string> List()
        {
            return Files().Where(f => f.Extension == Extension)
                .OrderByDescending(f => f.LastWriteTimeUtc).Select(f => Path.GetFileNameWithoutExtension(f.Name))
                .Where(id => key.IsMatch(id)).ToList();
        }

        internal DateTime LastWrite(string id) => File.GetLastWriteTime(FileFor(id));

        static byte[] Entropy(string id, string part = "", int index = 0) =>
            Encoding.UTF8.GetBytes("YueShiTing.Draft.v1/" + id + "/" + part + "/" + index.ToString(System.Globalization.CultureInfo.InvariantCulture));

        static void Atomic(string path, Action<Stream> write)
        {
            var temp = Path.Combine(Path.GetDirectoryName(path), "~yst-" + Guid.NewGuid().ToString("N") + ".writing");
            try
            {
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    write(output);
                    output.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        static byte[] Protect(string id, EntryDocument doc)
        {
            Data.Check(doc.Fields.Sum(s => (long)(s?.Length ?? 0)) <= TextLimit, "草稿文字过长，请直接保存到作品库。");
            using (var memory = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(EntryDocument)).WriteObject(memory, doc);
                Data.Check(memory.Length <= TextLimit - 8192, "草稿文字过长，请直接保存到作品库。");
                return ProtectedData.Protect(memory.ToArray(), Entropy(id), DataProtectionScope.CurrentUser);
            }
        }

        internal EntryDocument Read(string id)
        {
            CheckRoot();
            var file = FileFor(id);
            Data.Check(new FileInfo(file).Length <= TextLimit, "草稿内容不完整。");
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(file), Entropy(id), DataProtectionScope.CurrentUser);
            using (var bytes = new MemoryStream(plain))
            {
                var doc = (EntryDocument)new DataContractJsonSerializer(typeof(EntryDocument)).ReadObject(bytes);
                Data.Check(doc?.Media != null && doc.Pending != null && doc.Pending.All(n => doc.Media.Any(m => m.File == n)),
                    "草稿附件信息不完整。");
                JournalMedia.Validate(doc.Media);
                return doc;
            }
        }

        // Encrypt bounded chunks. The per-block entropy binds order and identity,
        // and the original media digest is verified on both sides of the write.
        static void WriteAsset(Stream target, string id, JournalAttachment asset, CancellationToken stop)
        {
            using (var source = File.OpenRead(asset.PendingPath))
            {
                Data.Check(source.Length == asset.Bytes && JournalMedia.Hash(source) == Path.GetFileNameWithoutExtension(asset.File),
                    "附件在选择后发生了变化，请重新添加。");
                source.Position = 0;
                var reader = new BinaryReader(source);
                var writer = new BinaryWriter(target);
                for (int i = 0; source.Position < source.Length; ++i)
                {
                    stop.ThrowIfCancellationRequested();
                    var plain = reader.ReadBytes(Chunk);
                    var block = ProtectedData.Protect(plain, Entropy(id, asset.File, i), DataProtectionScope.CurrentUser);
                    writer.Write(block.Length);
                    writer.Write(block);
                }
            }
        }

        void ReadAsset(string id, JournalAttachment asset)
        {
            CheckFolder(Previews, true);
            Data.Check(live.Value.CanWrite, "无法保护临时预览。");
            string temp = Path.Combine(Previews, session + "-" + Guid.NewGuid().ToString("N") + Path.GetExtension(asset.File));
            using (var source = File.OpenRead(FileFor(id, asset.File)))
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                asset.PendingPath = temp;
                var reader = new BinaryReader(source);
                for (int i = 0; output.Position < asset.Bytes; ++i)
                {
                    int count = reader.ReadInt32();
                    Data.Check(count > 0 && count <= Chunk + 8192, "草稿附件长度无效。");
                    var plain = ProtectedData.Unprotect(reader.ReadBytes(count), Entropy(id, asset.File, i), DataProtectionScope.CurrentUser);
                    Data.Check(plain.Length == Math.Min(Chunk, asset.Bytes - output.Position), "草稿附件不完整。");
                    output.Write(plain, 0, plain.Length);
                }
                Data.Check(source.Position == source.Length, "草稿附件长度无效。");
            }
            Data.Check(JournalMedia.Verify(temp, asset), "草稿附件校验失败。");
        }

        internal EntryDocument Restore(string id, List<JournalAttachment> originals)
        {
            Data.Check(Matches(id), "请从原记录恢复这份草稿。");
            var doc = Read(id);
            doc.PreviewRoot = Previews;
            try
            {
                foreach (var item in doc.Media)
                {
                    if (doc.Pending.Contains(item.File)) ReadAsset(id, item);
                    else Data.Check(originals?.Any(old => old.File == item.File && old.Bytes == item.Bytes) == true,
                        "原记录的附件已变化，请核对后再恢复。");
                }
                return doc;
            }
            catch
            {
                Release(doc);
                throw;
            }
        }

        internal static void Release(EntryDocument doc)
        {
            if (doc.PreviewRoot == null) return;
            try
            {
                if (!Direct(new DirectoryInfo(doc.PreviewRoot))) return;
                foreach (var x in doc.Media.Where(x => x.PendingPath != null))
                {
                    var file = new FileInfo(x.PendingPath);
                    if (Child(file, doc.PreviewRoot) && preview.Match(file.Name).Groups[1].Value == session)
                        try { file.Delete(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        IEnumerable<FileInfo> Files()
        {
            if (!Directory.Exists(Root)) return Enumerable.Empty<FileInfo>();
            CheckRoot();
            return new DirectoryInfo(Root).EnumerateFiles().Where(f => Child(f, Root) && (asset.IsMatch(f.Name) ||
                scratch.IsMatch(f.Name) || f.Extension == Extension && key.IsMatch(Path.GetFileNameWithoutExtension(f.Name))));
        }

        IEnumerable<FileInfo> InterruptedPreviews()
        {
            var folder = new DirectoryInfo(Previews);
            if (!Direct(folder)) yield break;
            foreach (var file in folder.EnumerateFiles())
            {
                var match = preview.Match(file.Name);
                if (!match.Success || !Child(file, Previews)) continue;
                string owner = match.Groups[1].Value;
                if (owner == session) continue;
                bool absent = false;
                try { File.GetAttributes(Marker(owner)); }
                catch (FileNotFoundException) { absent = true; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                if (absent) yield return file;
            }
        }

        IEnumerable<string> Assets(string id) => Files().Where(f => f.Name.StartsWith(id + ".", StringComparison.Ordinal) && asset.IsMatch(f.Name))
            .Select(f => f.FullName);

        // A power loss can leave a staging file or a blob whose manifest was
        // never committed. Only expose known draft artifacts for explicit cleanup.
        internal long Usage => Files().Sum(f => f.Length);
        List<FileInfo> Uncommitted()
        {
            return Files().Where(f => scratch.IsMatch(f.Name) ||
                asset.IsMatch(f.Name) && !File.Exists(FileFor(asset.Match(f.Name).Groups[1].Value)))
                .Concat(InterruptedPreviews()).ToList();
        }

        internal int UncommittedCount { get { lock (writes) return Uncommitted().Count; } }
        internal void CleanUncommitted()
        {
            lock (writes) foreach (var file in Uncommitted())
            {
                var root = preview.IsMatch(file.Name) ? Previews : Root;
                if (root == Root) CheckRoot(); else CheckFolder(Previews);
                file.Refresh();
                if (Child(file, root)) file.Delete();
            }
        }

        internal void Write(string id, EntryDocument doc, CancellationToken stop = default)
        {
            Data.Check(Matches(id), "请从原记录保存草稿。");
            JournalMedia.Validate(doc.Media);
            var pending = doc.Media.Where(x => x.PendingPath != null).ToList();
            doc.Pending = pending.Select(x => x.File).ToArray();
            stop.ThrowIfCancellationRequested();
            byte[] data = Protect(id, doc);
            lock (writes)
            {
                CheckRoot(true);
                string manifest = FileFor(id);
                var existing = List();
                Data.Check(existing.Contains(id) || existing.Count < MaxCount, "草稿已达24份，请清理旧草稿。");
                var keep = pending.Select(x => FileFor(id, x.File)).ToList();
                var stale = Assets(id).Except(keep).ToList();
                var additions = pending.Where(x => !File.Exists(FileFor(id, x.File))).ToList();
                long finalSize = Files().Where(f => f.FullName != manifest && !stale.Contains(f.FullName)).Sum(f => f.Length)
                    + data.Length + additions.Sum(x => x.Bytes + (x.Bytes / Chunk + 1) * 8192);
                Data.Check(finalSize <= MaxMb * 1024L * 1024, "本机草稿空间不足，请清理旧草稿或直接保存作品。");
                var created = new List<string>();
                try
                {
                    foreach (var item in additions)
                    {
                        var destination = FileFor(id, item.File);
                        stop.ThrowIfCancellationRequested();
                        Atomic(destination, s => WriteAsset(s, id, item, stop));
                        created.Add(destination);
                    }
                    stop.ThrowIfCancellationRequested();
                    Atomic(manifest, s => s.Write(data, 0, data.Length));
                }
                catch
                {
                    foreach (var file in created) File.Delete(file);
                    throw;
                }
                foreach (var file in stale) File.Delete(file);
            }
        }

        internal void Delete(string id)
        {
            lock (writes)
            {
                if (!Directory.Exists(Root)) return;
                CheckRoot();
                string manifest = FileFor(id);
                foreach (var file in Assets(id)) File.Delete(file);
                File.Delete(manifest);
            }
        }
    }
}
