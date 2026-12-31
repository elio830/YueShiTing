using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Journal
{
    static partial class Catalog
    {
        // Reference translations are display/search hints only. They never identify an
        // edition, enter MatchItem.Name, or supply evidence for ratings and deduplication.
        sealed class NameHint
        {
            internal string Kind, Wiki, ProviderId, Text;
        }
        static readonly Lazy<Dictionary<string,NameHint>> referenceNames = new Lazy<Dictionary<string,NameHint>>(() =>
        {
            var map=new Dictionary<string,NameHint>();
            using(var reader=new StreamReader(typeof(Catalog).Assembly.GetManifestResourceStream("TitleHints")))
            {
                string line;
                while((line=reader.ReadLine())!=null)
                {
                    if(line.Length==0 || line[0]=='#')continue;
                    var a=line.Split('\t');
                    if(a.Length!=4 || !ChineseTitles.Chinese(a[3]))continue;
                    var row=new NameHint { Kind=a[0], Wiki=a[1], ProviderId=a[2], Text=a[3] };
                    foreach(var id in new[]{row.Wiki,row.ProviderId})
                        if(Data.Filled(id))
                        {
                            if(!map.TryGetValue(id,out var prior))map.Add(id,row);
                            else if(prior!=null && (prior.Kind!=row.Kind || prior.Text!=row.Text))map[id]=null;
                        }
                }
            }
            return map;
        });

        internal static string TitleHint(Pick p)
        {
            if(p==null || p.Kind!="书籍" && p.Kind!="影视")return null;
            if(p.Kind=="书籍")
            {
                var b=BookRow(p);
                if(b!=null && b.Reference)return b.Name;
            }
            string wiki=p.Item?.Wikidata, id=p.Item?.Ol;
            if(p.Kind=="影视" && !FilmIds(p,out id,out wiki))return null;
            const string prefix="https://www.wikidata.org/wiki/";
            if(p.Url?.StartsWith(prefix,StringComparison.Ordinal)==true)
            {
                string linked=p.Url.Substring(prefix.Length);
                if(Data.Filled(wiki) && wiki!=linked)return null;
                wiki=linked;
            }
            if(!Data.Filled(id) && !Data.Filled(wiki))return null;
            if(!referenceNames.Value.TryGetValue(Data.Filled(wiki)?wiki:id,out var row) || row==null ||
               row.Kind!=p.Kind || Data.Filled(wiki) && row.Wiki!=wiki ||
               Data.Filled(id) && Data.Filled(row.ProviderId) && row.ProviderId!=id)return null;
            return row.Text;
        }

        static void AttachTitleHint(Pick p)
        {
            if(ChineseTitles.Chinese(p.Local) || ChineseTitles.Chinese(p.Title) || p.PublishedLocalTitle)return;
            var hint=TitleHint(p);
            if(hint!=null && !WorkAliases(p).Contains(hint))
                p.DirectoryAliases=WorkAliases(p).Concat(new[]{hint}).ToArray();
        }
    }
}
