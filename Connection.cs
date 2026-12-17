using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Switcher {
    internal static class Connection {
        [DataContract] sealed class Item {
            [DataMember] public string id {get;set;}
            [DataMember] public string slug {get;set;}
            [DataMember] public string type {get;set;}
            [DataMember] public string text {get;set;}
            [DataMember] public Item[] content {get;set;}
        }
        [DataContract] sealed class Reply {
            [DataMember] public Item[] models {get;set;}
            [DataMember] public Item[] data {get;set;}
            [DataMember] public Item[] output {get;set;}
            [DataMember] public string status {get;set;}
            [DataMember] public string output_text {get;set;}
        }
        static readonly HttpClient client = new HttpClient(new HttpClientHandler {
            AllowAutoRedirect=false, UseCookies=false, UseDefaultCredentials=false,
            AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate
        }) { MaxResponseContentBufferSize=4194304, Timeout=TimeSpan.FromSeconds(25) };

        internal static string TransportHint(HttpRequestException error) {
            // Use only known status codes. Raw exception messages may include private request data.
            WebException network=null;
            for (Exception cause=error; cause!=null; cause=cause.InnerException) {
                var argument=cause as ArgumentException;
                if (argument!=null && String.Equals(argument.ParamName,"sslProtocolType",StringComparison.OrdinalIgnoreCase))
                    return "本机 TLS 协议设置不兼容，请检查助手版本和 .NET Framework 4.8。";
                if (cause is WebException) network=(WebException)cause;
            }
            if(network==null) return "网络请求未完成，请检查网络和代理设置。";
            switch(network.Status) {
                case WebExceptionStatus.NameResolutionFailure: return "无法解析站点域名，请检查地址和 DNS。";
                case WebExceptionStatus.ProxyNameResolutionFailure: return "无法解析代理服务器地址，请检查系统代理。";
                case WebExceptionStatus.TrustFailure: return "HTTPS 证书校验失败，请检查站点证书和系统时间。";
                case WebExceptionStatus.SecureChannelFailure: return "无法建立 HTTPS 安全连接，请检查站点和代理的 TLS 设置。";
                case WebExceptionStatus.ConnectFailure: return "无法连接到站点或代理服务器，请检查地址和代理状态。";
                case WebExceptionStatus.Timeout: return "连接超时，请稍后重试。";
                case WebExceptionStatus.ConnectionClosed:
                case WebExceptionStatus.ReceiveFailure:
                case WebExceptionStatus.SendFailure: return "连接中断，未收到完整响应。请检查网络和代理后重试。";
                default: return "网络请求未完成（"+network.Status+"）。";
            }
        }

        static async Task<byte[]> Send(Relay site, bool test, CancellationToken cancel) {
            Problem.Require(site.Url==Relay.Normalize(site.Url),"请核对站点地址。");
            string key=Relay.ReadKey(site.Key,null,site.Url);
            if(test) Problem.Require(Relay.ValidModel(site.Model),"请先选择模型。");
            try {
                using(var req=new HttpRequestMessage(test?HttpMethod.Post:HttpMethod.Get,site.Url+(test?"/responses":"/models"))) {
                    req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
                    req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                    if(test) {
                        var payload=new System.Collections.Generic.Dictionary<string,object> {
                            {"model",site.Model},{"input","Reply only with OK."},{"max_output_tokens",128},{"store",false},{"stream",false}
                        };
                        if(site.Effort!=null && Reasoning.Options.Contains(site.Effort))
                            payload["reasoning"]=new {effort=site.Effort=="ultra" ? "max" : site.Effort};
                        req.Content=new StringContent(new JavaScriptSerializer().Serialize(payload),Encoding.UTF8,"application/json");
                    }
                    using(var response=await client.SendAsync(req,cancel).ConfigureAwait(false)) {
                        int code=(int)response.StatusCode;
                        string hint=code==401 ? "身份验证失败，请检查该站的密钥" :
                            code==403 ? "站点或网关拒绝了请求，请检查接口权限和访问限制" :
                            code==407 ? "代理需要身份验证，请检查系统代理" : code==429 ? "请求受限或额度不足" :
                            code==404 ? (test ? "未找到模型或 Responses 接口" : "未找到模型列表，可手动填写模型 ID") :
                            code>=300 && code<400 ? "已拒绝重定向，请填写最终 API 地址" : code>=500 ? "服务端错误" : "请求被拒绝，请检查地址和模型";
                        Problem.Require(response.IsSuccessStatusCode,"HTTP "+code+"，"+hint+"。");
                        return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    }
                }
            } catch (OperationCanceledException) { throw new Problem(cancel.IsCancellationRequested ? "已取消。" : "请求超时，请检查网络后重试。"); }
              catch (Problem) { throw; }
              catch (HttpRequestException e) { throw new Problem(TransportHint(e)); }
              catch (Exception) { throw new Problem("接口返回的内容格式不兼容。"); }
        }
        public static async Task<ModelHint[]> Models(Relay site,CancellationToken cancel) {
            var bytes=await Send(site,false,cancel).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            return Discovery.Parse(bytes,site.Key);
        }
        public static async Task<string[]> Discover(Relay site,CancellationToken cancel) {
            return (await Models(site,cancel).ConfigureAwait(false)).Select(m=>m.Id).ToArray();
        }
        public static async Task<string> Test(Relay site,CancellationToken cancel) {
            var clock=Stopwatch.StartNew();
            var bytes=await Send(site,true,cancel).ConfigureAwait(false);
            Reply result;
            try {
                using(var stream=new MemoryStream(bytes)) result=(Reply)new DataContractJsonSerializer(typeof(Reply)).ReadObject(stream);
            } catch(Exception) { throw new Problem("模型回复格式不兼容，请确认站点支持 Responses 接口。"); }
            Problem.Require(result!=null,"接口返回了空内容。");
            bool text=!String.IsNullOrWhiteSpace(result.output_text) || (result.output!=null && result.output.Any(x=>x!=null &&
                x.type=="message" && x.content!=null && x.content.Any(c=>c!=null && c.type=="output_text" && !String.IsNullOrWhiteSpace(c.text))));
            Problem.Require(text && (result.status==null || result.status=="completed"),"已连接，但未收到完整的 Responses 文本。请检查模型或接口兼容性。");
            return "模型已回复  ·  "+clock.ElapsedMilliseconds+" ms";
        }
    }
}
