using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using static Journal.UI;

namespace Journal
{
    internal sealed partial class TasteWindow
    {
        static string Join(params string[] parts) => string.Join("   ·   ", parts.Where(Data.Filled));
        FrameworkElement DirectoryRow(ProfileWork item)
        {
            var p = item.Pick;
            var title = LineOf(item.Title, 15, Ink, true);
            title.TextWrapping = TextWrapping.Wrap;
            title.MaxHeight = 44;
            var head = V(title, Gap(LineOf(Join(p.Year, WorkTypes.Normalize(p.Kind, p.Form) ?? p.Kind, p.By), 12, Muted), 0, 2));
            var row = Columns("28", "*", "Auto");
            At(row, Icon(p.Kind, Accent(p.Kind), 17), 0);
            At(row, head, 1);
            var go = T("查看资料  ›", 12, GreenText, true);
            At(row, Gap(go, 9), 2);
            var button = Flat("查看资料 · " + item.Title, row, () => { Candidate = p; window.Close(); });
            button.ToolTip = person.LocalOnly ? "查看本地作品资料" : "查看作品资料，依据你的联网设置补查版本和评分。";
            return button;
        }

        void Creator(TasteData profile, ProfileWork[] others)
        {
            var (primary, alternate) = Desk.CreatorNamesForDisplay(person);
            var stats = profile.CanLink ? Join($"已体验{profile.Records.Length}部", $"已评分{profile.Rated}部", $"高分{profile.High}部") :
                person.ByReference ? "按编号查看目录，未凭姓名推断个人记录。" :
                person.Ambiguous ? "有多位同名创作者，未按姓名合并个人记录。" :
                "身份尚未核对，未按姓名合并个人记录。";
            body.Children.Add(Hero(Join(person.Kind, alternate), primary, stats, person.Kind));
            var byline = V();
            void Add(string title, params string[] values)
            {
                if (values == null) return;
                string text = string.Join("、", values.Where(Data.Filled).Distinct(StringComparer.OrdinalIgnoreCase));
                if (!Data.Filled(text)) return;
                var line = Columns("102", "*");
                At(line, T(title, 12, Muted, true), 0);
                At(line, T(Data.DisplayText(text), 13), 1);
                byline.Children.Add(Gap(line, 0, 5));
            }
            Add(person.LocalOnly ? "本地署名" : "目录姓名", person.Name);
            Add("原文或外文署名", person.Original);
            Add("检索别名", person.Aliases);
            Add("库中署名", profile.Spellings);
            if (!person.LocalOnly)
            {
                Add("Wikidata", person.WikidataId, person.Id?.StartsWith("Q", StringComparison.Ordinal) == true ? person.Id : null);
                var mb = person.MusicBrainzId ?? person.Id;
                if (mb?.StartsWith("MB", StringComparison.Ordinal) == true && Guid.TryParseExact(mb.Substring(2), "N", out var id))
                    Add("MusicBrainz", id.ToString("D"));
                if (person.OpenLibraryIds?.Length > 0) Add("Open Library", person.OpenLibraryIds);
                else if (person.Id?.StartsWith("OL", StringComparison.Ordinal) == true) Add("Open Library", person.Id);
            }
            byline.Children.Add(Gap(T("别名用于检索。同名者请结合姓名、资料标识和作品核对，原手记中的署名保持不变。", 12, Muted), 0, 8));
            var names = new Expander { Header = "核对姓名、别名与署名", Content = byline, IsExpanded = view.ShowNames };
            names.Expanded += (o, e) => view.ShowNames = true;
            names.Collapsed += (o, e) => view.ShowNames = false;
            body.Children.Add(Gap(names, 0, 0, 0, 12));
            string help = !person.LocalOnly ? Rule : (PersonalCredits.Unconfirmed(person.Kind, person.Name) ?
                PersonalCredits.Note : "按同类署名归集，请核对同名者。") + Rule;
            var mine = Pages("我的记录", profile.Records, EntryRow,
                profile.CanLink ? "作品库中还没有匹配的记录。" : "请返回作品列表核对条目，或选择其他同名候选。",
                view.RecordsPage, p => view.RecordsPage = p, T(help, 12, Muted));
            var other = Pages("还没入库的作品", others, DirectoryRow, "当前目录里没有找到更多未记录的条目。",
                view.DirectoryPage, p => view.DirectoryPage = p,
                T($"从已加载的目录中选取至多{ProfileWork.Limit}条，跳过已识别的记录和待体验。", 12, Muted));
            body.Children.Add(FootprintPage.PairAt(mine, other, 722));
        }
    }
}
