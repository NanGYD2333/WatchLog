# WatchLog 2.9.2

[**下载 Windows 运行包 · 下載 Windows 版 · Download for Windows x64**](https://github.com/NanGYD2333/WatchLog/releases/latest/download/WatchLog-win-x64.zip)　·　[版本记录 / Releases](https://github.com/NanGYD2333/WatchLog/releases)

**简体中文** · [繁體中文](docs/zh-TW.md) · [English](docs/en.md)

WatchLog 是一款《守望先锋》战绩记录和高光剪辑工具。显示记分板时读取消灭、助攻、死亡、伤害、治疗和减伤，支持按英雄和地图查看战绩，也可以只保存高光。

[2.9.2 实战回测与限制](docs/2.9.2.md) · 新增英文六人队记分板识别及英文胜利画面校验。

## 快速开始

1. 点击上方下载按钮，将 ZIP 完整解压到可写目录。无需 GitHub 账号或编译工具。
2. 双击 WatchLog29.exe，保留同目录的 lib 和 web24 文件夹。
3. 在右上角选择界面语言。软件会记住选择，游戏识别语言在设置中单独调整。
4. 检查录像开关、录制模式和保存目录。游戏中照常按 Tab 查看记分板。

需要 Windows 10/11 x64、.NET Framework 4.8、Microsoft Edge WebView2 运行时和对应的 Windows OCR 语言包。建议在 Windows 11 使用录音录像。界面语言不会扩展游戏识别范围。部分系统提示、游戏名称和已有数据会保留原文。当前测试主要覆盖简体中文游戏画面。

## 从源码构建

在项目根目录用 PowerShell 7 执行以下命令。

```powershell
./build29.ps1
```

编译输出为 WatchLog29.exe。录像与剪辑需要将发布包中的 lib/engine.exe 放入源码目录下的 lib 文件夹。它是 Gyan.dev 的 FFmpeg 9.1 essentials x64 构建，构建信息、源码链接和许可证见 lib/engine-README.txt 和 lib/engine-LICENSE.txt。

## 识别和隐私

游戏在前台时检测 Tab，注册系统通知失败时自动回退到定时检查。过快关闭记分板、遮挡和观战界面可能导致遗漏。详见[离线测试和限制](docs/测试.md)。

战绩、设置和录像保存在本机。分享录像前请检查音频和玩家信息。WatchLog 与暴雪娱乐无隶属关系。图片及第三方组件归原权利人所有。参考来源见[资料说明](docs/参考资料.txt)及 web24 内的许可文件。
