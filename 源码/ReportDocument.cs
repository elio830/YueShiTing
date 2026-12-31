using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace Journal
{
    // A standalone reading copy. Only aggregate data and, when explicitly requested,
    // the short ranked lists are written. There is no hidden source library or script.
    static class ReportDocument
    {
        internal static void Save(TrailSummary summary, bool names, string path, CinemaYear cinema = null)
        {
            var bytes = new UTF8Encoding(false).GetBytes(Html(summary, names, cinema));
            Data.AtomicExport(path, file => file.Write(bytes, 0, bytes.Length), ".html");
        }

        internal static string Html(TrailSummary s, bool names, CinemaYear cinema = null)
        {
            var y = s.Timeline.Single();
            string Encode(string value) => WebUtility.HtmlEncode(value);
            string Ratio(int n, int total) => (total == 0 ? 0 : 100m * n / total).ToString("0.##", CultureInfo.InvariantCulture) + "%";
            var html = new StringBuilder(12000);
            string title = s.Period + " · " + YearReview.Title(s);
            html.Append("<!doctype html><html lang='zh-CN'><head><meta charset='utf-8'>")
                .Append("<meta name='viewport' content='width=device-width, initial-scale=1'>")
                .Append(@"<meta http-equiv='Content-Security-Policy' content=""default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'"">")
                .Append("<title>").Append(Encode(title)).Append("</title><style>").Append(Style).Append("</style></head><body><main>");
            html.Append("<header><div class='tag'>阅视听　/　年度手记</div><h1>").Append(Encode(title)).Append("</h1>")
                .Append("<p>按").Append(s.Basis).Append("整理　·　").Append(names ? "个人留存版，含名称和评分" : "仅统计版").Append("</p>")
                .Append("<div class='art' aria-hidden='true'><i></i></div></header><div class='sheet'><div class='stats'>");
            void Stat(string number, string caption) => html.Append("<div><strong>").Append(number)
                .Append("</strong>").Append(caption).Append("</div>");
            Stat(s.WorkCount.ToString(), "部作品");
            Stat(s.Entries.Length.ToString(), "次体验");
            Stat(YearReview.Number(s.Average), "个人均分");
            html.Append("</div>");
            void Chapter(string heading, string value)
            {
                html.Append("<article><h2>").Append(Encode(heading)).Append("</h2><p>")
                    .Append(Encode(value).Replace("\n", "<br>")).Append("</p></article>");
            }
            void Comparison()
            {
                html.Append("<section class='comparisons'><h2>我与大众评分</h2>")
                    .Append("<p>平均分差按我的评分减去平台评分计算，统一为10分制。每个平台只比较双方都有评分的作品。</p>");
                foreach (var platform in s.Comparisons)
                {
                    var n = platform.Rows.Count;
                    html.Append("<div class='site'><div class='sitehead'><h3>").Append(Encode(platform.Label))
                        .Append("</h3><span>").Append(n).Append("部</span><b class='")
                        .Append(platform.MeanDifference < 0 ? "k1" : "k0")
                        .Append("'>").Append(YearReview.Delta(platform.MeanDifference)).Append("</b></div>");
                    html.Append("<div class='bar' aria-hidden='true'>");
                    void Segment(string color, int count) => html.Append("<i class='").Append(color)
                        .Append("' style='width:").Append(Ratio(count, n)).Append("'></i>");
                    Segment("m0", platform.Higher);
                    Segment("same", platform.Tied);
                    Segment("m1", platform.Lower);
                    html.Append("</div><div class='breakdown'><span>我更高 ").Append(platform.Higher)
                        .Append("</span><span>持平 ").Append(platform.Tied)
                        .Append("</span><span>我更低 ").Append(platform.Lower)
                        .Append("</span><span>平均相差 ").Append(YearReview.Distance(platform.MeanDistance))
                        .Append("分</span></div></div>");
                }
                html.Append("</section>");
            }
            foreach (var chapter in YearReview.Chapters(s, names, cinema))
            {
                if (chapter.Key == "我与大众评分") { Comparison(); continue; }
                Chapter(chapter.Key, chapter.Value);
                if (chapter.Key == "每月足迹")
                {
                    html.Append("<table><caption>按月统计的体验次数</caption><thead><tr><th>月份</th>");
                    var kinds = Enumerable.Range(0, 3).Where(k => s.Kind == null || Data.Kinds[k] == s.Kind).ToArray();
                    if (s.Kind == null)
                        foreach (var k in kinds) html.Append("<th class='k").Append(k).Append("'>").Append(Data.Kinds[k]).Append("</th>");
                    html.Append("<th>次数</th><th aria-hidden='true'></th></tr></thead><tbody>");
                    for (int i = 0; i < 12; i++)
                    {
                        html.Append("<tr><th scope='row'>").Append(i + 1).Append("月</th>");
                        if (s.Kind == null) foreach (var k in kinds) html.Append("<td>").Append(y.Counts[i,k]).Append("</td>");
                        html.Append("<td><b>").Append(y.Months[i]).Append("</b></td><td class='plot'><div class='bar'>");
                        foreach (var k in kinds)
                            html.Append("<i class='m").Append(k).Append("' style='width:").Append(Ratio(y.Counts[i,k], y.Peak)).Append("'></i>");
                        html.Append("</div></td></tr>");
                    }
                    html.Append("</tbody></table>");
                }
                if (chapter.Key == "我的评分" && s.Rated > 0)
                {
                    html.Append("<section aria-label='评分分布'>");
                    for (int i = 4; i >= 0; --i)
                        html.Append("<div class='score'><span>").Append(TrailSummary.BandNames[i])
                            .Append("</span><div class='bar'><i class='").Append(i == 4 ? "m1" : "m0").Append("' style='width:")
                            .Append(Ratio(s.Bands[i], s.Bands.Max())).Append("'></i></div><b>").Append(s.Bands[i])
                            .Append("次</b><span>").Append(Ratio(s.Bands[i], s.Rated)).Append("</span></div>");
                    html.Append("</section>");
                }
            }
            html.Append("<footer>阅视听　/　我的足迹 <span>").Append(s.Period).Append("</span></footer></div></main></body></html>");
            return html.ToString();
        }

        const string Style = @"
*{box-sizing:border-box}
body{margin:0;padding:3vw 2vw;color:#243b34;background:#e7ebe5;font:16px/1.82 system-ui,'Microsoft YaHei UI',sans-serif;font-variant-numeric:tabular-nums}
main{width:min(100%,860px);background:#fffdf7;margin:auto;border-radius:18px;overflow:hidden;box-shadow:0 14px 60px #1a382513}
header{isolation:isolate;position:relative;overflow:hidden;color:#1f4339;background:#f8e4c2;padding:clamp(22px,6vw,58px) 7%}
.art,.art i,.art:before,.art:after{position:absolute;display:block;border-radius:50%}
.art{inset:0;overflow:hidden;border-radius:0;z-index:-1}
.art:before{content:'';background:#da7041;width:11%;aspect-ratio:1;right:14%;top:17%}
.art i{width:70%;height:65%;right:-16%;bottom:-32%;background:#85a898;transform:rotate(-9deg)}
.art:after{content:'';width:85%;height:57%;right:-37%;bottom:-24%;background:#32675d;transform:rotate(-15deg)}
.tag,footer{color:#376153;letter-spacing:.12em;font-size:.84rem;font-weight:bold}
h1,h2,strong{font-family:Cambria,'STZhongsong','Songti SC',SimSun,serif}
h1{font-size:clamp(21px,4.1vw,39px);line-height:1.32;margin:26px 0 12px}
p,h2{margin:0} header p{font-size:.86rem;max-width:65%}
.sheet{padding:0 7% 5%}
.stats{display:grid;grid-template-columns:1fr 1fr 1fr;color:#566f64;padding:32px 0;font-size:.87rem}
strong{display:block;color:#1f4339;line-height:1.2;font-size:clamp(23px,5.5vw,44px);overflow-wrap:anywhere}
.stats div:last-child strong,.k1{color:#ac4e2d}
article{padding:23px 0;border-top:1px solid #dcded3;break-inside:avoid}
h2{font-size:1.24rem;color:#235d4c;margin-bottom:4px}
article p{overflow-wrap:anywhere}
table{border-collapse:collapse;width:100%;text-align:right;font-size:.9rem;break-inside:avoid;margin-bottom:24px}
caption{font-size:.83rem;text-align:left;color:#526b61;padding-bottom:10px}
th,td{padding:3px 5px}th:first-child{text-align:left;padding-left:0}.plot{width:44%;padding-left:15px}
tr:nth-child(even){background:#f5f4eb}.bar{height:10px;display:flex;border-radius:4px;overflow:hidden;background:#ebece2}
.k0{color:#20614b}.k2{color:#426387}.m0{background:#29705a}.m1{background:#c46a3d}.m2{background:#6084a9}
section{margin-bottom:23px;break-inside:avoid}
.score{display:grid;align-items:center;grid-template-columns:58px 1fr 64px 72px;font-size:.88rem;padding:4px 0}
.score b,.score span:last-child{text-align:right}
.comparisons{padding-top:23px;border-top:1px solid #dcded3;break-inside:auto}
.comparisons p{margin-bottom:10px;color:#465951;font-size:.95rem}
.site{padding:15px 0 9px;break-inside:avoid}
.sitehead,.breakdown{display:flex;align-items:baseline;flex-wrap:wrap;gap:4px 14px}
.sitehead{margin-bottom:6px}.sitehead h3{margin:0;font-size:1.03rem;overflow-wrap:anywhere}
.sitehead b{margin-left:auto;font-size:1.18rem}.sitehead span,.breakdown{font-size:.86rem;color:#485e52}
.breakdown{margin-top:6px}.breakdown span:last-child{margin-left:auto}
.breakdown span:not(:last-child):before{content:'';display:inline-block;background:#29705a;margin-right:6px;width:9px;height:9px;border-radius:50%}
.breakdown span:nth-child(2):before,.same{background:#99a397}
.breakdown span:nth-child(3):before{background:#c46a3d}
@media(max-width:550px){.breakdown span:last-child{margin:0;flex-basis:100%}.sitehead,.breakdown{gap:3px 10px}}
footer{border-top:2px solid;padding-top:17px;margin-top:18px}footer span{float:right}
@media(max-width:520px){body{padding:0;font-size:15px}main{border-radius:0}.sheet{padding:0 5% 30px}header{padding:29px 5%}header p{font-size:.78rem}.art:before{right:6%;top:10%}h1{font-size:20px}.plot{width:23%}td,th{padding:2px}.score{grid-template-columns:52px 1fr 49px 61px;font-size:.8rem}}
@media print{body{padding:0;background:white}main{box-shadow:none}.bar,.art,header{print-color-adjust:exact}}
";
    }
}
