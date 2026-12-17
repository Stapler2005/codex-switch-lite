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
                hints=item.Hints??new ModelHint[0];
                Field<Expander>("Advanced").IsExpanded=path!=null;
                Feedback("",false);
                if(!String.IsNullOrEmpty(item.Key)) Field<TextBlock>("KeyLabel").Text="API 密钥（已加密保存，留空保持不变）";
                else Feedback("已识别旧站，请输入新密钥。",true);
            }
            ShowPath();
            if(path!=null) try {directory=Store.CatalogData(path);} catch(Exception e) {Feedback(Problem.Explain(e),true);}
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
            Btn("Clear").Click+=delegate { path=null; directory=null; ShowLevels.IsChecked=false; Manual.IsChecked=false; UpdateLevels(model.Text,"auto"); ShowPath(); Feedback("使用服务默认目录。",false); };
            Btn("Choose").Click+=delegate { Pick(); };
            Btn("Discover").Click+=delegate { Probe(false); };
            Btn("Test").Click+=delegate { Probe(true); };
            Btn("Cancel").Click+=delegate { if(cancel!=null) cancel.Cancel(); else Window.Close(); };
            Btn("Save").Click+=delegate {
                if(String.IsNullOrWhiteSpace(model.Text)) Probe(false,true);
                else Save();
            };
            Window.PreviewKeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e) {
                if(e.Key==System.Windows.Input.Key.Escape && !model.IsDropDownOpen) {
                    e.Handled=true;
                    if(cancel!=null) cancel.Cancel(); else Window.Close();
                }
            };
            key.PasswordChanged+=delegate {
                if(key.Password.Length>0 && source==null) {
                    try {source=Relay.Normalize(endpoint.Text);} catch(Problem) { }
                }
            };
            endpoint.TextChanged+=delegate {
                if(source==null) return;
                try { if(Relay.Normalize(endpoint.Text)==source) return; } catch { }
                directory=null; hints=new ModelHint[0]; UpdateLevels(null,"auto");
                choices=new string[0]; model.ItemsSource=choices; model.Text=""; path=null; ShowPath();
                source=null;
                key.Clear(); Field<TextBlock>("KeyLabel").Text="API 密钥（地址变化时需重新输入）";
                Feedback("",false);
            };
            Window.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs args){ if(cancel!=null) { args.Cancel=true; cancel.Cancel(); } };
            Window.Closed+=delegate { key.Clear(); };
            Window.Loaded+=delegate { if(item==null) endpoint.Focus(); else key.Focus(); };
        }
        void Save() {
            try { var value=Read(); book.Put(value); Result=value; Window.Close(); }
            catch(Exception e) { Feedback(Problem.Explain(e),true); }
        }
        void ShowPath() {
            var field=Field<TextBox>("CatalogPath"); field.Text=path==null?"默认目录":Path.GetFileName(path); field.ToolTip=path;
            Btn("Clear").IsEnabled=path!=null;
        }
        void Feedback(string message,bool warning) {
            var status=Field<TextBlock>("Feedback"); status.Foreground=warning?Brushes.SaddleBrown:Brushes.Teal; status.Text=message;
        }
        void UpdateLevels(string slug,string selected) {
            slug=(slug??"").Trim();
            if(lastModel!=null && lastModel!=slug) { Manual.IsChecked=false; ShowLevels.IsChecked=false; }
            lastModel=slug;
            Btn("Save").Content=slug.Length==0 ? "识别并保存" : "保存站点";
            var hint=hints.FirstOrDefault(m=>m.Id==slug);
            var known=directory!=null ? directory.Levels(slug) : hint==null || hint.Levels==null ? new string[0] : hint.Levels;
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
            if(available && directory==null && hint!=null && hint.Default!=null) sourceText+=" · 默认 "+Reasoning.Label(hint.Default);
            Field<TextBlock>("LevelSource").Text=sourceText+"。自动使用模型默认值；沿用保留原设置。";
            Efforts.Children.Clear();
            foreach(var value in new string[]{"auto",null}.Concat(values)) {
                var label=value==null ? "沿用" : value=="auto" ? "自动" : Reasoning.Label(value);
                var option=new RadioButton {Content=label,Tag=value,IsChecked=value==selected,
                    ToolTip=value==null ? "保留官方模式下的思考档位" : value=="auto" ? "让模型自行使用默认档位" : "本站默认档位 · "+value};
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
                path=file; directory=data; ShowPath();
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
                Url=url,Key=secret,Model=model.Text.Trim(),Catalog=path,Models=choices,Hints=hints,
                AutoEffort=SelectedEffort=="auto",Effort=SelectedEffort=="auto"?null:SelectedEffort,ShowLevels=ShowLevels.IsChecked==true };
        }
        internal static bool ConfirmTest(Window window,Relay value) {
            Problem.Require(Relay.ValidModel(value.Model),"请先填写模型 ID。");
            return MessageBox.Show(window,"向 "+value.Url+" 的 "+value.Model+" 发送一条简短的测试消息，可能产生少量费用。继续吗？",
                "测试连接",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
        }
        async void Probe(bool test,bool quick=false) {
            if(cancel!=null) return;
            bool saveAfter=false;
            try {
                var site=Read();
                if(test && !ConfirmTest(Window,site)) return;
                source=site.Url;
                endpoint.Text=site.Url;
                cancel=new CancellationTokenSource();
                Field<StackPanel>("Fields").IsEnabled=Btn("Save").IsEnabled=Btn("Test").IsEnabled=false;
                Btn("Cancel").Content="停止";
                Feedback(test?Entry.Testing:Entry.Discovering,false);
                Field<TextBlock>("Feedback").ToolTip=test?"测试模型连接":"获取模型列表";
                if(test) Feedback(await Connection.Test(site,cancel.Token),false);
                else {
                    var list=await Connection.Models(site,cancel.Token);
                    if(cancel.IsCancellationRequested) throw new OperationCanceledException();
                    source=site.Url; hints=list;
                    var ids=hints.Select(h=>h.Id).ToArray();
                    var allowed=directory==null ? list : list.Where(h=>directory.models.Any(m=>m.slug==h.Id)).ToArray();
                    string suggestion=Discovery.Choose(allowed,site.Model,book.CurrentModel);
                    if(directory==null) SetChoices(ids,suggestion);
                    else SetChoices(directory.models.Select(m=>m.slug).Distinct().ToArray(),suggestion);
                    saveAfter=quick && Relay.ValidModel(model.Text);
                    if(model.Text.Length==0) Feedback("未识别出合适的文本模型，请选择或手填模型 ID。",true);
                    else Feedback("已获取 "+ids.Length+" 个模型。"+(path==null?"可从列表中更换。":"仍选用本地目录。"),false);
                }
            } catch(OperationCanceledException) { Feedback("已取消。",true); }
              catch(Exception e) { Feedback(Problem.Explain(e)+(quick?" 也可手填模型 ID 后保存。":""),true); }
            finally {
                if(cancel!=null) cancel.Dispose(); cancel=null;
                Field<StackPanel>("Fields").IsEnabled=Btn("Save").IsEnabled=Btn("Test").IsEnabled=true;
                Field<TextBlock>("Feedback").ToolTip=null;
                Btn("Cancel").Content="取消";
            }
            if(saveAfter) Save();
        }
    }
}
