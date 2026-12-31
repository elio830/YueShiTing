using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows;
using static Journal.UI;

namespace Journal
{
    [DataContract]
    public class Experience
    {
        [DataMember] public string Date, RecordedAt, Impression, Notes;
        [DataMember(EmitDefaultValue=false)] public bool Cinema, ReRelease;
        [DataMember(EmitDefaultValue=false)] public string RecordedOn;
        [DataMember] public decimal? Score;
        [DataMember(EmitDefaultValue=false)] public List<JournalAttachment> Attachments;
        internal static string Now => DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture);
        internal static string When(string value) => !Data.Filled(value) ? "未记录（旧记录）" : Data.Day(value) ? value : DateTimeOffset.Parse(value, CultureInfo.InvariantCulture).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        internal static string RecordedDay(string value) => !Data.Filled(value) ? "" : Data.Day(value) ? value : DateTimeOffset.Parse(value, CultureInfo.InvariantCulture).ToLocalTime().ToString("yyyy-MM-dd");
        internal static void Validate(string value)
        {
            DateTimeOffset parsed;
            Data.Check(value == null || DateTimeOffset.TryParseExact(value,"o",CultureInfo.InvariantCulture,DateTimeStyles.None,out parsed),"记录时间格式无效。");
        }
        internal static bool ValidTime(string value) => value == null || value.Length<=100 && !value.Any(char.IsControl);
        internal static string TimeLabel(string value) => Data.Filled(value) ? value : "未填写";
        internal static DateTime SortTime(Work w) => w.RecordedAt == null && w.RecordedOn == null ? DateTime.MinValue : DateTimeOffset.Parse(w.RecordedAt ?? w.RecordedOn,CultureInfo.InvariantCulture).UtcDateTime;
        internal static void Validate(Experience e)
        {
            Data.Check(e != null && ValidTime(e.Date) && Data.OwnScore(e.Score),"历史体验时间或评分无效。");
            Validate(e.RecordedAt); JournalMedia.Validate(e.Attachments);
            Data.Check(e.RecordedOn == null || Data.Day(e.RecordedOn),"记录日期格式无效。");
        }
        internal static IEnumerable<JournalAttachment> AllMedia(Work w) => (w.Attachments ?? new List<JournalAttachment>()).Concat((w.Experiences ?? new List<Experience>()).SelectMany(e=>e.Attachments ?? new List<JournalAttachment>()));
        internal static Experience Current(Work w) => new Experience{Cinema=w.Cinema,ReRelease=w.ReRelease,Date=w.Date,RecordedAt=w.RecordedAt,RecordedOn=w.RecordedOn,Impression=w.Impression,Notes=w.Notes,Score=w.Score,Attachments=w.Attachments};
        internal static Work Again(Work current)
        {
            var next=Data.Copy(current);
            if(next.Experiences==null)next.Experiences=new List<Experience>();
            next.Experiences.Add(Data.Copy(Current(current)));
            next.Cinema=next.ReRelease=false;
            next.Date="";next.RecordedAt=Now;next.RecordedOn=null;next.Score=null;next.Impression=null;next.Notes=null;next.Attachments=null;
            return next;
        }
        internal static void Edit(Window owner, Work w, int index, Action<Work> save)
        {
            var e=w.Experiences[index];
            var draft=new Work{Cinema=e.Cinema,ReRelease=e.ReRelease,Kind=w.Kind,Title=w.Title,Form=w.Form,Creator=w.Creator,Date=e.Date,RecordedAt=e.RecordedAt,RecordedOn=e.RecordedOn,Score=e.Score,Impression=e.Impression,Notes=e.Notes,Attachments=e.Attachments};
            Forms.LogExperience(owner,draft, result=>
            {
                var copy=Data.Copy(w);copy.Experiences[index]=Current(result);save(copy);
            }, historical:true);
        }
    }
}
