# 工具脚本

| 脚本 | 用途 |
| --- | --- |
| `package_native_zip.py` | 将 `engine/ApexOverflow/` 源码、`release/godot/` 导出版、`docs/` 文档/证据/实拍与根目录说明打成自包含 `release/APEX-OVERFLOW-v1.0-win64.zip`；内含 CRC 与必含/禁止项校验 |
| `hongkong_import.py` | 断点续传方式导入路线两侧 140 米内的原始 Open3Dhk 建筑，并在发布时排除 100 面及以下的低模。 |
| `hongkong_materials.py` | 为清单内高模烘焙 `near` / `far`（重点建筑含 `hero`）BC7 场景缓存。 |
| `hongkong_validate.py` | 校验路线、高模清单、图幅覆盖、低模排除和可选三维净空。 |

运行：

```powershell
python 'D:\APEX OVERFLOW 轻量版\tools\package_native_zip.py'
```

要求先完成 .NET Release 构建与 Godot Release 导出，并手动同步最新 `ApexOverflowNative.dll` / `.pdb`；构建、导出与自检命令见 `docs/TECHNICAL_ARCHITECTURE.md`。

香港地图刷新：

```powershell
python tools\hongkong_import.py --corridor --jobs 24
python tools\hongkong_materials.py engine\ApexOverflow\assets\models\hongkong\manifest.json --godot "D:\Tools\Godot\4.8-stable-mono\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64.exe"
python tools\hongkong_validate.py --clearance
```

预览与正式香港赛道会一次载入清单内全部高模底模，镜头附近再升级高分辨率贴图；建筑节点不会因巡检或驾驶移动而被卸载。

