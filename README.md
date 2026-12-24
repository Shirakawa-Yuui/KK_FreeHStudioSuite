# FreeH Studio Suite


## 功能

这是KK（Koikatu/恋活/恋爱活动）的插件。
简单而言，本插件的功能是将工作室的光照、画面效果应用到自由H。

作用于自由H，按F8进入菜单设置。


### 预设与场景

可以直接导入场景的光照、画面效果。
也能保存、导出导入制作好的画面预设，简单易用。

### 安装

将 `KK_FreeHStudioSuite.dll` 放到 `BepInEx\plugins\`。

## 从源码构建

需要 .NET SDK 8（或能构建 `net35` 的 MSBuild 环境）。

```powershell
dotnet restore src/FreeHSuite.KK/KK.FreeHSuite.csproj
dotnet build src/FreeHSuite.KK/KK.FreeHSuite.csproj -c Release --no-restore
```

产物位于：

`src/FreeHSuite.KK/bin/Release/KK_FreeHStudioSuite.dll`

NuGet 依赖版本见 [`src/FreeHSuite.KK/KK.FreeHSuite.csproj`](src/FreeHSuite.KK/KK.FreeHSuite.csproj)。项目只包含源代码、构建配置和文档，不包含游戏资产、角色卡、场景、日志、截图或本机绝对路径。

## 许可

GPL-3.0。完整文本见 [LICENSE](LICENSE)。
