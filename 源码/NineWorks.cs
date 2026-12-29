using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static Journal.UI;

namespace Journal
{
    static class NineWorks
    {
        internal const int Limit = 9;
        internal static readonly string[] Themes = { "书籍", "电影", "动漫", "专辑", "单曲" };
        static readonly string[] names = { "九本书", "九部电影", "九部动漫", "九张专辑", "九首单曲" };
        static readonly string[] colors = { "#3D5B4D", "#47566B", "#6B5370", "#7B5552", "#426B6A" };
        internal static string Title(string theme) => "构成我的" + names[Array.IndexOf(Themes, theme)];
        internal static string Kind(string theme) => theme == "书籍" ? "书籍" : theme == "电影" || theme == "动漫" ? "影视" : "音乐";
        internal static bool Fits(Work w, string theme) => w.Kind == Kind(theme) &&
            (theme == "书籍" || WorkTypes.Of(w) == theme || (theme == "电影" && WorkTypes.Of(w) == "纪录片"));
        internal static bool Unclassified(Work w, string theme) => w.Kind == Kind(theme) && WorkTypes.Of(w) == null;
        internal static bool ValidBoard(string theme, List<string> ids) => Themes.Contains(theme) && ids != null &&
            ids.Count <= Limit && ids.All(Data.Filled) && ids.Distinct(StringComparer.OrdinalIgnoreCase).Count() == ids.Count;
        internal static List<Work> Selected(Library library, string theme)
        {
            if (!library.NineBoards.TryGetValue(theme, out var ids)) return new List<Work>();
            var byId = library.Works.ToDictionary(w => w.Id, StringComparer.OrdinalIgnoreCase);
            var selected = new List<Work>();
            foreach (var work in ids.Where(byId.ContainsKey).Select(id => byId[id]))
                if ((Fits(work, theme) || Unclassified(work, theme)) && !selected.Any(w => Same(w, work))) selected.Add(work);
            return selected;
        }

        internal static bool Same(Work a, Work b) => string.Equals(a.Id, b.Id, StringComparison.OrdinalIgnoreCase) || Pick.From(a).Same(Pick.From(b));

        // Prepare changes on a new list. The page only switches to it after a successful save.
        internal static List<Work> Arrange(IReadOnlyList<Work> current, Work pick, int replaceIndex = -1)
        {
            if (pick == null || replaceIndex < -1 || replaceIndex >= current.Count ||
                (replaceIndex < 0 && current.Count >= Limit) || current.Any(w => Same(w, pick))) return null;
            var result = current.ToList();
            if (replaceIndex == -1) result.Add(pick);
            else result[replaceIndex] = pick;
            return result;
        }

        internal static List<Work> Move(IReadOnlyList<Work> current, int from, int to)
        {
            if (from < 0 || from >= current.Count || to < 0 || to >= current.Count || from == to) return null;
            var result = current.ToList();
            result.RemoveAt(from);
            result.Insert(to, current[from]);
            return result;
        }

        internal static Image Art(ImageSource cover)
        {
            var image = new Image { Source = cover, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            return image;
        }

        internal static FrameworkElement Tile(Work work, ImageSource cover, int index, bool active)
        {
            var number = (index + 1).ToString("00");
            var face = new Grid();
            var badge = LineText(number, 11, active ? GreenText : Muted, true);
            badge.FontFamily = new FontFamily("Segoe UI");
            badge.HorizontalAlignment = HorizontalAlignment.Left;
            badge.VerticalAlignment = VerticalAlignment.Top;
            var stack = new DockPanel();
            if (work != null)
            {
                var title = LineText(Caption(work), 13, active ? GreenText : Ink, true);
                title.TextAlignment = TextAlignment.Center;
                DockPanel.SetDock(title, Dock.Bottom);
                stack.Children.Add(Gap(title, 3, 6, 3, 0));
                if (cover != null)
                {
                    var image = Art(cover);
                    image.Effect = new System.Windows.Media.Effects.DropShadowEffect
                    {
                        ShadowDepth = 2, BlurRadius = 6, Opacity = Night ? 0.45 : 0.20, Direction = 280
                    };
                    face.Children.Add(Gap(image, 16, 1, 16, 1));
                }
                else
                {
                    var label = V(Icon(work.Kind, Accent(work.Kind), 25), Gap(T("暂无封面", 11, Muted), 0, 6));
                    label.HorizontalAlignment = HorizontalAlignment.Center;
                    label.VerticalAlignment = VerticalAlignment.Center;
                    face.Children.Add(label);
                }
            }
            else
            {
                face.Children.Add(Icon("plus", "#859888", 18));
            }
            face.Children.Add(badge);
            if (active)
            {
                var tick = T("✓", 12, "#FFFFFF", true);
                tick.TextAlignment = TextAlignment.Center;
                face.Children.Add(new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9),
                    Background = B(Green), HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top, Child = tick });
            }
            stack.Children.Add(face);
            return stack;
        }

        internal static ImageSource Cover(Library library, Work work)
        {
            library.NineCovers.TryGetValue(work.Id, out var image);
            var custom = Pictures.Safe(image, 720);
            if (custom != null) return custom;
            var thumbnail = Pictures.Safe(work.External?.Thumbnail, 720) as BitmapSource;
            var large = Pictures.CachedArt(work.External?.Item);
            return large != null && (thumbnail == null || Math.Max(large.PixelWidth,large.PixelHeight) > Math.Max(thumbnail.PixelWidth,thumbnail.PixelHeight)) ? large : thumbnail;
        }

        internal static byte[] ReadLocalCover(string path)
        {
            Data.Check(new FileInfo(path).Length <= 12 * 1024 * 1024, "请选择不超过 12 MB 的图片。");
            var bytes = File.ReadAllBytes(path);
            var image = Pictures.Thumbnail(bytes, 720) ?? Pictures.Thumbnail(bytes, 540) ?? Pictures.Thumbnail(bytes, 360);
            Data.Check(image != null, "这张图片转为封面后过大，请缩小后再试。");
            return image;
        }

        internal static string Caption(Work work) => ChineseTitles.Caption(ChineseTitles.For(work));
        internal static TextBlock LineText(string value, double size, string color, bool bold = false)
        {
            var t = T(value, size, color, bold);
            t.TextWrapping = TextWrapping.NoWrap;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            return t;
        }

        internal static BitmapSource Picture(string theme, IReadOnlyList<Work> works, Func<Work, ImageSource> cover)
        {
            const int width = 840, height = 1120;
            var accent = colors[Array.IndexOf(Themes, theme)];
            // Export colors are fixed so a shared image is identical in day and night mode.
            Brush Paint(string color) => (Brush)new BrushConverter().ConvertFromString(color);
            TextBlock Label(string value, double size, string color, bool bold = false) => new TextBlock
            {
                Text = value, FontFamily = new FontFamily("Microsoft YaHei UI"), FontSize = size,
                Foreground = Paint(color), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis
            };
            var canvas = new Canvas { Width = width, Height = height, Background = Paint("#F8F5EF") };
            void Place(UIElement child, double x, double y)
            {
                Canvas.SetLeft(child, x); Canvas.SetTop(child, y); canvas.Children.Add(child);
            }
            Place(new Border { Width = 20, Height = 3, Background = Paint(accent) }, 48, 38);
            Place(Label("阅视听  /  私人作品集", 12, accent), 79, 30);
            var heading = Label(Title(theme), 38, "#29382F", true);
            heading.FontFamily = new FontFamily("SimSun");
            Place(heading, 47, 63);
            Place(Label("留在我生命里的作品", 13, "#7C8076"), 49, 115);
            Place(new Border { Width = 744, Height = 1, Background = Paint("#DEDACF") }, 48, 145);
            for (int i = 0; i < Limit; i++)
            {
                const int tileWidth = 232, artHeight = 220;
                var w = i < works.Count ? works[i] : null;
                var photo = w == null ? null : cover(w);
                var num = (i + 1).ToString("00");
                var tile = new Canvas { Width = tileWidth, Height = 290 };
                var art = new Grid { Width = tileWidth, Height = artHeight, Background = Paint(w == null ? "#F4F1EA" : "#EEEAE1") };
                if (photo != null)
                {
                    var image = new Image { Source = photo, Stretch = Stretch.Uniform, Margin = new Thickness(9),
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                    art.Children.Add(image);
                }
                else
                {
                    var outline = new System.Windows.Shapes.Rectangle { Stroke = Paint("#DCD7CD"), StrokeThickness = 1,
                        StrokeDashArray = new DoubleCollection { 3, 5 }, Margin = new Thickness(1) };
                    art.Children.Add(outline);
                    var blank = Label(w == null ? num : "封面待补", w == null ? 27 : 14, "#B2ADA0");
                    if (w == null) blank.FontFamily = new FontFamily("Georgia");
                    blank.HorizontalAlignment = HorizontalAlignment.Center; blank.VerticalAlignment = VerticalAlignment.Center;
                    art.Children.Add(blank);
                }
                tile.Children.Add(art);
                if (w != null)
                {
                    var index = Label(num, 11, accent); Canvas.SetTop(index, artHeight + 12); tile.Children.Add(index);
                    var text = Label(Caption(w), 16, "#303C34", true);
                    text.Width = tileWidth - 28; text.TextWrapping = TextWrapping.Wrap;
                    text.LineHeight = 21; text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; text.MaxHeight = 42;
                    Canvas.SetLeft(text, 28); Canvas.SetTop(text, artHeight + 9); tile.Children.Add(text);
                    if (Data.Filled(w.Date))
                    {
                        var time = Label("体验于 " + w.Date, 11, "#83867B"); time.Width = tileWidth - 28;
                        Canvas.SetLeft(time, 28); Canvas.SetTop(time, artHeight + 54); tile.Children.Add(time);
                    }
                }
                Place(tile, 48 + i % 3 * 256, 167 + i / 3 * 296);
            }
            Place(new Border { Width = 744, Height = 1, Background = Paint("#DEDACF") }, 48, 1071);
            Place(Label("我的私人收藏", 11, "#83867B"), 48, 1085);
            var count = Label(works.Count + " / 9", 11, accent);
            count.Width = 100; count.TextAlignment = TextAlignment.Right;
            Place(count, 692, 1085);
            canvas.Measure(new Size(width, height));
            canvas.Arrange(new Rect(0, 0, width, height));
            canvas.UpdateLayout();
            var bitmap = new RenderTargetBitmap(width * 2, height * 2, 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(canvas);
            bitmap.Freeze();
            return bitmap;
        }

        internal static void WritePng(Stream file, BitmapSource bitmap)
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            png.Save(file);
        }
    }

    partial class Desk
    {
        DockPanel ninePage;
        string nineTheme = "书籍";
        TextBox nineSearch;
        void StopNine() { ninePage = null; nineSearch = null; }

        void ShowNine()
        {
            appearancePage = false;
            StopDiscovery();
            details?.Stop();
            details = null;
            openId = null;
            var p = ninePage = BasePage();
            Sidebar();
            page.Content = p;
            var theme = nineTheme;
            var selected = NineWorks.Selected(lib, theme);
            int active = selected.Count - 1;
            Work pending = null;
            List<Work> undoItems = null;
            int undoIndex = -1;

            var tabs = Name(H(), "九宫格主题");
            foreach (var name in NineWorks.Themes)
            {
                bool current = name == theme;
                var tab = Btn(name, () =>
                {
                    if (ninePage != p || current) return;
                    nineTheme = name;
                    ShowNine();
                }, current);
                AutomationProperties.SetAutomationId(tab, "NineTheme" + Array.IndexOf(NineWorks.Themes, name));
                tab.FontSize = 13;
                tab.MinHeight = 31;
                tab.Padding = new Thickness(13, 5, 13, 5);
                if (!current) tab.Background = Brushes.Transparent;
                else tab.FontWeight = FontWeights.SemiBold;
                tabs.Children.Add(tab);
            }
            var title = HeadingText(NineWorks.Title(theme), 28);
            var switcher = Card(tabs, Soft, 3, null);
            switcher.VerticalAlignment = VerticalAlignment.Center;
            var lead = NineWorks.LineText("", 13, Muted);
            var head = Ends(title, switcher);
            DockTop(p, V(head, Gap(lead, 0, 5, 0, 14)));

            var layout = Columns("37*", "16", "63*");
            var viewport = Scroll(layout);
            p.Children.Add(viewport);
            var catalog = new DockPanel();
            var editor = new DockPanel();
            var shelf = Card(catalog, padding: 15);
            var board = Card(editor, padding: 15);
            At(layout, shelf, 0);
            At(layout, board, 2);
            var total = T("", 12, Muted);
            var search = nineSearch = Name(Box(), "搜索入选作品");
            search.ToolTip = "搜索作品名、别名或创作者（Ctrl+F）";
            search.MinHeight = 36;
            search.Padding = new Thickness(32, 5, 29, 5);
            var field = new Grid();
            field.Children.Add(search);
            var lens = Gap(Icon("search", Muted, 14), 11);
            lens.HorizontalAlignment = HorizontalAlignment.Left;
            lens.IsHitTestVisible = false;
            field.Children.Add(lens);
            var placeholder = Gap(NineWorks.LineText("搜索作品名或创作者", 13, Muted), 32, 0, 5);
            placeholder.IsHitTestVisible = false;
            field.Children.Add(placeholder);
            var clear = Name(Small("×", () => { search.Clear(); search.Focus(); }), "清空九宫格搜索");
            clear.Width = 26;
            clear.FontSize = 17;
            clear.Padding = new Thickness(0);
            clear.Background = Brushes.Transparent;
            clear.HorizontalAlignment = HorizontalAlignment.Right;
            clear.Visibility = Visibility.Collapsed;
            field.Children.Add(Gap(clear, 0, 0, 3));
            var showUnknown = Name(new CheckBox { Content = "也显示未分类记录", FontSize = 12,
                IsChecked = false, Foreground = B(Muted) }, "也显示未分类记录");
            var available = lib.Works.AsEnumerable().Reverse().Where(w => NineWorks.Fits(w, theme) ||
                (theme != "书籍" && NineWorks.Unclassified(w, theme)))
                .Select(w => new { Work = w, Title = NineWorks.Caption(w),
                    Creator = Data.Filled(w.Creator) ? w.Creator : Pick.From(w).By,
                    Known = NineWorks.Fits(w, theme) }).ToList();
            bool hasUnknown = theme != "书籍" && available.Any(row => !row.Known);
            showUnknown.Visibility = hasUnknown ? Visibility.Visible : Visibility.Collapsed;
            showUnknown.IsChecked = hasUnknown && !available.Any(row => row.Known);
            DockTop(catalog, V(Ends(T("作品库", 17, Ink, true), total), Gap(field, 0, 11, 0, 8), Gap(showUnknown, 0, 0, 0, 6)));
            var previous = Small("上一页", null);
            var more = Small("下一页", null);
            var footer = T("", 12, Muted);
            footer.TextAlignment = TextAlignment.Center;
            var pages = Columns("Auto", "*", "Auto");
            At(pages, previous, 0);
            At(pages, footer, 1);
            At(pages, more, 2);
            DockPanel.SetDock(pages, Dock.Bottom);
            catalog.Children.Add(Gap(pages, 0, 10));
            int offset = 0;
            const int pageSize = 6;
            var candidates = new UniformGrid { Columns = 1, Rows = pageSize };
            var empty = Gap(T("", 13, Muted), 7, 12, 7, 0);
            var addFirst = Btn("记一部作品", Add, true);
            addFirst.HorizontalAlignment = HorizontalAlignment.Left;
            addFirst.Visibility = available.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            var emptyShelf = V(empty, Gap(addFirst, 7, 14));
            emptyShelf.VerticalAlignment = VerticalAlignment.Top;
            catalog.Children.Add(new Grid { Children = { candidates, emptyShelf } });

            var tally = T("", 13, GreenText, true);
            var preview = Small("预览海报", null);
            var copy = Small("复制图片", null);
            var save = Small("保存 PNG", null);
            save.Background = B(Green);
            save.Foreground = Brushes.White;
            var actions = H(preview, Gap(copy, 6), Gap(save, 6));
            var bar = Ends(H(T("我的九宫格", 17, Ink, true), Gap(tally, 10)), actions);
            var tiles = Name(new UniformGrid { Rows = 3, Columns = 3 }, "已入选作品");
            var caption = NineWorks.LineText("", 13, Ink, true);
            var hint = NineWorks.LineText("", 12, Muted);
            var up = Small("前移", null);
            var down = Small("后移", null);
            var remove = Small("移除", null);
            remove.Foreground = B(Rust);
            var setCover = Small("换封面…", null);
            var resetCover = Small("恢复封面", null);
            var undo = Small("撤销", null);
            undo.ToolTip = "撤销上一次选入、替换、移除或排序（Ctrl+Z）";
            var cancel = Small("取消替换", null);
            var controls = new WrapPanel();
            foreach (var b in new[] { up, down, setCover, resetCover, remove, undo, cancel })
                controls.Children.Add(Gap(b, 0, 0, 5, 3));
            var commands = Ends(V(caption, Gap(hint, 0, 2)), controls);
            DockTop(editor, Gap(bar, 0, 0, 0, 10));
            var bottom = new Border { BorderBrush = B(Line), BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(0, 10, 0, 0), Child = commands };
            DockPanel.SetDock(bottom, Dock.Bottom);
            editor.Children.Add(Gap(bottom, 0, 10));
            editor.Children.Add(Gap(tiles, -4, 0, -4, 0));

            // Keep the two panes aligned, with scrolling for short windows.
            void StackRow(Grid row, FrameworkElement second, bool stack)
            {
                if (row.RowDefinitions.Count == 0)
                {
                    row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                }
                Grid.SetColumn(second, stack ? 0 : 1);
                Grid.SetRow(second, stack ? 1 : 0);
                Grid.SetColumnSpan(second, stack ? 2 : 1);
                second.Margin = new Thickness(0, stack ? 7 : 0, 0, 0);
            }

            void Fit()
            {
                bool narrow = viewport.ActualWidth < 720;
                placeholder.Text = narrow ? "作品名或作者" : "搜索作品名或创作者";
                title.FontSize = narrow ? 23 : 28;
                foreach (Button tab in tabs.Children) tab.Padding = new Thickness(narrow ? 8 : 13, 5, narrow ? 8 : 13, 5);
                shelf.Padding = board.Padding = new Thickness(narrow ? 9 : 15);
                layout.ColumnDefinitions[1].Width = new GridLength(narrow ? 9 : 16);
                StackRow(head, switcher, viewport.ActualWidth < 480);
                StackRow(bar, actions, editor.ActualWidth < 370);
                StackRow(commands, controls, editor.ActualWidth < 488);
                layout.Height = Math.Max(narrow ? 614 : 535, Math.Floor(viewport.ActualHeight));
            }
            p.SizeChanged += (o, e) =>
            {
                p.Margin = e.NewSize.Width + p.Margin.Left + p.Margin.Right < 740 ?
                    new Thickness(16, 17, 16, 14) : new Thickness(32, 26, 32, 18);
            };
            viewport.SizeChanged += (o, e) => Fit();
            editor.SizeChanged += (o, e) => Fit();
            // A short filter commonly alternates between the same few pages.
            // Keep their 96px previews only for the lifetime of this board.
            var thumbnails = new Dictionary<string, ImageSource>();
            var recent = Array.Empty<string>();
            var matchers = new Dictionary<Work, Func<SearchText, bool>>();
            var covers = new Dictionary<string, ImageSource>();
            var attempted = new HashSet<string>();
            ImageSource Cover(Work w)
            {
                if (!covers.TryGetValue(w.Id, out var art)) covers[w.Id] = art = NineWorks.Cover(lib, w);
                return art;
            }

            void Change(List<Work> items, int index, bool remember = true)
            {
                if (items == null || ninePage != p) return;
                try
                {
                    var next = lib.Next();
                    next.NineBoards[theme] = items.Select(w => w.Id).ToList();
                    SaveLibrary(next);
                }
                catch (Exception ex) { Notify("未能保存这次调整：" + ex.Message); return; }
                undoItems = remember ? selected : null;
                undoIndex = active;
                selected = items;
                pending = null;
                active = index;
                Refresh();
            }

            void ChangeCover(byte[] image)
            {
                if (active < 0 || active >= selected.Count) return;
                var next = lib.Next();
                var id = selected[active].Id;
                if (image == null) next.NineCovers.Remove(id);
                else next.NineCovers[id] = image;
                SaveLibrary(next);
                covers.Remove(id);
                Refresh();
                Notify(image == null ? "已恢复作品库封面" : "已更换九宫格封面");
            }

            void Choose(int index)
            {
                if (index >= selected.Count)
                {
                    search.Focus();
                    search.SelectAll();
                }
                else if (pending != null) Change(NineWorks.Arrange(selected, pending, index), index);
                else
                {
                    active = index;
                    Refresh();
                }
            }

            void Move(int from, int to)
            {
                if (pending != null) return;
                Change(NineWorks.Move(selected, from, to), to);
                if (active == to && to >= 0 && to < selected.Count) ((Button)tiles.Children[to]).Focus();
            }

            // Drag only inside this page. No clipboard, external payloads or file paths are used.
            int dragging = -1;
            void AddTile(int index)
            {
                var cell = Btn("", () => Choose(index));
                AutomationProperties.SetAutomationId(cell, "NineCell" + (index + 1));
                cell.AllowDrop = true;
                cell.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                cell.VerticalContentAlignment = VerticalAlignment.Stretch;
                cell.Padding = new Thickness(8);
                cell.BorderThickness = new Thickness(1.5);
                Point? start = null;
                cell.PreviewMouseLeftButtonDown += (o, e) => start = e.GetPosition(cell);
                cell.LostMouseCapture += (o, e) => start = null;
                cell.PreviewMouseMove += (o, e) =>
                {
                    if (!start.HasValue || pending != null || index >= selected.Count ||
                        !cell.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) return;
                    var delta = e.GetPosition(cell) - start.Value;
                    if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                        Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                    start = null;
                    cell.ReleaseMouseCapture();
                    dragging = index;
                    try { DragDrop.DoDragDrop(cell, new DataObject("Journal.NineGrid", index), DragDropEffects.Move); }
                    catch (System.Runtime.InteropServices.COMException) { Notify("暂时无法拖动，请使用前移或后移。"); }
                    finally { dragging = -1; }
                };
                bool CanMove() => dragging >= 0 && dragging != index && index < selected.Count;
                cell.DragOver += (o, e) =>
                {
                    e.Effects = CanMove() ? DragDropEffects.Move : DragDropEffects.None;
                    if (CanMove()) cell.BorderBrush = B(Amber);
                    e.Handled = true;
                };
                cell.DragLeave += (o, e) => cell.BorderBrush = Edge(index);
                cell.Drop += (o, e) =>
                {
                    e.Handled = true;
                    e.Effects = CanMove() ? DragDropEffects.Move : DragDropEffects.None;
                    if (CanMove()) Move(dragging, index);
                    cell.BorderBrush = Edge(index);
                };
                cell.PreviewKeyDown += (o, e) =>
                {
                    if (index >= selected.Count || pending != null || Keyboard.Modifiers != ModifierKeys.Control) return;
                    int delta = e.Key == Key.Left ? -1 : e.Key == Key.Right ? 1 : e.Key == Key.Up ? -3 : e.Key == Key.Down ? 3 : 0;
                    if (delta == 0) return;
                    e.Handled = true;
                    Move(index, index + delta);
                };
                tiles.Children.Add(Gap(cell, 4, 4, 4, 4));
            }
            Brush Edge(int index) => index == active && pending == null ? B(Night ? "#88CFB0" : Green) :
                pending != null ? B("#ADBDAD") : Brushes.Transparent;
            for (int i = 0; i < NineWorks.Limit; i++) AddTile(i);

            void UpdateBoard()
            {
                bool replacing = pending != null;
                var chosen = active >= 0 ? selected[active] : null;
                int missing = 0;
                for (int i = 0; i < NineWorks.Limit; i++)
                {
                    var cell = (Button)tiles.Children[i];
                    var w = i < selected.Count ? selected[i] : null;
                    var art = w == null ? null : Cover(w);
                    bool current = i == active && !replacing;
                    if (w != null && art == null) missing++;
                    var label = w == null ? "待添加" : "《" + NineWorks.Caption(w) + "》";
                    Name(cell, "第 " + (i + 1) + " 格，" + label);
                    cell.ToolTip = w == null ? "点此搜索作品，按顺序填入空格" : replacing ?
                        "用《" + NineWorks.Caption(pending) + "》替换" + label :
                        label + (Data.Filled(w.Creator) ? " · " + w.Creator : "") + "\n拖动或按 Ctrl + 方向键调整顺序";
                    cell.Background = B(current ? "#DFEEDF" : w == null ? Paper : Rail);
                    cell.BorderBrush = Edge(i);
                    cell.Content = NineWorks.Tile(w, art, i, current);
                }
                lead.Text = replacing ? "点选要替换的格子，按 Esc 取消  ·  换入《" + NineWorks.Caption(pending) + "》" :
                    selected.Count == NineWorks.Limit ? "拖动封面调整顺序。想换一部，先从作品库挑选，再点要替换的格子。" :
                    "从作品库挑选对你影响最深的作品，拖动封面调整顺序。";
                lead.Foreground = B(replacing ? GreenText : Muted);
                lead.ToolTip = lead.Text;
                tally.Text = selected.Count + " / 9";
                tally.ToolTip = missing > 0 ? missing + " 部暂无封面，可选中后更换封面" : "已入选 " + selected.Count + " 部";
                caption.Text = replacing ? "换入《" + NineWorks.Caption(pending) + "》" : chosen == null ? "尚未挑选作品" :
                    (active + 1).ToString("00") + "  " + NineWorks.Caption(chosen);
                hint.Text = replacing ? "点击上方任一格完成替换" : chosen == null ? "选好第一部就能预览海报" :
                    Cover(chosen) == null ? "可为这部作品补上封面" : Data.Filled(chosen.Creator) ? chosen.Creator : "已选中";
                caption.ToolTip = caption.Text;
                hint.ToolTip = hint.Text;
                foreach (var b in new[] { up, down, setCover, remove, undo })
                    b.Visibility = replacing || chosen == null && b != undo ? Visibility.Collapsed : Visibility.Visible;
                undo.IsEnabled = undoItems != null;
                cancel.Visibility = replacing ? Visibility.Visible : Visibility.Collapsed;
                resetCover.Visibility = !replacing && chosen != null && lib.NineCovers.ContainsKey(chosen.Id) ?
                    Visibility.Visible : Visibility.Collapsed;
                up.IsEnabled = active > 0;
                down.IsEnabled = active >= 0 && active + 1 < selected.Count;
                preview.IsEnabled = copy.IsEnabled = save.IsEnabled = selected.Count > 0 && !replacing;
                Fit();
            }

            void PickCandidate(Work work)
            {
                int index = selected.FindIndex(w => NineWorks.Same(w, work));
                if (index >= 0)
                {
                    pending = null;
                    active = index;
                }
                else if (selected.Count == NineWorks.Limit)
                    pending = pending == work ? null : work;
                else
                {
                    Change(NineWorks.Arrange(selected, work), selected.Count);
                    return;
                }
                Refresh();
                if (index >= 0) ((Button)tiles.Children[index]).BringIntoView();
            }

            // Build only when a user actually filters. Each board has its own
            // snapshot of titles, so no cache can cross a library or theme change.
            bool Matches(Work work, string title, string creator, SearchText query)
            {
                if (query.Key.Length == 0) return true;
                if (!matchers.TryGetValue(work, out var match))
                {
                    var pick = ChineseTitles.For(work);
                    var keys = Catalog.PickSearchKeys(pick);
                    var literal = new[]{ title, work.Title, creator, work.External?.Item?.Original }
                        .Select(SearchText.TitleKey).ToArray();
                    matchers.Add(work, match = text => Catalog.PickSearchRank(text, pick, keys) > 0 ||
                        text.Rank(literal) > 0);
                }
                return match(query);
            }
            void UpdateCandidates()
            {
                var query = new SearchText(search.Text);
                var rows = available.Where(row => (row.Known || showUnknown.IsChecked == true) &&
                    Matches(row.Work, row.Title, row.Creator, query)).ToList();
                offset = Math.Min(Math.Max(offset, 0), Math.Max(0, (rows.Count - 1) / pageSize * pageSize));
                var focused = Keyboard.FocusedElement as Button;
                int focusIndex = focused == null ? -1 : candidates.Children.IndexOf(focused);
                candidates.Children.Clear();
                empty.Text = available.Count == 0 ? "这个分类还没有作品。先在作品库添加记录，或为已有作品补上分类。" :
                    "没有匹配的作品。试试原名、别名或创作者。" + (hasUnknown ? "也可以勾选未分类记录。" : "");
                emptyShelf.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                var visible = rows.Skip(offset).Take(pageSize).ToList();
                recent = visible.Select(row => row.Work.Id).Concat(recent).Distinct().Take(pageSize * 3).ToArray();
                foreach (var key in thumbnails.Keys.Except(recent).ToArray()) thumbnails.Remove(key);
                foreach (var row in visible)
                {
                    var w = row.Work;
                    int index = selected.FindIndex(item => NineWorks.Same(item, w));
                    bool included = index >= 0;
                    bool full = selected.Count == NineWorks.Limit;
                    bool waiting = pending == w;
                    var verb = included ? "定位" : full ? "替换为" : "加入";
                    var button = Btn(verb + "《" + row.Title + "》", () => PickCandidate(w));
                    button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                    button.VerticalContentAlignment = VerticalAlignment.Stretch;
                    button.Padding = new Thickness(6, 4, 6, 4);
                    button.Background = waiting || included && index == active && pending == null ? B("#DFEEDF") : Brushes.Transparent;
                    var subtitle = string.Join(" · ", new[] { row.Creator, row.Known ? null : "未分类" }.Where(Data.Filled));
                    button.ToolTip = row.Title + (Data.Filled(subtitle) ? " · " + subtitle : "") + "\n" +
                        (included ? "定位到第 " + (index + 1) + " 格" : waiting ? "取消替换" : full ? "选好后，点要替换的格子" : "加入九宫格");
                    var rowGrid = Columns("36", "*", "Auto");
                    if (!thumbnails.TryGetValue(w.Id, out var art))
                        thumbnails[w.Id] = art = Pictures.Safe(w.External?.Thumbnail, 96);
                    if (art == null && included) art = Cover(selected[index]);
                    var thumb = new Border { Background = B(Tint(w.Kind)), CornerRadius = new CornerRadius(4),
                        MaxHeight = 51, Child = art == null ? Icon(w.Kind, Accent(w.Kind), 17) : NineWorks.Art(art) };
                    if (art != null) thumb.Background = Brushes.Transparent;
                    At(rowGrid, thumb, 0);
                    var text = V(NineWorks.LineText(row.Title, 14, Ink, true), Gap(NineWorks.LineText(subtitle, 12, Muted), 0, 3));
                    text.VerticalAlignment = VerticalAlignment.Center;
                    At(rowGrid, Gap(text, 10, 0, 5), 1);
                    var tag = T(included ? "✓ " + (index + 1).ToString("00") : waiting ? "取消" : full ? "替换" : "＋",
                        included || waiting || full ? 12 : 16, GreenText, true);
                    At(rowGrid, tag, 2);
                    rowGrid.SizeChanged += (o, e) =>
                    {
                        bool compact = e.NewSize.Width < 194;
                        thumb.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
                        rowGrid.ColumnDefinitions[0].Width = new GridLength(compact ? 0 : 36);
                        text.Margin = new Thickness(compact ? 0 : 10, 0, 5, 0);
                    };
                    button.Content = rowGrid;
                    candidates.Children.Add(Gap(button, 0, 2, 0, 2));
                }
                // Keep Esc and Ctrl+Z available when an action redraws the focused row.
                if (focusIndex >= 0 && focusIndex < candidates.Children.Count) candidates.Children[focusIndex].Focus();
                total.Text = rows.Count + " 部";
                footer.Text = (offset / pageSize + 1) + " / " + ((rows.Count + pageSize - 1) / pageSize);
                pages.Visibility = rows.Count > pageSize ? Visibility.Visible : Visibility.Collapsed;
                previous.IsEnabled = offset > 0;
                more.IsEnabled = offset + pageSize < rows.Count;
            }

            async Task LoadCover(Work work)
            {
                var bytes = await LibraryCover(work);
                if (bytes == null || ninePage != p || !selected.Any(w => w.Id == work.Id)) return;
                covers.Remove(work.Id);
                thumbnails.Remove(work.Id);
                matchers.Remove(work);
                UpdateBoard();
                UpdateCandidates();
            }

            void Refresh()
            {
                foreach (var key in covers.Keys.Where(id => !selected.Any(w => w.Id == id)).ToList()) covers.Remove(key);
                UpdateBoard();
                UpdateCandidates();
                if (online)
                    foreach (var w in selected.Where(w => w.External?.Item != null && Cover(w) == null && attempted.Add(w.Id)))
                        _ = LoadCover(w);
            }

            // Make one full-resolution snapshot on demand, never on selection or a background cover arrival.
            BitmapSource Poster() => NineWorks.Picture(theme, selected, Cover);
            void CopyImage(Window owner, BitmapSource snapshot)
            {
                try
                {
                    Clipboard.SetImage(snapshot ?? Poster());
                    if (owner == this) Notify("图片已复制，可以粘贴到聊天窗口。");
                    else owner.Title = "图片已复制 · " + NineWorks.Title(theme);
                }
                catch (Exception ex) { Warn(owner, ex); }
            }
            void SaveImage(Window owner, BitmapSource snapshot)
            {
                try
                {
                    var dialog = new SaveFileDialog { Filter = "PNG 图片 (*.png)|*.png", DefaultExt = ".png",
                        AddExtension = true, FileName = NineWorks.Title(theme) + ".png" };
                    if (dialog.ShowDialog(owner) != true) return;
                    var poster = snapshot ?? Poster();
                    Data.AtomicExport(dialog.FileName, file => NineWorks.WritePng(file, poster), ".png");
                    if (owner == this) Notify("九宫格已保存：" + Path.GetFileName(dialog.FileName));
                    else owner.Title = "已保存 · " + Path.GetFileName(dialog.FileName);
                }
                catch (Exception ex) { Warn(owner, ex); }
            }
            preview.Click += (o, e) =>
            {
                try
                {
                    var image = Poster();
                    var window = new Window { Owner = this, Title = "预览海报 · " + NineWorks.Title(theme),
                        WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = B(Rail),
                        Width = Math.Min(720, ActualWidth), Height = Math.Min(926, ActualHeight),
                        MinWidth = 340, MinHeight = 330, ShowInTaskbar = false };
                    var content = new DockPanel { Margin = new Thickness(15) };
                    window.Content = content;
                    var close = Small("关闭预览", () => window.Close());
                    var tools = H(close, Gap(Small("复制图片", () => CopyImage(window, image)), 7),
                        Gap(Btn("保存 PNG", () => SaveImage(window, image), true), 7));
                    tools.HorizontalAlignment = HorizontalAlignment.Center;
                    DockPanel.SetDock(tools, Dock.Bottom);
                    content.Children.Add(Gap(tools, 0, 12));
                    content.Children.Add(Name(NineWorks.Art(image), "九宫格海报预览"));
                    window.PreviewKeyDown += (sender, key) => { if (key.Key == Key.Escape) window.Close(); };
                    window.ShowDialog();
                }
                catch (Exception ex) { Warn(this, ex); }
            };
            copy.Click += (o, e) => CopyImage(this, null);
            save.Click += (o, e) => SaveImage(this, null);
            setCover.ToolTip = "选用一张本地图片，只替换九宫格里的封面";
            setCover.Click += (o, e) =>
            {
                try
                {
                    var dialog = new OpenFileDialog { Title = "为已入选作品选择封面", Filter = "图片 (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png" };
                    if (dialog.ShowDialog(this) == true) ChangeCover(NineWorks.ReadLocalCover(dialog.FileName));
                }
                catch (Exception ex) { Notify("更换封面失败：" + ex.Message); }
            };
            resetCover.Click += (o, e) =>
            {
                try { ChangeCover(null); }
                catch (Exception ex) { Notify("恢复封面失败：" + ex.Message); }
            };
            up.Click += (o, e) => Move(active, active - 1);
            down.Click += (o, e) => Move(active, active + 1);
            remove.Click += (o, e) =>
            {
                if (active < 0 || active >= selected.Count) return;
                var next = selected.ToList();
                next.RemoveAt(active);
                Change(next, Math.Min(active, next.Count - 1));
            };
            undo.Click += (o, e) => Change(undoItems, undoIndex, false);
            cancel.Click += (o, e) => { pending = null; Refresh(); };
            previous.Click += (o, e) => { offset -= pageSize; UpdateCandidates(); };
            more.Click += (o, e) => { offset += pageSize; UpdateCandidates(); };
            search.TextChanged += (o, e) =>
            {
                bool blank = search.Text.Length == 0;
                placeholder.Visibility = blank ? Visibility.Visible : Visibility.Collapsed;
                clear.Visibility = blank ? Visibility.Collapsed : Visibility.Visible;
                offset = 0;
                UpdateCandidates();
            };
            showUnknown.Checked += (o, e) => { offset = 0; UpdateCandidates(); };
            showUnknown.Unchecked += (o, e) => { offset = 0; UpdateCandidates(); };
            p.PreviewKeyDown += (o, e) =>
            {
                if (e.Key == Key.Escape && pending != null) { pending = null; Refresh(); e.Handled = true; }
                else if (e.Key == Key.Escape && search.Text.Length != 0) { search.Clear(); e.Handled = true; }
                else if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control && !search.IsKeyboardFocusWithin &&
                    pending == null && undoItems != null) { Change(undoItems, undoIndex, false); e.Handled = true; }
            };
            Refresh();
        }
    }
}
