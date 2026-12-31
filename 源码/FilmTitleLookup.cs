using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace Journal
{
    static partial class Catalog
    {
        // A title shared by two releases is not a link. Index film names only by
        // an actual title ID and reject any conflicting second ID on a candidate.
        sealed class FilmName
        {
            internal string Wiki, Imdb, Name;
            internal string[] Other;
        }

        static readonly Lazy<Dictionary<string,string[]>> supplementalFilmNames = new Lazy<Dictionary<string,string[]>>(() =>
        {
            var supplemental = new Dictionary<string,string[]>();
            using (var stream = typeof(Catalog).Assembly.GetManifestResourceStream("FilmNames"))
            if (stream != null)
            using (var reader = new StreamReader(stream))
            {
                string row;
                while ((row=reader.ReadLine())!=null)
                {
                    if (row.Length==0 || row[0]=='#') continue;
                    var cells=row.Split('\t');
                    if (cells.Length>=2 && Is(cells[0],@"^tt[0-9]{6,12}$") && ChineseTitles.Chinese(cells[1]))
                        supplemental[cells[0]]=cells.Skip(1).Where(ChineseTitles.Chinese).Distinct().ToArray();
                }
            }

            return supplemental;
        });
        static string SupplementalFilmName(string imdb) =>
            Data.Filled(imdb) && supplementalFilmNames.Value.TryGetValue(imdb,out var names) ? names[0] : null;

        static readonly Lazy<Dictionary<string,FilmName>> filmNames = new Lazy<Dictionary<string,FilmName>>(() =>
        {
            var supplemental=supplementalFilmNames.Value;
            var result=new Dictionary<string,FilmName>();
            void Add(string key,FilmName row)
            {
                if (!Data.Filled(key)) return;
                if (!result.TryGetValue(key,out var old)) result[key]=row;
                else if (old!=null && (old.Wiki!=row.Wiki || old.Imdb!=row.Imdb)) result[key]=null;
                else if (old!=null && old.Name==null && row.Name!=null) result[key]=row;
            }
            // Read just film rows. Do not initialize the much larger creator,
            // book and music directories merely for a caption in the library.
            using (var reader=ReadPersonCredits())
            {
                bool films=false;
                string line;
                while ((line=reader.ReadLine())!=null)
                {
                    if (line.Length==0) continue;
                    if (line[0]=='@') { films=line.Split('\t').ElementAtOrDefault(2)=="影视";continue; }
                    if (!films || line[0]!='+') continue;
                    var c=line.Split('\t');
                    if (c.Length<6) continue;
                    string name=c[5];
                    string[] others=null;
                    if (!ChineseTitles.Chinese(name))
                    {
                        // A paired ID is still useful even when a film has no
                        // Chinese label yet. A missing name must remain missing.
                        name=null;
                        if (supplemental.TryGetValue(c[2],out var locales))
                        {
                            name=locales[0];
                            if (locales.Length>1) others=locales.Skip(1).ToArray();
                        }
                    }
                    var row=new FilmName { Wiki=c[1],Imdb=c[2],Name=name,Other=others };
                    Add(row.Imdb,row);
                    Add(row.Wiki,row);
                }
            }
            return result;
        });

        static bool FilmIds(Pick pick,out string imdb,out string wiki)
        {
            imdb=wiki=null;
            if (pick?.Kind!="影视" || WorkTypes.Normalize("影视",pick.Form)==WorkTypes.Musical ||
                pick.Item?.ImdbChoices!=null || pick.Item!=null && (pick.Item.Kind!="影视" ||
                WorkTypes.FromMatch(pick.Item)==WorkTypes.Musical || WorkTypes.ConflictingForms("影视",pick.Form,pick.Item.Form))) return false;
            var item=pick.Item;
            const string prefix="https://www.wikidata.org/wiki/";
            string direct = pick.Url?.StartsWith(prefix+"Q",StringComparison.Ordinal)==true
                ? pick.Url.Substring(prefix.Length) : null;
            var key=direct!=null && creditWikidataId.IsMatch(direct) ? "/wd/"+direct : pick.PageReference();
            string viaUrl=key?.StartsWith("/imdb/",StringComparison.Ordinal)==true ? key.Substring(6) : null;
            string viaKey=item?.Key?.StartsWith("/imdb/",StringComparison.Ordinal)==true ? item.Key.Substring(6) : null;
            string viaWikiKey=item?.Key?.StartsWith("/wd/",StringComparison.Ordinal)==true ? item.Key.Substring(4) : null;
            string viaWiki=key?.StartsWith("/wd/",StringComparison.Ordinal)==true ? key.Substring(4) : null;
            imdb=First(pick.Imdb,item?.Imdb,viaKey,viaUrl);
            wiki=First(item?.Wikidata,viaWiki,viaWikiKey);
            return (!Data.Filled(imdb) || Is(imdb,@"^tt[0-9]{6,12}$")) &&
                (!Data.Filled(wiki) || creditWikidataId.IsMatch(wiki)) &&
                (!Data.Filled(viaUrl) || viaUrl==imdb) && (!Data.Filled(viaKey) || viaKey==imdb) &&
                (!Data.Filled(item?.Imdb) || item.Imdb==imdb) && (!Data.Filled(viaWiki) || viaWiki==wiki) &&
                (!Data.Filled(viaWikiKey) || viaWikiKey==wiki);
        }

        static FilmName FindFilmName(string imdb,string wiki)
        {
            if (imdb.Length+wiki.Length==0) return null;
            if (!filmNames.Value.TryGetValue(First(imdb,wiki),out var row) || row==null ||
                imdb.Length>0 && row.Imdb!=imdb || wiki.Length>0 && row.Wiki!=wiki) return null;
            return row;
        }

        static FilmName FindFilmName(Pick p) => FilmIds(p,out var imdb,out var wiki) ? FindFilmName(imdb,wiki) : null;
        internal static string LocalFilmTitle(Pick p) => FindFilmName(p)?.Name;

        // An existing paired record can bridge an IMDb-only row to its
        // Wikidata counterpart. Do not write inferred IDs to stored works.
        static bool CreditFilmIds(Pick p,out string imdb,out string wiki)
        {
            if (!FilmIds(p,out imdb,out wiki)) return false;
            if (imdb.Length!=0 && wiki.Length!=0)
            {
                if (filmNames.Value.TryGetValue(imdb,out var a) && Data.Filled(a?.Wiki) && a.Wiki!=wiki) return false;
                if (filmNames.Value.TryGetValue(wiki,out var b) && Data.Filled(b?.Imdb) && b.Imdb!=imdb) return false;
                return true;
            }
            var row=FindFilmName(imdb,wiki);
            if (row!=null)
            {
                if (imdb.Length==0) imdb=row.Imdb;
                if (wiki.Length==0) wiki=row.Wiki;
            }
            return true;
        }

        internal static void AttachFilmName(Pick p,bool directory=false)
        {
            if (p?.Kind!="影视") return;
            // A region-specific alias may precede the release name at NeoDB.
            // Replace provider captions only on catalogue copies, never a
            // saved/custom title or an explicitly named chart entry.
            if (ChineseTitles.Chinese(p.Local) && !p.ReferenceTitle &&
                !(directory && p.Local==p.Item?.ChineseName && NeoKey(p.Item.Key,"影视"))) return;
            var row=FindFilmName(p);
            if (row?.Name==null || row.Name==p.Local && !p.ReferenceTitle) return;
            var names = WorkAliases(p).Concat(row.Other ?? Array.Empty<string>()).Concat(new[]{p.Local})
                .Where(t=>Data.Filled(t) && t!=row.Name && t!=p.Title).Distinct().ToArray();
            if (names.Length!=0) p.DirectoryAliases=names;
            p.Local=row.Name;
            p.PublishedLocalTitle=true;
            p.ReferenceTitle=false;
        }

        static readonly string[] filmLanguages = { "zh-hans","zh-cn","zh","zh-sg","zh-hant","zh-tw","zh-hk","zh-mo" };
        static int FilmLanguageRank(string lang)
        {
            string tag=lang.ToLowerInvariant().Replace('_','-');
            if (tag.StartsWith("zh-hans-",StringComparison.Ordinal)) return 0;
            int rank=Array.IndexOf(filmLanguages,tag);
            return rank<0 ? filmLanguages.Length : rank;
        }

        static string FilmLabel(Json entity)
        {
            var names=Obj(entity,"labels");
            var label=filmLanguages.Select(lang=>S(Obj(names,lang),"value")).FirstOrDefault(ChineseTitles.Chinese);
            if (label!=null) return label;
            var page=S(Obj(Obj(entity,"sitelinks"),"zhwiki"),"title");
            if (ChineseTitles.Chinese(page) && !page.Contains("消歧义") && !page.Contains("消歧義")) return page;
            var aliases=Obj(entity,"aliases");
            return filmLanguages.SelectMany(lang=>Rows(aliases,lang)).Select(r=>S(r,"value")).FirstOrDefault(ChineseTitles.Chinese);
        }

        // Send only identifiers to the catalogues. Never send notes, a user's
        // edited display title or an unbound creator name for this fallback.
        internal static async Task<string> FilmTitleById(Pick p,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (PublicOptions.Offline || !CreditFilmIds(p,out var imdb,out var wiki)) return null;
            var evidence=new MatchItem { Kind="影视", Form=p.Form, Imdb=imdb, Wikidata=wiki };
            string current=DbPage(evidence,p.Item?.Douban), linked=DbPage(evidence,p.Url);
            if (current!=null && linked!=null && current!=linked) return null;
            evidence.Douban=current ?? linked;
            if (imdb.Length==0 && wiki.Length==0 && evidence.Douban==null) return null;
            using (var budget=CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                budget.CancelAfter(5500);
                try
                {
                    if (PublicOptions.Enabled("www.wikidata.org"))
                    using (var wdBudget=CancellationTokenSource.CreateLinkedTokenSource(budget.Token))
                    {
                        wdBudget.CancelAfter(imdb.Length>0 && PublicOptions.Enabled("neodb.social") ? 3200 : 5400);
                        try
                        {
                            var id=wiki;
                            if (id.Length==0 && PublicOptions.Enabled("query.wikidata.org"))
                                id=await FilmEntityId(imdb,G(evidence.Douban,@"/subject/(\d+)/$"),wdBudget.Token).ConfigureAwait(false);
                            if (creditWikidataId.IsMatch(id))
                            {
                                string endpoint="https://www.wikidata.org/w/api.php?action=wbgetentities&format=json" +
                                    "&props=labels%7Caliases%7Cclaims%7Csitelinks&sitefilter=zhwiki&languages=" +
                                    E(string.Join("|",filmLanguages))+"&ids="+id;
                                var response=await DirectoryJson(endpoint,wdBudget.Token,3).ConfigureAwait(false);
                                var wd=Entities(response).SingleOrDefault(r=>S(r,"id")==id);
                                if (wd!=null && (imdb.Length>0 || evidence.Douban!=null) && !FilmEvidence(evidence,wd)) return null;
                                var name=wd==null ? null : FilmLabel(wd);
                                if (name!=null) return name;
                            }
                        }
                        catch (Exception) { budget.Token.ThrowIfCancellationRequested(); }
                    }
                    if (imdb.Length==0 || !PublicOptions.Enabled("neodb.social")) return null;
                    var form=WorkTypes.Normalize("影视",p.Form)??WorkTypes.FromMatch(p.Item);
                    var category=form=="电视剧" ? "tv" : form=="电影" ? "movie" : null;
                    var matches=await NeoPage(imdb,"影视",category,budget.Token,3).ConfigureAwait(false);
                    var exact=matches.Where(m=>m.Imdb==imdb && m.ImdbChoices==null && !WorkTypes.ConflictingForms("影视",form,m.Form)
                        && (!Data.Filled(m.Wikidata) || wiki.Length==0 || m.Wikidata==wiki)
                        && (evidence.Douban==null || !Data.Filled(m.Douban) || m.Douban==evidence.Douban))
                        .Select(m=>new[]{m.ChineseName,m.Name}.FirstOrDefault(ChineseTitles.Chinese))
                        .Where(Data.Filled).Distinct().Take(2).ToArray();
                    return exact.Length==1 ? exact[0] : null;
                }
                catch (Exception) { token.ThrowIfCancellationRequested(); return null; }
            }
        }
    }
}
