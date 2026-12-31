using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using static Journal.UI;

namespace Journal
{
    static class Capture
    {
        public static void Open(Window owner, string startKind, Action<Work> save, bool online, string initial = "")
        {
            var window = new Window
            {
                Owner = owner,
                Style = (Style)Application.Current.FindResource(typeof(Window)),
                Title = "发现与记录 · 阅视听",
                Width = Math.Min(975, SystemParameters.WorkArea.Width - 12),
                Height = Math.Min(730, SystemParameters.WorkArea.Height - 18),
                MinWidth = 660,
                MinHeight = 440,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false
            };
            var dock = new DockPanel
            {
                Margin = new Thickness(23, 17, 23, 16)
            };
            window.Content = dock;
            var title = Box();
            string defaultKind = startKind ?? "自动识别";
            var kind = Combo(new[] { "自动识别", "书籍", "影视", "音乐" }, defaultKind);
            var score = Box();
            var impression = Box("", 55);
            var notes = Box("", 112);
            var attachments = new AttachmentEditor(window);
            var reflection = Field(JournalMedia.Reflection(startKind), notes);
            var date = Box();
            var cinema = new CinemaPicker(date);
            var lens = new Lens(window, online){EntryDraft=true};
            var form = new ComboBox();
            string activeKind = null;
            bool restoring = false, held = false;
            void Submit()
            {
                bool resume = held;
                held = false;
                if (resume || !lens.SubmitPending(title.Text,Val(kind)=="自动识别" ? null : Val(kind))) lookup(0);
            }
            var lookupButton = Small("按题名查找", null);
            var heldHint = V(T("草稿只恢复手记和题名。请重新确认作品与版本。", 13, Muted),
                Gap(lookupButton, 0, 10));
            heldHint.Visibility = Visibility.Collapsed;
            var manualBook = Small("关联豆瓣版本…", () => lens.ManualEdition(title.Text, name =>
            {
                // Applying a manually verified edition must not submit its title to a catalog.
                restoring = true;
                try { title.Text = name; }
                finally { restoring = false; }
                held = false;
                heldHint.Visibility = Visibility.Collapsed;
                lens.Visibility = Visibility.Visible;
            }));
            var lensCard = Card(V(heldHint, manualBook, lens), White, 13);
            var stageHint = Card(V(T("记录舞台音乐剧", 18, Ink, true), Gap(T("使用输入的剧名直接保存。演出版本、卡司和观看方式可写在手记里。", 13, Muted),0,7)), White, 13);
            var stageCreator = Box();
            var stageCreatorField = Field("主创 / 剧团（可留空）", stageCreator);
            stageCreatorField.Visibility = stageHint.Visibility = Visibility.Collapsed;
            bool stage() => Val(kind)=="影视" && Val(form)==WorkTypes.Musical;
            bool updatingType = false, manualType = false;
            void lookup(int delay = 650)
            {
                bool manual = stage();
                stageCreatorField.Visibility = stageHint.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
                lensCard.Visibility = manual ? Visibility.Collapsed : Visibility.Visible;
                manualBook.Visibility = Val(kind)=="书籍" ? Visibility.Visible : Visibility.Collapsed;
                heldHint.Visibility = held ? Visibility.Visible : Visibility.Collapsed;
                lens.Visibility = manual || held ? Visibility.Collapsed : Visibility.Visible;
                if (manual || held) lens.Stop();
                else lens.Search(title.Text, Val(kind)=="自动识别" ? null : Val(kind), null, false, delay);
            }
            lookupButton.Click += (o,e) => Submit();
            form.SelectionChanged += (o,e) =>
            {
                if (updatingType || restoring) return;
                cinema.UpdateKind(activeKind,Val(form));
                manualType=Val(form)!=WorkTypes.Auto;
                var filter=Val(kind)=="音乐" && manualType ? Val(form) : null;
                var medium=Val(kind)=="影视" && manualType ? Val(form) : null;
                if (held || Val(form)==WorkTypes.Musical || lens.Visibility==Visibility.Collapsed)
                {
                    lens.MusicFilter=filter; lens.MediumFilter=medium;
                    lookup();
                    return;
                }
                if (filter==lens.MusicFilter && medium==lens.MediumFilter) return;
                lens.MusicFilter=filter;
                lens.MediumFilter=medium;
                if (Data.Filled(title.Text) && (lens.Picked==null || !lens.Accepts(lens.Picked)))
                    lens.Search(title.Text, Val(kind)=="自动识别" ? null : Val(kind), options:true);
            };
            void UpdateTypes(MatchItem m)
            {
                var k = m?.Kind ?? Val(kind);
                ((TextBlock)reflection.Children[0]).Text = JournalMedia.Reflection(k);
                System.Windows.Automation.AutomationProperties.SetName(notes, JournalMedia.Reflection(k));
                updatingType=true;
                if (k != activeKind || !manualType)
                {
                    if(k!=activeKind) lens.MusicFilter=lens.MediumFilter=null;
                    Forms.SetTypes(form,k,WorkTypes.FromMatch(m));
                    manualType=false;
                    activeKind=k;
                }
                updatingType=false;
                cinema.UpdateKind(k,Val(form));
                form.IsEnabled = Data.Kinds.Contains(k);
                form.ToolTip = WorkTypes.FromMatch(m) ?? "选择作品或类别后可指定细分类";
            }
            lens.MatchChanged += UpdateTypes;
            UpdateTypes(null);
            const string guidance = "输入名称，可加创作者或年份，也可粘贴作品链接、IMDb编号或ISBN。";
            title.ToolTip = guidance;
            var intro = Gap(V(HeadingText("今天想记下哪部作品？", 26), Gap(T(guidance, 13, Muted), 0, 6)), 0, 0, 0, 16);
            DockPanel.SetDock(intro, Dock.Top);
            dock.Children.Add(intro);
            var search = Columns("*", "14", "110","12","140");
            At(search, Field("作品名称", title), 0);
            At(search, Field("类别", kind), 2);
            At(search, Field("细分类", form), 4);
            DockPanel.SetDock(search, Dock.Top);
            dock.Children.Add(search);
            title.TextChanged += (o, e) => { if (!restoring) lookup(); };
            kind.SelectionChanged += (o, e) => { if (restoring) return; lens.MusicFilter=lens.MediumFilter=null; UpdateTypes(null); lookup(); };
            title.KeyDown += (o, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Enter)
                {
                    e.Handled = true;
                    Submit();
                }
            };
            void SetIdentity(EntryDocument doc)
            {
                restoring = true;
                try
                {
                    // Reset the previous Lens *before* filling the text. A restored
                    // title is never submitted until the user chooses to search.
                    held = doc != null;
                    lens.Search("", null);
                    title.Text = doc?.Title ?? "";
                    kind.SelectedItem = doc?.Kind ?? defaultKind;
                    stageCreator.Text = doc?.Creator ?? "";
                    manualType = false;
                    lens.MusicFilter = lens.MediumFilter = null;
                    UpdateTypes(null);
                    if (Data.Filled(doc?.Form) && doc.Form != WorkTypes.Auto)
                    {
                        Forms.SetTypes(form, Val(kind), doc.Form);
                        manualType = true;
                        if (Val(kind) == "音乐") lens.MusicFilter = doc.Form;
                        if (Val(kind) == "影视") lens.MediumFilter = doc.Form;
                    }
                }
                finally { restoring = false; }
                cinema.UpdateKind(Val(kind),Val(form));
                if(doc==null)cinema.Set(false,false);
                lookup();
                title.Focus();
            }
            string SavedTitle(MatchItem item) => item == null ? title.Text.Trim() :
                Catalog.ReferenceInput(title.Text) && Data.Filled(item.ChineseName) ? item.ChineseName : item.Name;
            var draft = new EntryDraft(owner, "capture", "记一部作品", null, date, score, impression, notes, attachments,
                () => {
                    var m = stage() || lens.ChoosingBook ? null : lens.Picked;
                    return new EntryDocument {
                        Title = SavedTitle(m), Kind = m?.Kind ?? Val(kind),
                        Creator = stage() ? stageCreator.Text : "", Form = Val(form)
                    };
                }, SetIdentity, cinema, true);
            draft.Attach(window);
            var cancel = Btn("取消", () => window.Close());
            var desk = owner as Desk;
            string deferredDetail = null;
            var feedback = T("私人手记仅保存在本机。Ctrl+Enter 保存", 12, Muted);
            feedback.TextWrapping = TextWrapping.NoWrap;
            feedback.TextTrimming = TextTrimming.CharacterEllipsis;
            void Save(bool another)
            {
                try
                {
                    Data.Check(Data.Filled(title.Text), "先写下作品名。");
                    var m = stage() || lens.ChoosingBook ? null : lens.Picked;
                    var k = m == null ? Val(kind) : m.Kind;
                    Data.Check(m!=null || Data.Filled(EntryDraft.Label(title.Text)) && !Catalog.ReferenceInput(title.Text), "请先选择编号对应的作品，或把作品名称改成实际题名再保存。");
                    Data.Check(k != "自动识别", "请点选一个匹配版本；若要离线保存，从类别中选择书籍、影视或音乐即可。");
                    if(stage() && Data.Filled(stageCreator.Text))
                        Data.Check(Data.Filled(EntryDraft.Label(stageCreator.Text)), "主创栏请填写姓名或剧团名称。");
                    if(k=="书籍" && lens.ChoosingBook && !Confirm(window,"还没选定版本。只保存书名和手记，稍后再选封面？"))return;
                    var w = new Work
                    {
                        Title = SavedTitle(m),
                        Kind = k,
                        Form = Val(form)==WorkTypes.Auto ? WorkTypes.FromMatch(m) : Val(form),
                        Creator = stage() ? stageCreator.Text.Trim() : m?.Who,
                        Date = date.Text.Trim(),
                        Score = string.IsNullOrWhiteSpace(score.Text) ? (decimal? )null : Data.Number(score.Text, "我的评分"),
                        Impression = impression.Text.Trim(),
                        Notes = notes.Text.Trim(),
                        Attachments = attachments.Value(),
                        External = m == null || lens.Current == null ? null : Data.Copy(lens.Current)
                    };
                    Data.Check(m==null || !WorkTypes.ConflictingForms(k,w.Form,WorkTypes.FromMatch(m)), "所选版本与细分类不符，请换一个版本。");
                    cinema.UpdateKind(k,w.Form);
                    cinema.Apply(w);
                    Data.Validate(w);
                    if (!EntryMatch.Prepare(window, w, out var chosen)) return;
                    chosen.RecordedAt = Experience.Now;
                    // A batch of entries should not rebuild and look up a detail
                    // page hidden behind this dialog after every single save.
                    if (another && desk != null && save == (Action<Work>)desk.SaveWork)
                    {
                        desk.SaveForNextEntry(chosen);
                        deferredDetail = chosen.Id;
                    }
                    else
                    {
                        save(chosen);
                        deferredDetail = null;
                    }
                    draft.Saved(window);
                    if (!another) { window.DialogResult = true; return; }
                    feedback.Text = "已保存《" + chosen.Title + "》，可继续填写下一部。";
                    feedback.ToolTip = feedback.Text;
                    defaultKind = Val(kind);
                    SetIdentity(null);
                    foreach (var field in new[] { title, stageCreator, score, date, impression, notes })
                    {
                        // Ctrl+Z in the next work must not resurrect this work's private text.
                        field.IsUndoEnabled = false;
                        field.Clear();
                        field.IsUndoEnabled = true;
                    }
                    attachments.SetDraftMedia();
                    draft.Reset();
                }
                catch (Exception ex)
                {
                    Warn(window, ex);
                }
            }
            var saveBtn = Btn("保存到作品库", () => Save(false), true);
            var another = Btn("保存并继续", () => Save(true));
            another.ToolTip = "保存当前作品，继续填写下一部";
            var foot = Ends(feedback,
                H(cancel, Gap(another, 8), Gap(saveBtn, 8)));
            window.PreviewKeyDown += (o,e) =>
            {
                if (e.Key == System.Windows.Input.Key.Enter && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
                { e.Handled = true; Save(false); }
            };
            DockPanel.SetDock(foot, Dock.Bottom);
            dock.Children.Add(Gap(foot, 0, 10));
            var columns = Columns("1.04*", "13", "*");
            dock.Children.Add(columns);
            int tab = 0;
            foreach (var input in new Control[] { title, kind, form, stageCreator, score, date, impression, notes })
                input.TabIndex = tab++;
            var time = Field("体验时间（可留空）", date);
            var personal = V(draft.Bar, stageCreatorField, Pair(Field("我的评分（0–10）", score), time),
                Pair(EntryRating.For(score), EntryDate.UnderField(date)), cinema,
                Field("一句话短评", impression), reflection, attachments);
            window.SizeChanged += (s,e) =>
            {
                intro.Visibility = window.ActualHeight < 575 ? Visibility.Collapsed : Visibility.Visible;
                bool narrow = window.ActualWidth < 775;
                columns.ColumnDefinitions[0].Width = new GridLength(narrow ? 1.16 : 1.04, GridUnitType.Star);
                ((TextBlock)time.Children[0]).Text = narrow ? "体验时间" : "体验时间（可留空）";
            };
            At(columns, Scroll(Card(personal, "#F1F1E6", 14)), 0);
            At(columns, Scroll(V(lensCard, stageHint)), 2);
            window.Loaded += (o, e) => {
                title.Focus();
                Catalog.WarmSearch(startKind);
            };
            window.Closed += (o, e) => lens.Stop();
            lens.Search("", startKind);
            title.Text = initial;
            window.ShowDialog();
            if (deferredDetail != null && desk.IsLoaded) desk.ShowDetail(deferredDetail);
        }
    }
}
