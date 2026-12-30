# WatchLog 2.9

Windows 上的《守望先锋》战绩记录与高光录像工具。通过画面识别读取记分板，无需手动框选。支持自动记录对局、英雄和地图统计，以及整局录像和高光剪辑。

## 直接使用

1. 从本仓库 Releases 下载 WatchLog-2.9-win-x64.zip，完整解压到可写目录。
2. 保留 lib 和 web24 文件夹，双击 WatchLog29.exe。
3. 在设置中确认录像目录和录制模式。对局中照常按 Tab 展示记分板，读取消灭、助攻、死亡、伤害、治疗、减伤。

适用于 Windows 10/11 x64。需要 .NET Framework 4.8、Microsoft Edge WebView2 运行时以及与游戏界面语言对应的 Windows OCR 语言包。建议使用 Windows 11 测试录音录像。

## 从源码构建

在项目根目录用 PowerShell 7 执行以下命令。

```powershell
./build29.ps1
```

编译输出为 WatchLog29.exe。录像与剪辑需要将发布包中的 lib/engine.exe 放入源码目录下的 lib 文件夹。它是 Gyan.dev 的 FFmpeg 9.1 essentials x64 构建，构建信息、源码链接和许可证见 lib/engine-README.txt 和 lib/engine-LICENSE.txt。

## 识别和隐私

游戏处于前台时检测 Tab，注册系统通知失败时自动回退到定时检查。识别依赖记分板实际显示，过快关闭、观战界面和遮挡可能导致遗漏。详见[离线测试和限制](docs/测试.md)。

录像、历史战绩、设置、校对资料及本地识别缓存不在仓库中。公开发布前请核查第三方素材和运行库的使用许可。WatchLog 与暴雪娱乐无隶属关系。图片归原权利人所有，参考来源见[资料说明](docs/参考资料.txt)及 web24 内的许可文件。
