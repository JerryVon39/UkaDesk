# 季度目录来源

季度目录来自 [bangumi-data](https://github.com/bangumi-data/bangumi-data) 的 `dist/data.json`，按 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) 分发改编数据。TIARA 从 2019Q1 起按北京时间首播日期分季，提取标题、类型、Bangumi 编号、结束日期及原播周档。`index.json` 记录源文件 SHA-256、取得时间、各季条目数和缺封面原因。后续联网更新使用 [Bangumi API](https://github.com/bangumi/api)。

条目缩略图使用 Bangumi 的公开封面接口或相同编号的本地封面副本，缩至最多 100 × 210 像素，按编号去重。封面可能属于各自权利人。目录的数据授权不涵盖封面版权。无 Bangumi 编号或上游缺图的条目显示名称首字占位。

使用 `py tools/build_season_catalog.py <data.json> --checked-at <带时区的取得时间> --covers` 重建。生成缩略图需要 Pillow 和 requests，代理可通过 `--proxy` 配置。日常重建重用现有缩略图，用 `--refresh-covers` 核对来源变化并只替换内容变动的文件。

打包前运行 `node tools/check_season_catalog.mjs --current`，核对 2019Q1 到打包当季的连续性、条目数、缩略图文件及缺图记录。

## 增量排期

v0.89.1 对原有 32 季保留原有数据来源和缩略图。另从 [bangumi-data 0.3.242](https://www.npmjs.com/package/bangumi-data/v/0.3.242) 的 dist/data.json 提取 2027Q1 的节目与播出时段，沿用上述署名与授权。新季度不增加第三方图片，联网时按需加载封面，离线时使用标题占位符。index.json 中的 supplements 按季保存此批数据的版本、取得时间和 SHA-256，metadata_only 标明纯元数据季。

补入新的纯元数据季可用 `python tools/append_season.py <data.json> --checked-at <带时区的取得时间> --version <源包版本>`。随后执行 `node tools/check_season_catalog.mjs --current`。
