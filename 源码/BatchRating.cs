using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using static Journal.UI;

namespace Journal
{
    partial class Desk
    {
        sealed class BatchRow
        {
            public Pick Pick;
            public string Rank, Search, Score = "";
            public Work Existing;
            public bool Selected, Cinema, ReRelease;
            public byte[] Cover;
            public bool CoverChecked;
            public decimal? ReadScore()
            {
                var value = Data.Filled(Score) ? (decimal?)Data.Number(Score, "《" + Pick.Display + "》的评分") : null;
                Data.Check(Data.OwnScore(value), "《" + Pick.Display + "》的评分须在 0.0–10.0 之间，最多一位小数。");
                return value;
            }
        }

        // Use the same identifiers and edition matching as the discovery and wishlist views.
        sealed class RecordedWorks
        {
            readonly Dictionary<string, List<KeyValuePair<Pick, Work>>> byKey =
                new Dictionary<string, List<KeyValuePair<Pick, Work>>>();

            public RecordedWorks(IEnumerable<Work> works)
            {
                foreach (var w in works) Add(w);
            }

            public void Add(Work work)
            {
                var pick = Pick.From(work);
                foreach (var key in pick.MatchKeys().Distinct())
                {
                    if (!byKey.TryGetValue(key, out var entries))
                        byKey[key] = entries = new List<KeyValuePair<Pick, Work>>();
                    entries.Add(new KeyValuePair<Pick, Work>(pick, work));
                }
            }

            internal List<Work> SameTitles(Pick pick)
            {
                var rows=new List<Work>();
                var seen=new HashSet<string>();
                foreach(var key in pick.MatchKeys())
                    if(key.Length>2 && key.StartsWith("t:",StringComparison.Ordinal) && byKey.TryGetValue(key,out var entries))
                        foreach(var other in entries)
                            if(other.Key.Kind==pick.Kind && !WorkTypes.ConflictingForms(pick.Kind,pick.Form,other.Key.Form) &&
                                seen.Add(other.Value.Id))rows.Add(other.Value);
                return rows.OrderByDescending(Experience.SortTime).ToList();
            }

            public Work Find(Pick pick)
            {
                foreach (var key in pick.MatchKeys())
                    if (byKey.TryGetValue(key, out var entries))
                        foreach (var entry in entries)
                            if (SameChartRecord(pick, entry.Key, entry.Value.External?.ReferenceEdition == true)) return entry.Value;
                return null;
            }
        }

        internal static bool SameChartRecord(Pick incoming, Pick current, bool referenceEdition)
        {
            if (!incoming.Same(current)) return false;
            if (incoming.Kind != "书籍" || referenceEdition) return true;
            var a = Catalog.ChartSeed(incoming);
            var b = Catalog.ChartSeed(current);
            bool Edition(MatchItem m) => Data.Filled(m.Douban) || Data.Filled(m.Isbn) ||
                Catalog.NeoKey(m.Key, "书籍") || m.Key.StartsWith("/ebook/") || m.Key.StartsWith("/edition/");
            return !Edition(a) || !Edition(b) || Catalog.ChartLink(a, b);
        }

        // Only for a newly discovered book. Never rename an existing journal
        // entry, promote a reference translation, or replace a Chinese title.
        static string NewBookTitle(Pick pick,MatchItem edition,string current)
        {
            if(ChineseTitles.Chinese(current))return current;
            if(Catalog.EditionCandidate(edition))
            {
                if(ChineseTitles.Chinese(edition.Name) && !(pick.ReferenceTitle && pick.Local==edition.Name))
                    return edition.Name;
                var published=Catalog.BookTitle(Pick.From(edition));
                if(Data.Filled(published))return published;
            }
            return ChineseTitles.PublicTitle(pick) ? Catalog.BookTitle(pick) ?? current : current;
        }

        static Work NewChartWork(Pick pick, Snapshot snapshot, string recordedAt = null)
        {
            snapshot = snapshot ?? EmbeddedChartSnapshot(pick);
            var source = Data.Copy(pick);
            if (snapshot != null) source.Item = snapshot.Item;
            var title=pick.Kind != "音乐" && (!ChineseTitles.Chinese(pick.Local) || pick.ReferenceTitle) ? pick.Title : pick.Display;
            if(pick.Kind=="书籍")
            {
                var published=NewBookTitle(pick,snapshot?.ReferenceEdition==true ? null : snapshot?.Item,title);
                if(published!=title)
                {
                    title=source.Local=published;
                    source.PublishedLocalTitle=true;
                    source.ReferenceTitle=false;
                }
            }
            return new Work
            {
                Kind = pick.Kind, Creator = pick.By, Form = pick.Form, Date = "", RecordedAt = recordedAt ?? Experience.Now,
                Title = title,
                External = snapshot, Discovered = source
            };
        }

        static Snapshot EmbeddedChartSnapshot(Pick pick, MatchItem item = null)
        {
            item = item ?? Catalog.ChartSeed(pick);
            if (item == null) return null;
            var snap = new Snapshot { Item = Data.Copy(item), Date = Data.Today };
            Catalog.AddChartScores(snap);
            Catalog.AddRymArchive(snap);
            if (pick.Initial != null) Catalog.MergeScore(snap, Data.Copy(pick.Initial));
            return snap;
        }

        Snapshot BatchSnapshot(Pick pick)
        {
            if (previewSnapshots.TryGetValue(PickKey(pick), out var viewed)) return Data.Copy(viewed);
            matched.TryGetValue(PickKey(pick), out var known);
            if (known != null && !pick.Same(Pick.From(known))) known = null;
            var seed = Catalog.ChartSeed(pick);
            var snapshot = EmbeddedChartSnapshot(pick, known != null && Catalog.ChartLink(seed, known) ? known : seed);
            if (snapshot.Item.Key == seed.Key && directoryCovers.TryGetValue(PickKey(pick), out var cover)) snapshot.Thumbnail=cover;
            return snapshot;
        }

        string SaveBatch(Selection set, List<(BatchRow Row, decimal? Score)> selected, string date)
        {
            var next = lib.Next();
            var recorded = new RecordedWorks(next.Works);
            var recordedAt = Experience.Now;
            int added = 0, updated = 0, queued = 0;
            foreach (var entry in selected)
            {
                var pick = entry.Row.Pick;
                var value = entry.Score;
                var existing = recorded.Find(pick);
                if (existing == null)
                {
                    var work = NewChartWork(pick, BatchSnapshot(pick), recordedAt);
                    work.Score = value;
                    work.Date = date;
                    work.Cinema = entry.Row.Cinema;
                    work.ReRelease = entry.Row.ReRelease;
                    if (Data.Link(set.Url))
                        work.ChartOrigin = new Reference { Site = set.Site ?? set.Name, Label = set.Name + " · " + entry.Row.Rank, Url = set.Url };
                    work.ChartLookupQueued = online && NeedsChartLookup(work);
                    if (work.ChartLookupQueued) queued++;
                    if (entry.Row.Cover != null)
                    {
                        work.External = Data.Copy(work.External);
                        work.External.Thumbnail = entry.Row.Cover;
                    }
                    next.Works.Add(work);
                    recorded.Add(work);
                    added++;
                }
                else if (value.HasValue || online && NeedsChartLookup(existing))
                {
                    var index = next.Works.FindIndex(w => w.Id == existing.Id);
                    var live = next.Works[index];
                    var revised = Data.Copy(live);
                    revised.External = live.External;
                    if (value.HasValue && !live.Score.HasValue)
                    {
                        revised.Score = value;
                        updated++;
                    }
                    if (online && NeedsChartLookup(revised) && !revised.ChartLookupQueued)
                    {
                        revised.ChartLookupQueued = true;
                        queued++;
                    }
                    next.Works[index] = revised;
                }
            }
            var saved = Shelves.Index(selected.Select(entry => entry.Row.Pick));
            int promoted = next.RemoveWishes(p => p.MatchKeys().Any(key => saved[key].Any(x=>SameChartRecord(p,x,false))));
            if (added + updated + promoted + queued > 0) SaveLibrary(next);
            string receipt = added + updated == 0
                ? (promoted > 0 ? "所选作品已在库中，已更新待体验清单" : "所选作品已在库中")
                : "已保存 · 新增 " + added + " 部作品" + (updated > 0 ? "，补评 " + updated + " 部" : "");
            return queued == 0 ? receipt : receipt + " · " + queued + " 部待补公开资料";
        }

        string BatchRate(Selection set)
        {
            var recorded = new RecordedWorks(lib.Works);
            var rows = set.Rows.Select(r => new BatchRow
            {
                Pick = r.Value, Rank = Shelves.Position(r.Key), Existing = recorded.Find(r.Value),
                Search = string.Join("\n", new[] { r.Value.Title, r.Value.Local, r.Value.By, r.Value.Display }
                    .Where(Data.Filled).Select(Catalog.SearchKey))
            }).ToList();

            var dialog = new Window
            {
                Title = "批量收藏打分 · " + set.Name, Owner = this, Style = Style, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = Math.Min(800, SystemParameters.WorkArea.Width), Height = Math.Min(720, SystemParameters.WorkArea.Height),
                MinWidth = 520, MinHeight = 400
            };
            var panel = new DockPanel();
            dialog.Content = new Border { Padding = new Thickness(18, 14, 18, 12), Background = B(Paper), Child = panel };
            var instructions = online ? "勾选作品或直接打分。保存后会在后台补查封面、评分和评论。" : "勾选作品或直接打分。评论可以以后再写。";
            DockTop(panel, Gap(Card(V(T(set.Name, 21, Ink, true), Gap(T(instructions, 13, Muted), 0, 4)), Tint(set.Kind), 13, null), 0, 0, 0, 7));
            var search = Name(Box(), "筛选批量记录作品");
            search.Width = 195;
            var chosen = new CheckBox { Content = "只看已选", VerticalAlignment = VerticalAlignment.Center };
            var date = Name(Box(), "批量体验时间（可留空）");
            date.Width = 160;
            DockTop(panel, Wrap(T("作品名或创作者", 13), search, chosen));
            DockTop(panel, Gap(Wrap(T("新增记录的体验时间（可留空）", 13), date, EntryDate.Shortcuts(date)), 0, 4));
            var cinemaHint = T("填完整日期可将所选影院场次计入年度影院总结", 12, Muted);
            cinemaHint.Visibility = Visibility.Collapsed;
            DockTop(panel,cinemaHint);
            void CheckDate() => cinemaHint.Visibility = !TrailDate.Experienced(date.Text.Trim()).Exact &&
                rows.Any(r=>r.Selected && r.Cinema) ? Visibility.Visible : Visibility.Collapsed;
            date.TextChanged += (s,e) => CheckDate();
            var selectPage = Small("勾选本页", null);
            selectPage.HorizontalAlignment = HorizontalAlignment.Left;
            var prev = Small("上一页", null);
            var next = Small("下一页", null);
            var counter = T("", 12, Muted);
            DockTop(panel, Gap(Ends(selectPage, Wrap(counter, prev, next)), 0, 5, 0, 5));
            var hint = T("", 13, Rust);
            hint.Visibility = Visibility.Collapsed;
            var count = T("", 14, Ink, true);
            var cancel = Small("取消", () => dialog.Close());
            cancel.IsCancel = true;
            var save = Btn("保存到作品库", null, true);
            var footer = Gap(Card(V(hint, Ends(count, Wrap(cancel, save))), "#EBF1E9", 9, null), 0, 8);
            DockPanel.SetDock(footer, Dock.Bottom);
            panel.Children.Add(footer);
            var body = V();
            var scroll = Scroll(body);
            panel.Children.Add(scroll);

            const int pageSize = 20;
            int pageNumber = 0;
            var visible = new List<BatchRow>();
            var fields = new Dictionary<BatchRow, TextBox>();
            string receipt = null;
            CancellationTokenSource pageCovers = null;
            dialog.Closed += (o, e) => { pageCovers?.Cancel(); pageCovers?.Dispose(); };
            async void FillCover(BatchRow row, Image image, TextBlock placeholder, CancellationToken token)
            {
                try
                {
                    var bytes = row.Cover ?? row.Existing?.External?.Thumbnail;
                    var picture = Pictures.Safe(bytes);
                    if (picture == null && online && !row.CoverChecked)
                    {
                        bytes = await FetchCover(row.Pick, BatchSnapshot(row.Pick).Item, token);
                        if (!token.IsCancellationRequested) row.CoverChecked = true;
                        picture = Pictures.Safe(bytes);
                    }
                    if (picture == null || token.IsCancellationRequested) return;
                    row.Cover = bytes;
                    image.Source = picture;
                    placeholder.Visibility = Visibility.Collapsed;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception) { /* Keep the placeholder for an unavailable cover. */ }
            }
            void UpdateCount()
            {
                CheckDate();
                var n = rows.Count(r => r.Selected);
                count.Text = "已选 " + n + "   ·   已填分 " + rows.Count(r => r.Selected && Data.Filled(r.Score));
                save.IsEnabled = n > 0;
                selectPage.IsEnabled = visible.Any(row => row.Existing?.Score == null && !row.Selected);
                hint.Text = "";
                hint.Visibility = Visibility.Collapsed;
            }
            void Draw()
            {
                var query = new SearchText(search.Text);
                var filtered = rows.Where(r => (chosen.IsChecked != true || r.Selected) &&
                    (query.Key.Length==0 || Catalog.PickSearchRank(query,r.Pick)>0 || query.Matches(r.Pick.By,r.Pick.Year,r.Rank))).ToList();
                var pages = Math.Max(1, (filtered.Count + pageSize - 1) / pageSize);
                pageNumber = Math.Max(0, Math.Min(pageNumber, pages - 1));
                visible = filtered.Skip(pageNumber * pageSize).Take(pageSize).ToList();
                prev.IsEnabled = pageNumber > 0;
                next.IsEnabled = pageNumber + 1 < pages;
                counter.Text = (pageNumber + 1) + " / " + pages + " 页";
                pageCovers?.Cancel();
                pageCovers?.Dispose();
                pageCovers = CancellationTokenSource.CreateLinkedTokenSource(coverStop.Token);
                var coverToken = pageCovers.Token;
                body.Children.Clear();
                fields.Clear();
                foreach (var r in visible)
                {
                    bool locked = r.Existing?.Score != null;
                    var check = Name(new CheckBox { Content = r.Pick.Display, IsChecked = r.Selected,
                        IsEnabled = !locked, VerticalAlignment = VerticalAlignment.Center }, "选择 " + r.Pick.Display);
                    var meta = string.Join(" · ", new[] { r.Rank, r.Pick.Year, r.Pick.By }.Where(Data.Filled));
                    var image = new Image { Stretch = Stretch.Uniform };
                    var fallback = T(r.Pick.Kind, 10, Muted);
                    fallback.HorizontalAlignment = HorizontalAlignment.Center;
                    fallback.VerticalAlignment = VerticalAlignment.Center;
                    var artwork = new Grid { Width = r.Pick.Kind == "音乐" ? 56 : 44, Height = 56, Background = B(Line), ClipToBounds = true };
                    artwork.Children.Add(image);
                    artwork.Children.Add(fallback);
                    var artButton = Name(Small("查看封面", () => Pictures.ShowCover(dialog, r.Pick,
                        r.Existing?.External?.Item ?? BatchSnapshot(r.Pick).Item, r.Cover ?? r.Existing?.External?.Thumbnail, online)), "查看《"+r.Pick.Display+"》的封面");
                    artButton.ToolTip="查看完整封面";
                    artButton.Padding=new Thickness(0);
                    artButton.Content=artwork;
                    var label = H(artButton, Gap(V(check, Gap(T(meta, 12, Muted), 20, 2)), 8));
                    FillCover(r, image, fallback, coverToken);
                    var score = Name(Box(locked ? Data.ScoreText(r.Existing.Score) : r.Score), "评分 " + r.Pick.Display);
                    score.Width = 62;
                    score.IsReadOnly = locked;
                    fields.Add(r, score);
                    var scoreLabel = r.Existing == null ? "我的评分" : locked ? "已入库" : "补评分";
                    var inputs = V(H(T(scoreLabel, 12, Muted), Gap(score, 6)));
                    // A list can contain both home and cinema viewings. Apply the
                    // tags only to the chosen row, never to a score-only update.
                    CinemaPicker screening = null;
                    if(r.Existing==null && CinemaVisit.Eligible(r.Pick.Kind,r.Pick.Form))
                    {
                        screening = new CinemaPicker(null);
                        screening.UpdateKind(r.Pick.Kind,r.Pick.Form);
                        screening.Set(r.Cinema,r.ReRelease);
                        inputs.Children.Add(screening);
                    }
                    var tile = Card(Ends(label, inputs), White, 8);
                    void PaintRow()
                    {
                        tile.Background = B(r.Selected ? "#E5F1E6" : locked ? "#F0F0EA" : White);
                        tile.BorderBrush = B(r.Selected ? "#669375" : Line);
                    }
                    PaintRow();
                    body.Children.Add(Gap(tile, 0, 0, 4, 5));
                    if(screening!=null)
                        screening.Changed += () =>
                        {
                            r.Cinema = screening.Cinema;
                            r.ReRelease = screening.ReRelease;
                            if(r.Cinema) { check.IsChecked = true; r.Selected = true; }
                            PaintRow();
                            UpdateCount();
                        };
                    check.Click += (o, e) =>
                    {
                        r.Selected = check.IsChecked == true;
                        if(!r.Selected && screening!=null)
                        {
                            screening.Set(false,false);
                            r.Cinema = r.ReRelease = false;
                        }
                        if (chosen.IsChecked == true && !r.Selected) Draw();
                        else { PaintRow(); UpdateCount(); }
                    };
                    score.TextChanged += (o, e) =>
                    {
                        r.Score = score.Text;
                        if (Data.Filled(r.Score)) { check.IsChecked = true; r.Selected = true; }
                        PaintRow();
                        UpdateCount();
                    };
                }
                if (visible.Count == 0) body.Children.Add(Gap(T("没有符合条件的作品。", 14, Muted), 4, 10));
                UpdateCount();
            }
            void Go(int page) { pageNumber = page; scroll.ScrollToTop(); Draw(); }
            prev.Click += (o, e) => Go(pageNumber - 1);
            next.Click += (o, e) => Go(pageNumber + 1);
            search.TextChanged += (o, e) => Go(0);
            chosen.Click += (o, e) => Go(0);
            selectPage.Click += (o, e) =>
            {
                foreach (var r in visible.Where(r => r.Existing?.Score == null)) r.Selected = true;
                Draw();
            };
            save.Click += (o, e) =>
            {
                var selected = rows.Where(r => r.Selected).ToList();
                var scores = new List<(BatchRow Row, decimal? Score)>();
                foreach (var row in selected)
                {
                    try { scores.Add((row, row.ReadScore())); }
                    catch (System.IO.InvalidDataException ex)
                    {
                        chosen.IsChecked = true;
                        search.Clear();
                        Go(selected.IndexOf(row) / pageSize);
                        var box = fields[row];
                        box.Focus();
                        box.SelectAll();
                        box.BringIntoView();
                        hint.Text = ex.Message;
                        hint.Visibility = Visibility.Visible;
                        return;
                    }
                }
                try
                {
                    var day = date.Text.Trim();
                    Data.Check(Experience.ValidTime(day), "体验时间请填写不超过100字的单行文字，或留空。");
                    receipt = SaveBatch(set, scores, day);
                    dialog.DialogResult = true;
                }
                catch (Exception ex) { hint.Text = ex.Message; hint.Visibility = Visibility.Visible; }
            };
            Draw();
            return dialog.ShowDialog() == true ? receipt : null;
        }
    }
}
