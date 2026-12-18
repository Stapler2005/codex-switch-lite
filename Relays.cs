using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Tomlyn.Model;

namespace Switcher {
    internal sealed class Relay {
        public string Id { get; set; }
        public string Revision { get; set; }
        public string Name { get; set; }
        public string Url { get; set; }
        public string Key { get; set; }
        public string Model { get; set; }
        public string Catalog { get; set; }
        public string[] Models { get; set; }
        public string Effort { get; set; }
        public bool ShowLevels { get; set; }
        public ModelHint[] Hints {get;set;}
        public bool AutoEffort {get;set;}
        public Detection Detected {get;set;}
        public bool UsesLevels() { return Effort!=null || ShowLevels || AutoEffort; }
        public string[] KnownLevels() {
            if(Detected!=null && Detected.Model==Model && Detected.Menu().Length>0) return Detected.Menu();
            if(Catalog!=null) return Store.CatalogData(Catalog).Levels(Model);
            var hint=(Hints??new ModelHint[0]).FirstOrDefault(h=>h!=null && h.Id==Model);
            return hint==null || hint.Levels==null ? new string[0] : Reasoning.Options.Where(v=>hint.Levels.Contains(v)).ToArray();
        }
        public const string LegacyId = "rs_00000000000000000000000000000001";
        public static string NewId() { return "rs_" + Guid.NewGuid().ToString("N"); }
        public static bool Managed(string id) { return id != null && Regex.IsMatch(id, @"\Ars_[a-f0-9]{32}\z"); }
        public static bool ValidModel(string value) {
            return !String.IsNullOrWhiteSpace(value) && value.Length<=256 && !value.Any(c => Char.IsWhiteSpace(c) || Char.IsControl(c));
        }
        public static string Normalize(string input) {
            string text = (input ?? "").Trim().TrimEnd('/');
            if (text.Length>0 && !text.Contains("://")) text="https://"+text;
            Uri uri;
            Problem.Require(text.Length<=1500 && !text.Contains("\\") && !text.Any(Char.IsWhiteSpace) && !text.Any(Char.IsControl) &&
                Uri.TryCreate(text,UriKind.Absolute,out uri) && uri.Host.Length>0 && uri.UserInfo=="" && uri.Query=="" && uri.Fragment=="" &&
                (uri.Scheme=="https" || (uri.Scheme=="http" && uri.IsLoopback)),
                "请输入 HTTPS API 地址，不含账号、参数或密钥。本机地址可用 HTTP。");
            uri = new Uri(text);
            string path = uri.AbsolutePath.TrimEnd('/');
            foreach (string suffix in new[]{"/responses","/models","/chat/completions"})
                if(path.EndsWith(suffix,StringComparison.OrdinalIgnoreCase)) { path=path.Substring(0,path.Length-suffix.Length); break; }
            return uri.GetLeftPart(UriPartial.Authority)+(path.Length==0 ? "/v1" : path);
        }
        public static string ReadKey(string input, Relay saved, string url) {
            string key=(input??"").Trim();
            if (key.StartsWith("Bearer ",StringComparison.OrdinalIgnoreCase)) key=key.Substring(7).Trim();
            if (key.Length==0 && saved!=null && !String.IsNullOrEmpty(saved.Key)) {
                Problem.Require(url==saved.Url,"地址已变化，请重新输入对应密钥。旧密钥不会发往新地址。");
                key=saved.Key;
            }
            Problem.Require(key.Length>0 && key.Length<=4096 && key.All(c=>c>=33 && c<=126),"请输入有效的 API 密钥。");
            return key;
        }
        public void Validate(bool checkCatalog) {
            Problem.Require(Managed(Id) && !String.IsNullOrWhiteSpace(Name) && Name.Length<=90 && !Name.Any(Char.IsControl),"请输入有效的站点名称，最多 90 个字符。");
            Problem.Require(Url==Normalize(Url),"请检查 API 地址。");
            Problem.Require(ReadKey(Key,null,Url)==Key,"请检查密钥。");
            Problem.Require(ValidModel(Model),"请填写模型 ID 或从列表中选择模型。");
            Problem.Require(Key.Length<8 || (!Model.Contains(Key) && !Url.Contains(Key) && !Name.Contains(Key)),"请只在密钥栏填写 API 密钥。");
            Problem.Require(Effort==null || (!AutoEffort && Reasoning.Options.Contains(Effort)),"请重新选择思考档位。");
            if(Catalog==null && UsesLevels()) {
                var offered=KnownLevels();
                Problem.Require(!ShowLevels || offered.Length>0,"缺少可显示的档位信息。");
                Problem.Require(Effort==null || offered.Length==0 || offered.Contains(Effort),"该模型没有声明所选档位。");
            }
            if (checkCatalog && Catalog!=null) {
                Problem.Require(Path.IsPathRooted(Catalog) && !new Uri(Path.GetFullPath(Catalog)).IsUnc && Path.GetExtension(Catalog).ToLowerInvariant()==".json","请选择本机的 JSON 模型目录。");
                var data=Store.CatalogData(Catalog);
                Problem.Require(data.models.Count(m=>m.slug==Model)==1,"目录中未找到唯一的所选模型。请更换模型或清除目录。");
                if(ShowLevels || Effort!=null) {
                    var levels=data.Levels(Model);
                    Problem.Require(levels.Length>0 && (Effort==null || levels.Contains(Effort)),"模型档位已变化，请重新选择思考档位。");
                }
            }
        }
        public string CatalogSetting { get { return Catalog==null ? null : Catalog.Replace('\\','/'); } }
        public string Definition(string executable) {
            return "[model_providers."+Id+"]\nname = "+Config.Quote(Name)+"\nbase_url = "+Config.Quote(Url)+
                "\nwire_api = \"responses\"\nsupports_websockets = false\nauth = { command = "+ Config.Quote(executable.Replace('\\','/'))+
                ", args = [\"--provider-auth\", "+Config.Quote(Id)+", "+Config.Quote(Revision)+"] }\n";
        }
    }

    internal sealed class Accounts {
        public List<Relay> Items { get; set; }
        public string PlusModel { get; set; }
        public Reasoning PlusLevels { get; set; }
        public bool PlusKnown { get; set; }
        public bool ExplicitOfficial { get; set; }
        public Accounts() { Items=new List<Relay>(); }
    }
    internal sealed class RelayStore {
        readonly Store store;
        internal readonly string Folder, Vault, Helper, LevelsHelper, SmartHelper;
        internal Accounts Data;
        byte[] last;
        public RelayStore(Store source) {
            store=source;
            Folder=Path.Combine(store.Versions,"switcher-data");
            Vault=Path.Combine(Folder,"sites.dpapi");
            Helper=Path.Combine(Folder,"RelayAuth-120.exe");
            // Older versions reject this binding rather than leaving a relay override on Plus.
            LevelsHelper=Path.Combine(Folder,"RelayAuth-130.exe");
            SmartHelper=Path.Combine(Folder,"RelayAuth-140.exe");
        }
        static byte[] Seal(object item) {
            byte[] bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer { MaxJsonLength=16777216 }.Serialize(item));
            return ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser);
        }
        static T Open<T>(byte[] bytes) {
            var raw=ProtectedData.Unprotect(bytes,null,DataProtectionScope.CurrentUser);
            return new JavaScriptSerializer { MaxJsonLength=16777216 }.Deserialize<T>(Encoding.UTF8.GetString(raw));
        }
        public void Load(Config current) {
            CurrentModel=current.Model;
            last=File.Exists(Vault) ? Store.Read(Vault) : null;
            Data=last==null ? new Accounts() : Open<Accounts>(last);
            if(last==null) {
                // Carry over the legacy metadata only. Never adopt a key from an old header.
                var source=current;
                if (source.Block==null && File.Exists(store.Template)) {
                    try { source=new Config(Store.Read(store.Template)); } catch { return; }
                }
                if (source.Block!=null) {
                    try {
                        source.CheckBlock();
                        string path=File.Exists(store.CatalogPath) ? store.CatalogPath : null;
                        string[] ids=new string[0];
                        if(path!=null) try { ids=Store.CatalogData(path).models.Select(m=>m.slug).ToArray(); } catch { path=null; }
                        Data.Items.Add(new Relay { Id=Relay.LegacyId, Name=(string)source.Block["name"], Url=Relay.Normalize((string)source.Block["base_url"]),
                            Catalog=path, Models=ids, Model=current.IsRelay ? current.Model : ids.FirstOrDefault(m=>m==current.Model) ?? ids.FirstOrDefault() });
                    } catch (Problem) { }
                }
            }
        }
        public string CurrentModel {get;private set;}
        public string NameFor(string url,string id) {
            string host=new Uri(url).Authority;
            if(host.Length>80) host=host.Substring(0,80);
            string label=host;
            for(int i=2;Data.Items.Any(x=>x.Id!=id && String.Equals(x.Name,label,StringComparison.OrdinalIgnoreCase));i++)
                label=host+" ("+i+")";
            return label;
        }
        public Relay Get(string id) { return Data.Items.FirstOrDefault(s=>s.Id==id); }
        public string ActiveId(Config current) { return current.IsDefault ? null : current.IsRelay ? Relay.LegacyId : current.Provider; }
        void CheckVault() {
            Problem.Require(last==null ? !File.Exists(Vault) : File.Exists(Vault) && Store.Read(Vault).SequenceEqual(last),"站点数据在其他窗口中已更改，请刷新。");
        }
        static void WriteOnce(string path, byte[] bytes) {
            string tmp=Path.Combine(Path.GetDirectoryName(path),Path.GetRandomFileName());
            try {
                Store.WriteNew(tmp,bytes);
                if(File.Exists(path)) File.Replace(tmp,path,null); else File.Move(tmp,path);
            } finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
        void Save(Accounts next) {
            Directory.CreateDirectory(Folder);
            var bytes=Seal(next);
            Problem.Require(bytes.Length<16000000,"站点数据过大，请减少缓存的模型数量。");
            Open<Accounts>(bytes);
            CheckVault();
            WriteOnce(Vault,bytes);
            last=bytes; Data=next;
        }
        Accounts Copy() { return new Accounts { Items=new List<Relay>(Data.Items), PlusKnown=Data.PlusKnown,
            PlusModel=Data.PlusModel, PlusLevels=Data.PlusLevels, ExplicitOfficial=Data.ExplicitOfficial }; }
        // Offer local model metadata only; matching an endpoint never grants access to another site's key.
        public string SharedCatalog(string excludeId,string url,string model) {
            if(Data==null || !Relay.ValidModel(model)) return null;
            var files=Data.Items.Where(x=>x.Id!=excludeId && x.Url==url && x.Model==model && x.Catalog!=null)
                .Select(x=>x.Catalog).Distinct(StringComparer.OrdinalIgnoreCase);
            string found=null;
            foreach(string file in files) {
                if(!Path.IsPathRooted(file) || new Uri(Path.GetFullPath(file)).IsUnc || !File.Exists(file)) continue;
                if(found==null) found=file;
                else if(!Store.Read(found).SequenceEqual(Store.Read(file))) return null;
            }
            return found;
        }
        public CatalogDraft Prepare(Relay site,Detection result) {
            string file=site.Catalog;
            if(file==null) file=SharedCatalog(site.Id,site.Url,site.Model);
            if(file!=null) return CatalogDraft.Create(file,result);
            var cache=Path.Combine(store.Home,"models_cache.json");
            if(File.Exists(cache)) {
                var draft=CatalogDraft.Create(cache,result);
                if(draft!=null) return draft;
            }
            return null;
        }
        public void Put(Relay site,byte[] catalogCopy=null,CatalogDraft draft=null) {
            if(draft!=null) {
                Problem.Require(site.Detected!=null && site.Detected.Model==site.Model && site.Detected.Generated &&
                    draft.Before.SequenceEqual(Store.Read(draft.Source)),"来源目录已变化，请重新检测。");
                site.Catalog=draft.Source;
                catalogCopy=draft.After;
            }
            site.Validate(draft==null);
            Problem.Require(!Data.Items.Any(x=>x.Id!=site.Id && String.Equals(x.Name,site.Name,StringComparison.OrdinalIgnoreCase)),"站点名称已存在，请换一个名称。");
            var next=Copy();
            site.Revision=Guid.NewGuid().ToString("N");
            int i=next.Items.FindIndex(s=>s.Id==site.Id);
            if(i<0) next.Items.Add(site); else next.Items[i]=site;
            if(catalogCopy==null) { Save(next); return; }
            CheckVault();
            Problem.Require(site.Catalog!=null && (draft!=null || catalogCopy.SequenceEqual(Store.Read(site.Catalog))),"来源目录已更改，请重新选择。");
            string folder=Path.Combine(Folder,"catalogs",site.Revision);
            Directory.CreateDirectory(folder);
            string copy=Path.Combine(folder,"models.json");
            Store.WriteNew(copy,catalogCopy);
            try {
                site.Catalog=copy;
                site.Validate(true);
                Save(next);
            } catch {
                File.Delete(copy);
                throw;
            }
        }
        public void Delete(string id) {
            Problem.Require(ActiveId(store.Current())!=id,"当前站点正在使用，请先切换到其他站点或官方模式。");
            var next=Copy();
            Problem.Require(next.Items.RemoveAll(s=>s.Id==id)==1,"站点已更改，请刷新。");
            Save(next);
        }
        string Snapshot(string rev) {
            Problem.Require(rev!=null && Regex.IsMatch(rev,@"\A[0-9a-f]{32}\z"),"无法确认此站点的版本。");
            return Path.Combine(Folder,"bindings",rev+".dpapi");
        }
        public string Revision(Config cfg) { return Revision(cfg,cfg.Provider); }
        string Revision(Config cfg,string id) {
            if(!Relay.Managed(id)) return null;
            var block=cfg.ProviderBlock(id);
            var auth=block!=null && block.ContainsKey("auth") ? block["auth"] as TomlTable : null;
            var args=auth!=null && auth.ContainsKey("args") ? auth["args"] as TomlArray : null;
            Problem.Require(args!=null && args.Count==3 && Object.Equals(args[0],"--provider-auth") && Object.Equals(args[1],id) && args[2] is string
                && auth.ContainsKey("command") && (Object.Equals(auth["command"],Helper.Replace('\\','/')) ||
                    Object.Equals(auth["command"],SmartHelper.Replace('\\','/')) || Object.Equals(auth["command"],LevelsHelper.Replace('\\','/'))),"此服务商不属于当前助手，已停止切换。");
            return (string)args[2];
        }
        public Relay Bound(Config cfg) { return Bound(cfg,cfg.Provider); }
        Relay Bound(Config cfg,string id) {
            var rev=Revision(cfg,id);
            var site=Open<Relay>(Store.Read(Snapshot(rev)));
            var block=cfg.ProviderBlock(id);
            Problem.Require(site!=null && site.Id==id && site.Revision==rev &&
                Object.Equals(((TomlTable)block["auth"])["command"],HelperFor(site).Replace('\\','/')) && block.ContainsKey("base_url") &&
                Object.Equals(block["base_url"],site.Url),"服务地址或站点标识与加密记录不一致。");
            return site;
        }
        public void Check(Config cfg) {
            Problem.Require(!cfg.HasProfile,"已指定 profile，请检查全局配置。");
            Problem.Require(cfg.IsDefault || cfg.IsRelay || Relay.Managed(cfg.Provider),"检测到其他服务商，已暂停切换以保护现有设置。");
            if(cfg.IsDefault) Problem.Require(!cfg.Root.ContainsKey("openai_base_url"),"检测到官方地址覆盖设置，无法确认官方连接。");
            string known=cfg.IsRelay ? store.CatalogSetting : null;
            if (Relay.Managed(cfg.Provider)) {
                Revision(cfg);
                if(cfg.Catalog!=null) known=Bound(cfg).CatalogSetting;
            }
            Problem.Require(cfg.Catalog==null || String.Equals(known,cfg.Catalog.Replace('\\','/'),StringComparison.OrdinalIgnoreCase),"检测到其他模型目录，已暂停切换。");
        }
        public bool Matches(Config cfg, Relay site) {
            if (site==null) return cfg.IsDefault;
            if (cfg.IsRelay) return site.Id==Relay.LegacyId && site.Key==null;
            if(cfg.Provider!=site.Id || Revision(cfg)!=site.Revision || cfg.Model!=site.Model || cfg.Catalog!=site.CatalogSetting) return false;
            if((site.AutoEffort || site.Effort!=null) && cfg.Effort!=site.Effort) return false;
            if(!site.ShowLevels) return true;
            var desktop=cfg.Root.ContainsKey("desktop") ? cfg.Root["desktop"] as TomlTable : null;
            var visible=desktop!=null && desktop.ContainsKey(Config.VisibilityKey) ? desktop[Config.VisibilityKey] as TomlArray : null;
            if(visible==null) return false;
            try {
                var levels=site.KnownLevels();
                return levels.Length>0 && levels.All(e=>visible.Contains(e));
            } catch (Exception) { return false; }
        }
        string PlusFor(Config current) {
            if(current.IsDefault) return current.Model;
            if(Data.PlusKnown) return Data.PlusModel;
            try { return store.Original().Model; } catch { return current.IsRelay ? current.Model : null; }
        }
        string HelperFor(Relay site) {
            if(site.AutoEffort || (site.Catalog==null && site.UsesLevels())) return SmartHelper;
            return site.UsesLevels() ? LevelsHelper : Helper;
        }
        bool HasOverride(Config cfg) {
            if(!Relay.Managed(cfg.Provider)) return false;
            Revision(cfg);
            var auth=(TomlTable)cfg.ProviderBlock(cfg.Provider)["auth"];
            return !Object.Equals(auth["command"],Helper.Replace('\\','/'));
        }
        Reasoning Baseline(Config current) {
            if(!current.IsDefault && Data.PlusLevels!=null) return Data.PlusLevels;
            Problem.Require(!HasOverride(current),"找不到原档位设置，请使用变更前的加密备份恢复。");
            return current.ReadLevels();
        }
        void RememberBase(Config current, bool needsLevels) {
            // An ordinary station can still change the global effort while running.
            bool capture=current.IsDefault || (needsLevels && Data.PlusLevels==null);
            if(!capture && Data.PlusKnown) return;
            var data=Copy();
            if(current.IsDefault) data.ExplicitOfficial=current.Provider=="openai";
            data.PlusModel=PlusFor(current); data.PlusKnown=true;
            if(capture) {
                try { data.PlusLevels=Baseline(current); }
                catch(Problem) { if(needsLevels) throw; data.PlusLevels=null; }
            }
            Save(data);
        }
        public Config Plan(Config current,Relay site) {
            Check(current);
            string remove=Relay.Managed(current.Provider)?current.Provider:null;
            if(site==null) {
                Problem.Require(!current.Root.ContainsKey("openai_base_url"),"官方地址已被覆盖，暂停切回官方模式。");
                var provider=current.IsDefault ? current.Provider : Data.ExplicitOfficial ? "openai" : null;
                var plus=current.Rewrite(remove,provider,null,PlusFor(current),null);
                return !current.IsDefault && (HasOverride(current) || Data.PlusLevels!=null) ? plus.WithLevels(Baseline(current)) : plus;
            }
            Problem.Require(Get(site.Id)==site && !String.IsNullOrEmpty(site.Revision),"请先编辑站点并保存新密钥。");
            site.Validate(true);
            // A config rewrite may leave the target's earlier binding beside the active one.
            // Verify the historical snapshot, not the pending revision in the editor.
            var source=current;
            if(site.Id!=remove && current.ProviderBlock(site.Id)!=null) {
                var previous=Bound(current,site.Id);
                var block=current.ProviderBlock(site.Id);
                Problem.Require(block.ContainsKey("name") && Object.Equals(block["name"],previous.Name),
                    "目标服务商名称与加密记录不符，已保留原配置。");
                source=current.WithoutInactiveProvider(site.Id);
            }
            var updated=source.Rewrite(remove,site.Id,site.CatalogSetting,site.Model,site.Definition(HelperFor(site)));
            if(site.UsesLevels()) updated=updated.WithLevels(Baseline(current).For(site));
            else if(HasOverride(current)) updated=updated.WithLevels(Baseline(current));
            Problem.Require(Revision(updated)==site.Revision,"服务商校验失败。");
            return updated;
        }
        void InstallHelper(Relay site) {
            Directory.CreateDirectory(Folder);
            var helper=HelperFor(site);
            var binary=Store.Read(Assembly.GetExecutingAssembly().Location);
            if(!File.Exists(helper) || !Store.Read(helper).SequenceEqual(binary)) WriteOnce(helper,binary);
        }
        public void Apply(Config before, Relay site, Action guard) {
            var next=Plan(before,site);
            guard(); CheckVault();
            store.RequireUnchanged(before);
            RememberBase(before,site!=null && site.UsesLevels());
            if(site!=null) {
                InstallHelper(site);
                string file=Snapshot(site.Revision);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                if(!File.Exists(file)) WriteOnce(file,Seal(site));
                Problem.Require(Bound(next).Key==site.Key,"站点密钥记录校验失败。");
            }
            store.Commit(before,next,guard);
        }
        public void Restore(Config before, Config next, Action guard) {
            Relay original=null;
            if(Relay.Managed(next.Provider)) {
                original=Bound(next);
                original.Validate(true);
                guard(); InstallHelper(original);
            }
            if(!next.IsDefault && Data!=null && (before.IsDefault || (original!=null && original.UsesLevels()))) {
                guard();
                store.RequireUnchanged(before);
                RememberBase(before,original!=null && original.UsesLevels());
            }
            store.Commit(before,next,guard);
        }
        // Codex launches a local, per-home copy as its command-backed authentication provider.
        public static int Authenticate(string[] args) {
            try {
                if(args.Length!=3 || args[0]!="--provider-auth" || !Console.IsOutputRedirected) return 1;
                string path=Assembly.GetExecutingAssembly().Location;
                var dir=new FileInfo(path).Directory;
                var store=new Store(dir.Parent.Parent.FullName);
                var book=new RelayStore(store);
                if(!String.Equals(path,book.Helper,StringComparison.OrdinalIgnoreCase) &&
                    !String.Equals(path,book.LevelsHelper,StringComparison.OrdinalIgnoreCase) &&
                    !String.Equals(path,book.SmartHelper,StringComparison.OrdinalIgnoreCase)) return 1;
                var current=store.Current();
                if(!Relay.Managed(args[1]) || current.Provider!=args[1] || book.Revision(current)!=args[2]) return 1;
                var relay=book.Bound(current);
                if(!String.Equals(path,book.HelperFor(relay),StringComparison.OrdinalIgnoreCase)) return 1;
                relay.Validate(false);
                var bytes=Encoding.ASCII.GetBytes(relay.Key);
                using(var output=Console.OpenStandardOutput()) output.Write(bytes,0,bytes.Length);
                return 0;
            } catch { return 1; }
        }
    }
}
