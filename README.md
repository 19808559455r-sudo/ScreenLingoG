# ScreenLingoG

<img align="right" width="96" src="src/ScreenLingoG.App/Assets/screenlingog.png" alt="ScreenLingoG 图标">

**完全本地运行的 Windows 屏幕翻译工具**：持续识别当前窗口中的外语文字，把译文贴回原位置；同时提供截图翻译、输入转化、文本翻译、模型管理、术语表和运行设置。运行时不联网、无遥测、不上传屏幕内容。

0.5.4 是以 **ScreenLingoG** 名义发布的第一个版本，基于 ScreenLingo 0.5.3，功能与 0.5.3 一致。

[![Latest release](https://img.shields.io/github/v/release/19808559455r-sudo/ScreenLingoG)](https://github.com/19808559455r-sudo/ScreenLingoG/releases)
[![License](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](LICENSE)

**链接：** [下载最新版](https://github.com/19808559455r-sudo/ScreenLingoG/releases/latest) · [更新日志](CHANGELOG.md) · [安全策略](SECURITY.md) · [参与开发](CONTRIBUTING.md) · [English](#english)

![ScreenLingoG 主界面](docs/main-window.png)

## 功能

- **屏幕翻译（默认 `Alt+F8`）**：持续 OCR 当前活动窗口，把译文原位覆盖回原文位置；保留换行、列、勾选列表和原文背景色，整批替换以防闪烁。
- **截图翻译（默认 `Alt+F10`）**：框选屏幕区域，结果窗口支持原文、译文、并排、原位四种显示方式，以及复制、重新选择和临时切换目标语言。
- **输入转化（默认 `Alt+F9`）**：在上方输入中文，下方显示译文；`Enter` 把译文填入目标输入框（**不自动发送**），`Shift+Enter` 换行，`Esc` 取消。
- **文本翻译**：手动输入或粘贴文本，支持自动翻译和模型对比。
- **模型管理**：内置模型、导入自己的 GGUF（单文件或分片）、模型自检、上下文/GPU 层数等运行设置。
- **术语表、历史、测试集、快捷键、开机启动、托盘**：全部本地保存。
- **远程桌面友好**：默认捕获当前活动外部窗口（`RemoteWindow`），覆盖层、输入弹窗和截图窗口在远程会话中可见。
- **完全本地**：没有在线翻译/OCR、遥测、自动更新或后台下载；模型和构建资源只在构建时下载。

## 下载

本项目通过 GitHub Releases 发布四个版本。请先阅读下面的区别，再选择最适合你的一个：

| 版本 | 是否内置翻译模型 | 安装方式 | 适合谁 |
| --- | --- | --- | --- |
| **含模型安装版** | 是（7B 默认 + 1.8B 可选） | 运行 Setup.exe 安装 | 想开箱即用、想要开始菜单和卸载入口 |
| **含模型绿色版** | 是（7B 默认 + 1.8B 可选） | 解压后运行，不需要管理员权限 | 想免安装、便携使用，或放到可写目录 |
| **无模型安装版** | 否 | 运行单个 Setup.exe 安装 | 已有自己的 GGUF 模型，想节省下载量 |
| **无模型绿色版** | 否 | 解压后运行 | 已有自己的 GGUF 模型，偏好绿色版 |

> GitHub 单个 Release 附件最大为 2 GiB，所以含模型绿色版的 ZIP 被拆成多个 `.part` 文件，含模型安装器的数据则分为多个 `.bin` 分片。**请把同一个版本的所有文件下载完整**，不要只下载其中一个分片。

### 1. 含模型安装版（推荐给大多数新用户）

文件（约 7.16 GiB（7.69 GB），安装后约 7.7 GiB）：

- [ScreenLingoG-0.5.4-Setup.exe](https://github.com/19808559455r-sudo/ScreenLingoG/releases/download/v0.5.4/ScreenLingoG-0.5.4-Setup.exe)
- [ScreenLingoG-0.5.4-Setup-1.bin](https://github.com/19808559455r-sudo/ScreenLingoG/releases/download/v0.5.4/ScreenLingoG-0.5.4-Setup-1.bin)
- [ScreenLingoG-0.5.4-Setup-2.bin](https://github.com/19808559455r-sudo/ScreenLingoG/releases/download/v0.5.4/ScreenLingoG-0.5.4-Setup-2.bin)
- [ScreenLingoG-0.5.4-Setup-3.bin](https://github.com/19808559455r-sudo/ScreenLingoG/releases/download/v0.5.4/ScreenLingoG-0.5.4-Setup-3.bin)
- [ScreenLingoG-0.5.4-Setup-4.bin](https://github.com/19808559455r-sudo/ScreenLingoG/releases/download/v0.5.4/ScreenLingoG-0.5.4-Setup-4.bin)
- [ScreenLingoG-0.5.4-Setup-README.txt](https://github.com/19808559455r-sudo/ScreenLingoG/releases/download/v0.5.4/ScreenLingoG-0.5.4-Setup-README.txt)（安装说明）

把上面这些文件全部放进**同一个文件夹**，然后运行 `ScreenLingoG-0.5.4-Setup.exe`。安装器需要管理员权限，默认安装到 `C:\Program Files\ScreenLingoG`。安装期间建议至少保留 20 GiB 可用磁盘空间。

### 2. 含模型绿色版

含模型的完整绿色版约 7.17 GiB（`7,694,198,386` 字节），发布为 4 个分卷。请下载全部分卷和合并脚本：

- [ScreenLingoG-0.5.4-win-x64.zip.part001](https://github.com/19808559455r-sudo/ScreenLingoG/releases/download/v0.5.4/ScreenLingoG-0.5.4-win-x64.zip.part001)
- [ScreenLingoG-0.5.4-win-x64.zip.part002](https://github.com/19808559455r-sudo/ScreenLingoG/releases/download/v0.5.4/ScreenLingoG-0.5.4-win-x64.zip.part002)
- [ScreenLingoG-0.5.4-win-x64.zip.part003](https://github.com/19808559455r-sudo/ScreenLingoG/releases/download/v0.5.4/ScreenLingoG-0.5.4-win-x64.zip.part003)
- [ScreenLingoG-0.5.4-win-x64.zip.part004](https://github.com/19808559455r-sudo/ScreenLingoG/releases/download/v0.5.4/ScreenLingoG-0.5.4-win-x64.zip.part004)
- [Join-ReleaseParts.ps1](https://github.com/19808559455r-sudo/ScreenLingoG/releases/download/v0.5.4/Join-ReleaseParts.ps1)（合并脚本）
- [SHA256SUMS.txt](https://github.com/19808559455r-sudo/ScreenLingoG/releases/download/v0.5.4/SHA256SUMS.txt)（所有发布文件的校验值）

合并与使用步骤：

1. 把全部分卷和 `Join-ReleaseParts.ps1` 放进同一个文件夹。
2. 在该文件夹打开 PowerShell，运行：

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\Join-ReleaseParts.ps1 `
     -InputDirectory . -BaseName ScreenLingoG-0.5.4-win-x64.zip `
     -OutputFile .\ScreenLingoG-0.5.4-win-x64.zip
   ```

   脚本会按 `.part001`、`.part002`……的顺序合并，并打印最终 ZIP 的 SHA-256，便于和 `SHA256SUMS.txt` 核对。
3. 校验成功后可删除分卷，然后解压 `ScreenLingoG-0.5.4-win-x64.zip`。解压后进入 `ScreenLingoG-0.5.4-win-x64` 文件夹，运行 `ScreenLingoG.exe`。不需要管理员权限。
4. 合并时请为分卷和合并后的 ZIP 预留空间；合并完成、确认 SHA-256 后再删除分卷。

等价的手动合并命令（在命令提示符中，文件必须在同一目录）：

```bat
copy /b ScreenLingoG-0.5.4-win-x64.zip.part001+ScreenLingoG-0.5.4-win-x64.zip.part002+ScreenLingoG-0.5.4-win-x64.zip.part003+ScreenLingoG-0.5.4-win-x64.zip.part004 ScreenLingoG-0.5.4-win-x64.zip
```

> 不要直接解压单个 `.part001`；它只是一个更大 ZIP 的片段。

### 3. 无模型安装版

文件：[ScreenLingoG-0.5.4-NoModels-Setup.exe](https://github.com/19808559455r-sudo/ScreenLingoG/releases/download/v0.5.4/ScreenLingoG-0.5.4-NoModels-Setup.exe)（约 770 MB）

- 不包含 Hy-MT3-7B / 1.8B 翻译权重，也没有 `.bin` 分片；直接双击安装即可。
- 安装后打开“模型 → 导入模型”，选择自己的 `.gguf` 文件；如果是分片模型，选择第一个分片并保留同目录的全部文件。
- 安装器说明：[ScreenLingoG-0.5.4-NoModels-Setup-README.txt](https://github.com/19808559455r-sudo/ScreenLingoG/releases/download/v0.5.4/ScreenLingoG-0.5.4-NoModels-Setup-README.txt)

### 4. 无模型绿色版

文件：[ScreenLingoG-0.5.4-NoModels-win-x64.zip](https://github.com/19808559455r-sudo/ScreenLingoG/releases/download/v0.5.4/ScreenLingoG-0.5.4-NoModels-win-x64.zip)（约 804 MB）

解压后运行 `ScreenLingoG.exe`，然后在“模型”页导入自己的 GGUF。目录中没有 `Models\Builtin` 翻译模型；OCR 引擎、CUDA 运行库和 .NET 运行时仍随包提供。

### 校验下载文件

所有发布文件的 SHA-256 汇总在 [SHA256SUMS.txt](https://github.com/19808559455r-sudo/ScreenLingoG/releases/download/v0.5.4/SHA256SUMS.txt)。例如：

```powershell
Get-FileHash .\ScreenLingoG-0.5.4-NoModels-Setup.exe -Algorithm SHA256
Get-FileHash .\ScreenLingoG-0.5.4-win-x64.zip -Algorithm SHA256
```

常用单文件校验值：

| 文件 | 大小 | SHA-256 |
| --- | ---: | --- |
| `ScreenLingoG-0.5.4-win-x64.zip`（合并后） | 7,694,198,386 字节 | `1532c94c4a17f31885955c11fc91d27bbe18720e428d30f3381958387b47a0fa` |
| `ScreenLingoG-0.5.4-NoModels-Setup.exe` | 770,052,050 字节 | `89c592d29822eaf78334d3aa60c128210b15c41e62b8e6645acd80c764773196` |
| `ScreenLingoG-0.5.4-NoModels-win-x64.zip` | 804,175,109 字节 | `96d7e907906796d4f3d525e68da043e95206b0ee0dbaf47f8d2044dc87239d0e` |

含模型安装器的 `Setup.exe` 和各 `.bin` 的校验值也在 `SHA256SUMS.txt` 中。

## 快速开始

1. 含模型版启动后会自动加载内置模型，默认屏幕/输入模型为 **Hy-MT3-7B Q4_K_M**。需要更快、更低显存时，在“模型 → 已安装模型”中把 **Hy-MT3-1.8B Q8_0** 设为屏幕/输入模型；默认不会自动切换。
2. 无模型版请先在“模型 → 导入模型”中选择自己的 GGUF；导入后建议看一次模型自检结果。
3. 切到目标窗口，按 `Alt+F8` 开始/停止屏幕翻译。
4. 按 `Alt+F9` 打开输入转化弹窗：上方输入中文，下方显示英文译文；按 `Enter` 填入目标输入框，**不会发送**。
5. 按 `Alt+F10` 截图翻译：在目标窗口处于前台时拖动鼠标框选；结果窗口可切换显示方式、复制译文、重新选择。
6. 快捷键可以在“设置 → 快捷键”中修改。`Alt+F11` 看原文目前是预留快捷键，首版尚未接入按住切换。

远程控制软件可能拦截全局快捷键；此时请使用主窗口按钮或托盘菜单。游戏独占全屏可能无法触发快捷键，建议使用无边框窗口。

## 系统要求

- Windows 10 / 11 x64；在 Windows 10 专业版 22H2 x64（19045）上实测。
- 建议 NVIDIA 显卡并安装较新的 NVIDIA 驱动；CUDA 12 运行库已随应用提供，**不需要安装 CUDA Toolkit**。没有 NVIDIA 显卡时会自动回退 CPU。
- 含模型版内置 7B Q4 约 4.79 GiB、1.8B Q8 约 1.78 GiB。7B 在 12GB 显存上可完整运行；显存较低时使用 1.8B 或降低上下文长度。
- 应用是自包含 .NET 10 发布；不需要另装 .NET 运行时。
- 缺少 `MSVCP140.dll` / `VCRUNTIME140.dll` 时：安装器会自动检测并安装随包 VC++ 运行库；绿色版可手动运行 `redist\vc_redist.x64.exe`。
- 磁盘空间：含模型安装版和解压后的绿色版约 7.17 GiB（安装/解压后约 7.7 GiB）；安装期间建议至少 20 GiB 空闲。无模型版应用约 1.1 GiB，另需给导入的模型留空间。

## 内置模型

| 模型 | 文件 | 大小 | 定位 | 许可证 |
| --- | --- | ---: | --- | --- |
| Hy-MT3-7B Q4_K_M | `Models\Builtin\Hy-MT3-7B-Q4_K_M.gguf` | 5,145,531,232 字节 | 默认，质量优先 | Apache-2.0 |
| Hy-MT3-1.8B Q8_0 | `Models\Builtin\Hy-MT3-1.8B-Q8_0.gguf` | 1,908,528,448 字节 | 可选，低配/快速 | Apache-2.0 |

- 开发者：Tencent Hunyuan；官方仓库：[Hy-MT3-7B-GGUF](https://huggingface.co/tencent/Hy-MT3-7B-GGUF)、[Hy-MT3-1.8B-GGUF](https://huggingface.co/tencent/Hy-MT3-1.8B-GGUF)。
- 两个模型都按 Apache-2.0 分发；许可证 sidecar 随安装包放在 `Models\Builtin`，第三方声明见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
- 模型元数据最大上下文为 262144；应用默认运行上下文为 8192，可在“模型 → 运行设置”调整。
- 无模型版和绿色版都可以在“模型 → 导入模型”导入自己的 GGUF（单文件或分片）；用户导入模型的许可证和质量需要自行确认。
- 已知显示问题：1.8B 模型卡片的量化标签可能显示为 `Q5_1`，实际文件是 Q8_0；这不影响加载和翻译。

## 数据、隐私与清理

ScreenLingoG 默认把数据放在安装目录内：

```text
Data\users\<当前用户名>\
  settings.json      设置
  models.json        模型库
  glossary.json      术语表
  history.json       历史
  testcases.json     测试集
  models\            用户导入并复制到模型库的模型
  logs\              诊断日志
```

- 软件运行时**不联网**：没有在线翻译、在线 OCR、遥测、自动更新或后台下载；不会上传屏幕截图或文本。
- 截图翻译默认不保存截图。
- 删除整个安装/解压目录即可清理应用和用户数据。安装器卸载时会删除程序、快捷方式和开机启动项，但保留 `Data`；卸载后再删除整个安装目录。
- 如果安装目录不可写（例如放在受保护目录），会回退到 `%LOCALAPPDATA%\ScreenLingoG` 并在设置页提示。
- 开发/测试可通过 `SCREENLINGO_DATA_DIR` 指定独立数据目录，避免改动真实数据。

无模型版不包含内置 Hy-MT3 权重；从含模型版迁移时，旧安装目录里的 `Models\Builtin` 不会被自动删除，可按需手动清理。

## 从 ScreenLingo 升级/迁移

0.5.4 使用新的应用标识和安装目录，**不会自动覆盖或卸载旧的 ScreenLingo 安装**。

- **绿色版升级（推荐）**：把 ScreenLingoG 解压到旧 ScreenLingo 目录的同一级父目录。首次启动会扫描同级 `ScreenLingo-*` / `ScreenLingoG-*` 目录，自动复制最近的 `Data\users\<当前用户名>` 配置、历史、术语表和导入模型；旧目录保留，确认无误后可自行删除。
- **手动迁移**：把旧安装目录的 `Data` 文件夹复制到新安装目录的 `Data` 位置即可（旧版 0.5.0+ 都使用 `Data\users\<用户名>` 布局）。
- **首次启动迁移**：旧版 `%LOCALAPPDATA%\ScreenLingo` 的配置/历史/术语表仍会迁入当前数据目录；如果新安装目录不可写，新回退位置为 `%LOCALAPPDATA%\ScreenLingoG`，也会从旧位置迁移。
- **开机启动**：应用使用新的 `ScreenLingoG` 启动项名称；关闭开关或卸载时会清理旧的 `ScreenLingo` 启动项。

## 安全与已知限制

- 安装器和 `ScreenLingoG.exe` **没有代码签名**。Windows SmartScreen 可能提示“未知发布者”；请只从本仓库的 Releases 下载，并核对 `SHA256SUMS.txt` 后选择“更多信息 → 仍要运行”。
- 安装器需要管理员权限写入 `C:\Program Files\ScreenLingoG`；绿色版不需要管理员权限。安装器只给 `Data` 授予普通用户修改权限。
- 没有自动更新机制；新版本需要手动下载。
- 屏幕捕获使用 GDI / `PrintWindow` 路径，不是 WGC/DXGI Desktop Duplication；动画、受保护内容和更高性能场景可能需要后续改进。
- 没有 Vulkan 后端，只有 CUDA + CPU 回退。多显示器混合缩放、高 DPI 和受保护窗口尚未做完整系统验证。
- 输入转化依赖目标控件的 UI Automation 能力；不支持时会回退到剪贴板或 Unicode 输入，是否能保留目标原有文本取决于目标程序。
- OCR 和模型翻译本身存在误识别/误译的可能；软件会尽量逐行检查并补译，但无法保证像素级完美。输入转化的“保留已有文本”和个别游戏/远程软件的输入框可能需要针对性适配。
- 通过截图翻译页面按钮触发时冻结的是当前桌面，主窗口可能进入截图画面；推荐在目标窗口前台使用 `Alt+F10`。
- 远程桌面软件可能拦截全局快捷键；某些独占全屏游戏建议使用无边框窗口。
- 本仓库不包含 PCL2 的名称、Logo 或图标；界面只借鉴蓝白配色和布局风格。

完整安全说明见 [SECURITY.md](SECURITY.md)，当前版本的发布检查见 [docs/0.5.4-security-audit.md](docs/0.5.4-security-audit.md)。

## 从源码构建

前提：

- Windows 10 / 11 x64。
- **.NET 10 SDK**（解决方案使用 `net10.0` / `net10.0-windows`）。
- **Inno Setup 7.1.1**（仅构建安装器时需要；`ISCC.exe` 可放在 `.tools\InnoSetup`、`.tools\InnoSetup-extracted\{app}` 或 PATH 中，或用 `-Iscc` 指定）。
- PowerShell 5.1 或更高版本。
- 首次下载资源需要网络；构建完成后应用运行不需要网络。

```powershell
# 构建并运行 Core 单元测试（基线 115 项）
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1 -Test

# 下载/校验构建资产：Hy-MT3 模型、VC++ 运行库、CUDA 12 运行时 DLL
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\fetch-assets.ps1

# 只准备 VC++ 和 CUDA 运行时、跳过两个模型（约 574MB CUDA + 25MB VC++）
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\fetch-assets.ps1 -NoModels

# 含模型绿色版 + ZIP（约 7.7GB）
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\publish.ps1 `
  -Output artifacts\ScreenLingoG-0.5.4-win-x64 -Zip

# 无模型绿色版 + ZIP
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\publish.ps1 `
  -Output artifacts\ScreenLingoG-0.5.4-NoModels-win-x64 -NoModels -Zip

# 含模型安装器（Setup.exe + 4 个 .bin 分片）
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-installer.ps1

# 无模型安装器（单个 EXE）
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-installer.ps1 -NoModels
```

CUDA DLL 和模型权重不提交到仓库，由 `fetch-assets.ps1` 下载并校验 SHA-256；VC++ 安装包还校验 Authenticode 签名。GitHub Releases 的单文件上限为 2 GiB，发布含模型绿色版时可拆分：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Split-ReleaseParts.ps1 `
  -InputFile artifacts\ScreenLingoG-0.5.4-win-x64.zip `
  -OutputDirectory artifacts\release-parts
```

用户端使用 [scripts/Join-ReleaseParts.ps1](scripts/Join-ReleaseParts.ps1) 合并并校验。

### 项目结构

- [src/ScreenLingoG.Core](src/ScreenLingoG.Core)：语言识别、代码/术语保护、OCR 分列与分组、GGUF 元数据、翻译校验、数据迁移等可测试核心逻辑。
- [src/ScreenLingoG.App](src/ScreenLingoG.App)：WPF 界面、托盘、捕获、覆盖层、输入弹窗、截图窗口、OCR 服务、LLamaSharp 引擎、模型库等。
- [tests/ScreenLingoG.Core.Tests](tests/ScreenLingoG.Core.Tests)：xUnit 测试，当前 115 项。
- [tools/SmokeTest](tools/SmokeTest)：OCR / 模型 / 翻译冒烟诊断程序。
- [installer](installer)：Inno Setup 7 含模型版和无模型版安装器脚本。
- [scripts](scripts)：构建、发布、资源下载、安装器构建、分卷/合并脚本。
- [docs](docs)：随包使用说明、安全审计和界面截图。
- [assets](assets)：模型/VC++/CUDA 的校验 sidecar 和下载位置（大文件被 `.gitignore` 忽略）。
- [设计文档.md](设计文档.md) / [需求文档.md](需求文档.md)：项目设计和需求记录（中文，开发期资料）。

## 许可证

项目自身代码采用 **Apache License 2.0**，见 [LICENSE](LICENSE) 和 [NOTICE](NOTICE)。无模型版使用 [NOTICE-NoModels](NOTICE-NoModels)。第三方组件与模型许可见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) 和 [licenses](licenses/)；内置 Hy-MT3 模型按 Apache-2.0 分发，NVIDIA CUDA 运行库和微软 VC++ 运行库按各自再分发条款提供。

## 致谢

感谢 Tencent Hunyuan（Hy-MT3 模型）、Sdcb（SimdPaddleOCR）、SciSharp（LLamaSharp / llama.cpp）、.NET、NVIDIA CUDA 和 Microsoft Visual C++ 运行库等开源/第三方项目。ScreenLingoG 由原 ScreenLingo 项目更名而来。

---

## English

**ScreenLingoG** is a fully local Windows screen translator. It continuously OCRs the active window and overlays translations in place, and also provides screenshot translation, input conversion, manual text translation, model management, a glossary and runtime settings. It does **not** use online translation/OCR, telemetry, automatic updates or background uploads.

- Current version: **0.5.4** (the first release under the ScreenLingoG name, based on ScreenLingo 0.5.3).
- Requirements: Windows 10/11 x64, .NET 10 self-contained runtime (bundled). NVIDIA GPU recommended; CUDA 12 runtime is bundled and CPU fallback works. The default Hy-MT3-7B model runs on a 12GB GPU; the optional 1.8B model is lighter.
- Four downloads on the [Releases page](https://github.com/19808559455r-sudo/ScreenLingoG/releases): with-models installer (`Setup.exe` + `.bin` slices), with-models portable (split ZIP parts), no-model installer (single EXE), and no-model portable (ZIP).
- GitHub limits each release asset to 2 GiB. Join the portable parts with `Join-ReleaseParts.ps1`, verify `SHA256SUMS.txt`, then extract and run `ScreenLingoG.exe`.
- The default hotkeys are `Alt+F8` (screen translation), `Alt+F9` (input conversion) and `Alt+F10` (screenshot translation).
- The installers and executable are unsigned; Windows SmartScreen may warn. Only download from this repository's Releases and verify the SHA-256 values.
- Data is stored under `Data\users\<user>` inside the installation folder (or `%LOCALAPPDATA%\ScreenLingoG` when the install folder is not writable). No runtime network access.
- License: Apache-2.0 for the project code. Bundled Hy-MT3 models are Apache-2.0. See [LICENSE](LICENSE), [NOTICE](NOTICE) and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

For build instructions, see [CONTRIBUTING.md](CONTRIBUTING.md). The releases and changelog are available at [Releases](https://github.com/19808559455r-sudo/ScreenLingoG/releases) and [CHANGELOG.md](CHANGELOG.md).
