using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using D=System.Collections.Generic.Dictionary<string,object>;
using L=System.Collections.Generic.List<object>;

namespace WorldDesktop {
internal static class StoryBoardSettings {
    const string Key="storyBoard";
    internal const int Limit=12000;

    static D Part(D book,string name){
        object raw,state;
        var board=book.TryGetValue(Key,out raw)?raw as D:null;
        return board!=null&&board.TryGetValue(name,out state)?state as D:null;
    }

    internal static Point? Location(D book,string id){
        var positions=Part(book,"positions");
        object raw;var pair=positions!=null&&positions.TryGetValue(id,out raw)?raw as L:null;
        return pair!=null&&pair.Count==2?new Point((int)pair[0],(int)pair[1]):(Point?)null;
    }

    internal static Color ColorOf(D book,NarrativeEdge edge){
        var colors=Part(book,"colors");
        object value;
        if(colors!=null&&(colors.TryGetValue(edge.Id,out value)||colors.TryGetValue("kind/"+edge.Kind,out value)))
            return Color.FromArgb(unchecked((int)0xff000000)|(int)value);
        int[] light={0x6a4b9d,0x307b6f,0x385caa,0x91600e,0xa43762};
        int[] dark={0xbc9eed,0x72d1bf,0x99b5fa,0xf2c774,0xf18dad};
        return Color.FromArgb(unchecked((int)0xff000000)|(StudioPalette.Current.Key=="dark"?dark:light)[(int)edge.Kind]);
    }

    internal static void Save(D book,string category,string key,object value){
        object raw;
        var next=new D(book.TryGetValue(Key,out raw)?(D)raw:new D());
        var values=new D(Part(book,category)??new D());
        if(value==null)values.Remove(key);else values[key]=value;
        next[category]=values;
        var projection=new D(book);projection[Key]=next;
        ValidateStored(projection);ProjectStorage.CheckSize(projection);
        book[Key]=next;
    }
    internal static void StoreLocation(D book,string id,Point location){
        Save(book,"positions",id,new L{Math.Max(14,Math.Min(Limit,location.X)),
            Math.Max(14,Math.Min(Limit,location.Y))});
    }
    internal static void StoreColor(D book,string id,Color? color){
        Save(book,"colors",id,color.HasValue?(object)(color.Value.ToArgb()&0xffffff):null);
    }

    internal static IEnumerable<KeyValuePair<string,D>> Views(D book){
        return (Part(book,"views")??new D()).Select(pair=>new KeyValuePair<string,D>(pair.Key,(D)pair.Value));
    }

    internal static void SaveView(D book,string title,D projection){
        if(title.Length<1||title.Length>90)throw new InvalidDataException(Locale.T("Usa un nombre de vista de 1 a 90 caracteres."));
        Save(book,"views",title,projection);
    }

    internal static void ValidateStored(D book){
        object raw;
        if(!book.TryGetValue(Key,out raw))return;
        if(!(raw is D))throw new InvalidDataException(Locale.T("La configuración del corcho no es válida."));
        foreach(string name in new[]{"positions","colors","views"}){
            var state=(D)raw;object values;
            if(!state.TryGetValue(name,out values))continue;
            var part=values as D;
            if(part==null||part.Count>20000)throw new InvalidDataException(Locale.T("La configuración del corcho no es válida."));
            foreach(var pair in part){
                var coordinates=pair.Value as L;
                bool valid;
                if(name=="colors")valid=pair.Value is int&&(int)pair.Value>=0&&(int)pair.Value<=0xffffff;
                else if(name=="views")valid=part.Count<=100&&StoryBoardView.Valid(pair.Value as D);
                else valid=coordinates!=null&&coordinates.Count==2&&coordinates.All(axis=>axis is int&&(int)axis>=14&&(int)axis<=Limit);
                if(!valid)throw new InvalidDataException(Locale.T("La configuración del corcho no es válida."));
            }
        }
    }
}

internal static class StoryBoardView {
    internal const int BatchSize=100;
    static readonly int[] Limits={4,3,3,2,5,2};
    internal static D Create(string filter,int scope,int layout,int zoom,int links,int kind,int depth,string category,string root){
        return new D{{"filter",filter},{"scope",scope},{"layout",layout},{"zoom",zoom},{"links",links},
            {"kind",kind},{"depth",depth},{"category",category},{"root",root}};
    }
    internal static bool Valid(D view){
        if(view==null)return false;
        int n=0;
        foreach(string key in new[]{"scope","layout","zoom","links","kind","depth"}){
            object raw;
            if(!view.TryGetValue(key,out raw)||!(raw is int)||(int)raw<0||(int)raw>Limits[n++])return false;
        }
        foreach(string key in new[]{"filter","category","root"}){
            object raw;
            if(!view.TryGetValue(key,out raw)||!(raw is string)||((string)raw).Length>500)return false;
        }
        return true;
    }
    internal static IList<D> Slice(IEnumerable<D> records,int page){
        return records.Skip(page*BatchSize).Take(BatchSize).ToList();
    }
}

internal sealed class StoryBoardSurface : ScrollSurface {
    sealed class Card {
        internal readonly D Record;
        internal readonly string Id;
        internal Rectangle Bounds;
        internal Card(D record,Rectangle bounds){Record=record;Id=Model.S(record,"id");Bounds=bounds;}
    }
    readonly List<Card> cards=new List<Card>();
    readonly Dictionary<string,Card> byId=new Dictionary<string,Card>(StringComparer.Ordinal);
    readonly List<Tuple<string,Point>> captions=new List<Tuple<string,Point>>();
    List<NarrativeEdge> edges=new List<NarrativeEdge>();
    readonly Dictionary<NarrativeEdge,int> lanes=new Dictionary<NarrativeEdge,int>();
    D book;
    IList<D> records=new List<D>();
    int layout,zoom=100;
    bool showConnectors=true,layoutRunning;
    string selected="";
    Point dragStart,dragPoint,panStart,panOffset;
    bool panning;
    Card dragging;
    Font cardTitle,caption;
    internal Action<D> Activate;
    internal Action<D> CardPressed;
    internal Action FrameMoved;
    internal Size Extent{get{return AutoScrollMinSize;}}
    internal IEnumerable<Rectangle> Overview{get{return cards.Select(item=>item.Bounds);}}
    internal Rectangle VisiblePart{get{return new Rectangle(-AutoScrollPosition.X,-AutoScrollPosition.Y,ClientSize.Width,ClientSize.Height);}}
    internal void CenterAt(Point point){ScrollTo(new Point(Math.Max(0,point.X-ClientSize.Width/2),Math.Max(0,point.Y-ClientSize.Height/2)));}
    internal void FocusCard(string id){Select(id,true);}
    internal void FrameSelected(){
        Card current;
        if(byId.TryGetValue(selected,out current))
            CenterAt(new Point(current.Bounds.Left+current.Bounds.Width/2,current.Bounds.Top+current.Bounds.Height/2));
    }
    protected override void ViewportMoved(){base.ViewportMoved();if(FrameMoved!=null)FrameMoved();}

    internal Action SelectionChanged;
    internal Action<D,Point> Moved;
    internal Action Collision;
    internal Action<NarrativeEdge> PickEdge;
    internal string Selected{get{return selected;}}

    internal StoryBoardSurface(){
        Dock=DockStyle.Fill;AutoScroll=true;BackColor=Surface.Mist;TabStop=true;AccessibleName=Locale.T("Corcho visual");
        SetStyle(ControlStyles.Selectable,true);
        FontChanged+=(s,e)=>Arrange();
        ClientSizeChanged+=(s,e)=>Arrange();
        Disposed+=(s,e)=>{if(cardTitle!=null)cardTitle.Dispose();if(caption!=null)caption.Dispose();};
    }

    internal void VerifyCards(int expected){
        if(cards.Count!=expected||cards.Any(card=>card.Bounds.Width<=0||card.Bounds.Height<=0))
            throw new InvalidDataException("Faltan tarjetas o no tienen dimensiones visibles.");
        for(int i=0;i<cards.Count;i++)
            for(int j=i+1;j<cards.Count;j++)
                if(cards[i].Bounds.IntersectsWith(cards[j].Bounds))
                    throw new InvalidDataException("Se solapan tarjetas del corcho.");
        foreach(var edge in edges)
            using(var curve=Curve(edge))
                if(curve==null||curve.PointCount!=4)throw new InvalidDataException("No se pudo dibujar una conexión entre tarjetas.");
    }

    internal void Display(D project,IList<D> data,List<NarrativeEdge> connections,int mode,int scale,bool show){
        bool layoutChanged=mode!=layout||scale!=zoom||book!=project;
        book=project;records=data;edges=connections;layout=mode;showConnectors=show;
        lanes.Clear();
        foreach(var group in connections.GroupBy(edge=>String.CompareOrdinal(edge.Source,edge.Target)<=0?
            Tuple.Create(edge.Source,edge.Target):Tuple.Create(edge.Target,edge.Source))){
            var ordered=group.OrderBy(edge=>edge.Id,StringComparer.Ordinal).ToArray();
            for(int i=0;i<ordered.Length;i++)lanes[ordered[i]]=i*2+1-ordered.Length;
        }
        if(zoom!=scale){
            if(cardTitle!=null){cardTitle.Dispose();cardTitle=null;}
            if(caption!=null){caption.Dispose();caption=null;}
        }
        zoom=scale;
        if(layoutChanged)ScrollTo(Point.Empty);
        Arrange();
        if(!byId.ContainsKey(selected))Select(cards.Count==0?"":cards[0].Id,false);
        else if(SelectionChanged!=null)SelectionChanged();
    }

    int Px(int units){return Math.Max(1,(int)Math.Round(units*DeviceDpi*zoom/9600.0));}
    Point Natural(Point p){return new Point(p.X*9600/Math.Max(1,DeviceDpi*zoom),p.Y*9600/Math.Max(1,DeviceDpi*zoom));}
    static string Category(D record){
        return record.ContainsKey("cat")?Model.S(record,"cat"):record.ContainsKey("chapter")?"Acontecimiento":"Capítulo";
    }
    static string Group(D record){
        string type=Category(record);
        if(type=="Capítulo")return Model.S(record,"act")==""?Locale.T("Capítulos"):Model.S(record,"act");
        return Locale.T(type);
    }
    void Arrange(){
        if(layoutRunning||book==null)return;
        layoutRunning=true;
        try{
            cards.Clear();byId.Clear();captions.Clear();
            if(cardTitle==null)cardTitle=new Font(Font.FontFamily,Font.Size*zoom/100f,FontStyle.Bold);
            if(caption==null)caption=new Font(Font.FontFamily,Math.Max(7,Font.Size*zoom/100f-1));
            int width=Px(230),height=Math.Max(Px(130),cardTitle.Height+caption.Height*4+Px(35)),gap=Px(28),left=Px(22);
            int available=Math.Max(1,ClientSize.Width-left*2-SystemInformation.VerticalScrollBarWidth);
            int columns=Math.Max(1,(available+gap)/(width+gap));
            if(layout==2)ArrangeFree(width,height,gap,left,columns);
            else{
                int y=left;
                IEnumerable<IGrouping<string,D>> sections=records.GroupBy(record=>layout==1?Group(record):layout==3?
                    (Model.S(record,"state")==""?Locale.T("Sin estado"):Locale.T(Model.S(record,"state"))):"");
                foreach(var section in sections){
                    if(section.Key!=""){captions.Add(Tuple.Create(section.Key,new Point(left,y)));y+=caption.Height+Px(14);}
                    int i=0;
                    foreach(var record in section){
                        var place=new Point(left+(i%columns)*(width+gap),y+(i/columns)*(height+gap));
                        AddCard(record,new Rectangle(place,new Size(width,height)));i++;
                    }
                    y+=(i+columns-1)/columns*(height+gap);
                }
            }
            int right=cards.Count==0?0:cards.Max(item=>item.Bounds.Right)+left;
            int bottom=cards.Count==0?0:cards.Max(item=>item.Bounds.Bottom)+left;
            var extent=new Size(right,bottom);
            if(extent!=AutoScrollMinSize)AutoScrollMinSize=extent;
            Invalidate();if(FrameMoved!=null)FrameMoved();
        }finally{layoutRunning=false;}
    }

    void AddCard(D record,Rectangle bounds){
        var card=new Card(record,bounds);cards.Add(card);byId.Add(card.Id,card);
    }

    void ArrangeFree(int width,int height,int gap,int left,int columns){
        var positions=new Dictionary<D,Rectangle>();
        var occupied=new List<Rectangle>();
        int spacing=Px(9);
        foreach(var record in records){
            var custom=StoryBoardSettings.Location(book,Model.S(record,"id"));
            if(!custom.HasValue)continue;
            var bounds=new Rectangle(Px(custom.Value.X),Px(custom.Value.Y),width,height);
            if(occupied.Any(other=>Rectangle.Inflate(other,spacing,spacing).IntersectsWith(bounds)))continue;
            positions.Add(record,bounds);occupied.Add(bounds);
        }
        int index=0;
        foreach(var record in records){
            Rectangle bounds;
            if(!positions.TryGetValue(record,out bounds)){
                do{
                    bounds=new Rectangle(left+(index%columns)*(width+gap),left+(index/columns)*(height+gap),width,height);
                    index++;
                }while(occupied.Any(other=>Rectangle.Inflate(other,spacing,spacing).IntersectsWith(bounds)));
                occupied.Add(bounds);
            }
            AddCard(record,bounds);
        }
    }

    void Select(string id,bool scroll){
        if(selected==id)return;
        selected=id;
        Card card;
        if(scroll&&byId.TryGetValue(id,out card)){
            int top=-AutoScrollPosition.Y,left=-AutoScrollPosition.X;
            if(card.Bounds.Top<top||card.Bounds.Bottom>top+ClientSize.Height||
                card.Bounds.Left<left||card.Bounds.Right>left+ClientSize.Width)
                ScrollTo(new Point(Math.Max(0,card.Bounds.Left-Px(20)),Math.Max(0,card.Bounds.Top-Px(20))));
        }
        Invalidate();if(SelectionChanged!=null)SelectionChanged();
    }
    Point Content(Point point){return new Point(point.X-AutoScrollPosition.X,point.Y-AutoScrollPosition.Y);}
    Card Hit(Point at){return cards.LastOrDefault(item=>item.Bounds.Contains(at));}

    protected override bool IsInputKey(Keys key){
        return key==Keys.Left||key==Keys.Right||key==Keys.Up||key==Keys.Down||key==Keys.Home||key==Keys.End||base.IsInputKey(key);
    }
    protected override void OnKeyDown(KeyEventArgs e){
        base.OnKeyDown(e);
        int i=cards.FindIndex(card=>card.Id==selected),next=i;
        if(cards.Count==0)return;
        if(e.KeyCode==Keys.Enter&&i>=0&&Activate!=null)Activate(cards[i].Record);
        else if(e.KeyCode==Keys.Home)next=0;
        else if(e.KeyCode==Keys.End)next=cards.Count-1;
        else if(e.KeyCode==Keys.Left||e.KeyCode==Keys.Up)next=Math.Max(0,i-1);
        else if(e.KeyCode==Keys.Right||e.KeyCode==Keys.Down)next=Math.Min(cards.Count-1,i+1);
        else return;
        if(next>=0&&next!=i)Select(cards[next].Id,true);
        e.Handled=true;
    }
    protected override void OnMouseDown(MouseEventArgs e){
        base.OnMouseDown(e);Focus();
        if(e.Button==MouseButtons.Middle){
            panning=true;panStart=e.Location;panOffset=new Point(-AutoScrollPosition.X,-AutoScrollPosition.Y);
            Cursor=Cursors.Hand;Capture=true;return;
        }
        var at=Content(e.Location);var item=Hit(at);
        if(item==null){
            if(!showConnectors||PickEdge==null)return;
            using(var target=new Pen(Color.Black,Px(10))){
                var edge=edges.LastOrDefault(connection=>{
                    using(var curve=Curve(connection))return curve!=null&&curve.IsOutlineVisible(at,target);
                });
                if(edge!=null)PickEdge(edge);
            }
            return;
        }
        Select(item.Id,false);
        if(CardPressed!=null&&e.Button==MouseButtons.Left)CardPressed(item.Record);
        Card current;
        if(layout==2&&e.Button==MouseButtons.Left&&MouseButtons==MouseButtons.Left&&byId.TryGetValue(item.Id,out current)){
            dragging=current;dragStart=dragPoint=at;Capture=true;
        }
    }
    protected override void OnMouseMove(MouseEventArgs e){
        base.OnMouseMove(e);
        if(panning){ScrollTo(new Point(Math.Max(0,panOffset.X+panStart.X-e.X),Math.Max(0,panOffset.Y+panStart.Y-e.Y)));return;}
        if(dragging==null)return;
        dragPoint=Content(e.Location);Invalidate();
    }
    protected override void OnMouseUp(MouseEventArgs e){
        base.OnMouseUp(e);
        if(panning){panning=false;Cursor=Cursors.Default;Capture=false;return;}
        if(dragging==null)return;
        var item=dragging;var release=Content(e.Location);
        dragging=null;Capture=false;Invalidate();
        if(Moved==null||(Math.Abs(release.X-dragStart.X)<=Px(3)&&Math.Abs(release.Y-dragStart.Y)<=Px(3)))return;
        int x=Math.Max(Px(14),Math.Min(Px(StoryBoardSettings.Limit),item.Bounds.X+release.X-dragStart.X));
        int y=Math.Max(Px(14),Math.Min(Px(StoryBoardSettings.Limit),item.Bounds.Y+release.Y-dragStart.Y));
        var target=new Rectangle(x,y,item.Bounds.Width,item.Bounds.Height);
        int gap=Px(9);
        if(cards.Any(other=>other!=item&&Rectangle.Inflate(other.Bounds,gap,gap).IntersectsWith(target))){
            if(Collision!=null)Collision();return;
        }
        Moved(item.Record,Natural(target.Location));
    }
    protected override void OnMouseCaptureChanged(EventArgs e){
        base.OnMouseCaptureChanged(e);if(!Capture&&panning){panning=false;Cursor=Cursors.Default;}if(!Capture&&dragging!=null){dragging=null;Invalidate();}
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e){
        base.OnMouseDoubleClick(e);var card=Hit(Content(e.Location));
        if(card!=null&&Activate!=null)Activate(card.Record);
    }
    Rectangle CardBounds(Card item){
        if(item!=dragging)return item.Bounds;
        return new Rectangle(item.Bounds.X+dragPoint.X-dragStart.X,item.Bounds.Y+dragPoint.Y-dragStart.Y,
            item.Bounds.Width,item.Bounds.Height);
    }

    GraphicsPath Curve(NarrativeEdge edge){
        Card from,to;
        if(!byId.TryGetValue(edge.Source,out from)||!byId.TryGetValue(edge.Target,out to)||from==to)return null;
        var a=CardBounds(from);var b=CardBounds(to);var path=new GraphicsPath();
        int lane;lanes.TryGetValue(edge,out lane);
        int orientation=String.CompareOrdinal(edge.Source,edge.Target)<=0?1:-1;
        int offset=Math.Max(-Px(40),Math.Min(Px(40),lane*Px(5)*orientation));
        int x=a.Left+a.Width/2+offset,y=b.Left+b.Width/2+offset;
        if(Math.Abs(a.Top-b.Top)>Math.Min(a.Height,b.Height)*.7){
            int start=a.Top<b.Top?a.Bottom:a.Top,end=a.Top<b.Top?b.Top:b.Bottom;
            int middle=(start+end)/2;
            path.AddBezier(x,start,x,middle,y,middle,y,end);
        }else{
            int start=a.Left<b.Left?a.Right:a.Left,end=a.Left<b.Left?b.Left:b.Right;
            int middle=(start+end)/2,ya=a.Top+a.Height/2+offset,yb=b.Top+b.Height/2+offset;
            path.AddBezier(start,ya,middle,ya,middle,yb,end,yb);
        }
        return path;
    }

    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        if(cardTitle==null)return;
        var graphics=e.Graphics;var state=graphics.Save();
        try{
            var offset=AutoScrollPosition;graphics.TranslateTransform(offset.X,offset.Y);graphics.SmoothingMode=SmoothingMode.AntiAlias;
            var visible=new Rectangle(-offset.X,-offset.Y,ClientSize.Width,ClientSize.Height);
            if(showConnectors){
                foreach(var edge in edges){
                    bool focused=edge.Source==selected||edge.Target==selected;
                    using(var curve=Curve(edge)){
                        if(curve==null||!curve.GetBounds().IntersectsWith(Rectangle.Inflate(visible,Px(10),Px(10))))continue;
                        var color=StoryBoardSettings.ColorOf(book,edge);
                        using(var pen=new Pen(color,focused?Px(3):Px(2))){
                            pen.EndCap=LineCap.ArrowAnchor;
                            if(edge.Mutual)pen.StartCap=LineCap.ArrowAnchor;
                            if(edge.Kind==EdgeKind.Field)pen.DashStyle=DashStyle.Dash;
                            graphics.DrawPath(pen,curve);
                        }
                    }
                }
            }
            var single=TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|
                TextFormatFlags.PreserveGraphicsTranslateTransform|TextFormatFlags.PreserveGraphicsClipping;
            foreach(var pair in captions)
                TextRenderer.DrawText(graphics,pair.Item1,cardTitle,new Rectangle(pair.Item2,new Size(Math.Max(1,visible.Width-Px(40)),cardTitle.Height+4)),Surface.Navy,single);
            foreach(var card in cards.Where(item=>item!=dragging).Concat(dragging==null?Enumerable.Empty<Card>():new[]{dragging})){
                Rectangle r=CardBounds(card);if(!visible.IntersectsWith(r))continue;
                bool active=card.Id==selected;
                Surface.Fill(graphics,r,active?Surface.Tint:Surface.Canvas,10);
                using(var border=new Pen(active?Surface.Navy:Surface.Line,active?2:1))
                using(var shape=Surface.Round(r,10))graphics.DrawPath(border,shape);
                string type=Locale.T(Category(card.Record));
                TextRenderer.DrawText(graphics,type,caption,new Rectangle(r.X+Px(12),r.Y+Px(9),r.Width-Px(24),caption.Height+4),Surface.Navy,single);
                int titleY=r.Y+Px(14)+caption.Height;
                TextRenderer.DrawText(graphics,Model.Name(card.Record),cardTitle,
                    new Rectangle(r.X+Px(12),titleY,r.Width-Px(24),cardTitle.Height+5),Surface.Ink,single);
                string excerpt=Model.S(card.Record,"synopsis");
                if(excerpt=="")excerpt=Model.S(card.Record,"desc");
                int bodyY=titleY+cardTitle.Height+Px(10);
                TextRenderer.DrawText(graphics,excerpt,caption,new Rectangle(r.X+Px(12),bodyY,r.Width-Px(24),Math.Max(1,r.Bottom-bodyY-Px(8))),
                    Surface.Muted,TextFormatFlags.NoPrefix|TextFormatFlags.WordBreak|TextFormatFlags.EndEllipsis|
                    TextFormatFlags.PreserveGraphicsTranslateTransform|TextFormatFlags.PreserveGraphicsClipping);
            }
            if(cards.Count==0)TextRenderer.DrawText(graphics,Locale.T("Sin tarjetas para estos filtros."),Font,new Point(Px(20),Px(20)),Surface.Muted,single);
        }finally{graphics.Restore(state);}
    }
}

internal sealed class StoryBoardMinimap : PaintedPanel {
    readonly StoryBoardSurface board;
    internal StoryBoardMinimap(StoryBoardSurface board){
        this.board=board;Height=112;Dock=DockStyle.Top;BackColor=Surface.Mist;
        AccessibleName=Locale.T("Minimapa del corcho");Cursor=Cursors.Hand;
    }
    double MapScale{
        get{
            var extent=board.Extent;
            return extent.IsEmpty?1:Math.Max(.0001,Math.Min((Width-18.0)/Math.Max(1,extent.Width),
                (Height-18.0)/Math.Max(1,extent.Height)));
        }
    }
    RectangleF Map(Rectangle bounds,double scale){
        return new RectangleF(9+(float)(bounds.X*scale),9+(float)(bounds.Y*scale),
            Math.Max(1,(float)(bounds.Width*scale)),Math.Max(1,(float)(bounds.Height*scale)));
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        double scale=MapScale;
        using(var card=new SolidBrush(Surface.Line))
        using(var frame=new Pen(Surface.Navy,2)){
            foreach(var bounds in board.Overview)e.Graphics.FillRectangle(card,Map(bounds,scale));
            var view=RectangleF.Intersect(Map(board.VisiblePart,scale),new RectangleF(7,7,Math.Max(1,Width-14),Math.Max(1,Height-14)));
            if(view.Width>1&&view.Height>1)e.Graphics.DrawRectangle(frame,view.X,view.Y,view.Width,view.Height);
        }
    }
    protected override void OnMouseDown(MouseEventArgs e){
        base.OnMouseDown(e);
        if(e.Button==MouseButtons.Left)board.CenterAt(new Point((int)((e.X-9)/MapScale),(int)((e.Y-9)/MapScale)));
    }
}

internal partial class Studio {
    internal static void CheckStoryBoard(){
        var fixture=Model.New("Prueba del corcho");
        var records=Enumerable.Range(1,19).Select(i=>Model.Chapter("Capítulo "+i,"Acto "+i%3)).ToList();
        var edge=new NarrativeEdge("e",S(records[0],"id"),S(records[1],"id"),EdgeKind.Typed,"Prueba");
        StoryBoardSettings.StoreLocation(fixture,S(records[0],"id"),new Point(24,40));
        StoryBoardSettings.StoreLocation(fixture,S(records[1],"id"),new Point(24,40));
        using(var surface=new StoryBoardSurface()){
            foreach(int width in new[]{380,600,980}){
                surface.ClientSize=new Size(width,450);
                foreach(int mode in new[]{0,1,2})
                    foreach(int zoom in new[]{80,100,150}){
                        surface.Display(fixture,records,new List<NarrativeEdge>{edge},mode,zoom,true);
                        surface.VerifyCards(records.Count);
                    }
            }
        }
    }

    void OpenStoryBoard(){
        Sync();
        using(var form=WorkspaceDialog(Locale.T("Corcho visual")))
        using(var canvas=new StoryBoardSurface())
        using(var searchDelay=new Timer{Interval=140}){
            form.Size=new Size(1300,810);form.MinimumSize=new Size(750,515);form.Padding=new Padding(12);
            var toolbar=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,WrapContents=true,Padding=new Padding(4,4,4,8)};
            var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,WrapContents=true,Padding=new Padding(4,5,4,3)};
            var filter=AtlasUi.TextField("",false);filter.Dock=DockStyle.None;filter.Width=176;filter.Margin=new Padding(4,5,8,5);
            filter.AccessibleName=Locale.T("Buscar tarjetas");filter.MaxLength=450;
            var scope=BoardOption(new[]{"Todo el proyecto","Capítulos","Fichas","Acontecimientos","Entorno de la tarjeta"},"Tarjetas");
            var layout=BoardOption(new[]{"Cuadrícula","Agrupar por acto y tipo","Distribución libre","Agrupar por estado"},"Organizar tarjetas");
            var zoom=BoardOption(new[]{"80 %","100 %","125 %","150 %"},"Zoom");zoom.SelectedIndex=1;zoom.Width=92;
            var style=BoardOption(new[]{"Todas las conexiones","Conexiones de la tarjeta","Ocultar conexiones"},"Conexiones");
            var links=BoardOption(new[]{"Todos los vínculos","Relación tipada","Vínculo de ficha","Referencia de campo","Capítulo","Acontecimiento"},"Origen del vínculo");
            var category=BoardOption(new[]{"Todos los tipos"}.Concat(Model.Rows(book,"entries").Select(r=>S(r,"cat"))
                .Where(name=>name!="").Distinct().OrderBy(name=>name)).ToArray(),"Tipo de ficha");
            var depth=BoardOption(new[]{"1 salto","2 saltos","3 saltos"},"Alcance");depth.Width=112;
            var views=Surface.Button("Vistas del corcho…",()=>{});
            var label=new Label{Text=Locale.T("Buscar tarjetas"),AutoSize=true,Margin=new Padding(5,9,0,0)};
            toolbar.Controls.AddRange(new Control[]{label,filter,scope,category,layout,zoom,style,links,depth,views});

            var previous=Surface.Button("Página anterior",()=>{});
            var next=Surface.Button("Página siguiente",()=>{});
            var open=Surface.Button("Abrir tarjeta",()=>{});
            var connect=Surface.Button("Conectar dos tarjetas",()=>{});
            var focused=Surface.Button("Centrar tarjeta",()=>{});
            var inspector=Surface.Button("Inspector",()=>{});
            var close=Surface.Button("Cerrar",()=>form.Close());form.CancelButton=close;
            footer.Controls.AddRange(new Control[]{previous,next,open,connect,focused,inspector,close});
            var status=new Label{Dock=DockStyle.Bottom,AutoSize=false,Height=Font.Height+12,Padding=new Padding(8,3,7,0),
                ForeColor=Surface.Muted,AutoEllipsis=true,UseMnemonic=false};

            var split=new StudioSplit{Dock=DockStyle.Fill,Width=1100,Panel1MinSize=350,Panel2MinSize=242,
                SplitterDistance=815,SplitterWidth=8,FixedPanel=FixedPanel.Panel2};
            var panel=new ScrollSurface{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Surface.Canvas};
            var stack=AtlasUi.Stack();stack.Padding=new Padding(14,12,14,12);
            var caption=AtlasUi.Title(Locale.T("Inspector"),15);
            var title=AtlasUi.Title("",13);
            var facts=new Label{AutoSize=true,ForeColor=Surface.Muted,UseMnemonic=false,Margin=new Padding(1,1,1,8)};
            var excerpt=AtlasUi.TextField("",true);excerpt.ReadOnly=true;excerpt.Height=100;
            var relationList=new ListBox{Dock=DockStyle.Top,Height=155,AccessibleName=Locale.T("Conexiones de la tarjeta")};
            relationList.DrawMode=DrawMode.OwnerDrawFixed;relationList.IntegralHeight=false;
            relationList.ItemHeight=Math.Max(30,form.Font.Height+12);relationList.BackColor=Surface.Field;
            var relationTitle=AtlasUi.Title(Locale.T("Conexiones de la tarjeta"),11);
            var edit=Surface.Button("Editar relación…",()=>{});
            var go=Surface.Button("Ir a tarjeta vinculada",()=>{});
            var color=Surface.Button("Color de conexión…",()=>{});
            var legend=Surface.Button("Colores por tipo…",()=>{});
            var reset=Surface.Button("Restaurar color",()=>{});
            var tools=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,WrapContents=true,Margin=new Padding(0,5,0,8)};
            tools.Controls.AddRange(new Control[]{go,edit,color,reset,legend});
            var mini=new StoryBoardMinimap(canvas);
            AtlasUi.Add(stack,caption);AtlasUi.Add(stack,title);AtlasUi.Add(stack,facts);
            AtlasUi.Add(stack,excerpt);AtlasUi.Add(stack,relationTitle);AtlasUi.Add(stack,relationList);
            AtlasUi.Add(stack,tools);AtlasUi.Add(stack,mini);
            panel.Controls.Add(stack);split.Panel2.Controls.Add(panel);split.Panel1.Controls.Add(canvas);
            form.Controls.Add(split);form.Controls.Add(status);form.Controls.Add(footer);form.Controls.Add(toolbar);
            panel.ClientSizeChanged+=(s,e)=>{
                int wide=Math.Max(1,panel.ClientSize.Width-stack.Padding.Horizontal-22);
                foreach(var field in new[]{caption,title,facts,relationTitle})field.MaximumSize=new Size(wide,0);
                tools.MaximumSize=new Size(wide,0);
            };
            bool panelWanted=true;
            Action fitPanel=()=>split.Panel2Collapsed=!panelWanted||split.ClientSize.Width<split.Panel1MinSize+split.Panel2MinSize+split.SplitterWidth;
            split.SizeChanged+=(s,e)=>fitPanel();
            inspector.Click+=(s,e)=>{panelWanted=split.Panel2Collapsed;fitPanel();};
            canvas.FrameMoved=()=>mini.Invalidate();

            NarrativeGraph index=ProjectGraph();
            var incident=new List<NarrativeEdge>();
            int page=0,allCount=0;string selected="",root="",pendingSource="",revealId="";
            D opened=null;
            bool updating=false;
            relationList.DrawItem+=(s,e)=>{
                if(e.Index<0||e.Index>=incident.Count)return;
                bool selectedRow=(e.State&DrawItemState.Selected)!=0;
                using(var background=new SolidBrush(selectedRow?Surface.Tint:Surface.Field))e.Graphics.FillRectangle(background,e.Bounds);
                using(var marker=new SolidBrush(StoryBoardSettings.ColorOf(book,incident[e.Index])))
                    e.Graphics.FillEllipse(marker,e.Bounds.Left+8,e.Bounds.Top+(e.Bounds.Height-8)/2,8,8);
                TextRenderer.DrawText(e.Graphics,Convert.ToString(relationList.Items[e.Index]),relationList.Font,
                    new Rectangle(e.Bounds.X+24,e.Bounds.Y,Math.Max(1,e.Bounds.Width-30),e.Bounds.Height),
                    Surface.Ink,TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            };
            Action updateActions=()=>{
                int n=relationList.SelectedIndex;
                var edge=n<0||n>=incident.Count?null:incident[n];
                edit.Enabled=edge!=null&&edge.Record!=null;
                color.Enabled=reset.Enabled=go.Enabled=edge!=null;
                open.Enabled=connect.Enabled=focused.Enabled=selected!="";
                previous.Enabled=page>0;next.Enabled=(page+1)*StoryBoardView.BatchSize<allCount;
                connect.Text=Locale.T(pendingSource==""?"Conectar dos tarjetas":"Cancelar conexión");
            };
            Action updateDetail=()=>{
                var item=index.Node(selected);
                title.Text=item==null?Locale.T("Selecciona una tarjeta"):Model.Name(item);
                facts.Text=item==null?"":Locale.T(S(item,"cat")!=""?S(item,"cat"):
                    item.ContainsKey("chapter")?"Acontecimiento":"Capítulo")+
                    (S(item,"act")!=""?" · "+S(item,"act"):"")+(S(item,"state")!=""?" · "+Locale.T(S(item,"state")):"");
                string snippet=S(item,"synopsis");
                excerpt.Text=snippet==""?S(item,"desc"):snippet;
                int prior=relationList.SelectedIndex;
                string edgeId=prior>=0&&prior<incident.Count?incident[prior].Id:"";
                incident=item==null?new List<NarrativeEdge>():index.Incident(selected,EdgeDirection.Both)
                    .OrderBy(edge=>index.Label(edge.Other(selected)),StringComparer.CurrentCultureIgnoreCase).ToList();
                relationList.BeginUpdate();
                try{
                    relationList.Items.Clear();
                    relationList.Items.AddRange(incident.Select(edge=>(object)(edge.DirectionFrom(selected)+" "+
                        index.Label(edge.Other(selected))+" · "+Locale.T(edge.Label))).ToArray());
                    if(incident.Count>0)relationList.SelectedIndex=Math.Max(0,incident.FindIndex(edge=>edge.Id==edgeId));
                }finally{relationList.EndUpdate();}
                updateActions();
                if(item!=null&&pendingSource=="")canvas.AccessibleDescription=title.Text+" · "+facts.Text;
            };

            Action refresh=()=>{
                if(updating)return;
                updating=true;
                try{
                    index=ProjectGraph();
                    EdgeKind? kind=links.SelectedIndex<=0?(EdgeKind?)null:(EdgeKind)(links.SelectedIndex-1);
                    IEnumerable<D> records=index.Nodes.Where(item=>!Model.IsArchived(item));
                    if(scope.SelectedIndex==1)records=Model.Rows(book,"chapters");
                    else if(scope.SelectedIndex==2)records=records.Where(item=>item.ContainsKey("cat"));
                    else if(scope.SelectedIndex==3)records=records.Where(item=>item.ContainsKey("chapter"));
                    else if(scope.SelectedIndex==4&&root!=""){
                        var neighbours=new HashSet<string>{root};
                        var wave=new List<string>{root};
                        for(int hop=0;hop<=depth.SelectedIndex&&wave.Count>0;hop++)
                            wave=wave.SelectMany(id=>index.Incident(id,EdgeDirection.Both,kind)).SelectMany(edge=>new[]{edge.Source,edge.Target})
                                .Where(neighbours.Add).ToList();
                        records=records.Where(item=>neighbours.Contains(S(item,"id")));
                    }
                    if(category.SelectedIndex>0){
                        string wanted=Convert.ToString(category.SelectedItem);
                        records=records.Where(item=>S(item,"cat")==wanted);
                    }
                    string term=filter.Text.Trim();
                    if(term!="")records=records.Where(item=>ContainsText(Model.Name(item),term)||ContainsText(S(item,"synopsis"),term)||
                        ContainsText(S(item,"desc"),term)||ContainsText(S(item,"cat"),term));
                    var ordered=records.ToList();allCount=ordered.Count;
                    if(revealId!=""){
                        int requested=ordered.FindIndex(item=>S(item,"id")==revealId);
                        if(requested>=0)page=requested/StoryBoardView.BatchSize;
                    }
                    page=Math.Min(page,Math.Max(0,(allCount-1)/StoryBoardView.BatchSize));
                    var displayed=StoryBoardView.Slice(ordered,page);
                    var ids=new HashSet<string>(displayed.Select(item=>S(item,"id")),StringComparer.Ordinal);
                    string target=revealId!=""?revealId:selected;
                    selected=ids.Contains(target)?target:displayed.Count>0?S(displayed[0],"id"):"";
                    var connections=style.SelectedIndex==2?new List<NarrativeEdge>():
                        ids.SelectMany(id=>index.Incident(id,EdgeDirection.Outgoing,kind).Where(edge=>edge.Source==id))
                        .Where(edge=>ids.Contains(edge.Target)&&(style.SelectedIndex==0||edge.Source==selected||edge.Target==selected))
                        .OrderByDescending(edge=>edge.Source==selected||edge.Target==selected).Take(2501).ToList();
                    bool linkLimit=connections.Count>2500;if(linkLimit)connections.RemoveAt(2500);
                    canvas.Display(book,displayed,connections,layout.SelectedIndex,new[]{80,100,125,150}[zoom.SelectedIndex],style.SelectedIndex!=2);
                    if(selected!=""&&canvas.Selected!=selected)canvas.FocusCard(selected);
                    if(revealId!=""){canvas.FrameSelected();revealId="";}
                    int end=Math.Min(allCount,(page+1)*StoryBoardView.BatchSize);
                    status.Text=Locale.F("{0}–{1} de {2} tarjetas · {3} conexiones en esta página",allCount==0?0:page*StoryBoardView.BatchSize+1,end,allCount,connections.Count)+
                        (linkLimit?" · "+Locale.T("Se ha limitado la vista. Acota los resultados con los filtros."):"");
                    if(pendingSource!="")status.Text=Locale.T("Selecciona la tarjeta de destino.");
                    updateDetail();
                }finally{updating=false;}
            };
            Action<string> reveal=id=>{
                if(index.Node(id)==null)return;
                updating=true;
                try{
                    scope.SelectedIndex=0;category.SelectedIndex=0;filter.Text="";revealId=id;
                }finally{updating=false;}
                refresh();
            };
            Action<NarrativeEdge> changeColor=edge=>{
                using(var dialog=new ColorDialog{FullOpen=true,Color=StoryBoardSettings.ColorOf(book,edge)}){
                    if(dialog.ShowDialog(form)!=DialogResult.OK)return;
                    StoryBoardSettings.StoreColor(book,edge.Id,dialog.Color);Changed();refresh();
                }
            };
            Func<NarrativeEdge> picked=()=>relationList.SelectedIndex>=0&&relationList.SelectedIndex<incident.Count?
                incident[relationList.SelectedIndex]:null;
            canvas.SelectionChanged=()=>{if(updating)return;selected=canvas.Selected;if(style.SelectedIndex==1)refresh();else updateDetail();};
            canvas.CardPressed=item=>Safe(()=>{
                if(pendingSource==""||S(item,"id")==pendingSource)return;
                var source=index.Node(pendingSource);pendingSource="";
                EditTypedRelation(source,null,item,form);refresh();
            });
            canvas.Activate=item=>{opened=item;form.Close();};
            canvas.Collision=()=>status.Text=Locale.T("Deja espacio entre las tarjetas. La tarjeta conserva su posición.");
            canvas.Moved=(record,point)=>Safe(()=>{StoryBoardSettings.StoreLocation(book,S(record,"id"),point);Changed();refresh();});
            canvas.PickEdge=edge=>{
                selected=edge.Source;revealId=edge.Source;panelWanted=true;fitPanel();refresh();
                int position=incident.FindIndex(item=>item.Id==edge.Id);
                if(position>=0)relationList.SelectedIndex=position;
            };
            relationList.SelectedIndexChanged+=(s,e)=>updateActions();
            open.Click+=(s,e)=>{opened=index.Node(selected);if(opened!=null)form.Close();};
            connect.Click+=(s,e)=>{pendingSource=pendingSource==""?selected:"";refresh();};
            focused.Click+=(s,e)=>canvas.FrameSelected();
            previous.Click+=(s,e)=>{page--;canvas.ScrollTo(Point.Empty);refresh();};
            next.Click+=(s,e)=>{page++;canvas.ScrollTo(Point.Empty);refresh();};
            go.Click+=(s,e)=>{var edge=picked();if(edge!=null)reveal(edge.Other(selected));};
            relationList.DoubleClick+=(s,e)=>go.PerformClick();
            edit.Click+=(s,e)=>Safe(()=>{var edge=picked();if(edge!=null&&edge.Record!=null){EditTypedRelation(index.Node(edge.Source),edge.Record,null,form);refresh();}});
            color.Click+=(s,e)=>Safe(()=>{var edge=picked();if(edge!=null)changeColor(edge);});
            reset.Click+=(s,e)=>Safe(()=>{var edge=picked();if(edge!=null){StoryBoardSettings.StoreColor(book,edge.Id,null);Changed();refresh();}});
            legend.Click+=(s,e)=>Safe(()=>{
                var items=Enumerable.Range(1,links.Items.Count-1).Select(i=>new Item(null,Locale.T(Convert.ToString(links.Items[i])))).ToList();
                var item=Input.Pick(form,"Colores por tipo",items);
                if(item==null)return;
                var kind=(EdgeKind)items.IndexOf(item);
                var sample=new NarrativeEdge("",selected,"",kind,"");
                using(var dialog=new ColorDialog{FullOpen=true,Color=StoryBoardSettings.ColorOf(book,sample)}){
                    if(dialog.ShowDialog(form)!=DialogResult.OK)return;
                    StoryBoardSettings.StoreColor(book,"kind/"+kind,dialog.Color);Changed();refresh();
                }
            });
            views.Click+=(s,e)=>Safe(()=>{
                var saved=StoryBoardSettings.Views(book).OrderBy(pair=>pair.Key,StringComparer.CurrentCultureIgnoreCase).ToList();
                var add=new Item(null,Locale.T("Guardar la vista actual…"));
                var entries=new[]{add}.Concat(saved.Select(pair=>new Item(pair.Value,pair.Key))).ToList();
                var choice=Input.Pick(form,"Vistas del corcho",entries);
                if(choice==null)return;
                if(choice==add){
                    var name=Input.Ask(form,Locale.T("Guardar vista"),Locale.T("Nombre de la vista"),"");
                    if(name==null)return;
                    string viewName=name.Trim();
                    if(saved.Any(pair=>pair.Key==viewName)&&MessageBox.Show(form,Locale.T("¿Sustituir la vista guardada?"),
                        Locale.T("Vistas del corcho"),MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
                    StoryBoardSettings.SaveView(book,viewName,StoryBoardView.Create(filter.Text,scope.SelectedIndex,
                        layout.SelectedIndex,zoom.SelectedIndex,style.SelectedIndex,links.SelectedIndex,depth.SelectedIndex,
                        category.SelectedIndex>0?Convert.ToString(category.SelectedItem):"",root));
                    Changed();return;
                }
                using(var view=new Input(Locale.T("Vistas del corcho"))){
                    view.AddInfo(Locale.T("Vista"),choice.Text);
                    view.Options("Acción",new[]{"Abrir vista","Eliminar vista"},"Abrir vista");
                    if(view.ShowDialog(form)!=DialogResult.OK)return;
                    if(view.Get("Acción")=="Eliminar vista"){
                        StoryBoardSettings.SaveView(book,choice.Text,null);Changed();return;
                    }
                }
                var cfg=choice.Data;updating=true;
                try{
                    scope.SelectedIndex=(int)cfg["scope"];layout.SelectedIndex=(int)cfg["layout"];zoom.SelectedIndex=(int)cfg["zoom"];
                    style.SelectedIndex=(int)cfg["links"];links.SelectedIndex=(int)cfg["kind"];depth.SelectedIndex=(int)cfg["depth"];
                    category.SelectedIndex=Math.Max(0,category.Items.IndexOf(S(cfg,"category")));
                    filter.Text=S(cfg,"filter");root=S(cfg,"root");page=0;pendingSource="";
                }finally{updating=false;}
                refresh();
            });
            foreach(var option in new[]{scope,layout,zoom,style,links,depth,category})
                option.SelectedIndexChanged+=(s,e)=>{
                    if(updating)return;
                    if(option==scope&&scope.SelectedIndex==4)root=selected;
                    if(option==scope||option==depth||option==category)page=0;
                    depth.Enabled=scope.SelectedIndex==4;refresh();
                };
            filter.TextChanged+=(s,e)=>{if(!updating){searchDelay.Stop();searchDelay.Start();}};
            searchDelay.Tick+=(s,e)=>{searchDelay.Stop();page=0;refresh();};
            depth.Enabled=false;refresh();fitPanel();form.ShowDialog(this);
            if(opened!=null)OpenGraphRecord(opened);
        }
    }

    static ComboBox BoardOption(string[] values,string label){
        var control=AtlasUi.Choice(values,values[0]);
        control.AccessibleName=Locale.T(label);control.Dock=DockStyle.None;
        control.Width=Math.Max(124,Math.Min(256,values.Max(value=>TextRenderer.MeasureText(Locale.T(value),control.Font).Width)+32));
        control.Margin=new Padding(3,5,6,3);return control;
    }
}
}
