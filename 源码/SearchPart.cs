using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Journal
{
    // Candidate ranking only. Never write inferred ordinals into stored aliases or identity checks.
    sealed class SearchPart
    {
        const string Number = @"(?<num>0?[1-9][0-9]?(?![0-9])|[一二三四五六七八九十两]{1,3}(?![一二三四五六七八九十])|(?:viii|vii|vi|iv|iii|ii|ix|i|v|x|one|two|three|four|five|six|seven|eight|nine|ten)(?![a-z]))";
        const string Label = @"(?<label>第|season|part|volume|vol|episode|ep|s)";
        const string Unit = @"(?<unit>[季部卷集])?";
        static readonly Regex query = new Regex(@"(?<![0-9])(?:(?<![a-z])"+Label+@"[\s.:-]*)?"+Number+Unit);
        static readonly Regex title = new Regex(@"\G"+Label+"?"+Number+Unit);
        static readonly string[] romans = { "", "i","ii","iii","iv","v","vi","vii","viii","ix","x" };
        static readonly string[] spelled = { "", "one","two","three","four","five","six","seven","eight","nine","ten" };
        const string Chinese = "零一二三四五六七八九十";
        readonly string anchor, slot, unit;
        readonly int number;
        internal readonly string Term, Stem;
        internal bool Bare=>unit.Length==0;

        static int Value(string s)
        {
            if(int.TryParse(s,out int n))return n;
            if(s=="两")return 2;
            if(s.Length==1 && Chinese.IndexOf(s[0])>0)return Chinese.IndexOf(s[0]);
            int ten=s.IndexOf('十');
            if(ten>=0 && ten<=1 && s.Length-ten<=2)
            {
                var high=ten==0?1:Chinese.IndexOf(s[0]);
                var low=ten+1==s.Length?0:Chinese.IndexOf(s[ten+1]);
                return high>0 && high<10 && low>=0 && low<10 ? high*10+low:0;
            }
            return Math.Max(Array.IndexOf(romans,s),Array.IndexOf(spelled,s));
        }
        static string Classifier(Match m)
        {
            switch(m.Groups["label"].Value)
            {
                case "season": case "s":return "季";
                case "vol": case "volume":return "卷";
                case "episode": case "ep":return "集";
                case "part":return "部";
                default:return m.Groups["unit"].Value;
            }
        }
        SearchPart(string stem,string slot,string unit,int number,string tail)
        {
            this.slot=slot; this.unit=unit; this.number=number;
            Stem=stem; Term=stem+number.ToString(CultureInfo.InvariantCulture)+tail;
            var key=Catalog.SearchKey(stem);
            anchor=key.Substring(key.Length-2);
        }
        internal static SearchPart Parse(string raw)
        {
            if(string.IsNullOrEmpty(raw) || raw.Length>200)return null;
            var value=Data.NormalizeText(raw, NormalizationForm.FormKC).ToLowerInvariant();
            foreach(Match m in query.Matches(value))
            {
                if(m.Index<2)continue;
                var num=m.Groups["num"].Value;
                var tagged=m.Groups["label"].Success || m.Groups["unit"].Success;
                int end=m.Index+m.Length;
                if(m.Groups["label"].Value=="第" && !m.Groups["unit"].Success && end<value.Length && char.IsLetter(value[end]))continue;
                if(!tagged && !char.IsDigit(num[0]))
                {
                    if(num[0]<128 && value[m.Index-1]>='a' && value[m.Index-1]<='z')continue;
                    if(num[0]>=128 && end<value.Length && char.IsLetterOrDigit(value[end]))continue;
                }
                int n=Value(num);
                var stem=value.Substring(0,m.Index).TrimEnd(' ',':','-','·');
                if(n>0 && n<=99 && Catalog.SearchKey(stem).Length>=2)
                    return new SearchPart(stem,Catalog.SearchKey(m.Value),Classifier(m),n,value.Substring(end));
            }
            return null;
        }
        internal string Align(string key)
        {
            int start=key.LastIndexOf(anchor,StringComparison.Ordinal);
            if(start<0)return null;
            start+=anchor.Length;
            var m=title.Match(key,start);
            if(!m.Success || Value(m.Groups["num"].Value)!=number)return null;
            var found=Classifier(m);
            if(unit.Length>0 && found.Length>0 && found!=unit)return null;
            return m.Value==slot?key:key.Substring(0,start)+slot+key.Substring(start+m.Length);
        }
    }
}
