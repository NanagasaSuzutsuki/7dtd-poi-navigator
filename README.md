# 7 Days to Die Server POI Navigator

Windows 桌面工具，用本地客户端日志和地图缓存识别当前游玩的地图，搜索兴趣点，并把选中的确切坐标保存为游戏原版地图中的路径。无需安装 Mod，也不要求服务器安装或启用任何内容。

## 下载

在 GitHub Releases 下载 `ServerPoiNavigator.exe`。这是面向 Windows x64 的自包含单文件程序，无需单独安装 .NET。首次运行时，Windows 可能会显示 SmartScreen 提示。请只从本项目的 Releases 下载程序。

## 使用

1. 启动《七日杀》并进入服务器或本地存档，等待世界载入。启动 Navigator。它会扫描客户端日志和 `SavesLocal` 中已下载完成的地图缓存，并按当前会话匹配地图。
2. 在搜索框输入 POI 名称、prefab ID 或坐标。搜索列表会区分同名建筑的不同地图坐标。选择结果后，小地图会定位并高亮该实例。
3. 在游戏里按 `M` 打开原版地图，再切回 Navigator，点击「保存路径」。程序读取游戏地图光标坐标，将目标放到精确位置，并通过原版「保存路径」菜单创建带有坐标后缀的命名路径。
4. 在游戏地图左侧「路径」列表选择该路径即可导航。路径保存在当前游戏存档中。

如果游戏界面缩放或地图布局与默认值不同，点击「校准游戏地图」，在游戏地图打开时框选地图画布，然后重试。Navigator 使用 Windows OCR 读取游戏界面，目前支持简体中文或英文游戏界面。校准或识别失败时，可以复制所选 POI 的坐标，在原版地图上手动添加路径。

## 支持范围

- Windows x64
- 已验证游戏客户端：V3.5.0 (b13)
- 地图信息来自客户端已有缓存，包括 `map_info.xml`、`prefabs.xml` 和可用时的 `biomes.png`
- 联机服务器无需配合。客户端必须已下载对应地图缓存

游戏版本更新可能改变地图 UI、缓存格式或原版菜单布局，届时可能需要重新校准或更新 Navigator。

## 从源码构建

需要 .NET 10 SDK 和 Windows x64 环境。

```powershell
dotnet publish desktop/ServerPoiDesktop.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o dist/Desktop
```

项目以 MIT License 发布。详见 [LICENSE](LICENSE)。

《七日杀》和相关游戏素材的商标及权利归其各自权利人所有。本项目与 The Fun Pimps 无关联，也未获其认可。
