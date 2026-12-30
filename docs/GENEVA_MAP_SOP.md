# 日内瓦湖岸环线 · 地图构建 SOP

适用范围为 Horizons 的日内瓦正式赛道、日内瓦工坊路网，以及希望沿用这套方法的新城市。下文的尺寸和计数来自当前工程。标为「建议」的验收办法供后续项目采用。

**先确定玩家要跑的闭环，再用它裁出街区，最后从驾驶视角补细节。** 日内瓦把城市轮廓、道路测绘与立面参数分开保存。这样可以独立修路、调整楼体和减少渲染开销。修改主线时要一起复查依赖它的建筑、沿岸、树木和草地。

| 要做的事 | 从哪里开始 | 完成标志 |
|---|---|---|
| 复刻当前日内瓦 | 第 1 至 4 节 | 生成同一批次的资源，工程和发布目录一致 |
| 只改外观或排查缺失 | 第 3 节 | 找到实际读数据的类，并在同一机位对比 |
| 规划下一座城市 | 第 5 节 | 先验收一段可驾驶样片，再扩大范围 |

## 1　冻结数据和路线

### 1.1　准备输入

在仓库根目录打开 PowerShell。原始地理数据来自 [slop-geneva 固定版本](https://github.com/emmanpi/slop-geneva/tree/94f8819bc6c75e99938b831f8d5fde7e1db13457)。建议使用独立检出目录，避免影响已有工作。已有检出时跳过克隆，核对提交和本地修改。

```powershell
$src = '../slop-geneva'
$rev = '94f8819bc6c75e99938b831f8d5fde7e1db13457'
# 仅首次创建独立副本时运行下面两行
git clone https://github.com/emmanpi/slop-geneva.git $src
git -C $src checkout --detach $rev
if ((git -C $src rev-parse HEAD) -ne $rev) { throw '上游版本不匹配' }
git -C $src status --short
py -3.12 -m venv .tmp-geneva-env
$py = './.tmp-geneva-env/Scripts/python.exe'
& $py -m pip install numpy==2.4.6 scipy==1.18.1 shapely==2.2.0 networkx==3.6.1 DracoPy pyproj
if ($LASTEXITCODE) { throw '依赖安装失败' }
```

前四个版本沿用仓库脚本说明。屋顶脚本未锁定 DracoPy 和 pyproj 版本，首次成功后用 pip freeze 保存实际环境。按 [第三方说明](../THIRD_PARTY_NOTICES.md) 核对 SITG、swisstopo、RegBL、OpenStreetMap 等来源与署名。换城市需重新核对许可和可分发范围。

| 输入 | 用途 |
|---|---|
| [tools/geneva_circuit.path](../tools/geneva_circuit.path) | 已设计好的正式闭环，主构建脚本读取并复制它。仓库未提供从原始路网自动还原这条主线的步骤 |
| js/geneva-geodata.js | 楼体轮廓、树位、水域、道路、铁路和公园 |
| data/geneva-roadway.bin、geneva-roadmarks.bin、geneva-streetlights.bin、geneva-facades.json | 提取好的路面、标线、灯位和立面参数，主脚本直接复制 |
| data/swissbuildings3d/index.json 与 tiles/ | 建筑匹配和屋顶几何。索引引用的瓦片须完整可读 |
| data/geneva-surroundings.bin | 上游已经采样的两级远景地形 |

### 1.2　统一坐标并验收主线

- 使用瑞士 LV95，单位米。局部 X = E − 2,500,000，Z = 1,118,000 − N，Godot 的 Y 表示高度。用起点、桥头和湖岸三个控制点排除轴向翻转、比例和原点偏差。
- 路线文件每行两个有限数值 X,Z，无表头，约每 2 米一个点。不要在末行重复起点。read_circuit 会自动补闭合边，拒绝自交和相邻重复点。约 2 米间隔需另行统计。
- 当前主线从普兰帕莱广场出发，经西岸、北城林荫道、勃朗峰桥及桥后连续反向弯。建议在这四类位置锁定对比机位。先验证起跑、弯道视距、跨水对齐和终点接缝，再做精细外观。

## 2　离线构建

建议先写入全新暂存目录。以下命令沿用第 1 节变量。每一步失败即停，保留上一个可用版本。

```powershell
$ErrorActionPreference = 'Stop'
$out = Join-Path $PWD ('.tmp-geneva-' + (Get-Date -Format yyyyMMdd-HHmmss))
$route = 'tools/geneva_circuit.path'
function Invoke-GenevaBake([string]$Script, [string]$Target, [string[]]$Options = @()) {
    & $py (Join-Path 'tools' $Script) $src --output $Target @Options
    if ($LASTEXITCODE) { throw "$Script 构建失败" }
}
Invoke-GenevaBake 'build_geneva.py' $out @('--route', $route)
Invoke-GenevaBake 'build_geneva_roofs.py' $out
Invoke-GenevaBake 'build_geneva_grass.py' $out @('--route', $route)
Invoke-GenevaBake 'build_geneva_backdrop.py' $out
Invoke-GenevaBake 'build_geneva_routes.py' (Join-Path $out 'routes')
Get-ChildItem $out -Recurse -File -Force | Select-Object FullName, Length
```

| 阶段 | 处理规则与验收依据 |
|---|---|
| [街区](../tools/build_geneva.py) | 修复多边形，以 0.08 m 简化轮廓，剔除小于 8 m² 的碎片。沿中心线两侧各留 7.7 m，裁掉侵入的建筑部分。高度缺失或为零时取 8 m，下限 3 m。输出 district.bin、circuit.path、四份测绘与立面文件、swiss-index.json、.gdignore |
| 水岸、道路、树位 | 同一步先合并水域再扣除全部岛屿，用约束三角剖分铺水面。岸墙避开中心线 9 m。备用街道仅收录宽度至少 4 m 的非隧道路段。树木保留距路线大于 14 m 且小于 83 m 的点，隔一个取一个，高度限制为 6–15 m |
| [屋顶匹配](../tools/build_geneva_roofs.py) | 读取刚生成的 district.bin。重合面积至少达到 8 m² 和较小轮廓面积的 55% 两者中的较大值。最大重合组写入 matches.json，低于 0.45 m 的平缓起伏不追加坡顶。输出 roofs.bin，并记录主线 85 m 内匹配统计 |
| [草地](../tools/build_geneva_grass.py) | 在主线 7.8–37 m 范围内取绿地，扣除建筑、水面、道路和铁路等，边界内缩 0.65 m，距树干大于 0.95 m。种子 1201，按 24 m 分块写入 grass.bin |
| [远景](../tools/build_geneva_backdrop.py) | 检查 ZTR1 两层网格，分别为 485² 点、50 m 间距和 661² 点、275 m 间距。中心为 (300, −900)，高程比例 0.2。校验后写入 surroundings.bin |
| [工坊支线](../tools/build_geneva_routes.py) | 独立使用上游道路图与分段途经点，寻路、平滑、避让建筑，落盘后重读校验。生成 routes/01.path 至 08.path。自定义输出时必须显式指定 routes 子目录 |

**工坊专用检查。** 长度 18–23 km，建筑净距大于脚本 RAIL，非相邻段间距大于 22 m，最小弯曲半径大于 19 m，起跑区曲率半径大于 500 m。跨水点必须贴合桥梁，四个发车位检查间距和建筑净空。路线两两比较，双向累计至少 900 个采样点离另一条路线超过 15 m。这些校验不会随主线脚本自动运行。

## 3　游戏如何把数据变成可驾驶街区

入口在 [GameData.cs](../engine/ApexOverflow/scripts/GameData.cs)、[TrackRoute.cs](../engine/ApexOverflow/scripts/TrackRoute.cs) 和 [RaceWorld.cs](../engine/ApexOverflow/scripts/RaceWorld.cs)。正式赛道的 Id 与 Layout 均为 geneva。工坊使用 [CityWorkshop.cs](../engine/ApexOverflow/scripts/CityWorkshop.cs) 选择独立路线。以下文件均位于 engine/ApexOverflow/scripts/。

| 顺序 | 实现 | 在驾驶视角检查什么 |
|---|---|---|
| 1 基底与赛道 | RaceWorld.BuildStages 先建大气、地面和赛道。GenevaCircuit.BuildPath 读取正式路线。路肩常量 1.1 m，车辆物理也引用它 | 起跑位、护栏、路肩、复位点和小地图是否一致 |
| 2 街区轮廓 | [GenevaCircuit.BuildBlocks](../engine/ApexOverflow/scripts/GenevaCircuit.cs) 按轮廓首点划入 260 m 网格，基底 Y=4.7 m，逐边挤出墙面并三角化封顶 | 内弯是否挡视线，屋顶是否漏面，街道两侧是否留足净空 |
| 3 立面层次 | [GenevaFrontage.cs](../engine/ApexOverflow/scripts/GenevaFrontage.cs) 结合 facades.json、swiss-index.json、matches.json 选取外观。近景构件按 160 m 分组，窗格、楼层和屋面由共享着色器补充 | 低速看窗框、阳台、店招，高速看轮廓和远近切换。先保留能帮助辨认街段的细节 |
| 4 湖岸和测绘道路 | GenevaLake、GenevaHarbor 建湖面与码头，湖面 Y=4.82 m。GenevaRoadway、GenevaPavement 处理测绘路面和人行道。测绘道路未建成时才铺备用道路 | 桥面不进水，岛屿无覆水，交叉口标线和铺装无重叠闪烁。能看到灰色道路仍需核实测绘层 |
| 5 绿化与路侧 | GenevaGrass、GenevaGround 使用草地覆盖信息。CityTreeKit 采用 Street 分级和 MultiMesh。赛道设施阶段再由 GenevaStreet 放置沿线设施 | 树木和草不穿路，方向箭头能提前看见，连续过弯没有成排消失 |

**识别实际接线。** 当前 BuildBlocks 直接生成屋面，节点名 GenevaRoofs 也用于普通封顶。matches.json 已被立面逻辑读取。在当前主赛道调用链中未找到 GenevaRoofs 类、GenevaBackdrop 类或 streetlights.bin 的直接加载入口。若要验收实测坡顶、远山和灯位，先确认读取日志及场景节点，再用机位截图核对。仅检查产物存在无法证明画面已启用。

## 4　核对、发布与回退

### 4.1　当前发布版对照值

下表按 release/godot/assets/models/geneva 实际文件统计。用于同版本复刻排错，更新数据或换城后应重建基线。

| 项目 | 对照值 |
|---|---|
| 主线 | 10,915 点，计入末点至起点后 21,828.72 m，首尾间距约 2.00 m |
| district.bin · GVA2 | 10,481 个建筑轮廓、3,204 条水面三角形及岸线记录、3,863 条备用道路、3,720 个树位 |
| grass.bin · GVG1 | 1,731 块，共 372,522 个草簇根点 |
| roofs.bin · GVR1 | 4,681 个有坡顶数据的建筑索引 |
| 工坊 | 8 条闭环，约 18.03–20.14 km |
| 地图目录 | 20 个文件，含 .gdignore，共 28,056,172 字节。未计共享树木、车辆、音频和引擎 |

### 4.2　先比对再部署

RuntimeAssets.Resolve 优先读取可执行文件同级的 assets。只改工程目录可能仍然跑到旧资源。以下命令只读比对，新增、缺失或内容变化都会显示。无输出表示一致。

```powershell
$project = 'engine/ApexOverflow/assets/models/geneva'
$release = 'release/godot/assets/models/geneva'
function Get-GenevaInventory([string]$Root) {
    $base = (Resolve-Path $Root).Path
    Get-ChildItem $base -Recurse -Force -File | ForEach-Object {
        $_.FullName.Substring($base.Length) + ' ' + (Get-FileHash -LiteralPath $_.FullName).Hash
    }
}
Compare-Object (Get-GenevaInventory $project) (Get-GenevaInventory $release)
Compare-Object (Get-GenevaInventory $out) (Get-GenevaInventory $release)
```

1. 对照第 4.1 节检查产物。主线改变时重做街区、屋顶匹配和草地。建筑索引变化后混用旧 matches.json 会导致立面错配。
2. 关闭游戏，分别备份两个 geneva 目录。将验收过的暂存目录内容完整同步到工程和发布目录，保持 routes 子目录和 .gdignore。再次做三方清单比对，排除残留文件。若改动 C#，同步重新编译和导出 Windows 版。
3. 在仓库根目录执行下列测试。首次测试前创建 logs 目录。手动验收可从世界地图选择日内瓦，按 Q 切换天气。每次留存所用版本和参数。

```powershell
New-Item -ItemType Directory -Force logs | Out-Null
$game = (Resolve-Path 'release/godot/Horizons.exe').Path
$log = Join-Path $PWD 'logs/geneva.log'
$shot = Join-Path $PWD 'logs/geneva.png'
$runArgs = "--log-file `"$log`" --resolution 1600x900 --disable-vsync -- --screen=race --track=geneva --weather=0 --auto --frames=3600 --screenshot=`"$shot`""
Start-Process -FilePath $game -ArgumentList $runArgs -Wait
Select-String -Path $log -Pattern 'RaceLoad|Geneva|Frames|ERROR'
& $py tools/package_native_zip.py --check-only
```

4. 建议分别记录新进程首次加载、重开和完整一圈。区分 ready、firstDraw、平均 FPS、P95/P99 帧耗、超过 16.67 ms 的帧数和纹理显存。3600 帧是短测。完整一圈另查检查点顺序、AI、复位、逆向判定和终点计时。晴雨各复查一次桥头与密集街区。
5. 打包检查针对整个发布目录。日内瓦地图目录会拒绝 GLB 和多种图像、贴图格式。共享植物模型和大厅图片放在各自目录。检查通过后按项目发布流程运行 tools/package_native_zip.py，已有压缩包可用 --verify 加文件路径复验。若出现穿模、错位或性能回退，恢复成套备份并复测相同机位。

## 5　把方法用到下一座城市（建议）

| 里程碑 | 交付物 | 进入下一步前的判断 |
|---|---|---|
| 选线 | 一张路线图、数据授权清单、三个坐标控制点 | 闭环可解释，过桥、隧道、上下层关系明确。多层道路要保存高度和层级，不能直接套平面裁切 |
| 驾驶样片 | 选择约 1 km，包含一个弯道、一个复杂路口和一个地标视廊。只做路、碰撞、楼体和水岸 | 连跑三次，能提前读弯、找到出口、复位后继续驾驶。记录加载时间与帧耗作为空场基线 |
| 城市辨识 | 三组固定机位对照图。分别加入楼高与屋顶、立面节奏、地标与植被 | 逐层开关并记录增量。优先保留能帮助认路、建立尺度和表现城市特征的部分 |
| 扩到全图 | 按街区合批，沿线近景分级，重复构件实例化，昂贵转换提前离线完成 | 比较最密集路段与样片的帧耗，单独检查第一次遇到新材质的卡顿。性能目标按目标设备设定 |
| 冻结交付 | 固定数据版本、脚本参数、资源清单、完整圈日志和回退包 | 从干净的发布目录启动，无需原始 GIS 工程，画面与已验收样片一致 |

复用时保留「路线约束、分层数据、按视距分配细节、分阶段验收」这四项。重新测量坐标原点、道路宽度、楼高分布、桥隧高程、植被密度和分块尺寸。日内瓦的固定数值只用于复刻日内瓦。
