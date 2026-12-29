using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Journal
{
    static partial class Catalog
    {
        // Validation, catalog normalization and the first source requests can all
        // run synchronously before Collect reaches an await. Keep them off WPF.
        internal static Task<Snapshot> ReadDetails(SearchReport report,MatchItem item,CancellationToken t,Action<Snapshot> update)
        {
            var copy=CopyCandidate(item);
            copy.ImdbChoices=(string[])item.ImdbChoices?.Clone();
            copy.VerifiedFilm=item.VerifiedFilm; // read-only identity evidence
            return Task.Run(()=>WithSources(report,()=>Collect(copy,t,update)),t);
        }

        // Only completed HTTP requests count as online responses. A shared request
        // can already be running, while a cached response may have no new traffic.
        internal static async Task<Snapshot> WithSources(SearchReport report,Func<Task<Snapshot>> lookup)
        {
            var prior=searchReport.Value;
            searchReport.Value=report;
            try { return await lookup().ConfigureAwait(false); }
            finally { searchReport.Value=prior; }
        }
    }

    static class LookupSummary
    {
        internal static string Brief(SearchReport report)
        {
            if(Data.Filled(report?.Responded))return "联网返回"+(Data.Filled(report.Reused)?" + 缓存":"");
            return Data.Filled(report?.Reused)?"复用缓存":"暂无新响应";
        }

        internal static string Ratings(SearchReport report,Snapshot snapshot)
        {
            string live=report?.Responded;
            if(Data.Filled(live))
            {
                var names=live.Split('、');
                string source=names.Length<=2 ? live : names[0]+"等"+names.Length+"个来源";
                return "联网返回 · "+source+(Data.Filled(report.Reused)?" + 缓存":"");
            }
            if(Data.Filled(report?.Reused))return "复用缓存 · 未收到新资料";
            return snapshot?.Scores?.Count>0 ? "本地资料 · 暂无新响应" : "暂无新响应";
        }

        internal static string Detail(SearchReport report,string day=null)
        {
            string online=report?.Responded, reused=report?.Reused;
            return string.Join("\n",new[]{
                Data.Filled(online)?"本次联网响应 · "+online:null,
                Data.Filled(reused)?"短时缓存 · "+reused:null,
                Data.Filled(day)?"本次核对 · "+day:null,
                report?.Note,
                "平台有响应也可能没有评分。每项分数以卡片上的来源和日期为准。"
            }.Where(Data.Filled));
        }
    }
}
