using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Journal
{
    static partial class Catalog
    {
        // Treat a pasted address exclusively as a source of a typed ID. Neither the
        // address, slug nor its query parameters are ever passed to a provider.
        internal static bool TryCreatorReference(string raw,out string id,out string kind)
        {
            id=kind=null;
            if(string.IsNullOrWhiteSpace(raw) || raw.Length>2048)return false;
            if(!raw.Any(char.IsDigit) && !raw.StartsWith("MB",StringComparison.OrdinalIgnoreCase) && !raw.Contains("/"))return false;
            var text=raw.Trim();
            if(text.Contains("/") || text.Contains("?") || text.Contains("#"))
            {
                if(text.Contains("\\") || text.Any(char.IsControl))return false;
                var path=text.Split('?','#')[0];
                if(path.Contains("/.") || path.Contains("@"))return false;
                const string prefix=@"^(?:(?:https?:)?//)?";
                var author=G(path,prefix+@"openlibrary\.org/authors/(OL[1-9][0-9]{0,12}A)(?:/[^/\s]+)?/?$");
                var artist=G(path,prefix+@"musicbrainz\.org/artist/([0-9a-f-]{36})/?$");
                var entity=G(path,prefix+@"(?:www\.)?wikidata\.org/(?:wiki|entity)/(Q[1-9][0-9]{0,12})/?$");
                if(Data.Filled(entity)){id=entity.ToUpperInvariant();return true;}
                text=Data.Filled(artist)?"MB"+artist:author;
            }
            text=text.ToUpperInvariant();
            // Very short bare forms are also titles and artist names. Accept them only
            // when the local directory identifies the person (for example Q42).
            if(Is(text,@"^Q[1-9][0-9]{0,12}$") && (text.Length>=4 || Data.Kinds.Any(k=>KnownCreatorId(text,k)!=null)))
            {id=text;return true;}
            if(Is(text,@"^OL[1-9][0-9]{0,12}A$")){id=text;kind="书籍";return true;}
            if(!Is(text,@"^MB(?:[A-F0-9]{32}|[A-F0-9-]{36})$") ||
                !Guid.TryParseExact(text.Substring(2),text.Length==34?"N":"D",out var mb) || mb==Guid.Empty)return false;
            id="MB"+mb.ToString("N");kind="音乐";return true;
        }

        static bool CreatorLink(string raw)=>Is(raw,@"(?i)://|^\s*(?:www\.|//|(?:[a-z0-9-]+\.)+[a-z]{2,}/)|^\s*(?:OL\d+A|Q\d{3,}|MB[a-f0-9-]{32,})[?#]");

        static bool HasCreatorId(CreatorHit h,string id)=>
            id==h.Id || id==h.WikidataId || id==h.MusicBrainzId || (h.OpenLibraryIds?.Contains(id)??false);

        internal static List<CreatorHit> LocalCreatorReference(string raw,string kind)
        {
            var hits=new List<CreatorHit>();
            if(!TryCreatorReference(raw,out var id,out var media) || kind!=null && media!=null && kind!=media)return hits;
            foreach(var k in Data.Kinds.Where(x=>kind==null || x==kind))
            {
                if(media!=null && k!=media)continue;
                var h=KnownCreatorId(id,k);
                if(h!=null)hits.Add(h);
            }
            lock(creditLock)
            {
                OpenCreditCache();
                foreach(var p in pages.Values.Select(page=>page.Person))
                {
                    if((kind!=null && p.Kind!=kind) || (media!=null && p.Kind!=media) || !HasCreatorId(p,id))continue;
                    var n=hits.FindIndex(h=>SamePerson(h,p));
                    if(n<0)hits.Add(p);else hits[n]=MergePerson(hits[n],p);
                }
            }
            return hits.Select(ReferenceHit).ToList();
        }

        static CreatorHit ReferenceHit(CreatorHit person)
        {
            var hit=Data.Copy(person);
            hit.ByReference=true;
            return hit;
        }

        internal static async Task<List<CreatorHit>> CreatorReference(string raw,string kind,CancellationToken token,SearchReport report=null)
        {
            token.ThrowIfCancellationRequested();
            var local=LocalCreatorReference(raw,kind);
            if(local.Count!=0 || PublicOptions.Offline || !TryCreatorReference(raw,out var id,out var media) ||
                kind!=null && media!=null && kind!=media)return local;
            var previous=searchReport.Value;searchReport.Value=report??previous;
            try
            {
                var rows=await Within(9,token,ct=>ReferencedPeople(id,media,kind,ct)).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                foreach(var h in rows.Where(h=>HasCreatorId(h,id) && SafeCreator(h)))
                {
                    RememberCredits(h,new List<Pick>(),identityOnly:true);
                    local.Add(ReferenceHit(h));
                }
                return local;
            }
            finally{searchReport.Value=previous;}
        }

        static async Task<List<CreatorHit>> ReferencedPeople(string id,string media,string kind,CancellationToken token)
        {
            var people=new List<CreatorHit>();
            if(media=="书籍")
            {
                if(!PublicOptions.Enabled("openlibrary.org"))return people;
                var row=await DirectoryJson("https://openlibrary.org/authors/"+id+".json",token).ConfigureAwait(false);
                if(AuthorKey(S(row,"key"))==id && OpenAuthor(row) is CreatorHit author)people.Add(author);
            }
            else if(media=="音乐")
            {
                if(!PublicOptions.Enabled("musicbrainz.org"))return people;
                var mb=Guid.ParseExact(id.Substring(2),"N");
                var row=await MusicBrainz("artist/"+mb.ToString("D")+"?inc=aliases&fmt=json",token).ConfigureAwait(false);
                if(Guid.TryParseExact(S(row,"id"),"D",out var returned) && returned==mb && Data.Filled(S(row,"name")))
                    people.Add(new CreatorHit{Kind=media,Id=id,MusicBrainzId=id,Name=S(row,"name"),Original=S(row,"sort-name"),
                        Aliases=Rows(row,"aliases").Select(a=>S(a,"name")).Where(Data.Filled).Distinct().Take(60).ToArray(),
                        Info=string.Join(" · ",new[]{"MusicBrainz",S(row,"type"),S(row,"country"),S(row,"disambiguation")}.Where(Data.Filled))});
            }
            else if(PublicOptions.Enabled("www.wikidata.org"))
            {
                var rows=await PersonEntities(new[]{id},"zh",token).ConfigureAwait(false);
                foreach(var k in Data.Kinds.Where(x=>kind==null || x==kind))people.AddRange(WikiCreators(rows,k));
            }
            return people;
        }
    }
}
