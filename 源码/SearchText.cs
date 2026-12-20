using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Journal
{
    sealed class SearchText
    {
        internal readonly string Key;
        readonly string[] words;
        internal SearchText(string query)
        {
            Key = Catalog.SearchKey(query);
            words = Regex.Matches(query ?? "", @"[\p{L}\p{M}\p{N}]+").Cast<Match>()
                .Select(m => Catalog.SearchKey(m.Value)).Where(Data.Filled).Distinct().ToArray();
        }
        internal bool Matches(params string[] fields) => Rank(fields.Select(Catalog.SearchKey).ToArray()) > 0;
        internal int TitleRank(string title, string local, params string[] creators)
        {
            int direct = Rank(title,local);
            if (direct==4) return direct;
            if (creators.Any(c => c.Length>0 && (title+c==Key || c+title==Key || local.Length>0 && (local+c==Key || c+local==Key)))) return 4;
            foreach(var name in new[]{title,local}.Where(n=>n.Length>=2))
            {
                string remainder=Key.StartsWith(name,StringComparison.Ordinal)?Key.Substring(name.Length):Key.EndsWith(name,StringComparison.Ordinal)?Key.Substring(0,Key.Length-name.Length):null;
                if(remainder?.Length>=2 && creators.Any(c=>c.Contains(remainder)))return 3;
            }
            return direct>0 || words.Length<2 || Rank(creators)>0 ? direct : Rank(new[] { title,local }.Concat(creators).ToArray());
        }
        internal int NearCombined(string[] titles,string[] creators)
        {
            if(words.Length<2 || words.Length>8)return 0;
            var fields=titles.Concat(creators).Where(Data.Filled).ToArray();int errors=0;
            foreach(var word in words)
            {
                if(fields.Any(f=>f.Contains(word)))continue;
                if(++errors>1 || new SearchText(word).Near(fields)==0)return 0;
            }
            return errors==1 && words.Any(w=>titles.Any(n=>n.Contains(w) || new SearchText(w).Near(n)>0))?1:0;
        }
        // Suggestions only. Neither source identity nor automatic binding uses edit distance.
        internal int Near(params string[] keys)
        {
            bool chinese=Key.Any(c=>c>='\u3400' && c<='\u9fff');
            if(Key.Length>80 || Key.Length<(chinese?3:5))return 0;
            int limit=!chinese && Key.Length>=10 ? 2 : 1;
            foreach(var k in keys)
            {
                if(string.IsNullOrEmpty(k)||Math.Abs(k.Length-Key.Length)>limit || k.Length<3)continue;
                // Three-character suggestions need an unchanged first character; two-character names never fuzzy-bind.
                if(Math.Min(k.Length,Key.Length)==3 && k[0]!=Key[0])continue;
                int distance=Distance(Key,k,limit);
                if(distance>0 && distance<=limit)return 1;
            }
            return 0;
        }
        static int Distance(string a,string b,int limit)
        {
            var older=new int[b.Length+1]; var prior=Enumerable.Range(0,b.Length+1).ToArray();
            for(int i=1;i<=a.Length;i++)
            {
                var row=new int[b.Length+1];row[0]=i;int best=i;
                for(int j=1;j<=b.Length;j++)
                {
                    row[j]=Math.Min(Math.Min(row[j-1]+1,prior[j]+1),prior[j-1]+(a[i-1]==b[j-1]?0:1));
                    if(i>1 && j>1 && a[i-1]==b[j-2] && a[i-2]==b[j-1])row[j]=Math.Min(row[j],older[j-2]+1);
                    best=Math.Min(best,row[j]);
                }
                if(best>limit)return limit+1;
                older=prior;prior=row;
            }
            return prior[b.Length];
        }
        internal int Suggest(params string[] fields)
        {
            var keys=fields.Where(s=>s!=null).Select(Catalog.SearchKey).ToArray();
            int rank=Rank(keys);return rank>0?rank*2:Near(keys);
        }
        internal int Rank(params string[] keys)
        {
            if (Key.Length == 0) return 1;
            keys=keys.Where(k=>k!=null).ToArray();
            if (keys.Contains(Key)) return 4;
            if (keys.Any(k => k.StartsWith(Key, StringComparison.Ordinal))) return 3;
            if (keys.Any(k => k.Contains(Key))) return 2;
            return words.Length > 1 && words.All(w => keys.Any(k => k.Contains(w))) ? 1 : 0;
        }
    }
}
