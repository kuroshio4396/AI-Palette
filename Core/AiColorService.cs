using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Palette {
    internal sealed class AiColorService : IDisposable {
        readonly HttpClient client;
        internal AiColorService() : this(new HttpClientHandler{AllowAutoRedirect=false,AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate}) {}
        internal AiColorService(HttpMessageHandler handler) {
            client=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(120),MaxResponseContentBufferSize=4*1024*1024};
        }
        static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=4*1024*1024};}
        public sealed class ModelsEnvelope {public ModelEntry[] data{get;set;}}
        public sealed class ModelEntry {public string id{get;set;}}
        public sealed class ChatEnvelope {public Choice[] choices{get;set;}}
        public sealed class Choice {public Answer message{get;set;}}
        public sealed class Answer {public string content{get;set;}}
        public sealed class Output {public Pick[] matches{get;set;}}
        public sealed class Pick {public string id{get;set;} public string reason{get;set;}}
        static T Decode<T>(string text) where T:class {
            try{return Json().Deserialize<T>(text);}
            catch(ArgumentException){throw new InvalidDataException("服务返回的 JSON 格式有误。");}
            catch(InvalidOperationException){throw new InvalidDataException("服务返回了无法读取的数据结构。");}
        }

        async Task<string> Request(AiProfile profile,Uri endpoint,object payload,CancellationToken token,bool googleModelList=false) {
            using(var req=new HttpRequestMessage(payload==null?HttpMethod.Get:HttpMethod.Post,endpoint)){
                var key=profile.Credential();
                if(key.Length>0){
                    if(googleModelList)req.Headers.Add("x-goog-api-key",key);
                    else req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
                }
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                if(payload!=null)req.Content=new StringContent(Json().Serialize(payload),Encoding.UTF8,"application/json");
                using(var response=await client.SendAsync(req,token).ConfigureAwait(false)){
                    if(!response.IsSuccessStatusCode){
                        var errorBody=await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        throw new InvalidOperationException(HttpError((int)response.StatusCode,errorBody,payload!=null));
                    }
                    return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
            }
        }

        static string HttpError(int code,string body,bool chat) {
            string detail;
            switch(code){
                case 400: case 422:
                    detail=body.IndexOf("API_KEY_INVALID",StringComparison.OrdinalIgnoreCase)>=0?"服务端拒绝了 API Key，请检查所属服务和密钥。":"服务端拒绝请求，请检查模型 ID 和接口格式。";break;
                case 401: detail="密钥鉴权失败，请检查 API Key 和服务地址。";break;
                case 402: detail="账号余额不足，请检查计费账户。";break;
                case 403: detail="访问被拒绝，请检查密钥权限、服务区域和模型授权。";break;
                case 404: case 405:
                    detail=chat?"请检查聊天接口地址和当前模型 ID。":"该地址未提供模型列表，可手动填写模型 ID 后测试聊天。";break;
                case 407: detail="代理要求身份验证，请检查 Windows 代理设置。";break;
                case 429: detail="已触发限流或额度不足，请检查服务额度后重试。";break;
                default: detail="请检查服务端状态与接口地址后重试。";break;
            }
            return "服务返回 HTTP "+code+"，"+detail;
        }

        public sealed class GoogleModelsPage {public GoogleModel[] models{get;set;} public string nextPageToken{get;set;}}
        public sealed class GoogleModel {public string name{get;set;} public string[] supportedGenerationMethods{get;set;}}
        async Task<string[]> GoogleModels(AiProfile profile,Uri endpoint,CancellationToken token) {
            var ids=new List<string>();
            var pages=new HashSet<string>();
            string page=null;
            do {
                string query="models?pageSize=1000"+(page==null?"":"&pageToken="+Uri.EscapeDataString(page));
                var uri=new Uri(endpoint,"../"+query);
                var response=Decode<GoogleModelsPage>(await Request(profile,uri,null,token,true).ConfigureAwait(false));
                if(response==null || response.models==null)throw new InvalidDataException("Gemini 未返回模型列表，可手动输入模型 ID。");
                foreach(var m in response.models)
                    if(m!=null && !string.IsNullOrEmpty(m.name) && m.name.StartsWith("models/",StringComparison.Ordinal) &&
                       m.supportedGenerationMethods!=null && m.supportedGenerationMethods.Contains("generateContent"))
                        ids.Add(m.name.Substring(7));
                page=response.nextPageToken;
                if(!string.IsNullOrEmpty(page) && !pages.Add(page))throw new InvalidDataException("Gemini 模型列表分页异常，请重试。");
            }while(!string.IsNullOrEmpty(page));
            return ids.Distinct().OrderBy(id=>id,StringComparer.OrdinalIgnoreCase).ToArray();
        }

        internal async Task<string[]> Models(AiProfile profile,CancellationToken token) {
            profile.Validate(false);
            var uri=profile.Endpoint("models");
            if(uri.AbsoluteUri=="https://generativelanguage.googleapis.com/v1beta/openai/models")
                return await GoogleModels(profile,uri,token).ConfigureAwait(false);
            var response=Decode<ModelsEnvelope>(await Request(profile,uri,null,token).ConfigureAwait(false));
            if(response==null || response.data==null)throw new InvalidDataException("此地址未返回模型列表，可以手动输入模型 ID。");
            return response.data.Where(x=>x!=null && !string.IsNullOrWhiteSpace(x.id)).Select(x=>x.id).Distinct().OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToArray();
        }

        async Task<string> Chat(AiProfile profile,object payload,CancellationToken token) {
            var response=Decode<ChatEnvelope>(await Request(profile,profile.Endpoint("chat/completions"),payload,token).ConfigureAwait(false));
            var first=response==null||response.choices==null?null:response.choices.FirstOrDefault();
            var content=first==null||first.message==null?null:first.message.content;
            if(string.IsNullOrWhiteSpace(content))throw new InvalidDataException("模型没有返回文本，请确认支持 Chat Completions。");
            return content.Trim();
        }

        internal async Task<string> TestConnection(AiProfile profile,CancellationToken token) {
            if(string.IsNullOrWhiteSpace(profile.Model)){
                var models=await Models(profile,token).ConfigureAwait(false);
                return "模型列表可访问，返回 "+models.Length+" 个模型。填写模型 ID 后可验证聊天调用。";
            }
            profile.Validate(true);
            var payload=new {model=profile.Model.Trim(),messages=new[]{new {role="user",content="Reply with OK."}}};
            await Chat(profile,payload,token).ConfigureAwait(false);
            return "测试成功，所选模型已响应聊天请求。";
        }

        internal async Task<List<Hit>> Recommend(AiProfile profile,string prompt,string module,Swatch[] candidates,CancellationToken token) {
            profile.Validate(true);
            if(string.IsNullOrWhiteSpace(prompt))throw new InvalidOperationException("请先描述想找的颜色。");
            var rows=new StringBuilder("色库 ").AppendLine(module).AppendLine("ID | 原名 | 读音 | HEX | 色系");
            foreach(var c in candidates)rows.Append(c.id).Append('|').Append(c.name).Append('|').Append(c.Latin).Append('|').Append(c.hex).Append('|').AppendLine(c.Family);
            const string instruction="你是配色检索助手。解析用户描述的用途、意象、亮暗、冷暖、饱和度和排除条件，按符合程度从附表选择真实颜色。用户给定配色角色时兼顾各个角色。默认推荐4到8种，遵从用户指定数量，最多24种。完全没有合适颜色时返回空数组。仅输出一个 JSON 对象，格式为 {\"matches\":[{\"id\":\"附表中的ID\",\"reason\":\"说明符合需求之处的简短中文理由\"}]}。";
            var payload=new { model=profile.Model.Trim(),messages=new[]{new {role="system",content=instruction+"\n"+rows},new {role="user",content=prompt.Trim()}}};
            var content=await Chat(profile,payload,token).ConfigureAwait(false);
            var fence=Regex.Match(content,@"^\x60{3}(?:json)?\s*([\s\S]*?)\s*\x60{3}$",RegexOptions.IgnoreCase);
            var result=Decode<Output>(fence.Success?fence.Groups[1].Value:content);
            if(result==null||result.matches==null)throw new InvalidDataException("模型未按约定返回候选列表，可重试或更换模型。");
            var allowed=candidates.ToDictionary(c=>c.id,StringComparer.OrdinalIgnoreCase);
            var hits=new List<Hit>();
            foreach(var pick in result.matches){
                Swatch color;
                if(pick==null || string.IsNullOrWhiteSpace(pick.id) || !allowed.TryGetValue(pick.id.Trim(),out color))continue;
                allowed.Remove(color.id);
                var reason=Regex.Replace(pick.reason??"",@"\s+"," ").Trim();
                if(reason.Length>150)reason=reason.Substring(0,150);
                hits.Add(new Hit{Color=color,Why=reason.Length==0?"AI 推荐":reason});
                if(hits.Count==24)break;
            }
            if(hits.Count==0 && result.matches.Length>0)throw new InvalidDataException("模型返回的色号均不在当前候选库中，请重试。");
            return hits;
        }

        internal static string Error(Exception ex) {
            if(ex is OperationCanceledException)return "请求超时，可重试或切换模型。";
            if(ex is HttpRequestException){
                for(var cause=ex.InnerException;cause!=null;cause=cause.InnerException){
                    var web=cause as WebException;
                    if(web!=null){
                        switch(web.Status){
                            case WebExceptionStatus.NameResolutionFailure: return "DNS 无法解析服务地址，请检查主机名和网络。";
                            case WebExceptionStatus.ProxyNameResolutionFailure: return "无法解析代理地址，请检查 Windows 代理设置。";
                            case WebExceptionStatus.ConnectFailure: return "无法建立连接，请检查服务地址、端口和代理。";
                            case WebExceptionStatus.Timeout: return "连接超时，请检查网络或稍后重试。";
                            case WebExceptionStatus.TrustFailure: return "TLS 证书验证失败，请检查系统时间和证书信任。";
                            case WebExceptionStatus.SecureChannelFailure: return "TLS 握手失败，请检查系统 TLS 和代理设置。";
                        }
                    }
                    if(cause is System.Security.Authentication.AuthenticationException)return "TLS 握手或证书验证失败。";
                }
                return "连接中断，请检查网络、代理和服务地址。";
            }
            if(ex is InvalidDataException || ex is InvalidOperationException)return ex.Message;
            return "操作未完成，请检查 API 设置后重试。";
        }
        public void Dispose(){client.Dispose();}
    }
}
