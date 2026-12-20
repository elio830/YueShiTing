using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;

namespace Journal
{
    static class Forms
    {
        internal static void SetTypes(ComboBox box, string kind, string value)
        {
            var options = new[]{WorkTypes.Auto}.Concat(WorkTypes.Options(kind)).ToList();
            if (Data.Filled(value) && !options.Contains(value)) options.Add(value);
            box.ItemsSource = options;
            box.SelectedItem = value ?? WorkTypes.Auto;
        }
        internal static StackPanel ExperienceFields(Window owner, Work w, out Action apply, out Func<bool> changed)
        {
            var experienceDate = UI.Box(w.Date);
            var score = UI.Box(w.Score.HasValue ? Data.ScoreText(w.Score) : "");
            var impression = UI.Box(w.Impression);
            var notes = UI.Box(w.Notes, 140);
            var attachments = new AttachmentEditor(owner, w.Attachments);
            var form = new ComboBox();
            SetTypes(form,w.Kind,WorkTypes.Of(w));
            var inputs=new[]{experienceDate,score,impression,notes};
            var original=inputs.Select(box=>box.Text).ToArray();
            var selected=form.SelectedItem;
            var media=w.Attachments;
            changed=()=>!inputs.Select(box=>box.Text).SequenceEqual(original) || !Equals(selected,form.SelectedItem) || attachments.ChangedFrom(media);
            apply = () =>
            {
                w.Date = experienceDate.Text.Trim();
                w.Score = string.IsNullOrWhiteSpace(score.Text) ? (decimal? )null : Data.Number(score.Text, "我的评分");
                w.Impression = impression.Text.Trim();
                w.Notes = notes.Text.Trim();
                w.Attachments = attachments.Value();
                w.Form = UI.Val(form)==WorkTypes.Auto ? null : UI.Val(form);
                Data.Validate(w);
            };
            var fields = UI.V(UI.Field("体验时间（可留空，如高中时、2023年）", experienceDate),
                UI.T("这次记录时间：" + Experience.When(w.RecordedAt ?? w.RecordedOn),12,UI.Muted),
                UI.Pair(UI.Field("我的评分（0.0–10.0，可留空）", score), UI.Field("细分类", form)),
                UI.Field("一句话短评", impression), UI.Field(JournalMedia.Reflection(w.Kind), notes), attachments);
            fields.Loaded += (o, e) => score.Focus();
            return fields;
        }

        public static void LogExperience(Window owner, Work w, Action<Work> save)
        {
            var fields = ExperienceFields(owner, w, out var apply, out _);
            var ed = new Editor(owner, "写手记", w.Title + "   ·   " + w.Kind + "   ·   体验时间：" + Experience.TimeLabel(w.Date), () =>
            {
                apply();
                save(w);
            }, 660);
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
            var score = UI.Box(w.Score.HasValue ? Data.ScoreText(w.Score) : "");
            var impression = UI.Box(w.Impression, 56);
            var notes = UI.Box(w.Notes, 120);
            var attachments = new AttachmentEditor(owner, w.Attachments);
            var reflection = UI.Field(JournalMedia.Reflection(w.Kind), notes);
            var ed = new Editor(owner, add ? "记一部作品" : "编辑作品", "先记下名字，再慢慢补齐印象。评分和感想都可以留白。", () =>
            {
                var v = Data.Copy(w);
                v.Kind = UI.Val(kind);
                v.Title = title.Text.Trim();
                if (v.Title != w.Title || v.Kind != w.Kind || creator.Text.Trim() != (w.Creator ?? ""))
                {
                    v.External = null;
                    v.Discovered = null;
                    v.ChartOrigin = null;
                }

                v.Creator = creator.Text.Trim();
                v.Form = form.Text.Trim()==WorkTypes.Auto ? null : form.Text.Trim();
                v.Score = string.IsNullOrWhiteSpace(score.Text) ? (decimal? )null : Data.Number(score.Text, "我的评分");
                v.Date = date.Text.Trim();
                v.Impression = impression.Text.Trim();
                v.Notes = notes.Text.Trim();
                v.Attachments = attachments.Value();
                Data.Validate(v);
                done(v);
            }, 710);
            var creatorLabel = UI.Field("创作者", creator);
            var formLabel = UI.Field("细分类", form);
            Action labels = () =>
            {
                var k = UI.Val(kind);
                ((TextBlock)reflection.Children[0]).Text = JournalMedia.Reflection(k);
                System.Windows.Automation.AutomationProperties.SetName(notes, JournalMedia.Reflection(k));
                ((TextBlock)creatorLabel.Children[0]).Text = k == "书籍" ? "作者 / 编者" : k == "影视" ? "导演 / 主创" : "音乐人 / 团体";
                SetTypes(form,k,k==w.Kind ? WorkTypes.Of(w) : null);
            };
            kind.SelectionChanged += (s, e) => labels();
            labels();
            ed.Fields.Children.Add(UI.T("这次记录时间：" + Experience.When(w.RecordedAt ?? w.RecordedOn),12,UI.Muted));
            ed.Fields.Children.Add(UI.Field("作品名称 *", title));
            ed.Fields.Children.Add(UI.Pair(UI.Field("类别", kind), formLabel));
            ed.Fields.Children.Add(creatorLabel);
            ed.Fields.Children.Add(UI.Pair(UI.Field("体验时间（可留空，如高中时、2023年）", date), UI.Field("我的评分（0.0–10.0）", score)));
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

        static readonly HttpClient client = new HttpClient(new PublicCatalogHandler(new HttpClientHandler { AllowAutoRedirect = false, AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate }))
        {
            Timeout = TimeSpan.FromSeconds(12),
            MaxResponseContentBufferSize = 2 * 1024 * 1024
        };
        internal static SubjectInfo Decode(Stream s, string id, string kind)
        {
            var item = (SubjectInfo)new DataContractJsonSerializer(typeof(SubjectInfo)).ReadObject(s);
            Data.Check(item != null && item.id.ToString(CultureInfo.InvariantCulture) == id && item.rating != null && item.rating.total > 0 && item.rating.score >= 0 && item.rating.score <= 10, "条目尚无可用评分，或返回数据不完整。");
            Data.Check(kind == "书籍" ? item.type == 1 : kind == "音乐" ? item.type == 3 : item.type == 2 || item.type == 6, "这个 Bangumi 条目的类别与当前作品不符，请核对链接。");
            return item;
        }

        internal static async System.Threading.Tasks.Task<SubjectInfo> Fetch(string id, string kind)
        {
            using (var req = new HttpRequestMessage(HttpMethod.Get, "https://api.bgm.tv/v0/subjects/" + id))
            {
                using (var res = await client.SendAsync(req))
                {
                    res.EnsureSuccessStatusCode();
                    using (var s = await res.Content.ReadAsStreamAsync())
                    {
                        return Decode(s, id, kind);
                    }
                }
            }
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
            var info = UI.T("可选：在上方粘贴 Bangumi 条目链接，再点击读取。其他平台请手动填。", 12, UI.Muted);
            fetch.HorizontalAlignment = HorizontalAlignment.Left; fetch.IsEnabled=PublicOptions.Enabled("api.bgm.tv");
            ed.Fields.Children.Add(UI.Gap(UI.V(fetch, UI.Gap(info, 0, 5, 0, 0)), 0, 0, 0, 15));
            fetch.Click += async (o, e) =>
            {
                try
                {
                    var id = Data.Subject(url.Text);
                    fetch.IsEnabled = false;
                    ed.Save.IsEnabled = false;
                    info.Text = "正在读取公开评分…";
                    var item = await Fetch(id, w.Kind);
                    if (!ed.IsVisible)
                        return;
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
                    fetch.IsEnabled = true;
                    ed.Save.IsEnabled = true;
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
            ed.ShowDialog();
        }
    }
}
