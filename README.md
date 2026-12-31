# HexAram

面向《英雄联盟》国服海克斯大乱斗的 Windows 桌面助手。选卡时在对应卡牌旁显示同英雄、同品阶的历史排名，选完自动收起。选人阶段可按需导入六格推荐出装。

![HexAram 主界面与三选一示例](docs/preview.png)

## 使用

1. 在 Windows 10 或 11 x64 上安装 .NET 8 桌面运行时，确认系统有 .NET Framework 4.8 和简体中文 OCR。
2. 运行构建产物中的 `HexAram.exe`，将游戏设为无边框或窗口化。可在主界面切换三选一、四选一，或用「测试截图」离线检查识别效果。
3. 需要出装时，在海克斯大乱斗选人期间点击「导入当前英雄」，或开启默认关闭的「选人自动导入」。程序写入前备份原装备页，只维护一页 HexAram 自定义装备方案。

详见[使用说明](使用说明.md)。悬浮窗使用本机 OCR，鼠标点击穿透到游戏。程序不注入游戏、不读取进程内存、不自动选卡或购买装备。

## 从源码构建

使用 Windows x64、PowerShell 7 和 .NET 8 SDK。在仓库根目录运行以下命令，构建脚本会先从源码编译 OCR 组件。

```powershell
./build.ps1
```

输出位于 `dist/HexAram/` 和 `dist/HexAram-<版本>-win-x64.zip`。运行完整离线测试还需 Node.js 24 和 Windows 简体中文 OCR。

```powershell
./build.ps1 -Test
node --test tools/tencent/database.test.mjs tools/gear/gear.test.mjs
```

## 数据

- 默认载入[腾讯 101 统计快照](data/tencent/README.md)，需要系统 SQLite 3.37 或更高版本。统计日为 2026-12-30，覆盖 173 位英雄、235 枚常规符文和 23,082 组记录。样本量不足 3,000 的组合不参与排名。
- 客户端在启动时读取本地数据库。可按[数据库接口说明](data/database.md)替换 SQLite 文件，或使用兼容的 JSON 文件。当前版本不自动联网更新。
- [装备推荐](data/gear.md)单独维护。核心三件与补充装备来自不同统计口径，六格组合未单独统计胜率。

## 许可与声明

HexAram 原创代码采用 [MIT License](LICENSE)，版权归 Paget 所有。第三方数据、商标及游戏素材保留各自权利。备用统计和出装数据适用 [CC BY-NC 4.0](data/LICENSE)，须署名并限非商业使用，详见[数据来源与署名](data/README.md)。MIT 许可不授予腾讯 101 数据的再分发权。

本项目未获 Riot Games 或腾讯背书。选人导入依赖本机 League Client API，接口可能随版本变化。发布或使用前请核对所在服务器的相关规则。
