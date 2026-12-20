using System;
using System.Collections.Generic;
using System.Linq;

namespace Journal
{
    static partial class Catalog
    {
        static readonly Lazy<ILookup<string,Pick>> identifiedFilms = new Lazy<ILookup<string,Pick>>(() =>
            Shelves.Builtin.SelectMany(s=>s.Rows).Select(r=>r.Value)
                .Where(p=>p.Kind=="影视" && Is(p.Imdb,@"^tt\d{6,12}$"))
                .SelectMany(p=>new[]{p.Title,p.Local}.Where(Data.Filled).Select(SearchKey).Distinct(),(p,title)=>new{p,title})
                .ToLookup(x=>x.title,x=>x.p));

        internal static MatchItem CompleteChartFilm(Pick pick,MatchItem item)
        {
            if(item.Kind!="影视" || WorkTypes.FromMatch(item)==WorkTypes.Musical ||
                !Is(item.Year,@"^\d{4}$") || !Data.Filled(item.Who))return item;
            var credits=CreatorKeys(item.Who);
            var candidates=new[]{pick.Title,pick.Local}.Concat(Titles(item)).Where(Data.Filled).Select(SearchKey).Distinct()
                .SelectMany(title=>identifiedFilms.Value[title]).Distinct()
                .Where(p=>p.Year==item.Year && CreatorKeys(p.By).Intersect(credits).Any() &&
                    (!Data.Filled(item.Imdb)||p.Imdb==item.Imdb)).ToList();
            var ids=candidates.Select(p=>p.Imdb).Distinct().Take(2).ToList();
            if(ids.Count!=1)return item;
            var pages=candidates.Select(p=>DbPage(item,p.Url)).Where(Data.Filled).Distinct().Take(2).ToList();
            if(Data.Filled(item.Douban) && pages.Count==1 && item.Douban!=pages[0])return item;
            var linked=Data.Copy(item);
            linked.Imdb=ids[0];
            if(!Data.Filled(linked.Douban) && pages.Count==1)linked.Douban=pages[0];
            linked.Aliases=Titles(item).Concat(candidates.SelectMany(p=>new[]{p.Title,p.Local})).Where(Data.Filled).Distinct().ToArray();
            return linked;
        }

        static readonly Lazy<ILookup<string, Pick>> chartEntries = new Lazy<ILookup<string, Pick>>(() =>
            Shelves.Public.SelectMany(s => s.Rows.Select(row => row.Value)).Where(p => p.Initial != null)
                .SelectMany(p => new[] { p.Imdb, p.Url, p.Kind == "书籍" ? LocalKey(p, p.Form) : null }
                    .Where(Data.Filled), (p, id) => new { p, id }).ToLookup(x => x.id, x => x.p));

        internal static string ArchiveLabel(Rating r)
        {
            if (r != null && Data.Filled(r.Via) && (r.Site == "豆瓣" || r.Site == "IMDb") &&
                Shelves.Public.Any(s => (s.ArchiveUrl ?? s.Url) == r.Via)) return "榜单快照";
            return RymArchiveLabel(r);
        }

        internal static void AddChartScores(Snapshot s)
        {
            var m = s.Item;
            if (m == null || (m.Kind != "影视" && m.Kind != "书籍")) return;
            foreach (var p in new[] { m.Imdb, m.Douban, m.Key }.Where(Data.Filled)
                .SelectMany(id => chartEntries.Value[id]).Distinct())
            {
                if (p.Kind != m.Kind || Data.Filled(p.Imdb) && Data.Filled(m.Imdb) && p.Imdb != m.Imdb) continue;
                if (p.Initial.Site == "豆瓣" && Data.Filled(m.Douban) && m.Douban != p.Url) continue;
                MergeScore(s, Data.Copy(p.Initial));
            }
        }

        internal static MatchItem ChartItem(Pick p)
        {
            if (p.Album && Data.Filled(p.By) && DbPage(new MatchItem { Kind = p.Kind }, p.Url) == null)
                return LocalItem(p);
            if (p.Kind=="音乐" || !p.PublishedLocalTitle && ArchiveLabel(p.Initial)==null) return null;
            var m=new MatchItem { Kind=p.Kind, Form=p.Form, Name=First(p.Local,p.Title), Original=p.Title,
                ChineseName=p.Local, Who=p.By, Year=p.Year, Imdb=p.Imdb };
            m.Douban=DbPage(m,p.Url);
            m.Key=m.Douban!=null ? "/douban/"+SiteHost(p.Kind)+"/"+new Uri(m.Douban).Segments.Last().TrimEnd('/') :
                Data.Filled(m.Imdb) ? "/imdb/"+m.Imdb : LocalKey(p,p.Form);
            return m;
        }
    }
}
