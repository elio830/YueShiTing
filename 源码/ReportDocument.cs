using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Windows.Media.Imaging;

namespace Journal
{
    // Standalone reading copy. Aggregate data only, plus the short lists if requested.
    static class ReportDocument
    {
        internal static void Save(TrailSummary summary, bool names, string path, CinemaYear cinema = null, bool covers = false)
        {
            var bytes = new UTF8Encoding(false).GetBytes(Html(summary, names, cinema, covers));
            Data.AtomicExport(path, file => file.Write(bytes, 0, bytes.Length), ".html");
        }

        static string Encode(string value) => WebUtility.HtmlEncode(value);
        static string Ratio(int n, int total) =>
            (total == 0 ? 0 : 100m * n / total).ToString("0.##", CultureInfo.InvariantCulture) + "%";

        internal static string Html(TrailSummary s, bool names, CinemaYear cinema = null, bool covers = false)
        {
            var artwork = names && covers
                ? s.Highlights.Take(3).Select(x => Cover(x.Work.External?.Thumbnail)).ToArray()
                : Array.Empty<string>();
            bool gallery = artwork.Any(x => x != null);
            string theme = s.Kind == "书籍" ? "book" : s.Kind == "影视" ? "film" : s.Kind == "音乐" ? "music" : "all";
            string title = Encode(YearReview.Title(s));
            string period = Encode(s.Period);
            var html = new StringBuilder(20000);
            html.Append("<!doctype html><html lang='zh-CN'><head><meta charset='utf-8'>")
                .Append("<meta name='viewport' content='width=device-width, initial-scale=1'>")
                .Append(@"<meta http-equiv='Content-Security-Policy' content=""default-src 'none'; ")
                .Append(gallery ? "img-src data:; " : "")
                .Append(@"style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'"">")
                .Append("<title>").Append(period).Append(" · ").Append(title).Append("</title><style>")
                .Append(Style).Append("</style></head><body><main class='").Append(theme).Append("'>")
                .Append("<header><div class='mast'>阅视听<span>年度手记</span></div>")
                .Append("<h1><span>").Append(s.Year.ToString("0000", CultureInfo.InvariantCulture)).Append("</span>")
                .Append(title).Append("</h1><p>按").Append(Encode(s.Basis)).Append("整理 · ")
                .Append(gallery ? "含封面、名称与评分" : names ? "含名称与评分" : "仅统计版").Append("</p>")
                .Append(Coast(theme)).Append("</header><div class='sheet'><div class='stats'>");
            void Stat(string number, string caption) => html.Append("<div><strong>").Append(Encode(number))
                .Append("</strong>").Append(caption).Append("</div>");
            Stat(s.WorkCount.ToString(), s.Kind == "书籍" ? "本书" : "部作品");
            Stat(s.Entries.Length.ToString(), "次体验");
            Stat(YearReview.Number(s.Average), "个人均分");
            html.Append("</div>");

            int index = 0;
            foreach (var chapter in YearReview.Chapters(s, names, cinema))
            {
                var key = chapter.Key;
                string text = Encode(chapter.Value).Replace("\n", "<br>");
                if (key == "个人评分榜" && gallery) continue;
                if (key == "这一年")
                {
                    if (gallery) Gallery(html, s, artwork);
                    html.Append("<p class='lead'>").Append(text).Append("</p>");
                    continue;
                }
                if (key == "书影音")
                {
                    html.Append("<div class='legend' aria-label='书影音'>");
                    for (int k = 0; k < Data.Kinds.Length; k++)
                        html.Append("<span><i class='m").Append(k).Append("'></i>").Append(Encode(Data.Kinds[k]))
                            .Append(" <b>").Append(s.KindCounts[k]).Append("</b>").Append(k == 0 ? "本" : "部").Append("</span>");
                    html.Append("</div>");
                    continue;
                }
                if (key == "年度影院总结")
                {
                    html.Append("<aside><h2>年度影院总结</h2><p>").Append(text).Append("</p></aside>");
                    continue;
                }
                bool annotation = key == "日期说明" || key == "统计说明";
                bool compare = key == "我与大众评分";
                html.Append("<section class='").Append(annotation ? "note" : compare ? "compare" : "chapter").Append("'><h2>");
                if (!annotation)
                    html.Append("<small aria-hidden='true'>").Append((++index).ToString("00", CultureInfo.InvariantCulture)).Append("</small>");
                html.Append(Encode(key)).Append("</h2>");
                if (compare) Comparisons(html, s);
                else if (key == "个人评分榜" && names)
                {
                    html.Append("<ol class='top'>");
                    foreach (var row in s.Highlights)
                        html.Append("<li><span>《").Append(Encode(row.Work.Title)).Append("》</span><b>")
                            .Append(Encode(Data.ScoreText(row.Score))).Append("分</b></li>");
                    html.Append("</ol>");
                }
                else
                {
                    html.Append("<p>").Append(text).Append("</p>");
                    if (key == "每月足迹") Calendar(html, s);
                    if (key == "我的评分" && s.Rated > 0) Distribution(html, s);
                }
                html.Append("</section>");
            }
            return html.Append("<footer>阅视听　/　我的足迹 <span>").Append(period)
                .Append("</span></footer></div></main></body></html>").ToString();
        }

        // Re-encode only decoded pixels. Original metadata and appended bytes stay local.
        static string Cover(byte[] thumbnail)
        {
            if (thumbnail == null || thumbnail.Length > Catalog.ArtworkLimit) return null;
            try
            {
                var image = Pictures.Safe(thumbnail, 300) as BitmapSource;
                if (image == null || image.PixelWidth <= 1 || image.PixelHeight <= 1) return null;
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(new WriteableBitmap(image)));
                using (var stream = new MemoryStream())
                {
                    encoder.Save(stream);
                    return Convert.ToBase64String(stream.ToArray());
                }
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException ||
                ex is NotSupportedException || ex is IOException || ex is System.Runtime.InteropServices.COMException)
            {
                return null;
            }
        }

        static void Gallery(StringBuilder html, TrailSummary s, string[] artwork)
        {
            html.Append("<section class='gallery'><h2>个人评分榜</h2><ol>");
            for (int i = 0; i < artwork.Length; ++i)
            {
                var item = s.Highlights[i];
                html.Append("<li><div class='frame'>");
                if (artwork[i] != null) html.Append("<img alt='' src='data:image/png;base64,").Append(artwork[i]).Append("'>");
                else html.Append("<em>").Append(Encode(item.Kind)).Append("</em>");
                html.Append("</div><div><span>0").Append(i + 1).Append("</span><strong>")
                    .Append(Encode(item.Work.Title)).Append("</strong><b>")
                    .Append(Encode(Data.ScoreText(item.Score))).Append("分</b></div></li>");
            }
            html.Append("</ol></section>");
        }

        static void Calendar(StringBuilder html, TrailSummary s)
        {
            var y = s.Timeline.Single();
            var kinds = Enumerable.Range(0, Data.Kinds.Length).Where(k => s.Kind == null || Data.Kinds[k] == s.Kind).ToArray();
            html.Append("<ol aria-label='按月统计的体验次数' class='months").Append(y.Peak >= 1000 ? " busy" : "").Append("'>");
            for (int i = 0; i < 12; i++)
            {
                int n = y.Months[i];
                html.Append("<li><div><b>").Append(n).Append("</b>");
                foreach (var k in kinds)
                    html.Append("<i class='m").Append(k).Append("' style='height:").Append(Ratio(y.Counts[i,k], y.Peak)).Append("'></i>");
                html.Append("</div>").Append(i + 1).Append("月</li>");
            }
            html.Append("</ol>");
            if (s.Kind != null) return;
            html.Append("<details><summary>每月分类明细</summary><table aria-label='按月统计的体验次数'><thead><tr><th>月份</th>");
            foreach (var k in kinds) html.Append("<th><i class='m").Append(k).Append("'></i>").Append(Encode(Data.Kinds[k])).Append("</th>");
            html.Append("<th>次数</th></tr></thead><tbody>");
            for (int i = 0; i < 12; i++)
            {
                html.Append("<tr><th scope='row'>").Append(i + 1).Append("月</th>");
                foreach (var k in kinds) html.Append("<td>").Append(y.Counts[i,k]).Append("</td>");
                html.Append("<td><b>").Append(y.Months[i]).Append("</b></td></tr>");
            }
            html.Append("</tbody></table></details>");
        }

        static void Distribution(StringBuilder html, TrailSummary s)
        {
            int peak = s.Bands.Max();
            html.Append("<div class='scores' role='group' aria-label='评分分布'>");
            for (int i = 4; i >= 0; --i)
                html.Append("<div class='score'><span>").Append(Encode(TrailSummary.BandNames[i]))
                    .Append("</span><div class='bar'><i style='width:").Append(Ratio(s.Bands[i], peak))
                    .Append("'></i></div><b>").Append(s.Bands[i]).Append("次</b><span>")
                    .Append(Ratio(s.Bands[i], s.Rated)).Append("</span></div>");
            html.Append("</div>");
        }

        static void Comparisons(StringBuilder html, TrailSummary s)
        {
            html.Append("<p>平均分差按我的评分减去平台评分计算，统一为10分制。每个平台只比较双方都有评分的作品。</p>");
            foreach (var platform in s.Comparisons)
            {
                int n = platform.Rows.Count;
                html.Append("<div class='site'><div class='sitehead'><h3>").Append(Encode(platform.Label))
                    .Append("</h3><span>").Append(n).Append("部</span><b class='")
                    .Append(platform.MeanDifference < 0 ? "negative" : "positive")
                    .Append("'>").Append(Encode(YearReview.Delta(platform.MeanDifference))).Append("</b></div>");
                html.Append("<div class='bar' aria-hidden='true'>");
                void Segment(string color, int count) => html.Append("<i class='").Append(color)
                    .Append("' style='width:").Append(Ratio(count, n)).Append("'></i>");
                Segment("m0", platform.Higher);
                Segment("same", platform.Tied);
                Segment("m1", platform.Lower);
                html.Append("</div><div class='breakdown'><span>我更高 ").Append(platform.Higher)
                    .Append("</span><span>持平 ").Append(platform.Tied)
                    .Append("</span><span>我更低 ").Append(platform.Lower)
                    .Append("</span><span>平均相差 ").Append(Encode(YearReview.Distance(platform.MeanDistance)))
                    .Append("分</span></div></div>");
            }
        }

        // Inline artwork is fixed geometry. Even the edition emblem has no user-supplied SVG.
        static string Coast(string theme)
        {
            string emblem = theme == "music" ? @"
<circle cx='336' cy='114' r='88' fill='var(--deep)'/>
<g fill='none' stroke='var(--mist)' opacity='.65'>
<circle cx='336' cy='114' r='82'/><circle cx='336' cy='114' r='77'/><circle cx='336' cy='114' r='72'/>
<circle cx='336' cy='114' r='61'/><circle cx='336' cy='114' r='56'/><circle cx='336' cy='114' r='51'/></g>
<circle cx='336' cy='114' r='35' fill='var(--sun)'/><circle cx='336' cy='114' r='6' fill='var(--paper)'/>"
            : theme == "film" ? @"
<circle cx='336' cy='114' r='78' fill='var(--sun)'/>
<g fill='var(--sky)'><circle cx='336' cy='114' r='8'/><circle cx='336' cy='69' r='20'/>
<circle cx='379' cy='100' r='20'/><circle cx='362' cy='150' r='20'/>
<circle cx='310' cy='150' r='20'/><circle cx='293' cy='100' r='20'/></g>"
            : "<circle cx='336' cy='114' r='69' fill='var(--sun)'/>";
            string motif = theme == "book" ? @"
<path fill='var(--deep)' d='M102 221 Q165 208 224 237 Q289 192 355 201 L348 249 Q277 240 225 271 Q177 247 104 263Z'/>
<path fill='var(--paper)' d='M110 202 Q178 186 224 237 Q270 180 343 184 L342 241 Q284 232 225 267 Q175 237 110 254Z'/>
<path fill='none' stroke='var(--middle)' stroke-width='2' d='M110 237 Q167 220 225 267 Q280 215 342 223 M225 237 V267'/>
<path fill='var(--sun)' d='M290 233 L308 230 V271 L299 263 L290 275Z'/>"
            : @"<path fill='var(--paper)' d='M210 237 L259 171 V237Z M265 192 L286 237 H265Z'/>
<path fill='var(--deep)' d='M203 241 H292 L278 252 H217Z M261 168 H263 V241 H261Z'/>
<path fill='var(--sun)' d='M261 168 L238 173 L261 177Z'/>";
            return @"<svg class='art' aria-hidden='true' viewBox='0 0 520 330'>
<path fill='none' stroke='var(--sun)' opacity='.55' d='M227 114a109 109 0 0 1 218 0M234 114a102 102 0 0 1 204 0'/>" + emblem + @"
<clipPath id='coast'><path d='M0 330 Q44 240 82 190 V0 H520 V330Z'/></clipPath><g clip-path='url(#coast)'>
<path fill='var(--mist)' d='M30 231 Q106 162 179 180 Q242 141 309 156 Q370 165 400 137 Q467 97 520 97 V330 H0Z'/>
<path fill='var(--middle)' d='M29 234 Q84 180 163 195 Q203 173 274 178 L343 199 Q426 149 520 144 V330 H0Z'/>
<path fill='var(--water)' d='M0 233 Q69 219 139 219 L208 199 H520 V330 H0Z'/>
<path fill='none' stroke='var(--paper)' stroke-width='2' opacity='.75' d='M294 205H356 M312 211H368 M296 218H338 M323 226H361 M306 236H341 M104 241H173 M90 250H142 M172 263H207 M268 261H315 M313 249H362 M211 284H310 M165 298H239 M271 272H325 M249 304H294'/>
<path fill='var(--deep)' d='M381 206 Q405 187 429 186 L441 178 Q474 178 520 146 V214Z'/>
<path fill='var(--paper)' d='M440 184 V152 H471 V180Z M475 176 V132 H484 V169Z'/>
<path fill='var(--sun)' d='M435 153 L452 139 L476 153Z M472 133 L480 119 L487 133Z'/>
<path fill='var(--deep)' d='M450 163 H456 V181 H450Z M461 161 H465 V168 H461Z'/>
<path fill='none' stroke='var(--deep)' stroke-width='2' d='M92 104q9 -3 16 6q5 -11 18 -12 M123 84q7 -3 12 4q4 -9 14 -10 M143 119q7 -2 10 4q5 -7 12 -7'/>" + motif + @"
<path fill='var(--middle)' d='M41 330 Q157 275 266 301 Q389 223 520 245 V330Z'/>
<g fill='var(--deep)'>
<path d='M0 330 Q57 284 113 301 Q227 329 326 295 Q417 248 520 274 V330Z'/>
<path d='M364 299 Q351 229 367 212 Q382 234 372 298Z M385 278 Q374 207 390 180 Q405 201 392 278Z M421 271 Q410 247 422 225 Q436 242 427 271Z M77 314 Q69 267 79 252 Q93 264 83 314Z M91 311 Q88 283 97 278 Q105 284 99 311Z'/>
</g><path fill='none' stroke='var(--mist)' stroke-width='1.4' d='M346 319 Q416 280 520 285 M371 320 Q445 284 520 296 M408 321 Q460 300 520 303 M458 322 Q495 314 520 315'/></g>
</svg>";
        }

        const string Style = @"
*{box-sizing:border-box}
:root{--paper:#fffdf6;--ink:#1b3935;--muted:#546a63;--line:#d8dace;--serif:Georgia,Cambria,'Source Han Serif SC','STZhongsong','Songti SC',SimSun,serif}
body{margin:0;color:var(--ink);background:#e2e7de;font:16px/1.8 'Segoe UI','Microsoft YaHei UI',sans-serif;font-variant-numeric:tabular-nums;padding:4vw 2vw}
main{--sky:#f5efdc;--sun:#e98049;--mist:#c8d3bd;--water:#9dc3b6;--middle:#548e81;--deep:#164d45;--accent:#b14a21;
max-width:960px;margin:auto;background:var(--paper);box-shadow:0 14px 60px #1a382519;overflow-wrap:anywhere}
.book{--sky:#f0efdc;--sun:#d3733e;--mist:#c6d1a9;--middle:#698f62;--water:#a4bf94;--deep:#344f35;--accent:#9c431b}
.film{--sky:#f8e8d4;--sun:#d55432;--mist:#e2be98;--middle:#ae6244;--water:#e5a870;--deep:#532d32;--accent:#a43e21}
.music{--sky:#e6ecf1;--sun:#ee9053;--mist:#b7cadc;--middle:#617e9b;--water:#95b7cc;--deep:#233f62;--accent:#365f97}
header{position:relative;background:var(--sky);color:var(--deep);padding:4.7% 7% 5%}
.mast,footer{font:bold .88rem/1.6 'Microsoft YaHei UI',sans-serif;letter-spacing:.14em}
.mast span{border-left:1px solid;margin-left:1em;padding-left:1em;font-weight:400}
.mast:before{content:'';display:inline-block;width:23px;height:3px;background:var(--sun);margin:0 10px 4px 0}
h1,h2,strong{font-family:var(--serif);line-height:1.32}
h1{font-size:clamp(26px,4vw,42px);margin:3% 0 12px;letter-spacing:.05em}
h1 span{display:block;font-weight:400;letter-spacing:-.06em;font-size:clamp(68px,11vw,112px);line-height:1.05;margin:0 0 .1em -.045em}
p,h2,h3,ol{margin:0}
header p{font-size:.91rem}
.art{display:block;position:absolute;right:0;bottom:0;width:57%;max-height:100%}
.sheet{padding:0 7% 5%}
.stats{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));padding:5% 0 4%;color:var(--muted);font-size:.93rem;text-align:center}
.stats div+div{border-left:1px solid var(--line)}
strong{display:block;color:var(--deep);font-size:clamp(28px,5.5vw,56px);line-height:1.2;margin-bottom:5px}
.stats div:last-child strong{color:var(--accent)}
.lead{text-align:center;padding-bottom:3%}
.legend{display:flex;flex-wrap:wrap;justify-content:center;gap:3px 5%;padding-bottom:4%}
.legend i,th i,.breakdown span:not(:last-child):before{display:inline-block;margin-right:6px;width:.62em;height:.62em;border-radius:50%}
.legend b{font-family:var(--serif);font-size:1.18em;margin:0 3px}
.m0{background:#267061}.m1{background:#ce7042}.m2{background:#527dab}
aside{position:relative;margin:0 -1% 4%;padding:28px 5%;color:#fff5e0;background:#203e3b;break-inside:avoid}
aside:before,aside:after{content:'';position:absolute;left:2%;right:2%;height:6px;background:repeating-linear-gradient(90deg,#eddfbd 0 10px,transparent 10px 18px)}
aside:before{top:8px}aside:after{bottom:8px}
aside h2{color:#ffbd7e;margin-bottom:6px}
section{border-top:1px solid var(--line);padding:4% 0;break-inside:avoid}
h2{font-size:clamp(21px,2.6vw,26px);color:var(--deep);margin-bottom:12px;break-after:avoid}
small{display:inline-block;font:italic .85em/1.3 Georgia,serif;color:var(--accent);margin-right:15px}
.note,.compare p{font-size:.9rem;color:var(--muted)}
.note{padding:3% 0}.note h2{font:600 1rem 'Microsoft YaHei UI',sans-serif;margin-bottom:7px}
.months{display:grid;grid-template-columns:repeat(12,minmax(0,1fr));padding:0;text-align:center;list-style:none;color:var(--muted);font-size:.87rem;margin:40px 0 0}
.months li div{height:132px;margin-bottom:6px;border-bottom:1px solid var(--line);display:flex;flex-direction:column;align-items:center;justify-content:flex-end;background:linear-gradient(0deg,transparent 49%,#eeeade 49% 50%,transparent 50%)}
.months i{width:47%;flex-shrink:0}.months b{flex-shrink:0;color:var(--deep);font-weight:600}
details{margin-top:14px}
summary{font-size:.91rem;color:var(--deep);width:max-content;max-width:100%;cursor:pointer}
table{border-collapse:collapse;width:100%;text-align:right;font-size:.86rem;margin-top:8px}
th,td{padding:3px 5px}th:first-child{text-align:left;padding-left:0}tr:nth-child(even){background:#f5f4eb}
.bar{height:10px;display:flex;overflow:hidden;background:#eaeade}
.scores{margin-top:14px}
.score{display:grid;align-items:center;grid-template-columns:68px 1fr minmax(60px,auto) 72px;font-size:.94rem;padding:3px 0}
.score i{background:var(--deep)}.score:first-child i{background:var(--sun)}
.score b,.score span:last-child{text-align:right}.score span:last-child{color:var(--muted)}
.gallery h2{text-align:center;font-size:1.28rem;letter-spacing:.12em}
.gallery ol{list-style:none;padding:0;display:flex;justify-content:center;gap:3%}
.gallery li{width:31%;min-width:0;text-align:center;break-inside:avoid}
.frame{display:grid;place-items:center;height:clamp(135px,20vw,188px);background:var(--sky);margin:8px 0 14px}
.frame img,.frame em{box-shadow:1px 5px 10px #142a2429}
.frame img{max-width:91%;max-height:clamp(110px,16vw,155px)}
.frame em{display:grid;place-items:center;background:var(--deep);color:var(--paper);height:80%;aspect-ratio:2/3;font:1.05rem var(--serif)}
.gallery span{font:italic .92rem Georgia;color:var(--muted)}
.gallery strong{font-size:1.1rem;line-height:1.5;margin:4px 0}.gallery b{color:var(--accent);font:700 1rem var(--serif)}
.top{padding:0;list-style:none;counter-reset:rank}
.top li{display:flex;align-items:baseline;gap:12px;padding:8px 0;font:600 1.16rem/1.7 var(--serif)}
.top li+li{border-top:1px solid var(--line)}
.top li:before{counter-increment:rank;content:counter(rank,decimal-leading-zero);font:italic 1rem Georgia;color:var(--muted)}
.top b{margin-left:auto;color:var(--accent);white-space:nowrap}
.compare{break-inside:auto}
.site{padding:15px 0 9px;break-inside:avoid}
.sitehead,.breakdown{display:flex;align-items:baseline;flex-wrap:wrap;gap:4px 14px}
.sitehead{margin-bottom:6px}.sitehead h3{font-size:1.03rem}
.sitehead b{margin-left:auto;font:700 1.2rem var(--serif)}.positive{color:#20614b}.negative{color:#ac4e2d}
.sitehead span,.breakdown{font-size:.86rem;color:var(--muted)}
.breakdown{margin-top:6px}.breakdown span:last-child{margin-left:auto}
.breakdown span:not(:last-child):before{content:'';background:#267061}
.breakdown span:nth-child(2):before,.same{background:#99a397}
.breakdown span:nth-child(3):before{background:#ce7042}
footer{border-top:2px solid var(--deep);padding-top:17px;margin-top:18px;display:flex;justify-content:space-between}
@media(max-width:760px){
.sheet{padding:0 5% 5%}header{padding:6% 5%}header p{font-size:.82rem}
.months.busy{grid-template-columns:repeat(6,minmax(0,1fr));row-gap:24px}
}
@media(max-width:590px){
body{padding:0;font-size:15px}.sheet{padding-bottom:30px}
header{padding:7% 0 0}header>:not(svg){margin-left:6%}
h1{margin-top:16px}.art{position:relative;width:76%;margin:0 0 0 auto}
section{padding:22px 0}.lead{text-align:left}
.stats{padding:25px 0 16px;font-size:.85rem}.legend{font-size:.85rem;padding-bottom:20px}
.months{font-size:.73rem}.months i{width:56%}.months li div{height:110px}
.breakdown span:last-child{margin:0;flex-basis:100%}.sitehead,.breakdown{gap:3px 10px}
td,th{padding:2px}.score{grid-template-columns:52px 1fr minmax(46px,auto) 61px;font-size:.8rem}
.gallery ol{display:block}.gallery li{display:flex;align-items:center;gap:16px;text-align:left;width:100%;margin-top:12px}
.gallery h2{text-align:left}.gallery strong{font-size:1.04rem}
.frame{height:107px;flex:0 0 96px;margin:0}.frame img{max-height:90px}
.top li{gap:6px;font-size:1.05rem}aside{padding:26px 6%}.note{padding:18px 0}
}
@media(max-width:380px){.months{grid-template-columns:repeat(6,minmax(0,1fr));row-gap:24px}}
@media print{
body{padding:0;background:white;font-size:11pt}main{box-shadow:none;print-color-adjust:exact;-webkit-print-color-adjust:exact}
header,.stats,.legend,.months,.scores,table,.top li{break-inside:avoid}
header{padding:4% 6%}h1 span{font-size:72pt}.sheet{padding:0 4%}section{padding:4mm 0}
summary{display:none}details::details-content{content-visibility:visible}details>table{display:table}
}
";
    }
}
