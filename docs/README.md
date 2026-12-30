# HORIZONS 文档索引

本目录只保留当前 v23 版本仍然有效的文档。旧地图 SOP、阶段审计、重复材质报告和过时测试截屏已删除；地图参数、资源路径与构建流程以源码和实际资源库为准。

## 技术文档

- [TECHNICAL_ARCHITECTURE.md](TECHNICAL_ARCHITECTURE.md)：当前架构、引擎与资源仓库边界、赛道数据、渲染流送、构建导出、打包和自检。

## 项目入口

- [README.md](../README.md)：项目介绍、操作、实机画面与第三方许可摘要。
- [PACKAGE-INFO.md](../PACKAGE-INFO.md)：Windows 交付包使用说明。
- [THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md)：第三方数据、模型、字体与音频的来源和许可。
- [engine/ApexOverflow/README.md](../engine/ApexOverflow/README.md)：引擎工程目录、运行参数与开发边界。
- [tools/README.md](../tools/README.md)：地图生成器、离线烘焙工具和打包脚本索引。

## 保留的截图

根目录 README 使用的实机画面：

- [首页大厅](screenshots/v23/lobby-final.png)
- [C7 Grand Sport 展示](screenshots/v23/lobby-c7-grand-sport.png)
- [云湾都会起点](screenshots/city-v21/city-start-v21.png)
- [云湾都会行驶](screenshots/city-v21/city-auto-v21.png)
- [天脊大奖赛雪峰高原](screenshots/godot-weather-alpine.png)
- [落日峡谷红岩晚霞](screenshots/godot-weather-dune.png)
- [赤杉拉力雨中冲线](screenshots/godot-redwood-finish.png)
- [冲线结算](screenshots/ui-v20/08-results.png)

材质库预览：

- [瑞士外墙 PBR 材质库](screenshots/exterior-wall-library.png)
- 香港扫描外墙烘焙的源文件、预览板和校验值见 [art_sources/hongkong_facades/README.md](../art_sources/hongkong_facades/README.md)。

## 维护约定

- 不再为本目录增加按阶段命名的临时 SOP、审计记录或重复报告；参数变化直接更新 `TECHNICAL_ARCHITECTURE.md`。
- `release/godot/assets/` 之外的离线源文件放在 `art_sources/`；可丢弃的日志和中间结果放在 `logs/`。
- 大体积二进制资源、`release/`、`logs/` 与 `.tools/` 不进入 Git。
