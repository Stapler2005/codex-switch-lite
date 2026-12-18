using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

[assembly: AssemblyTitle("Codex Switch Lite")]
[assembly: AssemblyProduct("Codex Switch Lite")]
[assembly: AssemblyCompany("Stapler2005")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Stapler2005")]
[assembly: AssemblyVersion("1.5.1.0")]
// The standalone csc build needs this to use the framework's modern TLS defaults.
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
namespace Switcher {
    internal static class Entry {
        internal const string Discovering = "少女祈祷中......";
        internal const string Testing = "正在贿赂仓鼠......";
        internal static void Brand(Window window) {
            using (var stream = Resource("Brand.png")) {
                var logo = System.Windows.Media.Imaging.BitmapFrame.Create(stream,
                    System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                logo.Freeze();
                window.Icon = logo;
                ((Image)window.FindName("Brand")).Source = logo;
            }
        }
        internal static Stream Resource(string key) { return typeof(Entry).Assembly.GetManifestResourceStream(key); }
        internal static void LoadLibrary() {
            AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs args) {
                if (new AssemblyName(args.Name).Name != "Tomlyn") return null;
                using (var s = Resource("Tomlyn.dll")) using (var reader = new BinaryReader(s))
                    return Assembly.Load(reader.ReadBytes((int)s.Length));
            };
        }
        [STAThread] static void Main(string[] args) {
            LoadLibrary();
            if (args.Length>0) { Environment.ExitCode=RelayStore.Authenticate(args); return; }
            bool created;
            using (var gate = new Mutex(true, @"Local\RelayPicker_B2C2D86CEB", out created)) {
                if (!created) { MessageBox.Show("切换助手已在运行。请先保存编辑内容并退出旧窗口，再打开本程序。无需关闭 Codex。", "Codex Switch Lite  v1.5.1"); return; }
                try { Run(); } catch (Exception e) { MessageBox.Show(Problem.Explain(e), "Codex Switch Lite"); }
            }
        }
        internal static Store UserStore() {
            string folder = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (String.IsNullOrWhiteSpace(folder)) folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
            Problem.Require(Path.IsPathRooted(folder), "CODEX_HOME 不是绝对路径。" );
            return new Store(folder);
        }
        static void Run() {
            var app = new Application();
            var ui = new PanelView(UserStore());
            app.Run(ui.Window);
        }
    }
    internal static class Running {
        static bool DshHelper(int pid) {
            try {
                var parents = new Dictionary<int,int>();
                var deepseek = new HashSet<int>();
                using (var q = new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE ProcessId=" + pid))
                using (var rows = q.Get()) {
                    if (!rows.Cast<ManagementObject>().Any(r => (Convert.ToString(r["CommandLine"]) ?? "").Contains("app-server"))) return false;
                }
                using (var q = new ManagementObjectSearcher("SELECT ProcessId, ParentProcessId, Name FROM Win32_Process"))
                using (var rows = q.Get()) foreach (ManagementObject row in rows) {
                    int id = Convert.ToInt32(row["ProcessId"]);
                    parents[id] = Convert.ToInt32(row["ParentProcessId"]);
                    if (String.Equals(Convert.ToString(row["Name"]), "DeepSeek Harness.exe", StringComparison.OrdinalIgnoreCase)) deepseek.Add(id);
                }
                for (int depth=0; depth<6 && parents.TryGetValue(pid, out pid); depth++) if (deepseek.Contains(pid)) return true;
            } catch { return false; }
            return false;
        }
        public static string Status() {
            try {
                int self = Process.GetCurrentProcess().Id;
                var codes = new List<int>();
                bool chat = false, codex = false;
                foreach (var proc in Process.GetProcesses()) using (proc) {
                    if (proc.Id == self) continue;
                    string name;
                    try { name = proc.ProcessName.ToLowerInvariant(); } catch (InvalidOperationException) { continue; }
                    if (name == "chatgpt") chat = true;
                    else if (name == "codex") codes.Add(proc.Id);
                    else if (name.StartsWith("codex-") && !name.StartsWith("codex-windows-sandbox-")) codex = true;
                }
                if (!codex && !chat) codex = codes.Any(id => !DshHelper(id));
                if (codex || chat) return "仍有 Codex 或 ChatGPT 进程运行，已暂停切换。";
                return null;
            } catch { return "无法检查运行状态，请稍后刷新。"; }
        }
        public static void Check() { string error = Status(); if (error != null) throw new Problem(error); }
    }
    internal sealed partial class PanelView {
        public readonly Window Window;
        readonly Store store;
        readonly RelayStore book;
        readonly IDesktopApp desktop;
        readonly Func<bool, bool> confirmClose;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        Config shown;
        bool busy, checking, validInitial, validSwitch, hasDesktop;
        int operation;
        string working;
        string[] backups = new string[0];
        string blocker = "正在检查运行状态…";
        T Find<T>(string name) where T:class { return Window.FindName(name) as T; }
        Button Button(string name) { return Find<Button>(name); }
        TextBlock Text(string name) { return Find<TextBlock>(name); }
        ComboBox History { get { return Find<ComboBox>("History"); } }
        public PanelView(Store storage, IDesktopApp app = null, Func<bool,bool> confirm = null) {
            store = storage;
            book = new RelayStore(storage);
            desktop = app ?? new DesktopApp();
            confirmClose = confirm ?? ConfirmClose;
            using (var s = Entry.Resource("Panel.xaml")) Window = (Window)XamlReader.Load(s);
            Window.MaxHeight = SystemParameters.WorkArea.Height;
            Entry.Brand(Window);
            Text("Location").Text = store.FileName;
            Text("Location").ToolTip = store.FileName;
            Button("Refresh").Click += delegate { Refresh(); Poll(); };
            Button("OpenCodex").Click += delegate { DesktopAction(false); };
            Button("CloseCodex").Click += delegate { DesktopAction(true); };
            Button("Add").Click += delegate { Edit(null); };
            Button("Switch").Click += delegate { Change("switch"); };
            Button("Undo").Click += delegate { Change("undo"); };
            Button("Reset").Click += delegate { Change("reset"); };
            Button("About").Click += delegate {
                using (var reader = new StreamReader(Entry.Resource("License.txt")))
                    MessageBox.Show(Window, "Codex Switch Lite  1.5.1   ·   Stapler2005   ·   MIT\n\nTomlyn 0.19.0\n" + reader.ReadToEnd(), "关于");
            };
            timer.Tick += delegate { Poll(); };
            Window.Loaded += delegate {
                if (timer.IsEnabled) return;
                timer.Start();
                Poll();
            };
            Window.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs args) { args.Cancel = busy; };
            Window.Closed += delegate { timer.Stop(); };
            Refresh();
        }
        void Poll() {
            if (busy || checking || !timer.IsEnabled) return;
            checking = true;
            int request = operation;
            var dispatcher = Window.Dispatcher;
            // The first check can finish before a UI synchronization context exists.
            Task.Run(delegate {
                string state = Running.Status();
                bool running = false;
                try { running = desktop.IsRunning(); }
                catch { state = "无法确认 Codex 的运行状态，请稍后刷新。"; }
                if (dispatcher.HasShutdownStarted) return;
                dispatcher.BeginInvoke(new Action(delegate {
                    checking = false;
                    if (timer.IsEnabled && !busy) {
                        if (request != operation) { Poll(); return; }
                        SetState(state, running);
                    }
                }));
            });
        }
        internal void SetState(string state, bool running = false) {
            hasDesktop = running;
            if (running) state = "Codex 正在运行，已暂停切换。";
            bool refresh = blocker != null && state == null;
            blocker = state;
            if (refresh) Refresh(); else Controls();
        }
        void Controls() {
            bool idle = blocker == null && !busy && shown != null;
            Button("Switch").IsEnabled = idle && validSwitch && !shown.IsDefault;
            Button("Add").IsEnabled = !busy && bookReady;
            Find<StackPanel>("Sites").IsEnabled = !busy;
            foreach(var pair in switchButtons) pair.Key.IsEnabled = idle && validSwitch && pair.Value;
            Button("Reset").IsEnabled = idle && validInitial;
            Button("Undo").IsEnabled = idle && backups.Length > 0;
            Button("Refresh").IsEnabled = !busy;
            Button("OpenCodex").IsEnabled = !busy;
            Button("CloseCodex").IsEnabled = !busy && hasDesktop;
            History.IsEnabled = backups.Length > 0 && !busy;
            Text("State").Text = busy ? (working ?? Entry.Discovering) : blocker ?? (shown == null ? "请检查配置后刷新。" : "Codex 已退出，可以修改配置。");
            Text("State").ToolTip = busy ? (working == Entry.Testing ? "测试站点连接" : "处理请求中") : null;
            Text("StateIcon").Text = busy ? "\uE895" : blocker == null ? "\uE73E" : "\uE946";
            Text("StateIcon").Foreground = Text("State").Foreground = blocker == null ? Brushes.Teal : Brushes.SaddleBrown;
        }
        bool ConfirmClose(bool force) {
            string note = force ? "Codex 仍在运行，可能已缩到托盘。强制结束可能丢失未保存的内容。\n\n确定强制结束这个 Codex 实例吗？选“否”可自行从托盘退出。" :
                "确定关闭 Codex 桌面版吗？请先保存工作，运行中的任务可能中断。";
            return MessageBox.Show(Window, note, force ? "Codex 尚未退出" : "关闭 Codex", MessageBoxButton.YesNo,
                force ? MessageBoxImage.Warning : MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        }
        async void DesktopAction(bool close) {
            if (busy || (close && (!hasDesktop || !confirmClose(false)))) return;
            busy = true;
            operation++;
            working = Entry.Discovering;
            Controls();
            try {
                if (!close) {
                    await Task.Run(() => desktop.Open());
                } else {
                    var end = await Task.Run(() => desktop.RequestClose());
                    if (end != null && confirmClose(true)) await Task.Run(end);
                }
            } catch (Exception e) {
                string hint = close ? "无法关闭 Codex，请从系统托盘退出。" : "无法打开 Codex，请检查桌面版是否已安装。";
                MessageBox.Show(Window, e is Problem ? e.Message : hint, "Codex Switch Lite", MessageBoxButton.OK, MessageBoxImage.Information);
            } finally {
                working = null;
                busy = false;
                SetState("正在检查运行状态…");
                Poll();
            }
        }
        void Refresh() {
            validInitial = validSwitch = bookReady = false;
            Find<StackPanel>("Sites").Children.Clear(); switchButtons.Clear();
            shown = null;
            string issue = "";
            Text("Mode").Text = "无法读取"; Text("Code").Text = "";
            Text("Catalog").Text = "";
            Button("Switch").Content = "切换";
            try {
                shown = store.Current();
                Text("Mode").Text = shown.Mode;
                Text("Code").Text = (shown.Model??"默认模型") + (shown.Effort==null ? "" : "   /   "+shown.Effort);
                Text("Code").ToolTip=Text("Code").Text;
                book.Load(shown); bookReady = true;
                RenderSites();
                book.Check(shown);
                Text("Catalog").Text = "当前模型目录  ·  服务默认";
                if (shown.Catalog != null) {
                    try { Text("Catalog").Text = "当前模型目录  ·  "+Store.CatalogSummary(shown.Catalog); }
                    catch (Exception) { Text("Catalog").Text = "当前目录缺失或无效"; }
                }
                if(shown.Missing) Text("Catalog").Text="首次切换时将创建配置文件。";
                validSwitch = true;
            } catch (Exception e) { issue = Problem.Explain(e); }
            try {
                if (!store.HasInitial) Text("Version").Text = "首次离开官方模式时自动留档";
                else {
                var original = store.Original();
                validInitial = shown != null && !shown.Bytes.SequenceEqual(original.Bytes);
                Text("Version").Text = "初始快照  ·  校验通过";
                }
            } catch (Exception e) { Text("Version").Text = Problem.Explain(e); }
            string selected = backups.ElementAtOrDefault(History.SelectedIndex);
            try { backups = store.Backups(); } catch { backups = new string[0]; issue = "无法读取备份目录。"; }
            History.Items.Clear();
            if (backups.Length == 0) History.Items.Add("暂无加密备份");
            foreach (string file in backups) History.Items.Add(File.GetLastWriteTime(file).ToString("yyyy-MM-dd   HH:mm:ss.fff"));
            History.SelectedIndex = Math.Max(Array.IndexOf(backups, selected), 0);
            Text("Issue").Text = issue;
            Text("Issue").Visibility = issue.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            Controls();
        }
        async void Change(string action, Relay target=null) {
            if (busy || shown == null || blocker != null) return;
            busy = true; operation++;
            var before = shown;
            try {
                string chosen = backups.ElementAtOrDefault(History.SelectedIndex);
                if(action!="switch") {
                    string note=action=="reset" ? "恢复初始快照会替换整份配置，之后新增的设置也会被移除。" :
                        "用 "+History.SelectedItem+" 的完整配置替换当前文件。旧版备份可能含有旧密钥。";
                    if(MessageBox.Show(Window,note+"\n\n当前配置将先加密备份。确定继续吗？","确认恢复",MessageBoxButton.YesNo,
                        MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                }
                Controls();
                await Task.Run(() => {
                    if(action=="switch") book.Apply(before,target,Running.Check);
                    else book.Restore(before,action=="reset" ? store.Original() : store.Saved(chosen),Running.Check);
                });
                History.SelectedIndex = -1;
                Report("配置已更新，原配置已加密备份。",false);
            } catch (Exception e) { MessageBox.Show(Window, Problem.Explain(e), "请检查配置", MessageBoxButton.OK, MessageBoxImage.Warning); }
            finally { busy = false; Refresh(); Poll(); }
        }
    }
}
