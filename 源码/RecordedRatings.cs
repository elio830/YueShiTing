using System;
using System.Collections.Generic;
using System.Linq;

namespace Journal
{
    partial class Desk
    {
        internal Rating PriorSourceScore(string site, MatchItem item) =>
            Catalog.RecordedSourceScore(lib.Works, site, item);
    }

    static partial class Catalog
    {
        // Display only. Never copy a prior entry's score into another work, the search
        // index, or an outgoing catalog query. Only an identical source page is evidence.
        internal static Rating RecordedSourceScore(IEnumerable<Work> works, string site, MatchItem target)
        {
            if (target==null || works==null || site!="豆瓣" && site!="Rate Your Music") return null;
            string page = site=="豆瓣" ? DbPage(target,target.Douban) : RymPage(target.Rym);
            if (page==null) return null;
            Rating best=null;
            bool disagreement=false;
            foreach (var work in works)
            {
                var saved=work.External;
                if (saved?.Item==null || work.Kind!=target.Kind || saved.Item.Kind!=target.Kind ||
                    saved.ReferenceEdition || saved.Scores==null) continue;
                foreach (var score in saved.Scores)
                {
                    if (score?.Site!=site || score.Url!=page || score.Value<0 || score.Value>score.Scale ||
                        score.Scale!=(site=="豆瓣"?10:5) || !Data.Day(score.Date) ||
                        Data.Filled(score.Edition) || String.CompareOrdinal(score.Date,Data.Today)>0) continue;
                    if (WorkTypes.ConflictingForms(target.Kind,WorkTypes.FromMatch(saved.Item),WorkTypes.FromMatch(target)) ||
                        LinkConflict(saved.Item,target) || SourcePage(saved,site)!=page) continue;
                    var order=best==null ? 1 : String.CompareOrdinal(score.Date,best.Date);
                    if (order>0) { best=score; disagreement=false; }
                    else if (order==0 && best.Value!=score.Value) disagreement=true;
                }
            }
            return disagreement ? null : best;
        }
    }
}

