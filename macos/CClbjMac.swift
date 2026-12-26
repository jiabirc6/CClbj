import Cocoa
import Carbon
import CoreAudio
import CryptoKit
import ServiceManagement
import Security

// MARK: - App Info & Update Checker

enum AppInfo {
    static let name = "CClbj"
    static let version = "1.3.0"
    static let repoURL = URL(string: "https://github.com/jiabirc6/CClbj")!
    static let releasesURL = URL(string: "https://github.com/jiabirc6/CClbj/releases/latest")!
    static let latestAPIURL = URL(string: "https://api.github.com/repos/jiabirc6/CClbj/releases/latest")!
}

struct GitHubReleaseInfo: Decodable {
    let tag_name: String
    let html_url: String?
}

struct UpdateError: Error {
    let message: String
}

enum UpdateChecker {
    static func normalize(_ tag: String) -> String {
        var s = tag.trimmingCharacters(in: .whitespacesAndNewlines)
        if s.lowercased().hasPrefix("v") { s.removeFirst() }
        if let dash = s.firstIndex(of: "-") { s = String(s[..<dash]) }
        return s.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    static func isNewer(remote: String, local: String) -> Bool {
        let rp = normalize(remote).split(separator: ".").map { Int($0) ?? 0 }
        let lp = normalize(local).split(separator: ".").map { Int($0) ?? 0 }
        let count = max(rp.count, lp.count)
        for i in 0..<count {
            let r = i < rp.count ? rp[i] : 0
            let l = i < lp.count ? lp[i] : 0
            if r != l { return r > l }
        }
        return false
    }

    static func checkLatest(completion: @escaping (Result<(String, URL, Bool), UpdateError>) -> Void) {
        var req = URLRequest(url: AppInfo.latestAPIURL)
        req.timeoutInterval = 10
        req.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        req.setValue("\(AppInfo.name)/\(AppInfo.version)", forHTTPHeaderField: "User-Agent")

        URLSession.shared.dataTask(with: req) { data, resp, err in
            if err != nil {
                DispatchQueue.main.async { completion(.failure(UpdateError(message: "网络连接失败，请检查网络或代理"))) }
                return
            }
            if let http = resp as? HTTPURLResponse, http.statusCode == 403 {
                DispatchQueue.main.async { completion(.failure(UpdateError(message: "GitHub 接口限流，请稍后再试"))) }
                return
            }
            guard let data = data,
                  let info = try? JSONDecoder().decode(GitHubReleaseInfo.self, from: data),
                  !info.tag_name.isEmpty else {
                DispatchQueue.main.async { completion(.failure(UpdateError(message: "无法解析版本信息"))) }
                return
            }
            let latest = normalize(info.tag_name)
            let url = info.html_url.flatMap(URL.init(string:)) ?? AppInfo.releasesURL
            let hasUpdate = isNewer(remote: latest, local: AppInfo.version)
            DispatchQueue.main.async { completion(.success((latest, url, hasUpdate))) }
        }.resume()
    }
}

// MARK: - Models

struct RuleItem: Codable, Equatable {
    var bundleId: String
    var appName: String
}

struct AppConfig: Codable {
    var rules: [RuleItem] = []
    /// Carbon modifier mask: cmdKey, controlKey, optionKey, shiftKey
    var hotkeyModifiers: UInt32 = UInt32(optionKey)
    /// Carbon virtual key code (default kVK_ANSI_B = 11)
    var hotkeyKeyCode: UInt32 = UInt32(kVK_ANSI_B)
    var autoLockEnabled: Bool = true
    var autoLockMinutes: Int = 3
    var requirePassword: Bool = false
    var passwordSalt: String = ""
    var passwordHash: String = ""
    var startAtLogin: Bool = false
    var muteOnLock: Bool = false
    var decoyBundleId: String = ""
    var decoyAppName: String = ""
    var tempHideEnabled: Bool = true
    var themeMode: String = "system"

    var hasPassword: Bool {
        !passwordSalt.isEmpty && !passwordHash.isEmpty
    }

    init() {}

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        rules = try c.decodeIfPresent([RuleItem].self, forKey: .rules) ?? []
        hotkeyModifiers = try c.decodeIfPresent(UInt32.self, forKey: .hotkeyModifiers) ?? UInt32(optionKey)
        hotkeyKeyCode = try c.decodeIfPresent(UInt32.self, forKey: .hotkeyKeyCode) ?? UInt32(kVK_ANSI_B)
        autoLockEnabled = try c.decodeIfPresent(Bool.self, forKey: .autoLockEnabled) ?? true
        autoLockMinutes = try c.decodeIfPresent(Int.self, forKey: .autoLockMinutes) ?? 3
        requirePassword = try c.decodeIfPresent(Bool.self, forKey: .requirePassword) ?? false
        passwordSalt = try c.decodeIfPresent(String.self, forKey: .passwordSalt) ?? ""
        passwordHash = try c.decodeIfPresent(String.self, forKey: .passwordHash) ?? ""
        startAtLogin = try c.decodeIfPresent(Bool.self, forKey: .startAtLogin) ?? false
        muteOnLock = try c.decodeIfPresent(Bool.self, forKey: .muteOnLock) ?? false
        decoyBundleId = try c.decodeIfPresent(String.self, forKey: .decoyBundleId) ?? ""
        decoyAppName = try c.decodeIfPresent(String.self, forKey: .decoyAppName) ?? ""
        tempHideEnabled = try c.decodeIfPresent(Bool.self, forKey: .tempHideEnabled) ?? true
        themeMode = try c.decodeIfPresent(String.self, forKey: .themeMode) ?? "system"
    }
}

// MARK: - System Audio Mute (Native CoreAudio)

enum AudioMuteHelper {
    private static func defaultOutputDevice() -> AudioDeviceID? {
        var deviceId = AudioDeviceID(0)
        var size = UInt32(MemoryLayout<AudioDeviceID>.size)
        var addr = AudioObjectPropertyAddress(
            mSelector: kAudioHardwarePropertyDefaultOutputDevice,
            mScope: kAudioObjectPropertyScopeGlobal,
            mElement: kAudioObjectPropertyElementMain
        )
        let status = AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &addr, 0, nil, &size, &deviceId)
        return status == noErr && deviceId != 0 ? deviceId : nil
    }

    static func isMuted() -> Bool? {
        guard let dev = defaultOutputDevice() else { return nil }
        var muted: UInt32 = 0
        var size = UInt32(MemoryLayout<UInt32>.size)
        var addr = AudioObjectPropertyAddress(
            mSelector: kAudioDevicePropertyMute,
            mScope: kAudioDevicePropertyScopeOutput,
            mElement: kAudioObjectPropertyElementMain
        )
        guard AudioObjectHasProperty(dev, &addr) else { return nil }
        let status = AudioObjectGetPropertyData(dev, &addr, 0, nil, &size, &muted)
        return status == noErr ? (muted != 0) : nil
    }

    @discardableResult
    static func setMuted(_ mute: Bool) -> Bool {
        guard let dev = defaultOutputDevice() else { return false }
        var val: UInt32 = mute ? 1 : 0
        let size = UInt32(MemoryLayout<UInt32>.size)
        var addr = AudioObjectPropertyAddress(
            mSelector: kAudioDevicePropertyMute,
            mScope: kAudioDevicePropertyScopeOutput,
            mElement: kAudioObjectPropertyElementMain
        )
        guard AudioObjectHasProperty(dev, &addr) else { return false }
        return AudioObjectSetPropertyData(dev, &addr, 0, nil, size, &val) == noErr
    }
}

struct HiddenEntry: Codable {
    var bundleId: String
    var pid: Int32
    var appName: String
    var hiddenAt: String
}

// MARK: - Crypto (Salted SHA-256)

enum PasswordCrypto {
    static func hash(password: String) -> (salt: String, hash: String) {
        var saltBytes = [UInt8](repeating: 0, count: 16)
        let status = SecRandomCopyBytes(kSecRandomDefault, saltBytes.count, &saltBytes)
        if status != errSecSuccess {
            var rng = SystemRandomNumberGenerator()
            for i in 0..<saltBytes.count {
                saltBytes[i] = UInt8.random(in: 0...255, using: &rng)
            }
        }
        let saltData = Data(saltBytes)
        let digest = derive(password: password, salt: saltData)
        return (saltData.base64EncodedString(), digest)
    }

    static func verify(password: String, saltBase64: String, hashBase64: String) -> Bool {
        guard let saltData = Data(base64Encoded: saltBase64), !hashBase64.isEmpty else {
            return false
        }
        let candidate = derive(password: password, salt: saltData)
        return constantTimeEqual(candidate, hashBase64)
    }

    private static func derive(password: String, salt: Data) -> String {
        var input = Data()
        input.append(salt)
        input.append(Data(password.utf8))
        var hash = Data(SHA256.hash(data: input))
        // 5,000 iterated rounds to slow offline guessing without external dependencies
        for _ in 0..<5000 {
            var next = Data()
            next.append(hash)
            next.append(salt)
            hash = Data(SHA256.hash(data: next))
        }
        return hash.base64EncodedString()
    }

    private static func constantTimeEqual(_ a: String, _ b: String) -> Bool {
        let ab = Array(a.utf8)
        let bb = Array(b.utf8)
        if ab.count != bb.count { return false }
        var diff: UInt8 = 0
        for i in 0..<ab.count {
            diff |= ab[i] ^ bb[i]
        }
        return diff == 0
    }
}

// MARK: - Storage

enum Storage {
    static var baseDir: URL {
        let fm = FileManager.default
        let appSupport = fm.urls(for: .applicationSupportDirectory, in: .userDomainMask).first!
        let dir = appSupport.appendingPathComponent("CClbj", isDirectory: true)
        if !fm.fileExists(atPath: dir.path) {
            try? fm.createDirectory(at: dir, withIntermediateDirectories: true)
        }
        return dir
    }

    static var configURL: URL { baseDir.appendingPathComponent("config.json") }
    static var hiddenURL: URL { baseDir.appendingPathComponent("hidden_state.json") }

    static func loadConfig() -> AppConfig {
        guard let data = try? Data(contentsOf: configURL),
              let cfg = try? JSONDecoder().decode(AppConfig.self, from: data) else {
            return AppConfig()
        }
        return cfg
    }

    static func saveConfig(_ cfg: AppConfig) {
        let enc = JSONEncoder()
        enc.outputFormatting = [.prettyPrinted, .sortedKeys]
        if let data = try? enc.encode(cfg) {
            try? data.write(to: configURL, options: .atomic)
        }
    }

    static func loadHidden() -> [HiddenEntry] {
        guard let data = try? Data(contentsOf: hiddenURL),
              let list = try? JSONDecoder().decode([HiddenEntry].self, from: data) else {
            return []
        }
        return list
    }

    static func saveHidden(_ list: [HiddenEntry]) {
        if list.isEmpty {
            try? FileManager.default.removeItem(at: hiddenURL)
            return
        }
        if let data = try? JSONEncoder().encode(list) {
            try? data.write(to: hiddenURL, options: .atomic)
        }
    }
}

// MARK: - Hotkey Catalog & Carbon Registration

struct KeyOption {
    let label: String
    let code: UInt32
}

struct ModOption {
    let label: String
    let mask: UInt32
}

enum HotkeyCatalog {
    static let modifiers: [ModOption] = [
        ModOption(label: "Option (⌥)", mask: UInt32(optionKey)),
        ModOption(label: "Control (⌃)", mask: UInt32(controlKey)),
        ModOption(label: "Command (⌘)", mask: UInt32(cmdKey)),
        ModOption(label: "Shift (⇧)", mask: UInt32(shiftKey)),
        ModOption(label: "Ctrl + Opt", mask: UInt32(controlKey | optionKey)),
        ModOption(label: "Ctrl + Shift", mask: UInt32(controlKey | shiftKey)),
        ModOption(label: "Opt + Shift", mask: UInt32(optionKey | shiftKey)),
        ModOption(label: "Cmd + Shift", mask: UInt32(cmdKey | shiftKey))
    ]

    static let keys: [KeyOption] = [
        KeyOption(label: "A", code: UInt32(kVK_ANSI_A)),
        KeyOption(label: "B", code: UInt32(kVK_ANSI_B)),
        KeyOption(label: "C", code: UInt32(kVK_ANSI_C)),
        KeyOption(label: "D", code: UInt32(kVK_ANSI_D)),
        KeyOption(label: "E", code: UInt32(kVK_ANSI_E)),
        KeyOption(label: "F", code: UInt32(kVK_ANSI_F)),
        KeyOption(label: "G", code: UInt32(kVK_ANSI_G)),
        KeyOption(label: "H", code: UInt32(kVK_ANSI_H)),
        KeyOption(label: "I", code: UInt32(kVK_ANSI_I)),
        KeyOption(label: "J", code: UInt32(kVK_ANSI_J)),
        KeyOption(label: "K", code: UInt32(kVK_ANSI_K)),
        KeyOption(label: "L", code: UInt32(kVK_ANSI_L)),
        KeyOption(label: "M", code: UInt32(kVK_ANSI_M)),
        KeyOption(label: "N", code: UInt32(kVK_ANSI_N)),
        KeyOption(label: "O", code: UInt32(kVK_ANSI_O)),
        KeyOption(label: "P", code: UInt32(kVK_ANSI_P)),
        KeyOption(label: "Q", code: UInt32(kVK_ANSI_Q)),
        KeyOption(label: "R", code: UInt32(kVK_ANSI_R)),
        KeyOption(label: "S", code: UInt32(kVK_ANSI_S)),
        KeyOption(label: "T", code: UInt32(kVK_ANSI_T)),
        KeyOption(label: "U", code: UInt32(kVK_ANSI_U)),
        KeyOption(label: "V", code: UInt32(kVK_ANSI_V)),
        KeyOption(label: "W", code: UInt32(kVK_ANSI_W)),
        KeyOption(label: "X", code: UInt32(kVK_ANSI_X)),
        KeyOption(label: "Y", code: UInt32(kVK_ANSI_Y)),
        KeyOption(label: "Z", code: UInt32(kVK_ANSI_Z)),
        KeyOption(label: "0", code: UInt32(kVK_ANSI_0)),
        KeyOption(label: "1", code: UInt32(kVK_ANSI_1)),
        KeyOption(label: "2", code: UInt32(kVK_ANSI_2)),
        KeyOption(label: "3", code: UInt32(kVK_ANSI_3)),
        KeyOption(label: "4", code: UInt32(kVK_ANSI_4)),
        KeyOption(label: "5", code: UInt32(kVK_ANSI_5)),
        KeyOption(label: "6", code: UInt32(kVK_ANSI_6)),
        KeyOption(label: "7", code: UInt32(kVK_ANSI_7)),
        KeyOption(label: "8", code: UInt32(kVK_ANSI_8)),
        KeyOption(label: "9", code: UInt32(kVK_ANSI_9)),
        KeyOption(label: "F1", code: UInt32(kVK_F1)),
        KeyOption(label: "F2", code: UInt32(kVK_F2)),
        KeyOption(label: "F3", code: UInt32(kVK_F3)),
        KeyOption(label: "F4", code: UInt32(kVK_F4)),
        KeyOption(label: "F5", code: UInt32(kVK_F5)),
        KeyOption(label: "F6", code: UInt32(kVK_F6)),
        KeyOption(label: "F7", code: UInt32(kVK_F7)),
        KeyOption(label: "F8", code: UInt32(kVK_F8)),
        KeyOption(label: "F9", code: UInt32(kVK_F9)),
        KeyOption(label: "F10", code: UInt32(kVK_F10)),
        KeyOption(label: "F11", code: UInt32(kVK_F11)),
        KeyOption(label: "F12", code: UInt32(kVK_F12))
    ]

    static func format(mods: UInt32, keyCode: UInt32) -> String {
        var parts: [String] = []
        if (mods & UInt32(controlKey)) != 0 { parts.append("⌃") }
        if (mods & UInt32(optionKey)) != 0 { parts.append("⌥") }
        if (mods & UInt32(shiftKey)) != 0 { parts.append("⇧") }
        if (mods & UInt32(cmdKey)) != 0 { parts.append("⌘") }
        let keyLabel = keys.first(where: { $0.code == keyCode })?.label ?? "?"
        parts.append(keyLabel)
        return parts.joined(separator: " ")
    }
}

final class GlobalHotKeyManager {
    private var hotKeyRef: EventHotKeyRef?
    private var tempHideHotKeyRef: EventHotKeyRef?
    private var eventHandlerRef: EventHandlerRef?
    var onHotKey: ((UInt32) -> Void)?

    private static weak var sharedInstance: GlobalHotKeyManager?

    init() {
        GlobalHotKeyManager.sharedInstance = self
        var eventType = EventTypeSpec(
            eventClass: OSType(kEventClassKeyboard),
            eventKind: UInt32(kEventHotKeyPressed)
        )
        let callback: EventHandlerUPP = { _, event, _ in
            var hkID = EventHotKeyID()
            if let ev = event {
                GetEventParameter(
                    ev,
                    EventParamName(kEventParamDirectObject),
                    EventParamType(typeEventHotKeyID),
                    nil,
                    MemoryLayout<EventHotKeyID>.size,
                    nil,
                    &hkID
                )
            }
            let pressedId = hkID.id
            DispatchQueue.main.async {
                GlobalHotKeyManager.sharedInstance?.onHotKey?(pressedId)
            }
            return noErr
        }
        InstallEventHandler(GetEventDispatcherTarget(), callback, 1, &eventType, nil, &eventHandlerRef)
    }

    @discardableResult
    func register(modifiers: UInt32, keyCode: UInt32, tempHideEnabled: Bool) -> Bool {
        unregister()
        let hotKeyID = EventHotKeyID(signature: OSType(0x43434C42), id: 1) // 'CCLB'
        let status = RegisterEventHotKey(
            keyCode,
            modifiers,
            hotKeyID,
            GetEventDispatcherTarget(),
            0,
            &hotKeyRef
        )
        if tempHideEnabled {
            let tempID = EventHotKeyID(signature: OSType(0x43434C42), id: 2)
            RegisterEventHotKey(
                UInt32(kVK_ANSI_H),
                UInt32(optionKey | shiftKey),
                tempID,
                GetEventDispatcherTarget(),
                0,
                &tempHideHotKeyRef
            )
        }
        return status == noErr
    }

    func unregister() {
        if let ref = hotKeyRef {
            UnregisterEventHotKey(ref)
            hotKeyRef = nil
        }
        if let ref = tempHideHotKeyRef {
            UnregisterEventHotKey(ref)
            tempHideHotKeyRef = nil
        }
    }

    deinit {
        unregister()
        if let h = eventHandlerRef {
            RemoveEventHandler(h)
        }
    }
}

// MARK: - App Hiding Manager (No Accessibility Permission Needed)

enum AppHider {
    static let selfBundleId = Bundle.main.bundleIdentifier ?? "com.jiabirc6.CClbj"

    static func runningRegularApps() -> [NSRunningApplication] {
        return NSWorkspace.shared.runningApplications
            .filter { app in
                app.activationPolicy == .regular &&
                app.bundleIdentifier != selfBundleId &&
                app.bundleIdentifier != "com.apple.finder" &&
                (app.localizedName?.isEmpty == false)
            }
            .sorted { ($0.localizedName ?? "").localizedCaseInsensitiveCompare($1.localizedName ?? "") == .orderedAscending }
    }

    @discardableResult
    static func hideMatching(rules: [RuleItem], hidden: inout [HiddenEntry]) -> Int {
        guard !rules.isEmpty else { return 0 }
        let bundleSet = Set(rules.map { $0.bundleId.lowercased() })
        var existingPids = Set(hidden.map { $0.pid })
        var count = 0
        var stateChanged = false

        let formatter = ISO8601DateFormatter()
        for app in NSWorkspace.shared.runningApplications {
            guard app.activationPolicy == .regular,
                  let bid = app.bundleIdentifier,
                  bid != selfBundleId,
                  bundleSet.contains(bid.lowercased()) else {
                continue
            }
            if !app.isHidden {
                app.hide()
                count += 1
            }
            let pid = app.processIdentifier
            if !existingPids.contains(pid) {
                hidden.append(HiddenEntry(
                    bundleId: bid,
                    pid: pid,
                    appName: app.localizedName ?? bid,
                    hiddenAt: formatter.string(from: Date())
                ))
                existingPids.insert(pid)
                stateChanged = true
            }
        }
        if stateChanged {
            Storage.saveHidden(hidden)
        }
        return count
    }

    @discardableResult
    static func hideFrontmost(hidden: inout [HiddenEntry]) -> Bool {
        guard let app = NSWorkspace.shared.frontmostApplication,
              app.activationPolicy == .regular,
              let bid = app.bundleIdentifier,
              bid != selfBundleId,
              bid != "com.apple.finder" else {
            return false
        }
        app.hide()
        let pid = app.processIdentifier
        if !hidden.contains(where: { $0.pid == pid }) {
            let formatter = ISO8601DateFormatter()
            hidden.append(HiddenEntry(
                bundleId: bid,
                pid: pid,
                appName: app.localizedName ?? bid,
                hiddenAt: formatter.string(from: Date())
            ))
            Storage.saveHidden(hidden)
        }
        return true
    }

    static func activateDecoy(bundleId: String) {
        guard !bundleId.isEmpty else { return }
        if let app = NSWorkspace.shared.runningApplications.first(where: {
            $0.bundleIdentifier?.lowercased() == bundleId.lowercased()
        }) {
            app.unhide()
            app.activate(options: .activateIgnoringOtherApps)
        }
    }

    @discardableResult
    static func restoreAll(_ hidden: inout [HiddenEntry]) -> Int {
        var restored = 0
        for entry in hidden {
            if let app = NSRunningApplication(processIdentifier: entry.pid),
               app.bundleIdentifier == entry.bundleId {
                app.unhide()
                restored += 1
            }
        }
        hidden.removeAll()
        Storage.saveHidden([])
        return restored
    }
}

// MARK: - App Picker Sheet

final class AppPickerSheet: NSWindowController, NSTableViewDataSource, NSTableViewDelegate {
    private let apps: [NSRunningApplication]
    private var selected: Set<Int> = []
    private let tableView = NSTableView()
    var onAdd: (([RuleItem]) -> Void)?

    init(apps: [NSRunningApplication]) {
        self.apps = apps
        let panel = NSPanel(
            contentRect: NSRect(x: 0, y: 0, width: 380, height: 340),
            styleMask: [.titled, .closable, .fullSizeContentView],
            backing: .buffered,
            defer: false
        )
        panel.title = "选择运行中的应用"
        panel.titlebarAppearsTransparent = true
        panel.isMovableByWindowBackground = true
        panel.center()
        super.init(window: panel)
        buildUI(in: panel)
    }

    required init?(coder: NSCoder) { fatalError("init(coder:) not supported") }

    private func buildUI(in panel: NSPanel) {
        let fx = NSVisualEffectView(frame: panel.contentView!.bounds)
        fx.autoresizingMask = [.width, .height]
        fx.material = .hudWindow
        fx.blendingMode = .behindWindow
        fx.state = .active
        panel.contentView = fx

        let label = NSTextField(labelWithString: "勾选需要一键隐藏的应用：")
        label.font = NSFont.systemFont(ofSize: 13, weight: .semibold)
        label.frame = NSRect(x: 20, y: 288, width: 260, height: 22)
        fx.addSubview(label)

        let scroll = NSScrollView(frame: NSRect(x: 20, y: 58, width: 340, height: 220))
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        scroll.borderType = .noBorder
        scroll.drawsBackground = false

        let col = NSTableColumn(identifier: NSUserInterfaceItemIdentifier("app"))
        col.width = 330
        tableView.addTableColumn(col)
        tableView.headerView = nil
        tableView.backgroundColor = .clear
        tableView.rowHeight = 32
        tableView.dataSource = self
        tableView.delegate = self
        scroll.documentView = tableView
        fx.addSubview(scroll)

        let cancelBtn = NSButton(title: "取消", target: self, action: #selector(cancel))
        cancelBtn.bezelStyle = .rounded
        cancelBtn.frame = NSRect(x: 196, y: 16, width: 76, height: 30)
        fx.addSubview(cancelBtn)

        let addBtn = NSButton(title: "添加选中", target: self, action: #selector(confirm))
        addBtn.bezelStyle = .rounded
        addBtn.keyEquivalent = "\r"
        addBtn.frame = NSRect(x: 278, y: 16, width: 84, height: 30)
        fx.addSubview(addBtn)
    }

    func numberOfRows(in tableView: NSTableView) -> Int { apps.count }

    func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView? {
        let app = apps[row]
        let btn = NSButton(checkboxWithTitle: app.localizedName ?? app.bundleIdentifier ?? "App", target: self, action: #selector(toggleRow(_:)))
        btn.tag = row
        btn.state = selected.contains(row) ? .on : .off
        btn.font = NSFont.systemFont(ofSize: 13)
        return btn
    }

    @objc private func toggleRow(_ sender: NSButton) {
        if sender.state == .on { selected.insert(sender.tag) }
        else { selected.remove(sender.tag) }
    }

    @objc private func cancel() {
        window?.close()
    }

    @objc private func confirm() {
        var result: [RuleItem] = []
        for idx in selected.sorted() {
            let app = apps[idx]
            if let bid = app.bundleIdentifier {
                result.append(RuleItem(bundleId: bid, appName: app.localizedName ?? bid))
            }
        }
        onAdd?(result)
        window?.close()
    }
}

// MARK: - Main Settings Window (Native macOS Liquid Glass Vibe)

final class SettingsWindowController: NSWindowController, NSTableViewDataSource, NSTableViewDelegate {
    private unowned let delegate: AppDelegate
    private var draftRules: [RuleItem] = []
    private var draftSalt: String = ""
    private var draftHash: String = ""
    private var draftTheme: String = "system"
    private var decoyChoices: [(bundleId: String, name: String)] = []

    private let tableView = NSTableView()
    private let modPopup = NSPopUpButton()
    private let keyPopup = NSPopUpButton()
    private let statusPill = NSTextField(labelWithString: "")
    private let themeBtn = NSButton(title: "◐ 自动", target: nil, action: nil)
    private let idleSwitch = NSSwitch()
    private let idleField = NSTextField()
    private let idleStepper = NSStepper()
    private let muteSwitch = NSSwitch()
    private let tempHideSwitch = NSSwitch()
    private let decoyPopup = NSPopUpButton()
    private let pwdSwitch = NSSwitch()
    private let pwdBadge = NSTextField(labelWithString: "")
    private let loginSwitch = NSSwitch()
    private let footerStatus = NSTextField(labelWithString: "")
    private var pickerController: AppPickerSheet?

    init(delegate: AppDelegate) {
        self.delegate = delegate
        let win = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 420, height: 486),
            styleMask: [.titled, .closable, .miniaturizable, .fullSizeContentView],
            backing: .buffered,
            defer: false
        )
        win.title = "CClbj"
        win.titlebarAppearsTransparent = true
        win.titleVisibility = .hidden
        win.isMovableByWindowBackground = true
        win.isReleasedWhenClosed = false
        win.center()
        super.init(window: win)
        loadFromConfig()
        buildUI(in: win)
    }

    required init?(coder: NSCoder) { fatalError("init(coder:) not supported") }

    func loadFromConfig() {
        let cfg = delegate.config
        draftRules = cfg.rules
        draftSalt = cfg.passwordSalt
        draftHash = cfg.passwordHash
        draftTheme = cfg.themeMode
    }

    private func makeCard(frame: NSRect) -> NSView {
        let card = NSView(frame: frame)
        card.wantsLayer = true
        card.layer?.cornerRadius = 16
        card.layer?.backgroundColor = NSColor.white.withAlphaComponent(0.14).cgColor
        card.layer?.borderWidth = 1
        card.layer?.borderColor = NSColor.white.withAlphaComponent(0.24).cgColor
        return card
    }

    private func formatThemeLabel(_ mode: String) -> String {
        switch mode {
        case "dark": return "☾ 深色"
        case "light": return "☀ 浅色"
        default: return "◐ 自动"
        }
    }

    private func buildUI(in win: NSWindow) {
        let fx = NSVisualEffectView(frame: win.contentView!.bounds)
        fx.autoresizingMask = [.width, .height]
        fx.material = .hudWindow
        fx.blendingMode = .behindWindow
        fx.state = .active
        win.contentView = fx

        // Header
        let title = NSTextField(labelWithString: "CClbj")
        title.font = NSFont.systemFont(ofSize: 16, weight: .bold)
        title.frame = NSRect(x: 20, y: 442, width: 64, height: 24)
        fx.addSubview(title)

        statusPill.font = NSFont.systemFont(ofSize: 11, weight: .semibold)
        statusPill.alignment = .center
        statusPill.wantsLayer = true
        statusPill.layer?.cornerRadius = 10
        statusPill.frame = NSRect(x: 86, y: 444, width: 120, height: 20)
        fx.addSubview(statusPill)

        themeBtn.target = self
        themeBtn.action = #selector(cycleTheme)
        themeBtn.bezelStyle = .rounded
        themeBtn.font = NSFont.systemFont(ofSize: 11)
        themeBtn.frame = NSRect(x: 332, y: 440, width: 72, height: 26)
        fx.addSubview(themeBtn)

        // Rules Card
        let listCard = makeCard(frame: NSRect(x: 16, y: 280, width: 388, height: 150))
        fx.addSubview(listCard)

        let scroll = NSScrollView(frame: NSRect(x: 8, y: 8, width: 372, height: 134))
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        scroll.borderType = .noBorder
        scroll.drawsBackground = false

        let col = NSTableColumn(identifier: NSUserInterfaceItemIdentifier("rule"))
        col.width = 360
        tableView.addTableColumn(col)
        tableView.headerView = nil
        tableView.backgroundColor = .clear
        tableView.rowHeight = 32
        tableView.dataSource = self
        tableView.delegate = self
        scroll.documentView = tableView
        listCard.addSubview(scroll)

        // Action row
        let addBtn = NSButton(title: "+ 添加运行中的应用", target: self, action: #selector(openPicker))
        addBtn.bezelStyle = .rounded
        addBtn.bezelColor = .controlAccentColor
        addBtn.frame = NSRect(x: 16, y: 240, width: 150, height: 30)
        fx.addSubview(addBtn)

        let delBtn = NSButton(title: "删除选中", target: self, action: #selector(deleteSelected))
        delBtn.bezelStyle = .rounded
        delBtn.frame = NSRect(x: 318, y: 240, width: 86, height: 30)
        fx.addSubview(delBtn)

        // Settings Card (5 rows)
        let card = makeCard(frame: NSRect(x: 16, y: 54, width: 388, height: 178))
        fx.addSubview(card)

        // Row 1: Hotkey + Idle
        let hkLbl = NSTextField(labelWithString: "热键")
        hkLbl.textColor = .secondaryLabelColor
        hkLbl.frame = NSRect(x: 14, y: 144, width: 34, height: 20)
        card.addSubview(hkLbl)

        modPopup.removeAllItems()
        for m in HotkeyCatalog.modifiers { modPopup.addItem(withTitle: m.label) }
        modPopup.frame = NSRect(x: 48, y: 140, width: 106, height: 26)
        card.addSubview(modPopup)

        keyPopup.removeAllItems()
        for k in HotkeyCatalog.keys { keyPopup.addItem(withTitle: k.label) }
        keyPopup.frame = NSRect(x: 158, y: 140, width: 62, height: 26)
        card.addSubview(keyPopup)

        let idleLbl = NSTextField(labelWithString: "空闲")
        idleLbl.textColor = .secondaryLabelColor
        idleLbl.frame = NSRect(x: 228, y: 144, width: 32, height: 20)
        card.addSubview(idleLbl)

        idleSwitch.frame = NSRect(x: 258, y: 141, width: 42, height: 24)
        card.addSubview(idleSwitch)

        idleField.isEditable = false
        idleField.alignment = .center
        idleField.frame = NSRect(x: 304, y: 142, width: 42, height: 22)
        card.addSubview(idleField)

        idleStepper.minValue = 1
        idleStepper.maxValue = 120
        idleStepper.target = self
        idleStepper.action = #selector(stepperChanged)
        idleStepper.frame = NSRect(x: 348, y: 140, width: 22, height: 26)
        card.addSubview(idleStepper)

        // Row 2: Decoy App + Mute on Lock
        let decoyLbl = NSTextField(labelWithString: "伪装窗")
        decoyLbl.textColor = .secondaryLabelColor
        decoyLbl.frame = NSRect(x: 14, y: 110, width: 44, height: 20)
        card.addSubview(decoyLbl)

        decoyPopup.frame = NSRect(x: 60, y: 106, width: 158, height: 26)
        card.addSubview(decoyPopup)

        let muteLbl = NSTextField(labelWithString: "锁定静音")
        muteLbl.frame = NSRect(x: 270, y: 110, width: 58, height: 20)
        card.addSubview(muteLbl)

        muteSwitch.frame = NSRect(x: 332, y: 107, width: 42, height: 24)
        card.addSubview(muteSwitch)

        // Row 3: Temp Hide Current App
        let tempLbl = NSTextField(labelWithString: "临时隐藏当前应用（快捷键 ⌥ ⇧ H）")
        tempLbl.frame = NSRect(x: 14, y: 76, width: 280, height: 20)
        card.addSubview(tempLbl)

        tempHideSwitch.frame = NSRect(x: 332, y: 73, width: 42, height: 24)
        card.addSubview(tempHideSwitch)

        // Row 4: Password
        let pwdLbl = NSTextField(labelWithString: "密码解锁")
        pwdLbl.frame = NSRect(x: 14, y: 44, width: 58, height: 20)
        card.addSubview(pwdLbl)

        pwdSwitch.frame = NSRect(x: 74, y: 41, width: 42, height: 24)
        card.addSubview(pwdSwitch)

        let setPwdBtn = NSButton(title: "改密码", target: self, action: #selector(setPassword))
        setPwdBtn.bezelStyle = .rounded
        setPwdBtn.frame = NSRect(x: 126, y: 40, width: 68, height: 26)
        card.addSubview(setPwdBtn)

        let clrPwdBtn = NSButton(title: "清除", target: self, action: #selector(clearPassword))
        clrPwdBtn.bezelStyle = .rounded
        clrPwdBtn.frame = NSRect(x: 198, y: 40, width: 56, height: 26)
        card.addSubview(clrPwdBtn)

        pwdBadge.font = NSFont.systemFont(ofSize: 11)
        pwdBadge.alignment = .right
        pwdBadge.frame = NSRect(x: 260, y: 44, width: 114, height: 18)
        card.addSubview(pwdBadge)

        // Row 5: Login item
        let loginLbl = NSTextField(labelWithString: "开机自启")
        loginLbl.frame = NSRect(x: 14, y: 12, width: 58, height: 20)
        card.addSubview(loginLbl)

        loginSwitch.frame = NSRect(x: 74, y: 9, width: 42, height: 24)
        card.addSubview(loginSwitch)

        let hintLbl = NSTextField(labelWithString: "同热键锁/解 · 空闲单位为分钟")
        hintLbl.font = NSFont.systemFont(ofSize: 10.5)
        hintLbl.textColor = .secondaryLabelColor
        hintLbl.alignment = .right
        hintLbl.frame = NSRect(x: 180, y: 13, width: 194, height: 16)
        card.addSubview(hintLbl)

        // Footer
        footerStatus.font = NSFont.systemFont(ofSize: 11.5)
        footerStatus.frame = NSRect(x: 20, y: 19, width: 140, height: 18)
        fx.addSubview(footerStatus)

        let restoreBtn = NSButton(title: "恢复", target: self, action: #selector(restoreNow))
        restoreBtn.bezelStyle = .rounded
        restoreBtn.frame = NSRect(x: 174, y: 14, width: 68, height: 28)
        fx.addSubview(restoreBtn)

        let lockBtn = NSButton(title: "锁定", target: self, action: #selector(lockNow))
        lockBtn.bezelStyle = .rounded
        lockBtn.frame = NSRect(x: 248, y: 14, width: 68, height: 28)
        fx.addSubview(lockBtn)

        let saveBtn = NSButton(title: "保存", target: self, action: #selector(save))
        saveBtn.bezelStyle = .rounded
        saveBtn.bezelColor = .controlAccentColor
        saveBtn.frame = NSRect(x: 322, y: 14, width: 82, height: 28)
        fx.addSubview(saveBtn)

        refreshFields()
    }

    private func populateDecoyPopup(selectedBundleId: String, selectedName: String) {
        decoyChoices = [("", "关闭")]
        var seen = Set<String>()
        if !selectedBundleId.isEmpty {
            seen.insert(selectedBundleId.lowercased())
            decoyChoices.append((selectedBundleId, selectedName.isEmpty ? selectedBundleId : selectedName))
        }
        for app in AppHider.runningRegularApps() {
            if let bid = app.bundleIdentifier, seen.insert(bid.lowercased()).inserted {
                decoyChoices.append((bid, app.localizedName ?? bid))
            }
        }
        decoyPopup.removeAllItems()
        for item in decoyChoices {
            decoyPopup.addItem(withTitle: item.name)
        }
        if let idx = decoyChoices.firstIndex(where: { $0.bundleId.lowercased() == selectedBundleId.lowercased() }) {
            decoyPopup.selectItem(at: idx)
        } else {
            decoyPopup.selectItem(at: 0)
        }
    }

    @objc private func cycleTheme() {
        switch draftTheme {
        case "system": draftTheme = "dark"
        case "dark": draftTheme = "light"
        default: draftTheme = "system"
        }
        themeBtn.title = formatThemeLabel(draftTheme)
        delegate.applyTheme(draftTheme)
    }

    func refreshFields() {
        let cfg = delegate.config
        if let mi = HotkeyCatalog.modifiers.firstIndex(where: { $0.mask == cfg.hotkeyModifiers }) {
            modPopup.selectItem(at: mi)
        }
        if let ki = HotkeyCatalog.keys.firstIndex(where: { $0.code == cfg.hotkeyKeyCode }) {
            keyPopup.selectItem(at: ki)
        }
        idleSwitch.state = cfg.autoLockEnabled ? .on : .off
        idleStepper.integerValue = max(1, min(120, cfg.autoLockMinutes))
        idleField.stringValue = "\(idleStepper.integerValue)"
        muteSwitch.state = cfg.muteOnLock ? .on : .off
        tempHideSwitch.state = cfg.tempHideEnabled ? .on : .off
        populateDecoyPopup(selectedBundleId: cfg.decoyBundleId, selectedName: cfg.decoyAppName)
        themeBtn.title = formatThemeLabel(draftTheme)
        pwdSwitch.state = cfg.requirePassword ? .on : .off
        loginSwitch.state = cfg.startAtLogin ? .on : .off
        updateBadges()
        tableView.reloadData()
    }

    private func updateBadges() {
        let ok = delegate.hotkeyOk
        let combo = HotkeyCatalog.format(mods: delegate.config.hotkeyModifiers, keyCode: delegate.config.hotkeyKeyCode)
        statusPill.stringValue = ok ? "● \(combo)" : "● 冲突 \(combo)"
        statusPill.textColor = ok ? NSColor.systemGreen : NSColor.systemRed
        statusPill.layer?.backgroundColor = (ok ? NSColor.systemGreen : NSColor.systemRed).withAlphaComponent(0.16).cgColor

        let hasPwd = !draftSalt.isEmpty && !draftHash.isEmpty
        pwdBadge.stringValue = hasPwd ? "✓ 已设密码" : "未设密码"
        pwdBadge.textColor = hasPwd ? .systemGreen : .secondaryLabelColor
    }

    @objc private func stepperChanged() {
        idleField.stringValue = "\(idleStepper.integerValue)"
    }

    @objc private func openPicker() {
        let apps = AppHider.runningRegularApps()
        let picker = AppPickerSheet(apps: apps)
        picker.onAdd = { [weak self] items in
            guard let self = self else { return }
            for item in items where !self.draftRules.contains(where: { $0.bundleId.lowercased() == item.bundleId.lowercased() }) {
                self.draftRules.append(item)
            }
            self.tableView.reloadData()
        }
        pickerController = picker
        picker.showWindow(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    @objc private func deleteSelected() {
        let row = tableView.selectedRow
        if row >= 0 && row < draftRules.count {
            draftRules.remove(at: row)
            tableView.reloadData()
        }
    }

    @objc private func setPassword() {
        let alert = NSAlert()
        alert.messageText = "设置验证密码"
        alert.informativeText = "密码将使用随机盐 SHA-256 哈希保存，不存明文。"
        alert.addButton(withTitle: "确定")
        alert.addButton(withTitle: "取消")

        let stack = NSStackView(frame: NSRect(x: 0, y: 0, width: 240, height: 58))
        stack.orientation = .vertical
        stack.spacing = 6
        let p1 = NSSecureTextField(frame: NSRect(x: 0, y: 0, width: 240, height: 24))
        p1.placeholderString = "输入新密码"
        let p2 = NSSecureTextField(frame: NSRect(x: 0, y: 0, width: 240, height: 24))
        p2.placeholderString = "再次确认密码"
        stack.addArrangedSubview(p1)
        stack.addArrangedSubview(p2)
        alert.accessoryView = stack

        if alert.runModal() == .alertFirstButtonReturn {
            if p1.stringValue.isEmpty {
                footerStatus.stringValue = "密码不能为空"
                footerStatus.textColor = .systemRed
                return
            }
            if p1.stringValue != p2.stringValue {
                footerStatus.stringValue = "两次密码不一致"
                footerStatus.textColor = .systemRed
                return
            }
            let res = PasswordCrypto.hash(password: p1.stringValue)
            draftSalt = res.salt
            draftHash = res.hash
            pwdSwitch.state = .on
            updateBadges()
            footerStatus.stringValue = "新密码已就绪，请点保存"
            footerStatus.textColor = .systemGreen
        }
    }

    @objc private func clearPassword() {
        draftSalt = ""
        draftHash = ""
        pwdSwitch.state = .off
        updateBadges()
    }

    @objc private func restoreNow() {
        let count = delegate.manualRestoreAll()
        if count >= 0 {
            footerStatus.stringValue = "已恢复 \(count) 个应用"
            footerStatus.textColor = .systemGreen
        }
    }

    @objc private func lockNow() {
        if save() {
            delegate.lockNow(showHintIfEmpty: true)
        }
    }

    @discardableResult
    @objc private func save() -> Bool {
        if pwdSwitch.state == .on && (draftSalt.isEmpty || draftHash.isEmpty) {
            footerStatus.stringValue = "请先点击改密码"
            footerStatus.textColor = .systemRed
            return false
        }
        var updated = AppConfig()
        updated.rules = draftRules
        let mi = max(0, modPopup.indexOfSelectedItem)
        let ki = max(0, keyPopup.indexOfSelectedItem)
        updated.hotkeyModifiers = HotkeyCatalog.modifiers[mi].mask
        updated.hotkeyKeyCode = HotkeyCatalog.keys[ki].code
        updated.autoLockEnabled = (idleSwitch.state == .on)
        updated.autoLockMinutes = idleStepper.integerValue
        updated.muteOnLock = (muteSwitch.state == .on)
        updated.tempHideEnabled = (tempHideSwitch.state == .on)
        let di = decoyPopup.indexOfSelectedItem
        if di >= 0 && di < decoyChoices.count {
            updated.decoyBundleId = decoyChoices[di].bundleId
            updated.decoyAppName = decoyChoices[di].bundleId.isEmpty ? "" : decoyChoices[di].name
        }
        updated.themeMode = draftTheme
        updated.requirePassword = (pwdSwitch.state == .on)
        updated.passwordSalt = draftSalt
        updated.passwordHash = draftHash
        updated.startAtLogin = (loginSwitch.state == .on)

        delegate.saveAndApply(updated)
        updateBadges()
        footerStatus.stringValue = delegate.hotkeyOk ? "已保存并生效" : "热键被占用"
        footerStatus.textColor = delegate.hotkeyOk ? .systemGreen : .systemRed
        return true
    }

    func numberOfRows(in tableView: NSTableView) -> Int { draftRules.count }

    func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView? {
        let r = draftRules[row]
        let cell = NSView(frame: NSRect(x: 0, y: 0, width: 356, height: 32))
        let badge = NSTextField(labelWithString: "应用")
        badge.font = NSFont.systemFont(ofSize: 10.5, weight: .bold)
        badge.alignment = .center
        badge.textColor = .systemBlue
        badge.wantsLayer = true
        badge.layer?.cornerRadius = 8
        badge.layer?.backgroundColor = NSColor.systemBlue.withAlphaComponent(0.16).cgColor
        badge.frame = NSRect(x: 4, y: 6, width: 40, height: 19)
        cell.addSubview(badge)

        let name = NSTextField(labelWithString: "\(r.appName)")
        name.font = NSFont.systemFont(ofSize: 13)
        name.lineBreakMode = .byTruncatingTail
        name.toolTip = r.bundleId
        name.frame = NSRect(x: 52, y: 6, width: 292, height: 20)
        cell.addSubview(name)
        return cell
    }
}

// MARK: - App Delegate (Menu Bar Resident)

final class AppDelegate: NSObject, NSApplicationDelegate {
    private var statusItem: NSStatusItem!
    private let hotKeyManager = GlobalHotKeyManager()
    private var idleTimer: Timer?
    private var sweepTimer: Timer?
    private var settingsController: SettingsWindowController?

    var config = Storage.loadConfig()
    private var hidden: [HiddenEntry] = Storage.loadHidden()
    private var mutedByBoss = false
    private(set) var locked = false
    private var paused = false
    private(set) var hotkeyOk = false
    private var unlockBlockedUntil = Date.distantPast

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.accessory)
        applyTheme(config.themeMode)
        setupMenuBar()

        hotKeyManager.onHotKey = { [weak self] id in
            guard let self = self else { return }
            if id == 2 {
                if !self.locked {
                    AppHider.hideFrontmost(hidden: &self.hidden)
                }
            } else {
                self.toggleLock()
            }
        }
        applyHotkey()

        if !hidden.isEmpty {
            AppHider.restoreAll(&hidden)
        }

        let timer = Timer(timeInterval: 1.0, repeats: true) { [weak self] _ in
            self?.onIdleTick()
        }
        RunLoop.main.add(timer, forMode: .common)
        idleTimer = timer

        if config.rules.isEmpty {
            openSettingsWithAuth()
        }
    }

    func applicationWillTerminate(_ notification: Notification) {
        idleTimer?.invalidate()
        sweepTimer?.invalidate()
        hotKeyManager.unregister()
        AppHider.restoreAll(&hidden)
        restoreAudioIfNeeded()
    }

    func applyTheme(_ mode: String) {
        switch mode {
        case "dark": NSApp.appearance = NSAppearance(named: .darkAqua)
        case "light": NSApp.appearance = NSAppearance(named: .aqua)
        default: NSApp.appearance = nil
        }
    }

    private func restoreAudioIfNeeded() {
        if mutedByBoss {
            AudioMuteHelper.setMuted(false)
            mutedByBoss = false
        }
    }

    private func setupMenuBar() {
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        updateStatusIcon()
        rebuildMenu()
    }

    private func updateStatusIcon() {
        let symbolName = locked ? "eye.slash.fill" : (paused ? "pause.circle" : "eye.slash")
        if let img = NSImage(systemSymbolName: symbolName, accessibilityDescription: "CClbj") {
            img.isTemplate = true
            statusItem.button?.image = img
        } else {
            statusItem.button?.title = locked ? "🔒" : "C"
        }
        // Hide menu bar icon completely while locked; unlock via hotkey only
        statusItem.isVisible = !locked
    }

    private func rebuildMenu() {
        let menu = NSMenu()
        let toggle = NSMenuItem(title: locked ? "解锁恢复应用" : "立即锁定", action: #selector(menuToggle), keyEquivalent: "")
        toggle.target = self
        menu.addItem(toggle)

        let pauseItem = NSMenuItem(title: "暂停自动锁定", action: #selector(menuPause), keyEquivalent: "")
        pauseItem.target = self
        pauseItem.state = paused ? .on : .off
        menu.addItem(pauseItem)

        menu.addItem(.separator())

        let settingsItem = NSMenuItem(title: "设置...", action: #selector(openSettingsWithAuth), keyEquivalent: ",")
        settingsItem.target = self
        menu.addItem(settingsItem)

        let restoreItem = NSMenuItem(title: "恢复所有隐藏应用", action: #selector(menuRestore), keyEquivalent: "")
        restoreItem.target = self
        menu.addItem(restoreItem)

        let aboutItem = NSMenuItem(title: "关于 / 检查更新...", action: #selector(menuAbout), keyEquivalent: "")
        aboutItem.target = self
        menu.addItem(aboutItem)

        menu.addItem(.separator())

        let quitItem = NSMenuItem(title: "退出并恢复应用", action: #selector(menuQuit), keyEquivalent: "q")
        quitItem.target = self
        menu.addItem(quitItem)

        statusItem.menu = menu
    }

    private func applyHotkey() {
        hotkeyOk = hotKeyManager.register(
            modifiers: config.hotkeyModifiers,
            keyCode: config.hotkeyKeyCode,
            tempHideEnabled: config.tempHideEnabled
        )
    }

    private func applyLoginItem(_ enabled: Bool) {
        if #available(macOS 13.0, *) {
            do {
                if enabled { try SMAppService.mainApp.register() }
                else { try SMAppService.mainApp.unregister() }
            } catch {
                // Non-fatal (e.g. running unsigned outside /Applications)
            }
        }
    }

    func saveAndApply(_ updated: AppConfig) {
        config = updated
        Storage.saveConfig(config)
        applyTheme(config.themeMode)
        applyHotkey()
        applyLoginItem(config.startAtLogin)
        rebuildMenu()
    }

    private func onIdleTick() {
        guard config.autoLockEnabled, !paused, !locked, !config.rules.isEmpty else { return }
        let idleSec = CGEventSource.secondsSinceLastEventType(.combinedSessionState, eventType: CGEventType(rawValue: ~0)!)
        if idleSec >= Double(config.autoLockMinutes * 60) {
            lockNow(showHintIfEmpty: false)
        }
    }

    func toggleLock() {
        if !locked { lockNow(showHintIfEmpty: true) }
        else { tryUnlock() }
    }

    func lockNow(showHintIfEmpty: Bool) {
        guard !config.rules.isEmpty else {
            if showHintIfEmpty { openSettingsWithAuth() }
            return
        }
        guard hotkeyOk else {
            if showHintIfEmpty { openSettingsWithAuth() }
            return
        }
        settingsController?.window?.orderOut(nil)
        if config.muteOnLock {
            if AudioMuteHelper.isMuted() == false {
                if AudioMuteHelper.setMuted(true) {
                    mutedByBoss = true
                }
            }
        }
        AppHider.hideMatching(rules: config.rules, hidden: &hidden)
        if !config.decoyBundleId.isEmpty {
            AppHider.activateDecoy(bundleId: config.decoyBundleId)
        }
        locked = true
        sweepTimer?.invalidate()
        let st = Timer(timeInterval: 0.4, repeats: true) { [weak self] _ in
            guard let self = self, self.locked else { return }
            AppHider.hideMatching(rules: self.config.rules, hidden: &self.hidden)
        }
        RunLoop.main.add(st, forMode: .common)
        sweepTimer = st
        updateStatusIcon()
        rebuildMenu()
    }

    private func verifyPasswordIfNeeded() -> Bool {
        guard config.requirePassword && config.hasPassword else { return true }
        if Date() < unlockBlockedUntil { return false }

        NSApp.activate(ignoringOtherApps: true)
        var attempts = 0
        while attempts < 5 {
            let alert = NSAlert()
            alert.messageText = "验证"
            alert.informativeText = attempts == 0 ? "请输入验证密码" : "输入有误，请重试"
            alert.addButton(withTitle: "确认")
            alert.addButton(withTitle: "取消")
            let field = NSSecureTextField(frame: NSRect(x: 0, y: 0, width: 220, height: 24))
            alert.accessoryView = field
            alert.window.initialFirstResponder = field

            let res = alert.runModal()
            if res != .alertFirstButtonReturn { return false }
            if PasswordCrypto.verify(password: field.stringValue, saltBase64: config.passwordSalt, hashBase64: config.passwordHash) {
                return true
            }
            attempts += 1
        }
        unlockBlockedUntil = Date().addingTimeInterval(5)
        return false
    }

    @discardableResult
    private func tryUnlock() -> Int {
        guard verifyPasswordIfNeeded() else { return -1 }
        sweepTimer?.invalidate()
        sweepTimer = nil
        locked = false
        let count = AppHider.restoreAll(&hidden)
        restoreAudioIfNeeded()
        updateStatusIcon()
        rebuildMenu()
        return count
    }

    func manualRestoreAll() -> Int {
        if locked {
            return tryUnlock()
        }
        let count = AppHider.restoreAll(&hidden)
        restoreAudioIfNeeded()
        return count
    }

    @objc private func menuToggle() { toggleLock() }

    @objc private func menuPause() {
        paused.toggle()
        updateStatusIcon()
        rebuildMenu()
    }

    @objc private func menuRestore() { _ = manualRestoreAll() }

    @objc private func menuAbout() {
        let alert = NSAlert()
        alert.messageText = "CClbj v\(AppInfo.version)"
        alert.informativeText = "默认零联网，仅在手动点击「检查更新」时请求 GitHub Releases。\nMIT 开源 · https://github.com/jiabirc6/CClbj"
        alert.addButton(withTitle: "检查更新")
        alert.addButton(withTitle: "打开 GitHub")
        alert.addButton(withTitle: "关闭")

        NSApp.activate(ignoringOtherApps: true)
        let resp = alert.runModal()
        if resp == .alertSecondButtonReturn {
            NSWorkspace.shared.open(AppInfo.repoURL)
        } else if resp == .alertFirstButtonReturn {
            UpdateChecker.checkLatest { result in
                let resAlert = NSAlert()
                switch result {
                case .success(let (latest, url, hasUpdate)):
                    if hasUpdate {
                        resAlert.messageText = "发现新版本 v\(latest)"
                        resAlert.informativeText = "当前版本为 v\(AppInfo.version)。点击「前往下载」打开 Releases 页面更新（下载后替换并执行 xattr -cr /Applications/CClbj.app）。"
                        resAlert.addButton(withTitle: "前往下载")
                        resAlert.addButton(withTitle: "稍后再说")
                        if resAlert.runModal() == .alertFirstButtonReturn {
                            NSWorkspace.shared.open(url)
                        }
                    } else {
                        resAlert.messageText = "已是最新版本"
                        resAlert.informativeText = "当前版本 v\(AppInfo.version)（远端最新 v\(latest)）。"
                        resAlert.addButton(withTitle: "好")
                        resAlert.runModal()
                    }
                case .failure(let err):
                    resAlert.messageText = "检查更新失败"
                    resAlert.informativeText = err.message
                    resAlert.addButton(withTitle: "打开下载页")
                    resAlert.addButton(withTitle: "关闭")
                    if resAlert.runModal() == .alertFirstButtonReturn {
                        NSWorkspace.shared.open(AppInfo.releasesURL)
                    }
                }
            }
        }
    }

    @objc private func openSettingsWithAuth() {
        // While locked, disallow opening the settings window; unlock via hotkey only
        if locked { return }
        if settingsController == nil {
            settingsController = SettingsWindowController(delegate: self)
        } else {
            settingsController?.loadFromConfig()
            settingsController?.refreshFields()
        }
        settingsController?.showWindow(nil)
        settingsController?.window?.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    @objc private func menuQuit() {
        if locked && !verifyPasswordIfNeeded() { return }
        NSApp.terminate(nil)
    }
}

// MARK: - Entry Point

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.run()
