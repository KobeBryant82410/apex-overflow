# HORIZONS 文档索引

本目录只保留当前 v23 版本仍然有效的文档。旧地图 SOP、阶段审计、重复材质报告和过时测试截屏已删除；地图参数、资源路径与构建流程以源码和实际资源库为准。

## 技术文档

- [TECHNICAL_ARCHITECTURE.md](TECHNICAL_ARCHITECTURE.md)：当前架构、引擎与资源仓库边界、赛道数据、渲染流送、构建导出、打包和自检。

## 项目入口

- [README.md](../README.md)：项目介绍、操作与第三方许可摘要。
- [PACKAGE-INFO.md](../PACKAGE-INFO.md)：Windows 交付包使用说明。
- [THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md)：第三方数据、模型、字体与音频的来源和许可。
- [engine/README.md](../engine/README.md)：引擎工程目录、运行参数与开发边界。
- [tools/README.md](../tools/README.md)：地图生成器、离线烘焙工具和打包脚本索引。

- 香港扫描外墙烘焙源文件、预览板与校验值见 [art_sources/hongkong_facades/README.md](../art_sources/hongkong_facades/README.md)。

## 维护约定

- 不再为本目录增加按阶段命名的临时 SOP、审计记录或重复报告；参数变化直接更新 `TECHNICAL_ARCHITECTURE.md`。
- `release/godot/assets/` 之外的离线源文件放在 `art_sources/`；可丢弃的日志和中间结果放在 `logs/`，该目录已清空，需要时会由脚本重建。
- 大体积二进制资源、`release/`、`logs/` 与 `.tools/` 不进入 Git。
