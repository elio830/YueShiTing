using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static Journal.UI;

namespace Journal
{
    partial class Desk
    {
        // Similar labels are a cue for the reader, never evidence for merging sources.
        static HashSet<Pick> SimilarLabels(IList<Pick> items)
        {
            var first = new Dictionary<string, Pick>(StringComparer.OrdinalIgnoreCase);
            var result = new HashSet<Pick>();
            void Check(Pick item, string title)
            {
                if (!Data.Filled(title)) return;
                var key = item.Kind + "|" + title.Trim();
                if (first.TryGetValue(key, out var found))
                {
                    if (item != found) { result.Add(item); result.Add(found); }
                }
                else first[key] = item;
            }
            foreach (var item in items)
            {
                Check(item, item.Title);
                if (item.Local != item.Title) Check(item, item.Local);
            }
            return result;
        }

        static string DirectoryOrigin(Pick p, bool identify)
        {
            string Site(string name, string value) => identify && Data.Filled(value) ? name + " · " + value : name;
            var m = p.Item;
            var key = m?.Key ?? (identify ? p.SubjectKey() : null);
            if (p.ReleaseGroup is string group) return Site("MusicBrainz", group.Substring(0, 8));
            if (key == null || key.StartsWith("/local/"))
            {
                if (Data.Filled(p.Imdb ?? m?.Imdb)) return Site("IMDb", p.Imdb ?? m.Imdb);
                if (Data.Filled(m?.Wikidata)) return Site("Wikidata", m.Wikidata);
                if (m != null && Catalog.DbPage(m, m.Douban) is string db)
                    return Site(p.Kind == "书籍" ? "豆瓣读书" : "豆瓣", new Uri(db).Segments.Last().TrimEnd('/'));
                if (Data.Filled(m?.Bgm)) return Site("Bangumi", m.Bgm);
                if (Catalog.RecordingUrl(m) != null) return Site("MusicBrainz 录音", m.Recording.Substring(0, 8));
                if (Catalog.RymPage(m?.Rym) is string rym) return Site("RYM", rym.TrimEnd('/').Split('/').Last());
                if (Data.Filled(m?.Isbn)) return Site("ISBN", m.Isbn);
                return key == null ? null : "本地目录";
            }
            var id = key.Substring(key.LastIndexOf('/') + 1);
            if (key.StartsWith("/wd/")) return Site("Wikidata", id);
            if (key.StartsWith("/ol/")) return Site("Open Library 原作", id);
            if (key.StartsWith("/edition/")) return Site("Open Library 版次", id);
            if (key.StartsWith("/apple/") || key.StartsWith("/song/")) return Site("Apple Music", id);
            if (key.StartsWith("/ebook/")) return Site("Apple Books", id);
            if (key.StartsWith("/bgm/")) return Site("Bangumi", id);
            if (key.StartsWith("/imdb/")) return Site("IMDb", id);
            if (key.StartsWith("/douban/")) return Site(p.Kind == "书籍" ? "豆瓣读书" : "豆瓣", id);
            if (key.StartsWith("/isbn/")) return Site("ISBN", id);
            if (key.StartsWith("/rym/")) return Site("RYM", key.TrimEnd('/').Split('/').Last());
            if (key.StartsWith("/recording/")) return Site("MusicBrainz 录音", id.Substring(0, 8));
            return Catalog.NeoKey(key, p.Kind) ? Site("NeoDB", id) : null;
        }

        static FrameworkElement CandidateHeading(TextBlock title, Pick p, string form, bool similar, string detail)
        {
            var tag = string.Join(" · ", new[] { p.Year, form }.Where(Data.Filled));
            if (!Data.Filled(tag)) return title;
            var text = T(tag, 12, Accent(p.Kind), true);
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            text.TextWrapping = TextWrapping.NoWrap;
            var badge = new Border { Background = B(Tint(p.Kind)), CornerRadius = new CornerRadius(5),
                VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(7, 3, 7, 3), Child = text, MaxWidth = 145 };
            var tooltip = (similar ? "有同名条目，请核对版本。\n" : "") + tag + "\n" + detail;
            if (p.ReleaseGroup is string id) tooltip += "\nMusicBrainz 发行组 " + id;
            badge.ToolTip = tooltip;
            title.ToolTip = tooltip;
            var heading = Columns("Auto", "*");
            At(heading, Gap(badge, 0, 0, 9), 0);
            At(heading, title, 1);
            return heading;
        }
    }
}
