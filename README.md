# B240GT Codex 水冷屏控制中心

把 Codex 的剩余额度、重置倒计时和当前任务显示在 Valkyrie B240-GT 的 480 × 480 水冷屏上。控制中心运行在 Windows，通过 WinUSB 向屏幕发送画面。

| 玄金天象 | 青绿山水 | 霓虹反应堆 |
| :---: | :---: | :---: |
| ![玄金天象主题，金色星仪环绕周额度](docs/themes/CelestialGold.png) | ![青绿山水主题，横向显示剩余额度](docs/themes/AzureMountains.png) | ![霓虹反应堆主题，蓝紫色环形进度条](docs/themes/NeonReactor.png) |

上图由程序使用演示数据渲染。另有暖白极简和橙银流光两套内置主题，也可以导入自定义主题。

## 快速预览

在 Windows x64 上安装 .NET 10 SDK，使用 PowerShell 7 打开项目根目录。以下命令打开动画预览窗口，无需连接水冷屏。取消勾选“同步最新任务数据”即可使用演示数据。

```powershell
git clone https://github.com/zwy1718812922-max/B240GT-Codex-Display.git
cd B240GT-Codex-Display
dotnet run --project .\B240GT-Control\B240GT-Control.csproj -c Release -- --theme-test --theme CelestialGold
```

## 连接水冷屏

1. 确认设备为 Valkyrie B240-GT，USB 标识为 `VID_374A / PID_A005`。完全退出 Myth.Cool，避免同时占用设备。
2. 在项目根目录执行 `.\Build-B240GT-Release.ps1`，随后运行 `release\B240GT-Codex-Display-Setup.exe`。安装器会请求管理员权限并注册后台显示与设备恢复任务。
3. 打开控制中心。单击主题预览，双击应用。可以调整宠物位置、大小和动作，在色彩校准页保存实屏参数。

## 读数和数据来源

- **额度** 根据窗口时长区分每周和 5 小时额度。五套内置主题适用于仅有每周额度的账号。暂时读不到新值时保留同账号最近一次有效读数及采集时间。没有可用记录时显示 `--%`，实际耗尽显示 `0%`。
- **任务** 从最近开始的用户会话读取标题、状态、本轮和本次聊天的 Token 数。生成估速按已完成的输出片段计算，排除工具执行和等待时间。
- **本地数据** 默认从 `%USERPROFILE%\.codex` 读取会话、宠物和登录信息，支持 `CODEX_HOME`。在线刷新使用本机登录凭据向 `chatgpt.com` 请求额度。桌面客户端的日志格式和在线接口发生变化时，部分读数可能暂时不可用。
- **分享诊断信息前** 请检查截图、日志与本地快照中的任务标题及会话标识。请勿上传 `auth.json` 或访问令牌。

## 构建与测试

```powershell
dotnet build .\B240GT-Control\B240GT-Control.csproj -c Release
dotnet run --project .\tests\B240GT.Tests.csproj -c Release -- .\qa\weekly-v4 .\design-concepts\weekly
dotnet run --project .\tests\B240GT.Tests.csproj -c Release -- --calibration-ui .\qa\calibration
dotnet run --project .\tests\B240GT.Tests.csproj -c Release -- --theme-preview-ui
.\Build-B240GT-Release.ps1
.\tests\SetupChecks.ps1
```

测试生成的图片位于 `qa` 目录。安装器测试使用临时目录，无需安装或卸载现有版本。

## 项目文档

- [控制中心与命令行使用说明](B240GT-Control/README.md)
- [自定义主题设计规范](B240GT-Control/theme-kit/THEME-DESIGN-STANDARD.zh-CN.md) · [每周额度主题规范](B240GT-Control/theme-kit/WEEKLY-QUOTA-THEME-DESIGN-STANDARD.zh-CN.md)
- [主题示例](B240GT-Control/theme-kit/examples) · [JSON Schema](B240GT-Control/theme-kit/b240gt-theme.schema.json)

## 许可

本项目为独立开发的第三方工具。原创代码采用 [MIT 许可证](LICENSE)。第三方库、字体、宠物图像及其他第三方素材各自保留原有权利和许可，详见[第三方声明](THIRD-PARTY-NOTICES.md)及[字体许可文件](B240GT-Control/assets/fonts)。
