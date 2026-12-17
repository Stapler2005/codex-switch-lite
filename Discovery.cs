using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Switcher {
    // Keep only explicit model capabilities. Untrusted provider metadata is never a Codex catalog.
    internal sealed class ModelHint {
        public string Id {get;set;}
        public string[] Levels {get;set;}
        public string Default {get;set;}
        public bool Preferred {get;set;}
        public bool Excluded {get;set;}
    }
    internal static class Discovery {
        static string Text(XElement item) {
            return item!=null && (string)item.Attribute("type")=="string" ? item.Value.Trim() : null;
        }
        static bool Flag(XElement item,bool expected) {
            return item!=null && (string)item.Attribute("type")=="boolean" && item.Value==(expected?"true":"false");
        }
        static IEnumerable<XElement> Items(XElement e) {
            if(e==null || (string)e.Attribute("type")!="array") return Enumerable.Empty<XElement>();
            return e.Elements("item");
        }
        public static ModelHint[] Parse(byte[] bytes,string key) {
            XElement top;
            var quota=new XmlDictionaryReaderQuotas {MaxDepth=24,MaxStringContentLength=262144,MaxArrayLength=65536,MaxNameTableCharCount=131072};
            try {
                using(var r=JsonReaderWriterFactory.CreateJsonReader(bytes,quota)) top=XElement.Load(r);
            } catch(Exception) { throw new Problem("模型列表格式不兼容，请手动填写模型 ID。"); }
            var result=new List<ModelHint>();
            var seen=new HashSet<string>(StringComparer.Ordinal);
            string preferred=Text(top.Element("default_model"));
            foreach(var m in Items(top.Element("data")).Concat(Items(top.Element("models"))).Concat(Items(top))) {
                string id=Text(m.Element("id"))??Text(m.Element("slug"))??Text(m);
                if(!Relay.ValidModel(id) || id.StartsWith("sk-",StringComparison.OrdinalIgnoreCase) ||
                    (!String.IsNullOrEmpty(key) && id.Contains(key)) || !seen.Add(id)) continue;
                var efforts=m.Element("supported_reasoning_levels")??m.Element("supported_reasoning_efforts")??m.Element("reasoning_efforts")??m.Element("supportedReasoningEfforts");
                var known=Items(efforts).Select(x=>Text(x)??Text(x.Element("effort"))??Text(x.Element("reasoningEffort")))
                    .Where(v=>v!=null).Select(v=>v.ToLowerInvariant()).ToArray();
                string preferredEffort=Text(m.Element("default_reasoning_level"))??Text(m.Element("default_reasoning_effort"))??Text(m.Element("defaultReasoningEffort"));
                var levels=Reasoning.Options.Where(v=>known.Contains(v)).ToArray();
                result.Add(new ModelHint { Id=id, Levels=levels,
                    Default=levels.Contains(preferredEffort)?preferredEffort:null,
                    Preferred=Flag(m.Element("is_default"),true) || Flag(m.Element("isDefault"),true) || id==preferred,
                    Excluded=Flag(m.Element("supported_in_api"),false) || Flag(m.Element("supports_responses"),false) || Text(m.Element("visibility"))=="hide" });
                if(result.Count>=2000) break;
            }
            Problem.Require(result.Count>0,"未发现可选模型，请手动填写模型 ID。");
            return result.ToArray();
        }
        static readonly Regex OtherTask=new Regex(@"(^|[-_./:])(image\d*|images|imagegen|embedding\w*|whisper|transcrib\w*|tts|dall-e|sora|realtime|audio|moderation|rerank\w*|video|speech|search-preview|deep-research)([-_./:]|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        public static string Choose(ModelHint[] list,string previous,string current) {
            if(list.Any(m=>m.Id==previous)) return previous;
            var candidates=list.Where(m=>!m.Excluded && !OtherTask.IsMatch(m.Id)).ToArray();
            var best=candidates.FirstOrDefault(m=>m.Preferred)??candidates.FirstOrDefault(m=>m.Id==current)??
                candidates.FirstOrDefault(m=>m.Id.IndexOf("codex",StringComparison.OrdinalIgnoreCase)>=0)??
                candidates.FirstOrDefault(m=>m.Id.StartsWith("gpt-",StringComparison.OrdinalIgnoreCase))??candidates.FirstOrDefault();
            return best==null ? "" : best.Id;
        }
    }
}
