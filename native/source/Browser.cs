using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Palette {
    internal static class UI {
        internal static object Load(string name) {
            using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                return XamlReader.Load(s);
        }
        internal static void Ref(FrameworkElement e,DependencyProperty prop,string key){e.SetResourceReference(prop,key);}
        internal static TextBlock Text(string text,double size,string brush) {
            var t=new TextBlock {Text=text,FontSize=size,VerticalAlignment=VerticalAlignment.Center};
            Ref(t,TextBlock.ForegroundProperty,brush);return t;
        }
        internal static Button Button(string label,Action click) {
            var b=new Button {Content=label};Ref(b,FrameworkElement.StyleProperty,"ActionButton");
            b.Click+=delegate{click();};return b;
        }
        // 色系入口使用圆角卡片按钮，色库入口由 XAML 直接套用 TabButton。
        internal static Button Tile(string label,Action click) {
            var b=new Button {Content=label};Ref(b,FrameworkElement.StyleProperty,"TileButton");
            b.Click+=delegate{click();};return b;
        }
        // 复制、清除一类小动作使用静默样式，不与主操作争夺注意力。
        internal static Button Quiet(string label,Action click) {
            var b=new Button {Content=label};Ref(b,FrameworkElement.StyleProperty,"QuietButton");
            b.Click+=delegate{click();};return b;
        }
        internal static void Active(Button b,bool active) {
            Ref(b,Control.BackgroundProperty,active?"AccentBrush":"SurfaceBrush");
            Ref(b,Control.ForegroundProperty,active?"OnAccentBrush":"InkBrush");
            Ref(b,Control.BorderBrushProperty,active?"AccentBrush":"LineBrush");
        }
        internal static void Menu(Button anchor,IEnumerable<KeyValuePair<string,Action>> items) {
            var menu=new ContextMenu{PlacementTarget=anchor,Placement=PlacementMode.Bottom};
            foreach(var pair in items){var act=pair.Value;var item=new MenuItem{Header=pair.Key};item.Click+=delegate{act();};menu.Items.Add(item);}
            menu.IsOpen=true;
        }
        internal static void Copy(string value){if(string.IsNullOrEmpty(value))return;try{Clipboard.SetText(value);}catch{}}
    }
    internal sealed class Browser {
        // 色卡模板较重（约 15 毫秒一张），先渲染一屏，滚到底部再续载。
        const int PageSize=24;
        int shown;
        bool scrollerHooked,loading;
        List<Hit> found=new List<Hit>();
        readonly System.Collections.ObjectModel.ObservableCollection<Hit> items=new System.Collections.ObjectModel.ObservableCollection<Hit>();
        internal readonly Grid Root=(Grid)UI.Load("Browser.xaml");
        internal readonly TextBox Query;
        internal readonly ListBox Results;
        internal readonly UniformGrid Families;
        readonly PaletteState state;
        readonly bool compact;
        readonly Button cn,jp,filter,clear,clearQuery,more;
        readonly TextBlock status,hint,empty,moreText;
        readonly Border moreBar;
        readonly ScrollViewer home;
        int module=-1;
        List<Hit> lastAiHits;
        string lastFamily,lastQuery,statusText="";
        Border currentOverlay;
        DispatcherTimer flashTimer;
        static readonly int[] Anchors={0xd14b29,0xeb872f,0xc22b42,0xe0b832,0x4d964e,0x268f98,0x3863a0,0x864e96,0x232124,0xf4f0e7,0x89898a,0x825534,0xe49cab};
        internal Browser(PaletteState model,bool small,Action onPick) {
            state=model;compact=small;
            cn=Get<Button>("Chinese");jp=Get<Button>("Japanese");filter=Get<Button>("Filter");clear=Get<Button>("Clear");clearQuery=Get<Button>("ClearQuery");more=Get<Button>("More");
            status=Get<TextBlock>("Status");hint=Get<TextBlock>("Hint");empty=Get<TextBlock>("Empty");moreText=Get<TextBlock>("MoreText");moreBar=Get<Border>("MoreBar");
            Query=Get<TextBox>("Query");Results=Get<ListBox>("Results");Families=Get<UniformGrid>("Families");home=Get<ScrollViewer>("Home");
            Results.ItemTemplate=(DataTemplate)Root.Resources[compact?"CardCompact":"CardWide"];
            Results.ItemsSource=items;
            Results.SizeChanged+=delegate{HookScroller();};
            // 色系入口的列数随面板宽度变化；悬浮面板更窄，因此用更小的最小宽度。
            Families.SetBinding(UniformGrid.ColumnsProperty,new Binding("ViewportWidth"){
                RelativeSource=new RelativeSource(RelativeSourceMode.FindAncestor,typeof(ScrollViewer),1),
                Converter=new ColumnsConverter(),ConverterParameter=compact?"150":"190"});
            cn.Content=ModuleLabel(0);jp.Content=ModuleLabel(1);
            cn.Click+=delegate{state.SetModule(0);};jp.Click+=delegate{state.SetModule(1);};
            clear.Click+=delegate{state.Reset();};
            clearQuery.Click+=delegate{Query.Text="";Query.Focus();};
            more.Click+=delegate{More();};
            filter.Click+=delegate{
                var options=new List<KeyValuePair<string,Action>>{new KeyValuePair<string,Action>("不限色系",()=>state.SetFilter(null))};
                foreach(var f in Catalog.Families){string family=f;if(state.Current.colors.Any(c=>c.Family==family))options.Add(new KeyValuePair<string,Action>(family+"色系",()=>state.SetFilter(family)));}
                UI.Menu(filter,options);
            };
            Query.TextChanged+=delegate{state.SetQuery(Query.Text);};
            Query.PreviewKeyDown+=delegate(object s,KeyEventArgs e){if(e.Key==Key.Down && Results.Items.Count>0){Results.SelectedIndex=0;Results.Focus();Results.UpdateLayout();var item=Results.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem;if(item!=null)item.Focus();e.Handled=true;}};
            Results.PreviewMouseMove+=delegate(object s,MouseEventArgs e){Hover(e.OriginalSource as DependencyObject);};
            Results.MouseLeave+=delegate{Hover(null);};
            Results.PreviewMouseLeftButtonUp+=delegate(object s,MouseButtonEventArgs e){
                var source=e.OriginalSource as DependencyObject;
                var zone=FindCopyZone(source);
                if(zone!=null){
                    var owner=ItemsControl.ContainerFromElement(Results,source) as ListBoxItem;
                    var target=owner==null?null:owner.Content as Hit;
                    if(target!=null&&CopyZone(target,(string)zone.Tag)){e.Handled=true;return;}
                }
                var item=ItemsControl.ContainerFromElement(Results,source) as ListBoxItem;
                if(item!=null)Choose(item.Content as Hit,onPick);
            };
            Results.PreviewKeyDown+=delegate(object s,KeyEventArgs e){if(e.Key==Key.Enter){Choose(Results.SelectedItem as Hit,onPick);e.Handled=true;}};
            state.Changed+=Refresh;state.Changed+=Mark;Refresh();Mark();
        }
        T Get<T>(string id) where T:FrameworkElement{return (T)Root.FindName(id);}
        void Choose(Hit hit,Action onPick){if(hit!=null){state.Pick(hit.Color);onPick();}}
        // 主窗口入口带上色数，悬浮面板空间有限只留名称。
        string ModuleLabel(int index){var c=state.Library.collections[index];return compact?c.title:c.title+" · "+c.colors.Count;}
        // 列表 Tag 记录最近一次确认色，色卡据此盖「已选」印记；键盘焦点仍由列表自身维护。
        void Mark(){Results.Tag=state.Selected==null?"":state.Selected.id;}
        // 悬停大色块时显示数值层，与参考站点一致；色样本身不叠加任何文字。
        void Hover(DependencyObject source) {
            Border overlay=null;
            var block=FindTagged(source,"block") as Border;
            if(block!=null)overlay=FindDescendant(block,"overlay") as Border;
            if(overlay==currentOverlay)return;
            if(currentOverlay!=null)currentOverlay.Visibility=Visibility.Collapsed;
            currentOverlay=overlay;
            if(currentOverlay!=null)currentOverlay.Visibility=Visibility.Visible;
        }
        static FrameworkElement FindTagged(DependencyObject start,string tag) {
            while(start!=null){
                var element=start as FrameworkElement;
                if(element!=null&&tag==element.Tag as string)return element;
                start=VisualTreeHelper.GetParent(start);
            }
            return null;
        }
        static FrameworkElement FindDescendant(DependencyObject root,string tag) {
            int count=VisualTreeHelper.GetChildrenCount(root);
            for(int i=0;i<count;i++){
                var child=VisualTreeHelper.GetChild(root,i);
                var element=child as FrameworkElement;
                if(element!=null&&tag==element.Tag as string)return element;
                var found=FindDescendant(child,tag);
                if(found!=null)return found;
            }
            return null;
        }
        static FrameworkElement FindCopyZone(DependencyObject start) {
            while(start!=null){
                var element=start as FrameworkElement;
                var tag=element==null?null:element.Tag as string;
                if(tag!=null&&tag.StartsWith("copy:",StringComparison.Ordinal))return element;
                start=VisualTreeHelper.GetParent(start);
            }
            return null;
        }
        // 色卡上的可复制区域：数值行、单个通道环、色阶格。复制后不改变选色。
        bool CopyZone(Hit hit,string tag) {
            string value=null;
            if(tag=="copy:hex")value=hit.HexLabel;
            else if(tag=="copy:rgb")value=string.Join(", ",hit.Color.rgb);
            else if(tag=="copy:cmyk")value=string.Join(", ",hit.Color.cmyk);
            else if(tag.StartsWith("copy:shade:",StringComparison.Ordinal)){
                string hex;
                if(hit.Color.shades.TryGetValue(tag.Substring("copy:shade:".Length),out hex))value=hex.ToUpperInvariant();
            } else {
                int index;
                if(int.TryParse(tag.Substring(5),out index)&&index>=0&&index<hit.Color.cmyk.Length)value=hit.Color.cmyk[index].ToString(CultureInfo.InvariantCulture);
            }
            if(value==null)return false;
            UI.Copy(value);Flash("已复制 "+value);
            return true;
        }
        void Flash(string message) {
            status.Text=message;
            if(flashTimer==null){
                flashTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1400)};
                flashTimer.Tick+=delegate{flashTimer.Stop();status.Text=statusText;};
            }
            flashTimer.Stop();flashTimer.Start();
        }
        internal void Refresh() {
            if(module==state.Module && lastFamily==state.Family && lastQuery==state.Query && lastAiHits==state.AiHits)return;
            lastAiHits=state.AiHits;
            bool changedModule=module!=state.Module;module=state.Module;lastFamily=state.Family;lastQuery=state.Query;
            if(Query.Text!=state.Query)Query.Text=state.Query;
            hint.Visibility=Query.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            clearQuery.Visibility=state.Query.Length>0?Visibility.Visible:Visibility.Collapsed;
            UI.Active(cn,module==0);UI.Active(jp,module==1);
            filter.Content=(state.Family??"筛选")+" ▾";
            if(changedModule)BuildFamilies();
            bool initial=state.IsHome;
            home.Visibility=initial?Visibility.Visible:Visibility.Collapsed;
            clear.Visibility=initial?Visibility.Collapsed:Visibility.Visible;
            Results.Visibility=initial?Visibility.Collapsed:Visibility.Visible;
            shown=PageSize;
            Render();
        }
        // 候选来自检索结果；只渲染前 shown 张，其余保留在总数里，滚到底部或点按钮再追加。
        void Render() {
            bool initial=state.IsHome;
            found=state.AiHits ?? (initial?new List<Hit>():Search.Find(state.Current,state.Family,state.Query));
            empty.Text=state.AiHits==null?"未找到颜色。可修改关键词或重置筛选。":"当前范围内没有合适的推荐，可调整描述或筛选条件。";
            shown=Math.Min(PageSize,found.Count);
            items.Clear();
            for(int i=0;i<shown;i++)items.Add(found[i]);
            if(shown>0)Results.ScrollIntoView(items[0]);
            empty.Visibility=!initial && found.Count==0?Visibility.Visible:Visibility.Collapsed;
            UpdateStatus();
        }
        void More() {
            if(loading||shown>=found.Count)return;
            loading=true;
            int next=Math.Min(shown+PageSize,found.Count);
            for(int i=shown;i<next;i++)items.Add(found[i]);
            shown=next;loading=false;
            UpdateStatus();
        }
        void UpdateStatus() {
            bool initial=state.IsHome;
            int total=found.Count;
            moreBar.Visibility=!initial && total>shown?Visibility.Visible:Visibility.Collapsed;
            moreText.Text=total>shown?"共 "+total+" 项，已显示 "+shown+" 项":"";
            statusText=initial?"基础色系  ·  "+state.Current.colors.Count+" 种传统色"
                :(state.Family==null?state.Current.title:state.Family+"色系")+"  ·  "+total+" 个候选";
            if(state.AiHits!=null)statusText="AI 推荐 · "+state.Current.title+" · "+total+" 个候选";
            status.Text=statusText;
        }
        // 列表第一次可见后挂上滚动事件，接近底部时自动续载下一批色卡。
        void HookScroller() {
            if(scrollerHooked)return;
            var viewer=FindScroller(Results);
            if(viewer==null)return;
            scrollerHooked=true;
            viewer.ScrollChanged+=delegate(object s,ScrollChangedEventArgs e){
                // 只在用户向下滚动时续载，避免内容变化触发的滚动事件造成连锁加载。
                if(e.VerticalChange>0&&e.ExtentHeight>0&&e.VerticalOffset+e.ViewportHeight>e.ExtentHeight-160)More();
            };
        }
        static ScrollViewer FindScroller(DependencyObject root) {
            int count=VisualTreeHelper.GetChildrenCount(root);
            for(int i=0;i<count;i++){
                var child=VisualTreeHelper.GetChild(root,i);
                if(child is ScrollViewer)return (ScrollViewer)child;
                var found=FindScroller(child);
                if(found!=null)return found;
            }
            return null;
        }
        void BuildFamilies() {
            Families.Children.Clear();
            for(int i=0;i<Catalog.Families.Length;i++){
                string family=Catalog.Families[i];
                var group=state.Current.colors.Where(c=>c.Family==family).ToArray();
                if(group.Length==0)continue;
                int anchor=Anchors[i];
                var reference=PerceptualColor.FromRgb(anchor>>16,(anchor>>8)&255,anchor&255);
                var example=group.OrderBy(c=>c.Tone.DistanceSquared(reference)).First();
                var b=UI.Tile("",()=>state.SetFilter(family));
                b.ToolTip=family+"色系 · "+group.Length+" 种 · 代表色 "+example.name;
                AutomationProperties.SetName(b,(string)b.ToolTip);
                var stack=new StackPanel();
                // 光谱条：按明度从浅到深取样，一眼看出该色系的可用范围。
                var ordered=group.OrderByDescending(c=>c.Tone.Lightness).ToArray();
                int steps=Math.Min(compact?8:12,ordered.Length);
                var strip=new Grid{Height=compact?34:56};
                for(int s=0;s<steps;s++){
                    strip.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
                    int index=steps==1?0:(int)Math.Round(s*(ordered.Length-1)/(double)(steps-1));
                    var cell=new Border{Background=ordered[index].Brush};
                    Grid.SetColumn(cell,s);strip.Children.Add(cell);
                }
                var band=new Border{Child=strip,BorderThickness=new Thickness(1)};
                UI.Ref(band,Border.CornerRadiusProperty,"BlockRadius");UI.Ref(band,Border.BorderBrushProperty,"LineBrush");
                stack.Children.Add(band);
                var row=new DockPanel{Margin=new Thickness(1,compact?5:8,1,0)};
                var count=UI.Text(group.Length.ToString(),compact?11:12,"MutedBrush");
                UI.Ref(count,TextBlock.FontFamilyProperty,"MonoFace");
                DockPanel.SetDock(count,Dock.Right);row.Children.Add(count);
                var name=UI.Text(family,compact?14:17,"InkBrush");
                UI.Ref(name,TextBlock.FontFamilyProperty,"TitleFace");
                row.Children.Add(name);stack.Children.Add(row);b.Content=stack;Families.Children.Add(b);
            }
        }
    }
}
