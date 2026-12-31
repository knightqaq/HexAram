# HexAram · 国服海克斯大乱斗统计

[打开离线查询页](16.24/20261230/查询.html)　[SQLite 数据库](16.24/20261230/HexAram.sqlite)　[重建快照](16.24/20261230/snapshot.json.gz)

双击「查询.html」即可离线使用。默认显示布兰德的全部组合。搜索英雄名、称号、英文名或 ID，点击表中符文名可反查英雄。默认不限制样本量，勾选“样本 ≥ 3,000”可以隐藏小样本。

## 统计范围

数据来自[腾讯 101 海克斯大乱斗榜](https://101.qq.com/#/rankings/hextech)，使用[腾讯英雄表](https://game.gtimg.cn/images/lol/act/img/js/heroList/hero_list.js)与[腾讯符文表](https://game.gtimg.cn/images/lol/act/img/js/kiwi/kiwi_augments.json)的数字 ID 和中文名。每次构建单独保存一个版本、一个统计日。没有引入旧数据库的统计或推算补值。

16.24 快照标注的统计日为 2026-12-30，采集于北京时间 2026-12-31。英雄组合按全部地区、全部轮次、全部品阶和全部收益筛选读取。统计日取接口的 dtstatdate，不能据此确定统计起点或推断这些都是单日数据。

- 173 位英雄，235 枚常规符文，23,082 组可查询统计，其中 510 组样本量不足 3,000。没有记录的组合视为未知。样本量不可跨符文相加作为独立对局数。
- 总榜原始 241 个 ID，按 101 展示口径保留白银 71 枚、黄金 92 枚、棱彩 72 枚。无有效品阶的 0、3170 至 3173、3176 共 882 组单独存放。3170 至 3173 在腾讯静态表分别对应五杀摇滚的 Q、W、E、R。静态表共 246 条，另外 6 条缺少对应榜单统计。
- 品阶使用 101 的榜单值。2010 双发快射在 101 为黄金，静态表为棱彩。2078 连锁反应在 101 为棱彩，与旧库不同。保留各自来源的原值，游戏当前品阶仍需独立验证。
- 按 ID 分组逐一复核全部 241 条总榜。组合覆盖英雄数、样本总量应完全一致，样本加权后的胜率、胜率差、可靠收益与总榜的偏差均不得超过 0.005 个百分点。英雄概况另与英雄榜对照。

## 指标

以[布兰德的 101 英雄页](https://101.qq.com/#/hero-detail?heroId=63&mode=hextech&version=16.24)和[炼狱导管的 101 详情页](https://101.qq.com/#/augment/1045?version=16.24)为例，这组统计有 2,140,811 个样本，组合胜率为 55.26%。历史关联无法证明选择这枚符文会带来同等收益。

| 查询列 | 含义 |
|---|---|
| win_rate_pct | 101 公布的该英雄与符文组合胜率，单位为百分比。接口未给组合精确胜场，保留公布精度。 |
| samples | 组合的 sample 原值。 |
| pick_rate_pct | 与 101 英雄页全部轮次的计算一致，组合样本量除以英雄概况总样本量，保留两位小数。不能用来估计选卡时出现该符文的概率。 |
| lift_pp | 官方胜率差，单位为百分点。示例的比较基准为 49.93%，胜率差 +5.33 个百分点。布兰德概况总胜率为 50.26%，两者口径不同。 |
| reliable_gain_pp、upper_pp | 101 的保守收益及上界，按来源原值记录。未假设具体置信水平或算法。 |
| tier、source_rank | 来源评级与原始行序。行序包含特殊项，跟按组合胜率排序的名次不同。 |

## 使用 SQLite

每个库独立保存快照。优先查询视图 `hero_augment`。底表 `heroes`、`augments`、`pairs` 的 `*_bp` 列用整数基点存储，5526 对应 55.26%。`catalog` 存静态目录，`excluded` 存无有效品阶的组合。来源地址、采集时间可在 `sources` 查询。

```sql
SELECT hero, augment, win_rate_pct, samples, reliable_gain_pp
FROM hero_augment
WHERE hero_id = 63 AND augment_id = 1045;

SELECT hero, win_rate_pct, samples
FROM hero_augment
WHERE augment_id = 1045 AND samples >= 3000
ORDER BY win_rate_pct DESC, samples DESC;
```

## 采集与重建

本项目使用 Node.js 24 测试。下列命令在项目根目录执行，不依赖第三方包。仅在需要更新时联网运行采集命令。第二条命令使用第一条输出的版本号与统计日期。

```powershell
node tools/tencent/collect.mjs 16.24
node tools/tencent/build.mjs 16.24 20261230
```

采集最多并发两路。已通过基本校验的响应留在 `.qa/t101/版本/日期/`。网络中断后重跑，脚本先确认统计日，再复用同一日期的缓存。日期发生变化会另建目录。腾讯页面接口若调整字段，需复核字段含义后再更新。构建通过完整性检查才输出到 `data/tencent/版本/日期/`。

`snapshot.json.gz` 保存组合与榜单原始数字串、必要的静态字段、请求地址与采集时间。可在没有采集缓存和网络的机器上重建。下列测试专门验证本次固定快照。

```powershell
node tools/tencent/build.mjs 16.24 20261230 --replay
node --test tools/tencent/database.test.mjs
```

HexAram 0.4.0 已直接接入本目录的 SQLite 快照。随附数据库在构建时按原文件复制，客户端启动时只读加载。后续更新可将新库放到 `%LOCALAPPDATA%\HexAram\HexAram.sqlite`，退出并重启客户端。详见[客户端数据库接口](../database.md)。查询页继续独立可用。
