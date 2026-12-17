using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

// Only linked into Workflow.exe. No system prompts, real processes or live configuration.
namespace Switcher {
    static class MessageBox {
        public static string Expected, Last;
        public static bool Approve;
        public static MessageBoxResult Show(string message,string title) {throw new Exception("Unexpected dialog: "+title);}
        public static MessageBoxResult Show(Window window,string message,string title,
            MessageBoxButton buttons=MessageBoxButton.OK,MessageBoxImage image=MessageBoxImage.None,
            MessageBoxResult defaultResult=MessageBoxResult.None) {
            if (title!=Expected || (buttons==MessageBoxButton.YesNo && defaultResult!=MessageBoxResult.No))
                throw new Exception("Unexpected dialog: "+title);
            Last=message; Expected=null;
            return Approve?MessageBoxResult.Yes:MessageBoxResult.No;
        }
    }
    sealed class OpenFileDialog {
        public static string Selection;
        public string Title, Filter;
        public bool CheckFileExists;
        public string FileName {get {return Selection;}}
        public bool? ShowDialog(Window owner) {return Selection!=null;}
    }
    internal sealed partial class PanelView {
        // The test program uses a simulated process state for the entire change transaction.
        static class Running {
            public static string Status() {return Workflow.Online?"running":null;}
            public static void Check() {Problem.Require(!Workflow.Online,"busy");}
        }
    }
    class Workflow : IDesktopApp {
        public static volatile bool Online;
        public bool IsRunning() {return Online;}
        public void Open() { Online=true; }
        public Action RequestClose() { Online=false; return null; }
        static int checks;
        static Window panel;
        static void Check(bool pass,string name) {
            if(!pass) throw new Exception("FAIL "+name);
            Console.WriteLine("PASS "+name); checks++;
        }
        static T Field<T>(Window w, string name) where T:class { return (T)w.FindName(name); }
        static Button Button(string name) {return Field<Button>(panel,name);}
        static string Text(Window w,string name) {return Field<TextBlock>(w,name).Text;}
        static void Click(Button button) {
            if(button==null || !button.IsEnabled) throw new Exception("Expected enabled button");
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        }
        static void Wait(Func<bool> ready) {
            if(ready()) return;
            var time=Stopwatch.StartNew();
            var frame=new DispatcherFrame();
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(25) };
            timer.Tick+=delegate { if(ready() || time.ElapsedMilliseconds>8500) frame.Continue=false; };
            timer.Start(); Dispatcher.PushFrame(frame); timer.Stop();
            if (!ready()) throw new Exception("Timeout waiting for UI");
        }
        static void Idle() {Wait(()=>Button("Refresh").IsEnabled && !Text(panel,"State").Contains("正在检查"));}
        static Button Row(string action,string name) {
            var rows=Field<StackPanel>(panel,"Sites");
            return rows.Children.OfType<Border>().Select(b=>(Grid)b.Child)
                .SelectMany(g=>g.Children.OfType<StackPanel>()).SelectMany(stack=>stack.Children.OfType<Button>())
                .SingleOrDefault(b=>AutomationProperties.GetName(b)==action+" · "+name);
        }
        static void Dialog(Button button,string title,bool yes) {
            MessageBox.Expected=title; MessageBox.Approve=yes;
            Click(button);
            if(MessageBox.Expected!=null) throw new Exception("Missing prompt "+title);
        }
        static void EditorAction(Button action,Action<Window> edit) {
            Exception failure=null;
            panel.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
                var dialog=Application.Current.Windows.OfType<Window>().Single(w=>w.Owner==panel);
                try {edit(dialog);}
                catch(Exception e) {failure=e;}
                finally {if(dialog.IsVisible) dialog.Close();}
            }));
            Click(action);
            if(failure!=null) throw failure;
        }
        static void Enter(Window w,string url,string label,string model,string key) {
            Field<TextBox>(w,"Endpoint").Text=url;
            Field<TextBox>(w,"SiteName").Text=label;
            Field<ComboBox>(w,"Model").Text=model;
            Field<PasswordBox>(w,"Secret").Password=key;
        }
        static void Fetch(Window w) {
            var button=Field<Button>(w,"Discover"); Click(button); Wait(()=>button.IsEnabled);
        }
        static void Run(string url,string fingerprint) {
            var folder=Path.Combine(Environment.CurrentDirectory,"fixtures","workflow-"+Guid.NewGuid().ToString("N"));
            var store=new Store(folder);
            Directory.CreateDirectory(store.Versions);
            Directory.CreateDirectory(Path.GetDirectoryName(store.CatalogPath));
            File.WriteAllText(store.FileName,"model = 'official'\nmodel_reasoning_effort = 'xhigh'\n");
            File.WriteAllText(store.Initial,"model = 'v0-original'\n");
            using(var sha=SHA256.Create()) {
                string hash=BitConverter.ToString(sha.ComputeHash(Store.Read(store.Initial))).Replace("-","");
                File.WriteAllText(Path.Combine(store.Versions,"manifest.json"),"{\"versions\":[{\"file\":\"v0-plus-original.toml\",\"sha256\":\""+hash+"\"}]}");
            }
            var levels=String.Join(",",Reasoning.Options.Select(label=>"{\"effort\":\""+label+"\"}"));
            File.WriteAllText(store.CatalogPath,"{\"models\":[{\"slug\":\"fixture-a\",\"input_modalities\":[\"text\",\"image\"],\"supported_reasoning_levels\":["+levels+"]}]}");
            var before=store.Current();
            var ui=new PanelView(store,new Workflow()); panel=ui.Window;
            panel.ShowInTaskbar=false; panel.ShowActivated=false; panel.Opacity=0;
            panel.Show(); Idle();
            Check(panel.Title.Contains("v1.4.0") && Text(panel,"Mode")=="官方模式" && !Button("Switch").IsEnabled,"title, initial Plus and disabled current target");
            Check(panel.Icon!=null && Field<Image>(panel,"Brand").Source!=null,"embedded product icon and header");
            Dialog(Button("About"),"关于",true);
            Check(MessageBox.Last.Contains("1.4.0") && MessageBox.Last.Contains("Tomlyn") && MessageBox.Last.Contains("Stapler2005"),"about and embedded license");
            Click(Button("OpenCodex")); Idle();
            Check(Online && Button("Add").IsEnabled && !Button("Reset").IsEnabled,"edit permitted while desktop is active, restore blocked");
            EditorAction(Button("Add"),w=>{
                Click(Field<Button>(w,"Save"));
                Check(w.IsVisible && Text(w,"Feedback").Contains("地址"),"invalid form stays editable");
                Enter(w,url+"/v1/models","A","fixture-a","mock-only-test-A");
                Fetch(w);
                Check(Text(w,"Feedback").Contains("证书") || Text(w,"Feedback").Contains("HTTPS"),"untrusted HTTPS certificate rejected by default");
                // Trust this one ephemeral test certificate on this one loopback endpoint within Workflow.exe only.
                ServicePointManager.ServerCertificateValidationCallback=(sender,cert,chain,errors)=>{
                    var request=sender as HttpWebRequest;
                    if(request==null || request.RequestUri.GetLeftPart(UriPartial.Authority)!=url || cert==null ||
                        (errors & ~SslPolicyErrors.RemoteCertificateChainErrors)!=0) return false;
                    using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(cert.GetRawCertData())).Replace("-","")==fingerprint;
                };
                OpenFileDialog.Selection=null; Click(Field<Button>(w,"Choose"));
                Check(!Field<Button>(w,"Clear").IsEnabled,"file-picker cancel keeps default catalog");
                OpenFileDialog.Selection=store.CatalogPath; Click(Field<Button>(w,"Choose"));
                Check(Text(w,"Feedback").Contains("1 个模型") && Field<Button>(w,"Clear").IsEnabled,"select local catalog and see image support");
                var choices=Field<UniformGrid>(w,"Efforts").Children.OfType<RadioButton>().ToArray();
                Check(choices.Length==8 && choices[0].IsChecked==true && Field<StackPanel>(w,"Levels").IsVisible,"catalog enables all six choices without changing default");
                for(int i=1;i<=6;i++) {
                    choices[i+1].IsChecked=true;
                    Check(choices.Single(r=>r.IsChecked==true).Tag as string==Reasoning.Options[i-1],"single choice for "+Reasoning.Options[i-1]);
                }
                Field<CheckBox>(w,"ShowLevels").IsChecked=true;
                Click(Field<Button>(w,"Save"));
            });
            Check(Row("编辑","A")!=null && !Row("切换","A").IsEnabled,"save new relay, switching locked while running");
            EditorAction(Row("编辑","A"),w=>{
                Check(Field<PasswordBox>(w,"Secret").Password.Length==0 && Text(w,"KeyLabel").Contains("加密保存"),"reopen saved station with blank password field");
                Fetch(w);
                Check((string)Field<UniformGrid>(w,"Efforts").Children.OfType<RadioButton>().Single(r=>r.IsChecked==true).Tag=="ultra" &&
                    Field<CheckBox>(w,"ShowLevels").IsChecked==true,"saved six levels and Ultra survive reopen and model refresh");
                Check(Text(w,"Feedback").Contains("已获取 2") && Field<ComboBox>(w,"Model").Text=="fixture-a" &&
                    Field<Button>(w,"Clear").IsEnabled,"HTTPS fetch using saved key with bound local JSON");
                Dialog(Field<Button>(w,"Test"),"测试连接",false);
                Check(Field<Button>(w,"Save").IsEnabled && MessageBox.Last.Contains("费用"),"cancel paid request confirmation");
                Dialog(Field<Button>(w,"Test"),"测试连接",true);
                Check(Text(w,"Feedback")=="正在贿赂仓鼠......" && !Field<Button>(w,"Save").IsEnabled,"editor shows connection progress");
                Wait(()=>Field<Button>(w,"Save").IsEnabled);
                Check(Text(w,"Feedback").Contains("模型已回复"),"HTTPS model test in editor");
                Click(Field<Button>(w,"Clear"));
                Check(Field<CheckBox>(w,"Manual").IsVisible && Field<CheckBox>(w,"ShowLevels").IsChecked==false,"clear catalog removes local preference");
                Check(!Field<Button>(w,"Clear").IsEnabled && Field<TextBox>(w,"CatalogPath").Text=="默认目录","clear local catalog in editor");
                Click(Field<Button>(w,"Cancel"));
            });
            EditorAction(Button("Add"),w=>{
                Enter(w,url+"/second","A","fixture-b","mock-only-test-B");
                Click(Field<Button>(w,"Save"));
                Check(Text(w,"Feedback").Contains("已存在"),"duplicate name rejected");
                Field<TextBox>(w,"SiteName").Text="B"; Fetch(w);
                Check(Field<ComboBox>(w,"Model").Items.Count==1 && Field<ComboBox>(w,"Model").Text=="fixture-b","independent B model list and key");
                Click(Field<Button>(w,"Save"));
            });
            Dialog(Row("测试连接","B"),"测试连接",true);
            Check(Text(panel,"State")=="正在贿赂仓鼠......" && !Button("Add").IsEnabled,"list test shows progress until reply"); Idle();
            Check(Text(panel,"Outcome").Contains("B，模型已回复") && store.Current().Bytes.SequenceEqual(before.Bytes),"test from list without changing active config");
            EditorAction(Button("Add"),w=>{
                Enter(w,url+"/forbidden","C","fixture-a","mock-only-test-A"); Fetch(w);
                Check(Text(w,"Feedback").Contains("HTTP 403") && Text(w,"Feedback").Contains("拒绝"),"403 access restriction distinct from TLS failure");
                Enter(w,url+"/slow","C","fixture-a","mock-only-test-A");
                Click(Field<Button>(w,"Discover"));
                Check(Text(w,"Feedback")=="少女祈祷中......","in-flight model discovery status");
                Check(!Field<Button>(w,"Save").IsEnabled && Field<Button>(w,"Cancel").Content.ToString()=="停止","busy editor prevents double submit");
                Click(Field<Button>(w,"Cancel")); Wait(()=>Field<Button>(w,"Save").IsEnabled);
                Check(Text(w,"Feedback").Contains("取消"),"stop an in-flight model request");
                Click(Field<Button>(w,"Cancel"));
            });
            Check(Row("编辑","C")==null && store.Backups().Length==0,"cancelled editor leaves no site or backup");
            string domain=new Uri(url).Authority;
            EditorAction(Button("Add"),w=>{
                Check(!Field<Expander>(w,"Advanced").IsExpanded,"quick setup hides expert fields");
                Field<TextBox>(w,"Endpoint").Text=url+"/smart/models";
                Field<PasswordBox>(w,"Secret").Password="mock-only-test-A";
                Click(Field<Button>(w,"Save")); Wait(()=>!w.IsVisible || Field<Button>(w,"Save").IsEnabled);
                Check(!w.IsVisible,"only URL and Key needed to save");
            });
            var smart=new RelayStore(store); smart.Load(store.Current());
            var saved=smart.Data.Items.Single(x=>x.Name==domain);
            Check(saved.Model=="fixture-codex" && saved.AutoEffort && saved.Hints.Length==4 && saved.Catalog==null && saved.Url==url+"/smart","quick save selects a text model and names by host");
            Check(smart.NameFor(saved.Url,"new")==domain+" (2)","same host can keep independent profiles");
            EditorAction(Row("编辑",domain),w=>{
                var group=Field<UniformGrid>(w,"Efforts");
                Check(group.Children.Count==4 && Text(w,"LevelSource").Contains("接口声明") && !Field<CheckBox>(w,"Manual").IsVisible,"only automatic, inherit and two advertised choices");
                var combo=Field<ComboBox>(w,"Model"); combo.SelectedIndex=3;
                Wait(()=>Field<CheckBox>(w,"Manual").IsVisible);
                Check(group.Children.Count==2,"unconfirmed model starts with auto and inherit");
                var manual=Field<CheckBox>(w,"Manual"); manual.IsChecked=true;
                manual.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check(group.Children.Count==8,"manual six options available on opt-in");
                group.Children.OfType<RadioButton>().Single(b=>(string)b.Tag=="high").IsChecked=true;
                Click(Field<Button>(w,"Save"));
            });
            EditorAction(Row("编辑",domain),w=>{
                Check(Field<CheckBox>(w,"Manual").IsChecked==true && Field<UniformGrid>(w,"Efforts").Children.OfType<RadioButton>().Any(b=>b.IsChecked==true && (string)b.Tag=="high"),"manual selection retained on reopen");
                Field<TextBox>(w,"Endpoint").Text=url+"/different";
                Check(Field<ComboBox>(w,"Model").Items.Count==0 && !Field<StackPanel>(w,"Levels").IsVisible,"new address clears model and levels");
                Click(Field<Button>(w,"Save"));
                Check(w.IsVisible && Text(w,"Feedback").Contains("密钥"),"new address cannot send a saved key");
                Click(Field<Button>(w,"Cancel"));
            });
            Dialog(Row("删除",domain),"删除站点",true);
            EditorAction(Button("Add"),w=>{
                Enter(w,url+"/media","","","mock-only-test-A");
                Click(Field<Button>(w,"Save")); Wait(()=>Field<Button>(w,"Save").IsEnabled);
                Check(w.IsVisible && Field<ComboBox>(w,"Model").Text=="" && Text(w,"Feedback").Contains("文本模型"),"media-only list prompts for a model");
                Enter(w,url+"/forbidden","","","mock-only-test-A");
                Click(Field<Button>(w,"Save")); Wait(()=>Field<Button>(w,"Save").IsEnabled);
                Check(w.IsVisible && Text(w,"Feedback").Contains("403"),"failed quick setup stays editable");
                Field<ComboBox>(w,"Model").Text="manual-chat";
                Click(Field<Button>(w,"Save"));
            });
            Check(Row("编辑",domain)!=null && store.Current().Bytes.SequenceEqual(before.Bytes) && !store.Backups().Any(),"manual fallback saves offline without modifying official settings");
            Dialog(Row("删除",domain),"删除站点",true);
            Dialog(Button("CloseCodex"),"关闭 Codex",true); Idle();
            Check(!Online && Row("切换","A").IsEnabled,"switch unlocked after simulated exit");
            Click(Row("切换","A")); Idle();
            var active=store.Current();
            Check(active.Effort=="ultra" && active.ReadLevels().VisibilityLiteral.Contains("max"),"UI applies Ultra with Max visible too");
            Check(active.Model=="fixture-a" && active.Catalog==store.CatalogSetting && !Row("删除","A").IsEnabled &&
                store.Saved(store.Backups()[0]).Bytes.SequenceEqual(before.Bytes),"switch to A, keep JSON on cancel, protect active site, verify backup");
            Click(Button("OpenCodex")); Idle();
            EditorAction(Row("编辑","A"),w=>{
                Field<TextBox>(w,"SiteName").Text="A2"; Click(Field<Button>(w,"Clear")); Click(Field<Button>(w,"Save"));
            });
            Check(!Row("应用更新","A2").IsEnabled && !Button("Switch").IsEnabled && !Button("Undo").IsEnabled &&
                store.Current().Bytes.SequenceEqual(active.Bytes),"running edit saved as pending, Plus/apply/restore blocked");
            Dialog(Button("CloseCodex"),"关闭 Codex",true); Idle();
            Click(Row("应用更新","A2")); Idle();
            Check(store.Current().Effort==null && store.Current().ReadLevels().VisibilityLiteral==null,"clearing catalog resets to model default and removes menu override");
            Check(store.Current().Catalog==null && Text(panel,"Mode")=="A2","apply pending changes and clear JSON");
            Click(Row("切换","B")); Idle(); var second=store.Current();
            Check(second.Model=="fixture-b" && second.Provider!=active.Provider && second.ProviderBlock(active.Provider)==null,"direct A to B in panel");
            Click(Button("Switch")); Idle();
            Check(store.Current().Bytes.SequenceEqual(before.Bytes),"return to Plus with original model and reasoning");
            Dialog(Row("删除","B"),"删除站点",false);
            Check(Row("编辑","B")!=null,"cancel delete");
            Dialog(Row("删除","B"),"删除站点",true);
            Click(Button("Refresh")); Idle();
            Check(Row("编辑","B")==null && Row("编辑","A2")!=null,"confirmed delete persists after refresh");
            var history=Field<ComboBox>(panel,"History"); history.SelectedIndex=0;
            Dialog(Button("Undo"),"确认恢复",false); Idle();
            Check(store.Current().Bytes.SequenceEqual(before.Bytes) && store.Backups().Length==4,"cancel restore preserves state");
            Dialog(Button("Undo"),"确认恢复",true); Idle();
            Check(store.Current().Bytes.SequenceEqual(second.Bytes) && Text(panel,"Mode").Contains("历史配置"),"restore encrypted history for a deleted relay");
            history.SelectedIndex=3;
            Dialog(Button("Undo"),"确认恢复",true); Idle();
            Check(store.Current().Bytes.SequenceEqual(active.Bytes),"choose an older backup and restore initial A");
            var reopened=new RelayStore(store); reopened.Load(store.Current());
            Check(reopened.Plan(store.Current(),null).Bytes.SequenceEqual(before.Bytes),"restored override still returns to unchanged Plus");
            Dialog(Button("Reset"),"确认恢复",true); Idle();
            Check(store.Current().Bytes.SequenceEqual(store.Original().Bytes) && !Button("Reset").IsEnabled && store.Backups().Length==7,"restore v0, preserve history and prevent redundant reset");
            panel.Close();
        }
        [STAThread] static int Main(string[] args) {
            if(args.Length!=2 || !System.Text.RegularExpressions.Regex.IsMatch(args[1],"^[0-9A-F]{64}$")) return 2;
            Entry.LoadLibrary();
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            EventManager.RegisterClassHandler(typeof(Window),FrameworkElement.LoadedEvent,new RoutedEventHandler((s,e)=>{
                var window=(Window)s; window.Opacity=0; window.ShowInTaskbar=false;
            }));
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            try {
                Run("https://127.0.0.1:"+Int32.Parse(args[0]),args[1]);
                Console.WriteLine("Workflow checks: "+checks); return 0;
            } catch(Exception e) {Console.WriteLine(e);return 1;}
            finally {ServicePointManager.ServerCertificateValidationCallback=null; app.Shutdown();}
        }
    }
}
