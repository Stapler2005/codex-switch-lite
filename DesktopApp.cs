using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Switcher {
    internal interface IDesktopApp {
        bool IsRunning();
        void Open();
        Action RequestClose();
    }

    internal sealed class DesktopApp : IDesktopApp {
        internal const string Family = "OpenAI.Codex_2p2nqsd0c76g0";
        internal const string Activation = @"shell:AppsFolder\" + Family + "!App";
        static readonly int Session = Process.GetCurrentProcess().SessionId;
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int GetPackageFamilyName(IntPtr process, ref int size, StringBuilder family);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd, int command);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);

        internal static bool Matches(string family, string path, int session) {
            return session == Session && String.Equals(family, Family, StringComparison.OrdinalIgnoreCase) &&
                (path.EndsWith(@"\app\ChatGPT.exe", StringComparison.OrdinalIgnoreCase) ||
                 path.EndsWith(@"\app\Codex.exe", StringComparison.OrdinalIgnoreCase));
        }
        static bool IsDesktop(Process p) {
            try {
                var family = new StringBuilder(128);
                int size = family.Capacity;
                return p.SessionId == Session && GetPackageFamilyName(p.Handle, ref size, family) == 0 &&
                    Matches(family.ToString(), p.MainModule.FileName, p.SessionId) && !p.HasExited;
            } catch (InvalidOperationException) { return false; }
              catch (System.ComponentModel.Win32Exception) { return false; }
        }
        // Only an installed desktop executable qualifies. The CLI and DSH app-server share a name.
        static IEnumerable<Process> Candidates() {
            foreach (var name in new[] { "ChatGPT", "Codex" }) {
                var all = Process.GetProcessesByName(name);
                try { foreach (var p in all) if (IsDesktop(p)) yield return p; }
                finally { foreach (var p in all) p.Dispose(); }
            }
        }
        public bool IsRunning() { return Candidates().Any(); }

        public void Open() {
            foreach (var p in Candidates()) {
                IntPtr window = p.MainWindowHandle;
                if (window == IntPtr.Zero) continue;
                if (IsIconic(window)) ShowWindowAsync(window, 9);
                if (SetForegroundWindow(window)) return;
            }
            string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            using (Process.Start(new ProcessStartInfo(explorer, Activation) { UseShellExecute = false })) { }
            for (int i=0; i<40; i++) {
                if (IsRunning()) return;
                Thread.Sleep(250);
            }
            throw new Problem("尚未检测到 Codex 启动，请检查系统开始菜单中的应用。");
        }

        // Reject child processes even if the main window has already disappeared into the tray.
        internal static bool IsMain(string args, int parent, HashSet<int> ids) {
            return !String.IsNullOrWhiteSpace(args) && args.IndexOf("--type=", StringComparison.OrdinalIgnoreCase) == -1 &&
                !ids.Contains(parent);
        }
        internal static int FindMain() {
            var ids = new HashSet<int>(Candidates().Select(p => p.Id));
            if (ids.Count == 0) return 0;
            var roots = new List<int>();
            string filter = String.Join(" OR ", ids.Select(id => "ProcessId=" + id));
            using (var query = new ManagementObjectSearcher("SELECT ProcessId, ParentProcessId, CommandLine FROM Win32_Process WHERE " + filter))
            using (var rows = query.Get()) foreach (ManagementObject row in rows) {
                if (IsMain(row["CommandLine"] as string, Convert.ToInt32(row["ParentProcessId"]), ids))
                    roots.Add(Convert.ToInt32(row["ProcessId"]));
            }
            Problem.Require(roots.Count == 1, "无法唯一确认 Codex 主进程，请从系统托盘退出。");
            return roots[0];
        }
        public Action RequestClose() {
            int id = FindMain();
            if (id == 0) return null;
            using (var target = Process.GetProcessById(id)) {
                Problem.Require(IsDesktop(target) && id == FindMain(), "Codex 实例已经变化，请刷新后重试。");
                long started = target.StartTime.ToFileTimeUtc();
                if (target.CloseMainWindow() && target.WaitForExit(4500)) return null;
                if (target.HasExited) return null;
                return delegate { EndConfirmed(id, started); };
            }
        }
        static void EndConfirmed(int id, long started) {
            Process target;
            try { target = Process.GetProcessById(id); } catch (ArgumentException) { return; }
            using (target) {
                Problem.Require(IsDesktop(target) && target.StartTime.ToFileTimeUtc() == started && id == FindMain(),
                    "Codex 已重启或实例已变化，已取消强制结束。");
                if (target.HasExited) return;
                target.Kill();
                Problem.Require(target.WaitForExit(4000), "Codex 仍在退出中，请稍后刷新。");
            }
        }
    }
}
