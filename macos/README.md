# CClbj for macOS (Beta)

原生 Swift + AppKit 菜单栏版本，使用 macOS 原生 `NSVisualEffectView`（`.hudWindow` 磨砂玻璃）与 Carbon 全局热键实现，**零第三方依赖、无需授予辅助功能权限即可一键隐藏指定应用**。

> ⚠️ **说明**：此 macOS 版本已由 GitHub Actions `macos-latest` 自动完成 `swiftc` 编译与打包验证，但作者手头暂无 Mac 真机进行交互测试。如遇任何问题欢迎提交 Issue 或 PR！

## 安装与首次打开

1. 前往 [**Releases**](https://github.com/jiabirc6/CClbj/releases/latest) 下载 **`CClbj-macOS.zip`** 并解压。
2. 将 **`CClbj.app`** 拖入「**应用程序**」（`/Applications`）文件夹。
3. 由于个人开源项目未购买 Apple 开发者签名证书，首次打开若被 Gatekeeper 拦截，任选其一放行：
   - **终端放行（推荐）**：
     ```bash
     xattr -cr /Applications/CClbj.app
     ```
     然后正常双击打开即可。
   - **右键打开**：在「应用程序」中按住 `Control` 键点击 `CClbj.app` → **打开** → 确认。
   - **系统设置**：打开「系统设置 → 隐私与安全性」→ 拉到底部点击 **仍要打开**。

## 使用说明

- **菜单栏常驻**：启动后不占底部 Dock，在**屏幕右上角菜单栏**可以看到眼睛图标（`eye.slash`）。
- **添加/删除应用**：点菜单栏图标 → **设置...** → **`+ 添加运行中的应用`** 勾选后点 **保存**。
- **一键锁定 / 恢复**：默认热键 **`⌥ B`**（`Option + B`），支持自定义 `Option` / `Control` / `Command` / `Shift` + `A–Z / 0–9 / F1–F12`；锁定后每 `0.4s` 自动巡检防弹回。
- **空闲自动锁定**：通过 `CGEventSource.secondsSinceLastEventType` 检测键盘与鼠标空闲时间（1–120 分钟），可在菜单栏一键勾选 **暂停自动锁定**。
- **密码验证**：随机盐 SHA-256 多轮哈希保存（不存明文），连错 5 次冷却 5 秒。
- **防丢窗口**：退出时自动恢复全部隐藏应用；异常退出后下次启动自动根据 `hidden_state.json` 救回。
- **开机自启**：在设置面板开启即可（macOS 13+，依赖 `SMAppService.mainApp`，建议把 App 放在 `/Applications` 目录）。

## 本地编译

需要安装 Xcode 命令行工具（`xcode-select --install`）：

```bash
cd macos
chmod +x build.sh
./build.sh
open CClbj.app
```

## 卸载

1. 在设置中关闭「开机自启」，再从菜单栏点击 **退出并恢复应用**。
2. 删除 `/Applications/CClbj.app` 及配置目录：
   ```bash
   rm -rf ~/Library/Application\ Support/CClbj
   ```

## 与 Windows 版的差异

- macOS 版目前按 **整个应用（Bundle ID）** 隐藏，无需辅助功能权限；暂未加入单窗口标题关键字匹配（macOS 隐藏单个窗口需 `AXUIElement` 辅助功能权限）。
- 配置文件保存于 `~/Library/Application Support/CClbj/config.json`。
