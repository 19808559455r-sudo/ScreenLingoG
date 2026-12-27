ScreenLingoG 0.5.4 正式安装器（含模型）
=======================================

请先把本版本的安装器文件下载到同一个文件夹：
  ScreenLingoG-0.5.4-Setup.exe
  ScreenLingoG-0.5.4-Setup-1.bin
  ScreenLingoG-0.5.4-Setup-2.bin
  ScreenLingoG-0.5.4-Setup-3.bin
  ScreenLingoG-0.5.4-Setup-4.bin
然后双击 ScreenLingoG-0.5.4-Setup.exe 运行安装。

注意：
- 不要只复制 Setup.exe。.bin 是安装数据切片，必须与 Setup.exe 保持在同一目录，
  否则安装器无法工作。
- 本安装器内置 Hy-MT3-7B Q4_K_M（默认）约 4.8 GiB、Hy-MT3-1.8B Q8_0（可选）
  约 1.8 GiB，以及 CUDA 运行时；安装后应用目录约 7.7 GiB。安装期间建议预留
  至少 20GB 可用空间（安装文件约 7–8GB + 安装后约 7.7GiB + 缓冲）。
- 默认安装到 C:\Program Files\ScreenLingoG，需要管理员权限。
- 安装器未代码签名；如出现 Windows SmartScreen 提示，请核对下载来源后
  选择“更多信息 → 仍要运行”。
- 安装器会检测 Microsoft Visual C++ 运行库；缺失且为管理员安装时会自动
  安装随包的微软官方 vc_redist.x64.exe。绿色版如缺失可手动运行
  redist\vc_redist.x64.exe。
- 如需免安装/无管理员权限使用，请下载含模型绿色版。绿色版压缩包在 GitHub
  Releases 中按 2GB 限制拆成多个 .part 文件，需要全部下载并按 README 的说明
  合并后再解压；不要只解压其中一个分片。
- 不需要内置模型、已有自己的 GGUF 时，可使用 ScreenLingoG-0.5.4-NoModels-Setup.exe
  或 ScreenLingoG-0.5.4-NoModels-win-x64.zip；安装后在“模型”页导入模型。

数据存放与清理：
- 设置、历史、术语表、日志和已导入模型放在安装目录的
  Data\users\<当前用户名> 下，不再依赖用户的 AppData。
- 第一次启动 0.5.x 时，会把旧版（ScreenLingo 时期）%LOCALAPPDATA%\ScreenLingo
  中的配置和历史迁入安装目录，并清理旧版留下的模型缓存；旧版占用的模型缓存
  可能有数 GB 到数十 GB。迁移完成后旧版本将不再拥有原来的用户配置。
- 如果之前使用 ScreenLingo 0.5.0～0.5.3 绿色版：请先把旧安装目录中的 Data
  复制到新的 ScreenLingoG 安装目录，或把 ScreenLingoG 绿色版解压到与旧版本
  相同的父目录（程序会自动复制相邻旧版本的 Data）。安装器使用新的应用标识
  和安装目录，不会自动覆盖或卸载旧的 ScreenLingo。
- 若安装目录不可写（例如绿色版放在受保护目录），会回退到
  %LOCALAPPDATA%\ScreenLingoG，并在设置页显示“用户数据目录（回退）”。
- 卸载器会删除程序文件、快捷方式和开机启动项（如果曾开启）。为了不误删
  用户数据，安装目录下的 Data 会保留；卸载后删除整个安装目录即可彻底清理。
- 安装器会给安装目录下的 Data 授予普通用户修改权限，以便非管理员启动时
  写入设置和日志。程序文件本身仍只允许管理员修改。

安装完成后可从开始菜单启动 ScreenLingoG，也可使用安装时创建的桌面快捷方式。
完整使用说明见安装目录下的 README.txt。
