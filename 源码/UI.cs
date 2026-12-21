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
        public const string Green = "#275544", Ink = "#203A30", Muted = "#58685E", Paper = "#F6F5EF", White = "#FFFFFC", Line = "#DADFD5", Rust = "#945232";
        internal static bool Night { get; private set; }
        internal static string GreenText => Night ? "#A0D5BB" : Green;
        static readonly Dictionary<string,string> nightColors = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)
        {
            [Paper]="#151D1B", [White]="#202C28", [Ink]="#E8F0EA", [Muted]="#B1C4BA", [Line]="#3B4D46", [Rust]="#F0B98E",
            ["#213F35"]="#111B17", ["#EEF2EA"]="#2C3D36", ["#BBC7B9"]="#50665C", ["#859888"]="#839F91",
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

        public static Brush B(string c) => (Brush)new BrushConverter().ConvertFromString(ColorFor(c));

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

        public static TextBlock Eyebrow(string s, string color = Muted)
        {
            var t = T(s, 10, color, true);
            t.FontFamily = new FontFamily("Segoe UI");
            return t;
        }

        public static Button Btn(string label, Action click, bool primary = false)
        {
            var b = Name(new Button { Content = label, Background = B(primary ? Green : "#EEF2EA"), Foreground = B(primary ? "#FFFFFF" : Ink) }, label);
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

        public static readonly Lazy<ImageBrush> LibraryArt = new Lazy<ImageBrush>(() =>
        {
            var bitmap = new BitmapImage();
            using (var stream = Assets.Has("LibraryCover") ? Assets.Open("LibraryCover") : typeof(UI).Assembly.GetManifestResourceStream("DefaultLibraryCover"))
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
        });

        public static FrameworkElement Icon(string name, string color, double size = 19)
        {
            var paths = new System.Collections.Generic.Dictionary<string, string>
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
                {
                    "search",
                    "M16,16 L22,22 M18,10 A8,8 0 1 1 2,10 A8,8 0 1 1 18,10"
                }
            };
            return new Path
            {
                Data = Geometry.Parse(paths[name]),
                Stroke = B(color),
                StrokeThickness = 1.6,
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
            var header = UI.Gap(UI.V(UI.Eyebrow("YUE SHI TING    /    JOURNAL DESK"), UI.Gap(UI.T(title, 25, UI.Ink, true), 0, 4, 0, 3), UI.T(desc, 12, UI.Muted)), 0, 0, 0, 16);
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
