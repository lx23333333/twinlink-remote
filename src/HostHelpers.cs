using System;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace TwinLink {
    public static class HostHelpers {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "TwinLink";
        const uint EsContinuous = 0x80000000;
        const uint EsSystemRequired = 0x00000001;
        const uint EsDisplayRequired = 0x00000002;

        [DllImport("kernel32.dll")]
        static extern uint SetThreadExecutionState(uint esFlags);

        public static string StartupCommand(string exePath) {
            return Core.Quote(Path.GetFullPath(exePath)) + " --minimized";
        }

        public static bool IsAutoStartEnabled() {
            try {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey, false)) {
                    if (key == null) return false;
                    string value = key.GetValue(RunName) as string;
                    return !String.IsNullOrWhiteSpace(value);
                }
            } catch { return false; }
        }

        public static void SetAutoStart(bool enable, string exePath) {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true)) {
                if (key == null) throw new InvalidOperationException("无法访问当前用户的开机启动注册表项。");
                if (enable) key.SetValue(RunName, StartupCommand(exePath), RegistryValueKind.String);
                else if (key.GetValue(RunName) != null) key.DeleteValue(RunName, false);
            }
        }

        public static bool SetKeepAwake(bool enable) {
            try {
                uint flags = enable ? (EsContinuous | EsSystemRequired | EsDisplayRequired) : EsContinuous;
                return SetThreadExecutionState(flags) != 0;
            } catch { return false; }
        }

        public static bool IsElevated() {
            try {
                using (var identity = WindowsIdentity.GetCurrent()) {
                    var principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            } catch { return false; }
        }

        public static long DirectoryBytes(string path) {
            if (String.IsNullOrEmpty(path) || !Directory.Exists(path)) return 0;
            long total = 0;
            try {
                foreach (string file in Directory.GetFiles(path, "*", SearchOption.AllDirectories)) {
                    try { total += new FileInfo(file).Length; } catch { }
                }
            } catch { }
            return total;
        }

        public static string FormatBytes(long bytes) {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024L * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            if (bytes < 1024L * 1024 * 1024) return (bytes / (1024.0 * 1024)).ToString("0.0") + " MB";
            return (bytes / (1024.0 * 1024 * 1024)).ToString("0.00") + " GB";
        }

        public static long CacheBytes() {
            return DirectoryBytes(Path.Combine(Core.Home, "session-cache")) + DirectoryBytes(Path.Combine(Core.Home, "session-outbox"));
        }

        public static int CleanCache(TimeSpan maxAge) {
            int removed = 0;
            DateTime cutoff = DateTime.UtcNow - maxAge;
            foreach (string sub in new[] { "session-cache", "session-outbox" }) {
                string root = Path.Combine(Core.Home, sub);
                if (!Directory.Exists(root)) continue;
                foreach (string dir in Directory.GetDirectories(root)) {
                    try {
                        if (maxAge == TimeSpan.Zero || Directory.GetLastWriteTimeUtc(dir) < cutoff) {
                            Directory.Delete(dir, true);
                            removed++;
                        }
                    } catch { }
                }
                foreach (string file in Directory.GetFiles(root)) {
                    try {
                        if (maxAge == TimeSpan.Zero || File.GetLastWriteTimeUtc(file) < cutoff) {
                            File.Delete(file);
                            removed++;
                        }
                    } catch { }
                }
            }
            return removed;
        }

        public static void TryDeleteFile(string path) {
            if (String.IsNullOrEmpty(path)) return;
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        // 检测本机当前是否正作为【被控端】被另一台电脑远程控制（检查 Sunshine RTSP 48010 及 TwinLink 48179/48180 的入站已建立连接）。
        public static string IncomingRemotePeer() {
            try {
                var conns = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections();
                foreach (var c in conns) {
                    if (c.State != TcpState.Established) continue;
                    if (IPAddress.IsLoopback(c.RemoteEndPoint.Address)) continue;
                    if (c.LocalEndPoint.Address.Equals(c.RemoteEndPoint.Address)) continue;
                    int lp = c.LocalEndPoint.Port;
                    if (lp == 48010 || lp == AutoFilesService.ControlPort || lp == AutoFilesService.ClipPort)
                        return c.RemoteEndPoint.Address.ToString();
                }
            } catch { }
            return null;
        }

        // 检测本机当前是否正作为【控制端】远程控制另一台电脑（出站连接对方 48010 / 48179 / 48180）。
        public static string OutgoingRemotePeer() {
            try {
                var conns = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections();
                foreach (var c in conns) {
                    if (c.State != TcpState.Established) continue;
                    if (IPAddress.IsLoopback(c.RemoteEndPoint.Address)) continue;
                    if (c.LocalEndPoint.Address.Equals(c.RemoteEndPoint.Address)) continue;
                    int rp = c.RemoteEndPoint.Port;
                    if (rp == 48010 || rp == AutoFilesService.ControlPort || rp == AutoFilesService.ClipPort)
                        return c.RemoteEndPoint.Address.ToString();
                }
            } catch { }
            return null;
        }

        public static bool IsKaleidoscopeBlock(string message) {
            if (String.IsNullOrEmpty(message)) return false;
            return message.IndexOf("KALEIDOSCOPE_BLOCK", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   message.IndexOf("已有远程文件会话", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   message.IndexOf("万花筒", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // 启动单实例接管：若托盘里仍有旧版或其他 TwinLink 进程占用 48179 端口，启动新版时自动结束旧进程并接管，彻底避免双开冲突。
        public static int ReplaceOtherTwinLinkInstances() {
            int closed = 0;
            int selfId = System.Diagnostics.Process.GetCurrentProcess().Id;
            foreach (var p in System.Diagnostics.Process.GetProcessesByName("TwinLink")) {
                using (p) {
                    if (p.Id == selfId) continue;
                    try {
                        p.Kill();
                        p.WaitForExit(1500);
                        closed++;
                    } catch { }
                }
            }
            return closed;
        }
    }
}
