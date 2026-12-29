using System;
using System.Collections.Generic;
using System.Linq;

namespace Journal
{
    // A romanization can retrieve a short East Asian author name without proving
    // who wrote a particular book. Never cache a positive decision by name alone.
    internal static class PersonalCredits
    {
        internal static bool NeedsBook(CreatorCredit credit) => credit.Person?.Kind == "书籍" &&
            Catalog.SignedCreator("书籍", credit) == null;

        internal static bool Unconfirmed(string kind, string name) =>
            kind == "书籍" && Catalog.Byline(name, kind).Any(NeedsBook);

        internal const string Note = "仅凭外文拼写无法确认作者。已核实的书目归入对应作者，其余按原署名单列。";

        static bool Identified(MatchItem book) => Data.Filled(book?.Ol) && !book.Ol.EndsWith("M", StringComparison.Ordinal) ||
            Data.Filled(book?.Wikidata) ||
            book?.Key?.StartsWith("/ol/", StringComparison.Ordinal) == true ||
            book?.Key?.StartsWith("/wd/", StringComparison.Ordinal) == true;

        static bool Confirmed(CreatorHit person, string title, Pick chosen, MatchItem other)
        {
            if (chosen?.Kind != "书籍") chosen = null;
            var item = chosen?.Item?.Kind == "书籍" ? chosen.Item : null;
            // A conflicting work number must not be overridden by a title.
            bool a = Identified(item), b = Identified(other);
            if (a || b) return (!a || Catalog.ConfirmedBookCredit(person, item)) &&
                (!b || Catalog.ConfirmedBookCredit(person, other));
            bool Explicit(string value) => Data.Filled(value) && Catalog.Byline(value, "书籍")
                .Any(c => c.Person == person && !NeedsBook(c));
            return Explicit(chosen?.By) || Explicit(item?.Who) || Explicit(other?.Who) ||
                Catalog.ConfirmedBookCredit(person, item ?? other, title);
        }

        static CreatorCredit[] Check(CreatorCredit[] names, string title, Pick chosen, MatchItem other)
        {
            CreatorCredit[] revised = null;
            for (int i = 0; i < names.Length; i++)
            {
                var credit = names[i];
                if (!NeedsBook(credit) || Confirmed(credit.Person, title, chosen, other)) continue;
                if (revised == null) revised = (CreatorCredit[])names.Clone();
                var written = credit.Forms.Length == 1 ? credit.Forms[0] : credit.Written;
                revised[i] = new CreatorCredit(credit.Written, written, credit.Forms, null);
            }
            return revised ?? names;
        }

        static MatchItem Additional(Work work)
        {
            var extra = work.External;
            return extra?.Item?.Kind == "书籍" && !extra.Pending && !extra.ReferenceEdition ? extra.Item : null;
        }

        internal static bool BookMatches(Work work, CreatorCredit credit) =>
            Confirmed(credit.Person, work.Title, work.Discovered, Additional(work));

        internal static CreatorCredit[] For(Work work, CreatorCredit[] names) => work.Kind != "书籍" ? names :
            Check(names, work.Title, work.Discovered, Additional(work));

        internal static CreatorCredit[] For(Pick pick)
        {
            var names = Catalog.Byline(pick.By, pick.Kind).ToArray();
            return pick.Kind != "书籍" ? names : Check(names, pick.Title, pick, null);
        }

        internal static string Caption(Work work)
        {
            var raw = Catalog.WrittenCredit(work);
            var names = For(work, Catalog.Byline(raw, work.Kind).ToArray());
            return names.Length == 0 ? raw : string.Join("、", names.Select(c => c.Heading).Distinct(StringComparer.OrdinalIgnoreCase));
        }
    }

    // Both the directory badge and the personal profile use this exact rule.
    // The directory may additionally list broader matches for manual inspection.
    internal sealed class PersonalMatches
    {
        readonly CreatorHit hit;
        readonly bool directory;
        readonly Dictionary<string, (bool Found, bool Confirmed, CreatorCredit[] Check)> cache =
            new Dictionary<string, (bool, bool, CreatorCredit[])>(StringComparer.Ordinal);

        internal PersonalMatches(CreatorHit hit, bool directory = false) { this.hit = hit; this.directory = directory; }

        internal bool Includes(Work work, string raw, out bool confirmed)
        {
            if (!cache.TryGetValue(raw, out var result))
            {
                var names = Catalog.Byline(raw, hit.Kind).ToArray();
                bool uncertain = hit.Kind == "书籍" && names.Any(c => PersonalCredits.NeedsBook(c) &&
                    (hit.LocalOnly || Catalog.SamePerson(c.Person, hit)));
                cache[raw] = result = (directory && Catalog.MatchesCredits(hit, names),
                    !uncertain && Credited(names), uncertain ? names : null);
            }
            confirmed = result.Check == null ? result.Confirmed : Credited(PersonalCredits.For(work, result.Check));
            // A raw local romanization is the unresolved bucket. Once a book
            // has its own author evidence, keep it out of that second list.
            return confirmed || result.Found && !(hit.LocalOnly && result.Check != null);
        }

        bool Credited(CreatorCredit[] names)
        {
            bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            foreach (var credit in names)
            {
                if (!hit.LocalOnly)
                {
                    if (credit.Person != null && Catalog.SamePerson(credit.Person, hit)) return true;
                    continue;
                }
                var forms = credit.Forms;
                if (credit.Keys.Length == 0 || credit.Person != null || Catalog.SignedCreator(hit.Kind, credit) != null) continue;
                // An unresolved bilingual byline must match both sides.
                if (Data.Filled(hit.Original) && !Same(hit.Original, hit.Name))
                {
                    if (forms.Length == 3 && Same(forms[0], hit.Name) && Same(forms[1], hit.Original)) return true;
                }
                else if (Same(credit.Heading, hit.Name) || forms.Length == 1 && Same(forms[0], hit.Name)) return true;
            }
            return false;
        }
    }
}
