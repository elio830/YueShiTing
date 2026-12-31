namespace Journal
{
    // A screening belongs to a single journal entry. A re-release is a
    // screening, independent of the film's release year and viewing count.
    static class CinemaVisit
    {
        internal static bool Eligible(string kind, string form)
        {
            if (kind != "影视") return false;
            form = form?.Trim();
            var type = WorkTypes.Normalize(kind,form);
            return type != "电视剧" && type != "综艺" && type != WorkTypes.Musical &&
                form != "动画剧集" && form != "剧集 / 动画";
        }

        internal static void Validate(string kind, string form, bool cinema, bool reRelease)
        {
            Data.Check(!reRelease || cinema, "重映记录需要同时标记影院。");
            Data.Check(!cinema || Eligible(kind,form), "当前作品类别不适用影院标签。");
        }

        // Called only after confirming a manual change of category on an edit copy.
        internal static void ClearInvalid(Work w)
        {
            if (Eligible(w.Kind,w.Form)) return;
            w.Cinema=w.ReRelease=false;
            if (w.Experiences!=null)
                foreach (var e in w.Experiences) e.Cinema=e.ReRelease=false;
        }

        internal static string Label(bool cinema,bool reRelease) =>
            !cinema ? null : reRelease ? "影院 · 重映" : "影院";

        // In the library show the film's complete cinema history. In details,
        // display only the tags of the selected entry.
        internal static string Summary(Work w)
        {
            if (w.Kind!="影视") return null;
            if (w.Experiences==null || w.Experiences.Count==0) return Label(w.Cinema,w.ReRelease);
            int screenings=w.Cinema?1:0, returns=w.ReRelease?1:0;
            foreach(var entry in w.Experiences)
            {
                if(entry.Cinema) screenings++;
                if(entry.ReRelease) returns++;
            }
            return screenings==0 ? null : $"影院{screenings}场" + (returns==0 ? "" : $" · 重映{returns}场");
        }
    }
}
