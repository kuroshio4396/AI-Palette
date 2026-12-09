using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Palette {
    internal sealed class ApiDialog {
        readonly Window window=(Window)UI.Load("ApiSettings.xaml");
        readonly ComboBox providers,models;
        readonly TextBox address;
        readonly PasswordBox secret;
        readonly TextBlock feedback;
        readonly Button fetch,test;
        readonly AiSettings settings;
        readonly string path;
        readonly AiColorService service;
        CancellationTokenSource pending;
        bool filling,testing;
        bool displayedTest,finished,confirmForget;
        readonly Dictionary<string,AiProfile> drafts;
        Provider editing;
        readonly Button forget;
        string keyOrigin;

        internal ApiDialog(Window owner,AiSettings settings,string path,AiColorService service) {
            this.settings=settings;this.path=path;this.service=service;window.Owner=owner;
            providers=Find<ComboBox>("ProviderChoice");models=Find<ComboBox>("Model");address=Find<TextBox>("BaseUrl");
            secret=Find<PasswordBox>("Secret");feedback=Find<TextBlock>("Feedback");fetch=Find<Button>("Fetch");test=Find<Button>("TestConnection");
            drafts=new Dictionary<string,AiProfile>(settings.Profiles);
            forget=Find<Button>("Forget");
            forget.Click+=delegate{Forget();};
            providers.ItemsSource=Provider.All;
            providers.SelectionChanged+=delegate{SwitchProvider();};
            address.TextChanged+=delegate{
                if(filling)return;
                var origin=Origin(address.Text);
                if(!string.IsNullOrEmpty(keyOrigin) && origin.Length>0 && origin!=keyOrigin && secret.Password.Length>0)secret.Clear();
                InvalidateModels();
            };
            secret.PasswordChanged+=delegate{keyOrigin=Origin(address.Text);if(!filling)InvalidateModels();};
            fetch.Click+=async delegate{await RunCheck(false);};
            test.Click+=async delegate{await RunCheck(true);};
            models.AddHandler(TextBoxBase.TextChangedEvent,new TextChangedEventHandler(delegate{ModelEdited();}));
            models.SelectionChanged+=delegate{ModelEdited();};
            Find<Button>("Save").Click+=delegate{Save();};
            // 圆角窗口没有系统标题栏：抬头可拖动，右侧「关闭」等同于取消。
            Find<Button>("Close").Click+=delegate{window.Close();};
            Find<Button>("Cancel").Click+=delegate{finished=true;window.DialogResult=false;};
            window.PreviewKeyDown+=delegate(object s,KeyEventArgs e){
                if(e.Key==Key.Escape && !models.IsDropDownOpen && !providers.IsDropDownOpen){
                    finished=true;e.Handled=true;window.DialogResult=false;
                }
            };
            window.Closing+=delegate(object s,System.ComponentModel.CancelEventArgs e){
                if(!finished && !Remember(false))e.Cancel=true;
            };
            Find<FrameworkElement>("DialogHead").MouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e){if(e.ButtonState==MouseButtonState.Pressed)window.DragMove();};
            window.Closed+=delegate{if(pending!=null)pending.Cancel();};
            providers.SelectedItem=Provider.All.FirstOrDefault(p=>p.Name==settings.Active)??Provider.All[0];
        }
        T Find<T>(string name) where T:FrameworkElement{return (T)window.FindName(name);}
        static string Origin(string text){Uri u;return Uri.TryCreate(text,UriKind.Absolute,out u)?u.GetLeftPart(UriPartial.Authority):"";}
        const string TestHint="仅填密钥可测试模型列表，填写模型 ID 后会发送一次简短聊天请求。";

        async Task RunCheck(bool chatTest) {
            if(pending!=null)return;
            var request=new CancellationTokenSource();
            var watch=Stopwatch.StartNew();
            pending=request;testing=chatTest;displayedTest=false;
            fetch.IsEnabled=false;test.IsEnabled=false;
            var profile=Read();
            bool chat=chatTest && !string.IsNullOrWhiteSpace(profile.Model);
            string action=chat?"聊天接口":"模型列表";
            try{
                keyOrigin=Origin(address.Text);
                feedback.Text="正在测试"+action+"…";
                if(chatTest){
                    var result=await service.TestConnection(profile,request.Token);
                    if(!request.IsCancellationRequested){
                        feedback.Text=result+"（"+watch.ElapsedMilliseconds+" ms）";
                        displayedTest=true;
                    }
                }else{
                    var ids=await service.Models(profile,request.Token);
                    if(request.IsCancellationRequested)return;
                    var previous=models.Text;models.ItemsSource=ids;models.Text=previous;
                    feedback.Text=ids.Length==0?"服务返回空列表，可手动输入模型 ID。":"已获取 "+ids.Length+" 个模型，请选择支持聊天的模型。";
                    if(ids.Length>0)models.IsDropDownOpen=true;
                }
            }catch(Exception ex){
                if(!request.IsCancellationRequested){
                    feedback.Text=action+"测试失败。"+AiColorService.Error(ex);
                    displayedTest=true;
                }
            }finally{
                if(pending==request){pending=null;testing=false;fetch.IsEnabled=true;test.IsEnabled=true;}
                request.Dispose();
            }
        }

        void ClearCheck() {
            if(pending!=null){pending.Cancel();pending=null;testing=false;fetch.IsEnabled=true;test.IsEnabled=true;}
            displayedTest=false;
            feedback.Text=TestHint;
        }
        void ModelEdited(){
            if(!filling && (testing || displayedTest))ClearCheck();
        }
        void InvalidateModels(){
            ClearCheck();
            var typed=models.Text;models.ItemsSource=null;models.Text=typed;
        }
        void SwitchProvider() {
            var p=providers.SelectedItem as Provider;if(p==null)return;
            Capture();
            editing=p;
            DisarmForget();
            InvalidateModels();filling=true;
            AiProfile saved;
            if(!drafts.TryGetValue(p.Name,out saved))saved=new AiProfile{BaseUrl=p.BaseUrl};
            try{address.IsReadOnly=p.BaseUrl.Length>0;
                address.Text=address.IsReadOnly?p.BaseUrl:saved.BaseUrl;secret.Password=saved.Key??"";keyOrigin=Origin(address.Text);
                models.Text=saved.Model??"";feedback.Text=TestHint;
            }finally{filling=false;}
        }
        AiProfile Read(){return new AiProfile{BaseUrl=address.Text.Trim(),Model=models.Text.Trim(),Key=secret.Password.Trim()};}
        void Capture(){
            if(editing==null)return;
            var profile=Read();
            if(profile.Key.Length==0 && profile.Model.Length==0 && (profile.BaseUrl==editing.BaseUrl || profile.BaseUrl.Length==0))
                drafts.Remove(editing.Name);
            else drafts[editing.Name]=profile;
        }
        bool Remember(bool requireReady){
            try{
                if(requireReady)Read().Validate(true);
                Capture();
                if(drafts.Count>0 || settings.Profiles.Count>0)
                    settings.Remember(path,editing.Name,drafts);
                return true;
            }catch(InvalidOperationException ex){feedback.Text=ex.Message;}
             catch(Exception){feedback.Text="无法保存本机记忆，请检查本地应用数据目录。";}
            return false;
        }
        void Save(){
            if(!Remember(true))return;
            finished=true;window.DialogResult=true;
        }
        void DisarmForget(){confirmForget=false;forget.Content="清除本机记忆";}
        void Forget(){
            if(!confirmForget){
                ClearCheck();confirmForget=true;forget.Content="确认清除全部";
                feedback.Text="再次点击将清除本机全部服务的 API Key、地址和模型设置。";
                return;
            }
            try{
                ClearCheck();settings.Forget(path);drafts.Clear();editing=null;
                if(providers.SelectedIndex!=0)providers.SelectedIndex=0;else SwitchProvider();
                DisarmForget();feedback.Text="本机全部 API 记忆已清除。";
            }catch(Exception){DisarmForget();feedback.Text="清除未完成，请检查本地应用数据目录后重试。";}
        }
        internal bool Show(){return window.ShowDialog()==true;}
    }
}
