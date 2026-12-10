using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
namespace Palette {
    sealed class Request {
        public int seq {get;set;}
        public string action {get;set;}
        public string module {get;set;}
        public string family {get;set;}
        public string query {get;set;}
        public string id {get;set;}
    }

    sealed class PaletteHost {
        readonly Catalog library = Catalog.Load();
        readonly PaletteState state;
        readonly AiColorService service = new AiColorService();
        readonly string file;
        readonly Application app;
        Window orb, fly;
        Ellipse chip;
        HandoffPanel handoff;
        bool configuring;
        string dialogError;
        readonly JavaScriptSerializer json = new JavaScriptSerializer {MaxJsonLength=4*1024*1024};
        PaletteHost(Application app,string file) {
            this.app=app; this.file=file; state=new PaletteState(library);
            app.Resources.MergedDictionaries.Add((ResourceDictionary)UI.Load("Gallery.xaml"));
            app.Resources.MergedDictionaries.Add(ConverterResources.All);
            state.Changed+=RefreshChip;
        }
        void RefreshChip() {
            if(chip==null || state.Selected==null)return;
            chip.Fill=state.Selected.Brush;
            orb.ToolTip=state.Selected.name+" "+state.Selected.hex.ToUpperInvariant();
        }
        void ShowOrb() {
            if(orb==null) {
                var area=SystemParameters.WorkArea;
                orb=new Window {Title="AI调色盘 · 悬浮球",Width=54,Height=54,WindowStyle=WindowStyle.None,
                    AllowsTransparency=true,Background=Brushes.Transparent,ResizeMode=ResizeMode.NoResize,
                    Topmost=true,ShowInTaskbar=false,Left=area.Right-74,Top=area.Top+area.Height/2};
                chip=new Ellipse {Margin=new Thickness(4),Fill=Brushes.Teal,Stroke=Brushes.White,StrokeThickness=3,Cursor=Cursors.Hand};
                orb.Content=chip;
                var browser=new Browser(state,true,delegate {fly.Hide();});
                fly=new Window {Title="AI调色盘 · 悬浮搜色",Topmost=true,Width=380,Height=490,Content=browser.Root,
                    Background=(Brush)app.FindResource("CanvasBrush"),ShowInTaskbar=false};
                fly.Closing+=delegate(object s,System.ComponentModel.CancelEventArgs e){if(!app.Dispatcher.HasShutdownStarted){e.Cancel=true;fly.Hide();}};
                fly.PreviewKeyDown+=delegate(object s,KeyEventArgs e){if(e.Key==Key.Escape)fly.Hide();};
                Point start=new Point(); bool dragging=false;
                chip.MouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e){start=e.GetPosition(chip);dragging=false;};
                chip.MouseMove+=delegate(object s,MouseEventArgs e){
                    if(e.LeftButton!=MouseButtonState.Pressed || dragging)return;
                    if((e.GetPosition(chip)-start).Length<5)return;
                    dragging=true;fly.Hide();orb.DragMove();
                };
                chip.MouseLeftButtonUp+=delegate {
                    if(dragging)return;
                    if(fly.IsVisible){fly.Hide();return;}
                    var work=SystemParameters.WorkArea;
                    fly.Left=Math.Max(work.Left,Math.Min(orb.Left-fly.Width,work.Right-fly.Width));
                    fly.Top=Math.Max(work.Top,Math.Min(orb.Top,work.Bottom-fly.Height));
                    fly.Show();fly.Activate();browser.Query.Focus();
                };
                var menu=new ContextMenu();
                var send=new MenuItem {Header="发送到设计工具"};
                send.Click+=delegate {if(state.Selected!=null)ShowHandoff(state.Selected);};
                var hide=new MenuItem {Header="收起悬浮球"};
                hide.Click+=delegate {fly.Hide();orb.Hide();};
                menu.Opened+=delegate {send.IsEnabled=state.Selected!=null;};
                menu.Items.Add(send);menu.Items.Add(hide);chip.ContextMenu=menu;
            }
            RefreshChip();orb.Show();orb.Activate();
        }
        void ShowHandoff(Swatch color) {
            if(handoff==null)handoff=new HandoffPanel();
            handoff.Select(color);handoff.Window.Show();handoff.Window.Activate();
        }
        object Status() {
            string mode="host", label="DSH 内置 DeepSeek";
            if(File.Exists(file)) {
                try {
                    AiProfile profile;
                    var settings=AiSettings.Load(file);
                    if(!settings.Ready(out profile))throw new InvalidDataException();
                    mode="manual";label=settings.Active+" · "+profile.Model;
                } catch { mode="invalid";label="手动配置无法读取，请恢复 DSH 默认设置。"; }
            }
            return new {mode,label,configuring,dialogError,selected=state.Selected==null?null:state.Selected.id,orb=orb!=null&&orb.IsVisible};
        }
        void OpenSettings() {
            if(configuring)return;
            var settings=AiSettings.Load(file);
            configuring=true;dialogError=null;
            app.Dispatcher.BeginInvoke(new Action(delegate {
                try {new ApiDialog(null,settings,file,service).Show();}
                catch {dialogError="无法打开手动设置窗口。";}
                finally {configuring=false;}
            }));
        }
        static object Row(Swatch c) {
            return new {c.id,c.name,latin=c.Latin,c.hex,c.rgb,c.cmyk,c.shades,family=c.Family,lightness=c.Tone.Lightness};
        }
        async Task<object> Dispatch(Request r) {
            switch(r.action) {
            case "library":
                return library.collections.Select(p=>new {p.slug,p.title,families=Catalog.Families,colors=p.colors.Select(Row).ToArray()}).ToArray();
            case "status":return Status();
            case "configure": OpenSettings();return Status();
            case "reset":
                if(configuring)throw new InvalidOperationException("请先关闭手动设置窗口。");
                new AiSettings().Forget(file);dialogError=null;return Status();
            case "orb": ShowOrb();return Status();
            case "pick": case "handoff":
                var module=library.collections.FindIndex(p=>p.colors.Any(c=>c.id==r.id));
                if(module<0)throw new InvalidOperationException("色号无效。");
                var pick=library.collections[module].colors.First(c=>c.id==r.id);
                state.SetModule(module);state.Pick(pick);
                if(r.action=="handoff")ShowHandoff(pick);
                return Status();
            }
            var scope=library.collections.FirstOrDefault(p=>p.slug==r.module);
            if(r.action!="test" && (scope==null || r.family!=null && !Catalog.Families.Contains(r.family)))throw new InvalidOperationException("色库或色系无效。");
            if(r.action=="search")return Search.Find(scope,r.family,r.query).Select(hit=>new {id=hit.Color.id,reason=hit.Why}).ToArray();
            if(r.action!="recommend" && r.action!="test")throw new InvalidOperationException("未知操作。");
            if(r.action=="recommend" && string.IsNullOrWhiteSpace(r.query))throw new InvalidOperationException("请先描述想找的颜色。");
            var candidates=scope==null?new Swatch[0]:scope.colors.Where(c=>r.family==null || c.Family==r.family).ToArray();
            if(!File.Exists(file))return new {mode="host", candidates=candidates.Select(c=>new {c.id,c.name,c.hex,family=c.Family}).ToArray()};
            var cfg=AiSettings.Load(file);
            AiProfile active;
            if(!cfg.Ready(out active))throw new InvalidOperationException("请检查手动配置或恢复 DSH 默认设置。");
            string label=cfg.Active+" · "+active.Model;
            if(r.action=="test")return new {mode="manual",label,message=await service.TestConnection(active,CancellationToken.None)};
            var matches=await service.Recommend(active,r.query,scope.title,candidates,CancellationToken.None);
            return new {mode="manual",label,matches=matches.Select(hit=>new {id=hit.Color.id,reason=hit.Why}).ToArray()};
        }
        async void Receive(string line) {
            int seq=0;
            try {
                var r=json.Deserialize<Request>(line);seq=r.seq;
                var data=await Dispatch(r);
                Console.WriteLine(json.Serialize(new {seq,data}));
            } catch(Exception ex){Console.WriteLine(json.Serialize(new {seq,error=AiColorService.Error(ex)}));}
        }
        void Listen() {
            string line;
            while((line=Console.ReadLine())!=null){
                string message=line;
                app.Dispatcher.BeginInvoke(new Action(()=>Receive(message)));
            }
            app.Dispatcher.BeginInvoke(new Action(()=>app.Shutdown()));
        }
        [STAThread] static void Main(string[] args) {
            Console.InputEncoding=new UTF8Encoding(false);Console.OutputEncoding=new UTF8Encoding(false);
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var host=new PaletteHost(app,args[0]);
            new Thread(host.Listen){IsBackground=true}.Start();
            app.Run();
            host.service.Dispose();
        }
    }
}
