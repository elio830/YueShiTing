using System;
using System.Collections.Generic;
using System.Linq;

namespace Journal
{
    // On demand only. Group by a stable subject or an edition identifier; a common
    // title or a surname alone must never turn a different recording into a duplicate.
    internal sealed class LibraryIssue
    {
        internal const string Cover="缺封面", Score="缺平台分", Source="未关联", Check="待核对",
            Duplicate="疑似重复", Old="超过90天", Waiting="待补查", Unrated="未打分";
        internal static readonly string[] Views={"全部待整理",Cover,Score,Source,Check,Duplicate,Old,Waiting,Unrated};
        internal readonly Work Item;
        internal readonly List<string> Flags=new List<string>();
        internal readonly bool CanUpdate;
        internal string Pair;

        LibraryIssue(Work work,string cutoff)
        {
            Item=work;
            var info=work.External;
            CanUpdate=Desk.BatchLinked(work);
            if(info?.Thumbnail==null || info.Thumbnail.Length==0)Flags.Add(Cover);
            if((info?.Scores.Count??0)==0 && work.Ratings.Count==0)Flags.Add(Score);
            if(!CanUpdate && info?.ReferenceEdition!=true && !WorkTypes.IsMusical(work))Flags.Add(Source);
            if(info?.ReferenceEdition==true || info?.Pending==true || Data.Filled(info?.Status) ||
                info?.Item!=null && WorkTypes.ConflictingForms(work.Kind,WorkTypes.Of(work),WorkTypes.FromMatch(info.Item)))Flags.Add(Check);
            if(Data.Day(info?.Date) && string.CompareOrdinal(info.Date,cutoff)<0)Flags.Add(Old);
            if(work.ChartLookupQueued && Desk.HasPublicSource(work))Flags.Add(Waiting);
            if(!work.Score.HasValue)Flags.Add(Unrated);
        }

        internal bool ShouldUpdate => CanUpdate && !Item.ChartLookupQueued &&
            (Flags.Contains(Cover) || Flags.Contains(Score) || Flags.Contains(Old) || Flags.Contains(Check));

        static string Identity(Work w)
        {
            var m=w.External?.Item ?? w.Discovered?.Item;
            if(w.External?.ReferenceEdition==true)return null;
            string key=null;
            if(w.Kind=="书籍")
            {
                var isbn=Catalog.EditionIsbn(m?.Isbn);
                if(Data.Filled(isbn))key="ISBN "+isbn;
                else if(Data.Filled(m?.Douban))key="豆瓣 "+m.Douban;
                else if(m!=null && (m.Key.StartsWith("/edition/") || m.Key.StartsWith("/ebook/") || Catalog.NeoKey(m.Key,"书籍")))key=m.Key;
            }
            else if(w.Kind=="影视" && Data.Filled(m?.Imdb??w.Discovered?.Imdb))key="IMDb "+(m?.Imdb??w.Discovered.Imdb);
            else if(Data.Filled(m?.Douban))key="豆瓣 "+m.Douban;
            else if(m!=null && !Catalog.DirectoryOnly(m) && !m.Key.StartsWith("/local/"))key=m.Key;
            if(key==null)return null;
            return w.Kind+" · "+(WorkTypes.Of(w)??"")+" · "+key;
        }

        internal static List<LibraryIssue> Inspect(IReadOnlyList<Work> works)
        {
            var cutoff=DateTime.Today.AddDays(-90).ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
            var result=works.Select(x=>new LibraryIssue(x,cutoff)).ToList();
            foreach(var group in result.GroupBy(x=>Identity(x.Item)))
            {
                if(group.Key==null || group.Count()<2)continue;
                foreach(var item in group)
                {
                    item.Flags.Insert(0,Duplicate);
                    item.Pair=group.Key;
                }
            }
            return result.Where(x=>x.Flags.Count>0).ToList();
        }
    }
}
