using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Tomlyn;
using Tomlyn.Model;
using Tomlyn.Syntax;

namespace Switcher {
    internal sealed class Problem : Exception {
        public readonly int HttpStatus;
        public Problem(string message,int httpStatus=0) : base(message) { HttpStatus=httpStatus; }
        public static void Require(bool test, string message) { if (!test) throw new Problem(message); }
        public static string Explain(Exception e) {
            if (e is Problem) return e.Message;
            if (e is CryptographicException) return "无法解密数据，请使用创建数据的 Windows 账户。";
            if (e is UnauthorizedAccessException) return "没有读写权限，请检查配置文件夹的权限。";
            if (e is IOException) return "文件被占用或读写失败，请检查文件和磁盘空间。";
            return "无法处理配置，请检查文件内容和格式。";
        }
    }

    internal sealed partial class Config {
        public const string ProviderKey = "model_provider", CatalogKey = "model_catalog_json", Id = "cnmoai";
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        public readonly string Text, Provider, Catalog;
        public readonly byte[] Bytes;
        public readonly bool Missing;
        public readonly TomlTable Root, Block;
        public readonly DocumentSyntax Doc;
        readonly bool bom;
        public bool IsRelay { get { return Provider == Id; } }
        public bool IsDefault { get { return Provider == null || Provider == "openai"; } }
        public bool HasProfile { get { return Root.ContainsKey("profile"); } }
        public string Mode { get { return HasProfile ? "指定了配置档" : IsRelay ? "中转站" : IsDefault ? "官方默认" : "其他服务商"; } }

        static T Value<T>(TomlTable map, string key) where T : class {
            object item;
            if (map == null || !map.TryGetValue(key, out item)) return null;
            Problem.Require(item is T, "配置字段类型有误：" + key);
            return (T)item;
        }
        public Config(byte[] bytes, bool missing=false) {
            Missing=missing;
            Bytes = bytes;
            bom = bytes.Length >= 3 && bytes[0] == 239 && bytes[1] == 187 && bytes[2] == 191;
            Text = Utf8.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
            Doc = Toml.Parse(Text);
            Problem.Require(!Doc.HasErrors, "TOML 格式有误，请检查重复字段或语法。" );
            Root = Toml.ToModel(Doc);
            Provider = Value<string>(Root, ProviderKey);
            Catalog = Value<string>(Root, CatalogKey);
            Block = Value<TomlTable>(Value<TomlTable>(Root, "model_providers"), Id);
        }
        public void CheckBlock() {
            Uri url;
            Problem.Require(Block != null && !String.IsNullOrWhiteSpace(Value<string>(Block, "name")) &&
                Uri.TryCreate(Value<string>(Block, "base_url"), UriKind.Absolute, out url) &&
                url.Scheme == Uri.UriSchemeHttps && String.IsNullOrEmpty(url.UserInfo) &&
                Value<string>(Block, "wire_api") == "responses" &&
                Block.ContainsKey("requires_openai_auth") && Object.Equals(Block["requires_openai_auth"], false),
                "中转站配置不完整，或与原有连接方式不兼容。" );
        }
        public string Model { get { return Value<string>(Root, "model"); } }
        public TomlTable ProviderBlock(string id) {
            return Value<TomlTable>(Value<TomlTable>(Root, "model_providers"), id);
        }
        public static string Quote(string value) {
            Problem.Require(!value.Any(Char.IsControl), "配置字段不能包含换行或控制字符。");
            return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }
        static string KeyPart(BareKeyOrStringValueSyntax key) {
            var quoted = key as StringValueSyntax;
            return quoted == null ? key.ToString().Trim() : quoted.Value;
        }
        static bool IsTable(KeySyntax name, params string[] path) {
            return new[] { KeyPart(name.Key) }.Concat(name.DotKeys.Select(k => KeyPart(k.Key))).SequenceEqual(path);
        }
        void RemoveProvider(StringBuilder result, string id) {
            // TOML permits both inline auth and a separate auth table, even after unrelated sections.
            var block = ProviderBlock(id);
            var auth = Value<TomlTable>(block, "auth");
            var tables = Doc.Tables.Where(t => IsTable(t.Name, "model_providers", id) ||
                IsTable(t.Name, "model_providers", id, "auth")).ToArray();
            Problem.Require(Relay.Managed(id) && auth != null && auth.Count == 2 && auth.ContainsKey("command") &&
                auth.ContainsKey("args") && block.Count == 5 && block.ContainsKey("name") && block.ContainsKey("base_url") &&
                Object.Equals(Value<string>(block,"wire_api"), "responses") && block.ContainsKey("supports_websockets") &&
                Object.Equals(block["supports_websockets"], false) && tables.Any(t => IsTable(t.Name,"model_providers",id)) &&
                tables.All(t => t.Items.Any()), "助手生成的服务商配置已被外部改动，请先检查文件。");
            foreach (var table in tables.Reverse()) {
                int first = table.OpenBracket.Span.Start.Offset;
                int after = Text.IndexOf('\n', table.Items.Last().Value.Span.End.Offset+1);
                result.Remove(first, (after<0 ? Text.Length : after+1)-first);
            }
        }
        internal Config WithoutInactiveProvider(string id) {
            Problem.Require(id!=Provider,"不能清理正在使用的服务商。");
            var result=new StringBuilder(Text);
            RemoveProvider(result,id);
            var clean=Edited(result.ToString());
            Problem.Require(clean.ProviderBlock(id)==null && clean.Provider==Provider,"服务商配置清理校验失败。");
            return clean;
        }
        public Config Rewrite(string removeId, string provider, string catalog, string model, string definition) {
            Problem.Require(!HasProfile, "已指定 profile，不能只切换全局配置。" );
            var values = new Dictionary<string,string> { {ProviderKey, provider}, {CatalogKey,catalog}, {"model",model} };
            string eol = Text.Contains("\r\n") ? "\r\n" : "\n";
            var result = new StringBuilder(Text);
            if (removeId != null) RemoveProvider(result, removeId);
            var found = new HashSet<string>();
            // Syntax spans keep comments, quoted keys, multiline values and nested tables intact.
            foreach (var entry in Doc.KeyValues.Reverse()) {
                string key = KeyPart(entry.Key.Key);
                if (!values.ContainsKey(key)) continue;
                Problem.Require(found.Add(key) && entry.Value is StringValueSyntax, "顶层配置不明确，已停止切换。" );
                int start = entry.Value.Span.Start.Offset, end = entry.Value.Span.End.Offset + 1;
                string wanted = values[key];
                if (wanted != null) {
                    if ((string)Root[key] != wanted) {
                        string replacement = Quote(wanted);
                        if (Text[start]=='\'' && !wanted.Contains("'")) replacement="'"+wanted+"'";
                        result.Remove(start, end-start).Insert(start, replacement);
                    }
                } else {
                    int first = entry.Key.Key.Span.Start.Offset;
                    int line = Text.LastIndexOf('\n', first) + 1;
                    int stop = Text.IndexOf('\n', end);
                    int next = stop < 0 ? Text.Length : stop + 1;
                    if (String.IsNullOrWhiteSpace(Text.Substring(end, next - end))) result.Remove(line, next-line);
                    else result.Remove(first, end-first);
                }
            }
            foreach (string k in new[] { "model", CatalogKey, ProviderKey }) {
                Problem.Require(found.Contains(k) == Root.ContainsKey(k), "配置写法无法安全修改。" );
                if (!found.Contains(k) && values[k]!=null) result.Insert(0, k + " = " + Quote(values[k]) + eol);
            }
            if (definition != null) {
                if (result.Length>0 && result[result.Length-1]!='\n') result.Append(eol);
                result.Append(definition.Replace("\n",eol));
            }
            var updated = new Config(Utf8.GetBytes((bom ? "\uFEFF" : "") + result.ToString()));
            Problem.Require(updated.Provider == provider && updated.Catalog == catalog && updated.Model == model &&
                (removeId == null || removeId == provider || updated.ProviderBlock(removeId) == null),
                "切换结果校验失败。" );
            return updated;
        }
    }

    internal class ModelFile {
        public Model[] models { get; set; }
        public class Level { public string effort { get; set; } }
        public class Model {
            public string slug { get; set; }
            public string[] input_modalities { get; set; }
            public Level[] supported_reasoning_levels { get; set; }
        }
        public string[] Levels(string slug) {
            var model=models.FirstOrDefault(m=>m.slug==slug);
            var levels=model==null ? null : model.supported_reasoning_levels;
            if(levels==null) return new string[0];
            return Reasoning.Options.Where(e=>levels.Any(v=>v!=null && v.effort==e)).ToArray();
        }
    }
    internal class Manifest {
        public VersionEntry[] versions { get; set; }
        public class VersionEntry { public string file { get; set; } public string sha256 { get; set; } }
    }
    internal sealed class Store {
        public readonly string Home, FileName, CatalogPath, Template, Versions, History, Initial;
        public string CatalogSetting { get { return CatalogPath.Replace('\\','/'); } }
        public Store(string dir) {
            Home = Path.GetFullPath(dir);
            FileName = Path.Combine(Home, "config.toml");
            Versions = Path.Combine(Home, "config-versions");
            Template = Path.Combine(Versions, "relay-provider-block.toml");
            History = Path.Combine(Versions, "switcher-history");
            Initial = Path.Combine(Versions, "v0-plus-original.toml");
            CatalogPath = Path.Combine(Home,"model-catalogs", "cnmoai-relay-models.json");
        }
        internal static byte[] Read(string name) {
            Problem.Require(File.Exists(name), "找不到 " + Path.GetFileName(name) + "。" );
            Problem.Require(new FileInfo(name).Length <= 16777216, "文件过大，无法安全读取。" );
            return File.ReadAllBytes(name);
        }
        internal static T Json<T>(string name) {
            string data = new UTF8Encoding(false, true).GetString(Read(name)).TrimStart('\uFEFF');
            try { return new JavaScriptSerializer { MaxJsonLength = 16777216 }.Deserialize<T>(data); }
            catch (Exception) { throw new Problem(Path.GetFileName(name) + " 格式有误。" ); }
        }
        public static ModelFile CatalogData(string path) {
            var f = Json<ModelFile>(path);
            Problem.Require(f != null && f.models != null && f.models.Length > 0 &&
                f.models.All(m => m != null && Relay.ValidModel(m.slug)), "模型目录为空或结构有误。" );
            return f;
        }
        public static string CatalogSummary(string path) {
            var f=CatalogData(path);
            int n = f.models.Count(m => m.input_modalities != null && m.input_modalities.Contains("image"));
            return String.Format("{0} 个模型，{1} 个标注支持图片", f.models.Length, n);
        }
        // A missing file is represented in memory until the user explicitly applies a switch.
        public Config Current() {
            return File.Exists(FileName) ? new Config(Read(FileName)) : new Config(new byte[0],true);
        }
        public string BaselinePath { get {return Path.Combine(Versions,"switcher-initial.dpapi");} }
        public bool HasInitial { get {return File.Exists(Initial) || File.Exists(BaselinePath);} }
        public void RequireUnchanged(Config before) {
            if(before.Missing) {
                Problem.Require(!File.Exists(FileName) && !Directory.Exists(FileName),"已检测到新配置，请刷新后重试。");
                return;
            }
            Unchanged(before);
        }
        void SaveInitial(Config before) {
            if(HasInitial || !before.IsDefault || before.HasProfile || before.Catalog!=null || before.Root.ContainsKey("openai_base_url")) return;
            // Include a marker so even an empty first configuration has a verifiable snapshot.
            var data=ProtectedData.Protect(new byte[]{1}.Concat(before.Bytes).ToArray(),null,DataProtectionScope.CurrentUser);
            string temp=BaselinePath+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                WriteNew(temp,data);
                File.Move(temp,BaselinePath);
                Problem.Require(Original().Bytes.SequenceEqual(before.Bytes),"初始快照校验失败，已停止切换。");
            } finally { if(File.Exists(temp)) File.Delete(temp); }
        }
        public Config Original() {
            if(File.Exists(BaselinePath)) {
                var raw=ProtectedData.Unprotect(Read(BaselinePath),null,DataProtectionScope.CurrentUser);
                Problem.Require(raw.Length>0 && raw[0]==1,"初始快照格式错误。");
                var baseline=new Config(raw.Skip(1).ToArray());
                Problem.Require(baseline.IsDefault && !baseline.HasProfile && baseline.Catalog==null && !baseline.Root.ContainsKey("openai_base_url"),"初始配置与预期不符。");
                return baseline;
            }
            byte[] data = Read(Initial);
            var m = Json<Manifest>(Path.Combine(Versions, "manifest.json"));
            var entry = m == null || m.versions == null ? null : m.versions.SingleOrDefault(v => v != null && Path.GetFileName(v.file) == Path.GetFileName(Initial));
            using (var sha = SHA256.Create()) {
                string hash = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
                Problem.Require(entry != null && String.Equals(hash, entry.sha256, StringComparison.OrdinalIgnoreCase),
                    "初始配置与清单校验值不符，无法还原。" );
            }
            var cfg = new Config(data);
            Problem.Require(cfg.IsDefault && cfg.Catalog == null && cfg.Block == null && cfg.Root.Count > 0, "初始配置与预期不符。" );
            return cfg;
        }
        public string[] Backups() {
            if (!Directory.Exists(History)) return new string[0];
            return Directory.GetFiles(History, "*.dpapi").OrderByDescending(x => x, StringComparer.Ordinal).ToArray();
        }
        public Config Saved(string path) {
            Problem.Require(Backups().Contains(path), "备份已不存在。" );
            return new Config(ProtectedData.Unprotect(Read(path), null, DataProtectionScope.CurrentUser));
        }
        internal static void WriteNew(string path, byte[] bytes) {
            using (var s = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                s.Write(bytes, 0, bytes.Length);
                s.Flush(true);
            }
        }
        void Unchanged(Config before) {
            Problem.Require((File.GetAttributes(FileName) & (FileAttributes.ReparsePoint | FileAttributes.ReadOnly)) == 0,
                "配置是只读文件或链接，无法替换。" );
            Problem.Require(before.Bytes.SequenceEqual(Read(FileName)), "配置刚被其他程序修改，请刷新后重试。" );
        }
        public void Commit(Config before, Config after, Action ensureIdle) {
            Problem.Require(!before.Bytes.SequenceEqual(after.Bytes), "已经是目标配置，无需修改。" );
            ensureIdle();
            RequireUnchanged(before);
            Directory.CreateDirectory(History);
            SaveInitial(before);
            string key = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff") + "-" + Guid.NewGuid().ToString("N");
            string backup = Path.Combine(History, key + ".dpapi");
            string tmp = Path.Combine(Home, ".switch-" + key + ".tmp");
            WriteNew(backup, ProtectedData.Protect(before.Bytes, null, DataProtectionScope.CurrentUser));
            Problem.Require(before.Bytes.SequenceEqual(Saved(backup).Bytes), "加密备份校验失败。" );
            try {
                WriteNew(tmp, after.Bytes);
                Problem.Require(Read(tmp).SequenceEqual(after.Bytes), "临时文件校验失败。" );
                ensureIdle();
                RequireUnchanged(before);
                if(before.Missing) File.Move(tmp,FileName);
                else File.Replace(tmp, FileName, null);
                Problem.Require(Read(FileName).SequenceEqual(after.Bytes), "写入后内容发生了变化，请核对配置或还原备份。" );
            } finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }
}
