using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static Journal.UI;

namespace Journal
{
    [DataContract]
    public class JournalAttachment
    {
        [DataMember] public string File, Name, Caption;
        [DataMember] public long Bytes;
        [DataMember(EmitDefaultValue=false)] public string GroupCaption;
        // Only the unsaved editor holds this; absolute private paths never enter exports.
        internal string PendingPath;
    }

    static class JournalMedia
    {
        internal const int MaxCount = 12;
        internal const long ImageLimit = 20L * 1024 * 1024, VideoLimit = 100L * 1024 * 1024;
        internal static string Reflection(string kind) => kind == "书籍" ? "读后感" : kind == "影视" ? "观后感" : kind == "音乐" ? "听后感" : "读后感 / 观后感 / 听后感";
        internal static bool Video(string name) => new[]{".mp4", ".mov", ".wmv"}.Contains(Path.GetExtension(name).ToLowerInvariant());
        internal static bool ValidFile(string name) => name != null && Regex.IsMatch(name, @"\A[a-f0-9]{64}\.(jpg|jpeg|png|bmp|gif|mp4|mov|wmv)\z");
        internal static void Validate(List<JournalAttachment> list)
        {
            if (list == null) return;
            Data.Check(list.Count <= MaxCount, "每条记录最多添加 12 个图片或视频附件。");
            foreach (var x in list)
                Data.Check(x != null && ValidFile(x.File) && x.Bytes > 0 && x.Bytes <= (Video(x.File) ? VideoLimit : ImageLimit) &&
                    Data.Filled(x.Name) && x.Name.Length <= 240 && x.Name.IndexOfAny(new[]{'/', '\\', '\0'}) < 0 &&
                    (x.Caption?.Length ?? 0) <= 2000 && (x.GroupCaption?.Length ?? 0) <= 26000, "记录附件信息无效。");
            Data.Check(list.Select(x => x.File).Distinct().Count() == list.Count, "同一记录不能重复添加相同附件。");
        }
        internal static string Root(string libraryPath) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(libraryPath)), "记忆附件");
        internal static string Stored(string libraryPath, JournalAttachment x)
        {
            Data.Check(x != null && ValidFile(x.File), "附件路径无效。");
            return Path.Combine(Root(libraryPath), x.File);
        }
        internal static string Hash(Stream stream)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }
        internal static BitmapSource Picture(string path, int width)
        {
            using (var f = File.OpenRead(path))
            {
                var header = BitmapDecoder.Create(f, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                Data.Check(header.PixelWidth <= 20000 && header.PixelHeight <= 20000 && (long)header.PixelWidth * header.PixelHeight <= 100000000, "图片尺寸过大，无法预览。");
                int orientation = 1;
                try
                {
                    var meta = header.Metadata as BitmapMetadata;
                    var value = meta?.GetQuery("/app1/ifd/{ushort=274}");
                    if (value != null) orientation = Convert.ToInt32(value);
                }
                catch { }
                f.Position = 0;
                var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad;
                b.DecodePixelWidth = width; b.StreamSource = f; b.EndInit(); b.Freeze();
                var transform = new TransformGroup();
                if (orientation == 3) transform.Children.Add(new RotateTransform(180));
                if (orientation >= 5 && orientation <= 7) transform.Children.Add(new RotateTransform(90));
                if (orientation == 8) transform.Children.Add(new RotateTransform(270));
                if (orientation == 2 || orientation == 5) transform.Children.Add(new ScaleTransform(-1, 1));
                if (orientation == 4 || orientation == 7) transform.Children.Add(new ScaleTransform(1, -1));
                if (transform.Children.Count == 0) return b;
                var oriented = new TransformedBitmap(b, transform); oriented.Freeze(); return oriented;
            }
        }
        internal static JournalAttachment Prepare(string path)
        {
            var name = Path.GetFileName(path);
            var ext = Path.GetExtension(path).ToLowerInvariant();
            Data.Check(ValidFile(new string('a', 64) + ext), "支持 JPG、PNG、BMP、GIF 图片和 MP4、MOV、WMV 视频。");
            string hash; long length;
            using (var f = File.OpenRead(path))
            {
                length = f.Length;
                Data.Check(length > 0 && length <= (Video(name) ? VideoLimit : ImageLimit), "图片请控制在 20 MB 内，短视频请控制在 100 MB 内。");
                if (!Video(name))
                {
                    var decoder = BitmapDecoder.Create(f, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                    var frame = decoder.Frames[0];
                    Data.Check(frame.PixelWidth <= 20000 && frame.PixelHeight <= 20000 && (long)frame.PixelWidth * frame.PixelHeight <= 100000000, "图片尺寸过大，请缩小后添加。");
                }
                else
                {
                    var header = new byte[16]; f.Read(header, 0, header.Length);
                    Data.Check(ext == ".wmv" ? header.Take(4).SequenceEqual(new byte[]{0x30,0x26,0xb2,0x75}) :
                        new[]{"ftyp", "moov", "mdat", "wide"}.Contains(System.Text.Encoding.ASCII.GetString(header, 4, 4)), "视频文件格式与扩展名不符。");
                }
                f.Position = 0; hash = Hash(f);
            }
            var item = new JournalAttachment { File = hash + ext, Name = name, Bytes = length, PendingPath = Path.GetFullPath(path) };
            Validate(new List<JournalAttachment>{item}); return item;
        }
        internal static bool Verify(string path, JournalAttachment item)
        {
            if (!File.Exists(path)) return false;
            using (var f = File.OpenRead(path)) return f.Length == item.Bytes && Hash(f) == item.File.Substring(0, 64);
        }
        internal static void Install(string source, string libraryPath, JournalAttachment item)
        {
            var dest = Stored(libraryPath, item);
            Directory.CreateDirectory(Root(libraryPath));
            if (Verify(dest, item)) return;
            var temp = Path.Combine(Root(libraryPath), Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var input = File.OpenRead(source))
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    Data.Check(input.Length == item.Bytes, "附件在选择后发生变化，请重新添加。");
                    input.CopyTo(output); output.Flush(true);
                }
                Data.Check(Verify(temp, item), "附件内容发生变化或复制失败，请重新添加。");
                if (File.Exists(dest)) File.Replace(temp, dest, null); else File.Move(temp, dest);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        internal static Work Commit(string libraryPath, Work work)
        {
            Data.Validate(work);
            foreach (var x in Experience.AllMedia(work))
                if (x.PendingPath != null) Install(x.PendingPath, libraryPath, x);
            // Immutable files are retained for .bak recovery even when a record is edited or deleted.
            return Data.Copy(work);
        }
        internal static void ExportOriginal(string destination,string libraryPath,JournalAttachment item)
        {
            var dest=Path.GetFullPath(destination);
            Data.Check(!dest.StartsWith(Root(libraryPath)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),
                "请另存到记忆附件目录以外的位置。");
            using(var input=File.OpenRead(Stored(libraryPath,item)))
            {
                Data.Check(input.Length==item.Bytes && Hash(input)==item.File.Substring(0,64),"附件内容不完整，请从备份恢复。");
                input.Position=0;
                Data.AtomicExport(dest,output=>input.CopyTo(output),Path.GetExtension(item.File));
            }
        }
        internal static string Caption(List<JournalAttachment> items)
        {
            if (items == null) return "";
            return items.Select(x=>x.GroupCaption).FirstOrDefault(Data.Filled)
                ?? string.Join(Environment.NewLine, items.Select(x=>x.Caption).Where(Data.Filled));
        }

        internal static Grid Tile(FrameworkElement preview, string name, bool editing, params Button[] buttons)
        {
            var tile = new Grid { Width=editing?106:128, Height=editing?100:120, Margin=new Thickness(0,0,6,6),
                Background=B("#E9EDE6"), ClipToBounds=true, ToolTip=name };
            tile.Children.Add(preview);
            var tools = H(buttons);
            tools.HorizontalAlignment=HorizontalAlignment.Right;
            tools.VerticalAlignment=VerticalAlignment.Top;
            tools.Margin=new Thickness(3);
            foreach(var button in buttons)
            {
                button.MinHeight=button.Height=24;
                button.MinWidth=24;
                button.Padding=new Thickness(4,0,4,0);
                button.Margin=new Thickness(1,0,0,0);
                button.ToolTip=button.Content;
            }
            Action update=()=>{
                tools.IsHitTestVisible=tile.IsMouseOver || tile.IsKeyboardFocusWithin;
                tools.Opacity=tools.IsHitTestVisible?1:0;
            };
            tile.MouseEnter+=(s,e)=>update();
            tile.MouseLeave+=(s,e)=>update();
            tile.IsKeyboardFocusWithinChanged+=(s,e)=>update();
            update();
            tile.Children.Add(tools);
            return tile;
        }

        internal static UIElement Display(Window owner, string libraryPath, List<JournalAttachment> items)
        {
            var grid = new WrapPanel { Margin=new Thickness(0,10,0,0) };
            var panel = V(grid);
            foreach (var x in items ?? new List<JournalAttachment>())
            {
                var file = Stored(libraryPath, x);
                var save=Small("另存原文件…", () =>
                {
                    try
                    {
                        var fd = new SaveFileDialog { FileName = x.Name, Filter = "原始附件|*" + Path.GetExtension(x.File), AddExtension = true, DefaultExt = Path.GetExtension(x.File) };
                        if (fd.ShowDialog(owner) == true) ExportOriginal(fd.FileName,libraryPath,x);
                    }
                    catch (Exception e) { Warn(owner, e); }
                });
                save.Visibility=File.Exists(file)?Visibility.Visible:Visibility.Collapsed;
                grid.Children.Add(Tile(Preview(owner,file,x.Name,false),x.Name,false,save));
            }
            var note=Caption(items);
            if(Data.Filled(note)) panel.Children.Add(Gap(T(note,13),0,4));
            return panel;
        }
        internal static FrameworkElement Preview(Window owner, string file, string name, bool compact)
        {
            if (file == null || !File.Exists(file))
                return Card(T("找不到原文件，请重新添加或恢复附件。", 12, Muted), "#F0F1EB", 12);
            if (!Video(file))
            {
                try
                {
                    var img = new Image { Source = Picture(file, 420), Stretch = Stretch.Uniform, Height = compact ? 100 : 120 };
                    var button = Small("查看图片：" + name, () => ShowPicture(Window.GetWindow(img) ?? owner, file, name));
                    button.Content = img; button.Padding = new Thickness(0); button.ToolTip = name + " · 点击查看完整图片";
                    button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                    return button;
                }
                catch (Exception ex) { return Card(T("图片预览失败：" + ex.Message, 12, Muted), "#F0F1EB", 12); }
            }
            return new JournalVideoPreview(file, compact);
        }

        internal static void ShowPicture(Window owner, string file, string name)
        {
            try
            {
                var img = new Image { Source = Picture(file, 0), Stretch = Stretch.Uniform };
                var fit = new Viewbox { Stretch = Stretch.Uniform, Child = img };
                var win = new Window { Owner = owner, Title = name, Width = Math.Min(1100, SystemParameters.WorkArea.Width - 40), Height = Math.Min(850, SystemParameters.WorkArea.Height - 40), WindowStartupLocation = WindowStartupLocation.CenterOwner, Style = (Style)Application.Current.FindResource(typeof(Window)) };
                var dock = new DockPanel(); var full = new CheckBox { Content = "原始尺寸（可滚动查看）", Margin = new Thickness(12) };
                var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                var content = new ContentControl { Content = fit };
                full.Checked += (s,e) => { fit.Child = null; scroll.Content = img; content.Content = scroll; };
                full.Unchecked += (s,e) => { scroll.Content = null; fit.Child = img; content.Content = fit; };
                DockPanel.SetDock(full, Dock.Top); dock.Children.Add(full); dock.Children.Add(content); win.Content = dock; win.ShowDialog();
            }
            catch (Exception e) { Warn(owner, e); }
        }
    }

    sealed partial class AttachmentEditor : StackPanel
    {
        readonly List<JournalAttachment> items;
        readonly StackPanel list = V();
        readonly TextBox caption;
        readonly StackPanel captionField;
        readonly Window owner;
        bool preparing;
        readonly TextBlock summary = T("", 12, Muted);
        internal async Task AddFiles(IEnumerable<string> paths)
        {
            Data.Check(!preparing, "附件正在检查。");
            preparing = true;
            var errors = new List<string>();
            int firstNew = items.Count;
            try
            {
                foreach (var path in paths)
                {
                    try
                    {
                        Data.Check(items.Count < JournalMedia.MaxCount, "每条记录最多 12 个附件。");
                        var x = await Task.Run(() => JournalMedia.Prepare(path));
                        if (!IsLoaded) return;
                        if (!items.Any(i => i.File == x.File)) items.Add(x);
                    }
                    catch (Exception ex) { errors.Add(Path.GetFileName(path) + "：" + ex.Message); }
                }
                Draw();
                if (items.Count > firstNew)
                    _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
                    {
                        if (!IsLoaded) return;
                        var grid = list.Children.OfType<WrapPanel>().FirstOrDefault();
                        if (grid != null && firstNew < grid.Children.Count)
                            ((FrameworkElement)grid.Children[firstNew]).BringIntoView();
                    }));
            }
            finally { preparing = false; if(!IsLoaded)ClearPasteFiles(); }
            Data.Check(errors.Count == 0, string.Join("\n", errors));
        }
        internal AttachmentEditor(Window owner, List<JournalAttachment> source = null)
        {
            this.owner = owner;
            items = source == null ? new List<JournalAttachment>() : Data.Copy(source);
            caption=Box(JournalMedia.Caption(items),54);
            caption.MaxLength=26000;
            captionField=Field("附言（可留空）",caption);
            var add = Small("添加图片 / 短视频…", null);
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.Click += async (s,e) =>
            {
                var dialog = new OpenFileDialog { Multiselect = true, Filter = "图片和视频|*.jpg;*.jpeg;*.png;*.gif;*.bmp;*.mp4;*.mov;*.wmv" };
                if (dialog.ShowDialog(Window.GetWindow(this) ?? owner) != true) return;
                add.IsEnabled = false;
                add.Content = "正在检查附件…";
                try { await AddFiles(dialog.FileNames); }
                catch (Exception ex) { if (IsLoaded) Warn(Window.GetWindow(this) ?? owner, ex); }
                finally
                {
                    add.IsEnabled = true; add.Content = "添加图片 / 短视频…";
                }
            };
            pasteButton=Small("粘贴图片", async ()=>
            {
                try
                {
                    if(Clipboard.ContainsFileDropList()) { await AddFiles(Clipboard.GetFileDropList().Cast<string>()); return; }
                    var image=Clipboard.GetImage();Data.Check(image!=null,"剪贴板里没有图片。");
                    var temp=Path.Combine(Path.GetTempPath(),"yst-paste-"+Guid.NewGuid().ToString("N")+".png");
                    var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
                    pasteFiles.Add(temp);
                    using(var f=File.Create(temp))png.Save(f);
                    await AddFiles(new[]{temp});
                }
                catch(Exception ex){Warn(Window.GetWindow(this)??owner,ex);}
            });
            AllowDrop=true;
            PreviewDragOver+=(s,e)=>{if(!e.Data.GetDataPresent(DataFormats.FileDrop))return;e.Effects=DragDropEffects.Copy;e.Handled=true;};
            PreviewDrop+=async(s,e)=>{if(!e.Data.GetDataPresent(DataFormats.FileDrop))return;e.Handled=true;try{await AddFiles((string[])e.Data.GetData(DataFormats.FileDrop));}catch(Exception ex){Warn(Window.GetWindow(this)??owner,ex);}};
            Loaded+=(s,e)=>
            {
                var window=Window.GetWindow(this);
                if(window==null || hooked==window)return;
                hooked=window;window.PreviewKeyDown+=PasteKey;
                window.Closed+=Release;
            };
            Unloaded+=Release;
            AddTransferControls(add,pasteButton);
            Children.Add(T("可拖入图片或视频，也可按 Ctrl+V 粘贴图片。",11,Muted));
            Children.Add(list); Draw();
        }
        readonly Button pasteButton;
        readonly List<string> pasteFiles=new List<string>();
        Window hooked;
        void Release(object sender,EventArgs e)
        {
            EndTransfer();
            if(hooked!=null){hooked.PreviewKeyDown-=PasteKey;hooked.Closed-=Release;hooked=null;}
            if(!preparing)ClearPasteFiles();
        }
        void ClearPasteFiles()
        {
            foreach(var file in pasteFiles)
                try{File.Delete(file);}catch(IOException){}catch(UnauthorizedAccessException){}
            pasteFiles.Clear();
        }
        void PasteKey(object sender,System.Windows.Input.KeyEventArgs e)
        {
            try
            {
            if(IsLoaded && e.Key==System.Windows.Input.Key.V && System.Windows.Input.Keyboard.Modifiers==System.Windows.Input.ModifierKeys.Control && (Clipboard.ContainsImage() || Clipboard.ContainsFileDropList()))
            {
                e.Handled=true;
                pasteButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            }
            catch(Exception ex){e.Handled=true;Warn(Window.GetWindow(this)??owner,ex);}
        }
        internal void Move(JournalAttachment item,int offset)
        {
            if(preparing)return;
            int from=items.IndexOf(item),to=from+offset;
            if(from<0||to<0||to>=items.Count)return;
            items.RemoveAt(from);items.Insert(to,item);Draw();
        }
        internal bool ChangedFrom(List<JournalAttachment> before) => preparing ||
            (items.Count>0 && caption.Text!=JournalMedia.Caption(before)) ||
            !items.Select(x=>new { x.File,x.Name }).SequenceEqual(
                (before??new List<JournalAttachment>()).Select(x=>new { x.File,x.Name }));
        internal List<JournalAttachment> Value()
        {
            Data.Check(!preparing, "附件正在检查，请稍候再保存。");
            Data.Check(transfer?.Busy!=true,"手机文件正在传入，请传完再保存。");
            if(items.Count==0) return null;
            // Keep the note with the group when the first tile is moved or removed.
            if(items.Any(x=>x.GroupCaption!=null) || caption.Text!=JournalMedia.Caption(items))
            {
                foreach(var item in items) item.Caption=item.GroupCaption=null;
                if(Data.Filled(caption.Text)) items[0].GroupCaption=caption.Text;
            }
            return items.ToList();
        }
        internal PhoneTransfer ActiveTransfer=>transfer;
        void Draw()
        {
            list.Children.Clear();
            summary.Text = items.Count == 0 ? "" : "已添加 " + items.Count(x => !JournalMedia.Video(x.File)) + " 张图片 · " + items.Count(x => JournalMedia.Video(x.File)) + " 个视频";
            if(items.Count==0) { caption.Clear(); return; }
            var grid = new WrapPanel { Margin=new Thickness(0,8,0,0) };
            list.Children.Add(grid);
            foreach (var x in items)
            {
                var remove = Small("移除", () => { items.Remove(x); Draw(); });
                var desk = owner as Desk ?? owner.Owner as Desk;
                var source = x.PendingPath ?? (desk == null ? null : JournalMedia.Stored(desk.LibraryPath, x));
                var preview = JournalMedia.Preview(Window.GetWindow(this) ?? owner, source, x.Name, true);
                var earlier=Small("前移",()=>Move(x,-1));earlier.IsEnabled=x!=items.First();
                var later=Small("后移",()=>Move(x,1));later.IsEnabled=x!=items.Last();
                var tile=JournalMedia.Tile(preview,x.Name,true,earlier,later,remove);
                earlier.Content="←"; later.Content="→";
                grid.Children.Add(tile);
            }
            list.Children.Add(captionField);
        }
    }

    // One paused video surface is shared by drafts and saved records.
    sealed class JournalVideoPreview : Grid
    {
        internal readonly MediaElement Player;
        internal bool Ready { get; private set; }
        bool playing, opening, atPoster = true;
        readonly string file;
        readonly TextBlock status = T("正在读取视频预览…", 12, Muted);
        internal JournalVideoPreview(string file, bool compact, bool expanded=false)
        {
            this.file = file;
            Player = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, ScrubbingEnabled = true, Stretch = Stretch.Uniform, Height = expanded ? 400 : compact ? 100 : 120, Volume = 0 };
            Children.Add(new Border { Background = Brushes.Black, Child = Player });
            ToolTip=status;
            Action sync=null;
            if(!expanded)
            {
                var expand=Small("放大播放",()=>{
                    playing=false; Player.Pause(); sync?.Invoke();
                    var large=new JournalVideoPreview(file,false,true);
                    var window=new Window { Owner=Window.GetWindow(this),Title=Path.GetFileName(file),
                        Width=720,Height=460,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=large };
                    large.playing=true;
                    window.ShowDialog();
                });
                expand.Content="放大"; expand.ToolTip="放大播放";
                expand.HorizontalAlignment=HorizontalAlignment.Right;
                expand.VerticalAlignment=VerticalAlignment.Bottom;
                expand.Padding=new Thickness(4,0,4,0); expand.MinHeight=24;
                Children.Add(expand);
            }
            var play = Small("播放", () => { playing = true; Player.Volume = 0.5; Open(); if (Ready) { if (atPoster) Player.Position = TimeSpan.Zero; atPoster = false; Player.Play(); } });
            var pause = Small("暂停", () => { playing = false; Player.Pause(); });
            var stop = Small("停止", () => { playing = false; atPoster = false; Player.Pause(); Player.Position = TimeSpan.Zero; });
            var controls = H(play,pause,stop);
            controls.VerticalAlignment=VerticalAlignment.Bottom;
            controls.HorizontalAlignment=HorizontalAlignment.Left;
            foreach(var b in new[]{play,pause,stop}) { b.MinHeight=24; b.Padding=new Thickness(4,1,4,1); }
            sync=()=>{
                play.Visibility=playing?Visibility.Collapsed:Visibility.Visible;
                pause.Visibility=playing?Visibility.Visible:Visibility.Collapsed;
                stop.Visibility=atPoster?Visibility.Collapsed:Visibility.Visible;
            };
            foreach(var b in new[]{play,pause,stop}) b.Click+=(s,e)=>sync();
            sync();
            Children.Add(controls);
            Player.MediaOpened += (s,e) =>
            {
                Ready = true; opening = false; play.Content="播放";
                status.Text = "视频 · " + (Player.NaturalDuration.HasTimeSpan ? Player.NaturalDuration.TimeSpan.ToString(@"mm\:ss") : "点击播放");
                if (playing) { atPoster = false; Player.Position = TimeSpan.Zero; Player.Volume = 0.5; Player.Play(); }
                else
                {
                    atPoster = true; Player.Volume = 0; Player.Pause();
                    var previewAt = TimeSpan.FromSeconds(Player.NaturalDuration.HasTimeSpan ? Math.Min(10, Player.NaturalDuration.TimeSpan.TotalSeconds * 0.25) : 0);
                    // MediaElement applies its pending source state after MediaOpened; seek after that completes.
                    _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
                    {
                        if (IsLoaded && Ready && !playing && atPoster) Player.Position = previewAt;
                    }));
                }
            };
            Player.MediaOpened += (s,e) => sync();
            Player.MediaFailed += (s,e) =>
            {
                opening = playing = Ready = false; Player.Close(); Player.Source = null;
                sync(); play.Content="重试"; status.Text = "当前系统无法预览此视频编码，原文件仍会保留。";
            };
            Player.MediaEnded += (s,e) => { playing = false; Player.Pause(); Player.Position = TimeSpan.Zero; sync(); };
            Loaded += (s,e) => Open();
            Unloaded += (s,e) => { opening = playing = Ready = false; atPoster = true; Player.Close(); Player.Source = null; };
        }
        void Open()
        {
            if (opening || Ready) return;
            opening = true; status.Text = "正在读取视频预览…";
            Player.Source = new Uri(file); Player.Pause();
        }
    }
}
