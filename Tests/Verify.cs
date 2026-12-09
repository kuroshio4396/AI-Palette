using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Palette {
    internal static partial class Verify {
        static int checks;
        static void Check(bool ok,string message){if(!ok)throw new Exception(message);checks++;}
        static void Click(Button b){b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
        static void Pump(){Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));}
        static void Snapshot(FrameworkElement element,string path){
            element.UpdateLayout();int w=(int)Math.Ceiling(element.ActualWidth),h=(int)Math.Ceiling(element.ActualHeight);
            var image=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            // Render via VisualBrush to capture the element from its local origin.
            var v=new DrawingVisual();using(var ctx=v.RenderOpen()){ctx.DrawRectangle(new VisualBrush(element),null,new Rect(0,0,w,h));}
            image.Render(v);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
            using(var file=File.Create(path)){encoder.Save(file);}
        }
        [STAThread] static int Main(string[] args){
            try{if(args.Length==2 && args[0]=="--resume-fixture")return ResumeFixture(args[1]);Run(args[0]);Console.WriteLine("Passed "+checks+" assertions.");return 0;}
            catch(Exception ex){Console.Error.WriteLine(ex.ToString());return 1;}
        }
        static void CheckFamilySamples(Collection collection, string family, params string[] names) {
            var filtered = Search.Find(collection, family, "").Select(h => h.Color).ToArray();
            foreach (var name in names) {
                var color = collection.colors.Single(c => c.name == name);
                Check(filtered.Contains(color), collection.title + "/" + family + "/" + name);
            }
        }

        static void CheckFamilyFilters(Catalog lib) {
            var cn = lib.collections[0];
            var jp = lib.collections[1];
            // Same visual rules for both languages, including names whose characters suggest another hue.
            CheckFamilySamples(cn, "赤", "朱红", "银朱");      CheckFamilySamples(jp, "赤", "紅緋", "猩猩緋");
            CheckFamilySamples(cn, "橙", "橘橙", "金黄");      CheckFamilySamples(jp, "橙", "梅染", "深支子");
            CheckFamilySamples(cn, "红", "枣红", "品红");      CheckFamilySamples(jp, "红", "紅", "燕脂");
            CheckFamilySamples(cn, "黄", "藤黄", "杏仁黄");    CheckFamilySamples(jp, "黄", "菜の花", "黄蘗");
            CheckFamilySamples(cn, "绿", "宝石绿", "粉绿");    CheckFamilySamples(jp, "绿", "緑", "萌黄");
            CheckFamilySamples(cn, "青", "霁青", "翠蓝");      CheckFamilySamples(jp, "青", "浅葱", "青碧");
            CheckFamilySamples(cn, "蓝", "暗蓝", "钢蓝", "天蓝"); CheckFamilySamples(jp, "蓝", "褐", "瑠璃");
            CheckFamilySamples(cn, "紫", "桔梗紫", "藤萝紫");  CheckFamilySamples(jp, "紫", "菫", "藤紫");
            CheckFamilySamples(cn, "黑", "莽丛绿", "苷蓝绿");  CheckFamilySamples(jp, "黑", "呂", "墨");
            CheckFamilySamples(cn, "白", "乳白", "象牙白");    CheckFamilySamples(jp, "白", "白練", "胡粉");
            CheckFamilySamples(cn, "灰", "淡银灰", "暮云灰");  CheckFamilySamples(jp, "灰", "素鼠", "桜鼠");
            CheckFamilySamples(cn, "褐", "咖啡", "岩石棕");    CheckFamilySamples(jp, "褐", "焦茶", "栗皮茶");
            CheckFamilySamples(cn, "粉", "初桃粉红", "牡丹粉红"); CheckFamilySamples(jp, "粉", "撫子", "桜");

            var primary = new[] { "黑", "白", "灰", "红", "黄", "绿", "青", "蓝", "紫", "粉" };
            var rgb = new[] { 0x000000, 0xffffff, 0x808080, 0xff0000, 0xffff00, 0x008000, 0x00ffff, 0x0000ff, 0x800080, 0xff69b4 };
            for (int i=0; i<rgb.Length; i++) {
                var tone = PerceptualColor.FromRgb(rgb[i]>>16, (rgb[i]>>8)&255, rgb[i]&255);
                Check(tone.Family()==primary[i], "sRGB reference " + rgb[i].ToString("X6"));
            }
            foreach (var group in lib.collections.SelectMany(c=>c.colors).GroupBy(c=>c.hex.ToUpperInvariant()))
                Check(group.Select(c=>c.Family).Distinct().Count()==1,"identical HEX family " + group.Key);
        }

        static void CheckFamilyWidgets(Shell shell) {
            for (int module=0; module<shell.State.Library.collections.Count; module++) {
                shell.State.SetModule(module);
                var collection = shell.State.Current;
                var seen = new System.Collections.Generic.HashSet<Swatch>();
                for (int i=0; i<Catalog.Families.Length; i++) {
                    string family = Catalog.Families[i];
                    var expected = collection.colors.Where(c=>c.Family==family).ToArray();
                    foreach (var browser in new[]{shell.Full, shell.Mini}) {
                        var tile = browser.Families.Children.Cast<Button>().Single(b=>((string)b.ToolTip).StartsWith(family+"色系 · ",StringComparison.Ordinal));
                        Check(((string)tile.ToolTip).Contains(" · "+expected.Length+" 种 · "),"tile count "+family);
                        Click(tile);
                        var more = (Button)browser.Root.FindName("More");
                        for(int loaded=browser.Results.Items.Count; loaded<expected.Length; loaded=browser.Results.Items.Count) {
                            Click(more);
                            Check(browser.Results.Items.Count>loaded,"pagination "+family);
                        }
                        Check(browser.Results.Items.Cast<Hit>().Select(h=>h.Color).SequenceEqual(expected), "paged results "+family);
                        Check(((TextBlock)browser.Root.FindName("Status")).Text.Contains(expected.Length+" 个候选"),"filter status "+family);
                        Click((Button)browser.Root.FindName("Clear"));
                    }
                    foreach(var c in expected) Check(seen.Add(c),"duplicate family "+c.id);
                }
                Check(seen.SetEquals(collection.colors),"family coverage "+collection.title);
            }
            shell.State.SetModule(0);
        }
        static void Run(string output){
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var lib=Catalog.Load();var cn=lib.collections[0];var jp=lib.collections[1];
            Check(cn.colors.Count==526 && jp.colors.Count==250,"collection size");
            foreach(var coll in lib.collections)foreach(var c in coll.colors){
                Check(string.Equals(c.hex,"#"+BitConverter.ToString(c.rgb.Select(v=>(byte)v).ToArray()).Replace("-",""),StringComparison.OrdinalIgnoreCase),"rgb "+c.id);
                Check(Catalog.Levels.All(k=>c.shades.ContainsKey(k)),"shades "+c.id);
                Check(Search.Find(coll,null,c.hex).Any(h=>h.Color==c),"hex "+c.id);
            }
            CheckFamilyFilters(lib);
            CheckDesignFormats(lib);
            var almond=cn.colors.Single(c=>c.id=="cn-002");var nadeshiko=jp.colors[0];
            foreach(var q in new[]{"杏仁","xìng rén","xrh","F7E8AA","RGB(247,232,170)","247 232 170","CMYK(3%, 8%, 30%, 0%)","500 "+almond.shades["500"],"色阶 "+almond.shades["950"]})
                Check(Search.Find(cn,null,q).Any(h=>h.Color==almond),"search "+q);
            Check(Search.Find(jp,null,"xìng rén").Count==0 && Search.Find(cn,null,"NADESHIKO").Count==0,"module isolation");
            Check(Search.Find(jp,null,"nadesh").First().Color==nadeshiko,"romaji");
            Check(Search.Find(cn,null,"àilǜ").Any(h=>h.Color.name=="艾绿"),"pinyin umlaut");
            Check(Search.Find(cn,"蓝","杏仁").Count==0,"combined filter");
            Check(Search.Find(cn,null,"50").Count==526,"shade level");
            foreach(var query in new[]{"#FEFCF6","色阶 #FEFCF6","50 #FEFCF6"}) {
                var hits=Search.Find(cn,null,query);
                Check(hits.Any(h=>h.Color==almond && h.Why.Contains("#FEFCF6")),"matched shade color chip "+query);
            }
            Check(Search.Find(cn,null,"RGB: 3,8,30,0").Count==0,"invalid channel format");
            Check(Search.Find(cn,null,"#invalid").Count==0,"invalid hex");
            CheckLoopbackChat(cn);
            var chat=new ChatFixture();
            string apiFile=Path.Combine(output,"test-api-"+Guid.NewGuid().ToString("N")+".bin");
            using(var shell=new Shell(lib,true,new AiColorService(chat),apiFile)){
                // Exercise the actual WPF widgets off-screen without taking input focus.
                shell.Main.WindowStartupLocation=WindowStartupLocation.Manual;shell.Main.Left=-18000;shell.Main.Top=-18000;shell.Main.ShowActivated=false;shell.Main.ShowInTaskbar=false;
                shell.Orb.ShowActivated=false;shell.Fly.ShowActivated=false;
                shell.Main.Show();Pump();
                Check(!((Button)shell.Main.FindName("FooterSend")).IsEnabled,"handoff needs confirmed swatch");
                CheckAssistant(shell,chat,apiFile);CheckProfileMemory(shell,apiFile,output);
                CheckFamilyWidgets(shell);
                Check(shell.Full.Families.Children.Count>=9 && shell.Full.Results.Items.Count==0,"initial basic families only");
                Click((Button)shell.Full.Families.Children[0]);
                Check(shell.State.Family=="赤" && shell.Full.Results.Items.Count>0,"base family button");
                Click((Button)shell.Full.Root.FindName("Clear"));
                shell.Full.Query.Text="杏仁";Pump();
                Check(shell.Mini.Query.Text=="杏仁" && shell.Full.Results.Items.Count>0,"shared query");
                shell.Full.Results.SelectedItem=shell.Full.Results.Items.Cast<Hit>().First(h=>h.Color==almond);
                Enter(shell.Full.Results,shell.Main);
                Check(shell.State.Selected==almond && shell.OrbColor.Fill==almond.Brush,"main pick changes orb");
                var handoffButton=(Button)shell.Main.FindName("FooterSend");
                Check(handoffButton.IsEnabled,"handoff enabled after pick");
                Click(handoffButton);Pump();
                var handoff=shell.Handoff.Window;
                Check(handoff.IsVisible && ((TextBlock)handoff.FindName("Hex")).Text=="#F7E8AA","footer opens selected swatch");
                var targets=(ComboBox)handoff.FindName("Target");
                var choices=targets.Items.Cast<HandoffTarget>().ToArray();
                Check(choices.Count(t=>t.Tool==DesignTool.Paint)==1 && choices.Any(t=>t.Tool==DesignTool.Photoshop),"Paint and Photoshop available");
                foreach(var choice in choices) {
                    targets.SelectedItem=choice;
                    bool manual=choice.Tool==DesignTool.Photoshop && choice.ExePath==null;
                    var guide=((TextBlock)handoff.FindName("Guide")).Text;
                    Check(manual ? guide.Contains("复制色号") : guide==DesignHandoff.Guides[(int)choice.Tool],"guide for "+choice);
                    Check(((Button)handoff.FindName("Send")).IsEnabled==!manual,"available action for "+choice);
                }
                handoff.Close();Pump();
                Click((Button)shell.Main.FindName("Shrink"));Pump();
                Check(shell.Orb.IsVisible && !shell.Main.IsVisible,"collapse");
                Click((Button)shell.Orb.Content);Pump();
                Check(shell.Fly.IsVisible,"open flyout");
                Click((Button)shell.Mini.Root.FindName("Japanese"));shell.Mini.Query.Text="nadesh";Pump();
                Check(shell.Full.Results.Items.Cast<Hit>().All(h=>jp.colors.Contains(h.Color)) && shell.State.Selected==almond,"no auto-pick on search");
                shell.Mini.Results.SelectedIndex=0;Enter(shell.Mini.Results,shell.Fly);Pump();
                Check(shell.State.Selected==nadeshiko && shell.OrbColor.Fill==nadeshiko.Brush && !shell.Fly.IsVisible,"orb pick");
                var orbMenu=((Button)shell.Orb.Content).ContextMenu;
                var handoffItem=orbMenu.Items.OfType<MenuItem>().Single(i=>(string)i.Header=="发送颜色…");
                handoffItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Pump();
                Check(handoff.IsVisible && ((TextBlock)handoff.FindName("ColorName")).Text==nadeshiko.name,"orb sends new Japanese selection");
                handoff.Close();
                shell.ShowMain();Pump();
                Check(shell.Main.IsVisible && !shell.Orb.IsVisible && shell.State.Module==1,"restore");
                Click((Button)shell.Full.Root.FindName("Chinese"));shell.Full.Query.Text="红";Pump();
                var sample=cn.colors.First(c=>c.name=="朱红" || c.name=="朱砂红");shell.State.Pick(sample);
                var previews=Directory.CreateDirectory(Path.Combine(output,"Previews")).FullName;
                foreach(string theme in Shell.Themes){
                    shell.SetTheme(theme);Pump();
                    shell.State.SetModule(1);shell.State.Reset();Pump();
                    Snapshot((FrameworkElement)shell.Main.Content,Path.Combine(previews,theme+"-home.png"));
                    shell.State.SetModule(0);shell.State.SetQuery("朱");Pump();
                    var root=(FrameworkElement)shell.Main.Content;
                    Snapshot(root,Path.Combine(previews,theme+"-main.png"));
                    shell.ToOrb();shell.ShowFly();Pump();
                    Snapshot((FrameworkElement)shell.Fly.Content,Path.Combine(previews,theme+"-search.png"));
                    Snapshot((FrameworkElement)shell.Orb.Content,Path.Combine(previews,theme+"-orb.png"));
                    Check(shell.OrbColor.Fill==sample.Brush,"theme preserves sample");shell.ShowMain();Pump();
                }
                shell.Quit();Pump();
            }
        }
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr memory);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr memory);
        [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref STGMEDIUM medium);
        static void CheckClipboardFormats(Swatch color) {
            foreach(DesignTool tool in Enum.GetValues(typeof(DesignTool))) {
                var data=(System.Runtime.InteropServices.ComTypes.IDataObject)DesignHandoff.ClipboardData(tool,color);
                var format=new FORMATETC {cfFormat=(short)(tool==DesignTool.Paint?8:13), dwAspect=DVASPECT.DVASPECT_CONTENT,
                    lindex=-1, tymed=TYMED.TYMED_HGLOBAL};
                STGMEDIUM medium;
                data.GetData(ref format,out medium);
                try {
                    IntPtr block=GlobalLock(medium.unionmember);
                    Check(block!=IntPtr.Zero,"native clipboard handle "+tool);
                    try {
                        if(tool==DesignTool.Paint) {
                            int header=Marshal.ReadInt32(block);
                            Check(header==40 && Marshal.ReadInt32(block,4)==64 && Marshal.ReadInt32(block,8)==64 &&
                                Marshal.ReadInt16(block,14)==24 && Marshal.ReadInt32(block,16)==0,"Paint CF_DIB layout");
                            byte[] bgr=new byte[64*64*3];Marshal.Copy(IntPtr.Add(block,header),bgr,0,bgr.Length);
                            for(int i=0;i<bgr.Length;i+=3)
                                if(bgr[i]!=170 || bgr[i+1]!=232 || bgr[i+2]!=247)throw new Exception("Paint CF_DIB pixels");
                            Check(true,"all Paint pixels match");
                        } else Check(Marshal.PtrToStringUni(block)=="F7E8AA","native clipboard text "+tool);
                    } finally { GlobalUnlock(medium.unionmember); }
                } finally { ReleaseStgMedium(ref medium); }
            }
        }
        static void CheckDesignFormats(Catalog catalog) {
            foreach(var c in catalog.collections.SelectMany(group=>group.colors)) {
                var hex=c.hex.Substring(1).ToUpperInvariant();
                Check(DesignHandoff.Code(c)==hex,"Photoshop RGB code "+c.id);
            }
            var sample=catalog.collections[0].colors.Single(c=>c.id=="cn-002");
            Check(Enum.GetValues(typeof(DesignTool)).Length==2,"only two design tools");
            var oldPath=@"C:\Program Files\Adobe\Photoshop CS6\Photoshop.exe";
            Check(DesignHandoff.ServerPath("\""+oldPath+"\" /Automation")==oldPath,"quoted older Photoshop registration");
            Check(DesignHandoff.ServerPath(oldPath+" /Automation")==oldPath,"unquoted older Photoshop registration");
            Check(DesignHandoff.ServerPath(@"C:\Example\OtherPhotoshop.exe /Automation")==null,"other executable ignored");
            Check(DesignHandoff.ServerPath("\""+oldPath+".bak\"")==null,"non executable ignored");
            CheckClipboardFormats(sample);
            using(var tile=DesignHandoff.Tile(sample))
            using(var stream=new MemoryStream()) {
                tile.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
                stream.Position=0;
                using(var decoded=new System.Drawing.Bitmap(stream)) {
                    Check(decoded.Width==64 && decoded.Height==64,"swatch size");
                    for(int y=0;y<decoded.Height;y++)for(int x=0;x<decoded.Width;x++)
                        if(decoded.GetPixel(x,y).ToArgb()!=unchecked((int)0xFFF7E8AA))throw new Exception("swatch pixel mismatch");
                    Check(true,"all exported PNG pixels opaque and exact");
                }
            }
        }
        static void Enter(ListBox list,Window window) {
            var key=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window),0,Key.Enter){RoutedEvent=Keyboard.PreviewKeyDownEvent};
            list.RaiseEvent(key);
        }
    }
}
