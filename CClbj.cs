using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Net;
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
    static class AppInfo
    {
        public const string Name = "CClbj";
        public const string Version = "1.3.0";
        public const string RepoUrl = "https://github.com/jiabirc6/CClbj";
        public const string ReleasesUrl = "https://github.com/jiabirc6/CClbj/releases/latest";
        public const string LatestApiUrl = "https://api.github.com/repos/jiabirc6/CClbj/releases/latest";
    }

    [DataContract]
    class GitHubAsset
    {
        [DataMember(Name = "name")] public string Name { get; set; }
        [DataMember(Name = "browser_download_url")] public string DownloadUrl { get; set; }
        [DataMember(Name = "size")] public long Size { get; set; }
    }

    [DataContract]
    class GitHubRelease
    {
        [DataMember(Name = "tag_name")] public string TagName { get; set; }
        [DataMember(Name = "html_url")] public string HtmlUrl { get; set; }
        [DataMember(Name = "body")] public string Body { get; set; }
        [DataMember(Name = "assets")] public List<GitHubAsset> Assets { get; set; }
    }

    class UpdateCheckResult
    {
        public bool Success;
        public bool HasUpdate;
        public string LatestVersion = string.Empty;
        public string DownloadUrl = string.Empty;
        public string PageUrl = AppInfo.ReleasesUrl;
        public string Notes = string.Empty;
        public string Error = string.Empty;
    }

    static class Updater
    {
        private static void EnsureTls12()
        {
            try
            {
                // 3072 = SecurityProtocolType.Tls12 (numeric for .NET 4.0 / C# 5 compat)
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            }
            catch { }
        }

        public static string NormalizeVersion(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return "0.0.0";
            string s = tag.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
            int dash = s.IndexOf('-');
            if (dash > 0) s = s.Substring(0, dash);
            return s.Trim();
        }

        public static int CompareVersions(string a, string b)
        {
            string[] pa = NormalizeVersion(a).Split('.');
            string[] pb = NormalizeVersion(b).Split('.');
            int max = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < max; i++)
            {
                int va = 0, vb = 0;
                if (i < pa.Length) int.TryParse(pa[i], out va);
                if (i < pb.Length) int.TryParse(pb[i], out vb);
                if (va != vb) return va.CompareTo(vb);
            }
            return 0;
        }

        public static UpdateCheckResult CheckLatest()
        {
            UpdateCheckResult result = new UpdateCheckResult();
            EnsureTls12();
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(AppInfo.LatestApiUrl);
                req.Method = "GET";
                req.Accept = "application/vnd.github+json";
                req.UserAgent = AppInfo.Name + "/" + AppInfo.Version;
                req.Timeout = 10000;
                req.ReadWriteTimeout = 10000;

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                {
                    DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(GitHubRelease));
                    GitHubRelease rel = (GitHubRelease)ser.ReadObject(s);
                    if (rel == null || string.IsNullOrEmpty(rel.TagName))
                    {
                        result.Error = "无法解析版本信息";
                        return result;
                    }
                    result.Success = true;
                    result.LatestVersion = NormalizeVersion(rel.TagName);
                    result.HasUpdate = CompareVersions(result.LatestVersion, AppInfo.Version) > 0;
                    result.PageUrl = !string.IsNullOrEmpty(rel.HtmlUrl) ? rel.HtmlUrl : AppInfo.ReleasesUrl;
                    result.Notes = string.IsNullOrEmpty(rel.Body) ? string.Empty : rel.Body.Trim();

                    if (rel.Assets != null)
                    {
                        for (int i = 0; i < rel.Assets.Count; i++)
                        {
                            GitHubAsset a = rel.Assets[i];
                            if (a != null && !string.IsNullOrEmpty(a.Name) && a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                            {
                                result.DownloadUrl = a.DownloadUrl;
                                break;
                            }
                        }
                    }
                }
            }
            catch (WebException ex)
            {
                HttpWebResponse hr = ex.Response as HttpWebResponse;
                if (hr != null && (int)hr.StatusCode == 403)
                    result.Error = "GitHub 接口限流，请稍后再试或点击前往下载";
                else
                    result.Error = "网络连接失败，请检查网络或代理";
            }
            catch (Exception ex)
            {
                result.Error = "检查失败：" + ex.Message;
            }
            return result;
        }

        public static string DownloadUpdate(string url, Action<int> onProgress, out string error)
        {
            error = null;
            EnsureTls12();
            string exePath = Application.ExecutablePath;
            string tmpPath = exePath + ".update.tmp";
            try
            {
                if (File.Exists(tmpPath)) File.Delete(tmpPath);
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.UserAgent = AppInfo.Name + "/" + AppInfo.Version;
                req.AllowAutoRedirect = true;
                req.Timeout = 15000;
                req.ReadWriteTimeout = 30000;

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream input = resp.GetResponseStream())
                using (FileStream output = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    long total = resp.ContentLength;
                    long readTotal = 0;
                    byte[] buf = new byte[16384];
                    int read;
                    int lastPct = -1;
                    while ((read = input.Read(buf, 0, buf.Length)) > 0)
                    {
                        output.Write(buf, 0, read);
                        readTotal += read;
                        if (total > 0 && onProgress != null)
                        {
                            int pct = (int)Math.Min(100, (readTotal * 100) / total);
                            if (pct != lastPct)
                            {
                                lastPct = pct;
                                onProgress(pct);
                            }
                        }
                    }
                }

                // Sanity check: must be a real PE executable (> 50 KB and MZ header)
                FileInfo fi = new FileInfo(tmpPath);
                if (!fi.Exists || fi.Length < 51200)
                {
                    try { File.Delete(tmpPath); } catch { }
                    error = "下载文件不完整，请重试或手动下载";
                    return null;
                }
                using (FileStream fs = new FileStream(tmpPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fs.ReadByte() != 0x4D || fs.ReadByte() != 0x5A)
                    {
                        try { fs.Close(); File.Delete(tmpPath); } catch { }
                        error = "下载内容不是有效的 EXE 文件";
                        return null;
                    }
                }
                return tmpPath;
            }
            catch (Exception ex)
            {
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                error = "下载失败：" + ex.Message;
                return null;
            }
        }

        public static bool LaunchReplaceScript(string tmpPath, string targetExePath, int currentPid, out string error)
        {
            error = null;
            try
            {
                string batPath = Path.Combine(Path.GetTempPath(), "cclbj_update_" + currentPid + ".bat");
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("@echo off");
                sb.AppendLine("setlocal");
                sb.AppendLine("set \"SRC=" + tmpPath + "\"");
                sb.AppendLine("set \"DST=" + targetExePath + "\"");
                sb.AppendLine("set /a tries=0");
                sb.AppendLine(":waitpid");
                sb.AppendLine("tasklist /FI \"PID eq " + currentPid + "\" 2>nul | find /I \"" + currentPid + "\" >nul");
                sb.AppendLine("if errorlevel 1 goto replace");
                sb.AppendLine("set /a tries+=1");
                sb.AppendLine("if %tries% GEQ 20 goto replace");
                sb.AppendLine("ping -n 2 127.0.0.1 >nul");
                sb.AppendLine("goto waitpid");
                sb.AppendLine(":replace");
                sb.AppendLine("set /a mtries=0");
                sb.AppendLine(":moveloop");
                sb.AppendLine("move /y \"%SRC%\" \"%DST%\" >nul 2>&1");
                sb.AppendLine("if not errorlevel 1 goto launch");
                sb.AppendLine("set /a mtries+=1");
                sb.AppendLine("if %mtries% GEQ 15 goto cleanup");
                sb.AppendLine("ping -n 2 127.0.0.1 >nul");
                sb.AppendLine("goto moveloop");
                sb.AppendLine(":launch");
                sb.AppendLine("start \"\" \"%DST%\" --settings");
                sb.AppendLine(":cleanup");
                sb.AppendLine("del \"%~f0\" >nul 2>&1");

                File.WriteAllText(batPath, sb.ToString(), Encoding.Default);

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "cmd.exe";
                psi.Arguments = "/c \"" + batPath + "\"";
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                error = "启动更新脚本失败：" + ex.Message;
                return false;
            }
        }

        public static void OpenUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch { }
        }
    }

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
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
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
        public const int SW_RESTORE = 9;
        public const uint GW_OWNER = 4;
        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_APPWINDOW = 0x00040000;
        public const int WS_EX_TOOLWINDOW = 0x00000080;

        public const int VK_MBUTTON = 0x04;
        public const int VK_XBUTTON1 = 0x05;
        public const int VK_XBUTTON2 = 0x06;
        public const int VK_CONTROL = 0x11;
        public const int VK_MENU = 0x12;

        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_NOREPEAT = 0x4000;

        public static void ApplyRoundCorners(Form f, int fallbackRadius)
        {
            try
            {
                // Sync Win11 immersive dark mode frame attribute
                int useDark = Glass.IsDark ? 1 : 0;
                DwmSetWindowAttribute(f.Handle, 20, ref useDark, sizeof(int));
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

    // Native Windows Core Audio master mute control (zero external dependencies)
    static class AudioControl
    {
        [ComImport]
        [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorCom { }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int NotImpl1();
            [PreserveSig]
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
        }

        [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig]
            int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        }

        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            int RegisterControlChangeNotify(IntPtr pNotify);
            int UnregisterControlChangeNotify(IntPtr pNotify);
            int GetChannelCount(out int pnChannelCount);
            int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
            int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
            int GetMasterVolumeLevel(out float pfLevelDB);
            int GetMasterVolumeLevelScalar(out float pfLevel);
            int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
            int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
            int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
            int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
            [PreserveSig]
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
            [PreserveSig]
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        private static IAudioEndpointVolume GetVolumeInterface()
        {
            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                if (enumerator.GetDefaultAudioEndpoint(0, 0, out device) != 0 || device == null)
                    return null;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object obj;
                if (device.Activate(ref iid, 23, IntPtr.Zero, out obj) != 0)
                    return null;
                return obj as IAudioEndpointVolume;
            }
            catch { return null; }
            finally
            {
                if (device != null) try { Marshal.ReleaseComObject(device); } catch { }
                if (enumerator != null) try { Marshal.ReleaseComObject(enumerator); } catch { }
            }
        }

        public static bool GetMasterMute(out bool muted)
        {
            muted = false;
            IAudioEndpointVolume vol = GetVolumeInterface();
            if (vol == null) return false;
            try
            {
                return vol.GetMute(out muted) == 0;
            }
            catch { return false; }
            finally
            {
                try { Marshal.ReleaseComObject(vol); } catch { }
            }
        }

        public static bool SetMasterMute(bool mute)
        {
            IAudioEndpointVolume vol = GetVolumeInterface();
            if (vol == null) return false;
            try
            {
                Guid ctx = Guid.Empty;
                return vol.SetMute(mute, ref ctx) == 0;
            }
            catch { return false; }
            finally
            {
                try { Marshal.ReleaseComObject(vol); } catch { }
            }
        }
    }

    static class Crypto
    {
        private const int SaltSize = 16;
        private const int HashSize = 32;
        public const int LegacyIterations = 10000;
        public const int CurrentIterations = 100000;

        public static void HashPassword(string password, out string saltBase64, out string hashBase64, out int iterations)
        {
            iterations = CurrentIterations;
            byte[] salt = new byte[SaltSize];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
                rng.GetBytes(salt);
            using (Rfc2898DeriveBytes pbkdf2 = new Rfc2898DeriveBytes(password, salt, iterations))
            {
                byte[] hash = pbkdf2.GetBytes(HashSize);
                saltBase64 = Convert.ToBase64String(salt);
                hashBase64 = Convert.ToBase64String(hash);
            }
        }

        public static bool VerifyPassword(string password, string saltBase64, string hashBase64, int iterations)
        {
            if (string.IsNullOrEmpty(saltBase64) || string.IsNullOrEmpty(hashBase64))
                return false;
            int rounds = iterations > 0 ? iterations : LegacyIterations;
            try
            {
                byte[] salt = Convert.FromBase64String(saltBase64);
                byte[] expected = Convert.FromBase64String(hashBase64);
                using (Rfc2898DeriveBytes pbkdf2 = new Rfc2898DeriveBytes(password ?? string.Empty, salt, rounds))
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
        [DataMember] public int PasswordIterations { get; set; }
        [DataMember] public bool StartWithWindows { get; set; }
        [DataMember] public bool MuteOnLock { get; set; }
        [DataMember] public string DecoyProcess { get; set; }
        [DataMember] public string QuickTrigger { get; set; }
        [DataMember] public bool TempHideEnabled { get; set; }
        [DataMember] public string ThemeMode { get; set; }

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
            cfg.PasswordIterations = Crypto.CurrentIterations;
            cfg.StartWithWindows = false;
            cfg.MuteOnLock = false;
            cfg.DecoyProcess = string.Empty;
            cfg.QuickTrigger = "none";
            cfg.TempHideEnabled = true;
            cfg.ThemeMode = "system";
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
            // Keep existing configs without PasswordIterations compatible with legacy 10,000 rounds
            if (PasswordIterations <= 0) PasswordIterations = Crypto.LegacyIterations;
            if (DecoyProcess == null) DecoyProcess = string.Empty;
            if (string.IsNullOrEmpty(QuickTrigger)) QuickTrigger = "none";
            if (ThemeMode != "light" && ThemeMode != "dark" && ThemeMode != "system") ThemeMode = "system";
        }

        public bool HasPassword()
        {
            return !string.IsNullOrEmpty(PasswordSalt) && !string.IsNullOrEmpty(PasswordHash);
        }

        public string FormatHotkey()
        {
            List<string> parts = new List<string>();
            if ((HotkeyModifiers & Native.MOD_CONTROL) != 0) parts.Add("Ctrl");
            if ((HotkeyModifiers & Native.MOD_ALT) != 0) parts.Add("Alt");
            if ((HotkeyModifiers & Native.MOD_SHIFT) != 0) parts.Add("Shift");
            parts.Add(((Keys)HotkeyKey).ToString());
            return string.Join(" + ", parts.ToArray());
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
        [DataMember] public bool MutedByBoss { get; set; }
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
            // Atomic replacement so a failure/power loss never destroys the existing file
            if (File.Exists(path))
                File.Replace(tmp, path, null);
            else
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

        public static HiddenState LoadHiddenStateFull()
        {
            HiddenState st = LoadJson<HiddenState>(HiddenStatePath);
            if (st == null) st = new HiddenState();
            if (st.Entries == null) st.Entries = new List<HiddenEntry>();
            return st;
        }

        public static List<HiddenEntry> LoadHiddenState()
        {
            return LoadHiddenStateFull().Entries;
        }

        public static void SaveHiddenState(List<HiddenEntry> entries)
        {
            SaveHiddenState(entries, false);
        }

        public static void SaveHiddenState(List<HiddenEntry> entries, bool mutedByBoss)
        {
            try
            {
                if ((entries == null || entries.Count == 0) && !mutedByBoss)
                {
                    if (File.Exists(HiddenStatePath)) File.Delete(HiddenStatePath);
                    return;
                }
                HiddenState st = new HiddenState();
                st.Entries = entries ?? new List<HiddenEntry>();
                st.MutedByBoss = mutedByBoss;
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

        private static readonly HashSet<string> IgnoredProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "TextInputHost", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "LockApp"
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
                if (string.IsNullOrEmpty(pname) || IgnoredProcesses.Contains(pname)) return true;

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

        public static int HideMatchingWindows(List<RuleItem> rules, List<HiddenEntry> hidden, out List<string> blockedProcesses)
        {
            blockedProcesses = new List<string>();
            if (rules == null || rules.Count == 0) return 0;

            HashSet<long> alreadyHidden = new HashSet<long>();
            for (int i = 0; i < hidden.Count; i++) alreadyHidden.Add(hidden[i].Hwnd);
            HashSet<string> blockedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            int newlyHidden = 0;
            bool stateChanged = false;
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
                if (string.IsNullOrEmpty(pname) || IgnoredProcesses.Contains(pname)) return true;

                WindowInfo info = new WindowInfo();
                info.Hwnd = hWnd;
                info.ProcessId = pid;
                info.ProcessName = pname;
                info.Title = Native.GetText(hWnd);

                if (MatchesAnyRule(info, rules))
                {
                    Native.ShowWindow(hWnd, Native.SW_HIDE);
                    // Verify UIPI actually allowed hiding the window
                    if (Native.IsWindowVisible(hWnd))
                    {
                        blockedSet.Add(pname);
                        return true;
                    }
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
                        stateChanged = true;
                    }
                    newlyHidden++;
                }
                return true;
            }, IntPtr.Zero);

            if (blockedSet.Count > 0) blockedProcesses.AddRange(blockedSet);
            if (stateChanged) Storage.SaveHiddenState(hidden);
            return newlyHidden;
        }

        public static bool HideSingleWindow(IntPtr hWnd, List<HiddenEntry> hidden, bool mutedByBoss, out string hiddenName)
        {
            hiddenName = string.Empty;
            if (hWnd == IntPtr.Zero || !IsCandidateWindow(hWnd, false)) return false;

            uint pid;
            Native.GetWindowThreadProcessId(hWnd, out pid);
            string pname = GetProcessNameSafe(pid);
            if (string.IsNullOrEmpty(pname)) return false;

            string title = Native.GetText(hWnd);
            Native.ShowWindow(hWnd, Native.SW_HIDE);
            if (Native.IsWindowVisible(hWnd)) return false;

            long key = hWnd.ToInt64();
            bool exists = false;
            for (int i = 0; i < hidden.Count; i++)
            {
                if (hidden[i].Hwnd == key) { exists = true; break; }
            }
            if (!exists)
            {
                HiddenEntry entry = new HiddenEntry();
                entry.Hwnd = key;
                entry.ProcessId = pid;
                entry.ProcessName = pname;
                entry.Title = title;
                entry.HiddenAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                hidden.Add(entry);
                Storage.SaveHiddenState(hidden, mutedByBoss);
            }
            hiddenName = string.IsNullOrEmpty(title) ? pname : pname;
            return true;
        }

        public static void ActivateDecoyProcess(string processName)
        {
            if (string.IsNullOrWhiteSpace(processName)) return;
            string target = processName.Trim();
            if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                target = target.Substring(0, target.Length - 4);

            IntPtr found = IntPtr.Zero;
            Native.EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsCandidateWindow(hWnd, true)) return true;
                uint pid;
                Native.GetWindowThreadProcessId(hWnd, out pid);
                string pname = GetProcessNameSafe(pid);
                if (string.Equals(pname, target, StringComparison.OrdinalIgnoreCase))
                {
                    found = hWnd;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            if (found != IntPtr.Zero)
            {
                try
                {
                    if (Native.IsIconic(found)) Native.ShowWindow(found, Native.SW_RESTORE);
                    Native.SetForegroundWindow(found);
                }
                catch { }
            }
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

    // Faithful visual language derived from 0kzh/glisse (iOS 26 Liquid Glass light & dark tokens)
    static class Glass
    {
        public static bool IsDark { get; private set; }
        public static string CurrentThemeMode { get; private set; }
        private static float _dpiScale = 0f;

        public static float DpiScale
        {
            get
            {
                if (_dpiScale <= 0f)
                {
                    try
                    {
                        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                            _dpiScale = Math.Max(1.0f, g.DpiX / 96f);
                    }
                    catch { _dpiScale = 1.0f; }
                }
                return _dpiScale;
            }
        }

        public static int S(int px) { return (int)Math.Round(px * DpiScale); }
        public static float Sf(float px) { return px * DpiScale; }

        static Glass()
        {
            CurrentThemeMode = "system";
            IsDark = IsSystemDark();
        }

        public static bool IsSystemDark()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val is int) return ((int)val) == 0;
                    }
                }
            }
            catch { }
            return false;
        }

        public static void ApplyTheme(string mode)
        {
            if (mode != "light" && mode != "dark") mode = "system";
            CurrentThemeMode = mode;
            IsDark = (mode == "dark") || (mode == "system" && IsSystemDark());
        }

        public static Color Foreground { get { return IsDark ? Color.FromArgb(238, 244, 247, 255) : Color.FromArgb(228, 12, 14, 22); } }
        public static Color Muted { get { return IsDark ? Color.FromArgb(165, 198, 204, 222) : Color.FromArgb(156, 60, 60, 67); } }
        public static Color Surface { get { return IsDark ? Color.FromArgb(22, 25, 36) : Color.FromArgb(236, 244, 255); } }
        public static Color CardFill { get { return IsDark ? Color.FromArgb(168, 36, 40, 56) : Color.FromArgb(178, 255, 255, 255); } }
        public static Color CardFillHover { get { return IsDark ? Color.FromArgb(196, 48, 53, 72) : Color.FromArgb(215, 255, 255, 255); } }
        public static Color Separator { get { return IsDark ? Color.FromArgb(44, 255, 255, 255) : Color.FromArgb(38, 60, 60, 67); } }
        public static Color Edge { get { return IsDark ? Color.FromArgb(52, 0, 0, 0) : Color.FromArgb(24, 0, 0, 0); } }
        public static Color TrackOff { get { return IsDark ? Color.FromArgb(90, 120, 124, 144) : Color.FromArgb(62, 60, 60, 67); } }
        public static readonly Color OnGreen = Color.FromArgb(52, 199, 89);             // #34c759 (--lg-on)
        public static Color OnGreenText { get { return IsDark ? Color.FromArgb(72, 222, 112) : Color.FromArgb(24, 150, 58); } }
        public static readonly Color FillBlue = Color.FromArgb(0, 136, 255);            // #0088ff (--lg-fill)
        public static readonly Color FillBlueHover = Color.FromArgb(22, 150, 255);
        public static readonly Color FillBlueDown = Color.FromArgb(0, 114, 220);
        public static readonly Color Destructive = Color.FromArgb(255, 56, 60);         // #ff383c (--lg-destructive)
        public static readonly Color Purple = Color.FromArgb(175, 82, 222);             // iOS purple for title badge
        public static Color ScrollThumb { get { return IsDark ? Color.FromArgb(115, 210, 216, 236) : Color.FromArgb(88, 60, 60, 67); } }
        public static Color ScrollThumbHover { get { return IsDark ? Color.FromArgb(175, 225, 232, 248) : Color.FromArgb(140, 60, 60, 67); } }
        public static Color InputBack { get { return IsDark ? Color.FromArgb(255, 34, 38, 52) : Color.FromArgb(248, 250, 255); } }
        public static Color MenuBack { get { return IsDark ? Color.FromArgb(255, 32, 36, 48) : Color.FromArgb(248, 250, 254); } }

        private static readonly Dictionary<int, Font> FontCache = new Dictionary<int, Font>();
        private static Icon _cachedAppIcon;
        private static bool _appIconLoaded;

        public static Icon AppIcon
        {
            get
            {
                if (!_appIconLoaded)
                {
                    _appIconLoaded = true;
                    try { _cachedAppIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
                    catch { _cachedAppIcon = null; }
                }
                return _cachedAppIcon;
            }
        }

        public static Font MakeFont(float size, FontStyle style)
        {
            int key = ((int)Math.Round(size * 100f) << 4) | ((int)style & 0xF);
            lock (FontCache)
            {
                Font f;
                if (!FontCache.TryGetValue(key, out f))
                {
                    f = new Font("Microsoft YaHei UI", size, style, GraphicsUnit.Point);
                    FontCache[key] = f;
                }
                return f;
            }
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
            if (IsDark)
            {
                using (LinearGradientBrush baseGrad = new LinearGradientBrush(
                    rect,
                    Color.FromArgb(18, 22, 34),
                    Color.FromArgb(25, 21, 38),
                    125f))
                {
                    g.FillRectangle(baseGrad, rect);
                }

                PaintGlowOrb(g, w * 0.14f, h * 0.10f, Math.Max(w, h) * 0.58f, Color.FromArgb(72, 36, 108, 224));
                PaintGlowOrb(g, w * 0.90f, h * 0.22f, Math.Max(w, h) * 0.52f, Color.FromArgb(68, 124, 68, 218));
                PaintGlowOrb(g, w * 0.78f, h * 0.92f, Math.Max(w, h) * 0.55f, Color.FromArgb(56, 26, 154, 146));
                PaintGlowOrb(g, w * 0.12f, h * 0.88f, Math.Max(w, h) * 0.48f, Color.FromArgb(48, 168, 72, 128));

                using (GraphicsPath border = RoundedRect(new RectangleF(0.6f, 0.6f, w - 1.2f, h - 1.2f), 8f))
                using (Pen rim = new Pen(Color.FromArgb(42, 255, 255, 255), 1.0f))
                using (Pen outer = new Pen(Color.FromArgb(90, 0, 0, 0), 0.8f))
                {
                    g.DrawPath(rim, border);
                    g.DrawPath(outer, border);
                }
                return;
            }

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
                using (SolidBrush sb = new SolidBrush(IsDark ? Color.FromArgb(54, 0, 0, 0) : Color.FromArgb(18, 22, 36, 60)))
                    g.FillPath(sb, sp);
            }

            using (GraphicsPath path = RoundedRect(rect, radius))
            {
                Color cTop = IsDark ? Color.FromArgb(175, 42, 46, 64) : Color.FromArgb(204, 255, 255, 255);
                Color cBot = IsDark ? Color.FromArgb(148, 28, 32, 46) : Color.FromArgb(148, 255, 255, 255);
                using (LinearGradientBrush fill = new LinearGradientBrush(rect, cTop, cBot, 90f))
                {
                    g.FillPath(fill, path);
                }

                // Specular top-to-bottom rim highlight characteristic of Liquid Glass
                Color rTop = IsDark ? Color.FromArgb(52, 255, 255, 255) : Color.FromArgb(235, 255, 255, 255);
                Color rBot = IsDark ? Color.FromArgb(14, 255, 255, 255) : Color.FromArgb(85, 255, 255, 255);
                using (LinearGradientBrush rimGrad = new LinearGradientBrush(rect, rTop, rBot, 90f))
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
                    using (Icon tmp = Icon.FromHandle(hIcon))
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
                    Color top, bot, shineC, edgeC;
                    if (Glass.IsDark)
                    {
                        top = _down ? Color.FromArgb(196, 54, 60, 82) : (_hover ? Color.FromArgb(210, 68, 76, 102) : Color.FromArgb(182, 52, 58, 78));
                        bot = _down ? Color.FromArgb(182, 42, 46, 64) : (_hover ? Color.FromArgb(192, 54, 60, 82) : Color.FromArgb(164, 38, 43, 60));
                        shineC = Color.FromArgb(42, 255, 255, 255);
                        edgeC = Color.FromArgb(65, 0, 0, 0);
                    }
                    else
                    {
                        top = _down ? Color.FromArgb(212, 224, 232, 242) : (_hover ? Color.FromArgb(236, 255, 255, 255) : Color.FromArgb(196, 255, 255, 255));
                        bot = _down ? Color.FromArgb(192, 215, 224, 238) : (_hover ? Color.FromArgb(204, 246, 248, 254) : Color.FromArgb(156, 248, 250, 255));
                        shineC = Color.FromArgb(215, 255, 255, 255);
                        edgeC = Color.FromArgb(26, 0, 0, 0);
                    }
                    using (LinearGradientBrush fill = new LinearGradientBrush(r, top, bot, 90f))
                        g.FillPath(fill, path);
                    using (Pen shine = new Pen(shineC, 1.0f))
                    {
                        RectangleF ir = new RectangleF(r.X + 0.8f, r.Y + 0.8f, r.Width - 1.6f, r.Height - 1.6f);
                        using (GraphicsPath ip = Glass.RoundedRect(ir, Math.Max(1f, rad - 0.8f)))
                            g.DrawPath(shine, ip);
                    }
                    using (Pen edge = new Pen(edgeC, 0.85f))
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

        protected override void Dispose(bool disposing)
        {
            if (disposing && _menu != null) _menu.Dispose();
            base.Dispose(disposing);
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
            _menu.BackColor = Glass.MenuBack;
            _menu.ForeColor = Glass.Foreground;
            for (int i = 0; i < _menu.Items.Count; i++)
            {
                ToolStripMenuItem mi = _menu.Items[i] as ToolStripMenuItem;
                if (mi != null)
                {
                    mi.Checked = (i == _selectedIndex);
                    mi.BackColor = Glass.MenuBack;
                    mi.ForeColor = Glass.Foreground;
                }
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
                Color bg = Glass.IsDark
                    ? (_hover ? Color.FromArgb(210, 66, 72, 98) : Color.FromArgb(182, 50, 56, 76))
                    : (_hover ? Color.FromArgb(236, 255, 255, 255) : Color.FromArgb(196, 255, 255, 255));
                Color rimC = Glass.IsDark ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(215, 255, 255, 255);
                Color edgeC = Glass.IsDark ? Color.FromArgb(65, 0, 0, 0) : Color.FromArgb(26, 0, 0, 0);
                using (SolidBrush b = new SolidBrush(bg)) g.FillPath(b, path);
                using (Pen rim = new Pen(rimC, 1.0f)) g.DrawPath(rim, path);
                using (Pen edge = new Pen(edgeC, 0.85f)) g.DrawPath(edge, path);
            }

            string text = SelectedItem != null ? SelectedItem.ToString() : string.Empty;
            TextRenderer.DrawText(g, text, Font, new Rectangle(Glass.S(10), 0, Math.Max(0, Width - Glass.S(26)), Height),
                Glass.Foreground, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            // Subtle chevron
            float cx = Width - Glass.Sf(13f), cy = Height * 0.5f;
            float cw = Glass.Sf(3f), ch1 = Glass.Sf(1.5f), ch2 = Glass.Sf(1.8f);
            using (Pen ch = new Pen(Glass.Muted, Glass.Sf(1.4f)))
            {
                g.DrawLine(ch, cx - cw, cy - ch1, cx, cy + ch2);
                g.DrawLine(ch, cx, cy + ch2, cx + cw, cy - ch1);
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
            int pw = Glass.S(25);
            int part = e.X < pw ? 1 : (e.X > Width - pw ? 2 : 0);
            if (part != _hoverPart) { _hoverPart = part; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { _hoverPart = 0; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int pw = Glass.S(25);
            if (e.X < pw) Value = _value - 1;
            else if (e.X > Width - pw) Value = _value + 1;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Glass.SetHighQuality(g);
            int pw = Glass.S(25);
            int sepX = Glass.S(24);
            int sepPad = Glass.S(6);
            RectangleF r = new RectangleF(1f, 1f, Width - 2.2f, Height - 2.2f);
            using (GraphicsPath path = Glass.RoundedRect(r, r.Height * 0.5f))
            {
                Color bg = Glass.IsDark ? Color.FromArgb(182, 50, 56, 76) : Color.FromArgb(198, 255, 255, 255);
                Color hoverBg = Glass.IsDark ? Color.FromArgb(32, 255, 255, 255) : Color.FromArgb(24, 0, 0, 0);
                using (SolidBrush b = new SolidBrush(bg))
                    g.FillPath(b, path);
                if (_hoverPart == 1)
                {
                    g.SetClip(path);
                    using (SolidBrush hb = new SolidBrush(hoverBg))
                        g.FillRectangle(hb, 0, 0, pw, Height);
                    g.ResetClip();
                }
                else if (_hoverPart == 2)
                {
                    g.SetClip(path);
                    using (SolidBrush hb = new SolidBrush(hoverBg))
                        g.FillRectangle(hb, Width - pw, 0, pw, Height);
                    g.ResetClip();
                }
                using (Pen rim = new Pen(Glass.IsDark ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(215, 255, 255, 255), 1.0f)) g.DrawPath(rim, path);
                using (Pen edge = new Pen(Glass.IsDark ? Color.FromArgb(65, 0, 0, 0) : Color.FromArgb(26, 0, 0, 0), 0.85f)) g.DrawPath(edge, path);
            }

            using (Pen sep = new Pen(Glass.Separator, 1.0f))
            {
                g.DrawLine(sep, sepX, sepPad, sepX, Height - sepPad);
                g.DrawLine(sep, Width - sepX, sepPad, Width - sepX, Height - sepPad);
            }

            TextRenderer.DrawText(g, "−", Font, new Rectangle(1, -1, sepX - 1, Height), Glass.Foreground,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, _value.ToString(), Glass.MakeFont(8.5f, FontStyle.Regular),
                new Rectangle(sepX, 0, Width - sepX * 2, Height), Glass.Foreground,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, "+", Font, new Rectangle(Width - sepX, -1, sepX - 1, Height), Glass.Foreground,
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
            Inner.BackColor = Glass.InputBack;
            Inner.ForeColor = Glass.Foreground;
            Inner.Font = Glass.MakeFont(9.0f, FontStyle.Regular);
            Inner.GotFocus += delegate { Invalidate(); };
            Inner.LostFocus += delegate { Invalidate(); };
            Controls.Add(Inner);
        }

        public void SyncTheme()
        {
            Inner.BackColor = Glass.InputBack;
            Inner.ForeColor = Glass.Foreground;
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            int padX = Glass.S(12);
            Inner.Location = new Point(padX, Math.Max(Glass.S(4), (Height - Inner.PreferredHeight) / 2));
            Inner.Width = Math.Max(Glass.S(20), Width - padX * 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Glass.SetHighQuality(g);
            RectangleF r = new RectangleF(1f, 1f, Width - 2.2f, Height - 2.2f);
            using (GraphicsPath path = Glass.RoundedRect(r, r.Height * 0.5f))
            {
                using (SolidBrush b = new SolidBrush(Glass.InputBack))
                    g.FillPath(b, path);
                Color idleEdge = Glass.IsDark ? Color.FromArgb(46, 255, 255, 255) : Color.FromArgb(30, 0, 0, 0);
                using (Pen edge = new Pen(Inner.Focused ? Glass.FillBlue : idleEdge, Inner.Focused ? 1.4f : 0.9f))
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
        private int RowHeight { get { return Glass.S(32); } }

        public event EventHandler<int> DeleteRequested;

        public GlassRulesList()
        {
            Cursor = Cursors.Default;
            Font = Glass.MakeFont(8.8f, FontStyle.Regular);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _tip != null) _tip.Dispose();
            base.Dispose(disposing);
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
            return Math.Max(0, content - (Height - Glass.S(8)));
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
            float trackTop = Glass.Sf(8f), trackH = Height - Glass.Sf(16f);
            float content = _rules.Count * RowHeight;
            float thumbH = Math.Max(Glass.Sf(22f), trackH * ((Height - Glass.Sf(8f)) / content));
            float thumbY = trackTop + (trackH - thumbH) * ((float)_scrollOffset / max);
            return new RectangleF(Width - Glass.Sf(8f), thumbY, Glass.Sf(4f), thumbH);
        }

        private RectangleF GetDeleteRect(int rowIdx)
        {
            int y = Glass.S(4) + rowIdx * RowHeight - _scrollOffset;
            return new RectangleF(Width - Glass.Sf(34f), y + Glass.Sf(6f), Glass.Sf(20f), Glass.Sf(20f));
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            _scrollOffset -= Math.Sign(e.Delta) * Glass.S(28);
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
                float trackH = Math.Max(1f, (Height - Glass.Sf(16f)) - thumb.Height);
                float delta = (e.Y - _dragStartY) / trackH * max;
                _scrollOffset = (int)(_dragStartScroll + delta);
                ClampScroll();
                Invalidate();
                return;
            }

            int pad = Glass.S(4);
            int idx = (e.Y - pad + _scrollOffset) / RowHeight;
            if (e.Y < pad || e.Y > Height - pad || idx < 0 || idx >= _rules.Count) idx = -1;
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
            float hitPad = Glass.Sf(5f);
            if (!thumb.IsEmpty && new RectangleF(thumb.X - hitPad, thumb.Y, thumb.Width + hitPad * 2f, thumb.Height).Contains(e.Location))
            {
                _draggingThumb = true;
                _dragStartY = e.Y;
                _dragStartScroll = _scrollOffset;
                return;
            }

            int pad = Glass.S(4);
            int idx = (e.Y - pad + _scrollOffset) / RowHeight;
            if (e.Y >= pad && e.Y <= Height - pad && idx >= 0 && idx < _rules.Count)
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
            Glass.PaintGlassCard(g, card, Glass.Sf(15f), true);

            if (_rules.Count == 0)
            {
                TextRenderer.DrawText(g, "暂无隐藏名单，点击下方按钮添加",
                    Glass.MakeFont(8.5f, FontStyle.Regular),
                    new Rectangle(0, 0, Width, Height),
                    Glass.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }

            int pad = Glass.S(4);
            using (GraphicsPath clip = Glass.RoundedRect(new RectangleF(Glass.Sf(2f), pad, Width - Glass.Sf(4f), Height - pad * 2), Glass.Sf(13f)))
            {
                g.SetClip(clip);
                for (int i = 0; i < _rules.Count; i++)
                {
                    int y = pad + i * RowHeight - _scrollOffset;
                    if (y + RowHeight < 0 || y > Height) continue;

                    RectangleF row = new RectangleF(Glass.Sf(5f), y + 1f, Width - Glass.Sf(18f), RowHeight - 2f);
                    if (i == _selectedIndex)
                    {
                        using (GraphicsPath rp = Glass.RoundedRect(row, Glass.Sf(9f)))
                        using (SolidBrush sb = new SolidBrush(Color.FromArgb(30, 0, 136, 255)))
                            g.FillPath(sb, rp);
                    }
                    else if (i == _hoverIndex)
                    {
                        using (GraphicsPath rp = Glass.RoundedRect(row, Glass.Sf(9f)))
                        using (SolidBrush hb = new SolidBrush(Glass.IsDark ? Color.FromArgb(22, 255, 255, 255) : Color.FromArgb(14, 0, 0, 0)))
                            g.FillPath(hb, rp);
                    }

                    RuleItem r = _rules[i];
                    bool isTitle = string.Equals(r.Type, "title", StringComparison.OrdinalIgnoreCase);
                    Color badgeBg = isTitle ? Color.FromArgb(34, 175, 82, 222) : Color.FromArgb(28, 0, 136, 255);
                    Color badgeFg = isTitle ? Glass.Purple : Glass.FillBlue;
                    RectangleF badge = new RectangleF(Glass.Sf(10f), y + Glass.Sf(6f), Glass.Sf(40f), Glass.Sf(19f));
                    Glass.PaintPill(g, badge, badgeBg, badgeFg, isTitle ? "标题" : "进程", Glass.MakeFont(7.6f, FontStyle.Bold), false);

                    string text = r.Value;
                    if (!string.IsNullOrEmpty(r.Note) && r.Note.Length <= 14 && r.Note.IndexOf(':') < 0)
                        text = string.Format("{0}  ·  {1}", r.Value, r.Note);

                    Rectangle textRect = new Rectangle(Glass.S(58), y, Width - Glass.S(96), RowHeight);
                    TextRenderer.DrawText(g, text, Font, textRect, Glass.Foreground,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

                    // Subtle inline delete pill on hover/select
                    if (i == _hoverIndex || i == _selectedIndex)
                    {
                        RectangleF dr = GetDeleteRect(i);
                        using (SolidBrush db = new SolidBrush(_hoverDelete && i == _hoverIndex ? Color.FromArgb(52, 255, 56, 60) : Color.FromArgb(18, 60, 60, 67)))
                            g.FillEllipse(db, dr);
                        using (Pen dp = new Pen(_hoverDelete && i == _hoverIndex ? Glass.Destructive : Glass.Muted, Glass.Sf(1.4f)))
                        {
                            float cx = dr.X + dr.Width * 0.5f, cy = dr.Y + dr.Height * 0.5f, cr = Glass.Sf(3f);
                            g.DrawLine(dp, cx - cr, cy - cr, cx + cr, cy + cr);
                            g.DrawLine(dp, cx + cr, cy - cr, cx - cr, cy + cr);
                        }
                    }

                    // Hairline inset separator
                    if (i < _rules.Count - 1)
                    {
                        using (Pen sep = new Pen(Glass.Separator, 0.8f))
                            g.DrawLine(sep, Glass.S(58), y + RowHeight - 0.5f, Width - Glass.S(18), y + RowHeight - 0.5f);
                    }
                }
                g.ResetClip();
            }

            // Ultra-thin rounded translucent iOS scrollbar pill
            RectangleF thumb = GetThumbRect();
            if (!thumb.IsEmpty)
            {
                using (GraphicsPath tp = Glass.RoundedRect(thumb, Glass.Sf(2f)))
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
        private int RowHeight { get { return Glass.S(36); } }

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
            return Math.Max(0, _wins.Count * RowHeight - (Height - Glass.S(8)));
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
            _scrollOffset -= Math.Sign(e.Delta) * Glass.S(32);
            ClampScroll();
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int pad = Glass.S(4);
            int idx = (e.Y - pad + _scrollOffset) / RowHeight;
            if (e.Y < pad || e.Y > Height - pad || idx < 0 || idx >= _wins.Count) idx = -1;
            if (idx != _hoverIndex) { _hoverIndex = idx; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { _hoverIndex = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int pad = Glass.S(4);
            int idx = (e.Y - pad + _scrollOffset) / RowHeight;
            if (e.Y >= pad && e.Y <= Height - pad && idx >= 0 && idx < _wins.Count)
            {
                if (!_checked.Remove(idx)) _checked.Add(idx);
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Glass.SetHighQuality(g);
            Glass.PaintGlassCard(g, new RectangleF(1f, 1f, Width - 2.2f, Height - 2.2f), Glass.Sf(15f), true);

            int pad = Glass.S(4);
            using (GraphicsPath clip = Glass.RoundedRect(new RectangleF(Glass.Sf(2f), pad, Width - Glass.Sf(4f), Height - pad * 2), Glass.Sf(13f)))
            {
                g.SetClip(clip);
                for (int i = 0; i < _wins.Count; i++)
                {
                    int y = pad + i * RowHeight - _scrollOffset;
                    if (y + RowHeight < 0 || y > Height) continue;
                    bool isChecked = _checked.Contains(i);

                    if (isChecked || i == _hoverIndex)
                    {
                        using (GraphicsPath rp = Glass.RoundedRect(new RectangleF(Glass.Sf(5f), y + Glass.Sf(2f), Width - Glass.Sf(18f), RowHeight - Glass.Sf(4f)), Glass.Sf(9f)))
                        using (SolidBrush b = new SolidBrush(isChecked ? Color.FromArgb(30, 0, 136, 255) : (Glass.IsDark ? Color.FromArgb(22, 255, 255, 255) : Color.FromArgb(14, 0, 0, 0))))
                            g.FillPath(b, rp);
                    }

                    // Circular iOS checkbox
                    float cbSize = Glass.Sf(18f);
                    RectangleF cb = new RectangleF(Glass.Sf(12f), y + Glass.Sf(9f), cbSize, cbSize);
                    if (isChecked)
                    {
                        using (SolidBrush fb = new SolidBrush(Glass.FillBlue)) g.FillEllipse(fb, cb);
                        using (Pen ck = new Pen(Color.White, Glass.Sf(1.8f)))
                        {
                            g.DrawLine(ck, cb.X + Glass.Sf(4.5f), cb.Y + Glass.Sf(9f), cb.X + Glass.Sf(7.5f), cb.Y + Glass.Sf(12.2f));
                            g.DrawLine(ck, cb.X + Glass.Sf(7.5f), cb.Y + Glass.Sf(12.2f), cb.X + Glass.Sf(13.2f), cb.Y + Glass.Sf(5.8f));
                        }
                    }
                    else
                    {
                        using (Pen cp = new Pen(Glass.IsDark ? Color.FromArgb(115, 200, 206, 224) : Color.FromArgb(90, 60, 60, 67), Glass.Sf(1.3f))) g.DrawEllipse(cp, cb);
                    }

                    WindowInfo w = _wins[i];
                    TextRenderer.DrawText(g, w.ProcessName, Glass.MakeFont(8.4f, FontStyle.Bold),
                        new Rectangle(Glass.S(38), y + Glass.S(2), Width - Glass.S(58), Glass.S(17)), Glass.Foreground,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                    TextRenderer.DrawText(g, w.Title, Glass.MakeFont(7.7f, FontStyle.Regular),
                        new Rectangle(Glass.S(38), y + Glass.S(17), Width - Glass.S(58), Glass.S(16)), Glass.Muted,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

                    if (i < _wins.Count - 1)
                    {
                        using (Pen sep = new Pen(Glass.Separator, 0.8f))
                            g.DrawLine(sep, Glass.S(38), y + RowHeight - 0.5f, Width - Glass.S(18), y + RowHeight - 0.5f);
                    }
                }
                g.ResetClip();
            }

            int max = MaxScroll();
            if (max > 0)
            {
                float trackH = Height - Glass.Sf(16f);
                float content = _wins.Count * RowHeight;
                float thumbH = Math.Max(Glass.Sf(22f), trackH * ((Height - Glass.Sf(8f)) / content));
                float thumbY = Glass.Sf(8f) + (trackH - thumbH) * ((float)_scrollOffset / max);
                using (GraphicsPath tp = Glass.RoundedRect(new RectangleF(Width - Glass.Sf(8f), thumbY, Glass.Sf(4f), thumbH), Glass.Sf(2f)))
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
            using (SolidBrush wb = new SolidBrush(Glass.IsDark ? Color.FromArgb(220, 68, 76, 102) : Color.White))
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
        public event Action<int> HotkeyPressed;

        public MsgHostForm()
        {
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
                Action<int> h = HotkeyPressed;
                if (h != null) h(m.WParam.ToInt32());
                return;
            }
            base.WndProc(ref m);
        }
    }

    class BossAppContext : ApplicationContext
    {
        private const int HotkeyId = 0x2027;
        private const int TempHideHotkeyId = 0x2028;
        private readonly MsgHostForm _host;
        private readonly EventWaitHandle _showEvent;
        private readonly Thread _showWaitThread;
        private volatile bool _exiting;
        private readonly NotifyIcon _tray;
        private readonly ToolStripMenuItem _miToggleLock;
        private readonly ToolStripMenuItem _miPause;
        private readonly ToolStripMenuItem _miSettings;
        private readonly ToolStripMenuItem _miRestore;
        private readonly ToolStripMenuItem _miAbout;
        private readonly ToolStripMenuItem _miExit;
        private readonly System.Windows.Forms.Timer _idleTimer;
        private readonly System.Windows.Forms.Timer _sweepTimer;
        private readonly System.Windows.Forms.Timer _quickTriggerTimer;

        private AppConfig _config;
        private List<HiddenEntry> _hidden;
        private bool _mutedByBoss;
        private bool _locked;
        private bool _paused;
        private bool _hotkeyOk;
        private string _hotkeyStatus = string.Empty;
        private SettingsForm _settingsForm;
        private AboutDialog _aboutDialog;
        private UnlockDialog _unlockDialog;
        private DateTime _unlockBlockedUntil = DateTime.MinValue;
        private bool _cleanedUp;

        // Lightweight quick-trigger state (zero global hooks)
        private bool _qtPrevDown;
        private DateTime _qtLastTapAt = DateTime.MinValue;
        private DateTime _qtCooldownUntil = DateTime.MinValue;

        public BossAppContext(bool openSettingsOnStart, EventWaitHandle showEvent)
        {
            _config = Storage.LoadConfig();
            Glass.ApplyTheme(_config.ThemeMode);
            HiddenState savedState = Storage.LoadHiddenStateFull();
            _hidden = savedState.Entries;
            _mutedByBoss = savedState.MutedByBoss;
            _showEvent = showEvent;

            // Keep autostart registry path synced if the exe was moved
            if (_config.StartWithWindows) AutoStart.Apply(true);

            _host = new MsgHostForm();
            _host.HotkeyPressed += OnHotkeyPressed;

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
            menu.BackColor = Glass.MenuBack;
            menu.ForeColor = Glass.Foreground;
            menu.Font = Glass.MakeFont(9.0f, FontStyle.Regular);

            _miToggleLock = new ToolStripMenuItem("立即锁定", null, delegate { ToggleLock(); });
            _miToggleLock.Font = Glass.MakeFont(9.0f, FontStyle.Bold);
            _miPause = new ToolStripMenuItem("暂停自动锁定", null, delegate { TogglePause(); });
            _miSettings = new ToolStripMenuItem("设置...", null, delegate { OpenSettingsWithAuth(); });
            _miRestore = new ToolStripMenuItem("恢复所有隐藏窗口", null, delegate { ManualRestoreAll(); });
            _miAbout = new ToolStripMenuItem("关于 / 检查更新...", null, delegate { OpenAbout(); });
            _miExit = new ToolStripMenuItem("退出并恢复窗口", null, delegate { ExitWithAuth(); });

            menu.Items.Add(_miToggleLock);
            menu.Items.Add(_miPause);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_miSettings);
            menu.Items.Add(_miRestore);
            menu.Items.Add(_miAbout);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_miExit);

            _tray = new NotifyIcon();
            _tray.ContextMenuStrip = menu;
            _tray.Visible = true;
            _tray.DoubleClick += delegate { OpenSettingsWithAuth(); };

            ApplyHotkey();
            UpdateTrayAppearance();

            if (_hidden.Count > 0 || _mutedByBoss)
            {
                int recovered = WindowManager.RestoreAll(_hidden);
                RestoreAudioIfNeeded();
                if (recovered > 0)
                    _tray.ShowBalloonTip(3000, "CClbj", string.Format("检测到上次异常退出，已自动恢复 {0} 个窗口。", recovered), ToolTipIcon.Info);
            }

            _idleTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _idleTimer.Tick += OnIdleTick;
            _idleTimer.Start();

            _sweepTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _sweepTimer.Tick += OnSweepTick;

            _quickTriggerTimer = new System.Windows.Forms.Timer { Interval = 35 };
            _quickTriggerTimer.Tick += OnQuickTriggerTick;
            SyncQuickTriggerTimer();

            SystemEvents.SessionEnding += OnSessionEnding;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

            if (_config.Rules.Count == 0 || openSettingsOnStart) BeginOpenSettings();
        }

        public AppConfig Config { get { return _config; } }
        public bool HotkeyOk { get { return _hotkeyOk; } }
        public string HotkeyStatus { get { return _hotkeyStatus; } }

        private void OnSessionEnding(object sender, SessionEndingEventArgs e) { CleanupAndRestore(); }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (_config.ThemeMode == "system" && _host.IsHandleCreated && !_host.IsDisposed)
            {
                try { _host.BeginInvoke((Action)delegate { ApplyThemeAndRefresh("system"); }); }
                catch { }
            }
        }

        public void ApplyThemeAndRefresh(string mode)
        {
            Glass.ApplyTheme(mode);
            if (_tray != null && _tray.ContextMenuStrip != null)
            {
                _tray.ContextMenuStrip.BackColor = Glass.MenuBack;
                _tray.ContextMenuStrip.ForeColor = Glass.Foreground;
            }
            if (_settingsForm != null && !_settingsForm.IsDisposed) _settingsForm.RefreshTheme();
            if (_aboutDialog != null && !_aboutDialog.IsDisposed) _aboutDialog.RefreshTheme();
        }

        public void SaveAndApply(AppConfig updated)
        {
            _config = updated;
            _config.Normalize();
            Storage.SaveConfig(_config);
            AutoStart.Apply(_config.StartWithWindows);
            ApplyThemeAndRefresh(_config.ThemeMode);
            ApplyHotkey();
            SyncQuickTriggerTimer();
            UpdateTrayAppearance();
        }

        private void ApplyHotkey()
        {
            Native.UnregisterHotKey(_host.Handle, HotkeyId);
            Native.UnregisterHotKey(_host.Handle, TempHideHotkeyId);
            uint mods = _config.HotkeyModifiers | Native.MOD_NOREPEAT;
            _hotkeyOk = Native.RegisterHotKey(_host.Handle, HotkeyId, mods, _config.HotkeyKey);
            _hotkeyStatus = _hotkeyOk ? ("● " + _config.FormatHotkey()) : ("● 冲突 " + _config.FormatHotkey());
            if (_config.TempHideEnabled)
            {
                Native.RegisterHotKey(_host.Handle, TempHideHotkeyId,
                    Native.MOD_ALT | Native.MOD_SHIFT | Native.MOD_NOREPEAT, (uint)Keys.H);
            }
        }

        private void SyncQuickTriggerTimer()
        {
            _qtPrevDown = false;
            _qtLastTapAt = DateTime.MinValue;
            bool need = !string.IsNullOrEmpty(_config.QuickTrigger) && _config.QuickTrigger != "none";
            if (need) _quickTriggerTimer.Start();
            else _quickTriggerTimer.Stop();
        }

        private void OnQuickTriggerTick(object sender, EventArgs e)
        {
            string mode = _config.QuickTrigger;
            if (string.IsNullOrEmpty(mode) || mode == "none") return;
            if (DateTime.Now < _qtCooldownUntil) return;

            int vk = 0;
            bool isDoubleTap = false;
            if (mode == "mouse_x1") vk = Native.VK_XBUTTON1;
            else if (mode == "mouse_x2") vk = Native.VK_XBUTTON2;
            else if (mode == "mouse_middle") vk = Native.VK_MBUTTON;
            else if (mode == "double_ctrl") { vk = Native.VK_CONTROL; isDoubleTap = true; }
            else if (mode == "double_alt") { vk = Native.VK_MENU; isDoubleTap = true; }
            if (vk == 0) return;

            bool down = (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
            if (!isDoubleTap)
            {
                if (down && !_qtPrevDown)
                {
                    _qtPrevDown = true;
                    _qtCooldownUntil = DateTime.Now.AddMilliseconds(400);
                    ToggleLock();
                    return;
                }
                _qtPrevDown = down;
            }
            else
            {
                if (down && !_qtPrevDown)
                {
                    DateTime now = DateTime.Now;
                    double elapsed = (now - _qtLastTapAt).TotalMilliseconds;
                    if (elapsed >= 60 && elapsed <= 380)
                    {
                        _qtLastTapAt = DateTime.MinValue;
                        _qtCooldownUntil = now.AddMilliseconds(500);
                        _qtPrevDown = true;
                        ToggleLock();
                        return;
                    }
                    _qtLastTapAt = now;
                }
                _qtPrevDown = down;
            }
        }

        private void RestoreAudioIfNeeded()
        {
            if (_mutedByBoss)
            {
                AudioControl.SetMasterMute(false);
                _mutedByBoss = false;
                Storage.SaveHiddenState(_hidden, false);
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
            // Hide tray icon completely while locked so CClbj cannot be seen or opened from the taskbar
            _tray.Visible = !_locked;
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
            List<string> blocked;
            WindowManager.HideMatchingWindows(_config.Rules, _hidden, out blocked);
        }

        private void OnHotkeyPressed(int id)
        {
            if (id == TempHideHotkeyId) TempHideCurrentWindow();
            else ToggleLock();
        }

        private void TempHideCurrentWindow()
        {
            if (_locked) return;
            IntPtr fg = Native.GetForegroundWindow();
            string name;
            if (WindowManager.HideSingleWindow(fg, _hidden, _mutedByBoss, out name))
            {
                UpdateTrayAppearance();
                if (_tray.Visible)
                    _tray.ShowBalloonTip(1800, "CClbj", "已临时隐藏：" + name + "（按恢复或主热键找回）", ToolTipIcon.Info);
            }
        }

        public void ToggleLock()
        {
            if (!_locked) LockNow(true);
            else TryUnlock();
        }

        public void LockNow(bool showHintIfEmpty)
        {
            if (_config.Rules.Count == 0)
            {
                if (showHintIfEmpty && _tray.Visible)
                    _tray.ShowBalloonTip(2500, "CClbj", "还没有添加要隐藏的应用，请先打开设置添加。", ToolTipIcon.Warning);
                return;
            }
            bool hasQuickTrigger = !string.IsNullOrEmpty(_config.QuickTrigger) && _config.QuickTrigger != "none";
            if (!_hotkeyOk && !hasQuickTrigger)
            {
                if (showHintIfEmpty && _tray.Visible)
                    _tray.ShowBalloonTip(3000, "CClbj", "当前热键被占用，锁定后将无法解锁，请先在设置中更换热键。", ToolTipIcon.Warning);
                return;
            }
            if (_settingsForm != null && !_settingsForm.IsDisposed) _settingsForm.Hide();
            if (_aboutDialog != null && !_aboutDialog.IsDisposed) _aboutDialog.Hide();

            if (_config.MuteOnLock)
            {
                bool alreadyMuted;
                if (AudioControl.GetMasterMute(out alreadyMuted) && !alreadyMuted)
                {
                    if (AudioControl.SetMasterMute(true))
                        _mutedByBoss = true;
                }
            }

            List<string> blocked;
            WindowManager.HideMatchingWindows(_config.Rules, _hidden, out blocked);
            if (_mutedByBoss) Storage.SaveHiddenState(_hidden, true);
            if (!string.IsNullOrEmpty(_config.DecoyProcess))
                WindowManager.ActivateDecoyProcess(_config.DecoyProcess);

            _locked = true;
            _sweepTimer.Start();
            UpdateTrayAppearance();
        }

        private bool VerifyPasswordIfNeeded()
        {
            if (!_config.RequirePassword || !_config.HasPassword()) return true;
            if (DateTime.Now < _unlockBlockedUntil)
            {
                if (_tray.Visible)
                    _tray.ShowBalloonTip(2000, "CClbj", "尝试过多，请 5 秒后再试。", ToolTipIcon.None);
                return false;
            }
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
                    _unlockBlockedUntil = DateTime.Now.AddSeconds(5);
                    if (_tray.Visible)
                        _tray.ShowBalloonTip(2000, "CClbj", "尝试过多，请 5 秒后再试。", ToolTipIcon.None);
                    return false;
                }
                return res == DialogResult.OK;
            }
        }

        private void TryUnlock()
        {
            if (!VerifyPasswordIfNeeded()) return;
            _sweepTimer.Stop();
            _locked = false;
            WindowManager.RestoreAll(_hidden);
            RestoreAudioIfNeeded();
            UpdateTrayAppearance();
        }

        private void TogglePause() { _paused = !_paused; UpdateTrayAppearance(); }

        public int RestoreFromSettings()
        {
            _sweepTimer.Stop();
            _locked = false;
            int count = WindowManager.RestoreAll(_hidden);
            RestoreAudioIfNeeded();
            UpdateTrayAppearance();
            return count;
        }

        private void ManualRestoreAll()
        {
            if (_locked) { TryUnlock(); return; }
            int count = WindowManager.RestoreAll(_hidden);
            RestoreAudioIfNeeded();
            UpdateTrayAppearance();
            _tray.ShowBalloonTip(2000, "CClbj", string.Format("已恢复 {0} 个窗口。", count), ToolTipIcon.Info);
        }

        private void OpenSettingsWithAuth()
        {
            // While locked, disallow opening the UI from tray or relaunch; unlock via hotkey only
            if (_locked) return;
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

        public void OpenAbout()
        {
            if (_aboutDialog != null && !_aboutDialog.IsDisposed)
            {
                _aboutDialog.Show();
                _aboutDialog.BringToFront();
                _aboutDialog.Activate();
                return;
            }
            _aboutDialog = new AboutDialog(this);
            _aboutDialog.FormClosed += delegate { _aboutDialog = null; };
            _aboutDialog.Show();
            _aboutDialog.Activate();
        }

        public void BeginHotUpdate(string tmpPath)
        {
            string err;
            if (!Updater.LaunchReplaceScript(tmpPath, Application.ExecutablePath, Process.GetCurrentProcess().Id, out err))
            {
                MessageBox.Show(err, "CClbj 更新", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (_aboutDialog != null && !_aboutDialog.IsDisposed) _aboutDialog.Close();
            if (_settingsForm != null && !_settingsForm.IsDisposed) _settingsForm.Close();
            CleanupAndRestore();
            ExitThread();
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
            try { _idleTimer.Stop(); _idleTimer.Dispose(); } catch { }
            try { _sweepTimer.Stop(); _sweepTimer.Dispose(); } catch { }
            try { _quickTriggerTimer.Stop(); _quickTriggerTimer.Dispose(); } catch { }
            try { Native.UnregisterHotKey(_host.Handle, HotkeyId); } catch { }
            try { Native.UnregisterHotKey(_host.Handle, TempHideHotkeyId); } catch { }
            try { WindowManager.RestoreAll(_hidden); } catch { }
            try { RestoreAudioIfNeeded(); } catch { }
            try { if (_tray.ContextMenuStrip != null) _tray.ContextMenuStrip.Dispose(); } catch { }
            try { _tray.Visible = false; _tray.Dispose(); } catch { }
            try { _host.Dispose(); } catch { }
            try { SystemEvents.SessionEnding -= OnSessionEnding; } catch { }
            try { SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged; } catch { }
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
            BackColor = Glass.Surface;
            if (Glass.AppIcon != null) Icon = Glass.AppIcon;
        }

        public virtual void RefreshTheme()
        {
            ForeColor = Glass.Foreground;
            BackColor = Glass.Surface;
            if (IsHandleCreated) Native.ApplyRoundCorners(this, 20);
            RefreshChildTheme(this);
            Invalidate(true);
        }

        private static void RefreshChildTheme(Control parent)
        {
            for (int i = 0; i < parent.Controls.Count; i++)
            {
                Control c = parent.Controls[i];
                GlassInput gi = c as GlassInput;
                if (gi != null)
                {
                    gi.SyncTheme();
                }
                else if (c is Label)
                {
                    string tag = c.Tag as string;
                    if (tag == "muted") c.ForeColor = Glass.Muted;
                    else if (tag == "fg") c.ForeColor = Glass.Foreground;
                }
                c.Invalidate();
                if (c.Controls.Count > 0) RefreshChildTheme(c);
            }
        }

        protected void ApplyDpiScale()
        {
            if (Glass.DpiScale <= 1.01f) return;
            ClientSize = new Size(Glass.S(ClientSize.Width), Glass.S(ClientSize.Height));
            for (int i = 0; i < Controls.Count; i++)
            {
                Control c = Controls[i];
                c.Bounds = new Rectangle(Glass.S(c.Left), Glass.S(c.Top), Glass.S(c.Width), Glass.S(c.Height));
            }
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
            ApplyDpiScale();
            Shown += delegate { Native.SetForegroundWindow(Handle); _txtPwd.Inner.Focus(); };
        }

        private void CheckPassword()
        {
            if (Crypto.VerifyPassword(_txtPwd.Inner.Text, _config.PasswordSalt, _config.PasswordHash, _config.PasswordIterations))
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
            ApplyDpiScale();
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
            ApplyDpiScale();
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
            ApplyDpiScale();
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

    class ChoiceOption
    {
        public string Label { get; set; }
        public string Value { get; set; }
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
        private readonly GlassPillSelect _cbQuickTrigger;
        private readonly IosSwitch _swMute;
        private readonly GlassPillSelect _cbDecoy;
        private readonly IosSwitch _swTempHide;
        private readonly IosSwitch _swPwd;
        private readonly IosSwitch _swStartWin;
        private readonly GlassButton _btnTheme;
        private readonly Label _lblPwdBadge;
        private readonly Label _lblSaveStatus;
        private RectangleF _cardRect;
        private RectangleF _statusPillRect;

        private readonly List<RuleItem> _draftRules = new List<RuleItem>();
        private string _draftSalt;
        private string _draftHash;
        private int _draftIterations;
        private string _draftTheme;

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
            _draftIterations = cfg.PasswordIterations;
            _draftTheme = cfg.ThemeMode;

            Text = "CClbj";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(416, 456);

            // Header bar (draggable)
            Label lblTitle = new Label
            {
                Text = "CClbj",
                Tag = "fg",
                Font = Glass.MakeFont(11.5f, FontStyle.Bold),
                BackColor = Color.Transparent,
                ForeColor = Glass.Foreground,
                Bounds = new Rectangle(18, 12, 66, 24)
            };
            lblTitle.MouseDown += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Native.DragWindow(Handle); };

            _statusPillRect = new RectangleF(84f, 13f, 114f, 21f);

            _btnTheme = new GlassButton
            {
                Text = FormatThemeLabel(_draftTheme),
                Bounds = new Rectangle(286, 12, 62, 22),
                Font = Glass.MakeFont(7.6f, FontStyle.Regular)
            };
            _btnTheme.Click += delegate
            {
                if (_draftTheme == "system") _draftTheme = "dark";
                else if (_draftTheme == "dark") _draftTheme = "light";
                else _draftTheme = "system";
                _btnTheme.Text = FormatThemeLabel(_draftTheme);
                _ctx.ApplyThemeAndRefresh(_draftTheme);
            };

            GlassButton btnMin = new GlassButton { Variant = GlassButtonVariant.CircleMin, Bounds = new Rectangle(358, 16, 16, 16) };
            btnMin.Click += delegate { WindowState = FormWindowState.Minimized; };
            GlassButton btnClose = new GlassButton { Variant = GlassButtonVariant.CircleClose, Bounds = new Rectangle(382, 16, 16, 16) };
            btnClose.Click += delegate { Close(); };

            // Rounded frosted rules list with sleek thin scrollbar
            _list = new GlassRulesList { Bounds = new Rectangle(16, 46, 384, 132) };
            _list.DeleteRequested += delegate(object s, int idx)
            {
                if (idx >= 0 && idx < _draftRules.Count)
                {
                    _draftRules.RemoveAt(idx);
                    _list.SetRules(_draftRules);
                }
            };

            // Action pills below the list
            GlassButton btnRun = new GlassButton { Text = "+ 运行窗口", Variant = GlassButtonVariant.Filled, Bounds = new Rectangle(16, 186, 92, 28) };
            btnRun.Click += delegate { AddFromRunning(); };
            GlassButton btnExe = new GlassButton { Text = "+ EXE", Bounds = new Rectangle(114, 186, 62, 28) };
            btnExe.Click += delegate { AddFromExe(); };
            GlassButton btnTitle = new GlassButton { Text = "+ 标题", Bounds = new Rectangle(182, 186, 62, 28) };
            btnTitle.Click += delegate { AddFromTitle(); };
            GlassButton btnDel = new GlassButton { Text = "删除", Variant = GlassButtonVariant.DestructiveTint, Bounds = new Rectangle(340, 186, 60, 28) };
            btnDel.Click += delegate { DeleteSelectedRule(); };

            // Frosted inset grouped settings card (5 rows x 36px = 180px)
            _cardRect = new RectangleF(16f, 224f, 384f, 180f);

            // Row 1 (y=224..260): Hotkey + Auto-lock stepper
            Label lblHk = new Label { Text = "热键", Tag = "muted", Bounds = new Rectangle(28, 237, 34, 20), BackColor = Color.Transparent, ForeColor = Glass.Muted };
            _cbMod = new GlassPillSelect { Bounds = new Rectangle(62, 232, 86, 26) };
            _cbMod.Items.Add(new ModOption { Label = "Ctrl", Value = Native.MOD_CONTROL });
            _cbMod.Items.Add(new ModOption { Label = "Alt", Value = Native.MOD_ALT });
            _cbMod.Items.Add(new ModOption { Label = "Shift", Value = Native.MOD_SHIFT });
            _cbMod.Items.Add(new ModOption { Label = "Ctrl+Alt", Value = Native.MOD_CONTROL | Native.MOD_ALT });
            _cbMod.Items.Add(new ModOption { Label = "Ctrl+Shift", Value = Native.MOD_CONTROL | Native.MOD_SHIFT });
            _cbMod.Items.Add(new ModOption { Label = "Alt+Shift", Value = Native.MOD_ALT | Native.MOD_SHIFT });
            _cbMod.RebuildMenu();

            Label lblPlus = new Label { Text = "+", Tag = "muted", Bounds = new Rectangle(149, 236, 12, 20), BackColor = Color.Transparent, ForeColor = Glass.Muted, TextAlign = ContentAlignment.MiddleCenter };

            _cbKey = new GlassPillSelect { Bounds = new Rectangle(162, 232, 56, 26) };
            PopulateKeys(_cbKey);

            Label lblIdle = new Label { Text = "空闲", Tag = "muted", Bounds = new Rectangle(232, 237, 34, 20), BackColor = Color.Transparent, ForeColor = Glass.Muted };
            _swAutoLock = new IosSwitch { Location = new Point(264, 234), Checked = cfg.AutoLockEnabled };
            _stepperMin = new GlassStepper { Location = new Point(308, 233), Value = cfg.AutoLockMinutes };

            // Row 2 (y=260..296): Quick Trigger + Mute on Lock
            Label lblQt = new Label { Text = "快触发", Tag = "muted", Bounds = new Rectangle(28, 273, 44, 20), BackColor = Color.Transparent, ForeColor = Glass.Muted };
            _cbQuickTrigger = new GlassPillSelect { Bounds = new Rectangle(74, 268, 122, 26) };
            _cbQuickTrigger.Items.Add(new ChoiceOption { Label = "关闭", Value = "none" });
            _cbQuickTrigger.Items.Add(new ChoiceOption { Label = "鼠标侧键 1", Value = "mouse_x1" });
            _cbQuickTrigger.Items.Add(new ChoiceOption { Label = "鼠标侧键 2", Value = "mouse_x2" });
            _cbQuickTrigger.Items.Add(new ChoiceOption { Label = "鼠标中键", Value = "mouse_middle" });
            _cbQuickTrigger.Items.Add(new ChoiceOption { Label = "双击 Ctrl", Value = "double_ctrl" });
            _cbQuickTrigger.Items.Add(new ChoiceOption { Label = "双击 Alt", Value = "double_alt" });
            _cbQuickTrigger.RebuildMenu();

            Label lblMute = new Label { Text = "锁定静音", Tag = "fg", Bounds = new Rectangle(278, 273, 58, 20), BackColor = Color.Transparent, ForeColor = Glass.Foreground };
            _swMute = new IosSwitch { Location = new Point(346, 270), Checked = cfg.MuteOnLock };

            // Row 3 (y=296..332): Decoy Work Window + Temp Hide Current Window
            Label lblDecoy = new Label { Text = "伪装窗", Tag = "muted", Bounds = new Rectangle(28, 309, 44, 20), BackColor = Color.Transparent, ForeColor = Glass.Muted };
            _cbDecoy = new GlassPillSelect { Bounds = new Rectangle(74, 304, 122, 26) };
            PopulateDecoyChoices(_cbDecoy, cfg.DecoyProcess);

            Label lblTempHide = new Label { Text = "临藏 Alt+Shift+H", Tag = "fg", Bounds = new Rectangle(232, 309, 108, 20), BackColor = Color.Transparent, ForeColor = Glass.Foreground, Font = Glass.MakeFont(8.0f, FontStyle.Regular) };
            _swTempHide = new IosSwitch { Location = new Point(346, 306), Checked = cfg.TempHideEnabled };

            // Row 4 (y=332..368): Password toggle + pills
            Label lblPwd = new Label { Text = "密码解锁", Tag = "fg", Bounds = new Rectangle(28, 345, 58, 20), BackColor = Color.Transparent, ForeColor = Glass.Foreground };
            _swPwd = new IosSwitch { Location = new Point(88, 342), Checked = cfg.RequirePassword };
            GlassButton btnSetPwd = new GlassButton { Text = "改密码", Bounds = new Rectangle(138, 340, 62, 25), Font = Glass.MakeFont(8.1f, FontStyle.Regular) };
            btnSetPwd.Click += delegate { OpenSetPassword(); };
            GlassButton btnClrPwd = new GlassButton { Text = "清除", Bounds = new Rectangle(206, 340, 50, 25), Font = Glass.MakeFont(8.1f, FontStyle.Regular) };
            btnClrPwd.Click += delegate
            {
                _draftSalt = string.Empty;
                _draftHash = string.Empty;
                _swPwd.Checked = false;
                UpdatePwdLabel();
            };
            _lblPwdBadge = new Label
            {
                Bounds = new Rectangle(266, 345, 120, 18),
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleRight,
                Font = Glass.MakeFont(8.0f, FontStyle.Regular)
            };

            // Row 5 (y=368..404): Auto-start + hint
            Label lblAuto = new Label { Text = "开机自启", Tag = "fg", Bounds = new Rectangle(28, 380, 58, 20), BackColor = Color.Transparent, ForeColor = Glass.Foreground };
            _swStartWin = new IosSwitch { Location = new Point(88, 377), Checked = cfg.StartWithWindows || AutoStart.IsEnabled() };
            Label lblHint = new Label
            {
                Text = "同热键锁/解 · 空闲单位为分钟",
                Tag = "muted",
                Bounds = new Rectangle(200, 380, 186, 18),
                BackColor = Color.Transparent,
                ForeColor = Glass.Muted,
                TextAlign = ContentAlignment.MiddleRight,
                Font = Glass.MakeFont(7.8f, FontStyle.Regular)
            };

            // Bottom action bar
            GlassButton btnAbout = new GlassButton
            {
                Text = "v" + AppInfo.Version,
                Bounds = new Rectangle(16, 417, 56, 24),
                Font = Glass.MakeFont(7.6f, FontStyle.Regular)
            };
            btnAbout.Click += delegate { _ctx.OpenAbout(); };

            _lblSaveStatus = new Label
            {
                Bounds = new Rectangle(78, 419, 92, 20),
                BackColor = Color.Transparent,
                ForeColor = Glass.OnGreenText,
                Font = Glass.MakeFont(8.0f, FontStyle.Regular)
            };

            GlassButton btnRestore = new GlassButton { Text = "恢复", Bounds = new Rectangle(174, 414, 68, 30) };
            btnRestore.Click += delegate
            {
                int n = _ctx.RestoreFromSettings();
                _lblSaveStatus.ForeColor = Glass.OnGreenText;
                _lblSaveStatus.Text = string.Format("已恢复 {0} 个", n);
            };
            GlassButton btnLock = new GlassButton { Text = "锁定", Bounds = new Rectangle(248, 414, 68, 30) };
            btnLock.Click += delegate { if (SaveChanges()) _ctx.LockNow(true); };
            GlassButton btnSave = new GlassButton { Text = "保存", Variant = GlassButtonVariant.Filled, Bounds = new Rectangle(322, 414, 78, 30) };
            btnSave.Click += delegate { SaveChanges(); };

            Controls.AddRange(new Control[]
            {
                lblTitle, _btnTheme, btnMin, btnClose,
                _list, btnRun, btnExe, btnTitle, btnDel,
                lblHk, _cbMod, lblPlus, _cbKey, lblIdle, _swAutoLock, _stepperMin,
                lblQt, _cbQuickTrigger, lblMute, _swMute,
                lblDecoy, _cbDecoy, lblTempHide, _swTempHide,
                lblPwd, _swPwd, btnSetPwd, btnClrPwd, _lblPwdBadge,
                lblAuto, _swStartWin, lblHint,
                btnAbout, _lblSaveStatus, btnRestore, btnLock, btnSave
            });

            SelectCombo(_cbMod, _cbKey, cfg.HotkeyModifiers, (Keys)cfg.HotkeyKey);
            SelectChoice(_cbQuickTrigger, cfg.QuickTrigger);
            SelectChoice(_cbDecoy, cfg.DecoyProcess);
            _list.SetRules(_draftRules);
            UpdatePwdLabel();
            ApplyDpiScale();
            _statusPillRect = new RectangleF(Glass.Sf(84f), Glass.Sf(13f), Glass.Sf(114f), Glass.Sf(21f));
            _cardRect = new RectangleF(Glass.Sf(16f), Glass.Sf(224f), Glass.Sf(384f), Glass.Sf(180f));
        }

        private static string FormatThemeLabel(string mode)
        {
            if (mode == "dark") return "☾ 深色";
            if (mode == "light") return "☀ 浅色";
            return "◐ 自动";
        }

        private static void PopulateDecoyChoices(GlassPillSelect cb, string currentValue)
        {
            cb.Items.Clear();
            cb.Items.Add(new ChoiceOption { Label = "关闭", Value = string.Empty });
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(currentValue) && seen.Add(currentValue))
                cb.Items.Add(new ChoiceOption { Label = currentValue, Value = currentValue });

            List<WindowInfo> wins = WindowManager.EnumerateVisibleWindows();
            for (int i = 0; i < wins.Count; i++)
            {
                string pn = wins[i].ProcessName;
                if (!string.IsNullOrEmpty(pn) && seen.Add(pn))
                    cb.Items.Add(new ChoiceOption { Label = pn, Value = pn });
            }
            cb.RebuildMenu();
        }

        private static void SelectChoice(GlassPillSelect cb, string value)
        {
            cb.SelectedIndex = 0;
            for (int i = 0; i < cb.Items.Count; i++)
            {
                ChoiceOption o = cb.Items[i] as ChoiceOption;
                if (o != null && string.Equals(o.Value, value ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                {
                    cb.SelectedIndex = i;
                    break;
                }
            }
        }

        public override void RefreshTheme()
        {
            base.RefreshTheme();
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
            Color pillFg = _ctx.HotkeyOk ? Glass.OnGreenText : Glass.Destructive;
            Glass.PaintPill(g, _statusPillRect, pillBg, pillFg, _ctx.HotkeyStatus, Glass.MakeFont(7.8f, FontStyle.Bold), false);

            // Inset grouped frosted settings card
            Glass.PaintGlassCard(g, _cardRect, Glass.Sf(16f), true);

            // Crisp iOS hairline dividers inside the 5-row card
            using (Pen sep = new Pen(Glass.Separator, 0.85f))
            {
                for (int r = 1; r <= 4; r++)
                {
                    float y = _cardRect.Y + Glass.Sf(r * 36f);
                    g.DrawLine(sep, _cardRect.X + Glass.Sf(14f), y, _cardRect.Right - Glass.Sf(14f), y);
                }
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
                    Crypto.HashPassword(dlg.NewPassword, out _draftSalt, out _draftHash, out _draftIterations);
                    _swPwd.Checked = true;
                    UpdatePwdLabel();
                }
            }
        }

        private void UpdatePwdLabel()
        {
            bool has = !string.IsNullOrEmpty(_draftSalt) && !string.IsNullOrEmpty(_draftHash);
            _lblPwdBadge.Text = has ? "✓ 已设密码" : "未设密码";
            _lblPwdBadge.ForeColor = has ? Glass.OnGreenText : Glass.Muted;
        }

        private bool SaveChanges()
        {
            if (_swPwd.Checked && (string.IsNullOrEmpty(_draftSalt) || string.IsNullOrEmpty(_draftHash)))
            {
                _lblSaveStatus.ForeColor = Glass.Destructive;
                _lblSaveStatus.Text = "请先点击改密码";
                return false;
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
            ChoiceOption qt = _cbQuickTrigger.SelectedItem as ChoiceOption;
            ChoiceOption decoy = _cbDecoy.SelectedItem as ChoiceOption;
            updated.HotkeyModifiers = mod != null ? mod.Value : Native.MOD_ALT;
            updated.HotkeyKey = key != null ? (uint)key.Key : (uint)Keys.B;
            updated.AutoLockEnabled = _swAutoLock.Checked;
            updated.AutoLockMinutes = _stepperMin.Value;
            updated.QuickTrigger = qt != null ? qt.Value : "none";
            updated.MuteOnLock = _swMute.Checked;
            updated.DecoyProcess = decoy != null ? decoy.Value : string.Empty;
            updated.TempHideEnabled = _swTempHide.Checked;
            updated.ThemeMode = _draftTheme;
            updated.RequirePassword = _swPwd.Checked;
            updated.PasswordSalt = _draftSalt;
            updated.PasswordHash = _draftHash;
            updated.PasswordIterations = _draftIterations;
            updated.StartWithWindows = _swStartWin.Checked;

            _ctx.SaveAndApply(updated);
            Invalidate();
            _lblSaveStatus.ForeColor = _ctx.HotkeyOk ? Glass.OnGreenText : Glass.Destructive;
            _lblSaveStatus.Text = _ctx.HotkeyOk ? "已保存并生效" : "热键被占用";
            return true;
        }
    }

    class AboutDialog : GlassForm
    {
        private readonly BossAppContext _ctx;
        private readonly Label _lblStatus;
        private readonly Label _lblNotes;
        private readonly GlassButton _btnCheck;
        private readonly GlassButton _btnOpen;
        private UpdateCheckResult _lastResult;
        private bool _busy;
        private int _progress = -1;

        public AboutDialog(BossAppContext ctx)
        {
            _ctx = ctx;
            Text = "关于 CClbj";
            ClientSize = new Size(340, 268);
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
            TopMost = true;

            Label lblHeader = new Label
            {
                Text = "关于 CClbj",
                Tag = "fg",
                Bounds = new Rectangle(18, 12, 180, 22),
                BackColor = Color.Transparent,
                ForeColor = Glass.Foreground,
                Font = Glass.MakeFont(10.5f, FontStyle.Bold)
            };
            lblHeader.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) Native.DragWindow(Handle);
            };

            GlassButton btnClose = new GlassButton { Variant = GlassButtonVariant.CircleClose, Bounds = new Rectangle(308, 15, 16, 16) };
            btnClose.Click += delegate { Close(); };

            Label lblName = new Label
            {
                Text = AppInfo.Name,
                Tag = "fg",
                Bounds = new Rectangle(76, 52, 220, 24),
                BackColor = Color.Transparent,
                ForeColor = Glass.Foreground,
                Font = Glass.MakeFont(13f, FontStyle.Bold)
            };
            Label lblVer = new Label
            {
                Text = "当前版本 v" + AppInfo.Version + " · MIT 开源",
                Tag = "muted",
                Bounds = new Rectangle(77, 77, 230, 18),
                BackColor = Color.Transparent,
                ForeColor = Glass.Muted,
                Font = Glass.MakeFont(8.2f, FontStyle.Regular)
            };

            _lblStatus = new Label
            {
                Text = "默认零联网 · 点击「检查更新」获取最新版本",
                Tag = "fg",
                Bounds = new Rectangle(28, 122, 284, 22),
                BackColor = Color.Transparent,
                ForeColor = Glass.Foreground,
                Font = Glass.MakeFont(8.6f, FontStyle.Bold)
            };

            _lblNotes = new Label
            {
                Text = "更新后会保留本地 config.json 配置，并自动恢复已隐藏的窗口后重启。",
                Tag = "muted",
                Bounds = new Rectangle(28, 148, 284, 48),
                BackColor = Color.Transparent,
                ForeColor = Glass.Muted,
                Font = Glass.MakeFont(8.0f, FontStyle.Regular)
            };

            GlassButton btnGitHub = new GlassButton
            {
                Text = "GitHub",
                Bounds = new Rectangle(16, 222, 74, 30)
            };
            btnGitHub.Click += delegate { Updater.OpenUrl(AppInfo.RepoUrl); };

            _btnOpen = new GlassButton
            {
                Text = "下载页",
                Bounds = new Rectangle(98, 222, 74, 30)
            };
            _btnOpen.Click += delegate
            {
                Updater.OpenUrl(_lastResult != null && !string.IsNullOrEmpty(_lastResult.PageUrl)
                    ? _lastResult.PageUrl
                    : AppInfo.ReleasesUrl);
            };

            _btnCheck = new GlassButton
            {
                Text = "检查更新",
                Variant = GlassButtonVariant.Filled,
                Bounds = new Rectangle(206, 222, 118, 30)
            };
            _btnCheck.Click += OnActionClick;

            Controls.AddRange(new Control[]
            {
                lblHeader, btnClose, lblName, lblVer, _lblStatus, _lblNotes,
                btnGitHub, _btnOpen, _btnCheck
            });
            ApplyDpiScale();
        }

        private void OnActionClick(object sender, EventArgs e)
        {
            if (_busy) return;
            if (_lastResult != null && _lastResult.Success && _lastResult.HasUpdate)
            {
                if (!string.IsNullOrEmpty(_lastResult.DownloadUrl))
                    StartHotUpdate(_lastResult.DownloadUrl);
                else
                    Updater.OpenUrl(_lastResult.PageUrl);
                return;
            }
            StartCheck();
        }

        private void StartCheck()
        {
            _busy = true;
            _progress = -1;
            _btnCheck.Enabled = false;
            _btnCheck.Text = "检查中...";
            _lblStatus.ForeColor = Glass.Foreground;
            _lblStatus.Text = "正在连接 GitHub Releases...";
            _lblNotes.Text = "仅请求 api.github.com/repos/jiabirc6/CClbj/releases/latest";
            Invalidate();

            ThreadPool.QueueUserWorkItem(delegate
            {
                UpdateCheckResult res = Updater.CheckLatest();
                if (IsDisposed) return;
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        _busy = false;
                        _lastResult = res;
                        _btnCheck.Enabled = true;

                        if (!res.Success)
                        {
                            _btnCheck.Text = "重试检查";
                            _lblStatus.ForeColor = Glass.Destructive;
                            _lblStatus.Text = res.Error;
                            _lblNotes.Text = "你也可以点击左下角「下载页」直接访问 GitHub Releases。";
                        }
                        else if (res.HasUpdate)
                        {
                            _lblStatus.ForeColor = Glass.FillBlue;
                            _lblStatus.Text = "发现新版本 v" + res.LatestVersion;
                            string summary = string.IsNullOrEmpty(res.Notes)
                                ? "点击「立即更新」将下载新版 EXE 并自动替换重启。"
                                : res.Notes.Replace("\r", " ").Replace("\n", " ");
                            if (summary.Length > 92) summary = summary.Substring(0, 92) + "...";
                            _lblNotes.Text = summary;
                            _btnCheck.Text = !string.IsNullOrEmpty(res.DownloadUrl) ? "立即更新" : "前往下载";
                        }
                        else
                        {
                            _btnCheck.Text = "检查更新";
                            _lblStatus.ForeColor = Glass.OnGreen;
                            _lblStatus.Text = "已是最新版本（v" + AppInfo.Version + "）";
                            _lblNotes.Text = "远端最新 Release 为 v" + res.LatestVersion + "，无需更新。";
                        }
                        Invalidate();
                    });
                }
                catch { }
            });
        }

        private void StartHotUpdate(string downloadUrl)
        {
            _busy = true;
            _progress = 0;
            _btnCheck.Enabled = false;
            _btnCheck.Text = "下载中...";
            _lblStatus.ForeColor = Glass.FillBlue;
            _lblStatus.Text = "正在下载新版本...";
            _lblNotes.Text = "下载完成后会自动恢复窗口、替换 EXE 并重启（保留 config.json）。";
            Invalidate();

            ThreadPool.QueueUserWorkItem(delegate
            {
                string err;
                string tmp = Updater.DownloadUpdate(downloadUrl, delegate(int pct)
                {
                    if (IsDisposed) return;
                    try
                    {
                        BeginInvoke((Action)delegate
                        {
                            _progress = pct;
                            _lblStatus.Text = string.Format("正在下载新版本... {0}%", pct);
                            Invalidate();
                        });
                    }
                    catch { }
                }, out err);

                if (IsDisposed) return;
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        if (string.IsNullOrEmpty(tmp))
                        {
                            _busy = false;
                            _progress = -1;
                            _btnCheck.Enabled = true;
                            _btnCheck.Text = "重试更新";
                            _lblStatus.ForeColor = Glass.Destructive;
                            _lblStatus.Text = err ?? "下载失败";
                            Invalidate();
                            return;
                        }
                        _progress = 100;
                        _lblStatus.ForeColor = Glass.OnGreen;
                        _lblStatus.Text = "下载完成，正在替换并重启...";
                        Invalidate();
                        _ctx.BeginHotUpdate(tmp);
                    });
                }
                catch { }
            });
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            Glass.SetHighQuality(g);

            // Draw app icon nicely
            if (Glass.AppIcon != null)
            {
                try { g.DrawIcon(Glass.AppIcon, new Rectangle(Glass.S(22), Glass.S(51), Glass.S(44), Glass.S(44))); } catch { }
            }

            // Frosted status card
            Glass.PaintGlassCard(g, new RectangleF(Glass.Sf(16f), Glass.Sf(110f), Glass.Sf(308f), Glass.Sf(98f)), Glass.Sf(16f), true);

            // Slim progress bar during download
            if (_progress >= 0)
            {
                float barX = Glass.Sf(28f), barY = Glass.Sf(194f), barW = Glass.Sf(284f), barH = Glass.Sf(5f);
                RectangleF barBg = new RectangleF(barX, barY, barW, barH);
                using (GraphicsPath bp = Glass.RoundedRect(barBg, barH * 0.5f))
                using (SolidBrush br = new SolidBrush(Color.FromArgb(30, 0, 136, 255)))
                    g.FillPath(br, bp);
                float fw = Math.Max(Glass.Sf(6f), barW * (_progress / 100f));
                RectangleF barFg = new RectangleF(barX, barY, fw, barH);
                using (GraphicsPath fp = Glass.RoundedRect(barFg, barH * 0.5f))
                using (SolidBrush br = new SolidBrush(Glass.FillBlue))
                    g.FillPath(br, fp);
            }
        }
    }

    static class Program
    {
        private const string MutexName = @"Local\MiniBossKey_SingleInstance";
        private const string ShowEventName = @"Local\MiniBossKey_ShowEvent";

        [STAThread]
        static void Main(string[] args)
        {
            // Enable native DPI awareness; all GlassForm controls and custom paintings scale via Glass.DpiScale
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
                    showEvent.Dispose();
                    return;
                }
                using (showEvent)
                {
                    BossAppContext ctx = new BossAppContext(forceSettings, showEvent);
                    Application.Run(ctx);
                }
            }
        }
    }
}
