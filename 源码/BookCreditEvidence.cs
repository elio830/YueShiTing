using System;
using System.Collections.Generic;
using System.Linq;

namespace Journal
{
    static partial class Catalog
    {
        // A romanized short author name alone is not proof of authorship.
        // The caller has already matched the complete byline. This optional
        // second check reads only signed, embedded books, never search history,
        // guesses, translated aliases, imported charts or the user's library.
        sealed class BookCreditEvidence
        {
            readonly Dictionary<CreatorHit,List<(string Wiki,string Ol)>> works=
                new Dictionary<CreatorHit,List<(string Wiki,string Ol)>>();
            readonly Dictionary<string,CreatorHit> owners=new Dictionary<string,CreatorHit>(StringComparer.OrdinalIgnoreCase);

            internal BookCreditEvidence()
            {
                foreach(var pair in bookAuthors.Value)
                    foreach(var row in pair.Value)Add(pair.Key,row.Item?.Wikidata,row.Item?.Ol,row.Title,row.Local);
                // Avoid materializing the full 43k-work catalog when the user
                // opens statistics before their first discovery search.
                var headers=creditHeaders.Value;
                using(var reader=ReadPersonCredits())
                {
                    int index=0;
                    CreatorHit author=null;
                    string line;
                    while((line=reader.ReadLine())!=null)
                    {
                        if(line=="@" || line.StartsWith("@\t",StringComparison.Ordinal)){author=headers[index++];continue;}
                        if(author?.Kind!="书籍" || !line.StartsWith("+\t",StringComparison.Ordinal))continue;
                        var a=line.Split(creditColumns);
                        if(a.Length>=6)Add(author,a[1],a[2],a[4],a[5]);
                    }
                }
            }

            void Add(CreatorHit author,string wiki,string ol,string title,string chinese)
            {
                if(!creditWikidataId.IsMatch(wiki??""))wiki=null;
                if(!authorWorkId.IsMatch(ol??""))ol=null;
                if(wiki==null && ol==null)return;
                if(!works.TryGetValue(author,out var list))works.Add(author,list=new List<(string,string)>());
                list.Add((wiki,ol));
                Register(author,title);
                if(chinese!=title && ChineseTitles.Chinese(chinese))Register(author,chinese);
            }

            void Register(CreatorHit author,string title)
            {
                if(!Data.Filled(title))return;
                title=title.Trim();
                int han=0,letters=0;
                foreach(char c in title)
                {
                    if(c>='\u3400' && c<='\u9fff')han++;
                    if(char.IsLetterOrDigit(c))letters++;
                }
                if(han<4 && letters<7)return;
                if(!owners.TryGetValue(title,out var prior))owners.Add(title,author);
                else if(prior!=author)owners[title]=null;
            }

            internal bool Check(CreatorHit author,string wiki,string ol,string[] titles)
            {
                if(!works.TryGetValue(author,out var signed))return false;
                if(Data.Filled(wiki) || Data.Filled(ol))
                    return signed.Any(p=>(!Data.Filled(wiki) || wiki==p.Wiki) && (!Data.Filled(ol) || ol==p.Ol));
                bool match=false;
                foreach(var name in titles)
                {
                    if(!Data.Filled(name))continue;
                    var text=name.Trim();
                    if(text.Length>2 && text[0]=='《' && text[text.Length-1]=='》')text=text.Substring(1,text.Length-2);
                    if(!owners.TryGetValue(text,out var owner))continue;
                    if(owner!=author)return false;
                    match=true;
                }
                return match;
            }
        }
        static readonly Lazy<BookCreditEvidence> bookEvidence=new Lazy<BookCreditEvidence>(()=>new BookCreditEvidence());

        internal static bool ConfirmedBookCredit(CreatorHit hit,MatchItem item,string writtenTitle=null)
        {
            if(hit?.Kind!="书籍" || hit.LocalOnly || hit.Ambiguous || hit.ByTitle || item!=null && item.Kind!="书籍")return false;
            var known=KnownCreatorId(hit.Id,"书籍") ?? KnownCreatorId(hit.WikidataId,"书籍");
            if(known==null)return false;
            var wiki=item?.Wikidata;
            var ol=item?.Ol;
            if(item?.Key?.StartsWith("/wd/",StringComparison.Ordinal)==true)
            {
                if(Data.Filled(wiki) && item.Key!="/wd/"+wiki)return false;
                wiki=item.Key.Substring(4);
                if(!creditWikidataId.IsMatch(wiki))return false;
            }
            if(item?.Key?.StartsWith("/ol/",StringComparison.Ordinal)==true)
            {
                if(Data.Filled(ol) && item.Key!="/ol/"+ol)return false;
                ol=item.Key.Substring(4);
                if(!authorWorkId.IsMatch(ol))return false;
            }
            // Open Library edition IDs are not work IDs.
            if(Data.Filled(ol) && Is(ol,@"^OL[1-9]\d*M$"))ol=null;
            var titles=new[]{writtenTitle,item?.Name,item?.Original,item?.ChineseName};
            if(!Data.Filled(wiki) && !Data.Filled(ol) && !titles.Any(Data.Filled))return false;
            return bookEvidence.Value.Check(known,wiki,ol,titles);
        }
    }
}
