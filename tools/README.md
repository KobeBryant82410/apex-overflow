# 工具脚本

## 香港维多利亚港环线

主赛道为 10.00 km 的闭合路线，从红磡海面出发，经尖沙咀、西九龙及九龙街区回到维港。`build_kowloon_mesh.py` 从 `logs/hk-frontage` 的 Open3Dhk 原始图元烘焙 KHK2，保留三角面，为赛道让出空间，并为缺少支撑的高位构件补基座。`build_kowloon_frontage.py` 从海岸、道路、公园及建筑轮廓生成窗墙锚点与铺装；`audit_kowloon_course.py` 检查索引、有限坐标、三角面与车行净空。后两个生成器需要 NumPy、SciPy 和 Shapely。原始下载中间体积较大，不纳入 Git；发布目录自带烘焙后的运行时文件。

`routes/pavement.bin` 分为滨水铺装、街道人行区、公园步道和建筑外开放场地四类。`frontage.csv` 同时存放贴墙窗扇、店招锚点和公共座椅位置，`kowloon.bin` 为地政总署模型合批数据。`harbour.bin` 为海面网格；`kowloon.png` 为世界地图界面的香港缩略图。修改构建脚本后，将上述运行文件同时同步到 `engine/ApexOverflow/assets/models/hongkong/routes/` 与 `release/godot/assets/models/hongkong/routes/`。

~~~powershell
py -3 tools/audit_kowloon_course.py
tools/hongkong-preview.cmd
~~~

主赛道与工坊共用 `workshop/district.bin`，八条工坊长路线继续使用选定的地标与隧道。发布前运行 `py -3 tools/package_native_zip.py --check-only` 检查运行时文件及 91 个带贴图模型的依赖。旧双隧与早期尖沙咀三维生成器仅留作历史参考，不再对应现行赛道。

## Windows 打包

完成 .NET Release 构建和 Godot 导出后，同步最新的 ApexOverflowNative.dll、调试符号和路线文件，再运行以下命令。打包工具校验必需资源并排除旧香港图幅。

~~~powershell
python tools/package_native_zip.py
~~~
