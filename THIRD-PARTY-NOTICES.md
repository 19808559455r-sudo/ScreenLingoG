# ScreenLingoG 第三方组件与许可说明

本文件汇总 ScreenLingoG 0.5.4 源码及其 Windows 绿色版、安装器版（含模型版和无模型版）中包含的第三方组件。它不是法律意见；发布或商业分发前请自行核对各组件的许可证全文和再分发条款。

ScreenLingoG 自身代码按 **Apache License 2.0** 发布，见根目录的 [LICENSE](LICENSE) 和 [NOTICE](NOTICE)。第三方组件仍适用各自的许可证。

## 主要组件

| 组件 | 版本 | 许可证 | 项目/来源 |
| --- | --- | --- | --- |
| LLamaSharp | 1.1.2 | MIT | <https://github.com/SciSharp/LLamaSharp> |
| LLamaSharp.Backend.Cpu | 1.1.2 | MIT | <https://github.com/SciSharp/LLamaSharp> |
| LLamaSharp.Backend.Cuda12 / .Windows | 1.1.2 | MIT | <https://github.com/SciSharp/LLamaSharp> |
| LLamaSharp.Backend.Cuda12.Linux | 1.1.2 | MIT | <https://github.com/SciSharp/LLamaSharp>（Windows 发布包中不包含其 Linux 原生文件） |
| llama.cpp 原生库 | 随 LLamaSharp 1.1.2 | MIT | <https://github.com/ggerganov/llama.cpp> |
| Sdcb.SimdPaddleOCR | 3.0.0 | Apache-2.0 | <https://github.com/sdcb/SimdPaddleOCR> |
| Sdcb.SimdPaddleOCR.ModelProvider | 1.0.0 | Apache-2.0 | 同上 |
| Sdcb.SimdPaddleOCR.Models.ChineseV6Medium | 1.0.0 | Apache-2.0 | 同上 |
| Sdcb.SimdPaddleOCR.Models.ChineseV6Small | 1.0.0 | Apache-2.0 | 同上 |
| Sdcb.SimdPaddleOCR.Models.EastSlavicV5 | 1.0.1 | Apache-2.0 | <https://github.com/sdcb/SimdPaddleOCR.Models> |
| Sdcb.SimdPaddleOCR.Models.TextLineOrientation | 1.0.0 | Apache-2.0 | 同上 |
| Hy-MT3-7B（Q4_K_M GGUF 权重，默认） | 2026-11 发布版 | Apache-2.0 | <https://huggingface.co/tencent/Hy-MT3-7B-GGUF> |
| Hy-MT3-1.8B（Q8_0 GGUF 权重，可选） | 2026-11 发布版 | Apache-2.0 | <https://huggingface.co/tencent/Hy-MT3-1.8B-GGUF> |
| CommunityToolkit.HighPerformance | 8.4.2 | MIT | <https://github.com/CommunityToolkit/dotnet> |
| Microsoft.Bcl.AsyncInterfaces | 11.0.1 | MIT | Microsoft |
| Microsoft.Bcl.Memory | 11.0.1 | MIT | Microsoft |
| Microsoft.Extensions.AI.Abstractions | 11.1.0 | MIT | Microsoft |
| Microsoft.Extensions.DependencyInjection.Abstractions | 11.0.1 | MIT | Microsoft |
| Microsoft.Extensions.Logging.Abstractions | 11.0.1 | MIT | Microsoft |
| System.Diagnostics.DiagnosticSource | 11.0.1 | MIT | Microsoft |
| System.Interactive.Async | 7.0.1 | MIT | .NET Foundation |
| System.Linq.Async | 7.0.1 | MIT | .NET Foundation |
| System.Linq.AsyncEnumerable | 11.0.1 | MIT | Microsoft |
| System.Numerics.Tensors | 11.0.1 | MIT | Microsoft |
| .NET 10 运行时（自包含发布） | 10.0.x | MIT | <https://github.com/dotnet/runtime> |
| Microsoft Visual C++ 2015-2022 Redistributable (x64) | 14.44.35211 | Microsoft 再分发条款 | <https://visualstudio.microsoft.com/license-terms/> |
| NVIDIA CUDA Runtime | 12.4.127 | NVIDIA CUDA Toolkit EULA / 再分发条款 | <https://developer.nvidia.com/cuda-toolkit> |
| NVIDIA cuBLAS / cuBLASLt | 12.4.5.8 | NVIDIA CUDA Toolkit EULA / 再分发条款 | <https://developer.nvidia.com/cuda-toolkit> |

## 随包提供的许可证文本

- [ScreenLingoG 的 Apache License 2.0](LICENSE)
- [ScreenLingoG NOTICE](NOTICE)
- [MIT 许可证](licenses/MIT.txt)（适用于 LLamaSharp、llama.cpp、CommunityToolkit、Microsoft.*、System.* 及 .NET 运行时等 MIT 组件）
- [Apache License 2.0](licenses/Apache-2.0.txt)（适用于 Sdcb.SimdPaddleOCR 系列和随包提供的 Hy-MT3 模型）
- [Hy-MT3-7B 模型说明](licenses/Hy-MT3-7B-Notice.txt)
- [Hy-MT3-1.8B 模型说明](licenses/Hy-MT3-1.8B-Notice.txt)
- [Microsoft Visual C++ 运行库说明](licenses/Microsoft-VC-Runtime-Notice.txt)
- [.NET 运行时许可证](licenses/dotnet/dotnet-LICENSE.txt)
- [.NET 第三方声明](licenses/dotnet/dotnet-ThirdPartyNotices.txt)
- NVIDIA CUDA Runtime 与 cuBLAS 的许可证文本随发布包放在 `licenses/` 目录中（`NVIDIA-cuda-runtime-License.txt`、`NVIDIA-cublas-License.txt`）

## 模型与内容

- 含模型发布包在 `Models/Builtin/Hy-MT3-7B-Q4_K_M.gguf` 内置腾讯混元的 **Hy-MT3-7B** 翻译模型 Q4_K_M 官方单文件 GGUF 权重，作为默认模型；文件 SHA-256：`e08a5098918c6615e1a84fbe714637237bfdc832e17761bdde4bb65878eb17c9`。
- 含模型发布包在 `Models/Builtin/Hy-MT3-1.8B-Q8_0.gguf` 内置同家族的 **Hy-MT3-1.8B** 翻译模型 Q8_0 官方单文件 GGUF 权重，作为低配硬件可选模型，默认不选中；文件 SHA-256：`03e246991a57d31fe01ac203331e032eabd327ffd0098e570411b811f6119af8`。两款模型均按 Apache-2.0 分发。
- 无模型发布包不包含上述 Hy-MT3 GGUF 文件；用户自行导入的模型仍按各自许可证使用。随包的 `licenses/Hy-MT3-*` 文本仅说明项目支持的模型来源。
- 软件不会在运行时下载模型或上传屏幕内容。用户自行导入的模型及其许可证由用户负责。
- OCR 模型内嵌在 Sdcb.SimdPaddleOCR.Models.* 程序集中，按 Apache-2.0 分发；其上游 PaddleOCR 项目信息和许可见对应 NuGet 包及 Sdcb 项目。
- `redist/vc_redist.x64.exe` 是微软官方 Visual C++ 2015-2022 x64 运行库的原始安装程序，供缺少 `MSVCP140.dll` / `VCRUNTIME140.dll` 的系统使用。
- PCL2 名称、Logo、图标和主题资源不属于 ScreenLingoG；本软件的界面采用 PCL2 风格的蓝白配色，未复制 PCL2 的商标或标识。
