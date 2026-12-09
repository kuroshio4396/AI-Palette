using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Palette {
    internal sealed class AiFinder : IDisposable {
        readonly Window owner;
        readonly PaletteState state;
        readonly AiColorService service;
        readonly string path;
        readonly Button toggle,submit;
        readonly TextBox prompt;
        readonly TextBlock note;
        readonly FrameworkElement panel,localSearch;
        AiSettings settings;
        CancellationTokenSource active;
        int requestVersion;
        bool open;
        internal AiFinder(Window owner,Browser browser,PaletteState state,AiColorService service,string path) {
            this.owner=owner;this.state=state;this.service=service;this.path=path;
            var root=browser.Root;
            toggle=(Button)root.FindName("AiToggle");submit=(Button)root.FindName("AiSubmit");
            prompt=(TextBox)root.FindName("AiPrompt");note=(TextBlock)root.FindName("AiNote");
            panel=(FrameworkElement)root.FindName("AiPanel");localSearch=(FrameworkElement)root.FindName("LocalSearch");
            toggle.Visibility=Visibility.Visible;
            toggle.Click+=delegate{SetOpen(!open);};
            ((Button)root.FindName("AiConfig")).Click+=delegate{Configure();};
            submit.Click+=async delegate{if(active!=null){Cancel();note.Text="已取消。";}else await Submit();};
            prompt.PreviewKeyDown+=async delegate(object s,KeyEventArgs e){if(e.Key==Key.Enter && active==null){e.Handled=true;await Submit();}};
            state.Changed+=ContextChanged;
        }
        void SetOpen(bool value) {
            open=value;Cancel();
            if(!value && state.AiHits!=null)state.ClearRecommendations();
            if(value && state.Query.Length>0)state.SetQuery("");
            panel.Visibility=value?Visibility.Visible:Visibility.Collapsed;localSearch.Visibility=value?Visibility.Collapsed:Visibility.Visible;
            toggle.Content=value?"普通搜索":"AI 找色";
            if(value){
                try{settings=AiSettings.Load(path);ShowAccount();}
                catch(Exception){settings=new AiSettings();note.Text="无法读取本机 API 设置，可重新配置。";}
                prompt.Focus();
            }
        }
        void ShowAccount(){
            AiProfile p;
            note.Text=settings.Ready(out p)?settings.Active+" · "+p.Model:
                (p==null?"首次使用请设置 API 服务和聊天模型。":settings.Active+" · 请补全上次输入的配置。");
        }
        bool Configure(){
            Cancel();
            try{settings=AiSettings.Load(path);}catch(Exception){settings=new AiSettings();}
            bool saved=new ApiDialog(owner,settings,path,service).Show();
            ShowAccount();return saved;
        }
        void ContextChanged(){
            if(active!=null && state.SearchVersion!=requestVersion){Cancel();if(settings!=null)ShowAccount();}
            if(open && state.Query.Length>0)SetOpen(false);
        }
        void Cancel(){
            if(active!=null){var request=active;active=null;request.Cancel();}
            submit.Content="找色";prompt.IsReadOnly=false;
        }
        internal async Task Submit(){
            if(!open || active!=null)return;
            string text=prompt.Text.Trim();
            if(text.Length==0){note.Text="请先描述想找的颜色。";prompt.Focus();return;}
            try{settings=AiSettings.Load(path);}catch(Exception){settings=new AiSettings();}
            AiProfile profile;
            if(!settings.Ready(out profile)){
                if(!Configure())return;
                profile=settings.Profiles[settings.Active];
            }
            var scope=state.Current;
            var candidates=scope.colors.Where(c=>state.Family==null || c.Family==state.Family).ToArray();
            state.ClearRecommendations();
            requestVersion=state.SearchVersion;
            var request=new CancellationTokenSource();active=request;
            submit.Content="取消";prompt.IsReadOnly=true;note.Text="正在从"+scope.title+"的 "+candidates.Length+" 张色卡中找色…";
            try{
                var hits=await service.Recommend(profile,text,scope.title,candidates,request.Token);
                if(request.IsCancellationRequested || active!=request)return;
                state.ShowRecommendations(hits);
                note.Text=settings.Active+" · "+profile.Model;
            }catch(Exception ex){if(active==request && !request.IsCancellationRequested)note.Text=AiColorService.Error(ex);}
            finally{if(active==request){active=null;submit.Content="找色";prompt.IsReadOnly=false;}request.Dispose();}
        }
        public void Dispose(){state.Changed-=ContextChanged;Cancel();service.Dispose();}
    }
}
