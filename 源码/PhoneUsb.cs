using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using static Journal.UI;

namespace Journal
{
    sealed partial class AttachmentEditor
    {
        internal async Task ImportPhoneFiles()
        {
            var host = Window.GetWindow(this) ?? owner;
            if (DraftBusy) { Warn(host, new InvalidDataException("正在处理附件，请稍后再试。")); return; }
            int room = JournalMedia.MaxCount - items.Count;
            if (room <= 0) { Warn(host, new InvalidDataException("手记已满，请先移除部分附件。")); return; }

            using (var stop = new CancellationTokenSource())
            {
                var status = T("请选择要导入的照片或短视频。", 12, Muted);
                var cancel = Small("取消导入", stop.Cancel);
                var bar = Gap(Ends(status, cancel), 0, 3, 0, 5);
                RoutedEventHandler abort = (s,e) => stop.Cancel();
                Children.Insert(Children.IndexOf(summary), bar);
                Unloaded += abort;
                preparing = true;
                try
                {
                    var progress = new Progress<string>(s => {
                        status.Text = s;
                        if (bar.IsVisible) bar.BringIntoView();
                    });
                    using (var batch = await PhoneUsb.Choose(new WindowInteropHelper(host).Handle, room, progress, stop.Token))
                    {
                        if (!IsLoaded || stop.IsCancellationRequested || batch == null) return;
                        int original = items.Count;
                        int duplicates = 0;
                        foreach (var x in batch.Files)
                        {
                            if (items.Any(i => i.File == x.File)) { duplicates++; continue; }
                            items.Add(x);
                            pasteFiles.Add(x.PendingPath);
                            batch.Owned.Remove(x.PendingPath);
                        }
                        Draw();
                        if (duplicates != 0) summary.Text += "  ·  跳过重复文件" + duplicates + "个";
                        if (items.Count > original) summary.BringIntoView();
                        if (batch.Errors.Count != 0)
                            Warn(host, new InvalidDataException(string.Join("\n",batch.Errors) + "\n\n" + PhoneUsb.Help));
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    if (IsLoaded) Warn(host, new InvalidDataException(
                        (ex is InvalidDataException ? ex.Message : "未能读取选择的文件。") + "\n" + PhoneUsb.Help));
                }
                finally
                {
                    preparing = false;
                    Unloaded -= abort;
                    Children.Remove(bar);
                    if (!IsLoaded) ClearPasteFiles();
                }
            }
        }
    }

    // FileOpenDialog returns shell items, including portable device objects
    // which do not have a drive letter. Only process the user's selection.
    static class PhoneUsb
    {
        internal const string Help = "请解锁手机并选择“文件传输”。若仍无法读取，请用资源管理器把文件复制到电脑，再点“添加图片 / 短视频”。";

        internal sealed class Batch : IDisposable
        {
            internal readonly List<JournalAttachment> Files = new List<JournalAttachment>();
            internal readonly List<string> Errors = new List<string>();
            internal readonly List<string> Owned = new List<string>();
            public void Dispose()
            {
                foreach (var path in Owned)
                    try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                Owned.Clear();
            }
        }

        // Keep the picker and its streams in one STA. A disconnected phone
        // may block the provider, so cancelling must immediately free the UI.
        internal static Task<Batch> Choose(IntPtr owner, int room, IProgress<string> progress, CancellationToken token)
        {
            var done = new TaskCompletionSource<Batch>(TaskCreationOptions.RunContinuationsAsynchronously);
            var worker = new Thread(() => {
                var batch = new Batch();
                try
                {
                    using (token.Register(() => done.TrySetCanceled()))
                    {
                        token.ThrowIfCancellationRequested();
                        Browse(owner, room, progress, token, batch);
                        token.ThrowIfCancellationRequested();
                        if (done.TrySetResult(batch)) batch = null;
                    }
                }
                catch (OperationCanceledException) { done.TrySetCanceled(); }
                catch (Exception e) { done.TrySetException(e); }
                finally { batch?.Dispose(); }
            }) { IsBackground = true, Name = "阅视听 USB 导入" };
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
            return done.Task;
        }

        static void Browse(IntPtr owner, int room, IProgress<string> progress, CancellationToken token, Batch batch)
        {
            var picker = (IFileOpenDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(
                new Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7"),true));
            IShellItemArray selection = null;
            IShellItem computer = null;
            try
            {
                const uint forceFilesystem=0x40, streams=0x80000000, multi=0x200, noRecent=0x02000000, noChdir=8;
                picker.GetOptions(out uint flags);
                picker.SetOptions((flags & ~forceFilesystem) | streams | multi | noRecent | noChdir);
                picker.SetTitle("从手机取文件 · 解锁手机并选择“文件传输”，在此电脑中打开手机");
                picker.SetOkButtonLabel("导入手记");
                var filter = new Filter { Name = "照片和短视频", Pattern = "*.jpg;*.jpeg;*.png;*.gif;*.bmp;*.mp4;*.mov;*.wmv" };
                picker.SetFileTypes(1,ref filter);
                Guid pc = new Guid("0AC0837C-BBF8-452A-850D-79D08E667CA7"), iid = typeof(IShellItem).GUID;
                if (SHGetKnownFolderItem(ref pc,0,IntPtr.Zero,ref iid,out computer) >= 0 && computer != null)
                    picker.SetFolder(computer);
                int hr = picker.Show(owner);
                if (hr == unchecked((int)0x800704C7)) throw new OperationCanceledException(); // user pressed Cancel
                Marshal.ThrowExceptionForHR(hr);
                picker.GetResults(out selection);
                selection.GetCount(out uint count);
                Data.Check(count <= room, "这条手记还能添加" + room + "个附件，请减少选择。");
                for (uint i=0;i<count;i++)
                {
                    token.ThrowIfCancellationRequested();
                    IShellItem item = null;
                    try
                    {
                        progress.Report($"正在导入第{i+1}个，共{count}个…");
                        selection.GetItemAt(i,out item);
                        batch.Files.Add(Copy(item,token,batch));
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        batch.Errors.Add($"第{i+1}个文件未导入。" +
                            (ex is InvalidDataException ? ex.Message : "请检查手机连接与文件权限。"));
                    }
                    finally { Release(item); }
                }
            }
            finally { Release(selection); Release(computer); Release(picker); }
        }

        static JournalAttachment Copy(IShellItem item,CancellationToken token,Batch batch)
        {
            const uint fileSystemPath=0x80058000;
            // Even removable drives are staged before reporting success so
            // unplugging a phone never invalidates a pending draft.
            if (item.GetDisplayName(fileSystemPath,out string path)>=0 && !string.IsNullOrEmpty(path))
                using (var f=File.OpenRead(path))
                    return Stage(Path.GetFileName(path),f.Length,b=>f.Read(b,0,b.Length),token,batch);

            return CopyStream(item,token,batch);
        }

        static JournalAttachment CopyStream(IShellItem item,CancellationToken token,Batch batch)
        {
            const uint parentRelativeParsing=0x80018001;
            string name=null;
            if (item is IShellItem2 props)
            {
                var fileName = new PropertyKey { Id = new Guid("41CF5AE0-F75A-4806-BD87-59C7D9248EB9"), Index = 100 };
                props.GetString(ref fileName,out name);
            }
            if (string.IsNullOrWhiteSpace(name) || !Path.HasExtension(name))
                item.GetDisplayName(parentRelativeParsing,out name);
            if (string.IsNullOrWhiteSpace(name) || !Path.HasExtension(name))
                item.GetDisplayName(0,out name);

            var streamHandler = new Guid("1CEBB3AB-7C10-499A-A417-92CA16C4CB83"); // BHID_Stream
            var id = typeof(IStream).GUID;
            item.BindToHandler(IntPtr.Zero,ref streamHandler,ref id,out IStream stream);
            try
            {
                long? size=null;
                try { stream.Stat(out var stat,1); if (stat.cbSize>0) size=stat.cbSize; }
                catch (COMException) { } catch (NotImplementedException) { }
                IntPtr read=Marshal.AllocCoTaskMem(4);
                try
                {
                    return Stage(name,size,b=>{
                        Marshal.WriteInt32(read,0);
                        stream.Read(b,b.Length,read);
                        return Marshal.ReadInt32(read);
                    },token,batch);
                }
                finally { Marshal.FreeCoTaskMem(read); }
            }
            finally { Release(stream); }
        }

        internal static JournalAttachment Stage(string name,long? size,Func<byte[],int> read,
            CancellationToken token,Batch batch)
        {
            Data.Check(Data.Filled(name) && name.Length<=240 && name.IndexOfAny(Path.GetInvalidFileNameChars())<0,
                "无法识别文件名。");
            string ext=Path.GetExtension(name).ToLowerInvariant();
            Data.Check(JournalMedia.ValidFile(new string('a',64)+ext),"请选择支持的照片或短视频，HEIC请先导出为JPG。");
            bool video=JournalMedia.Video(name);
            long limit=video?JournalMedia.VideoLimit:JournalMedia.ImageLimit;
            string tooLarge=video?"视频不能超过100 MB。":"照片不能超过20 MB。";
            if(size.HasValue) Data.Check(size.Value<=limit,tooLarge);
            token.ThrowIfCancellationRequested();
            var temp=Path.Combine(Path.GetTempPath(),"yst-usb-"+Guid.NewGuid().ToString("N")+ext);
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                batch.Owned.Add(temp);
                var buffer=new byte[65536];
                while(true)
                {
                    token.ThrowIfCancellationRequested();
                    int n=read(buffer);
                    Data.Check(n>=0 && n<=buffer.Length,"文件读取异常。");
                    if(n==0)break;
                    Data.Check(file.Length+n<=limit,tooLarge);
                    file.Write(buffer,0,n);
                }
                Data.Check(file.Length>0 && (!size.HasValue || file.Length==size.Value),"文件为空或未完整传入。");
            }
            var attachment=JournalMedia.Prepare(temp);
            attachment.Name=name;
            return attachment;
        }

        static void Release(object value) { if (value!=null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value); }

        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct Filter { [MarshalAs(UnmanagedType.LPWStr)] public string Name,Pattern; }
        [StructLayout(LayoutKind.Sequential)]
        struct PropertyKey { public Guid Id; public uint Index; }
        [DllImport("shell32.dll")]
        static extern int SHGetKnownFolderItem(ref Guid folder, uint flags, IntPtr token, ref Guid iid, out IShellItem item);

        // Preserve native vtable order; unused slots are never invoked.
        [ComImport,Guid("D57C7288-D4AD-4768-BE02-9D969532D960"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes(uint count,ref Filter filter);
            void SetFileTypeIndex(); void GetFileTypeIndex(); void Advise(); void Unadvise();
            void SetOptions(uint flags); void GetOptions(out uint flags);
            void SetDefaultFolder(); void SetFolder(IShellItem folder); void GetFolder(); void GetCurrentSelection();
            void SetFileName(); void GetFileName(); void SetTitle([MarshalAs(UnmanagedType.LPWStr)]string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)]string label);
            void SetFileNameLabel(); void GetResult(); void AddPlace(); void SetDefaultExtension(); void CloseDialog();
            void SetClientGuid(); void ClearClientData(); void SetFilter(); void GetResults(out IShellItemArray array);
        }

        [ComImport,Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemArray
        {
            void BindToHandler(); void GetPropertyStore(); void GetPropertyDescriptionList(); void GetAttributes();
            void GetCount(out uint count); void GetItemAt(uint index,out IShellItem item);
        }

        [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr context,ref Guid handler,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IStream stream);
            void GetParent();
            [PreserveSig] int GetDisplayName(uint flags,[MarshalAs(UnmanagedType.LPWStr)]out string name);
        }

        [ComImport,Guid("7E9FB0D3-919F-4307-AB2E-9D1860310C93"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem2
        {
            void BindToHandler(); void GetParent(); void GetDisplayName(); void GetAttributes(); void Compare();
            void GetPropertyStore(); void GetPropertyStoreWithCreateObject(); void GetPropertyStoreForKeys();
            void GetPropertyDescriptionList(); void Update(); void GetProperty(); void GetCLSID(); void GetFileTime(); void GetInt32();
            [PreserveSig] int GetString(ref PropertyKey key,[MarshalAs(UnmanagedType.LPWStr)]out string text);
        }
    }
}
