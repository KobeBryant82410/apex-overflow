# 人物渲染核验报告 — Microsoft Rocketbox 写实人群

> 核验时间：2026-12-19 18:04 UTC / 本地 2026-12-20 02:04  
> 核验入口：`http://127.0.0.1:5197/?track=apex-grand&vehicle=apex-gt&seed=12345`  
> 自动化脚本：`.collab/root_qa/crowd_verify.mjs`；原始报告：`.collab/root_qa/crowd-verify/report.json`

## 结论

**通过 — 旧程序化胶囊/球体观众已被写实扫描人物完整替代。** 实机中可以看到独立的脸部、发型、服装、儿童/成人比例、挥手动作、接地阴影与看台遮挡；画面不再出现“彩色胶囊人/积木人”。

需要如实区分档位：当前是 **Rocketbox 写实扫描级人群资产 + PBR 贴图 + 骨动作烘焙 + InstancedMesh LOD**，观感达到上代主机/成熟街机赛车人群水准，不是 3A 主角级 30 万面/角色。按当前起点视野实测，587 个活跃实例合计约 171.9 万三角面（平均约 2,929 面/人，含近景 `mid` 与远景 `low` 混用），远看写实、极近特写时衣料边缘与手指细节仍低于主角级精度。

## 实机核验数据

| 项目 | 实测结果 |
| --- | --- |
| 场景节点 | `scene.getObjectByName('HighPolyCrowd')` 找到，`userData.source = Microsoft Rocketbox via ch-bas/rocketbox-threejs` |
| 许可 | MIT（Microsoft Rocketbox / `ch-bas/rocketbox-threejs`，登记于 `THIRD_PARTY_NOTICES.md`） |
| 人物变体 | 12 个：5 女成人 + 1 女童 + 5 男成人 + 1 男童 |
| 可用座位总数 | 431（`TrackLayout.SPECTATOR_STANDS` 13 组看台/土坡；`main.js` 传入 `count: 1200`，生成器按实际座位数上限裁剪为 431） |
| 起点视野活跃实例 | 587（`nearDistance = 110 m` / `farDistance = 260 m` 流送半径内；其余座位在远端保留，驶近后切换显示） |
| 活跃实例批次 | 32 个 `InstancedMesh`（近景 `mid` / 远景 `low` 双 LOD，按材质部件分批） |
| 起点视野活跃三角面 | 1,719,026 |
| 动画 | 骨骼动作烘焙为静态姿态：`idle_breathe` / `idle_look_around` / `talk` / `wave` / `listen` / `phone_text` |
| 运行错误 | `errors = []` |
| 警告 | 仅 2 条与人物无关：Rapier WASM 旧初始化参数提示；`GltfCar` 未找到 `carbon fibre` 节点 |

核验脚本在点击开始后读取了 `HighPolyCrowd` 的节点/批次数，并把相机移到起跑看台正前方 8.2 m 回看观众；随后恢复追尾相机并点击油门，确认行驶过程中人群仍保持 32 批 / 587 实例。

## 实拍核验记录

核验时已逐张查看三组实拍：游戏开场镜头、手动拉近到起跑看台 8.2 m 的近景、恢复追尾镜头后踩油门的行驶画面；三者均能清楚看到真实人脸、不同服装/体型/年龄、挥手姿态、看台台阶遮挡与接地阴影，未出现缺失贴图、T-pose、漂浮或旧胶囊模型。原始数字证据保留在 `.collab/root_qa/crowd-verify/report.json` 与 `run2.log`。

最新实拍产物已保存在 `.collab/root_qa/crowd-verify/`：`crowd-game-start.png`、`crowd-grandstand-closeup.png`、`crowd-driving-start.png`；可用以下命令重新生成：

```powershell
$env:APEX_QA_PORT='5197'; node .collab/root_qa/crowd_verify.mjs
```

## 代码与回归

- 调度：`src/world/Crowd.js`，只读取 `getHighPolyCrowdAssets()`，资源未就绪时保持空人群并告警，**不回退旧程序化模型**。
- 烘焙与资产：`src/world/HighPolyCrowdKit.js`、`public/models/crowd/*.mid.glb` / `*.low.glb`、`rocketbox-anims-male/female.glb`。
- 自动化：`node tests/high_poly_crowd.test.mjs` — 3/3 通过。
- 旧低模清理：`Crowd.js` 已无胶囊/球体/Canvas 人形 impostor 生成路径；旧 `Terrain.js` 人群网格不加入场景。

## 仍需注意

如果用户要求“每个人物都达到 3 万–30 万面原生 3A 主角级”，需换用更高面数扫描角色或 MetaHuman 级资产，并同时升级皮肤/布料着色器、LOD 与显存预算；本轮 Rocketbox 解决的是“从垃圾胶囊人升级为真实写实观众”，并未宣称达到主角级面数。
