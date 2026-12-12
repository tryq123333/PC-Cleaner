# PC 清理助手

一个面向 Windows 10/11 x64 的中文综合磁盘清理工具，目标是通过单个独立 EXE 提供日常清理、空间分析与重复文件整理。

## 当前功能

- 安全缓存扫描：Windows/用户临时目录、Chrome/Edge/Firefox 缓存、Discord、VS Code、Teams、Epic Games Launcher 缓存，以及 NVIDIA/AMD/DirectX 着色器缓存。
- 磁盘空间分析：按指定目录统计文件夹占用，展示最大的 300 个文件。
- 重复文件：按文件大小预筛选，再用 SHA-256 比对内容。
- 相似图片：使用 Difference Hash 感知哈希做相似度初筛，默认限制 2500 张以控制扫描耗时。
- 安全措施：跳过重解析点/符号链接和无权限文件；重复项默认建议保留每组第一个文件；重复文件移入回收站。

## 安全边界

不会自动清理下载目录、桌面、文档、照片、浏览历史、Cookie、密码、Windows 更新组件、休眠文件或驱动安装包。系统更新服务和休眠文件涉及系统维护，不适合在没有明确选择/管理员流程的通用一键清理中删除。

## 构建

需要 .NET 10 SDK，在 Windows 上执行：

```powershell
dotnet publish PC-Cleaner.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

生成文件：`publish/PC-Cleaner.exe`。

GitHub Actions 会在 main 分支有提交或手动运行时构建 Windows x64 单文件 EXE，并更新 GitHub Releases 的最新版本资产。

## 授权与来源

本项目的功能为独立实现，不捆绑 WizTree、BleachBit、Krokiet 或 Roomy 的第三方可执行文件，也不复制其闭源组件。WizTree 的 EULA 要求开发者在应用中分发其程序时购买 Distribution License，因此本项目改为自有磁盘扫描实现。第三方项目只作为功能设计参考：

- Roomy: https://github.com/krezio/roomy (MIT)
- BleachBit: https://github.com/bleachbit/bleachbit (GPL-3.0-or-later)
- Czkawka/Krokiet: https://github.com/qarmin/czkawka (应用整体涉及 GPL-3.0-only)
- WizTree licensing: https://www.diskanalyzer.com/eula and https://www.diskanalyzer.com/distribution-license

## 免责声明

清理缓存通常可重新生成，但仍可能导致应用下次启动重新构建缓存。请先保存正在进行的工作并关闭相关应用。对任何文件执行删除前，应先检查其路径和用途。
