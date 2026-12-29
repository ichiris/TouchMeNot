# Edge 私人收藏夹扩展

把私人收藏放在 Edge 侧边栏里，用手机指纹或人脸解锁。解锁一次可用多久可以自己设置，Windows 锁屏或关闭浏览器后立即锁定。

- 来源：[HelloBridge](https://github.com/yytw21/HelloBridge) 的 `edge-vault-ext`，以 [MIT](LICENSE) 许可证提供
- **必须先安装 HelloBridge**（电脑服务和手机 App），且版本要支持私人收藏夹。书签由 HelloBridge 服务加密保存，扩展本身不保存书签
- 扩展与 TouchMeNot 主程序互不依赖，构建和打包 TouchMeNot 时不包含这个目录

## 安装

1. 在 HelloBridge 的「应用锁与私人收藏夹」里点「安装 Edge 扩展」，登记扩展与服务的通信
2. 在 `edge://extensions` 打开「开发人员模式」，点「加载解压缩的扩展」，选择本目录

`manifest.json` 里的 `key` 用来固定扩展 ID，HelloBridge 只接受这个 ID，请不要删改。
