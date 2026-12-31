using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static Journal.UI;

namespace Journal
{
    // The state passed back by a detail view contains no journal entries or controls.
    internal sealed class TasteView
    {
        internal int RecordsPage, DirectoryPage;
        internal Desk.ResultPosition Position;
        internal bool ShowNames;
    }

    internal sealed partial class TasteWindow
    {
        readonly Window window;
        readonly StackPanel body = V();
        readonly TasteView view;
        readonly Work[] works;
        readonly Pick[] wishes, directory;
        readonly CreatorHit person;
        CancellationTokenSource job;
        bool closed;
        internal TrailEntry Record { get; private set; }
        internal Pick Candidate { get; private set; }
        static string Rule => "每部作品取最后一次有效评分，高于" + TrailEntry.CutoffText + "分计为高分。";

        internal TasteWindow(Desk owner, TasteView view, Work[] works, Pick[] wishes,
            CreatorHit person, Pick[] directory)
        {
            this.view = view;
            this.works = works;
            this.wishes = wishes;
            this.person = person;
            this.directory = directory;
            window = new Window
            {
                Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Title = "创作者档案 · 阅视听", ShowInTaskbar = false, Background = B(Paper),
                Width = Math.Min(945, SystemParameters.WorkArea.Width), Height = Math.Min(755, SystemParameters.WorkArea.Height),
                MinWidth = Math.Min(420, SystemParameters.WorkArea.Width), MinHeight = Math.Min(395, SystemParameters.WorkArea.Height)
            };
            var root = new DockPanel { Margin = new Thickness(22, 18, 18, 15) };
            var header = Ends(HeadingText("创作者档案", 23), Small("返回作品列表", window.Close));
            Desk.DockTop(root, Gap(header, 0, 0, 6, 14));
            root.Children.Add(Scroll(Gap(body, 0, 0, 6, 6)));
            window.Content = new Border { Background = B(Paper), Child = root };
            window.Loaded += (o, e) => Load();
            window.Closed += (o, e) => { closed = true; job?.Cancel(); };
            window.KeyDown += (o, e) =>
            {
                bool back = Keyboard.Modifiers == ModifierKeys.Alt &&
                    (e.Key == Key.System ? e.SystemKey : e.Key) == Key.Left;
                if (e.Handled || !back && e.Key != Key.Escape) return;
                e.Handled = true;
                window.Close();
            };
        }

        internal void Show() => window.ShowDialog();

        async void Load()
        {
            if (closed) return;
            job?.Cancel();
            var active = job = new CancellationTokenSource();
            var token = active.Token;
            try
            {
                body.Children.Clear();
                body.Children.Add(Gap(T("正在整理本地记录…", 13, Muted), 3, 6));
                var data = await Task.Run(() =>
                {
                    var profile = new TasteData(works, person, token);
                    var others = ProfileWork.Find(person.Kind, works, wishes, directory, token);
                    return (profile, others);
                }, token);
                if (token.IsCancellationRequested) return;
                body.Children.Clear();
                Creator(data.profile, data.others);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) return;
                System.Diagnostics.Trace.TraceWarning("整理本地记录 " + ex.GetType().Name);
                body.Children.Clear();
                body.Children.Add(Card(Desk.Wrap(T("本次未能整理本地记录。", 14, Muted), Small("重试", Load))));
            }
            finally
            {
                if (job == active) job = null;
                active.Dispose();
            }
        }

        static TextBlock LineOf(string s, double size = 13, string color = Ink, bool bold = false)
        {
            if (s?.Length > 240) s = s.Substring(0, char.IsHighSurrogate(s[239]) ? 239 : 240) + "…";
            s = s?.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
            var text = NineWorks.LineText(Data.DisplayText(s), size, color, bold);
            text.ToolTip = text.Text;
            return text;
        }

        static Button Flat(string label, FrameworkElement content, Action action)
        {
            var button = Btn(label, action);
            button.Background = Brushes.Transparent;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(6, 7, 6, 7);
            button.Content = content;
            return button;
        }

        static FrameworkElement Hero(string caption, string title, string detail, string kind)
        {
            string ink = Accent(kind);
            var label = Columns("23", "*");
            At(label, Icon(kind, ink, 15), 0);
            var intro = T(Data.DisplayText(caption), 12, ink, true);
            intro.TextTrimming = TextTrimming.CharacterEllipsis;
            intro.MaxHeight = 38;
            intro.ToolTip = intro.Text;
            At(label, intro, 1);
            var heading = HeadingText(Data.DisplayText(title), 24);
            heading.TextTrimming = TextTrimming.CharacterEllipsis;
            heading.MaxHeight = 74;
            heading.ToolTip = heading.Text;
            var hero = V(label, Gap(heading, 0, 8), Gap(T(detail, 13, Muted), 0, 7));
            var panel = Card(hero, Tint(kind), 18, null);
            return Gap(panel, 0, 0, 0, 13);
        }

        static FrameworkElement Pages<TItem>(string title, TItem[] items, Func<TItem, FrameworkElement> draw,
            string empty, int initial, Action<int> save, FrameworkElement intro)
        {
            const int limit = 5;
            int count = Math.Max(1, (items.Length + limit - 1) / limit);
            int index = Math.Max(0, Math.Min(count - 1, initial));
            var list = V();
            var position = T("", 12, Muted);
            var prev = Name(Small("‹", null), title + "上一页");
            var next = Name(Small("›", null), title + "下一页");
            var pager = H(prev, Gap(position, 8, 0, 8), next);
            pager.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
            var rows = V(Ends(T(title, 16, Ink, true), pager), Gap(intro, 0, 7), Gap(list, 0, 9));
            void Fill()
            {
                prev.IsEnabled = index > 0;
                next.IsEnabled = index + 1 < count;
                position.Text = $"{index + 1} / {count}";
                list.Children.Clear();
                if (items.Length == 0) list.Children.Add(Gap(T(empty, 13, Muted), 0, 6));
                for (int j = index * limit; j < Math.Min(items.Length, (index + 1) * limit); j++)
                {
                    if (j > index * limit) list.Children.Add(new Border { Height = 1, Background = B(Line) });
                    list.Children.Add(draw(items[j]));
                }
                save(index);
            }
            prev.Click += (o, e) => { if (index > 0) { index--; Fill(); } };
            next.Click += (o, e) => { if (index + 1 < count) { index++; Fill(); } };
            Fill();
            return Card(rows);
        }

        FrameworkElement EntryRow(TrailEntry entry)
        {
            var w = entry.Work;
            var caption = Desk.RecordCaption(w);
            var lines = V(LineOf(caption, 15, Ink, true), Gap(LineOf(Join(entry.Recorded.Label, w.Creator), 12, Muted), 0, 3));
            var mark = Icon(w.Kind, Accent(w.Kind), 16);
            var points = T(Data.ScoreText(entry.Score), 14, entry.High ? Rust : Muted, true);
            var row = Columns("26", "*", "Auto");
            At(row, mark, 0);
            At(row, lines, 1);
            At(row, Gap(points, 9), 2);
            return Flat("查看记录 · " + caption, row, () => { Record = entry; window.Close(); });
        }
    }
}
