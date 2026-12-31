using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using static Journal.UI;

namespace Journal
{
    // Shared by capture, manual discovery and inline discovery. A possible match
    // can only offer a choice. It never authorizes overwriting a journal entry.
    static class EntryMatch
    {
        static bool Different(string a, string b) => Data.Filled(a) && Data.Filled(b) && a != b;

        // These characters survive Pick.Norm unchanged apart from case.
        // Other spellings still take the full punctuation and alias path.
        static bool PlainTitle(string text)
        {
            if (!Data.Filled(text)) return false;
            foreach (var c in text)
                if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' ||
                    c >= '\u4e00' && c <= '\u9fff')) return false;
            return true;
        }

        internal static bool Possible(Pick incoming, Work existing)
        {
            if (incoming.Kind != existing.Kind) return false;
            var a = incoming.Item;
            var fromList = existing.Discovered;
            var source = existing.External?.Item ?? fromList?.Item;
            var kind = incoming.Kind;
            if (a != null && a.Kind != kind || source != null && source.Kind != kind ||
                Different(a?.Imdb, incoming.Imdb) || Different(source?.Imdb, fromList?.Imdb) ||
                Different(a?.Imdb ?? incoming.Imdb, source?.Imdb ?? fromList?.Imdb) ||
                Different(a?.Year ?? incoming.Year, source?.Year ?? fromList?.Year)) return false;

            // A typed title has no provider identifier. Avoid building and
            // normalizing a Pick for every unrelated manual library item.
            if (a == null && !Data.Filled(incoming.Imdb) && !Data.Filled(incoming.Url) &&
                !Data.Filled(incoming.Year) && !Data.Filled(incoming.Local))
            {
                string title = incoming.Title?.Trim();
                bool Same(string text) => string.Equals(text?.Trim(), title, StringComparison.OrdinalIgnoreCase);
                if (!Data.Filled(incoming.By))
                    return Data.Filled(title) && (Same(existing.Title) || Same(fromList?.Title) ||
                        Same(fromList?.Local) || Same(source?.Name) || Same(source?.Original) || Same(source?.ChineseName)) &&
                        !WorkTypes.ConflictingForms(kind, incoming.Form, WorkTypes.Of(existing));
                if (source == null && fromList == null && !Same(existing.Title) &&
                    PlainTitle(title) && PlainTitle(existing.Title)) return false;
            }
            var current = Pick.From(existing);
            var b = source;
            if (WorkTypes.ConflictingForms(kind, incoming.Form, WorkTypes.Of(existing)) ||
                WorkTypes.ConflictingForms(kind, WorkTypes.FromMatch(a), WorkTypes.FromMatch(b)) ||
                Catalog.ConflictingKeys(incoming.SubjectKey(), current.SubjectKey(), kind)) return false;

            if (a != null && b != null)
            {
                if (Catalog.LinkConflict(a, b) || Catalog.ConflictingKeys(a.Key, b.Key, kind)) return false;
                if (kind == "书籍")
                {
                    if (Different(a.Ol, b.Ol) || Different(a.Wikidata, b.Wikidata) ||
                        Different(a.BookWork, b.BookWork) || Different(a.NeoBook, b.NeoBook)) return false;
                    if (Catalog.SameBookEdition(a, b)) return true;
                    if (Catalog.EditionCandidate(a) && Catalog.EditionCandidate(b)) return false;
                }
            }
            if (Desk.SameChartRecord(incoming, current, false)) return true;

            // With no authority or creator to resolve a bare title, ask about an
            // exact spelling only. Never override a negative catalog comparison.
            bool Identified(Pick p) => p.MatchKeys().Any(k => k.StartsWith("k:/", StringComparison.Ordinal) &&
                !k.StartsWith("k:/local/", StringComparison.Ordinal));
            var spelling = new[] { incoming.Title, incoming.Local }.Where(Data.Filled).Select(t => t.Trim());
            if (!spelling.Intersect(new[] { current.Title, current.Local, existing.Title }
                .Where(Data.Filled).Select(t => t.Trim()), StringComparer.OrdinalIgnoreCase).Any()) return false;
            if (Identified(incoming) && Identified(current)) return false;
            if (!Data.Filled(incoming.By) || !Data.Filled(current.By)) return true;
            // A manual bilingual byline can still match a known sole creator.
            // Require an unambiguous identity on both sides, never a surname hit.
            CreatorHit Author(string by)
            {
                var credits = Catalog.Byline(by, kind).Take(2).ToList();
                return credits.Count == 1 ? Catalog.SignedCreator(kind, credits[0]) : null;
            }
            var author = Author(incoming.By);
            return author != null && !author.Ambiguous && author == Author(current.By);
        }

        internal static Work Repeat(Work current, Work entered)
        {
            var next = Experience.Again(current);
            next.Score = entered.Score;
            next.Date = entered.Date;
            Data.Check(!entered.Cinema || CinemaVisit.Eligible(next.Kind,next.Form),
                "原作类别不适用影院标签。请核对细分类，或另存为新作品。");
            next.Cinema = entered.Cinema;
            next.ReRelease = entered.ReRelease;
            next.Impression = entered.Impression;
            next.Notes = entered.Notes;
            // Keep pending file handles until JournalMedia.Commit installs the new files.
            next.Attachments = entered.Attachments;
            Data.Validate(next);
            return next;
        }

        internal static string DiscoveryKey(Pick pick)
        {
            var subject = pick.SubjectKey();
            bool known = Data.Filled(subject) || Data.Filled(pick.Imdb) || Data.Filled(pick.Item?.Isbn);
            return "discovery/" + EntryDraftStore.Hash(pick.Kind, WorkTypes.Normalize(pick.Kind, pick.Form),
                subject, pick.Imdb, pick.Item?.Isbn, known ? null : pick.Title, known ? null : pick.By, pick.Item?.Year ?? pick.Year);
        }

        internal static string EditingKey(Work work) => "edit/" + work.Id + "/" + (work.Experiences?.Count ?? 0) +
            "/" + EntryDraftStore.Hash(work.RecordedAt, work.RecordedOn);

        internal static bool Prepare(Window owner, Work fresh, out Work result, Pick identity = null)
        {
            result = fresh;
            var desk = owner as Desk ?? owner.Owner as Desk;
            if (desk == null) return true;
            var matches = desk.EntryMatches(identity ?? Pick.From(fresh));
            if (matches.Count == 0) return true;

            var dialog = EntryDialog.Sheet(owner, "核对已有作品", 555, matches.Count == 1 ? 360 : 480, 300);
            var root = new DockPanel { Margin = new Thickness(21) };
            var header = Gap(V(HeadingText("这部作品记过吗？", 23),
                Gap(T("“再记一次”会沿用原作品资料，保留历次手记和附件。不同版本或同名作品可另存。", 13, Muted), 0, 8)), 0, 0, 0, 14);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);
            var back = Btn("返回修改", () => dialog.Close());
            back.IsCancel = true;
            var actions = Gap(Desk.Wrap(back, Btn("另存为新作品", () => dialog.DialogResult = true)), 0, 12);
            DockPanel.SetDock(actions, Dock.Bottom);
            root.Children.Add(actions);
            var list = V();
            Work repeat = null;
            foreach (var match in matches)
            {
                var m = match.External?.Item;
                var line = string.Join(" · ", new[] { match.Kind, WorkTypes.Of(match), match.Creator, m?.Year, m?.Publisher, m?.Isbn }.Where(Data.Filled));
                var date = (Data.Filled(match.Date) ? "体验于 " + match.Date + " · " : "") +
                    "共" + (1 + (match.Experiences?.Count ?? 0)) + "次 · " + Experience.When(match.RecordedAt ?? match.RecordedOn) +
                    (match.Score.HasValue ? " · " + Data.ScoreText(match.Score) + "分" : "") +
                    (match.Cinema ? " · " + CinemaVisit.Label(match.Cinema,match.ReRelease) : "");
                var choice = Btn("再记一次", () => { repeat = match; dialog.DialogResult = true; }, true);
                choice.VerticalAlignment = VerticalAlignment.Center;
                list.Children.Add(Gap(Card(Ends(V(T(match.Title, 16, Ink, true), T(line, 12, Muted), T(date, 12, Muted)),
                    Gap(choice, 9)), White, 12), 0, 0, 6, 6));
            }
            root.Children.Add(Scroll(list));
            dialog.Content = root;
            if (dialog.ShowDialog() != true) return false;
            if (repeat != null) result = Repeat(repeat, fresh);
            return true;
        }
    }

    partial class Desk
    {
        internal List<Work> EntryMatches(Pick pick) => lib.Works.Where(w => EntryMatch.Possible(pick, w))
            .OrderByDescending(Experience.SortTime).ToList();

        internal void SaveForNextEntry(Work work) => SaveWork(work, false);

        internal string NoteContext(Work work)
        {
            string Key(string id, int ordinal) => "note/" + id + "/" + ordinal + "/" +
                EntryDraftStore.Hash(work.RecordedAt, work.RecordedOn);
            var current = lib.Works.FirstOrDefault(w => w.Id == work.Id);
            if (current != null)
            {
                int count = current.Experiences?.Count ?? 0;
                return (work.Experiences?.Count ?? 0) > count ? "again/" + current.Id : Key(current.Id, count);
            }
            // Experience.Edit supplies a detached Work. A draft written before
            // a re-read should follow that entry into history, not the new one.
            var entries = lib.Works.Where(w => w.Kind == work.Kind && w.Title == work.Title &&
                w.Creator == work.Creator && w.Experiences != null).SelectMany(w => w.Experiences.Select((e,i) =>
                    new { w.Id, Index = i, Value = e })).Where(x => x.Value.RecordedAt == work.RecordedAt &&
                x.Value.RecordedOn == work.RecordedOn && x.Value.Date == work.Date && x.Value.Score == work.Score &&
                x.Value.Cinema == work.Cinema && x.Value.ReRelease == work.ReRelease &&
                x.Value.Impression == work.Impression && x.Value.Notes == work.Notes).Take(2).ToList();
            if (entries.Count == 1) return Key(entries[0].Id, entries[0].Index);
            return "history/" + EntryDraftStore.Hash(work.Kind, work.Title, work.Creator, work.RecordedAt,
                work.RecordedOn, work.Date, Data.ScoreText(work.Score), work.Impression, work.Notes);
        }
    }
}
