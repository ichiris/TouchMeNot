# TouchMeNot

Windows 应用锁工具。可指定多个 Windows 应用加入应用锁保护，支持解锁密码与 Windows Hello（指纹 / 人脸 / PIN）解锁。

- 项目地址：https://github.com/ichiris/TouchMeNot
- 开发者：ichiris
- 许可证：[GPL-3.0](LICENSE)

## 功能

- **多应用加锁**：从正在运行的应用、已安装应用列表中勾选，或手动选择任意 `.exe` 程序
- **双重解锁方式**：PBKDF2-SHA256 本地密码验证 + Windows Hello 原生生物识别 / PIN 验证（支持触发锁定时自动唤起）
- **手机解锁（可选）**：安装并配对 [HelloBridge](https://github.com/yytw21/HelloBridge) 后，可在手机上用指纹 / 人脸确认解锁；在设置中开启，未安装时不影响其他功能
- **自动重新锁定**：支持关闭应用后、离开后立即、离开 1 / 5 / 15 分钟以及系统锁屏时自动重新锁定
- **10 套配色方案**：`Light`（默认）、`Dark`、`Catppuccin Latte / Frappé / Macchiato / Mocha`、`Citrus Light / Dark`、`Tokyo Night`、`Rosé Pine`
- **4 种语言**：简体中文、繁體中文、English、日本語
- **后台常驻与自保护**：系统托盘运行、开机自启、打开或退出 TouchMeNot 时可要求身份验证

## 附带的集成

- [`integrations/edge-vault-ext`](integrations/edge-vault-ext)：用手机解锁的 Edge 私人收藏夹扩展，依赖 HelloBridge，不随 TouchMeNot 打包

## 打包分发（Portable 与 Setup）

执行一键打包脚本（需 .NET 8 SDK）：

```powershell
.\scripts\build-release.ps1
```

产物位于 `dist\` 目录：
- `TouchMeNot-1.0.0-win-x64-portable.zip`：解压即用版（附带 `portable.mode`，配置与数据保存在程序目录 `data\` 中）
- `TouchMeNot-1.0.0-win-x64-setup.exe`：图形化安装程序（可选安装路径、可选是否创建桌面快捷方式与开始菜单快捷方式，并支持通过系统“应用和功能”卸载）
