using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Palette {
    internal static partial class Verify {
        static void EditDialog(Shell shell, Action<Window> edit) {
            Exception failure=null;
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(delegate {
                var dialog=Application.Current.Windows.OfType<Window>().Single(w=>w.Title.Contains("API 设置"));
                try { edit(dialog); }
                catch(Exception ex){failure=ex;Click((Button)dialog.FindName("Cancel"));}
            }));
            Click((Button)shell.Full.Root.FindName("AiConfig"));
            if(failure!=null)throw failure;
        }

        static void CheckProfileMemory(Shell shell,string path,string output) {
            var root=shell.Full.Root;
            Click((Button)root.FindName("AiToggle"));
            EditDialog(shell,delegate(Window d) {
                var providers=(ComboBox)d.FindName("ProviderChoice");
                var model=(ComboBox)d.FindName("Model");
                var key=(PasswordBox)d.FindName("Secret");
                Check(providers.SelectedItem==Provider.All.Last() && key.Password==TestKey,"previously saved connection opens");
                providers.SelectedIndex=0;
                key.Password="fixture-second-key";model.Text="fixture-second-model";
                providers.SelectedIndex=6;
                Check(model.Text=="fixture-chat" && key.Password==TestKey,"restore unsaved per-provider inputs");
                model.Text="remembered-model";
                Click((Button)d.FindName("Close"));
            });
            var before=AiSettings.Load(path);
            Check(before.Get(Provider.All[0]).Model=="fixture-second-model" && before.Get(Provider.All[0]).Key=="fixture-second-key","remember other service on close");
            var args="--resume-fixture \""+path+"\"";
            using(var child=Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,args){UseShellExecute=false,CreateNoWindow=true})){
                Check(child.WaitForExit(15000) && child.ExitCode==0,"restart uses last connection for a real UI submission");
            }
            EditDialog(shell,delegate(Window d) {
                var key=(PasswordBox)d.FindName("Secret");key.Password="discard-this-edit";
                Click((Button)d.FindName("Cancel"));
            });
            Check(AiSettings.Load(path).Get(Provider.All.Last()).Key==TestKey,"cancel discards edits");
            EditDialog(shell,delegate(Window d) {
                var forget=(Button)d.FindName("Forget");
                Click(forget);Check(File.Exists(path),"first clear click keeps memory");
                Click(forget);Check(!File.Exists(path) && ((PasswordBox)d.FindName("Secret")).Password.Length==0,"clear all stored profiles and fields");
                Check(((ComboBox)d.FindName("Model")).Text.Length==0 && ((ComboBox)d.FindName("ProviderChoice")).SelectedIndex==0,"clear model and previous provider");
                Pump();Snapshot((FrameworkElement)d.Content,Path.Combine(output,"api-settings-clean.png"));
                Click((Button)d.FindName("Close"));
            });
            Check(!File.Exists(path) && AiSettings.Load(path).Profiles.Count==0,"closing after forget does not recreate memory");
            try{before.Remember(path,before.Active,before.Profiles);throw new Exception("stale editor restored forgotten credentials");}
            catch(InvalidOperationException){Check(!File.Exists(path),"stale editor cannot restore cleared memory");}
            Click((Button)root.FindName("AiToggle"));
        }

        static int ResumeFixture(string path) {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var api=new ChatFixture{Reply="{\"matches\":[{\"id\":\"cn-002\"}]}"};
            using(var shell=new Shell(Catalog.Load(),false,new AiColorService(api),path)) {
                var root=shell.Full.Root;
                Click((Button)root.FindName("AiToggle"));
                Check(((TextBlock)root.FindName("AiNote")).Text.Contains("remembered-model"),"active model reloaded");
                ((TextBox)root.FindName("AiPrompt")).Text="暖黄色";
                Click((Button)root.FindName("AiSubmit"));Until(()=>shell.State.AiHits!=null);
                Check(api.Auth=="Bearer "+TestKey && api.RequestBody.Contains("remembered-model"),"restarted request uses remembered key and model");
                shell.Quit();Pump();
            }
            return 0;
        }
    }
}
