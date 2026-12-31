using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Journal
{
    // Search workers are serialized per page. Directory filters can look in publication
    // details, while the trail only matches titles, creators and alternate names.
    sealed class CandidateIndex<T> where T : class
    {
        sealed class Fields
        {
            readonly string[] plain;
            readonly Pick pick;
            readonly (string[] Titles, string[] Creators, string[] Hints) keys;

            internal Fields(T item, Func<string, string, string[]> names)
            {
                IEnumerable<string> text;
                if (item is Work w)
                {
                    pick = ChineseTitles.For(w);
                    var by = Catalog.WrittenCredit(w);
                    text = new[] { w.Title, by };
                    if (Data.Filled(by) && !WorkTypes.IsMusical(w))
                        text = text.Concat(LibraryView.CreditAliases(by, w.Kind, names));
                }
                else
                {
                    var p = pick = item as Pick;
                    var m = p.Item;
                    text = new[] { p.Title, p.Local, ChineseTitles.SearchName(p), p.By, p.Year, m?.Original, m?.ChineseName,
                        m?.CollectionName, m?.Publisher, m?.Translator, m?.Isbn }.Concat(Catalog.WorkAliases(p));
                }
                plain = text.Where(Data.Filled).Select(SearchText.TitleKey).Distinct().ToArray();
                keys = Catalog.PickSearchKeys(pick, names);
            }

            internal bool Matches(SearchText query) =>
                query.Rank(plain) > 0 || Catalog.PickSearchRank(query, pick, keys) > 0;
        }

        readonly Dictionary<T, Fields> index = new Dictionary<T, Fields>();
        readonly Dictionary<(string, string), string[]> credits = new Dictionary<(string, string), string[]>();
        internal int Revision { get; private set; }

        string[] Names(string name, string kind)
        {
            if (!Data.Filled(name)) return Array.Empty<string>();
            if (!credits.TryGetValue((name, kind), out var values))
                credits[(name, kind)] = values = Catalog.LookupNames(name, kind, true);
            return values;
        }

        internal void Prepare(int revision, int size)
        {
            if (revision == Revision && index.Count <= size * 2) return;
            Revision = revision;
            index.Clear();
            credits.Clear();
        }

        internal bool Matches(SearchText query, T item)
        {
            if (!index.TryGetValue(item, out var fields)) index[item] = fields = new Fields(item, Names);
            return fields.Matches(query);
        }
    }

    // A directory can contain thousands of editions. Keep one local text index for
    // this page and leave year, format, experience and rating order to the UI.
    sealed class CandidateFilter
    {
        readonly SemaphoreSlim worker = new SemaphoreSlim(1, 1);
        CandidateIndex<Pick> index = new CandidateIndex<Pick>();
        Pick[] snapshot;
        string[][] aliases;
        string term;
        HashSet<Pick> results;
        CancellationTokenSource job;

        // OrderCredits may add an alias to an existing row while retaining both
        // its position and object identity. Retire this cache on every page merge.
        internal void Invalidate()
        {
            job?.Cancel();
            job = null;
            snapshot = null;
            aliases = null;
            results = null;
            index = new CandidateIndex<Pick>();
        }

        static HashSet<Pick> Search(CandidateIndex<Pick> index, Pick[] entries, string text, int revision, CancellationToken token)
        {
            var query = new SearchText(text, token);
            index.Prepare(revision, entries.Length);
            if (query.Key.Length == 0) return null;
            var matches = new HashSet<Pick>();
            foreach (var entry in entries)
            {
                token.ThrowIfCancellationRequested();
                if (index.Matches(query, entry)) matches.Add(entry);
            }
            return matches;
        }

        internal bool Contains(Pick p) => results == null || results.Contains(p);

        bool Unchanged(List<Pick> entries)
        {
            if (snapshot.Length != entries.Count) return false;
            for (int i = 0; i < entries.Count; i++)
                if (snapshot[i] != entries[i] || aliases[i] != entries[i].DirectoryAliases) return false;
            return true;
        }

        // Reuse only the identical ordered set of item objects and alias arrays.
        // A provider can update those in place, even with no additional results.
        internal bool Ready(List<Pick> entries, string text, CancellationToken stop, Action draw, Action failed)
        {
            if (!Data.Filled(text) || Inline(entries.Count))
            {
                job?.Cancel();
                job = null;
                term = null;
                results = null;
                return true;
            }
            int revision = unchecked(Catalog.CreditRevision * 397 + ChineseTitles.Revision);
            if (snapshot != null && !Unchanged(entries)) Invalidate();
            if (text == term && snapshot != null && (job != null || revision == index.Revision)) return job == null;
            job?.Cancel();
            term = text;
            if (snapshot == null)
            {
                snapshot = entries.ToArray();
                aliases = entries.Select(p => p.DirectoryAliases).ToArray();
            }
            Find(snapshot, text, revision, stop, draw, failed);
            return false;
        }

        async void Find(Pick[] entries, string text, int revision, CancellationToken stop, Action draw, Action failed)
        {
            var cache = index;
            var active = job = CancellationTokenSource.CreateLinkedTokenSource(stop);
            var token = active.Token;
            try
            {
                await Task.Delay(22, token);
                await worker.WaitAsync(token);
                HashSet<Pick> selected;
                try { selected = await Task.Run(() => Search(cache, entries, text, revision, token), token); }
                finally { worker.Release(); }
                if (active != job || token.IsCancellationRequested) return;
                results = selected;
                job = null;
                draw();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception)
            {
                if (job == active && !stop.IsCancellationRequested) { snapshot = null; aliases = null; failed(); }
            }
            finally
            {
                if (job == active) job = null;
                active.Dispose();
            }
        }

        internal static bool Inline(int count) => count < 160;
    }
}
