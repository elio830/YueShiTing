using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Journal
{
    sealed class SearchText
    {
        internal readonly string Key, Reference;
        internal readonly SearchPart Part;
        readonly string[] words;
        readonly bool numbered;
        readonly System.Threading.CancellationToken token;
        internal SearchText(string query,System.Threading.CancellationToken token=default)
        {
            this.token=token;
            Key = Catalog.SearchKey(query);
            numbered=Key.Any(char.IsDigit);
            if(numbered || query?.Contains("/")==true)Reference=Catalog.ReferenceKey(query);
            Part=SearchPart.Parse(query);
            words = Regex.Matches(query ?? "", @"[\p{L}\p{M}\p{N}]+").Cast<Match>()
                .Select(m => Catalog.SearchKey(m.Value)).Where(Data.Filled).Distinct().ToArray();
        }
        internal bool Matches(params string[] fields) => Rank(fields.Select(Catalog.SearchKey).ToArray()) > 0;
        // A title fragment may end in a number, but never in the middle of one.
        static int Position(string field,string word)
        {
            int start=0;
            while(start<field.Length){
                int i=field.IndexOf(word,start,StringComparison.Ordinal);
                if(i<0)return -1;
                int end=i+word.Length;
                if(!(i>0 && char.IsDigit(word[0]) && char.IsDigit(field[i-1])) &&
                   !(end<field.Length && char.IsDigit(word[word.Length-1]) && char.IsDigit(field[end])))return i;
                start=i+1;
            }
            return -1;
        }
        static bool Contains(string[] fields,string word)
        {
            foreach(var field in fields)if(field!=null && Position(field,word)>=0)return true;
            return false;
        }
        int CreditRank(string title,string[] creators)
        {
            if(title.Length==0 || creators.Length==0 || Key.Length<=title.Length)return 0;
            bool before=Key.EndsWith(title,StringComparison.Ordinal);
            if(!before && !Key.StartsWith(title,StringComparison.Ordinal))return 0;
            string credit=before?Key.Substring(0,Key.Length-title.Length):Key.Substring(title.Length);
            if(before && credit.Length>=3 && credit.EndsWith("的",StringComparison.Ordinal))credit=credit.Substring(0,credit.Length-1);
            if(Array.IndexOf(creators,credit)>=0)return 8;
            return title.Length>=2 && credit.Length>=2 && Contains(creators,credit)?6:0;
        }

        // All words must be accounted for; at least one must describe the work itself.
        int WordRank(string[] titles,string[] creators,bool allowTypo)
        {
            if(words.Length<2)return 0;
            bool foundTitle=false,creditOnly=true,typo=false;
            foreach(string word in words)
            {
                if(Contains(titles,word)){foundTitle=true;if(!Contains(creators,word))creditOnly=false;continue;}
                if(Contains(creators,word))continue;
                if(!allowTypo || typo || words.Length>8)return 0;
                if(NearWord(word,titles)>0){foundTitle=true;creditOnly=false;}
                else if(NearWord(word,creators)==0)return 0;
                typo=true;
            }
            return !foundTitle || creditOnly?0:typo?1:2;
        }

        internal int WorkRank(string[] titles,string[] creators,string[] hints=null)
        {
            int rank=TitleRank(titles,creators);
            if(rank>=7 || hints==null || hints.Length==0)return rank;
            return Math.Max(rank,Math.Min(7,TitleRank(hints,creators)));
        }
        int TitleRank(string[] titles,string[] creators)
        {
            token.ThrowIfCancellationRequested();
            if(Key.Length==0)return 0;
            int best=0;
            foreach(var raw in titles)
            {
                if(string.IsNullOrEmpty(raw))continue;
                if(raw==Key)return 8;
                if(Part!=null && raw.Length>=2 && Key.Length>=raw.Length+2)
                    best=Math.Max(best,CreditRank(raw,creators));
                var title=Part==null?raw:Part.Align(raw);
                if(title==null)continue;
                int position=Position(title,Key);
                int score=title==Key?8:position==0?6:position>0?4:CreditRank(title,creators);
                if(Part!=null && score==0){
                    var aligned=new[]{title};
                    score=Math.Max(WordRank(aligned,creators,false),NearWord(Key,aligned));
                }
                best=Math.Max(best,title==raw?score:Math.Min(score,7));
                if(best==8)return 8;
            }
            if(best>0)return best;
            if(Part!=null)return numbered && Part.Bare?NearWord(Key,titles):0;
            return Math.Max(WordRank(titles,creators,true),Near(titles));
        }

        // Suggestions only. Never turn a changed number into a title typo.
        internal int Near(params string[] keys) => NearWord(Key,keys);
        static bool SameNumbers(string a,string b)
        {
            bool Numeral(char c)=>char.IsDigit(c) || "零一二三四五六七八九十两".IndexOf(c)>=0;
            int i=0,j=0;
            for(;;)
            {
                while(i<a.Length && !Numeral(a[i]))i++;
                while(j<b.Length && !Numeral(b[j]))j++;
                if(i==a.Length || j==b.Length)return i==a.Length && j==b.Length;
                if(a[i++]!=b[j++])return false;
            }
        }
        static int NearWord(string key,string[] keys)
        {
            if(key.Length<3 || key.Length>80)return 0;
            bool chinese=false;
            foreach(char c in key)
            {
                if(c>='\u3400' && c<='\u9fff')chinese=true;
            }
            if(!chinese && key.Length<5)return 0;
            int limit=!chinese && key.Length>=10 ? 2 : 1;
            foreach(var k in keys)
            {
                if(string.IsNullOrEmpty(k)||Math.Abs(k.Length-key.Length)>limit || k.Length<3 || k==key)continue;
                if(Math.Min(k.Length,key.Length)==3 && k[0]!=key[0])continue;
                int distance=Distance(key,k,limit);
                if(distance>0 && distance<=limit && SameNumbers(key,k))return 1;
            }
            return 0;
        }
        static int Distance(string a,string b,int limit)
        {
            // With one edit available the first mismatch fixes the only possible change.
            if(limit==1)
            {
                int i=0,n=Math.Min(a.Length,b.Length);
                while(i<n && a[i]==b[i])i++;
                if(i==n)return a.Length==b.Length?0:1;
                int x=i+(a.Length>=b.Length?1:0),y=i+(b.Length>=a.Length?1:0);
                if(string.CompareOrdinal(a,x,b,y,a.Length-x)==0)return 1;
                return a.Length==b.Length && i+1<n && a[i]==b[i+1] && a[i+1]==b[i] &&
                    string.CompareOrdinal(a,i+2,b,i+2,n-i-2)==0 ? 1:2;
            }
            var older=new int[b.Length+1];var prior=new int[b.Length+1];var row=new int[b.Length+1];
            for(int j=0;j<=b.Length;j++)prior[j]=j;
            for(int i=1;i<=a.Length;i++)
            {
                row[0]=i;int best=i;
                int left=Math.Max(1,i-limit), right=Math.Min(b.Length,i+limit);
                if(left>1)row[left-1]=limit+1;
                if(right<b.Length)row[right+1]=limit+1;
                for(int j=left;j<=right;j++)
                {
                    row[j]=Math.Min(Math.Min(row[j-1]+1,prior[j]+1),prior[j-1]+(a[i-1]==b[j-1]?0:1));
                    if(i>1 && j>1 && a[i-1]==b[j-2] && a[i-2]==b[j-1])row[j]=Math.Min(row[j],older[j-2]+1);
                    best=Math.Min(best,row[j]);
                }
                if(best>limit)return limit+1;
                var next=older;older=prior;prior=row;row=next;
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
            if(Key.Length==0)return 1;
            int best=0;
            foreach(var key in keys)
            {
                if(key==null)continue;
                if(key==Key)return 4;
                if(key.StartsWith(Key,StringComparison.Ordinal))best=3;
                else if(best<2 && key.Contains(Key))best=2;
            }
            if(best!=0 || words.Length<2)return best;
            foreach(var word in words)if(!Contains(keys,word))return 0;
            return 1;
        }
    }
}
