using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using static Journal.UI;

namespace Journal
{
    sealed partial class AttachmentEditor
    {
        internal bool DraftBusy => preparing || transfer?.Busy == true;

        // Snapshots handed to the background writer own their lists and captions.
        // PendingPath is only a live input to encryption and is never serialized.
        internal List<JournalAttachment> DraftMedia()
        {
            var copy = items.Select(x => new JournalAttachment {
                Name = x.Name, File = x.File, Bytes = x.Bytes, Caption = x.Caption,
                GroupCaption = x.GroupCaption, PendingPath = x.PendingPath
            }).ToList();
            if (copy.Count > 0 && caption.Text != JournalMedia.Caption(copy))
            {
                foreach (var x in copy) x.Caption = x.GroupCaption = null;
                if (Data.Filled(caption.Text)) copy[0].GroupCaption = caption.Text;
            }
            return copy;
        }

        EntryDocument preview;
        Window previewWindow;
        void ReleaseDraft(object sender, EventArgs args)
        {
            if (preview == null) return;
            Unloaded -= ReleaseDraft;
            if (previewWindow != null) previewWindow.Closed -= ReleaseDraft;
            EntryDraftStore.Release(preview);
            previewWindow = null;
            preview = null;
        }

        internal void SetDraftMedia(EntryDocument doc = null)
        {
            Data.Check(!DraftBusy, "请等待附件处理完成。");
            EndTransfer();
            ClearPasteFiles();
            ReleaseDraft(this, EventArgs.Empty);
            items.Clear();
            if (doc != null)
            {
                items.AddRange(doc.Media);
                if (doc.Media.Any(x => x.PendingPath != null))
                {
                    preview = new EntryDocument { Media = doc.Media, PreviewRoot = doc.PreviewRoot };
                    previewWindow = Window.GetWindow(this);
                    if (previewWindow != null) previewWindow.Closed += ReleaseDraft;
                    Unloaded += ReleaseDraft;
                }
            }
            caption.IsUndoEnabled = false;
            caption.Text = JournalMedia.Caption(items);
            caption.IsUndoEnabled = true;
            Draw();
        }
    }

    sealed class EntryDraft
    {
        readonly EntryDraftStore store;
        readonly TextBox date, score, impression, notes;
        readonly AttachmentEditor media;
        readonly CinemaPicker cinema;
        readonly List<JournalAttachment> originalMedia;
        readonly string mode;
        readonly bool capture;
        readonly Func<EntryDocument> identity;
        readonly Action<EntryDocument> restoreIdentity;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(850) };
        readonly TextBlock status = T("", 11, Muted);
        readonly Button resume, manage;
        internal readonly FrameworkElement Bar;
        string[] original;
        string id, prior;
        EntryDocument last;
        Task pending;
        CancellationTokenSource stop;
        Exception error;
        bool saved;

        internal EntryDraft(Window owner, string context, string mode, Work work,
            TextBox date, TextBox score, TextBox impression, TextBox notes, AttachmentEditor media,
            Func<EntryDocument> identity, Action<EntryDocument> restoreIdentity, CinemaPicker cinema, bool capture = false)
        {
            var desk = owner as Desk ?? owner.Owner as Desk;
            if (desk != null) store = new EntryDraftStore(desk.LibraryPath, context);
            this.mode = mode;
            this.capture = capture;
            this.date = date;
            this.score = score;
            this.impression = impression;
            this.notes = notes;
            this.media = media;
            this.cinema = cinema;
            originalMedia = work?.Attachments;
            this.identity = identity;
            this.restoreIdentity = restoreIdentity;
            resume = Small("继续草稿", () => Restore(prior));
            manage = Small("草稿", Manage);
            manage.ToolTip = "查看、恢复或删除当前作品库的本机草稿";
            UIElement message = capture ? (UIElement)V(T("我的手记", 20, Ink, true), Gap(status, 0, 3)) : status;
            Bar = Gap(Ends(message, Desk.Wrap(resume, manage)), 0, 0, 0, 9);
            Bar.ToolTip = "草稿仅在本机保留，使用当前 Windows 用户加密。不会加入作品库、备份或分享。";
            timer.Tick += (s,e) => Tick();
            Bar.Loaded += (s,e) => { if (!saved) timer.Start(); };
            Bar.Unloaded += (s,e) => timer.Stop();
            Reset();
        }

        // Search input alone is not a journal entry. Never persist a pasted URI,
        // including unsupported URLs and tracking parameters.
        internal static string Label(string text) =>
            string.IsNullOrWhiteSpace(text) || Regex.IsMatch(text, @"(?i)(://|www\.|[?&][^\s?&=#]+=|(?:^|\s|/)[a-z0-9.-]{1,255}\.[a-z]{2,32}[/?#])")
                ? "" : text;

        EntryDocument Text()
        {
            var doc = identity();
            doc.Mode = mode;
            doc.Title = Label(doc.Title);
            doc.Creator = Label(doc.Creator);
            doc.Form = Label(doc.Form);
            doc.Date = date.Text;
            doc.Cinema = cinema.Cinema;
            doc.ReRelease = cinema.ReRelease;
            doc.Score = score.Text;
            doc.Impression = impression.Text;
            doc.Notes = notes.Text;
            return doc;
        }

        bool TextChanged(EntryDocument doc) => capture
            ? doc.Cinema || new[] { doc.Creator, doc.Date, doc.Score, doc.Impression, doc.Notes }.Any(Data.Filled)
            : !original.SequenceEqual(doc.Fields);

        internal bool Changed => !saved && (media.DraftBusy || media.ChangedFrom(originalMedia) || TextChanged(Text()));

        internal void Attach(Window window)
        {
            if (window is Editor editor)
                window.PreviewKeyDown += (s,e) => {
                    if (e.Key != System.Windows.Input.Key.Enter ||
                        System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control) return;
                    e.Handled = true;
                    editor.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, editor.Save));
                };
            // Editor sets DialogResult even if duplicate review returned to editing.
            EntryDialog.GuardClose(window, () => (saved || window.DialogResult != true) && Leave(window));
            window.Closed += (s,e) => timer.Stop();
        }

        internal void Reset()
        {
            original = Text().Fields;
            saved = false;
            error = null;
            last = null;
            id = null;
            Refresh();
            if (Bar.IsLoaded) timer.Start();
        }

        void Refresh()
        {
            prior = null;
            try
            {
                var list = store?.List() ?? new List<string>();
                prior = list.FirstOrDefault(x => store.Matches(x) && x != id);
                manage.Content = list.Count == 0 ? "草稿" : "草稿 " + list.Count;
                resume.ToolTip = prior == null ? "" : "继续 " + store.LastWrite(prior).ToString("MM-dd HH:mm") + " 的手记";
            }
            catch (Exception e) { error = e; }
            Display();
        }

        void Display()
        {
            bool failed = error != null || store == null;
            status.Foreground = B(failed ? Rust : Muted);
            status.Text = failed ? "草稿未保留，请直接保存或清理草稿。" :
                pending != null ? "正在保留草稿…" :
                id != null ? "已保留本机草稿，保存作品后清除。" :
                prior != null ? "有未完成的本机草稿" :
                capture ? "草稿自动保存在本机，不会导出。" : "手记自动保留在本机，备份和分享不含草稿。";
            status.ToolTip = (error as InvalidDataException)?.Message ?? Bar.ToolTip;
            resume.Visibility = prior != null && !Changed ? Visibility.Visible : Visibility.Collapsed;
        }

        static bool Same(EntryDocument left, EntryDocument right)
        {
            return left != null && left.Fields.SequenceEqual(right.Fields) &&
                left.Media.Select(x => new { x.File, x.Name, x.Caption, x.GroupCaption, x.PendingPath })
                    .SequenceEqual(right.Media.Select(x => new { x.File, x.Name, x.Caption, x.GroupCaption, x.PendingPath }));
        }

        void Finish(Task task, string label)
        {
            bool running = timer.IsEnabled;
            timer.Stop();
            try { EntryDialog.Finish(Window.GetWindow(Bar), task, label); }
            finally { if (running && !saved && Bar.IsLoaded) timer.Start(); }
        }

        void WaitForWrite()
        {
            if (pending == null) return;
            try { Finish(pending, "正在加密保留本机草稿"); error = null; }
            catch (Exception e) { error = e; }
            finally { pending = null; stop.Dispose(); stop = null; }
        }

        void StartWrite(EntryDocument doc, bool leaving)
        {
            last = doc;
            if (id == null) id = store.NewId();
            string target = id;
            error = null;
            stop = new CancellationTokenSource();
            var token = stop.Token;
            pending = Task.Run(() => store.Write(target, doc, token));
            if (leaving)
            {
                WaitForWrite();
                if (error != null) throw error;
            }
            Display();
        }

        void Tick()
        {
            try { Flush(false); }
            catch (Exception e) { error = e; Display(); }
        }

        // One writer at most. The normal path performs encryption and disk work
        // off the dispatcher. Closing always checks the final controls directly.
        void Flush(bool leaving)
        {
            if (saved || !leaving && pending != null && !pending.IsCompleted) return;
            if (pending != null) { WaitForWrite(); Refresh(); }
            // The UI list holds only attachments that have finished inspection.
            // Keep protecting typed notes during long transfers without creating
            // a blank draft solely because a file is still being checked.
            var doc = Text();
            if (!TextChanged(doc) && (media.DraftBusy || !media.ChangedFrom(originalMedia)))
            {
                if (media.DraftBusy) return;
                if (id != null)
                {
                    store.Delete(id);
                    id = null;
                    last = null;
                    error = null;
                    Refresh();
                }
                return;
            }
            if (store == null) throw new InvalidDataException("未找到本机草稿目录。");
            doc.Media = media.DraftMedia();
            if (Same(last, doc) && (!leaving || error == null)) return;
            StartWrite(doc, leaving);
        }

        internal bool Leave(Window owner)
        {
            if (saved) return true;
            if (media.DraftBusy)
            {
                Warn(owner, new InvalidDataException("请等待附件检查或传入完成后再离开。"));
                return false;
            }
            try { Flush(true); return true; }
            catch (Exception e)
            {
                error = e;
                Display();
                if (store != null && media.DraftMedia().Any(x => x.PendingPath != null))
                {
                    if (!EntryDialog.Ask(owner, "附件未能保留。只存文字会放弃本次附件改动，新附言将放入手记末尾。也可以返回填写并直接保存作品。",
                        "仅保留文字")) return false;
                    var text = Text();
                    text.Media = originalMedia ?? new List<JournalAttachment>();
                    var remark = JournalMedia.Caption(media.DraftMedia());
                    if (Data.Filled(remark) && remark != JournalMedia.Caption(originalMedia))
                        text.Notes = (text.Notes + "\r\n\r\n附件附言\r\n" + remark).Trim();
                    try { StartWrite(text, true); return true; }
                    catch (Exception failure) { error = failure; Display(); }
                }
                return EntryDialog.Ask(owner, (error is InvalidDataException ? error.Message + "\n" : "") +
                    "最近的修改没有成功保留。仍要放弃这些改动并离开吗？", "放弃本次改动");
            }
        }

        internal void Saved(Window owner)
        {
            saved = true;
            timer.Stop();
            stop?.Cancel();
            WaitForWrite();
            if (id == null) return;
            try { store.Delete(id); }
            catch (Exception) { Warn(owner, new IOException("作品已经保存，但本机草稿清除失败。请在草稿列表中检查。")); }
        }

        void Restore(string target)
        {
            var owner = Window.GetWindow(Bar);
            if (target == null || owner == null) return;
            EntryDocument doc = null;
            try
            {
                Data.Check(!Changed && !media.DraftBusy, "当前有改动，请先保存或退出，再打开其他草稿。");
                Flush(true);
                bool textOnly = false;
                var read = Task.Run(() => store.Restore(target, originalMedia));
                try
                {
                    Finish(read, "正在恢复手记与附件");
                    doc = read.GetAwaiter().GetResult();
                }
                catch (Exception)
                {
                    doc = store.Read(target);
                    if (doc.Media.Count == 0) throw;
                    if (!EntryDialog.Ask(owner, "部分附件缺失、损坏或原记录已经变化。可以只恢复文字，原草稿会保留供核对。",
                        "仅恢复文字", "返回")) return;
                    textOnly = true;
                }
                restoreIdentity(doc);
                date.Text = doc.Date;
                cinema.Set(doc.Cinema,doc.ReRelease);
                score.Text = doc.Score;
                impression.Text = doc.Impression;
                notes.Text = doc.Notes;
                if (!textOnly)
                {
                    media.SetDraftMedia(doc);
                    doc.Media = media.DraftMedia();
                    id = target;
                    last = doc;
                }
                doc = null;
                error = null;
                Refresh();
                status.Text = textOnly ? "仅恢复文字，原草稿已保留。" :
                    capture ? "已恢复手记。按回车重新查找版本。" : "已恢复草稿，请核对后保存。";
            }
            catch (Exception ex)
            {
                if (doc != null) EntryDraftStore.Release(doc);
                Warn(owner, ex as InvalidDataException ?? new InvalidDataException("无法恢复这份草稿，已保留原文件。"));
            }
        }

        void Manage()
        {
            var owner = Window.GetWindow(Bar);
            if (owner == null || store == null) return;
            string selected = null;
            try
            {
                var dialog = EntryDialog.Sheet(owner, "本机草稿", 570, 510, 300);
                var panel = V();
                var done = Btn("返回填写", () => dialog.Close(), true);
                done.IsCancel = true;
                var root = new DockPanel { Margin = new Thickness(20) };
                var usage = T("", 12, Muted);
                var top = Gap(V(HeadingText("本机草稿", 23), usage,
                    Gap(T("草稿用当前 Windows 用户加密，最多" + EntryDraftStore.MaxCount + "份、共" + EntryDraftStore.MaxMb +
                        " MB。保存作品时清除对应草稿。恢复附件时会创建本机临时预览，正常退出即清除。请回到原入口或原作品继续填写。", 12, Muted), 0, 6)), 0, 0, 0, 12);
                DockPanel.SetDock(top, Dock.Top);
                root.Children.Add(top);
                var foot = Gap(Ends(T("保存在资料目录的“手记草稿”中，不随备份、分享导出。", 12, Muted), done), 0, 12);
                DockPanel.SetDock(foot, Dock.Bottom);
                root.Children.Add(foot);
                root.Children.Add(Scroll(panel));
                dialog.Content = root;
                void Draw()
                {
                    panel.Children.Clear();
                    var files = store.List();
                    long bytes = store.Usage;
                    usage.Text = files.Count + "份 · 已用" + (bytes < 1048576 ?
                        Math.Ceiling(bytes / 1024d) + " KB" : (bytes / 1048576d).ToString("0.0") + " MB");
                    if (store.UncommittedCount > 0)
                    {
                        panel.Children.Add(Gap(Ends(T("发现上次中断留下的临时文件", 12, Muted),
                            Small("清理残留", () => {
                                if (!EntryDialog.Ask(dialog, "仅清理本库中断写入的临时文件和已结束会话的临时预览。不会删除有效草稿、原文件或作品库附件。",
                                    "清理残留", "返回")) return;
                                try { store.CleanUncommitted(); Draw(); }
                                catch (Exception) { Warn(dialog, new IOException("临时文件仍在使用，请稍后重试。")); }
                            })), 0, 0, 6, 8));
                    }
                    foreach (var file in files)
                    {
                        EntryDocument doc = null;
                        try { doc = store.Read(file); } catch { }
                        string label = doc == null ? "无法读取的草稿" : !Data.Filled(doc.Title) ? "未填写题名" : doc.Title;
                        var title = T(label, 15, Ink, true);
                        title.TextWrapping = TextWrapping.NoWrap;
                        title.TextTrimming = TextTrimming.CharacterEllipsis;
                        var detail = V(title, T((doc?.Mode ?? "草稿") + "  ·  " + store.LastWrite(file).ToString("MM-dd HH:mm"), 12, Muted));
                        var actions = H();
                        if (doc != null)
                            actions.Children.Add(Gap(Small("查看", () => EntryDialog.Inspect(dialog, doc)), 0, 0, 6, 0));
                        if (id == file) actions.Children.Add(T("当前填写中", 12, Muted));
                        else
                        {
                            if (doc != null && store.Matches(file) && !Changed)
                                actions.Children.Add(Gap(Small("继续填写", () => { selected = file; dialog.Close(); }), 0, 0, 6, 0));
                            actions.Children.Add(Small("删除", () => {
                                if (!EntryDialog.Ask(dialog, "删除这份草稿和它的临时附件？作品库中的记录不会改变。", "删除草稿", "保留")) return;
                                try { store.Delete(file); Draw(); }
                                catch (Exception) { Warn(dialog, new IOException("未能清除这份草稿，请检查文件是否被占用。")); }
                            }));
                        }
                        panel.Children.Add(Gap(Card(Ends(detail, actions), White, 10), 0, 0, 6, 6));
                    }
                    if (panel.Children.Count == 0) panel.Children.Add(T("还没有草稿", 14, Muted));
                }
                timer.Stop();
                WaitForWrite();
                Draw();
                dialog.ShowDialog();
                if (error != null) last = null;
                Refresh();
                if (selected != null) Restore(selected);
            }
            catch (Exception) { Warn(owner, new IOException("无法打开本机草稿列表，请检查资料目录。")); }
            finally { if (!saved && Bar.IsLoaded) timer.Start(); }
        }
    }
}
