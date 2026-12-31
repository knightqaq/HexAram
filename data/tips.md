# 海克斯玩法短签

`tips.json` 以强化 ID 为键，覆盖腾讯 101 快照的 235 枚常规强化和原备用库。新增 1337「尊我为王」按腾讯强化表概括其触发条件。每条用 4 至 9 个汉字概括一项主要机制，供快速辨认。短签省略部分效果、数值、冷却和任务条件。文中的一、二、三技能对应默认的 Q、W、E，大招对应 R。「指定技能」指本次被强化的技能。

## 核对依据

- [腾讯国服海克斯大乱斗强化表](https://game.gtimg.cn/images/lol/act/img/js/kiwi/kiwi_augments.json) 以 `augmentID` 匹配本地表，读取中文名称和完整 `desc`。简略 `tooltip` 会省去部分效果。例如 1045 的完整描述补充了灼烧对基础技能冷却时间的影响。该地址会更新，本次所读文件的 SHA-256 为 `74c38ce654b08b495df7ea79a1ba76713fa9a0328e2dc365598178707057cb53`。
- [腾讯国服 26.24 版本公告](https://lol.qq.com/gicp/news/410/37104441.html) 用于核对焚天、单曲红人、电涌力场、大腕等改动。电涌力场的触发方式在静态资料和版本公告间存在差异，短签仅概括场内效果。
- [国服 26.24 强化快照](https://github.com/wj06194119/hexaram-agent/blob/3f424b6b2476fadb60495eb3553429ff4459dc83/data/processed/augments.json) 和[资料索引](https://github.com/wj06194119/hexaram-agent/blob/3f424b6b2476fadb60495eb3553429ff4459dc83/data/processed/sources.json) 辅助核对技能槽位及装备升级。腾讯表对 2140 和 2143 没有给出机制文字。2140 依据此快照归纳，2143 另有版本公告确认。

短签按上述信息独立撰写。它们不参与样本统计或胜率计算。
