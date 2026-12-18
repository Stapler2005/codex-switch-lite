using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace Switcher {
    class Verify {
        static readonly Encoding Utf = new UTF8Encoding(false);
        static int checks;
        static void Assert(bool ok, string name) {
            if (!ok) throw new Exception("FAIL " + name);
            Console.WriteLine("PASS " + name); checks++;
        }
        static void Rejected(Action action, string name) {
            try { action(); } catch (Problem) { Assert(true, name); return; }
            Assert(false, name);
        }
        static void Fake() {
            string dir = Path.Combine(Environment.CurrentDirectory, "fixtures", "配置-"+Guid.NewGuid().ToString("N"));
            var s = new Store(dir);
            Directory.CreateDirectory(s.Versions);
            Directory.CreateDirectory(Path.GetDirectoryName(s.CatalogPath));
            const string block = "[model_providers.cnmoai]\nname = 'test'\nbase_url = 'https://example.invalid'\nrequires_openai_auth = false\nwire_api = 'responses'\n";
            const string json = "{\"models\":[{\"slug\":\"test\",\"input_modalities\":[\"text\",\"image\"]}]}";
            const string text = "\uFEFF# 中文 🧪\r\ntext = '''line\r\nmodel_provider = 'untouched'\r\n[not.table]\r\n'''\r\n[profiles.x]\r\nmodel_provider = 'nested'\r\n";
            File.WriteAllBytes(s.FileName, Utf.GetBytes(text));
            File.WriteAllBytes(s.Initial, Utf.GetBytes(text));
            using (var sha = SHA256.Create()) {
                string hash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(s.Initial))).Replace("-", "");
                File.WriteAllText(Path.Combine(s.Versions,"manifest.json"), "{\"versions\":[{\"file\":\"v0-plus-original.toml\",\"sha256\":\"" + hash + "\"}]}");
            }
            File.WriteAllText(s.Template, block);
            var initial = s.Current();
            var book=new RelayStore(s); book.Load(initial);
            var a=new Relay {Id=Relay.NewId(),Name="站点 A",Url="https://a.invalid/v1",Key="fake-token-1",Model="test",Catalog=s.CatalogPath};
            var b=new Relay {Id=Relay.NewId(),Name="站点 B",Url="https://b.invalid/v1",Key="fake-token-2",Model="model-b"};
            Rejected(() => book.Put(a), "missing catalog blocks relay");
            File.WriteAllText(s.CatalogPath, "{}");
            Rejected(() => book.Put(a), "invalid catalog blocks relay");
            File.WriteAllText(s.CatalogPath, json);
            Assert(book.Data.Items.Single().Key==null,"legacy metadata imported without secret");
            book.Put(a); book.Put(b);
            Assert(!Utf.GetString(File.ReadAllBytes(book.Vault)).Contains(a.Key),"encrypted profiles");
            var other=new RelayStore(s); other.Load(initial);
            Assert(other.Get(a.Id).Key==a.Key && other.Get(b.Id).Key==b.Key,"profiles reload independently");
            var relay=book.Plan(initial,a);
            Assert(relay.Provider==a.Id && relay.Model=="test" && relay.Catalog==s.CatalogSetting && relay.Bytes[0]==239 && !relay.Text.Contains(a.Key), "relay, auth, Unicode, BOM");
            Rejected(() => s.Commit(initial, relay, () => { throw new Problem("busy"); }), "running guard");
            Assert(s.Backups().Length==0 && s.Current().Bytes.SequenceEqual(initial.Bytes), "busy makes no changes");
            book.Apply(initial,a,delegate {});
            Rejected(()=>book.Delete(a.Id),"cannot delete active site");
            Rejected(()=>other.Delete(b.Id),"stale changes blocked");
            Assert(book.Bound(s.Current()).Key==a.Key,"auth uses active encrypted binding");
            var backup = s.Backups().First();
            Assert(!Utf.GetString(File.ReadAllBytes(backup)).Contains("untouched") && s.Saved(backup).Bytes.SequenceEqual(initial.Bytes), "encrypted exact backup");
            Assert(book.Plan(s.Current(),a).Bytes.SequenceEqual(relay.Bytes), "idempotent relay");
            var plus = book.Plan(s.Current(),null);
            Assert(plus.Bytes.SequenceEqual(initial.Bytes), "Plus preserves nested settings, multiline, comments, CRLF");
            const string otherTable = "# keep this\r\n[desktop]\r\nlocaleOverride = 'zh-CN'\r\n";
            var separateAuth = relay.Text.Replace("[model_providers."+a.Id+"]", "[model_providers . '"+a.Id+"']")
                .Replace("auth = { command = ",otherTable+"[model_providers.\""+a.Id+"\".auth]\r\ncommand = ")
                .Replace(", args = [", "\r\nargs = [\r\n").Replace("] }\r\n",",\r\n]");
            var reformatted = new Config(Utf.GetBytes("\uFEFF"+separateAuth));
            Assert(book.Bound(reformatted).Id==a.Id && book.Plan(reformatted,null).Text==initial.Text+otherTable,
                "separate auth, quoted provider, unrelated section, multiline args and no final newline to Plus");
            var switched=book.Plan(reformatted,b);
            Assert(switched.Provider==b.Id && switched.ProviderBlock(a.Id)==null && switched.Text.Contains(otherTable),
                "separate auth A to B preserves other tables");
            Rejected(()=>book.Plan(new Config(Utf.GetBytes(separateAuth+"\r\ncustom = true")),null),"preserve unexpected auth settings");
            Rejected(()=>book.Plan(new Config(Utf.GetBytes(relay.Text+"[model_providers."+a.Id+".custom]\nx=1")),b),"preserve unexpected provider subtable");
            book.Apply(relay,b,delegate {});
            var next=s.Current();
            Assert(next.Provider==b.Id && next.Model==b.Model && next.Catalog==null && next.ProviderBlock(a.Id)==null && !next.Text.Contains(b.Key) && book.Bound(next).Key==b.Key,"A to B changes model, key, directory");
            Assert(s.Backups().Length==2,"unique backups");
            book.Apply(next,null,delegate {});
            Assert(s.Current().Bytes.SequenceEqual(initial.Bytes),"B to Plus");
            book.Delete(b.Id);
            Assert(book.Get(b.Id)==null,"delete inactive site");
            book.Restore(s.Current(),next,delegate {});
            Assert(book.Bound(s.Current()).Name==b.Name,"encrypted history remains recoverable after removing a site");
            book.Apply(s.Current(),null,delegate {});
            Assert(s.Current().Bytes.SequenceEqual(initial.Bytes),"history to Plus");
            var updated=new Relay { Id=a.Id,Name="重命名",Key="replacement",Url=a.Url,Model=a.Model };
            book.Put(updated);
            Assert(book.Get(a.Id).Key==updated.Key && book.Bound(relay).Key==a.Key,"key edit preserves encrypted historical binding");
            book.Restore(s.Current(),relay,delegate {});
            Assert(book.Bound(s.Current()).Key==a.Key && !book.Matches(s.Current(),updated),"restore older binding without applying pending edits");
            book.Restore(s.Current(),s.Saved(backup),delegate {});
            Assert(s.Current().Bytes.SequenceEqual(initial.Bytes),"restore encrypted backup");
            s.Commit(initial,relay,delegate {});
            s.Commit(relay,s.Original(),delegate {});
            Assert(s.Current().Bytes.SequenceEqual(initial.Bytes),"v0 restore");
            File.AppendAllText(s.Initial,"# modified");
            Rejected(()=>s.Original(),"changed v0 refused");
            int guard=0;
            Rejected(()=>s.Commit(initial, relay, () => { if (++guard==2) File.AppendAllText(s.FileName,"# external"); }),"external change detected before commit");
            Assert(s.Current().Text.EndsWith("# external"), "external change kept");
            // Windows can keep a deleted filename visible until the final handle is released.
            Assert(SpinWait.SpinUntil(()=>Directory.GetFiles(dir,".switch-*.tmp").Length==0,1000), "temporary config removed");
            var quoted = new Config(Utf.GetBytes("# 中文 🧪\n  \"model_provider\" = 'openai' # keep\n"+block));
            var literal = new Config(Utf.GetBytes("model='old' # keep\n"));
            Assert(literal.Rewrite(null,null,null,"new",null).Text=="model='new' # keep\n" &&
                literal.Rewrite(null,null,null,"test'quoted",null).Model=="test'quoted", "preserve literal quotes when safe and escape apostrophes");
            var q = book.Plan(quoted, updated);
            Assert(q.Provider==updated.Id && book.Plan(q,null).Text.Contains("# keep"),"quoted keys, trailing comments, Unicode offsets");
            Rejected(()=>book.Plan(new Config(Utf.GetBytes("model_provider='other'")),updated),"do not overwrite other provider");
            Rejected(()=>book.Plan(new Config(Utf.GetBytes("model_catalog_json='other'")),null),"do not overwrite other catalog");
            Rejected(()=>book.Plan(new Config(Utf.GetBytes("profile='x'")),updated),"profile guard");
            Rejected(()=>new Config(Utf.GetBytes("k=1\nk=2")),"malformed TOML rejected");
            var ui = new PanelView(s);
            ui.SetState(null);
            Assert(((Button)ui.Window.FindName("Add")).IsEnabled && ((Button)ui.Window.FindName("Undo")).IsEnabled && !((Button)ui.Window.FindName("Reset")).IsEnabled, "UI ready / history / corrupt v0 disabled");
            var edit=new Editor(book,updated);
            Assert(((PasswordBox)edit.Window.FindName("Secret")).Password.Length==0,"secret is never displayed");
            ((TextBox)edit.Window.FindName("Endpoint")).Text="https://changed.invalid/v1";
            Assert(((ComboBox)edit.Window.FindName("Model")).Text=="","clear model on URL change");
            Render(edit.Window,"Editor.png",486);
            edit.Window.Close();
            var add=new Editor(book,null);
            ((TextBox)add.Window.FindName("Endpoint")).Text="test-abc.invalid";
            ((PasswordBox)add.Window.FindName("Secret")).Password="example-only";
            ((ComboBox)add.Window.FindName("Model")).Text="fixture-new";
            ((Button)add.Window.FindName("Save")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(add.Result!=null && add.Result.Name=="test-abc.invalid" && add.Result.Url=="https://test-abc.invalid/v1","add via UI with only address, model and dummy key");
            var update=new Editor(book,add.Result);
            ((TextBox)update.Window.FindName("SiteName")).Text="Changed";
            ((Button)update.Window.FindName("Save")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(update.Result!=null && update.Result.Name=="Changed" && update.Result.Key==add.Result.Key && update.Result.Id==add.Result.Id,"edit name and keep existing key without displaying it");
            Render(ui.Window,"List.png",558);
            ui.Window.Close();
        }
        static Store DemoHome() {
            var store=new Store(Path.Combine(Environment.CurrentDirectory,"fixtures","fresh-"+Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(store.Home);
            return store;
        }
        static void CheckLeftover() {
            var store=DemoHome();
            const string plus="model = 'official'\nmodel_reasoning_effort = 'medium'\n[desktop]\nenabled-reasoning-efforts = ['low','high']\n[model_providers.external]\nname = 'personal'\n";
            File.WriteAllText(store.FileName,plus,Utf);
            var book=new RelayStore(store); book.Load(store.Current());
            var one=new Relay {Id=Relay.NewId(),Name="Site A",Url="https://api.invalid/v1",Key="example-only-a",Model="demo",AutoEffort=true};
            var two=new Relay {Id=Relay.NewId(),Name="Site B",Url=one.Url,Key="example-only-b",Model=one.Model,AutoEffort=true};
            book.Put(one);book.Put(two);
            book.Apply(store.Current(),two,delegate{});
            var old=two.Definition(book.SmartHelper);
            book.Apply(store.Current(),one,delegate{});
            var current=store.Current();
            var before=current.Text.Replace("[model_providers.external]",old+"[model_providers.external]");
            File.WriteAllText(store.FileName,before,Utf);
            var original=store.Current();
            var replacement=new Relay {Id=two.Id,Name="Site B2",Url=two.Url,Key="example-only-new",Model=two.Model,AutoEffort=true};
            book.Put(replacement);
            var planned=book.Plan(original,replacement);
            Assert(planned.Provider==two.Id && planned.ProviderBlock(one.Id)==null && planned.ProviderBlock("external")!=null &&
                book.Revision(planned)==replacement.Revision && !planned.Text.Contains(two.Revision),"same endpoint: verified stale target before active, new revision and foreign table preserved");
            Assert(store.Current().Text==before && book.Plan(new Config(Utf.GetBytes(current.Text+old)),replacement).Text==planned.Text,
                "preview is read-only and independent of provider order");
            var asPlus=new Config(Utf.GetBytes(plus+old));
            Assert(book.Plan(asPlus,replacement).Provider==two.Id,"verified inactive binding while using official mode");
            foreach(var bad in new[]{old.Replace(two.Url,"https://unrelated.invalid/v1"),old.Replace(two.Name,"changed"),
                old.Replace(two.Revision,Guid.NewGuid().ToString("N")),old.Replace(two.Revision,one.Revision),
                old.Replace("RelayAuth-140.exe","other.exe"),old.Replace("--provider-auth","other"),
                old+"custom = true\n",old+"[model_providers."+two.Id+".more]\nvalue=42\n"}) {
                Rejected(()=>book.Plan(new Config(Utf.GetBytes(current.Text+bad)),replacement),"refuse unknown, altered or unowned target");
            }
            int count=store.Backups().Length;
            Rejected(()=>book.Apply(original,replacement,delegate{throw new Problem("busy");}),"running guard still protects stale target");
            Assert(store.Current().Text==before && store.Backups().Length==count,"blocked cleanup does not touch configuration or backups");
            book.Apply(original,replacement,delegate{});
            Assert(book.Bound(store.Current()).Key==replacement.Key && store.Saved(store.Backups()[0]).Text==before,
                "same endpoint: encrypted backup of both blocks and correct independent key");
            book.Apply(store.Current(),one,delegate{});
            Assert(book.Bound(store.Current()).Key==one.Key,"same endpoint: original key retained");
            book.Apply(store.Current(),null,delegate{});
            Assert(store.Current().Text==plus,"stale binding cleanup returns to exact official settings");
        }
        static void FirstRun() {
            var store=DemoHome();
            var start=store.Current();
            var book=new RelayStore(store); book.Load(start);
            var ui=new PanelView(store,new SimulatedApp()); ui.SetState(null);
            Assert(start.Missing && book.Data.Items.Count==0 && !File.Exists(store.FileName) && !store.HasInitial,"clean install starts read-only");
            Assert(((Button)ui.Window.FindName("Add")).IsEnabled && !((Button)ui.Window.FindName("Reset")).IsEnabled,"fresh UI available without v0");
            ui.Window.Close();
            var a=new Relay {Id=Relay.NewId(),Name="Demo",Url="https://example.invalid/v1",Key="mock-only-example",Model="coding-demo",AutoEffort=true};
            book.Put(a);
            Assert(!File.Exists(store.FileName) && !store.HasInitial,"site save does not create live config");
            Rejected(()=>book.Apply(start,a,delegate {throw new Problem("busy");}),"no initial writes while running");
            book.Apply(start,a,delegate{});
            Assert(store.HasInitial && store.Original().Bytes.Length==0 && store.Saved(store.Backups()[0]).Bytes.Length==0,"empty initial and first encrypted history reopen");
            Assert(book.Bound(store.Current()).AutoEffort && store.Current().Effort==null && store.Current().Catalog==null,"automatic model default needs no catalog");
            book.Apply(store.Current(),null,delegate{});
            Assert(store.Current().IsDefault && store.Current().Bytes.Length==0,"return to clean official config");
            var conflict=DemoHome(); var original=conflict.Current();
            File.WriteAllText(conflict.FileName,"# second process\n");
            Rejected(()=>conflict.Commit(original,new Config(Utf.GetBytes("model='sample'")),delegate{}),"refuse late file creation");
            Assert(conflict.Current().Text.Contains("second process"),"external config retained");
            var info=Discovery.Parse(Utf.GetBytes("{\"data\":[{\"id\":\"text-embedding-3\"},{\"id\":\"gpt-image-1\"},{\"id\":\"coding-demo\",\"supported_reasoning_levels\":[{\"effort\":\"high\"},\"low\",\"strange\",\"high\"],\"default_reasoning_effort\":\"high\"},{\"id\":\"coding-demo\"},{\"id\":\"mock-only-example\"}]}"),a.Key);
            Assert(info.Length==3 && Discovery.Choose(info,null,null)==a.Model && info[2].Default=="high" && info[2].Levels.SequenceEqual(new[]{"low","high"}),"filter echoes and duplicate IDs, pick coding model and normalize metadata");
            Assert(Discovery.Choose(info.Take(2).ToArray(),null,null)=="","no automatic choice among non-text IDs");
            var more=Discovery.Parse(Utf.GetBytes("{\"models\":[{\"slug\":\"model-a\"},{\"slug\":\"model-b\",\"is_default\":true,\"supportedReasoningEfforts\":[{\"reasoningEffort\":\"medium\"}]}]}"),a.Key);
            Assert(Discovery.Choose(more,null,null)=="model-b" && Discovery.Choose(more,"model-a",null)=="model-a" && more[1].Levels.Single()=="medium","prefer saved selection, then service default");
            Assert(Discovery.Parse(Utf.GetBytes("[\"small\",\"large\"]"),a.Key).Length==2,"simple array listing");
            Rejected(()=>Discovery.Parse(Utf.GetBytes("{}"),a.Key),"missing model list");
            var clean=DemoHome();
            File.WriteAllText(clean.FileName,"model = 'official'\nmodel_reasoning_effort = 'xhigh'\n[desktop]\nlocaleOverride = 'zh-CN'\n");
            var official=clean.Current(); var manager=new RelayStore(clean); manager.Load(official);
            a.Hints=info; a.Models=info.Select(m=>m.Id).ToArray(); a.AutoEffort=false; a.Effort="max";
            Rejected(()=>manager.Put(a),"unadvertised effort blocked");
            a.Effort="high"; a.ShowLevels=true;
            manager.Put(a);manager.Apply(official,a,delegate{});
            Assert(clean.Current().Effort=="high" && clean.Current().ReadLevels().VisibilityLiteral.Contains("low") && clean.Current().Catalog==null,"apply discovered levels without JSON");
            var fresh=new RelayStore(clean);fresh.Load(clean.Current());
            Assert(fresh.Get(a.Id).KnownLevels().SequenceEqual(new[]{"low","high"}) && fresh.Matches(clean.Current(),fresh.Get(a.Id)),"remote levels persist per site");
            Assert(fresh.NameFor(a.Url,"new") == "example.invalid", "domain default name");
            var sample=new PanelView(clean,new SimulatedApp()); sample.SetState(null);
            ((TextBlock)sample.Window.FindName("Location")).Text=@"%USERPROFILE%\.codex\config.toml";
            Render(sample.Window,"Panel.png",558);sample.Window.Close();
            var form=new Editor(fresh,fresh.Get(a.Id));Render(form.Window,"Detected.png",538);form.Window.Close();
            var empty=new Editor(fresh,null); Render(empty.Window,"Quick.png",538);empty.Window.Close();
            fresh.Apply(clean.Current(),null,delegate{});
            Assert(clean.Current().Bytes.SequenceEqual(official.Bytes) && clean.Original().Bytes.SequenceEqual(official.Bytes),"remote effort returns to exact official config and original snapshot");
            const string custom="model_provider = 'openai'\r\nmodel = 'original'\r\n  \"model_reasoning_effort\"  = 'xhigh' # 中文注释\r\n[desktop]\r\nenabled-reasoning-efforts = ['high','xhigh']\r\n";
            File.WriteAllBytes(clean.FileName,Utf.GetBytes(custom));
            var auto=new Relay {Id=Relay.NewId(), Name="Auto", Url="https://auto.invalid/v1", Model="auto-test", Key="fixture-only-a", AutoEffort=true};
            fresh.Put(auto);
            fresh.Apply(clean.Current(),auto,delegate{});
            Assert(clean.Current().Effort==null && clean.Current().Text.Contains("中文注释"),"automatic mode preserves inline comments");
            fresh.Apply(clean.Current(),fresh.Get(a.Id),delegate{});
            fresh.Apply(clean.Current(),auto,delegate{});
            var again=new RelayStore(clean); again.Load(clean.Current());
            again.Apply(clean.Current(),null,delegate{});
            Assert(clean.Current().Bytes.SequenceEqual(Utf.GetBytes(custom)),"quoted automatic to fixed to automatic roundtrip with explicit official provider");
            Assert(clean.Original().Bytes.SequenceEqual(official.Bytes),"initial snapshot never overwritten by subsequent switches");
            var baseline=Store.Read(clean.BaselinePath);
            Assert(!Utf.GetString(baseline).Contains("official"),"initial snapshot protected");
            baseline[baseline.Length-1]^=1;File.WriteAllBytes(clean.BaselinePath,baseline);
            bool rejected=false;
            try {clean.Original();} catch(CryptographicException) {rejected=true;} catch(Problem) {rejected=true;}
            Assert(rejected,"corrupt encrypted snapshot rejected");
        }
        static void CheckLevels() {
            var dir=Path.Combine(Environment.CurrentDirectory,"fixtures","levels-"+Guid.NewGuid().ToString("N"));
            var store=new Store(dir);
            Directory.CreateDirectory(Path.GetDirectoryName(store.CatalogPath));
            string json=String.Join(",",Reasoning.Options.Select(v=>"{\"effort\":\""+v+"\"}"));
            File.WriteAllText(store.CatalogPath,"{\"models\":[{\"slug\":\"fixture-six\",\"supported_reasoning_levels\":["+json+"]},{\"slug\":\"fixture-five\",\"supported_reasoning_levels\":["+json.Substring(0,json.LastIndexOf(','))+"]}]}");
            var a=new Relay{Id=Relay.NewId(),Name="Station 6",Url="https://six.invalid/v1",Key="mock-only-test-A",Model="fixture-six",Catalog=store.CatalogPath,ShowLevels=true};
            var b=new Relay{Id=Relay.NewId(),Name="Station 5",Url="https://five.invalid/v1",Key="mock-only-test-B",Model="fixture-five",Catalog=store.CatalogPath,ShowLevels=true,Effort="max"};
            Assert(Store.CatalogData(store.CatalogPath).Levels(a.Model).SequenceEqual(Reasoning.Options),"all six catalog levels in supported order");
            var app=new Editor(new RelayStore(store),a);
            var options=(System.Windows.Controls.Primitives.UniformGrid)app.Window.FindName("Efforts");
            Assert(options.Children.Count==8 && options.Children.OfType<RadioButton>().Skip(2).Select(x=>x.Tag as string).SequenceEqual(Reasoning.Options),"six editor options plus auto and inherit");
            Render(app.Window,"Levels.png",538); app.Window.Close();
            var testCases=new[]{
                "model = 'plus'\n",
                "model = 'plus'\nmodel_reasoning_effort = 'medium'\n[windows]\nsandbox = 'elevated'\n",
                "\uFEFFmodel = 'plus'\r\nmodel_reasoning_effort = 'xhigh' # keep\r\n[desktop] # keep\r\nlocaleOverride = 'zh-CN'\r\n[features]\nrespect_system_proxy = true\n",
                "model = 'plus'\nmodel_reasoning_effort = 'medium'\n[desktop]\nenabled-reasoning-efforts = [\n 'low', # keep\n 'medium', 'high'\n] # custom\nother = 13\n[projects.'D:\\test']\ntrust_level='trusted'\n",
                "model = 'plus'\n[desktop]\n'enabled-reasoning-efforts' = []\n[plugins.test]\nenabled = true\n"
            };
            int i=0;
            foreach(string text in testCases) {
                ++i;
                File.WriteAllBytes(store.FileName,Utf.GetBytes(text));
                var plus=store.Current(); var book=new RelayStore(store);book.Load(plus);
                a.Effort=null;book.Put(a);book.Put(b);
                var preview=book.Plan(plus,a);
                Assert(preview.Effort==plus.Effort && preview.Catalog==a.CatalogSetting,"show all without changing original default "+i);
                book.Apply(plus,a,delegate{});
                var first=store.Current();
                Assert(File.Exists(book.LevelsHelper) && first.Text.Contains("RelayAuth-130.exe"),"new binding keeps old switcher from leaking values "+i);
                Assert(book.Plan(first,null).Bytes.SequenceEqual(plus.Bytes),"restore exact original Plus settings "+i);
                foreach (string option in Reasoning.Options) {
                    a.Effort=option;book.Put(a);book.Apply(store.Current(),a,delegate{});
                    var active=store.Current();
                    var values=(Tomlyn.Model.TomlArray)((Tomlyn.Model.TomlTable)active.Root["desktop"])["enabled-reasoning-efforts"];
                    Assert(active.Effort==option && Reasoning.Options.All(v=>values.Contains(v)) && active.Catalog==store.CatalogSetting &&
                        book.Plan(active,null).Bytes.SequenceEqual(plus.Bytes),"apply and revert "+option+" case "+i);
                }
                var latest=store.Current();
                var reopened=new RelayStore(store);reopened.Load(latest);
                Assert(reopened.Get(a.Id).Effort=="ultra" && reopened.Bound(latest).ShowLevels,"reopen encrypted preference "+i);
                reopened.Apply(latest,reopened.Get(b.Id),delegate{});
                var second=store.Current();
                Assert(second.Effort=="max" && !second.ReadLevels().VisibilityLiteral.Contains("ultra"),"five-level site independent of six-level site "+i);
                reopened.Apply(second,null,delegate{});
                Assert(store.Current().Bytes.SequenceEqual(plus.Bytes),"A to B to Plus exact roundtrip "+i);
                reopened.Restore(store.Current(),latest,delegate{});
                reopened.Apply(store.Current(),null,delegate{});
                Assert(store.Current().Bytes.SequenceEqual(plus.Bytes),"restore historical six-level binding then Plus "+i);
            }
            b.Effort="ultra"; Rejected(()=>b.Validate(true),"do not add unadvertised Ultra to another model");
            var ordinary=new Relay {Id=Relay.NewId(),Name="Ordinary",Url="https://ordinary.invalid/v1",Model="test",Key="mock-only-test-C"};
            File.WriteAllText(store.FileName,"model = 'plus'\nmodel_reasoning_effort = 'high'\n[desktop]\nenabled-reasoning-efforts = ['medium','high']\n");
            var origin=store.Current(); var stations=new RelayStore(store); stations.Load(origin);
            stations.Put(ordinary); stations.Apply(origin,ordinary,delegate{});
            var change=store.Current().WithLevels(new Reasoning {EffortLiteral="'low'",VisibilityLiteral="['low']",HadDesktop=true});
            File.WriteAllBytes(store.FileName,change.Bytes);
            Assert(stations.Plan(change,null).Bytes.SequenceEqual(origin.Bytes),"manual changes at ordinary station do not replace Plus preferences");
            stations.Apply(change,stations.Get(a.Id),delegate{});
            var activeSix=store.Current();
            Assert(stations.Matches(activeSix,stations.Get(a.Id)),"all six applied with the selected default");
            var edited=activeSix.ReadLevels(); edited.VisibilityLiteral="['low','medium','high','xhigh','ultra']";
            Assert(!stations.Matches(activeSix.WithLevels(edited),stations.Get(a.Id)),"missing Max re-enables apply");
            edited=activeSix.ReadLevels(); edited.EffortLiteral="'medium'";
            Assert(!stations.Matches(activeSix.WithLevels(edited),stations.Get(a.Id)),"unexpected default re-enables apply");
            File.WriteAllBytes(store.FileName,activeSix.WithLevels(edited).Bytes);
            stations.Apply(store.Current(),null,delegate{});
            Assert(store.Current().Bytes.SequenceEqual(origin.Bytes),"Plus via a manually edited ordinary relay and a six-level relay");
            File.WriteAllText(store.FileName,"model = 'plus'\n[desktop]\nlocaleOverride = 'zh-CN'\n");
            origin=store.Current(); stations.Apply(origin,stations.Get(a.Id),delegate{});
            stations.Apply(store.Current(),null,delegate{});
            Assert(store.Current().Bytes.SequenceEqual(origin.Bytes),"next departure records fresh Plus preferences even when keys were removed");
            var unsupported=new Config(Utf.GetBytes("desktop = { lang='zh' }\n"));
            Rejected(()=>unsupported.ReadLevels(),"do not overwrite inline desktop tables");
        }
        static void Render(Window w,string file,int width) {
            var surface = (FrameworkElement)w.Content;
            surface.Measure(new Size(width, Double.PositiveInfinity));
            int h = (int)Math.Ceiling(surface.DesiredSize.Height);
            surface.Arrange(new Rect(0,0,width,h)); surface.UpdateLayout();
            var bmp = new RenderTargetBitmap(width,h,96,96,PixelFormats.Pbgra32);
            bmp.Render(surface);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
            using(var stream = File.Create(file)) png.Save(stream);
        }
        sealed class SimulatedApp : IDesktopApp {
            public bool Running, Tray, Consent, ForceConsent;
            public int Opens, Closes, Ends, Warnings;
            public bool IsRunning() { return Running; }
            public void Open() { Opens++; Running = true; }
            public Action RequestClose() {
                Closes++;
                if (!Tray) { Running = false; return null; }
                return delegate { Ends++; Running = false; };
            }
            public bool Confirm(bool force) {
                if (force) Warnings++;
                return force ? ForceConsent : Consent;
            }
        }
        static void TestTransport() {
            const string framework=".NETFramework,Version=v4.8";
            var binary=System.Reflection.Assembly.ReflectionOnlyLoadFrom(Path.GetFullPath("CodexSwitchLite.exe"));
            var target=binary.GetCustomAttributesData().SingleOrDefault(a=>a.AttributeType.FullName=="System.Runtime.Versioning.TargetFrameworkAttribute");
            Assert(target!=null && Object.Equals(target.ConstructorArguments[0].Value,framework) &&
                AppDomain.CurrentDomain.SetupInformation.TargetFrameworkName==framework,"published EXE and test process target .NET Framework 4.8");
            Assert(ServicePointManager.SecurityProtocol==SecurityProtocolType.SystemDefault,"OS-managed HTTPS protocol selection");
            var legacy=new WebException("private",new ArgumentException("private","sslProtocolType"),WebExceptionStatus.ReceiveFailure,null);
            Assert(Connection.TransportHint(new HttpRequestException("private",legacy)).Contains("TLS"),"recognize nested TLS runtime failure");
            Func<WebExceptionStatus,string> hint=status=>Connection.TransportHint(new HttpRequestException("private",new WebException("private",status)));
            Assert(hint(WebExceptionStatus.TrustFailure).Contains("证书") && hint(WebExceptionStatus.ProxyNameResolutionFailure).Contains("代理") &&
                hint(WebExceptionStatus.NameResolutionFailure).Contains("DNS") && !hint(WebExceptionStatus.UnknownError).Contains("private"),
                "distinct certificate, proxy and DNS errors without private details");
        }
        static void TestIdentity() {
            Assert(Relay.Normalize("api.example.invalid")=="https://api.example.invalid/v1" && Relay.Normalize("https://a.invalid/base/v1/responses/")=="https://a.invalid/base/v1","base URL and endpoint normalization");
            Rejected(()=>Relay.Normalize("http://external.invalid/v1"),"external plaintext URL refused");
            Rejected(()=>Relay.Normalize("https://example.invalid/v1?token=example"),"secret in query refused");
            Rejected(()=>Relay.ReadKey("",new Relay{Key="sample",Url="https://a.invalid/v1"},"https://b.invalid/v1"),"no key reuse after URL edit");
            int session = Process.GetCurrentProcess().SessionId;
            string path = @"C:\apps\example\app\ChatGPT.exe";
            Assert(DesktopApp.Matches(DesktopApp.Family,path,session), "installed desktop path");
            Assert(!DesktopApp.Matches("Other.App",path,session), "unrelated ChatGPT ignored");
            Assert(!DesktopApp.Matches(DesktopApp.Family,path,session+1), "other Windows session ignored");
            Assert(!DesktopApp.Matches(DesktopApp.Family,@"C:\apps\app\resources\codex.exe",session), "CLI and helper excluded");
            var seen = new HashSet<int> { 35, 36 };
            Assert(DesktopApp.IsMain("ChatGPT.exe",5,seen) && !DesktopApp.IsMain("ChatGPT.exe --type=renderer",5,seen)
                && !DesktopApp.IsMain("ChatGPT.exe",35,seen) && !DesktopApp.IsMain(null,5,seen), "exclude children and uncertain identities");
        }
        static void TestButtons(Store store) {
            var fake = new SimulatedApp();
            var ui = new PanelView(store, fake, fake.Confirm);
            var w = ui.Window;
            w.ShowInTaskbar = false; w.ShowActivated = false; w.Opacity = 0;
            var open = (Button)w.FindName("OpenCodex");
            var close = (Button)w.FindName("CloseCodex");
            var change = (Button)w.FindName("Switch");
            var state = (TextBlock)w.FindName("State");
            int phase=0;
            string error=null;
            var clock=Stopwatch.StartNew();
            var probe=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(80) };
            var frame=new DispatcherFrame();
            Action<Button> click=button => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            probe.Tick += delegate {
                try {
                    if (clock.Elapsed.TotalSeconds>16) throw new Exception("timed out at phase "+phase);
                    if (!open.IsEnabled || state.Text.Contains("正在检查")) return;
                    switch (phase++) {
                        case 0:
                            Assert(!close.IsEnabled, "close disabled when desktop is absent");
                            click(open);
                            Assert(!open.IsEnabled && !close.IsEnabled && !change.IsEnabled, "actions locked while opening");
                            break;
                        case 1:
                            Assert(fake.Opens==1 && close.IsEnabled && !change.IsEnabled, "open and lock config on detection");
                            click(close);
                            Assert(fake.Closes==0 && fake.Running,"declining close leaves running instance");
                            fake.Consent=true; fake.Tray=true; click(close);
                            break;
                        case 2:
                            Assert(fake.Closes==1 && fake.Warnings==1 && fake.Ends==0 && close.IsEnabled,"declining second warning leaves tray instance");
                            fake.ForceConsent=true; click(close);
                            break;
                        case 3:
                            Assert(fake.Ends==1 && fake.Warnings==2 && !close.IsEnabled,"confirmed tray exit changes button state");
                            fake.Tray=false; click(open);
                            break;
                        case 4:
                            Assert(fake.Opens==2 && close.IsEnabled,"reopen after exit");
                            click(close);
                            break;
                        default:
                            Assert(!close.IsEnabled && fake.Closes==3 && fake.Warnings==2 && fake.Ends==1,"normal close needs no extra prompt");
                            frame.Continue=false;
                            break;
                    }
                } catch (Exception e) { error=e.Message; frame.Continue=false; }
            };
            w.Show(); probe.Start();
            Dispatcher.PushFrame(frame);
            probe.Stop(); w.Close();
            if (error!=null) throw new Exception("FAIL " + error);
        }
        static void WindowLifecycle() {
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var store = DemoHome();
            File.WriteAllText(store.FileName,"model='fixture'\n");
            var original = store.Current();
            TestButtons(store);
            app.ShutdownMode = ShutdownMode.OnLastWindowClose;
            var ui = new PanelView(store);
            var window = ui.Window;
            window.ShowInTaskbar = false;
            window.ShowActivated = false;
            window.Opacity = 0;
            var state = (TextBlock)window.FindName("State");
            var refresh = (Button)window.FindName("Refresh");
            string initial = state.Text;
            int phase = 0;
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            var probe = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(75) };
            probe.Tick += delegate {
                if (elapsed.Elapsed.TotalSeconds > 16) { probe.Stop(); window.Close(); return; }
                if (state.Text == initial || state.Text == "waiting") return;
                phase++;
                Console.WriteLine("UI refresh " + phase + " at " + elapsed.ElapsedMilliseconds + " ms");
                if (phase == 1) {
                    refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                if (phase < 4) state.Text = "waiting";
                else { probe.Stop(); window.Close(); }
            };
            probe.Start();
            app.Run(window);
            Assert(phase == 4 && elapsed.Elapsed.TotalSeconds >= 5.8, "WPF startup, manual refresh, repeated automatic refresh and close");
            Assert(store.Current().Bytes.SequenceEqual(original.Bytes), "window lifecycle leaves config unchanged");
        }
        static void CheckDetection() {
            string dir=Path.Combine(Environment.CurrentDirectory,"fixtures","catalog-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var store=new Store(dir);
            var book=new RelayStore(store);
            var cache=Path.Combine(dir,"models_cache.json");
            string raw="{\"etag\":\"local-cache-only\",\"models\":[{\"slug\":\"fixture-a\",\"input_modalities\":[\"text\",\"image\"],\"default_reasoning_level\":\"high\",\"context_window\":8192},{\"slug\":\"fixture-b\",\"description\":\"keep\"}]}";
            File.WriteAllText(cache,raw);
            File.WriteAllText(store.FileName,"model='original'\nmodel_reasoning_effort='xhigh'\n[desktop]\nenabled-reasoning-efforts = ['low', 'ultra', 'persistent']\n");
            var before=store.Current(); book.Load(before);
            var first=new Relay{Id=Relay.NewId(),Name="one",Url="https://test.invalid/v1",Model="fixture-a",Key="mock-only-test-A",AutoEffort=true,ShowLevels=true};
            var second=new Relay{Id=Relay.NewId(),Name="two",Url=first.Url,Model=first.Model,Key="mock-only-test-B",AutoEffort=true,ShowLevels=true};
            first.Detected=new Detection{Model=first.Model,Image=false,Levels=new[]{"medium","high"},Generated=true};
            second.Detected=Detection.FromProbe(second.Model,new[]{"low","max"},true);
            second.Detected.Generated=true;
            Assert(second.Detected.LocalUltra && !second.Detected.Levels.Contains("ultra"),"Max creates a desktop-only preset");
            Assert(!Detection.FromProbe(first.Model,new[]{"ultra","high"},null).Menu().Contains("ultra"),"literal Ultra cannot replace Max");
            var one=book.Prepare(first,first.Detected);
            Assert(one!=null && !File.Exists(book.Vault),"staging a profile does not persist it");
            File.AppendAllText(cache," ");
            Rejected(()=>book.Put(first,null,one),"changed template blocks stale detection");
            File.WriteAllText(cache,raw);
            book.Put(first,null,one);
            string a=File.ReadAllText(first.Catalog);
            Assert(!a.Contains("image") && !a.Contains("local-cache-only") && a.Contains("context_window") && a.Contains("keep") && !a.Contains(first.Key),"negative image result preserves model fields, excludes cache headers and credentials");
            var two=book.Prepare(second,second.Detected);
            book.Put(second,null,two);
            Assert(first.Catalog!=second.Catalog && File.ReadAllText(first.Catalog)==a && File.ReadAllText(cache)==raw && File.ReadAllText(second.Catalog).Contains("image"),"two keys at one endpoint maintain independent image capabilities");
            Assert(book.Get(first.Id).KnownLevels().SequenceEqual(new[]{"medium","high"}) && book.Get(second.Id).KnownLevels().SequenceEqual(new[]{"low","max","ultra"}),"per-key reasoning options remain independent");
            book.Apply(before,first,delegate{});
            var aConfig=store.Current();
            Assert(aConfig.Catalog==first.CatalogSetting && aConfig.Effort==null && aConfig.ReadLevels().VisibilityLiteral=="[\"medium\", \"high\", \"persistent\"]","detected menu isolates official preferences and retains other flags");
            book.Apply(aConfig,second,delegate{});
            Assert(store.Current().Catalog==second.CatalogSetting && book.Bound(store.Current()).Key==second.Key,"switch binds second catalog and its own key");
            book.Apply(store.Current(),null,delegate{});
            Assert(store.Current().Bytes.SequenceEqual(before.Bytes),"Plus restored byte-for-byte after two detected relay profiles");
            var legacy=new Relay{Id=Relay.NewId(),Name="legacy",Url=first.Url,Model=first.Model,Key="mock-only-test-old",ShowLevels=true,Effort="max"};
            legacy.Detected=new Detection{Model=legacy.Model,Levels=new[]{"low","max"},Image=true,Generated=true};
            book.Put(legacy,null,book.Prepare(legacy,legacy.Detected));
            var oldCatalog=Store.Read(legacy.Catalog);
            var oldVault=Store.Read(book.Vault);
            var form=new Editor(book,legacy);
            var presets=((System.Windows.Controls.Primitives.UniformGrid)form.Window.FindName("Efforts")).Children.OfType<RadioButton>();
            Assert(presets.Any(o=>(string)o.Tag=="ultra") && presets.Single(o=>o.IsChecked==true).Tag.ToString()=="max","offer Ultra for saved v1.5.0 Max while retaining selected Max");
            form.Window.Close();
            Assert(!legacy.Detected.LocalUltra && Store.Read(book.Vault).SequenceEqual(oldVault) && Store.Read(legacy.Catalog).SequenceEqual(oldCatalog),"opening and cancelling migration makes no writes");
            var migrate=new Editor(book,legacy);
            ((System.Windows.Controls.Primitives.UniformGrid)migrate.Window.FindName("Efforts")).Children.OfType<RadioButton>().Single(o=>(string)o.Tag=="ultra").IsChecked=true;
            ((Button)migrate.Window.FindName("Save")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(migrate.Result!=null && migrate.Result.Catalog!=legacy.Catalog && Store.Read(legacy.Catalog).SequenceEqual(oldCatalog) && migrate.Result.Effort=="ultra" &&
                Store.CatalogData(migrate.Result.Catalog).Levels(legacy.Model).Contains("ultra") && !migrate.Result.Detected.Levels.Contains("ultra"),"migration saves a private catalog without rewriting the prior one");
            book.Apply(store.Current(),migrate.Result,delegate{});
            Assert(store.Current().Effort=="ultra" && store.Current().ReadLevels().VisibilityLiteral.Contains("ultra"),"new local preset applies to active relay");
            book.Apply(store.Current(),null,delegate{});
            Assert(store.Current().Bytes.SequenceEqual(before.Bytes),"restore Plus after migrated Ultra");
            var missing=new Detection{Model="unknown",Levels=new[]{"high"},Image=true};
            Assert(CatalogDraft.Create(cache,missing)==null,"no synthetic catalog for unknown model");
            var partial=new Detection{Model=first.Model,Levels=new[]{"low"},Image=null};
            var proposal=CatalogDraft.Create(cache,partial);
            Assert(proposal.Preview.models[0].input_modalities.Contains("image") && Utf.GetString(proposal.After).Contains("\"default_reasoning_level\":\"low\""),"unconfirmed image leaves prior modality; default must belong to detected levels");
        }
        static void Loopback(int port, string fullCatalog) {
            string path=Path.Combine(Environment.CurrentDirectory,"fixtures","localhost-"+port);
            Directory.CreateDirectory(path);
            var s=new Store(path);
            File.WriteAllText(s.FileName,"model = 'official-test'\nmodel_reasoning_effort='medium'\n");
            var b=new RelayStore(s); b.Load(s.Current());
            string prefix="http://127.0.0.1:"+port;
            var a=new Relay { Id=Relay.NewId(), Name="Local fixture",Url=prefix+"/v1", Key="mock-only-test-A",Model="fixture-a" };
            var second=new Relay { Id=Relay.NewId(), Name="Local fixture B",Url=prefix+"/second", Key="mock-only-test-B",Model="fixture-b" };
            var token=CancellationToken.None;
            var application=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var editor=new Editor(b,null);
            var window=editor.Window;
            window.ShowActivated=false; window.ShowInTaskbar=false; window.Opacity=0;
            window.Show();
            ((TextBox)window.FindName("Endpoint")).Text=prefix+"/v1/models";
            ((PasswordBox)window.FindName("Secret")).Password=a.Key;
            var button=(Button)window.FindName("Discover");
            var frame=new DispatcherFrame();
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(80) };
            var watch=Stopwatch.StartNew();
            timer.Tick+=delegate { if(button.IsEnabled || watch.Elapsed.TotalSeconds>8) frame.Continue=false; };
            window.Dispatcher.BeginInvoke(new Action(delegate { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); timer.Start(); }));
            Dispatcher.PushFrame(frame); timer.Stop();
            var model=(ComboBox)window.FindName("Model");
            Assert(button.IsEnabled && model.Items.Count==2 && model.Text==a.Model,"model discovery and default selection in editor");
            model.SelectedIndex=1;
            ((Button)window.FindName("Save")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(editor.Result!=null && editor.Result.Model=="fixture-b" && editor.Result.Url==a.Url && editor.Result.Models.Length==2,"save selection and per-site model list in UI");
            b.Delete(editor.Result.Id); application.Shutdown();
            Assert(Connection.Discover(a,token).GetAwaiter().GetResult().SequenceEqual(new[]{"fixture-a","fixture-b"}),"OpenAI style models and deduplication");
            Assert(Connection.Discover(second,token).GetAwaiter().GetResult().Single()=="fixture-b","Codex style model list");
            Assert(Connection.Test(a,token).GetAwaiter().GetResult().Contains("ms") && Connection.Test(second,token).GetAwaiter().GetResult().Contains("ms"),"separate Responses probes with distinct auth and models");
            foreach(var endpoint in new[]{"denied","redirect","bad","empty"}) {
                var broken=new Relay{Url=prefix+"/"+endpoint,Key="mock-only-test-A",Model="fixture-a"};
                Rejected(()=>Connection.Test(broken,token).GetAwaiter().GetResult(),endpoint+" response not reported as success");
            }
            b.Put(a); b.Put(second); b.Apply(s.Current(),a,delegate {});
            Assert(s.Current().Model==a.Model && !s.Current().Text.Contains(a.Key),"apply selected site without plaintext key");
            var original=s.Current();
            b.Apply(original,second,delegate {});
            b.Apply(s.Current(),null,delegate {});
            Assert(s.Current().Model=="official-test" && s.Current().Text.Contains("model_reasoning_effort='medium'"),"restore previous Plus model and keep reasoning");
            if(fullCatalog!=null) {
                a.Catalog=Path.GetFullPath(fullCatalog); a.Model="gpt-6.3-astra"; a.ShowLevels=true;
                a.Detected=Detection.FromProbe(a.Model,Reasoning.ProbeLevels,true);
                a.Detected.Generated=true;
                var staged=b.Prepare(a,a.Detected);
                Assert(staged!=null,"found exact catalog model");
                b.Put(a,null,staged);
                Assert(Store.CatalogData(a.Catalog).Levels(a.Model).SequenceEqual(Reasoning.Options),"generated six-level catalog");
            } else {
                a.AutoEffort=true;
                b.Put(a);
            }
            b.Apply(s.Current(),a,delegate {});
            var helper=a.AutoEffort ? b.SmartHelper : b.LevelsHelper;
            Assert(File.Exists(helper) && b.Bound(s.Current()).AutoEffort==a.AutoEffort,"correct helper installed for active station");
            File.Copy(Path.Combine(Environment.CurrentDirectory,"CodexSwitchLite.exe"),helper,true);
        }
        [STAThread] static int Main(string[] args) {
            Entry.LoadLibrary();
            if((args.Length==2 || args.Length==3) && args[0]=="--test-loopback") {
                try { Loopback(Int32.Parse(args[1]),args.Length==3?args[2]:null); return 0; }
                catch(Exception e) { Console.WriteLine(e is Problem || e.Message.StartsWith("FAIL") ? e.Message : e.GetType().FullName); return 1; }
            }
            if (args.Length!=0) return RelayStore.Authenticate(args);
            try { TestTransport(); CheckLevels(); CheckDetection(); Fake(); CheckLeftover(); TestIdentity(); FirstRun(); WindowLifecycle(); Console.WriteLine("Checks: " + checks); return 0; }
            catch (Exception e) { Console.WriteLine(e.GetType().FullName + ": " + (e is IOException || e is Problem || e.Message.StartsWith("FAIL") || e is System.Windows.Markup.XamlParseException ? e.Message : "Error") + "\n" + e.StackTrace); return 1; }
        }
    }
}
