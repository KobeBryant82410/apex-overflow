# 开源依赖与许可审计（OSS Audit）

审计时间：2026-12-19。范围：`package.json` 直接依赖、打包字体、以及仅作方法调研的开源赛车项目。

## 1. 随应用分发/构建的直接依赖

| 组件 | 版本 | 许可 | 用途 | 结论 |
| --- | --- | --- | --- | --- |
| three | ^0.180.0 | MIT | WebGL 渲染、GLTF 加载、后期处理 | 兼容，保留 LICENSE 归属 |
| @dimforge/rapier3d-compat | ^0.17.3 | Apache-2.0 | 刚体/碰撞/射线悬架物理 | 兼容，保留 NOTICE 归属 |
| @fontsource/barlow | ^5.3.1 | 包 MIT；字体 SIL OFL 1.1 | HUD/大厅拉丁与数字字体 | 兼容，本地打包离线 |
| @fontsource/barlow-condensed | ^5.3.1 | 包 MIT；字体 SIL OFL 1.1 | 遥测/计时斜体窄体数字 | 兼容，本地打包离线 |
| vite（devDependency） | ^7.1.0 | MIT | 本地开发与生产构建 | 分发产物不含 dev 依赖 |

核对方式：`package.json`、`package-lock.json`、各包 `node_modules/*/LICENSE` 与 `@fontsource/*` 字体许可说明；构建产物 `dist/assets` 内无外部 CDN URL。

## 2. 仅作方法调研、未复制代码/素材的开源游戏

| 项目 | 仓库 | 许可（GitHub 识别） | 使用边界 |
| --- | --- | --- | --- |
| SuperTuxKart | supertuxkart/stk-code | NOASSERTION（代码 GPL-2.0-or-later，素材另有许可） | 未引入任何源码/资源；仅参考 HUD 分区与氮气槽交互 |
| VDrift | VDrift/vdrift | GPL-3.0 | 未引入源码/资源；仅参考调校参数面板信息架构 |
| Stunt Rally | stuntrally/stuntrally | GPL-3.0 | 未引入源码/资源；仅参考拉力赛段与多路面设计 |
| Speed Dreams | argos-research/speed-dreams | GPL-2.0 | 未引入源码/资源；仅参考赛道数据驱动与遥测读数呈现 |
| Trigger Rally | CodeArtemis/TriggerRally | NOASSERTION（GPL 系，需以仓库 LICENSE 为准） | 未引入源码/资源；仅参考 WebGL 拉力赛流程 |

> 结论：仓库中不包含上述 GPL 项目的代码、模型、贴图、音频或赛道数据；`docs/OPEN_SOURCE_METHODS.md` 记录的是通用设计方法。未来若需直接复用任何 GPL 代码或素材，必须单独进行许可合规评估并保留对应版权声明。

## 3. 素材与离线检查

- 应用运行所需 JS/CSS/WASM/字体/纹理/模型/HDR 均由本地 `dist/` 提供；原生宿主通过 `https://apex.game` 虚拟域映射，不访问外网。
- `src/main.js` 顶部仅引入本地 `@fontsource/*` 字体文件；`index.html` 无 Google Fonts、无 CDN `<script>`/`<link>`。
- 自动化验收中的“网络请求仅限本地 apex.game / 内联资源”检查项覆盖运行时外链风险。

