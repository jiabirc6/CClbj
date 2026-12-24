# CClbj for macOS (Experimental / Beta)

原生 Swift + AppKit 菜单栏版本，使用 macOS 原生 `NSVisualEffectView`（`.hudWindow` 磨砂玻璃）与 Carbon 全局热键实现，**零第三方依赖、无需授予辅助功能权限即可一键隐藏指定应用**。

> ⚠️ **说明**：此 macOS 版本由 GitHub Actions `macos-latest` 自动完成编译与打包验证，但作者手头暂无 Mac 真机进行交互测试。如遇任何问题欢迎提交 Issue 或 PR！

## 功能

- 菜单栏常驻（`LSUIElement`，不占 Dock）
- 从当前运行应用中勾选要隐藏的 App（底层调用 `NSRunningApplication.hide()`，隐藏后自动每 0.4s 巡检防弹回）
- 单热键双向切换（锁定 / 恢复），支持 `Option` / `Control` / `Command` / `Shift` 组合
- 空闲自动锁定（`CGEventSource.secondsSinceLastEventType` 检测键盘与鼠标无操作时长）
- 可选密码验证（随机盐 SHA-256 多轮哈希保存，连错 5 次冷却 5 秒）
- 退出自动恢复 + `hidden_state.json` 异常退出恢复
- 支持 macOS 13+ 开机自启（`SMAppService.mainApp`）

## 使用方式

### 方式一：从 GitHub Actions / Releases 下载
将 `CClbj.app` 拖入「应用程序」文件夹后打开。

> 首次打开若提示「来自身份不明开发者」（因为未购买苹果开发者签名证书），请右键 `CClbj.app` → **打开** → 确认；或在终端执行：
> ```bash
> xattr -cr /Applications/CClbj.app
> ```

### 方式二：本地一行命令编译

需要安装 Xcode 命令行工具（`xcode-select --install`）：

```bash
cd macos
chmod +x build.sh
./build.sh
open CClbj.app
```

## 与 Windows 版的差异

- macOS 版目前按 **整个应用（Bundle ID）** 隐藏，无需辅助功能权限；暂未加入单窗口标题关键字匹配（macOS 隐藏单个窗口需 `AXUIElement` 辅助功能权限）。
- 配置文件保存于 `~/Library/Application Support/CClbj/config.json`。
