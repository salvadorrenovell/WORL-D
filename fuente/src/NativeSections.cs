using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using UI=System.Windows;
using W=System.Windows.Controls;
using WpfInput=System.Windows.Input;
using Media=System.Windows.Media;

namespace WorldDesktop {
// One selection model and one sizing policy for the ribbon and the inspector.
// All WPF types stay in WindowsSections so the accessibility fallback runs on Mono.
internal sealed class SectionStrip : Panel {
    internal readonly string[] Names;
    readonly bool ribbon;
    readonly ToolTip tips=new ToolTip();
    int index=-1;
    internal event EventHandler SelectedIndexChanged;
    Action<int> select,focus;
    Action<int,int> arrange;
    Action verify;
    internal int SelectedIndex {
        get{return index;}
        set{
            if(value<0||value>=Names.Length||index==value)return;
            index=value;select(value);
            if(SelectedIndexChanged!=null)SelectedIndexChanged(this,EventArgs.Empty);
        }
    }
    internal SectionStrip(string[] names,bool wide,int initial){
        Names=names;ribbon=wide;DoubleBuffered=true;
        AccessibleName=wide?Locale.T("Secciones de herramientas"):Locale.T("Sección del inspector");
        BackColor=Surface.Mist;
        if(!wide)Dock=DockStyle.Top;
        if(Input.Native){
            var host=WindowsSections.Create(names,AccessibleName,i=>SelectedIndex=i,MoveBy,
                out select,out focus,out arrange,out verify);
            Controls.Add(host);
        }else{
            var buttons=new RibbonTab[names.Length];
            for(int i=0;i<names.Length;i++){
                int pos=i;
                var tab=new RibbonTab{Text=names[i],AccessibleName=names[i],Appearance=Appearance.Button,
                    TextAlign=ContentAlignment.MiddleCenter,FlatStyle=FlatStyle.Flat,AutoSize=false};
                if(SystemInformation.HighContrast)tab.FlatStyle=FlatStyle.System;
                tab.CheckedChanged+=(s,e)=>{if(tab.Checked)SelectedIndex=pos;};
                tab.KeyDown+=(s,e)=>{
                    if(e.KeyCode!=Keys.Left&&e.KeyCode!=Keys.Right)return;
                    e.SuppressKeyPress=true;MoveBy(e.KeyCode==Keys.Left?-1:1);
                };
                buttons[i]=tab;Controls.Add(tab);tips.SetToolTip(tab,names[i]);
            }
            select=i=>{buttons[i].Checked=true;for(int j=0;j<buttons.Length;j++)buttons[j].TabStop=i==j;};
            focus=i=>buttons[i].Focus();
            arrange=(cols,row)=>{
                int width=Math.Max(0,ClientSize.Width-4);
                for(int i=0;i<buttons.Length;i++){
                    int col=i%cols,x=width*col/cols;
                    buttons[i].SetBounds(3+x,3+i/cols*row,Math.Max(1,width*(col+1)/cols-x-2),row-2);
                }
            };
            verify=()=>{if(buttons.Any(b=>!ClientRectangle.Contains(b.Bounds)||TextRenderer.MeasureText(b.Text,b.Font).Width>b.Width))throw new InvalidOperationException(AccessibleName);};
        }
        SelectedIndex=Math.Max(initial,0);PerformLayout();
    }
    internal static void VerifyMatrix(){
        string original=Locale.Code;
        try{
            using(var window=new Form{StartPosition=FormStartPosition.CenterScreen,ClientSize=new Size(700,400),ShowInTaskbar=false}){
                window.Show();Application.DoEvents();
                foreach(string code in new[]{"es","en","fr","it","hi","ja","zh-Hans","zh-Hant"}){
                    Locale.Use(code);
                    foreach(bool wide in new[]{true,false}){
                        var captions=wide?new[]{"Edición","Estilo","Fuente","Composición","Vista","Revisión"}:new[]{"Capítulo","Referencias","Notas","Revisión"};
                        using(var strip=new SectionStrip(captions.Select(c=>Locale.T(c)).ToArray(),wide,0)){
                            strip.Dock=DockStyle.None;window.Controls.Add(strip);
                            foreach(int size in new[]{10,14,18})using(var font=new Font("Segoe UI",size)){
                                strip.Font=font;
                                foreach(int logical in wide?new[]{480,760,1260}:new[]{240,355,560}){
                                    int width=(int)Math.Round(logical*font.Height/17.0);
                                    strip.SetBounds(0,0,width,strip.RequiredHeight(width));strip.PerformLayout();
                                    strip.SelectedIndex=(strip.SelectedIndex+1)%captions.Length;
                                    Application.DoEvents();strip.Verify();
                                }
                                strip.Font=window.Font;
                            }
                            window.Controls.Remove(strip);
                        }
                    }
                }
            }
        }finally{Locale.Use(original);}
    }
    internal void Verify(){verify();}
    internal void FocusActive(){focus(index);}
    internal void MoveBy(int direction){SelectedIndex=(index+direction+Names.Length)%Names.Length;FocusActive();}
    int Columns(int width){
        int longest=Names.Max(n=>TextRenderer.MeasureText(n,Font).Width)+Math.Max(14,Font.Height);
        int fit=Math.Max(1,(width-4)/longest);
        return fit>=Names.Length?Names.Length:ribbon&&fit>=3?3:fit>=2?2:1;
    }
    int RowHeight{get{return Math.Max(ribbon?40:34,Font.Height+(ribbon?20:16));}}
    internal int RequiredHeight(int width){return 4+RowHeight*(Names.Length/Columns(width));}
    protected override void OnLayout(LayoutEventArgs e){
        base.OnLayout(e);if(arrange==null||ClientSize.Width<10)return;
        int cols=Columns(ClientSize.Width),row=RowHeight;
        if(!ribbon&&Height!=4+row*(Names.Length/cols))Height=4+row*(Names.Length/cols);
        arrange(cols,row);
    }
    protected override void Dispose(bool disposing){if(disposing)tips.Dispose();base.Dispose(disposing);}
}

internal static class WindowsSections {
    internal static Control Create(string[] names,string title,Action<int> change,Action<int> move,
        out Action<int> select,out Action<int> focus,out Action<int,int> arrange,out Action verify){
        var grid=new W.Primitives.UniformGrid{Columns=names.Length,Background=BookGallery.Brush(Surface.Mist),
            UseLayoutRounding=true,SnapsToDevicePixels=true};
        UI.Automation.AutomationProperties.SetName(grid,title);
        var buttons=new W.RadioButton[names.Length];
        var cells=new W.Border[names.Length];
        var labels=new W.TextBlock[names.Length];
        var accent=new W.Border[names.Length];
        var template=new W.ControlTemplate(typeof(W.RadioButton));
        var presenter=new UI.FrameworkElementFactory(typeof(W.ContentPresenter));
        presenter.SetValue(UI.FrameworkElement.HorizontalAlignmentProperty,UI.HorizontalAlignment.Stretch);
        presenter.SetValue(UI.FrameworkElement.VerticalAlignmentProperty,UI.VerticalAlignment.Stretch);
        template.VisualTree=presenter;
        var active=BookGallery.Brush(Surface.Active);var hover=BookGallery.Brush(Surface.Tint);
        var ink=BookGallery.Brush(Surface.Ink);var gold=BookGallery.Brush(Surface.Canary);
        Action<int> paint=i=>{
            var b=buttons[i];bool on=b.IsChecked==true;
            cells[i].Background=on?active:b.IsMouseOver?hover:Media.Brushes.Transparent;
            cells[i].BorderBrush=b.IsKeyboardFocused?(on?gold:active):Media.Brushes.Transparent;
            labels[i].Foreground=on?Media.Brushes.White:ink;
            labels[i].FontWeight=on?UI.FontWeights.SemiBold:UI.FontWeights.Normal;
            accent[i].Visibility=on?UI.Visibility.Visible:UI.Visibility.Hidden;
        };
        for(int i=0;i<names.Length;i++){
            int pos=i;
            var b=buttons[i]=new W.RadioButton{Template=template,Cursor=WpfInput.Cursors.Hand,
                Margin=new UI.Thickness(2),ToolTip=names[i],FocusVisualStyle=null};
            UI.Automation.AutomationProperties.SetName(b,names[i]);
            var content=new W.Grid();
            var label=labels[i]=new W.TextBlock{Text=names[i],FontFamily=new Media.FontFamily("Segoe UI"),
                FontSize=14,TextTrimming=UI.TextTrimming.CharacterEllipsis,TextAlignment=UI.TextAlignment.Center,
                VerticalAlignment=UI.VerticalAlignment.Center,Margin=new UI.Thickness(4,0,4,2)};
            var line=accent[i]=new W.Border{Background=gold,Height=3,CornerRadius=new UI.CornerRadius(2),
                VerticalAlignment=UI.VerticalAlignment.Bottom,Margin=new UI.Thickness(10,0,10,1)};
            content.Children.Add(label);content.Children.Add(line);
            b.Content=cells[i]=new W.Border{Child=content,CornerRadius=new UI.CornerRadius(7),BorderThickness=new UI.Thickness(1)};
            b.Checked+=(s,e)=>{change(pos);paint(pos);};b.Unchecked+=(s,e)=>paint(pos);
            b.MouseEnter+=(s,e)=>paint(pos);b.MouseLeave+=(s,e)=>paint(pos);
            b.GotKeyboardFocus+=(s,e)=>paint(pos);b.LostKeyboardFocus+=(s,e)=>paint(pos);
            b.PreviewKeyDown+=(s,e)=>{
                if(e.Key==WpfInput.Key.Left||e.Key==WpfInput.Key.Right){e.Handled=true;move(e.Key==WpfInput.Key.Left?-1:1);}
                else if(e.Key==WpfInput.Key.Home||e.Key==WpfInput.Key.End){
                    e.Handled=true;int next=e.Key==WpfInput.Key.Home?0:names.Length-1;change(next);buttons[next].Focus();
                }
            };
            grid.Children.Add(b);paint(i);
        }
        select=i=>{for(int j=0;j<buttons.Length;j++){buttons[j].IsTabStop=i==j;buttons[j].IsChecked=i==j;}};
        focus=i=>buttons[i].Focus();
        arrange=(cols,row)=>grid.Columns=cols;
        verify=()=>{
            grid.UpdateLayout();
            if(buttons.Count(b=>b.IsChecked==true)!=1)throw new InvalidOperationException(title);
            foreach(var t in labels){
                if(t.ActualWidth<=0||t.ActualHeight<=0)throw new InvalidOperationException(title+" / "+t.Text);
                var probe=new W.TextBlock{Text=t.Text,FontFamily=t.FontFamily,FontSize=t.FontSize,FontWeight=t.FontWeight};
                probe.Measure(new UI.Size(double.PositiveInfinity,double.PositiveInfinity));
                if(probe.DesiredSize.Width>t.ActualWidth+1||probe.DesiredSize.Height>t.ActualHeight+1)
                    throw new InvalidOperationException(title+" / "+t.Text+" (DPI)");
            }
        };
        return new System.Windows.Forms.Integration.ElementHost{Dock=DockStyle.Fill,Child=grid,AccessibleName=title};
    }
}
}

namespace WorldDesktop {
using Host=System.Windows.Forms.Integration.ElementHost;
using PathShape=System.Windows.Shapes.Path;
using System.Collections.Generic;
internal partial class Studio {
    // All icons use the same 24-unit coordinate system and remain vector paths at every DPI.
    static PathShape DesktopIcon(string key,int size){
        string path;
        switch(key){
            case "Manuscrito":path="M5,3 H15 L19,7 V21 H5 Z M15,3 V7 H19 M8,11 H16 M8,15 H14";break;
            case "Universo":path="M12,2 A10,10 0 1 1 11.99,2 M2,12 H22 M12,2 C5,8 5,16 12,22 C19,16 19,8 12,2";break;
            case "Mapa":path="M6,8 A3,3 0 1 1 6,2 A3,3 0 1 1 6,8 M6,22 A3,3 0 1 1 6,16 A3,3 0 1 1 6,22 M18,15 A3,3 0 1 1 18,9 A3,3 0 1 1 18,15 M9,6 L15,10 M9,18 L15,14";break;
            case "Cronología":path="M3,5 H21 V21 H3 Z M3,10 H21 M8,3 V7 M16,3 V7 M7,15 H12";break;
            case "Tipos":path="M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H21 V21 H14 Z";break;
            case "Taller":path="M4,16 L17,3 L21,7 L8,20 L3,21 Z M14,6 L18,10 M12,21 H21";break;
            case "Corcho":path="M3,4 H10 V11 H3 Z M14,4 H21 V15 H14 Z M3,15 H10 V20 H3 Z M14,20 H21";break;
            case "Panel":path="M2,4 H22 V20 H2 Z M9,4 V20";break;
            case "Guardar":path="M4,3 H17 L21,7 V21 H4 Z M8,3 V9 H16 V3 M8,21 V14 H17 V21";break;
            case "Biblioteca":path="M3,4 H8 V20 H3 Z M11,4 H14 V20 H11 Z M17,5 L21,20";break;
            default:path="M10,3 A7,7 0 1 1 9.99,3 M15,15 L21,21";break;
        }
        var geometry=Media.Geometry.Parse(path);geometry.Freeze();
        return new PathShape{Data=geometry,Width=size,Height=size,StrokeThickness=1.65,
            Stretch=Media.Stretch.Uniform,StrokeLineJoin=Media.PenLineJoin.Round,
            StrokeStartLineCap=Media.PenLineCap.Round,StrokeEndLineCap=Media.PenLineCap.Round};
    }
    static W.TextBlock Caption(string value,int size,Color color){
        var label=BookGallery.Label(value,size,color);label.TextWrapping=UI.TextWrapping.NoWrap;
        label.Margin=new UI.Thickness(0);label.TextTrimming=UI.TextTrimming.CharacterEllipsis;
        label.VerticalAlignment=UI.VerticalAlignment.Center;return label;
    }
    void InstallDesktop(){
        var dark=BookGallery.Brush(Surface.Dark);var ink=BookGallery.Brush(Surface.ChromeInk);
        var highlight=BookGallery.Brush(Surface.Canary);var active=BookGallery.Brush(Surface.Active);
        var over=BookGallery.Brush(Surface.ChromeHover);
        var updates=new List<Action>();var checks=new List<Action>();
        var bar=new W.DockPanel{Background=dark,LastChildFill=true,UseLayoutRounding=true};
        var stack=new W.StackPanel{Margin=new UI.Thickness(6,10,6,8)};
        var side=new W.ScrollViewer{Content=stack,Background=dark,VerticalScrollBarVisibility=W.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=W.ScrollBarVisibility.Disabled,UseLayoutRounding=true};
        var template=new W.ControlTemplate(typeof(W.Button));
        var presenter=new UI.FrameworkElementFactory(typeof(W.ContentPresenter));
        presenter.SetValue(UI.FrameworkElement.HorizontalAlignmentProperty,UI.HorizontalAlignment.Stretch);
        presenter.SetValue(UI.FrameworkElement.VerticalAlignmentProperty,UI.VerticalAlignment.Stretch);
        template.VisualTree=presenter;
        bool compact=false,icons=false;
        Func<ToolStripButton,string,bool,W.Button> make=(item,key,vertical)=>{
            bool search=item==menuSearch;
            var icon=DesktopIcon(key,vertical?21:17);
            var label=Caption(item.Text,vertical?12:13,Surface.ChromeInk);
            label.TextAlignment=UI.TextAlignment.Center;
            var panel=new W.DockPanel{LastChildFill=true,VerticalAlignment=UI.VerticalAlignment.Center,
                HorizontalAlignment=UI.HorizontalAlignment.Center};
            W.DockPanel.SetDock(icon,vertical?W.Dock.Top:W.Dock.Left);
            panel.Children.Add(icon);panel.Children.Add(label);
            var edge=new W.Border{Background=highlight,CornerRadius=new UI.CornerRadius(2),Width=3,
                HorizontalAlignment=UI.HorizontalAlignment.Left,Margin=new UI.Thickness(0,6,0,6)};
            var grid=new W.Grid();grid.Children.Add(panel);grid.Children.Add(edge);
            var frame=new W.Border{Child=grid,CornerRadius=new UI.CornerRadius(7),BorderThickness=new UI.Thickness(1)};
            var button=new W.Button{Template=template,Content=frame,Cursor=WpfInput.Cursors.Hand,FocusVisualStyle=null,
                MinWidth=vertical?0:38,MinHeight=vertical?44:32,Margin=new UI.Thickness(2,3,2,3)};
            Action paint=()=>{
                bool selected=item.Checked;
                frame.Background=selected?active:button.IsMouseOver||search?over:Media.Brushes.Transparent;
                frame.BorderBrush=button.IsKeyboardFocused?highlight:Media.Brushes.Transparent;
                edge.Visibility=selected?UI.Visibility.Visible:UI.Visibility.Collapsed;
                icon.Stroke=label.Foreground=selected?Media.Brushes.White:ink;
                button.IsEnabled=item.Enabled;button.Opacity=item.Enabled?1:0.6;
            };
            Action sync=()=>{
                bool small=vertical?icons:compact;
                button.Visibility=item.Available?UI.Visibility.Visible:UI.Visibility.Collapsed;
                label.Visibility=small?UI.Visibility.Collapsed:UI.Visibility.Visible;
                icon.Margin=small?new UI.Thickness(0):vertical?new UI.Thickness(0,8,0,4):new UI.Thickness(9,0,6,0);
                label.Margin=vertical?new UI.Thickness(4,0,4,8):new UI.Thickness(0,0,9,0);
                button.ToolTip=String.IsNullOrEmpty(item.ToolTipText)?item.Text:item.ToolTipText;
                UI.Automation.AutomationProperties.SetName(button,item.AccessibleName??item.Text);
                paint();
            };
            button.MouseEnter+=(s,e)=>paint();button.MouseLeave+=(s,e)=>paint();
            button.GotKeyboardFocus+=(s,e)=>paint();button.LostKeyboardFocus+=(s,e)=>paint();
            item.CheckedChanged+=(s,e)=>paint();item.EnabledChanged+=(s,e)=>paint();
            button.Click+=(s,e)=>{
                if(!item.Available||!item.Enabled)return;
                if(item==menuSearch)Safe(CommandPalette);
                else if(item==navigatorButton)Safe(ToggleNavigator);
                else if(item==quickSave)Safe(()=>Save(false));
                else if(!vertical&&key=="Biblioteca")Safe(ReturnToLibrary);
                else if(!vertical)Safe(SearchProject);
                else if(key=="Corcho")Safe(OpenStoryBoard);
                else if(key=="Taller")Safe(()=>Workshop(false));
                else Safe(()=>Switch(key));
            };
            checks.Add(()=>{
                if(!item.Available)return;
                if(!button.IsVisible||button.ActualWidth<28||button.ActualHeight<25||button.IsEnabled!=item.Enabled)
                    throw new InvalidOperationException("WPF / "+item.Text);
            });
            updates.Add(sync);sync();return button;
        };
        var areas=new[]{"Manuscrito","Universo","Mapa","Cronología","Tipos","Taller","Corcho"};
        var sections=rail.Items.OfType<ToolStripButton>().ToArray();
        for(int i=0;i<sections.Length;i++){
            if(i==5)stack.Children.Add(new W.Border{Background=over,Height=1,Margin=new UI.Thickness(6,8,6,8)});
            stack.Children.Add(make(sections[i],areas[i],true));
        }
        desktopRail=new Host{Child=side,AccessibleName=rail.AccessibleName,Dock=DockStyle.Left};
        work.Controls.Remove(rail);work.Controls.Add(desktopRail);
        var actions=menu.Items.OfType<ToolStripButton>().ToArray();
        foreach(var item in actions)menu.Items.Remove(item);
        foreach(var item in actions.Where(i=>i!=menuSearch)){
            string key=item==quickSave?"Guardar":item==navigatorButton?"Panel":item==libraryCommand?"Biblioteca":"Buscar";
            var b=make(item,key,false);W.DockPanel.SetDock(b,W.Dock.Right);bar.Children.Add(b);
        }
        var searchBox=make(menuSearch,"Buscar",false);
        searchBox.HorizontalAlignment=UI.HorizontalAlignment.Left;searchBox.MaxWidth=320;
        bar.Children.Add(searchBox);
        int order=Controls.GetChildIndex(menu);
        var top=new Panel{Dock=DockStyle.Top,BackColor=Surface.Dark};
        desktopHeader=new Host{Child=bar,Dock=DockStyle.Fill,AccessibleName="WORL-D"};
        Controls.Remove(menu);menu.Dock=DockStyle.Left;menu.AutoSize=false;
        menu.LayoutStyle=ToolStripLayoutStyle.HorizontalStackWithOverflow;
        top.Controls.Add(desktopHeader);top.Controls.Add(menu);Controls.Add(top);Controls.SetChildIndex(top,order);
        var state=Caption(status.Text,12,Surface.ChromeInk);
        var footer=new W.Border{Background=dark,Child=state,Padding=new UI.Thickness(8,0,8,0)};
        status.Controls.Add(new Host{Child=footer,Dock=DockStyle.Fill,TabStop=false});
        status.TextChanged+=(s,e)=>{state.Text=status.Text;state.ToolTip=status.Text;};
        refreshDesktop=()=>{foreach(var update in updates)update();};
        setDesktopSize=(tight,narrow)=>{
            top.Height=Math.Max(NavigatorPixels(50),menu.Items[0].GetPreferredSize(Size.Empty).Height+menu.Padding.Vertical+menu.Items[0].Margin.Vertical+4);
            menu.Width=menu.Items[0].GetPreferredSize(Size.Empty).Width+menu.Padding.Horizontal+menu.Items[0].Margin.Horizontal+NavigatorPixels(12);
            int needed=actions.Sum(a=>TextRenderer.MeasureText(a.Text,Font).Width+NavigatorPixels(56));
            compact=tight||ClientSize.Width-menu.Width<needed;
            icons=narrow||ClientSize.Height<NavigatorPixels(680);
            int width=sections.Max(a=>TextRenderer.MeasureText(a.Text,Font).Width)+NavigatorPixels(34);
            desktopRail.Width=icons?NavigatorPixels(70):Math.Max(NavigatorPixels(112),width);
            refreshDesktop();
        };
        verifyDesktop=()=>{
            bar.UpdateLayout();stack.UpdateLayout();
            if(menu.Items[0].Placement!=ToolStripItemPlacement.Main)throw new InvalidOperationException("WORL-D / menu");
            foreach(var check in checks)check();
            WindowsPalette(true);
        };
        Disposed+=(s,e)=>{rail.Dispose();foreach(var action in actions)action.Dispose();};
    }
}
}

namespace WorldDesktop {
internal partial class Studio {
    CommandEntry WindowsPalette(bool inspect=false){
        CommandEntry chosen=null;
        using(var dialog=new Form{Text=Locale.T("Buscar una acción")+"    ·    Ctrl+K",StartPosition=FormStartPosition.CenterParent,
            Font=Font,MinimumSize=new Size(400,310),BackColor=Surface.Canvas,ShowInTaskbar=false}){
            var bounds=Screen.FromControl(this).WorkingArea;
            dialog.Size=new Size(Math.Min(NavigatorPixels(700),bounds.Width-36),Math.Min(NavigatorPixels(530),bounds.Height-42));
            var root=new W.DockPanel{Background=BookGallery.Brush(Surface.Canvas),Margin=new UI.Thickness(14),UseLayoutRounding=true};
            var field=new W.TextBox{FontSize=17,VerticalContentAlignment=UI.VerticalAlignment.Center,BorderThickness=new UI.Thickness(0),
                Background=BookGallery.Brush(Surface.Field),Foreground=BookGallery.Brush(Surface.Ink),CaretBrush=BookGallery.Brush(Surface.Navy),
                Padding=new UI.Thickness(6,7,6,7)};
            UI.Automation.AutomationProperties.SetName(field,Locale.T("Nombre de la acción"));
            var search=DesktopIcon("Buscar",18);search.Stroke=BookGallery.Brush(Surface.Navy);search.Margin=new UI.Thickness(12,0,4,0);
            var prompt=new W.DockPanel();prompt.Children.Add(search);prompt.Children.Add(field);
            var border=new W.Border{Background=field.Background,BorderBrush=BookGallery.Brush(Surface.Active),
                BorderThickness=new UI.Thickness(1.5),CornerRadius=new UI.CornerRadius(8),Child=prompt,Padding=new UI.Thickness(2),Margin=new UI.Thickness(0,0,0,10)};
            W.DockPanel.SetDock(border,W.Dock.Top);root.Children.Add(border);
            var count=Caption("",13,Surface.Muted);count.Margin=new UI.Thickness(6,9,6,0);
            W.DockPanel.SetDock(count,W.Dock.Bottom);root.Children.Add(count);
            var list=new W.ListBox{Background=root.Background,BorderThickness=new UI.Thickness(0),HorizontalContentAlignment=UI.HorizontalAlignment.Stretch};
            UI.Automation.AutomationProperties.SetName(list,Locale.T("Acciones disponibles"));
            W.ScrollViewer.SetHorizontalScrollBarVisibility(list,W.ScrollBarVisibility.Disabled);
            W.ScrollViewer.SetVerticalScrollBarVisibility(list,W.ScrollBarVisibility.Auto);
            root.Children.Add(list);
            var template=new W.ControlTemplate(typeof(W.ListBoxItem));
            var presenter=new UI.FrameworkElementFactory(typeof(W.ContentPresenter));
            presenter.SetValue(UI.FrameworkElement.HorizontalAlignmentProperty,UI.HorizontalAlignment.Stretch);template.VisualTree=presenter;
            var rows=new System.Collections.Generic.Dictionary<CommandEntry,W.ListBoxItem>();
            Func<CommandEntry,W.ListBoxItem> build=entry=>{
                var dock=new W.DockPanel{Margin=new UI.Thickness(12,6,12,6)};
                var shortcut=Caption(entry.KeyName,13,Surface.Navy);shortcut.Margin=new UI.Thickness(10,0,0,0);
                W.DockPanel.SetDock(shortcut,W.Dock.Right);dock.Children.Add(shortcut);
                var group=new W.StackPanel();
                var label=Caption(entry.Label,15,Surface.Ink);label.FontWeight=UI.FontWeights.SemiBold;
                group.Children.Add(label);group.Children.Add(Caption(entry.Section,12,Surface.Muted));dock.Children.Add(group);
                var cell=new W.Border{Child=dock,Background=Media.Brushes.Transparent,CornerRadius=new UI.CornerRadius(7),Margin=new UI.Thickness(0,1,2,1)};
                var row=new W.ListBoxItem{Content=cell,Template=template,Tag=entry,ToolTip=entry.Label};
                UI.Automation.AutomationProperties.SetName(row,entry.Section+" / "+entry.Label+" "+entry.KeyName);
                var tint=BookGallery.Brush(Surface.Tint);var mist=BookGallery.Brush(Surface.Mist);
                Action paint=()=>cell.Background=row.IsSelected?tint:row.IsMouseOver?mist:Media.Brushes.Transparent;
                row.Selected+=(s,e)=>paint();row.Unselected+=(s,e)=>paint();
                row.MouseEnter+=(s,e)=>paint();row.MouseLeave+=(s,e)=>paint();
                row.MouseDoubleClick+=(s,e)=>{chosen=entry;dialog.DialogResult=DialogResult.OK;e.Handled=true;};
                return row;
            };
            Action filter=()=>{
                var items=FilterActions(field.Text);list.Items.Clear();
                foreach(var entry in items){
                    W.ListBoxItem row;
                    if(!rows.TryGetValue(entry,out row))rows.Add(entry,row=build(entry));
                    list.Items.Add(row);
                }
                count.Text=items.Length==0?Locale.T("Sin coincidencias"):Locale.F("{0} acciones",items.Length);
                if(items.Length>0){list.SelectedIndex=0;list.ScrollIntoView(list.SelectedItem);}
            };
            root.PreviewKeyDown+=(s,e)=>{
                if(e.Key==WpfInput.Key.Escape){dialog.DialogResult=DialogResult.Cancel;e.Handled=true;return;}
                if(list.SelectedIndex<0)return;
                if(e.Key==WpfInput.Key.Enter){
                    chosen=(CommandEntry)((W.ListBoxItem)list.SelectedItem).Tag;dialog.DialogResult=DialogResult.OK;e.Handled=true;return;
                }
                int delta=e.Key==WpfInput.Key.Down?1:e.Key==WpfInput.Key.Up?-1:e.Key==WpfInput.Key.PageDown?7:e.Key==WpfInput.Key.PageUp?-7:0;
                if(delta==0)return;
                list.SelectedIndex=Math.Max(0,Math.Min(list.Items.Count-1,list.SelectedIndex+delta));
                list.ScrollIntoView(list.SelectedItem);e.Handled=true;
            };
            field.TextChanged+=(s,e)=>filter();
            var host=new System.Windows.Forms.Integration.ElementHost{Dock=DockStyle.Fill,Child=root,BackColor=Surface.Canvas};
            Exception fault=null;
            dialog.Controls.Add(host);dialog.Shown+=(s,e)=>{
                try{
                    filter();host.Focus();field.Focus();
                    if(inspect){
                        field.Text="9xx946a000";
                        if(list.Items.Count!=0)throw new InvalidOperationException("Ctrl+K / empty");
                        field.Text=new KeysConverter().ConvertToString(Keys.Control|Keys.J);
                        root.UpdateLayout();
                        var first=list.SelectedItem as W.ListBoxItem;
                        if(first==null||((CommandEntry)first.Tag).Shortcut!=(Keys.Control|Keys.J)||list.ActualHeight<45)
                            throw new InvalidOperationException("Ctrl+K / Ctrl+J");
                    }
                }catch(Exception error){fault=error;}
                finally{if(inspect||fault!=null)dialog.DialogResult=DialogResult.Cancel;}
            };
            var result=dialog.ShowDialog(this);
            if(fault!=null)throw new InvalidOperationException("Ctrl+K",fault);
            return result==DialogResult.OK?chosen:null;
        }
    }
}
}

namespace WorldDesktop {
using Host=System.Windows.Forms.Integration.ElementHost;
using System.Collections.Generic;
internal abstract class DialogFields {
    internal abstract void Verify();
    internal abstract void TextField(string name,string value,bool multi);
    internal abstract void Options(string key,string[] options,string value);
    internal abstract void Info(string name,string value);
    internal abstract void Reference(string name,string value,Func<string> choose);
    internal abstract Func<int> Days(int mask);
    internal abstract string Get(string name);
    internal abstract void Match(string key,SearchHit hit,bool readOnly);
    internal static DialogFields Create(Form form){return new WindowsFields(form);}
    internal static Item Pick(IWin32Window owner,string title,List<Item> items){return WindowsFields.Choose(owner,title,items);}
    internal static Control Navigation(Form form,ListBox index,Label heading,Panel body,out Action<int> select,out Action focus){
        return WindowsFields.MakeNavigation(form,index,heading,body,out select,out focus);
    }
}
internal sealed class WindowsFields : DialogFields {
    static Media.Brush B(Color color){return BookGallery.Brush(color);}
    static UI.Thickness Gap(double x,double y){return new UI.Thickness(x,y,x,y);}
    static W.TextBlock LabelFor(string title,int size,Color color){
        var label=BookGallery.Label(title,size,color);label.Margin=new UI.Thickness(0);
        label.TextWrapping=UI.TextWrapping.Wrap;return label;
    }
    static void Name(UI.DependencyObject element,string title){UI.Automation.AutomationProperties.SetName(element,title);}
    static W.Button ButtonFor(string title,Action execute,bool primary){
        var text=LabelFor(title,14,primary?Surface.Dark:Surface.Ink);
        text.FontWeight=UI.FontWeights.SemiBold;text.TextAlignment=UI.TextAlignment.Center;
        var tile=new W.Border{Child=text,CornerRadius=new UI.CornerRadius(7),Padding=Gap(16,9),BorderThickness=new UI.Thickness(1)};
        var template=new W.ControlTemplate(typeof(W.Button));
        template.VisualTree=new UI.FrameworkElementFactory(typeof(W.ContentPresenter));
        var button=new W.Button{Template=template,Content=tile,Margin=Gap(4,3),MinWidth=88,Cursor=WpfInput.Cursors.Hand};
        // Gold also needs dark text in the light Sakura chrome.
        if(primary)text.Foreground=B(Color.FromArgb(32,38,51));
        Name(button,title);
        Action paint=()=>{
            tile.Background=B(primary?Surface.Canary:button.IsMouseOver?Surface.Tint:Surface.Canvas);
            tile.BorderBrush=B(button.IsKeyboardFocused||button.IsMouseOver?Surface.Navy:primary?Surface.Canary:Surface.Line);
            button.Opacity=button.IsEnabled?1:0.55;
        };
        button.Click+=(s,e)=>execute();button.GotKeyboardFocus+=(s,e)=>paint();button.LostKeyboardFocus+=(s,e)=>paint();
        button.MouseEnter+=(s,e)=>paint();button.MouseLeave+=(s,e)=>paint();button.IsEnabledChanged+=(s,e)=>paint();paint();
        return button;
    }
    static W.DockPanel Shell(Form form,string action,Action accept,out W.Button ok){
        var root=new W.DockPanel{Background=B(Surface.Canvas),LastChildFill=true,UseLayoutRounding=true};
        var title=LabelFor(form.Text,19,Surface.ChromeInk);title.FontWeight=UI.FontWeights.SemiBold;
        title.MaxHeight=62;title.TextTrimming=UI.TextTrimming.CharacterEllipsis;title.ToolTip=form.Text;
        var top=new W.Border{Background=B(Surface.Dark),Padding=Gap(20,13),Child=title};
        W.DockPanel.SetDock(top,W.Dock.Top);root.Children.Add(top);
        var buttons=new W.WrapPanel{HorizontalAlignment=UI.HorizontalAlignment.Right};
        var cancel=ButtonFor(Locale.T("Cancelar"),()=>form.DialogResult=DialogResult.Cancel,false);
        ok=ButtonFor(action,accept,true);buttons.Children.Add(cancel);buttons.Children.Add(ok);
        var bottom=new W.Border{Child=buttons,Background=B(Surface.Mist),Padding=Gap(12,8)};
        W.DockPanel.SetDock(bottom,W.Dock.Bottom);root.Children.Add(bottom);
        root.KeyDown+=(s,e)=>{
            if(e.Key==WpfInput.Key.Escape){form.DialogResult=DialogResult.Cancel;e.Handled=true;}
            if(e.Key==WpfInput.Key.Enter){
                var box=e.OriginalSource as W.TextBox;
                if(box!=null&&box.AcceptsReturn&&WpfInput.Keyboard.Modifiers!=WpfInput.ModifierKeys.Control)return;
                if(e.OriginalSource is W.Button||e.OriginalSource is W.ComboBox)return;
                accept();e.Handled=true;
            }
        };
        var host=new Host{Dock=DockStyle.Fill,Child=root,BackColor=Surface.Canvas,AccessibleName=form.Text};
        form.Controls.Add(host);
        root.PreviewKeyDown+=(s,e)=>{
            if(e.Key==WpfInput.Key.Enter&&WpfInput.Keyboard.Modifiers==WpfInput.ModifierKeys.Control&&e.OriginalSource is W.TextBox){
                e.Handled=true;accept();
            }
        };
        form.Load+=(s,e)=>{
            var area=Screen.FromControl(form).WorkingArea;
            form.Size=new Size(Math.Min(form.Width,area.Width-16),Math.Min(form.Height,area.Height-16));
        };
        return root;
    }
    static W.TextBox Editor(string value,bool multi,string name){
        var input=new W.TextBox{Text=value,FontSize=15,FontFamily=new Media.FontFamily("Segoe UI"),
            Background=B(Surface.Field),Foreground=B(Surface.Ink),CaretBrush=B(Surface.Navy),
            BorderThickness=new UI.Thickness(0),Padding=Gap(6,6),AcceptsReturn=multi,MinHeight=multi?115:34,
            TextWrapping=multi?UI.TextWrapping.Wrap:UI.TextWrapping.NoWrap,
            VerticalScrollBarVisibility=multi?W.ScrollBarVisibility.Auto:W.ScrollBarVisibility.Hidden};
        if(multi)input.MaxHeight=230;
        Name(input,name);return input;
    }
    static W.Border Frame(W.Control child){
        var border=new W.Border{Child=child,BorderThickness=new UI.Thickness(1.5),CornerRadius=new UI.CornerRadius(7),
            Background=B(Surface.Field),BorderBrush=B(Surface.Line),Padding=Gap(4,2)};
        child.IsKeyboardFocusWithinChanged+=(s,e)=>border.BorderBrush=B(child.IsKeyboardFocusWithin?Surface.Active:Surface.Line);
        return border;
    }
    readonly W.StackPanel fields=new W.StackPanel{Margin=new UI.Thickness(22,4,22,22)};
    readonly Dictionary<string,Func<string>> values=new Dictionary<string,Func<string>>();
    readonly Dictionary<string,W.TextBox> editors=new Dictionary<string,W.TextBox>();
    W.Control first;
    Action onOpen;
    internal WindowsFields(Form form){
        W.Button ok;
        var root=Shell(form,Locale.T("Aceptar"),()=>form.DialogResult=DialogResult.OK,out ok);
        var scroll=new W.ScrollViewer{Content=fields,VerticalScrollBarVisibility=W.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=W.ScrollBarVisibility.Disabled};
        root.Children.Add(scroll);
        form.Shown+=(s,e)=>{if(onOpen!=null)onOpen();else if(first!=null)first.Focus();else ok.Focus();};
    }
    void Add(string name,UI.UIElement content,W.Control editor){
        var label=LabelFor(Locale.T(name),14,Surface.Navy);label.FontWeight=UI.FontWeights.SemiBold;
        label.Margin=new UI.Thickness(0,14,0,5);fields.Children.Add(label);fields.Children.Add(content);
        if(first==null&&editor!=null)first=editor;
    }
    internal override void Verify(){
        fields.UpdateLayout();
        if(editors.Values.Any(t=>t.ActualWidth<40||t.ActualHeight<20)||editors["Sinopsis"].SelectedText!="Río")
            throw new System.IO.InvalidDataException("WPF / Input / "+Locale.Code);
    }
    internal override void TextField(string name,string value,bool multi){
        var input=Editor(value,multi,Locale.T(name));editors.Add(name,input);
        Add(name,Frame(input),input);values.Add(name,()=>input.Text);
    }
    internal override void Info(string name,string value){Add(name,LabelFor(value,15,Surface.Ink),null);}
    internal override void Options(string key,string[] options,string value){
        var choices=new W.ComboBox{FontSize=15,MinHeight=36,Padding=Gap(8,6),MaxDropDownHeight=330,
            HorizontalContentAlignment=UI.HorizontalAlignment.Stretch};
        Name(choices,Locale.T(key));
        foreach(string text in options){
            var row=new W.ComboBoxItem{Content=Locale.T(text),ToolTip=Locale.T(text),Padding=Gap(9,7)};
            choices.Items.Add(row);
        }
        if(options.Length>0)choices.SelectedIndex=Math.Max(0,Array.IndexOf(options,value));
        Add(key,choices,choices);
        values.Add(key,()=>choices.SelectedIndex<0?"":options[choices.SelectedIndex]);
    }
    internal override void Reference(string name,string value,Func<string> choose){
        W.Button field=null;
        field=ButtonFor(value,()=>{
            var text=choose();((W.TextBlock)((W.Border)field.Content).Child).Text=text;Name(field,Locale.T(name)+" · "+text);
        },false);
        Name(field,Locale.T(name)+" · "+value);Add(name,field,field);
    }
    internal override Func<int> Days(int mask){
        var culture=System.Globalization.CultureInfo.GetCultureInfo(Locale.Code);
        var row=new W.WrapPanel();
        var days=new W.CheckBox[7];
        for(int i=0;i<7;i++){
            var day=(DayOfWeek)((i+1)%7);
            var box=new W.CheckBox{Content=culture.DateTimeFormat.GetAbbreviatedDayName(day),IsChecked=(mask&(1<<i))!=0,
                Margin=Gap(7,7),FontSize=14,Foreground=B(Surface.Ink),ToolTip=culture.DateTimeFormat.GetDayName(day)};
            Name(box,culture.DateTimeFormat.GetDayName(day));days[i]=box;row.Children.Add(box);
        }
        Add("Días de escritura",row,days[0]);
        return ()=>days.Select((b,i)=>b.IsChecked==true?1<<i:0).Sum();
    }
    internal override string Get(string name){return values[name]();}
    internal override void Match(string key,SearchHit hit,bool readOnly){
        var input=editors[key];input.IsReadOnly=readOnly;
        onOpen=()=>{
            input.Focus();Studio.LocateSearchMatch(input.Text,hit,input.Select);
            input.BringIntoView();int line=input.GetLineIndexFromCharacterIndex(input.SelectionStart);
            if(line>=0)input.ScrollToLine(line);
        };
    }
    static W.ListBox ListFor(string title){
        var list=new W.ListBox{Background=B(Surface.Canvas),Foreground=B(Surface.Ink),FontSize=15,
            BorderThickness=new UI.Thickness(0),HorizontalContentAlignment=UI.HorizontalAlignment.Stretch};
        Name(list,title);W.ScrollViewer.SetHorizontalScrollBarVisibility(list,W.ScrollBarVisibility.Disabled);
        W.ScrollViewer.SetVerticalScrollBarVisibility(list,W.ScrollBarVisibility.Auto);
        W.VirtualizingPanel.SetIsVirtualizing(list,true);
        W.VirtualizingPanel.SetVirtualizationMode(list,W.VirtualizationMode.Recycling);
        var style=new UI.Style(typeof(W.ListBoxItem));
        style.Setters.Add(new UI.Setter(W.Control.PaddingProperty,Gap(12,9)));
        style.Setters.Add(new UI.Setter(W.Control.ForegroundProperty,B(Surface.Ink)));
        style.Setters.Add(new UI.Setter(W.Control.HorizontalContentAlignmentProperty,UI.HorizontalAlignment.Stretch));
        var template=new W.ControlTemplate(typeof(W.ListBoxItem));
        var frame=new UI.FrameworkElementFactory(typeof(W.Border));
        frame.SetValue(W.Border.CornerRadiusProperty,new UI.CornerRadius(6));
        frame.SetValue(W.Border.MarginProperty,Gap(2,2));
        frame.SetValue(W.Border.BackgroundProperty,new UI.TemplateBindingExtension(W.Control.BackgroundProperty));
        frame.SetValue(W.Border.PaddingProperty,new UI.TemplateBindingExtension(W.Control.PaddingProperty));
        var label=new UI.FrameworkElementFactory(typeof(W.TextBlock));
        label.SetBinding(W.TextBlock.TextProperty,new System.Windows.Data.Binding("."));
        label.SetValue(W.TextBlock.TextWrappingProperty,UI.TextWrapping.Wrap);
        frame.AppendChild(label);template.VisualTree=frame;
        style.Setters.Add(new UI.Setter(W.Control.TemplateProperty,template));
        style.Setters.Add(new UI.Setter(W.Control.BackgroundProperty,B(Surface.Canvas)));
        var hover=new UI.Trigger{Property=UI.UIElement.IsMouseOverProperty,Value=true};
        hover.Setters.Add(new UI.Setter(W.Control.BackgroundProperty,B(Surface.Tint)));style.Triggers.Add(hover);
        var selected=new UI.Trigger{Property=W.ListBoxItem.IsSelectedProperty,Value=true};
        selected.Setters.Add(new UI.Setter(W.Control.BackgroundProperty,B(Surface.Active)));
        selected.Setters.Add(new UI.Setter(W.Control.ForegroundProperty,Media.Brushes.White));style.Triggers.Add(selected);
        list.ItemContainerStyle=style;return list;
    }
    internal static Item Choose(IWin32Window owner,string title,List<Item> items){
        using(var form=new Form{Text=Locale.T(title),Size=new Size(610,550),MinimumSize=new Size(360,315),
            StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false,MinimizeBox=false}){
            StudioPalette.Inherit(form);
            var results=ListFor(Locale.T("Opciones"));
            Action accept=()=>{if(results.SelectedIndex>=0)form.DialogResult=DialogResult.OK;};
            W.Button ok;var root=Shell(form,Locale.T("Elegir"),accept,out ok);
            var query=Editor("",false,Locale.T("Filtrar opciones"));
            var block=new W.StackPanel{Margin=new UI.Thickness(18,12,18,6)};
            var counter=LabelFor("",14,Surface.Muted);counter.Margin=new UI.Thickness(0,0,0,6);
            block.Children.Add(counter);block.Children.Add(Frame(query));W.DockPanel.SetDock(block,W.Dock.Top);
            root.Children.Add(block);results.Margin=Gap(14,6);root.Children.Add(results);
            Action filter=()=>{
                var previous=results.SelectedItem as Item;
                var filtered=Input.FilterChoices(items,query.Text);results.ItemsSource=filtered;
                int index=Array.IndexOf(filtered,previous);
                results.SelectedIndex=filtered.Length==0?-1:Math.Max(0,index);
                ok.IsEnabled=filtered.Length>0;
                counter.Text=filtered.Length==0?Locale.T("Sin coincidencias"):Locale.T("Filtrar opciones")+"    "+filtered.Length+" / "+items.Count;
                if(results.SelectedIndex>=0)results.ScrollIntoView(results.SelectedItem);
            };
            query.TextChanged+=(s,e)=>filter();
            results.MouseDoubleClick+=(s,e)=>{
                var origin=e.OriginalSource as UI.DependencyObject;
                if(origin!=null&&W.ItemsControl.ContainerFromElement(results,origin) is W.ListBoxItem)accept();
            };
            query.PreviewKeyDown+=(s,e)=>{
                int delta=e.Key==WpfInput.Key.Up?-1:e.Key==WpfInput.Key.Down?1:e.Key==WpfInput.Key.PageDown?6:e.Key==WpfInput.Key.PageUp?-6:0;
                if(delta==0||results.Items.Count==0)return;
                results.SelectedIndex=Math.Max(0,Math.Min(results.Items.Count-1,results.SelectedIndex+delta));
                results.ScrollIntoView(results.SelectedItem);e.Handled=true;
            };
            form.Shown+=(s,e)=>{filter();query.Focus();};
            return form.ShowDialog(owner)==DialogResult.OK?results.SelectedItem as Item:null;
        }
    }
    internal static string Category(IWin32Window owner,Dictionary<string,object> book,Func<string> design,bool test){
        using(var form=new Form{Text=Locale.T("Crear ficha"),Size=new Size(820,620),MinimumSize=new Size(410,350),
            StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false}){
            StudioPalette.Inherit(form);
            string picked=null;
            var tiles=new W.WrapPanel{Margin=Gap(10,6)};
            var scroll=new W.ScrollViewer{Content=tiles,VerticalScrollBarVisibility=W.ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=W.ScrollBarVisibility.Disabled,Background=B(Surface.Mist)};
            Action<string> choose=key=>{if(key!=null){picked=key;form.DialogResult=DialogResult.OK;}};
            W.Button ok;
            var root=Shell(form,Locale.T("Diseñar un tipo propio…"),()=>{},out ok);
            ok.Click+=(s,e)=>choose(design());
            var query=Editor("",false,Locale.T("Buscar tipo de ficha"));
            var top=new W.StackPanel{Margin=Gap(18,10)};
            var caption=LabelFor(Locale.T("Buscar tipo de ficha"),14,Surface.Navy);caption.Margin=new UI.Thickness(0,0,0,6);
            top.Children.Add(caption);top.Children.Add(Frame(query));W.DockPanel.SetDock(top,W.Dock.Top);
            root.Children.Add(top);root.Children.Add(scroll);
            var all=new List<Tuple<Item,W.Button>>();
            foreach(string type in InteractorTypes.Active(book)){
                string key=type,role=InteractorTypes.Role(book,key);
                string display=key==role?Locale.T(key):key;
                string detail=Locale.F("{0} campos",Model.Schema(book,key).Count);
                var button=ButtonFor(display,()=>choose(key),false);
                var frame=(W.Border)button.Content;frame.Padding=Gap(14,12);
                var text=(W.TextBlock)frame.Child;frame.Child=null;
                text.TextAlignment=UI.TextAlignment.Left;
                var content=new W.StackPanel();content.Children.Add(text);
                var small=LabelFor(detail,13,Surface.Muted);small.Margin=new UI.Thickness(0,4,0,0);content.Children.Add(small);
                var grid=new W.DockPanel();
                var mark=new W.Border{Background=B(Surface.Active),CornerRadius=new UI.CornerRadius(2),Width=4,Margin=new UI.Thickness(0,0,12,0)};
                grid.Children.Add(mark);grid.Children.Add(content);frame.Child=grid;
                button.ToolTip=display+" · "+detail;Name(button,display+" · "+detail);
                all.Add(Tuple.Create(new Item(null,key,display),button));tiles.Children.Add(button);
            }
            var empty=LabelFor(Locale.T("Sin tipos activos que coincidan"),15,Surface.Muted);
            empty.Margin=Gap(14,18);tiles.Children.Add(empty);
            Action filter=()=>{
                var matches=new HashSet<Item>(Input.FilterChoices(all.Select(x=>x.Item1),query.Text));
                foreach(var tile in all)tile.Item2.Visibility=matches.Contains(tile.Item1)?UI.Visibility.Visible:UI.Visibility.Collapsed;
                empty.Visibility=matches.Count==0?UI.Visibility.Visible:UI.Visibility.Collapsed;
                scroll.ScrollToTop();
            };
            Action fit=()=>{
                double width=Math.Max(1,scroll.ViewportWidth-22);
                tiles.ItemWidth=Math.Floor(width/Math.Max(1,Math.Floor(width/220)));
            };
            scroll.ScrollChanged+=(s,e)=>{if(e.ViewportWidthChange!=0)fit();};
            query.TextChanged+=(s,e)=>filter();
            query.PreviewKeyDown+=(s,e)=>{
                var visible=all.Where(t=>t.Item2.Visibility==UI.Visibility.Visible).ToArray();
                if(e.Key==WpfInput.Key.Enter){
                    if(visible.Length==1)choose(visible[0].Item1.Text);
                    e.Handled=true;
                }else if(e.Key==WpfInput.Key.Down&&visible.Length>0){visible[0].Item2.Focus();e.Handled=true;}
            };
            Exception fault=null;
            form.Shown+=(s,e)=>{
                try{
                    filter();root.UpdateLayout();fit();query.Focus();
                    if(test){
                        query.Text="zz123xyz";root.UpdateLayout();
                        if(empty.Visibility!=UI.Visibility.Visible)throw new System.IO.InvalidDataException("Category filter");
                        query.Text="";root.UpdateLayout();
                        if(all.Any(t=>t.Item2.ActualWidth<90||t.Item2.ActualHeight<30))throw new System.IO.InvalidDataException("Category size");
                    }
                }catch(Exception error){fault=error;}
                finally{if(test||fault!=null)form.DialogResult=DialogResult.Cancel;}
            };
            var result=form.ShowDialog(owner);
            if(fault!=null)throw new InvalidOperationException("Category",fault);
            return result==DialogResult.OK?picked:null;
        }
    }
    internal static Control MakeNavigation(Form form,ListBox index,Label heading,Panel body,out Action<int> select,out Action focus){
        var list=ListFor(index.AccessibleName);list.ItemsSource=index.Items.Cast<object>().Select(x=>x.ToString()).ToArray();
        list.Margin=Gap(5,6);
        var panel=new Host{Child=list,BackColor=Surface.Canvas,AccessibleName=index.AccessibleName,Dock=DockStyle.Left};
        var title=LabelFor(heading.Text,20,Surface.ChromeInk);title.FontWeight=UI.FontWeights.SemiBold;
        var banner=new W.Border{Background=B(Surface.Dark),Padding=Gap(18,11),Child=title};
        var top=new Host{Child=banner,Dock=DockStyle.Top,TabStop=false,AccessibleName=heading.Text};
        form.SuspendLayout();
        try{
            index.Visible=false;heading.Visible=false;
            form.Controls.Add(panel);form.Controls.SetChildIndex(panel,form.Controls.GetChildIndex(index));
            form.Controls.Add(top);form.Controls.SetChildIndex(top,form.Controls.GetChildIndex(heading));
        }finally{form.ResumeLayout(true);}
        Action fit=()=>{
            int width=form.ClientSize.Width;
            int left=Math.Min(width/3,Math.Max(140,form.Font.Height*11));
            if(panel.Width!=left)panel.Width=left;
            double scale=Math.Max(1,form.Font.Height/16.0);
            if(top.IsHandleCreated){
                var source=UI.PresentationSource.FromVisual(banner);
                if(source!=null&&source.CompositionTarget!=null)scale=source.CompositionTarget.TransformToDevice.M11;
            }
            banner.Measure(new UI.Size(Math.Max(1,width/scale),double.PositiveInfinity));
            int height=(int)Math.Ceiling(banner.DesiredSize.Height*scale)+2;
            if(top.Height!=height)top.Height=height;
        };
        form.ClientSizeChanged+=(s,e)=>fit();form.Shown+=(s,e)=>fit();fit();
        list.SelectionChanged+=(s,e)=>{if(list.SelectedIndex>=0&&index.SelectedIndex!=list.SelectedIndex)index.SelectedIndex=list.SelectedIndex;};
        select=n=>{if(n<0||n>=list.Items.Count)return;list.SelectedIndex=n;list.ScrollIntoView(list.SelectedItem);};
        focus=()=>{panel.Focus();list.Focus();};
        return panel;
    }
}
}
