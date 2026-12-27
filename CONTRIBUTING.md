# 参与开发

欢迎提交缺陷报告、使用经验、文档改进和代码贡献。

## 开发环境

- Windows 10 / 11 x64（目标平台）。
- **.NET 10 SDK**（解决方案目标为 `net10.0` / `net10.0-windows`）。
- 构建安装器需要 **Inno Setup 7.1.1** 的 `ISCC.exe`。脚本会自动寻找 `.tools\InnoSetup\ISCC.exe`、`.tools\InnoSetup-extracted\{app}\ISCC.exe` 或 PATH 中的 `iscc.exe`，也可以用 `-Iscc` 指定。
- 构建/发布时的资源下载需要网络；**应用运行时不需要网络**。
- PowerShell 5.1 或更高版本。

仓库里如果有 `.tools\dotnet\dotnet.exe`，脚本会优先使用它；否则使用 PATH 中的 `dotnet`。`.tools`、`assets` 和 `artifacts` 不进入版本控制。

## 构建与测试

```powershell
# 构建并运行 Core 单元测试（基线 115 项）
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1 -Test
```

首次构建前（或模型/CUDA/VC++ 资源缺失时）下载并校验构建资产：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\fetch-assets.ps1
```

`fetch-assets.ps1` 会下载：

- 官方 Hy-MT3-7B Q4_K_M 和 Hy-MT3-1.8B Q8_0 GGUF（校验大小与 SHA-256）；
- 微软 Visual C++ 2015-2022 x64 运行库（校验 SHA-256 和 Authenticode 签名）；
- NVIDIA CUDA 12.4 官方再分发压缩包中的 `cudart64_12.dll`、`cublas64_12.dll`、`cublasLt64_12.dll`（校验归档和 DLL 的 SHA-256）。

`-NoModels` 只跳过两个 Hy-MT3 模型的下载，VC++ 和 CUDA 运行时仍会准备。

## 发布构建

```powershell
# 含模型绿色版 + ZIP（约 7.7GB）
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\publish.ps1 `
  -Output artifacts\ScreenLingoG-0.5.4-win-x64 -Zip

# 无模型绿色版 + ZIP（约 0.8GB）
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\publish.ps1 `
  -Output artifacts\ScreenLingoG-0.5.4-NoModels-win-x64 -NoModels -Zip

# 含模型安装器（Setup.exe + 4 个 .bin 分片）
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-installer.ps1

# 无模型安装器（单个 EXE）
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-installer.ps1 -NoModels
```

GitHub Releases 每个文件最多 2 GiB，因此含模型绿色 ZIP 需要拆分：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Split-ReleaseParts.ps1 `
  -InputFile artifacts\ScreenLingoG-0.5.4-win-x64.zip `
  -OutputDirectory artifacts\release-parts
```

用户端使用 `scripts\Join-ReleaseParts.ps1`（也会作为 Release 附件提供）合并并校验。

## 代码约定

- 不要给应用运行时加入网络请求、遥测、自动更新、在线翻译/OCR 或后台服务。
- 数据仍应尽可能保存在安装目录的 `Data\users\<用户名>`；如果安装目录不可写，才回退到 `%LOCALAPPDATA%\ScreenLingoG`。
- 翻译完整性优先于“好看”：保留整批替换、防闪烁、逐行检查、OCR 列拆分/分组等机制。修改 OCR 布局前请先补回归测试。
- 屏幕翻译和截图翻译共用 OCR 路径；修复要同时验证两个入口。
- 输入转化只有按 Enter 才填入目标输入框，不自动发送；不要把屏幕内容发送到网络。
- 开发/测试请设置 `SCREENLINGO_DATA_DIR` 指向独立目录，不要拿用户真实的 `Data` 做测试。
- 不要提交 `.tools/`、`artifacts/`、模型权重、CUDA DLL、VC++ 安装包或用户截图/交接资料；保持公开仓库只含源码、文档和小型许可文件。

## 提交前检查

- [ ] `scripts\build.ps1 -Test` 退出码为 0，测试失败为 0。
- [ ] 如果改了版本号：更新 csproj、manifest、安装器脚本、`scripts\build-installer.ps1`、关于页 fallback、README、CHANGELOG、NOTICE/第三方声明和发布校验清单。
- [ ] 如果改了数据目录/迁移规则：补充相应单元测试，并验证从旧版本 `Data` 升级。
- [ ] 如果改了模型、CUDA 或 VC++ 资源：更新 `fetch-assets.ps1` 中的来源、大小、SHA-256，并重新验证发布包。
- [ ] 如果改了安装器：至少完成一次安装 → 启动 → 卸载流程，并确认卸载保留 `Data`。
- [ ] 说明是否修改了安全边界（网络、权限、数据位置、开机启动、模型下载）。
