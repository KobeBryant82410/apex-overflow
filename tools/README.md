# 工具脚本

## 香港尖沙咀海滨环线

在仓库根目录运行以下命令。生成器需要 NumPy、SciPy 和 Shapely，读取香港工坊的 `routes/01.path`，保留梳士巴利道、广东道和柯士甸道的路段，用一段设计弯道在尖东闭合。脚本检查自交、转弯半径和里程。

~~~powershell
python tools/build_hongkong_sprint.py
Copy-Item engine/ApexOverflow/assets/models/hongkong/routes/tsim-sha-tsui.path release/godot/assets/models/hongkong/routes/
tools/hongkong-preview.cmd
~~~

主赛道与工坊共用 workshop/district.bin。工坊的八条长路线继续使用选定的地标与隧道。旧双隧地图的导入和烘焙脚本仅供查阅，正常构建无需下载图幅。

## Windows 打包

完成 .NET Release 构建和 Godot 导出后，同步最新的 ApexOverflowNative.dll、调试符号和路线文件，再运行以下命令。打包工具校验必需资源并排除旧香港图幅。

~~~powershell
python tools/package_native_zip.py
~~~
