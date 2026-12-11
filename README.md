# DJI 航迹小地图

将 DJI 航拍视频的 SRT GPS 数据转换成游戏风格的小地图。导出带透明背景的素材后，可在 Premiere Pro 等剪辑软件中叠加到原片上，自由调整位置和大小。

## 功能

- 全程总览、北朝上跟随、航向朝上跟随。支持飞机后置、航迹与航向平滑、平移死区和跟随边界。
- 圆形、正方形、横向和纵向长方形，可调整边框和北向标。
- 支持高德地图、OpenStreetMap、自定义 XYZ 和离线网格。高德失败时可自动回退。
- 入点和出点同步裁切显示航段、更新总览取景和跟随边界，并限制动画导出的时间范围。
- 支持透明 PNG、PNG 序列和 ProRes 4444 透明 MOV。可以保存常用设置，高德 Key 和自定义瓦片地址由当前 Windows 账户加密保存。

## 快速上手

1. 打开包含经纬度的 DJI SRT。可匹配原始 MP4 读取时长和帧率，也可把两份文件一起拖进窗口。
2. 选择总览或跟随模式，设置地图样式。使用高德时，申请「Web 服务」类型的 Key，填入软件后点击「加载底图」。离线网格可直接使用。
3. 在时间轴上定位并设置入点、出点。选中时间轴后，按左右方向键可逐帧定位。
4. 导出透明 MOV 或 PNG 序列，并把素材放到 Premiere Pro 的原片上方。导入 PNG 序列时，选中第一张图片并勾选「图像序列」，再按导出目录中的 `Premiere.txt` 设置帧率并对齐原片起始时间。

公共 OpenStreetMap 的跟随预览按视窗取图。动画导出复用本地已加载的瓦片，缓存缺图时可改用高德、允许该用途的自定义 XYZ 服务或离线网格。

[完整使用说明](使用说明.txt)

## 从源码构建

项目使用 C#、.NET 10 和 WinForms。安装 .NET 10 SDK，在仓库根目录运行以下命令生成 Windows x64 自包含版本。

```powershell
dotnet publish .\DjiMinimap.csproj -c Release -r win-x64 --self-contained true -o .\publish
```

生成的 `DJI-Minimap.exe` 随发布目录内的依赖一起使用。导出透明 MOV 需要在程序目录放置 `ffmpeg\ffmpeg.exe`，构建命令不会打包编码器。

## 地图署名

导出的底图会显示地图供应方署名。使用或发布成片前，请查阅所用地图服务的条款。[OpenStreetMap 版权与署名](https://www.openstreetmap.org/copyright)
