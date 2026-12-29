using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Journal
{
    static partial class Catalog
    {
        // Preview enrichment can edit the pick, so keep the shared index immutable.
        internal static Pick CopyTastePick(Pick pick) => CopyCredits(new[] { pick })[0];
    }

    // Only the currently opened creator's directory participates. Resolve the
    // display title on the worker together with the exclusion checks.
    internal sealed class ProfileWork
    {
        internal readonly Pick Pick;
        internal readonly string Title;
        ProfileWork(Pick pick)
        {
            Pick = pick;
            Title = pick.Display;
        }

        // This index only excludes suggestions. It must never merge journals,
        // transfer a score, or identify two editions as the same saved record.
        sealed class Exclusions
        {
            readonly Dictionary<(string, string), List<Pick>> records = new Dictionary<(string, string), List<Pick>>();
            readonly Dictionary<Pick, string[]> credits = new Dictionary<Pick, string[]>();

            internal Exclusions(IEnumerable<Work> works, IEnumerable<Pick> wishes, CancellationToken token)
            {
                foreach (var w in works)
                {
                    token.ThrowIfCancellationRequested();
                    var p = Pick.From(w);
                    Add(p);
                    if (p.Title != w.Title || w.Creator != p.By)
                        Add(new Pick { Kind = w.Kind, Form = p.Form, By = Catalog.WrittenCredit(w), Title = w.Title, Year = p.Year });
                }
                foreach (var p in wishes)
                {
                    token.ThrowIfCancellationRequested();
                    Add(p);
                }
            }

            string[] Credits(Pick p)
            {
                if (!credits.TryGetValue(p, out var names))
                    credits[p] = names = PersonalCredits.For(p).Select(x => x.Heading).ToArray();
                return names;
            }

            bool Matches(Pick a, Pick b)
            {
                if (WorkTypes.ConflictingForms(a.Kind, a.Form, b.Form)) return false;
                if (a.Kind == "影视" && Data.Filled(a.Year) && Data.Filled(b.Year) && a.Year != b.Year) return false;
                if (a.Kind == "影视" && Data.Filled(a.Imdb) && Data.Filled(b.Imdb) && a.Imdb != b.Imdb) return false;
                if (a.ReleaseGroup is string group && b.ReleaseGroup is string other && group != other) return false;
                if (!Data.Filled(a.By) || !Data.Filled(b.By) || a.Same(b)) return true;
                return Credits(a).Intersect(Credits(b), StringComparer.OrdinalIgnoreCase).Any();
            }

            static IEnumerable<string> Keys(Pick p) => p.MatchKeys()
                .Concat(Catalog.WorkAliases(p).Concat(new[] { p.Item?.Original, p.Item?.ChineseName })
                    .Where(s => Data.Filled(s) && s != p.Title && s != p.Local).Select(s => "t:" + Pick.Norm(s)))
                .Where(k => k.Length > 2).Distinct();

            internal bool Contains(Pick p)
            {
                foreach (var key in Keys(p))
                {
                    if (records.TryGetValue((p.Kind, key), out var rows) &&
                        rows.Any(other => key[0] == 'k' ? p.Same(other) : Matches(p, other))) return true;
                }
                return false;
            }

            internal void Add(Pick p)
            {
                foreach (var key in Keys(p))
                {
                    if (!records.TryGetValue((p.Kind, key), out var rows)) records[(p.Kind, key)] = rows = new List<Pick>();
                    rows.Add(p);
                }
            }
        }

        internal const int Limit = 12;

        internal static ProfileWork[] Find(string kind, Work[] library, Pick[] wishes, Pick[] directory, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (directory.Length == 0) return Array.Empty<ProfileWork>();
            var exclude = new Exclusions(library.Where(w => w.Kind == kind), wishes.Where(p => p.Kind == kind), token);
            var rows = new List<ProfileWork>();
            foreach (var p in directory)
            {
                token.ThrowIfCancellationRequested();
                if (!Data.Filled(p.Title) || exclude.Contains(p)) continue;
                rows.Add(new ProfileWork(p));
                if (rows.Count == Limit) break;
                exclude.Add(p);
            }
            return rows.ToArray();
        }
    }
}
