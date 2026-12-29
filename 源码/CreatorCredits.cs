using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Journal
{
    // One explicit contributor. Keep the written form for the journal and the
    // display name for grouping. Search terms alone cannot certify a person.
    internal sealed class CreatorCredit
    {
        internal readonly string Written, Heading;
        internal readonly string[] Forms, Keys;
        internal readonly CreatorHit Person;

        internal CreatorCredit(string written, string heading, string[] forms, CreatorHit person)
        {
            Written = written;
            Heading = heading;
            Forms = forms;
            Keys = forms.Select(Catalog.PersonKey).Where(Data.Filled).Distinct().ToArray();
            Person = person;
        }
    }

    static partial class Catalog
    {
        internal static string WrittenCredit(Work w) => Data.Filled(w.Creator) ? w.Creator.Trim() :
            First(w.Discovered?.By, w.Discovered?.Item?.Who, w.External?.Item?.Who).Trim();

        // Use the same credit boundaries for discovery and statistics. Keep surname-first
        // spellings, AC/DC and bands joined with an ampersand intact.
        static readonly char[] creditSeparators="、;；,，/／｜|\r\n".ToCharArray();
        static readonly Regex creditBreak=new Regex(@"[、;；\r\n]|(?<=\s)[/／|｜](?=\s)|(?<=[\u3400-\u9fff])[,，/／](?=\s*[\u3400-\u9fff])");
        internal static string[] CreditNames(string raw)
        {
            if(!Data.Filled(raw))return Array.Empty<string>();
            if(raw.IndexOfAny(creditSeparators)<0)return new[]{raw.Trim()};
            return creditBreak.Split(raw).Select(p=>p.Trim()).Where(Data.Filled).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        // A chart credit is evidence of a spelling, not an external identifier. Split explicit
        // co-credits only. Keep band names such as AC/DC and Simon & Garfunkel intact.
        internal static IEnumerable<string[]> Signatures(string raw)
        {
            foreach(var part in CreditNames(raw))
            {
                var name = UnlabelledName(part);
                if (name.Length > 0 && name.Length <= 160) yield return NameForms(name);
            }
        }

        static string[] NameForms(string name)
        {
            if (name[0] < '\u3040' && name.IndexOf('(') < 0 && name.IndexOf('（') < 0) return new[] { name };
            const string east=@"[\u3040-\u30ff\u3400-\u9fff\uac00-\ud7af·・ ]{2,50}?";
            const string west=@"[A-Za-zÀ-ž][A-Za-zÀ-ž .'\-’]{2,80}";
            var pair=Regex.Match(name,@"^("+east+@")(?:\s+|\s*[(（])("+west+@")[)）]?$");
            if(pair.Success)return new[]{pair.Groups[1].Value.Trim(),pair.Groups[2].Value.Trim(),name};
            var reverse=Regex.Match(name,@"^("+west+@")\s*[(（]("+east+@")[)）]$");
            return reverse.Success?new[]{reverse.Groups[2].Value.Trim(),reverse.Groups[1].Value.Trim(),name}:new[]{name};
        }

        // The catalog has one preferred spelling per identity, independent of which
        // language happened to be recorded first or how often it occurs in a period.
        internal static string CreatorLabel(CreatorHit h)
        {
            if (h.ByTitle || h.Ambiguous || h.LocalOnly) return h.Name;
            var local = KnownCreatorId(h.Id, h.Kind) ?? KnownCreatorId(h.MusicBrainzId, h.Kind) ??
                KnownCreatorId(h.WikidataId, h.Kind);
            if (local == null) return h.Name;
            return PreferredCredit(local);
        }

        static string PreferredCredit(CreatorHit h)
        {
            return h.EnglishCredit && Data.Filled(h.Original) ? h.Original : h.Name;
        }

        // A search hint alone is not an identity. Accept only a unique credit
        // in this role, including the explicitly reviewed spellings in column 10.
        static CreatorHit FullCredit(string plain, string kind)
        {
            var h = KnownCreator(plain, kind);
            if (h == null || !Data.Filled(h.Name) || h.Name.Length < 2) return null;
            bool Same(string value) => string.Equals(plain, value, StringComparison.OrdinalIgnoreCase);
            if (Same(h.Name) || Same(h.Original)) return h;
            string key = PersonKey(plain);
            if (key.Length < 2) return null;
            if (key == PersonKey(h.Name) || key == PersonKey(h.Original)) return h;
            // Also covers selected short publishing credits, never arbitrary surname matches.
            if (h.FullNameAliases?.Any(alias => PersonKey(alias) == key) == true) return h;
            if (h.Aliases == null || !h.Aliases.Any(Same)) return null;
            if (plain.IndexOf('·') > 0 || plain.IndexOf(' ') > 0 && plain.Length >= 6 ||
                plain.Any(c => c >= '\u3040' && c <= '\u30ff' || c >= '\uac00' && c <= '\ud7af')) return h;
            if (kind == "音乐" && (h.Name == plain + "乐队" || h.Name == plain + "乐团" ||
                plain == h.Name + "乐队" || plain == h.Name + "乐团" ||
                string.Equals("The " + plain, h.Original, StringComparison.OrdinalIgnoreCase))) return h;
            return null;
        }

        // Only a book byline uses & as a separator. Never split names of
        // bands or recognized collective credits based on an ampersand.
        static readonly Regex bookPartners = new Regex(@"(?<=[\s\u3400-\u9fff])[&＆]|[&＆](?=[\s\u3400-\u9fff])|[,，/／]\s*(?=[\[\(（［【〔])");
        static readonly Regex otherRole = new Regex(@"(?:[译譯编編绘繪]|插画|插畫|校注|校訂|校订|改编|改編)(?:者|注|校|著|图|圖|制|者等)?\s*[)）】\]]?\z");
        static readonly Regex writerMark = new Regex(@"(?<![编編译譯])(?:[（(]\s*)?(?:原著|著者|合著|著|原作|(?<=\s)[文撰])(?:\s*[)）])?(?=$|\s|[【〔\[［(（])");
        static readonly Regex rolePrefix = new Regex(@"^(?:作者|著者|原著|著|原作)\s*[:：]\s*");

        static IEnumerable<string> Contributors(string raw, string kind)
        {
            foreach (string part in CreditNames(raw))
            {
                if (kind == "书籍" && bookPartners.IsMatch(part) && KnownCreator(part,kind) == null)
                {
                    foreach (var writer in bookPartners.Split(part))
                        if (Data.Filled(writer)) yield return writer.Trim();
                }
                else yield return part;
            }
        }

        // Distinguish an author's mark from a second person's job. Do not
        // turn a translator or illustrator into a writer or strip a name
        // ending in a character that can also denote a role.
        static string BookWriter(string written, string name)
        {
            if (written.Length > name.Length &&
                Regex.IsMatch(written.Substring(0, written.Length - name.Length), "[译譯编編绘繪]")) return null;
            if (Regex.IsMatch(name, @"^(?:译者?|譯者?|编者?|編者?|绘者?|繪者?|插画|插畫)\s*[:：]")) return null;
            name = UnlabelledName(rolePrefix.Replace(name, ""));
            if (name.Length == 0) return null;
            var mark = writerMark.Match(name);
            if (mark.Index > 0)
            {
                var author = name.Substring(0, mark.Index).Trim();
                var rest = name.Substring(mark.Index + mark.Length).Trim();
                if (author.Length > 0 && rest.Length > 0 && (otherRole.IsMatch(rest) ||
                    Regex.IsMatch(rest, @"^(?:译者?|譯者?|绘者?|繪者?|编者?|編者?|插画|插畫)\s*[:：]"))) return author;
                if (rest.Length == 0 && author.Length > 1 && ResolveCredit(NameForms(author), "书籍") != null) return author;
            }
            var other = otherRole.Match(name);
            if (other.Index > 0 && (char.IsWhiteSpace(name[other.Index - 1]) ||
                "（(【[等".Contains(name[other.Index - 1]) || FullCredit(name.Substring(0, other.Index), "书籍") != null))
                return null;
            return name;
        }

        // Some bilingual charts put the family name last (Kar Wai Wong) while
        // the signed directory puts it first (Wong Kar-wai). Require the observed
        // spelling in a single unambiguous bilingual chart credit. The Latin form
        // alone remains a suggestion, not a new alias or a person ID.
        static string PublishedDirectorSpelling(CreatorHit h)
        {
            if(h?.Kind!="影视" || h.LocalOnly || !Data.Filled(h.Original) ||
                !Is(h.Name,@"^[\u3400-\u9fff]{2,6}$"))return null;
            var parts=h.Original.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            if(parts.Length!=2 || !filmCreditAliases.Value.TryGetValue(PersonKey(h.Name),out var chart))return null;
            var reversed=PersonKey(parts[1]+parts[0]);
            return chart.Contains(reversed)?reversed:null;
        }

        static CreatorHit ResolveCredit(string[] forms, string kind)
        {
            var hit = FullCredit(forms[forms.Length - 1], kind);
            if (hit == null && forms.Length == 3)
            {
                // Neither half of a conflicting bilingual credit may win.
                var east = FullCredit(forms[0], kind);
                if (east != null && east == FullCredit(forms[1], kind)) hit = east;
                else if (east != null && kind=="影视" && PersonKey(east.Name)==PersonKey(forms[0]))
                {
                    var west=PersonKey(forms[1]);
                    if(PublishedDirectorSpelling(east)==west &&
                        !creatorAliases.Value[west].Any(h=>h.Kind==kind && h!=east))hit=east;
                }
            }
            if (hit == null) return null;
            var label = PreferredCredit(hit);
            if (KnownCreator(label, kind) == hit) return hit;
            // A group may use its own name even when members share that alias.
            string key = PersonKey(label);
            return UniqueCreator(creatorAliases.Value[key].Where(x => x.Kind == kind &&
                PersonKey(x.Name) == key)) == hit ? hit : null;
        }

        internal static IEnumerable<CreatorCredit> Byline(string raw, string kind)
        {
            foreach (var written in Contributors(raw, kind))
            {
                if (written.Length > 160 || written == WorkTypes.Unknown ||
                    Data.DisplayText(written) != written || written.Any(char.IsControl))
                {
                    yield return new CreatorCredit(written, written, Array.Empty<string>(), null);
                    continue;
                }
                var name = UnlabelledName(written);
                if (kind == "书籍") name = BookWriter(written, name);
                if (!Data.Filled(name)) continue;
                var forms = NameForms(name);
                var known = ResolveCredit(forms, kind);
                var label = known != null ? PreferredCredit(known) : kind == "书籍" ? name : written;
                yield return new CreatorCredit(written, label, forms, known);
            }
        }

        internal static string CreditHeading(string raw, string kind)
        {
            var people = Byline(raw, kind).ToArray();
            if (people.Length == 0) return raw;
            return string.Join("、", people.Select(c => c.Heading).Distinct(StringComparer.OrdinalIgnoreCase));
        }

        internal static string LookupCredit(string value)
        {
            if (Data.DisplayText(value) != value) return null;
            string name = UnlabelledName(value);
            if (name.Length == 0 || name.Length > 160 || name == WorkTypes.Unknown ||
                name.Any(char.IsControl) || SearchKey(name).Length == 0 || ReferenceInput(name) ||
                name.IndexOf("://", StringComparison.Ordinal) >= 0) return null;
            return name;
        }
    }
}
