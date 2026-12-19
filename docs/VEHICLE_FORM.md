# 车辆造型比例与重建规范（auto-designer 调研）

> 目标：把 `src/vehicle/CarModel.js` 从"扁平方块+悬空轮子"重建为"一眼是车"的奥迪赛车化轿跑。
> 本文只定义造型坐标与数值，不修改任何 `src/` 文件。所有数字标注【实测】=来自一手/权威来源，【推算】=由实测换算或设计规则推导。

## 坐标约定（全篇统一）

- 单位=米（游戏单位）。`-Z`=车头前进方向，`+Z`=车尾，`+X`=车右，`+Y`=上。
- 物理锁定常量（不可改，`src/core/Config.js`）：轮半径 `R=0.46`（轮径 `D=0.92`）、轴距半 `1.62`（轴距 `L=3.24`）、轮距半 `0.86`（轮距 `1.72`）、车体半长 `2.32`、半宽 `0.98`、半高 `0.44`。
- 关键锚点：前轴 `z=-1.62`，后轴 `z=+1.62`，前轮 `x=±0.86`。静止轮心局部 `y≈-0.78`（`=-0.44-suspLen`，静置压缩约 0.10 → suspLen≈0.34）【推算】；地面局部 `y≈-1.24`。

## 1. 真实车型精确尺寸（【实测】）

### 1.1 奥迪 RS 4 Avant (B9, 2017–2024) — 旅行车，长车头参考
| 参数 | 数值 | 来源 |
|---|---|---|
| 长×宽(不含镜)×高 | 4782×1866×1414 mm | Audi MediaCenter "The Facts" ① |
| 宽(含镜) / 高区间 | 2022 mm / 1411–1448 mm | Audi eTD 技术表 ② |
| 轴距 / 前后轮距 | 2826 / 1598(前) 1588(后) mm | ② |
| 前悬 / 后悬 | 918 / 1038 mm | automoli / garajya ③④ |
| 轮胎 / 名义外径 | 265/35R19≈668mm；275/30R20≈673mm | Audi UK 技术表 ⑤【外径推算】 |
| 接近/离去角 | 17.0° / 12.6° | ② |

### 1.2 奥迪 R8 V10 performance (4S, 2019–2024) — 赛车化双门参考（**主对标**）
| 参数 | 数值 | 来源 |
|---|---|---|
| 长×宽(不含镜)×高 | 4429×1940×1236 mm | Audi UK 技术表 ⑥ |
| 宽(含镜) / 轴距 | 2037 / 2650 mm | ⑥ |
| 前悬 / 后悬 | 993 / 782 mm | Audi UK 2015 技术表 ⑦ |
| 前后轮距 | 1645 / 1599 mm | ⑥ |
| 轮胎 / 名义外径 | 前245/30R20≈679mm；后305/30R20≈708mm | ⑥【外径推算】 |
| Cd / 整备质量 | 0.35 / 1595 kg | ⑥ |

一手 URL：
① https://www.audi-mediacenter.com/en/on-a-different-level-the-audi-rs-4-avant-14951/the-facts-14952
② https://uploads.audi-mediacenter.com/system/production/car_motorizations/642/file_en/41b7885f3881fe9b4d455e343aa2679df188bdbe/eTD-Audi-RS4-Avant-TFSI-331kW_241016.pdf
③ https://www.automoli.com/sv/vehicles/audi/rs-4/rs-4-avant-b9-facelift-2019-7311/
④ https://garajya.com/araclar/detay/audi-rs4-avant-b9-facelift-2019-4158
⑤ https://press.audi.co.uk/assets/documents/original/28539-AudiRS4Avant450PSUKTechnicalDataJanuary2022.pdf
⑥ https://press.audi.co.uk/assets/documents/original/7611-1AudiR8CoupeV10performancequattroUKTechnicalDataDecember2020.pdf
⑦ https://press.audi.co.uk/assets/documents/original/25783-AudiUKAudiR8CoupeV10540PS.pdf
维基交叉核对：https://en.wikipedia.org/wiki/Audi_RS4 、https://en.wikipedia.org/wiki/Audi_R8_(Type_4S)

### 1.3 以车轮为模数的比例（设计界通用法则）【实测-规则】
先画轮、再画车；轮径 D 是唯一标尺。来源：Form Trends ⑧、品索设计 ⑨、Éire Motor ⑩、新浪轮轴比 ⑪。
- 轴距 ≈ 3–3.5 D（运动型 2.7–2.9；豪华 3.3–3.5）。**车高 ≈ 2–2.5 D**（跑车可压到 1.5–2 D）。
- 前悬 ≈ 1 D；后悬 0.5–1 D 且更"定性格"；玻璃高 ≤ 车高 1/3（越小越运动）。
- A 柱延长线过前轮轴心；C 柱垂线过**后轮中心**；前后轮心连线=车门下缘线；灯/保险杠高度≈轮上缘。
- Dash-to-Axle（前轴→风挡下沿）= 跑车最重要"贵族尺寸"，越长越高级、驾驶舱越靠后 ⑩。
- 轮拱填充满（flush fitment）：胎面与轮眉齐平，tuck（内陷）/flush（齐平）/poke（外凸）三态，运动取向选 flush ⑫。

### 1.4 换算到游戏单位【推算】
以锁定 `D=0.92` 为模数，R8 实车比值 → 游戏目标：
| 指标 | R8 实测比值 | 游戏当前 | **目标** |
|---|---|---|---|
| 轴距/D | 2.65/0.679=3.90 | 3.24/0.92=3.52 | 保持 3.52（锁定） |
| 车高/D | 1.236/0.679=1.82 | ≈2.06 | **1.82–1.95**（车顶局部 y≈+0.47~0.55） |
| 长/D | 4.429/0.679=6.52 | ≈5.04 | ≈5.0–5.3（保持半长 2.32） |
| 车宽(不含镜)/D | 1.94/0.679=2.86 | ≈2.14 | 钣金 2.10–2.20，含轮眉 2.35–2.45 |
| 玻璃高/车高 | <1/3 | ≈0.32 | **0.25–0.30** |

⑧ https://www.formtrends.com/getting-the-wheels-right/ ⑨ https://www.puxiang.com/articles/43c62b646faebab588e715d781757798
⑩ https://eiremotorcompany.com/articles/how-to-read-car-proportions ⑪ https://www.sina.cn/news/detail/5199553359774954.html
⑫ https://variantwheels.com/blogs/news/what-is-flush-fitment-poke-tuck-and-getting-wheels-to-sit-right

## 2. 为什么现在的车不像车（逐条：当前 vs 真实 vs 建议）

| # | 部位 | 当前值（CarModel.js 行号） | 真实/规则 | 修改建议 |
|---|---|---|---|---|
| 1 | **车身厚度/离地** | 主体 `RoundedBoxGeometry(2.14,0.56,4.62)` 中心 y=-0.04，底=-0.32（L334）；地面 y≈-1.24 → 车底离地≈0.92m | 赛车离地≈0.11m；车侧应包裹轮心 | 车侧钣金下沿延到 y≈-0.85~0.95（门槛低位），让车体"坐"在轮上而非悬空；离地视觉降到≈0.2–0.3m |
| 2 | **轮子与车身脱节** | 轮心 y≈-0.78，轮顶 y≈-0.32 仅勉强够到车底；轮眉 `flareGeo` 放在 y=-0.48（L711），在车身**之下** | 轮拱应切入车侧、包住轮上半部 | 轮拱开口中心=(±0.86,-0.78,±1.62)，半径 0.56~0.58；轮眉贴合钣金侧面 x≈±1.05，flush 齐平 |
| 3 | **车顶是悬空薄板** | `curvedPanel(1.54,0.92)` y=0.60，z=0.24（L344），只有 0.92 长、与 A/B/C 柱有缝 | 车顶与侧围、立柱是一张连续曲面 | 加宽到 1.45~1.50、延伸到 z=-0.20~+0.80；降低到 y≈0.52；与立柱用同一曲面收边，无缝 |
| 4 | **车顶的高光白板** | 顶部 `paintMatte` 哑光 + 天窗玻璃 `0.82×0.48`（L412-413）像"开口" | 赛车顶棚平整无天窗 | 删除天窗玻璃与行李架射灯（L401-413），改一条细天线或纯平顶 |
| 5 | **立柱是散装细棍** | `strut(...)` 0.10×0.12 / 0.085 / 0.12（L396-398），柱间是空洞 | A/B/C 柱与侧围同体、有宽度 | 柱宽 0.14~0.18，与车顶/门槛连成整体侧围；A 柱底 z≈-0.68，C 柱底 z≈+1.10 过轮心 |
| 6 | **玻璃像贴片** | 4 片 `quad()`（L418-425）独立、无厚度、无窗框 | 侧窗有窗框、有倒角、与钣金同一腰线 | 侧窗下沿 y≈+0.18、上沿 y≈+0.50；加 0.02 窗框；腰线水平微倾；玻璃面积≈侧视 25% |
| 7 | **车头/车尾过厚方** | 前后保险杠 `roundedSlab` + `RoundedBox(2.18,0.20,0.20)`（L433-509），多层堆盒 | 前后脸有连续曲面、灯与面齐平 | 用一条 Y0 侧影曲线挤出成整体前/后脸，灯组嵌入曲面而非浮在盒上 |
| 8 | **车头比例** | 引擎盖 z=-2.24~-0.60（L339），长 1.64；前轴 z=-1.62 → dash-to-axle≈0.94 | R8 长车头、驾驶舱后移 | 保持盖长≥1.6，风挡下沿 z≈-0.65（前轴后 0.97），C 柱落 z≈+1.10（后轴前 0.52）→ 长车头短尾 |
| 9 | **轮轴比偏大** | 3.52 D | 运动型应 ≤3.0（锁定不可改） | 只能靠**降低车高、加大轮拱视觉、压低车身**补偿运动感（见 #1/#2） |
| 10 | **细节喧宾夺主** | 百叶、卡扣、四环、9 片尾鳍、6 个射灯、内饰缝线（L352-565） | 先剪影、后细节；比例错了细节救不了 ⑩ | 先做到 #1–#8 的剪影，再保留 1–2 个标志（矩阵灯+贯穿尾灯），其余后置 |

补充根因：物理把车体碰撞盒设为 `halfHeight=0.44`，视觉又只造 0.56 厚主体并让轮悬挂其下——这是"板+棍"观感的结构性来源；视觉几何必须向**下**扩展到轮心高度，才能形成真实"车侧"。

## 3. SOTA 车身曲面建模方法（【实测】）

- **工业采集**：Forza 单车 100 万面、4 人×6 个月、激光扫描+厂商 CAD+沿缝隙贴胶带扫描；GT7 单车约 50 万面/270 天、无人机扫描+色度计、自适应细分⑬。结论：**连续扫描曲面+细分**是"一眼是车"的根本，方盒拼装做不到。
- **three.js 官方 Ferrari 458**：`ferrari.glb` 359k 三角/1.68MB/51 个 mesh，车身/细节/玻璃分材质，`MeshPhysicalMaterial` clearcoat 1.0 + roughness 0.03，环境 HDR IBL⑭。
- **Khronos CarConcept 实时化教科书**（CC BY 4.0）⑮：①四边面 edgeloop 工作流；②移除 <3cm 小件；③轮胎几何 10260→324 顶点，改平铺法线贴图（距离更稳、无锯齿）；④LSCM 低畸变 UV；⑤金属漆=金属底+噪声法线+nearest 采样+clearcoat；⑥烘焙 AO（开门状态烘，避免内饰过暗）；⑦删壳体内表面用 `doubleSided`。
- **面板缝隙**：不是贴图，是**真实几何缝**（0.015–0.02m 深色槽 + 面板外鼓 0.02），当前代码已有雏形（L367-389），应保留并扩到整个侧围。
- **轮拱融合**：用圆角拱形 `ExtrudeGeometry` 沿车侧法向挤出 + 车侧曲面在拱处开洞，拱唇与车身同材质共边；避免"贴一个圆环"。
- **一眼是车的剪影**：靠 Y0 线（前杠→机盖→风挡→车顶→后窗→尾门→后杠）一条连续曲线 + A/C 柱延长线交点低 + 玻璃≤1/3 + 轮拱填满。

⑬ https://80.lv/articles/one-gran-turismo-7-car-takes-270-days-to-make ／ https://www.guinnessworldrecords.cn/world-records/88425-most-complex-car-models-in-a-racing-videogame （Forza 100万面）
⑭ https://github.com/mrdoob/three.js/blob/dev/examples/webgl_materials_car.html ／ https://landofassets.com/mrdoob/three/assets/ferrari
⑮ https://github.com/KhronosGroup/glTF-Sample-Assets/tree/main/Models/CarConcept ／ https://raw.githubusercontent.com/KhronosGroup/glTF-Sample-Assets/main/Models/CarConcept/README.body.md
车漆 CC0 参数：https://github.com/KhronosGroup/glTF-Sample-Assets/tree/main/Models/ClearCoatCarPaint

## 4. 可执行重建 spec（给 CarModel.js 实现工位）

统一用 `curvedPanel(w,l,segX,segZ,fn)` 造曲面；侧影用一条 `CatmullRomCurve3` 的 Y0 曲线沿 X 挤出。以下坐标均为 group 局部（米）。

| 部件 | 几何体 | 坐标/尺寸 | 材质 |
|---|---|---|---|
| 车侧主体（含门槛下延） | ExtrudeGeometry(Y0 侧影轮廓, depth=2.10, bevel=0.04) | 顶 y=+0.18；底 y=-0.90；z=-2.32~+2.32；轮拱处挖 4 个 R0.56 圆洞 | paint |
| 引擎盖 | curvedPanel(2.0,1.6,20,24) | 中心 (0,0.26,-1.45)，`fn=0.03*sin(πv)+0.05*exp(-((u-.5)/.17)²)*sin(πv)`，前缘 y=0.22 后缘 y=0.30（倾角≈2.9°） | paint（非哑光，只降 envMapIntensity） |
| 风挡 | quad（带窗框） | 下 (±0.80,0.19,-0.62) → 上 (±0.72,0.50,-0.18) | glass |
| 车顶 | curvedPanel(1.46,1.0,20,20) | 中心 (0,0.52,0.30)，`fn=0.04*sin(πu)*sin(πv)`；z=-0.20~+0.80；与柱共边 | paint |
| 后窗 | quad | 下 (±0.80,0.19,+1.30) → 上 (±0.72,0.50,+0.78) | glass |
| 尾箱盖 | curvedPanel(1.9,1.0,20,20) | 中心 (0,0.24,+1.80)，`fn=0.012+0.04*v³*sin(πu)` 微鸭尾；z=+1.30~+2.30 | paint |
| A/B/C 柱 | ExtrudeGeometry(柱截面) 或加宽 strut | A:(±0.88,0.19,-0.66)→(±0.72,0.50,-0.18) 宽0.16；B:(±0.92,0.19,0.30)→(±0.76,0.50,0.30) 宽0.14；C:(±0.90,0.19,+1.10)→(±0.74,0.50,+0.78) 宽0.18，C 柱底过轮心 | paint |
| 侧窗 | quad + 0.02 窗框 | 下沿 y=0.19、上沿 y=0.49；前窗 z=-0.62~+0.30，后窗 z=+0.34~+1.28；玻璃面积≈25% | glass |
| 轮拱+轮眉 | 车身曲面开洞 + ExtrudeGeometry 拱环 | 洞心 (±0.86,-0.78,±1.62)，R=0.56；拱唇 x=±1.05，厚0.10，沿车侧法向挤出；flush 齐平 | paint / paintDark |
| 前后脸 | 整体 Y0 挤出 + 灯槽 | 灯槽嵌入曲面：前灯 (±0.79,0.20,-2.28) 矩阵 LED；尾灯贯穿 (±0,0.20,+2.30) | headMat/tailMat |
| 面板缝 | InstancedMesh(0.018×0.018 槽) | 车门 z=-1.02/0.28/1.34；机盖缝 z=-0.62；尾箱缝 z=+1.30；缝宽 0.018 | gap |

**执行顺序（关键）**：先做 #1 车侧下延 + #2 轮拱融合 + #3/#5 车顶立柱连体 → 从侧视/45° 截图检查 A/C 柱延长线过轮心、玻璃≤1/3、离地视觉降低 → 剪影过关后再贴灯/格栅/四环。材质沿用现有 `injectCarPaint` + `paintMatte`（仅水平面降反射）+ glass transmission 0.68 即可，不必重做着色器。删除项：天窗(L412-413)、行李架射灯(L401-411)、过多尾鳍(L484-487)。

> 验收对照：用 `shot-v8-audi.png` 侧/后视为"改造前"，改造后必须满足 §1.4 目标比值且无"板+棍"观感。
