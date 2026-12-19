# APEX OVERFLOW 高级技术栈与 Windows 原生宿主

> 目标：把浏览器页游升级为“本地编译、本地部署、独立窗口运行”的 Windows 桌游，同时保留 Vite + Three.js + Rapier 的快速图形迭代能力和同一份游戏逻辑。

## 1. 结论：为什么选 `.NET 8 + WinForms + Edge WebView2`

| 方案 | 体积/依赖 | Windows 原生体验 | 开发与交付成本 | 本项目结论 |
| --- | --- | --- | --- | --- |
| 浏览器页游 | 无安装，但依赖浏览器标签页 | 地址栏、快捷键、无原生窗口控制 | 最低 | 保留为开发/兼容入口，不再作为主交付 |
| Electron | 自带 Chromium，安装包通常 150–250 MB+ | 成熟，可做无边框窗口 | JS 全栈，但内存/包体较大 | 兼容方案，见根目录 `release/` 支线 |
| Tauri 2 | 复用系统 WebView2，二进制小 | 成熟，权限模型细 | 需要 Rust/MSVC 工具链，当前机器未安装 | 备选，不作为本次本地可复现主路径 |
| **.NET 8 + WinForms + WebView2** | **自包含单文件 69.1 MB，无需目标机装 .NET** | **原生 Win32 窗口、标题栏、单实例、进程/系统集成** | **C# 宿主 + WebView2 NuGet，本机已成功编译** | **本次主交付：`release/native/ApexOverflow.exe`** |

选择依据：

1. 机器已安装 Evergreen Edge WebView2 Runtime（实测 `159.0.4402.55`），可直接复用系统 Chromium 内核，无需再把整个浏览器打进安装包。
2. 原生宿主使用 .NET 8 自包含单文件发布，目标机不需要预装 .NET 运行时；本机把官方 SDK 安装在用户目录即可完成本地编译，不污染系统 PATH。
3. 游戏逻辑、场景、赛道、UI 全部留在 `dist/`，同一个前端产物可同时供浏览器、Electron 与原生宿主使用，避免维护两套游戏。
4. 相比 Electron，主进程内存更低、启动链更短；相比 Tauri，本机无需 Rust 工具链，交付路径更确定。

## 2. 最终架构

```text
┌─────────────────────────────────────────────────────────────────────┐
│  ApexOverflow.exe  (C# / .NET 8 / WinForms, self-contained x64)    │
│                                                                     │
│  单实例 Mutex ── 无边框 40px 标题栏 ── 最小化/最大化/关闭/全屏       │
│  导航白名单   ── DenyCors 虚拟主机 ── 安全外链（仅 HTTPS 公网）      │
│  apexNative COM 桥：窗口控制 / 版本 / 安全外链 / 实时子智能体状态   │
│  AgentStatusReader：合并 .collab/status/*.json                      │
│  日志：%LOCALAPPDATA%\ApexOverflow\native.log                       │
└───────────────────────────────┬─────────────────────────────────────┘
                                │ https://apex.game/ (本地虚拟主机)
┌───────────────────────────────▼─────────────────────────────────────┐
│  Microsoft Edge WebView2（系统 Evergreen Runtime）                  │
│  本地 dist/index.html + JS/CSS/纹理/模型，无外部 CDN 硬依赖          │
│  Vite 构建产物 + Three.js 渲染 + Rapier 物理 + 游戏 UI/物理/赛道逻辑  │
│  注入 window.apexDesktop 桥，派发 apex:desktop-ready 事件            │
└─────────────────────────────────────────────────────────────────────┘
```

关键设计：

- **同源本地资源**：通过 `SetVirtualHostNameToFolderMapping("apex.game", distDir, DenyCors)` 把 `https://apex.game/` 映射到本地 `dist`，页面在安全源下运行，同时完全离线。
- **导航边界**：`NavigationStarting` 只允许 `https://apex.game/` 与 `about:blank`；`NewWindowRequested` 一律取消，只把合法 HTTPS 公网链接交给系统浏览器。
- **原生桥**：`AddHostObjectToScript("apexNative", _bridge)` + 文档创建前脚本注入 `window.apexDesktop`，提供 `toggleFullscreen`、`exitFullscreen`、`minimize`、`maximize`、`close`、`openExternal`、`getAgentStatus` 等受控能力；不向页面暴露文件系统、Node.js 或任意进程执行能力。
- **实时状态**：宿主直接读取 `.collab/status/*.json`（按 root/tracks/physics/stack/oss/supervisor 顺序合并），页面调用 `window.apexDesktop.getAgentStatus()` 即可看到各子智能体阶段与验收项；状态桥脚本仍可回退提供 `agent-status.json`。
- **自包含发布**：`dotnet publish` 使用 `SelfContained=true`、`PublishSingleFile=true`、`IncludeNativeLibrariesForSelfExtract=true`、压缩单文件；原生 WebView2Loader 随单文件按需解包。
- **与 Electron 支线共存**：同一工作区可以并存 `release/` 下的 Electron 产物与 `release/native/ApexOverflow.exe`；两条桌面支线都消费同一份 `dist/` 与 `.collab/status/`，互不覆盖源码。

## 3. 上游开源方案与参考

本项目直接使用或对标的开源组件：

- [dotnet/runtime](https://github.com/dotnet/runtime)（MIT）：.NET 8 运行时与自包含发布。
- [MicrosoftEdge/WebView2Samples](https://github.com/MicrosoftEdge/WebView2Samples)：虚拟主机映射、宿主对象桥、导航与权限控制的标准用法参考。
- [vitejs/vite](https://github.com/vitejs/vite)（MIT）：前端生产构建。
- [mrdoob/three.js](https://github.com/mrdoob/three.js)（MIT）：3D 渲染管线。
- [dimforge/rapier.js](https://github.com/dimforge/rapier.js)（Apache-2.0）：Rapier 物理绑定。
- [electron/electron](https://github.com/electron/electron)（MIT）：桌面兼容支线对比方案。
- [tauri-apps/tauri](https://github.com/tauri-apps/tauri)（MIT/Apache-2.0）：后续轻量 WebView2 方案对比。

没有复制第三方游戏代码；宿主层为本项目按上述公开 API 与模式实现，业务逻辑仍由本项目源码构建。

## 4. 文件结构

```text
native/
  ApexOverflow.Native.csproj   # net8.0-windows / WinForms / WebView2 / 单文件 x64
  Program.cs                   # 单实例 Mutex、DPI、异常日志、--track 参数
  MainForm.cs                  # 无边框窗口、标题栏、全屏、导航安全、桥、DOM 探针
  ApexNative.cs                # COM 可见原生桥与安全外链校验
  AgentStatusReader.cs         # .collab/status 合并与缓存
  NativeLog.cs                 # %LOCALAPPDATA%\ApexOverflow\native.log
  app.manifest                 # Win10/11、长路径（DPI 由项目属性设置）
scripts/
  build-native.ps1             # 前端构建 + dotnet publish + dist/状态种子同步
release/native/
  ApexOverflow.exe             # 本机实测产物（约 69.1 MB）
  dist/                        # 随包本地游戏资源
  agent-status.json            # 状态种子（页面运行时优先走原生桥实时读取）
docs/TECH_STACK.md             # 本文档
```

## 5. 环境要求与本地编译部署

### 5.1 已验证的本机环境

- Windows 10/11 x64，桌面分辨率 1600×1000（200% DPI）。
- Node.js + npm（现有项目依赖已安装）。
- .NET SDK：`8.0.413`，安装于 `%LOCALAPPDATA%\ApexDotnet\sdk`（不要求加入系统 PATH）。
- Microsoft Edge WebView2 Runtime：`159.0.4402.55`（系统已安装）。
- NuGet 包已缓存到用户目录（`Microsoft.Web.WebView2 1.0.2903.40` 及自包含运行时包）。

### 5.2 一条命令本地构建并部署

```powershell
cd "D:\apex-overflow"   # 替换为你的仓库克隆目录
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-native.ps1
```

脚本依次执行：

1. 自动定位含 SDK 的 `dotnet.exe`（`APEX_DOTNET` → PATH → `%LOCALAPPDATA%\ApexDotnet\sdk` → `%USERPROFILE%\.dotnet`）。
2. `npm.cmd run build` 生成最新 `dist/`（如只想重新编译宿主，可加 `-SkipWebBuild`）。
3. `dotnet publish native\ApexOverflow.Native.csproj -c Release -r win-x64 --self-contained true`，单文件与压缩参数见 csproj/脚本。
4. 同步 `dist/` 到 `release/native/dist/`，复制 `public/agent-status.json` 状态种子。
5. 检查 `release/native/ApexOverflow.exe` 并打印大小与页面时间戳。

### 5.3 运行

```powershell
& ".\release\native\ApexOverflow.exe"
# 指定初始赛道（可选）：
& ".\release\native\ApexOverflow.exe" --track=redwood-rally
```

可选调试环境变量：

- `APEX_NATIVE_DEBUG=1`：启用 DevTools/右键菜单；默认关闭。
- `APEX_WEBVIEW2_ARGS="--remote-debugging-port=9333 --remote-allow-origins=*"`：仅本地验收时开 CDP。
- `APEX_NATIVE_LOG=<path>`：覆盖日志路径。
- `APEX_STATUS_DIR=<dir>`：覆盖 `.collab/status` 读取目录。

## 6. 安全约束清单

- 仅本地虚拟主机 `https://apex.game/` 与 `about:blank` 允许导航；其他 URL 在 `NavigationStarting` 取消。
- 所有 `window.open` / 新窗口请求被拦截；外链仅允许 `https://`，拒绝 `localhost`、`.local`、`.internal`、私网 IPv4、IPv6 loopback 与 `file:`。
- 默认禁用 DevTools、右键菜单、状态栏、浏览器快捷键、内置错误页、缩放控制、捏合缩放、滑动导航、密码保存、自动填充。
- 不启用 `nodeIntegration` 类能力；页面只能调用 `apexNative` 的受控方法。
- 单实例 Mutex 避免并发写用户数据目录；第二个实例只激活既有窗口并退出。
- 未处理异常与关键生命周期事件写入 `%LOCALAPPDATA%\ApexOverflow\native.log`，便于验收和排障。

## 7. 本机实际验收证据（2026-12-19 16:38–16:42 本地时间）

### 7.1 构建产物

- `dotnet publish` 成功，`release/native/ApexOverflow.exe` 大小 `72,444,376` 字节（约 69.1 MB）。
- 完整执行 `scripts/build-native.ps1`：`npm.cmd run build` 成功生成最新 `dist/`，`dotnet publish` 后 `release/native/dist/index.html` 为 `80,504` 字节（2026-12-19 16:41:44 本地时间）。
- 系统无预装 .NET SDK 的情况下，通过本地 SDK 根 `8.0.413` 完成真实编译与发布；没有修改 `package.json`、`src/` 或 Vite 配置。

### 7.2 真实启动与渲染

- 启动 `release/native/ApexOverflow.exe` 后主进程存活、响应正常：
  `PID 19140`、`Responding=True`、窗口标题 `赤杉拉力环线 · APEX OVERFLOW`、窗口句柄 `52169726`、主进程工作集约 `117.8 MB`。
- 启动后可见 6–8 个 `msedgewebview2.exe` 子进程（浏览器/GPU/渲染/工具进程，随运行时状态变化）。
- 原生日志确认：
  - `navigation starting https://apex.game/index.html`
  - `navigation completed success=True`
  - `DOM_PROBE {... "desktop":true,"shell":"dotnet-webview2","version":"1.0.0-native","tracks":3,"selected":"redwood-rally","game":true,"ready":true,"inner":"720x430","dpr":2}`
- 初始 WebView 已为 40px 原生标题栏预留空间（窗口 1440×900 → WebView 1440×860 物理像素，200% DPI 下为 720×430 CSS 像素），修复了首屏被标题栏遮挡的问题。

### 7.3 原生桥、全屏与单实例

- CDP 实测 `window.apexDesktop` 存在且 `isDesktop=true`、`shell="dotnet-webview2"`、`platform="win32"`。
- `await window.apexDesktop.getAgentStatus()` 返回实时合并状态，来源 `apex-native-host`，包含 6 个在运行/已完成子智能体（root、tracks、physics、stack、supervisor、review）。
- DOM 实测 `.track-card` 数量为 3，切换/载入后当前选中 `redwood-rally`，`window.__game` 与 `window.__apexReady` 均为真。
- `F11` 实测进入全屏：CSS 视口 `720×430 → 1600×1000`（物理 `3200×2000`）；`Esc` 实测退出并恢复 `720×430`（日志 `fullscreen=True/False` 成对）。
- 安全外链实测：`openExternal("http://127.0.0.1/blocked")` 与 `openExternal("file:///C:/Windows/win.ini")` 均返回 `false`。
- 单实例实测：第二个进程 `PID 13164` 在 5 秒内以退出码 0 退出，主实例保持运行且日志完整保留（日志新增 `single-instance: existing window activated, exiting`）。
- 桥关闭实测：`window.apexDesktop.close()` 触发 `form closing | reason=UserClosing`，进程干净退出。
- WebView2 视口截图证据：`.collab/evidence/native-host-lobby.png`（2026-12-19 16:42:04 由 CDP `Page.captureScreenshot` 获取，展示最新 Apple 风格 UI、赛道选择、设置入口与实时检测入口；仅截取 WebView 内容，不含 40px 原生标题栏）。

### 7.4 已知提示与限制

- 编译输出存在 `MSB3277`（`WindowsBase 4.0 vs 5.0`）警告：原因是 `Microsoft.Web.WebView2` 包在 WinForms 项目中同时加入 WPF 程序集引用；本项目未使用 WPF 控件，运行验证正常。该警告不影响产物；后续若需零警告可在 csproj 中对 WebView2 的 WPF 引用做显式剔除或升级包。
- 当前分发依赖目标机已有 Evergreen WebView2 Runtime（Win10/11 通常自带）；如需完全离线装机，可改为随包携带 Fixed Version Runtime（会增加约 150 MB）。
- 当前未做代码签名与自动更新；正式面向外部分发时建议增加 Authenticode 签名、版本清单与增量更新。
- 前端 `src/` 仍在总控/UI 支线迭代时，务必重新运行 `scripts/build-native.ps1`（默认会先构建最新 `dist`）再交付 exe。

## 8. 后续升级路线

1. **渲染**：在三轨道稳定后评估 WebGPU / Three.js TSL，为原生 WebView2 升级到配套 Chromium 后的性能红利留接口。
2. **打包分发**：接入 MSIX 或 WiX 安装器，固定 WebView2 Runtime 选项，添加文件关联与桌面快捷方式。
3. **质量门禁**：把 `scripts/build-native.ps1` 接入 CI，在 Windows runner 上执行真实启动 + DOM_PROBE + CDP 桥测试，并归档 `native.log` 与截图。
4. **产品化**：加入崩溃上报、自动更新、原生菜单与游戏控制器轮询，保留现有安全外链与单实例策略。
