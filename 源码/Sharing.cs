using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static Journal.UI;

namespace Journal
{
    // One explicitly selected record, never a serialization of Work or Library.
    internal class SharedNote
    {
        public string Title, Subtitle, Score;
        public readonly List<LineItem> Lines = new List<LineItem>();
        internal class LineItem
        {
            public string Heading, Body, Url;
        }

        void Add(string h, string b, string u = null)
        {
            Lines.Add(new LineItem { Heading = h, Body = b, Url = Data.Link(u) ? u : null });
        }

        public static SharedNote Build(Work w, Snapshot ext, bool words, bool platforms, bool excerpts, bool ownScore = true, bool times = true)
        {
            var p = ChineseTitles.For(w);
            var title = ChineseTitles.Caption(p);
            var n = new SharedNote
            {
                Title = title,
                Subtitle = string.Join(" · ", new[] { w.Kind, w.Creator, p.Title != title ? p.Title : null }.Where(Data.Filled)),
                Score = !ownScore ? null : w.Score.HasValue ? Data.ScoreText(w.Score.Value) + " / 10" : "暂未评分"
            };
            string Stamp(string date,string recorded) => string.Join(" · ",new[]{
                times && Data.Filled(date) ? "体验时间："+date : null,
                times && Data.Filled(recorded) ? "记录于 "+Experience.When(recorded) : null }.Where(Data.Filled));
            var stamp=Stamp(w.Date,w.RecordedAt ?? w.RecordedOn);
            if(Data.Filled(stamp))n.Subtitle+=" · "+stamp;
            if (words)
            {
                if (Data.Filled(w.Impression))
                    n.Add("一句话短评", w.Impression);
                if (Data.Filled(w.Notes))
                    n.Add(JournalMedia.Reflection(w.Kind), w.Notes);
            }

            if(words)
                foreach(var e in w.Experiences ?? new List<Experience>())
                    n.Add(string.Join(" · ",new[]{"以前的记录",Stamp(e.Date,e.RecordedAt ?? e.RecordedOn)}.Where(Data.Filled)),string.Join("\n",new[]{ownScore?"我的评分 · "+Data.ScoreText(e.Score):null,e.Impression,e.Notes}.Where(Data.Filled)));
            if ((platforms || excerpts) && ext?.ReferenceEdition == true)
                n.Add("平台资料的参考版本", ext.Item.Line, ext.Item.Page);
            if (platforms)
            {
                if (w.ChartOrigin != null) n.Add("榜单出处", w.ChartOrigin.Label, w.ChartOrigin.Url);
                var scores = (ext?.Scores ?? new List<Rating>()).Concat(w.Ratings).GroupBy(r => new { r.Site, r.Url }).Select(g => g.First()).ToList();
                foreach (var r in scores)
                {
                    n.Add(r.Site + " · 平台评分", Catalog.DisplayRating(r) + (Data.Filled(r.Edition)?" · "+r.Edition:"") + (Catalog.ArchiveLabel(r) != null ? " · " + Catalog.ArchiveLabel(r) + "（非实时）" : r.Selected?" · 原站选存":"") + (r.Votes.HasValue ? " · " + Catalog.DisplayVotes(r) : "") + " · " + r.Date, r.Url);
                    if (Data.Link(r.Via))
                        n.Add(r.Site + " · 分数转引出处", "查看转引资料", r.Via);
                }

                if (scores.Count == 0)
                    n.Add("平台评分", "这次分享暂无可用的平台评分。");
                foreach (var r in ext?.References ?? new List<Reference>())
                    n.Add(r.Site, r.Label, r.Url);
            }

            if (excerpts)
            {
                var clips = (ext?.Reviews ?? new List<Clip>()).Concat(w.Clips).GroupBy(c => new { c.Site, c.Url, c.Text, c.ContextLabel }).Select(g => g.First()).ToList();
                foreach (var c in clips)
                    n.Add(c.Site + " · " + (Data.Filled(c.ContextLabel) ? c.ContextLabel+"的长评" : c.Kind) + (c.Selected?" · 个人选摘":"") + (Data.Filled(c.Author) ? " · " + c.Author : ""), string.Join("\n", new[] { c.Title, c.LinkOnly ? "查看原文（不含正文）" : c.Text }.Where(Data.Filled)), c.Url);
                if (clips.Count == 0)
                    n.Add("外部评论", "这次分享暂无可用的评论摘录。");
            }

            return n;
        }

        static string Ht(string x) => WebUtility.HtmlEncode(x ?? "");
        public string Html()
        {
            var b = new StringBuilder("<!doctype html><html lang=zh-CN><meta charset=utf-8><meta name=viewport content='width=device-width,initial-scale=1'><meta name=referrer content=no-referrer><title>").Append(Ht(Title)).Append(" · 阅视听</title><style>*{box-sizing:border-box}body{background:#faf8f2;color:#213f35;font:16px/1.65 system-ui,sans-serif;margin:auto;max-width:42em;padding:24px;overflow-wrap:anywhere}header{border-bottom:2px solid #917252;padding-bottom:16px}h1{line-height:1.25;margin:.3em 0}small,h3{color:#815432}h3{font-size:.85em;margin:0}article{border-bottom:1px solid #dcdacc;padding:14px 0}p{margin:.3em 0;white-space:pre-wrap}a{color:#276951}</style><header><small>阅视听 ／ 私人手记分享</small><h1>").Append(Ht(Title)).Append("</h1><p>").Append(Ht(Subtitle)).Append("</p>");
            if (Score != null) b.Append("<b>我的评分　").Append(Ht(Score)).Append("</b>");
            b.Append("</header>");
            foreach (var l in Lines)
            {
                b.Append("<article><h3>").Append(Ht(l.Heading)).Append("</h3><p>").Append(Ht(l.Body)).Append("</p>");
                if (l.Url != null)
                    b.Append("<a target=_blank rel='noopener noreferrer' href=\"").Append(Ht(l.Url)).Append("\">查看出处 ↗</a>");
                b.Append("</article>");
            }

            return b.Append("<small>分享时的快照 · 不随原手记修改而变化</small></html>").ToString();
        }

        public string Link()
        {
            byte[] plain = Encoding.UTF8.GetBytes(Html());
            using (var mem = new MemoryStream())
            {
                using (var zip = new GZipStream(mem, CompressionLevel.Optimal, true))
                    zip.Write(plain, 0, plain.Length);
                return "https://itty.bitty.site/#/" + Convert.ToBase64String(mem.ToArray());
            }
        }

        public FrameworkElement CardView()
        {
            var col = V(Eyebrow("阅视听    /    私人手记分享", Rust), Gap(T(Title, 25, Ink, true), 0, 7), T(Subtitle, 13, Muted));
            if (Score != null) col.Children.Add(Gap(T("我的评分    " + Score, 19, Rust, true), 0, 6, 0, 8));
            foreach (var l in Lines)
            {
                col.Children.Add(Gap(T(l.Heading + (l.Url == null ? "" : "  ↗"), 12, Rust, true), 0, 10));
                col.Children.Add(T(l.Body, 15, Ink));
                if (l.Url != null)
                {
                    var url = T(l.Url, 11, Muted);
                    col.Children.Add(url);
                }
            }

            col.Children.Add(Gap(T("分享时的快照 · 不随原手记修改而变化", 11, Muted), 0, 14));
            return Card(col, "#FAF8F2", 18);
        }

        internal BitmapSource Picture()
        {
            var card = CardView();
            card.Width = 540;
            card.Measure(new Size(540, double.PositiveInfinity));
            var h = (int)Math.Ceiling(card.DesiredSize.Height);
            Data.Check(h > 0 && h <= 12000, "内容较长，不适合做成一张图。请发送完整网页文件或减少勾选项。");
            card.Arrange(new Rect(0, 0, 540, h));
            card.UpdateLayout();
            var bmp = new RenderTargetBitmap(810, (int)Math.Ceiling(h * 1.5), 144, 144, PixelFormats.Pbgra32);
            bmp.Render(card);
            bmp.Freeze();
            return bmp;
        }
    }

    static class Sharing
    {
        internal static string BlueskyText(string title, IEnumerable<string> urls)
        {
            var link = urls.FirstOrDefault(u => u != null && System.Text.RegularExpressions.Regex.IsMatch(u,
                @"\Ahttps://neodb\.social/(book|movie|album|tv(?:/season)?)/[a-zA-Z0-9]{15,32}/?\z"));
            var name = (title ?? "").Replace('\r',' ').Replace('\n',' ').Trim();
            if (name.Length > 150) name = name.Substring(0, char.IsHighSurrogate(name[149]) ? 149 : 150) + "…";
            return link == null ? name : name + "\n" + link;
        }
        internal static string BlueskyUrl(string text) => "https://bsky.app/intent/compose?text=" + Uri.EscapeDataString(text);

        public static void Open(Window owner, Work w, Snapshot current, bool online = true)
        {
            // Freeze at dialog entry: refreshes behind the dialog cannot change what is sent.
            var ext = WorkTypes.IsMusical(w) ? null : current ?? w.External;
            var d = new Window
            {
                Title = "分享给朋友 · 阅视听",
                Owner = owner,
                Style = owner.Style,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = Math.Min(640, SystemParameters.WorkArea.Width),
                Height = Math.Min(730, SystemParameters.WorkArea.Height - 20),
                MinWidth = 430,
                MinHeight = 420
            };
            var root = new DockPanel
            {
                Margin = new Thickness(20, 16, 20, 15)
            };
            d.Content = root;
            var me = new CheckBox
            {
                Content = "我的短评和感想",
                IsChecked = false
            };
            var sites = new CheckBox
            {
                Content = "平台评分与出处",
                IsChecked = false
            };
            var clips = new CheckBox
            {
                Content = "外部评论摘录",
                IsChecked = false
            };
            var score = new CheckBox { Content = "我的评分", IsChecked = true };
            var times = new CheckBox { Content = "体验和记录时间" };
            var cover = new CheckBox { Content="作品封面（仅分享包）", IsChecked=false, IsEnabled=ext?.Thumbnail!=null };
            var opts = new WrapPanel();
            foreach (var check in new[]
            {
                score,
                me,
                times,
                sites,
                clips, cover
            }

            )
                opts.Children.Add(Gap(check, 0, 3, 14, 3));
            var top = V(T("分享给朋友", 25, Ink, true), Gap(T("勾选感想会带上历次文字。封面仅随勾选的分享包导出，请确认有权分享。个人附件不会发出。", 13, Muted), 0, 4, 0, 6), opts);
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);
            var foot = V();
            DockPanel.SetDock(foot, Dock.Bottom);
            root.Children.Add(foot);
            var msg = T("", 13, Ink);
            var actions = new WrapPanel();
            var messageBox = Card(msg, "#F0F1EB", 8, null);
            foot.Children.Add(Gap(messageBox, 0, 7, 0, 6));
            foot.Children.Add(actions);
            void Copied(string text)
            {
                messageBox.Background = B("#DFEEDF");
                msg.Text = "✓  " + text;
            }
            var preview = new ContentControl();
            root.Children.Add(Scroll(preview));
            SharedNote note = null;
            var shareFile = Btn("保存阅视听分享包…", null, true);
            var pic = Small("复制微信图片", null);
            var file = Small("另存完整网页…", null);
            var sky = Small("分享到 Bluesky…", null);
            sky.IsEnabled = online && !PublicOptions.Offline;
            sky.ToolTip = sky.IsEnabled ? "仅预填作品名及可用的 NeoDB 条目链接，发送前可编辑。" : "离线模式下不能打开 Bluesky。";
            sky.Click += (o, e) =>
            {
                var urls = new[] { ext?.Item?.Page }.Concat((ext?.Scores ?? new List<Rating>()).Select(x => x.Url))
                    .Concat((ext?.References ?? new List<Reference>()).Select(x => x.Url));
                var text = BlueskyText(note.Title, urls);
                if (MessageBox.Show(d, "将以下内容交给浏览器和 Bluesky，网页中确认后才会发布。上方勾选项不会附加。\n\n" + text,
                    "打开 Bluesky？", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK)
                    Browse(d, BlueskyUrl(text));
            };
            foreach (var bt in new[] { shareFile, pic, file, sky })
                actions.Children.Add(Gap(bt, 0, 2, 7, 2));
            Action refresh = () =>
            {
                note = SharedNote.Build(w, ext, me.IsChecked == true, sites.IsChecked == true, clips.IsChecked == true, score.IsChecked == true,times.IsChecked==true);
                preview.Content = note.CardView();
                messageBox.Background = B("#F0F1EB");
                msg.Text = "把保存的 .ystshare 文件发到微信或 QQ。朋友在阅视听左侧点「接收分享」选中文件，即可查看，再决定是否入库。";
            };
            foreach (var check in new[]
            {
                score,
                me,
                times,
                sites,
                clips
            }

            )
                check.Click += (o, e) => refresh();
            shareFile.Click += (o, e) =>
            {
                try
                {
                    if (SharePackage.ExportWork(d, SharePackage.Selection(w, ext, me.IsChecked == true, sites.IsChecked == true, clips.IsChecked == true, cover.IsChecked == true, score.IsChecked == true,times.IsChecked==true)))
                        Copied("分享包已保存。把文件发送给朋友；对方在阅视听左侧点「接收分享」。");
                }
                catch (Exception ex)
                {
                    Warn(d, ex);
                }
            };
            pic.Click += (o, e) =>
            {
                try
                {
                    Clipboard.SetImage(note.Picture());
                    Copied("图片已复制。到微信聊天框按 Ctrl+V 粘贴后发送。");
                }
                catch (Exception ex)
                {
                    Warn(d, ex);
                }
            };
            file.Click += (o, e) =>
            {
                try
                {
                    var save = new SaveFileDialog
                    {
                        FileName = "阅视听-手记",
                        DefaultExt = ".html",
                        Filter = "离线网页 (*.html)|*.html"
                    };
                    if (save.ShowDialog(d) == true)
                    {
                        Data.AtomicExport(save.FileName, stream=>
                        { using(var writer=new StreamWriter(stream,new UTF8Encoding(true),1024,true))writer.Write(note.Html()); },".html");
                        msg.Text = "已保存完整网页，可作为文件发送给朋友。";
                    }
                }
                catch (Exception ex)
                {
                    Warn(d, ex);
                }
            };
            refresh();
            var cancel = new System.Threading.CancellationTokenSource();
            var token = cancel.Token;
            d.Closed += (o, e) =>
            {
                cancel.Cancel();
                cancel.Dispose();
            };
            d.Loaded += async (o, e) =>
            {
                try
                {
                    if (online && ChineseTitles.Known(ChineseTitles.For(w)) == null)
                    {
                        await ChineseTitles.Get(ChineseTitles.For(w), token);
                        if (!token.IsCancellationRequested)
                            refresh();
                    }
                }
                catch (OperationCanceledException)
                {
                }
            };
            d.ShowDialog();
        }
    }
}
