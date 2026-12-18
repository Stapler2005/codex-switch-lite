using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Switcher {
    internal sealed partial class PanelView {
        bool bookReady;
        readonly Dictionary<Button,bool> switchButtons=new Dictionary<Button,bool>();
        void Report(string message,bool issue) {
            var status=Text("Outcome"); status.Text=message; status.Visibility=Visibility.Visible;
            status.Foreground=issue?Brushes.SaddleBrown:Brushes.Teal;
        }
        void Edit(Relay site) {
            if(busy || !bookReady) return;
            try {
                var dialog=new Editor(book,site); dialog.Window.Owner=Window;
                dialog.Window.ShowDialog();
                if (dialog.Result==null) return;
                Refresh();
                Report(book.ActiveId(shown)==dialog.Result.Id ? "站点已保存。点击“应用更新”后生效。" : "已保存 "+dialog.Result.Name+" · "+dialog.Result.Model+"。",false);
            } catch(Exception e) { Report(Problem.Explain(e),true); }
        }
        void Remove(Relay site) {
            if(busy) return;
            if(MessageBox.Show(Window,"从列表中删除“"+site.Name+"”？历史配置、对应的加密密钥快照及本地目录文件会保留。",
                "删除站点",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
            try { book.Delete(site.Id); Refresh(); Report("已删除站点。",false); }
            catch(Exception e) { Report(Problem.Explain(e),true); }
        }
        async void Probe(Relay site) {
            if(busy) return;
            try {
                if (!Editor.ConfirmTest(Window,site)) return;
                busy=true; operation++; working=Entry.Testing;
                Text("Outcome").Visibility=Visibility.Collapsed; Controls();
                Report(site.Name+"，"+await Connection.Test(site,CancellationToken.None),false);
            } catch(Exception e) { Report(site.Name+"，"+Problem.Explain(e),true); }
            finally { busy=false; working=null; Controls(); Poll(); }
        }
        static Button Tool(string label,string icon,Action action) {
            var button=new Button { Width=33,Height=33, Padding=new Thickness(0), Margin=new Thickness(3,0,0,0),
                Content=new TextBlock {Text=icon,FontSize=14,FontFamily=new FontFamily("Segoe MDL2 Assets")}, ToolTip=label };
            AutomationProperties.SetName(button,label); button.Click+=delegate{action();}; return button;
        }
        static TextBlock Line(string text,bool title) {
            return new TextBlock {Text=text,ToolTip=text,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=title?14:12,
                FontWeight=title?FontWeights.SemiBold:FontWeights.Normal,Foreground=title?Brushes.DarkSlateGray:Brushes.DimGray};
        }
        void RenderSites() {
            Button("Switch").Content=shown.IsDefault?"使用中":"切换";
            Text("Mode").Text=shown.HasProfile?shown.Mode:shown.IsDefault?"官方模式":shown.IsRelay?"原有中转站":shown.Mode;
            if(Relay.Managed(shown.Provider)) {
                var bound=book.Bound(shown);
                var stored=book.Get(shown.Provider);
                Text("Mode").Text=bound.Name+(stored==null || stored.Revision!=bound.Revision ? "  ·  历史配置" : "");
            }
            Text("Mode").ToolTip=Text("Mode").Text;
            var rows=Find<StackPanel>("Sites");
            foreach(var site in book.Data.Items) {
                bool active=site.Id==book.ActiveId(shown), same=book.Matches(shown,site);
                bool ready=!String.IsNullOrEmpty(site.Key);
                var grid=new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
                var meta=new StackPanel {Margin=new Thickness(0,0,6,0),VerticalAlignment=VerticalAlignment.Center};
                grid.Children.Add(meta);
                meta.Children.Add(Line(site.Name+(active && !same?"  ·  待更新":""),true));
                string status=site.ShowLevels?"  ·  全部档位":"";
                if(site.Detected!=null) {
                    int verified=site.Detected.Menu().Count(v=>v!="ultra");
                    status="  ·  "+(verified>0?verified+" 档"+(site.Detected.LocalUltra?" + Ultra 预设":"")+" · ":"")+"图片"+site.Detected.ImageLabel();
                }
                meta.Children.Add(Line(new Uri(site.Url).Authority+"  ·  "+(site.Model??"未选模型")+
                    (site.Effort==null?"":"  ·  "+Reasoning.Label(site.Effort))+status,false));
                if (!ready) { var hint=Line("请编辑并填入新密钥",false); hint.Foreground=Brushes.SaddleBrown; meta.Children.Add(hint); }
                var tools=new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
                grid.Children.Add(tools); Grid.SetColumn(tools,1);
                var test=Tool("测试连接 · "+site.Name,"\uE9D9",()=>Probe(site)); test.IsEnabled=ready;
                tools.Children.Add(test);
                tools.Children.Add(Tool("编辑 · "+site.Name,"\uE70F",()=>Edit(site)));
                var remove=Tool("删除 · "+site.Name,"\uE74D",()=>Remove(site)); remove.IsEnabled=!active; tools.Children.Add(remove);
                var apply=new Button {Content=same?"使用中":active?"应用更新":"切换",Height=34,Width=92,Margin=new Thickness(8,0,0,0),
                    ToolTip=ready?site.Url+"  ·  "+site.Model:"请先编辑站点并填入密钥"};
                AutomationProperties.SetName(apply,apply.Content+" · "+site.Name);
                apply.Click+=delegate {Change("switch",site);}; tools.Children.Add(apply);
                switchButtons[apply]=ready && !same;
                rows.Children.Add(new Border {Child=grid,BorderThickness=new Thickness(0,1,0,0),BorderBrush=Brushes.Gainsboro,Padding=new Thickness(0,9,0,9)});
            }
            if (rows.Children.Count==0) rows.Children.Add(Line("尚未添加中转站",false));
        }
    }
}
