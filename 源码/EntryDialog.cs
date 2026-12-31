using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using static Journal.UI;

namespace Journal
{
    static class EntryDialog
    {
        internal static Window Sheet(Window owner, string title, int width, int height, int minHeight = 260) =>
            new Window {
                Owner = owner, Style = (Style)Application.Current.FindResource(typeof(Window)),
                Title = title + " · 阅视听", WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
                Width = Math.Min(width, SystemParameters.WorkArea.Width - 24),
                Height = Math.Min(height, SystemParameters.WorkArea.Height - 24), MinWidth = 360, MinHeight = minHeight
            };

        // An Editor cancel button already calls Close. WPF's IsCancel would
        // call it a second time after a refusal. Handle unconsumed Esc here.
        internal static void GuardClose(Window window, Func<bool> leave)
        {
            if (window is Editor editor && editor.Save.Parent is Panel actions)
                foreach (var button in actions.Children.OfType<Button>())
                    if (button.IsCancel) button.IsCancel = false;
            window.Closing += (s,e) => {
                if (!e.Cancel && !leave()) e.Cancel = true;
            };
            window.KeyDown += (s,e) => {
                if (e.Key != System.Windows.Input.Key.Escape || e.Handled) return;
                e.Handled = true;
                window.Close();
            };
        }

        internal static bool Ask(Window owner, string message, string confirm, string back = "继续填写", string title = "手记草稿")
        {
            var dialog = Sheet(owner, title, 465, 230, 210);
            var cancel = Btn(back, () => dialog.Close(), true);
            cancel.IsCancel = true;
            var panel = new DockPanel { Margin = new Thickness(20) };
            var actions = Gap(Desk.Wrap(cancel, Btn(confirm, () => dialog.DialogResult = true)), 0, 12);
            DockPanel.SetDock(actions, Dock.Bottom);
            panel.Children.Add(actions);
            panel.Children.Add(Scroll(V(HeadingText(title, 20), Gap(T(message, 14), 0, 8))));
            dialog.Content = panel;
            return dialog.ShowDialog() == true;
        }

        // A large image or video can take several seconds to protect. Keep the
        // window responsive, and keep ownership of the original until it finishes.
        internal static void Finish(Window owner, Task job, string label)
        {
            if (!job.IsCompleted && !((IAsyncResult)job).AsyncWaitHandle.WaitOne(60))
            {
                var dialog = Sheet(owner, label, 405, 159, 145);
                dialog.ResizeMode = ResizeMode.NoResize;
                dialog.Content = Gap(V(T(label, 16, Ink, true),
                    Gap(new ProgressBar { Height = 4, IsIndeterminate = true, Foreground = B(Green) }, 0, 15),
                    Gap(T("文件仅在本机处理，完成后会自动关闭。", 12, Muted), 0, 11)), 20, 16, 20, 16);
                dialog.Closing += (s,e) => e.Cancel = !job.IsCompleted;
                dialog.Loaded += async (s,e) => {
                    try { await job; }
                    catch { /* The caller observes the original exception below. */ }
                    finally { if (dialog.IsVisible) dialog.Close(); }
                };
                // Some shutdown paths disallow opening another window. The
                // pending write still has to complete before the editor releases files.
                try { dialog.ShowDialog(); } catch (InvalidOperationException) { }
            }
            job.GetAwaiter().GetResult();
        }

        // Even an orphaned draft (for example after restoring an older backup)
        // must allow the user to recover the text without touching a live entry.
        internal static void Inspect(Window owner, EntryDocument doc)
        {
            var dialog = Sheet(owner, "查看草稿", 530, 460);
            var panel = new DockPanel { Margin = new Thickness(20) };
            var button = Btn("返回草稿列表", () => dialog.Close(), true);
            button.IsCancel = true;
            var bottom = Gap(Ends(T("可选中文字复制，不会更改原记录。", 12, Muted), button), 0, 12);
            DockPanel.SetDock(bottom, Dock.Bottom);
            panel.Children.Add(bottom);
            string line(string label, string value) => Data.Filled(value) ? label + "  " + value : null;
            var text = string.Join("\r\n\r\n", new[] { doc.Title,
                string.Join(" · ", new[]{doc.Kind, doc.Creator, doc.Form}.Where(Data.Filled)),
                line("体验时间", doc.Date), line("观影标签", CinemaVisit.Label(doc.Cinema,doc.ReRelease)),
                line("我的评分", doc.Score), doc.Impression, doc.Notes,
                doc.Media.Count > 0 ? "附件 " + doc.Media.Count + " 个" : null,
                line("附言", JournalMedia.Caption(doc.Media))
            }.Where(Data.Filled));
            var field = Name(Box(text), "草稿全文");
            field.IsReadOnly = true;
            field.TextWrapping = TextWrapping.Wrap;
            field.VerticalContentAlignment = VerticalAlignment.Top;
            field.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            panel.Children.Add(field);
            dialog.Content = panel;
            dialog.ShowDialog();
        }
    }
}
