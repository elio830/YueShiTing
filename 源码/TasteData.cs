using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace Journal
{
    // A local, read-only snapshot lives only as long as its dialog. No platform
    // requests, artwork decoding or journal serialization on this path.
    internal sealed class TasteData
    {
        internal readonly int Rated, High;
        internal readonly TrailEntry[] Records;
        internal readonly string[] Spellings;
        internal readonly bool CanLink;

        internal static int WorkYear(Work work)
        {
            // A reference edition, an ambiguous date range and the date the user
            // read a book must never stand in for that edition's publication year.
            var saved = work.Discovered;
            var item = work.External;
            string target = WorkTypes.Of(work);
            bool Compatible(string form) => !WorkTypes.ConflictingForms(work.Kind, target, form);
            string year = saved?.Kind == work.Kind && Compatible(saved.Form) ? saved.Year : null;
            if (!Data.Filled(year) && saved?.Item?.Kind == work.Kind && item?.ReferenceEdition != true &&
                Compatible(WorkTypes.FromMatch(saved.Item))) year = saved.Item.Year;
            if (!Data.Filled(year) && item?.Item?.Kind == work.Kind && !item.Pending && !item.ReferenceEdition &&
                Compatible(WorkTypes.FromMatch(item.Item)) && (saved == null || saved.Same(Pick.From(item.Item)))) year = item.Item.Year;
            if (!Data.Filled(year)) return 0;
            if (year.Length == 4 && int.TryParse(year, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return n >= 1000 ? n : 0;
            var parsed = TrailDate.Experienced(year);
            return parsed.Year >= 1000 ? parsed.Year : 0;
        }

        internal static bool CanCredit(CreatorHit person) =>
            !person.ByTitle && !person.ByReference && !person.Ambiguous &&
            (person.LocalOnly || Catalog.KnownCreatorId(person.Id, person.Kind) != null ||
                Catalog.KnownCreatorId(person.MusicBrainzId, person.Kind) != null);

        internal static List<Work> Linked(Work[] library, CreatorHit person, CancellationToken token, out string[] spellings)
        {
            token.ThrowIfCancellationRequested();
            var linked = new List<Work>();
            var signed = new HashSet<string>(StringComparer.Ordinal);
            if (CanCredit(person))
            {
                var matches = new PersonalMatches(person);
                foreach (var w in library)
                {
                    token.ThrowIfCancellationRequested();
                    if (w.Kind != person.Kind || WorkTypes.IsMusical(w)) continue;
                    var raw = Catalog.WrittenCredit(w);
                    if (!matches.Includes(w, raw, out _)) continue;
                    signed.Add(raw);
                    linked.Add(w);
                }
            }
            spellings = signed.OrderBy(x => x, StringComparer.Ordinal).ToArray();
            return linked;
        }

        internal TasteData(Work[] library, CreatorHit person, CancellationToken token)
        {
            CanLink = CanCredit(person);
            var linked = Linked(library, person, token, out Spellings);
            // An unscored revisit must not erase an earlier rating. Keep the
            // matching ordinal so the detail opens that specific journal entry.
            Records = TrailEntry.Read(linked, token).GroupBy(e => e.Work)
                .Select(g => g.LastOrDefault(e => e.Score.HasValue) ?? g.Last())
                .OrderByDescending(e => e.Score).ThenByDescending(e => e.Recorded.SortKey).ToArray();
            Rated = Records.Count(e => e.Score.HasValue);
            High = Records.Count(e => e.High);
        }
    }
}
