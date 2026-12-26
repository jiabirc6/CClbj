<p align="center">
  <img src="assets/icon.png" alt="CClbj Icon" width="96" />
</p>

<h1 align="center">CClbj</h1>

<p align="center">
  一款轻量、零依赖、<strong>iOS 26 Liquid Glass</strong> 风格的跨平台 Mini 老板键小工具（支持 Windows &amp; macOS）。
</p>

常驻系统托盘 / 菜单栏，一个热键即可一键秒藏 / 恢复个人应用，支持空闲自动锁定、密码验证与异常退出自动恢复。

<p align="center">
  <img src="assets/preview.png" alt="CClbj Windows 浅色预览" width="380" />
  &nbsp;&nbsp;
  <img src="assets/preview-dark.png" alt="CClbj Windows 深色预览" width="380" />
</p>

## 下载安装（Releases）

直接前往 [**Releases 最新版本**](https://github.com/jiabirc6/CClbj/releases/latest) 下载对应平台文件：

| 平台 | 下载文件 | 大小 | 说明 |
| :--- | :--- | :--- | :--- |
| **Windows 10/11** | `CClbj.exe` | ~222 KB | 单文件免安装，双击即用（内嵌多尺寸磨砂隐身眼图标） |
| **macOS 13+** | `CClbj-macOS.zip` | ~1.96 MB | 解压得 `CClbj.app`（原生 Swift + AppKit，免辅助功能权限，Beta） |

---

## 核心特性

- **真正隐身（含托盘/菜单栏隐身）**
  - **Windows**：使用 `SW_HIDE` 隐藏匹配窗口（任务栏与 `Alt+Tab` 同步消失），锁定期间自动隐藏右下角托盘图标并拦截界面打开，每 500ms 巡检防弹回，支持按 **进程名** 或 **窗口标题关键字** 增删。
  - **macOS**：使用 `NSRunningApplication.hide()` 一键隐藏整个应用（无需授予「辅助功能」权限），锁定期间自动隐藏菜单栏图标，每 0.4s 巡检防弹回。
- **锁定即静音 & 工作伪装切窗**
  - **锁定静音**：基于系统原生音频接口（Windows Core Audio / macOS CoreAudio），锁定自动静音、解锁自动恢复原状态（锁定前已静音则不强行开声，异常退出重启也能自动恢复）。
  - **工作伪装**：支持指定一个工作窗口/应用（如 VS Code、Excel），锁定隐藏摸鱼窗口后自动将其置顶激活，避免对着空桌面发呆露馅。
- **多种快捷触发 & 临时隐藏当前窗口**
  - **单热键双向切换**：未锁定时按热键 **一键秒藏**；已锁定时再按同一热键（通过密码验证后）**一键恢复**。
  - **鼠标/双击快触发（Windows）**：支持 **鼠标侧键 1 / 鼠标侧键 2 / 鼠标中键 / 双击 Ctrl / 双击 Alt** 秒触发（零全局钩子，不触发杀软告警）。
  - **临时隐藏当前窗口**：按下 `Alt + Shift + H`（macOS 为 `⌥ ⇧ H`）即可随手隐藏当前最前窗口，不污染长期规则，恢复或解锁时一并还原。
- **空闲自动锁定 & 密码保护 & 防丢窗口**
  - 检测系统键盘与鼠标无操作时长（1–120 分钟可调），托盘/菜单栏支持 **一键暂停自动锁定**（开会/看文档防误锁）。
  - 可选密码解锁：Windows 采用 **PBKDF2 随机加盐哈希（10 万轮，兼容旧版配置）**，macOS 采用 **随机盐 SHA-256 多轮哈希**（绝不明文保存），连错 5 次冷却 5 秒。
  - 退出程序时自动恢复全部隐藏窗口；异常退出后下次启动自动根据 `hidden_state.json` 救回残留窗口。
  - 支持 **开机自动启动**（Windows 注册表 / macOS `SMAppService.mainApp`）。
- **Liquid Glass 浅色 & 深色双主题**
  - 支持 **`◐ 自动`（跟随系统）/ `☀ 浅色` / `☾ 深色`** 一键实时切换。
  - Windows 版视觉语言参考开源项目 [0kzh/glisse](https://github.com/0kzh/glisse)（`--lg-*` 浅色/深色 token），Win11 原生硬件圆角、磨砂卡片、胶囊按钮、动态 iOS 开关与 4px 超细半透明滚动条。
  - macOS 版采用原生 `NSVisualEffectView`（`.hudWindow` 磨砂玻璃）、`NSAppearance` 深浅色切换与 SF Symbols 菜单栏图标。

---

## Windows 使用说明

1. 下载 `CClbj.exe`，放到任意固定文件夹（如 `D:\Tools\CClbj\`）后双击运行。
2. 点击 **`+ 运行窗口`** 勾选要隐藏的程序（或使用 **`+ EXE`** / **`+ 标题`**）。
3. 选择 **热键**（建议避开 `Ctrl+Z` 等系统常用键，推荐 `Alt+B` / `Ctrl+Shift+H`），按需开启空闲自动锁、密码解锁、开机自启，点击 **保存**。
4. 关闭窗口（红色圆点）仅收起到右下角托盘继续运行；彻底退出请右键托盘 → **退出并恢复窗口**。

### Windows 自己编译

Windows 10 / 11 自带 `csc.exe`，无需安装 Visual Studio：

```bat
build.bat
```

命令行参数：`CClbj.exe --settings` 可在启动时直接打开设置面板。

---

## macOS 使用说明（Beta）

> ⚠️ **说明**：macOS 版本已由 GitHub Actions `macos-latest` 实机 `swiftc` 编译打包验证，但作者手头暂无 Mac 真机做交互测试。如遇问题欢迎提 Issue 或 PR！

### 1. 安装步骤

1. 在 [Releases](https://github.com/jiabirc6/CClbj/releases/latest) 下载 **`CClbj-macOS.zip`** 并解压。
2. 将解压出来的 **`CClbj.app`** 拖入「**应用程序**」（`/Applications`）文件夹。
3. **首次打开解除 Gatekeeper 拦截**（由于个人开源项目未购买 Apple 开发者签名证书，macOS 会提示「来自身份不明开发者」或「已损坏」），任选一种方式放行：
   - **方式 A（推荐，一行命令）**：打开「终端」，执行：
     ```bash
     xattr -cr /Applications/CClbj.app
     ```
     然后再正常双击打开即可。
   - **方式 B（右键打开）**：在「应用程序」中**按住 `Control` 键点击 `CClbj.app`** → 选择 **打开** → 在弹窗里再次点 **打开**。
   - **方式 C（系统设置）**：若系统提示阻止，打开「系统设置 → 隐私与安全性」，拉到底部点击 **仍要打开**。

### 2. 日常操作

- **入口位置**：启动后不会占用底部 Dock，请看**屏幕右上角菜单栏**的眼睛图标（`eye.slash`）。
- **添加应用**：点击菜单栏图标 → **设置...** → **`+ 添加运行中的应用`**，勾选要隐藏的 App 后点 **保存**。
- **一键隐藏 / 恢复**：
  - 按设置的全局热键（默认 **`⌥ B`**，即 `Option + B`）即可一键隐藏 / 恢复。
  - 若开启了密码解锁，恢复或打开设置时会弹出低调的「验证」密码框。
  - **无需授予「辅助功能」权限**（底层使用系统原生 `NSRunningApplication.hide()` 隐藏整个应用）。
- **暂停 / 退出 / 救回**：
  - 菜单栏可随时勾选 **暂停自动锁定** 或点击 **恢复所有隐藏应用**。
  - 彻底退出请点 **退出并恢复应用**（会自动把所有隐藏的应用全部显示出来）。
- **开机自启**：在设置面板开启「开机自启」（要求 macOS 13+，且建议先把 `CClbj.app` 放在 `/Applications` 下）。

### 3. macOS 自己编译

需要安装 Xcode 命令行工具（`xcode-select --install`）：

```bash
cd macos
chmod +x build.sh
./build.sh
open CClbj.app
```

> 详见 [`macos/README.md`](macos/README.md)。macOS 版配置保存在 `~/Library/Application Support/CClbj/`，目前按 **整个应用（Bundle ID）** 隐藏（暂不含单窗口标题关键字匹配）。

### 4. macOS 卸载方式

1. 点击菜单栏图标 → **退出并恢复应用**（先取消开机自启）。
2. 将 `/Applications/CClbj.app` 移到废纸篓，并按需删除配置目录：
   ```bash
   rm -rf ~/Library/Application\ Support/CClbj
   ```

---

## 配置文件说明

- **Windows**：同目录下的 `config.json` 与 `hidden_state.json`
- **macOS**：`~/Library/Application Support/CClbj/config.json` 与 `hidden_state.json`

*(均已在 `.gitignore` 中排除，请勿提交个人配置文件到公开仓库。)*

## 安全与边界说明

- 本工具面向日常防窥与快速隐藏窗口，**不会**隐藏进程，也不会阻止任务管理器 / 活动监视器查看。
- **关于 & 一键检查/热更新**
  - 主界面左下角 **`v1.3.0`** 按钮或托盘/菜单栏 **「关于 / 检查更新...」** 可查看版本与项目地址。
  - **Windows** 支持手动检查 GitHub Releases 并一键原地热更新（自动恢复窗口、替换 EXE、重启并保留 `config.json`）；**macOS** 支持检查版本并跳转下载页。
- **默认零联网**：仅在手动点击「检查更新」时请求 `api.github.com`，所有配置与密码哈希均仅保存在本地。

## 致谢

- Windows 版界面风格与配色变量参考自 [0kzh/glisse](https://github.com/0kzh/glisse)（MIT License）。
- 感谢 [LINUX DO](https://linux.do/) 社区提供的开放交流与开源分享环境，本项目认可并遵循开源精神，欢迎各位佬友交流与 PR。

## License

[MIT](LICENSE)
