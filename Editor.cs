using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace Switcher {
    internal sealed class Editor {
        internal readonly Window Window;
        readonly Relay saved;
        readonly RelayStore book;
        readonly ComboBox model;
        readonly TextBox endpoint, name;
        readonly PasswordBox key;
        string path, source;
        byte[] pendingCatalog;
        CatalogDraft draft;
        Detection detected;
        enum Request { Models, Test, Efforts }
        string[] choices;
        ModelFile directory;
        ModelHint[] hints=new ModelHint[0];
        string lastModel;
        CheckBox Manual {get {return Field<CheckBox>("Manual");}}
        bool settingChoices;
        CancellationTokenSource cancel;
        internal Relay Result;
        T Field<T>(string id) where T:class { return Window.FindName(id) as T; }
        Button Btn(string id) { return Field<Button>(id); }
        CheckBox ShowLevels {get {return Field<CheckBox>("ShowLevels");}}
        UniformGrid Efforts {get {return Field<UniformGrid>("Efforts");}}
        string SelectedEffort {
            get {
                var option=Efforts.Children.OfType<RadioButton>().FirstOrDefault(b=>b.IsChecked==true);
                return option==null ? null : option.Tag as string;
            }
        }
        public Editor(RelayStore store,Relay item) {
            saved=item; book=store;
            using(var stream=Entry.Resource("Editor.xaml")) Window=(Window)XamlReader.Load(stream);
            Entry.Brand(Window);
            Window.MaxHeight=SystemParameters.WorkArea.Height;
            Window.Title=Field<TextBlock>("Heading").Text=item==null?"新增中转站":"编辑中转站";
            endpoint=Field<TextBox>("Endpoint"); name=Field<TextBox>("SiteName");
            model=Field<ComboBox>("Model"); key=Field<PasswordBox>("Secret");
            choices=item==null ? new string[0] : item.Models??new string[0];
            if(item!=null) {
                endpoint.Text=source=item.Url; name.Text=item.Name;
                model.ItemsSource=choices; model.Text=item.Model??"";
                path=item.Catalog;
                if(item.Detected!=null && item.Detected.Model==item.Model) detected=item.Detected;
                hints=item.Hints??new ModelHint[0];
                Field<Expander>("Advanced").IsExpanded=path!=null;
                Feedback("",false);
                if(!String.IsNullOrEmpty(item.Key)) Field<TextBlock>("KeyLabel").Text="API 密钥（已加密保存，留空保持不变）";
                else Feedback("已识别旧站，请输入新密钥。",true);
            }
            ShowPath();
            if(path!=null) try {directory=Store.CatalogData(path);} catch(Exception e) {Feedback(Problem.Explain(e),true);}
            OfferSavedMax();
            ShowLevels.IsChecked=item!=null && item.ShowLevels;
            Manual.IsChecked=item!=null && path==null && item.Effort!=null && item.KnownLevels().Length==0;
            UpdateLevels(model.Text,item==null || item.AutoEffort ? "auto" : item.Effort);
            Manual.Click+=delegate { UpdateLevels(model.Text,Manual.IsChecked==true?SelectedEffort:"auto"); };
            model.AddHandler(TextBoxBase.TextChangedEvent,new TextChangedEventHandler((s,e)=>{
                var text=e.OriginalSource as TextBox;
                if(!settingChoices && text!=null && lastModel!=text.Text.Trim()) UpdateLevels(text.Text,"auto");
            }));
            model.SelectionChanged+=delegate {
                if(!settingChoices && model.SelectedItem!=null && lastModel!=(string)model.SelectedItem) UpdateLevels((string)model.SelectedItem,"auto");
            };
            Btn("Clear").Click+=delegate {
                ForgetDetection();
                path=null; directory=null; pendingCatalog=null; ShowLevels.IsChecked=false; Manual.IsChecked=false;
                SetChoices(hints.Select(h=>h.Id).ToArray(),model.Text.Trim());
                UpdateLevels(model.Text,"auto"); ShowPath(); Feedback("使用服务默认目录。",false);
            };
            Btn("Choose").Click+=delegate { Pick(); };
            Btn("UseShared").Click+=delegate { UseShared(); };
            Btn("Discover").Click+=delegate { Probe(Request.Models); };
            Btn("Test").Click+=delegate { Probe(Request.Test); };
            Btn("CheckEfforts").Click+=delegate { Probe(Request.Efforts); };
            Btn("Cancel").Click+=delegate { if(cancel!=null) cancel.Cancel(); else Window.Close(); };
            Btn("Save").Click+=delegate {
                if(String.IsNullOrWhiteSpace(model.Text)) Probe(Request.Models,true);
                else Save();
            };
            Window.PreviewKeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e) {
                if(e.Key==System.Windows.Input.Key.Escape && !model.IsDropDownOpen) {
                    e.Handled=true;
                    if(cancel!=null) cancel.Cancel(); else Window.Close();
                }
            };
            key.PasswordChanged+=delegate {
                if(cancel==null && (key.Password.Length>0 || detected!=null)) {
                    if(detected!=null) {
                        ForgetDetection(); Manual.IsChecked=false; ShowLevels.IsChecked=false;
                        UpdateLevels(model.Text,"auto"); Feedback("密钥已更换，请重新检测。",false);
                    } else Feedback("",false);
                }
                if(key.Password.Length>0 && source==null) {
                    try {source=Relay.Normalize(endpoint.Text);} catch(Problem) { }
                }
            };
            endpoint.TextChanged+=delegate {
                if(source==null) { UpdateSharedButton(lastModel); return; }
                try { if(Relay.Normalize(endpoint.Text)==source) return; } catch { }
                ForgetDetection(); directory=null; pendingCatalog=null; hints=new ModelHint[0]; UpdateLevels(null,"auto");
                choices=new string[0]; model.ItemsSource=choices; model.Text=""; path=null; ShowPath();
                source=null;
                key.Clear(); Field<TextBlock>("KeyLabel").Text="API 密钥（地址变化时需重新输入）";
                Feedback("",false);
            };
            Window.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs args){ if(cancel!=null) { args.Cancel=true; cancel.Cancel(); } };
            Window.Closed+=delegate { key.Clear(); };
            Window.Loaded+=delegate { if(item==null) endpoint.Focus(); else key.Focus(); };
        }
        // A saved 1.5.0 probe may have confirmed max but rejected literal ultra.
        // Stage the new menu in the editor only; Cancel leaves the old catalog and record intact.
        void OfferSavedMax() {
            if(detected==null || detected.LocalUltra || detected.Levels==null || !detected.Levels.Contains("max")) return;
            var upgraded=Detection.FromProbe(saved.Model,detected.Levels,detected.Image);
            if(path!=null) {
                if(directory==null) return;
                try {
                    draft=CatalogDraft.Create(path,upgraded);
                    if(draft==null) { Feedback("目录与模型不匹配，保留原设置。",true); return; }
                    upgraded.Generated=true;
                } catch(Exception e) { Feedback(Problem.Explain(e),true); return; }
            }
            detected=upgraded;
            ShowPath();
            Feedback("已沿用上次的 Max 检测结果，可选 Ultra。保存站点后生效。",false);
        }
        void Save() {
            try { var value=Read(); book.Put(value,pendingCatalog,draft); Result=value; Window.Close(); }
            catch(Exception e) { Feedback(Problem.Explain(e),true); }
        }
        void ShowPath() {
            var field=Field<TextBox>("CatalogPath"); field.Text=path==null?"默认目录":Path.GetFileName(path); field.ToolTip=path;
            if(draft!=null) {field.Text="本站独立目录（待保存）";field.ToolTip=draft.Source;}
            Btn("Clear").IsEnabled=path!=null || draft!=null;
        }
        void Feedback(string message,bool warning) {
            var status=Field<TextBlock>("Feedback"); status.Foreground=warning?Brushes.SaddleBrown:Brushes.Teal; status.Text=message;
        }
        void UpdateSharedButton(string slug) {
            string url=null;
            try { url=Relay.Normalize(endpoint.Text); } catch(Problem) { }
            bool available=path==null && draft==null && url!=null && Relay.ValidModel(slug) && book.Data!=null &&
                book.Data.Items.Any(x=>(saved==null || saved.Id!=x.Id) && x.Url==url && x.Model==slug && x.Catalog!=null);
            Btn("UseShared").Visibility=available?Visibility.Visible:Visibility.Collapsed;
        }
        void UseShared() {
            try {
                string slug=model.Text.Trim(),url=Relay.Normalize(endpoint.Text);
                string file=book.SharedCatalog(saved==null?null:saved.Id,url,slug);
                Problem.Require(file!=null,"同站目录缺失或有多个不同版本，请在高级设置中选择 JSON。");
                var bytes=Store.Read(file);
                var data=Store.CatalogData(file);
                var levels=data.Levels(slug);
                Problem.Require(data.models.Count(m=>m.slug==slug)==1 && levels.Length>0,"同站目录未列出此模型的档位。");
                Problem.Require(bytes.SequenceEqual(Store.Read(file)),"来源目录发生变化，请重试。");
                ForgetDetection(); source=url; directory=data; path=file; pendingCatalog=bytes;
                Manual.IsChecked=false; ShowLevels.IsChecked=true;
                SetChoices(data.models.Select(m=>m.slug).Distinct().ToArray(),slug);
                ShowPath(); Field<Expander>("Advanced").IsExpanded=true;
                Feedback("已选同站目录（"+data.models.Length+" 个模型，当前模型 "+levels.Length+" 档）。保存时独立复制，未测试密钥权限。",false);
            } catch(Exception e) { Feedback(Problem.Explain(e),true); }
        }
        void UpdateLevels(string slug,string selected) {
            slug=(slug??"").Trim();
            if(lastModel!=null && lastModel!=slug) { ForgetDetection(); Manual.IsChecked=false; ShowLevels.IsChecked=false; Feedback("",false); }
            lastModel=slug;
            UpdateSharedButton(slug);
            Btn("Save").Content=slug.Length==0 ? "识别并保存" : "保存站点";
            var hint=hints.FirstOrDefault(m=>m.Id==slug);
            var known=directory!=null ? directory.Levels(slug) : hint==null || hint.Levels==null ? new string[0] : hint.Levels;
            bool measured=detected!=null && detected.Model==slug && detected.Menu().Length>0;
            if(measured) known=detected.Menu();
            Field<TextBlock>("ImageStatus").Text=detected==null?"同时检测图片输入":"图片输入："+detected.ImageLabel();
            bool available=known.Length>0;
            bool manual=!available && path==null;
            Field<StackPanel>("Levels").Visibility=slug.Length>0 ? Visibility.Visible : Visibility.Collapsed;
            Manual.Visibility=manual ? Visibility.Visible : Visibility.Collapsed;
            ShowLevels.Visibility=available ? Visibility.Visible : Visibility.Collapsed;
            if(!available) ShowLevels.IsChecked=false;
            ShowLevels.Content="在本地菜单显示全部 "+known.Length+" 档";
            var values=manual && Manual.IsChecked==true ? Reasoning.Options : known;
            if(selected!=null && selected!="auto" && !values.Contains(selected)) selected="auto";
            string sourceText=available ? (directory==null?"接口声明":"本地目录")+" · "+known.Length+" 档" :
                (directory==null ? "接口未声明档位" : "目录未声明档位");
            if(measured) sourceText="检测配置 · 接口确认 "+known.Count(v=>v!="ultra")+" 档";
            else if(available && directory==null && hint!=null && hint.Default!=null) sourceText+=" · 默认 "+Reasoning.Label(hint.Default);
            Field<TextBlock>("LevelSource").Text=sourceText+"。自动使用模型默认值；沿用保留原设置。"+
                (values.Contains("ultra")?"\n"+Detection.UltraNote:"");
            Efforts.Children.Clear();
            foreach(var value in new string[]{"auto",null}.Concat(values)) {
                var label=value==null ? "沿用" : value=="auto" ? "自动" : Reasoning.Label(value);
                var option=new RadioButton {Content=label,Tag=value,IsChecked=value==selected,
                    ToolTip=value==null ? "保留官方模式下的思考档位" : value=="auto" ? "让模型自行使用默认档位" :
                        value=="ultra" ? Detection.UltraNote : "本站默认档位 · "+value};
                System.Windows.Automation.AutomationProperties.SetName(option,label);
                Efforts.Children.Add(option);
            }
        }
        void SetChoices(string[] ids,string suggested) {
            string old=model.Text.Trim();
            string chosen=SelectedEffort;
            settingChoices=true;
            try {
                choices=ids; model.ItemsSource=ids;
                model.Text=ids.Contains(old)?old:suggested??"";
            } finally {settingChoices=false;}
            UpdateLevels(model.Text,model.Text==old && old.Length>0?chosen:"auto");
        }
        void Pick() {
            try {
                var dialog=new OpenFileDialog {Title="选择 Codex 模型目录",Filter="JSON 模型目录|*.json",CheckFileExists=true};
                if(dialog.ShowDialog(Window)!=true) return;
                var file=dialog.FileName;
                Problem.Require(!new Uri(file).IsUnc,"请选择本地文件。");
                var data=Store.CatalogData(file);
                ForgetDetection(); path=file; directory=data; pendingCatalog=null; ShowPath();
                var list=data.models.Select(m=>new ModelHint {Id=m.slug}).ToArray();
                SetChoices(list.Select(m=>m.Id).Distinct().ToArray(),Discovery.Choose(list,model.Text,book.CurrentModel));
                Feedback(Store.CatalogSummary(path),false);
            } catch(Exception e) { Feedback(Problem.Explain(e),true); }
        }
        Relay Read() {
            string url=Relay.Normalize(endpoint.Text);
            var id=saved==null?Relay.NewId():saved.Id;
            string secret=Relay.ReadKey(key.Password,saved,url);
            Problem.Require(secret.Length<8 || !url.Contains(secret),"请只在密钥栏填写 API 密钥。");
            return new Relay { Id=id, Name=name.Text.Trim()=="" ? book.NameFor(url,id) : name.Text.Trim(),
                Url=url,Key=secret,Model=model.Text.Trim(),Catalog=path,Models=choices,Hints=hints,Detected=detected,
                AutoEffort=SelectedEffort=="auto",Effort=SelectedEffort=="auto"?null:SelectedEffort,ShowLevels=ShowLevels.IsChecked==true };
        }
        internal static bool ConfirmTest(Window window,Relay value) {
            Problem.Require(Relay.ValidModel(value.Model),"请先填写模型 ID。");
            string note=value.Effort=="ultra"?"本次按 Codex 的 Ultra 预设发送 max。":"";
            return MessageBox.Show(window,"向 "+value.Url+" 的 "+value.Model+" 发送一条简短的测试消息，可能产生少量费用。"+note+"继续吗？",
                "测试连接",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
        }
        void ForgetDetection() {
            if(detected!=null && detected.Generated && (draft==null || (saved!=null && saved.Detected!=null && saved.Detected.Generated && saved.Catalog==path))) {
                path=null; directory=null; pendingCatalog=null;
            }
            draft=null; detected=null;
            Field<Expander>("Report").Visibility=Visibility.Collapsed;
            Field<TextBlock>("Details").Text="";
            Field<TextBlock>("ImageStatus").Text="同时检测图片输入";
            ShowPath();
        }
        void ShowResult(Relay site,Connection.EffortReport report) {
            var box=Field<Expander>("Report");
            box.Visibility=Visibility.Visible;
            var details=Field<TextBlock>("Details");
            details.Text=report.Details;
            var result=report.Result;
            if(report.Interrupted || (result.Levels.Length==0 && !result.Image.HasValue)) {
                box.IsExpanded=true;
                Feedback(report.Interrupted?"检测中止，保留原设置。":"本次未确认能力，保留原设置。",true);
                return;
            }
            CatalogDraft next=null;
            string warning=null;
            try {
                next=book.Prepare(site,result);
                if(next!=null && pendingCatalog!=null && !pendingCatalog.SequenceEqual(next.Before)) {
                    Feedback("同站目录已变化，请重新选择后再检测。",true); return;
                }
            } catch(Exception e) { warning=Problem.Explain(e); }
            if(next==null && path!=null) {
                box.IsExpanded=true;
                Feedback((warning??"当前目录不含唯一的同名模型。")+" 已保留原设置。",true); return;
            }
            var menu=result.Menu();
            string chosen=SelectedEffort;
            if(menu.Length>0) {
                Manual.IsChecked=false; ShowLevels.IsChecked=true;
                if(!menu.Contains(chosen)) chosen="auto";
            }
            result.Generated=next!=null;
            detected=result; draft=next;
            ShowPath(); UpdateLevels(site.Model,chosen);
            box.IsExpanded=false;
            string summary=menu.Length==0?"未确认可配置档位，保留已有档位。":"接口确认 "+result.Levels.Length+" 档。"+(result.LocalUltra?"另可选 Ultra 本地预设。":"");
            if(next!=null) summary+="保存站点后生成本站独立目录。";
            else summary+=(warning??"未找到匹配的本机目录。")+" 可保存检测结果，Codex 菜单和图片设置仍取决于客户端。";
            Feedback(summary,next==null || menu.Length==0);
        }
        async void Probe(Request request,bool quick=false) {
            if(cancel!=null) return;
            bool saveAfter=false;
            try {
                var site=Read();
                if(request==Request.Test && !ConfirmTest(Window,site)) return;
                source=site.Url;
                endpoint.Text=site.Url;
                cancel=new CancellationTokenSource();
                var token=cancel.Token;
                Field<StackPanel>("Fields").IsEnabled=Btn("Save").IsEnabled=Btn("Test").IsEnabled=false;
                Btn("Cancel").Content="停止";
                if(request==Request.Models || (request==Request.Efforts && site.Model.Length==0)) {
                    Feedback(Entry.Discovering,false);
                    var list=await Connection.Models(site,token);
                    token.ThrowIfCancellationRequested();
                    hints=list;
                    var ids=hints.Select(h=>h.Id).ToArray();
                    var allowed=directory==null ? list : list.Where(h=>directory.models.Any(m=>m.slug==h.Id)).ToArray();
                    string suggestion=Discovery.Choose(allowed,site.Model,book.CurrentModel);
                    if(directory==null) SetChoices(ids,suggestion);
                    else SetChoices(directory.models.Select(m=>m.slug).Distinct().ToArray(),suggestion);
                    saveAfter=quick && Relay.ValidModel(model.Text);
                    if(model.Text.Length==0) { Feedback("未识别出合适的文本模型，请选择或手填模型 ID。",true); return; }
                    Feedback("已获取 "+ids.Length+" 个模型。"+(path==null?"可从列表中更换。":"仍选用本地目录。"),false);
                    site=Read();
                }
                if(request==Request.Efforts) {
                    Problem.Require(Relay.ValidModel(site.Model),"请先填写模型 ID。");
                    if(MessageBox.Show(Window,"站点："+site.Url+"\n模型："+site.Model+"\n\n检测 Low、Medium、High、XHigh、Max 和随机色块图片。最多 "+Reasoning.ProbeCount+" 次请求，可能产生费用。\n\nMax 通过后可选 Ultra 本地预设，不单独发请求。自动协作能力尚未验证。\n\n检测结果会填入当前窗口，保存后生效。继续吗？",
                        "检测可用思考档位",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) {
                        Feedback("已取消检测。",false); return;
                    }
                    var progress=new Progress<string>(step=>{
                        if(cancel!=null && cancel.Token==token && !token.IsCancellationRequested) Feedback(Entry.Discovering+"  "+step,false);
                    });
                    Field<Expander>("Report").Visibility=Visibility.Collapsed;
                    Feedback(Entry.Discovering+"  1/"+Reasoning.ProbeCount+" · Low",false);
                    var report=await Connection.CheckEfforts(site,token,progress);
                    token.ThrowIfCancellationRequested();
                    ShowResult(site,report);
                } else if(request==Request.Test) {
                    Feedback(Entry.Testing,false);
                    Feedback(await Connection.Test(site,token),false);
                }
            } catch(OperationCanceledException) { Feedback("已取消。",true); }
              catch(Exception e) { Feedback(Problem.Explain(e)+(quick || model.Text.Trim().Length==0?" 也可手填模型 ID。":""),true); }
            finally {
                if(cancel!=null) cancel.Dispose(); cancel=null;
                Field<StackPanel>("Fields").IsEnabled=Btn("Save").IsEnabled=Btn("Test").IsEnabled=true;
                Btn("Cancel").Content="取消";
            }
            if(saveAfter) Save();
        }
    }
}
