using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

// The standalone csc build needs this opt-in for OS-default TLS on .NET Framework.
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace Palette {
    internal sealed class Shell : IDisposable {
        internal readonly Window Main,Orb,Fly;
        internal readonly Browser Full,Mini;
        internal readonly PaletteState State;
        internal readonly Ellipse OrbColor;
        internal string ThemeName;
        internal readonly AiFinder Finder;
        internal static readonly string[] Themes={"Paper","Studio","Gallery","Celadon","Indigo"};
        internal static readonly string[] ThemeLabels={"纸本色谱","夜间工作台","白瓷展台","青瓷釉色","玄墨夜色"};
        const double FlyWidth=371,FlyHeight=492;
        readonly Button themes,footerCopy,footerSend;
        readonly MenuItem orbSend;
        internal HandoffPanel Handoff;
        readonly Border details,footerChip,flyChip;
        readonly StackPanel body;
        readonly TextBlock badge,flyHex,footerName,footerHex;
        readonly Forms.NotifyIcon tray;
        Drawing.Icon currentIcon;
        Swatch lastSwatch,detailColor;
        bool positioned,quitting;
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);

        internal Shell(Catalog catalog,bool useTray,AiColorService api=null,string apiSettingsPath=null) {
            State=new PaletteState(catalog);
            SetTheme("Gallery");
            Main=(Window)UI.Load("Main.xaml");
            Full=new Browser(State,false,delegate{});
            ((ContentControl)Main.FindName("BrowserHost")).Content=Full.Root;
            Finder=new AiFinder(Main,Full,State,api??new AiColorService(),apiSettingsPath??AiSettings.DefaultFile);
            details=(Border)Main.FindName("Details");body=(StackPanel)Main.FindName("DetailsBody");
            themes=(Button)Main.FindName("Theme");UpdateThemeButton();
            themes.Click+=delegate{UI.Menu(themes,Themes.Select((t,i)=>new KeyValuePair<string,Action>(ThemeLabels[i],()=>SetTheme(t))));};
            ((Button)Main.FindName("Shrink")).Click+=delegate{ToOrb();};
            footerChip=(Border)Main.FindName("FooterChip");footerName=(TextBlock)Main.FindName("FooterName");
            footerHex=(TextBlock)Main.FindName("FooterHex");footerCopy=(Button)Main.FindName("FooterCopy");
            footerCopy.Click+=delegate{Copy((string)footerCopy.Tag,footerCopy);};
            footerSend=(Button)Main.FindName("FooterSend");
            footerSend.Click+=delegate{ShowHandoff();};
            Orb=new Window{Title="AI调色盘 · 悬浮球",Width=62,Height=62,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,Background=Brushes.Transparent,ShowInTaskbar=false,Topmost=true};
            var frame=new Border {Margin=new Thickness(3)};UI.Ref(frame,FrameworkElement.StyleProperty,"OrbFrame");
            OrbColor=new Ellipse{Margin=new Thickness(2),StrokeThickness=1};UI.Ref(OrbColor,Shape.FillProperty,"AccentBrush");UI.Ref(OrbColor,Shape.StrokeProperty,"LineBrush");
            frame.Child=OrbColor;
            var orbButton=new Button{Content=frame,BorderThickness=new Thickness(0),Padding=new Thickness(0),Background=Brushes.Transparent,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch,Cursor=Cursors.Hand};
            var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
            orbButton.Template=new ControlTemplate(typeof(Button)){VisualTree=presenter};
            AutomationProperties.SetName(orbButton,"悬浮球，打开搜色");Orb.Content=orbButton;
            orbButton.Click+=delegate{ToggleFly();};
            AttachDrag(orbButton);
            var orbMenu=new ContextMenu();
            AddMenu(orbMenu,"搜索颜色",()=>ShowFly());
            orbSend=new MenuItem{Header="发送颜色…"};
            orbSend.Click+=delegate{ShowHandoff();};orbMenu.Items.Add(orbSend);
            AddMenu(orbMenu,"返回主窗口",()=>ShowMain());AddMenu(orbMenu,"退出",()=>Quit());
            orbButton.ContextMenu=orbMenu;
            Mini=new Browser(State,true,()=>{Fly.Hide();Orb.Activate();});
            // 悬浮面板使用透明窗口 + 圆角双线版框，四周留出投影空间。
            Fly=new Window{Title="悬浮搜色",Width=FlyWidth,Height=FlyHeight,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,Background=Brushes.Transparent,ShowInTaskbar=false,Topmost=true,FontSize=13};
            UI.Ref(Fly,Control.FontFamilyProperty,"BodyFace");
            var flyFrame=new Border{Margin=new Thickness(8),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(16)};
            UI.Ref(flyFrame,Border.BorderBrushProperty,"FrameBrush");UI.Ref(flyFrame,Border.BackgroundProperty,"CanvasBrush");
            flyFrame.Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Color.FromArgb(255,0,0,0),BlurRadius=14,ShadowDepth=3,Direction=270,Opacity=0.26};
            var innerFrame=new Border{Margin=new Thickness(3),BorderThickness=new Thickness(1),Padding=new Thickness(14),CornerRadius=new CornerRadius(13)};
            UI.Ref(innerFrame,Border.BorderBrushProperty,"LineBrush");UI.Ref(innerFrame,Border.BackgroundProperty,"CanvasBrush");
            var dock=new DockPanel();var head=new DockPanel{Margin=new Thickness(0,0,0,10)};
            var back=UI.Button("主窗口",ShowMain);DockPanel.SetDock(back,Dock.Right);head.Children.Add(back);
            var close=UI.Button("收起",()=>Fly.Hide());close.Margin=new Thickness(0,0,5,0);DockPanel.SetDock(close,Dock.Right);head.Children.Add(close);
            var titleRow=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            flyChip=new Border{Width=14,Height=14,Margin=new Thickness(0,0,8,0),VerticalAlignment=VerticalAlignment.Center};
            UI.Ref(flyChip,FrameworkElement.StyleProperty,"ChipFrame");
            titleRow.Children.Add(flyChip);
            badge=UI.Text("悬浮搜色",15,"InkBrush");badge.TextTrimming=TextTrimming.CharacterEllipsis;titleRow.Children.Add(badge);
            flyHex=UI.Text("",11,"MutedBrush");UI.Ref(flyHex,TextBlock.FontFamilyProperty,"MonoFace");flyHex.Margin=new Thickness(8,0,0,0);titleRow.Children.Add(flyHex);
            head.Children.Add(titleRow);
            DockPanel.SetDock(head,Dock.Top);dock.Children.Add(head);dock.Children.Add(Mini.Root);
            innerFrame.Child=dock;flyFrame.Child=innerFrame;Fly.Content=flyFrame;
            Fly.PreviewKeyDown+=delegate(object s,KeyEventArgs e){if(e.Key==Key.Escape){Fly.Hide();Orb.Activate();e.Handled=true;}};
            Main.StateChanged+=delegate{if(Main.WindowState==WindowState.Minimized)ToOrb();};
            Main.Closing+=delegate{quitting=true;Application.Current.Shutdown();};
            Orb.Closing+=delegate(object s,System.ComponentModel.CancelEventArgs e){if(!quitting){e.Cancel=true;ShowMain();}};
            Fly.Closing+=delegate(object s,System.ComponentModel.CancelEventArgs e){if(!quitting){e.Cancel=true;Fly.Hide();}};
            if(useTray) {
                tray=new Forms.NotifyIcon();
                var menu=new Forms.ContextMenuStrip();
                menu.Items.Add("打开主窗口",null,(s,e)=>ShowMain());menu.Items.Add("悬浮搜色",null,(s,e)=>{ToOrb();ShowFly();});menu.Items.Add("退出",null,(s,e)=>Quit());
                tray.ContextMenuStrip=menu;tray.DoubleClick+=delegate{ShowMain();};
                UpdateTray(null);tray.Visible=true;
            }
            // 详情里的通道环同样可以点一下复制单个分量。
            body.PreviewMouseLeftButtonUp+=delegate(object s,MouseButtonEventArgs e){
                var source=e.OriginalSource as DependencyObject;
                while(source!=null){
                    var element=source as FrameworkElement;
                    var tag=element==null?null:element.Tag as string;
                    if(tag!=null&&tag.StartsWith("copy:",StringComparison.Ordinal)){
                        int index;
                        if(detailColor!=null&&int.TryParse(tag.Substring(5),out index)&&index>=0&&index<detailColor.cmyk.Length){
                            UI.Copy(detailColor.cmyk[index].ToString(CultureInfo.InvariantCulture));e.Handled=true;
                        }
                        return;
                    }
                    source=VisualTreeHelper.GetParent(source);
                }
            };
            State.Changed+=RefreshSelection;RefreshSelection();
        }
        static void AddMenu(ContextMenu menu,string title,Action run){var i=new MenuItem{Header=title};i.Click+=delegate{run();};menu.Items.Add(i);}
        internal void SetTheme(string name) {
            var resource=(ResourceDictionary)UI.Load(name+".xaml");
            var merged=Application.Current.Resources.MergedDictionaries;
            merged.Clear();merged.Add(resource);merged.Add(ConverterResources.All);ThemeName=name;
            if(themes!=null)UpdateThemeButton();
        }
        // 抬头右侧的风格入口：一颗主色圆点 + 当前风格名，切换后圆点跟着换色。
        void UpdateThemeButton() {
            var panel=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            var dot=new Ellipse{Width=10,Height=10,Margin=new Thickness(0,0,7,0),VerticalAlignment=VerticalAlignment.Center};
            UI.Ref(dot,Shape.FillProperty,"AccentBrush");
            panel.Children.Add(dot);
            panel.Children.Add(UI.Text(ThemeLabels[Array.IndexOf(Themes,ThemeName)],13,"InkBrush"));
            var caret=UI.Text("▾",11,"MutedBrush");caret.Margin=new Thickness(6,0,0,0);panel.Children.Add(caret);
            themes.Content=panel;
        }
        void AttachDrag(Button target) {
            Point start=new Point();bool down=false,dragging=false;double left=0,top=0;
            target.PreviewMouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e){down=true;dragging=false;start=target.PointToScreen(e.GetPosition(target));left=Orb.Left;top=Orb.Top;};
            target.PreviewMouseMove+=delegate(object s,MouseEventArgs e){
                if(!down || e.LeftButton!=MouseButtonState.Pressed)return;
                var delta=target.PointToScreen(e.GetPosition(target))-start;
                var adapter=PresentationSource.FromVisual(Orb);
                if(adapter!=null)delta=adapter.CompositionTarget.TransformFromDevice.Transform(delta);
                if(!dragging && Math.Abs(delta.X)+Math.Abs(delta.Y)<6)return;
                dragging=true;Fly.Hide();Orb.Left=left+delta.X;Orb.Top=top+delta.Y;
            };
            target.PreviewMouseLeftButtonUp+=delegate(object s,MouseButtonEventArgs e){
                down=false;if(dragging){dragging=false;Mouse.Capture(null);ConstrainOrb();e.Handled=true;}
            };
        }
        Rect WorkArea(Window window) {
            var hwnd=new WindowInteropHelper(window).EnsureHandle();
            var screen=Forms.Screen.FromHandle(hwnd).WorkingArea;
            var transform=HwndSource.FromHwnd(hwnd).CompositionTarget.TransformFromDevice;
            return new Rect(transform.Transform(new Point(screen.Left,screen.Top)),transform.Transform(new Point(screen.Right,screen.Bottom)));
        }
        static double Clamp(double v,double lo,double hi){return Math.Max(lo,Math.Min(v,hi));}
        void ConstrainOrb(){var r=WorkArea(Orb);Orb.Left=Clamp(Orb.Left,r.Left,r.Right-Orb.Width);Orb.Top=Clamp(Orb.Top,r.Top,r.Bottom-Orb.Height);}
        internal void ToOrb(){
            if(!positioned){var r=WorkArea(Main);Orb.Left=r.Right-Orb.Width-20;Orb.Top=r.Top+r.Height*0.48;positioned=true;}
            Orb.Show();ConstrainOrb();Main.Hide();Orb.Activate();
        }
        internal void ShowMain(){Fly.Hide();Orb.Hide();Main.WindowState=WindowState.Normal;Main.Show();Main.Activate();Full.Query.Focus();}
        void ToggleFly(){if(Fly.IsVisible)Fly.Hide();else ShowFly();}
        void ShowHandoff() {
            if(State.Selected==null)return;
            if(Handoff==null){
                Handoff=new HandoffPanel();
                var area=WorkArea(Orb.IsVisible?Orb:Main);
                Handoff.Window.Left=Math.Max(area.Left,area.Right-Handoff.Window.Width-24);
                Handoff.Window.Top=area.Top+24;
            }
            Fly.Hide();
            Handoff.Select(State.Selected);
            Handoff.Window.Show();Handoff.Window.Activate();
        }
        internal void ShowFly(){
            var r=WorkArea(Orb);
            Fly.Width=Math.Min(FlyWidth,r.Width);Fly.Height=Math.Min(FlyHeight,r.Height);
            double left=Orb.Left-Fly.Width-5;
            if(left<r.Left)left=Orb.Left+Orb.Width+5;
            Fly.Left=Clamp(left,r.Left,r.Right-Fly.Width);Fly.Top=Clamp(Orb.Top,r.Top,r.Bottom-Fly.Height);
            Fly.Show();Fly.Activate();Mini.Query.Focus();
        }
        void RefreshSelection() {
            var c=State.Selected;
            if(c!=null && c!=lastSwatch){OrbColor.Fill=c.Brush;UpdateTray(c);lastSwatch=c;}
            string tip=c==null?"悬浮搜色":(c.pinyin!=null?"中国传统色":"日本传统色")+" · "+c.name+" "+c.hex.ToUpperInvariant();
            ((FrameworkElement)Orb.Content).ToolTip=tip+"（单击搜索，拖动移位）";badge.Text=c==null?"悬浮搜色":c.name;badge.ToolTip=tip;
            // 两个窗口的眉栏都常驻确认色：浏览候选时不会误以为球心已经跟着焦点走。
            flyChip.Background=c==null?Brushes.Transparent:c.Brush;flyHex.Text=c==null?"":c.hex.ToUpperInvariant();
            footerChip.Background=c==null?Brushes.Transparent:c.Brush;
            footerName.Text=c==null?"尚未确认颜色":c.name;
            footerHex.Text=c==null?"":c.hex.ToUpperInvariant();
            footerCopy.Visibility=c==null?Visibility.Collapsed:Visibility.Visible;footerCopy.Tag=c==null?null:c.hex.ToUpperInvariant();
            footerSend.IsEnabled=orbSend.IsEnabled=c!=null;
            if(Handoff!=null && c!=null)Handoff.Select(c);
            var visible=c!=null && State.Current.colors.Contains(c)?c:null;
            if(visible==detailColor)return;
            detailColor=visible;details.Visibility=visible==null?Visibility.Collapsed:Visibility.Visible;
            body.Children.Clear();if(visible==null)return;
            BuildDetails(visible);
        }
        void BuildDetails(Swatch c) {
            body.Children.Add(UI.Text(State.Current.title+"  /  "+c.Family+"色系",12,"MutedBrush"));
            // 抬头与色卡保持同一套语言：色名读音、HEX 与 C/M/Y/K 环。
            var head=new Grid{Margin=new Thickness(0,10,0,0)};
            head.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            head.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            var names=new StackPanel();
            var title=UI.Text(c.name,24,"InkBrush");UI.Ref(title,TextBlock.FontFamilyProperty,"TitleFace");names.Children.Add(title);
            names.Children.Add(UI.Text(c.Latin,12,"MutedBrush"));
            var hex=UI.Text(c.hex.ToUpperInvariant(),12,"MutedBrush");UI.Ref(hex,TextBlock.FontFamilyProperty,"MonoFace");names.Children.Add(hex);
            Grid.SetColumn(names,0);head.Children.Add(names);
            var rings=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            for(int i=0;i<4;i++)rings.Children.Add(Ring(c,i));
            Grid.SetColumn(rings,1);head.Children.Add(rings);
            body.Children.Add(head);
            var sample=new Border{Height=118,Margin=new Thickness(0,10,0,6),Background=c.Brush,BorderThickness=new Thickness(1),Tag="block"};
            UI.Ref(sample,Border.CornerRadiusProperty,"BlockRadius");UI.Ref(sample,Border.BorderBrushProperty,"LineBrush");
            var canvas=new Grid();
            var flower=new Path{Data=Flowers.For(c),Stretch=Stretch.Uniform,Width=34,Height=34,Fill=new SolidColorBrush(Color.FromArgb(204,255,255,255)),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(10)};
            canvas.Children.Add(flower);sample.Child=canvas;
            body.Children.Add(sample);
            body.Children.Add(UI.Text("原色 · 悬浮球与通知图标显示此色",11,"MutedBrush"));
            body.Children.Add(Rule());
            body.Children.Add(ValueRow("HEX",c.hex.ToUpperInvariant()));
            body.Children.Add(ValueRow("RGB",string.Join(", ",c.rgb)));
            body.Children.Add(ValueRow("CMYK",string.Join(", ",c.cmyk)));
            body.Children.Add(Rule());
            body.Children.Add(UI.Text("色阶 50 – 950 · 点色值可复制",12,"MutedBrush"));
            body.Children.Add(Ramp(c));
            body.Children.Add(ShadeGrid(c));
        }
        // 与色卡相同的通道环，点一下复制该通道数值。
        StackPanel Ring(Swatch c,int index) {
            var stack=new StackPanel{Margin=new Thickness(4,0,0,0),Tag="copy:"+index};
            var grid=new Grid{Width=28,Height=28};
            var track=new Ellipse{StrokeThickness=4};UI.Ref(track,Shape.StrokeProperty,"TrackBrush");grid.Children.Add(track);
            var arc=new Path{Stroke=c.Brush,StrokeThickness=4,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
            arc.Data=(Geometry)new RingConverter().Convert(c.cmyk,typeof(Geometry),index+"|28|4",CultureInfo.InvariantCulture);
            grid.Children.Add(arc);
            var value=UI.Text((string)new ChannelValueConverter().Convert(c.cmyk,typeof(string),index.ToString(CultureInfo.InvariantCulture),CultureInfo.InvariantCulture),9.5,"InkBrush");
            value.HorizontalAlignment=HorizontalAlignment.Center;grid.Children.Add(value);
            stack.Children.Add(grid);
            var label=UI.Text("CMYK"[index].ToString(),10,"MutedBrush");label.HorizontalAlignment=HorizontalAlignment.Center;stack.Children.Add(label);
            return stack;
        }
        Border Rule(){var line=new Border{Height=1,Margin=new Thickness(0,12,0,8)};UI.Ref(line,Border.BackgroundProperty,"LineBrush");return line;}
        Grid ValueRow(string label,string value) {
            var grid=new Grid{Margin=new Thickness(0,6,0,0)};
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(46)});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            var name=UI.Text(label,12,"MutedBrush");Grid.SetColumn(name,0);grid.Children.Add(name);
            var text=UI.Text(value,13,"InkBrush");UI.Ref(text,TextBlock.FontFamilyProperty,"MonoFace");Grid.SetColumn(text,1);grid.Children.Add(text);
            Button copy=null;
            copy=UI.Quiet("复制",delegate{Copy(value,copy);});
            copy.ToolTip="复制 "+value;AutomationProperties.SetName(copy,"复制"+label);
            Grid.SetColumn(copy,2);grid.Children.Add(copy);
            return grid;
        }
        // 11 档色阶并排成一条色带，深浅关系先于数字被看见。
        Border Ramp(Swatch c) {
            var strip=new Grid{Height=24};
            for(int i=0;i<Catalog.Levels.Length;i++){
                strip.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
                var cell=new Border{Background=Paint.Brush(c.shades[Catalog.Levels[i]])};
                Grid.SetColumn(cell,i);strip.Children.Add(cell);
            }
            var band=new Border{Child=strip,Margin=new Thickness(0,6,0,10),BorderThickness=new Thickness(1)};
            UI.Ref(band,Border.CornerRadiusProperty,"BlockRadius");UI.Ref(band,Border.BorderBrushProperty,"LineBrush");
            return band;
        }
        // 档位与色值分两列对齐排列，点一下即复制该档 HEX。
        Grid ShadeGrid(Swatch c) {
            var grid=new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            for(int r=0;r<=(Catalog.Levels.Length-1)/2;r++)grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            for(int i=0;i<Catalog.Levels.Length;i++){
                string level=Catalog.Levels[i];string hex=c.shades[level].ToUpperInvariant();
                var cell=UI.Quiet("",delegate{Copy(hex,null);});
                cell.ToolTip="复制 "+level+" 档 "+hex;AutomationProperties.SetName(cell,"复制色阶 "+level+" "+hex);
                var dock=new DockPanel();
                var lv=UI.Text(level,11,"MutedBrush");lv.Width=30;DockPanel.SetDock(lv,Dock.Left);dock.Children.Add(lv);
                var hx=UI.Text(hex,11.5,"InkBrush");UI.Ref(hx,TextBlock.FontFamilyProperty,"MonoFace");dock.Children.Add(hx);
                cell.Content=dock;cell.HorizontalContentAlignment=HorizontalAlignment.Left;
                Grid.SetColumn(cell,i%2);Grid.SetRow(cell,i/2);grid.Children.Add(cell);
            }
            return grid;
        }
        static void Copy(string value,Button feedback) {
            if(string.IsNullOrEmpty(value))return;
            UI.Copy(value);
            if(feedback==null)return;
            var original=feedback.Content;feedback.Content="已复制";
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1100)};
            timer.Tick+=delegate{timer.Stop();feedback.Content=original;};
            timer.Start();
        }
        void UpdateTray(Swatch c) {
            if(tray==null)return;
            var color=c==null?Drawing.Color.FromArgb(143,63,46):Drawing.Color.FromArgb(c.rgb[0],c.rgb[1],c.rgb[2]);
            using(var bitmap=new Drawing.Bitmap(32,32))
            using(var g=Drawing.Graphics.FromImage(bitmap))
            using(var fill=new Drawing.SolidBrush(color)){
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.FillEllipse(Drawing.Brushes.White,1,1,30,30);g.FillEllipse(Drawing.Brushes.DimGray,3,3,26,26);g.FillEllipse(fill,4,4,24,24);
                var handle=bitmap.GetHicon();
                try{using(var wrapper=Drawing.Icon.FromHandle(handle)){var next=(Drawing.Icon)wrapper.Clone();tray.Icon=next;if(currentIcon!=null)currentIcon.Dispose();currentIcon=next;}}
                finally{DestroyIcon(handle);}
            }
            tray.Text=c==null?"AI调色盘":"AI调色盘 · "+c.name+" "+c.hex.ToUpperInvariant();
        }
        internal void Quit(){quitting=true;Application.Current.Shutdown();}
        public void Dispose(){quitting=true;Finder.Dispose();if(Handoff!=null && !Handoff.Window.Dispatcher.HasShutdownStarted)Handoff.Close();if(tray!=null){tray.Visible=false;tray.ContextMenuStrip.Dispose();tray.Dispose();}if(currentIcon!=null)currentIcon.Dispose();}
    }
    internal static class Program {
        [STAThread] static void Main(){
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var shell=new Shell(Catalog.Load(),true);
            app.MainWindow=shell.Main;app.Exit+=delegate{shell.Dispose();};
            app.Run(shell.Main);
        }
    }
}
