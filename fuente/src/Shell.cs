using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace WorldDesktop {
// WinForms can copy existing pixels when a native scroll bar moves the viewport.
// Invalidate the affected control tree once, after the new offset is in place.
internal sealed class ViewportPaint {
    readonly Control owner;
    bool pending;
    internal ViewportPaint(Control control){owner=control;owner.HandleDestroyed+=(s,e)=>pending=false;}
    internal static bool MovesViewport(int message){
        return message==0x0114||message==0x0115||message==0x020A||message==0x020E;
    }
    internal void Request(){
        if(pending||!owner.IsHandleCreated||owner.IsDisposed)return;
        pending=true;
        owner.BeginInvoke((Action)(()=>{
            pending=false;
            if(!owner.IsDisposed&&owner.Visible)owner.Invalidate(true);
        }));
    }
}

internal class PaintedPanel : Panel {
    internal PaintedPanel(){DoubleBuffered=true;ResizeRedraw=true;}
}

internal class ScrollSurface : PaintedPanel {
    readonly ViewportPaint repaint;
    internal ScrollSurface(){repaint=new ViewportPaint(this);}
    internal void ScrollTo(Point value){
        Point before=AutoScrollPosition;
        AutoScrollPosition=value;
        if(before!=AutoScrollPosition)ViewportMoved();
    }
    protected virtual void ViewportMoved(){repaint.Request();}
    protected override void WndProc(ref Message message){
        bool scrolling=AutoScroll&&ViewportPaint.MovesViewport(message.Msg);
        Point before=scrolling?AutoScrollPosition:Point.Empty;
        base.WndProc(ref message);
        if(scrolling&&before!=AutoScrollPosition)ViewportMoved();
    }
}

internal sealed class ScrollStack : FlowLayoutPanel {
    readonly ViewportPaint repaint;
    internal ScrollStack(){DoubleBuffered=true;ResizeRedraw=true;repaint=new ViewportPaint(this);}
    protected override void WndProc(ref Message message){
        bool scrolling=AutoScroll&&ViewportPaint.MovesViewport(message.Msg);
        Point before=scrolling?AutoScrollPosition:Point.Empty;
        base.WndProc(ref message);
        if(scrolling&&before!=AutoScrollPosition)repaint.Request();
    }
}
internal sealed class PaintedGrid : DataGridView {
    internal PaintedGrid(){DoubleBuffered=true;ResizeRedraw=true;}
}

// Dragging is paced by the UI timer. There is no reversible line painted on the desktop.
internal sealed class DividerDrag : IDisposable {
    readonly Control grip;
    readonly Timer timer=new Timer{Interval=16};
    readonly Func<Point,bool> hit;
    readonly Func<Point,int> position;
    readonly Func<int> read;
    readonly Action<int> apply;
    readonly Action accepted;
    int start,anchor,next;
    bool dragging;
    internal DividerDrag(Control grip,Func<Point,bool> hit,Func<Point,int> position,Func<int> read,Action<int> apply,Action accepted){
        this.grip=grip;this.hit=hit;this.position=position;this.read=read;this.apply=apply;this.accepted=accepted;
        grip.MouseDown+=Start;grip.MouseMove+=Move;grip.MouseUp+=End;grip.MouseCaptureChanged+=CaptureChanged;
        grip.Disposed+=(s,e)=>Dispose();
        timer.Tick+=(s,e)=>{timer.Stop();if(dragging)apply(next);};
    }
    void Start(object sender,MouseEventArgs e){
        if(e.Button!=MouseButtons.Left||!hit(e.Location))return;
        start=next=read();anchor=position(grip.PointToScreen(e.Location));
        dragging=true;grip.Capture=true;
    }
    void Move(object sender,MouseEventArgs e){
        if(!dragging)return;
        next=start+position(grip.PointToScreen(e.Location))-anchor;
        if(!timer.Enabled)timer.Start();
    }
    void End(object sender,MouseEventArgs e){
        if(!dragging||e.Button!=MouseButtons.Left)return;
        Move(sender,e);Complete(true);
    }
    void CaptureChanged(object sender,EventArgs e){
        if(dragging&&!grip.Capture)Complete(false);
    }
    void Complete(bool flush){
        dragging=false;timer.Stop();
        try{if(flush)apply(next);}
        finally{if(grip.Capture)grip.Capture=false;}
        if(read()!=start)accepted();
    }
    public void Dispose(){
        dragging=false;timer.Dispose();
        grip.MouseDown-=Start;grip.MouseMove-=Move;grip.MouseUp-=End;grip.MouseCaptureChanged-=CaptureChanged;
    }
}

internal sealed class StudioSplit : SplitContainer {
    readonly ViewportPaint repaint;
    internal int MaximumDistance{get;set;}
    internal event Action UserResized;
    internal StudioSplit(){
        IsSplitterFixed=true;DoubleBuffered=true;ResizeRedraw=true;
        repaint=new ViewportPaint(this);
        new DividerDrag(this,CanDrag,point=>Vertical?point.X:point.Y,()=>SplitterDistance,SetDistance,NotifyResize);
        MouseMove+=(s,e)=>Cursor=CanDrag(e.Location)||Capture?(Vertical?Cursors.VSplit:Cursors.HSplit):Cursors.Default;
        MouseLeave+=(s,e)=>{if(!Capture)Cursor=Cursors.Default;};
    }
    bool Vertical{get{return Orientation==Orientation.Vertical;}}
    bool CanDrag(Point point){return !Panel1Collapsed&&!Panel2Collapsed&&SplitterRectangle.Contains(point);}
    void NotifyResize(){if(UserResized!=null)UserResized();}
    internal static int BoundDistance(int value,int extent,int splitter,int first,int second,int maximum){
        int upper=extent-splitter-second;
        if(maximum>0)upper=Math.Min(upper,maximum);
        return upper<first?-1:Math.Max(first,Math.Min(upper,value));
    }
    internal void SetDistance(int value){
        if(Panel1Collapsed||Panel2Collapsed)return;
        Size area=ClientSize;
        int desired=BoundDistance(value,Vertical?area.Width:area.Height,SplitterWidth,Panel1MinSize,Panel2MinSize,MaximumDistance);
        if(desired<0||desired==SplitterDistance)return;
        SplitterDistance=desired;repaint.Request();
    }
    protected override bool ProcessDialogKey(Keys keyData){
        if(Focused&&(keyData==Keys.Left||keyData==Keys.Right||keyData==Keys.Up||keyData==Keys.Down)){
            int old=SplitterDistance;
            SetDistance(old+(keyData==Keys.Right||keyData==Keys.Down?12:-12));
            if(old!=SplitterDistance)NotifyResize();
            return true;
        }
        return base.ProcessDialogKey(keyData);
    }
}

internal sealed class StudioCombo : ComboBox {
    internal StudioCombo(){Style(this);}
    internal bool LocalizedItems{get;set;}
    internal static void Style(ComboBox c){
        if(SystemInformation.HighContrast)return;
        c.FlatStyle=FlatStyle.Flat;c.DrawMode=DrawMode.OwnerDrawFixed;c.BackColor=Surface.Field;c.ForeColor=Surface.Ink;
        Action measure=()=>c.ItemHeight=Math.Max(c.Font.Height+10,26);
        c.FontChanged+=(s,e)=>measure();measure();
        c.DrawItem+=(s,e)=>{
            if(e.Bounds.Width==0)return;
            bool selected=(e.State&DrawItemState.Selected)!=0;
            bool edit=(e.State&DrawItemState.ComboBoxEdit)!=0;
            using(var bg=new SolidBrush(selected&&!edit?Surface.Active:Surface.Field))e.Graphics.FillRectangle(bg,e.Bounds);
            string value=e.Index>=0?c.GetItemText(c.Items[e.Index]):c.Text;
            var studio=c as StudioCombo;
            if(studio!=null&&studio.LocalizedItems)value=Locale.T(value);
            var bounds=Rectangle.Inflate(e.Bounds,-9,0);
            if(selected&&!edit)using(var mark=new SolidBrush(Surface.Canary))e.Graphics.FillRectangle(mark,e.Bounds.Left+2,e.Bounds.Top+4,3,Math.Max(1,e.Bounds.Height-8));
            TextRenderer.DrawText(e.Graphics,value,c.Font,bounds,selected&&!edit?Color.White:Surface.Ink,
                TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
            if((e.State&DrawItemState.Focus)!=0&&!edit)e.DrawFocusRectangle();
        };
    }
}
internal sealed class FieldFrame : Panel {
    readonly Control field;
    internal FieldFrame(Control child){
        field=child;DoubleBuffered=true;Dock=DockStyle.Top;Margin=new Padding(0,0,0,8);
        Padding=new Padding(9,6,9,6);TabStop=false;BackColor=Surface.Canvas;
        var text=field as TextBox;if(text!=null){text.BorderStyle=BorderStyle.None;StudioPalette.TextField(text);}
        int inset=text!=null&&text.Multiline?Math.Max(74,text.Height):0;
        Action measure=()=>Height=Padding.Vertical+(inset>0?inset:Math.Max(field.Font.Height+3,field.PreferredSize.Height));
        field.Dock=DockStyle.Fill;Controls.Add(field);
        field.FontChanged+=(s,e)=>measure();field.Enter+=(s,e)=>Invalidate();field.Leave+=(s,e)=>Invalidate();
        field.HandleCreated+=(s,e)=>measure();measure();
        Click+=(s,e)=>field.Focus();
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);var r=Rectangle.Inflate(ClientRectangle,-1,-1);if(r.Width<4||r.Height<4)return;
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        using(var path=Surface.Round(r,6))using(var pen=new Pen(ContainsFocus?Surface.Navy:Surface.Line,ContainsFocus?2:1))
            e.Graphics.DrawPath(pen,path);
    }
}
internal sealed class LibraryBanner : Panel {
    internal LibraryBanner(){DoubleBuffered=true;ResizeRedraw=true;BackColor=Surface.Dark;}
    protected override void OnPaintBackground(PaintEventArgs e){
        if(ClientSize.Width<2||ClientSize.Height<2)return;
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var bg=new LinearGradientBrush(ClientRectangle,Surface.Dark,Surface.ChromeHover,12f))g.FillRectangle(bg,ClientRectangle);
        int d=Math.Max(120,Height*2),x=Width-d*2/3,y=-d/3;
        using(var line=new Pen(Color.FromArgb(65,Surface.ChromeInk),1.2f)){
            var globe=new Rectangle(x,y,d,d);var state=g.Save();
            using(var path=new GraphicsPath()){path.AddEllipse(globe);g.SetClip(path,CombineMode.Intersect);}
            g.DrawEllipse(line,globe);
            for(int i=1;i<=3;i++)g.DrawEllipse(line,x+d/2-d*i/9,y,d*2*i/9,d);
            for(int i=1;i<=5;i++)g.DrawLine(line,x,y+i*d/6,x+d,y+i*d/6);
            g.Restore(state);
        }
    }
}
internal sealed class CategoryTile:Button{
    readonly string type,role;readonly int fields;bool hover;
    internal CategoryTile(string name,string role,int count){
        type=name==role?Locale.T(name):name;this.role=role;fields=count;Text=type;AccessibleName=type;AccessibleDescription=Locale.F("{0} campos",count);Cursor=Cursors.Hand;
        FlatStyle=FlatStyle.Flat;BackColor=Surface.Canvas;Margin=new Padding(5);
        Width=Math.Max(180,TextRenderer.MeasureText(type,Font).Width+62);Height=Font.Height*3+20;
        MouseEnter+=(s,e)=>{hover=true;Invalidate();};MouseLeave+=(s,e)=>{hover=false;Invalidate();};
    }
    protected override void OnPaint(PaintEventArgs e){
        if(SystemInformation.HighContrast){base.OnPaint(e);return;}
        var r=Rectangle.Inflate(ClientRectangle,-2,-2);if(r.Width<4||r.Height<4)return;
        var g=e.Graphics;using(var background=new SolidBrush(Parent==null?BackColor:Parent.BackColor))g.FillRectangle(background,e.ClipRectangle);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        Surface.Fill(g,r,hover?Surface.Tint:Surface.Canvas,10);
        using(var path=Surface.Round(r,10))using(var pen=new Pen(Focused?Surface.Navy:Surface.Line,Focused?2:1))g.DrawPath(pen,path);
        int side=Math.Min(32,Height-12),top=(Height-side)/2;
        Surface.Fill(g,new Rectangle(12,top,side,side),Surface.Active,8);
        var glyph=role=="Personajes"?"Persona":role=="Lugares"?"Lugar":role=="Tramas"?"Mapa":role=="Facciones"||role=="Organizaciones"?"Facción":"Universo";
        g.DrawImage(Surface.Glyph(glyph,Color.White),16,top+4,side-8,side-8);
        int x=side+22;
        TextRenderer.DrawText(g,type,Font,new Rectangle(x,Height/2-Font.Height,Width-x-8,Font.Height+2),Surface.Ink,TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g,Locale.F("{0} campos",fields),Font,new Point(x,Height/2+1),Surface.Muted);
    }
}

internal sealed class StudioButton : Button {
    internal bool WrapCaption;
    bool over,pressed;
    protected override void OnMouseEnter(EventArgs e){over=true;base.OnMouseEnter(e);Invalidate();}
    protected override void OnMouseLeave(EventArgs e){over=pressed=false;base.OnMouseLeave(e);Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){pressed=e.Button==MouseButtons.Left;base.OnMouseDown(e);Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){pressed=false;base.OnMouseUp(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        if(SystemInformation.HighContrast){base.OnPaint(e);return;}
        var bounds=Rectangle.Inflate(ClientRectangle,-1,-1);
        if(bounds.Width<4||bounds.Height<4)return;
        var g=e.Graphics;
        if(Parent!=null&&Parent.BackColor.A==255){
            using(var background=new SolidBrush(Parent.BackColor))g.FillRectangle(background,e.ClipRectangle);
        }else if(Parent!=null)System.Windows.Forms.ButtonRenderer.DrawParentBackground(g,e.ClipRectangle,this);
        var color=Enabled?(pressed?(BackColor==Surface.Canary?ControlPaint.Light(Surface.Canary):Surface.Tint):
            over?FlatAppearance.MouseOverBackColor:BackColor):Surface.Mist;
        Surface.Fill(g,bounds,color,11);
        using(var path=Surface.Round(bounds,11))using(var border=new Pen(Focused?Surface.Navy:FlatAppearance.BorderColor,Focused?2:1))
            g.DrawPath(border,path);
        if(WrapCaption){
            int w=Math.Max(1,Width-Padding.Horizontal-4);
            var wrap=TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.TextBoxControl|TextFormatFlags.HorizontalCenter;
            int h=TextRenderer.MeasureText(g,Text,Font,new Size(w,Int32.MaxValue),wrap).Height;
            TextRenderer.DrawText(g,Text,Font,new Rectangle(Padding.Left+2,Math.Max(0,(Height-h)/2),w,h+2),Enabled?ForeColor:Surface.Muted,wrap);
            return;
        }
        var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis;
        if(!ShowKeyboardCues)flags|=TextFormatFlags.HidePrefix;
        flags|=TextAlign==ContentAlignment.MiddleLeft?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter;
        var r=new Rectangle(Padding.Left,0,Math.Max(1,Width-Padding.Horizontal),Height);
        TextRenderer.DrawText(g,Text,Font,r,Enabled?ForeColor:Surface.Muted,flags);
    }
}

internal static class Surface {
    internal static Color Ink{get{return StudioPalette.Current.Ink;}}
    internal static Color Muted{get{return StudioPalette.Current.Muted;}}
    internal static Color Line{get{return StudioPalette.Current.Line;}}
    internal static Color Mist{get{return StudioPalette.Current.Mist;}}
    internal static Color Tint{get{return StudioPalette.Current.Tint;}}
    internal static Color Navy{get{return StudioPalette.Current.Navy;}}
    internal static Color Dark{get{return StudioPalette.Current.Dark;}}
    internal static Color Canary{get{return StudioPalette.Current.Canary;}}
    internal static Color Canvas{get{return StudioPalette.Current.Canvas;}}
    internal static Color Active{get{return StudioPalette.Current.Active;}}
    internal static Color Error{get{return StudioPalette.Current.Error;}}
    internal static Color ChromeInk{get{return StudioPalette.Current.ChromeInk;}}
    internal static Color ChromeHover{get{return StudioPalette.Current.ChromeHover;}}
    internal static Color Desk{get{return StudioPalette.Current.Desk;}}
    internal static Color Field{get{return StudioPalette.Current.Field;}}
    internal static Color Divider{get{return StudioPalette.Current.Divider;}}
    internal static readonly Color AccentInk=Color.FromArgb(35,41,53);
    internal static GraphicsPath Round(Rectangle r,int radius){
        int d=Math.Max(2,Math.Min(2*radius,Math.Min(r.Width,r.Height)));var p=new GraphicsPath();
        p.AddArc(r.Left,r.Top,d,d,180,90);p.AddArc(r.Right-d,r.Top,d,d,270,90);
        p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.Left,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
    }
    internal static void Fill(Graphics g,Rectangle bounds,Color color,int radius=6){
        if(bounds.Width<2||bounds.Height<2)return;
        var mode=g.SmoothingMode;g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var path=Round(bounds,radius))using(var brush=new SolidBrush(color))g.FillPath(brush,path);
        g.SmoothingMode=mode;
    }
    internal static Button Button(string label,Action action,bool primary=false){
        var b=new StudioButton{Text=Locale.T(label),AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new Padding(15,8,15,8),
            FlatStyle=FlatStyle.Flat,BackColor=primary?Canary:Canvas,ForeColor=primary?AccentInk:Ink,Cursor=Cursors.Hand,
            UseVisualStyleBackColor=false,Font=new Font("Segoe UI",9,primary?FontStyle.Bold:FontStyle.Regular)};
        b.FlatAppearance.BorderColor=primary?Canary:Line;b.FlatAppearance.MouseOverBackColor=primary?ControlPaint.Light(Canary):Tint;
        b.Click+=(s,e)=>action();return b;
    }
    internal static void FitCaption(Label label) {
        Action fit = () => label.Height = label.Font.Height + label.Padding.Vertical + 8;
        label.FontChanged += (sender, args) => fit();
        label.PaddingChanged += (sender, args) => fit();
        label.HandleCreated += (sender, args) => fit();
        fit();
    }
    internal static void ListRows(ListBox list,bool dark,bool detail){
        list.DrawMode=DrawMode.OwnerDrawFixed;Action measure = () => list.ItemHeight = Math.Min(255,(detail?2:1)*list.Font.Height+14);
        list.FontChanged+=(sender,args)=>measure(); list.HandleCreated+=(sender,args)=>measure(); measure();list.IntegralHeight=false;list.BorderStyle=BorderStyle.None;
        list.BackColor=dark?Dark:Canvas;list.ForeColor=dark?ChromeInk:Ink;
        list.DrawItem+=(s,e)=>{
            if(e.Index<0)return;bool selected=(e.State&DrawItemState.Selected)!=0;
            using(var bg=new SolidBrush(list.BackColor))e.Graphics.FillRectangle(bg,e.Bounds);
            var r=Rectangle.Inflate(e.Bounds,-4,-1);
            if(selected){Fill(e.Graphics,r,dark?Active:Tint);using(var p=new Pen(dark?Canary:Navy,2))e.Graphics.DrawLine(p,r.X+3,r.Y+6,r.X+3,r.Bottom-6);}
            var item=list.Items[e.Index] as Item;string name=list.GetItemText(list.Items[e.Index]);
            if(detail&&item!=null&&item.Data!=null)name=Model.Name(item.Data);
            int x=e.Bounds.X+13,width=Math.Max(1,e.Bounds.Width-23);
            TextRenderer.DrawText(e.Graphics,name,list.Font,new Rectangle(x,e.Bounds.Y+(detail?5:0),width,detail?list.Font.Height:e.Bounds.Height),
                dark&&selected?Color.White:list.ForeColor,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            if(detail&&item!=null&&item.Data!=null)TextRenderer.DrawText(e.Graphics,Model.S(item.Data,"cat"),list.Font,
                new Rectangle(x,e.Bounds.Y+7+list.Font.Height,width,list.Font.Height),Muted,TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            if(list.Focused&&(e.State&DrawItemState.Focus)!=0)ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(r,-2,-2));
        };
    }
    static readonly Dictionary<string,Bitmap> glyphs=new Dictionary<string,Bitmap>();
    internal static Bitmap Glyph(string kind,Color color){
        string key=kind+color.ToArgb();Bitmap cached;if(glyphs.TryGetValue(key,out cached))return cached;
        var bitmap=new Bitmap(24,24);using(var g=Graphics.FromImage(bitmap))using(var p=new Pen(color,1.65f)){
            g.SmoothingMode=SmoothingMode.AntiAlias;p.StartCap=p.EndCap=LineCap.Round;p.LineJoin=LineJoin.Round;
            if(kind=="Persona"){g.DrawEllipse(p,8,3,8,8);g.DrawArc(p,4,13,16,13,180,180);}
            else if(kind=="Taller"){g.DrawLine(p,4,20,20,20);g.DrawPolygon(p,new[]{new Point(5,16),new Point(6,11),new Point(16,2),new Point(20,6),new Point(10,15)});g.DrawLine(p,14,4,18,8);}
            else if(kind=="Cortar"){g.DrawEllipse(p,3,15,6,6);g.DrawEllipse(p,15,15,6,6);g.DrawLine(p,8,16,19,3);g.DrawLine(p,16,16,5,3);}
            else if(kind=="Copiar"){g.DrawRectangle(p,8,8,12,13);g.DrawLines(p,new[]{new Point(5,16),new Point(3,16),new Point(3,3),new Point(15,3),new Point(15,5)});}
            else if(kind=="Lugar"){g.DrawArc(p,5,3,14,14,145,250);g.DrawLines(p,new[]{new Point(6,14),new Point(12,22),new Point(18,14)});g.DrawEllipse(p,10,8,4,4);}
            else if(kind=="Facción"){g.DrawLine(p,6,3,6,22);g.DrawPolygon(p,new[]{new Point(6,4),new Point(20,4),new Point(16,9),new Point(20,13),new Point(6,13)});}
            else if(kind=="Manuscrito"){g.DrawRectangle(p,5,3,14,18);g.DrawLine(p,8,8,16,8);g.DrawLine(p,8,12,16,12);g.DrawLine(p,8,16,13,16);}
            else if(kind=="Panel"){g.DrawRectangle(p,3,5,18,14);g.DrawLine(p,10,5,10,19);}
            else if(kind=="Universo"){g.DrawRectangle(p,4,7,13,13);g.DrawLines(p,new[]{new Point(8,4),new Point(20,4),new Point(20,17)});g.DrawEllipse(p,8,10,5,5);}
            else if(kind=="Corcho"){g.DrawRectangle(p,3,4,8,7);g.DrawRectangle(p,14,4,7,11);g.DrawRectangle(p,3,14,8,6);g.DrawLine(p,14,19,21,19);}
            else if(kind=="Mapa"){g.DrawLine(p,7,7,16,11);g.DrawLine(p,8,17,16,12);g.DrawEllipse(p,3,4,5,5);g.DrawEllipse(p,3,15,5,5);g.DrawEllipse(p,16,9,5,5);}
            else if(kind=="Cronología"){g.DrawRectangle(p,3,6,18,14);g.DrawLine(p,3,10,21,10);g.DrawLine(p,7,3,7,8);g.DrawLine(p,17,3,17,8);}
            else if(kind=="Tipos"){g.DrawRectangle(p,3,4,7,7);g.DrawRectangle(p,14,4,7,7);g.DrawRectangle(p,3,15,7,6);g.DrawRectangle(p,14,15,7,6);}
            else if(kind.StartsWith("Buscar")){g.DrawEllipse(p,3,3,12,12);g.DrawLine(p,14,14,21,21);}
            else if(kind=="Biblioteca"){g.DrawRectangle(p,3,4,5,16);g.DrawRectangle(p,10,4,5,16);g.DrawLine(p,18,5,22,20);}
            else if(kind=="Guardar"){g.DrawRectangle(p,4,3,16,18);g.DrawRectangle(p,8,3,8,6);g.DrawRectangle(p,8,14,8,7);}
            else if(kind=="Deshacer"||kind=="Rehacer"){if(kind=="Rehacer"){g.TranslateTransform(24,0);g.ScaleTransform(-1,1);}g.DrawLines(p,new[]{new Point(9,4),new Point(4,9),new Point(9,14)});g.DrawBezier(p,4,9,16,8,21,10,19,19);}
        }glyphs.Add(key,bitmap);return bitmap;
    }
}
internal sealed class RibbonTab : RadioButton {
    bool hovering;
    internal RibbonTab(){DoubleBuffered=true;Cursor=Cursors.Hand;}
    protected override void OnMouseEnter(EventArgs e){hovering=true;base.OnMouseEnter(e);Invalidate();}
    protected override void OnMouseLeave(EventArgs e){hovering=false;base.OnMouseLeave(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        if(SystemInformation.HighContrast){base.OnPaint(e);return;}
        var r=Rectangle.Inflate(ClientRectangle,-1,-1);
        if(r.Width<4||r.Height<4)return;
        e.Graphics.Clear(Surface.Mist);
        if(Checked||hovering)Surface.Fill(e.Graphics,r,Checked?Surface.Active:Surface.Tint,10);
        if(Checked)using(var pen=new Pen(Surface.Canary,3))e.Graphics.DrawLine(pen,12,r.Bottom-3,r.Right-12,r.Bottom-3);
        TextRenderer.DrawText(e.Graphics,Text,Font,r,Checked?Color.White:Surface.Ink,
            TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(r,-4,-4));
    }
}
internal sealed class CommandBand : Panel {
    sealed class Group : Panel {
        internal readonly string Key;
        internal readonly Label Caption;
        internal readonly ToolStrip Strip;
        internal Group(string name) {
            Key=name;
            BackColor=Surface.Canvas;
            Caption=new Label{Text=Locale.T(name),AutoSize=true,ForeColor=Surface.Navy,UseMnemonic=false};
            Strip=new ToolStrip{ImageScalingSize=new Size(21,21),AutoSize=false,CanOverflow=false,GripStyle=ToolStripGripStyle.Hidden,
                LayoutStyle=ToolStripLayoutStyle.Flow,Renderer=new StudioRenderer(false),BackColor=Surface.Canvas,
                Padding=Padding.Empty,TabStop=true,AccessibleName=name};
            Controls.Add(Caption);Controls.Add(Strip);
        }
        internal int NaturalWidth {
            get { return Math.Max(Caption.GetPreferredSize(Size.Empty).Width,Strip.Items.Cast<ToolStripItem>().Sum(i=>ItemWidth(i)))+14; }
        }
        static int ItemWidth(ToolStripItem item){
            return (item.AutoSize?item.GetPreferredSize(Size.Empty).Width:item.Width)+item.Margin.Horizontal;
        }
        internal int Arrange(int width){
            int available=Math.Max(1,width-14),line=0,rowHeight=0,total=0;
            if(Key=="Edición"){
                var commands=Strip.Items.OfType<ToolStripButton>().Where(b=>b.Image!=null).ToArray();
                for(int i=0;i<commands.Length;i++){
                    var style=available<750||i==0&&available<1170?ToolStripItemDisplayStyle.Image:ToolStripItemDisplayStyle.ImageAndText;
                    if(commands[i].DisplayStyle!=style)commands[i].DisplayStyle=style;
                }
            }
            int uniform=Strip.Items.Count==0?0:Math.Min(18,Math.Max(0,available-Strip.Items.Cast<ToolStripItem>().Sum(it=>ItemWidth(it)-it.Margin.Horizontal+6)-8)/Strip.Items.Count);
            foreach(ToolStripItem item in Strip.Items){
                var gap=new Padding(3+uniform/2,3,3+uniform/2,3);
                if(item.Margin!=gap)item.Margin=gap;
                int w=ItemWidth(item),h=Math.Max(item.Height,item.GetPreferredSize(Size.Empty).Height)+item.Margin.Vertical;
                if(line>0 && line+w>available){total+=rowHeight;line=0;rowHeight=0;}
                line+=w;rowHeight=Math.Max(rowHeight,h);
            }
            int stripHeight=Math.Max(Strip.Font.Height+10,total+rowHeight+2);
            Strip.SetBounds(7,4,available,stripHeight);Caption.Location=new Point(9,Strip.Bottom+1);
            return Caption.Bottom+4;
        }
    }
    internal SectionStrip selector;string activeSection="Edición";
    Group current;
    bool arranging;
    internal CommandBand(){Dock=DockStyle.Top;BackColor=Surface.Line;Padding=new Padding(3);}
    internal ToolStripItemCollection Items {get{return current.Strip.Items;}}
    internal void BeginGroups(){SuspendLayout();selector=null;while(Controls.Count>0)Controls[0].Dispose();current=null;}
    internal void GroupNamed(string name){current=new Group(name);Controls.Add(current);}
    internal void FinishGroups(){
        foreach(Group group in Controls){
            foreach(ToolStripItem item in group.Strip.Items){
                item.Margin=new Padding(3,3,3,3);
                if(!(item is ToolStripControlHost))item.Padding=new Padding(9,7,9,7);
            }
        }
        var groups=Controls.OfType<Group>().ToArray();
        if(groups.Length==6 && groups[0].Key=="Edición"){
            selector=new SectionStrip(groups.Select(g=>g.Caption.Text).ToArray(),true,Array.FindIndex(groups,g=>g.Key==activeSection));
            foreach(var group in groups)group.Caption.Visible=false;
            selector.SelectedIndexChanged+=(sender,args)=>{activeSection=groups[selector.SelectedIndex].Key;PerformLayout();};
            Controls.Add(selector);selector.BringToFront();
        }
        ResumeLayout(true);PerformLayout();
    }
    protected override void OnLayout(LayoutEventArgs e){
        base.OnLayout(e);if(arranging||Controls.Count==0)return;
        arranging=true;
        try{
            int available=Math.Max(1,ClientSize.Width-Padding.Horizontal),y=Padding.Top;
            var groups=Controls.OfType<Group>().ToArray();
            if(selector!=null){
                int tabHeight=selector.RequiredHeight(available);
                selector.SetBounds(Padding.Left,y,available,tabHeight);y+=tabHeight+3;
                foreach(var group in groups){
                    bool show=group.Key==activeSection;group.Visible=show;
                    if(show){group.Arrange(available);int h=group.Strip.Bottom+6;group.SetBounds(Padding.Left,y,available,h);Height=y+h+Padding.Bottom;}
                }
                return;
            }
            for(int start=0;start<groups.Length;){
                int end=start,used=0;
                while(end<groups.Length){
                    int w=Math.Min(available,groups[end].NaturalWidth);
                    if(end>start && used+2+w>available)break;
                    used+=(end==start?0:2)+w;end++;
                }
                int remaining=available-used,x=Padding.Left,height=0;
                for(int i=start;i<end;i++){
                    int extra=remaining/(end-i);remaining-=extra;
                    int width=Math.Min(available,groups[i].NaturalWidth)+extra;
                    int h=groups[i].Arrange(width);groups[i].SetBounds(x,y,width,h);
                    height=Math.Max(height,h);x+=width+2;
                }
                for(int i=start;i<end;i++)groups[i].Height=height;
                y+=height+2;start=end;
            }
            Height=y+Padding.Bottom-2;
        }finally{arranging=false;}
    }
}

internal sealed class StudioRenderer:ToolStripProfessionalRenderer{
    readonly bool dark;
    internal StudioRenderer(bool header){dark=header;RoundedEdges=false;}
    bool Top(ToolStrip strip){return dark&&!(strip is ToolStripDropDown);}
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){
        using(var fill=new SolidBrush(Top(e.ToolStrip)?Surface.Dark:(e.ToolStrip is ToolStripDropDown?Surface.Canvas:e.ToolStrip.BackColor)))
            e.Graphics.FillRectangle(fill,e.AffectedBounds);
    }
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){
        if(e.ToolStrip is ToolStripDropDown){ControlPaint.DrawBorder(e.Graphics,e.ToolStrip.ClientRectangle,Surface.Line,ButtonBorderStyle.Solid);return;}
        using(var p=new Pen(Top(e.ToolStrip)?Surface.Dark:Surface.Line))e.Graphics.DrawLine(p,0,e.ToolStrip.Height-1,e.ToolStrip.Width,e.ToolStrip.Height-1);
    }
    void Back(ToolStripItemRenderEventArgs e){
        var b=e.Item as ToolStripButton;bool active=b!=null&&b.Checked;
        if(!e.Item.Selected&&!active&&!e.Item.Pressed){
            if(!Top(e.ToolStrip)&&!(e.ToolStrip is ToolStripDropDown)){
                var outline=new Rectangle(1,1,e.Item.Width-3,e.Item.Height-3);
                if(outline.Width>3&&outline.Height>3){
                    Surface.Fill(e.Graphics,outline,Surface.Mist,8);
                    using(var path=Surface.Round(outline,8))using(var pen=new Pen(Surface.Line))e.Graphics.DrawPath(pen,path);
                }
            }
            return;
        }
        bool top=Top(e.ToolStrip);Color c=top?(active?Surface.Active:Surface.ChromeHover):(active?Surface.Active:Surface.Tint);
        if(e.Item.Width<5||e.Item.Height<6)return;Surface.Fill(e.Graphics,new Rectangle(1,1,e.Item.Width-2,e.Item.Height-2),c);
        if(top&&active)using(var pen=new Pen(Surface.Canary,3))e.Graphics.DrawLine(pen,4,8,4,e.Item.Height-8);
    }
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){Back(e);}
    protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e){Back(e);}
    protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e){Back(e);}
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){
        var button=e.Item as ToolStripButton;
        e.TextColor=e.Item.Enabled?(button!=null&&button.Checked?Color.White:Top(e.ToolStrip)?Surface.ChromeInk:Surface.Ink):Surface.Muted;
        base.OnRenderItemText(e);
    }
    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e){using(var bg=new SolidBrush(Surface.Canvas))e.Graphics.FillRectangle(bg,e.AffectedBounds);}
    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e){using(var pen=new Pen(Surface.Line))e.Graphics.DrawLine(pen,8,e.Item.Height/2,e.Item.Width-8,e.Item.Height/2);}
    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e){e.ArrowColor=Top(e.Item.Owner)?Surface.ChromeInk:Surface.Muted;base.OnRenderArrow(e);}
}
internal partial class Studio{
    Button focusButton,jumpButton,foldButton;
    bool ribbonHidden;
    void FoldRibbon(){
        if(view!="Manuscrito"||chapter==null||fullscreen)return;
        ribbonHidden=!ribbonHidden;UpdateChrome();text.Focus();
    }
    ToolStripButton navigatorButton;
    readonly ToolTip navigatorTips=new ToolTip();
    int navigatorWidth=246;
    bool navigatorHidden,layingOutNavigator;
    void RefreshChromeMetrics(){
        if(focusButton==null)return;
        status.Height=status.Font.Height+status.Padding.Vertical+10;
        breadcrumb.Height=Math.Max(head.Font.Height+16,focusButton.PreferredSize.Height+8);
        listHeading.Height=listHeading.Font.Height+14;
        menu.PerformLayout();tools.PerformLayout();
    }
    Label projectName;Button newItem;Panel breadcrumb;
    readonly List<ToolStripItem> workspaceActions=new List<ToolStripItem>();
    static readonly string RecentKey=@"Software\WORL-D\Escritorio";
    string[] ReadRecent(){try{using(var key=Registry.CurrentUser.OpenSubKey(RecentKey))return key==null?new string[0]:(key.GetValue("Recientes") as string[]??new string[0]);}catch(System.Security.SecurityException){return new string[0];}catch(UnauthorizedAccessException){return new string[0];}}
    void Remember(string file){
        if(String.IsNullOrEmpty(file)||Program.VerificationMode)return;
        RecordLibraryProject(file);
        try{var items=new[]{file}.Concat(ReadRecent()).Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToArray();
            using(var key=Registry.CurrentUser.CreateSubKey(RecentKey))key.SetValue("Recientes",items,RegistryValueKind.MultiString);}
        catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}catch(IOException){}
    }
    sealed class CommandEntry{
        internal string Section,Label;internal Keys Shortcut;internal Action Execute;internal bool NeedsProject;
        internal string KeyName,TitleKey,IndexKey,ShortcutKey;
        public override string ToString(){return Label;}
    }
    readonly List<CommandEntry> commands=new List<CommandEntry>();
    readonly List<CommandEntry> recentCommands=new List<CommandEntry>();
    static string CommandKey(string value){
        // Keep Japanese voiced kana and Indic vowel marks distinct.
        var text=value.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var key=new System.Text.StringBuilder(text.Length);
        bool latin=false;
        foreach(char ch in text){
            if(ch>='\u0300'&&ch<='\u036f'&&latin)continue;
            latin=ch>='a'&&ch<='z';
            if(ch!='&'&&ch!='…')key.Append(ch);
        }
        return key.ToString().Normalize();
    }
    CommandEntry[] FilterActions(string input){
        string query=CommandKey(input.Trim());
        var tokens=query.Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries);
        string key=query.Replace(" ","");
        var matches=new List<Tuple<int,CommandEntry>>();
        foreach(var cmd in commands){
            if(cmd.NeedsProject&&book==null)continue;
            if(cmd.IndexKey==null){
                cmd.KeyName=cmd.Shortcut==Keys.None?"":new KeysConverter().ConvertToString(cmd.Shortcut);
                cmd.TitleKey=CommandKey(cmd.Label);cmd.ShortcutKey=CommandKey(cmd.KeyName).Replace(" ","");
                cmd.IndexKey=cmd.TitleKey+" "+CommandKey(cmd.Section)+" "+cmd.ShortcutKey;
            }
            int score;
            if(query.Length==0){
                int pos=recentCommands.IndexOf(cmd);score=pos<0?10:pos;
            }else if(key==cmd.ShortcutKey||cmd.TitleKey==query)score=0;
            else if(cmd.TitleKey.StartsWith(query,StringComparison.Ordinal))score=1;
            else if(cmd.TitleKey.Contains(query))score=2;
            else if(tokens.All(t=>cmd.IndexKey.Contains(t)))score=3;
            else continue;
            matches.Add(Tuple.Create(score,cmd));
        }
        return matches.OrderBy(pair=>pair.Item1).Select(pair=>pair.Item2).ToArray();
    }
    void ExecuteChoice(CommandEntry choice){
        if(choice==null||choice.NeedsProject&&book==null)return;
        recentCommands.Remove(choice);recentCommands.Insert(0,choice);
        if(recentCommands.Count>6)recentCommands.RemoveAt(6);
        Safe(choice.Execute);
    }
    static bool WindowsVisuals{get{return Input.Native;}}
    void CheckActionSearch(){
        var available=FilterActions("");
        if(available.Length==0||available.Any(c=>c.NeedsProject&&book==null))throw new InvalidDataException("Ctrl+K / scope");
        foreach(var c in available.Where(c=>c.Shortcut!=Keys.None)){
            var match=FilterActions(c.KeyName).FirstOrDefault();
            if(match==null||match.Shortcut!=c.Shortcut)throw new InvalidDataException("Ctrl+K / "+c.KeyName);
        }
        if(CommandKey("Edición")!="edicion"||CommandKey("ガ")==CommandKey("カ")||FilterActions("9xx946a000").Length!=0)
            throw new InvalidDataException("Ctrl+K / Unicode");
    }
    sealed class JumpTarget {
        internal readonly D Volume,Node;
        internal readonly string Label,Context,Query;
        internal JumpTarget(D volume,D node){
            Volume=volume;Node=node;Label=Model.Name(node);
            Context=Model.Name(volume)+"   ·   "+Locale.T(Draft.Kind(node));
            Query=String.Join(" ",new[]{Label,Context,S(node,"act"),S(node,"synopsis"),Locale.T(S(node,"state"))});
        }
        string fragment;
        internal string Preview{get{return fragment??(fragment=Excerpt(Draft.Text(Node),3500));}}
        internal bool Matches(string[] terms){
            foreach(string term in terms)
                if(Query.IndexOf(term,StringComparison.CurrentCultureIgnoreCase)<0)return false;
            return true;
        }
        public override string ToString(){return Label+"  ·  "+Context;}
    }
    static string Excerpt(string value,int max){
        if(value.Length<=max)return value;
        if(Char.IsHighSurrogate(value[max-1]))max--;
        return value.Substring(0,max).TrimEnd()+"…";
    }
    void JumpToChapter(){
        if(book==null)return;
        foreach(var editor in Editors)editor.Sync();
        var rows=new List<JumpTarget>();
        foreach(var volume in saga==null?new List<D>{book}:saga.Books.ToList())
            foreach(var node in Draft.Nodes(volume))rows.Add(new JumpTarget(volume,node));
        if(rows.Count==0){MessageBox.Show(this,Locale.T("Manuscrito vacío"));return;}
        JumpTarget picked=null;
        using(var dialog=new Form{Text=Locale.T("Ir a capítulo"),Font=Font,BackColor=Surface.Mist,ForeColor=Surface.Ink,
            MinimumSize=new Size(500,360),StartPosition=FormStartPosition.CenterParent,Padding=new Padding(16),KeyPreview=true}){
            var bounds=Screen.FromControl(this).WorkingArea;
            dialog.Size=new Size(Math.Min(1030,bounds.Width-30),Math.Min(680,bounds.Height-40));
            var query=AtlasUi.TextField("",false);query.AccessibleName=Locale.T("Buscar capítulos");
            var list=new ListBox{Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,DrawMode=DrawMode.OwnerDrawFixed,
                ItemHeight=Math.Max(60,Font.Height*2+23),IntegralHeight=false,BackColor=Surface.Canvas,ForeColor=Surface.Ink,
                AccessibleName=Locale.T("Capítulos")};
            var count=AtlasUi.Title("",11);count.Margin=Padding.Empty;count.Dock=DockStyle.Top;
            count.Padding=new Padding(10);count.BackColor=Surface.Dark;count.ForeColor=Surface.ChromeInk;
            var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Padding=Padding.Empty};
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,42));grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,58));
            var left=new PaintedPanel{Dock=DockStyle.Fill,BackColor=Surface.Canvas,Margin=new Padding(0,0,6,0)};
            left.Controls.Add(list);left.Controls.Add(count);
            var right=new PaintedPanel{Dock=DockStyle.Fill,BackColor=Surface.Canvas,Padding=new Padding(12),Margin=new Padding(6,0,0,0)};
            Action<string,string,string> show;var preview=ChapterReader.Create(out show);right.Controls.Add(preview);
            grid.Controls.Add(left,0,0);grid.Controls.Add(right,1,0);
            var bar=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Bottom,Padding=new Padding(0,10,0,0),FlowDirection=FlowDirection.RightToLeft};
            Action open=()=>{picked=list.SelectedItem as JumpTarget;if(picked!=null)dialog.DialogResult=DialogResult.OK;};
            var accept=Surface.Button("Abrir",open,true);
            var cancel=Surface.Button("Cancelar",()=>dialog.DialogResult=DialogResult.Cancel);
            bar.Controls.Add(accept);bar.Controls.Add(cancel);
            dialog.AcceptButton=accept;dialog.CancelButton=cancel;
            var title=AtlasUi.Title(Locale.T("Ir a capítulo")+"     ·     Ctrl + J",17);title.Dock=DockStyle.Top;title.Padding=new Padding(0,0,0,12);
            dialog.Controls.Add(grid);dialog.Controls.Add(new FieldFrame(query));dialog.Controls.Add(title);dialog.Controls.Add(bar);
            list.DrawItem+=(s,e)=>{
                if(e.Index<0||e.Index>=list.Items.Count)return;
                var row=(JumpTarget)list.Items[e.Index];var r=e.Bounds;
                bool selected=(e.State&DrawItemState.Selected)!=0;
                using(var brush=new SolidBrush(selected?Surface.Tint:Surface.Canvas))e.Graphics.FillRectangle(brush,r);
                if(selected)using(var brush=new SolidBrush(Surface.Active))e.Graphics.FillRectangle(brush,r.Left,r.Top,4,r.Height);
                var flags=TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter;
                var rect=new Rectangle(13,r.Top+6,Math.Max(1,r.Width-24),Font.Height+4);
                using(var bold=new Font(Font,FontStyle.Bold))TextRenderer.DrawText(e.Graphics,row.Label,bold,rect,Surface.Ink,flags);
                rect.Offset(0,Font.Height+5);TextRenderer.DrawText(e.Graphics,row.Context,Font,rect,Surface.Muted,flags);
                if(selected&&list.Focused)e.DrawFocusRectangle();
            };
            Action update=()=>{
                var row=list.SelectedItem as JumpTarget;accept.Enabled=row!=null;
                if(row==null){show(Locale.T("Sin coincidencias"),"","");return;}
                show(row.Label,Excerpt(S(row.Node,"synopsis"),600),row.Preview);
            };
            bool filtering=false;
            var matches=new List<JumpTarget>(rows.Count);
            Action filter=()=>{
                var terms=query.Text.Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries);
                filtering=true;list.BeginUpdate();
                try{
                    matches.Clear();int selected=0;
                    foreach(var row in rows)if(row.Matches(terms)){
                        if(row.Node==chapter)selected=matches.Count;
                        matches.Add(row);
                    }
                    list.Items.Clear();list.Items.AddRange(matches.ToArray());
                    if(list.Items.Count>0)list.SelectedIndex=selected;
                    count.Text=Locale.T("Capítulos")+"   ·   "+list.Items.Count+" / "+rows.Count;
                }finally{list.EndUpdate();filtering=false;}
                update();
            };
            list.SelectedIndexChanged+=(s,e)=>{if(!filtering)update();};
            list.MouseDoubleClick+=(s,e)=>{if(list.IndexFromPoint(e.Location)>=0)open();};
            query.TextChanged+=(s,e)=>filter();
            query.KeyDown+=(s,e)=>{
                if(list.Items.Count==0||e.KeyCode!=Keys.Down&&e.KeyCode!=Keys.Up)return;
                e.SuppressKeyPress=true;list.SelectedIndex=Math.Max(0,Math.Min(list.Items.Count-1,list.SelectedIndex+(e.KeyCode==Keys.Down?1:-1)));
            };
            dialog.Shown+=(s,e)=>query.Focus();filter();
            if(dialog.ShowDialog(this)!=DialogResult.OK||picked==null)return;
        }
        var target=picked.Volume==book?this:GoVolume(picked.Volume,false);
        target.SetChapter(picked.Node);target.Switch("Manuscrito");target.text.Focus();
    }
    void CommandPalette(){
        if(WindowsVisuals){ExecuteChoice(WindowsPalette());return;}
        using(var dialog=new Form{Text=Locale.T("Buscar una acción"),StartPosition=FormStartPosition.CenterParent,
            Font=Font,Size=new Size(650,480),MinimumSize=new Size(430,300),Padding=new Padding(16),BackColor=Surface.Canvas,ShowInTaskbar=false}){
            var field=AtlasUi.TextField("",false);field.AccessibleName=Locale.T("Nombre de la acción");
            var frame=new FieldFrame(field);
            var results=new ListBox{Dock=DockStyle.Fill,IntegralHeight=false,BorderStyle=BorderStyle.None,AccessibleName=Locale.T("Acciones disponibles"),DrawMode=DrawMode.OwnerDrawFixed};
            results.ItemHeight=Font.Height*2+12;
            results.DrawItem+=(s,e)=>{if(e.Index<0)return;var entry=(CommandEntry)results.Items[e.Index];
                bool selected=(e.State&DrawItemState.Selected)!=0;using(var b=new SolidBrush(selected?Surface.Tint:Surface.Canvas))e.Graphics.FillRectangle(b,e.Bounds);
                var rect=Rectangle.Inflate(e.Bounds,-1,-2);if(selected)Surface.Fill(e.Graphics,rect,Surface.Tint,6);
                string shortcut=entry.KeyName;
                int tag=TextRenderer.MeasureText(shortcut,Font).Width+12;
                var flags=TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix;
                TextRenderer.DrawText(e.Graphics,entry.Label,Font,new Rectangle(12,e.Bounds.Y+3,Math.Max(1,e.Bounds.Width-tag-18),Font.Height+3),Surface.Ink,flags);
                TextRenderer.DrawText(e.Graphics,entry.Section,Font,new Point(12,e.Bounds.Y+Font.Height+4),Surface.Muted);
                TextRenderer.DrawText(e.Graphics,shortcut,Font,new Rectangle(e.Bounds.Right-tag,e.Bounds.Y,tag-4,e.Bounds.Height),Surface.Navy,TextFormatFlags.Right|TextFormatFlags.VerticalCenter);};
            var count=new Label{AutoSize=true,Dock=DockStyle.Bottom,ForeColor=Surface.Muted,Padding=new Padding(3,8,0,0)};
            Action filter=()=>{results.BeginUpdate();try{results.Items.Clear();
                results.Items.AddRange(FilterActions(field.Text));
                if(results.Items.Count>0)results.SelectedIndex=0;
                count.Text=results.Items.Count==0?Locale.T("Sin coincidencias"):Locale.F("{0} acciones", results.Items.Count);
            }finally{results.EndUpdate();}};
            Action accept=()=>{if(results.SelectedItem!=null)dialog.DialogResult=DialogResult.OK;};
            field.TextChanged+=(s,e)=>filter();results.DoubleClick+=(s,e)=>accept();dialog.KeyPreview=true;
            dialog.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape){dialog.DialogResult=DialogResult.Cancel;}
                else if(e.KeyCode==Keys.Enter)accept();
                else if(field.Focused&&(e.KeyCode==Keys.Down||e.KeyCode==Keys.Up)&&results.Items.Count>0)
                    results.SelectedIndex=Math.Max(0,Math.Min(results.Items.Count-1,results.SelectedIndex+(e.KeyCode==Keys.Down?1:-1)));
                else return;e.SuppressKeyPress=true;};
            var title=AtlasUi.Title(Locale.T("Buscar una acción"),17);title.Dock=DockStyle.Top;title.Padding=new Padding(0,0,0,8);
            dialog.Controls.Add(results);dialog.Controls.Add(count);dialog.Controls.Add(frame);dialog.Controls.Add(title);
            filter();dialog.Shown+=(s,e)=>field.Focus();
            if(dialog.ShowDialog(this)==DialogResult.OK){var choice=results.SelectedItem as CommandEntry;ExecuteChoice(choice);}
        }
    }
    readonly ToolStrip rail=new ToolStrip{Dock=DockStyle.Left,AutoSize=false,CanOverflow=false,
        GripStyle=ToolStripGripStyle.Hidden,LayoutStyle=ToolStripLayoutStyle.VerticalStackWithOverflow,
        Padding=new Padding(3,14,3,6),AccessibleName=Locale.T("Espacios de trabajo")};
    void BuildHeader(){
        var sections=menu.Items.Cast<ToolStripItem>().ToArray();var brand=new ToolStripMenuItem("WORL-D   "+Program.Revision,logo.ToBitmap()){
            Font=new Font("Segoe UI",12,FontStyle.Bold),ToolTipText=Locale.T("Menú del programa"),Margin=new Padding(4,6,12,6),Padding=new Padding(7,2,9,2)};
        menu.Items.Clear();brand.DropDownItems.AddRange(sections);
        brand.DropDown.Padding=new Padding(4);brand.DropDown.Font=Font;brand.DropDown.Renderer=new StudioRenderer(false);
        foreach(var item in sections.OfType<ToolStripMenuItem>()){item.Font=Font;item.Padding=new Padding(8,5,8,5);foreach(ToolStripItem cmd in item.DropDownItems)cmd.Padding=new Padding(8,6,8,6);item.DropDown.Padding=new Padding(5);item.DropDown.Renderer=new StudioRenderer(false);}
        menu.Items.Add(brand);menu.AutoSize=true;menu.CanOverflow=true;menu.ImageScalingSize=new Size(20,20);
        menu.Padding=new Padding(7,4,7,4);menu.MinimumSize=new Size(0,Font.Height+25);menu.ShowItemToolTips=true;menu.Renderer=new StudioRenderer(true);menu.BackColor=Surface.Dark;
        foreach(var area in new[]{"Manuscrito","Universo","Mapa","Cronología","Tipos"}){
            string target=area;
            var b=new ToolStripButton(Locale.T(area),Surface.Glyph(area,Surface.ChromeInk)){Margin=new Padding(2,3,2,3),Padding=new Padding(10,9,10,9),TextImageRelation=TextImageRelation.ImageBeforeText,TextAlign=ContentAlignment.MiddleLeft,ImageAlign=ContentAlignment.MiddleLeft,ToolTipText=Locale.T(area),AccessibleName=Locale.T(area)};
            b.CheckedChanged+=(s,e)=>b.Image=Surface.Glyph(target,b.Checked?Color.White:Surface.ChromeInk);
            b.Click+=(s,e)=>Safe(()=>Switch(target));rail.Items.Add(b);sectionButtons.Add(area,b);workspaceActions.Add(b);
        }
        var atelier=new ToolStripButton(Locale.T("Taller"),Surface.Glyph("Taller",Surface.ChromeInk)){
            Padding=new Padding(10,9,10,9),Margin=new Padding(2,3,2,3),ToolTipText=Locale.T("Taller narrativo")+"   Ctrl+Shift+T",
            AccessibleName=Locale.T("Taller narrativo"),TextAlign=ContentAlignment.MiddleLeft,ImageAlign=ContentAlignment.MiddleLeft};
        atelier.Click+=(s,e)=>Safe(()=>Workshop(false));rail.Items.Add(atelier);workspaceActions.Add(atelier);
        var board=new ToolStripButton(Locale.T("Corcho visual"),Surface.Glyph("Corcho",Surface.ChromeInk)){
            Padding=new Padding(10,9,10,9),Margin=new Padding(2,3,2,3),ToolTipText=Locale.T("Corcho visual")+"   Ctrl+Shift+B",
            AccessibleName=Locale.T("Corcho visual"),TextAlign=ContentAlignment.MiddleLeft,ImageAlign=ContentAlignment.MiddleLeft};
        board.Click+=(s,e)=>Safe(OpenStoryBoard);rail.Items.Add(board);workspaceActions.Add(board);
        var palette=new ToolStripButton(Locale.T("Buscar una acción    Ctrl+K"),Surface.Glyph("Buscar",Surface.ChromeInk)){AccessibleName=Locale.T("Buscar una acción"),Margin=new Padding(8,3,8,3),Padding=new Padding(10,4,10,4)};
        menuSearch=palette;palette.Click+=(s,e)=>CommandPalette();menu.Items.Add(palette);
        quickSave=HeaderAction("Guardar",()=>Save(false),true);
        HeaderAction("Buscar en novela",SearchProject,true);
        libraryCommand=HeaderAction("Biblioteca",ReturnToLibrary,true);
    }
    ToolStripButton menuSearch,libraryCommand;
    ToolStripButton HeaderAction(string label,Action action,bool withText){
        string caption=Locale.T(label);
        var b=new ToolStripButton(caption,Surface.Glyph(label,Surface.ChromeInk)){DisplayStyle=withText?ToolStripItemDisplayStyle.ImageAndText:ToolStripItemDisplayStyle.Image,
            Alignment=ToolStripItemAlignment.Right,Margin=new Padding(2,5,2,5),Padding=new Padding(5),ToolTipText=caption,AccessibleName=caption};
        b.Click+=(s,e)=>Safe(action);menu.Items.Add(b);workspaceActions.Add(b);return b;
    }
    Control desktopRail,desktopHeader;
    Action<bool,bool> setDesktopSize;
    Action refreshDesktop;
    Action verifyDesktop;
    void BuildChrome(){
        rail.CanOverflow=true;rail.Renderer=new StudioRenderer(true);rail.BackColor=Surface.Dark;rail.ImageScalingSize=new Size(26,26);
        foreach(var entry in rail.Items.OfType<ToolStripButton>()){
            entry.TextImageRelation=TextImageRelation.ImageAboveText;
            entry.ImageAlign=entry.TextAlign=ContentAlignment.MiddleCenter;
            entry.Padding=new Padding(7,8,7,8);entry.Margin=new Padding(4,3,4,3);
        }
        rail.Width=Math.Max(88,rail.Items.OfType<ToolStripButton>().Max(b=>b.GetPreferredSize(Size.Empty).Width)+12);
        work.Controls.Add(rail);work.Padding=Padding.Empty;
        page.Padding=Padding.Empty;page.BackColor=Surface.Mist;
        tools.Padding=new Padding(4);
        tools.BackColor=Surface.Line;tools.Font=new Font("Segoe UI",9);
        split.Panel1.Padding=new Padding(12,10,10,12);split.BackColor=Surface.Line;
        projectName=new Label{Dock=DockStyle.Top,Height=45,Font=new Font("Segoe UI",13,FontStyle.Bold),ForeColor=Color.White,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
        projectName.Height=2*projectName.Font.Height+10;
        projectName.FontChanged+=(s,e)=>projectName.Height=2*projectName.Font.Height+10;
        split.Panel1.Controls.Add(projectName);
        jumpButton=Surface.Button("Ir a capítulo",()=>Safe(JumpToChapter));
        jumpButton.Text=Locale.T("Ir a capítulo")+"    Ctrl+J";jumpButton.AccessibleName=Locale.T("Ir a capítulo");jumpButton.Dock=DockStyle.Bottom;
        split.Panel1.Controls.Add(jumpButton);
        newItem=Surface.Button("+ Capítulo",()=>Safe(CreateFromSection),true);newItem.Dock=DockStyle.Bottom;split.Panel1.Controls.Add(newItem);
        Surface.ListRows(nav,false,false);split.Panel1.BackColor=Surface.Canvas;projectName.ForeColor=Surface.Ink;listHeading.ForeColor=Surface.Navy;
        StyleOutline();
        BuildNavigator();
        breadcrumb=new Panel{Dock=DockStyle.Top,Height=35,BackColor=Surface.Canvas,Padding=new Padding(12,0,8,0)};
        page.Controls.Remove(head);head.Dock=DockStyle.Fill;head.Font=new Font("Segoe UI",11,FontStyle.Bold);head.ForeColor=Surface.Ink;head.AutoEllipsis=true;
        breadcrumb.Controls.Add(head);var focus=Surface.Button("Foco",()=>Safe(ToggleFocus));focus.AccessibleDescription=Locale.T("Modo de escritura sin distracciones, F11");
        focusButton=focus;focus.Dock=DockStyle.Right;breadcrumb.Controls.Add(focus);page.Controls.Add(breadcrumb);
        foldButton=Surface.Button("⌃",FoldRibbon);foldButton.Dock=DockStyle.Right;
        foldButton.Font=new Font("Segoe UI",11,FontStyle.Bold);breadcrumb.Controls.Add(foldButton);
        Action fitCrumb=()=>breadcrumb.Height=Math.Max(head.Font.Height+8,focus.PreferredSize.Height+4);
        focus.HandleCreated+=(s,e)=>fitCrumb();focus.FontChanged+=(s,e)=>fitCrumb();fitCrumb();
        details.HeaderStyle=ColumnHeaderStyle.Nonclickable;details.BorderStyle=BorderStyle.None;details.BackColor=Surface.Canvas;
        details.Font=new Font("Segoe UI",10);details.ForeColor=Surface.Ink;
        status.Padding=new Padding(12,3,12,3);status.BackColor=Surface.Dark;status.ForeColor=Surface.ChromeInk;status.Font=new Font("Segoe UI",9); Surface.FitCaption(status);status.AutoEllipsis=true;status.UseMnemonic=false;head.UseMnemonic=false;projectName.UseMnemonic=false;
        if(WindowsVisuals)InstallDesktop();
        Action resizeRail=()=>{
            bool compact=ClientSize.Width<NavigatorPixels(1000)||ClientSize.Height<NavigatorPixels(630);
            foreach(var command in menu.Items.OfType<ToolStripButton>())
                command.DisplayStyle=compact?ToolStripItemDisplayStyle.Image:ToolStripItemDisplayStyle.ImageAndText;
            bool icons=compact||ClientSize.Width<NavigatorPixels(1450);
            foreach(var pair in rail.Items.OfType<ToolStripButton>())pair.DisplayStyle=icons?ToolStripItemDisplayStyle.Image:ToolStripItemDisplayStyle.ImageAndText;
            rail.Width=icons?68:Math.Max(88,rail.Items.OfType<ToolStripButton>().Max(b=>b.GetPreferredSize(Size.Empty).Width)+12);
            if(setDesktopSize!=null)setDesktopSize(compact,icons);
            RefreshChromeMetrics();
        };SizeChanged+=(s,e)=>resizeRail();resizeRail();
    }
    int NavigatorPixels(int value){return (int)Math.Round(value*split.DeviceDpi/96.0);}
    int NavigatorDips(int value){return (int)Math.Round(value*96.0/split.DeviceDpi);}
    void BuildNavigator(){
        AccessibleDescription=Locale.T("Panel de proyecto. Ctrl+Mayús+L para mostrarlo u ocultarlo.");
        split.Panel1.AccessibleName=Locale.T("Panel de proyecto");
        navigatorButton=HeaderAction("Panel de proyecto",ToggleNavigator,true);
        navigatorButton.Image=Surface.Glyph("Panel",Surface.ChromeInk);
        navigatorButton.CheckOnClick=false;
        navigatorButton.AccessibleDescription=Locale.T("Ctrl+Mayús+L");
        try{
            using(var key=Registry.CurrentUser.OpenSubKey(RecentKey)){
                if(key!=null){
                    object width=key.GetValue("AnchoPanelProyecto");
                    if(width is int)navigatorWidth=Math.Max(216,Math.Min(560,(int)width));
                    navigatorHidden=Object.Equals(key.GetValue("PanelProyectoOculto"),1);
                }
            }
        }catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}catch(IOException){}
        Disposed+=(s,e)=>navigatorTips.Dispose();
        split.SizeChanged+=(s,e)=>LayoutNavigator();
        split.UserResized+=()=>{
            if(layingOutNavigator||split.Panel1Collapsed||!work.Visible)return;
            navigatorWidth=Math.Max(216,Math.Min(560,NavigatorDips(split.SplitterDistance)));
            SaveNavigatorPreferences();
        };
        split.Paint+=(s,e)=>{
            if(split.Panel1Collapsed)return;
            var grip=split.SplitterRectangle;
            using(var brush=new SolidBrush(Surface.Divider))
                for(int offset=-8;offset<=8;offset+=8)e.Graphics.FillEllipse(brush,grip.Left+grip.Width/2-2,grip.Top+grip.Height/2+offset,4,4);
        };
        chapterTree.ShowNodeToolTips=true;
        string previousTip="";
        nav.MouseMove+=(s,e)=>{
            int index=nav.IndexFromPoint(e.Location);
            string label=index==ListBox.NoMatches?"":nav.GetItemText(nav.Items[index]);
            string tip=TextRenderer.MeasureText(label,nav.Font).Width+26>nav.ClientSize.Width?label:"";
            if(tip!=previousTip){previousTip=tip;navigatorTips.SetToolTip(nav,tip);}
        };
    }
    void LayoutNavigator(){
        if(navigatorButton==null||book==null||!work.Visible||layingOutNavigator)return;
        layingOutNavigator=true;
        try{
            bool compact=view=="Manuscrito"&&chapter!=null&&split.ClientSize.Width<NavigatorPixels(920)&&
                (split.ClientSize.Height<NavigatorPixels(650)||split.ClientSize.Width<NavigatorPixels(760));
            bool collapsed=navigatorHidden||fullscreen||(compact&&!forceNavigator);
            split.Panel1Collapsed=collapsed;
            navigatorButton.Checked=!collapsed;
            navigatorButton.ToolTipText=collapsed?Locale.T("Mostrar panel de proyecto (Ctrl+Mayús+L)"):Locale.T("Ocultar panel de proyecto (Ctrl+Mayús+L)");
            navigatorButton.AccessibleName=collapsed?Locale.T("Mostrar panel de proyecto"):Locale.T("Ocultar panel de proyecto");
            if(refreshDesktop!=null)refreshDesktop();
            if(collapsed)return;
            int grip=NavigatorPixels(10),minimum=NavigatorPixels(216),reserved=NavigatorPixels(430);
            split.MaximumDistance=NavigatorPixels(560);
            if(split.ClientSize.Width<minimum+reserved+grip)return;
            if(split.SplitterWidth!=grip)split.SplitterWidth=grip;
            split.Panel2MinSize=reserved;
            split.Panel1MinSize=minimum;
            int desired=Math.Min(NavigatorPixels(navigatorWidth),split.ClientSize.Width-reserved-grip);
            split.SetDistance(desired);
            split.Invalidate();
        }finally{layingOutNavigator=false;}
    }
    void ChangeNavigatorWidth(int delta){
        navigatorWidth=Math.Max(216,Math.Min(560,navigatorWidth+delta));
        LayoutNavigator();SaveNavigatorPreferences();
    }
    bool forceNavigator;
    void ToggleNavigator(){
        if(book==null)return;
        bool reveal=fullscreen||split.Panel1Collapsed;forceNavigator=reveal;
        fullscreen=false;navigatorHidden=!reveal;
        if(!navigatorHidden&&!fullscreen){UpdateChrome();if(view=="Manuscrito")chapterTree.Focus();else nav.Focus();}
        else{UpdateChrome();if(view=="Manuscrito"&&chapter!=null)text.Focus();}
        SaveNavigatorPreferences();
    }
    void SaveNavigatorPreferences(){
        try{using(var key=Registry.CurrentUser.CreateSubKey(RecentKey)){
            key.SetValue("AnchoPanelProyecto",navigatorWidth);key.SetValue("PanelProyectoOculto",navigatorHidden?1:0);
        }}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}catch(IOException){}
    }
    internal void CheckNavigator(){
        bool hidden=navigatorHidden;
        int width=navigatorWidth;
        try{
            book=Model.New("Proyecto de prueba del panel");
            chapter=Model.Chapter("Título que debe caber al ampliar el panel","Parte I");
            A(book,"chapters").Add(chapter);
            navigatorHidden=false;navigatorWidth=312;
            ShowInTaskbar=false;Opacity=0;Show();Switch("Manuscrito");PerformLayout();
            int visible=split.SplitterDistance;
            if(split.Panel1Collapsed||visible<NavigatorPixels(216)||chapterTree.SelectedNode.Tag!=chapter)
                throw new InvalidDataException("No se aplicó el ancho de proyecto al abrir.");
            navigatorWidth=410;LayoutNavigator();
            if(split.SplitterDistance<=visible)throw new InvalidDataException("El panel no acepta el nuevo ancho.");
            int wide=split.SplitterDistance;
            navigatorHidden=true;LayoutNavigator();Switch("Universo");Switch("Tipos");Switch("Manuscrito");
            if(!split.Panel1Collapsed||chapterTree.SelectedNode.Tag!=chapter)
                throw new InvalidDataException("Cambiar de vista alteró el panel plegado o el capítulo seleccionado.");
            navigatorHidden=false;LayoutNavigator();
            if(split.Panel1Collapsed||split.SplitterDistance!=wide)
                throw new InvalidDataException("El panel no recuperó su ancho.");
        }finally{
            book=null;chapter=null;navigatorHidden=hidden;navigatorWidth=width;Hide();Opacity=1;
        }
    }
    void StyleOutline(){
        chapterTree.BackColor=Surface.Canvas;chapterTree.ForeColor=Surface.Ink;chapterTree.ItemHeight=chapterTree.Font.Height+12;
        chapterTree.FontChanged+=(s,e)=>chapterTree.ItemHeight=chapterTree.Font.Height+12;
        chapterTree.DrawMode=TreeViewDrawMode.OwnerDrawAll;chapterTree.FullRowSelect=true;chapterTree.ShowLines=false;
        chapterTree.DrawNode+=(sender,e)=>{
            var tree=chapterTree;int y=e.Bounds.Y,h=tree.ItemHeight;var row=new Rectangle(0,y,tree.ClientSize.Width,h);
            using(var bg=new SolidBrush(Surface.Canvas))e.Graphics.FillRectangle(bg,row);
            bool active=e.Node.IsSelected;bool folder=e.Node.Tag==null||e.Node.Nodes.Count>0;
            int x=Math.Max(8,Math.Min(row.Width/2,10+e.Node.Level*tree.Indent));
            if(active)Surface.Fill(e.Graphics,Rectangle.Inflate(row,-2,-2),Surface.Active);
            if(active)using(var mark=new Pen(Surface.Canary,2))e.Graphics.DrawLine(mark,4,y+8,4,y+h-8);
            if(folder){
                using(var pen=new Pen(active?Surface.Canary:Surface.Navy,1.5f)){int mid=y+h/2;
                    if(e.Node.IsExpanded)e.Graphics.DrawLines(pen,new[]{new Point(x,mid-2),new Point(x+4,mid+2),new Point(x+8,mid-2)});
                    else e.Graphics.DrawLines(pen,new[]{new Point(x+2,mid-4),new Point(x+6,mid),new Point(x+2,mid+4)});}
            }else e.Graphics.DrawImage(Surface.Glyph("Manuscrito",active?Color.White:Surface.Navy),x,y+(h-16)/2,16,16);
            int left=x+(folder?16:23);
            TextRenderer.DrawText(e.Graphics,e.Node.Text,tree.Font,new Rectangle(left,y,Math.Max(1,row.Width-left-6),h),
                active?Color.White:(folder?Surface.Navy:Surface.Ink),TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            if(active&&tree.Focused)ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(row,-5,-4));
        };
    }
    void CreateFromSection(){
        if(view=="Manuscrito")EditChapter(true);else if(view=="Tipos")NewType();else if(view=="Cronología")EditEvent(true);else EditEntity(true);
    }
    void ToggleFocus(){
        if(book==null)return;fullscreen=!fullscreen;Switch("Manuscrito");
    }
    void UpdateChrome(){
        foreach(var it in workspaceActions)it.Visible=book!=null;
        if(desktopRail!=null){desktopRail.Visible=!fullscreen&&book!=null;refreshDesktop();}
        if(book==null||projectName==null)return;
        volumeBar.Visible=saga!=null&&!fullscreen;rail.Visible=!fullscreen;finder.Visible=typeFilter.Visible=archiveFilter.Visible=view=="Universo";
        projectName.Text=S(book,"name");navigatorTips.SetToolTip(projectName,projectName.Text);
        newItem.Text=view=="Manuscrito"?Locale.T("+ Capítulo"):view=="Tipos"?Locale.T("+ Tipo"):view=="Cronología"?Locale.T("+ Acontecimiento"):Locale.T("+ Ficha");
        if(view=="Manuscrito"&&chapter!=null)head.Text=(S(chapter,"act")==""?Locale.T("Manuscrito"):S(chapter,"act"))+"   /   "+S(chapter,"title");
        breadcrumb.Visible=true;
        focusButton.Visible=view=="Manuscrito"&&chapter!=null;
        focusButton.Text=fullscreen?Locale.T("Salir del modo foco"):Locale.T("Modo foco");
        jumpButton.Visible=view=="Manuscrito"&&!fullscreen&&book!=null;
        foldButton.Visible=view=="Manuscrito"&&chapter!=null&&!fullscreen;
        foldButton.Text=ribbonHidden?"▾":"▴";
        foldButton.AccessibleName=ribbonHidden?Locale.T("Mostrar herramientas"):Locale.T("Ocultar herramientas");
        navigatorTips.SetToolTip(foldButton,foldButton.AccessibleName+"   Ctrl+F1");
        if(view=="Manuscrito"&&chapter!=null)tools.Visible=!fullscreen&&!ribbonHidden;
        if(view!="Manuscrito"){
            string area=Locale.T(view);
            if(head.Text==view)head.Text=area;
            else if(head.Text!=area&&!head.Text.StartsWith(area+"   /   ",StringComparison.Ordinal))head.Text=area+"   /   "+head.Text;
        }
        RefreshChromeMetrics();
        LayoutNavigator();
        if(view=="Manuscrito")LayoutDrawer();
    }
    bool? inspectorChoice;
    bool InspectorWanted(){return inspectorChoice??(deskArea.ClientSize.Width>=860);}
}
}
