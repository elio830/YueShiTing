using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Journal
{
    sealed class SearchText
    {
        internal readonly string Key, Reference, InitialSurname;
        static readonly Regex initialQuery = new Regex(
            @"^(?:[a-zA-Z](?:[.．]\s*|\s+)){1,4}(?<last>[A-Za-zÀ-ÖØ-öø-ɏ][A-Za-zÀ-ÖØ-öø-ɏ'’\-]{3,39})\z");
        internal readonly SearchPart Part;
        readonly string[] words;
        readonly int[] wordLimits;
        readonly int editLimit;
        readonly bool numbered, symbolTitle;
        readonly CreditPair[] creditPairs;
        readonly SearchText quotedTitle;
        readonly string quotedCredit;
        readonly string spacedQuote, trailingSymbol, symbolCredit;
        readonly bool creditFirst;
        internal bool HasCredit => quotedTitle!=null && quotedCredit.Length>0;

        // Resolve this before reducing the input to a person key. A song
        // like "陈奕迅 ?" would otherwise collapse to the artist's name.
        internal static bool ExplicitWork(string term)
        {
            var text=new SearchText(term);
            return text.HasCredit || text.symbolTitle ||
                text.trailingSymbol!=null && Catalog.CreatorQuestionName(term,out _)==null;
        }

        // A title such as 读《山海经》 contains lettering outside its own
        // brackets. Require both the full spelling and the same bracketed
        // section before treating the apparent credit as part of the title.
        internal bool LiteralTitle(string value)
        {
            if(!HasCredit || string.IsNullOrEmpty(value))return false;
            if(value.IndexOf('《')<0)return false;
            var raw=value.Trim();
            int open=raw.IndexOf('《'),close=raw.IndexOf('》',open+1);
            if(close<=open+1 || (creditFirst ? open==0 || close!=raw.Length-1 : open!=0 || close==raw.Length-1))return false;
            return TitleKey(raw.Substring(open+1,close-open-1))==quotedTitle.Key && TitleKey(raw)==Key;
        }
        // In "陶渊明 读《山海经》" the last pair of brackets belongs to the
        // title itself. Only split on the whitespace immediately preceding
        // that complete title and require the remaining name to match.
        internal bool SpacedQuote(string value,string[] creators)
        {
            if(spacedQuote==null || string.IsNullOrEmpty(value) || !value.Contains("《"))return false;
            string title=value.Trim();
            int cut=spacedQuote.Length-title.Length;
            if(cut<2 || title.IndexOf('《')<1 || !char.IsWhiteSpace(spacedQuote[cut-1]) ||
                !spacedQuote.EndsWith(title,StringComparison.Ordinal))return false;
            return ExactCredit(Catalog.SearchKey(spacedQuote.Substring(0,cut)),creators)==8;
        }
        internal int ListedRank(Pick p,string[] titles,string[] creators,string[] hints)
        {
            if(HasCredit && Array.IndexOf(titles,Key)>=0 && (LiteralTitle(p.Title) || LiteralTitle(p.Local)))return 8;
            if(spacedQuote!=null && (SpacedQuote(p.Title,creators) || SpacedQuote(p.Local,creators)))return 8;
            return WorkRank(titles,creators,hints);
        }
        readonly struct CreditPair
        {
            internal readonly string Left,Right;
            internal CreditPair(string left,string right){Left=left;Right=right;}
        }
        readonly System.Threading.CancellationToken token;
        // ID and spelling normalization still ignores punctuation. In title
        // searches a punctuation-only album name is meaningful in its own right.
        internal static string TitleKey(string title) => TitleKey(title,Catalog.SearchKey(title));
        internal static string TitleKey(string title,string key)
        {
            if(key.Length!=0 && key!="and" || string.IsNullOrWhiteSpace(title) || title.Length>64)return key;
            var text=Data.NormalizeText(title,System.Text.NormalizationForm.FormKC).Trim();
            if(text.StartsWith("《",StringComparison.Ordinal) && text.EndsWith("》",StringComparison.Ordinal))
                text=text.Substring(1,text.Length-2);
            return text.All(c=>char.IsWhiteSpace(c) || char.IsPunctuation(c) || char.IsSymbol(c)) ?
                new string(text.Where(c=>!char.IsWhiteSpace(c)).ToArray()) : key;
        }

        internal SearchText(string query,System.Threading.CancellationToken token=default)
        {
            this.token=token;
            Key = TitleKey(query);
            // Name suggestions only. A bare letter or a short surname is too
            // ambiguous. This never changes the key used to bind works.
            if(query!=null && query.Length>=6 && query.Length<=72 &&
                (query[1]=='.' || query[1]=='．' || char.IsWhiteSpace(query[1])))
            {
                var name=initialQuery.Match(query);
                if(name.Success)
                {
                    var last=Catalog.SearchKey(name.Groups["last"].Value);
                    if(last.Length>=4 && Key.Length>last.Length && Key.Length<=last.Length+4)
                        InitialSurname=last;
                }
            }
            editLimit=EditLimit(Key);
            symbolTitle=Key.Length>0 && Key.All(c=>char.IsPunctuation(c) || char.IsSymbol(c));
            numbered=Key.Any(char.IsDigit);
            if(numbered || query?.Contains("/")==true)Reference=Catalog.ReferenceKey(query);
            Part=SearchPart.Parse(query);
            if(query!=null && query.Length<=200 && query.Contains("《"))
            {
                var quote=Regex.Match(query.Trim(),@"^([^《》]+)《([^《》]+)》$|^《([^《》]+)》([^《》]+)$");
                if(quote.Success)
                {
                    var before=quote.Groups[1].Success; creditFirst=before;
                    var names=quote.Groups[before?1:4].Value.Trim();
                    if(before && names.Any(char.IsWhiteSpace))spacedQuote=query.Trim();
                    if(before && names.Length>=3 && names.EndsWith("的",StringComparison.Ordinal))names=names.Substring(0,names.Length-1);
                    quotedTitle=new SearchText(quote.Groups[before?2:3].Value,token);
                    quotedCredit=Catalog.SearchKey(names);
                    creditPairs=Regex.Matches(names,@"\s*(?:[、，；/／&＆]|(?i:\band\b)|和|与|與)\s*|\s+").Cast<Match>().Take(12)
                        .Select(m=>new CreditPair(Catalog.SearchKey(names.Substring(0,m.Index)),Catalog.SearchKey(names.Substring(m.Index+m.Length))))
                        .Where(p=>p.Left.Length>=2 && p.Right.Length>=2 && p.Left!=p.Right).ToArray();
                }
            }
            // A separated punctuation-only work such as "陈奕迅 ?" needs its
            // original symbols. Do not strip punctuation from other names.
            if(!HasCredit && !symbolTitle && query!=null && query.Length<=200)
            {
                var raw=query.Trim();
                if(raw.Length>2 && (char.IsPunctuation(raw[raw.Length-1]) || char.IsSymbol(raw[raw.Length-1])))
                {
                    int sep=raw.Length-1;
                    while(sep>0 && (char.IsPunctuation(raw[sep]) || char.IsSymbol(raw[sep]) || char.IsWhiteSpace(raw[sep])))sep--;
                    int space=sep+1;
                    while(space<raw.Length && !char.IsWhiteSpace(raw[space]))space++;
                    if(space<raw.Length && raw.Length-space<=65)
                    {
                        trailingSymbol=TitleKey(raw.Substring(space+1));
                        symbolCredit=Catalog.SearchKey(raw.Substring(0,space));
                    }
                }
            }
            words = Regex.Matches(query ?? "", @"[\p{L}\p{M}\p{N}]+").Cast<Match>()
                .Select(m => Catalog.SearchKey(m.Value)).Where(Data.Filled).Distinct().ToArray();
            if(words.Length>=2)wordLimits=Array.ConvertAll(words,EditLimit);
        }
        internal bool Matches(params string[] fields) => Rank(fields.Select(TitleKey).ToArray()) > 0;
        // A title fragment may end in a number, but never in the middle of one.
        static int Position(string field,string word)
        {
            if(word.Length>=field.Length)return word==field?0:-1;
            if(word.Length==1 && !char.IsDigit(word[0]))return field.IndexOf(word[0]);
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
        static readonly char[] specialLatin="øłđðßœæı".ToCharArray();
        // Input suggestions only. The canonical keys used for editions and authors stay unchanged.
        internal static string LatinSpelling(string key)
        {
            if(string.IsNullOrEmpty(key) || key.IndexOfAny(specialLatin)<0)return key;
            return key.Replace("ø","o").Replace("ł","l").Replace("đ","d").Replace("ð","d")
                .Replace("ß","ss").Replace("œ","oe").Replace("æ","ae").Replace("ı","i");
        }
        static int ExactCredit(string credit,string[] creators)
        {
            if(string.IsNullOrEmpty(credit))return 0;
            if(Array.IndexOf(creators,credit)>=0)return 8;
            if(credit.Length>=4)
                foreach(var name in creators)if(LatinSpelling(name)==credit)return 6;
            return 0;
        }
        int CreditRank(string title,string[] creators)
        {
            if(title.Length==0 || creators.Length==0 || Key.Length<=title.Length)return 0;
            bool before=Key.EndsWith(title,StringComparison.Ordinal);
            if(!before && !Key.StartsWith(title,StringComparison.Ordinal))return 0;
            string credit=before?Key.Substring(0,Key.Length-title.Length):Key.Substring(title.Length);
            if(before && credit.Length>=3 && credit.EndsWith("的",StringComparison.Ordinal))credit=credit.Substring(0,credit.Length-1);
            int rank=ExactCredit(credit,creators);
            if(rank>0)return rank;
            return title.Length>=2 && credit.Length>=2 && Contains(creators,credit)?6:0;
        }

        // All words must be accounted for; at least one must describe the work itself.
        int WordRank(string[] titles,string[] creators,bool allowTypo)
        {
            if(words.Length<2)return 0;
            bool foundTitle=false,creditOnly=true,typo=false;
            for(int i=0;i<words.Length;i++)
            {
                string word=words[i];
                if(Contains(titles,word)){foundTitle=true;if(!Contains(creators,word))creditOnly=false;continue;}
                if(Contains(creators,word))continue;
                if(!allowTypo || typo || words.Length>8)return 0;
                if(NearWord(word,titles,wordLimits[i])>0){foundTitle=true;creditOnly=false;}
                else if(NearWord(word,creators,wordLimits[i])==0)return 0;
                typo=true;
            }
            return !foundTitle || creditOnly?0:typo?1:2;
        }

        internal int WorkRank(string[] titles,string[] creators,string[] hints=null)
        {
            if(HasCredit)
            {
                // A credit explicitly outside the title brackets is a separate constraint.
                // It cannot be satisfied by a substring of a different full name.
                int title=quotedTitle.WorkRank(titles,Array.Empty<string>(),hints);
                if(title==0)return 0;
                int match=ExactCredit(quotedCredit,creators);
                if(match==0)foreach(var pair in creditPairs)
                {
                    int left=ExactCredit(pair.Left,creators);
                    if(left>0)match=Math.Max(match,Math.Min(7,Math.Min(left,ExactCredit(pair.Right,creators))));
                }
                return Math.Min(match,title);
            }
            int rank=TitleRank(titles,creators);
            if(rank>=7 || hints==null || hints.Length==0)return rank;
            return Math.Max(rank,Math.Min(7,TitleRank(hints,creators)));
        }
        int TitleRank(string[] titles,string[] creators)
        {
            token.ThrowIfCancellationRequested();
            if(Key.Length==0)return 0;
            if(symbolTitle)return Array.IndexOf(titles,Key)>=0?8:0;
            if(trailingSymbol!=null && Array.IndexOf(titles,trailingSymbol)>=0 &&
                ExactCredit(symbolCredit,creators)==8)return 8;
            int best=0;
            foreach(var raw in titles)
            {
                if(string.IsNullOrEmpty(raw))continue;
                if(raw==Key)return 8;
                if(Part!=null && Key.Length>=raw.Length+2)
                    best=Math.Max(best,CreditRank(raw,creators));
                var title=Part==null?raw:Part.Align(raw);
                if(title==null)continue;
                int position=Position(title,Key);
                int score=title==Key?8:position==0?6:position>0?4:CreditRank(title,creators);
                if(Part!=null && score==0){
                    var aligned=new[]{title};
                    score=Math.Max(WordRank(aligned,creators,false),NearWord(Key,aligned,editLimit));
                }
                best=Math.Max(best,title==raw?score:Math.Min(score,7));
                if(best==8)return 8;
            }
            if(best>0)return best;
            if(Part!=null)return numbered && Part.Bare?NearWord(Key,titles,editLimit):0;
            return Math.Max(WordRank(titles,creators,true),Near(titles));
        }

        // Suggestions only. Never turn a changed number into a title typo.
        internal int Near(params string[] keys) => NearWord(Key,keys,editLimit);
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
        // Each query is tested against tens of thousands of names. Determine
        // language and edit allowance once per query token, not once per row.
        static int EditLimit(string key)
        {
            if(key.Length<3 || key.Length>80)return 0;
            foreach(char c in key)if(c>='\u3400' && c<='\u9fff')return 1;
            return key.Length<5?0:key.Length>=10?2:1;
        }
        static int NearWord(string key,string[] keys,int limit)
        {
            if(limit==0)return 0;
            foreach(var k in keys)
            {
                if(string.IsNullOrEmpty(k)||Math.Abs(k.Length-key.Length)>limit || k.Length<3 || k==key)continue;
                if(Math.Min(k.Length,key.Length)==3 && k[0]!=key[0])continue;
                int distance=Distance(key,k,limit);
                if(distance>0 && distance<=limit && SameNumbers(key,k))return 1;
            }
            return 0;
        }
        // The two-edit path needs three rolling rows. Only numeric distances
        // stay on the worker thread; the candidate never exceeds 80 + 2 chars.
        [ThreadStatic] static int[][] editRows;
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
            var rows=editRows??(editRows=new[]{new int[83],new int[83],new int[83]});
            var older=rows[0];var prior=rows[1];var row=rows[2];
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
            var keys=fields.Where(s=>s!=null).Select(TitleKey).ToArray();
            int rank=Rank(keys);return rank>0?rank*2:Near(keys);
        }
        internal int Rank(params string[] keys)
        {
            if(Key.Length==0)return 1;
            // A creator followed by a symbol title otherwise looks like only
            // the name. Let WorkRank check the title and the credit together.
            if(quotedTitle!=null && quotedTitle.symbolTitle)return 0;
            if(symbolTitle)return Array.IndexOf(keys,Key)>=0?4:0;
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
