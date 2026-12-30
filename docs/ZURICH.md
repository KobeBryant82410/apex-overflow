# 苏黎世双河环线 · 21.38 km

世界地图第三项，或用 release/godot/Horizons.exe -- --screen=race --track=zurich --weather=0 启动。正式闭环采用苏黎世独立的 ZRH1 街区和 ZHW1 水域，不注册工坊随机路线。

## 重建

1. 在仓库根目录准备 Python 3.12、NumPy 2.4.6、SciPy 1.18.1、NetworkX 3.7、Shapely 2.2.0、DracoPy 2.2.0 和 pyproj 3.8.0。
2. 从 [Slop Zürich 固定版本](https://github.com/colorfield/slop-zurich/tree/d5957fd1ba081e0fa3835cca4b442f201e6a9506) 取 js/zurich-geodata.js、data/zurich-surroundings.bin 和 data/swissbuildings3d/index.json 放入 .tmp-z 根目录。将 data/swissbuildings3d/tiles 保持目录层次放入 .tmp-z/tiles，确认 811 个 b3dm 文件齐全。来源与许可见 [第三方说明](../THIRD_PARTY_NOTICES.md)。
3. 备份 engine/ApexOverflow/assets/models/zurich 后运行 python tools/build_zurich.py。当地 LV95 坐标 X = E − 2683000，Z = 1247700 − N。脚本按途经点在道路图寻路，约 2 m 采样、平滑并检查闭环、起跑、桥梁和净空。离线中心线 21382.414 m，游戏浮点累计 21383.3 m。对赛道两侧各 8.35 m 裁切建筑，用测绘瓦片匹配屋顶。水域使用 1.25 m 网格裁切，波幅上限 0.024 m。草地由公园边界扣除水体、楼体、街道与铁路后生成。
4. 将整套资源同步至 release/godot/assets/models/zurich。世界地图和车库共用 assets/ui/lobby/zurich.jpg，为网上下载的苏黎世利马特河实景全景（Daniel Kraft 摄于 Quaibrücke，来自 Wikimedia Commons，CC BY-SA 3.0，缩放至 2560×1331），与日内瓦、香港的实景主题图风格一致，许可与署名见 [第三方说明](../THIRD_PARTY_NOTICES.md)。修改脚本后编译 .NET 10 Release 并更新游戏程序集。执行 python tools/package_native_zip.py --check-only。
5. 重测使用 --screen=race --track=zurich --auto --weather=0 --time-scale=6 --frames=90000 并将 HORIZONS_LAP_DIR 设为独立日志目录。检查 RESULT、8 个门和碰撞记录。性能对比另用原速 --s=21010 --weather=2 --frames=180 --screenshot=绝对路径.png，避免把加速截图测试当作实际帧率。

## 表现范围

沿用瑞士街区构件、路侧设施和自然材质。苏黎世使用自身道路、水域、树位、瓦片屋顶、远景山体和分区配色。中心区采用浅色灰泥、传统窄窗和陶瓦，西区偏砖红、冷灰与大窗，住宅区偏浅色。窗型和颜色为程序化设计，缺失高度使用源数据推断值。赛道和城区基底为水平面，桥面与道路按比赛调整，未还原分层交通和真实纵坡。高细节立面构件沿全圈按距离显示，远景保留楼体轮廓和着色器窗格。
