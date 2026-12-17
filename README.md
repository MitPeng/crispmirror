# CrispMirror · 清屏投屏

[![License: MIT](https://img.shields.io/badge/License-MIT-22c55e.svg)](LICENSE)

**CrispMirror（清屏投屏）** 是一款面向 Windows 的 **Android USB 高清投屏控制台**。它把官方 [scrcpy 5.1](https://github.com/Genymobile/scrcpy) 内核、ADB 37.0.4、中文设备指引和高清画质设置打包成一个原生桌面软件，电脑上不需要另装 Python、Java、ADB 或 scrcpy。

> 版本 1.0.0 · Windows 10 / 11 x64 · Android 7.0+ · USB 有线版
>
> 当前不包含 iPhone / AirPlay、无线配对界面或云服务。

[下载最新版](https://github.com/MitPeng/crispmirror/releases/latest) · [问题反馈](https://github.com/MitPeng/crispmirror/issues) · [MIT 许可证](LICENSE)

![CrispMirror 已就绪](screenshots/preview-ready.png)

![CrispMirror 正在投屏](screenshots/preview-mirroring.png)

## 直接使用

1. 打开 [最新发布页](https://github.com/MitPeng/crispmirror/releases/latest)，下载 [CrispMirror.exe](https://github.com/MitPeng/crispmirror/releases/latest/download/CrispMirror.exe) 直接运行，或下载 [CrispMirror-v1.0.0-win-x64.zip](https://github.com/MitPeng/crispmirror/releases/latest/download/CrispMirror-v1.0.0-win-x64.zip) 解压运行。压缩包内带完整使用说明与第三方许可证。
2. 在手机上打开 USB 调试：**设置 → 关于手机 → 连续点击“版本号”7 次 → 返回设置 → 开发者选项 → 打开“USB 调试”**。小米 / Redmi 手机还要打开“USB 安装”。
3. 用支持数据传输的 USB 线连接电脑，解锁手机，在“允许 USB 调试吗？”弹窗中勾选“始终允许使用这台计算机进行调试”并点“允许”。
4. 识别成功后默认自动开始投屏；也可以关闭“连接后自动投屏”，再手动点“开始高清投屏”。
5. 手机画面会在独立的投屏窗口中显示，可直接用电脑鼠标和键盘操作。关闭投屏窗口或点“结束投屏”即可结束本次投屏。

首次启动时，软件会把内嵌的官方 scrcpy 引擎释放到 `%LOCALAPPDATA%\CrispMirror\backend\scrcpy-5.1\`，通常只需几秒；不需要管理员权限或联网下载。

### 操作与快捷键

| 操作 | 方式 |
| --- | --- |
| 全屏切换 | `Alt + F` 或 `F11` |
| 1:1 原始像素显示 | `Alt + G` |
| 主页 / 返回 / 最近任务 | `Alt + H` / `Alt + B` / `Alt + S`；也可用鼠标中键 / 右键 / 第 4 键 |
| 关闭 / 点亮手机屏幕 | `Alt + O` / `Alt + Shift + O` |
| 电源键 / 旋转屏幕 | `Alt + P` / `Alt + R` |
| 退出本次投屏 | `Alt + Q`，或关闭投屏窗口 |
| 截图（控制台内） | 投屏中点击“保存截图”，保存到 `图片\清屏投屏` |

双击投屏窗口外的黑色边框可按比例铺满，滚轮滚动等同于滑动，`Ctrl + 拖动` 可双指缩放。完整指南在软件右上角“使用指南”和 `F1` 中。

## 为什么是高清

| 预设 | 分辨率 | 最高帧率 | 视频码率 | 编码策略 |
| --- | --- | --- | --- | --- |
| **高清 1080P（默认）** | 长边上限 1920（横屏 1920×1080） | 60 FPS | 16 Mbps | 智能：优先 H.265 |
| **原画 2K+** | 不缩放，取手机原生分辨率 | 60 FPS | 24 Mbps | 智能：优先 H.265 |
| **均衡 720P** | 长边上限 1280 | 30 FPS | 8 Mbps | H.264 |

竖屏手机按屏幕比例缩放，例如 1080×2400 的手机在“高清 1080P”下输出 864×1920。

- **关键参数显式传入**：`--video-bit-rate`、`--max-fps`、`--video-codec`、`--max-size` 全部由软件明确传给 scrcpy，不依赖默认值。
- **禁止静默降质**：始终传入 `--no-downsize-on-error`。手机编码器出错时，scrcpy 不会自行降低分辨率；软件会把真实原因展示出来。
- **H.265 自动兼容**：智能模式先尝试 H.265；若手机编码器无法创建 H.265 会话，仅在保持分辨率、码率、帧率完全不变的情况下重试 H.264，并明确提示发生了回退。同一设备在本次运行期间后续会直接使用已验证的编码，避免重复尝试。
- **手动可调**：码率 4–40 Mbps、帧率 30 / 60 / 90 / 120、编码 智能 / H.264 / H.265 均可修改并自动保存。
- **真实上限**：实际分辨率、帧率和视频编码能力取决于手机屏幕、SoC 编码器与系统版本，软件不会虚报超过设备能力的输出。
- **声音**：默认同步声音，使用 Opus 192 Kbps；需要 Android 11 及以上。旧版系统自动仅投屏视频。
- **降低发热**：默认在投屏时关闭手机屏幕（`--turn-screen-off`）并保持电脑可操作；可选窗口置顶、投屏时最小化控制台。
- **隐私**：画面仅在本机通过 USB / ADB 传输，无遥测、无网络上传；关闭了 scrcpy 默认的剪贴板自动同步。

## 功能一览

- 2 秒周期自动检测 USB 设备，区分“已授权 / 等待手机授权 / 离线 / USB 权限不足 / 特殊启动模式”。
- 首次插线自动弹出授权步骤；授权后默认自动投屏，可在“体验选项”中关闭。
- 多台已授权设备时显示下拉选择器，并记住上次使用的设备。
- 1080P、原画 2K+、720P 三个一键预设，加上码率、帧率、编码的手动微调。
- 投屏中状态卡：实时计时、实际编码与码率、声音状态、自动兼容提示、保存截图、结束投屏。
- 读取并显示型号、Android 版本、物理分辨率、电量。
- 中文错误提示：连接断开、未授权、找不到设备、编码器不兼容、手机端组件写入失败等，并带可复制的诊断日志。
- 运行设置、上次设备、画质与开关自动保存；应用单实例运行，再次双击会唤回已有窗口。
- 画面截图由 ADB 完成并写入 `图片\清屏投屏`，命名带设备名和时间。
- 所有界面、预览脚本和构建脚本都在本仓库中，可重复构建和审计。

## 常见问题

**一直显示“等待手机连接”**

- 换用能传数据的 USB 线并换一个 USB 接口；部分品牌需要先从官网安装 USB 驱动。
- 在 Windows“设备管理器”中看是否有带黄色感叹号的 Android / ADB 设备。
- 若手机从未出现授权弹窗，可在开发者选项里撤销 USB 调试授权，再重新插线。

**画面卡顿或掉帧**

- 选择“均衡 720P”或把帧率降到 30 / 60，码率降到 12 Mbps 左右。
- 开启“关闭手机屏幕”减少发热和编码压力；使用原装或高速数据线；优先接电脑后置 USB 接口。
- 在投屏窗口按 `Alt + I` 可在 scrcpy 日志中打开 FPS 计数（见运行日志）。

**智能模式提示已切换为 H.264**

- 说明手机没有可用的 H.265 视频编码器，软件已自动用 H.264 重试，分辨率和码率未降。也可以手动把“视频编码”设为 H.264 避免下次尝试。

**没有声音**

- 需要 Android 11 及以上；Android 10 及以下会自动仅投屏视频。确认“同步声音”已打开。部分厂商系统可能限制系统音频捕获。

**某些页面是黑的**

- 银行、支付、部分流媒体或 DRM 保护页面禁止系统截屏。这是 Android 的安全限制，无法通过投屏软件绕过。

**SmartScreen 提示未知发布者**

- 当前便携版没有购买代码签名证书，可能触发 SmartScreen。请确认来源可信后点“更多信息 → 仍要运行”；可对比 [SHA256SUMS.txt](https://github.com/MitPeng/crispmirror/releases/latest/download/SHA256SUMS.txt) 或自行从源码重新构建。

## 隐私与文件位置

| 内容 | 位置 |
| --- | --- |
| 用户设置 | `%LOCALAPPDATA%\CrispMirror\settings.json` |
| 运行日志 | `%LOCALAPPDATA%\CrispMirror\logs\crispmirror-YYYYMMDD.log` |
| 内置引擎 | `%LOCALAPPDATA%\CrispMirror\backend\scrcpy-5.1\` |
| 截图 | `%USERPROFILE%\Pictures\清屏投屏\` |
| 便携版 | GitHub Releases 中的 `CrispMirror.exe` 或发布压缩包（本地构建输出位于 `dist\`） |

日志保留 14 天并自动清理。诊断信息可能包含设备序列号和 scrcpy 输出，只会在你主动点击“复制诊断信息”时进入剪贴板；软件不会上传它们。

## 验证情况

本次交付执行了以下验证：

| 检查 | 结果 |
| --- | --- |
| `dotnet test`（core + 内置二进制集成测试） | **26 / 26 通过** |
| 官方 scrcpy 5.1 / ADB 37.0.4 版本 | 通过；归档 SHA-256 与 GitHub Release 提供的 digest 一致 |
| 发布版冷启动、从嵌入归档解包引擎、设备扫描、设置写入、正常退出 | 通过（日志确认 `Backend ready: scrcpy 5.1`） |
| 真实 WPF 控件 UI Automation 冒烟：预设、码率滑杆、开关、帧率/编码下拉及落盘 | 通过，18 项断言；脚本为 `tools\ui-smoke.ps1` |
| 默认参数被内置 scrcpy 5.1 解析 | 通过；使用不存在的测试序列号时按预期返回找不到设备，而不是参数错误 |
| WPF 实际渲染预览：ready / multi / mirroring / empty / auth / help / error / scanning | 通过 |
| 发布后的单文件自包含 exe 与 ZIP 解压运行 | 通过；构建脚本自动执行单文件冒烟，ZIP 解压到带空格和中文的路径后再次启动成功 |
| 真实手机投屏 | vivo V2243A（Android 16）通过 USB 成功进入投屏；日志确认画面以 896×1920、D3D11VA 硬件解码渲染 |

**仍需更多实机验证**：不同品牌设备上的音频转发、截图、H.265→H.264 回退和长时间投屏稳定性尚未纳入自动化测试。遇到问题时，欢迎附上“运行日志”中的诊断信息提交 GitHub Issue。

## 构建与开发

要求：Windows 10/11 x64、PowerShell、Python 3（仅重新生成资源时需要 Pillow）以及 .NET 10 SDK。

```powershell
# 可选：把 .NET 10 SDK 安装到项目局部目录 .dotnet
powershell -ExecutionPolicy Bypass -File tools\fetch-sdk.ps1

# 还原并运行
.\.dotnet\dotnet.exe build src\CrispMirror\CrispMirror.csproj -c Debug
.\.dotnet\dotnet.exe run --project src\CrispMirror\CrispMirror.csproj

# 单元 + 内置二进制集成测试
.\.dotnet\dotnet.exe test tests\CrispMirror.Tests\CrispMirror.Tests.csproj -c Debug

# 正式打包：测试 → self-contained 单文件发布 → 解压冒烟 → 生成 ZIP 与 SHA256
powershell -ExecutionPolicy Bypass -File tools\build-release.ps1

# 可选：使用 Windows UI Automation 操作发布版真实控件并校验设置保存
# （会短暂打开应用、修改设置并在结束后恢复原设置文件；需有交互式桌面）
powershell -ExecutionPolicy Bypass -File tools\ui-smoke.ps1
```

如果本机 PATH 中已经有 .NET 10 SDK，可直接使用 `dotnet`。`tools\build-release.ps1` 会优先使用 `.dotnet\dotnet.exe`。

### 重建第三方资源

嵌入在程序中的 scrcpy 归档与图标位于 `src\CrispMirror\Assets\`，正常构建不需要重新下载。要从官方发布包复现：

```powershell
powershell -ExecutionPolicy Bypass -File tools\fetch-backend.ps1
python tools\make_assets.py
```

`fetch-backend.ps1` 固定下载 scrcpy 官方 v5.1 Windows x64 发布包并校验 GitHub 公布的 SHA-256；`make_assets.py` 只保留运行必需文件，去掉终端批处理和 noconsole 辅助脚本，并在归档里写入来源与哈希信息。scrcpy 内核保持未修改，应用通过命令行控制它。

### 无设备界面预览

`CrispMirror.exe --preview <png> --state <state> [--width 1240 --height 820]` 是用于截图和视觉回归的开发参数，不启动 ADB 或真实引擎。支持 `scanning`、`empty`、`auth`、`ready`、`multi`、`mirroring`、`help`、`error`。例如：

```powershell
src\CrispMirror\bin\Debug\net10.0-windows\CrispMirror.exe --preview screenshots\preview-ready.png --state ready --height 820
```

## 项目结构

```text
src/
  CrispMirror.Core/          可测试的模型与服务（ADB、参数构建、解包、错误解释、设置）
  CrispMirror/               WPF 桌面程序、样式、图标、嵌入的官方 scrcpy 归档
tests/CrispMirror.Tests/     26 项 xUnit 测试，含内置 ADB / scrcpy 的真实可执行文件集成测试
tools/
  fetch-backend.ps1       下载、校验官方 scrcpy 发布包
  fetch-sdk.ps1           安装局部 .NET 10 SDK
  make_assets.py          生成图标并重新打包嵌入式引擎
  build-release.ps1       测试、发布、冒烟、打包与校验和
  ui-smoke.ps1            Windows UI Automation 真实控件冒烟测试（可选）
packaging/                随发布包分发的中文使用说明和第三方声明
THIRD_PARTY/licenses/     第三方许可证原文
LICENSE                   CrispMirror 原创代码的 MIT 许可证
dist/                     本地构建输出：最终 exe、发布 zip、SHA256SUMS（不提交 Git）
screenshots/              真实 WPF 渲染的界面预览
```

## 许可证与第三方组件

CrispMirror 原创代码采用 [MIT License](LICENSE) 开源，Copyright (c) 2026 MitPeng。你可以自由使用、修改、分发和商用，只需保留版权声明与许可声明。

见 [THIRD_PARTY_NOTICES.txt](packaging/THIRD_PARTY_NOTICES.txt) 与 [THIRD_PARTY/licenses](THIRD_PARTY/licenses)。

核心组件包括 scrcpy 5.1（Apache-2.0，未经修改）、Android Debug Bridge 37.0.4（Apache-2.0）、FFmpeg 9.1 运行库（LGPL-2.1-or-later）、SDL 3.4.22（zlib）、libusb 1.0.30（LGPL-2.1-or-later）、dav1d（BSD-2-Clause）和 .NET 10 / WPF（MIT）。
