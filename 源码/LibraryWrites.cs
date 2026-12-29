using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Journal
{
    partial class Desk
    {
        readonly DispatcherTimer coverSave = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };

        void SaveLibrary(Library next, bool backup = true)
        {
            // A manual save is durable before the editor closes or reports success.
            Data.Write(path, next, backup || !File.Exists(path + ".bak"), compact: true);
            PublishLibrary(next);
        }

        void PublishLibrary(Library next)
        {
            saveRevision++;
            bool coversOnly = ReferenceEquals(lib,next);
            lib = next;
            if (!coversOnly) Catalog.IndexLibrary(lib.Works);
            coverSave.Stop();
        }

        // Only background cover/metadata updates use this lane. A newer edit, restore,
        // thumbnail or window close supersedes a pending snapshot before it can publish.
        long saveRevision;
        readonly SemaphoreSlim automaticWriter = new SemaphoreSlim(1,1);
        Task<Data.PreparedLibrary> preparing;
        Task<bool> TrySaveAutomatic(Library next) => SaveInBackground(next,false,null);

        async Task<bool> SaveInBackground(Library next,bool rotate,Func<bool> allowed)
        {
            long revision = saveRevision;
            bool Current() => !coverStop.IsCancellationRequested && revision==saveRevision && (allowed==null || allowed());
            await automaticWriter.WaitAsync();
            try
            {
                if (!Current()) return false;
                preparing = Task.Run(()=>Data.PrepareLibrary(path,next,true));
                using (var prepared = await preparing)
                {
                    if (!Current()) return false;
                    var backup = path + ".bak";
                    prepared.Commit(rotate || !File.Exists(backup) ? backup : null);
                    PublishLibrary(next);
                    return true;
                }
            }
            finally
            {
                preparing = null;
                automaticWriter.Release();
            }
        }

        async void SaveCoversInBackground()
        {
            if (!coverSave.IsEnabled || preparing!=null || coverStop.IsCancellationRequested) return;
            var revision = saveRevision;
            try { await TrySaveAutomatic(lib); }
            catch (Exception ex)
            {
                if (coverStop.IsCancellationRequested || revision!=saveRevision) return;
                coverSave.Stop();
                Notify("封面已显示，保存到作品库失败：" + ex.Message);
            }
        }

        void FlushCovers()
        {
            if (!coverSave.IsEnabled) return;
            try { SaveLibrary(lib, false); }
            catch (Exception ex)
            {
                coverSave.Stop();
                Notify("封面已显示，保存到作品库失败：" + ex.Message);
            }
        }
    }
}
