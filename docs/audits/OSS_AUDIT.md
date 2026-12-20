# APEX OVERFLOW · Godot 原生包开源与素材审计

审计对象：`release/godot/ApexOverflow.exe` 与其 `assets/`、`native-engine/ApexOverflow/` 源码。历史 Three.js / WebView2 目录不作为当前运行入口，也不进入本交付 zip。

## 1. 运行时与引擎

| 组件 | 版本 / 位置 | 许可 | 用途与合规 |
| --- | --- | --- | --- |
| Godot Engine | 4.8 stable Mono；导出模板随 exe | MIT | 原生场景、渲染、窗口、音频与输入；许可随发行版由 Godot 提供 |
| .NET 运行时 | 随 `release/godot/data_ApexOverflowNative_windows_x86_64/` 分发 | MIT | Godot Mono / C# 运行环境 |
| Barlow / Barlow Condensed | `assets/fonts/` | SIL OFL 1.1 | HUD、计时、数字字体；包内保留 OFL 文本 |
| Noto Sans SC / ZCOOL QingKe HuangYou | `assets/fonts/` | SIL OFL 1.1 | 中文界面与赛道文字字体；包内保留 OFL 文本 |

原生 C# 玩法、天气、城市塔楼、隧道、门架、看台、飞坡、镜头、物理与实录音频重采样代码为本项目原创；不引入 GPL 项目代码。

## 2. 车辆与写实人物

| 素材 | 面数 / 数量 | 来源与作者 | 许可 | 本地证据 |
| --- | --- | --- | --- | --- |
| Ferrari 458 Italia (`apex-gt`) | 358,788 | three.js example model / vicent091036 | CC-BY-4.0 | `THIRD_PARTY_NOTICES.md`、`assets/models/ferrari_decoded.glb` |
| Audi 90 quattro GTO (`redwood-r5`) | 199,748 | Sketchfab · Tiaan.Pretorius | CC-BY-4.0 | `THIRD_PARTY_NOTICES.md`、`assets/models/audi_a90.glb` |
| Ford Ranger Raptor (`dune-t4`) | 983,460 | Sketchfab · haraldina | CC-BY-4.0 | `THIRD_PARTY_NOTICES.md`、`assets/models/ranger_raptor.glb` |
| Toyota GR Supra A90 (`neon-rs`) | 1,443,726 | Sketchfab · thelightning | CC-BY-4.0 | `THIRD_PARTY_NOTICES.md`、`assets/models/gr_supra.glb` |
| Microsoft Rocketbox 观众 | 12 个写实扫描变体，约 6,660–9,208 面/人 | Microsoft Rocketbox / ch-bas 转换链 | MIT | `THIRD_PARTY_NOTICES.md`、`assets/crowd/baked/`、`LICENSE-ROCKETBOX.md` |

车辆以原生高精度 GLB 载入并校准朝向/比例/落地，不替换为程序化积木车；观众为烘焙姿态，不含运行期动画重定向。

## 3. 植物、岩石、山体、天空与音频

| 素材组 | 数量 / 实测 | 来源 | 许可 | 本地证据 |
| --- | --- | --- | --- | --- |
| Poly Haven 植物 | 高模针叶树苗、灌木、蕨类、草、野花等；运行时按完整网格实例化 | Poly Haven | CC0-1.0 | `THIRD_PARTY_NOTICES.md`、`assets/nature/plants/*/asset.json` |
| Poly Haven 岩石 / 路侧 | 2K glTF 岩面、街灯、花箱等；`mountainside` 153,472 面 | Poly Haven | CC0-1.0 | `THIRD_PARTY_NOTICES.md`、`assets/nature/rocks/`、`assets/nature/city/` |
| DEM 山体 | Matterhorn / Eiger / Dolomites / Mont Blanc；各 164,673 顶点 / 327,680 面 | Mapzen / AWS Open Data Terrain Tiles（Terrarium z13，3×3 裁切重采样）并遵循原始数据署名 | 开放地形数据条款，逐项见资产 meta | `assets/nature/mountains/*/meta.json`、`THIRD_PARTY_NOTICES.md` |
| Poly Haven Pure Sky | 4 张 4K HDR：partly cloudy / overcast / night / sunset，约 72 MB | Poly Haven | CC0-1.0 | `assets/sky/README.md`、`THIRD_PARTY_NOTICES.md` |
| Freesound 引擎录音 | 7 条 CC0 源录制 → 4 套 `.gab.gz`（apex-gt / redwood-r5 / dune-t4 / neon-rs） | PritzProductions、marcelweiss、dezoris、eklensounds、Alex_hears_things、jtvdb、editboy23 | CC0-1.0 | `assets/audio/engines/SOURCES.md`、`manifest.json`、`THIRD_PARTY_NOTICES.md` |

## 4. GitHub / 开源方案采用方式

| 方案 | 许可 | 本项目采用方式 | 是否复制运行时代码 |
| --- | --- | --- | --- |
| billpwchan/neon-zenith | MIT | 都会退台体量、塔冠、LED 立面、巨幅招牌与夜间层次语法 | 否；以原创 Godot C# 塔楼生成器实现 |
| xikhar/cybercity | ISC | 街铺/招牌/雨棚/连桥/高架/霓虹立面与雨夜分层思路 | 否；按算法思想移植到 Godot 程序化生成 |
| Rototu/procedural-skyscraper-city-generator-and-shader | MIT | 摩天楼轮廓与立面节奏参考 | 否 |
| pmndrs/racing-game | MIT | 赛道/车辆后处理与工程化分层参考 | 否 |
| @dgreenheck/ez-tree | MIT | 枝叶生成与树种结构研究；Godot 侧以 Poly Haven 实拍高模植物替代运行时低模树 | 不随原生包分发 |
| kS222138/TCA_Weather_System | MIT | 双云量/云速/雾密度/雨强预设分层方法 | 否；`WeatherSystem.cs` 为原创实现 |

上述项目用于研究与算法级借鉴，未有 GPL 或来源不明代码混入当前原生运行时。详细调研见 `docs/GITHUB_RENDERING_RESEARCH.md`、`docs/GITHUB_VEHICLE_RESEARCH.md`、`docs/GITHUB_BIOME_RESEARCH.md`、`docs/GITHUB_TRANSITION_RESEARCH.md`。

## 5. 离线与分发检查

- 游戏所需模型、贴图、天空、字体、音频与 .NET 运行时均在本地，无 CDN / 在线 API 依赖。
- `release/godot/assets/` 与工程 `assets/` 经 `robocopy /MIR` 同步，各 289 个文件、775.9 MB。
- `release/APEX-OVERFLOW-v1.0-win64.zip` 仅收录原生游戏、工程源码、当前文档与最终 16 张截图；不收录历史浏览器入口、过程截图、`qa_shots`、旧构建或临时日志。

## 6. 如实说明

- `THIRD_PARTY_NOTICES.md` 保留工作区历史网页依赖条目以便追溯，但当前 zip 不包含 `src/`、`public/`、Three.js 或 Rapier 运行时。
- CC-BY-4.0 车辆要求在再分发时保留作者、来源链接、许可与改动说明；这些内容均保留在根目录 `THIRD_PARTY_NOTICES.md`。
