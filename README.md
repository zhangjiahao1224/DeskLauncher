**简体中文** | [English](README.en.md)

# 桌面启动器

把常用软件整理成多份清单，双击同一个桌面图标打开面板，再一键启动当前清单中勾选的软件。

## [⬇ 直接下载 DeskLauncher.exe（Windows 11 x64）](https://github.com/zhangjiahao1224/DeskLauncher/releases/latest/download/DeskLauncher.exe)

下载后可直接运行。[查看 GitHub Releases 和版本说明](https://github.com/zhangjiahao1224/DeskLauncher/releases)

## 操作演示

动图和下方截图均使用示例清单。

![从日常办公切换到开发工作台，点击启动，等待延迟并查看逐项结果](docs/screenshots/launch-walkthrough.gif)

## 三步启动一组软件

### 1. 选择清单

在「当前清单」下拉框中选择「开发工作台」。也可以切换到「日常办公」或「仿真检查」。

![当前清单下拉框显示日常办公、开发工作台和仿真检查](docs/screenshots/switch-lists.jpg)

### 2. 勾选软件，点击「启动」

勾选「代码编辑器」「本地终端」和「项目文档」，让「日志查看器」保持未勾选，然后点击右上角的「启动」。

![开发工作台中勾选三项软件，右上角显示启动按钮](docs/screenshots/choose-and-launch.jpg)

### 3. 查看逐项结果

前三项显示「已发送请求」，表示启动器已向 Windows 提交启动请求。「日志查看器」显示「未勾选」。

![启动结果显示前三项已发送请求，日志查看器未勾选](docs/screenshots/launch-results.jpg)

## 日常使用

- **创建桌面入口。** 首次运行 `DeskLauncher.exe` 后点击「创建桌面入口」。以后双击桌面上的「桌面启动器」图标就能打开面板。
- **添加软件。** 用「从开始菜单添加」按名称或文件夹搜索快捷方式，也可以拖入文件或点击「选择文件」。支持 Windows 快捷方式 `.lnk`、互联网快捷方式 `.url` 和可执行文件 `.exe`。
- **管理清单。** 支持新建、复制、重命名和删除。复制会带上原清单的顺序、勾选状态和延迟。旧版的单份清单会自动迁入「常用软件」。
- **调整启动顺序。** 拖动条目排序，可为每项设置 0–300 秒延迟。批量启动时会在发出该项请求前等待。双击条目可立即单独打开。
- **处理启动失败。** 选中失败项，可查看原因、重试或重新定位目标。「取消后续启动」可跳过尚未发出的启动请求。
- **使用系统托盘。** 关闭窗口后可以从托盘重新打开面板。要结束程序，选择「退出桌面启动器」。

## 构建和打包

自包含发行版面向 Windows 11 x64。源码构建需要 .NET 10 SDK，在仓库根目录运行以下命令。

```powershell
dotnet build .\src\DeskLauncher\DeskLauncher.csproj -c Release
dotnet publish .\src\DeskLauncher\DeskLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o .\release
```

发行文件为 `release\DeskLauncher.exe`。

## 自动发布

在包含发布工作流的提交上创建符合 `v*` 的版本标签，再将标签推送到 GitHub。例如：

```powershell
git tag v1.1.0
git push origin v1.1.0
```

[发布工作流](.github/workflows/release.yml) 会在 GitHub 托管的 Windows 运行器上构建 Windows x64 自包含单文件 EXE，并把 `DeskLauncher.exe` 上传到对应标签的 Release。

工作流进入默认分支后，可在 Actions 页面点击 **Run workflow** 手动验证构建。Release 由推送版本标签触发。本机 AppData 中的清单和快捷方式副本在构建范围之外。

## 本机数据

清单和导入的快捷方式副本保存在 `%LOCALAPPDATA%\DeskLauncher`。其中可能包含个人文件路径、网址和快捷方式参数，备份时可复制该目录。

## 开源许可

本项目采用 [MIT 许可证](LICENSE)。
