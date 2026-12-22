# 桌面启动器

在 Windows 上把常用软件整理成多份启动清单，通过同一个桌面入口打开面板，再一键启动当前清单中勾选的软件。

[在 GitHub Releases 下载 Windows 11 x64 版](https://github.com/zhangjiahao1224/DeskLauncher/releases/latest)

## 使用

1. 在 Windows 11 x64 上打开 `DeskLauncher.exe`，点击「创建桌面入口」。之后双击桌面上的「桌面启动器」图标即可打开面板。
2. 在面板中切换、新建、复制、重命名或删除清单。「复制清单」会带上原清单的顺序、勾选状态和延迟，方便以现有清单为起点。旧版的单份清单会自动迁入「常用软件」。
3. 点击「从开始菜单添加」，可按名称搜索有开始菜单快捷方式的软件，并将选中的条目加入当前清单。也可以将文件拖到导入区，或使用「选择文件」。支持导入 Windows 快捷方式 `.lnk`、互联网快捷方式 `.url` 和可执行文件 `.exe`。
4. 勾选要成批启动的软件，在清单内拖动条目调整顺序。每条可设定 0–300 秒延迟，批量启动时会在打开该条目之前等待。双击条目可以立即单独打开。
5. 点击「启动」后，可在面板里查看等待、已发送请求和失败等逐项结果。「取消后续启动」会跳过还未发出的启动请求。选中失败项目后，可以「查看原因」「重试」或「重新定位」。

关闭管理窗口后，从系统托盘可以重新打开面板。要结束启动器，在托盘菜单中选择「退出桌面启动器」。

## 构建和打包

自包含发行版面向 Windows 11 x64。源码构建需要 .NET 10 SDK，在仓库根目录运行以下命令。

```powershell
dotnet build .\src\DeskLauncher\DeskLauncher.csproj -c Release
dotnet publish .\src\DeskLauncher\DeskLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o .\release
```

发行文件为 `release\DeskLauncher.exe`。准备发布到 GitHub 时，将 `src/`、`README.md` 和 `.gitignore` 提交到仓库，再将自包含 EXE 单独上传到 GitHub Releases。

## 本机数据

清单和导入的快捷方式副本保存在 `%LOCALAPPDATA%\DeskLauncher`。其中可能包含个人文件路径、网址或快捷方式参数。备份时可复制该目录，公开发布时只打包上面的 EXE。
