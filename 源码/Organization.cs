using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace Journal
{
    // Stored on the library, never on a catalog item that can be exported or sent
    // to a provider. Old backups have neither field and keep their original behavior.
    [DataContract]
    public sealed class WishPlan
    {
        [DataMember] public string Reason;
        [DataMember] public bool First;
    }

    [DataContract]
    public sealed class PersonalShelf
    {
        [DataMember] public string Id=Guid.NewGuid().ToString("N");
        [DataMember] public string Name {get;set;}
        [DataMember] public List<string> Entries=new List<string>();

        public override string ToString() => Name??"";

        internal PersonalShelf Copy() => new PersonalShelf { Id=Id,Name=Name,Entries=Entries.ToList() };
    }

    public partial class Library
    {
        // Plans belong to a particular wish. A search alias or changed ranking rule
        // must never detach a note or leak it to another edition. In memory use
        // the actual pick. Serialize its position in this same ordered snapshot.
        internal Dictionary<Pick,WishPlan> Plans=new Dictionary<Pick,WishPlan>();
        Dictionary<int,WishPlan> pendingPlans;

        [DataMember(Name="Plans",EmitDefaultValue=false)]
        Dictionary<int,WishPlan> PlanRows
        {
            get
            {
                if(Plans.Count==0)return null;
                var rows=new Dictionary<int,WishPlan>();
                for(int i=0;i<Wishes.Count;i++)
                    if(Plans.TryGetValue(Wishes[i],out var note))rows.Add(i,note);
                Data.Check(rows.Count==Plans.Count,"待体验计划与作品不一致。");
                return rows;
            }
            set { pendingPlans=value; }
        }

        [OnDeserialized]
        void RestorePlans(StreamingContext context)
        {
            if(pendingPlans==null)return;
            foreach(var pair in pendingPlans)
            {
                int i=pair.Key;
                Data.Check(Wishes!=null && i>=0 && i<Wishes.Count && Wishes[i]!=null,"备份中的待体验计划缺少原作品。");
                Plans.Add(Wishes[i],pair.Value);
            }
            pendingPlans=null;
        }

        [DataMember(EmitDefaultValue=false)] public List<PersonalShelf> Shelves=new List<PersonalShelf>();

        internal void ValidatePlanning(HashSet<string> works)
        {
            Data.Check(Plans!=null && Shelves!=null,"私人选集或待体验计划无效。");
            if(Plans.Count>0)
            {
                var wishes=new HashSet<Pick>(Wishes);
                foreach(var row in Plans)
                    Data.Check(wishes.Contains(row.Key) && row.Value!=null && (row.Value.Reason?.Length??0)<=240,"待体验备注不完整。");
            }
            var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var titles=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var shelf in Shelves)
            {
                Data.Check(shelf!=null && Guid.TryParseExact(shelf.Id,"N",out _) && ids.Add(shelf.Id) &&
                    ShelfTitle(shelf.Name) && titles.Add(shelf.Name.Trim()) && shelf.Entries!=null &&
                    shelf.Entries.All(works.Contains) && shelf.Entries.Distinct(StringComparer.OrdinalIgnoreCase).Count()==shelf.Entries.Count,
                    "私人选集名称或作品清单无效。");
            }
        }

        internal static bool ShelfTitle(string name) => Data.Filled(name) && name.Length<=40 && !name.Any(char.IsControl);

        internal WishPlan Plan(Pick p)
        {
            if(Plans.Count>0 && p!=null && Plans.TryGetValue(p,out var row))return row;
            return null;
        }

        internal void Plan(Pick p,bool first,string note)
        {
            note=(note??"").Trim();
            Data.Check(p!=null && Wishes.Contains(p),"该作品已经移出待体验。");
            Data.Check(note.Length<=240,"备注请保留在240字以内。");
            if(!first && note.Length==0)Plans.Remove(p);
            else Plans[p]=new WishPlan{ First=first, Reason=note };
        }

        internal int RemoveWishes(Predicate<Pick> matches)
        {
            int count=Wishes.RemoveAll(matches);
            if(count!=0 && Plans.Count>0)
            {
                var current=new HashSet<Pick>(Wishes);
                foreach(var key in Plans.Keys.Where(k=>!current.Contains(k)).ToList()) Plans.Remove(key);
            }
            return count;
        }

        internal PersonalShelf NewShelf(string title)
        {
            title=title?.Trim();
            Data.Check(ShelfTitle(title),"选集名请填写1至40个字。");
            Data.Check(!Shelves.Any(x=>string.Equals(x.Name,title,StringComparison.OrdinalIgnoreCase)),"已有同名选集。");
            var shelf=new PersonalShelf{Name=title};
            Shelves.Add(shelf);
            return shelf;
        }
    }
}
