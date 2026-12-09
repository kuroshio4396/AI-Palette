using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Palette {
    internal static partial class Verify {
        const string TestKey="palette-test-credential";
        internal sealed class ChatFixture : HttpMessageHandler {
            internal string RequestBody,Path,Auth,Reply,GoogleKey,Query,ModelResponse;
            internal HttpStatusCode Code=HttpStatusCode.OK;
            internal TaskCompletionSource<bool> Gate;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
                Query=request.RequestUri.Query;
                GoogleKey=request.Headers.Contains("x-goog-api-key")?request.Headers.GetValues("x-goog-api-key").Single():"";
                Path=request.RequestUri.AbsolutePath;Auth=request.Headers.Authorization==null?"":request.Headers.Authorization.ToString();
                if(request.Content!=null)RequestBody=await request.Content.ReadAsStringAsync();
                var gate=Gate;
                if(gate!=null)await gate.Task.ConfigureAwait(false);
                string body=request.Method==HttpMethod.Get?(ModelResponse??"{\"data\":[{\"id\":\"fixture-chat\"}]}"):
                    new JavaScriptSerializer().Serialize(new{choices=new[]{new{message=new{content=Reply}}}});
                return new HttpResponseMessage(Code){Content=new StringContent(body,Encoding.UTF8,"application/json")};
            }
        }
        static void Until(Func<bool> condition) {
            var timer=Stopwatch.StartNew();
            while(!condition()){if(timer.ElapsedMilliseconds>8000)throw new Exception("AI UI timed out");Pump();Thread.Sleep(5);}
        }
        static void CheckAssistant(Shell shell,ChatFixture fake,string file) {
            Check(AppDomain.CurrentDomain.SetupInformation.TargetFrameworkName==".NETFramework,Version=v4.8","system TLS uses modern framework defaults");
            var root=shell.Full.Root;
            var toggle=(Button)root.FindName("AiToggle");Click(toggle);
            var input=(TextBox)root.FindName("AiPrompt");
            var send=(Button)root.FindName("AiSubmit");
            Check(input.IsVisible && !shell.Full.Query.IsVisible,"AI input replaces local input");
            Exception dialogFailure=null;
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(delegate{
                var dialog=Application.Current.Windows.OfType<Window>().Single(x=>x.Title.Contains("API 设置"));
                try{
                    var vendors=(ComboBox)dialog.FindName("ProviderChoice");
                    Check(vendors.Items.Count==7,"six providers and custom");
                    foreach(var vendor in Provider.All.Take(6)){
                        vendors.SelectedItem=vendor;
                        var url=(TextBox)dialog.FindName("BaseUrl");
                        Check(url.IsReadOnly && url.Text==vendor.BaseUrl,"provider endpoint "+vendor.Name);
                    }
                    var test=(Button)dialog.FindName("TestConnection");
                    var feedback=(TextBlock)dialog.FindName("Feedback");
                    var model=(ComboBox)dialog.FindName("Model");
                    var secret=(PasswordBox)dialog.FindName("Secret");
                    vendors.SelectedItem=Provider.All.Single(v=>v.Name=="Google Gemini");
                    secret.Password=TestKey;
                    fake.ModelResponse="{\"models\":[{\"name\":\"models/text-fixture\",\"supportedGenerationMethods\":[\"generateContent\"]},{\"name\":\"models/embedding-fixture\",\"supportedGenerationMethods\":[\"embedContent\"]}]}";
                    Click(test);Until(()=>feedback.Text.Contains("返回 1 个模型"));
                    Check(fake.Path=="/v1beta/models" && fake.GoogleKey==TestKey && fake.Auth=="","Gemini native model discovery");
                    fake.ModelResponse=null;
                    vendors.SelectedIndex=6;
                    secret.Password="Bearer "+TestKey;
                    ((TextBox)dialog.FindName("BaseUrl")).Text="http://localhost:9997/v1/models";
                    Check(secret.Password.Length>0,"key entered before first endpoint");
                    Click(test);Until(()=>feedback.Text.Contains("模型列表可访问"));
                    Check(fake.Path=="/v1/models" && fake.Auth=="Bearer "+TestKey,"full models URL and pasted Bearer key");
                    model.Text="probe-model";
                    fake.Reply="OK";Click(test);Until(()=>feedback.Text.Contains("所选模型已响应"));
                    Check(fake.Path=="/v1/chat/completions" && fake.RequestBody.Contains("probe-model") && !fake.RequestBody.Contains("cn-002"),"chat-only probe without catalog");
                    fake.Reply="";Click(test);Until(()=>feedback.Text.Contains("没有返回文本"));
                    fake.Code=HttpStatusCode.Unauthorized;Click(test);Until(()=>feedback.Text.Contains("401"));
                    Check(!feedback.Text.Contains(TestKey),"test error is redacted");
                    fake.Code=HttpStatusCode.OK;fake.Reply="OK";fake.Gate=new TaskCompletionSource<bool>();
                    Click(test);Check(!test.IsEnabled,"probe pending");
                    model.Text="changed-model";Pump();
                    fake.Gate.SetResult(true);fake.Gate=null;Pump();
                    Check(test.IsEnabled && !feedback.Text.Contains("已响应"),"stale probe on model edit");
                    
                    ((TextBox)dialog.FindName("BaseUrl")).Text="http://localhost:9999/v1";
                    var key=(PasswordBox)dialog.FindName("Secret");key.Password=TestKey;
                    ((TextBox)dialog.FindName("BaseUrl")).Text="http://localhost:9998/v1";
                    Check(key.Password=="","custom credential scoped to origin");key.Password=TestKey;
                    Click((Button)dialog.FindName("Fetch"));
                    var models=(ComboBox)dialog.FindName("Model");Until(()=>models.Items.Count==1);
                    Check(fake.Path=="/v1/models" && fake.Auth=="Bearer "+TestKey,"model discovery");
                    models.IsDropDownOpen=false;models.Text="fixture-chat";Click((Button)dialog.FindName("Save"));
                }catch(Exception e){dialogFailure=e;dialog.Close();}
            }));
            Click((Button)root.FindName("AiConfig"));if(dialogFailure!=null)throw dialogFailure;
            var saved=AiSettings.Load(file);
            Check(saved.Get(Provider.All.Last()).Key==TestKey && saved.Active=="自定义","encrypted settings roundtrip");
            Check(!Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains(TestKey),"no plaintext key on disk");

            shell.State.SetFilter("黄");input.Text="适合书页的柔和暖黄色";
            fake.Reply="{\"matches\":[{\"id\":\"jp-001\"},{\"id\":\"cn-002\",\"reason\":\"杏仁色偏暖，适合纸面。\"},{\"id\":\"cn-002\"},{\"id\":\"cn-001\"},{\"id\":\"fake\"}]}";
            Click(send);Until(()=>shell.State.AiHits!=null);
            var hit=(Hit)shell.Full.Results.Items[0];
            Check(shell.Full.Results.Items.Count==1 && hit.Color.id=="cn-002" && hit.Why.Contains("纸面"),"filtered scoped deduplicated recommendations");
            Check(fake.RequestBody.Contains(input.Text) && fake.RequestBody.Contains("fixture-chat") && fake.RequestBody.Contains("cn-002|") && !fake.RequestBody.Contains("jp-001|") && !fake.RequestBody.Contains("cn-001|") && !fake.RequestBody.Contains(TestKey),"prompt and filtered catalog in body");
            Check(fake.Path=="/v1/chat/completions" && shell.State.Selected==null,"no implicit pick");
            shell.Full.Results.SelectedIndex=0;Enter(shell.Full.Results,shell.Main);
            Check(shell.State.Selected==hit.Color && shell.OrbColor.Fill==hit.Color.Brush,"AI result can be selected");
            fake.Code=HttpStatusCode.Unauthorized;Click(send);
            var note=(TextBlock)root.FindName("AiNote");Until(()=>note.Text.Contains("401"));
            Check(!note.Text.Contains(TestKey) && !input.IsReadOnly,"HTTP error recovers");
            fake.Code=HttpStatusCode.OK;
            fake.Reply="{}";Click(send);Until(()=>note.Text.Contains("候选列表"));
            fake.Reply="{\"matches\":[]}";Click(send);Until(()=>shell.State.AiHits!=null);
            Check(shell.State.AiHits.Count==0 && ((TextBlock)root.FindName("Empty")).IsVisible,"empty recommendation state");

            fake.Reply="{\"matches\":[{\"id\":\"cn-002\"}]}";fake.Gate=new TaskCompletionSource<bool>();
            Click(send);Check(input.IsReadOnly,"request pending");
            Click((Button)root.FindName("Japanese"));fake.Gate.SetResult(true);fake.Gate=null;Pump();
            Check(shell.State.Module==1 && shell.State.AiHits==null && !input.IsReadOnly,"stale response discarded");
            fake.Gate=new TaskCompletionSource<bool>();Click(send);Click(send);fake.Gate.SetResult(true);fake.Gate=null;Pump();
            Check(note.Text.Contains("取消") && shell.State.AiHits==null,"explicit cancellation");
            Click(toggle);shell.State.SetModule(0);shell.State.Reset();
            Check(shell.Full.Query.IsVisible,"normal search restored");
        }
        static void CheckLoopbackChat(Collection cn) {
            var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
            try{
                var port=((IPEndPoint)listener.LocalEndpoint).Port;
                var server=Task.Run(delegate{
                    using(var socket=listener.AcceptTcpClient())
                    using(var stream=socket.GetStream()){
                        socket.ReceiveTimeout=5000;
                        var header=new StringBuilder();
                        while(header.Length<16384){
                            int c=stream.ReadByte();if(c<0)throw new EndOfStreamException();header.Append((char)c);
                            if(header.Length>=4 && header.ToString(header.Length-4,4)=="\r\n\r\n")break;
                        }
                        string headers=header.ToString();
                        if(headers.IndexOf("100-continue",StringComparison.OrdinalIgnoreCase)>=0){
                            var ack=Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");stream.Write(ack,0,ack.Length);
                        }
                        int count=int.Parse(headers.Split(new[]{"\r\n"},StringSplitOptions.RemoveEmptyEntries).First(h=>h.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase)).Split(':')[1]);
                        byte[] buf=new byte[count];int pos=0;
                        while(pos<count){int n=stream.Read(buf,pos,count-pos);if(n==0)throw new EndOfStreamException();pos+=n;}
                        var response=Encoding.UTF8.GetBytes("{\"choices\":[{\"message\":{\"content\":\"{\\\"matches\\\":[{\\\"id\\\":\\\"cn-002\\\"}]}\"}}]}");
                        var result=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: "+response.Length+"\r\nConnection: close\r\n\r\n");
                        stream.Write(result,0,result.Length);stream.Write(response,0,response.Length);
                        return headers.StartsWith("POST /v1/chat/completions ") && Encoding.UTF8.GetString(buf).Contains("米黄");
                    }
                });
                using(var api=new AiColorService())
                using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8))){
                    var profile=new AiProfile{BaseUrl="http://127.0.0.1:"+port+"/v1/chat/completions",Model="local-test"};
                    var hits=api.Recommend(profile,"米黄",cn.title,cn.colors.ToArray(),timeout.Token).GetAwaiter().GetResult();
                    Check(hits.Single().Color.id=="cn-002" && server.GetAwaiter().GetResult(),"real loopback chat HTTP roundtrip");
                }
            }finally{listener.Stop();}
        }
    }
}
