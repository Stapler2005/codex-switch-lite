using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Switcher {
    // The expected answer never appears in the prompt, file name or image metadata.
    internal sealed class ImagePuzzle {
        readonly string answer;
        internal readonly object Input;
        public ImagePuzzle() {
            byte[] random=new byte[8];
            using(var rng=RandomNumberGenerator.Create()) rng.GetBytes(random);
            Color[] colors={Color.Red,Color.Lime,Color.Blue,Color.Yellow};
            answer=new string(random.Select(b=>"RGBY"[b%4]).ToArray());
            using(var bitmap=new Bitmap(528,96,PixelFormat.Format24bppRgb))
            using(var stream=new MemoryStream()) {
                using(var g=Graphics.FromImage(bitmap)) {
                    g.Clear(Color.White);
                    for(int i=0;i<random.Length;i++)
                        using(var brush=new SolidBrush(colors[random[i]%4])) g.FillRectangle(brush,16+i*64,24,48,48);
                }
                bitmap.Save(stream,ImageFormat.Png);
                Input=new[]{new {role="user",content=new object[]{
                    new {type="input_text",text="Read the 8 squares from left to right. Reply only with 8 letters, no spaces. R=red G=green B=blue Y=yellow."},
                    new {type="input_image",image_url="data:image/png;base64,"+Convert.ToBase64String(stream.ToArray())}
                }}};
            }
        }
        internal bool Matches(string value) {
            return String.Equals(String.Concat(value.Where(c=>!Char.IsWhiteSpace(c) && c!=',')),answer,StringComparison.OrdinalIgnoreCase);
        }
    }
    internal sealed class Detection {
        public string Model {get;set;}
        public string[] Levels {get;set;}
        public bool? Image {get;set;}
        public bool LocalUltra {get;set;}
        public bool Generated {get;set;}
        internal const string UltraNote="Ultra 是本地预设，按 Max 发送。自动协作能力尚未验证。";
        // Keep verified API levels separate from the extra option in the desktop menu.
        internal static Detection FromProbe(string model,IEnumerable<string> confirmed,bool? image) {
            var levels=Reasoning.ProbeLevels.Where(confirmed.Contains).ToArray();
            return new Detection {Model=model,Levels=levels,Image=image,LocalUltra=levels.Contains("max")};
        }
        public string ImageLabel() { return Image==true?"已通过":Image==false?"接口明确不支持":"未确认"; }
        public string[] Menu() {
            return Reasoning.Options.Where(x=>x=="ultra" ? LocalUltra && Levels.Contains("max") : Levels.Contains(x)).ToArray();
        }
    }
    // Stage a private copy in memory. Never construct a Codex model from a provider's /models entry.
    internal sealed class CatalogDraft {
        internal string Source;
        internal byte[] Before, After;
        internal ModelFile Preview;
        public static CatalogDraft Create(string file,Detection found) {
            if(file==null) return null;
            byte[] original=Store.Read(file);
            var json=new JavaScriptSerializer {MaxJsonLength=16777216};
            var text=new UTF8Encoding(false,true).GetString(original).TrimStart('\uFEFF');
            var root=json.DeserializeObject(text) as Dictionary<string,object>;
            object value;
            if(root==null || !root.TryGetValue("models",out value) || !(value is object[])) return null;
            var matches=((object[])value).OfType<Dictionary<string,object>>()
                .Where(m=>m.ContainsKey("slug") && Object.Equals(m["slug"],found.Model)).ToArray();
            if(matches.Length!=1) return null;
            var model=matches[0];
            var levels=found.Menu();
            if(levels.Length>0) {
                var existing=model.TryGetValue("supported_reasoning_levels",out value) ? value as object[] : null;
                model["supported_reasoning_levels"]=levels.Select(e=>{
                    var old=(existing??new object[0]).OfType<Dictionary<string,object>>()
                        .FirstOrDefault(v=>v.ContainsKey("effort") && Object.Equals(v["effort"],e));
                    var entry=old??new Dictionary<string,object> {{"effort",e}};
                    if(e=="ultra") entry["description"]=Detection.UltraNote;
                    else if(!entry.ContainsKey("description")) entry["description"]=Reasoning.Label(e);
                    return entry;
                }).ToArray();
                string preferred=model.TryGetValue("default_reasoning_level",out value)?value as string:null;
                if(preferred=="ultra" || !levels.Contains(preferred)) model["default_reasoning_level"]=levels.Contains("medium")?"medium":levels[0];
            }
            if(found.Image.HasValue) {
                var input=model.TryGetValue("input_modalities",out value)?value as object[]:null;
                var modes=(input??new object[]{"text"}).OfType<string>().Where(m=>m!="image").ToList();
                if(!modes.Contains("text")) modes.Insert(0,"text");
                if(found.Image.Value) modes.Add("image");
                model["input_modalities"]=modes.ToArray();
            }
            // models_cache.json also contains ETag and fetch timestamps; only export the model list.
            string result=json.Serialize(new {models=root["models"]});
            byte[] bytes=new UTF8Encoding(false).GetBytes(result);
            Problem.Require(bytes.Length<=16777216,"模型目录过大，无法生成本站副本。");
            var preview=json.Deserialize<ModelFile>(result);
            Problem.Require(preview.models.All(m=>m!=null && Relay.ValidModel(m.slug)),"本机模型目录结构不兼容。");
            return new CatalogDraft {Source=file, Before=original,After=bytes,Preview=preview};
        }
    }
    internal static partial class Connection {
        sealed class ImageRejected:Exception {}
        static bool RejectsImages(byte[] bytes) {
            try {
                using(var stream=new MemoryStream(bytes)) {
                    var error=((Reply)new DataContractJsonSerializer(typeof(Reply)).ReadObject(stream)).error;
                    return error!=null && (error.code=="unsupported_image_input" || error.code=="image_input_not_supported" ||
                        (error.code=="unsupported_modality" && error.param!=null && error.param.Contains("image")));
                }
            } catch(Exception) { return false; }
        }
        internal sealed class EffortReport {
            internal Detection Result;
            internal string Details;
            internal bool Interrupted;
        }
        internal static async Task<EffortReport> CheckEfforts(Relay site,CancellationToken cancel,IProgress<string> progress) {
            var lines=new List<string>();
            var confirmed=new List<string>();
            bool stopped=false;
            bool? image=null;
            int step=0;
            int count=Reasoning.ProbeCount;
            foreach(string effort in Reasoning.ProbeLevels) {
                cancel.ThrowIfCancellationRequested();
                string label=Reasoning.Label(effort);
                if(stopped) { lines.Add(label+"：未发送"); continue; }
                progress.Report((++step)+"/"+count+" · "+label);
                try {
                    var reply=await Message(site,cancel,effort).ConfigureAwait(false);
                    string got=reply.reasoning==null?null:reply.reasoning.effort;
                    if(reply.model!=site.Model) lines.Add(label+"：回复模型不同或缺失，未确认");
                    else if(!String.Equals(Answer(reply),"OK",StringComparison.OrdinalIgnoreCase)) lines.Add(label+"：回复不符合测试要求，未确认");
                    else if(got==effort) {confirmed.Add(effort);lines.Add(label+"：回复档位一致");}
                    else if(Reasoning.Options.Contains(got)) lines.Add(label+"：返回 "+Reasoning.Label(got)+"，未确认");
                    else lines.Add(label+"：未报告档位，未确认");
                } catch(Problem e) {
                    cancel.ThrowIfCancellationRequested();
                    lines.Add(label+"："+e.Message);
                    stopped=e.HttpStatus!=400 && e.HttpStatus!=422 && e.HttpStatus!=200;
                }
            }
            cancel.ThrowIfCancellationRequested();
            var result=Detection.FromProbe(site.Model,confirmed,null);
            lines.Add(result.LocalUltra ? "Ultra："+Detection.UltraNote : "Ultra：Max 未确认，未添加本地预设。");
            if(stopped) lines.Add("图片输入：未发送");
            else {
                progress.Report(count+"/"+count+" · 图片输入");
                try {
                    var puzzle=new ImagePuzzle();
                    var reply=await Message(site,cancel,confirmed.FirstOrDefault(),puzzle).ConfigureAwait(false);
                    if(reply.model!=site.Model) lines.Add("图片输入：回复模型不同或缺失，未确认");
                    else if(puzzle.Matches(Answer(reply))) {image=true; lines.Add("图片输入：已正确识别随机色块");}
                    else lines.Add("图片输入：色块顺序未答对，未确认");
                } catch(ImageRejected) {image=false; lines.Add("图片输入：接口明确不支持");}
                  catch(Problem e) {
                    cancel.ThrowIfCancellationRequested();
                    stopped=e.HttpStatus==401 || e.HttpStatus==403 || e.HttpStatus==407 || e.HttpStatus==429;
                    lines.Add("图片输入：未确认 · "+e.Message);
                }
            }
            cancel.ThrowIfCancellationRequested();
            result.Image=image;
            return new EffortReport {Details=String.Join("\n",lines),Interrupted=stopped,Result=result};
        }
    }
}
