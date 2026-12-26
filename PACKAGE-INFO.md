# APEX OVERFLOW · Godot 4.8 原生高模版交付说明（v23）

更新时间：2026-12-26（本地）  
运行环境：Godot 4.8 Mono 原生 Windows x64；不使用浏览器、WebView2、Node.js 或在线资源。  
完整技术文档：[docs/TECHNICAL_ARCHITECTURE.md](docs/TECHNICAL_ARCHITECTURE.md)

## 直接开玩

- 双击桌面快捷方式 `APEX OVERFLOW`，或运行 `release/godot/ApexOverflow.exe`。
- 桌面快捷方式目标：`D:\APEX OVERFLOW 轻量版\release\godot\ApexOverflow.exe`；工作目录：`D:\APEX OVERFLOW 轻量版\release\godot`。
- 导出 ZIP 内随包附带 `APEX OVERFLOW.lnk`（指向上述发布入口）与 `创建桌面快捷方式.bat`；把压缩包解压到任意目录后双击后者即可在桌面重建同名快捷方式。
- 大厅：`←/→` 或 `A/D` 选赛道，`↑/↓` / `W/S` / `Tab` 轮换首页六车编组，`1–6` 直选赛道卡，`Enter` 发车，顶部 `Gallery 图鉴 · 22` 或 `G` 打开 Gallery，`O` 打开设置，`R` 重掷创意工坊。
- 驾驶：`W/S` 油门/刹车，`A/D` 或方向键转向（A 左、D 右），`Shift` 氮气，`Space` 手刹，`1–5` 局内换车，`R` 复位，`Esc` 暂停/设置。
- 设置：主音量、天气预设、转向灵敏度、背景音乐开关与滚轮切歌、AI 陪跑数量（0–3）、按车辆分配 AI 策略、AI 极速增幅（0%–10%）、道具模式、隐藏车辆解锁、返回大厅与退出游戏。
- 背景音乐：Scott Buckley 三首 CC-BY 4.0 作品，加上从用户本地 `皇后大道东.mp4` 仅提取音轨生成的《皇后大道东》与本地导入的《侏儒之歌》；主页固定循环第一首纯音乐 `Simulacra`，发车后加载并循环设置选定曲目，`N` 或设置页滚轮切歌。
- 托盘：关闭窗口会隐藏到托盘；比赛中自动暂停并存档；左键恢复，右键菜单显示主窗口或退出。

## v23 重点变更

| 项目 | 结果 |
| --- | --- |
| 六车阵容 | 默认五车 Ferrari 458、Audi 90 GTO、Corvette C7 Grand Sport、GR Supra、Camaro LS-DC；设置页打开隐藏车辆解锁后追加 900 HP McLaren P1（231,449 面）；六车共 3,931,142 三角面，P1 标定极速 331 km/h |
| Gallery 与 22 车图鉴 | 顶部独立 Gallery 入口（不再藏于设置）；21 款可见车 + 隐藏 McLaren P1，共 22 款。新增 720S、Veneno、Agera、Zonda C12、SLR McLaren、Corvette C8、Vulcan、RX-7、R8、M3 E46；首页 6 槽可自由编制，卡片与槽位均使用真实 GLB 离屏渲染的 640×360 高模缩略图 |
| 车辆朝向与操控 | 全部车辆完成车头朝向校准，P1 使用 `ModelYawRad = π` 并在赛道实拍确认车头朝前、不倒置不倒开；`STEER_MAP cars=6` 验证 A 左转、D 右转 |
| 首页 UI | 统一顶部停靠栏，右栏车库列表与详情分离，全面缩小字号，移除发虚的 3D 标题重影；解锁后第六行不重叠不压开始按钮；展台增强车漆清漆、饱和度、正面柔光与曝光 |
| 多车 HUD | AI 陪跑或联机时不再显示“领先/落后”，改为实时排名列表并高亮玩家行；单人保留原计时面板 |
| AI 陪跑 | 可选 0–3 名；AI 极速增幅可在设置页用滑杆调整 `0%–10%`（默认 `10%`，0% 即不加极速）；五种策略 `pace/attack/defend/drift/rain` 均强化晚刹、切弯、氮气与追近节奏，并按每张地图做适应性调整；设置中按车辆映射；AI 发车前执行倒计时并冻结物理/计时 |
| 氮气联动 | 飞坡落地触发 `5s` 完整氮气喷射，道具模式加速路块触发 `6s` 完整氮气喷射；共用同一推力、尾焰、灯光、镜头与音频通道，同时存在不叠加 |
| 联机对战 | 房间小窗支持房主选地图/天气/房主车、客人调整自有车辆；双端载入后同步 3 秒倒计时，晚加入不会抢跑 |
| 无尽云湾 | 燃油倍率 2×；原混搭地貌替换为 9 个概念不重样的写实云湾片区；无尽 42 km 自动驾驶可完赛 |
| 渲染重构 | 街墙按 240 m 流式分块；1350 m 预载；近/中/远景结构补密；岩石双面与全图 36 点闭环审计，单面岩石为 0；中景树冠/岩体按精确折线净空与真实变体包围盒硬过滤，杜绝实例侵入行车道 |
| 背景音乐 | 曲库扩至 5 首，加入《皇后大道东》与《侏儒之歌》；主页固定首曲、发车后加载并循环设置选定曲目 |

## 当前功能与资产

| 模块 | 交付状态 |
| --- | --- |
| 首页 | 深空墨蓝摄影棚、动态光幕、顶部 Gallery / 联机 / 设置入口、6 槽可编辑车库列表与规格面板、六张赛道卡、个人最佳 |
| 个人记录 | 赛后自动写档；官方图按赛道保存最佳用时/极速/完赛次数/车辆；工坊按 `seed + 主题 + 长度` 独立分桶；无尽按最远里程/最高分 |
| 官方路线 | 天脊大奖赛 24.0 km、赤杉拉力 26.0 km、落日峡谷 23.5 km、云湾都会 18.6 km、无尽地平线 42.0 km |
| 无尽地平线 | 云湾九章写实都会、9 个片区概念各异、无循环；2× 油箱；仍支持燃油耗尽结算 |
| 创意工坊 | 10.0–25.9 km 随机闭环；同种子确定；四主题高模场景 |
| 22 款 Gallery 载具 | 原始 6 款（Ferrari 458、Audi 90 GTO、C7 Grand Sport、GR Supra、Camaro LS-DC、隐藏 McLaren P1）+ 16 款 Gallery 高模车；全部保留全精度 GLB 与真实渲染缩略图，详见 `THIRD_PARTY_NOTICES.md` |
| 引擎声 | 六车独立音色（3 套 APAB 采样库 + C7/Camaro/P1 3 套合成 profile）与 C# 44.1 kHz 浮点混音；`GameAudioProbe PASS`、`hardClip=0` |
| 背景音乐 | `Simulacra`、`Race The Sun`、`Terminus`（Scott Buckley，CC-BY 4.0）+ `皇后大道东`、`侏儒之歌`（用户本地提供）；设置滚轮切歌与独立开关 |
| 联机 | 邀请码/局域网双人同步；房主权威物理与快照；断线自动重连 |

## 最终验收

- C# Debug/Release 构建 `0 warning / 0 error`。
- `--selftest`：`RESULT PASS failures=0`；六车 GLB、`STEER_MAP cars=6`、`AI_TRAFFIC_PROBE`、`MUSIC_PROBE tracks=5/5`、六路线 `SCENE_CLOSURE` 全部通过。
- 无尽自动驾驶：Camaro LS-DC 完赛 752.7 s、余油 133.53 L；六条路线闭环审计 `oneSidedRock=0`、`unmanagedRange=0`。
- 联机双进程：主机与客户端 `NetworkQa RESULT PASS`；同步倒计时 `3.00s`；日志 `ERROR=0`。
- 首页：默认五车逐辆截图确认，解锁后第六车 McLaren P1 不重影、不压开始按钮；多车排名 HUD 与设置面板截图通过；458/C7/GR Supra/Audi 车漆增艳清晰。
- 导出版自检通过后再更新桌面快捷方式并同步 `release/godot/assets/`。

## 如实边界

- 画面与性能仅在 RTX 4060 Laptop + Vulkan Forward+ 验证，未做低配 GPU 基准；性能受路线、天气与镜头影响。
- 联机验收采用本机双进程回环，未做跨公网双机与不同 NAT 环境实测；跨网需要主机开放 UDP 端口。
- 云湾沿街立面仍有模块化组合重复，不宣称达到 AAA 手工美术上限。
- 自动行驶与截图探针不能替代真人全程操控手感与所有硬件配置验证。
- 《皇后大道东》《侏儒之歌》音轨来自用户本地文件；项目未对其另行声明再分发许可。

## 源码重建与导出

```powershell
$env:DOTNET_ROOT='D:\Tools\dotnet'; $env:PATH="D:\Tools\dotnet;$env:PATH"
$env:DOTNET_MULTILEVEL_LOOKUP='0'; $env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:MSBUILDDISABLENODEREUSE='1'; $env:NUGET_CERT_REVOCATION_MODE='offline'
$env:DOTNET_NUGET_SIGNATURE_VERIFICATION='false'

Set-Location 'D:\APEX OVERFLOW 轻量版\engine\ApexOverflow'
& 'D:\Tools\dotnet\dotnet.exe' build .\ApexOverflowNative.csproj -c Release --no-restore --nologo

$godot='D:\Tools\Godot\4.8-stable-mono\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe'
& $godot --path . --export-release 'Windows Desktop' 'D:/APEX OVERFLOW 轻量版/release/godot/ApexOverflow.exe'
robocopy .\assets 'D:\APEX OVERFLOW 轻量版\release\godot\assets' /MIR
```

导出时必须把上述 .NET 环境传入 Godot 子进程，并确认 `release/godot/data_ApexOverflowNative_windows_x86_64/ApexOverflowNative.dll` 已更新；`assets/` 必须与工程镜像同步。
