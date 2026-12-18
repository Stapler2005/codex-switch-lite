using System;
using System.Linq;
using System.Text;
using Tomlyn;
using Tomlyn.Model;
using Tomlyn.Syntax;

namespace Switcher {
    internal sealed class Reasoning {
        public static readonly string[] ProbeLevels={"low","medium","high","xhigh","max"};
        public static readonly string[] Options=ProbeLevels.Concat(new[]{"ultra"}).ToArray();
        public static int ProbeCount { get { return ProbeLevels.Length+1; } }
        public static string Label(string effort) {
            switch(effort) {
                case "low": return "Low";
                case "medium": return "Medium";
                case "high": return "High";
                case "xhigh": return "XHigh";
                case "max": return "Max";
                case "ultra": return "Ultra";
                default: return "沿用原档位";
            }
        }
        // Retain the original TOML literals, including an omitted setting or an empty list.
        public string EffortLiteral {get;set;}
        public string EffortAnchor {get;set;}
        public string EffortPrefix {get;set;}
        public string VisibilityLiteral {get;set;}
        public bool HadDesktop {get;set;}

        public Reasoning For(Relay site) {
            var next=(Reasoning)MemberwiseClone();
            if (site.AutoEffort) next.EffortLiteral=null;
            else if (site.Effort!=null) next.EffortLiteral=Config.Quote(site.Effort);
            if (site.ShowLevels) {
                var existing=VisibilityLiteral==null ? new[]{"persistent"} :
                    ((TomlArray)Toml.ToModel("values = "+VisibilityLiteral)["values"]).Cast<string>().ToArray();
                var available=site.KnownLevels();
                if(site.Detected!=null && site.Detected.Model==site.Model && site.Detected.Menu().Length>0)
                    existing=existing.Where(v=>!Options.Contains(v)).ToArray();
                next.VisibilityLiteral="["+String.Join(", ",available.Union(existing).Select(Config.Quote))+"]";
                next.HadDesktop=true;
            }
            return next;
        }
    }

    internal sealed partial class Config {
        const string EffortKey="model_reasoning_effort";
        internal const string VisibilityKey="enabled-reasoning-efforts";
        const string UnsupportedLevels="思考档位配置格式不兼容，已停止切换。请检查顶层档位及 [desktop] 设置。";
        public string Effort {get {return Value<string>(Root,EffortKey);}}
        TableSyntax DesktopTable() {
            var table=Doc.Tables.OfType<TableSyntax>().SingleOrDefault(t=>IsTable(t.Name,"desktop"));
            Problem.Require((table!=null)==Root.ContainsKey("desktop"),UnsupportedLevels);
            return table;
        }
        KeyValueSyntax LevelEntry(TableSyntax table, string name) {
            var entry=(table==null ? Doc.KeyValues : table.Items).SingleOrDefault(k=>IsTable(k.Key,name));
            var map=table==null ? Root : Value<TomlTable>(Root,"desktop");
            Problem.Require(map.ContainsKey(name)==(entry!=null),UnsupportedLevels);
            if (entry!=null) {
                var list=map[name] as TomlArray;
                Problem.Require(table==null ? map[name] is string : list!=null && list.All(v=>v is string),UnsupportedLevels);
            }
            return entry;
        }
        string Literal(KeyValueSyntax entry) {
            if (entry==null) return null;
            var span=entry.Value.Span;
            return Text.Substring(span.Start.Offset,span.End.Offset-span.Start.Offset+1);
        }
        readonly string anchorId=Guid.NewGuid().ToString("N");
        public Reasoning ReadLevels() {
            var table=DesktopTable();
            var effort=LevelEntry(null,EffortKey);
            int start=effort==null ? 0 : effort.Key.Key.Span.Start.Offset;
            return new Reasoning {EffortLiteral=Literal(effort), HadDesktop=table!=null,
                EffortAnchor=effort==null ? null : "# codex-switch-lite:auto:"+anchorId,
                EffortPrefix=effort==null ? null : Text.Substring(start,effort.Value.Span.Start.Offset-start),
                VisibilityLiteral=table==null ? null : Literal(LevelEntry(table,VisibilityKey))};
        }
        Config Edited(string text) {return new Config(Utf8.GetBytes((bom ? "\uFEFF" : "")+text));}
        Config EditLevel(TableSyntax table, string name, string literal) {
            var entry=LevelEntry(table,name);
            if(Literal(entry)==literal) return this;
            string newline=Text.Contains("\r\n") ? "\r\n" : "\n";
            if(entry==null) {
                int pos=table==null ? 0 : Text.IndexOf('\n',table.CloseBracket.Span.End.Offset)+1;
                string line=name+" = "+literal+newline;
                if(table!=null && pos==0) return Edited(Text+newline+line);
                return Edited(Text.Insert(pos,line));
            }
            int start=entry.Value.Span.Start.Offset, end=entry.Value.Span.End.Offset+1;
            if(literal!=null) return Edited(Text.Remove(start,end-start).Insert(start,literal));
            int first=entry.Key.Key.Span.Start.Offset, stop=Text.IndexOf('\n',end);
            int after=stop<0 ? Text.Length : stop+1;
            if(!String.IsNullOrWhiteSpace(Text.Substring(end,after-end))) return Edited(Text.Remove(first,end-first));
            int lineStart=Text.LastIndexOf('\n',first)+1;
            return Edited(Text.Remove(lineStart,after-lineStart));
        }
        Config ApplyEffort(Reasoning target) {
            // A comment marks the original position while the model uses its own default.
            // The exact key spelling and whitespace are kept in the protected settings.
            var entry=LevelEntry(null,EffortKey);
            string slot=target.EffortAnchor;
            if(!String.IsNullOrEmpty(slot) && !String.IsNullOrEmpty(target.EffortPrefix)) {
                int pos=Text.IndexOf(slot,StringComparison.Ordinal);
                if(entry!=null && target.EffortLiteral==null && pos<0) {
                    int start=entry.Key.Key.Span.Start.Offset;
                    return Edited(Text.Remove(start,entry.Value.Span.End.Offset+1-start).Insert(start,slot));
                }
                if(pos>=0 && target.EffortLiteral!=null) {
                    int begin=Text.LastIndexOf('\n',pos)+1;
                    Problem.Require(String.IsNullOrWhiteSpace(Text.Substring(begin,pos-begin)) &&
                        Text.LastIndexOf(slot,StringComparison.Ordinal)==pos,UnsupportedLevels);
                    if(entry==null) return Edited(Text.Remove(pos,slot.Length).Insert(pos,target.EffortPrefix+target.EffortLiteral));
                    return Edited(Text.Remove(pos,slot.Length)).EditLevel(null,EffortKey,target.EffortLiteral);
                }
            }
            return EditLevel(null,EffortKey,target.EffortLiteral);
        }
        public Config WithLevels(Reasoning target) {
            Config cfg=ApplyEffort(target);
            var table=cfg.DesktopTable();
            if (table==null && target.VisibilityLiteral!=null) {
                string nl=cfg.Text.Contains("\r\n") ? "\r\n" : "\n";
                var first=cfg.Doc.Tables.FirstOrDefault();
                int pos=first==null ? cfg.Text.Length : cfg.Text.LastIndexOf('\n',first.Span.Start.Offset)+1;
                string sep=pos>0 && cfg.Text[pos-1]!='\n' ? nl : "";
                cfg=cfg.Edited(cfg.Text.Insert(pos,sep+"[desktop]"+nl));
                table=cfg.DesktopTable();
            }
            if(table!=null) cfg=cfg.EditLevel(table,VisibilityKey,target.VisibilityLiteral);
            table=cfg.DesktopTable();
            if(!target.HadDesktop && table!=null && ((TomlTable)cfg.Root["desktop"]).Count==0) {
                int start=table.OpenBracket.Span.Start.Offset,end=cfg.Text.IndexOf('\n',start);
                if(end>=0 && cfg.Text.Substring(start,end-start).TrimEnd() == "[desktop]")
                    cfg=cfg.Edited(cfg.Text.Remove(start,end-start+1));
            }
            var check=cfg.ReadLevels();
            Problem.Require(check.EffortLiteral==target.EffortLiteral && check.VisibilityLiteral==target.VisibilityLiteral,UnsupportedLevels);
            return cfg;
        }
    }
}
