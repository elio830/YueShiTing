using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Journal.UI;

namespace Journal
{
    static partial class Pictures
    {
        internal static Size FitCover(ImageSource source, string kind, double maxWidth, double maxHeight)
        {
            double ratio = source is BitmapSource b && b.PixelHeight > 0 ? (double)b.PixelWidth/b.PixelHeight : kind == "音乐" ? 1 : 2.0/3;
            double width = Math.Min(maxWidth, maxHeight * ratio);
            return new Size(width, width / ratio);
        }

        internal static Button Preview(Window owner, Pick p, MatchItem item, byte[] thumb, bool online, double width, double height)
        {
            var source = Safe(thumb, 200);
            var size = FitCover(source, p.Kind, width, height);
            var preview = Name(Btn("查看封面", () => ShowCover(owner, p, item, thumb, online)), "查看《" + p.Display + "》的封面");
            preview.ToolTip = source == null ? "查看或查找封面" : "查看完整封面 · 联网时尝试高清图";
            preview.Padding = new Thickness(0);
            preview.Background = B(Tint(p.Kind));
            preview.HorizontalAlignment = HorizontalAlignment.Left;
            preview.VerticalAlignment = VerticalAlignment.Top;
            preview.Content = new Border { Width = size.Width, Height = size.Height,
                Child = source == null ? (FrameworkElement)new TextBlock { Text = Mark(p.Kind) + "  ⤢", FontSize = 21,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                    : new Image { Source = source, Stretch = Stretch.Uniform } };
            return preview;
        }

        internal static void ShowCover(Window owner, Pick p, MatchItem item, byte[] thumb, bool online)
        {
            var work = SystemParameters.WorkArea;
            var dialog = new Window { Owner = owner, Title = p.Display + " · 完整封面", Width = Math.Min(870, work.Width),
                Height = Math.Min(840, work.Height), WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
            var body = new DockPanel { Margin = new Thickness(14) };
            var notice = T("", 13, Muted);
            var close = Small("关闭", () => dialog.Close()); close.IsCancel = true;
            Desk.DockTop(body, Ends(notice, close));
            var image = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(1,10,1,4), Source = Safe(thumb, 1000) };
            body.Children.Add(image);
            dialog.Content = body;
            var stop = new CancellationTokenSource();
            var token = stop.Token;
            dialog.Closed += (o,e) => { stop.Cancel(); stop.Dispose(); };
            dialog.PreviewKeyDown += (o,e) => { if (e.Key == Key.Escape) dialog.Close(); };
            string SizeText() => image.Source is BitmapSource bitmap ? bitmap.PixelWidth + " × " + bitmap.PixelHeight : "";
            notice.Text = online ? "正在查找同一版本的高清图…" : image.Source == null ? "暂无封面，联网后可补查。" : "本地封面 · " + SizeText();
            dialog.Loaded += async (o,e) =>
            {
                if (item == null) item = Catalog.LocalItem(p);
                if (WorkTypes.Normalize(p.Kind, p.Form) == WorkTypes.Musical)
                {
                    notice.Text = "舞台音乐剧不沿用同名电影的封面。";
                    return;
                }
                try
                {
                    var best = await Task.Run(() => ArtFile(p, item, online, token), token);
                    if (token.IsCancellationRequested) return;
                    if (best != null && (!(image.Source is BitmapSource old) || Math.Max(best.PixelWidth,best.PixelHeight) > Math.Max(old.PixelWidth,old.PixelHeight))) image.Source = best;
                    notice.Text = image.Source == null ? "该版本暂无可用封面；未用其他版本替代。" :
                        (ReferenceEquals(image.Source,best) ? "完整封面 · " : "本地缩略图 · 高清源未取得 · ") + SizeText();
                }
                catch (OperationCanceledException) { }
                catch { if (!token.IsCancellationRequested) notice.Text = image.Source == null ? "封面暂不可用。" : "高清源暂不可用 · 已显示本地封面。"; }
            };
            dialog.ShowDialog();
        }

        static string ArtCacheFile(MatchItem item)
        {
            string hash;
            using (var sha = SHA256.Create()) hash = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(
                string.Join("|", item.Key, item.Pic, item.Douban, item.Imdb, item.Ol, item.Bgm)))).Replace('/', '_').Replace('+', '-').TrimEnd('=');
            return Path.Combine(Catalog.CacheDir,"高清封面",hash+".jpg");
        }

        internal static BitmapSource CachedArt(MatchItem item)
        {
            if (item == null) return null;
            try
            {
                var file = ArtCacheFile(item);
                var info = new FileInfo(file);
                if (info.Exists && info.Length <= Catalog.ArtworkLimit && Safe(File.ReadAllBytes(file),1200) is BitmapSource hit) return hit;
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            return null;
        }

        static async Task<BitmapSource> ArtFile(Pick p, MatchItem item, bool online, CancellationToken token)
        {
            var cached = CachedArt(item);
            if (cached != null) return cached;
            if (!online) return null;
            var file = ArtCacheFile(item);
            var folder = Path.GetDirectoryName(file);
            var bytes = await Catalog.FindCover(p,item,token,large:true).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (bytes == null || !(Safe(bytes,1200) is BitmapSource image)) return null;
            string pending = Data.PendingFile(file);
            try
            {
                if (Math.Max(image.PixelWidth,image.PixelHeight) >= 400)
                {
                    Directory.CreateDirectory(folder);
                    File.WriteAllBytes(pending,bytes);
                    if (File.Exists(file)) File.Replace(pending,file,null); else File.Move(pending,file);
                    foreach (var stale in new DirectoryInfo(folder).GetFiles("*.jpg").OrderByDescending(f=>f.LastWriteTimeUtc).Skip(100)) stale.Delete();
                }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            finally { try { if (File.Exists(pending)) File.Delete(pending); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            return image;
        }
    }
}
