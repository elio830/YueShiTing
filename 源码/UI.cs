using System;
using System.Diagnostics;
using System.Collections.Generic;
using StreamReader = System.IO.StreamReader;
using System.Text.RegularExpressions;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Journal
{
    static class UI
    {
        public const string Green = "#21584D", Ink = "#222F2B", Muted = "#696E68", Paper = "#FCFBF8", White = "#FFFEFB", Line = "#E6E4DD", Rust = "#AD492B";
        public const string Rail = "#F4F2EB", Soft = "#EAEFEA", Amber = "#D67734";
        internal static readonly FontFamily Serif = new FontFamily("Source Han Serif SC Heavy, STZhongsong, Noto Serif SC, SimSun, Microsoft YaHei UI");
        internal static bool Night { get; private set; }
        internal static string GreenText => Night ? "#A0D5BB" : Green;
        static readonly Dictionary<string,string> nightColors = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)
        {
            [Paper]="#182322", [White]="#202E2C", [Ink]="#F4F0E7", [Muted]="#AEBDB6", [Line]="#354543", [Rust]="#FDA881",
            [Rail]="#111C1B", [Soft]="#2B403B", [Amber]="#F5A564", ["#DCDDD6"]="#465A56", ["#859888"]="#839F91",
            ["#ADBDAD"]="#51695D", ["#546E60"]="#A8C3B5", ["#667168"]="#91A49A", ["#E8EAE4"]="#27312C",
            ["#F4EAD8"]="#44382A", ["#80512F"]="#F4C9A0", ["#EDF0E9"]="#34433B", ["#607065"]="#C5D7CA",
            ["#E7EBDA"]="#29382C", ["#F2DFCE"]="#3D302A", ["#DAE8E4"]="#243D38",
            ["#4A6141"]="#B7D3A7", ["#865234"]="#F1BE95", ["#396257"]="#A5D3C4",
            ["#F5EEDF"]="#322B24", ["#E3DAC6"]="#584630", ["#F1F1E6"]="#2A342E", ["#FAF8F2"]="#242D27",
            ["#F0F0EA"]="#28342E", ["#F0F1EB"]="#2E3C35", ["#DFEEDF"]="#2D4739", ["#DEE6DB"]="#40594D",
            ["#F4DEE3"]="#492F38", ["#EBF1E9"]="#2E4236", ["#DAEADA"]="#2D4539", ["#DDE8E4"]="#2B413C",
            ["#E5F1E6"]="#2D4134", ["#F4E5AA"]="#524526"
        };
        internal static string ColorFor(string color) => Night && nightColors.TryGetValue(color,out var dark) ? dark : color;

        static readonly Dictionary<string,Brush> brushes = new Dictionary<string,Brush>();
        public static Brush B(string c)
        {
            string color = ColorFor(c);
            lock (brushes)
            {
                if (brushes.TryGetValue(color,out var brush)) return brush;
                brush = (Brush)new BrushConverter().ConvertFromString(color);
                brush.Freeze();
                if (brushes.Count<256) brushes.Add(color,brush);
                return brush;
            }
        }

        public static void Resources(Application app, bool night = false)
        {
            Night = night;
            using (var s = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme")))
                app.Resources = (ResourceDictionary)XamlReader.Parse(Regex.Replace(s.ReadToEnd(), @"#[0-9a-fA-F]{6,8}\b", m=>ColorFor(m.Value)));
            app.Resources[SystemColors.WindowBrushKey] = B(White);
            app.Resources[SystemColors.WindowTextBrushKey] = B(Ink);
            app.Resources[SystemColors.HighlightBrushKey] = B(Green);
        }

        public static T Name<T>(T e, string name)
            where T : FrameworkElement
        {
            AutomationProperties.SetName(e, name);
            return e;
        }

        public static T Gap<T>(T e, double a = 0, double b = 0, double c = 0, double d = 0)
            where T : FrameworkElement
        {
            e.Margin = new Thickness(a, b, c, d);
            return e;
        }

        public static TextBlock T(string s, double size = 14, string color = Ink, bool bold = false)
        {
            return new TextBlock
            {
                Text = s ?? "",
                FontSize = size,
                Foreground = B(color),
                FontWeight = bold ? FontWeights.DemiBold : FontWeights.Normal,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        public static TextBlock HeadingText(string title, double size)
        {
            var text = T(title, size, Ink, true);
            text.FontFamily = Serif;
            TextOptions.SetTextFormattingMode(text, TextFormattingMode.Ideal);
            return text;
        }

        public static TextBlock Eyebrow(string s, string color = Muted)
        {
            var t = T(s, 10, color, true);
            t.FontFamily = new FontFamily("Segoe UI");
            return t;
        }

        public static Button Btn(string label, Action click, bool primary = false)
        {
            var b = Name(new Button { Content = label, Background = B(primary ? Green : Soft), Foreground = B(primary ? "#FFFFFF" : Ink) }, label);
            if (click != null)
                b.Click += (o, e) => click();
            return b;
        }

        public static Button Small(string label, Action click)
        {
            var b = Btn(label, click);
            b.FontSize = 12;
            b.MinHeight = 30;
            b.Padding = new Thickness(9, 5, 9, 5);
            return b;
        }

        public static StackPanel V(params UIElement[] children)
        {
            var p = new StackPanel();
            foreach (var c in children)
                p.Children.Add(c);
            return p;
        }

        public static StackPanel H(params UIElement[] children)
        {
            var p = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            foreach (var c in children)
                p.Children.Add(c);
            return p;
        }

        public static Grid Columns(params string[] widths)
        {
            var g = new Grid();
            foreach (var w in widths)
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = (GridLength)new GridLengthConverter().ConvertFromInvariantString(w) });
            return g;
        }

        public static void At(Grid g, UIElement el, int c)
        {
            Grid.SetColumn(el, c);
            g.Children.Add(el);
        }

        public static Grid Ends(UIElement left, UIElement right)
        {
            var g = Columns("*", "Auto");
            At(g, left, 0);
            At(g, right, 1);
            return g;
        }

        public static Border Card(UIElement child, string fill = White, double padding = 15, string line = Line)
        {
            return new Border
            {
                Child = child,
                Padding = new Thickness(padding),
                CornerRadius = new CornerRadius(12),
                BorderBrush = B(line ?? fill),
                BorderThickness = new Thickness(line == null ? 0 : 1),
                Background = B(fill)
            };
        }

        public static ScrollViewer Scroll(UIElement e)
        {
            return new ScrollViewer
            {
                Content = e,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
        }

        public static TextBox Box(string text = "", int height = 0)
        {
            var b = new TextBox
            {
                Text = text ?? "",
                MinHeight = 33
            };
            if (height > 0)
            {
                b.Height = height;
                b.AcceptsReturn = true;
                b.TextWrapping = TextWrapping.Wrap;
                b.VerticalContentAlignment = VerticalAlignment.Top;
                b.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            }

            return b;
        }

        public static ComboBox Combo(string[] options, string val = null)
        {
            var c = new ComboBox
            {
                ItemsSource = options
            };
            c.SelectedItem = val ?? options[0];
            return c;
        }

        public static string Val(ComboBox c)
        {
            return (string)c.SelectedItem;
        }

        public static StackPanel Field(string title, FrameworkElement control)
        {
            Name(control, title);
            return Gap(V(Gap(T(title, 13, Ink, true), 0, 0, 0, 5), control), 0, 0, 0, 12);
        }

        public static Grid Pair(FrameworkElement a, FrameworkElement b)
        {
            var g = Columns("*", "13", "*");
            At(g, a, 0);
            At(g, b, 2);
            return g;
        }

        public static void Warn(Window owner, Exception e)
        {
            MessageBox.Show(owner, e.Message, "阅视听 · 未完成", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        public static bool Confirm(Window w, string msg)
        {
            return MessageBox.Show(w, msg, "阅视听", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        public static void Browse(Window w, string url)
        {
            try
            {
                Data.Check(!PublicOptions.Offline,"已启用离线模式，未打开外部网页。");
                Data.Check(Data.Link(url), "网页链接无效。");
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception x)
            {
                Warn(w, x);
            }
        }

        public static string Mark(string kind)
        {
            return kind == "书籍" ? "阅" : kind == "影视" ? "视" : "听";
        }

        public static string Tint(string kind)
        {
            return kind == "书籍" ? "#E7EBDA" : kind == "影视" ? "#F2DFCE" : "#DAE8E4";
        }

        public static string Accent(string kind)
        {
            return kind == "书籍" ? "#4A6141" : kind == "影视" ? "#865234" : "#396257";
        }

        public static readonly Lazy<ImageBrush> LibraryArt = new Lazy<ImageBrush>(() => LoadArt("CoastDay"));
        public static readonly Lazy<ImageBrush> NightArt = new Lazy<ImageBrush>(() => LoadArt("CoastNight"));

        static ImageBrush LoadArt(string resource)
        {
            var bitmap = new BitmapImage();
            using (var stream = typeof(UI).Assembly.GetManifestResourceStream(resource))
            {
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
            }
            bitmap.Freeze();
            var brush = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
            brush.Freeze();
            return brush;
        }

        static readonly Dictionary<string,string> paths = new Dictionary<string,string>
            {
                {
                    "all",
                    "M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H21 V21 H14 Z"
                },
                {
                    "nine",
                    "M3,3 H7 V7 H3 Z M10,3 H14 V7 H10 Z M17,3 H21 V7 H17 Z M3,10 H7 V14 H3 Z M10,10 H14 V14 H10 Z M17,10 H21 V14 H17 Z M3,17 H7 V21 H3 Z M10,17 H14 V21 H10 Z M17,17 H21 V21 H17 Z"
                },
                {
                    "书籍",
                    "M12,6 Q7,2 2,4 V19 Q7,17 12,21 Q17,17 22,19 V4 Q17,2 12,6 Z M12,6 V21"
                },
                {
                    "影视",
                    "M2,7 L20,2 L21,6 L3,11 Z M3,11 H21 V21 H3 Z M7,6 L10,9 M13,4 L16,7"
                },
                {
                    "音乐",
                    "M8,17 V6 L20,3 V15 M8,9 L20,6 M8,17 C8,21 1,22 2,18 C3,15 8,15 8,17 Z M20,15 C20,19 13,20 14,16 C15,13 20,13 20,15 Z"
                },
                {
                    "appearance",
                    "M3,4 H21 V19 H3 Z M3,15 L8,10 L12,14 L15,11 L21,17 M15,8 H15.5"
                },
                {
                    "backup",
                    "M3,8 H21 V21 H3 Z M2,3 H22 V8 H2 Z M9,12 H15"
                },
                { "trail", "M3,20 H21 M5,16 V11 M12,16 V4 M19,16 V8" },
                { "compass", "M22,12 A10,10 0 1 1 2,12 A10,10 0 1 1 22,12 Z M16.5,7.5 L13.6,13.6 7.5,16.5 10.4,10.4 Z" },
                { "receive", "M3,12 V20 H21 V12 M12,2 V14 M7,9 L12,14 17,9" },
                { "info", "M22,12 A10,10 0 1 1 2,12 A10,10 0 1 1 22,12 Z M12,11 V17 M12,7 V7.5" },
                { "update", "M21,9 C19,2 8,0 4,9 M3,4 L4,9 9,8 M3,15 C5,22 16,24 20,15 M21,20 L20,15 15,16" },
                { "rows", "M3,5 H4 M9,5 H21 M3,12 H4 M9,12 H21 M3,19 H4 M9,19 H21" },
                { "plus", "M2,12 H22 M12,2 V22" },
                { "lock", "M5,10 H19 V21 H5 Z M8,10 V7 A4,4 0 0 1 16,7 V10 M12,14 V17" },
                {
                    "search",
                    "M16,16 L22,22 M18,10 A8,8 0 1 1 2,10 A8,8 0 1 1 18,10"
                }
            };
        static readonly Dictionary<string,Geometry> icons = new Dictionary<string,Geometry>();
        public static FrameworkElement Icon(string name, string color, double size = 19)
        {
            if (!icons.TryGetValue(name,out var data))
            {
                data = Geometry.Parse(paths[name]);
                data.Freeze();
                icons.Add(name,data);
            }
            return new Path
            {
                Data = data,
                Stroke = B(color),
                StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Stretch = Stretch.Uniform,
                Width = size,
                Height = size,
                VerticalAlignment = VerticalAlignment.Center
            };
        }
    }

    class Editor : Window
    {
        public readonly StackPanel Fields = UI.V();
        public readonly Button Save;
        public Editor(Window owner, string title, string desc, Action save, double height = 570)
        {
            Owner = owner;
            Style = (Style)Application.Current.FindResource(typeof(Window));
            Title = title + " · 阅视听";
            Width = 610;
            Height = Math.Min(height, SystemParameters.WorkArea.Height - 25);
            MinWidth = 440;
            MinHeight = 350;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            var root = new DockPanel
            {
                Margin = new Thickness(24, 20, 24, 18)
            };
            Content = root;
            var header = UI.Gap(UI.V(UI.HeadingText(title, 25), UI.Gap(UI.T(desc, 13, UI.Muted), 0, 5)), 0, 0, 0, 16);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);
            Save = UI.Btn("保存", () =>
            {
                try
                {
                    save();
                    DialogResult = true;
                }
                catch (Exception ex)
                {
                    UI.Warn(this, ex);
                }
            }, true);
            var cancel = UI.Btn("取消", () => Close());
            cancel.IsCancel = true;
            var actions = UI.Gap(UI.H(UI.Gap(cancel, 0, 0, 9, 0), Save), 0, 12, 0, 0);
            actions.HorizontalAlignment = HorizontalAlignment.Right;
            DockPanel.SetDock(actions, Dock.Bottom);
            root.Children.Add(actions);
            root.Children.Add(UI.Scroll(UI.Gap(Fields, 0, 0, 8, 0)));
        }
    }
}
