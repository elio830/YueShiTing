using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Journal
{
    // The desk publishes a new Library when records change. Keep these derived values
    // only for that snapshot, in memory and separate from the discovery catalog.
    sealed class LibraryView
    {
        internal readonly Library Source;
        readonly Lazy<Work[]> recent, rated, named;
        readonly Dictionary<Work, SearchFields> entries = new Dictionary<Work, SearchFields>();
        readonly Dictionary<(string, string), string[]> creators = new Dictionary<(string, string), string[]>();
        readonly Dictionary<(string, string), string[]> aliases = new Dictionary<(string, string), string[]>();
        int creditRevision;
        IEnumerable<Selection> imported;
        long cachedCharacters;
        // Titles often recur in the catalog item, its caption and the journal.
        // A fixed number of slots avoids keeping a second copy of every journal.
        const int KeySlots = 2048;
        string[] raw, normalized;
        string Key(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            if (value.Length > 128) return Catalog.SearchKey(value);
            if (raw == null) { raw = new string[KeySlots]; normalized = new string[KeySlots]; }
            int slot = value.GetHashCode() & (KeySlots - 1);
            if (raw[slot] == value) return normalized[slot];
            var result = Catalog.SearchKey(value);
            raw[slot] = value;
            return normalized[slot] = result;
        }

        internal LibraryView(Library source)
        {
            Source = source;
            // OrderBy is stable. In particular, ties in a legacy library with no
            // recording dates keep their original reverse insertion order.
            var newest = source.Works.AsEnumerable().Reverse();
            recent = new Lazy<Work[]>(() => newest.OrderByDescending(Experience.SortTime).ToArray());
            rated = new Lazy<Work[]>(() => recent.Value.OrderByDescending(w => w.Score).ToArray());
            var comparer = StringComparer.CurrentCultureIgnoreCase;
            named = new Lazy<Work[]>(() => newest.OrderBy(w => w.Title, comparer).ToArray());
        }

        Lazy<Work[]> Order(int sort) => sort == 1 ? rated : sort == 2 ? named : recent;
        internal bool Ready(int sort) => Order(sort).IsValueCreated;

        string[] Credits(string name, string kind)
        {
            if (!Data.Filled(name)) return Array.Empty<string>();
            var key = (kind, name);
            if (!creators.TryGetValue(key, out var result))
                creators[key] = result = Catalog.LookupNames(name, kind, true);
            return result;
        }

        // Keep the original stricter uniqueness test for a credit matched on its own.
        string[] Aliases(Work w)
        {
            var by = Catalog.WrittenCredit(w);
            if (!Data.Filled(by) || WorkTypes.IsMusical(w)) return Array.Empty<string>();
            var key = (w.Kind, by);
            if (aliases.TryGetValue(key, out var result)) return result;
            return aliases[key] = CreditAliases(by, w.Kind, Credits)
                .Select(Key).Where(Data.Filled).Distinct().ToArray();
        }

        // Both the library and the footprint detail list allow a creator alone
        // as a query. A search alias never changes how works are grouped.
        internal static IEnumerable<string> CreditAliases(string by, string kind, Func<string, string, string[]> lookup)
        {
            IEnumerable<string> Names(string name)
            {
                var known = Catalog.KnownCreator(name, kind);
                if (known != null) return known.Names().Where(n => Catalog.KnownCreator(n, kind) == known);
                return Catalog.KnownCreator(name) == null ? lookup(name, kind) : Array.Empty<string>();
            }
            return Catalog.Byline(by, kind).SelectMany(credit => credit.Forms).SelectMany(Names);
        }

        void CheckSources()
        {
            var revision = Catalog.CreditRevision;
            var shelves = Shelves.Imported;
            if (creditRevision == revision && imported == shelves) return;
            creditRevision = revision;
            imported = shelves;
            entries.Clear();
            aliases.Clear();
            creators.Clear();
            cachedCharacters = 0;
        }

        sealed class SearchFields
        {
            readonly Pick pick;
            readonly (string[] Titles, string[] Creators, string[] Hints) keys;
            readonly string[] fields;
            int titleRevision;
            internal readonly int Characters;

            internal SearchFields(Work w, LibraryView view, CancellationToken token)
            {
                pick = ChineseTitles.For(w);
                keys = Catalog.PickSearchKeys(pick, view.Credits, view.Key);
                titleRevision = ChineseTitles.Revision;
                var values = new List<string>(18) { view.Key(ChineseTitles.Caption(pick)) };
                void Add(string s)
                {
                    if (string.IsNullOrEmpty(s)) return;
                    token.ThrowIfCancellationRequested();
                    var key = view.Key(s);
                    if (key.Length > 0) values.Add(key);
                }
                void Media(List<JournalAttachment> list)
                {
                    if (list == null) return;
                    foreach (var a in list) { Add(a.Name); Add(a.Caption); Add(a.GroupCaption); }
                }

                if(w.Cinema) Add(CinemaVisit.Label(true,w.ReRelease));
                Add(w.Title); Add(Catalog.WrittenCredit(w)); Add(w.Form); Add(w.Impression); Add(w.Notes); Add(w.Date);
                var m = w.External?.Item;
                Add(m?.Original); Add(w.Discovered?.Title); Add(m?.Publisher);
                Add(m?.Translator); Add(m?.Isbn); Add(m?.Year);
                values.AddRange(view.Aliases(w));
                if (m?.Aliases != null) foreach (var alias in m.Aliases) Add(alias);
                Media(w.Attachments);
                if (w.Experiences != null)
                    foreach (var e in w.Experiences)
                    {
                        token.ThrowIfCancellationRequested();
                        if (e.Cinema) Add(CinemaVisit.Label(true,e.ReRelease));
                        Add(e.Date); Add(e.Impression); Add(e.Notes);
                        Media(e.Attachments);
                    }
                fields = values.ToArray();
                foreach (var value in fields) Characters += value.Length;
                foreach (var value in keys.Titles) Characters += value.Length;
            }

            internal bool Matches(SearchText query)
            {
                if (titleRevision != ChineseTitles.Revision)
                {
                    titleRevision = ChineseTitles.Revision;
                    fields[0] = Catalog.SearchKey(ChineseTitles.Caption(pick));
                }
                return query.Rank(fields) > 0 || Catalog.PickSearchRank(query, pick, keys) > 0;
            }
        }

        // One background search at a time per window. Ordering alone never touches
        // the search dictionaries, so clearing the box can show the list immediately.
        internal Work[] Find(string kind, string text, int sort, string form, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            var query = Data.Filled(text) ? new SearchText(text, token) : null;
            bool filtering = query != null && query.Key.Length != 0;
            var ordered = Order(sort).Value;
            if (!filtering && kind == null && form == WorkTypes.All) return ordered;
            if (filtering) CheckSources();
            var found = new List<Work>();
            foreach (var w in ordered)
            {
                token.ThrowIfCancellationRequested();
                if (kind != null && w.Kind != kind ||
                    form != WorkTypes.All && (WorkTypes.Of(w) ?? WorkTypes.Unknown) != form) continue;
                if (filtering)
                {
                    if (!entries.TryGetValue(w, out var entry))
                    {
                        entry = new SearchFields(w, this, token);
                        // Large journals may contain extensive notes. Search them in full
                        // even when the normalized text would exceed the reuse budget.
                        if (cachedCharacters + entry.Characters <= 8 * 1024 * 1024)
                        {
                            entries[w] = entry;
                            cachedCharacters += entry.Characters;
                        }
                    }
                    if (!entry.Matches(query)) continue;
                }
                found.Add(w);
            }
            return found.ToArray();
        }

        // Called through the same serialized worker as Find. Keep at most six
        // candidates per rank and preserve the existing order within each rank.
        internal (int Count,Work[] Rows) Shortlist(string text,CancellationToken token)
        {
            var hits=Find(null,text,0,WorkTypes.All,token);
            const int limit=6;
            var ranks=new List<Work>[] {new List<Work>(),new List<Work>(),new List<Work>(),new List<Work>()};
            var key=Key(text);
            foreach(var work in hits)
            {
                token.ThrowIfCancellationRequested();
                var title=Key(work.Title);
                int rank=title==key ? 0 : title.StartsWith(key,StringComparison.Ordinal)?1:title.Contains(key)?2:3;
                if(ranks[rank].Count<limit)ranks[rank].Add(work);
                if(ranks[0].Count==limit)break;
            }
            return (hits.Length,ranks.SelectMany(bucket=>bucket).Take(limit).ToArray());
        }
    }
}
