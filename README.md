<p align="center">
  <img src="assets/icon.png" alt="CClbj Icon" width="96" />
</p>

<h1 align="center">CClbj</h1>

<p align="center">
  一款轻量、零依赖、<strong>iOS 26 Liquid Glass</strong> 风格的 Windows Mini 老板键小工具。
</p>

单个可执行文件（内嵌磨砂隐身眼多尺寸图标），基于 Windows 自带 `.NET Framework` + `GDI+` 手绘液态玻璃界面，常驻系统托盘，一个热键即可一键秒藏 / 恢复个人应用（任务栏与 `Alt+Tab` 同步消失），支持空闲自动锁定与密码验证。

<p align="center">
  <img src="assets/preview.png" alt="CClbj 预览" width="416" />
</p>

## 核心特性

- **真正隐身（任务栏 + `Alt+Tab` 全消失）**
  - 使用 `SW_HIDE` 隐藏匹配窗口，锁定期间每 250ms 自动巡检，防止消息弹窗重新弹出。
  - 支持按 **整个程序（进程名）** 或 **窗口标题关键字**（如仅隐藏浏览器中含「B站」「知乎」的窗口）灵活增删。
- **单热键双向切换**
  - 自定义双键组合（支持 `Ctrl` / `Alt` / `Shift` / `Ctrl+Alt` / `Ctrl+Shift` / `Alt+Shift` + `A–Z` / `0–9` / `F1–F12`）。
  - 未锁定时按热键 **一键秒藏**；已锁定时再按同一热键（通过密码验证后）**一键恢复**。右上角胶囊实时提示热键是否冲突。
- **空闲自动锁定**
  - 通过 Win32 `GetLastInputInfo()` 检测系统键盘与鼠标无操作时长（1–120 分钟可调）。
  - 托盘菜单支持 **一键暂停自动锁定**（开会 / 看文档时防误锁）。
- **密码保护 & 防丢窗口**
  - 可选密码解锁，采用 **PBKDF2 随机加盐哈希** 存储（绝不明文保存），解锁弹窗低调仅显示「验证」，连续输错 5 次冷却 5 秒。
  - 退出程序时自动恢复全部隐藏窗口；每次隐藏会记录 `hidden_state.json`，若遇崩溃或强制结束，下次启动自动校验 PID 并救回残留窗口。
  - 支持 **开机自动启动** 与单实例防双开保护。
- **Apple iOS 26 液态玻璃界面**
  - 视觉语言参考开源项目 [0kzh/glisse](https://github.com/0kzh/glisse)（`--lg-*` 浅色系 token），原生手绘圆角磨砂卡片、高光描边、胶囊按钮、动态 iOS 开关、步进器及 4px 超细半透明滚动条。
  - 窗口采用 **Windows 11 原生硬件抗锯齿圆角**（无缺口、无灰框），搭配柔和阴影。

## 快速使用

### 方式一：直接下载运行（推荐）
前往本仓库 [Releases](https://github.com/jiabirc6/CClbj/releases) 下载最新 `CClbj.exe`，双击即可运行（无需安装任何运行库）。

### 方式二：自己用一行命令编译
Windows 10 / 11 系统自带 `csc.exe`，无需安装 Visual Studio 或 Node.js：

```bat
build.bat
```

或者手动执行：

```bat
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe /optimize+ /codepage:65001 /win32icon:CClbj.ico /reference:System.dll,System.Drawing.dll,System.Windows.Forms.dll,System.Runtime.Serialization.dll,System.Xml.dll /out:CClbj.exe CClbj.cs
```

## 操作说明

| 操作 | 说明 |
| :--- | :--- |
| **`+ 运行窗口`** | 直接勾选当前已打开的窗口，可选「按整个程序」或「按窗口标题」添加 |
| **`+ EXE` / `+ 标题`** | 手动选择 `.exe` 或输入窗口标题关键字 |
| **删除规则** | 悬停/选中条目点击右侧 `×`，或点击下方「删除」胶囊按钮 |
| **热键（老板键）** | 同一热键负责锁定与解锁；建议避开系统常用键（如 `Ctrl+Z` 会占用撤销，推荐 `Alt+B` / `Ctrl+Shift+H`） |
| **关闭窗口（红色圆点）** | 仅收起到右下角托盘继续运行；彻底退出请右键托盘 →「退出并恢复窗口」 |
| **`CClbj.exe --settings`** | 命令行参数：启动时直接打开主设置面板 |

## macOS 版本（Beta）

仓库同时提供了原生 **Swift + AppKit** 菜单栏版本（位于 [`macos/`](macos/README.md)），采用 macOS 原生 `NSVisualEffectView` 磨砂玻璃与 Carbon 全局热键，**零第三方依赖、无需辅助功能权限**即可隐藏指定应用。

- 由 GitHub Actions [`Build macOS App`](https://github.com/jiabirc6/CClbj/actions/workflows/macos.yml) 在 `macos-latest` 上自动编译打包为 `CClbj-macOS.zip`（`CClbj.app`）。
- 作者手头暂无 Mac 真机实测，欢迎 Mac 用户体验后提 Issue / PR！

## 配置文件说明

首次保存后会在程序同目录生成：
- `config.json`：规则列表、热键、空闲时间、开机自启与加盐密码哈希（已加入 `.gitignore`，请勿提交到公开仓库）
- `hidden_state.json`：仅在窗口隐藏期间存在，用于异常退出后的自动恢复

## 安全与边界说明

- 本工具面向日常防窥与快速隐藏窗口（任务栏与 `Alt+Tab` 不可见），**不会**隐藏进程，也不会阻止任务管理器查看。
- 无联网行为，所有配置与密码哈希均仅保存在本地。

## 致谢

- 界面风格与配色变量参考自 [0kzh/glisse](https://github.com/0kzh/glisse)（MIT License）。

## License

[MIT](LICENSE)
