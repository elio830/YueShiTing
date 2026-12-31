# 第三方组件和资料

- 二维码编码使用 [ZXing.Net 0.16.10](https://github.com/micjahn/ZXing.Net)，作者 Michael Jahn，基于 ZXing。随程序嵌入未修改的 .NET Framework 4.8 组件。[Apache License 2.0 全文](ZXing.Net-LICENSE.txt)。组件沿用 Apache 2.0 许可。源码构建时从 NuGet 获取依赖，WebView2 许可和 NOTICE 随构建结果分发。MIT 许可只覆盖作者有权授权的代码和文档，不替代第三方条款。
- 作品资料可能来自 [Open Library](https://openlibrary.org/developers/api)、[Wikidata](https://www.wikidata.org/wiki/Wikidata:Data_access) 与 [MusicBrainz](https://musicbrainz.org/doc/About/Data_License)。目录条目、评分与具体出版版本可能不一致。请以原站为准，转载前核对该项内容的许可。
- 软件可展示用户导入的资料、旧版快照和外部链接。平台名称、商标、封面、文字和榜单归相应权利人所有。列出来源不表示平台背书，也不授予转载权。公开预览包未附原版榜单排名或原版私用索引。本版内置的日夜海岸插画和截图中的虚构作品封面由AI生成，仅作界面和演示用途。
- 原站阅读器采用 Microsoft WebView2 SDK 1.0.4370.26，随包保留 Microsoft 版权声明、许可条款和免责声明，见 `组件/原站阅读器/LICENSE.txt` 和同目录的 `NOTICE.txt`。运行时由系统环境单独提供。
- .NET Framework 由 Windows 环境提供。示例手记和示例榜单为演示编写。

## 联网资料的使用范围

本程序使用 [NeoDB API](https://neodb.social/pages/terms) 进行非商业的作品检索、版本核对、封面和汇总评分查询，使用 [Bangumi API](https://github.com/bangumi/api) 获取条目、封面与评分。可在「资料来源与关于」分别关闭。只查询公开条目信息，不通过这些接口收集用户帖文、个人标记或评论。封面、平台资料和原站评论可能另有权利限制，请勿将本地缓存作为素材库发布。关联豆瓣的书籍版次可来自 NeoDB 的同一作品记录。Wikidata 转引的分数可能对应较早日期，请核对卡片出处。

Wikidata 的结构化数据采用 CC0。网页文字和图片可能另有许可。MusicBrainz 核心数据采用 CC0，其余补充数据适用 CC BY-NC-SA 3.0，本程序按补充数据条件对待 MusicBrainz 社区评分。评分卡标出来源、原始分制与查询日期，可打开对应条目。请保留来源及[许可链接](https://creativecommons.org/licenses/by-nc-sa/3.0/)，核对署名、非商业和相同方式共享等条件。Open Library 的书目服务和[封面服务](https://openlibrary.org/dev/docs/api/covers)供按需查询，获取封面不代表取得图片的再分发许可。请勿批量抓取或绕过服务限制。分享资料卡前，请检查封面、摘录、评分等内容的来源与使用条件。

## 内置署名

“人物署名.tsv”使用[Wikidata结构化数据](https://www.wikidata.org/wiki/Wikidata:Data_access)中的作者（P50）、导演（P57）、表演者（P175）、作品编号、名称和原题名等事实，并补充经核对的[Open Library书目](https://openlibrary.org/developers/api)、常见译名及别名。Wikidata结构化数据使用[CC0](https://creativecommons.org/publicdomain/zero/1.0/)。Open Library标识可在[作者与作品目录](https://openlibrary.org/)核对。音乐目录保留可用的MusicBrainz标识。署名与标题供检索，条目可能不完整，译名、年份和版本请以原始资料为准。目录没有附带平台评论、封面、歌词、录音或私用排名。

部分中文书目仅有作者和题名。此类条目没有自动关联的网上版本、平台编号、年份或评分。李娟、班宇和西西的部分作品分别核对了中国作家网的[李娟作品介绍](https://www.chinawriter.com.cn/book/2013-09-16/3887.html)、[李娟创作资料](https://www.chinawriter.com.cn/n1/2024/0617/c458526-40258436.html)、[班宇作品介绍](https://www.chinawriter.com.cn/n1/2023/0315/c403994-32644474.html)和[西西生平与作品](https://www.chinawriter.com.cn/n1/2022/1223/c403994-32592454.html)。仅收录必要的书目信息。部分同名作品补充了辨识用的剧季信息，如[2017年的《双峰镇》第三季](https://media.people.com.cn/n1/2017/0612/c40606-29333655.html)。

部分小众书目与纪录片另核对了[中国作家网《雨》](https://www.chinawriter.com.cn/n1/2018/0516/c405086-29993657.html)、[新潮社《雪の練習生》](https://www.shinchosha.co.jp/book/436104/)、[Planeta《El entenado》](https://www.planetadelibros.com.ar/libro-el-entenado/448871)和[Nippon Connection《三里塚 第二砦の人々》](https://db.nipponconnection.com/ja/film/765/n-a)。题名和署名不等于某个发行版本，缺少可靠作品编号的条目只提供本地检索。

## 外部站点

IMDb、豆瓣、Pitchfork、Rate Your Music、NeoDB、Discogs 等为外部站点，原站入口用于查找和核对信息。公开预览版不提供这些网站的批量采集服务。请遵守站点条件。保存到个人手记的内容不一定适合公开转发。

如认为软件所含内容存在权利问题，请发邮件到 [loafer21@163.com](mailto:loafer21@163.com)，附软件版本、具体位置、来源链接及权利说明。无需提交完整个人库。

## 署名与译名

人物目录采用 [Wikidata 结构化数据](https://www.wikidata.org/wiki/Wikidata:Licensing)（CC0），按P50（作者）、P57（导演）和P175（表演者）整理部分公开署名，结合人物别名和作品编号核对。莱姆中文书名参考[中国作家网访谈](https://www.chinawriter.com.cn/n1/2021/1018/c405057-32256755.html)。这些数据供检索使用，可能有遗漏、异译、合著和不同版本。

## 中文检索与版本

《智利之夜》等作品的原名、常见中文译名、作者与出版信息可按[Wikidata作品编号](https://www.wikidata.org/wiki/Q432236)、[Open Library原作编号](https://openlibrary.org/works/OL712021W)和ISBN核对。书目表仅提供版本识别信息，不包含书籍正文、图片或评论。

“参考译名.tsv”供检索内置公开目录中的书籍和影片，部分名称由[Helsinki-NLP/opus-mt-en-zh](https://huggingface.co/Helsinki-NLP/opus-mt-en-zh)辅助翻译，可能有误。程序未包含模型权重或IMDb数据集。
