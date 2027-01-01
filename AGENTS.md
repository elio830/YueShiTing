# 阅视听开发地图

阅视听是本地优先的 Windows 书影音手记。按使用者提出的具体需求修改。已有记录、附件、备份和榜单应继续可读。使用干净源码与虚构样例工作，不读取、提交或上传私人库、个人缓存、设置、凭据或真实备份。

## 从需求找到代码

| 想做的事 | 源码目录下的起点 | 验收重点 |
|---|---|---|
| 增加榜单、并列、历史评分 | `Selection.cs`、`Collaboration.cs`、`ChartScores.cs` | 先尝试直接导入，保留名次和次序，验证重复导入和历史恢复 |
| 补充作者、导演与译名 | `人物署名.tsv`、`PeopleIndex.cs`、`CreatorDirectory.cs`、`AuthorDirectory.cs` | 同名人物、同作品不同版次、离线查询、重复记录 |
| 修复封面和评分 | `Catalog.cs`、`Covers.cs`、`AlbumRatings.cs`、`BookEditions.cs` | 核对作品身份和版次、分制、来源与日期，断网时保留手动记录 |
| 接入授权的数据源 | `Public.cs`、`Settings.cs`、`Catalog.cs` | 来源开关、请求范围、限速、署名、离线模式和隐私说明 |
| 修改手记或图库 | `Desk.cs`、`Forms.cs`、`JournalMedia.cs`、`JournalBackup.cs` | 旧记录重开、附件顺序、编辑和备份恢复 |
| 保留手记草稿与附件预览 | `EntryDraft.cs`、`EntryDraftStore.cs` | 只查题名不留草稿，核对本机加密、容量、文字恢复、临时预览清理及备份隔离 |
| 整理作品库与待体验 | `Organizer.cs`、`Organization.cs`、`LibraryCare.cs`、`LocalTrash.cs`、`WishPlanning.cs` | 补查只处理已关联作品，核对删除后恢复、选集排序与备注迁移，避免分享泄露 |
| 修改统计、日历与历史定位 | `Footprints.cs`、`FootprintPage.cs`、`FootprintPortrait.cs`、`FootprintCalendar.cs`、`FootprintRecords.cs`、`ExperienceHistory.cs` | 记录与体验日期精度、跨年补记、零分、合署、同日评分冲突、返回明细 |
| 调整年度报告和分享图 | `YearReview.cs`、`YearPages.cs`、`AnnualPoster.cs`、`YearPoster.cs`、`YearPrint.cs`、`CinemaYear.cs`、`CinemaPoster.cs`、`ReportDocument.cs` | 切换范围恢复仅统计，检查HTML转义，验证图片尺寸及无手记附件 |
| 调整大库检索和目录 | `QuickFind.cs`、`LibraryView.cs`、`LibraryIndex.cs`、`HomeItems.cs`、`HomeSearch.cs`、`CandidateFilter.cs`、`CandidateLabels.cs`、`CandidateIdentity.cs` | 快速输入、取消、替换库、分页回查、同名不同编号和无结果 |
| 调整九宫格和海报 | `NineWorks.cs`、`Data.cs` | 保留已有顺序，验证替换、取消、撤销、换封面及导出 |
| 影院和重映 | `CinemaPicker.cs`、`CinemaVisit.cs`、`CinemaYear.cs`、`CinemaPoster.cs` | 完整日期、再次观看、备份和分享的隐私边界 |
| 中文译名与译本 | `FilmTitleLookup.cs`、`TranslatedBooks.cs`、`TitleHints.cs` | 同名异作、编号冲突、收录和单行本 |
| 扩展分享与手机上传 | `Sharing.cs`、`SharePackage.cs`、`PhoneControls.cs`、`PhoneTransfer.cs`、`PhonePairing.cs`、`PhoneUpload.html`、`PhoneUsb.cs` | 默认隐私、预览确认、会话失效和附件限制 |

## 让本地目录更丰富

- 普通榜单无需编译。按 `docs/AI协作指南.md` 把获准使用的清单转成 UTF-8 TSV，先导入 `docs/榜单导入示例.tsv`。原站入口和本地排名快照用途不同。`Assets.cs` 为旧版配套资源提供兼容读取，不需要这些文件也能编译、写手记和建立自己的榜单。
- 人物表按制表符分列，空列也保留。人物行依次为`@`、人物ID、类别、中文名、原名、竖线分隔的别名、Open Library作者ID列表。音乐人可在第8列记录Wikidata人物编号，主键为MB加不带连字符的MusicBrainz编号。同一个人的不同身份分别建立目录。
- 作品行依次为`+`、作品ID、外部编号、年份、原名、中文名、可选的别名列表。影视用Wikidata与IMDb编号，图书用Wikidata与Open Library作品编号，仅有可核查的Open Library编号时保留空的Wikidata列。仅有Open Library作者号时可以使用该作者号作为书籍人物主键。有公开出处、只能确认署名的图书保留空的作品编号和外部编号，生成本地条目。音乐的第二列是可选发行组编号，第三列是专辑、EP或单曲。按类别和人物ID找作品，用准确的作品编号核对，保留合著和同名歧义。新增标题需要检查近似词不会被用作自动归属的证据。
- 编号解析见`SearchReference.cs`，来源暂停与短期复用见`CatalogTraffic.cs`，版本一致性见`SourceIdentity.cs`，评分及历史快照显示见`RatingTiles.cs`和`RecordedRatings.cs`。校验无效链接、来源关闭、超时、验证、过期评分和切换页面后迟到的结果。
- 原站链接不等于数据许可。仅使用允许的接口或用户有权处理的资料，保留来源和手填值，不自动分发第三方排名、海报、评论或私有索引。旧适配代码不意味着当前允许访问这些站点。Fork 后如对外发布，请更新 `Public.cs`、`Settings.cs`、`Collaboration.cs` 中的联系信息、来源标识、仓库链接和更新地址。

## 交付前

按 `BUILD.md` 执行 `python -X utf8 build.py`。在 `测试/Checks.cs` 增加能复现改动的离线测试。用新目录验收，报告改动文件、运行结果、未验证项和回退方法。打包只选源码构建产物和列出的公开文件。保留 MIT 声明及第三方许可。除非使用者明确要求，不代其发布或提交外部反馈。
