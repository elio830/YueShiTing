using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Controls;

namespace Journal
{
    partial class Desk
    {
        // A save rebuilds the detail panel. Carry its return path only across
        // that same-work refresh, without keeping a discarded page alive.
        sealed class DetailReturn
        {
            internal string Id, Label;
            internal int Ordinal, Generation, Earlier = -1;
            internal Action Back;
        }
        DetailReturn pendingDetail;
        ConditionalWeakTable<DockPanel, DetailReturn> detailRoutes;
        DetailReturn TakeDetailReturn(Work work, DockPanel root)
        {
            var route = pendingDetail;
            pendingDetail = null;
            if (route == null && detailRoutes != null && page.Content is DockPanel previous)
                detailRoutes.TryGetValue(previous, out route);
            if (route == null || route.Id != work.Id || route.Generation != libraryGeneration) return null;
            int earlier = work.Experiences?.Count ?? 0;
            if (route.Earlier >= 0 && earlier > route.Earlier) route.Ordinal = earlier;
            route.Earlier = earlier;
            if (detailRoutes == null) detailRoutes = new ConditionalWeakTable<DockPanel, DetailReturn>();
            detailRoutes.Add(root, route);
            return route;
        }

        // Keep the history index as well as the work ID so a repeat screening
        // opens that specific journal entry even after the user has edited it.
        void OpenEntryDetail(TrailEntry entry, int generation, string label, Action back)
        {
            string id=entry.Work.Id;
            if(generation!=libraryGeneration || !lib.Works.Any(w=>w.Id==id))
            {
                Notify("这部作品已不在作品库中。");
                return;
            }
            pendingDetail = new DetailReturn
            {
                Id=id, Generation=generation, Ordinal=entry.Ordinal, Back=back, Label=label
            };
            try { ShowDetail(id); }
            finally { pendingDetail=null; }
        }
    }
}
