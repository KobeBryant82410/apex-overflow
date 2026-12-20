# APEX OVERFLOW · 最终验收（v21，2026-12-20）

验收对象：`D:\RACING GAME\release\godot\ApexOverflow.exe`（Godot 4.8 Mono，Windows x64，RTX 4060 Laptop / Vulkan Forward+）。  
当前源码：`D:\RACING GAME\engine\ApexOverflow\`。  
完整架构与性能修复说明：[TECHNICAL_ARCHITECTURE.md](TECHNICAL_ARCHITECTURE.md)。

## 1. v21 云湾都会性能修复

### 1.1 根因

旧版云湾都会在 17,244 棵行道树的多重绘制中直接使用完整扫描网格：

| 扫描树 | 单株三角面 |
| --- | ---: |
| `tree_small_02` | 2,062,487 |
| `fir_sapling_medium` | 685,046 |

百万级面数被逐实例重复绘制，同时首次启动在运行时生成 LOD 额外耗时约 8 秒，导致修复前平均约 **1260.6 ms/帧**。问题根因是行道树 LOD/合批策略，而不是建筑总量本身。

### 1.2 修复内容

- `CityTreeKit.cs`：使用 `ImporterMesh` 生成 6 档原生 LOD，并压实为显式 `ArrayMesh`；运行时优先加载预烘焙 `.res`。
- 预烘焙产物：`assets/models/city_trees_scan/baked/`，共 **16 文件 / 57,017,138 字节**。
- `BuildLayered(...)`：按“来源资产 + 空间格 + 距离带”分块建立 `MultiMesh`，Hero / Street / Far 分别使用 L2–L5 档位与分级可见距离。
- `CityVisionBuildings.cs`：街屋可见 780 m / 分块 260 m；屋顶塔冠改远景原型、关阴影、可见 850 m；`nearBudget` 18 → 6；主塔 near 980 → 820 m、far 2,700 → 2,100 m、天际线 3,100 → 2,500 m。
- 保留 `[CityTreeKitProfile]` / `[CloudBayCityProfile]` 计时与每帧平均耗时日志，供性能回归复现。

### 1.3 实测结果

| 阶段 | 实测帧耗 | 说明 / 证据 |
| --- | ---: | --- |
| 修复前 | 约 1260.6 ms/帧 | 几乎无法操控 |
| 逐株显式 LOD | 约 110 ms/帧 | 启动约 25 s |
| 预烘焙 LOD | 约 78 ms/帧 | 启动约 15.4 s |
| 屋顶塔冠远景化 + 关阴影 | 50.6 ms/帧 | 60 帧中间验收 |
| **最终导出静止 90 帧（复核）** | **47.4 ms/帧**；后半段 43.6 ms | 总耗时约 15 s；`evidence/v21/perf-city-v21.log` |
| 同版裁减后静止 90 帧（前一轮） | 45.7 ms/帧；后半段 41.7 ms | 总耗时约 14.8 s；`evidence/v21/perf-city-v21-preclean.log` |
| 自动行驶 240 帧（最终裁减前一轮） | **43.9 ms/帧**；后半段 40.2 ms | 总耗时约 20.6 s；`evidence/v21/perf-city-auto-v21.log` |

最终静止实测日志关键行：

```text
[CityTreeKitProfile] assets=0 hero=5 street=116 far=3 total=124
[CloudBayCityProfile] commit trees=124 batches=112 audits=438
[CloudBayCityProfile] ground=129 road=182 reserve=50 harbor=296 parks=4 streetfront=1513 towers=725 landmarks=5 furniture=909 commit=675 total=4488
[ApexNative] screenshot frame=90 err=Ok path=D:/final-city-v21.png size=1600x900 avgFrameMs=47.4 totalAvgFrameMs=43.6 steadyStart=45
```

实拍：`docs/screenshots/city-v21/city-start-v21.png`、`docs/screenshots/city-v21/city-auto-v21.png`（1600×900，`err=Ok`）。

### 1.4 v21 自检与迁移后构建

| 项目 | 结果 | 证据 |
| --- | --- | --- |
| 迁移到 `engine/ApexOverflow` 后 Release 构建 | **0 warning / 0 error** | `evidence/v21/build-release-v21.log` |
| 窗口模式导出 | 成功，`[ DONE ] savepack` | `evidence/v21/export-release-v21.log` |
| 导出版自检 | 退出码 0，`RESULT PASS failures=0` | `evidence/v21/export-selftest-v21.out.log` |
| `PROFILE_PROBE` | `PASS failures=0 settings+records+dnf+endless+reload=ok` | 自检输出 |
| `WORKSHOP_ROUTE_PROBE` | `PASS seeds=120 failures=0`，长度 10.0–25.9 km，`minRadius=62.1m`，`crossings=0` | 自检输出 |
| `GameAudioProbe` | `PASS`，`hardClip=0`，`worstPeak=0.318`，`maxPairCorr=0.046` | 自检输出 |
| 资源同步 | **457 / 457 文件，1,160,060,816 / 1,160,060,816 字节** | `engine/ApexOverflow/assets` vs `release/godot/assets` |

导出版自检 stderr 仍为已知的 5 条第三方 glTF UV 通道差异提示，`errors=0`；全部断言通过。

## 2. 多机位巡检与云湾都会净空（v20 基线）

v20 对官方 5 图 + 工坊 4 主题共 9 图，每图 16 站点 × 4 机位，执行 576 张实拍巡检（`err=Ok` 576/576），日志无 `ERROR / Exception / FAIL`。原始 576 张截图约 1 GB，整理时已从工作树清理；逐图日志保留在 `evidence/v20/audit-tour-final/`。

| 图 | 实测长度 | 结果 |
| --- | ---: | --- |
| `apex-grand` | 24,000 m | 未发现压路/穿模 |
| `redwood-rally` | 25,999.3 m | 未发现压路/穿模 |
| `dune-canyon` | 23,500 m | 岩体/沙丘位于护栏外，未复现三角坡面压路 |
| `neon-metropolis` 云湾都会 | 18,600 m | 四项净空 PASS，未发现压路/叠层/杂质 |
| `endless-horizon` | 42,000 m | 未发现压路/穿模 |
| `workshop-theme-0` Alpine | 23,800 m | 未发现压路/穿模 |
| `workshop-theme-1` Redwood | 20,800 m | 未发现压路/穿模 |
| `workshop-theme-2` Dune | 16,200 m | 未发现压路/穿模 |
| `workshop-theme-3` City（seed 7701） | 15,500 m | 新云湾管线，四项净空 PASS |

### 云湾都会对象与净空

- 官方 `neon-metropolis`：8,439 栋建筑体块、1,727 街区、17,244 棵树、703 座塔体、6,201 段沿街立面、511 个树冠组；街具 2,779 件，最近边缘 1.13 m；树冠最小边缘 0.85 m；检查门最近 4.43 m；地面层最小中心距 23.84 m；四项 `violations=0`。
- 工坊 City（seed 7701）：13,105 栋建筑体块、2,675 街区、22,953 棵树、675 座塔体、6,201 段沿街立面、484 个树冠组；街具 2,320 件，最近边缘 1.16 m；树冠最小边缘 0.85 m；检查门 4.43 m；地面层最小中心距 22.90 m；四项 `violations=0`。
- 城市分支 `JumpRampKit built=0`，不生成飞坡；旧重复 `SkylineRing` 已移除。
- 导出版城市实拍：`screenshots/ui-v20/13-export-city.png`、`screenshots/ui-v20/14-export-workshop-city.png`。

## 3. 音频与背景音乐

四车引擎声统一由 `engine/ApexOverflow/tools/rebuild_engine_banks.py` 从 CC0 实录音频重建：稳态 RPM 锚点、音高拉平、整周期截取、抗混叠重采样、共同点火相位、首尾交叉淡化。运行时四车相位锁定直接播放采样库，不再叠加高比例合成核心；程序化核心仅作加载失败兜底。

| 车辆 | RMS | Peak | 主频代理 | HF 比例 |
| --- | ---: | ---: | ---: | ---: |
| `apex-gt` | 0.057 | 0.275 | 1895 Hz | 0.07 |
| `redwood-r5` | 0.059 | 0.318 | 1765 Hz | 0.06 |
| `dune-t4` | 0.066 | 0.244 | 1410 Hz | 0.04 |
| `neon-rs` | 0.067 | 0.295 | 1477 Hz | 0.04 |

事件探针 `rms=0.068 peak=0.586`，`maxPairCorr=0.046`，`finite=yes`，`hardClip=0`，`worstPeak=0.318`，`PASS`。详细指标见 `evidence/v20/audio-bank-metrics-v2.txt` 与 `evidence/v20/audio-runtime-analysis-v2.txt`。

背景音乐为 Scott Buckley 三首 CC-BY 4.0 曲目：`Simulacra`、`Race The Sun`、`Terminus`，位于 `assets/audio/music/`。设置页可开关音乐、切歌与即时生效；署名见 `THIRD_PARTY_NOTICES.md` 与 `assets/audio/music/SOURCES.md`。

说明：上述为客观声学/循环/运行时探针，不替代用户实机耳朵的最终听感确认。

## 4. 玩法、设置、存档与首页（v20 全流程）

以下由导出版 `--qa-flow` 验证，证据位于 `evidence/v20/`：

- 全流程：`RESULT PASS flow=full pass=101 fail=0`。
- 冷启动回读：`RESULT PASS flow=verify-profile pass=18 fail=0`。
- 退出按钮冒烟：实际触发设置内退出并结束进程，退出码 0。
- 飞坡专项：`JumpAudit RESULT PASS failures=0`；云湾都会 `planned=0 playable=0 rampFreeCity=True`。
- 设置：主音量、天气预设、转向灵敏度、背景音乐开关/切歌、返回大厅、退出游戏；修改即时生效并写入 `user://apex_profile.cfg`。
- 存档：官方图按赛道保存最佳用时、极速、分数/里程、完赛次数与车辆；工坊按 `seed + 主题 + 长度` 独立分桶；未完赛不落盘；重开/再来一次保持当前线路，新种子不覆盖旧 PB。
- 首页：深空墨蓝 3D 摄影棚展厅、主题巨幕、毛玻璃面板、6 张等宽赛道卡、4 车列表、5 条白→青属性条、顶部个人最佳与设置入口。
- 首页实拍：`screenshots/ui-v20/01-lobby-initial.png`、`10-settings-final.png`、`08-results.png`、`11-verify-profile-lobby.png`。

## 5. 复现命令

```powershell
$exe='D:\RACING GAME\release\godot\ApexOverflow.exe'

# 自检
$p=Start-Process -FilePath $exe -ArgumentList @('--headless','--','--selftest') -Wait -PassThru -WindowStyle Hidden

# 飞坡审计
$env:APEX_JUMP_AUDIT='1'
$q=Start-Process -FilePath $exe -ArgumentList @('--headless','--','--selftest') -Wait -PassThru -WindowStyle Hidden
Remove-Item Env:APEX_JUMP_AUDIT

# 云湾都会性能（可见窗口；不要用隐藏窗口测长帧）
$r=Start-Process -FilePath $exe -ArgumentList @('--','--track=neon-metropolis','--screen=race','--vehicle=apex-gt','--frames=90','--screenshot=D:/city-v21.png') -PassThru
$r.WaitForExit()

# 端到端 QA（重定向存档，避免覆盖真实玩家记录）
$env:APEX_PROFILE_PATH='D:\RACING GAME\qa-replay.cfg'
$f=Start-Process -FilePath $exe -ArgumentList @('--','--qa-flow=full','--qa-shots="D:/RACING GAME/qa-shots"') -Wait -PassThru -WindowStyle Hidden
$v=Start-Process -FilePath $exe -ArgumentList @('--','--qa-flow=verify-profile') -Wait -PassThru -WindowStyle Hidden
```

`Start-Process -ArgumentList` 对带空格路径需显式双引号；`APEX_PROFILE_PATH` 可保护真实 `user://apex_profile.cfg`。

## 6. 如实边界

1. 画面与性能仅在 RTX 4060 Laptop + Vulkan Forward+ 验证，未覆盖低配 GPU、不同驱动与长时间热稳定。
2. 云湾都会沿街立面仍有模块化重复，未宣称达到 AAA 手工美术上限。
3. 城市路肩/人行道存在带高差几何衔接；576 张多机位与四项净空审计未见压入主行车道或闪烁，但不宣称数学绝对零共面。
4. 自动行驶 240 帧记录属于最终裁减前一轮；最终裁减后已重跑 90 帧静止稳定测试与自检，未把未重跑的自动行驶数值写成最终裁减后新数据。
5. 音频客观指标与自动试听代理不能替代玩家主观听感确认。
6. 第三方 glTF UV 差异提示为已知非阻塞警告；当前导出版自检 `errors=0`、全部断言通过。

