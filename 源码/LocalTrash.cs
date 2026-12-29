using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace Journal
{
    // Trash never enters a shared selection, a journal export or a new device's
    // library. Keep media by its existing content address, without copying a video.
    [DataContract]
    internal sealed class RemovedWork
    {
        [DataMember] internal Work Work;
        [DataMember] internal int Index;
        [DataMember] internal byte[] Cover;
        [DataMember] internal Dictionary<string,List<string>> Boards;
        [DataMember] internal Dictionary<string,int> Shelves;

        internal static RemovedWork Capture(Library lib,string id)
        {
            int index=lib.Works.FindIndex(w=>w.Id==id);
            Data.Check(index>=0,"该作品已不在库中。");
            var item=lib.Works[index];
            lib.NineCovers.TryGetValue(id,out var cover);
            var removed=new RemovedWork{
                Index=index,Work=item,Cover=cover,
                Boards=lib.NineBoards.Where(x=>x.Value.Contains(id,StringComparer.OrdinalIgnoreCase))
                    .ToDictionary(x=>x.Key,x=>x.Value.ToList()),
                Shelves=lib.Shelves.Where(x=>x.Entries.Contains(id)).ToDictionary(x=>x.Id,x=>x.Entries.IndexOf(id))
            };
            removed.Validate();
            return removed;
        }

        internal void Validate()
        {
            Data.Validate(Work);
            Data.Check(Index>=0 && (Cover==null || Cover.Length>0 && Cover.Length<=120000) &&
                Boards!=null && Boards.All(b=>NineWorks.ValidBoard(b.Key,b.Value) &&
                    b.Value.Contains(Work.Id,StringComparer.OrdinalIgnoreCase)) &&
                Shelves!=null && Shelves.All(x=>Guid.TryParseExact(x.Key,"N",out _) && x.Value>=0),
                "回收记录不完整。");
        }

        internal Library Without(Library lib)
        {
            var next=lib.Next();
            var id=Work.Id;
            Data.Check(next.Works.RemoveAll(w=>w.Id==id)==1,"作品已变动，请重新查看。");
            foreach(var board in next.NineBoards.Values)
                board.RemoveAll(x=>string.Equals(x,id,StringComparison.OrdinalIgnoreCase));
            next.NineCovers.Remove(id);
            foreach(var shelf in next.Shelves)shelf.Entries.Remove(id);
            return next;
        }

        internal Library Restored(Library lib,out int skipped)
        {
            Validate();
            var id=Work.Id;
            Data.Check(!lib.Works.Any(x=>string.Equals(x.Id,id,StringComparison.OrdinalIgnoreCase)),
                "这条记录已在作品库中，没有重复添加。");
            var next=lib.Next();
            var restored=Data.Copy(Work);
            restored.ChartLookupQueued=false;
            next.Works.Insert(Math.Min(Index,next.Works.Count),restored);
            if(Cover!=null && !next.NineCovers.ContainsKey(id))next.NineCovers.Add(id,Cover);
            skipped=0;
            foreach(var before in Boards)
            {
                // Restore a position only if the user did not edit that board meanwhile.
                if(next.NineBoards.TryGetValue(before.Key,out var now) &&
                    now.SequenceEqual(before.Value.Where(x=>!string.Equals(x,id,StringComparison.OrdinalIgnoreCase))))
                    next.NineBoards[before.Key]=before.Value.ToList();
                else skipped++;
            }
            foreach(var entry in Shelves)
            {
                var shelf=next.Shelves.FirstOrDefault(x=>x.Id==entry.Key);
                if(shelf==null){skipped++;continue;}
                if(!shelf.Entries.Contains(id))shelf.Entries.Insert(Math.Min(entry.Value,shelf.Entries.Count),id);
            }
            Data.Validate(next);
            return next;
        }

        internal List<JournalAttachment> MissingFiles(string path)
        {
            return Experience.AllMedia(Work).GroupBy(x=>x.File).Select(g=>g.First())
                .Where(x=>!JournalMedia.Verify(JournalMedia.Stored(path,x),x)).ToList();
        }

        internal void SkipMissing(List<JournalAttachment> missing)
        {
            var files=new HashSet<string>(missing.Select(x=>x.File));
            Work.Attachments?.RemoveAll(x=>files.Contains(x.File));
            if(Work.Experiences!=null)
                foreach(var e in Work.Experiences)e.Attachments?.RemoveAll(x=>files.Contains(x.File));
        }
    }

    internal sealed class LocalTrash
    {
        internal sealed class Receipt
        {
            internal string Id;
            internal long Bytes;
            internal DateTime Removed;
        }

        const string Ext=".ystrash";
        const int Limit=32*1024*1024;
        readonly string directory;
        internal LocalTrash(string libraryPath)
        {
            directory=Path.GetFullPath(libraryPath)+".最近删除";
        }

        void EnsureFolder()
        {
            if(Directory.Exists(directory))Data.Check((File.GetAttributes(directory)&FileAttributes.ReparsePoint)==0,"最近删除目录异常。");
        }

        string Target(string id)
        {
            EnsureFolder();
            Data.Check(Guid.TryParseExact(id,"N",out _),"回收记录编号无效。");
            string file=Path.Combine(directory,id+Ext);
            if(File.Exists(file))Data.Check((File.GetAttributes(file)&FileAttributes.ReparsePoint)==0,"回收记录路径异常。");
            return file;
        }

        internal IEnumerable<Receipt> Items()
        {
            EnsureFolder();
            if(!Directory.Exists(directory))return Array.Empty<Receipt>();
            return new DirectoryInfo(directory).EnumerateFiles("*"+Ext)
                .Where(f=>string.Equals(f.Extension,Ext,StringComparison.OrdinalIgnoreCase) &&
                    (f.Attributes&FileAttributes.ReparsePoint)==0 && Guid.TryParseExact(Path.GetFileNameWithoutExtension(f.Name),"N",out _))
                .OrderByDescending(f=>f.LastWriteTimeUtc).Select(f=>new Receipt{
                    Id=Path.GetFileNameWithoutExtension(f.Name),Bytes=f.Length,Removed=f.LastWriteTime
                });
        }

        static byte[] Context(string id) => Encoding.UTF8.GetBytes("阅视听.Trash.1/"+id);
        static DataContractJsonSerializer Codec() => new DataContractJsonSerializer(typeof(RemovedWork),
            new DataContractJsonSerializerSettings{MaxItemsInObjectGraph=int.MaxValue});

        // Write and read back before allowing a library commit. A power loss can
        // leave a second copy in trash, never an unarchived deletion.
        internal string Keep(RemovedWork record)
        {
            record.Validate();
            string id=Guid.NewGuid().ToString("N");
            string file=Target(id);
            Directory.CreateDirectory(directory);
            byte[] data;
            using(var stream=new MemoryStream())
            {
                var prior=Data.CompactLibrary;
                try { Data.CompactLibrary=true; Codec().WriteObject(stream,record); }
                finally { Data.CompactLibrary=prior; }
                Data.Check(stream.Length<Limit-4096,"这条手记超出最近删除容量，原作品已保留。");
                data=ProtectedData.Protect(stream.ToArray(),Context(id),DataProtectionScope.CurrentUser);
            }
            Data.Check(data.Length<=Limit,"回收记录过大，原作品已保留。");
            Data.AtomicExport(file,f=>f.Write(data,0,data.Length),Ext);
            Data.Check(Read(id).Work.Id==record.Work.Id,"最近删除校验未通过，原作品已保留。");
            return id;
        }

        internal RemovedWork Read(string id)
        {
            byte[] encrypted;
            using(var input=File.OpenRead(Target(id)))
            {
                Data.Check(input.Length>0 && input.Length<=Limit,"回收记录大小异常。");
                using(var reader=new BinaryReader(input))encrypted=reader.ReadBytes((int)input.Length);
            }
            using(var data=new MemoryStream(ProtectedData.Unprotect(encrypted,Context(id),DataProtectionScope.CurrentUser)))
            {
                var record=(RemovedWork)Codec().ReadObject(data);
                Data.Check(record!=null,"回收记录为空。");
                record.Validate();
                return record;
            }
        }

        internal void Discard(string id) => File.Delete(Target(id));
    }
}
