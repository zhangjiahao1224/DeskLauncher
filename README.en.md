[简体中文](README.md) | **English**

# DeskLauncher

Organize your frequently used apps into launch lists. Double-click one desktop shortcut to open DeskLauncher, then launch the checked items in the current list with one click.

## [⬇ Download DeskLauncher.exe for Windows 11 x64](https://github.com/zhangjiahao1224/DeskLauncher/releases/latest/download/DeskLauncher.exe)

Run the downloaded EXE directly. [Browse GitHub Releases and release notes](https://github.com/zhangjiahao1224/DeskLauncher/releases)

## Demo

The animation and screenshots show the Chinese interface with sample data.

![Switch from Daily Work to Development Workbench, click Launch, wait for the configured delay, and view the result for each item](docs/screenshots/launch-walkthrough.gif)

## Launch a set of apps in three steps

### 1. Choose a list

Select **Development Workbench** (「开发工作台」) from the **Current list** (「当前清单」) dropdown. The other sample lists are **Daily Work** (「日常办公」) and **Simulation Checks** (「仿真检查」).

![The Current list dropdown shows Daily Work, Development Workbench, and Simulation Checks](docs/screenshots/switch-lists.jpg)

### 2. Check the apps and click Launch

Check **Code Editor** (「代码编辑器」), **Local Terminal** (「本地终端」), and **Project Docs** (「项目文档」). Leave **Log Viewer** (「日志查看器」) unchecked, then click **Launch** (「启动」) in the upper-right corner.

![Development Workbench with three items checked and the Launch button in the upper-right corner](docs/screenshots/choose-and-launch.jpg)

### 3. Review the results

The first three items show **Launch request sent** (「已发送请求」), meaning DeskLauncher submitted each request to Windows. **Log Viewer** shows **Unchecked** (「未勾选」).

![Launch request sent for the first three items and Unchecked for Log Viewer](docs/screenshots/launch-results.jpg)

## Everyday use

- **Create a desktop shortcut.** The first time you run `DeskLauncher.exe`, click **Create desktop shortcut** (「创建桌面入口」). After that, double-click the 「桌面启动器」 icon on your desktop to open the panel.
- **Add apps.** Use **Add from Start menu** (「从开始菜单添加」) to search for shortcuts by name or folder. You can also drag files into the window or click **Choose files** (「选择文件」). DeskLauncher accepts Windows shortcuts (`.lnk`), internet shortcuts (`.url`), and executables (`.exe`).
- **Manage lists.** Create, duplicate, rename, or delete lists. Duplicating a list copies its item order, checked states, and delays. An existing list from an older version is migrated automatically to **Frequently Used Apps** (「常用软件」).
- **Set the launch order.** Drag items to reorder them and set a delay of 0–300 seconds per item. During a batch launch, DeskLauncher waits before sending that item's launch request. Double-click an item to open it immediately on its own.
- **Handle launch failures.** Select a failed item to see why it failed, retry it, or update its path. **Cancel remaining launches** (「取消后续启动」) skips requests that have yet to be sent.
- **Use the system tray.** After closing the window, reopen the panel from the system tray. To quit, select **Exit DeskLauncher** (「退出桌面启动器」).

## Build and package

The self-contained release targets Windows 11 x64. To build from source, install the .NET 10 SDK and run these commands from the repository root.

```powershell
dotnet build .\src\DeskLauncher\DeskLauncher.csproj -c Release
dotnet publish .\src\DeskLauncher\DeskLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o .\release
```

The packaged executable is `release\DeskLauncher.exe`.

## Automated releases

Tag a commit that contains the release workflow with a version that matches `v*`, then push the tag to GitHub. For example:

```powershell
git tag v1.1.0
git push origin v1.1.0
```

The [release workflow](.github/workflows/release.yml) builds a self-contained, single-file Windows x64 executable on a GitHub-hosted Windows runner and uploads `DeskLauncher.exe` to the release for that tag.

Once the workflow is on the default branch, select **Run workflow** in the Actions tab to run a build-only check. Launch lists and shortcut copies in your local AppData directory are outside the build.

## Local data

Launch lists and copies of imported shortcuts are stored in `%LOCALAPPDATA%\DeskLauncher`. This folder can contain personal file paths, URLs, and shortcut arguments. To back up your data, copy the folder.

## License

This project is released under the [MIT License](LICENSE).
