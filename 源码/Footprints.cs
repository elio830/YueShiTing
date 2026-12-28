using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Journal
{
    // A year or a month is useful on its own. Never invent January 1 for an imprecise date.
    internal readonly struct TrailDate
    {
        internal readonly int Year, Month, Day;
        internal bool Exact => Day != 0;
        internal DateTime CalendarDay => new DateTime(Year, Month, Day);
        internal int SortKey => Year * 10000 + Month * 100 + Day;
        internal string Label => Exact ? CalendarDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) :
            Month > 0 ? $"{Year}年{Month}月" : Year > 0 ? $"{Year}年" : "未定年份";

        TrailDate(int year, int month, int day) { Year = year; Month = month; Day = day; }

        internal static TrailDate Recorded(string at, string day)
        {
            if (at != null && DateTimeOffset.TryParseExact(at, "o", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var value))
            {
                var local = value.LocalDateTime;
                return new TrailDate(local.Year, local.Month, local.Day);
            }
            if (day != null && DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date)) return new TrailDate(date.Year, date.Month, date.Day);
            return default;
        }

        static readonly Regex datePattern = new Regex(
            @"^(?<y>[0-9]{4})(?:年(?:(?<m>[0-9]{1,2})月(?:(?<d>[0-9]{1,2})[日号]?)?)?|(?<s>[-/.])(?<m>[0-9]{1,2})(?:\k<s>(?<d>[0-9]{1,2}))?)?$",
            RegexOptions.CultureInvariant);
        static readonly Regex gaps = new Regex(@"\s+");
        internal static TrailDate Experienced(string value)
        {
            if (!Data.Filled(value) || value.Length > 100) return default;
            var text = value.Trim();
            if (text.Any(c => c >= '０' && c <= '９' || c == '．' || c == '／' || c == '－'))
                text = new string(text.Select(c => c >= '０' && c <= '９' ? (char)(c - '０' + '0') :
                    c == '．' ? '.' : c == '／' ? '/' : c == '－' ? '-' : c).ToArray());
            if (text.Any(char.IsWhiteSpace))
                text = Regex.Replace(gaps.Replace(text, " "), @" ?([年月日号./-]) ?", "$1");
            var match = datePattern.Match(text);
            if (!match.Success) return default;
            int Part(string name) => match.Groups[name].Success ?
                int.Parse(match.Groups[name].Value, CultureInfo.InvariantCulture) : 0;
            int year = Part("y"), month = Part("m"), day = Part("d");
            if (year == 0 || match.Groups["m"].Success && (month < 1 || month > 12) ||
                match.Groups["d"].Success && (day < 1 || day > DateTime.DaysInMonth(year, month))) return default;
            return new TrailDate(year, month, day);
        }
    }

    internal sealed class TrailEntry
    {
        internal readonly Work Work;
        internal readonly int Ordinal;
        internal readonly decimal? Score;
        internal readonly TrailDate Recorded, Experienced;
        internal readonly string When, Writing, Impression;
        internal readonly IReadOnlyList<JournalAttachment> Media;
        internal readonly bool HasText;
        internal TrailEntry(Work work, int ordinal, Experience earlier = null)
        {
            Work = work;
            Ordinal = ordinal;
            var entry = earlier ?? Experience.Current(work);
            Score = entry.Score;
            When = entry.Date?.Trim();
            Recorded = TrailDate.Recorded(entry.RecordedAt, entry.RecordedOn);
            Experienced = TrailDate.Experienced(When);
            Writing = entry.Notes;
            Impression = entry.Impression;
            Media = entry.Attachments;
            HasText = Data.Filled(Impression) || Data.Filled(Writing);
        }
        internal TrailDate Date(bool experience) => experience ? Experienced : Recorded;
        internal bool Again => Ordinal > 0;
        internal string Kind => Work.Kind;
        internal int Point => Score.HasValue ? (int)Score.Value : -1;
        internal int Band => !Score.HasValue ? -1 : Math.Min(4, (int)Score.Value / 2);
        internal static List<TrailEntry> Read(IEnumerable<Work> works, CancellationToken token = default)
        {
            var entries = new List<TrailEntry>();
            foreach (var w in works)
            {
                token.ThrowIfCancellationRequested();
                int ordinal = 0;
                if (w.Experiences != null)
                    foreach (var e in w.Experiences)
                    {
                        token.ThrowIfCancellationRequested();
                        entries.Add(new TrailEntry(w, ordinal++, e));
                    }
                entries.Add(new TrailEntry(w, ordinal));
            }
            return entries;
        }
    }

    static partial class Catalog
    {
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

        // A book byline may include an authorship mark. Only remove that mark
        // when the remaining signature independently resolves to a trusted name.
        internal static CreatorHit MarkedBookAuthor(string plain)
        {
            if (!Data.Filled(plain) || plain.Length > 160 || !plain.Contains("著")) return null;
            var author = Regex.Replace(plain, @"\s*(?:[（(]\s*(?:原著|著者|著)\s*[)）]|原著|著者|著)\z", "");
            return author.Length >= 2 && author != plain ? FullCredit(author, "书籍") : null;
        }

        internal static string CreditHeading(string name, string kind)
        {
            if (!Data.Filled(name) || name.Length < 2 || name.Length > 160 || name == WorkTypes.Unknown ||
                Data.DisplayText(name) != name || name.Any(char.IsControl)) return name;
            string plain = UnlabelledName(name);
            if (kind == "书籍" && name.Length > plain.Length &&
                Regex.IsMatch(name.Substring(0, name.Length - plain.Length), "[译譯编編绘繪]")) return name;
            var h = FullCredit(plain, kind);
            if (h == null && kind == "书籍") h = MarkedBookAuthor(plain);
            if (h == null && ChineseTitles.Chinese(plain) && plain.Any(c => c < 128 && char.IsLetter(c)))
            {
                // A bilingual signature is usable only when the two halves agree.
                var pair = Signatures(plain).FirstOrDefault();
                if (pair?.Length == 3)
                {
                    var east = FullCredit(pair[0], kind);
                    if (east != null && east == FullCredit(pair[1], kind)) h = east;
                }
            }
            if (h == null) return name;
            string label = PreferredCredit(h);
            if (KnownCreator(label, kind) == h) return label;
            // A group's official name may also be a search alias of its members.
            // The group can use its own full name, but neither member inherits it.
            string key = PersonKey(label);
            return UniqueCreator(creatorAliases.Value[key].Where(x => x.Kind == kind &&
                PersonKey(x.Name) == key)) == h ? label : name;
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

    internal sealed class TrailGroup
    {
        internal readonly string Name, Kind;
        internal readonly string[] Spellings;
        internal readonly TrailEntry[] Rows;
        internal int Works { get; }
        internal decimal? Mean { get; }
        internal int RatedWorks { get; }
        internal TrailGroup(string name, string kind, IEnumerable<TrailEntry> rows, string[] spellings = null)
        {
            Name = name; Kind = kind; Spellings = spellings ?? Array.Empty<string>();
            Rows = rows.ToArray();
            var works = Rows.GroupBy(x => x.Work).ToArray();
            Works = works.Length;
            var scores = works.Select(g => g.LastOrDefault(x => x.Score.HasValue)?.Score).Where(n => n.HasValue).ToArray();
            Mean = scores.Average();
            RatedWorks = scores.Length;
        }
    }

    internal sealed class TrailComparison
    {
        internal readonly string Site;
        internal readonly List<TrailEntry> Rows = new List<TrailEntry>();
        internal readonly Dictionary<string, Rating> Ratings = new Dictionary<string, Rating>();
        internal readonly HashSet<string> Manual = new HashSet<string>();
        internal int Higher { get; private set; }
        internal int Lower { get; private set; }
        internal int Tied => Rows.Count - Higher - Lower;
        decimal total, distance;
        internal decimal MeanDifference => total / Rows.Count;
        internal decimal MeanDistance => distance / Rows.Count;
        internal static decimal Ten(Rating rating) => rating.Value * 10 / rating.Scale;
        internal decimal Difference(TrailEntry x) => x.Score.Value - Ten(Ratings[x.Work.Id]);
        TrailComparison(string site) { Site = site; }

        // A link and scale by themselves do not prove that a score belongs to this
        // edition. Require the corresponding identifier on the saved card, too.
        static readonly string[] community = { "豆瓣", "NeoDB", "IMDb", "Bangumi", "Rate Your Music", "MusicBrainz", "Open Library", "Goodreads" };
        internal bool WorkWide => Site == "Open Library" || Site == "Goodreads";
        internal string Label => WorkWide ? Site + "（全书各版）" : Site;
        static string MatchedSite(MatchItem item, Rating r, string today, string form, MatchItem prior)
        {
            if (r?.Site == null || r.Votes <= 0 ||
                string.CompareOrdinal(r.Date, today) > 0) return null;
            var raw = Catalog.SavedSiteName(r.Site);
            var site = community.FirstOrDefault(s => string.Equals(s, raw, StringComparison.OrdinalIgnoreCase));
            if (site == null || !Catalog.RatingBelongsTo(item, r, site)) return null;
            bool book = site == "Open Library" || site == "Goodreads";
            if (Data.Filled(r.Edition) && !(book && r.Edition == "作品综合分")) return null;
            bool verified;
            switch (site)
            {
                case "豆瓣": verified = Catalog.DbPage(item, item.Douban) != null; break;
                case "NeoDB":
                    var page = Catalog.CommunityPage(item);
                    var before = prior == null ? null : Catalog.CommunityPage(prior);
                    verified = page != null && (before == null || page == before);
                    break;
                case "Rate Your Music":
                    string type = form == "专辑" ? "album" : form == "单曲" ? "single" : form == "EP" ? "ep" : null;
                    verified = type != null && Catalog.RymPage(item.Rym)?.Contains("/release/" + type + "/") == true;
                    break;
                case "IMDb": verified = Data.Filled(item.Imdb); break;
                case "Bangumi": verified = Data.Filled(item.Bgm); break;
                case "MusicBrainz":
                    verified = Catalog.RecordingUrl(item) != null ? form == "单曲" :
                        item.Kind == "音乐" && Guid.TryParseExact(item.MusicGroup, "D", out var id) && id != Guid.Empty;
                    break;
                // These aggregates cover translations, so label them separately. A
                // matching title, ISBN or link to a different work is insufficient.
                case "Open Library": verified = Regex.IsMatch(item.Ol ?? "", @"^OL[1-9]\d*W$") &&
                        (item.Key?.StartsWith("/ol/", StringComparison.Ordinal) != true || item.Key == "/ol/" + item.Ol) &&
                        (!Regex.IsMatch(prior?.Ol ?? "", @"^OL[1-9]\d*W$") || prior.Ol == item.Ol); break;
                case "Goodreads": verified = Regex.IsMatch(item.Goodreads ?? "", @"^[1-9]\d{0,13}$") &&
                        (!Data.Filled(prior?.Goodreads) || prior.Goodreads == item.Goodreads) &&
                        Regex.Match(Catalog.GoodreadsPage(r.Url), @"/show/([1-9]\d*)").Groups[1].Value == item.Goodreads; break;
                default: return null;
            }
            return verified ? site : null;
        }

        void Add(TrailEntry x, Rating rating, bool manual)
        {
            Rows.Add(x);
            Ratings[x.Work.Id] = rating;
            if (manual) Manual.Add(x.Work.Id);
            var diff = Difference(x);
            total += diff;
            distance += Math.Abs(diff);
            if (diff > 0) Higher++;
            if (diff < 0) Lower++;
        }

        // Partition already verified ratings without resolving links a second time.
        internal TrailComparison ForKind(string kind, CancellationToken token)
        {
            var result = new TrailComparison(Site);
            foreach (var x in Rows)
            {
                token.ThrowIfCancellationRequested();
                if (x.Kind == kind) result.Add(x, Ratings[x.Work.Id], Manual.Contains(x.Work.Id));
            }
            return result;
        }

        internal static TrailComparison[] From(IEnumerable<TrailEntry> entries, string today, CancellationToken token = default)
        {
            var groups = new Dictionary<string, TrailComparison>();
            foreach (var x in entries)
            {
                token.ThrowIfCancellationRequested();
                var snap = x.Work.External;
                if (!x.Score.HasValue || snap?.Item == null || snap.ReferenceEdition || snap.Pending ||
                    snap.Item.Kind != x.Kind || WorkTypes.ConflictingForms(x.Kind, WorkTypes.Of(x.Work),
                    WorkTypes.FromMatch(snap.Item))) continue;
                var saved = x.Work.Discovered?.Item;
                if (saved != null && (saved.Kind != snap.Item.Kind || Catalog.LinkConflict(saved, snap.Item))) continue;
                var ratings = x.Work.Ratings.Count == 0 ? (IEnumerable<Rating>)snap.Scores : snap.Scores.Concat(x.Work.Ratings);
                string form = WorkTypes.Of(x.Work);
                foreach (var site in ratings.GroupBy(r => MatchedSite(snap.Item, r, today, form, saved)))
                {
                    if (site.Key == null) continue;
                    var latest = site.OrderByDescending(r => r.Date, StringComparer.Ordinal).First();
                    if (site.Any(r => r.Date == latest.Date && r.Value != latest.Value)) continue;
                    if (!groups.TryGetValue(site.Key, out var group)) groups[site.Key] = group = new TrailComparison(site.Key);
                    group.Add(x, latest, latest.Selected || x.Work.Ratings.Contains(latest));
                }
            }
            return groups.Values.OrderByDescending(g => g.Rows.Count).ThenBy(g => g.Site, StringComparer.Ordinal).ToArray();
        }

    }

    internal sealed class TrailYear
    {
        internal readonly int Year;
        internal readonly int Count, WorkCount, KnownMonth, Exact;
        internal readonly int[,] Counts = new int[12, 3];
        internal readonly int[] Months = new int[12];
        internal readonly Dictionary<DateTime, int> Days = new Dictionary<DateTime, int>();
        internal int Peak => Months.Max();
        internal TrailYear(int year, IEnumerable<TrailEntry> rows, bool experience)
        {
            Year = year;
            var works = new HashSet<Work>();
            foreach (var row in rows)
            {
                Count++;
                works.Add(row.Work);
                var date = row.Date(experience);
                if (date.Month == 0) continue;
                KnownMonth++;
                Months[date.Month - 1]++;
                Counts[date.Month - 1, Array.IndexOf(Data.Kinds, row.Kind)]++;
                if (!date.Exact) continue;
                Exact++;
                var key = date.CalendarDay;
                Days.TryGetValue(key, out var value);
                Days[key] = value + 1;
            }
            WorkCount = works.Count;
        }
    }

    // Counts use every rating in range. Platform comparisons use the latest
    // scored entry per work. No extra creator, timeline or calendar indexes.
    internal sealed class TrailScores
    {
        internal readonly int[] Bands = new int[5], Points = new int[11];
        internal readonly string Kind;
        internal readonly int Count, Rated, RatedWorks;
        internal readonly decimal? Average, Median;
        internal readonly TrailComparison[] Comparisons;

        internal TrailScores(string kind, TrailEntry[] entries, TrailEntry[] scored,
            TrailComparison[] comparisons, CancellationToken token)
        {
            Kind = kind;
            var histogram = new int[101];
            decimal total = 0;
            foreach (var x in entries)
            {
                token.ThrowIfCancellationRequested();
                if (kind != null && x.Kind != kind) continue;
                Count++;
                if (!x.Score.HasValue) continue;
                Bands[x.Band]++;
                Points[x.Point]++;
                total += x.Score.Value;
                histogram[(int)(x.Score.Value * 10)]++;
                Rated++;
            }
            if (Rated > 0)
            {
                Average = total / Rated;
                decimal RankedScore(int rank)
                {
                    for (int i = 0; i < histogram.Length; i++)
                        if ((rank -= histogram[i]) < 0) return i / 10m;
                    throw new InvalidOperationException();
                }
                Median = (RankedScore((Rated - 1) / 2) + RankedScore(Rated / 2)) / 2;
            }
            RatedWorks = kind == null ? scored.Length : scored.Count(x => x.Kind == kind);
            Comparisons = comparisons;
        }
    }

    internal sealed class TrailSummary
    {
        internal const int All = 0, Undated = -1;
        internal static readonly string[] BandNames = { "0–1.9", "2–3.9", "4–5.9", "6–7.9", "8–10" };
        internal readonly bool ByExperience, JoinCredits;
        internal readonly string Kind;
        internal readonly int Year;
        internal readonly int[] Years, KindCounts;
        internal int[] Bands => Scores.Bands;
        internal int[] Points => Scores.Points;
        internal static string PointName(int i) => i == 10 ? "10" : $"{i}–{i}.9";
        internal readonly TrailYear[] Timeline;
        internal readonly TrailEntry[] Entries, Highlights, HighlightsByKind;
        internal readonly TrailGroup[] Creators, Forms, Stages;
        internal readonly Dictionary<DateTime, int> Days;
        internal readonly int WorkCount, AgainCount, WithText, MonthCount, ExactCount, LongestStreak;
        internal readonly int PreviousCount, PreviousWorks, Unplaced;
        internal readonly decimal? PreviousAverage;
        internal readonly TrailScores Scores;
        internal readonly TrailScores[] ScoresByKind;
        internal TrailScores ScoresFor(string kind) => kind == null || Kind != null ? Scores :
            ScoresByKind.First(x => x.Kind == kind);
        internal int Rated => Scores.Rated;
        internal int RatedWorks => Scores.RatedWorks;
        internal decimal? Average => Scores.Average;
        internal decimal? Median => Scores.Median;
        internal TrailComparison[] Comparisons => Scores.Comparisons;
        internal string Basis => ByExperience ? "体验时间" : "记录时间";
        internal string Period => YearText(Year);
        internal static string YearText(int year) => year == All ? "全部时间" : year == Undated ? "未定年份" : year + "年";
        internal TrailDate Date(TrailEntry entry) => entry.Date(ByExperience);
        internal IEnumerable<TrailGroup> Favorites(string kind, bool byCount)
        {
            var groups = Creators.Where(g => g.Kind == kind);
            return byCount ? groups : groups.Where(g => g.RatedWorks > 0)
                .OrderByDescending(g => g.Mean).ThenByDescending(g => g.RatedWorks)
                .ThenBy(g => g.Name, StringComparer.Ordinal);
        }

        internal static string Creator(Work w) => Data.Filled(w.Creator) ? w.Creator.Trim() :
            Data.Filled(w.Discovered?.By) ? w.Discovered.By.Trim() : w.External?.Item?.Who?.Trim();
        internal static string Form(Work w) => WorkTypes.Of(w) ?? WorkTypes.Unknown;

        internal string CreatorCaption(Work work)
        {
            var raw = Creator(work);
            if (!JoinCredits || !Data.Filled(raw)) return raw;
            var names = Catalog.CreditNames(raw);
            var labels = names.Select(n => Catalog.CreditHeading(n, work.Kind)).ToArray();
            return labels.SequenceEqual(names) ? raw : string.Join("、", labels.Distinct(StringComparer.OrdinalIgnoreCase));
        }

        // Count explicit co-credits once per work. Keep bands like AC/DC and names
        // written as "surname, given name" intact. A shared spelling is not an identity.
        internal static IEnumerable<string> Credits(Work work) => Catalog.CreditNames(Creator(work));

        internal TrailSummary(IReadOnlyList<TrailEntry> all, bool experience, int year, string kind,
            CancellationToken token = default, bool joinCredits = true)
        {
            ByExperience = experience;
            JoinCredits = joinCredits;
            Kind = kind;
            var years = all.Select(x => Date(x).Year).Distinct().OrderByDescending(y => y)
                .Select(y => y == 0 ? Undated : y).ToList();
            years.Insert(0, All);
            Years = years.ToArray();
            Year = years.Contains(year) ? year : All;
            var chosen = new List<TrailEntry>();
            var kinds = new HashSet<Work>[Data.Kinds.Length];
            for (int i = 0; i < kinds.Length; ++i) kinds[i] = new HashSet<Work>();
            var days = new Dictionary<DateTime, int>();
            var previousWorks = new HashSet<Work>();
            decimal previousTotal = 0;
            int previousRated = 0;
            foreach (var x in all)
            {
                token.ThrowIfCancellationRequested();
                var date = Date(x);
                bool matches = kind == null || x.Kind == kind;
                if (matches && date.Year == 0) Unplaced++;
                if (matches && Year > 1 && date.Year == Year - 1)
                {
                    PreviousCount++;
                    previousWorks.Add(x.Work);
                    if (x.Score.HasValue) { previousTotal += x.Score.Value; previousRated++; }
                }
                if (Year != All && date.Year != (Year == Undated ? 0 : Year)) continue;
                kinds[Array.IndexOf(Data.Kinds, x.Kind)].Add(x.Work);
                if (!matches) continue;
                chosen.Add(x);
                if (x.Again) AgainCount++;
                if (x.HasText) WithText++;
                if (date.Month > 0) MonthCount++;
                if (!date.Exact) continue;
                ExactCount++;
                var key = date.CalendarDay;
                days.TryGetValue(key, out var count);
                days[key] = count + 1;
            }
            Entries = chosen.ToArray();
            KindCounts = kinds.Select(s => s.Count).ToArray();
            WorkCount = kind == null ? KindCounts.Sum() : KindCounts[Array.IndexOf(Data.Kinds, kind)];
            PreviousWorks = previousWorks.Count;
            if (previousRated > 0) PreviousAverage = previousTotal / previousRated;
            Days = days;
            int streak = 0;
            DateTime? previous = null;
            foreach (var day in days.Keys.OrderBy(t => t))
            {
                streak = previous.HasValue && (day - previous.Value).Days == 1 ? streak + 1 : 1;
                LongestStreak = Math.Max(streak, LongestStreak);
                previous = day;
            }
            token.ThrowIfCancellationRequested();
            Timeline = Entries.Where(x => Date(x).Year > 0).GroupBy(x => Date(x).Year)
                .OrderByDescending(g => g.Key).Select(g => new TrailYear(g.Key, g, experience)).ToArray();
            var perWork = Entries.GroupBy(x => x.Work).ToArray();
            var credits = new Dictionary<(string, string), string>();
            var creators = new Dictionary<string, List<TrailEntry>>(StringComparer.OrdinalIgnoreCase);
            var spellings = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var work in perWork)
            {
                token.ThrowIfCancellationRequested();
                var w = work.Key;
                var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var credit in Credits(w))
                {
                    if (!credits.TryGetValue((w.Kind, credit), out var name))
                        credits[(w.Kind, credit)] = name = joinCredits ? Catalog.CreditHeading(credit, w.Kind) : credit;
                    var key = w.Kind + "|" + name;
                    if (!creators.TryGetValue(key, out var group))
                    {
                        creators[key] = group = new List<TrailEntry>();
                        spellings[key] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    }
                    spellings[key].Add(credit);
                    if (added.Add(key)) group.AddRange(work);
                }
            }
            Creators = Ranked(creators.Select(kv =>
            {
                var written = spellings[kv.Key].OrderBy(name => name, StringComparer.Ordinal).ToArray();
                string name = kv.Key.Substring(kv.Key.IndexOf('|') + 1);
                return new TrailGroup(name, kv.Value[0].Kind, kv.Value, written);
            }));
            Forms = Ranked(Entries.GroupBy(x => new { x.Kind, Name = Form(x.Work) }).Select(g =>
                new TrailGroup(g.Key.Name, g.Key.Kind, g)));
            Stages = Entries.Where(x => x.Experienced.Year == 0 && Data.Filled(x.When))
                .GroupBy(x => x.When).Select(g => new TrailGroup(g.Key, null, g))
                .OrderByDescending(g => g.Rows.Length).ThenBy(g => g.Name, StringComparer.Ordinal).ToArray();
            token.ThrowIfCancellationRequested();
            // Comparisons and highlights use the last scored journal entry per work
            // within the current filter. Other score statistics include each entry.
            var scored = perWork.Select(g => g.LastOrDefault(x => x.Score.HasValue)).Where(x => x != null).ToArray();
            TrailEntry[] Best(IEnumerable<TrailEntry> pool, int count) => pool.OrderByDescending(x => x.Score)
                .ThenByDescending(x => Date(x).SortKey).ThenBy(x => x.Work.Title, StringComparer.Ordinal).Take(count).ToArray();
            Highlights = Best(scored, 3);
            HighlightsByKind = Data.Kinds.SelectMany(k => Best(scored.Where(x => x.Kind == k), 1)).ToArray();
            var comparisons = TrailComparison.From(scored, Data.Today, token);
            Scores = new TrailScores(kind, Entries, scored, comparisons, token);
            ScoresByKind = kind != null ? new[] { Scores } : Data.Kinds.Select(k =>
                new TrailScores(k, Entries, scored, comparisons.Select(c => c.ForKind(k, token))
                    .Where(c => c.Rows.Count > 0).OrderByDescending(c => c.Rows.Count)
                    .ThenBy(c => c.Site, StringComparer.Ordinal).ToArray(), token)).ToArray();
        }

        static TrailGroup[] Ranked(IEnumerable<TrailGroup> source) => source
            .OrderByDescending(g => g.Works).ThenByDescending(g => g.Rows.Length)
            .ThenBy(g => g.Name, StringComparer.Ordinal).ThenBy(g => g.Kind, StringComparer.Ordinal).ToArray();
    }
}
