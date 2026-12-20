using System;
using System.Collections.Generic;
using System.Linq;

namespace Journal
{
    static class WorkTypes
    {
        internal const string All = "全部细分类", Unknown = "待分类", Auto = "自动分类";
        internal const string Musical = "音乐剧";
        static readonly Dictionary<string,string[]> groups = new Dictionary<string,string[]> {
            {"书籍", new[]{"小说","诗歌","纪实 / 非虚构","散文 / 随笔","传记 / 回忆录","漫画","戏剧","其他书籍"}},
            {"影视", new[]{"电影","电视剧","动漫","纪录片","综艺",Musical,"其他影视"}},
            {"音乐", new[]{"单曲","专辑","EP","其他音乐"}}
        };
        internal static IEnumerable<string> Options(string kind) => kind == null ? Data.Kinds.SelectMany(k=>groups[k]) :
            groups.ContainsKey(kind) ? groups[kind] : Array.Empty<string>();
        internal static string Normalize(string kind, string form)
        {
            form = form?.Trim();
            if (!Data.Filled(form) || form==kind) return null;
            if (kind=="音乐" && form=="音乐专辑") return "专辑";
            if (kind=="影视" && (form=="动画" || form=="动画电影" || form=="动画短片" || form=="动画剧集")) return "动漫";
            if (kind=="影视" && (form=="音樂劇" || form=="舞台音乐剧" || form=="舞台音樂劇")) return Musical;
            if (kind=="影视" && form=="剧集") return "电视剧";
            if (kind=="影视" && form=="剧集 / 动画") return null;
            if (kind=="书籍" && (form=="非虚构" || form=="纪实" || form=="纪实文学")) return "纪实 / 非虚构";
            if (kind=="书籍" && (form=="散文" || form=="随笔")) return "散文 / 随笔";
            if (kind=="书籍" && (form=="回忆录" || form=="传记")) return "传记 / 回忆录";
            return form;
        }
        internal static string FromMatch(MatchItem m)
        {
            if (m == null) return null;
            if (m.Kind=="影视" && Data.Filled(m.Anilist)) return "动漫";
            return Normalize(m.Kind,m.Form) ?? (m.Kind=="影视" && m.Key?.StartsWith("/tv/")==true ? "电视剧" : null);
        }
        internal static string BookGenre(IEnumerable<string> tags)
        {
            var all = new HashSet<string>(tags,StringComparer.OrdinalIgnoreCase);
            if (all.Overlaps(new[]{"诗歌","诗集","Poetry"})) return "诗歌";
            if (all.Overlaps(new[]{"漫画","Comics & Graphic Novels","Manga"})) return "漫画";
            if (all.Overlaps(new[]{"传记","回忆录","Biographies & Memoirs"})) return "传记 / 回忆录";
            if (all.Overlaps(new[]{"散文","随笔","Essays"})) return "散文 / 随笔";
            if (all.Overlaps(new[]{"小说","长篇小说","短篇小说","Novels"})) return "小说";
            if (all.Overlaps(new[]{"纪实","非虚构","Nonfiction","Non-Fiction","True Crime"})) return "纪实 / 非虚构";
            return null;
        }
        internal static bool IsMusical(Work w) => w.Kind=="影视" && Of(w)==Musical;
        internal static bool DifferentMedium(Work a, Work b)
        {
            if(a.Kind!=b.Kind)return true;
            return ConflictingForms(a.Kind,Of(a),Of(b));
        }
        internal static bool ConflictingForms(string kind,string left,string right)
        {
            left=Normalize(kind,left);right=Normalize(kind,right);
            if(kind=="影视" && (left==Musical)!=(right==Musical))return true;
            var exclusive=kind=="影视" ? new[]{"电影","电视剧"} :
                kind=="音乐" ? new[]{"专辑","单曲","EP"} : Array.Empty<string>();
            return left!=right && exclusive.Contains(left) && exclusive.Contains(right);
        }
        internal static string Of(Work w) => Normalize(w.Kind,w.Form) ?? Normalize(w.Kind,w.Discovered?.Form) ?? FromMatch(w.External?.Item);
    }
}
