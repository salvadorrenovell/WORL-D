using System.Xml.Linq;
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
    internal const int Limit=60000;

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

    internal static Color? CardColor(D book,string id){
        var colors=Part(book,"colors");object raw;
        if(colors==null||!colors.TryGetValue("card/"+id,out raw))return null;
        return Color.FromArgb(unchecked((int)0xff000000)|(int)raw);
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

    // These maps are copy-on-write. Undo and named views never share mutable
    // positions or membership lists with an operation in progress.
    internal static D Space(D book){
        return new D{{"positions",Part(book,"positions")??new D()},{"groups",Part(book,"groups")??new D()}};
    }
    internal static IEnumerable<D> Groups(D book){
        return (Part(book,"groups")??new D()).Values.Cast<D>();
    }
    internal static HashSet<string> Hidden(D book){
        return new HashSet<string>(Groups(book).Where(g=>Model.S(g,"kind")=="layer"&&Model.S(g,"hidden")=="1")
            .SelectMany(g=>((L)g["members"]).Cast<string>()));
    }
    internal static void ApplySpace(D book,D space){
        object raw;
        var next=new D(book.TryGetValue(Key,out raw)?(D)raw:new D());
        foreach(string key in new[]{"positions","groups"})next[key]=space[key];
        var projection=new D(book);projection[Key]=next;
        ValidateStored(projection);ProjectStorage.CheckSize(projection);
        book[Key]=next;
    }
    internal static D Move(D book,Dictionary<string,Point> batch){
        var space=Space(book);var positions=new D((D)space["positions"]);
        foreach(var pair in batch)positions[pair.Key]=new L{pair.Value.X,pair.Value.Y};
        space["positions"]=positions;return space;
    }
    internal static D GroupEdit(D book,string id,D value){
        var space=Space(book);var groups=new D((D)space["groups"]);
        if(value==null)groups.Remove(id);else groups[id]=value;
        space["groups"]=groups;return space;
    }
    static bool ValidMap(string key,D map){
        if(map==null||map.Count>20000)return false;
        foreach(var pair in map){
            if(String.IsNullOrEmpty(pair.Key))return false;
            if(key=="positions"){
                var coords=pair.Value as L;
                if(coords==null||coords.Count!=2||coords.Any(n=>!(n is int)||(int)n<14||(int)n>Limit))return false;
                continue;
            }
            var g=pair.Value as D;
            if(g==null||Model.S(g,"id")!=pair.Key||!(g["id"] is string)||!g.ContainsKey("name")||!(g["name"] is string)
                ||String.IsNullOrWhiteSpace(Model.S(g,"name"))||Model.S(g,"name").Length>90||
                !new[]{"frame","layer"}.Contains(Model.S(g,"kind"))||!new[]{"0","1"}.Contains(Model.S(g,"hidden"))||
                !g.ContainsKey("rgb")||!(g["rgb"] is int)||(int)g["rgb"]<0||(int)g["rgb"]>0xffffff||
                !g.ContainsKey("members")||!(g["members"] is L))return false;
            var ids=(L)g["members"];
            if(ids.Count==0||ids.Count>20000||ids.Any(v=>!(v is string)||String.IsNullOrEmpty((string)v))||ids.Distinct().Count()!=ids.Count)return false;
        }
        return true;
    }
    internal static bool ValidSpace(D space){
        return space!=null&&new[]{"positions","groups"}.All(k=>space.ContainsKey(k)&&ValidMap(k,space[k] as D));
    }
    internal static IEnumerable<string> Differences(D current,D target,string key){
        var a=(D)current[key];var b=(D)target[key];
        foreach(string id in a.Keys.Union(b.Keys)){
            object left,right;
            if(!a.TryGetValue(id,out left)||!b.TryGetValue(id,out right)){yield return id;continue;}
            if(ReferenceEquals(left,right))continue;
            if(key=="positions"){
                if(!((L)left).SequenceEqual((L)right))yield return id;
                continue;
            }
            var x=(D)left;var y=(D)right;
            if(!Equals(x["name"],y["name"])||!Equals(x["kind"],y["kind"])||
               !Equals(x["rgb"],y["rgb"])||!Equals(x["hidden"],y["hidden"])||
               !new HashSet<object>((L)x["members"]).SetEquals((L)y["members"]))yield return id;
        }
    }
    internal static void ValidateStored(D book){
        object raw;
        if(!book.TryGetValue(Key,out raw))return;
        if(!(raw is D))throw new InvalidDataException(Locale.T("La configuración del corcho no es válida."));
        foreach(string name in new[]{"positions","colors","views","groups"}){
            var state=(D)raw;object values;
            if(!state.TryGetValue(name,out values))continue;
            var part=values as D;
            if(part==null||part.Count>20000)throw new InvalidDataException(Locale.T("La configuración del corcho no es válida."));
            if(name=="groups"||name=="positions"){
                if(!ValidMap(name,part))throw new InvalidDataException(Locale.T("La configuración del corcho no es válida."));
                continue;
            }
            foreach(var pair in part){
                bool valid=name=="colors"?pair.Value is int&&(int)pair.Value>=0&&(int)pair.Value<=0xffffff:
                    part.Count<=100&&StoryBoardView.Valid(pair.Value as D);
                if(!valid)throw new InvalidDataException(Locale.T("La configuración del corcho no es válida."));
            }
        }
    }
}

internal static class StoryBoardView {
    internal const int BatchSize=100;
    static readonly int[] Limits={5,4,3,2,5,2};
    internal static D Create(string filter,int scope,int layout,int zoom,int links,int kind,int depth,string category,string root){
        return new D{{"filter",filter},{"scope",scope},{"layout",layout},{"zoom",zoom},{"links",links},
            {"kind",kind},{"depth",depth},{"category",category},{"root",root}};
    }
    internal static bool Valid(D view){
        if(view==null||view.ContainsKey("space")&&!StoryBoardSettings.ValidSpace(view["space"] as D))return false;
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
    Card dragging,wire;
    string hover="";
    internal Action<D,D> WireCompleted;
    internal Action<int> ZoomStep;
    internal Func<D,string> VolumeName;
    internal Func<D,int> Degree;
    internal Action<D> QuickEdit;
    internal Action<D> Neighbourhood;
    readonly Dictionary<string,Color> accents=new Dictionary<string,Color>();
    static readonly int[] tags={0x4373cc,0x128174,0xac536c,0x925cba,0xb66b26,0x487393};
    Color Accent(D row){
        var custom=StoryBoardSettings.CardColor(book,Model.S(row,"id"));
        if(custom.HasValue)return custom.Value;
        string type=Category(row);
        Color color;
        if(!accents.TryGetValue(type,out color)){
            uint hash=0;foreach(char ch in type)hash=unchecked(hash*31+ch);
            int i=type=="Capítulo"?0:type=="Personajes"?1:type=="Tramas"?2:type=="Lugares"?3:
                type=="Acontecimiento"?4:(int)(hash%tags.Length);
            color=Color.FromArgb(unchecked((int)0xff000000)|tags[i]);accents[type]=color;
        }
        return color;
    }
    Rectangle Socket(Card card){
        var r=CardBounds(card);int d=Px(22);
        return new Rectangle(r.Right-d-Px(10),r.Bottom-d-Px(8),d,d);
    }
    protected override void OnMouseWheel(MouseEventArgs e){
        if((ModifierKeys&Keys.Control)!=0&&ZoomStep!=null){ZoomStep(Math.Sign(e.Delta));return;}
        base.OnMouseWheel(e);
    }
    Font cardTitle,caption;
    internal Action<D> Activate;
    internal Action<D> CardPressed;
    internal Action FrameMoved;
    internal Size Extent{get{return AutoScrollMinSize;}}
    internal IEnumerable<Rectangle> Overview{get{return cards.Select(item=>item.Bounds);}}
    internal Rectangle VisiblePart{get{return new Rectangle(-AutoScrollPosition.X,-AutoScrollPosition.Y,ClientSize.Width,ClientSize.Height);}}
    internal void CenterAt(Point point){ScrollTo(new Point(Math.Max(0,point.X-ClientSize.Width/2),Math.Max(0,point.Y-ClientSize.Height/2)));}
    internal void FocusCard(string id){if(!marked.Contains(id))marked.Clear();Select(id,true);}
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
                if(curve==null||curve.PointCount<2)throw new InvalidDataException("No se pudo dibujar una conexión entre tarjetas.");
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
        marked.RemoveWhere(id=>!byId.ContainsKey(id));
        if(!marked.Contains(selected))marked.Clear();
        if(!byId.ContainsKey(selected))Select(cards.Count==0?"":cards[0].Id,false);
        else if(SelectionChanged!=null)SelectionChanged();
    }

    internal int Px(int units){return Math.Max(1,(int)Math.Round(units*DeviceDpi*zoom/9600.0));}
    Point Natural(Point p){
        double factor=9600.0/Math.Max(1,DeviceDpi*zoom);
        return new Point((int)Math.Round(p.X*factor),(int)Math.Round(p.Y*factor));
    }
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
            int width=Px(252),height=Math.Max(Px(172),cardTitle.Height+caption.Height*4+Px(66)),gap=Px(42),left=Px(28);
            int available=Math.Max(1,ClientSize.Width-left*2-SystemInformation.VerticalScrollBarWidth);
            int columns=Math.Max(1,(available+gap)/(width+gap));
            if(layout==2)ArrangeFree(width,height,gap,left,columns);
            else if(layout==4){
                int column=0;
                foreach(var section in records.GroupBy(row=>VolumeName==null?Group(row):VolumeName(row))){
                    int x=left+(width+gap)*column++,y=left;
                    captions.Add(Tuple.Create(section.Key+"  ·  "+section.Count(),new Point(x,y)));
                    y+=cardTitle.Height+Px(18);
                    foreach(var row in section){
                        AddCard(row,new Rectangle(x,y,width,height));y+=height+gap;
                    }
                }
            }
            else{
                int y=left;
                IEnumerable<IGrouping<string,D>> sections=records.GroupBy(record=>layout==1?Group(record):layout==3?
                    (Model.S(record,"state")==""?Locale.T("Sin estado"):Locale.T(Model.S(record,"state"))):"");
                foreach(var section in sections){
                    if(section.Key!=""){captions.Add(Tuple.Create(section.Key,new Point(left,y)));y+=cardTitle.Height+Px(18);}
                    int i=0;
                    foreach(var record in section){
                        var place=new Point(left+(i%columns)*(width+gap),y+(i/columns)*(height+gap));
                        AddCard(record,new Rectangle(place,new Size(width,height)));i++;
                    }
                    y+=(i+columns-1)/columns*(height+gap);
                }
            }
            int right=cards.Count==0?0:cards.Max(item=>item.Bounds.Right)+gap;
            int bottom=cards.Count==0?0:cards.Max(item=>item.Bounds.Bottom)+gap;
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

    readonly HashSet<string> marked=new HashSet<string>();
    bool marquee;
    Point boxStart,boxEnd;
    internal Action<Dictionary<string,Point>> MoveBatch;
    internal Action<int> CountChanged;
    internal bool HasCard(string id){return byId.ContainsKey(id);}
    internal D CaptureSpace(){
        if(layout!=2)return StoryBoardSettings.Space(book);
        var points=new Dictionary<string,Point>();
        foreach(var c in cards){
            var p=Natural(c.Bounds.Location);
            points[c.Id]=new Point(Math.Max(14,p.X),Math.Max(14,p.Y));
        }
        return StoryBoardSettings.Move(book,points);
    }
    internal string[] Selection(){
        return cards.Where(c=>marked.Contains(c.Id)||marked.Count==0&&c.Id==selected).Select(c=>c.Id).ToArray();
    }
    internal void Mark(IEnumerable<string> ids){
        var next=new HashSet<string>(ids.Where(byId.ContainsKey));
        marked.Clear();marked.UnionWith(next);
        if(marked.Count>0&&!marked.Contains(selected))Select(cards.First(c=>marked.Contains(c.Id)).Id,false);
        if(CountChanged!=null)CountChanged(Selection().Length);
        Invalidate();
    }
    Rectangle Box(){return Rectangle.FromLTRB(Math.Min(boxStart.X,boxEnd.X),Math.Min(boxStart.Y,boxEnd.Y),
        Math.Max(boxStart.X,boxEnd.X),Math.Max(boxStart.Y,boxEnd.Y));}
    bool Moving(Card c){return dragging!=null&&(c==dragging||marked.Contains(dragging.Id)&&marked.Contains(c.Id));}
    internal Dictionary<string,Point> PlanMove(int dx,int dy){
        var group=cards.Where(c=>marked.Count==0?c.Id==selected:marked.Contains(c.Id)).ToList();
        var result=new Dictionary<string,Point>();
        if(group.Count==0)return result;
        dx=Math.Max(Px(14)-group.Min(c=>c.Bounds.Left),Math.Min(dx,Px(StoryBoardSettings.Limit)-group.Max(c=>c.Bounds.X)));
        dy=Math.Max(Px(14)-group.Min(c=>c.Bounds.Top),Math.Min(dy,Px(StoryBoardSettings.Limit)-group.Max(c=>c.Bounds.Y)));
        foreach(var c in group){
            var r=c.Bounds;r.Offset(dx,dy);
            if(cards.Any(other=>!group.Contains(other)&&Rectangle.Inflate(other.Bounds,Px(10),Px(10)).IntersectsWith(r)))return null;
            var p=Natural(r.Location);
            result[c.Id]=new Point(Math.Max(14,p.X),Math.Max(14,p.Y));
        }
        return result;
    }
    sealed class FrameShape {
        internal Rectangle Box,Title;
        internal string Name;
        internal Color Color;
        internal string[] Ids;
    }
    IEnumerable<FrameShape> Frames(){
        if(layout!=2||MoveBatch==null)yield break;
        var occupied=cards.Select(c=>Rectangle.Inflate(CardBounds(c),Px(3),Px(3))).ToList();
        foreach(var frame in StoryBoardSettings.Groups(book).Where(g=>Model.S(g,"kind")=="frame")){
            var ids=Model.A(frame,"members").Cast<string>().Where(byId.ContainsKey).ToArray();
            if(ids.Length==0)continue;
            var r=ids.Select(id=>CardBounds(byId[id])).Aggregate(Rectangle.Union);r.Inflate(Px(9),Px(9));
            string name=Model.Name(frame);
            int w=Math.Min(r.Width,TextRenderer.MeasureText(name,cardTitle).Width+Px(30)),h=cardTitle.Height+Px(6);
            var title=Rectangle.Empty;
            foreach(int y in new[]{r.Top-h+Px(2),r.Bottom-Px(2)}){
                if(y<0)continue;
                int x=r.Left;
                while(x+w<=r.Right){
                    var at=new Rectangle(x,y,w,h);
                    var obstacle=occupied.FirstOrDefault(o=>o.IntersectsWith(at));
                    if(obstacle.IsEmpty){title=at;break;}
                    x=obstacle.Right+Px(4);
                }
                if(!title.IsEmpty)break;
            }
            if(!title.IsEmpty)occupied.Add(title);
            yield return new FrameShape{Box=r,Name=name,Title=title,Ids=ids,
                Color=Color.FromArgb(unchecked((int)0xff000000)|(int)frame["rgb"])};
        }
    }
    void Select(string id,bool scroll){
        if(selected==id&&!scroll)return;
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
        if(MoveBatch!=null&&e.Control&&e.KeyCode==Keys.A){Mark(cards.Select(c=>c.Id));e.Handled=true;return;}
        if(MoveBatch!=null&&e.KeyCode==Keys.Escape){Mark(new string[0]);e.Handled=true;return;}
        if(e.KeyCode==Keys.Enter&&i>=0&&Activate!=null)Activate(cards[i].Record);
        else if(e.KeyCode==Keys.Home)next=0;
        else if(e.KeyCode==Keys.End)next=cards.Count-1;
        else if(e.KeyCode==Keys.F2&&i>=0&&QuickEdit!=null)QuickEdit(cards[i].Record);
        else if(e.KeyCode==Keys.Space&&i>=0&&Neighbourhood!=null)Neighbourhood(cards[i].Record);
        else if(i>=0&&(e.KeyCode==Keys.Left||e.KeyCode==Keys.Right||e.KeyCode==Keys.Up||e.KeyCode==Keys.Down)){
            int dx=e.KeyCode==Keys.Left?-1:e.KeyCode==Keys.Right?1:0,dy=e.KeyCode==Keys.Up?-1:e.KeyCode==Keys.Down?1:0;
            var here=cards[i].Bounds;
            double best=Double.PositiveInfinity;
            for(int j=0;j<cards.Count;j++){
                double x=cards[j].Bounds.X-here.X,y=cards[j].Bounds.Y-here.Y;
                if(x*dx+y*dy<=0)continue;
                double lateral=x*dy-y*dx;
                double distance=x*x+y*y+3*lateral*lateral;
                if(distance<best){best=distance;next=j;}
            }
        }else return;
        if(next>=0&&next!=i){marked.Clear();Select(cards[next].Id,true);}
        e.Handled=true;
    }
    protected override void OnMouseDown(MouseEventArgs e){
        base.OnMouseDown(e);Focus();
        if(e.Button==MouseButtons.Middle){
            panning=true;panStart=e.Location;panOffset=new Point(-AutoScrollPosition.X,-AutoScrollPosition.Y);
            Cursor=Cursors.Hand;Capture=true;return;
        }
        var at=Content(e.Location);var item=Hit(at);
        if(MoveBatch!=null&&e.Button==MouseButtons.Left){
            if(item==null&&ModifierKeys==Keys.None){
                var frame=Frames().FirstOrDefault(f=>f.Title.Contains(at));
                if(frame!=null){Mark(frame.Ids);return;}
            }
            if(item==null&&(ModifierKeys&Keys.Shift)!=0){
                boxStart=boxEnd=at;marquee=true;Capture=true;return;
            }
            if(item!=null&&(ModifierKeys&Keys.Control)!=0){
                var ids=new HashSet<string>(Selection());
                if(!ids.Add(item.Id))ids.Remove(item.Id);
                Mark(ids);return;
            }
            if(item==null||!marked.Contains(item.Id))Mark(new string[0]);
        }
        if(item==null){
            if(showConnectors&&PickEdge!=null){
                using(var target=new Pen(Color.Black,Px(10))){
                    var edge=edges.LastOrDefault(connection=>{
                        using(var curve=Curve(connection))return curve!=null&&curve.IsOutlineVisible(at,target);
                    });
                    if(edge!=null){PickEdge(edge);return;}
                }
            }
            if(e.Button==MouseButtons.Left){
                panning=true;panStart=e.Location;panOffset=new Point(-AutoScrollPosition.X,-AutoScrollPosition.Y);
                Cursor=Cursors.Hand;Capture=true;
            }
            return;
        }
        Select(item.Id,false);
        if(e.Button==MouseButtons.Right&&QuickEdit!=null){QuickEdit(item.Record);return;}
        if(e.Button==MouseButtons.Left&&Socket(item).Contains(at)&&WireCompleted!=null){
            wire=item;dragPoint=at;Cursor=Cursors.Cross;Capture=true;Invalidate();return;
        }
        if(CardPressed!=null&&e.Button==MouseButtons.Left)CardPressed(item.Record);
        Card current;
        if(layout==2&&e.Button==MouseButtons.Left&&MouseButtons==MouseButtons.Left&&byId.TryGetValue(item.Id,out current)){
            dragging=current;dragStart=dragPoint=at;Capture=true;
        }
    }
    protected override void OnMouseMove(MouseEventArgs e){
        base.OnMouseMove(e);
        if(marquee){boxEnd=Content(e.Location);Invalidate();return;}
        if(panning){ScrollTo(new Point(Math.Max(0,panOffset.X+panStart.X-e.X),Math.Max(0,panOffset.Y+panStart.Y-e.Y)));return;}
        if(wire!=null||dragging!=null){dragPoint=Content(e.Location);Invalidate();return;}
        var point=Content(e.Location);var item=Hit(point);
        string next=item==null?"":item.Id;
        if(next!=hover){hover=next;Invalidate();}
        Cursor=item==null?Cursors.Default:Socket(item).Contains(point)?Cursors.Cross:layout==2?Cursors.SizeAll:Cursors.Hand;
    }
    protected override void OnMouseUp(MouseEventArgs e){
        base.OnMouseUp(e);
        if(marquee){
            boxEnd=Content(e.Location);marquee=false;Capture=false;
            Mark(cards.Where(c=>Box().IntersectsWith(c.Bounds)).Select(c=>c.Id));return;
        }
        if(panning){panning=false;Cursor=Cursors.Default;Capture=false;return;}
        if(wire!=null){
            var origin=wire;var end=Hit(Content(e.Location));
            wire=null;Capture=false;Cursor=Cursors.Default;Invalidate();
            if(end!=null&&end.Id!=origin.Id&&WireCompleted!=null)WireCompleted(origin.Record,end.Record);
            return;
        }
        if(dragging==null)return;
        var item=dragging;var release=Content(e.Location);
        dragging=null;Capture=false;Invalidate();
        if((Moved==null&&MoveBatch==null)||(Math.Abs(release.X-dragStart.X)<=Px(3)&&Math.Abs(release.Y-dragStart.Y)<=Px(3)))return;
        if(MoveBatch!=null){
            var plan=PlanMove(release.X-dragStart.X,release.Y-dragStart.Y);
            if(plan==null){if(Collision!=null)Collision();return;}
            foreach(var c in cards.Where(c=>!plan.ContainsKey(c.Id))){
                var p=Natural(c.Bounds.Location);
                plan[c.Id]=new Point(Math.Max(14,p.X),Math.Max(14,p.Y));
            }
            MoveBatch(plan);return;
        }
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
        base.OnMouseCaptureChanged(e);if(!Capture&&marquee){marquee=false;Invalidate();}if(!Capture&&wire!=null){wire=null;Cursor=Cursors.Default;Invalidate();}if(!Capture&&panning){panning=false;Cursor=Cursors.Default;}if(!Capture&&dragging!=null){dragging=null;Invalidate();}
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e){
        base.OnMouseDoubleClick(e);var card=Hit(Content(e.Location));
        if(card!=null&&Activate!=null&&e.Button==MouseButtons.Left&&!Socket(card).Contains(Content(e.Location)))Activate(card.Record);
    }
    Rectangle CardBounds(Card item){
        if(!Moving(item))return item.Bounds;
        return new Rectangle(item.Bounds.X+dragPoint.X-dragStart.X,item.Bounds.Y+dragPoint.Y-dragStart.Y,
            item.Bounds.Width,item.Bounds.Height);
    }

    // Round only the bends of a route. The straight portions stay in the
    // gutters between cards, so distant links do not look like adjacent ones.
    GraphicsPath Route(params Point[] points){
        var path=new GraphicsPath();
        Point last=points[0];
        for(int i=1;i<points.Length-1;i++){
            Point corner=points[i],next=points[i+1];
            int a=Math.Abs(corner.X-last.X)+Math.Abs(corner.Y-last.Y);
            int b=Math.Abs(corner.X-next.X)+Math.Abs(corner.Y-next.Y);
            int r=Math.Min(Px(9),Math.Min(a,b)/2);
            var first=new Point(corner.X+Math.Sign(last.X-corner.X)*r,corner.Y+Math.Sign(last.Y-corner.Y)*r);
            var second=new Point(corner.X+Math.Sign(next.X-corner.X)*r,corner.Y+Math.Sign(next.Y-corner.Y)*r);
            path.AddLine(last,first);path.AddBezier(first,corner,corner,second);last=second;
        }
        path.AddLine(last,points.Last());return path;
    }
    static Point LabelAnchor(GraphicsPath path){
        var points=path.PathPoints;
        int i=points.Length/2;
        return new Point((int)(points[i-1].X+points[i].X)/2,(int)(points[i-1].Y+points[i].Y)/2);
    }
    GraphicsPath Curve(NarrativeEdge edge){
        Card from,to;
        if(!byId.TryGetValue(edge.Source,out from)||!byId.TryGetValue(edge.Target,out to)||from==to)return null;
        var a=CardBounds(from);var b=CardBounds(to);
        int lane;lanes.TryGetValue(edge,out lane);
        int orientation=String.CompareOrdinal(edge.Source,edge.Target)<=0?1:-1;
        int offset=Math.Max(-Px(40),Math.Min(Px(40),lane*Px(5)*orientation));
        int x=a.Left+a.Width/2+offset,y=b.Left+b.Width/2+offset;
        if(layout!=2&&dragging==null){
            int gutter=Px(21)+Math.Max(-Px(10),Math.Min(Px(10),offset));
            if(a.Top==b.Top&&Math.Abs(a.Left-b.Left)>a.Width+Px(65)){
                int channel=a.Bottom+gutter;
                return Route(new Point(x,a.Bottom),new Point(x,channel),new Point(y,channel),new Point(y,b.Bottom));
            }
            if(a.Left==b.Left&&Math.Abs(a.Top-b.Top)>a.Height+Px(65)){
                int channel=a.Right+gutter;
                int top=a.Top+a.Height/2+offset,bottom=b.Top+b.Height/2+offset;
                return Route(new Point(a.Right,top),new Point(channel,top),new Point(channel,bottom),new Point(b.Right,bottom));
            }
            if(a.Left!=b.Left&&a.Top!=b.Top){
                int start=a.Top<b.Top?a.Bottom:a.Top;
                int row=start+(a.Top<b.Top?gutter:-gutter);
                int side=a.Left<b.Left?b.Left:b.Right;
                int column=side+(a.Left<b.Left?-gutter:gutter);
                int end=b.Top+b.Height/2+offset;
                return Route(new Point(x,start),new Point(x,row),new Point(column,row),new Point(column,end),new Point(side,end));
            }
        }
        var path=new GraphicsPath();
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

    static string Hex(Color c){return "#"+(c.ToArgb()&0xffffff).ToString("X6");}
    internal void WriteBoard(string path){
        if(cards.Count==0)throw new InvalidOperationException(Locale.T("Sin resultados"));
        XNamespace svg="http://www.w3.org/2000/svg";
        var root=new XElement(svg+"svg",new XAttribute("font-family","Segoe UI, sans-serif"));
        var area=cards.Select(x=>x.Bounds).Aggregate(Rectangle.Union);
        var links=new XElement(svg+"g",new XAttribute("fill","none"));
        root.Add(links);
        if(showConnectors)foreach(var e in edges){
            using(var curve=Curve(e)){
                if(curve==null)continue;
                area=Rectangle.Union(area,Rectangle.Ceiling(curve.GetBounds()));
                var p=curve.PathPoints;var kind=curve.PathTypes;
                var d=new System.Text.StringBuilder();
                for(int i=0;i<p.Length;i++){
                    int type=kind[i]&7;
                    d.Append(type==0?"M":type==1?"L":"C");
                    int len=type==3?3:1;
                    for(int j=0;j<len;j++){
                        var pt=p[i+j];d.AppendFormat(CultureInfo.InvariantCulture,"{0} {1} ",pt.X,pt.Y);
                    }
                    i+=len-1;
                }
                var color=Hex(StoryBoardSettings.ColorOf(book,e));
                var line=new XElement(svg+"path",new XAttribute("d",d.ToString()),new XAttribute("stroke",color),
                    new XAttribute("stroke-width",Px(2)),new XElement(svg+"title",e.Record==null?Locale.T(e.Label):e.Label));
                if(e.Kind==EdgeKind.Field)line.Add(new XAttribute("stroke-dasharray","6 4"));
                links.Add(line);
                Action<PointF,PointF> arrow=(tip,prev)=>{
                    double t=Math.Atan2(tip.Y-prev.Y,tip.X-prev.X);
                    double a=Math.Cos(t)*Px(9),b=Math.Sin(t)*Px(9);
                    links.Add(new XElement(svg+"polygon",new XAttribute("fill",color),new XAttribute("points",
                        String.Format(CultureInfo.InvariantCulture,"{0},{1} {2},{3} {4},{5}",tip.X,tip.Y,tip.X-a-b*.46,tip.Y-b+a*.46,tip.X-a+b*.46,tip.Y-b-a*.46))));
                };
                arrow(p[p.Length-1],p[p.Length-2]);if(e.Mutual)arrow(p[0],p[1]);
            }
        }
        foreach(var pair in captions)area=Rectangle.Union(area,new Rectangle(pair.Item2,new Size(Px(252),Px(25))));
        foreach(var frame in Frames())if(!frame.Title.IsEmpty)area=Rectangle.Union(area,frame.Title);
        area.Inflate(Px(22),Px(30));
        root.SetAttributeValue("viewBox",String.Join(" ",new[]{area.X,area.Y,area.Width,area.Height}));
        root.SetAttributeValue("width",area.Width);root.SetAttributeValue("height",area.Height);
        Func<Rectangle,Color,XElement> rect=(r,c)=>new XElement(svg+"rect",new XAttribute("x",r.X),new XAttribute("y",r.Y),
            new XAttribute("width",r.Width),new XAttribute("height",r.Height),new XAttribute("fill",Hex(c)));
        root.AddFirst(rect(area,Surface.Field));
        Action<XElement,string,int,int,int,int,bool> label=(parent,value,x,y,width,size,bold)=>{
            if(String.IsNullOrEmpty(value))return;
            var text=new XElement(svg+"text",new XAttribute("x",x),new XAttribute("y",y),new XAttribute("fill",Hex(Surface.Ink)),
                new XAttribute("font-size",size),new XAttribute("font-weight",bold?"bold":"normal"),value);
            using(var font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
                if(TextRenderer.MeasureText(value,font,Size.Empty,TextFormatFlags.NoPrefix).Width>width){
                    text.SetAttributeValue("textLength",width);text.SetAttributeValue("lengthAdjust","spacingAndGlyphs");
                }
            parent.Add(text);
        };
        foreach(var frame in Frames()){
            var r=frame.Box;var border=rect(r,frame.Color);
            border.SetAttributeValue("fill-opacity","0.08");border.SetAttributeValue("stroke",Hex(frame.Color));
            border.SetAttributeValue("stroke-width",Px(2));links.AddBeforeSelf(border);
            border.Add(new XElement(svg+"title",frame.Name));
            if(!frame.Title.IsEmpty)label(root,frame.Name,frame.Title.Left+Px(5),frame.Title.Bottom-Px(5),frame.Title.Width-Px(10),Px(13),true);
        }
        foreach(var pair in captions)label(root,pair.Item1,pair.Item2.X,pair.Item2.Y+Px(15),Px(238),Px(14),true);
        foreach(var card in cards){
            var row=card.Record;var r=card.Bounds;var title=Model.Name(row);var type=Category(row);
            string body=Model.S(row,"synopsis");if(body=="")body=Model.S(row,"desc");
            if(body==""&&type=="Capítulo")body=Model.Plain(Model.S(row,"html"));
            var g=new XElement(svg+"g",new XElement(svg+"title",title));root.Add(g);
            var bg=rect(r,Surface.Canvas);bg.SetAttributeValue("rx",Px(10));bg.SetAttributeValue("stroke",Hex(Accent(row)));g.Add(bg);
            g.Add(rect(new Rectangle(r.X+Px(12),r.Y+Px(12),Px(10),Px(10)),Accent(row)));
            var left=r.X+Px(12);int w=r.Width-Px(24);
            label(g,Locale.T(type=="Capítulo"?Draft.Kind(row):type),left+Px(16),r.Y+Px(22),w-Px(16),Px(12),false);
            label(g,title,left,r.Y+Px(46),w,Px(15),true);
            var words=body.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            int next=0;
            for(int y=r.Y+Px(68);y<=r.Bottom-Px(34)&&next<words.Length;y+=Px(17)){
                string line=words[next++];
                while(next<words.Length&&line.Length+words[next].Length<31)line+=" "+words[next++];
                if(y+Px(17)>r.Bottom-Px(34)&&next<words.Length)line+="…";
                label(g,line,left,y,w,Px(12),false);
            }
            label(g,VolumeName!=null&&type=="Capítulo"?VolumeName(row):Locale.T(Model.S(row,"state")),left,r.Bottom-Px(12),w,Px(12),false);
        }
        Model.Atomic(path,tmp=>new XDocument(root).Save(tmp),false);
    }

    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        if(cardTitle==null)return;
        var graphics=e.Graphics;var state=graphics.Save();
        try{
            var offset=AutoScrollPosition;graphics.TranslateTransform(offset.X,offset.Y);graphics.SmoothingMode=SmoothingMode.AntiAlias;
            var visible=new Rectangle(-offset.X,-offset.Y,ClientSize.Width,ClientSize.Height);
            int dot=Math.Max(12,Px(26));
            using(var dots=new SolidBrush(Surface.Line)){
                for(int x=visible.Left/dot*dot;x<visible.Right;x+=dot)
                    for(int y=visible.Top/dot*dot;y<visible.Bottom;y+=dot)
                        graphics.FillEllipse(dots,x,y,Px(2),Px(2));
            }
            var frames=Frames().ToArray();
            foreach(var frame in frames){
                var r=frame.Box;var color=frame.Color;
                Surface.Fill(graphics,r,Color.FromArgb(22,color),Px(15));
                using(var path=Surface.Round(r,Px(15)))using(var pen=new Pen(color,Px(2)))graphics.DrawPath(pen,path);
            }
            var labels=new List<Tuple<string,Point,Color>>();
            if(showConnectors){
                foreach(var edge in edges.AsEnumerable().Reverse()){
                    bool focused=edge.Source==selected||edge.Target==selected;
                    using(var curve=Curve(edge)){
                        if(curve==null||!curve.GetBounds().IntersectsWith(Rectangle.Inflate(visible,Px(10),Px(10))))continue;
                        var color=StoryBoardSettings.ColorOf(book,edge);
                        if(focused&&labels.Count<18){
                            labels.Add(Tuple.Create(edge.Record==null?Locale.T(edge.Label):edge.Label,LabelAnchor(curve),color));
                        }
                        using(var pen=new Pen(focused?color:Color.FromArgb(110,color),focused?Px(3):Px(2))){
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
                TextRenderer.DrawText(graphics,pair.Item1,cardTitle,new Rectangle(pair.Item2,new Size(layout==4?Px(252):Math.Max(1,visible.Width-Px(40)),cardTitle.Height+4)),Surface.Navy,single);
            foreach(var card in cards.Where(item=>item!=dragging).Concat(dragging==null?Enumerable.Empty<Card>():new[]{dragging})){
                Rectangle r=CardBounds(card);if(!visible.IntersectsWith(r))continue;
                var row=card.Record;var accent=Accent(row);bool active=card.Id==selected||marked.Contains(card.Id);
                int pad=Px(14),left=r.X+pad,w=r.Width-2*pad;
                var shadow=r;shadow.Offset(0,Px(active?5:3));
                Surface.Fill(graphics,shadow,Color.FromArgb(active?35:18,Color.Black),Px(14));
                Surface.Fill(graphics,r,active?Surface.Tint:Surface.Canvas,Px(14));
                using(var stripe=new Pen(accent,Math.Max(2,Px(4)))){
                    stripe.StartCap=stripe.EndCap=LineCap.Round;
                    graphics.DrawLine(stripe,r.X+Px(17),r.Top+Px(3),r.Right-Px(17),r.Top+Px(3));
                }
                using(var border=new Pen(active?Surface.Navy:card.Id==hover?accent:Surface.Line,active?Px(2):1))
                using(var shape=Surface.Round(r,Px(14)))graphics.DrawPath(border,shape);
                int tagY=r.Top+Px(12),badge=Math.Max(Px(21),caption.Height+3);
                string type=Category(row);
                Surface.Fill(graphics,new Rectangle(left,tagY,badge,badge),accent,Px(6));
                string glyph=type=="Capítulo"?"Manuscrito":type=="Acontecimiento"?"Cronología":
                    type=="Personajes"?"Persona":type=="Lugares"?"Lugar":type=="Tramas"?"Mapa":"Universo";
                graphics.DrawImage(Surface.Glyph(glyph,accent.GetBrightness()>.65?Color.Black:Color.White),left+Px(3),tagY+Px(3),badge-Px(6),badge-Px(6));
                TextRenderer.DrawText(graphics,Locale.T(type=="Capítulo"?Draft.Kind(row):type),caption,new Rectangle(left+badge+Px(6),tagY,
                    w-badge-Px(8),badge),Surface.Muted,single|TextFormatFlags.VerticalCenter);
                int titleY=tagY+badge+Px(7);
                TextRenderer.DrawText(graphics,Model.Name(row),cardTitle,
                    new Rectangle(left,titleY,w,cardTitle.Height+4),Surface.Ink,single);
                string excerpt=Model.S(row,"synopsis");
                if(excerpt=="")excerpt=Model.S(row,"desc");
                if(excerpt==""&&type=="Capítulo"){
                    var html=Model.S(row,"html");excerpt=Model.Plain(html.Substring(0,Math.Min(300,html.Length)));
                }
                int bodyY=titleY+cardTitle.Height+Px(6),foot=r.Bottom-Math.Max(Px(38),caption.Height+Px(16));
                TextRenderer.DrawText(graphics,excerpt,caption,new Rectangle(left,bodyY,w,Math.Max(1,foot-bodyY-Px(4))),
                    Surface.Muted,TextFormatFlags.NoPrefix|TextFormatFlags.WordBreak|TextFormatFlags.EndEllipsis|
                    TextFormatFlags.PreserveGraphicsTranslateTransform|TextFormatFlags.PreserveGraphicsClipping);
                using(var line=new Pen(Surface.Line))graphics.DrawLine(line,left,foot,r.Right-pad,foot);
                var socket=Socket(card);
                string meta=VolumeName!=null&&type=="Capítulo"?VolumeName(row):Locale.T(Model.S(row,"state"));
                if(meta=="")meta=Model.S(row,"act");
                string degree=Degree==null?"":Degree(row).ToString();
                graphics.DrawImage(Surface.Glyph("Mapa",Surface.Navy),left,socket.Y+Px(2),Px(18),Px(18));
                TextRenderer.DrawText(graphics,degree+(meta==""?"":"   ·   "+meta),caption,
                    new Rectangle(left+Px(20),foot,socket.Left-left-Px(25),r.Bottom-foot),Surface.Navy,single|TextFormatFlags.VerticalCenter);
                Surface.Fill(graphics,socket,active?Surface.Canary:Surface.Tint,socket.Width/2);
                using(var pen=new Pen(active?Surface.AccentInk:Surface.Navy,Px(2))){
                    int cx=socket.X+socket.Width/2,cy=socket.Y+socket.Height/2;
                    graphics.DrawLine(pen,cx-Px(5),cy,cx+Px(5),cy);graphics.DrawLine(pen,cx,cy-Px(5),cx,cy+Px(5));
                }
            }
            var occupied=cards.Select(card=>Rectangle.Inflate(CardBounds(card),Px(2),Px(3))).ToList();
            foreach(var pair in captions)occupied.Add(new Rectangle(pair.Item2,new Size(layout==4?Px(252):visible.Width,cardTitle.Height+5)));
            foreach(var frame in frames.Where(f=>!f.Title.IsEmpty)){
                var title=frame.Title;occupied.Add(title);
                Surface.Fill(graphics,title,frame.Color,Px(6));
                TextRenderer.DrawText(graphics,frame.Name,cardTitle,Rectangle.Inflate(title,-Px(6),0),
                    frame.Color.GetBrightness()>.59?Color.Black:Color.White,single|TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter);
            }
            foreach(var label in labels){
                int width=Math.Min(Px(154),TextRenderer.MeasureText(label.Item1,caption).Width+Px(14));
                var rect=new Rectangle(label.Item2.X-width/2,label.Item2.Y-caption.Height/2-Px(3),width,caption.Height+Px(6));
                if(!visible.IntersectsWith(rect)||occupied.Any(area=>area.IntersectsWith(rect)))continue;
                occupied.Add(rect);Surface.Fill(graphics,rect,Surface.Canvas,Px(7));
                using(var path=Surface.Round(rect,Px(7)))using(var pen=new Pen(label.Item3))graphics.DrawPath(pen,path);
                TextRenderer.DrawText(graphics,label.Item1,caption,Rectangle.Inflate(rect,-Px(4),0),Surface.Ink,
                    single|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            }
            if(wire!=null){
                var r=Socket(wire);int x=r.Left+r.Width/2,y=r.Top+r.Height/2;
                using(var pen=new Pen(Surface.Navy,Px(3))){
                    pen.DashStyle=DashStyle.Dash;pen.EndCap=LineCap.ArrowAnchor;
                    graphics.DrawBezier(pen,x,y,x+Px(60),y,dragPoint.X-Px(60),dragPoint.Y,dragPoint.X,dragPoint.Y);
                }
            }
            if(marquee){
                using(var brush=new SolidBrush(Color.FromArgb(45,Surface.Active)))graphics.FillRectangle(brush,Box());
                using(var pen=new Pen(Surface.Active,Px(2)))graphics.DrawRectangle(pen,Box());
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
    void ExportBoard(IWin32Window owner,StoryBoardSurface board){
        using(var f=new SaveFileDialog{Filter="SVG (*.svg)|*.svg",DefaultExt="svg",FileName="WORL-D.svg"}){
            if(f.ShowDialog(owner)!=DialogResult.OK)return;
            ProtectProjectFiles(f.FileName);
            if(Same(f.FileName)||!String.Equals(Path.GetExtension(f.FileName),".svg",StringComparison.OrdinalIgnoreCase))
                throw new IOException(Locale.T("Elige un nombre de archivo nuevo."));
            board.WriteBoard(f.FileName);
        }
    }
    internal static HashSet<string> BoardAppearances(NarrativeGraph graph,string id){
        var result=new HashSet<string>{id};
        foreach(var edge in graph.Incident(id,EdgeDirection.Both)){
            string key=edge.Other(id);var other=graph.Node(key);
            if(other==null||other.ContainsKey("cat"))continue;
            result.Add(key);
            if(!other.ContainsKey("chapter"))continue;
            string chapter=S(other,"chapter");
            if(chapter!="")result.Add(chapter);
        }
        return result;
    }
    internal static void CheckStoryBoard(){
        var fixture=Model.New("Prueba del corcho");
        var records=Enumerable.Range(1,19).Select(i=>Model.Chapter("Capítulo "+i,"Acto "+i%3)).ToList();
        var edge=new NarrativeEdge("e",S(records[0],"id"),S(records[1],"id"),EdgeKind.Typed,"Prueba");
        var distant=new NarrativeEdge("far",S(records[0],"id"),S(records[8],"id"),EdgeKind.Typed,"Cruce");
        StoryBoardSettings.StoreLocation(fixture,S(records[0],"id"),new Point(24,40));
        StoryBoardSettings.StoreLocation(fixture,S(records[1],"id"),new Point(24,40));
        using(var surface=new StoryBoardSurface()){
            surface.ClientSize=new Size(1000,620);
            surface.MoveBatch=batch=>StoryBoardSettings.ApplySpace(fixture,StoryBoardSettings.Move(fixture,batch));
            var sample=records.Take(3).ToList();
            var ids=sample.Select(r=>S(r,"id")).ToArray();
            for(int i=0;i<3;i++)StoryBoardSettings.StoreLocation(fixture,ids[i],new Point(32+300*i,60));
            surface.Display(fixture,sample,new List<NarrativeEdge>{edge},2,100,true);
            surface.Mark(ids.Take(2));
            if(surface.PlanMove(surface.Px(300),0)!=null)throw new InvalidDataException("Partial move on collision");
            var plan=surface.PlanMove(0,surface.Px(250));
            if(plan==null||plan.Count!=2||plan[ids[0]].Y!=plan[ids[1]].Y)throw new InvalidDataException("Group geometry");
            surface.MoveBatch(plan);
            var frame=Model.Obj("id","A","kind","frame","name","Misterio & pistas","members",ids.Take(2).Cast<object>().ToList(),"hidden","0","rgb",0x4568b6);
            StoryBoardSettings.ApplySpace(fixture,StoryBoardSettings.GroupEdit(fixture,"A",frame));
            surface.Display(fixture,sample,new List<NarrativeEdge>{edge},2,100,true);
            var path=Path.Combine(Path.GetTempPath(),Model.Id()+".svg");
            try{
                surface.WriteBoard(path);
                XNamespace svg="http://www.w3.org/2000/svg";
                var xml=XDocument.Load(path);
                if(!xml.Descendants(svg+"text").Any(t=>t.Value=="Misterio & pistas")||!xml.Descendants(svg+"path").Any())
                    throw new InvalidDataException("SVG frame or relationship missing");
            }finally{if(File.Exists(path))File.Delete(path);}
            foreach(int width in new[]{380,600,980}){
                surface.ClientSize=new Size(width,450);
                foreach(int mode in new[]{0,1,2,3,4})
                    foreach(int zoom in new[]{80,100,125,150}){
                        surface.Display(fixture,records,new List<NarrativeEdge>{edge,distant},mode,zoom,true);
                        surface.VerifyCards(records.Count);
                    }
            }
        }
    }

    static void BoardGroups(Form form,D book,StoryBoardSurface canvas,Action<D> apply){
        var selected=canvas.Selection();
        var layers=StoryBoardSettings.Groups(book).OrderBy(g=>S(g,"kind")).ThenBy(Model.Name).ToList();
        var createLayer=new Item(null,"+ "+Locale.T("Capa"));
        var createFrame=new Item(null,"+ "+Locale.T("Marco"));
        var entries=new List<Item>();
        if(selected.Length>0){entries.Add(createLayer);entries.Add(createFrame);}
        foreach(var g in layers)entries.Add(new Item(g,Locale.T(S(g,"kind")=="layer"?"Capa":"Marco")+"   /   "+Model.Name(g)+
            "   ·   "+Model.A(g,"members").Count+(S(g,"hidden")=="1"?"   ·   "+Locale.T("Oculta"):"")));
        if(entries.Count==0)throw new InvalidOperationException(Locale.T("La selección está vacía."));
        var pick=Input.Pick(form,Locale.T("Capas y marcos")+"   ·   "+selected.Length,entries);
        if(pick==null)return;
        var item=pick.Data;bool fresh=item==null;
        if(fresh)item=Model.Obj("id",Model.Id(),"name","","kind",pick==createLayer?"layer":"frame",
            "members",selected.Cast<object>().ToList(),"hidden","0","rgb",0x4568b6);
        else item=new D(item);
        bool frame=S(item,"kind")=="frame";
        string id=S(item,"id");
        var members=Model.A(item,"members").Cast<string>().ToList();
        if(!fresh){
            var choices=new List<string>{"Seleccionar tarjetas","Cambiar nombre"};
            if(frame)choices.Add("Color del marco…");else choices.Add(S(item,"hidden")=="1"?"Mostrar capa":"Ocultar capa");
            if(selected.Length>0){choices.Add("Añadir selección");choices.Add("Quitar selección");}
            choices.Add("Eliminar grupo");
            using(var dialog=new Input(Locale.T(frame?"Marco":"Capa"))){
                dialog.AddInfo(Locale.T("Nombre"),Model.Name(item));
                dialog.Options("Acción",choices,choices[0]);
                if(dialog.ShowDialog(form)!=DialogResult.OK)return;
                string action=dialog.Get("Acción");
                if(action==choices[0]){
                    var visible=members.Where(canvas.HasCard).ToArray();
                    if(visible.Length==0)throw new InvalidOperationException(Locale.T("Sin tarjetas para estos filtros."));
                    canvas.Mark(visible);canvas.FrameSelected();canvas.Focus();return;
                }
                if(action=="Eliminar grupo"){
                    if(MessageBox.Show(form,Locale.T("Se conservarán las tarjetas.")+"\n"+Model.Name(item),Locale.T(action),
                        MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
                    apply(StoryBoardSettings.GroupEdit(book,id,null));return;
                }
                if(action=="Color del marco…"){
                    using(var color=new ColorDialog{FullOpen=true,Color=Color.FromArgb(unchecked((int)0xff000000)|(int)item["rgb"])}){
                        if(color.ShowDialog(form)!=DialogResult.OK)return;
                        item["rgb"]=color.Color.ToArgb()&0xffffff;
                    }
                }else if(action=="Mostrar capa"||action=="Ocultar capa")item["hidden"]=action=="Mostrar capa"?"0":"1";
                else if(action=="Añadir selección")item["members"]=members.Union(selected).Cast<object>().ToList();
                else if(action=="Quitar selección"){
                    var rest=members.Except(selected).Cast<object>().ToList();
                    if(rest.Count==0)throw new InvalidOperationException(Locale.T("El grupo quedaría vacío. Usa Eliminar grupo."));
                    item["members"]=rest;
                }
                fresh=action=="Cambiar nombre";
            }
        }
        if(fresh){
            string title=Input.Ask(form,Locale.T(frame?"Marco":"Capa"),Locale.T("Nombre"),Model.Name(item));
            if(String.IsNullOrWhiteSpace(title))return;
            title=title.Trim();
            if(title.Length>90||layers.Any(g=>S(g,"id")!=id&&String.Equals(Model.Name(g),title,StringComparison.CurrentCultureIgnoreCase)))
                throw new InvalidDataException(Locale.T("Usa un nombre único de hasta 90 caracteres."));
            item["name"]=title;
        }
        apply(StoryBoardSettings.GroupEdit(book,id,item));
    }
    void OpenStoryBoard(){
        Sync();
        using(var form=WorkspaceDialog(Locale.T("Corcho visual")))
        using(var canvas=new StoryBoardSurface())
        using(var searchDelay=new Timer{Interval=140}){
            StudioPalette.Inherit(form);
            var usable=Screen.FromControl(this).WorkingArea;
            form.MinimumSize=new Size(Math.Min(760,usable.Width),Math.Min(530,usable.Height));
            form.Size=new Size(Math.Min(1400,usable.Width),Math.Min(880,usable.Height));
            form.Padding=Padding.Empty;form.KeyPreview=true;
            form.Text=Locale.T("Corcho visual")+"   /   "+(saga==null?Model.Name(book):saga.Title);
            var mast=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,BackColor=Surface.Dark,Padding=new Padding(12,5,10,5)};
            var mark=AtlasUi.Title("WORL-D    /    "+Locale.T("Corcho visual"),13);
            mark.ForeColor=Surface.ChromeInk;mark.Margin=new Padding(5,7,18,4);
            var createCard=Surface.Button("Nueva tarjeta…",()=>{},true);
            var filters=Surface.Button("Filtros",()=>{});
            var clear=Surface.Button("Restablecer",()=>{});
            var explore=Surface.Button("Entorno de la tarjeta",()=>{});
            var trace=Surface.Button("Apariciones",()=>{});
            var tint=Surface.Button("Color de tarjeta…",()=>{});
            var modify=Surface.Button("Editar tarjeta…",()=>{});
            var undo=Surface.Button("Deshacer",()=>{});
            var redo=Surface.Button("Rehacer",()=>{});
            var options=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,WrapContents=true,Padding=new Padding(12,3,8,3),BackColor=Surface.Tint,Visible=false};
            using(var tips=new ToolTip()){
            tips.SetToolTip(mark,Locale.T("Arrastra + para conectar. Doble clic para abrir. F2 para editar."));
            tips.SetToolTip(explore,Locale.T("Entorno de la tarjeta")+"   ·   Space");
            tips.SetToolTip(modify,Locale.T("Editar tarjeta…")+"   ·   F2");
            var toolbar=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,WrapContents=true,Padding=new Padding(4,4,4,8)};
            var groups=Surface.Button("Capas y marcos",()=>{});
            tips.SetToolTip(groups,Locale.T("Ctrl + clic para seleccionar varias tarjetas. Mayús + arrastre para marcar un área."));
            var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,WrapContents=true,Padding=new Padding(4,5,4,3)};
            var filter=AtlasUi.TextField("",false);
            var searchFrame=new FieldFrame(filter){Dock=DockStyle.None,Width=185,Margin=new Padding(5,4,8,4)};
            filter.AccessibleName=Locale.T("Buscar tarjetas");filter.MaxLength=450;
            var scope=BoardOption(new[]{"Todo el proyecto","Capítulos","Fichas","Acontecimientos","Entorno de la tarjeta","Apariciones"},"Tarjetas");
            var layout=BoardOption(new[]{"Cuadrícula","Agrupar por acto y tipo","Distribución libre","Agrupar por estado",saga==null?"Columnas":"Volúmenes"},"Organizar tarjetas");
            layout.SelectedIndex=saga==null?0:4;
            if(saga!=null)scope.Items[1]=Locale.T("Capítulos")+" · "+Model.Name(book);
            var zoom=BoardOption(new[]{"80 %","100 %","125 %","150 %"},"Zoom");zoom.SelectedIndex=1;zoom.Width=92;
            var style=BoardOption(new[]{"Todas las conexiones","Conexiones de la tarjeta","Ocultar conexiones"},"Conexiones");
            var links=BoardOption(new[]{"Todos los vínculos","Relación tipada","Vínculo de ficha","Referencia de campo","Capítulo","Acontecimiento"},"Origen del vínculo");
            var category=BoardOption(new[]{"Todos los tipos"}.Concat(Model.Rows(book,"entries").Select(r=>S(r,"cat"))
                .Where(name=>name!="").Distinct().OrderBy(name=>name)).ToArray(),"Tipo de ficha");
            var depth=BoardOption(new[]{"1 salto","2 saltos","3 saltos"},"Alcance");depth.Width=112;
            var views=Surface.Button("Vistas del corcho…",()=>{});
            var label=new Label{Text=Locale.T("Buscar tarjetas"),AutoSize=true,Margin=new Padding(5,9,0,0)};
            toolbar.Padding=new Padding(12,4,8,4);toolbar.BackColor=Surface.Canvas;
            toolbar.Controls.AddRange(new Control[]{label,searchFrame,layout,zoom,filters,clear});
            options.Controls.AddRange(new Control[]{scope,category,style,links,depth});
            filters.Click+=(s,e)=>options.Visible=!options.Visible;

            var previous=Surface.Button("Página anterior",()=>{});
            var next=Surface.Button("Página siguiente",()=>{});
            var open=Surface.Button("Abrir tarjeta",()=>{});
            var connect=Surface.Button("Conectar dos tarjetas",()=>{});
            var focused=Surface.Button("Centrar tarjeta",()=>{});
            var inspector=Surface.Button("Inspector",()=>{});
            var close=Surface.Button("Cerrar",()=>form.Close());form.CancelButton=close;
            bool sequence=false;
            var orderMode=Surface.Button("Secuencias",()=>{sequence=true;form.Close();});
            mast.Controls.AddRange(new Control[]{mark,createCard,orderMode,views,inspector,close});
            footer.Controls.AddRange(new Control[]{previous,next,groups,undo,redo,Surface.Button("Exportar tablero SVG…",()=>Safe(()=>ExportBoard(form,canvas)))});

            var editRow=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,WrapContents=true,Margin=new Padding(0,0,0,6)};
            editRow.Controls.AddRange(new Control[]{modify,open,explore,trace,focused,connect,tint});
            var status=new Label{Dock=DockStyle.Bottom,AutoSize=false,Height=Font.Height+12,Padding=new Padding(8,3,7,0),
                ForeColor=Surface.Muted,AutoEllipsis=true,UseMnemonic=false};

            var split=new StudioSplit{Dock=DockStyle.Fill,Width=1100,Panel1MinSize=350,Panel2MinSize=266,
                SplitterDistance=776,SplitterWidth=7,FixedPanel=FixedPanel.Panel2};
            var panel=new ScrollSurface{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Surface.Canvas};
            var stack=AtlasUi.Stack();stack.Padding=new Padding(14,12,14,12);
            var caption=AtlasUi.Title(Locale.T("Inspector"),10);caption.ForeColor=Surface.Navy;
            var title=AtlasUi.Title("",13);
            var facts=new Label{AutoSize=true,ForeColor=Surface.Muted,UseMnemonic=false,Margin=new Padding(1,1,1,8)};
            var excerpt=AtlasUi.TextField("",true);excerpt.ReadOnly=true;excerpt.Height=86;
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
            relationList.MouseMove+=(s,e)=>{
                int row=relationList.IndexFromPoint(e.Location);
                string info=row<0?"":Convert.ToString(relationList.Items[row]);
                if(tips.GetToolTip(relationList)!=info)tips.SetToolTip(relationList,info);
            };
            AtlasUi.Add(stack,caption);AtlasUi.Add(stack,title);AtlasUi.Add(stack,facts);
            AtlasUi.Add(stack,new FieldFrame(excerpt));AtlasUi.Add(stack,editRow);AtlasUi.Add(stack,relationTitle);AtlasUi.Add(stack,relationList);
            AtlasUi.Add(stack,tools);AtlasUi.Add(stack,mini);
            panel.Controls.Add(stack);split.Panel2.Controls.Add(panel);split.Panel1.Controls.Add(canvas);
            form.Controls.Add(split);form.Controls.Add(status);form.Controls.Add(footer);form.Controls.Add(options);form.Controls.Add(toolbar);form.Controls.Add(mast);
            panel.ClientSizeChanged+=(s,e)=>{
                int wide=Math.Max(1,panel.ClientSize.Width-stack.Padding.Horizontal-22);
                foreach(var field in new[]{caption,title,facts,relationTitle})field.MaximumSize=new Size(wide,0);
                tools.MaximumSize=editRow.MaximumSize=new Size(wide,0);
            };
            bool panelWanted=form.ClientSize.Width>=1000;bool inspectorExplicit=false;
            Action fitPanel=()=>{
                if(!inspectorExplicit)panelWanted=split.ClientSize.Width>=Math.Max(940,form.Font.Height*48);
                split.Panel2Collapsed=!panelWanted||split.ClientSize.Width<split.Panel1MinSize+split.Panel2MinSize+split.SplitterWidth;
                inspector.BackColor=split.Panel2Collapsed?Surface.Canvas:Surface.Tint;
            };
            split.SizeChanged+=(s,e)=>fitPanel();
            inspector.Click+=(s,e)=>{inspectorExplicit=true;panelWanted=split.Panel2Collapsed;fitPanel();};
            canvas.FrameMoved=()=>mini.Invalidate();

            NarrativeGraph index=ProjectGraph();
            var incident=new List<NarrativeEdge>();
            int page=0,allCount=0;string selected="",root="",pendingSource="",revealId="";
            D opened=null;
            bool updating=false;
            var volumeNames=new Dictionary<D,string>();
            if(saga!=null)foreach(var volume in saga.Books)
                foreach(var c in Model.Rows(volume,"chapters"))volumeNames[c]=Model.Name(volume);
            Func<D,string> group=row=>volumeNames.ContainsKey(row)?volumeNames[row]:row.ContainsKey("cat")?
                Locale.T("Universo"):Locale.T("Cronología");
            canvas.VolumeName=saga==null?null:group;
            canvas.Degree=row=>index.Incident(S(row,"id"),EdgeDirection.Both).Count();
            var back=new List<D>();
            var forward=new List<D>();
            Func<string,string> nodeLabel=id=>{
                var row=index.Node(id);
                return row!=null&&volumeNames.ContainsKey(row)?volumeNames[row]+" / "+Model.Name(row):index.Label(id);
            };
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
                open.Enabled=connect.Enabled=focused.Enabled=modify.Enabled=explore.Enabled=selected!="";
                trace.Enabled=tint.Enabled=selected!="";
                previous.Visible=next.Visible=allCount>StoryBoardView.BatchSize;
                undo.Visible=redo.Visible=layout.SelectedIndex==2||back.Count+forward.Count>0;
                footer.Visible=true;
                undo.Enabled=back.Count!=0;redo.Enabled=forward.Count!=0;
                clear.Visible=filter.Text!=""||scope.SelectedIndex!=0||category.SelectedIndex!=0||links.SelectedIndex!=0||style.SelectedIndex!=0;
                filters.Text=Locale.T("Filtros")+(clear.Visible?"  •":"");
                previous.Enabled=page>0;next.Enabled=(page+1)*StoryBoardView.BatchSize<allCount;
                connect.Text=Locale.T(pendingSource==""?"Conectar dos tarjetas":"Cancelar conexión");
            };
            Action updateDetail=()=>{
                var item=index.Node(selected);
                title.Text=item==null?Locale.T("Selecciona una tarjeta"):Model.Name(item);
                facts.Text=item==null?"":Locale.T(S(item,"cat")!=""?S(item,"cat"):
                    item.ContainsKey("chapter")?"Acontecimiento":"Capítulo")+
                    (S(item,"act")!=""?" · "+S(item,"act"):"")+(S(item,"state")!=""?" · "+Locale.T(S(item,"state")):"");
                if(item!=null&&volumeNames.ContainsKey(item))facts.Text=volumeNames[item]+"  /  "+facts.Text;
                string snippet=S(item,"synopsis");
                excerpt.Text=snippet==""?S(item,"desc"):snippet;
                int prior=relationList.SelectedIndex;
                string edgeId=prior>=0&&prior<incident.Count?incident[prior].Id:"";
                incident=item==null?new List<NarrativeEdge>():index.Incident(selected,EdgeDirection.Both)
                    .OrderBy(edge=>nodeLabel(edge.Other(selected)),StringComparer.CurrentCultureIgnoreCase).ToList();
                relationList.BeginUpdate();
                try{
                    relationList.Items.Clear();
                    relationList.Items.AddRange(incident.Select(edge=>(object)(edge.DirectionFrom(selected)+" "+
                        nodeLabel(edge.Other(selected))+" · "+Locale.T(edge.Label))).ToArray());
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
                    if(scope.SelectedIndex==5&&root!=""){
                        var appearances=BoardAppearances(index,root);
                        records=records.Where(row=>appearances.Contains(S(row,"id")));
                    }
                    if(category.SelectedIndex>0){
                        string wanted=Convert.ToString(category.SelectedItem);
                        records=records.Where(item=>S(item,"cat")==wanted);
                    }
                    string term=filter.Text.Trim();
                    if(term!="")records=records.Where(item=>ContainsText(Model.Name(item),term)||ContainsText(S(item,"synopsis"),term)||
                        ContainsText(S(item,"desc"),term)||ContainsText(S(item,"cat"),term));
                    var hidden=StoryBoardSettings.Hidden(book);
                    var ordered=records.Where(row=>!hidden.Contains(S(row,"id"))).ToList();allCount=ordered.Count;
                    if(layout.SelectedIndex==4&&saga!=null){
                        var order=saga.Books.Select((v,i)=>new{Title=Model.Name(v),Order=i}).ToDictionary(k=>k.Title,k=>k.Order);
                        ordered=ordered.OrderBy(row=>volumeNames.ContainsKey(row)?order[volumeNames[row]]:saga.Books.Count).ToList();
                    }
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
                    groups.Text=Locale.T("Capas y marcos")+(hidden.Count>0?"   •":"");
                    if(canvas.Selection().Length>1)status.Text=Locale.T("Selección")+"  "+canvas.Selection().Length+"   ·   "+status.Text;
                    if(pendingSource!="")status.Text=Locale.T("Selecciona la tarjeta de destino.");
                    else status.Text+="     ·     "+Locale.T("Arrastra + para conectar. Doble clic para abrir. F2 para editar.");
                    updateDetail();
                }finally{updating=false;}
            };
            Action<string> reveal=id=>{
                if(index.Node(id)==null)return;
                updating=true;
                try{
                    scope.SelectedIndex=0;category.SelectedIndex=0;depth.Enabled=false;filter.Text="";revealId=id;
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
            Action<D> changeSpace=nextSpace=>{
                var old=canvas.CaptureSpace();
                StoryBoardSettings.ApplySpace(book,nextSpace);
                back.Add(old);if(back.Count>64)back.RemoveAt(0);forward.Clear();Changed();refresh();
            };
            canvas.MoveBatch=batch=>Safe(()=>changeSpace(StoryBoardSettings.Move(book,batch)));
            canvas.CountChanged=count=>{
                if(!updating)status.Text=Locale.T("Selección")+"  "+count+"   ·   "+Locale.T("Ctrl + clic para seleccionar varias tarjetas. Mayús + arrastre para marcar un área.");
            };
            groups.Click+=(s,e)=>Safe(()=>BoardGroups(form,book,canvas,space=>{
                var oldFrames=StoryBoardSettings.Groups(book).Count(g=>S(g,"kind")=="frame");
                changeSpace(space);
                if(StoryBoardSettings.Groups(book).Count(g=>S(g,"kind")=="frame")>oldFrames)layout.SelectedIndex=2;
            }));
            Action<List<D>,List<D>> travel=(from,to)=>{
                if(from.Count==0)return;
                var prior=canvas.CaptureSpace();
                StoryBoardSettings.ApplySpace(book,from.Last());from.RemoveAt(from.Count-1);to.Add(prior);Changed();refresh();
            };
            undo.Click+=(s,e)=>Safe(()=>travel(back,forward));
            redo.Click+=(s,e)=>Safe(()=>travel(forward,back));
            canvas.ZoomStep=delta=>{zoom.SelectedIndex=Math.Max(0,Math.Min(zoom.Items.Count-1,zoom.SelectedIndex+delta));canvas.FrameSelected();};
            canvas.WireCompleted=(source,dest)=>Safe(()=>{
                pendingSource="";EditTypedRelation(source,null,dest,form);refresh();
            });
            canvas.Neighbourhood=row=>{
                updating=true;root=S(row,"id");scope.SelectedIndex=4;depth.Enabled=true;category.SelectedIndex=0;
                filter.Text="";page=0;revealId=root;updating=false;options.Visible=true;refresh();
            };
            explore.Click+=(s,e)=>{var row=index.Node(selected);if(row!=null)canvas.Neighbourhood(row);};
            trace.Click+=(s,e)=>{
                updating=true;root=selected;scope.SelectedIndex=5;layout.SelectedIndex=4;
                category.SelectedIndex=links.SelectedIndex=style.SelectedIndex=0;
                depth.Enabled=false;filter.Text="";page=0;revealId=root;updating=false;options.Visible=true;refresh();
            };
            tint.Click+=(s,e)=>Safe(()=>{
                string id=selected;var custom=StoryBoardSettings.CardColor(book,id);
                var choose=new Item(null,Locale.T("Color de tarjeta…"));
                var resetCard=new Item(null,Locale.T("Restaurar color"));
                var choice=custom.HasValue?Input.Pick(form,"Color de tarjeta…",new[]{choose,resetCard}):choose;
                if(choice==null)return;
                Color? target=null;
                if(choice==choose){
                    using(var dialog=new ColorDialog{FullOpen=true,Color=custom??Surface.Active}){
                        if(dialog.ShowDialog(form)!=DialogResult.OK)return;
                        target=dialog.Color;
                    }
                }
                StoryBoardSettings.StoreColor(book,"card/"+id,target);Changed();refresh();
            });
            clear.Click+=(s,e)=>{
                updating=true;root=pendingSource="";scope.SelectedIndex=category.SelectedIndex=links.SelectedIndex=style.SelectedIndex=0;
                filter.Text="";depth.Enabled=false;updating=false;page=0;revealId=selected;refresh();
            };
            canvas.QuickEdit=row=>Safe(()=>{
                if(row.ContainsKey("cat"))EditEntryDraft(row,false,"",form);
                else if(A(book,"events").Contains(row))EditEvent(false,form,row);
                else{
                    using(var dialog=new Input(Locale.T("Editar tarjeta…"))){
                        dialog.Add("Título",Model.Name(row));dialog.Add("Acto",S(row,"act"));dialog.Add("Sinopsis",S(row,"synopsis"),true);
                        if(dialog.ShowDialog(form)!=DialogResult.OK)return;
                        if(dialog.Get("Título")=="")throw new InvalidDataException(Locale.T("Escribe el título."));
                        row["title"]=dialog.Get("Título");row["act"]=dialog.Get("Acto");row["synopsis"]=dialog.Raw("Sinopsis");Changed();
                    }
                }
                refresh();
            });
            modify.Click+=(s,e)=>{var row=index.Node(selected);if(row!=null)canvas.QuickEdit(row);};
            createCard.Click+=(s,e)=>Safe(()=>{
                var choices=new[]{"Crear ficha…","Crear capítulo…","Crear acontecimiento"}.Select(t=>new Item(null,Locale.T(t))).ToList();
                var choice=Input.Pick(form,"Nueva tarjeta…",choices);if(choice==null)return;
                D added;
                if(choice==choices[0]){
                    string type=ChooseCategory(form);if(type==null)return;
                    added=Model.Entry("",type);EditEntryDraft(added,true,"",form);
                    if(!A(book,"entries").Contains(added))return;
                    if(!category.Items.Contains(type))category.Items.Add(type);
                }else if(choice==choices[1]){
                    using(var dialog=new Input(Locale.T("Crear capítulo…"))){
                        dialog.AddInfo(Locale.T("Novela"),Model.Name(book));
                        dialog.Add("Título","");dialog.Add("Acto","");dialog.Add("Sinopsis","",true);
                        if(dialog.ShowDialog(form)!=DialogResult.OK)return;
                        if(dialog.Get("Título")=="")throw new InvalidDataException(Locale.T("Escribe el título."));
                        added=Model.Chapter(dialog.Get("Título"),dialog.Get("Acto"));added["synopsis"]=dialog.Raw("Sinopsis");
                    }
                    A(book,"chapters").Add(added);if(saga!=null)volumeNames[added]=Model.Name(book);
                    if(chapter==null)SetChapter(added);Changed();
                }else{
                    int count=A(book,"events").Count;EditEvent(true,form);
                    if(A(book,"events").Count==count)return;
                    added=(D)A(book,"events").Last();
                }
                index=ProjectGraph();reveal(S(added,"id"));
            });
            form.KeyDown+=(s,e)=>{
                if(canvas.Focused&&e.KeyCode==Keys.Escape&&canvas.Selection().Length>1){canvas.Mark(new string[0]);}
                else if(e.Control&&e.KeyCode==Keys.F){filter.Focus();filter.SelectAll();}
                else if(e.Control&&e.KeyCode==Keys.S)Safe(()=>Save(false));
                else if(canvas.Focused&&e.Control&&e.KeyCode==Keys.Z)undo.PerformClick();
                else if(canvas.Focused&&e.Control&&e.KeyCode==Keys.Y)redo.PerformClick();
                else if(e.KeyCode==Keys.Escape&&pendingSource!=""){pendingSource="";refresh();}
                else return;
                e.SuppressKeyPress=true;
            };
            canvas.PickEdge=edge=>{
                selected=edge.Source;revealId=edge.Source;inspectorExplicit=true;panelWanted=true;fitPanel();refresh();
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
                    var savedView=StoryBoardView.Create(filter.Text,scope.SelectedIndex,
                        layout.SelectedIndex,zoom.SelectedIndex,style.SelectedIndex,links.SelectedIndex,depth.SelectedIndex,
                        category.SelectedIndex>0?Convert.ToString(category.SelectedItem):"",root);
                    savedView["space"]=canvas.CaptureSpace();
                    StoryBoardSettings.SaveView(book,viewName,savedView);
                    Changed();return;
                }
                using(var view=new Input(Locale.T("Vistas del corcho"))){
                    view.AddInfo(Locale.T("Vista"),choice.Text);
                    var actions=new List<string>{"Abrir vista","Eliminar vista"};
                    if(choice.Data.ContainsKey("space")){
                        var currentSpace=canvas.CaptureSpace();var snapshot=(D)choice.Data["space"];
                        var movedIds=StoryBoardSettings.Differences(currentSpace,snapshot,"positions").ToArray();
                        var changedIds=StoryBoardSettings.Differences(currentSpace,snapshot,"groups").ToArray();
                        view.AddInfo(Locale.T("Posiciones diferentes")+"   ·   "+movedIds.Length,
                            String.Join(" · ",movedIds.Take(6).Select(id=>index.Node(id)==null?"—":nodeLabel(id))));
                        view.AddInfo(Locale.T("Capas y marcos")+"   ·   "+changedIds.Length,
                            String.Join(" · ",changedIds.Take(6).Select(id=>Model.Name((D)(((D)snapshot["groups"]).ContainsKey(id)?
                                ((D)snapshot["groups"])[id]:((D)currentSpace["groups"])[id])))));
                        actions.Insert(1,"Restaurar distribución y filtros");
                    }
                    view.Options("Acción",actions,"Abrir vista");
                    if(view.ShowDialog(form)!=DialogResult.OK)return;
                    if(view.Get("Acción")=="Restaurar distribución y filtros")changeSpace((D)choice.Data["space"]);
                    if(view.Get("Acción")=="Eliminar vista"){
                        StoryBoardSettings.SaveView(book,choice.Text,null);Changed();return;
                    }
                }
                var cfg=choice.Data;updating=true;
                try{
                    scope.SelectedIndex=(int)cfg["scope"];layout.SelectedIndex=(int)cfg["layout"];zoom.SelectedIndex=(int)cfg["zoom"];
                    style.SelectedIndex=(int)cfg["links"];links.SelectedIndex=(int)cfg["kind"];depth.SelectedIndex=(int)cfg["depth"];
                    category.SelectedIndex=Math.Max(0,category.Items.IndexOf(S(cfg,"category")));
                    filter.Text=S(cfg,"filter");root=S(cfg,"root");page=0;pendingSource="";depth.Enabled=scope.SelectedIndex==4;options.Visible=true;
                }finally{updating=false;}
                refresh();
            });
            foreach(var option in new[]{scope,layout,zoom,style,links,depth,category})
                option.SelectedIndexChanged+=(s,e)=>{
                    if(updating)return;
                    if(option==scope&&scope.SelectedIndex>=4)root=selected;
                    if(option==scope||option==depth||option==category)page=0;
                    if(option==layout||option==zoom)revealId=selected;
                    depth.Enabled=scope.SelectedIndex==4;refresh();
                };
            filter.TextChanged+=(s,e)=>{if(!updating){searchDelay.Stop();searchDelay.Start();}};
            searchDelay.Tick+=(s,e)=>{searchDelay.Stop();page=0;refresh();};
            depth.Enabled=false;refresh();fitPanel();form.Shown+=(s,e)=>{fitPanel();canvas.Focus();};
            form.ShowDialog(this);searchDelay.Stop();
            if(opened!=null)OpenGraphRecord(opened);else RefreshView();
            if(sequence)Workshop(true);
            }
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
