using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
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
            var themePicker = Name(Combo(NineWorks.Themes, theme), "九宫格主题");
            themePicker.MinWidth = 110;
            themePicker.SelectionChanged += (o,e) =>
            {
                if (ninePage != p || Val(themePicker) == null || Val(themePicker) == theme) return;
                nineTheme = Val(themePicker);
                ShowNine();
            };
            var head = Columns("*", "Auto");
            At(head, T(NineWorks.Title(theme), 28, Ink, true), 0);
            At(head, themePicker, 1);
            DockTop(p, V(head, Gap(T("挑选对你影响最深的作品，留下一张自己的九宫格。", 13, Muted), 0, 6, 0, 13)));

            var layout = Columns("*", "14", "*");
            var search = nineSearch = Name(Box(), "搜索入选作品");
            search.ToolTip = "搜索作品名或创作者";
            var showUnknown = Name(new CheckBox { Content = "也显示未分类记录", IsChecked = false, Foreground = B(Muted) }, "也显示未分类记录");
            var candidates = V();
            var footer = T("", 12, Muted);
            int offset = 0;
            const int pageSize = 6;
            var available = lib.Works.AsEnumerable().Reverse().Where(w => NineWorks.Fits(w, theme) ||
                (theme != "书籍" && NineWorks.Unclassified(w, theme)))
                .Select(w => new { Work = w, Title = NineWorks.Caption(w),
                    Creator = Data.Filled(w.Creator) ? w.Creator : Pick.From(w).By,
                    Known = NineWorks.Fits(w, theme) }).ToList();
            var col = V(T("从作品库挑选", 17, Ink, true), Gap(T("搜索作品名或创作者", 12, Muted), 0, 9, 0, 4), search);
            if (theme != "书籍" && available.Any(row => !row.Known))
            {
                showUnknown.IsChecked = !available.Any(row => row.Known);
                col.Children.Add(Gap(showUnknown, 0, 8));
            }
            col.Children.Add(Gap(candidates, 0, 10));
            col.Children.Add(Gap(footer, 0, 10, 0, 5));
            var pages = new WrapPanel();
            col.Children.Add(pages);
            var catalogCard = Card(col, padding:12);
            catalogCard.VerticalAlignment = VerticalAlignment.Top;
            At(layout, catalogCard, 0);

            var selected = NineWorks.Selected(lib, theme);
            var order = Name(new ComboBox { ToolTip = "选择一部作品调整顺序" }, "已入选作品");
            var preview = new Image { Stretch = Stretch.Uniform, MaxWidth = 385, ToolTip = "分享图片预览" };
            // At normal window sizes, keep all nine tiles visible under the editor controls.
            p.SizeChanged += (o, e) => preview.MaxHeight = Math.Max(190, e.NewSize.Height - 267);
            var tally = T("", 13, Muted);
            BitmapSource poster = null;
            int active = selected.Count - 1;
            bool resetting = false;
            var controls = new WrapPanel();
            var up = Small("前移", null);
            var down = Small("后移", null);
            var remove = Small("移除", null);
            var setCover = Small("换封面…", null);
            var resetCover = Small("恢复封面", null);
            foreach (var b in new[] {up, down, remove, setCover, resetCover})
            {
                b.Margin = new Thickness(0, 0, 5, 4);
                controls.Children.Add(b);
            }
            var actions = new WrapPanel();
            var copy = Btn("复制图片", () =>
            {
                try { Clipboard.SetImage(poster); Notify("图片已复制，可以粘贴到微信或其他聊天窗口。"); }
                catch (Exception ex) { Notify("未能复制图片，可改用「保存 PNG」。" + ex.Message); }
            }, true);
            var save = Btn("保存 PNG", () =>
            {
                try
                {
                    var dialog = new SaveFileDialog { Filter = "PNG 图片 (*.png)|*.png", DefaultExt = ".png",
                        AddExtension = true, FileName = NineWorks.Title(theme) + ".png" };
                    if (dialog.ShowDialog(this) != true) return;
                    Data.AtomicExport(dialog.FileName, file=>NineWorks.WritePng(file, poster),".png");
                    Notify("九宫格已保存：" + Path.GetFileName(dialog.FileName));
                }
                catch (Exception ex) { Notify("保存图片失败：" + ex.Message); }
            });
            actions.Children.Add(Gap(copy, 0, 0, 6, 5));
            actions.Children.Add(Gap(save, 0, 0, 0, 5));
            At(layout, Card(V(T("我的九宫格", 17, Ink, true), Gap(tally, 0, 5, 0, 7), order,
                Gap(controls, 0, 6, 0, 1), Gap(actions, 0, 2, 0, 2), preview), padding:12), 2);
            p.Children.Add(Scroll(layout));

            void Move(int delta)
            {
                int dest = active + delta;
                if (active < 0 || active >= selected.Count || dest < 0 || dest >= selected.Count) return;
                var next = selected.ToList();
                var work = next[active]; next.RemoveAt(active); next.Insert(dest, work);
                Change(next, dest, "已调整顺序");
            }

            void Change(List<Work> items, int index, string message)
            {
                try
                {
                    var next = lib.Next();
                    next.NineBoards[theme] = items.Select(w => w.Id).ToList();
                    SaveLibrary(next);
                }
                catch (Exception ex) { Notify("未能保存这次调整：" + ex.Message); return; }
                selected = items;
                active = index;
                UpdateSelected();
                UpdateCandidates();
                Notify(message);
            }

            void UpdateOrder()
            {
                up.IsEnabled = active > 0;
                down.IsEnabled = active >= 0 && active + 1 < selected.Count;
                remove.IsEnabled = setCover.IsEnabled = active >= 0;
                resetCover.Visibility = active >= 0 && lib.NineCovers.ContainsKey(selected[active].Id) ? Visibility.Visible : Visibility.Collapsed;
            }

            ImageSource Cover(Work work) => NineWorks.Cover(lib, work);

            void ChangeCover(byte[] image)
            {
                if (active < 0 || active >= selected.Count) return;
                var next = lib.Next();
                var id = selected[active].Id;
                if (image == null) next.NineCovers.Remove(id);
                else next.NineCovers[id] = image;
                SaveLibrary(next);
                UpdateSelected();
                Notify(image == null ? "已恢复作品库封面" : "已更换九宫格封面");
            }

            void UpdatePoster()
            {
                var covers = selected.ToDictionary(w => w.Id, Cover);
                int missing = covers.Values.Count(v => v == null);
                poster = NineWorks.Picture(theme, selected, w => covers[w.Id]);
                preview.Source = poster;
                tally.Text = selected.Count + " / 9 已选" + (missing == 0 ? "" : " · " + missing + " 部暂无封面");
                copy.IsEnabled = save.IsEnabled = selected.Count > 0;
            }

            var attempted = new HashSet<string>();
            async Task LoadCover(Work w)
            {
                var bytes = await LibraryCover(w);
                if (bytes != null && ninePage == p && selected.Any(v => v.Id == w.Id)) UpdatePoster();
            }

            void UpdateSelected()
            {
                resetting = true;
                order.ItemsSource = selected.Select((w, i) => (i + 1) + ". " + NineWorks.Caption(w)).ToArray();
                order.SelectedIndex = active;
                order.IsEnabled = selected.Count > 0;
                resetting = false;
                UpdateOrder();
                UpdatePoster();
                if (online)
                    foreach (var w in selected.Where(w => w.External?.Item != null && Cover(w) == null && attempted.Add(w.Id)))
                        _ = LoadCover(w);
            }

            var previous = Small("上一页", null);
            var more = Small("下一页", null);
            pages.Children.Add(Gap(previous, 0, 0, 6, 0));
            pages.Children.Add(more);

            void UpdateCandidates()
            {
                var query = new SearchText(search.Text);
                var rows = available.Where(row => (row.Known || showUnknown.IsChecked == true) &&
                    (Catalog.PickSearchRank(query,ChineseTitles.For(row.Work))>0 || query.Matches(row.Title, row.Work.Title, row.Creator, row.Work.External?.Item?.Original))).ToList();
                offset = Math.Min(Math.Max(offset, 0), Math.Max(0, (rows.Count - 1) / pageSize * pageSize));
                candidates.Children.Clear();
                if (rows.Count == 0)
                    candidates.Children.Add(T(available.Count == 0 ? "作品库还没有这个类别的记录。先记一部作品，或在作品页补上细分类。" : "没有匹配的记录。试试别名、创作者，或查看未分类记录。", 13, Muted));
                foreach (var row in rows.Skip(offset).Take(pageSize))
                {
                    bool included = selected.Any(w => NineWorks.Same(w, row.Work));
                    var button = Btn("加入「" + row.Title + "」", () =>
                    {
                        if (selected.Count >= NineWorks.Limit || selected.Any(w => NineWorks.Same(w, row.Work))) return;
                        Change(selected.Concat(new[] { row.Work }).ToList(), selected.Count, "已入选《" + row.Title + "》");
                    });
                    button.IsEnabled = !included && selected.Count < NineWorks.Limit;
                    button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                    button.Padding = new Thickness(9, 5, 9, 5);
                    button.ToolTip = row.Title + (included ? " · 已入选" : "");
                    var text = Columns("*", "Auto");
                    var subtitle = string.Join(" · ", new[] { row.Creator, row.Known ? null : "未分类" }.Where(Data.Filled));
                    At(text, V(NineWorks.LineText(row.Title, 14, Ink, true), NineWorks.LineText(subtitle, 11, Muted)), 0);
                    At(text, Gap(T(included ? "✓" : "＋", 15, GreenText, true), 5), 1);
                    button.Content = text;
                    candidates.Children.Add(Gap(button, 0, 0, 0, 5));
                }
                footer.Text = rows.Count + " 条记录" + (rows.Count > pageSize ? " · 第 " + (offset / pageSize + 1) + " / " + ((rows.Count + pageSize - 1) / pageSize) + " 页" : "") +
                    (selected.Count == NineWorks.Limit ? " · 已选满，移除后可替换" : "");
                pages.Visibility = rows.Count > pageSize ? Visibility.Visible : Visibility.Collapsed;
                previous.IsEnabled = offset > 0;
                more.IsEnabled = offset + pageSize < rows.Count;
            }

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
            up.Click += (o, e) => Move(-1);
            down.Click += (o, e) => Move(1);
            remove.Click += (o, e) =>
            {
                if (active < 0 || active >= selected.Count) return;
                var next = selected.ToList();
                var caption = NineWorks.Caption(next[active]);
                next.RemoveAt(active);
                Change(next, Math.Min(active, next.Count - 1), "已移除《" + caption + "》");
            };
            previous.Click += (o, e) => { offset -= pageSize; UpdateCandidates(); };
            more.Click += (o, e) => { offset += pageSize; UpdateCandidates(); };
            search.TextChanged += (o, e) => { offset = 0; UpdateCandidates(); };
            showUnknown.Checked += (o, e) => { offset = 0; UpdateCandidates(); };
            showUnknown.Unchecked += (o, e) => { offset = 0; UpdateCandidates(); };
            order.SelectionChanged += (o, e) =>
            {
                if (resetting) return;
                active = order.SelectedIndex;
                UpdateOrder();
            };
            UpdateSelected();
            UpdateCandidates();
        }
    }
}
