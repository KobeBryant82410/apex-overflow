# 工具脚本

| 脚本 | 用途 |
| --- | --- |
| `package_native_zip.py` | 将 `engine/ApexOverflow/` 源码、`release/godot/` 导出版、`docs/` 文档/证据/实拍与根目录说明打成自包含 `release/APEX-OVERFLOW-v1.0-win64.zip`；内含 CRC 与必含/禁止项校验 |

运行：

```powershell
python 'D:\RACING GAME\tools\package_native_zip.py'
```

要求先完成 Godot Release 导出与 `assets/` 镜像同步；构建、导出、自检与重新烘焙命令见 `docs/TECHNICAL_ARCHITECTURE.md`。

