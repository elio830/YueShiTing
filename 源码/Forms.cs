using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Journal
{
    static partial class Catalog
    {
        // Only a validated numeric subject reaches the shared catalog transport.
        internal static Task<byte[]> RatingSubject(string id, CancellationToken stop) =>
            Bytes("https://api.bgm.tv/v0/subjects/" + Data.Subject(id), stop);
    }

    static class Forms
    {
        static FrameworkElement RecordTime(Work work, bool adding) => UI.T(adding
            ? "记录时间以保存时为准。"
            : "这次记录时间：" + Experience.When(work.RecordedAt ?? work.RecordedOn), 12, UI.Muted);

        internal static void SetTypes(ComboBox box, string kind, string value)
        {
            var options = new[]{WorkTypes.Auto}.Concat(WorkTypes.Options(kind)).ToList();
            if (Data.Filled(value) && !options.Contains(value)) options.Add(value);
            box.ItemsSource = options;
            box.SelectedItem = Data.Filled(value) ? value : WorkTypes.Auto;
        }
        internal static StackPanel ExperienceFields(Window owner, Work w, out Func<bool> apply, out EntryDraft draft, string context, string mode, bool historical = false)
        {
            var experienceDate = UI.Box(w.Date);
            var score = UI.Box(w.Score.HasValue ? Data.ScoreText(w.Score) : "");
            var impression = UI.Box(w.Impression);
            var notes = UI.Box(w.Notes, 140);
            var attachments = new AttachmentEditor(owner, w.Attachments);
            var form = new ComboBox();
            SetTypes(form,w.Kind,WorkTypes.Of(w));
            if(historical)
            {
                form.IsEnabled=false;
                form.ToolTip="细分类属于整部作品，可在“编辑作品”中修改。";
            }
            var cinema = new CinemaPicker(experienceDate,w);
            void UpdateCinema() => cinema.UpdateKind(w.Kind,UI.Val(form));
            form.SelectionChanged += (s,e) => UpdateCinema();
            UpdateCinema();
            draft = new EntryDraft(owner, context, mode, w, experienceDate, score, impression, notes, attachments,
                () => new EntryDocument { Title = w.Title, Kind = w.Kind, Creator = w.Creator, Form = UI.Val(form) },
                doc => { if(!historical)SetTypes(form,w.Kind,doc.Form); }, cinema);
            apply = () =>
            {
                var selectedForm = UI.Val(form)==WorkTypes.Auto ? null : UI.Val(form);
                if(!cinema.ConfirmChange(Window.GetWindow(cinema) ?? owner,w,w.Kind,selectedForm))return false;
                w.Date = experienceDate.Text.Trim();
                w.Score = string.IsNullOrWhiteSpace(score.Text) ? (decimal? )null : Data.Number(score.Text, "我的评分");
                w.Impression = impression.Text.Trim();
                w.Notes = notes.Text.Trim();
                w.Attachments = attachments.Value();
                w.Form = selectedForm;
                cinema.Apply(w);
                Data.Validate(w);
                return true;
            };
            bool adding = context.StartsWith("again/") || context.StartsWith("discovery/");
            var fields = UI.V(draft.Bar, UI.Field("体验时间（可留空，如高中时、2023年）", experienceDate),
                EntryDate.UnderField(experienceDate, adding ? null : w), cinema,
                RecordTime(w, adding),
                UI.Pair(UI.Field("我的评分（0.0–10.0，可留空）", score), UI.Field("细分类", form)),
                EntryRating.For(score), UI.Field("一句话短评", impression), UI.Field(JournalMedia.Reflection(w.Kind), notes), attachments);
            fields.Loaded += (o, e) => score.Focus();
            return fields;
        }

        public static void LogExperience(Window owner, Work w, Action<Work> save, bool historical = false)
        {
            string context = (owner as Desk)?.NoteContext(w) ?? "note/" + w.Id;
            var fields = ExperienceFields(owner, w, out var apply, out var draft, context,
                context.StartsWith("again/") ? "再记一次" : historical || context.StartsWith("history/") ? "历史手记" : "写手记", historical);
            Editor ed = null;
            ed = new Editor(owner, "写手记", w.Title + "   ·   " + w.Kind, () =>
            {
                if (!apply()) return;
                if (context.StartsWith("again/")) w.RecordedAt = Experience.Now;
                save(w);
                draft.Saved(ed);
            }, 700);
            draft.Attach(ed);
            ed.Fields.Children.Add(fields);
            ed.ShowDialog();
        }

        public static void WorkEdit(Window owner, Work w, bool add, Action<Work> done)
        {
            var kind = UI.Combo(Data.Kinds, w.Kind);
            var title = UI.Box(w.Title);
            var creator = UI.Box(w.Creator);
            var form = new ComboBox { IsEditable=true };
            var date = UI.Box(w.Date);
            var cinema = new CinemaPicker(date,w);
            var score = UI.Box(w.Score.HasValue ? Data.ScoreText(w.Score) : "");
            var impression = UI.Box(w.Impression, 56);
            var notes = UI.Box(w.Notes, 120);
            var attachments = new AttachmentEditor(owner, w.Attachments);
            var reflection = UI.Field(JournalMedia.Reflection(w.Kind), notes);
            EntryDraft draft = null;
            Editor ed = null;
            ed = new Editor(owner, add ? "记一部作品" : "编辑作品", "先记下名字，再慢慢补齐印象。评分和感想都可以留白。", () =>
            {
                var v = Data.Copy(w);
                v.Kind = UI.Val(kind);
                v.Title = title.Text.Trim();
                if (add || v.Title != w.Title)
                    Data.Check(v.Title == EntryDraft.Label(v.Title), "手动记录请填写实际题名。");
                if (add || creator.Text.Trim() != w.Creator)
                    Data.Check(creator.Text.Trim() == EntryDraft.Label(creator.Text.Trim()), "创作者栏请填写姓名或团体名称。");
                if (v.Title != w.Title || v.Kind != w.Kind || creator.Text.Trim() != (w.Creator ?? ""))
                {
                    v.External = null;
                    v.Discovered = null;
                    v.ChartOrigin = null;
                }

                v.Creator = creator.Text.Trim();
                v.Form = form.Text.Trim()==WorkTypes.Auto ? null : form.Text.Trim();
                if (Data.Filled(v.Form) && (add || v.Form != w.Form))
                    Data.Check(Data.Filled(EntryDraft.Label(v.Form)), "细分类请填写分类名称。");
                v.Score = string.IsNullOrWhiteSpace(score.Text) ? (decimal? )null : Data.Number(score.Text, "我的评分");
                v.Date = date.Text.Trim();
                v.Impression = impression.Text.Trim();
                v.Notes = notes.Text.Trim();
                v.Attachments = attachments.Value();
                if(!cinema.ConfirmChange(ed,w,v.Kind,v.Form))return;
                cinema.UpdateKind(v.Kind,v.Form);
                cinema.Apply(v);
                Data.Validate(v);
                if (add)
                {
                    if (!EntryMatch.Prepare(ed, v, out var confirmed)) return;
                    v = confirmed;
                    v.RecordedAt = Experience.Now;
                }
                done(v);
                draft.Saved(ed);
            }, 750);
            var creatorLabel = UI.Field("创作者", creator);
            var formLabel = UI.Field("细分类", form);
            Action labels = () =>
            {
                var k = UI.Val(kind);
                ((TextBlock)reflection.Children[0]).Text = JournalMedia.Reflection(k);
                System.Windows.Automation.AutomationProperties.SetName(notes, JournalMedia.Reflection(k));
                ((TextBlock)creatorLabel.Children[0]).Text = k == "书籍" ? "作者 / 编者" : k == "影视" ? "导演 / 主创" : "音乐人 / 团体";
                SetTypes(form,k,k==w.Kind ? WorkTypes.Of(w) : null);
                cinema.UpdateKind(k,form.Text);
            };
            form.SelectionChanged += (s,e) => cinema.UpdateKind(UI.Val(kind),UI.Val(form));
            form.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
                new TextChangedEventHandler((s,e)=>cinema.UpdateKind(UI.Val(kind),form.Text)), true);
            kind.SelectionChanged += (s, e) => labels();
            labels();
            draft = new EntryDraft(owner, add ? "manual" : EntryMatch.EditingKey(w), add ? "手动记录" : "编辑作品",
                w, date, score, impression, notes, attachments,
                () => new EntryDocument { Kind = UI.Val(kind), Title = title.Text, Creator = creator.Text, Form = form.Text },
                doc => {
                    kind.SelectedItem = doc.Kind;
                    title.Text = doc.Title;
                    creator.Text = doc.Creator;
                    SetTypes(form, doc.Kind, doc.Form);
                    cinema.UpdateKind(doc.Kind,doc.Form);
                }, cinema);
            draft.Attach(ed);
            ed.Fields.Children.Add(draft.Bar);
            ed.Fields.Children.Add(RecordTime(w, add));
            ed.Fields.Children.Add(UI.Field("作品名称 *", title));
            ed.Fields.Children.Add(UI.Pair(UI.Field("类别", kind), formLabel));
            ed.Fields.Children.Add(creatorLabel);
            ed.Fields.Children.Add(UI.Pair(UI.Field("我的评分（0.0–10.0）", score), UI.Field("体验时间（可留空）", date)));
            ed.Fields.Children.Add(UI.Pair(EntryRating.For(score), EntryDate.UnderField(date, add ? null : w)));
            ed.Fields.Children.Add(cinema);
            ed.Fields.Children.Add(UI.Field("一句话短评", impression));
            ed.Fields.Children.Add(reflection);
            ed.Fields.Children.Add(attachments);
            ed.Fields.Children.Add(UI.T("普通作品按作品名匹配资料；舞台音乐剧不套用同名电影或原声带资料。", 12, UI.Muted));
            ed.Loaded += (s, e) => title.Focus();
            ed.ShowDialog();
        }

        [DataContract]
        internal class SubjectInfo
        {
            [DataMember(IsRequired = true)]
            public int id { get; set; }

            [DataMember(IsRequired = true)]
            public int type { get; set; }

            [DataMember]
            public string name { get; set; }

            [DataMember]
            public string name_cn { get; set; }

            [DataMember(IsRequired = true)]
            public Votes rating { get; set; }
        }

        [DataContract]
        internal class Votes
        {
            [DataMember(IsRequired = true)]
            public decimal score { get; set; }

            [DataMember(IsRequired = true)]
            public int total { get; set; }
        }

        internal static SubjectInfo Decode(Stream s, string id, string kind)
        {
            var item = (SubjectInfo)new DataContractJsonSerializer(typeof(SubjectInfo)).ReadObject(s);
            Data.Check(item != null && item.id.ToString(CultureInfo.InvariantCulture) == id && item.rating != null && item.rating.total > 0 && item.rating.score >= 0 && item.rating.score <= 10, "条目尚无可用评分，或返回数据不完整。");
            Data.Check(kind == "书籍" ? item.type == 1 : kind == "音乐" ? item.type == 3 : item.type == 2 || item.type == 6, "这个 Bangumi 条目的类别与当前作品不符，请核对链接。");
            return item;
        }

        internal static async Task<SubjectInfo> Fetch(string id, string kind, CancellationToken stop = default)
        {
            id = Data.Subject(id);
            byte[] bytes = await Catalog.RatingSubject(id, stop).ConfigureAwait(false);
            stop.ThrowIfCancellationRequested();
            using (var stream = new MemoryStream(bytes)) return Decode(stream, id, kind);
        }

        // Source links and public excerpts do not belong in private drafts.
        static void ProtectSource(Editor editor, Func<string[]> fields)
        {
            var before = fields();
            EntryDialog.GuardClose(editor, () => editor.DialogResult == true || before.SequenceEqual(fields()) ||
                EntryDialog.Ask(editor, "这次资料修改还没有保存。放弃改动并离开吗？", "放弃修改", "继续填写", "资料未保存"));
        }

        public static void RateEdit(Window owner, Work w, Rating r, Action<Rating> done)
        {
            var site = UI.Box(r == null ? "" : r.Site);
            var url = UI.Box(r == null ? "" : r.Url);
            var date = UI.Box(r == null ? Data.Today : r.Date);
            var val = UI.Box(r == null ? "" : Data.F(r.Value));
            var scale = UI.Box(r == null ? "10" : Data.F(r.Scale));
            var ed = new Editor(owner, r == null ? "添加平台评分" : "编辑平台评分", "保留平台原有分制和记录日期，不与我的评分混算。", () =>
            {
                var x = new Rating
                {
                    Site = site.Text.Trim(),
                    Url = url.Text.Trim(),
                    Date = date.Text.Trim(),
                    Value = Data.Number(val.Text, "平台评分"),
                    Scale = Data.Number(scale.Text, "满分")
                };
                Data.Validate(x);
                done(x);
            }, 625);
            ed.Fields.Children.Add(UI.Field("平台名称 *", site));
            ed.Fields.Children.Add(UI.Field("来源链接 *", url));
            var fetch = UI.Small("从 Bangumi 链接读取评分", null);
            var stop = new CancellationTokenSource();
            string[] fields() => new[] { site.Text, url.Text, date.Text, val.Text, scale.Text };
            ProtectSource(ed, fields);
            ed.Closed += (s,e) => { stop.Cancel(); stop.Dispose(); };
            fetch.IsEnabled = PublicOptions.Enabled("api.bgm.tv");
            var info = UI.T(fetch.IsEnabled ? "粘贴 Bangumi 条目链接后可读取评分。其他平台请手动填写。" :
                PublicOptions.Offline ? "已启用离线模式，可以手动填写。" : "已关闭 Bangumi 来源，可以手动填写。", 12, UI.Muted);
            fetch.HorizontalAlignment = HorizontalAlignment.Left;
            ed.Fields.Children.Add(UI.Gap(UI.V(fetch, UI.Gap(info, 0, 5, 0, 0)), 0, 0, 0, 15));
            fetch.Click += async (o, e) =>
            {
                try
                {
                    var id = Data.Subject(url.Text);
                    fetch.IsEnabled = false;
                    ed.Save.IsEnabled = false;
                    info.Text = "正在读取公开评分…";
                    var before = fields();
                    var item = await Fetch(id, w.Kind, stop.Token);
                    if (!ed.IsVisible) return;
                    if (!before.SequenceEqual(fields()))
                    {
                        info.Text = "资料已改动，请重新核对后读取评分。";
                        return;
                    }
                    var name = Data.Filled(item.name_cn) ? item.name_cn : item.name;
                    var value = Data.F(item.rating.score);
                    if (UI.Confirm(ed, "你的记录：《" + w.Title + "》\nBangumi 条目：《" + name + "》\n" + value + " / 10，" + item.rating.total + " 人评分\n\n确认是同一作品，并填入当前表单？"))
                    {
                        site.Text = "Bangumi 番组计划";
                        url.Text = "https://bgm.tv/subject/" + id;
                        val.Text = value;
                        scale.Text = "10";
                        date.Text = Data.Today;
                        info.Text = "已填入快照，点击保存后记入作品。";
                    }
                    else
                        info.Text = "已取消，未改动表单。";
                }
                catch (Exception ex)
                {
                    if (ed.IsVisible)
                        info.Text = "未能读取，可继续手动填写。" + ex.Message;
                }
                finally
                {
                    if (ed.IsVisible)
                    {
                        fetch.IsEnabled = PublicOptions.Enabled("api.bgm.tv");
                        ed.Save.IsEnabled = true;
                    }
                }
            };
            ed.Fields.Children.Add(UI.Pair(UI.Field("平台评分 *", val), UI.Field("该平台的满分 *", scale)));
            ed.Fields.Children.Add(UI.Field("评分记录日期 *（YYYY-MM-DD）", date));
            ed.ShowDialog();
        }

        public static void ClipEdit(Window owner, Clip c, Action<Clip> done)
        {
            var kind = UI.Combo(new[] { "短评", "长评" }, c == null ? null : c.Kind);
            var site = UI.Box(c == null ? "" : c.Site);
            var url = UI.Box(c == null ? "" : c.Url);
            var title = UI.Box(c == null ? "" : c.Title);
            var author = UI.Box(c == null ? "" : c.Author);
            var text = UI.Box(c == null ? "" : c.Text, 130);
            var ed = new Editor(owner, c == null ? "收藏一则评论" : "编辑精选评论", "收下值得重读的片段，或用自己的话概括；原文留在出处。", () =>
            {
                var x = new Clip
                {
                    Kind = UI.Val(kind),
                    Site = site.Text.Trim(),
                    Url = url.Text.Trim(),
                    Title = title.Text.Trim(),
                    Author = author.Text.Trim(),
                    Text = text.Text.Trim()
                };
                Data.Validate(x);
                done(x);
            }, 670);
            ed.Fields.Children.Add(UI.Pair(UI.Field("评论类型", kind), UI.Field("来源平台 *", site)));
            ed.Fields.Children.Add(UI.Field("原文链接 *", url));
            ed.Fields.Children.Add(UI.Pair(UI.Field("评论标题（可选）", title), UI.Field("原作者 / 用户名", author)));
            ed.Fields.Children.Add(UI.Field("摘录或阅读摘要 *", text));
            ProtectSource(ed, () => new[] { UI.Val(kind), site.Text, url.Text, title.Text, author.Text, text.Text });
            ed.ShowDialog();
        }
    }
}
