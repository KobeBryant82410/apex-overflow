# HORIZONS 文档索引

本目录只保留与当前 v23 工作树一致的长期文档。阶段交接单、备菜调研 SOP、逐次封包记录和测试截图不作为正式文档保留；地图参数、资源路径与构建流程以源码、实际资源库和下列索引为准。

## 架构

- [TECHNICAL_ARCHITECTURE.md](architecture/TECHNICAL_ARCHITECTURE.md)：当前架构、引擎与资源仓库边界、赛道数据、渲染流送、构建导出、打包、自检与性能基线。

## 工程与工具

- [engine/README.md](../engine/README.md)：Godot 工程结构、运行参数、目录边界与开发约定。
- [tools/README.md](../tools/README.md)：地图生成器、离线烘焙、材质导出和打包脚本索引。

## 美术与资源

- [art_sources/hongkong_facades/README.md](../art_sources/hongkong_facades/README.md)：香港扫描外墙贴图的源文件、烘焙输入、预览与校验值。
- [art_sources/material_library/README.md](../art_sources/material_library/README.md)：统一材质库、38 个 Blender Asset Browser 资产、CC0 PBR 来源与 Godot 接入。
- `art_sources/audio_sources/`：引擎声重建用的 7 段 CC0 原始采样 MP3（供 `engine/tools/rebuild_engine_banks.py` 读取）。
- `art_sources/hongkong_reference/`：香港离线生成脚本共用的几何参考缓存（街区几何、建筑轮廓、地标精确边界与运行时包围盒 CSV），供路线拼接、路缘、绿化与底商大堂生成器读取。

## 交付与运行

- [README.md](../README.md)：项目介绍、操作、玩法与第三方许可摘要。
- [PACKAGE-INFO.md](../PACKAGE-INFO.md)：Windows 交付包使用说明。
- [THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md)：第三方数据、模型、字体与音频的来源和许可。

## 维护约定

- `docs/architecture/` 存放跨模块架构、性能基线与全局边界；参数变化直接更新对应架构文档，不再新增阶段交接单、调研 SOP、交付进度或重复审计报告。
- `engine/`、`tools/` 与 `art_sources/` 的说明文档跟随各自模块保存，并在本索引统一登记。
- 离线资源库统一收在 `art_sources/`（材质库 `material_library/`、`exterior_wall/`、`hongkong_facades/`，引擎声采样 `audio_sources/`，香港几何参考缓存 `hongkong_reference/`）；其余离线源文件也放在 `art_sources/`。可丢弃的日志、截图和中间结果放在 `logs/`，需要时由脚本重建，脚本不得把唯一副本留在 `logs/`。
- 大体积二进制资源、`release/`、`logs/` 与 `.tools/` 不进入 Git。
