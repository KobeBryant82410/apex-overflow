# 调研来源清单（链接 / 关键结论 / 许可注意）

> 调研时间：2026-12-19。数字若来自二手转述或社区文章已注明"待复核"，不要当验收硬指标。

## A. 车辆采集与建模（Forza）

1. Guinness World Records — https://www.guinnessworldrecords.cn/world-records/88425-most-complex-car-models-in-a-racing-videogame
   结论：Forza Motorsport 5 每车 **1,000,000 面**；FM4 为 800,000 面。许可：网页内容版权归 Guinness，引用数字需标注。
2. Medium《他们是如何造轮子的?——Forza6幕后》 — https://medium.com/@TigerPapa/他们是如何造轮子的-forza6幕后-e2d657d75084
   结论：单车精确建模平均 **4 人 × 6 个月**；三路采集：厂商 CAD、激光扫描、纯照片（专门雇人全球拍摄）；沿折线/缝隙贴胶带后扫描入 CAD；内部工具 Fuel 支持多人协作；赛道实地扫描（长滩）+ 真实车手验证；车企要求"不要报废"。许可：转载文章，描述性事实可用，图片勿直接取用。
3. Engadget 访谈 Forza 3 总监 Dan Greenawalt — https://www.engadget.com/2009/09/02/interview-forza-3-game-director-dan-greenawalt/
   结论：Bugatti Veyron 案例——贴胶带标出折线与缝隙 → 激光扫描线条进 CAD + 数千张照片 + 录音；强调实车声浪采集。许可：访谈文本版权归 Engadget，仅引用事实。
4. Gematsu / Turn 10 Developer Direct — https://www.gematsu.com/2023/01/forza-motorsport-developer_direct-showcase-details-fidelity-immersion-and-realism
   结论：2023 版 Forza Motorsport 用**分光光度计**采集漆面多点光行为，颜色/金属闪片/光泽响应更真实；上下文感知损伤与积污；物理模拟器较 FM5/6/7 总和更强；赛道 photogrammetry + 激光扫描，细节 10×。许可：官方通稿转载，事实可引用。
5. Turn 10 技术美术作品集（Toren Lehrmann, FM7） — https://toren3d.com/projects/forza-motorsport-7
   结论：车漆 shader 含**橘皮与金属闪片**平铺贴图；碳纤维/皮革/塑料/Alcantara 材质改版；脏污由玩法参数驱动；轮胎脏污改变材质属性。许可：作品集图片不可直接商用。
6. A9VG《极限竞速7》制作人专访 — https://a9vg.com/article/30094
   结论：车辆从授权到入游戏约 6 个月；测量精度至毫米；赛道约 12 个月/条；Turn 10 约 150 人。许可：中文媒体原创访谈。

## B. 车辆采集与建模（GT / Polyphony Digital）

7. 80.lv — https://80.lv/articles/one-gran-turismo-7-car-takes-270-days-to-make
   结论：GT7 **单车 270 天**；无人机扫描 + CAD + 色度计 + 照片/视频/声音；约 60 车/年；累计约 1,800 车已采集；每车约 100 万顶点，随距离增减面数。许可：转载报道，事实可引用，图片勿用。
8. GTPlanet — https://gtplanet.net/gran-turismo-7s-car-models-use-500000-polygons-each
   结论：GT7 官方称 **约 500,000 面/车**；GT1 为 300 面；GT5 也是 50 万但近景差，靠材质/光照/**自适应细分**（GT6 起）提升。许可：社区媒体，需交叉验证。
9. SIGGRAPH 2023《Rendering Technologies behind Gran Turismo 7》 — https://s3.amazonaws.com/gran-turismo.com/pdi_publications/SIGGRAPH2023_RenderingTechBehindGT7.pdf
   结论：GT7 渲染含 PSVR2、硬件光追、天空模拟、动态 GI、高级车材质、宽色域与专用 tone mapping；目标为摄影级真实。许可：©Polyphony Digital / Sony，PDF 仅用于学习，不可再分发。
10. SIGGRAPH 2025《Driving Toward Reality: Physically Based Tone Mapping ... GT7》 — https://blog.selfshadow.com/publications/s2025-shading-course/pdi/s2025_pbs_pdi_slides_v1.1.pdf （镜像：https://s3.amazonaws.com/gran-turismo.com/pdi_publications/s2025_PBS_Physically_Based_Tone_Mapping_GT7.pdf ）
    结论：渲染管线基于**真实测量物理量**，尽量不用"为好看"的美术 tweak；车厂要求精确车色；GT7 Tone Mapping 为 Color Volume Mapping，避免高饱和色相旋转；含短/长期自适应曝光；附带示例 C++ 代码（据 GTPlanet 报道为 MIT 许可，引用代码前请核对原文件许可头）。许可：©2025 Sony Interactive Entertainment，幻灯片学习引用。
11. CEDEC 2022 赛道测绘（中文整理） — https://www.gameres.com/forum/t/897974
    结论：10 人小组出差约一周；车载激光 + 无人机摄影测量；可行驶区精度 **±0.5cm**，其他区域 ±10cm；6 台 GH5 6K30 车载视频抽帧做路面纹理。许可：论坛转载，事实参考。
12. Yahoo 汽车《游戏里的车为什么愈来愈像真的》 — https://autos.yahoo.com.tw/news/%E5%BE%9E%E3%80%8Agta-6%E3%80%8B%E7%9A%84%E8%A1%97%E9%A0%AD%E5%88%B0%E3%80%8A%E8%B7%91%E8%BB%8A%E6%B5%AA%E6%BC%AB%E6%97%85-7%E3%80%8B%E7%9A%84%E8%B3%BD%E9%81%93-%E9%81%8A%E6%88%B2%E8%A3%A1%E7%9A%84%E8%BB%8A%E7%82%BA%E4%BB%80%E9%BA%BC%E6%84%88%E4%BE%86%E6%84%88%E5%83%8F%E7%9C%9F%E7%9A%84%EF%BC%9F%EF%BD%9C%E6%B1%BD%E8%BB%8A%E5%B0%8F%E5%AD%B8%E5%A0%82-232900930.html
    结论：GT 初代 3 天/车 → GT7 270 天/车；激光点云需人工减面修饰；CAD 缺灯/仪表动态；早期用高精度金属模型车 + 卡尺建模。许可：媒体文章，仅引用事实。

## C. 材质 / LOD 标准

13. Khronos glTF Sample Assets — ClearCoatCarPaint — https://github.com/KhronosGroup/glTF-Sample-Assets/tree/main/Models/ClearCoatCarPaint
    结论：权威车漆参数：**base roughness 0.4、metalness 0.3、clearcoat roughness 0、clearcoat 层**、随机噪声法线 + `KHR_texture_transform` 平铺模拟微闪片。许可：**CC0 1.0**（Eric Chadwick），纹理和 GLB 可直接使用，无需署名。
14. Khronos Blog — Four New Sample Assets — https://www.khronos.org/blog/showcasing-gltfs-growing-capabilities-four-new-sample-assets-for-artists
    结论：Car Concept 用 `KHR_materials_clearcoat` 双层车漆 + HDR 环境反射 + 平铺法线 + 材质变体；强调高效拓扑。许可：原 Concept Car 004 为 **CC0**（Unity Fan），但 Khronos 重新制作的 Car Concept 为 **CC BY 4.0**（DGG）——使用前看清具体资产。
15. Simplygon — What is the right reduction target for LOD creation? — https://simplygon.com/blog/b83478b7-a2a1-46a9-a0e1-cba3da7da307
    结论：自动 LOD 不要固定三角比例，优先 **max deviation / screen size**；`target_max_deviation = bounding_sphere_diameter / target_on_screen_size`；1080p 全屏约 1000px 起步，可试 500/750px；允许 2–4px 误差（quality 0.5–0.25）；LOD0 优化可用 1mm 最大偏差。许可：博客内容 ©Microsoft/Simplygon，学习引用。
16. Simplygon UE5 LOD Recipe — https://documentation.simplygon.com/SimplygonSDK_10.4.516.0/ue5/quickstarts/createlods/simplelodrecipe.html
    结论：默认 LOD1/2/3 三角比例 0.5/0.25/0.125；示例 622k→311k→155k→77k。许可：文档版权归 Microsoft。
17. Khronos glTF PBR 扩展 — https://khronos.org/pbr
    结论：`KHR_materials_clearcoat` 为汽车漆关键分层；`KHR_materials_transmission` 提供物理透射；`KHR_materials_ior` 默认 1.5，`KHR_materials_volume` 控制厚度与衰减。许可：规范文本可引用，Khronos 商标勿滥用。

## D. 物理 / 轮胎 / 固定步长

18. Rapier 官方文档 — https://rapier.rs/docs/user_guides/javascript/vehicle_controller
    结论：内置 vehicle controller 从 Bullet `btRaycastVehicle` 移植，单刚体 + 射线弹簧，轮子无独立刚体；`updateVehicle()` 必须在 `world.step()` 前调用；射线须排除底盘/动态体。许可：Rapier 文档（Apache 2.0 项目），可引用。
19. control.education — Magic Formula Tire Model — https://control.education/facts/magic-formula-tire-model
    结论：`y = D sin(C arctan(Bs − E(Bs − arctan Bs)))`；BCD 为零滑移斜率；侧向 C≈1.3、纵向 C≈1.65；D=μFz；C>1 过峰后下降。许可：教学网页，引用公式需标注。
20. NovaSolver 轮胎模拟器 — https://novasolver.jp/zh/tools/tire-dynamics.html
    结论：摩擦椭圆 `(Fx/μxFz)²+(Fy/μyFz)²≤1`；乘用车侧偏刚度 1万–3万 N/rad；D 与 B 强烈依赖 Fz，μ 非常数。许可：网页工具说明，公式可引用。
21. Skill-Lync 联合滑移推导 — https://skill-lync.com/student-projects/pacjeka-combined-slip-06418
    结论：归一化合滑移 `s*=√(κ*²+α*²)`，按分量比例缩放 Fx/Fy；示例峰值 κ=0.09、α=4°。许可：学生项目，作方法参考。
22. NWH Vehicle Physics 2 FAQ — https://nwhvehiclephysics.com/doku.php/FAQ
    结论：450km/h 时 50Hz 一步前进 2.5m，轮胎几厘米横移即可越过峰值；固定步长必须按最高车速与载荷实测；桌面建议 60/100/120Hz。许可：厂商文档，引用观点需标注。
23. GameDev StackExchange — Nyquist 与 120Hz — https://gamedev.stackexchange.com/q/150764
    结论：所谓"Shannon rule"实为 Nyquist：60Hz 画面不抖动需约 120Hz 物理采样。许可：CC BY-SA，引用需同协议标注。
24. 固定步长与核心循环（中文整理） — https://aiknowledge.cn/article/55594-12-%E5%9B%BA%E5%AE%9A%E6%97%B6%E9%97%B4%E6%AD%A5%E4%B8%8E%E6%A0%B8%E5%BF%83%E5%BE%AA%E7%8E%AF
    结论：accumulator + maxSteps 防死亡螺旋；渲染插值用 pos lerp / quat slerp，不插值力；赛车常用 120Hz 或子步。许可：博客，方法参考。

## E. 可复用 CC0 资源（许可重点）

25. Kenney Car Kit — https://kenney-assets.itch.io/car-kit
    结论：40+ 车辆，OBJ/FBX/glTF，**CC0 1.0**，可商用、无需署名；适合灰盒与 LOD3。许可：CC0；注意其风格偏卡通，不要当最终车漆参考。
26. Sketchfab FREE Concept Car 006 — https://sketchfab.com/3d-models/free-concept-car-006-public-domain-cc0-a4e19bb6e6394c4a95d4319ef7d265ba
    结论：**544.1k 三角面 / 295.9k 顶点，CC0**，量级接近 GT7 展示模型；可作拓扑与材质练习参考。许可：CC0，但须逐模型确认作者确实标 CC0；Sketchfab 上同名"Free Standard"不等于 CC0。
27. Poly Haven Covered Car — https://3dcghub.com/cc0/3d-models/polyhaven-covered-car
    结论：Poly Haven **CC0**，1K/2K/4K/8K PBR 贴图包，适合环境道具（非主角车）。许可：CC0，无需署名；8K 包 129MB+，Web 项目慎用。
28. Khronos glTF Sample Assets 主库 — https://github.com/KhronosGroup/glTF-Sample-Assets
    结论：ClearCoatCarPaint、Car Concept 等可作材质单元测试资产。许可：逐资产看 README；CC0 与 CC BY 4.0 混用，不能整库当 CC0。

## 待复核数字（不要在验收中硬用）

- Forza "1500+ 材质/车"：本轮公开来源未找到一手确认；只找到 FM7 技术美术作品集提到多类材质改版。
- GT7 "5000 张参考照片/车"：一手来源只确认摄影/视频/激光/色度采集与赛道单场景"超过一万张照片"；5000 张/车属待复核。
- "观赏模型 100 万面 vs 赛道 LOD0 约 17 万面"：高科技行业经验区间，非官方公布；本项目把它当目标区间而非硬指标。
