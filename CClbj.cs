using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MiniBossKey
{
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] public static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextLength(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string lpString);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool DestroyIcon(IntPtr hIcon);
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
        [DllImport("kernel32.dll")] public static extern uint GetTickCount();

        public const int WM_HOTKEY = 0x0312;
        public const int WM_NCLBUTTONDOWN = 0xA1;
        public const int HT_CAPTION = 0x2;
        public const int SW_HIDE = 0;
        public const int SW_SHOW = 5;
        public const uint GW_OWNER = 4;
        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_APPWINDOW = 0x00040000;
        public const int WS_EX_TOOLWINDOW = 0x00000080;

        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_NOREPEAT = 0x4000;

        public static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);

        public static void ApplyRoundCorners(Form f, int fallbackRadius)
        {
            try
            {
                // Use native Win11 hardware anti-aliased rounded corners (8px) with zero Region notch mismatch
                int pref = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(f.Handle, 33, ref pref, sizeof(int));
                // Remove harsh outer gray frame border on Windows 11
                int borderColor = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
                DwmSetWindowAttribute(f.Handle, 34, ref borderColor, sizeof(int));
            }
            catch { }
            // Explicitly clear Region so DWM's smooth corner mask is never double-clipped
            if (f.Region != null)
            {
                Region old = f.Region;
                f.Region = null;
                old.Dispose();
            }
        }

        public static void DragWindow(IntPtr hWnd)
        {
            ReleaseCapture();
            SendMessage(hWnd, WM_NCLBUTTONDOWN, HT_CAPTION, 0);
        }

        public static uint GetIdleMilliseconds()
        {
            LASTINPUTINFO info = new LASTINPUTINFO();
            info.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
            if (!GetLastInputInfo(ref info)) return 0;
            unchecked { return GetTickCount() - info.dwTime; }
        }

        public static string GetText(IntPtr hWnd)
        {
            int len = GetWindowTextLength(hWnd);
            if (len <= 0) return string.Empty;
            StringBuilder sb = new StringBuilder(len + 1);
            GetWindowText(hWnd, sb, sb.Capacity);
            return sb.ToString();
        }

        public static string GetClass(IntPtr hWnd)
        {
            StringBuilder sb = new StringBuilder(256);
            GetClassName(hWnd, sb, sb.Capacity);
            return sb.ToString();
        }
    }

    static class Crypto
    {
        private const int SaltSize = 16;
        private const int HashSize = 32;
        private const int Iterations = 10000;

        public static void HashPassword(string password, out string saltBase64, out string hashBase64)
        {
            byte[] salt = new byte[SaltSize];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
                rng.GetBytes(salt);
            using (Rfc2898DeriveBytes pbkdf2 = new Rfc2898DeriveBytes(password, salt, Iterations))
            {
                byte[] hash = pbkdf2.GetBytes(HashSize);
                saltBase64 = Convert.ToBase64String(salt);
                hashBase64 = Convert.ToBase64String(hash);
            }
        }

        public static bool VerifyPassword(string password, string saltBase64, string hashBase64)
        {
            if (string.IsNullOrEmpty(saltBase64) || string.IsNullOrEmpty(hashBase64))
                return false;
            try
            {
                byte[] salt = Convert.FromBase64String(saltBase64);
                byte[] expected = Convert.FromBase64String(hashBase64);
                using (Rfc2898DeriveBytes pbkdf2 = new Rfc2898DeriveBytes(password ?? string.Empty, salt, Iterations))
                {
                    byte[] actual = pbkdf2.GetBytes(expected.Length);
                    int diff = actual.Length ^ expected.Length;
                    for (int i = 0; i < actual.Length && i < expected.Length; i++)
                        diff |= actual[i] ^ expected[i];
                    return diff == 0;
                }
            }
            catch { return false; }
        }
    }

    [DataContract]
    public class RuleItem
    {
        [DataMember] public string Type { get; set; }
        [DataMember] public string Value { get; set; }
        [DataMember] public string Note { get; set; }
    }

    [DataContract]
    public class AppConfig
    {
        [DataMember] public List<RuleItem> Rules { get; set; }
        [DataMember] public uint HotkeyModifiers { get; set; }
        [DataMember] public uint HotkeyKey { get; set; }
        [DataMember] public bool AutoLockEnabled { get; set; }
        [DataMember] public int AutoLockMinutes { get; set; }
        [DataMember] public bool RequirePassword { get; set; }
        [DataMember] public string PasswordSalt { get; set; }
        [DataMember] public string PasswordHash { get; set; }
        [DataMember] public bool StartWithWindows { get; set; }
        [DataMember] public bool LaunchShortcutEnabled { get; set; }
        [DataMember] public uint LaunchModifiers { get; set; }
        [DataMember] public uint LaunchKey { get; set; }

        public static AppConfig CreateDefault()
        {
            AppConfig cfg = new AppConfig();
            cfg.Rules = new List<RuleItem>();
            cfg.HotkeyModifiers = Native.MOD_ALT;
            cfg.HotkeyKey = (uint)Keys.B;
            cfg.AutoLockEnabled = true;
            cfg.AutoLockMinutes = 3;
            cfg.RequirePassword = false;
            cfg.PasswordSalt = string.Empty;
            cfg.PasswordHash = string.Empty;
            cfg.StartWithWindows = false;
            cfg.LaunchShortcutEnabled = false;
            cfg.LaunchModifiers = Native.MOD_CONTROL | Native.MOD_ALT;
            cfg.LaunchKey = (uint)Keys.C;
            return cfg;
        }

        public void Normalize()
        {
            if (Rules == null) Rules = new List<RuleItem>();
            if (HotkeyModifiers == 0) HotkeyModifiers = Native.MOD_ALT;
            if (HotkeyKey == 0) HotkeyKey = (uint)Keys.B;
            if (AutoLockMinutes < 1) AutoLockMinutes = 1;
            if (AutoLockMinutes > 120) AutoLockMinutes = 120;
            if (PasswordSalt == null) PasswordSalt = string.Empty;
            if (PasswordHash == null) PasswordHash = string.Empty;
            if (LaunchModifiers == 0) LaunchModifiers = Native.MOD_CONTROL | Native.MOD_ALT;
            if (LaunchKey == 0) LaunchKey = (uint)Keys.C;
        }

        public bool HasPassword()
        {
            return !string.IsNullOrEmpty(PasswordSalt) && !string.IsNullOrEmpty(PasswordHash);
        }

        private static string FormatCombo(uint mods, uint key)
        {
            List<string> parts = new List<string>();
            if ((mods & Native.MOD_CONTROL) != 0) parts.Add("Ctrl");
            if ((mods & Native.MOD_ALT) != 0) parts.Add("Alt");
            if ((mods & Native.MOD_SHIFT) != 0) parts.Add("Shift");
            parts.Add(((Keys)key).ToString());
            return string.Join(" + ", parts.ToArray());
        }

        public string FormatHotkey()
        {
            return FormatCombo(HotkeyModifiers, HotkeyKey);
        }

        public string FormatLaunchHotkeyForWsh()
        {
            List<string> parts = new List<string>();
            if ((LaunchModifiers & Native.MOD_CONTROL) != 0) parts.Add("Ctrl");
            if ((LaunchModifiers & Native.MOD_ALT) != 0) parts.Add("Alt");
            if ((LaunchModifiers & Native.MOD_SHIFT) != 0) parts.Add("Shift");
            parts.Add(((Keys)LaunchKey).ToString());
            return string.Join("+", parts.ToArray());
        }

        public bool IsLaunchHotkeyTwoModifiers()
        {
            int count = 0;
            if ((LaunchModifiers & Native.MOD_CONTROL) != 0) count++;
            if ((LaunchModifiers & Native.MOD_ALT) != 0) count++;
            if ((LaunchModifiers & Native.MOD_SHIFT) != 0) count++;
            return count >= 2;
        }

        public string FormatLaunchHotkey()
        {
            return FormatCombo(LaunchModifiers, LaunchKey);
        }
    }

    [DataContract]
    public class HiddenEntry
    {
        [DataMember] public long Hwnd { get; set; }
        [DataMember] public uint ProcessId { get; set; }
        [DataMember] public string ProcessName { get; set; }
        [DataMember] public string Title { get; set; }
        [DataMember] public string HiddenAt { get; set; }
    }

    [DataContract]
    public class HiddenState
    {
        [DataMember] public List<HiddenEntry> Entries { get; set; }
    }

    static class Storage
    {
        private static string _baseDir;

        public static string BaseDir
        {
            get
            {
                if (_baseDir != null) return _baseDir;
                try
                {
                    string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
                    if (!string.IsNullOrEmpty(exeDir) && Directory.Exists(exeDir))
                    {
                        string probe = Path.Combine(exeDir, ".write_test");
                        File.WriteAllText(probe, "ok");
                        File.Delete(probe);
                        _baseDir = exeDir;
                        return _baseDir;
                    }
                }
                catch { }
                string fallback = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "MiniBossKey"
                );
                Directory.CreateDirectory(fallback);
                _baseDir = fallback;
                return _baseDir;
            }
        }

        public static string ConfigPath { get { return Path.Combine(BaseDir, "config.json"); } }
        public static string HiddenStatePath { get { return Path.Combine(BaseDir, "hidden_state.json"); } }

        private static void SaveJson<T>(string path, T obj)
        {
            DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(T));
            string tmp = path + ".tmp";
            using (MemoryStream ms = new MemoryStream())
            {
                ser.WriteObject(ms, obj);
                File.WriteAllBytes(tmp, ms.ToArray());
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        private static T LoadJson<T>(string path) where T : class
        {
            if (!File.Exists(path)) return null;
            try
            {
                DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(T));
                byte[] bytes = File.ReadAllBytes(path);
                using (MemoryStream ms = new MemoryStream(bytes))
                    return ser.ReadObject(ms) as T;
            }
            catch { return null; }
        }

        public static AppConfig LoadConfig()
        {
            AppConfig cfg = LoadJson<AppConfig>(ConfigPath);
            if (cfg == null) cfg = AppConfig.CreateDefault();
            cfg.Normalize();
            return cfg;
        }

        public static void SaveConfig(AppConfig cfg)
        {
            cfg.Normalize();
            SaveJson<AppConfig>(ConfigPath, cfg);
        }

        public static List<HiddenEntry> LoadHiddenState()
        {
            HiddenState st = LoadJson<HiddenState>(HiddenStatePath);
            if (st == null || st.Entries == null) return new List<HiddenEntry>();
            return st.Entries;
        }

        public static void SaveHiddenState(List<HiddenEntry> entries)
        {
            try
            {
                if (entries == null || entries.Count == 0)
                {
                    if (File.Exists(HiddenStatePath)) File.Delete(HiddenStatePath);
                    return;
                }
                HiddenState st = new HiddenState();
                st.Entries = entries;
                SaveJson<HiddenState>(HiddenStatePath, st);
            }
            catch { }
        }
    }

    static class AutoStart
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppName = "MiniBossKey";

        public static void Apply(bool enabled)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (key == null) return;
                    if (enabled) key.SetValue(AppName, "\"" + Application.ExecutablePath + "\"");
                    else key.DeleteValue(AppName, false);
                }
            }
            catch { }
        }

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AppName);
                    return val != null && !string.IsNullOrEmpty(val.ToString());
                }
            }
            catch { return false; }
        }
    }

    // Creates/removes Desktop + Start Menu .lnk shortcuts with native Windows Hotkey support
    // so the user can launch CClbj from anywhere with one keypress even when it is closed.
    static class LaunchShortcut
    {
        private const string ShortcutFileName = "CClbj.lnk";

        private static string DesktopPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), ShortcutFileName); }
        }

        private static string StartMenuPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), ShortcutFileName); }
        }

        public static bool Apply(bool enabled, string wshHotkey)
        {
            try
            {
                string[] targets = new string[] { DesktopPath, StartMenuPath };
                if (!enabled)
                {
                    for (int i = 0; i < targets.Length; i++)
                    {
                        if (File.Exists(targets[i])) File.Delete(targets[i]);
                    }
                    return true;
                }

                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return false;
                object shell = Activator.CreateInstance(shellType);
                string exePath = Application.ExecutablePath;
                string workDir = Path.GetDirectoryName(exePath) ?? string.Empty;

                for (int i = 0; i < targets.Length; i++)
                {
                    string lnkPath = targets[i];
                    string dir = Path.GetDirectoryName(lnkPath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                    object sc = shellType.InvokeMember("CreateShortcut",
                        System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                    Type scType = sc.GetType();
                    scType.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { exePath });
                    scType.InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { "--settings" });
                    scType.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { workDir });
                    scType.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { "CClbj - 一键启动" });
                    scType.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { exePath + ",0" });
                    if (!string.IsNullOrEmpty(wshHotkey))
                        scType.InvokeMember("Hotkey", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { wshHotkey });
                    scType.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    class WindowInfo
    {
        public IntPtr Hwnd { get; set; }
        public uint ProcessId { get; set; }
        public string ProcessName { get; set; }
        public string Title { get; set; }
    }

    static class WindowManager
    {
        private static readonly HashSet<string> ShellClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
            "IME", "MSCTFIME UI", "tooltips_class32", "NarratorHelperWindow"
        };

        private static readonly uint SelfPid = (uint)Process.GetCurrentProcess().Id;

        private static string GetProcessNameSafe(uint pid)
        {
            try
            {
                using (Process p = Process.GetProcessById((int)pid))
                    return p.ProcessName;
            }
            catch { return string.Empty; }
        }

        private static bool IsCandidateWindow(IntPtr hWnd, bool requireTitle)
        {
            if (!Native.IsWindow(hWnd) || !Native.IsWindowVisible(hWnd)) return false;

            uint pid;
            Native.GetWindowThreadProcessId(hWnd, out pid);
            if (pid == 0 || pid == SelfPid) return false;

            string cls = Native.GetClass(hWnd);
            if (ShellClasses.Contains(cls)) return false;

            int exStyle = Native.GetWindowLong(hWnd, Native.GWL_EXSTYLE);
            bool isAppWindow = (exStyle & Native.WS_EX_APPWINDOW) != 0;
            bool isToolWindow = (exStyle & Native.WS_EX_TOOLWINDOW) != 0;
            IntPtr owner = Native.GetWindow(hWnd, Native.GW_OWNER);

            if (isToolWindow && !isAppWindow) return false;
            if (owner != IntPtr.Zero && !isAppWindow) return false;

            string title = Native.GetText(hWnd);
            if (requireTitle && string.IsNullOrWhiteSpace(title)) return false;
            return true;
        }

        public static List<WindowInfo> EnumerateVisibleWindows()
        {
            List<WindowInfo> list = new List<WindowInfo>();
            Dictionary<uint, string> procCache = new Dictionary<uint, string>();

            Native.EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsCandidateWindow(hWnd, true)) return true;

                uint pid;
                Native.GetWindowThreadProcessId(hWnd, out pid);
                string pname;
                if (!procCache.TryGetValue(pid, out pname))
                {
                    pname = GetProcessNameSafe(pid);
                    procCache[pid] = pname;
                }
                if (string.IsNullOrEmpty(pname)) return true;

                Native.RECT rc;
                if (Native.GetWindowRect(hWnd, out rc))
                {
                    if ((rc.Right - rc.Left) < 40 && (rc.Bottom - rc.Top) < 40) return true;
                }

                WindowInfo info = new WindowInfo();
                info.Hwnd = hWnd;
                info.ProcessId = pid;
                info.ProcessName = pname;
                info.Title = Native.GetText(hWnd);
                list.Add(info);
                return true;
            }, IntPtr.Zero);

            list.Sort(delegate(WindowInfo a, WindowInfo b)
            {
                int cmp = string.Compare(a.ProcessName, b.ProcessName, StringComparison.OrdinalIgnoreCase);
                if (cmp != 0) return cmp;
                return string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        public static bool MatchesAnyRule(WindowInfo info, List<RuleItem> rules)
        {
            if (rules == null || rules.Count == 0) return false;
            for (int i = 0; i < rules.Count; i++)
            {
                RuleItem r = rules[i];
                if (r == null || string.IsNullOrWhiteSpace(r.Value)) continue;

                if (string.Equals(r.Type, "process", StringComparison.OrdinalIgnoreCase))
                {
                    string target = r.Value.Trim();
                    if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        target = target.Substring(0, target.Length - 4);
                    if (string.Equals(info.ProcessName, target, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                else if (string.Equals(r.Type, "title", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrEmpty(info.Title) &&
                        info.Title.IndexOf(r.Value.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
            return false;
        }

        public static int HideMatchingWindows(List<RuleItem> rules, List<HiddenEntry> hidden)
        {
            if (rules == null || rules.Count == 0) return 0;

            HashSet<long> alreadyHidden = new HashSet<long>();
            for (int i = 0; i < hidden.Count; i++) alreadyHidden.Add(hidden[i].Hwnd);

            int newlyHidden = 0;
            Dictionary<uint, string> procCache = new Dictionary<uint, string>();

            Native.EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsCandidateWindow(hWnd, false)) return true;

                uint pid;
                Native.GetWindowThreadProcessId(hWnd, out pid);
                string pname;
                if (!procCache.TryGetValue(pid, out pname))
                {
                    pname = GetProcessNameSafe(pid);
                    procCache[pid] = pname;
                }
                if (string.IsNullOrEmpty(pname)) return true;

                WindowInfo info = new WindowInfo();
                info.Hwnd = hWnd;
                info.ProcessId = pid;
                info.ProcessName = pname;
                info.Title = Native.GetText(hWnd);

                if (MatchesAnyRule(info, rules))
                {
                    Native.ShowWindow(hWnd, Native.SW_HIDE);
                    long key = hWnd.ToInt64();
                    if (!alreadyHidden.Contains(key))
                    {
                        HiddenEntry entry = new HiddenEntry();
                        entry.Hwnd = key;
                        entry.ProcessId = pid;
                        entry.ProcessName = pname;
                        entry.Title = info.Title;
                        entry.HiddenAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                        hidden.Add(entry);
                        alreadyHidden.Add(key);
                    }
                    newlyHidden++;
                }
                return true;
            }, IntPtr.Zero);

            if (newlyHidden > 0) Storage.SaveHiddenState(hidden);
            return newlyHidden;
        }

        public static int RestoreAll(List<HiddenEntry> entries)
        {
            if (entries == null || entries.Count == 0) return 0;
            int restored = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                HiddenEntry e = entries[i];
                try
                {
                    IntPtr hWnd = new IntPtr(e.Hwnd);
                    if (!Native.IsWindow(hWnd)) continue;
                    uint pid;
                    Native.GetWindowThreadProcessId(hWnd, out pid);
                    if (e.ProcessId != 0 && pid != e.ProcessId) continue;
                    Native.ShowWindow(hWnd, Native.SW_SHOW);
                    restored++;
                }
                catch { }
            }
            entries.Clear();
            Storage.SaveHiddenState(entries);
            return restored;
        }
    }

    // Faithful visual language derived from 0kzh/glisse (iOS 26 Liquid Glass light tokens)
    static class Glass
    {
        public static readonly Color Foreground = Color.FromArgb(228, 12, 14, 22);       // rgb(0 0 0 / 0.88)
        public static readonly Color Muted = Color.FromArgb(156, 60, 60, 67);           // rgb(60 60 67 / 0.6)
        public static readonly Color Surface = Color.FromArgb(232, 246, 248, 253);      // airy frosted base
        public static readonly Color CardFill = Color.FromArgb(178, 255, 255, 255);     // --lg-glass
        public static readonly Color CardFillHover = Color.FromArgb(215, 255, 255, 255);
        public static readonly Color Separator = Color.FromArgb(38, 60, 60, 67);        // --lg-separator
        public static readonly Color Edge = Color.FromArgb(24, 0, 0, 0);                // --lg-edge
        public static readonly Color TrackOff = Color.FromArgb(62, 60, 60, 67);         // --lg-track
        public static readonly Color OnGreen = Color.FromArgb(52, 199, 89);             // #34c759 (--lg-on)
        public static readonly Color FillBlue = Color.FromArgb(0, 136, 255);            // #0088ff (--lg-fill)
        public static readonly Color FillBlueHover = Color.FromArgb(22, 150, 255);
        public static readonly Color FillBlueDown = Color.FromArgb(0, 114, 220);
        public static readonly Color Destructive = Color.FromArgb(255, 56, 60);         // #ff383c (--lg-destructive)
        public static readonly Color Purple = Color.FromArgb(175, 82, 222);             // iOS purple for title badge
        public static readonly Color ScrollThumb = Color.FromArgb(88, 60, 60, 67);
        public static readonly Color ScrollThumbHover = Color.FromArgb(140, 60, 60, 67);

        public static Font MakeFont(float size, FontStyle style)
        {
            return new Font("Microsoft YaHei UI", size, style, GraphicsUnit.Point);
        }

        public static GraphicsPath RoundedRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (rect.Width <= 0 || rect.Height <= 0) return path;
            float r = Math.Min(radius, Math.Min(rect.Width, rect.Height) * 0.5f);
            if (r <= 0.5f)
            {
                path.AddRectangle(rect);
                return path;
            }
            float d = r * 2f;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void SetHighQuality(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        }

        // Airy Apple-style soft mesh backdrop so the translucent Liquid Glass cards genuinely refract & pop
        public static void PaintBackdrop(Graphics g, int w, int h)
        {
            Rectangle rect = new Rectangle(0, 0, Math.Max(1, w), Math.Max(1, h));
            using (LinearGradientBrush baseGrad = new LinearGradientBrush(
                rect,
                Color.FromArgb(236, 244, 255),
                Color.FromArgb(242, 237, 252),
                125f))
            {
                g.FillRectangle(baseGrad, rect);
            }

            PaintGlowOrb(g, w * 0.14f, h * 0.10f, Math.Max(w, h) * 0.58f, Color.FromArgb(135, 168, 218, 255));
            PaintGlowOrb(g, w * 0.90f, h * 0.22f, Math.Max(w, h) * 0.52f, Color.FromArgb(115, 206, 188, 255));
            PaintGlowOrb(g, w * 0.78f, h * 0.92f, Math.Max(w, h) * 0.55f, Color.FromArgb(110, 152, 236, 215));
            PaintGlowOrb(g, w * 0.12f, h * 0.88f, Math.Max(w, h) * 0.48f, Color.FromArgb(105, 255, 214, 206));

            // Subtle frosted outer hairline aligned to Win11 native rounded corners (8px)
            using (GraphicsPath border = RoundedRect(new RectangleF(0.6f, 0.6f, w - 1.2f, h - 1.2f), 8f))
            using (Pen rim = new Pen(Color.FromArgb(185, 255, 255, 255), 1.2f))
            using (Pen outer = new Pen(Color.FromArgb(24, 0, 0, 0), 0.8f))
            {
                g.DrawPath(rim, border);
                g.DrawPath(outer, border);
            }
        }

        private static void PaintGlowOrb(Graphics g, float cx, float cy, float radius, Color centerColor)
        {
            if (radius <= 2) return;
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddEllipse(cx - radius, cy - radius, radius * 2f, radius * 2f);
                using (PathGradientBrush pgb = new PathGradientBrush(gp))
                {
                    pgb.CenterColor = centerColor;
                    pgb.SurroundColors = new Color[] { Color.FromArgb(0, centerColor.R, centerColor.G, centerColor.B) };
                    g.FillPath(pgb, gp);
                }
            }
        }

        public static void PaintGlassCard(Graphics g, RectangleF rect, float radius, bool withShadow)
        {
            if (withShadow)
            {
                RectangleF sh = new RectangleF(rect.X, rect.Y + 2f, rect.Width, rect.Height);
                using (GraphicsPath sp = RoundedRect(sh, radius))
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(18, 22, 36, 60)))
                    g.FillPath(sb, sp);
            }

            using (GraphicsPath path = RoundedRect(rect, radius))
            {
                using (LinearGradientBrush fill = new LinearGradientBrush(
                    rect,
                    Color.FromArgb(204, 255, 255, 255),
                    Color.FromArgb(148, 255, 255, 255),
                    90f))
                {
                    g.FillPath(fill, path);
                }

                // Specular top-to-bottom rim highlight characteristic of Liquid Glass
                using (LinearGradientBrush rimGrad = new LinearGradientBrush(
                    rect,
                    Color.FromArgb(235, 255, 255, 255),
                    Color.FromArgb(85, 255, 255, 255),
                    90f))
                using (Pen rimPen = new Pen(rimGrad, 1.2f))
                {
                    RectangleF inner = new RectangleF(rect.X + 0.7f, rect.Y + 0.7f, rect.Width - 1.4f, rect.Height - 1.4f);
                    using (GraphicsPath ip = RoundedRect(inner, Math.Max(1f, radius - 0.7f)))
                        g.DrawPath(rimPen, ip);
                }

                using (Pen outer = new Pen(Edge, 0.9f))
                    g.DrawPath(outer, path);
            }
        }

        public static void PaintPill(Graphics g, RectangleF rect, Color fillColor, Color textColor, string text, Font font, bool drawRim)
        {
            float r = rect.Height * 0.5f;
            using (GraphicsPath path = RoundedRect(rect, r))
            {
                using (SolidBrush b = new SolidBrush(fillColor))
                    g.FillPath(b, path);
                if (drawRim)
                {
                    using (Pen rim = new Pen(Color.FromArgb(190, 255, 255, 255), 1.0f))
                        g.DrawPath(rim, path);
                    using (Pen edge = new Pen(Color.FromArgb(22, 0, 0, 0), 0.8f))
                        g.DrawPath(edge, path);
                }
            }
            TextRenderer.DrawText(g, text, font, Rectangle.Round(rect), textColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        public static Icon CreateTrayIcon(bool locked, bool paused)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                Color fill = locked ? FillBlue : (paused ? Color.FromArgb(142, 142, 147) : OnGreen);
                using (SolidBrush b = new SolidBrush(fill))
                    g.FillEllipse(b, 3, 3, 26, 26);
                using (Pen rim = new Pen(Color.FromArgb(140, 255, 255, 255), 1.5f))
                    g.DrawEllipse(rim, 4, 4, 24, 24);
                using (Pen p = new Pen(Color.White, 2.1f))
                {
                    if (locked)
                    {
                        g.DrawArc(p, 11.5f, 8.5f, 9f, 9f, 180, 180);
                        g.DrawRectangle(p, 10f, 14f, 12f, 8.5f);
                    }
                    else
                    {
                        g.FillEllipse(Brushes.White, 12.5f, 12.5f, 7f, 7f);
                    }
                }
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    Icon tmp = Icon.FromHandle(hIcon);
                    return (Icon)tmp.Clone();
                }
                finally { Native.DestroyIcon(hIcon); }
            }
        }
    }

    // Transparent helper base so custom controls inherit painted glass backdrop seamlessly
    class GlassControl : Control
    {
        public GlassControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }
    }

    enum GlassButtonVariant { Glass, Filled, DestructiveTint, CircleClose, CircleMin }

    class GlassButton : GlassControl
    {
        private bool _hover;
        private bool _down;
        public GlassButtonVariant Variant { get; set; }
        public float CornerRadius { get; set; } // <=0 means full capsule

        public GlassButton()
        {
            Variant = GlassButtonVariant.Glass;
            CornerRadius = 0;
            Cursor = Cursors.Hand;
            Font = Glass.MakeFont(8.5f, FontStyle.Regular);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Glass.SetHighQuality(g);
            RectangleF r = new RectangleF(1f, 1f, Width - 2.2f, Height - 2.2f);
            float rad = CornerRadius > 0 ? CornerRadius : r.Height * 0.5f;

            if (Variant == GlassButtonVariant.CircleClose || Variant == GlassButtonVariant.CircleMin)
            {
                Color c = Variant == GlassButtonVariant.CircleClose
                    ? (_down ? Color.FromArgb(220, 48, 52) : (_hover ? Color.FromArgb(255, 95, 87) : Color.FromArgb(140, 255, 95, 87)))
                    : (_down ? Color.FromArgb(215, 160, 20) : (_hover ? Color.FromArgb(254, 188, 46) : Color.FromArgb(140, 254, 188, 46)));
                using (SolidBrush b = new SolidBrush(c))
                    g.FillEllipse(b, 2, 2, Width - 5, Height - 5);
                using (Pen rim = new Pen(Color.FromArgb(40, 0, 0, 0), 0.7f))
                    g.DrawEllipse(rim, 2, 2, Width - 5, Height - 5);
                if (_hover)
                {
                    using (Pen sym = new Pen(Color.FromArgb(180, 50, 20, 10), 1.4f))
                    {
                        float cx = (Width - 1) * 0.5f, cy = (Height - 1) * 0.5f;
                        if (Variant == GlassButtonVariant.CircleClose)
                        {
                            g.DrawLine(sym, cx - 2.5f, cy - 2.5f, cx + 2.5f, cy + 2.5f);
                            g.DrawLine(sym, cx + 2.5f, cy - 2.5f, cx - 2.5f, cy + 2.5f);
                        }
                        else
                        {
                            g.DrawLine(sym, cx - 3f, cy, cx + 3f, cy);
                        }
                    }
                }
                return;
            }

            using (GraphicsPath path = Glass.RoundedRect(r, rad))
            {
                Color textColor = Glass.Foreground;
                if (Variant == GlassButtonVariant.Filled)
                {
                    Color top = _down ? Glass.FillBlueDown : (_hover ? Color.FromArgb(42, 160, 255) : Color.FromArgb(20, 146, 255));
                    Color bot = _down ? Color.FromArgb(0, 98, 200) : (_hover ? Glass.FillBlue : Color.FromArgb(0, 122, 240));
                    using (LinearGradientBrush fill = new LinearGradientBrush(r, top, bot, 90f))
                        g.FillPath(fill, path);
                    using (Pen shine = new Pen(Color.FromArgb(115, 255, 255, 255), 1.0f))
                    {
                        RectangleF ir = new RectangleF(r.X + 0.8f, r.Y + 0.8f, r.Width - 1.6f, r.Height - 1.6f);
                        using (GraphicsPath ip = Glass.RoundedRect(ir, Math.Max(1f, rad - 0.8f)))
                            g.DrawPath(shine, ip);
                    }
                    textColor = Color.White;
                }
                else if (Variant == GlassButtonVariant.DestructiveTint)
                {
                    Color bg = _down ? Color.FromArgb(72, 255, 56, 60) : (_hover ? Color.FromArgb(44, 255, 56, 60) : Color.FromArgb(22, 255, 56, 60));
                    using (SolidBrush b = new SolidBrush(bg))
                        g.FillPath(b, path);
                    using (Pen rim = new Pen(Color.FromArgb(55, 255, 56, 60), 0.9f))
                        g.DrawPath(rim, path);
                    textColor = Glass.Destructive;
                }
                else
                {
                    Color top = _down ? Color.FromArgb(212, 224, 232, 242) : (_hover ? Color.FromArgb(236, 255, 255, 255) : Color.FromArgb(196, 255, 255, 255));
                    Color bot = _down ? Color.FromArgb(192, 215, 224, 238) : (_hover ? Color.FromArgb(204, 246, 248, 254) : Color.FromArgb(156, 248, 250, 255));
                    using (LinearGradientBrush fill = new LinearGradientBrush(r, top, bot, 90f))
                        g.FillPath(fill, path);
                    using (Pen shine = new Pen(Color.FromArgb(215, 255, 255, 255), 1.0f))
                    {
                        RectangleF ir = new RectangleF(r.X + 0.8f, r.Y + 0.8f, r.Width - 1.6f, r.Height - 1.6f);
                        using (GraphicsPath ip = Glass.RoundedRect(ir, Math.Max(1f, rad - 0.8f)))
                            g.DrawPath(shine, ip);
                    }
                    using (Pen edge = new Pen(Color.FromArgb(26, 0, 0, 0), 0.85f))
                        g.DrawPath(edge, path);
                }

                TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), textColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }
        }
    }

    // Authentic iOS 26 pill toggle switch (#34c759 / translucent track + glowing white thumb)
    class IosSwitch : GlassControl
    {
        private bool _checked;
        private float _pos;
        private readonly System.Windows.Forms.Timer _anim;
        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked == value) return;
                _checked = value;
                if (!IsHandleCreated) _pos = value ? 1f : 0f;
                else _anim.Start();
                Invalidate();
            }
        }

        public IosSwitch()
        {
            Size = new Size(38, 22);
            Cursor = Cursors.Hand;
            _anim = new System.Windows.Forms.Timer { Interval = 15 };
            _anim.Tick += delegate
            {
                float target = _checked ? 1f : 0f;
                float diff = target - _pos;
                if (Math.Abs(diff) < 0.04f)
                {
                    _pos = target;
                    _anim.Stop();
                }
                else
                {
                    _pos += diff * 0.35f;
                }
                Invalidate();
            };
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            _checked = !_checked;
            _anim.Start();
            if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _anim.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Glass.SetHighQuality(g);

            RectangleF track = new RectangleF(1f, 1f, Width - 2.2f, Height - 2.2f);
            float r = track.Height * 0.5f;

            // Interpolate track color from off-translucent gray to iOS green #34c759
            int a = (int)(66 + (255 - 66) * _pos);
            int rr = (int)(110 + (52 - 110) * _pos);
            int gg = (int)(110 + (199 - 110) * _pos);
            int bb = (int)(118 + (89 - 118) * _pos);

            using (GraphicsPath tp = Glass.RoundedRect(track, r))
            {
                using (SolidBrush tb = new SolidBrush(Color.FromArgb(a, rr, gg, bb)))
                    g.FillPath(tb, tp);
                using (Pen rim = new Pen(Color.FromArgb(_checked ? 45 : 85, 255, 255, 255), 0.9f))
                    g.DrawPath(rim, tp);
            }

            float thumbD = track.Height - 4f;
            float thumbX = track.X + 2f + (track.Width - thumbD - 4f) * _pos;
            float thumbY = track.Y + 2f;

            using (SolidBrush sh = new SolidBrush(Color.FromArgb(36, 0, 0, 0)))
                g.FillEllipse(sh, thumbX, thumbY + 1.1f, thumbD, thumbD);
            using (SolidBrush th = new SolidBrush(Color.White))
                g.FillEllipse(th, thumbX, thumbY, thumbD, thumbD);
        }
    }

    // Authentic iOS pill dropdown selector
    class GlassPillSelect : GlassControl
    {
        private bool _hover;
        private readonly ContextMenuStrip _menu;
        private readonly List<object> _items = new List<object>();
        private int _selectedIndex = -1;
        public event EventHandler SelectedIndexChanged;

        public GlassPillSelect()
        {
            Cursor = Cursors.Hand;
            Font = Glass.MakeFont(8.5f, FontStyle.Regular);
            _menu = new ContextMenuStrip();
            _menu.ShowImageMargin = false;
            _menu.BackColor = Color.FromArgb(248, 250, 254);
            _menu.ForeColor = Glass.Foreground;
            _menu.Font = Glass.MakeFont(8.8f, FontStyle.Regular);
        }

        public List<object> Items { get { return _items; } }

        public object SelectedItem
        {
            get { return (_selectedIndex >= 0 && _selectedIndex < _items.Count) ? _items[_selectedIndex] : null; }
        }

        public int SelectedIndex
        {
            get { return _selectedIndex; }
            set
            {
                if (value >= -1 && value < _items.Count)
                {
                    _selectedIndex = value;
                    Invalidate();
                    if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
                }
            }
        }

        public void RebuildMenu()
        {
            _menu.Items.Clear();
            for (int i = 0; i < _items.Count; i++)
            {
                int idx = i;
                ToolStripMenuItem mi = new ToolStripMenuItem(_items[i].ToString());
                mi.Click += delegate { SelectedIndex = idx; };
                _menu.Items.Add(mi);
            }
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (_menu.Items.Count == 0) RebuildMenu();
            for (int i = 0; i < _menu.Items.Count; i++)
            {
                ToolStripMenuItem mi = _menu.Items[i] as ToolStripMenuItem;
                if (mi != null) mi.Checked = (i == _selectedIndex);
            }
            _menu.Show(this, new Point(0, Height + 2));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Glass.SetHighQuality(g);
            RectangleF r = new RectangleF(1f, 1f, Width - 2.2f, Height - 2.2f);
            using (GraphicsPath path = Glass.RoundedRect(r, r.Height * 0.5f))
            {
                Color bg = _hover ? Color.FromArgb(236, 255, 255, 255) : Color.FromArgb(196, 255, 255, 255);
                using (SolidBrush b = new SolidBrush(bg)) g.FillPath(b, path);
                using (Pen rim = new Pen(Color.FromArgb(215, 255, 255, 255), 1.0f)) g.DrawPath(rim, path);
                using (Pen edge = new Pen(Color.FromArgb(26, 0, 0, 0), 0.85f)) g.DrawPath(edge, path);
            }

            string text = SelectedItem != null ? SelectedItem.ToString() : string.Empty;
            TextRenderer.DrawText(g, text, Font, new Rectangle(10, 0, Math.Max(0, Width - 26), Height),
                Glass.Foreground, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            // Subtle chevron
            float cx = Width - 13f, cy = Height * 0.5f;
            using (Pen ch = new Pen(Glass.Muted, 1.4f))
            {
                g.DrawLine(ch, cx - 3f, cy - 1.5f, cx, cy + 1.8f);
                g.DrawLine(ch, cx, cy + 1.8f, cx + 3f, cy - 1.5f);
            }
        }
    }

    // Authentic iOS pill stepper: [ − | 10 | + ]
    class GlassStepper : GlassControl
    {
        private int _value = 3;
        private int _min = 1;
        private int _max = 120;
        private int _hoverPart; // 0 none, 1 minus, 2 plus
        public event EventHandler ValueChanged;

        public int Minimum { get { return _min; } set { _min = value; } }
        public int Maximum { get { return _max; } set { _max = value; } }
        public int Value
        {
            get { return _value; }
            set
            {
                int v = Math.Max(_min, Math.Min(_max, value));
                if (_value != v)
                {
                    _value = v;
                    Invalidate();
                    if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
                }
            }
        }

        public GlassStepper()
        {
            Size = new Size(78, 24);
            Cursor = Cursors.Hand;
            Font = Glass.MakeFont(8.4f, FontStyle.Bold);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int part = e.X < 25 ? 1 : (e.X > Width - 25 ? 2 : 0);
            if (part != _hoverPart) { _hoverPart = part; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { _hoverPart = 0; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (e.X < 25) Value = _value - 1;
            else if (e.X > Width - 25) Value = _value + 1;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Glass.SetHighQuality(g);
            RectangleF r = new RectangleF(1f, 1f, Width - 2.2f, Height - 2.2f);
            using (GraphicsPath path = Glass.RoundedRect(r, r.Height * 0.5f))
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(198, 255, 255, 255)))
                    g.FillPath(b, path);
                if (_hoverPart == 1)
                {
                    g.SetClip(path);
                    using (SolidBrush hb = new SolidBrush(Color.FromArgb(24, 0, 0, 0)))
                        g.FillRectangle(hb, 0, 0, 25, Height);
                    g.ResetClip();
                }
                else if (_hoverPart == 2)
                {
                    g.SetClip(path);
                    using (SolidBrush hb = new SolidBrush(Color.FromArgb(24, 0, 0, 0)))
                        g.FillRectangle(hb, Width - 25, 0, 25, Height);
                    g.ResetClip();
                }
                using (Pen rim = new Pen(Color.FromArgb(215, 255, 255, 255), 1.0f)) g.DrawPath(rim, path);
                using (Pen edge = new Pen(Color.FromArgb(26, 0, 0, 0), 0.85f)) g.DrawPath(edge, path);
            }

            using (Pen sep = new Pen(Glass.Separator, 1.0f))
            {
                g.DrawLine(sep, 24, 6, 24, Height - 6);
                g.DrawLine(sep, Width - 24, 6, Width - 24, Height - 6);
            }

            TextRenderer.DrawText(g, "−", Font, new Rectangle(1, -1, 23, Height), Glass.Foreground,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, _value.ToString(), Glass.MakeFont(8.5f, FontStyle.Regular),
                new Rectangle(24, 0, Width - 48, Height), Glass.Foreground,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, "+", Font, new Rectangle(Width - 24, -1, 23, Height), Glass.Foreground,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    // Rounded glass TextBox wrapper (no harsh Win32 square border)
    class GlassInput : GlassControl
    {
        public readonly TextBox Inner;
        public GlassInput()
        {
            Padding = new Padding(10, 5, 10, 5);
            Inner = new TextBox();
            Inner.BorderStyle = BorderStyle.None;
            Inner.BackColor = Color.FromArgb(248, 250, 255);
            Inner.ForeColor = Glass.Foreground;
            Inner.Font = Glass.MakeFont(9.0f, FontStyle.Regular);
            Controls.Add(Inner);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Inner.Location = new Point(12, Math.Max(4, (Height - Inner.PreferredHeight) / 2));
            Inner.Width = Math.Max(20, Width - 24);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Glass.SetHighQuality(g);
            RectangleF r = new RectangleF(1f, 1f, Width - 2.2f, Height - 2.2f);
            using (GraphicsPath path = Glass.RoundedRect(r, r.Height * 0.5f))
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(248, 250, 255)))
                    g.FillPath(b, path);
                using (Pen edge = new Pen(Inner.Focused ? Glass.FillBlue : Color.FromArgb(30, 0, 0, 0), Inner.Focused ? 1.4f : 0.9f))
                    g.DrawPath(edge, path);
            }
        }
    }

    // Custom iOS-style grouped inset rules list with ultra-thin translucent pill scrollbar (zero white scrollbar!)
    class GlassRulesList : GlassControl
    {
        private readonly List<RuleItem> _rules = new List<RuleItem>();
        private int _scrollOffset;
        private int _selectedIndex = -1;
        private int _hoverIndex = -1;
        private bool _hoverDelete;
        private bool _draggingThumb;
        private int _dragStartY;
        private int _dragStartScroll;
        private readonly ToolTip _tip = new ToolTip();
        private int _tipIndex = -1;
        private const int RowHeight = 32;

        public event EventHandler<int> DeleteRequested;

        public GlassRulesList()
        {
            Cursor = Cursors.Default;
            Font = Glass.MakeFont(8.8f, FontStyle.Regular);
        }

        public void SetRules(List<RuleItem> rules)
        {
            _rules.Clear();
            if (rules != null) _rules.AddRange(rules);
            if (_selectedIndex >= _rules.Count) _selectedIndex = _rules.Count - 1;
            ClampScroll();
            Invalidate();
        }

        public int SelectedIndex { get { return _selectedIndex; } }

        private int MaxScroll()
        {
            int content = _rules.Count * RowHeight;
            return Math.Max(0, content - (Height - 8));
        }

        private void ClampScroll()
        {
            int max = MaxScroll();
            if (_scrollOffset < 0) _scrollOffset = 0;
            if (_scrollOffset > max) _scrollOffset = max;
        }

        private RectangleF GetThumbRect()
        {
            int max = MaxScroll();
            if (max <= 0) return RectangleF.Empty;
            float trackTop = 8f, trackH = Height - 16f;
            float content = _rules.Count * RowHeight;
            float thumbH = Math.Max(22f, trackH * ((Height - 8f) / content));
            float thumbY = trackTop + (trackH - thumbH) * ((float)_scrollOffset / max);
            return new RectangleF(Width - 8f, thumbY, 4f, thumbH);
        }

        private RectangleF GetDeleteRect(int rowIdx)
        {
            int y = 4 + rowIdx * RowHeight - _scrollOffset;
            return new RectangleF(Width - 34f, y + 6f, 20f, 20f);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            _scrollOffset -= Math.Sign(e.Delta) * 28;
            ClampScroll();
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_draggingThumb)
            {
                int max = MaxScroll();
                RectangleF thumb = GetThumbRect();
                float trackH = Math.Max(1f, (Height - 16f) - thumb.Height);
                float delta = (e.Y - _dragStartY) / trackH * max;
                _scrollOffset = (int)(_dragStartScroll + delta);
                ClampScroll();
                Invalidate();
                return;
            }

            int idx = (e.Y - 4 + _scrollOffset) / RowHeight;
            if (e.Y < 4 || e.Y > Height - 4 || idx < 0 || idx >= _rules.Count) idx = -1;
            bool del = (idx >= 0) && GetDeleteRect(idx).Contains(e.Location);

            if (idx != _hoverIndex || del != _hoverDelete)
            {
                _hoverIndex = idx;
                _hoverDelete = del;
                Cursor = del ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }

            if (idx != _tipIndex)
            {
                _tipIndex = idx;
                if (idx >= 0)
                {
                    RuleItem r = _rules[idx];
                    string text = string.IsNullOrEmpty(r.Note) ? r.Value : (r.Value + "\n" + r.Note);
                    _tip.SetToolTip(this, text);
                }
                else _tip.SetToolTip(this, string.Empty);
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hoverIndex = -1;
            _hoverDelete = false;
            _tipIndex = -1;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            RectangleF thumb = GetThumbRect();
            if (!thumb.IsEmpty && new RectangleF(thumb.X - 5, thumb.Y, thumb.Width + 10, thumb.Height).Contains(e.Location))
            {
                _draggingThumb = true;
                _dragStartY = e.Y;
                _dragStartScroll = _scrollOffset;
                return;
            }

            int idx = (e.Y - 4 + _scrollOffset) / RowHeight;
            if (e.Y >= 4 && e.Y <= Height - 4 && idx >= 0 && idx < _rules.Count)
            {
                if (GetDeleteRect(idx).Contains(e.Location))
                {
                    if (DeleteRequested != null) DeleteRequested(this, idx);
                    return;
                }
                _selectedIndex = idx;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _draggingThumb = false;
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Glass.SetHighQuality(g);
            RectangleF card = new RectangleF(1f, 1f, Width - 2.2f, Height - 2.2f);
            Glass.PaintGlassCard(g, card, 15f, true);

            if (_rules.Count == 0)
            {
                TextRenderer.DrawText(g, "暂无隐藏名单，点击下方按钮添加",
                    Glass.MakeFont(8.5f, FontStyle.Regular),
                    new Rectangle(0, 0, Width, Height),
                    Glass.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }

            using (GraphicsPath clip = Glass.RoundedRect(new RectangleF(2f, 4f, Width - 4f, Height - 8f), 13f))
            {
                g.SetClip(clip);
                for (int i = 0; i < _rules.Count; i++)
                {
                    int y = 4 + i * RowHeight - _scrollOffset;
                    if (y + RowHeight < 0 || y > Height) continue;

                    RectangleF row = new RectangleF(5f, y + 1f, Width - 18f, RowHeight - 2f);
                    if (i == _selectedIndex)
                    {
                        using (GraphicsPath rp = Glass.RoundedRect(row, 9f))
                        using (SolidBrush sb = new SolidBrush(Color.FromArgb(30, 0, 136, 255)))
                            g.FillPath(sb, rp);
                    }
                    else if (i == _hoverIndex)
                    {
                        using (GraphicsPath rp = Glass.RoundedRect(row, 9f))
                        using (SolidBrush hb = new SolidBrush(Color.FromArgb(14, 0, 0, 0)))
                            g.FillPath(hb, rp);
                    }

                    RuleItem r = _rules[i];
                    bool isTitle = string.Equals(r.Type, "title", StringComparison.OrdinalIgnoreCase);
                    Color badgeBg = isTitle ? Color.FromArgb(34, 175, 82, 222) : Color.FromArgb(28, 0, 136, 255);
                    Color badgeFg = isTitle ? Glass.Purple : Glass.FillBlue;
                    RectangleF badge = new RectangleF(10f, y + 6f, 40f, 19f);
                    Glass.PaintPill(g, badge, badgeBg, badgeFg, isTitle ? "标题" : "进程", Glass.MakeFont(7.6f, FontStyle.Bold), false);

                    string text = r.Value;
                    if (!string.IsNullOrEmpty(r.Note) && r.Note.Length <= 14 && r.Note.IndexOf(':') < 0)
                        text = string.Format("{0}  ·  {1}", r.Value, r.Note);

                    Rectangle textRect = new Rectangle(58, y, Width - 96, RowHeight);
                    TextRenderer.DrawText(g, text, Font, textRect, Glass.Foreground,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

                    // Subtle inline delete pill on hover/select
                    if (i == _hoverIndex || i == _selectedIndex)
                    {
                        RectangleF dr = GetDeleteRect(i);
                        using (SolidBrush db = new SolidBrush(_hoverDelete && i == _hoverIndex ? Color.FromArgb(52, 255, 56, 60) : Color.FromArgb(18, 60, 60, 67)))
                            g.FillEllipse(db, dr);
                        using (Pen dp = new Pen(_hoverDelete && i == _hoverIndex ? Glass.Destructive : Glass.Muted, 1.4f))
                        {
                            float cx = dr.X + dr.Width * 0.5f, cy = dr.Y + dr.Height * 0.5f;
                            g.DrawLine(dp, cx - 3f, cy - 3f, cx + 3f, cy + 3f);
                            g.DrawLine(dp, cx + 3f, cy - 3f, cx - 3f, cy + 3f);
                        }
                    }

                    // Hairline inset separator
                    if (i < _rules.Count - 1)
                    {
                        using (Pen sep = new Pen(Glass.Separator, 0.8f))
                            g.DrawLine(sep, 58, y + RowHeight - 0.5f, Width - 18, y + RowHeight - 0.5f);
                    }
                }
                g.ResetClip();
            }

            // Ultra-thin rounded translucent iOS scrollbar pill
            RectangleF thumb = GetThumbRect();
            if (!thumb.IsEmpty)
            {
                using (GraphicsPath tp = Glass.RoundedRect(thumb, 2f))
                using (SolidBrush tb = new SolidBrush(_draggingThumb ? Glass.ScrollThumbHover : Glass.ScrollThumb))
                    g.FillPath(tb, tp);
            }
        }
    }

    // Custom iOS-style window picker with rounded checkboxes and sleek thin scrollbar
    class GlassWindowPickerList : GlassControl
    {
        private readonly List<WindowInfo> _wins = new List<WindowInfo>();
        private readonly HashSet<int> _checked = new HashSet<int>();
        private int _scrollOffset;
        private int _hoverIndex = -1;
        private const int RowHeight = 36;

        public GlassWindowPickerList()
        {
            Cursor = Cursors.Hand;
            Font = Glass.MakeFont(8.5f, FontStyle.Regular);
        }

        public void SetWindows(List<WindowInfo> list)
        {
            _wins.Clear();
            _checked.Clear();
            if (list != null) _wins.AddRange(list);
            _scrollOffset = 0;
            Invalidate();
        }

        public List<WindowInfo> GetChecked()
        {
            List<WindowInfo> result = new List<WindowInfo>();
            foreach (int i in _checked)
            {
                if (i >= 0 && i < _wins.Count) result.Add(_wins[i]);
            }
            return result;
        }

        private int MaxScroll()
        {
            return Math.Max(0, _wins.Count * RowHeight - (Height - 8));
        }

        private void ClampScroll()
        {
            int max = MaxScroll();
            if (_scrollOffset < 0) _scrollOffset = 0;
            if (_scrollOffset > max) _scrollOffset = max;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            _scrollOffset -= Math.Sign(e.Delta) * 32;
            ClampScroll();
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = (e.Y - 4 + _scrollOffset) / RowHeight;
            if (e.Y < 4 || e.Y > Height - 4 || idx < 0 || idx >= _wins.Count) idx = -1;
            if (idx != _hoverIndex) { _hoverIndex = idx; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { _hoverIndex = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int idx = (e.Y - 4 + _scrollOffset) / RowHeight;
            if (e.Y >= 4 && e.Y <= Height - 4 && idx >= 0 && idx < _wins.Count)
            {
                if (!_checked.Remove(idx)) _checked.Add(idx);
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Glass.SetHighQuality(g);
            Glass.PaintGlassCard(g, new RectangleF(1f, 1f, Width - 2.2f, Height - 2.2f), 15f, true);

            using (GraphicsPath clip = Glass.RoundedRect(new RectangleF(2f, 4f, Width - 4f, Height - 8f), 13f))
            {
                g.SetClip(clip);
                for (int i = 0; i < _wins.Count; i++)
                {
                    int y = 4 + i * RowHeight - _scrollOffset;
                    if (y + RowHeight < 0 || y > Height) continue;
                    bool isChecked = _checked.Contains(i);

                    if (isChecked || i == _hoverIndex)
                    {
                        using (GraphicsPath rp = Glass.RoundedRect(new RectangleF(5f, y + 2f, Width - 18f, RowHeight - 4f), 9f))
                        using (SolidBrush b = new SolidBrush(isChecked ? Color.FromArgb(26, 0, 136, 255) : Color.FromArgb(14, 0, 0, 0)))
                            g.FillPath(b, rp);
                    }

                    // Circular iOS checkbox
                    RectangleF cb = new RectangleF(12f, y + 9f, 18f, 18f);
                    if (isChecked)
                    {
                        using (SolidBrush fb = new SolidBrush(Glass.FillBlue)) g.FillEllipse(fb, cb);
                        using (Pen ck = new Pen(Color.White, 1.8f))
                        {
                            g.DrawLine(ck, cb.X + 4.5f, cb.Y + 9f, cb.X + 7.5f, cb.Y + 12.2f);
                            g.DrawLine(ck, cb.X + 7.5f, cb.Y + 12.2f, cb.X + 13.2f, cb.Y + 5.8f);
                        }
                    }
                    else
                    {
                        using (Pen cp = new Pen(Color.FromArgb(90, 60, 60, 67), 1.3f)) g.DrawEllipse(cp, cb);
                    }

                    WindowInfo w = _wins[i];
                    TextRenderer.DrawText(g, w.ProcessName, Glass.MakeFont(8.4f, FontStyle.Bold),
                        new Rectangle(38, y + 2, Width - 58, 17), Glass.Foreground,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                    TextRenderer.DrawText(g, w.Title, Glass.MakeFont(7.7f, FontStyle.Regular),
                        new Rectangle(38, y + 17, Width - 58, 16), Glass.Muted,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

                    if (i < _wins.Count - 1)
                    {
                        using (Pen sep = new Pen(Glass.Separator, 0.8f))
                            g.DrawLine(sep, 38, y + RowHeight - 0.5f, Width - 18, y + RowHeight - 0.5f);
                    }
                }
                g.ResetClip();
            }

            int max = MaxScroll();
            if (max > 0)
            {
                float trackH = Height - 16f;
                float content = _wins.Count * RowHeight;
                float thumbH = Math.Max(22f, trackH * ((Height - 8f) / content));
                float thumbY = 8f + (trackH - thumbH) * ((float)_scrollOffset / max);
                using (GraphicsPath tp = Glass.RoundedRect(new RectangleF(Width - 8f, thumbY, 4f, thumbH), 2f))
                using (SolidBrush tb = new SolidBrush(Glass.ScrollThumb))
                    g.FillPath(tb, tp);
            }
        }
    }

    // iOS 26 Segmented Control
    class GlassSegmented : GlassControl
    {
        private readonly string[] _labels;
        private int _index;
        public event EventHandler SelectedIndexChanged;

        public int SelectedIndex
        {
            get { return _index; }
            set
            {
                if (_index != value && value >= 0 && value < _labels.Length)
                {
                    _index = value;
                    Invalidate();
                    if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
                }
            }
        }

        public GlassSegmented(string[] labels)
        {
            _labels = labels;
            Cursor = Cursors.Hand;
            Font = Glass.MakeFont(8.2f, FontStyle.Regular);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (_labels.Length == 0) return;
            SelectedIndex = Math.Min(_labels.Length - 1, Math.Max(0, e.X * _labels.Length / Math.Max(1, Width)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Glass.SetHighQuality(g);
            RectangleF track = new RectangleF(1f, 1f, Width - 2.2f, Height - 2.2f);
            using (GraphicsPath tp = Glass.RoundedRect(track, track.Height * 0.5f))
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(32, 118, 118, 128)))
                g.FillPath(tb, tp);

            float segW = (track.Width - 4f) / _labels.Length;
            RectangleF thumb = new RectangleF(track.X + 2f + _index * segW, track.Y + 2f, segW, track.Height - 4f);
            using (GraphicsPath thp = Glass.RoundedRect(new RectangleF(thumb.X, thumb.Y + 0.8f, thumb.Width, thumb.Height), thumb.Height * 0.5f))
            using (SolidBrush sh = new SolidBrush(Color.FromArgb(24, 0, 0, 0)))
                g.FillPath(sh, thp);
            using (GraphicsPath thp = Glass.RoundedRect(thumb, thumb.Height * 0.5f))
            using (SolidBrush wb = new SolidBrush(Color.White))
                g.FillPath(wb, thp);

            for (int i = 0; i < _labels.Length; i++)
            {
                Rectangle r = new Rectangle((int)(track.X + 2f + i * segW), (int)track.Y, (int)segW, (int)track.Height);
                TextRenderer.DrawText(g, _labels[i],
                    Glass.MakeFont(8.1f, i == _index ? FontStyle.Bold : FontStyle.Regular),
                    r, i == _index ? Glass.Foreground : Glass.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }

    class MsgHostForm : Form
    {
        public event Action HotkeyPressed;
        public event Action LaunchHotkeyPressed;
        public event Action ShowSettingsRequested;
        public readonly uint ShowSettingsMsg;

        public MsgHostForm(uint showSettingsMsg)
        {
            ShowSettingsMsg = showSettingsMsg;
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            Size = new Size(0, 0);
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-2000, -2000);
        }

        protected override void SetVisibleCore(bool value)
        {
            if (!IsHandleCreated) CreateHandle();
            base.SetVisibleCore(false);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == 0x2028)
                {
                    Action lh = LaunchHotkeyPressed;
                    if (lh != null) lh();
                }
                else
                {
                    Action h = HotkeyPressed;
                    if (h != null) h();
                }
                return;
            }
            if ((uint)m.Msg == ShowSettingsMsg)
            {
                Action s = ShowSettingsRequested;
                if (s != null) s();
                return;
            }
            base.WndProc(ref m);
        }
    }

    class BossAppContext : ApplicationContext
    {
        private const int HotkeyId = 0x2027;
        private const int LaunchHotkeyId = 0x2028;
        private readonly MsgHostForm _host;
        private readonly EventWaitHandle _showEvent;
        private readonly Thread _showWaitThread;
        private volatile bool _exiting;
        private readonly NotifyIcon _tray;
        private readonly ToolStripMenuItem _miToggleLock;
        private readonly ToolStripMenuItem _miPause;
        private readonly ToolStripMenuItem _miSettings;
        private readonly ToolStripMenuItem _miRestore;
        private readonly ToolStripMenuItem _miExit;
        private readonly System.Windows.Forms.Timer _idleTimer;
        private readonly System.Windows.Forms.Timer _sweepTimer;

        private AppConfig _config;
        private List<HiddenEntry> _hidden;
        private bool _locked;
        private bool _paused;
        private bool _hotkeyOk;
        private bool _launchHotkeyOk;
        private string _hotkeyStatus = string.Empty;
        private SettingsForm _settingsForm;
        private UnlockDialog _unlockDialog;
        private bool _unlockFailedRecently;
        private DateTime _unlockBlockedUntil = DateTime.MinValue;
        private bool _cleanedUp;

        public BossAppContext(uint showSettingsMsg, bool openSettingsOnStart, EventWaitHandle showEvent)
        {
            _config = Storage.LoadConfig();
            _hidden = Storage.LoadHiddenState();
            _showEvent = showEvent;

            _host = new MsgHostForm(showSettingsMsg);
            _host.HotkeyPressed += OnHotkeyPressed;
            _host.LaunchHotkeyPressed += OpenSettingsWithAuth;
            _host.ShowSettingsRequested += OpenSettingsWithAuth;

            _showWaitThread = new Thread(delegate()
            {
                while (!_exiting)
                {
                    try
                    {
                        if (_showEvent.WaitOne(350))
                        {
                            if (_exiting) break;
                            if (_host.IsHandleCreated && !_host.IsDisposed)
                                _host.BeginInvoke((Action)OpenSettingsWithAuth);
                        }
                    }
                    catch { break; }
                }
            });
            _showWaitThread.IsBackground = true;
            _showWaitThread.Start();

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.ShowImageMargin = false;
            menu.BackColor = Color.FromArgb(248, 250, 254);
            menu.ForeColor = Glass.Foreground;
            menu.Font = Glass.MakeFont(9.0f, FontStyle.Regular);

            _miToggleLock = new ToolStripMenuItem("立即锁定", null, delegate { ToggleLock(); });
            _miToggleLock.Font = Glass.MakeFont(9.0f, FontStyle.Bold);
            _miPause = new ToolStripMenuItem("暂停自动锁定", null, delegate { TogglePause(); });
            _miSettings = new ToolStripMenuItem("设置...", null, delegate { OpenSettingsWithAuth(); });
            _miRestore = new ToolStripMenuItem("恢复所有隐藏窗口", null, delegate { ManualRestoreAll(); });
            _miExit = new ToolStripMenuItem("退出并恢复窗口", null, delegate { ExitWithAuth(); });

            menu.Items.Add(_miToggleLock);
            menu.Items.Add(_miPause);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_miSettings);
            menu.Items.Add(_miRestore);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_miExit);

            _tray = new NotifyIcon();
            _tray.ContextMenuStrip = menu;
            _tray.Visible = true;
            _tray.DoubleClick += delegate { OpenSettingsWithAuth(); };

            ApplyHotkey();
            UpdateTrayAppearance();

            if (_hidden.Count > 0)
            {
                int recovered = WindowManager.RestoreAll(_hidden);
                if (recovered > 0)
                    _tray.ShowBalloonTip(3000, "CClbj", string.Format("检测到上次异常退出，已自动恢复 {0} 个窗口。", recovered), ToolTipIcon.Info);
            }

            _idleTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _idleTimer.Tick += OnIdleTick;
            _idleTimer.Start();

            _sweepTimer = new System.Windows.Forms.Timer { Interval = 250 };
            _sweepTimer.Tick += OnSweepTick;

            SystemEvents.SessionEnding += OnSessionEnding;

            if (_config.Rules.Count == 0 || openSettingsOnStart) BeginOpenSettings();
        }

        public AppConfig Config { get { return _config; } }
        public bool HotkeyOk { get { return _hotkeyOk; } }
        public bool LaunchHotkeyOk { get { return _launchHotkeyOk; } }
        public string HotkeyStatus { get { return _hotkeyStatus; } }

        private void OnSessionEnding(object sender, SessionEndingEventArgs e) { CleanupAndRestore(); }

        public bool SaveAndApply(AppConfig updated)
        {
            _config = updated;
            _config.Normalize();
            Storage.SaveConfig(_config);
            AutoStart.Apply(_config.StartWithWindows);
            // Windows Explorer .lnk hotkeys natively require 2+ modifiers (e.g. Ctrl+Alt+C).
            // For 1+1 combos, we still create the shortcut without a fake .lnk hotkey,
            // and register the 1+1 combo live via RegisterHotKey while running!
            string wshKey = _config.IsLaunchHotkeyTwoModifiers() ? _config.FormatLaunchHotkeyForWsh() : string.Empty;
            bool scOk = LaunchShortcut.Apply(_config.LaunchShortcutEnabled, wshKey);
            ApplyHotkey();
            UpdateTrayAppearance();
            return scOk;
        }

        private void ApplyHotkey()
        {
            Native.UnregisterHotKey(_host.Handle, HotkeyId);
            Native.UnregisterHotKey(_host.Handle, LaunchHotkeyId);
            uint mods = _config.HotkeyModifiers | Native.MOD_NOREPEAT;
            _hotkeyOk = Native.RegisterHotKey(_host.Handle, HotkeyId, mods, _config.HotkeyKey);
            _hotkeyStatus = _hotkeyOk ? ("● " + _config.FormatHotkey()) : ("● 冲突 " + _config.FormatHotkey());

            _launchHotkeyOk = true;
            if (_config.LaunchShortcutEnabled)
            {
                bool sameAsBoss = (_config.LaunchModifiers == _config.HotkeyModifiers && _config.LaunchKey == _config.HotkeyKey);
                if (!sameAsBoss)
                {
                    uint lmods = _config.LaunchModifiers | Native.MOD_NOREPEAT;
                    _launchHotkeyOk = Native.RegisterHotKey(_host.Handle, LaunchHotkeyId, lmods, _config.LaunchKey);
                }
                else
                {
                    _launchHotkeyOk = false;
                }
            }
        }

        private void UpdateTrayAppearance()
        {
            Icon old = _tray.Icon;
            _tray.Icon = Glass.CreateTrayIcon(_locked, _paused);
            if (old != null) old.Dispose();

            string state = _locked ? "已隐藏" : (_paused ? "已暂停自动" : "待机中");
            _tray.Text = string.Format("CClbj ({0})", state);
            _miToggleLock.Text = _locked ? "解锁恢复窗口" : "立即锁定";
            _miPause.Checked = _paused;
            _miRestore.Enabled = _hidden.Count > 0 || _locked;
        }

        private void OnIdleTick(object sender, EventArgs e)
        {
            if (!_config.AutoLockEnabled || _paused || _locked || _config.Rules.Count == 0) return;
            uint idleMs = Native.GetIdleMilliseconds();
            uint thresholdMs = (uint)_config.AutoLockMinutes * 60u * 1000u;
            if (idleMs >= thresholdMs) LockNow(false);
        }

        private void OnSweepTick(object sender, EventArgs e)
        {
            if (!_locked) return;
            WindowManager.HideMatchingWindows(_config.Rules, _hidden);
        }

        private void OnHotkeyPressed() { ToggleLock(); }

        public void ToggleLock()
        {
            if (!_locked) LockNow(true);
            else TryUnlock();
        }

        public void LockNow(bool showHintIfEmpty)
        {
            if (_config.Rules.Count == 0)
            {
                if (showHintIfEmpty)
                    _tray.ShowBalloonTip(2500, "CClbj", "还没有添加要隐藏的应用，请先打开设置添加。", ToolTipIcon.Warning);
                return;
            }
            if (_settingsForm != null && !_settingsForm.IsDisposed) _settingsForm.Hide();
            WindowManager.HideMatchingWindows(_config.Rules, _hidden);
            _locked = true;
            _sweepTimer.Start();
            UpdateTrayAppearance();
        }

        private bool VerifyPasswordIfNeeded()
        {
            if (!_config.RequirePassword || !_config.HasPassword()) return true;
            if (DateTime.Now < _unlockBlockedUntil) return false;
            if (_unlockDialog != null && !_unlockDialog.IsDisposed)
            {
                _unlockDialog.Activate();
                return false;
            }
            using (UnlockDialog dlg = new UnlockDialog(_config))
            {
                _unlockDialog = dlg;
                DialogResult res = dlg.ShowDialog();
                _unlockDialog = null;
                if (dlg.HitRateLimit)
                {
                    _unlockFailedRecently = true;
                    _unlockBlockedUntil = DateTime.Now.AddSeconds(5);
                    return false;
                }
                _unlockFailedRecently = false;
                return res == DialogResult.OK;
            }
        }

        private void TryUnlock()
        {
            if (!VerifyPasswordIfNeeded())
            {
                if (_unlockFailedRecently && DateTime.Now < _unlockBlockedUntil)
                    _tray.ShowBalloonTip(2000, "CClbj", "尝试过多，请 5 秒后再试。", ToolTipIcon.None);
                return;
            }
            _sweepTimer.Stop();
            _locked = false;
            WindowManager.RestoreAll(_hidden);
            UpdateTrayAppearance();
        }

        private void TogglePause() { _paused = !_paused; UpdateTrayAppearance(); }

        private void ManualRestoreAll()
        {
            if (_locked) { TryUnlock(); return; }
            int count = WindowManager.RestoreAll(_hidden);
            UpdateTrayAppearance();
            _tray.ShowBalloonTip(2000, "CClbj", string.Format("已恢复 {0} 个窗口。", count), ToolTipIcon.Info);
        }

        private void OpenSettingsWithAuth()
        {
            if (_locked && !VerifyPasswordIfNeeded()) return;
            BeginOpenSettings();
        }

        private void BeginOpenSettings()
        {
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.Show();
                _settingsForm.WindowState = FormWindowState.Normal;
                _settingsForm.BringToFront();
                _settingsForm.Activate();
                Native.SetForegroundWindow(_settingsForm.Handle);
                return;
            }
            _settingsForm = new SettingsForm(this);
            _settingsForm.FormClosed += delegate { _settingsForm = null; };
            _settingsForm.Show();
            _settingsForm.Activate();
        }

        private void ExitWithAuth()
        {
            if (_locked && !VerifyPasswordIfNeeded()) return;
            CleanupAndRestore();
            ExitThread();
        }

        private void CleanupAndRestore()
        {
            if (_cleanedUp) return;
            _cleanedUp = true;
            _exiting = true;
            try { _showEvent.Set(); } catch { }
            try { _idleTimer.Stop(); _sweepTimer.Stop(); } catch { }
            try { Native.UnregisterHotKey(_host.Handle, HotkeyId); Native.UnregisterHotKey(_host.Handle, LaunchHotkeyId); } catch { }
            try { WindowManager.RestoreAll(_hidden); } catch { }
            try { _tray.Visible = false; _tray.Dispose(); } catch { }
            try { SystemEvents.SessionEnding -= OnSessionEnding; } catch { }
        }
    }

    // Shared borderless rounded Apple-style glass window base
    class GlassForm : Form
    {
        public GlassForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Font = Glass.MakeFont(8.8f, FontStyle.Regular);
            ForeColor = Glass.Foreground;
            BackColor = Color.FromArgb(236, 244, 255);
            try
            {
                Icon exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (exeIcon != null) Icon = exeIcon;
            }
            catch { }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.ApplyRoundCorners(this, 20);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (IsHandleCreated) Native.ApplyRoundCorners(this, 20);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) Native.DragWindow(Handle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Glass.SetHighQuality(e.Graphics);
            Glass.PaintBackdrop(e.Graphics, Width, Height);
        }
    }

    class UnlockDialog : GlassForm
    {
        private readonly AppConfig _config;
        private readonly GlassInput _txtPwd;
        private readonly Label _lblHint;
        private int _attempts;
        public bool HitRateLimit { get; private set; }

        public UnlockDialog(AppConfig config)
        {
            _config = config;
            Text = "验证";
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(276, 134);

            Label title = new Label
            {
                Text = "验证",
                Font = Glass.MakeFont(10.5f, FontStyle.Bold),
                BackColor = Color.Transparent,
                ForeColor = Glass.Foreground,
                Bounds = new Rectangle(18, 14, 160, 22)
            };
            title.MouseDown += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Native.DragWindow(Handle); };

            GlassButton btnClose = new GlassButton { Variant = GlassButtonVariant.CircleClose, Bounds = new Rectangle(246, 14, 16, 16) };
            btnClose.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };

            _txtPwd = new GlassInput { Bounds = new Rectangle(18, 46, 240, 32) };
            _txtPwd.Inner.UseSystemPasswordChar = true;
            _txtPwd.Inner.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; CheckPassword(); }
                else if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
            };

            _lblHint = new Label
            {
                Bounds = new Rectangle(18, 88, 110, 22),
                BackColor = Color.Transparent,
                ForeColor = Glass.Destructive,
                Font = Glass.MakeFont(8.2f, FontStyle.Regular)
            };

            GlassButton btnCancel = new GlassButton { Text = "取消", Bounds = new Rectangle(116, 88, 66, 28) };
            btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            GlassButton btnOk = new GlassButton { Text = "确认", Variant = GlassButtonVariant.Filled, Bounds = new Rectangle(188, 88, 70, 28) };
            btnOk.Click += delegate { CheckPassword(); };

            Controls.AddRange(new Control[] { title, btnClose, _txtPwd, _lblHint, btnCancel, btnOk });
            Shown += delegate { Native.SetForegroundWindow(Handle); _txtPwd.Inner.Focus(); };
        }

        private void CheckPassword()
        {
            if (Crypto.VerifyPassword(_txtPwd.Inner.Text, _config.PasswordSalt, _config.PasswordHash))
            {
                DialogResult = DialogResult.OK;
                Close();
                return;
            }
            _attempts++;
            _txtPwd.Inner.Clear();
            _txtPwd.Inner.Focus();
            if (_attempts >= 5) { HitRateLimit = true; DialogResult = DialogResult.Cancel; Close(); return; }
            _lblHint.Text = "输入有误";
        }
    }

    class SetPasswordDialog : GlassForm
    {
        private readonly GlassInput _p1;
        private readonly GlassInput _p2;
        private readonly Label _hint;
        public string NewPassword { get; private set; }

        public SetPasswordDialog()
        {
            Text = "设置密码";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(300, 174);

            Label title = new Label { Text = "设置验证密码", Font = Glass.MakeFont(10.0f, FontStyle.Bold), BackColor = Color.Transparent, ForeColor = Glass.Foreground, Bounds = new Rectangle(18, 14, 200, 22) };
            title.MouseDown += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Native.DragWindow(Handle); };
            GlassButton btnClose = new GlassButton { Variant = GlassButtonVariant.CircleClose, Bounds = new Rectangle(270, 14, 16, 16) };
            btnClose.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };

            Label l1 = new Label { Text = "新密码", Bounds = new Rectangle(18, 49, 52, 20), BackColor = Color.Transparent, ForeColor = Glass.Muted };
            _p1 = new GlassInput { Bounds = new Rectangle(74, 44, 208, 30) };
            _p1.Inner.UseSystemPasswordChar = true;

            Label l2 = new Label { Text = "确认", Bounds = new Rectangle(18, 88, 52, 20), BackColor = Color.Transparent, ForeColor = Glass.Muted };
            _p2 = new GlassInput { Bounds = new Rectangle(74, 83, 208, 30) };
            _p2.Inner.UseSystemPasswordChar = true;
            _p2.Inner.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Submit(); }
                else if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
            };

            _hint = new Label { Bounds = new Rectangle(18, 124, 140, 20), BackColor = Color.Transparent, ForeColor = Glass.Destructive, Font = Glass.MakeFont(8.0f, FontStyle.Regular) };

            GlassButton cancel = new GlassButton { Text = "取消", Bounds = new Rectangle(146, 128, 64, 28) };
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            GlassButton ok = new GlassButton { Text = "确定", Variant = GlassButtonVariant.Filled, Bounds = new Rectangle(216, 128, 66, 28) };
            ok.Click += delegate { Submit(); };

            Controls.AddRange(new Control[] { title, btnClose, l1, _p1, l2, _p2, _hint, cancel, ok });
            Shown += delegate { _p1.Inner.Focus(); };
        }

        private void Submit()
        {
            if (string.IsNullOrEmpty(_p1.Inner.Text)) { _hint.Text = "密码不能为空"; return; }
            if (_p1.Inner.Text != _p2.Inner.Text) { _hint.Text = "两次密码不一致"; return; }
            NewPassword = _p1.Inner.Text;
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    class TitleRuleDialog : GlassForm
    {
        private readonly GlassInput _txtKw;
        private readonly GlassInput _txtNote;
        public RuleItem CreatedRule { get; private set; }

        public TitleRuleDialog()
        {
            Text = "添加标题规则";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(326, 174);

            Label title = new Label { Text = "按窗口标题添加", Font = Glass.MakeFont(10.0f, FontStyle.Bold), BackColor = Color.Transparent, ForeColor = Glass.Foreground, Bounds = new Rectangle(18, 14, 200, 22) };
            title.MouseDown += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Native.DragWindow(Handle); };
            GlassButton btnClose = new GlassButton { Variant = GlassButtonVariant.CircleClose, Bounds = new Rectangle(296, 14, 16, 16) };
            btnClose.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };

            Label l1 = new Label { Text = "关键字", Bounds = new Rectangle(18, 50, 52, 20), BackColor = Color.Transparent, ForeColor = Glass.Muted };
            _txtKw = new GlassInput { Bounds = new Rectangle(72, 44, 236, 30) };

            Label tip = new Label { Text = "例：知乎 / B站（仅隐藏含该词窗口）", Bounds = new Rectangle(72, 76, 236, 16), BackColor = Color.Transparent, ForeColor = Glass.Muted, Font = Glass.MakeFont(7.6f, FontStyle.Regular) };

            Label l2 = new Label { Text = "备注", Bounds = new Rectangle(18, 100, 52, 20), BackColor = Color.Transparent, ForeColor = Glass.Muted };
            _txtNote = new GlassInput { Bounds = new Rectangle(72, 95, 236, 30) };
            _txtNote.Inner.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Submit(); } };

            GlassButton cancel = new GlassButton { Text = "取消", Bounds = new Rectangle(170, 134, 64, 28) };
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            GlassButton ok = new GlassButton { Text = "添加", Variant = GlassButtonVariant.Filled, Bounds = new Rectangle(240, 134, 68, 28) };
            ok.Click += delegate { Submit(); };

            Controls.AddRange(new Control[] { title, btnClose, l1, _txtKw, tip, l2, _txtNote, cancel, ok });
            Shown += delegate { _txtKw.Inner.Focus(); };
        }

        private void Submit()
        {
            string kw = _txtKw.Inner.Text.Trim();
            if (string.IsNullOrEmpty(kw)) return;
            CreatedRule = new RuleItem { Type = "title", Value = kw, Note = _txtNote.Inner.Text.Trim() };
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    class RunningWindowsDialog : GlassForm
    {
        private readonly GlassWindowPickerList _picker;
        private readonly GlassSegmented _seg;
        public List<RuleItem> SelectedRules { get; private set; }

        public RunningWindowsDialog()
        {
            SelectedRules = new List<RuleItem>();
            Text = "选择运行中的窗口";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(460, 336);

            Label title = new Label { Text = "运行中的窗口", Font = Glass.MakeFont(10.0f, FontStyle.Bold), BackColor = Color.Transparent, ForeColor = Glass.Foreground, Bounds = new Rectangle(18, 14, 200, 22) };
            title.MouseDown += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Native.DragWindow(Handle); };

            GlassButton btnRefresh = new GlassButton { Text = "刷新", Bounds = new Rectangle(356, 12, 58, 24), Font = Glass.MakeFont(8.0f, FontStyle.Regular) };
            btnRefresh.Click += delegate { _picker.SetWindows(WindowManager.EnumerateVisibleWindows()); };
            GlassButton btnClose = new GlassButton { Variant = GlassButtonVariant.CircleClose, Bounds = new Rectangle(428, 15, 16, 16) };
            btnClose.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };

            _picker = new GlassWindowPickerList { Bounds = new Rectangle(16, 46, 428, 230) };

            _seg = new GlassSegmented(new string[] { "按整个程序", "按窗口标题" }) { Bounds = new Rectangle(16, 290, 200, 28) };

            GlassButton cancel = new GlassButton { Text = "取消", Bounds = new Rectangle(288, 290, 68, 28) };
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            GlassButton ok = new GlassButton { Text = "添加选中", Variant = GlassButtonVariant.Filled, Bounds = new Rectangle(362, 290, 82, 28) };
            ok.Click += delegate { CollectSelected(); };

            Controls.AddRange(new Control[] { title, btnRefresh, btnClose, _picker, _seg, cancel, ok });
            _picker.SetWindows(WindowManager.EnumerateVisibleWindows());
        }

        private void CollectSelected()
        {
            SelectedRules.Clear();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<WindowInfo> items = _picker.GetChecked();
            for (int i = 0; i < items.Count; i++)
            {
                WindowInfo w = items[i];
                RuleItem r = new RuleItem();
                if (_seg.SelectedIndex == 0)
                {
                    r.Type = "process";
                    r.Value = w.ProcessName;
                    r.Note = w.Title;
                }
                else
                {
                    r.Type = "title";
                    r.Value = w.Title;
                    r.Note = w.ProcessName;
                }
                if (seen.Add(r.Type + "|" + r.Value)) SelectedRules.Add(r);
            }
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    class ModOption
    {
        public string Label { get; set; }
        public uint Value { get; set; }
        public override string ToString() { return Label; }
    }

    class KeyOption
    {
        public string Label { get; set; }
        public Keys Key { get; set; }
        public override string ToString() { return Label; }
    }

    class SettingsForm : GlassForm
    {
        private readonly BossAppContext _ctx;
        private readonly GlassRulesList _list;
        private readonly GlassPillSelect _cbMod;
        private readonly GlassPillSelect _cbKey;
        private readonly IosSwitch _swAutoLock;
        private readonly GlassStepper _stepperMin;
        private readonly GlassPillSelect _cbLaunchMod;
        private readonly GlassPillSelect _cbLaunchKey;
        private readonly IosSwitch _swLaunch;
        private readonly IosSwitch _swPwd;
        private readonly IosSwitch _swStartWin;
        private readonly Label _lblPwdBadge;
        private readonly Label _lblSaveStatus;
        private RectangleF _cardRect;
        private RectangleF _statusPillRect;

        private readonly List<RuleItem> _draftRules = new List<RuleItem>();
        private string _draftSalt;
        private string _draftHash;

        public SettingsForm(BossAppContext ctx)
        {
            _ctx = ctx;
            AppConfig cfg = ctx.Config;
            for (int i = 0; i < cfg.Rules.Count; i++)
            {
                RuleItem r = cfg.Rules[i];
                _draftRules.Add(new RuleItem { Type = r.Type, Value = r.Value, Note = r.Note });
            }
            _draftSalt = cfg.PasswordSalt;
            _draftHash = cfg.PasswordHash;

            Text = "CClbj";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(416, 428);

            // Header bar (draggable)
            Label lblTitle = new Label
            {
                Text = "CClbj",
                Font = Glass.MakeFont(11.5f, FontStyle.Bold),
                BackColor = Color.Transparent,
                ForeColor = Glass.Foreground,
                Bounds = new Rectangle(18, 12, 70, 24)
            };
            lblTitle.MouseDown += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Native.DragWindow(Handle); };

            _statusPillRect = new RectangleF(84f, 13f, 114f, 21f);

            GlassButton btnMin = new GlassButton { Variant = GlassButtonVariant.CircleMin, Bounds = new Rectangle(358, 16, 16, 16) };
            btnMin.Click += delegate { WindowState = FormWindowState.Minimized; };
            GlassButton btnClose = new GlassButton { Variant = GlassButtonVariant.CircleClose, Bounds = new Rectangle(382, 16, 16, 16) };
            btnClose.Click += delegate { Close(); };

            // Rounded frosted rules list with sleek thin scrollbar
            _list = new GlassRulesList { Bounds = new Rectangle(16, 46, 384, 140) };
            _list.DeleteRequested += delegate(object s, int idx)
            {
                if (idx >= 0 && idx < _draftRules.Count)
                {
                    _draftRules.RemoveAt(idx);
                    _list.SetRules(_draftRules);
                }
            };

            // Action pills below the list
            GlassButton btnRun = new GlassButton { Text = "+ 运行窗口", Variant = GlassButtonVariant.Filled, Bounds = new Rectangle(16, 194, 92, 28) };
            btnRun.Click += delegate { AddFromRunning(); };
            GlassButton btnExe = new GlassButton { Text = "+ EXE", Bounds = new Rectangle(114, 194, 62, 28) };
            btnExe.Click += delegate { AddFromExe(); };
            GlassButton btnTitle = new GlassButton { Text = "+ 标题", Bounds = new Rectangle(182, 194, 62, 28) };
            btnTitle.Click += delegate { AddFromTitle(); };
            GlassButton btnDel = new GlassButton { Text = "删除", Variant = GlassButtonVariant.DestructiveTint, Bounds = new Rectangle(340, 194, 60, 28) };
            btnDel.Click += delegate { DeleteSelectedRule(); };

            // Frosted inset grouped settings card (drawn in OnPaint)
            _cardRect = new RectangleF(16f, 232f, 384f, 144f);

            // Row 1: Hotkey + Auto-lock stepper
            Label lblHk = new Label { Text = "热键", Bounds = new Rectangle(28, 245, 34, 20), BackColor = Color.Transparent, ForeColor = Glass.Muted };
            _cbMod = new GlassPillSelect { Bounds = new Rectangle(62, 240, 86, 26) };
            _cbMod.Items.Add(new ModOption { Label = "Ctrl", Value = Native.MOD_CONTROL });
            _cbMod.Items.Add(new ModOption { Label = "Alt", Value = Native.MOD_ALT });
            _cbMod.Items.Add(new ModOption { Label = "Shift", Value = Native.MOD_SHIFT });
            _cbMod.Items.Add(new ModOption { Label = "Ctrl+Alt", Value = Native.MOD_CONTROL | Native.MOD_ALT });
            _cbMod.Items.Add(new ModOption { Label = "Ctrl+Shift", Value = Native.MOD_CONTROL | Native.MOD_SHIFT });
            _cbMod.Items.Add(new ModOption { Label = "Alt+Shift", Value = Native.MOD_ALT | Native.MOD_SHIFT });
            _cbMod.RebuildMenu();

            Label lblPlus = new Label { Text = "+", Bounds = new Rectangle(149, 244, 12, 20), BackColor = Color.Transparent, ForeColor = Glass.Muted, TextAlign = ContentAlignment.MiddleCenter };

            _cbKey = new GlassPillSelect { Bounds = new Rectangle(162, 240, 56, 26) };
            PopulateKeys(_cbKey);

            Label lblIdle = new Label { Text = "空闲", Bounds = new Rectangle(232, 245, 34, 20), BackColor = Color.Transparent, ForeColor = Glass.Muted };
            _swAutoLock = new IosSwitch { Location = new Point(264, 242), Checked = cfg.AutoLockEnabled };
            _stepperMin = new GlassStepper { Location = new Point(308, 241), Value = cfg.AutoLockMinutes };

            // Row 2: One-key launch shortcut (supports BOTH 1+1 while running AND 2+1 for cold-launch .lnk!)
            Label lblLaunch = new Label { Text = "启动", Bounds = new Rectangle(28, 281, 34, 20), BackColor = Color.Transparent, ForeColor = Glass.Muted };
            _cbLaunchMod = new GlassPillSelect { Bounds = new Rectangle(62, 276, 86, 26) };
            _cbLaunchMod.Items.Add(new ModOption { Label = "Ctrl", Value = Native.MOD_CONTROL });
            _cbLaunchMod.Items.Add(new ModOption { Label = "Alt", Value = Native.MOD_ALT });
            _cbLaunchMod.Items.Add(new ModOption { Label = "Shift", Value = Native.MOD_SHIFT });
            _cbLaunchMod.Items.Add(new ModOption { Label = "Ctrl+Alt", Value = Native.MOD_CONTROL | Native.MOD_ALT });
            _cbLaunchMod.Items.Add(new ModOption { Label = "Ctrl+Shift", Value = Native.MOD_CONTROL | Native.MOD_SHIFT });
            _cbLaunchMod.Items.Add(new ModOption { Label = "Alt+Shift", Value = Native.MOD_ALT | Native.MOD_SHIFT });
            _cbLaunchMod.RebuildMenu();

            Label lblLaunchPlus = new Label { Text = "+", Bounds = new Rectangle(149, 280, 12, 20), BackColor = Color.Transparent, ForeColor = Glass.Muted, TextAlign = ContentAlignment.MiddleCenter };

            _cbLaunchKey = new GlassPillSelect { Bounds = new Rectangle(162, 276, 56, 26) };
            PopulateKeys(_cbLaunchKey);

            Label lblLaunchTip = new Label { Text = "生成桌面快捷方式", Bounds = new Rectangle(232, 281, 110, 20), BackColor = Color.Transparent, ForeColor = Glass.Muted, TextAlign = ContentAlignment.MiddleRight };
            _swLaunch = new IosSwitch { Location = new Point(348, 278), Checked = cfg.LaunchShortcutEnabled };

            // Row 3: Password toggle + pills
            Label lblPwd = new Label { Text = "密码解锁", Bounds = new Rectangle(28, 317, 58, 20), BackColor = Color.Transparent, ForeColor = Glass.Foreground };
            _swPwd = new IosSwitch { Location = new Point(88, 314), Checked = cfg.RequirePassword };
            GlassButton btnSetPwd = new GlassButton { Text = "改密码", Bounds = new Rectangle(138, 312, 62, 25), Font = Glass.MakeFont(8.1f, FontStyle.Regular) };
            btnSetPwd.Click += delegate { OpenSetPassword(); };
            GlassButton btnClrPwd = new GlassButton { Text = "清除", Bounds = new Rectangle(206, 312, 50, 25), Font = Glass.MakeFont(8.1f, FontStyle.Regular) };
            btnClrPwd.Click += delegate
            {
                _draftSalt = string.Empty;
                _draftHash = string.Empty;
                _swPwd.Checked = false;
                UpdatePwdLabel();
            };
            _lblPwdBadge = new Label
            {
                Bounds = new Rectangle(266, 317, 120, 18),
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleRight,
                Font = Glass.MakeFont(8.0f, FontStyle.Regular)
            };

            // Row 4: Auto-start + hint
            Label lblAuto = new Label { Text = "开机自启", Bounds = new Rectangle(28, 350, 58, 20), BackColor = Color.Transparent, ForeColor = Glass.Foreground };
            _swStartWin = new IosSwitch { Location = new Point(88, 347), Checked = cfg.StartWithWindows || AutoStart.IsEnabled() };
            Label lblHint = new Label
            {
                Text = "关闭进托盘 · 空闲单位为分钟",
                Bounds = new Rectangle(200, 350, 186, 18),
                BackColor = Color.Transparent,
                ForeColor = Glass.Muted,
                TextAlign = ContentAlignment.MiddleRight,
                Font = Glass.MakeFont(7.8f, FontStyle.Regular)
            };

            // Bottom action bar
            _lblSaveStatus = new Label
            {
                Bounds = new Rectangle(18, 391, 144, 20),
                BackColor = Color.Transparent,
                ForeColor = Glass.OnGreen,
                Font = Glass.MakeFont(8.2f, FontStyle.Regular)
            };

            GlassButton btnRestore = new GlassButton { Text = "恢复", Bounds = new Rectangle(174, 386, 68, 30) };
            btnRestore.Click += delegate
            {
                List<HiddenEntry> st = Storage.LoadHiddenState();
                int n = WindowManager.RestoreAll(st);
                _lblSaveStatus.ForeColor = Glass.OnGreen;
                _lblSaveStatus.Text = string.Format("已恢复 {0} 个", n);
            };
            GlassButton btnLock = new GlassButton { Text = "锁定", Bounds = new Rectangle(248, 386, 68, 30) };
            btnLock.Click += delegate { SaveChanges(); _ctx.LockNow(true); };
            GlassButton btnSave = new GlassButton { Text = "保存", Variant = GlassButtonVariant.Filled, Bounds = new Rectangle(322, 386, 78, 30) };
            btnSave.Click += delegate { SaveChanges(); };

            Controls.AddRange(new Control[]
            {
                lblTitle, btnMin, btnClose,
                _list, btnRun, btnExe, btnTitle, btnDel,
                lblHk, _cbMod, lblPlus, _cbKey, lblIdle, _swAutoLock, _stepperMin,
                lblLaunch, _cbLaunchMod, lblLaunchPlus, _cbLaunchKey, lblLaunchTip, _swLaunch,
                lblPwd, _swPwd, btnSetPwd, btnClrPwd, _lblPwdBadge,
                lblAuto, _swStartWin, lblHint,
                _lblSaveStatus, btnRestore, btnLock, btnSave
            });

            SelectCombo(_cbMod, _cbKey, cfg.HotkeyModifiers, (Keys)cfg.HotkeyKey);
            SelectCombo(_cbLaunchMod, _cbLaunchKey, cfg.LaunchModifiers, (Keys)cfg.LaunchKey);
            _list.SetRules(_draftRules);
            UpdatePwdLabel();
        }

        private static void PopulateKeys(GlassPillSelect cb)
        {
            for (char c = 'A'; c <= 'Z'; c++)
                cb.Items.Add(new KeyOption { Label = c.ToString(), Key = (Keys)Enum.Parse(typeof(Keys), c.ToString()) });
            for (int d = 0; d <= 9; d++)
                cb.Items.Add(new KeyOption { Label = d.ToString(), Key = (Keys)Enum.Parse(typeof(Keys), "D" + d.ToString()) });
            for (int f = 1; f <= 12; f++)
                cb.Items.Add(new KeyOption { Label = "F" + f.ToString(), Key = (Keys)Enum.Parse(typeof(Keys), "F" + f.ToString()) });
            cb.RebuildMenu();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            Glass.SetHighQuality(g);

            // Hotkey status capsule pill in header
            Color pillBg = _ctx.HotkeyOk ? Color.FromArgb(30, 52, 199, 89) : Color.FromArgb(34, 255, 56, 60);
            Color pillFg = _ctx.HotkeyOk ? Color.FromArgb(24, 150, 58) : Glass.Destructive;
            Glass.PaintPill(g, _statusPillRect, pillBg, pillFg, _ctx.HotkeyStatus, Glass.MakeFont(7.8f, FontStyle.Bold), false);

            // Inset grouped frosted settings card
            Glass.PaintGlassCard(g, _cardRect, 16f, true);

            // Crisp iOS hairline dividers inside the card
            using (Pen sep = new Pen(Glass.Separator, 0.85f))
            {
                g.DrawLine(sep, _cardRect.X + 14f, _cardRect.Y + 36f, _cardRect.Right - 14f, _cardRect.Y + 36f);
                g.DrawLine(sep, _cardRect.X + 14f, _cardRect.Y + 72f, _cardRect.Right - 14f, _cardRect.Y + 72f);
                g.DrawLine(sep, _cardRect.X + 14f, _cardRect.Y + 108f, _cardRect.Right - 14f, _cardRect.Y + 108f);
            }
        }

        private static void SelectCombo(GlassPillSelect cbMod, GlassPillSelect cbKey, uint mods, Keys key)
        {
            cbMod.SelectedIndex = 0;
            for (int i = 0; i < cbMod.Items.Count; i++)
            {
                ModOption o = (ModOption)cbMod.Items[i];
                if (o.Value == mods) { cbMod.SelectedIndex = i; break; }
            }
            cbKey.SelectedIndex = 0;
            for (int i = 0; i < cbKey.Items.Count; i++)
            {
                KeyOption o = (KeyOption)cbKey.Items[i];
                if (o.Key == key) { cbKey.SelectedIndex = i; break; }
            }
        }

        private void AddRuleUnique(RuleItem rule)
        {
            for (int i = 0; i < _draftRules.Count; i++)
            {
                if (string.Equals(_draftRules[i].Type, rule.Type, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(_draftRules[i].Value, rule.Value, StringComparison.OrdinalIgnoreCase))
                    return;
            }
            _draftRules.Add(rule);
        }

        private void AddFromRunning()
        {
            using (RunningWindowsDialog dlg = new RunningWindowsDialog())
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    for (int i = 0; i < dlg.SelectedRules.Count; i++) AddRuleUnique(dlg.SelectedRules[i]);
                    _list.SetRules(_draftRules);
                }
            }
        }

        private void AddFromExe()
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "选择要隐藏的程序 (.exe)";
                ofd.Filter = "应用程序 (*.exe)|*.exe";
                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    string procName = Path.GetFileNameWithoutExtension(ofd.FileName);
                    if (!string.IsNullOrEmpty(procName))
                    {
                        AddRuleUnique(new RuleItem { Type = "process", Value = procName, Note = ofd.FileName });
                        _list.SetRules(_draftRules);
                    }
                }
            }
        }

        private void AddFromTitle()
        {
            using (TitleRuleDialog dlg = new TitleRuleDialog())
            {
                if (dlg.ShowDialog(this) == DialogResult.OK && dlg.CreatedRule != null)
                {
                    AddRuleUnique(dlg.CreatedRule);
                    _list.SetRules(_draftRules);
                }
            }
        }

        private void DeleteSelectedRule()
        {
            int idx = _list.SelectedIndex;
            if (idx >= 0 && idx < _draftRules.Count)
            {
                _draftRules.RemoveAt(idx);
                _list.SetRules(_draftRules);
            }
        }

        private void OpenSetPassword()
        {
            using (SetPasswordDialog dlg = new SetPasswordDialog())
            {
                if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrEmpty(dlg.NewPassword))
                {
                    Crypto.HashPassword(dlg.NewPassword, out _draftSalt, out _draftHash);
                    _swPwd.Checked = true;
                    UpdatePwdLabel();
                }
            }
        }

        private void UpdatePwdLabel()
        {
            bool has = !string.IsNullOrEmpty(_draftSalt) && !string.IsNullOrEmpty(_draftHash);
            _lblPwdBadge.Text = has ? "✓ 已设密码" : "未设密码";
            _lblPwdBadge.ForeColor = has ? Color.FromArgb(24, 150, 58) : Glass.Muted;
        }

        private void SaveChanges()
        {
            if (_swPwd.Checked && (string.IsNullOrEmpty(_draftSalt) || string.IsNullOrEmpty(_draftHash)))
            {
                _lblSaveStatus.ForeColor = Glass.Destructive;
                _lblSaveStatus.Text = "请先点击改密码";
                return;
            }

            AppConfig updated = new AppConfig();
            updated.Rules = new List<RuleItem>();
            for (int i = 0; i < _draftRules.Count; i++)
            {
                RuleItem r = _draftRules[i];
                updated.Rules.Add(new RuleItem { Type = r.Type, Value = r.Value, Note = r.Note });
            }
            ModOption mod = _cbMod.SelectedItem as ModOption;
            KeyOption key = _cbKey.SelectedItem as KeyOption;
            ModOption lmod = _cbLaunchMod.SelectedItem as ModOption;
            KeyOption lkey = _cbLaunchKey.SelectedItem as KeyOption;
            updated.HotkeyModifiers = mod != null ? mod.Value : Native.MOD_ALT;
            updated.HotkeyKey = key != null ? (uint)key.Key : (uint)Keys.B;
            updated.LaunchShortcutEnabled = _swLaunch.Checked;
            updated.LaunchModifiers = lmod != null ? lmod.Value : (Native.MOD_CONTROL | Native.MOD_ALT);
            updated.LaunchKey = lkey != null ? (uint)lkey.Key : (uint)Keys.C;
            updated.AutoLockEnabled = _swAutoLock.Checked;
            updated.AutoLockMinutes = _stepperMin.Value;
            updated.RequirePassword = _swPwd.Checked;
            updated.PasswordSalt = _draftSalt;
            updated.PasswordHash = _draftHash;
            updated.StartWithWindows = _swStartWin.Checked;

            bool scOk = _ctx.SaveAndApply(updated);
            Invalidate();
            if (!_ctx.HotkeyOk)
            {
                _lblSaveStatus.ForeColor = Glass.Destructive;
                _lblSaveStatus.Text = "热键被占用";
            }
            else if (!scOk && updated.LaunchShortcutEnabled)
            {
                _lblSaveStatus.ForeColor = Glass.Destructive;
                _lblSaveStatus.Text = "快捷方式创建失败";
            }
            else if (updated.LaunchShortcutEnabled && !_ctx.LaunchHotkeyOk)
            {
                _lblSaveStatus.ForeColor = Glass.Destructive;
                _lblSaveStatus.Text = "启动键冲突/与热键重复";
            }
            else
            {
                _lblSaveStatus.ForeColor = Color.FromArgb(24, 150, 58);
                if (updated.LaunchShortcutEnabled)
                    _lblSaveStatus.Text = updated.IsLaunchHotkeyTwoModifiers() ? "已保存(支持冷启动)" : "已保存(运行中1+1生效)";
                else
                    _lblSaveStatus.Text = "已保存并生效";
            }
        }
    }

    static class Program
    {
        private const string MutexName = @"Local\MiniBossKey_SingleInstance";
        private const string ShowEventName = @"Local\MiniBossKey_ShowEvent";
        private static readonly uint ShowSettingsMsg = Native.RegisterWindowMessage("MiniBossKey_ShowSettings_2027");

        [STAThread]
        static void Main(string[] args)
        {
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool forceSettings = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = (args[i] ?? string.Empty).Trim().ToLowerInvariant();
                    if (a == "--settings" || a == "/settings" || a == "-settings")
                        forceSettings = true;
                }
            }

            bool createdNew;
            EventWaitHandle showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    showEvent.Set();
                    Native.PostMessage(Native.HWND_BROADCAST, ShowSettingsMsg, IntPtr.Zero, IntPtr.Zero);
                    showEvent.Dispose();
                    return;
                }
                using (showEvent)
                {
                    BossAppContext ctx = new BossAppContext(ShowSettingsMsg, forceSettings, showEvent);
                    Application.Run(ctx);
                }
            }
        }
    }
}
