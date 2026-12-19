using System;
using System.IO;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using D=System.Collections.Generic.Dictionary<string,object>;
using L=System.Collections.Generic.List<object>;

namespace WorldDesktop {
internal partial class Studio {
    internal sealed partial class WritingRoom {
        static readonly string[] Fields={"title","state","synopsis","storyDay","timeline","thread","voice","purpose","conflict","outcome","pressure","goal"};
        static readonly string[] Labels={"Título","Estado","Sinopsis","Día del universo","Hora o momento","Trama","Narrador","Objetivo narrativo","Conflicto","Consecuencia","Tensión (0–10)","Objetivo de palabras"};
        void EditNode(){Properties(Local(),false,null);}
        void AddNode(bool child){
            var parent=child&&Current!=null?Local():null;
            var draft=Model.Chapter("",V(parent,"act"));draft["kind"]=child?"Escena":"Capítulo";
            Properties(draft,true,parent);
        }
        void Properties(D n,bool create,D parent){
            Flush();
            using(var f=new Input(T("Estructura narrativa"))){
                f.Add("Título",NameOf(n));f.Options("Tipo",Draft.Kinds,""+Draft.Kind(n));
                f.Add("Tipo personalizado",Draft.Kinds.Contains(Draft.Kind(n))?"":Draft.Kind(n));
                var entries=Model.Rows(volume,"entries").OrderBy(NameOf).ToList();
                var names=entries.Select((x,i)=>(i+1)+"  ·  "+NameOf(x)).ToList();names.Insert(0,"—");
                f.Options("Punto de vista",names,names[1+entries.FindIndex(x=>Id(x)==V(n,"povId"))]);
                for(int i=1;i<Fields.Length;i++)f.Add(Labels[i],V(n,Fields[i]),i==2||i==9);
                f.Options("Publicación",new[]{"Incluir","Excluir"},Draft.Included(n)?"Incluir":"Excluir");
                if(f.ShowDialog(this)!=DialogResult.OK)return;
                int value;
                if(f.Get("Título")==""||(!Int32.TryParse(f.Get(Labels[11]),out value)||value<0)||
                   (f.Get(Labels[10])!=""&&(!Int32.TryParse(f.Get(Labels[10]),out value)||value<0||value>10))||
                   (f.Get(Labels[3])!=""&&(!Int32.TryParse(f.Get(Labels[3]),out value)||value==Int32.MinValue)))
                    throw new InvalidDataException(T("Revisa el título, el día, la tensión y el objetivo de palabras."));
                var kind=f.Get("Tipo personalizado");if(kind=="")kind=f.Get("Tipo");
                if(create)n=Draft.Add(volume,parent,kind,f.Get("Título"));
                if(create&&parent!=null)n["worldLine"]=Draft.Line(parent);
                n["kind"]=kind;n["omit"]=f.Get("Publicación")=="Excluir"?"1":"0";
                for(int i=0;i<Fields.Length;i++)n[Fields[i]]=f.Get(Labels[i]);
                n["goal"]=Int32.Parse(f.Get(Labels[11]));
                int index=names.IndexOf(f.Get("Punto de vista"));
                n["povId"]=index>0?Id(entries[index-1]):"";
                if(index>0)Attach(entries[index-1],n);
                ChangedStructure(n,create);
            }
        }
        void ChangedStructure(D n,bool reset=false){
            if(reset){undo.Clear();redo.Clear();}
            Current=n;host.Changed();RefreshTreeView();Read(new List<D>{n});
            if(sideMode=="board")Board(boardMode);
        }
        void MoveTo(){
            Flush();var n=Local();var forbidden=new HashSet<D>(Draft.Branch(Nodes,n));
            var target=PickDoc(T("Destino"),Nodes.Where(x=>!forbidden.Contains(x)));if(target==null)return;
            using(var f=new Input("Mover a…")){
                var placements=new[]{"Antes","Dentro","Después"};f.Options("Posición",placements,placements[1]);
                if(f.ShowDialog(this)==DialogResult.OK)MoveBranch(n,target,Array.IndexOf(placements,f.Get("Posición"))-1);
            }
        }
        internal void MoveBranch(D n,D target,int position){
            Flush();var before=Draft.Capture(volume);Draft.Move(volume,n,target,position);
            undo.Push(before);redo.Clear();ChangedStructure(n);OrderNotice();
        }
        void Step(int delta){
            var n=Local();var peers=Nodes.Where(x=>Draft.Parent(x)==Draft.Parent(n)).ToList();int index=peers.IndexOf(n)+delta;
            if(index>=0&&index<peers.Count)MoveBranch(n,peers[index],delta);
        }
        void Travel(Stack<D> from,Stack<D> to){
            if(from.Count==0)return;
            Flush();var prior=Draft.Capture(volume);Draft.Restore(volume,from.Peek());from.Pop();to.Push(prior);
            ChangedStructure(Local());OrderNotice();
        }
        void Duplicate(){Flush();ChangedStructure(Draft.Duplicate(volume,Local()),true);}
        void ToggleInclude(){
            Flush();var n=Local();string omit=V(n,"omit")=="1"?"0":"1";
            foreach(var item in Draft.Branch(Nodes,n))item["omit"]=omit;
            ChangedStructure(n);
        }
        void Writable(D n){
            if(Restricted(n))throw new InvalidOperationException(T("Usa Manuscrito para editar un documento con anotaciones, imágenes o tablas."));
        }
        static D Content(RichTextBox b){return Model.Obj("html",Model.Html(b.Text),"nativeRtf",b.Rtf);}
        void Assign(D n,D data){
            n["html"]=data["html"];n["nativeRtf"]=data["nativeRtf"];Modified.Add(n);
        }
        void SplitText(){
            Flush();var n=Local();Writable(n);
            if(active==null||active.IsDisposed||active.ReadOnly||bindings[active]!=n||active.SelectionStart<=0||active.SelectionStart>=active.TextLength)
                throw new InvalidOperationException(T("Sitúa el cursor entre dos fragmentos del texto."));
            int at=active.SelectionStart;
            if(char.IsLowSurrogate(active.Text[at]))throw new InvalidOperationException(T("Mueve el cursor fuera del carácter compuesto."));
            var title=Input.Ask(this,"Dividir en el cursor","Título","");if(String.IsNullOrWhiteSpace(title))return;
            using(var tmp=new RichTextBox()){
                var roles=new L(Roles(n,active.Text));int line=LinesBefore(active.Text,at);
                active.Select(0,at);tmp.Rtf=active.SelectedRtf;var first=Content(tmp);
                active.Select(at,active.TextLength-at);tmp.Rtf=active.SelectedRtf;var second=Content(tmp);
                if(Draft.Text(first)+Draft.Text(second)!=active.Text)throw new InvalidDataException(T("La división alteraría el texto. Se conserva el original."));
                Draft.Version(n,T("Antes de dividir"));var fresh=Draft.Add(volume,null,"Escena",title);
                Draft.Move(volume,fresh,n,1);Assign(n,first);Assign(fresh,second);
                n["roles"]=roles.Take(line+1).ToList();fresh["roles"]=roles.Skip(line).ToList();
                foreach(var k in new[]{"act","povId","thread","storyDay","timeline","worldLine","omit"})fresh[k]=V(n,k);
                foreach(var entry in Model.Rows(volume,"entries"))if(Model.A(entry,"chapters").Contains(Id(n)))Attach(entry,fresh);
                CloseSide();ChangedStructure(fresh,true);
            }
        }
        void MergeText(){
            Flush();var n=Local();var rows=Nodes;var next=rows.Skip(rows.IndexOf(n)+1).FirstOrDefault();
            if(next==null||Draft.Parent(next)!=Draft.Parent(n)||Draft.Branch(rows,next).Count!=1||!Draft.Included(next))
                throw new InvalidOperationException(T("Elige dos documentos consecutivos del mismo nivel, sin subdocumentos."));
            Writable(n);Writable(next);
            if(MessageBox.Show(this,T("Se conservará el segundo documento excluido de la publicación, con sus referencias originales.")+"\n"+NameOf(next),T("Fusionar"),MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
            using(var b=new RichTextBox())using(var other=new RichTextBox()){
                RichDocument.LoadChapter(b,n);RichDocument.LoadChapter(other,next);
                string expected=b.Text+"\n"+other.Text;
                b.Select(b.TextLength,0);b.SelectedText="\n";b.Select(b.TextLength,0);b.SelectedRtf=other.Rtf;
                if(b.Text!=expected)throw new InvalidDataException(T("La fusión alteraría el texto. Se conservan los originales."));
                var merged=Content(b);Draft.Version(n,T("Antes de fusionar"));
                var roles=new L(Roles(n,Draft.Text(n)));roles.AddRange(Roles(next,Draft.Text(next)));
                Assign(n,merged);n["roles"]=roles;next["omit"]="1";
                foreach(var entry in Model.Rows(volume,"entries"))if(Model.A(entry,"chapters").Contains(Id(next)))Attach(entry,n);
                CloseSide();ChangedStructure(n);
            }
        }
        internal void Connections(){
            Flush();var start=Require();var panel=new Panel();
            var canvas=new StoryBoardSurface();var options=new ToolStrip{Dock=DockStyle.Top,GripStyle=ToolStripGripStyle.Hidden,CanOverflow=true,Renderer=new StudioRenderer(false),BackColor=Surface.Canvas};
            int scale=100,depth=1;bool free=false;string root=Id(start);
            Action redraw=()=>{
                var graph=host.ProjectGraph();bool truncated;
                var records=new List<D>{graph.Node(root)};
                if(records[0]==null)return;
                records.AddRange(graph.Explore(root,EdgeDirection.Both,null,depth,99,out truncated).Select(hop=>graph.Node(hop.Node)));
                var keys=new HashSet<string>(records.Select(Id));
                var edges=keys.SelectMany(k=>graph.Incident(k,EdgeDirection.Outgoing).Where(e=>e.Source==k&&keys.Contains(e.Target))).Take(2500).ToList();
                canvas.Display(volume,records,edges,free?2:0,scale,true);
                canvas.FocusCard(root);
                statusLine.Text=graph.Label(root)+"   ·   "+records.Count+" "+T("tarjetas")+"   ·   "+edges.Count+" "+T("conexiones")+
                    (truncated||edges.Count==2500?"   ·   "+T("Vista parcial"):"");
            };
            Action<string,Action> add=(title,a)=>{
                var b=new ToolStripButton(T(title)){Padding=new Padding(5,5,5,5),ForeColor=Surface.Ink};
                b.Click+=(s,e)=>Run(a);options.Items.Add(b);
            };
            add("Escena",()=>{root=Id(Require());redraw();});
            add("Explorar",()=>{root=canvas.Selected;redraw();});
            add("Profundidad",()=>{depth=depth%3+1;redraw();statusLine.Text+="   /   "+depth;});
            add("Conectar…",()=>{var n=host.ProjectGraph().Node(canvas.Selected);if(n!=null){host.EditTypedRelation(n,null,null,this);redraw();}});
            add("Exportar tablero SVG…",()=>host.ExportBoard(this,canvas));
            add("Libre",()=>{free=!free;redraw();});
            canvas.ZoomStep=delta=>{scale=Math.Max(65,Math.Min(135,scale+delta*10));redraw();};
            add("−",()=>canvas.ZoomStep(-1));add("+",()=>canvas.ZoomStep(1));
            canvas.PickEdge=edge=>Run(()=>{
                using(var dialog=new ColorDialog{FullOpen=true,Color=StoryBoardSettings.ColorOf(volume,edge)}){
                    if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                    StoryBoardSettings.StoreColor(volume,edge.Id,dialog.Color);host.Changed();redraw();
                }
            });
            canvas.WireCompleted=(a,b)=>Run(()=>{host.EditTypedRelation(a,null,b,this);redraw();});
            canvas.Moved=(record,point)=>Run(()=>{StoryBoardSettings.StoreLocation(volume,Id(record),point);host.Changed();redraw();});
            canvas.Collision=()=>statusLine.Text=T("Deja espacio entre las tarjetas. La tarjeta conserva su posición.");
            canvas.Neighbourhood=n=>{root=Id(n);redraw();};
            canvas.Activate=n=>Run(()=>{
                if(All.Contains(n))Read(new List<D>{n});
                root=Id(n);redraw();
            });
            panel.Controls.Add(canvas);panel.Controls.Add(options);Side("connections",T("Conexiones"),panel);redraw();
        }
        int boardMode;
        internal void Board(int mode){
            Flush();boardMode=mode;
            var surface=new SequenceGrid(Nodes,Model.Rows(volume,"entries").ToList(),mode,Current);
            surface.Open=n=>Run(()=>{Read(new List<D>{n});surface.Selected=n;surface.Invalidate();});
            surface.DropCard=(a,b,placement)=>Run(()=>MoveBranch(a,b,placement));
            var wrap=new Panel();var modes=new[]{"Orden del manuscrito","Punto de vista","Estado de escritura","Líneas argumentales","Tiempo narrativo"};
            var options=AtlasUi.Choice(modes,modes[mode]);options.Dock=DockStyle.Top;
            options.SelectionChangeCommitted+=(s,e)=>Run(()=>Board(options.SelectedIndex));
            wrap.Controls.Add(surface);wrap.Controls.Add(options);
            Side("board",T("Secuencias")+"    ·    "+Nodes.Count,wrap);grid=surface;
            statusLine.Text=mode==0?T("Arrastra para mover. Mayús al soltar para anidar. Doble clic para leer."):T("Doble clic para leer. Reordena en «Orden del manuscrito».");
        }
        void Attach(D entry,D n){
            var list=Model.A(entry,"chapters");if(!list.Contains(Id(n)))list.Add(Id(n));
        }
        void LinkEntry(){var n=Require();var entry=PickEntry();if(entry==null)return;Attach(entry,n);host.Changed();Context();}
        void RequireEarlier(){
            Flush();var n=Require();var docs=All;
            var old=Draft.Needs(n).Cast<object>().ToList();
            using(var f=new AtlasWindow(T("Escenas de preparación"),T("Guardar"))){
                var pane=f.Section(host.ChapterLabel(n));
                var list=new LinkChoices(pane,docs.Where(x=>x!=n),old,"escenas",()=>f.Modified=true,host.ChapterLabel);
                AtlasUi.Add(pane,Surface.Button("Quitar marcas",()=>list.SetAll(false)));
                f.Commit=()=>{
                    try{
                        Draft.SetNeeds(docs,n,list.Result(new L()).Cast<string>());
                        return true;
                    }catch(InvalidDataException ex){f.Feedback.Text=ex.Message;return false;}
                };
                f.SelectPage(0);
                if(f.ShowDialog(this)!=DialogResult.OK)return;
                host.Changed();CheckOrder();
            }
        }
        void OrderNotice(){int count=Draft.Alerts(All).Count();if(count>0)statusLine.Text=T("Dependencias que revisar")+"   ·   "+count;}
        void ShowReport(string title,string body){
            var b=new RichTextBox{ReadOnly=true,DetectUrls=false,Text=body,BackColor=Surface.Canvas,ForeColor=Surface.Ink,
                BorderStyle=BorderStyle.None,Font=new Font("Segoe UI",11),Dock=DockStyle.Fill,AccessibleName=T(title)};
            var wrap=new Panel{Padding=new Padding(20),BackColor=Surface.Canvas};wrap.Controls.Add(b);Side("report",T(title),wrap);
        }
        void CheckOrder(){
            var docs=All;
            var dependencies=Draft.CheckOrder(docs).ToList();
            var issues=dependencies.Concat(Draft.World(docs,Model.Rows(volume,"entries")).Issues).ToList();
            if(issues.Count==0){ShowReport("Dependencias",T("Sin conflictos en las dependencias declaradas."));return;}
            var panel=new Panel{Padding=new Padding(8),BackColor=Surface.Canvas};
            var list=new ListBox{Dock=DockStyle.Fill,HorizontalScrollbar=true,IntegralHeight=false,BackColor=Surface.Canvas,ForeColor=Surface.Ink};
            foreach(var issue in issues)list.Items.Add(issue.Describe(host.ChapterLabel));
            var buttons=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Bottom};
            buttons.Controls.Add(Surface.Button("Comparar",()=>Run(()=>{
                if(list.SelectedIndex<0)return;
                var issue=issues[list.SelectedIndex];Read(new List<D>{issue.Scene});
                if(issue.Source!=null)Pin(issue.Source);
            }),true));
            buttons.Controls.Add(Surface.Button("Editar",()=>Run(()=>{
                if(list.SelectedIndex<0)return;
                var issue=issues[list.SelectedIndex];Read(new List<D>{issue.Scene});if(list.SelectedIndex<dependencies.Count)RequireEarlier();else MovementLog();
            })));
            panel.Controls.Add(list);panel.Controls.Add(buttons);list.SelectedIndex=0;
            Side("issues",T("Dependencias que revisar")+"   ·   "+issues.Count,panel);
        }
        void ChooseLine(){
            Flush();var scene=Require();
            var common=new Item(null,T("Común a todas las cronologías"));
            var create=new Item(null,"+ "+T("Cronología alternativa"));
            var options=new List<Item>{common,create};
            options.AddRange(All.Select(Draft.Line).Where(x=>x!="").Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x=>x).Select(x=>new Item(Model.Obj("name",x),"↳ "+x)));
            var picked=Input.Pick(this,T("Cronología alternativa")+"   ·   "+host.ChapterLabel(scene),options);
            if(picked==null)return;
            string line=picked==common?"":picked==create?Input.Ask(this,T("Cronología alternativa"),T("Nombre"),""):NameOf(picked.Data);
            if(line==null)return;
            line=line.Trim();
            if((picked==create&&line=="")||line.Length>80)throw new InvalidDataException(T("Nombre")+" · 1–80");
            scene["worldLine"]=line;host.Changed();Context();
        }
        static readonly string[] MoveTypes={"trip","gain","use","give"};
        static readonly string[] MoveNames={"Trayecto","Entrada de recursos","Consumo","Transferencia"};
        void EditMovement(D prior,string kind){
            Flush();var scene=Require();
            var entries=Model.Rows(volume,"entries").OrderBy(NameOf).ToList();
            var options=entries.Select((x,i)=>new Item(x,NameOf(x)+" / "+V(x,"cat")+" · "+(i+1))).ToList();
            if(options.Count==0)throw new InvalidOperationException(T("Seleccionar ficha")+" · 0");
            var fields=new Dictionary<string,Func<D>>();
            bool trip=kind=="trip";
            string amount=trip?"Duración (minutos)":"Cantidad";
            using(var f=new Input(T(MoveNames[Array.IndexOf(MoveTypes,kind)]))){
                var area=Screen.FromControl(this).WorkingArea;
                f.Size=new Size(Math.Min(580,area.Width-40),Math.Min(680,area.Height-50));
                var trial=new D(scene);
                bool needsDay=Draft.Day(scene)==Int32.MinValue,needsTime=trip&&Draft.Minute(scene)==Int64.MinValue;
                f.AddInfo("Escena",host.ChapterLabel(scene)+"   ·   "+V(scene,"storyDay")+" "+V(scene,"timeline"));
                if(needsDay)f.Add("Día del universo","");
                if(needsTime)f.Add("Hora de la escena (HH:mm)",V(scene,"timeline"));
                Action<string,string> add=(title,key)=>{
                    string id=prior==null&&key=="who"?V(scene,"povId"):V(prior,key);
                    fields[title]=f.Reference(title,options,id);
                };
                add("Titular o viajero","who");
                if(trip)add("Origen","from");else add("Recurso","asset");
                if(trip||kind=="give")add("Destino","to");
                f.Add(amount,prior==null?"1":V(prior,"units"));
                f.FormClosing+=(sender,args)=>{
                    if(f.DialogResult!=DialogResult.OK)return;
                    Func<string,string> idOf=title=>Id(fields[title]());
                    int count;Int32.TryParse(f.Get(amount),out count);
                    var move=Model.Obj("kind",kind,"who",idOf("Titular o viajero"),"units",count,
                        "asset",trip?"":idOf("Recurso"),"from",trip?idOf("Origen"):"",
                        "to",trip||kind=="give"?idOf("Destino"):"");
                    if(needsDay)trial["storyDay"]=f.Get("Día del universo");
                    if(needsTime)trial["timeline"]=f.Get("Hora de la escena (HH:mm)");
                    if(!Draft.ValidMove(move)||Draft.Day(trial)==Int32.MinValue||(trip&&Draft.Minute(trial)==Int64.MinValue)){
                        args.Cancel=true;MessageBox.Show(f,T(!Draft.ValidMove(move)?"Revisa las fichas y la cantidad.":"Indica día y hora (HH:mm)."));return;
                    }
                    f.Tag=move;
                };
                if(f.ShowDialog(this)!=DialogResult.OK)return;
                var rows=Draft.Moves(scene).Cast<object>().ToList();
                if(prior==null)rows.Add(f.Tag);else rows[rows.IndexOf(prior)]=f.Tag;
                trial["worldMoves"]=rows;Draft.ValidateWorld(trial);
                var projection=new D(host.saga==null?volume:host.saga.Pack());
                projection["chapters"]=Model.Rows(projection,"chapters").Select(x=>(object)(x==scene?trial:x)).ToList();
                ProjectStorage.CheckSize(projection);
                if(needsDay)scene["storyDay"]=trial["storyDay"];
                if(needsTime)scene["timeline"]=trial["timeline"];
                scene["worldMoves"]=rows;host.Changed();Context();
            }
        }
        void MovementLog(){
            var n=Require();var names=Model.Rows(volume,"entries").ToDictionary(Id,NameOf);
            var choices=Draft.Moves(n).Select(m=>new Item(m,T(MoveNames[Array.IndexOf(MoveTypes,V(m,"kind"))])+
                " · "+String.Join(" → ",new[]{"who","asset","from","to"}.Select(k=>V(m,k)).Where(key=>key!="").Select(key=>names.ContainsKey(key)?names[key]:"?"))+
                " · "+V(m,"units")+(V(m,"kind")=="trip"?" min":""))).ToList();
            if(choices.Count==0){Context();return;}
            var pick=Input.Pick(this,T("Movimientos de la escena"),choices);if(pick==null)return;
            using(var dialog=new Input(T("Movimientos de la escena"))){
                dialog.AddInfo("Escena",pick.Text);
                dialog.Options("Acción",new[]{"Editar","Eliminar"},"Editar");
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                if(dialog.Get("Acción")=="Editar"){EditMovement(pick.Data,V(pick.Data,"kind"));return;}
                if(MessageBox.Show(this,pick.Text,T("Eliminar"),MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                Model.A(n,"worldMoves").Remove(pick.Data);host.Changed();Context();
            }
        }
        void SetFact(){
            var n=Require();var entry=PickEntry();if(entry==null)return;
            using(var f=new Input(T("Registrar cambio…"))){
                f.AddInfo("Escena",host.ChapterLabel(n));f.Add("Atributo","");f.Add("Valor","",true);
                var scope=new[]{"Realidad","Lector","Personaje"};f.Options("Perspectiva",scope,scope[0]);
                if(f.ShowDialog(this)!=DialogResult.OK)return;
                string observer="";
                if(f.Get("Perspectiva")==scope[1])observer="reader";
                if(f.Get("Perspectiva")==scope[2]){var other=PickEntry();if(other==null)return;observer=Id(other);}
                if(observer!="reader"&&Draft.Day(n)==Int32.MinValue)throw new InvalidOperationException(T("Indica el día del universo en Estructura."));
                var fact=Draft.Fact(entry,n,f.Get("Atributo"),f.Get("Valor"),null);fact["observer"]=observer;
                Attach(entry,n);host.Changed();Context();
            }
        }
        void FactLog(){
            var e=PickEntry();if(e==null)return;
            var docs=All.ToDictionary(Id);
            var pick=Input.Pick(this,NameOf(e),Model.Rows(e,"storyFacts").Select(f=>new Item(f,(docs.ContainsKey(V(f,"scene"))?host.ChapterLabel(docs[V(f,"scene")]):"?")+"   ·   "+V(f,"key")+" = "+V(f,"value"))));
            if(pick==null)return;
            var value=Input.Ask(this,T("Corregir valor"),V(pick.Data,"key"),V(pick.Data,"value"),true);
            if(value==null)return;
            if(value==""&&MessageBox.Show(this,T("¿Quitar este cambio?"),NameOf(e),MessageBoxButtons.YesNo)==DialogResult.Yes)Model.A(e,"storyFacts").Remove(pick.Data);
            else if(value!="")pick.Data["value"]=value;
            host.Changed();Context();
        }
        internal void Context(){
            var n=Require();var nodes=All;var entries=Model.Rows(volume,"entries").ToList();
            string pov=V(n,"povId");var viewpoint=entries.FirstOrDefault(e=>Id(e)==pov);
            var sb=new StringBuilder(NameOf(n)+"\n"+V(n,"synopsis")+"\n");
            if(viewpoint!=null)sb.AppendLine(T("Punto de vista")+"  ·  "+NameOf(viewpoint));
            for(int i=3;i<11;i++)if(V(n,Fields[i])!="")sb.AppendLine(T(Labels[i])+"  ·  "+V(n,Fields[i]));
            if(Draft.Day(n)==Int32.MinValue)sb.AppendLine(T("Falta el día del universo. Solo se muestra lo revelado al lector."));
            sb.AppendLine(Draft.Line(n)==""?T("Común a todas las cronologías"):T("Cronología alternativa")+" · "+Draft.Line(n));
            var ledger=Draft.World(nodes,entries,null,n);
            if(ledger.Summary.Count>0)sb.AppendLine("\n"+T("Trayectos y recursos")+"\n"+String.Join("\n",ledger.Summary));
            foreach(var issue in ledger.Issues)sb.AppendLine("⚠ "+issue.Describe(host.ChapterLabel));
            var positions=Draft.Positions(nodes);
            foreach(var e in entries){
                var facts=new List<string>();
                foreach(string observer in new[]{"","reader",pov}.Distinct()){
                    string label=observer==""?T("Realidad"):observer=="reader"?T("Lector"):T("Punto de vista");
                    foreach(var f in Draft.AsOf(e,n,nodes,observer,positions))facts.Add(label+"   /   "+V(f,"key")+"   ·   "+V(f,"value"));
                }
                if(facts.Count==0&&!Model.A(e,"chapters").Contains(Id(n)))continue;
                sb.AppendLine("\n"+NameOf(e).ToUpperInvariant()+"   ·   "+V(e,"cat"));foreach(var line in facts)sb.AppendLine(line);
            }
            ShowReport("Contexto",sb.ToString());sideMode="context";
        }
    }
    internal sealed partial class WritingRoom {
        void SnapshotNode(){
            Flush();var n=Require();var label=Input.Ask(this,"Guardar versión…","Nombre de la copia","Revisión");
            if(String.IsNullOrWhiteSpace(label))return;
            Draft.Version(n,label);host.Changed();Status();
        }
        void SnapshotVolume(){
            Flush();string label=Input.Ask(this,"Guardar versión del libro…","Nombre de la copia","Revisión");
            if(String.IsNullOrWhiteSpace(label))return;
            SaveFrame(label);host.Changed();statusLine.Text=Nodes.Count+"  ·  "+T("Versiones guardadas");
        }
        internal D SaveFrame(string label){
            var frame=Draft.Capture(volume);frame["name"]=label;frame["id"]=Model.Id();
            frame["date"]=DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            var docs=Nodes;
            try{
                foreach(var n in docs){
                    Draft.Version(n,label);Model.Rows(n,"revisions").Last()["frame"]=Id(frame);
                }
                Model.A(volume,"draftFrames").Add(frame);
                ProjectStorage.CheckSize(host.RootStudio.Snapshot());
            }catch{
                foreach(var n in docs)Model.A(n,"revisions").RemoveAll(x=>V(x as D,"frame")==Id(frame));
                Model.A(volume,"draftFrames").Remove(frame);throw;
            }
            return frame;
        }
        static readonly string[] VersionKeys=Fields.Concat(new[]{"nativeRtf","html","comments","proposals",Footnotes.Key,
                WordFloating.Key,"roles","povId","requires","preparations","kind","omit","act","note"}).ToArray();
        void VolumeHistory(){
            Flush();
            var pick=Input.Pick(this,T("Versiones del volumen"),Model.Rows(volume,"draftFrames").Reverse()
                .Select(d=>new Item(d,V(d,"date")+"    /    "+NameOf(d))));
            if(pick==null)return;
            var old=Model.Rows(pick.Data,"items").Select(Id).ToArray();
            var present=Nodes.Select(Id).ToArray();
            var extras=present.Except(old).Count();
            string summary=old.Length+" documentos  ·  "+extras+" nuevos\n"+
                (old.SequenceEqual(present)?"Mismo orden":"Orden diferente")+"\n\n"+
                "Se recuperarán texto, estructura y propiedades. Los documentos nuevos quedarán al final, excluidos de publicación. Las fichas y los archivos vinculados se conservan. Se guardará una versión del libro actual.";
            if(MessageBox.Show(this,summary,pick.Text,MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
            RecoverFrame(pick.Data);
        }
        internal void RecoverFrame(D frame){
            Flush();
            var docs=Nodes;var current=docs.ToDictionary(Id);
            var order=Model.Rows(frame,"items").ToList();Draft.Depths(order);
            var originalIds=new HashSet<string>(order.Select(Id));
            var changes=new Dictionary<D,D>();
            foreach(var row in order){
                D n;if(!current.TryGetValue(Id(row),out n))throw new InvalidDataException(T("Falta un documento de la versión."));
                var snapshot=Model.Rows(n,"revisions").SingleOrDefault(x=>V(x,"frame")==Id(frame));
                if(snapshot==null)throw new InvalidDataException(T("Esta versión está incompleta."));
                var clone=Model.DecodeObject(Model.Encode(snapshot));var target=new D(n);
                target["parentId"]=Draft.Parent(row);
                foreach(var key in VersionKeys)if(clone.ContainsKey(key))target[key]=clone[key];else target.Remove(key);
                changes[n]=target;
            }
            var ordered=order.Select(x=>current[Id(x)]).ToList();
            foreach(var extra in docs.Where(x=>!originalIds.Contains(Id(x)))){
                var keep=new D(extra);keep["omit"]="1";
                if(originalIds.Contains(Draft.Parent(extra)))keep["parentId"]="";
                changes[extra]=keep;ordered.Add(extra);
            }
            var preview=new D(volume);preview["chapters"]=ordered.Select(x=>(object)changes[x]).ToList();
            Model.Validate(preview);
            var safety=SaveFrame(T("Antes de recuperar el libro"));
            try{
                var test=host.RootStudio.Snapshot();
                test["chapters"]=Model.Rows(test,"chapters").Select(x=>(object)(changes.ContainsKey(x)?changes[x]:x)).ToList();
                ProjectStorage.CheckSize(test);
            }catch{
                foreach(var n in docs)Model.A(n,"revisions").RemoveAll(x=>V(x as D,"frame")==Id(safety));
                Model.A(volume,"draftFrames").Remove(safety);throw;
            }
            foreach(var item in changes){
                item.Value["revisions"]=item.Key["revisions"];item.Key.Clear();
                foreach(var kv in item.Value)item.Key[kv.Key]=kv.Value;
                Modified.Add(item.Key);
            }
            volume["chapters"]=ordered.Cast<object>().ToList();volume.Remove("chapterOutlineChange");
            CloseSide();if(ordered.Count>0)ChangedStructure(ordered[0],true);else host.Changed();
        }
        D CaptureLayout(string title){
            var state=Model.Obj("name",title,"axis",deskSplit.Orientation==Orientation.Horizontal?"rows":"columns",
                "nav",navSplit.Panel1Collapsed?"0":"1","width",navSplit.SplitterDistance,"section",sideMode,
                "edge",panelEdge.ToString(),"ratio",splitRatio,"position",deskSplit.SplitterDistance,"pin",Id(pinned),"mode",boardMode,"active",Id(Current),
                "documents",session.Select(d=>(object)Id(d)).ToList(),"page",page);
            var main=active!=null&&!active.IsDisposed&&active!=secondary&&manuscript.Contains(active)?active:
                mounted.ContainsKey(page)?mounted[page].Editor:null;
            if(main!=null)state["active"]=Id(bindings[main]);
            RememberCaret(state,"caret",main);RememberCaret(state,"pinCaret",secondary);
            if(scroll!=null)state["offset"]=scroll.Value-offsets[page];
            return state;
        }
        void StoreLayout(){
            Flush();var name=Input.Ask(this,"Guardar espacio…","Nombre","");if(String.IsNullOrWhiteSpace(name))return;
            var list=Model.A(volume,"roomLayouts");
            var existing=list.Cast<D>().FirstOrDefault(d=>NameOf(d)==name);
            if(existing!=null){
                if(MessageBox.Show(this,T("¿Sustituir la vista guardada?"),name,MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
                list.Remove(existing);
            }
            list.Add(Workspace(name,false));host.Changed();
        }
        void LoadLayout(){
            var pick=Input.Pick(this,T("Espacios guardados"),Model.Rows(volume,"roomLayouts").Select(d=>new Item(d,NameOf(d))));
            if(pick!=null)RestoreWorkspace(pick.Data,false);
        }
        void ApplyLayout(D state){
            var all=All.ToDictionary(Id);CloseSide();
            var docs=Model.A(state,"documents").OfType<string>().Distinct().Where(all.ContainsKey).Select(id=>all[id]).ToList();
            if(docs.Count==0&&Current!=null)docs.Add(Current);
            session=docs;page=Math.Max(0,Math.Min(docs.Count-1,Value(state,"page")));Display();
            navSplit.Panel1Collapsed=V(state,"nav")=="0";
            if(!navSplit.Panel1Collapsed)navSplit.SplitterDistance=Math.Min(navSplit.Width-250,Math.Max(155,Value(state,"width",250)));
            panelEdge=SavedEdge(state);
            int extent=Math.Max(1,SpanFor(panelEdge)-deskSplit.SplitterWidth);
            int previous=Math.Max(0,Math.Min(extent,Value(state,"position",extent/2)));
            splitRatio=Math.Max(1,Math.Min(999,Value(state,"ratio",previous*1000/extent)));
            if(scroll!=null)RenderAt(offsets[page]+Math.Max(0,Math.Min(2600,Value(state,"offset"))));
            int idx=docs.FindIndex(n=>Id(n)==V(state,"active"));
            if(idx>=0&&mounted.ContainsKey(idx)){
                active=mounted[idx].Editor;ActivateNode(docs[idx]);RestoreCaret(state,"caret",active);
            }
            int mode=Value(state,"mode");string section=V(state,"section");
            if(section=="board")Board(Math.Max(0,Math.Min(4,mode)));
            else if(section=="context"&&Current!=null)Context();
            else if(section=="connections"&&Current!=null)Connections();
            else if(section=="dashboard")Dashboard();
            else if(section=="calendar")Calendar();
            else if(section=="parallel"&&all.ContainsKey(V(state,"pin")))Pin(all[V(state,"pin")]);
            ApplyRatio();
            RestoreCaret(state,"pinCaret",secondary);
            if(active!=null&&!active.IsDisposed)active.Focus();
        }
        void ReviewNode(){
            Flush();var n=Require();
            var pick=Input.Pick(this,T("Versiones"),Model.Rows(n,"revisions").Reverse().Select(r=>new Item(r,V(r,"label")+"   ·   "+V(r,"date"))));
            if(pick==null)return;
            using(var f=WorkspaceDialog(NameOf(n))){
                var split=new StudioSplit{Width=910,SplitterDistance=455,Dock=DockStyle.Fill};
                var left=RevisionPane(split.Panel1,pick.Text,Draft.Text(pick.Data),V(pick.Data,"nativeRtf"));
                var right=RevisionPane(split.Panel2,T("Actual"),Draft.Text(n),V(n,"nativeRtf"));
                var footer=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Bottom,Padding=new Padding(8)};
                ReviewStrip changes=null;
                var recover=Surface.Button("Recuperar selección",()=>Run(()=>{
                    if(changes.Current==null)return;Writable(n);Writable(pick.Data);
                    changes.Current.Select(left,right);
                    var before=right.Text;string expected=before.Remove(right.SelectionStart,right.SelectionLength).Insert(right.SelectionStart,left.SelectedText);
                    right.ReadOnly=false;
                    try{
                        if(left.SelectionLength==0)right.SelectedText="";else right.SelectedRtf=left.SelectedRtf;
                        if(right.Text!=expected)throw new InvalidOperationException(T("El cambio alteraría otros párrafos."));
                        Draft.Version(n,T("Antes de recuperar un bloque"));AlignRoles(n,before,right.Text);Assign(n,Content(right));f.DialogResult=DialogResult.OK;
                    }finally{right.ReadOnly=true;if(f.DialogResult!=DialogResult.OK)RichDocument.LoadChapter(right,n);}
                }),true);
                changes=new ReviewStrip(left,right,recover);
                footer.Controls.Add(recover);f.Controls.Add(changes);
                footer.Controls.Add(Surface.Button("Restaurar texto completo",()=>Run(()=>{
                    if(MessageBox.Show(f,T("Se guardará una copia del texto actual."),NameOf(n),MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
                    if(V(pick.Data,"workshopVersion")!="1"&&Restricted(n))
                        throw new InvalidOperationException(T("Usa el historial de Manuscrito para esta versión anterior."));
                    Draft.RestoreContent(n,pick.Data);Modified.Add(n);f.DialogResult=DialogResult.OK;
                })));
                f.Controls.Add(split);f.Controls.Add(footer);split.BringToFront();
                if(f.ShowDialog(this)==DialogResult.OK){CloseSide();host.Changed();Read(new List<D>{n});}
            }
        }
        void InspectStyle(){
            Flush();string value=Draft.Text(Require());
            var words=Regex.Matches(value,@"[\p{L}\p{M}]+").Cast<Match>().ToList();
            var sentences=Regex.Split(value,@"(?<=[.!?…])\s+").Where(s=>s.Trim().Length>0).ToArray();
            var lines=value.Split('\n');var report=new StringBuilder();
            report.AppendLine("Palabras   ·   "+Draft.Count(value));
            report.AppendLine("Frases   ·   "+sentences.Length);
            report.AppendLine("Párrafos con raya de diálogo   ·   "+lines.Count(l=>l.TrimStart().StartsWith("—")));
            report.AppendLine("\nTÉRMINOS FRECUENTES\n");
            foreach(var pair in words.Where(w=>w.Length>=5).GroupBy(w=>w.Value,StringComparer.CurrentCultureIgnoreCase)
                .OrderByDescending(g=>g.Count()).Where(g=>g.Count()>1).Take(18))report.AppendLine(pair.Key+"   ×   "+pair.Count());
            report.AppendLine("\nFRASES DE MÁS DE 40 PALABRAS\n");
            foreach(var sentence in sentences.Where(x=>Draft.Count(x)>40).Take(30))report.AppendLine(sentence+"\n");
            report.AppendLine("\nREPETICIONES CERCANAS\n");
            var last=new Dictionary<string,int>(StringComparer.CurrentCultureIgnoreCase);int shown=0;
            for(int i=0;i<words.Count&&shown<40;i++){
                string term=words[i].Value;int j;
                if(term.Length>4&&last.TryGetValue(term,out j)&&i-j<14){report.AppendLine(term+"   ·   "+words[j].Index+" / "+words[i].Index);shown++;}
                last[term]=i;
            }
            ShowReport("Indicadores de estilo",report.ToString());
        }
        void Goals(){if(EditPlan(volume,this))Dashboard();}
        bool EditPlan(D book,Form owner){
            using(var f=new Input(T("Objetivos…")+"   /   "+NameOf(book))){
                f.Size=new Size(560,Math.Min(760,Screen.FromControl(owner).WorkingArea.Height-50));
                string[] titles={"Palabras del libro","Palabras al día","Palabras por semana","Palabras por mes"};
                string[] keys={"bookGoal","dayGoal","weekGoal","monthGoal"};
                for(int i=0;i<keys.Length;i++)f.Add(titles[i],WritingActivity.Number(book,keys[i]).ToString());
                f.Add("Fecha límite (aaaa-mm-dd)",V(book,"deadline"));
                var week=f.WritingDays(WritingPlan.Week(book));
                f.Add("Descansos (aaaa-mm-dd)",String.Join(Environment.NewLine,WritingPlan.Breaks(book).OrderBy(d=>d).Select(WritingActivity.DateKey)),true);
                var draft=new D();
                f.FormClosing+=(sender,args)=>{
                    if(f.DialogResult!=DialogResult.OK)return;
                    try{
                        for(int i=0;i<keys.Length;i++){
                            int n;
                            if(!Int32.TryParse(f.Get(titles[i]),out n)||n<0)throw new InvalidDataException(T("Comprueba las cantidades y la fecha."));
                            draft[keys[i]]=n;
                        }
                        var date=f.Get("Fecha límite (aaaa-mm-dd)");
                        if(date!="")WritingPlan.Parse(date);
                        draft["deadline"]=date;
                        WritingPlan.Schedule(draft,week(),f.Get("Descansos (aaaa-mm-dd)"));
                    }catch(InvalidDataException ex){args.Cancel=true;MessageBox.Show(f,ex.Message);}
                };
                if(f.ShowDialog(owner)!=DialogResult.OK)return false;
                foreach(var field in draft)book[field.Key]=field.Value;
                host.Changed();return true;
            }
        }
        static string PlanStatus(WritingPlan p){
            if(p.Goal==0)return T("Sin objetivo");
            if(p.Left==0)return T("Objetivo alcanzado");
            if(!p.Due.HasValue)return T("Sin fecha límite");
            if(p.Due.Value<p.Today)return T("Plazo vencido");
            if(p.Days==0)return T("Sin días disponibles");
            return p.Needed.ToString("N0",System.Globalization.CultureInfo.GetCultureInfo(Locale.Code))+" "+T("palabras por jornada");
        }
        static string Signed(long n){return n.ToString("+#,0;-#,0;0",System.Globalization.CultureInfo.GetCultureInfo(Locale.Code));}
        internal void Planner(){
            Flush();TickClock(true);
            var books=host.saga==null?new List<D>{volume}:host.saga.Books.ToList();
            var counts=books.SelectMany(Draft.Nodes).Where(Draft.Included).ToDictionary(n=>n,n=>Draft.Count(Draft.Text(n)));
            var today=DateTime.Today;
            var plans=books.ToDictionary(b=>b,b=>new WritingPlan(b,today,Draft.Nodes(b).Where(counts.ContainsKey).Sum(n=>(long)counts[n])));
            D destination=null;
            using(var f=WorkspaceDialog(T("Plan de escritura"))){
                var culture=System.Globalization.CultureInfo.GetCultureInfo(Locale.Code);
                f.Size=new Size(1080,710);f.MinimumSize=new Size(670,510);
                var top=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Top,Padding=new Padding(5)};
                var pick=new StudioCombo{Width=240,DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName=T("Libro")};
                foreach(var b in books)pick.Items.Add(new Item(b,NameOf(b)));
                pick.SelectedIndex=books.IndexOf(volume);
                var mode=new StudioCombo{Width=205,DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName=T("Vista")};
                mode.Items.AddRange(new object[]{T("Agenda"),T("Actividad"),T("Documentos"),T("Volúmenes")});mode.SelectedIndex=0;
                var pendingOnly=new CheckBox{AutoSize=true,Text=T("Solo pendientes"),Margin=new Padding(5,9,5,5)};
                var cards=new TableLayoutPanel{Dock=DockStyle.Top,ColumnCount=3,RowCount=1,Height=f.Font.Height*5+32,Padding=new Padding(0,0,0,8)};
                var captions=new Label[3];var values=new Label[3];var notes=new Label[3];
                for(int i=0;i<3;i++){
                    cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
                    var tile=new Panel{Dock=DockStyle.Fill,Padding=new Padding(14,9,14,9),BackColor=i==0?Surface.Dark:Surface.Canvas,Margin=new Padding(4)};
                    Color ink=i==0?Surface.ChromeInk:Surface.Ink;
                    captions[i]=new Label{Dock=DockStyle.Top,Height=f.Font.Height+4,ForeColor=i==0?Surface.ChromeInk:Surface.Muted,UseMnemonic=false,AutoEllipsis=true};
                    values[i]=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Font=new Font("Segoe UI",15,FontStyle.Bold),ForeColor=i==0?(StudioPalette.Current.Key=="sakura"?Surface.Navy:Surface.Canary):ink,AutoEllipsis=true};
                    notes[i]=new Label{Dock=DockStyle.Bottom,Height=f.Font.Height+5,ForeColor=ink,AutoEllipsis=true};
                    tile.Controls.Add(values[i]);tile.Controls.Add(captions[i]);tile.Controls.Add(notes[i]);cards.Controls.Add(tile,i,0);
                }
                var foot=new Label{Dock=DockStyle.Bottom,Height=f.Font.Height*3+12,BackColor=Surface.Canvas,ForeColor=Surface.Ink,Padding=new Padding(10,6,10,6),UseMnemonic=false,AutoEllipsis=true};
                var grid=ResultGrid();grid.ColumnHeadersDefaultCellStyle.Font=f.Font;grid.DefaultCellStyle.Font=f.Font;
                grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None;grid.RowTemplate.Height=f.Font.Height+19;
                grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;grid.ColumnHeadersHeight=f.Font.Height+21;
                grid.DefaultCellStyle.Padding=grid.ColumnHeadersDefaultCellStyle.Padding=new Padding(8,3,8,3);
                Func<D> current=()=>books[pick.SelectedIndex];
                var trend=new Panel{Dock=DockStyle.Top,BackColor=Surface.Canvas,Height=118,AccessibleName=T("Balance neto"),Cursor=Cursors.Hand};
                var tip=new ToolTip();f.Disposed+=(s,e)=>tip.Dispose();
                Func<int,int> dayFromX=x=>Math.Max(0,Math.Min(27,(x-12)*28/Math.Max(1,trend.Width-24)));
                trend.Resize+=(s,e)=>trend.Invalidate();
                trend.MouseMove+=(s,e)=>{
                    var d=today.AddDays(dayFromX(e.X)-28);var value=plans[current()].At(d);
                    string label=d.ToString("ddd dd MMM",culture)+"   ·   "+Signed(value[0]-value[1])+" "+T("palabras");
                    if(tip.GetToolTip(trend)!=label)tip.SetToolTip(trend,label);
                };
                trend.MouseClick+=(s,e)=>{
                    if(grid.Rows.Count!=28||mode.SelectedIndex!=1)return;
                    grid.CurrentCell=grid.Rows[27-dayFromX(e.X)].Cells[0];grid.Focus();
                };
                grid.SelectionChanged+=(s,e)=>{if(trend.Visible)trend.Invalidate();};
                trend.Paint+=(s,e)=>{
                    var stats=plans[current()];int w=Math.Max(28,trend.Width-24);
                    var amounts=Enumerable.Range(0,28).Select(i=>stats.At(today.AddDays(i-28))).Select(row=>row[0]-row[1]).ToArray();
                    long hi=Math.Max(1,amounts.Max()),lo=Math.Min(0,amounts.Min());
                    int units=Math.Max(12,trend.Height-trend.Font.Height-24);
                    int zero=10+(int)(hi*units/(double)(hi-lo));
                    using(var pen=new Pen(Surface.Line))e.Graphics.DrawLine(pen,12,zero,w+12,zero);
                    for(int i=0;i<28;i++){
                        int x=12+w*i/28,span=w*(i+1)/28-w*i/28;
                        int h=Math.Max(1,(int)Math.Round(units*Math.Abs((double)amounts[i])/(hi-lo)));
                        bool selected=grid.CurrentRow!=null&&grid.CurrentRow.Index==27-i;
                        var bar=new Rectangle(x+2,amounts[i]>=0?zero-h:zero,Math.Max(2,span-5),h);
                        using(var brush=new SolidBrush(amounts[i]<0?Surface.Error:amounts[i]==0?Surface.Line:Surface.Navy))e.Graphics.FillRectangle(brush,bar);
                        if(selected)using(var pen=new Pen(Surface.Ink,2))e.Graphics.DrawRectangle(pen,Rectangle.Inflate(bar,1,1));
                        if(i%7==0||i==27)TextRenderer.DrawText(e.Graphics,today.AddDays(i-28).ToString("dd MMM",culture),trend.Font,
                            new Rectangle(i==27?w-90:x,units+17,102,trend.Font.Height+3),Surface.Muted,
                            (i==27?TextFormatFlags.Right:TextFormatFlags.Left)|TextFormatFlags.SingleLine);
                    }
                };
                Action<string[]> headers=names=>{
                    grid.Rows.Clear();grid.Columns.Clear();
                    for(int i=0;i<names.Length;i++){
                        AddColumn(grid,names[i],i==0?225:145);
                        grid.Columns[i].SortMode=DataGridViewColumnSortMode.NotSortable;
                    }
                    grid.Columns[0].AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;grid.Columns[0].MinimumWidth=160;
                };
                Action<int,string,string,string> metric=(i,title,value,note)=>{
                    captions[i].Text=T(title);values[i].Text=value;notes[i].Text=note;
                };
                Action fitTrend=()=>trend.Visible=mode.SelectedIndex==1&&f.ClientSize.Height>560;
                f.Resize+=(s,e)=>fitTrend();
                Action render=()=>{
                    fitTrend();trend.Invalidate();
                    var book=current();var p=plans[book];int kind=mode.SelectedIndex;
                    pendingOnly.Visible=kind==2;pick.Enabled=kind!=3;
                    string due=p.Due.HasValue?p.Due.Value.ToString("d",culture):"—";
                    metric(0,"Palabras",p.Words.ToString("N0",culture),p.Goal>0?T("Objetivo")+"   "+p.Goal.ToString("N0",culture)+"   ·   "+(p.Words/(double)p.Goal).ToString("P0",culture):T("Sin objetivo"));
                    metric(1,"Pendientes",p.Goal>0?p.Left.ToString("N0",culture):"—",PlanStatus(p));
                    metric(2,"Fin estimado",p.Estimate.HasValue?p.Estimate.Value.ToString("d",culture):"—",T("Fecha límite")+"   "+due);
                    grid.SuspendLayout();
                    try{
                        if(kind==0){
                            headers(new[]{"Día","Plan","Objetivo","Pendientes","Acumulado"});
                            long projected=p.Words;
                            for(int i=0;i<28;i++){
                                DateTime d=today.AddDays(i);bool work=p.Working(d);
                                bool late=p.Due.HasValue&&d>p.Due.Value;
                                long q=p.Quota(d);bool target=p.Goal>0&&p.Due.HasValue&&!late;
                                projected+=q;
                                int row=grid.Rows.Add(d.ToString("ddd dd MMM",culture),T(late?"Fuera de plazo":work?"Escritura":"Descanso"),
                                    !target||!work?"—":(i==0?p.Needed:q).ToString("N0",culture),target?q.ToString("N0",culture):"—",target?projected.ToString("N0",culture):"—");
                                if(!work||late)grid.Rows[row].DefaultCellStyle.ForeColor=Surface.Muted;
                            }
                            foot.Text=T("Hoy")+"   "+Signed(p.TodayNet)+"   ·   "+T("Días disponibles")+"   "+(p.Due.HasValue?p.Days.ToString():"—")+"   ·   "+PlanStatus(p)
                                +"\n"+T("Ritmo observado")+"   "+p.Pace.ToString("N1",culture)+" "+T("palabras por jornada")+"   ·   "+T("Últimos 28 días completos");
                        }else if(kind==1){
                            metric(0,"Balance neto",Signed(p.Added-p.Removed),T("Periodo anterior")+"   "+Signed(p.PreviousNet));
                            metric(1,"Días con escritura",p.ActiveDays+" / 28",T("Racha")+"   "+p.Streak);
                            metric(2,"Tiempo registrado",(p.Seconds/3600)+" h "+(p.Seconds/60%60)+" min",T("Últimos 28 días completos"));
                            headers(new[]{"Día","Añadidas","Retiradas","Balance neto","Sesión","Objetivo diario"});
                            int goal=WritingActivity.Number(book,"dayGoal");
                            for(int i=1;i<=28;i++){
                                var day=today.AddDays(-i);var row=p.At(day);
                                grid.Rows.Add(day.ToString("ddd dd MMM",culture),row[0],row[1],Signed(row[0]-row[1]),(row[2]/60)+" min",
                                    goal==0||!p.Working(day)?"—":((row[0]-row[1])/(double)goal).ToString("P0",culture));
                            }
                            foot.Text=T("Últimos 28 días completos")+"   ·   +"+p.Added.ToString("N0",culture)+"   −"+p.Removed.ToString("N0",culture)+"\n"+T("Ritmo observado")+"   "+p.Pace.ToString("N1",culture)+" "+T("palabras por jornada");
                        }else if(kind==2){
                            headers(new[]{"Título","Estado","Trama","Palabras","Objetivo","Pendientes"});
                            foreach(var doc in Draft.Nodes(book).Where(counts.ContainsKey)){
                                int goal=WritingActivity.Number(doc,"goal"),left=Math.Max(0,goal-counts[doc]);
                                if(pendingOnly.Checked&&left==0)continue;
                                int index=grid.Rows.Add(NameOf(doc),V(doc,"state"),V(doc,"thread"),counts[doc],goal>0?goal.ToString():"—",goal>0?left.ToString():"—");
                                grid.Rows[index].Tag=doc;
                            }
                            foot.Text=grid.Rows.Count+"   "+T("Documentos")+"   ·   "+T("Doble clic para abrir");
                        }else{
                            metric(0,"Volúmenes",books.Count.ToString(),T("Documentos")+"   "+counts.Count);
                            metric(1,"Palabras",plans.Values.Sum(v=>v.Words).ToString("N0",culture),T("Hoy")+"   "+Signed(plans.Values.Sum(v=>v.TodayNet)));
                            metric(2,"Pendientes",plans.Values.Sum(v=>v.Left).ToString("N0",culture),T("Sin objetivo")+"   "+plans.Values.Count(v=>v.Goal==0));
                            headers(new[]{"Libro","Palabras","Objetivo","Pendientes","Fecha límite","Fin estimado"});
                            foreach(var b in books){
                                var v=plans[b];int index=grid.Rows.Add(NameOf(b),v.Words,v.Goal>0?v.Goal.ToString():"—",v.Goal>0?v.Left.ToString():"—",
                                    v.Due.HasValue?v.Due.Value.ToString("d",culture):"—",v.Estimate.HasValue?v.Estimate.Value.ToString("d",culture):"—");
                                grid.Rows[index].Tag=b;
                            }
                            foot.Text=T("Doble clic para abrir")+"   ·   "+T("Volúmenes");
                        }
                    }finally{grid.ResumeLayout();}
                };
                Action open=()=>{
                    if(grid.CurrentRow==null)return;
                    var item=grid.CurrentRow.Tag as D;if(item==null)return;
                    if(mode.SelectedIndex==3){pick.SelectedIndex=books.IndexOf(item);mode.SelectedIndex=0;}
                    else if(mode.SelectedIndex==2){destination=item;f.Close();}
                };
                grid.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0)open();};
                grid.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;open();}};
                var edit=Surface.Button("Objetivos…",()=>Run(()=>{
                    var b=mode.SelectedIndex==3&&grid.CurrentRow!=null?(D)grid.CurrentRow.Tag:current();
                    if(EditPlan(b,f)){plans[b]=new WritingPlan(b,today,plans[b].Words);render();}
                }),true);
                top.Controls.AddRange(new Control[]{pick,mode,edit,pendingOnly});
                f.Controls.Add(grid);f.Controls.Add(foot);f.Controls.Add(trend);f.Controls.Add(cards);f.Controls.Add(top);
                pick.SelectedIndexChanged+=(s,e)=>render();mode.SelectedIndexChanged+=(s,e)=>render();pendingOnly.CheckedChanged+=(s,e)=>render();
                f.Shown+=(s,e)=>render();f.ShowDialog(this);
            }
            if(destination!=null)Read(new List<D>{destination});
        }
        internal void Dashboard(){
            Flush();var docs=Nodes.Where(Draft.Included).ToList();var counts=docs.ToDictionary(n=>n,n=>Draft.Count(Draft.Text(n)));
            var sum=counts.Values.Sum();var sb=new StringBuilder(NameOf(volume)+"\n");
            int goal=WritingActivity.Number(volume,"bookGoal");
            sb.AppendLine(String.Format("{0:N0} palabras   ·   {1} documentos incluidos",sum,docs.Count));
            if(goal>0)sb.AppendLine("Objetivo   ·   "+goal+"   /   "+((double)sum/goal).ToString("P0"));
            var forecast=new WritingPlan(volume,DateTime.Today,sum);
            sb.AppendLine(PlanStatus(forecast));
            if(forecast.Estimate.HasValue)sb.AppendLine(T("Fin estimado")+"   "+forecast.Estimate.Value.ToShortDateString());
            sb.AppendLine("\nACTIVIDAD   /   objetivo diario "+WritingActivity.Number(volume,"dayGoal").ToString()+"\n");
            foreach(var d in WritingActivity.Rows(volume).Reverse().Take(30))sb.AppendLine(V(d,"date")+"      +"+V(d,"added")+"     −"+V(d,"removed"));
            sb.AppendLine("Variaciones netas entre guardados del texto.");
            var names=Model.Rows(volume,"entries").ToDictionary(Id,NameOf);
            foreach(string k in new[]{"povId","thread","state"}){
                sb.AppendLine("\n"+(k=="povId"?"PUNTO DE VISTA":k=="thread"?"TRAMA":"ESTADO")+"\n");
                foreach(var group in docs.GroupBy(n=>V(n,k)).OrderByDescending(g=>g.Sum(n=>counts[n]))){
                    string key=group.Key;sb.AppendLine((key==""?"—":k=="povId"&&names.ContainsKey(key)?names[key]:key)+"    ·    "+group.Count()+"    /    "+group.Sum(n=>counts[n])+" palabras");
                }
            }
            sb.AppendLine("\nTENSIÓN   /   orden del manuscrito\n");
            foreach(var n in docs){int value;if(Int32.TryParse(V(n,"pressure"),out value))sb.AppendLine(new string('━',Math.Min(10,Math.Max(0,value)))+"  "+value+"   "+NameOf(n));}
            var panel=new Panel{Padding=new Padding(8),BackColor=Surface.Canvas};
            var choices=new[]{"Resumen","Punto de vista","Trama","Estado","Tensión (0–10)","Objetivo de palabras","Apariciones"};
            var axis=AtlasUi.Choice(choices,choices[0]);axis.Dock=DockStyle.Top;
            var report=new RichTextBox{ReadOnly=true,DetectUrls=false,Text=sb.ToString(),BackColor=Surface.Canvas,
                ForeColor=Surface.Ink,BorderStyle=BorderStyle.None,Font=new Font("Segoe UI",11),Dock=DockStyle.Fill};
            var rows=new List<Tuple<string,int,int,List<D>>>();
            var chart=new ListBox{DrawMode=DrawMode.OwnerDrawFixed,Dock=DockStyle.Fill,BackColor=Surface.Canvas,ForeColor=Surface.Ink,
                BorderStyle=BorderStyle.None,ItemHeight=Font.Height*3+12,IntegralHeight=false,Visible=false,AccessibleName=T("Progreso y reparto")};
            chart.DrawItem+=(s,e)=>{
                if(e.Index<0||e.Index>=rows.Count)return;
                var row=rows[e.Index];var r=e.Bounds;bool selected=(e.State&DrawItemState.Selected)!=0;
                using(var brush=new SolidBrush(selected?Surface.Tint:Surface.Canvas))e.Graphics.FillRectangle(brush,r);
                int x=r.X+10,w=Math.Max(4,r.Width-20),y=r.Top+5;
                string total=axis.SelectedIndex==4?row.Item2+" / 10":axis.SelectedIndex==5?row.Item2+" / "+row.Item3:
                    row.Item4.Count+"  ·  "+row.Item2.ToString("N0")+" "+T("palabras");
                var flags=TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis;
                TextRenderer.DrawText(e.Graphics,row.Item1,Font,new Rectangle(x,y,w,Font.Height+3),Surface.Ink,flags);
                TextRenderer.DrawText(e.Graphics,total,Font,new Rectangle(x,y+Font.Height+2,w,Font.Height+3),Surface.Muted,flags);
                var track=new Rectangle(x,y+Font.Height*2+8,w,6);Surface.Fill(e.Graphics,track,Surface.Line,3);
                if(row.Item2>0&&row.Item3>0){
                    track.Width=Math.Max(3,(int)(Math.Min(1.0,(double)row.Item2/row.Item3)*w));
                    Surface.Fill(e.Graphics,track,Surface.Navy,3);
                }
            };
            Action update=()=>{
                int mode=axis.SelectedIndex;
                chart.Visible=mode>0;report.Visible=mode==0;
                chart.BeginUpdate();
                try{
                    rows.Clear();chart.Items.Clear();
                    if(mode==0)return;
                    if(mode<=3){
                        var key=mode==1?"povId":mode==2?"thread":"state";
                        foreach(var group in docs.GroupBy(n=>V(n,key)).OrderByDescending(g=>g.Sum(n=>counts[n]))){
                            string name=group.Key==""?"—":mode==1&&names.ContainsKey(group.Key)?names[group.Key]:group.Key;
                            rows.Add(Tuple.Create(name,group.Sum(n=>counts[n]),sum,group.ToList()));
                        }
                    }else if(mode==6){
                        var membership=docs.Select((doc,i)=>new{doc,i}).ToDictionary(p=>Id(p.doc),p=>p.i);
                        foreach(var entry in Model.Rows(volume,"entries")){
                            var arc=Model.A(entry,"chapters").OfType<string>().Distinct().Where(membership.ContainsKey).Select(id=>membership[id]).OrderBy(i=>i).Select(i=>docs[i]).ToList();
                            if(arc.Count>0)rows.Add(Tuple.Create(NameOf(entry),arc.Sum(n=>counts[n]),sum,arc));
                        }
                    }else foreach(var doc in docs){
                        int val;Int32.TryParse(V(doc,mode==4?"pressure":"goal"),out val);
                        rows.Add(Tuple.Create(NameOf(doc),mode==4?val:counts[doc],mode==4?10:val,new List<D>{doc}));
                    }
                    chart.Items.AddRange(rows.Select(r=>(object)r.Item1).ToArray());
                    if(rows.Count>0)chart.SelectedIndex=0;
                }finally{chart.EndUpdate();}
            };
            var read=Surface.Button("Leer selección",()=>Run(()=>{if(chart.SelectedIndex>=0)Read(rows[chart.SelectedIndex].Item4);}),true);
            read.Dock=DockStyle.Bottom;read.Visible=false;
            chart.DoubleClick+=(s,e)=>read.PerformClick();
            chart.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter)read.PerformClick();};
            axis.SelectionChangeCommitted+=(s,e)=>{update();read.Visible=axis.SelectedIndex!=0&&rows.Count>0;};
            panel.Controls.Add(chart);panel.Controls.Add(report);panel.Controls.Add(axis);panel.Controls.Add(read);
            Side("dashboard",T("Progreso y reparto"),panel);

        }
        void AddResource(){
            var scene=Require();Flush();
            var link=ImportResearch(scene,this);
            if(link!=null)ResearchDesk(Research.Key(link));
        }
        D ImportResearch(D scene,Form owner){
            if(host.RootStudio.path==null&&!host.Save(true))return null;
            using(var dialog=new OpenFileDialog{Filter=T("Documentación")+"|*.txt;*.md;*.pdf;*.jpg;*.jpeg;*.png;*.docx;*.wav;*.mp3;*.mp4;*.rtf;*.webp"}){
                if(dialog.ShowDialog(owner)!=DialogResult.OK)return null;
                string file=dialog.FileName,key=Model.Hash(file).Replace("-","")+Path.GetExtension(file).ToLowerInvariant();
                string folder=Path.Combine(Path.GetDirectoryName(host.RootStudio.path),"WORL-D.media");
                ProjectMedia.Add(file,folder,key);
                var prior=All.SelectMany(Research.Links).FirstOrDefault(r=>Research.Key(r)==key);
                var result=Research.Link(scene,prior??Model.Obj("name",Path.GetFileName(file),"key",key));
                host.Changed();return result;
            }
        }
        static readonly string[] ResearchTitles={"Título","Autor","Año","Editorial","DOI / ISBN / URL","Etiquetas","Notas"};
        D EditSource(Form owner,D resource){
            using(var f=new Input(T("Ficha bibliográfica"))){
                f.Size=new Size(570,Math.Min(700,Screen.FromControl(owner).WorkingArea.Height-50));
                for(int i=0;i<ResearchTitles.Length;i++)f.Add(ResearchTitles[i],V(resource,Research.Fields[i]),i==6);
                if(f.ShowDialog(owner)!=DialogResult.OK)return null;
                var data=Model.Obj("key",resource==null?"ref:"+Model.Id():Research.Key(resource));
                for(int i=0;i<ResearchTitles.Length;i++)data[Research.Fields[i]]=f.Get(ResearchTitles[i]);
                if(NameOf(data)=="")throw new InvalidDataException(T("Referencia inválida."));
                return data;
            }
        }
        void Quote(Form owner,D scene,D source,D prior,string locator,string value){
            using(var f=new Input(T("Cita"))){
                f.Size=new Size(560,Math.Min(610,Screen.FromControl(owner).WorkingArea.Height-50));
                f.AddInfo("Escena",host.ChapterLabel(scene)+"   ·   "+NameOf(source));
                f.Add("Página o tiempo",prior==null?locator:V(prior,"locator"));
                f.Add("Cita",prior==null?value:V(prior,"quote"),true);
                f.Add("Notas",V(prior,"note"),true);
                if(f.ShowDialog(owner)!=DialogResult.OK)return;
                var q=Model.Obj("locator",f.Get("Página o tiempo"),"quote",f.Get("Cita"),"note",f.Get("Notas"));
                if(!Research.ValidQuote(q))throw new InvalidDataException(T("Cita inválida."));
                var record=Research.Link(scene,source);
                var quotes=Model.A(record,"citations");
                if(prior==null)quotes.Add(q);else quotes[quotes.IndexOf(prior)]=q;
                host.Changed();
            }
        }
        void Resources(){ResearchDesk("");}
        void ResearchDesk(string focus){
            Flush();var scene=Require();var docs=All;
            D open=null,go=null;
            using(var f=WorkspaceDialog(T("Centro de investigación")+"   /   "+host.ChapterLabel(scene))){
                var top=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(5)};
                var bottom=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(5)};
                var search=new TextBox{Width=215,AccessibleName=T("Buscar")};
                var local=new CheckBox{Text=T("Solo esta escena"),AutoSize=true,Margin=new Padding(8,10,8,6)};
                var grid=ResultGrid();grid.ColumnHeadersDefaultCellStyle.Font=f.Font;grid.DefaultCellStyle.Font=f.Font;
                grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None;
                grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
                grid.ColumnHeadersHeight=f.Font.Height+20;grid.RowTemplate.Height=f.Font.Height+18;
                grid.DefaultCellStyle.Padding=new Padding(8,3,8,3);
                grid.ColumnHeadersDefaultCellStyle.Padding=new Padding(8,3,8,3);
                AddColumn(grid,"Título",260);AddColumn(grid,"Autor",165);AddColumn(grid,"Año",85);AddColumn(grid,"Escenas",90);AddColumn(grid,"Citas",90);
                grid.Columns[0].AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;grid.Columns[0].MinimumWidth=180;
                var detail=new RichTextBox{ReadOnly=true,DetectUrls=false,Dock=DockStyle.Bottom,Height=118,BorderStyle=BorderStyle.None,
                    BackColor=Surface.Canvas,ForeColor=Surface.Ink,AccessibleName=T("Ficha bibliográfica")};
                var shell=new Panel{Dock=DockStyle.Fill,Padding=new Padding(6)};
                var details=new Panel{Dock=DockStyle.Bottom,Padding=new Padding(14,10,14,10),Height=130,BackColor=Surface.Canvas};
                detail.Dock=DockStyle.Fill;details.Controls.Add(detail);
                var caption=new Label{Dock=DockStyle.Top,Text=T("Ficha bibliográfica"),ForeColor=Surface.Ink,AutoEllipsis=true,Height=f.Font.Height+8};
                details.Controls.Add(caption);
                shell.Controls.Add(grid);shell.Controls.Add(details);
                shell.Resize+=(s,e)=>details.Height=Math.Max(84,Math.Min(176,shell.ClientSize.Height/3));
                Func<D> current=()=>grid.CurrentRow==null?null:grid.CurrentRow.Tag as D;
                Func<D,D> here=src=>Research.Links(scene).FirstOrDefault(r=>Research.Key(r)==Research.Key(src));
                Func<D,List<D>> scenes=src=>docs.Where(n=>Research.Links(n).Any(r=>Research.Key(r)==Research.Key(src))).ToList();
                var actions=new Dictionary<string,Button>();
                Action update=()=>{
                    var r=current();foreach(var b in actions.Values)b.Enabled=r!=null;
                    if(r==null){detail.Text=T("Añade una referencia a la escena activa.");return;}
                    actions["Abrir"].Enabled=!Research.Manual(Research.Key(r));
                    actions["Vincular"].Enabled=here(r)==null;actions["Desvincular"].Enabled=here(r)!=null;
                    detail.Text=Research.Export(new[]{r},false)+V(r,"tags")+"   "+V(r,"notes")+"\n"+
                        String.Join("\n",scenes(r).SelectMany(n=>Research.Links(n).Where(x=>Research.Key(x)==Research.Key(r)).SelectMany(x=>
                            Research.Quotes(x).Select(q=>host.ChapterLabel(n)+"   ·   "+Research.Citation(r,q)+"   "+V(q,"note")))));
                };
                bool loading=false;
                Action<string> refresh=key=>{
                    loading=true;grid.SuspendLayout();
                    try{
                        grid.Rows.Clear();int select=0;
                        var groups=docs.SelectMany(n=>Research.Links(n).Select(r=>new{Scene=n,Source=r})).ToLookup(a=>Research.Key(a.Source));
                        foreach(var r in Research.Sources(docs)){
                            var links=groups[Research.Key(r)];
                            if(local.Checked&&!links.Any(a=>a.Scene==scene))continue;
                            string term=search.Text.Trim();
                            if(term!=""&&!Research.Fields.Any(k=>ContainsText(V(r,k),term))&&!links.Any(a=>ContainsText(host.ChapterLabel(a.Scene),term)||
                                Research.Quotes(a.Source).Any(q=>ContainsText(Research.Citation(r,q)+" "+V(q,"note"),term))))continue;
                            int i=grid.Rows.Add(NameOf(r),V(r,"author"),V(r,"year"),links.Count(),links.Sum(a=>Research.Quotes(a.Source).Count()));
                            grid.Rows[i].Tag=r;if(Research.Key(r)==key)select=i;
                        }
                        if(grid.Rows.Count>0)grid.CurrentCell=grid.Rows[select].Cells[0];
                    }finally{loading=false;grid.ResumeLayout();update();}
                };
                Action<D> reveal=r=>{if(r==null)return;search.Clear();refresh(Research.Key(r));};
                Action<string,Action<D>> button=(label,action)=>{
                    var btn=Surface.Button(label,()=>Run(()=>{var r=current();if(r!=null)action(r);}),actions.Count==0);
                    actions.Add(label,btn);bottom.Controls.Add(btn);
                };
                Action<D> preview=r=>{
                    if(Research.Manual(Research.Key(r))){detail.Focus();return;}
                    open=r;f.Close();
                };
                button("Abrir",preview);
                button("Editar",r=>{
                    var edited=EditSource(f,r);if(edited==null)return;
                    foreach(var link in docs.SelectMany(Research.Links).Where(x=>Research.Key(x)==Research.Key(r)))Research.CopyFields(edited,link);
                    host.Changed();reveal(r);
                });
                button("Vincular",r=>{if(here(r)==null){Research.Link(scene,r);host.Changed();}local.Checked=true;reveal(r);});
                button("Nueva cita",r=>{Quote(f,scene,r,null,"","");refresh(Research.Key(r));});
                button("Citas",r=>{
                    var items=new List<Item>();var owners=new Dictionary<D,D>();
                    foreach(var doc in scenes(r))foreach(var link in Research.Links(doc).Where(a=>Research.Key(a)==Research.Key(r)))
                        foreach(var q in Research.Quotes(link)){owners[q]=doc;items.Add(new Item(q,host.ChapterLabel(doc)+" · "+Research.Citation(r,q)+" "+V(q,"note")));}
                    if(items.Count==0){Quote(f,scene,r,null,"","");refresh(Research.Key(r));return;}
                    var selected=Input.Pick(f,T("Citas"),items);if(selected==null)return;
                    var cite=selected.Data;var target=owners[cite];
                    using(var chooser=new Input(T("Cita"))){
                        chooser.AddInfo("Cita",Research.Citation(r,cite));
                        chooser.Options("Acción",new[]{"Copiar","Editar","Ir a la escena","Eliminar"},"Copiar");
                        if(chooser.ShowDialog(f)!=DialogResult.OK)return;
                        switch(chooser.Get("Acción")){
                            case "Copiar":Clipboard.SetText(Research.Citation(r,cite));break;
                            case "Editar":Quote(f,target,r,cite,"","");break;
                            case "Ir a la escena":go=target;f.Close();return;
                            case "Eliminar":
                                if(MessageBox.Show(f,Research.Citation(r,cite),T("Eliminar"),MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes){
                                    foreach(var link in Research.Links(target).Where(a=>Research.Key(a)==Research.Key(r)))Model.A(link,"citations").Remove(cite);
                                    host.Changed();
                                }break;
                        }
                    }
                    refresh(Research.Key(r));
                });
                button("Escenas",r=>{var pick=Input.Pick(f,T("Escenas"),scenes(r).Select(n=>new Item(n,host.ChapterLabel(n))));if(pick!=null){go=pick.Data;f.Close();}});
                button("Desvincular",r=>{
                    var link=here(r);if(link==null)return;
                    if(MessageBox.Show(f,host.ChapterLabel(scene)+"\n"+NameOf(r)+"\n"+T("Se quitarán también las citas de esta escena."),T("Desvincular"),MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                    Model.A(scene,Research.Manual(Research.Key(link))?"bibliography":"resources").Remove(link);host.Changed();refresh("");
                });
                top.Controls.AddRange(new Control[]{new Label{Text=T("Buscar"),AutoSize=true,Margin=new Padding(4,9,4,0)},search,local,
                    Surface.Button("Añadir archivo",()=>Run(()=>reveal(ImportResearch(scene,f)))),
                    Surface.Button("Nueva fuente",()=>Run(()=>{var data=EditSource(f,null);if(data==null)return;var link=Research.Link(scene,data);host.Changed();reveal(link);})),
                    Surface.Button("Bibliografía",()=>Run(()=>{
                        var rows=grid.Rows.Cast<DataGridViewRow>().Select(row=>(D)row.Tag).ToList();if(rows.Count==0)return;
                        using(var save=new SaveFileDialog{FileName="Bibliografia",Filter="TXT|*.txt|RIS|*.ris",AddExtension=true}){
                            if(save.ShowDialog(f)!=DialogResult.OK)return;
                            string ext=Path.GetExtension(save.FileName).ToLowerInvariant();
                            if(ext!=".txt"&&ext!=".ris")throw new InvalidDataException(T("Referencia inválida."));
                            Model.Atomic(save.FileName,tmp=>File.WriteAllText(tmp,Research.Export(rows,ext==".ris"),new UTF8Encoding(false)),false);
                        }
                    }))});
                grid.SelectionChanged+=(s,e)=>{if(!loading)update();};grid.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0)preview((D)grid.Rows[e.RowIndex].Tag);};
                search.TextChanged+=(s,e)=>refresh("");local.CheckedChanged+=(s,e)=>refresh("");
                f.Controls.Add(shell);f.Controls.Add(top);f.Controls.Add(bottom);
                f.MinimumSize=new Size(650,490);f.Shown+=(s,e)=>refresh(focus);f.ShowDialog(this);
            }
            if(go!=null)Read(new List<D>{go});
            else if(open!=null)OpenResearch(open);
        }
        void Publication(){
            using(var f=new Input(T("Perfil de publicación…"))){
                f.Options("Perfil",new[]{"Libro","Borrador completo","Selección marcada"},V(volume,"publishMode"));
                f.Options("Escenas en Word",new[]{"Título y salto","Separador","Sin título"},V(volume,"sceneHead"));
                f.Add("Separador",V(volume,"separator")==""?"⁂":V(volume,"separator"));
                f.AddInfo("Selección marcada","Guarda las marcas del árbol. La selección puede incluir documentos excluidos.");
                if(f.ShowDialog(this)!=DialogResult.OK)return;
                var marked=Nodes.Where(x=>branches[x].Checked).Select(x=>(object)Id(x)).ToList();
                if(f.Get("Perfil")=="Selección marcada"&&marked.Count==0)throw new InvalidDataException(T("La selección está vacía."));
                volume["publishMode"]=f.Get("Perfil");volume["publishIds"]=marked;volume["sceneHead"]=f.Get("Escenas en Word");volume["separator"]=f.Get("Separador");
                host.Changed();statusLine.Text=f.Get("Perfil")+"    ·    "+PublicationNodes(volume).Length+" "+T("documentos");
            }
        }
        void Compile(){Flush();host.CompileBook();}
        void ImportProject(){Flush();if(host.ImportScrivFile()){CloseSide();ChangedStructure(Nodes.Last(),true);}}
    }

    internal static D[] PublicationNodes(D b){return PublicationPlan.Eligible(b);}
    void ImportScriv(){Sync();if(ImportScrivFile()){SetChapter(Draft.Nodes(book).Last());Switch("Manuscrito");}}
    bool ImportScrivFile(){
        using(var dialog=new OpenFileDialog{Filter="Scrivener 3 (*.scrivx)|*.scrivx"}){
            if(dialog.ShowDialog(this)!=DialogResult.OK)return false;
            var warnings=new List<string>();var incoming=ScrivReader.Read(dialog.FileName,warnings);
            if(incoming.Count==0)throw new InvalidDataException("No se encontraron documentos en el borrador.");
            string report=incoming.Count+" documentos en el borrador. Se añadirán al final del volumen.\n\n"+
                "Se conservan la estructura, el texto RTF, la sinopsis, las notas, el estado y las etiquetas compatibles. Quedan fuera la investigación y las anotaciones en línea. Instantáneas RTF recuperadas: "+incoming.Sum(x=>Model.Rows(x,"revisions").Count())+"\n\n"+
                warnings.Count+" avisos\n"+String.Join("\n",warnings.Take(8))+"\n\n¿Importar el borrador?";
            if(MessageBox.Show(this,report,"Scrivener",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return false;
            var original=book["chapters"];book["chapters"]=Model.A(book,"chapters").Concat(incoming.Cast<object>()).ToList();
            try{var packed=RootStudio.Snapshot();Model.Validate(packed);ProjectStorage.CheckSize(packed);}
            catch{book["chapters"]=original;throw;}
            Changed();return true;
        }
    }
}

internal static class ScrivReader {
    internal static List<D> Read(string manifest,List<string> warnings){
        var config=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=16*1024*1024};
        XDocument xml;using(var r=XmlReader.Create(manifest,config))xml=XDocument.Load(r);
        var binder=xml.Root.Element("Binder");var draft=binder==null?null:binder.Elements("BinderItem").FirstOrDefault(n=>(string)n.Attribute("Type")=="DraftFolder");
        if(draft==null||draft.Element("Children")==null)throw new InvalidDataException("No se encontró el borrador de Scrivener 3.");
        var files=Path.Combine(Path.GetDirectoryName(manifest),"Files");string data=Path.Combine(files,"Data");
        CheckPath(files);CheckPath(data);
        var result=new List<D>();var seen=new HashSet<Guid>();var parents=new Dictionary<XElement,D>();
        var roots=new[]{Path.Combine(Path.GetDirectoryName(manifest),"Snapshots"),Path.Combine(files,"Snapshots")}.Where(Directory.Exists).ToList();
        foreach(var root in roots)CheckPath(root);
        var names=new Dictionary<string,string>();
        foreach(var group in xml.Root.Elements().Where(x=>x.Name=="LabelSettings"||x.Name=="StatusSettings"||x.Name=="Keywords")){
            foreach(var node in group.Descendants().Where(x=>x.Attribute("ID")!=null)){
                var label=((string)node.Element("Title")??(string)node.Element("Name")??node.Value).Trim();
                if(label!="")names[node.Name.LocalName+":"+(string)node.Attribute("ID")]=label;
            }
        }
        long budget=64*1024*1024;
        foreach(var item in draft.Element("Children").Descendants("BinderItem")){
            string uuid=(string)item.Attribute("UUID");Guid id;
            if(!Guid.TryParseExact(uuid,"D",out id)||!seen.Add(id)||result.Count>=10000)throw new InvalidDataException("Identificador de documento inválido o duplicado.");
            string folder=Path.Combine(data,uuid);if(Directory.Exists(folder))CheckPath(folder);
            D parent=null;var ancestor=item.Ancestors("BinderItem").FirstOrDefault();if(ancestor!=null)parents.TryGetValue(ancestor,out parent);
            string title=(string)item.Element("Title");if(String.IsNullOrWhiteSpace(title))title="Documento "+(result.Count+1);
            var n=Model.Chapter(title,"");n["sourceUuid"]=uuid;n["parentId"]=Draft.Id(parent);
            bool group=(string)item.Attribute("Type")=="Folder";
            n["kind"]=group?"Capítulo":"Escena";
            var meta=item.Element("MetaData");if(meta!=null&&(string)meta.Element("IncludeInCompile")=="No")n["omit"]="1";
            var notes=new List<string>();
            foreach(var file in new[]{"content.rtf","synopsis.txt","notes.rtf","notes.txt"}){
                string path=Path.Combine(folder,file);
                if(!File.Exists(path)){if(!group&&file=="content.rtf")warnings.Add(title+" · sin content.rtf");continue;}
                Charge(path,ref budget);
                if(file=="synopsis.txt")n["synopsis"]=File.ReadAllText(path);
                else if(file=="content.rtf")LoadRich(path,n);
                else if(file=="notes.txt")notes.Add(File.ReadAllText(path));
                else{var temp=new D();notes.Add(LoadRich(path,temp));}
            }
            if(meta!=null){
                foreach(string key in new[]{"Status","Label"}){
                    var value=((string)meta.Element(key)??"").Trim();
                    if(value==""||value=="-1")continue;
                    string resolved;
                    if(names.TryGetValue(key+":"+value,out resolved))value=resolved;
                    n[key=="Status"?"state":"scrivLabel"]=value;
                    notes.Add(key+" · "+value);
                }
                if(Model.S(n,"synopsis")==""&&meta.Element("Synopsis")!=null)n["synopsis"]=meta.Element("Synopsis").Value;
                foreach(var k in meta.Descendants("Keyword")){
                    string resolved;var key=(string)k.Attribute("ID")??k.Value.Trim();
                    notes.Add("Keyword · "+(names.TryGetValue("Keyword:"+key,out resolved)?resolved:key));
                }
            }
            n["note"]=String.Join("\n\n",notes.Distinct());
            foreach(var root in roots){
                foreach(var suffix in new[]{".snapshots",""}){
                    string history=Path.Combine(root,uuid+suffix);
                    if(!Directory.Exists(history))continue;
                    CheckPath(history);
                    var filesFound=Directory.EnumerateFiles(history).Where(v=>Path.GetExtension(v).Equals(".rtf",StringComparison.OrdinalIgnoreCase)).Take(1001).ToList();
                    if(filesFound.Count>1000)throw new InvalidDataException("Demasiadas instantáneas en "+title);
                    foreach(var path in filesFound.OrderBy(v=>v,StringComparer.Ordinal)){
                        Charge(path,ref budget);
                        var version=Model.Chapter(title,"");LoadRich(path,version);
                        var date=File.GetLastWriteTimeUtc(path);
                        version["label"]="Scrivener · "+Path.GetFileNameWithoutExtension(path);
                        version["date"]=date.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                        version["time"]=(long)(date-new DateTime(1970,1,1)).TotalMilliseconds;
                        Model.A(n,"revisions").Add(version);
                    }
                }
            }
            parents[item]=n;result.Add(n);
        }
        Draft.Depths(result);return result;
    }
    static void Charge(string path,ref long budget){
        CheckPath(path);long bytes=new FileInfo(path).Length;
        budget-=bytes+1024;
        if(budget<0||bytes>16*1024*1024)throw new InvalidDataException("Importación demasiado grande para una sola operación.");
    }
    static string LoadRich(string path,D target){
        var raw=File.ReadAllBytes(path);
        if(Regex.IsMatch(Encoding.GetEncoding(1252).GetString(raw),@"\\(object|objdata|field|pict|shppict|datastore)\b",RegexOptions.IgnoreCase))
            throw new InvalidDataException(Path.GetFileName(path)+" · El RTF contiene objetos, campos o imágenes. Exporta el borrador desde Scrivener como DOCX.");
        using(var box=new RichTextBox{DetectUrls=false}){
            using(var stream=new MemoryStream(raw))box.LoadFile(stream,RichTextBoxStreamType.RichText);
            target["nativeRtf"]=box.Rtf;target["html"]=Model.Html(box.Text);return box.Text;
        }
    }
    static void CheckPath(string p){
        if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Se omitió la importación porque contiene enlaces de archivo.");
    }
}

// Virtual card surface. Only visible rows are painted and hit-tested.
internal sealed class SequenceGrid : ScrollableControl {
    internal Action<D> Open;
    internal Action<D,D,int> DropCard;
    internal D Selected;
    sealed class Tile {internal D Row;internal Rectangle Box;internal string Caption,Description,Label;}
    readonly List<Tile> tiles=new List<Tile>();
    readonly List<D> documents;
    readonly Dictionary<string,string> names;
    readonly Dictionary<string,int> levels;
    readonly int mode;
    readonly Font strong;
    readonly List<KeyValuePair<int,string>> headings=new List<KeyValuePair<int,string>>();
    int h,gap,marker;Tile start,hover;Point down;
    internal SequenceGrid(List<D> nodes,List<D> entries,int view,D current){
        Dock=DockStyle.Fill;AutoScroll=true;DoubleBuffered=true;ResizeRedraw=true;BackColor=Surface.Mist;
        Font=new Font("Segoe UI",10);strong=new Font("Segoe UI",11,FontStyle.Bold);
        documents=nodes;names=entries.ToDictionary(Draft.Id,Model.Name);levels=Draft.Depths(nodes);
        Selected=current;mode=view;TabStop=true;AccessibleName=Locale.T("Corcho de secuencias");
        Arrange();
    }
    protected override void Dispose(bool disposing){if(disposing)strong.Dispose();base.Dispose(disposing);}
    string Group(D n){
        if(mode==0)return "";
        if(mode==4)return Draft.Day(n)==Int32.MinValue?"—":"Día "+Draft.Day(n);
        string key=Model.S(n,mode==1?"povId":mode==2?"state":"thread");
        return key==""?"—":mode==1&&names.ContainsKey(key)?names[key]:key;
    }
    internal void RefreshDocument(D n){
        if(Model.S(n,"synopsis")!="")return;
        var tile=tiles.FirstOrDefault(t=>t.Row==n);if(tile==null)return;
        var plain=Draft.Text(n);tile.Description=plain.Substring(0,Math.Min(350,plain.Length)).Replace('\n',' ');Invalidate();
    }
    int width;
    protected override void OnResize(EventArgs e){base.OnResize(e);if(documents!=null&&Width!=width)Arrange();}
    void Arrange(){
        width=Width;int line=Font.Height;gap=Math.Max(12,line*2/3);h=line*7+gap*2;
        int available=Math.Max(120,Width-2*gap-SystemInformation.VerticalScrollBarWidth);
        int cols=Math.Max(1,(available+gap)/(line*14+gap)),w=(available+gap)/cols-gap;
        var rows=mode==4?documents.OrderBy(n=>Draft.Moment(n)==Int64.MinValue?Int64.MaxValue:Draft.Moment(n)).ToList():documents;
        var index=documents.Select((n,j)=>new{n,j}).ToDictionary(p=>p.n,p=>p.j+1);
        int y=gap;tiles.Clear();headings.Clear();
        foreach(var group in rows.GroupBy(Group)){
            if(mode!=0){headings.Add(new KeyValuePair<int,string>(y,group.Key+"   /   "+group.Count()));y+=line+gap;}
            int i=0;
            foreach(var n in group){
                string desc=Model.S(n,"synopsis");
                if(desc==""){string html=Model.S(n,"html");desc=Model.Plain(html.Substring(0,Math.Min(350,html.Length)));}
                var label=Model.S(n,"state")+(Model.S(n,"thread")==""?"":"    ·    "+Model.S(n,"thread"));
                tiles.Add(new Tile{Row=n,Caption=index[n].ToString("000")+"   /   "+Locale.T(Draft.Kind(n))+(Draft.Included(n)?"":"   ○"),
                    Description=desc.Replace('\n',' '),Label=label,Box=new Rectangle(gap+(i%cols)*(w+gap),y+(i/cols)*(h+gap),w,h)});
                i++;
            }
            y+=((i+cols-1)/cols)*(h+gap);
        }
        AutoScrollMinSize=new Size(0,y);
    }
    void Draw(Graphics g,string value,Font f,Color color,Rectangle box,bool wrap=false){
        TextRenderer.DrawText(g,value,f,box,color,TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis|
            (wrap?TextFormatFlags.WordBreak:TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter));
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);var g=e.Graphics;var p=AutoScrollPosition;int line=Font.Height;
        foreach(var pair in headings)if(pair.Key+p.Y>=-line*2&&pair.Key+p.Y<Height)
            Draw(g,pair.Value,strong,Surface.Navy,new Rectangle(gap,pair.Key+p.Y,Width-3*gap,line+6));
        foreach(var t in tiles){
            var r=t.Box;r.Offset(p);if(!r.IntersectsWith(e.ClipRectangle))continue;
            bool selected=t.Row==Selected;Surface.Fill(g,r,selected?Surface.Active:Surface.Canvas,10);
            Color fg=selected?Color.White:Surface.Ink,soft=selected?Color.White:Surface.Muted;
            int x=r.X+gap,w=r.Width-2*gap,y=r.Y+gap;
            var tab=new Rectangle(x,y+3,6,line-5);Surface.Fill(g,tab,selected?Surface.Canary:Surface.Navy,2);
            Draw(g,t.Caption,Font,soft,new Rectangle(x+12,y,w-12,line));
            int indent=Math.Min(w/4,levels[Draft.Id(t.Row)]*9);
            Draw(g,Model.Name(t.Row),strong,fg,new Rectangle(x+indent,y+line,w-indent,2*line));
            Draw(g,t.Description,Font,soft,new Rectangle(x,y+line*3,w,line*2+2),true);
            Draw(g,t.Label,Font,fg,new Rectangle(x,y+line*6,w,line));
            if(t==hover&&start!=null&&mode==0)using(var pen=new Pen(Surface.Navy,4)){
                if(marker==0)g.DrawRectangle(pen,r);else{int at=marker<0?r.Left-4:r.Right+3;g.DrawLine(pen,at,r.Top,at,r.Bottom);}
            }
        }
        if(tiles.Count==0)Draw(g,Locale.T("Crea el primer documento para empezar."),Font,Surface.Muted,ClientRectangle,true);
    }
    Tile Hit(Point p){p.Offset(-AutoScrollPosition.X,-AutoScrollPosition.Y);return tiles.FirstOrDefault(t=>t.Box.Contains(p));}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left){start=Hit(e.Location);down=e.Location;Capture=start!=null;}}
    protected override void OnMouseMove(MouseEventArgs e){
        base.OnMouseMove(e);if(start==null||mode!=0)return;
        if(e.Y<20||e.Y>Height-20)AutoScrollPosition=new Point(0,Math.Max(0,-AutoScrollPosition.Y+(e.Y<20?-20:20)));
        hover=Hit(e.Location);if(hover==null||hover==start){hover=null;Invalidate();return;}
        marker=(ModifierKeys&Keys.Shift)!=0?0:e.X<hover.Box.Left+hover.Box.Width/2?-1:1;Invalidate();
    }
    protected override void OnMouseUp(MouseEventArgs e){
        base.OnMouseUp(e);var source=start;var dest=hover;start=hover=null;Capture=false;Invalidate();
        if(source!=null&&dest!=null&&Hit(e.Location)==dest&&mode==0&&Math.Abs(down.X-e.X)+Math.Abs(down.Y-e.Y)>5)DropCard(source.Row,dest.Row,marker);
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e){
        var card=Hit(e.Location);start=hover=null;Capture=false;if(card!=null)Open(card.Row);
    }
}
}

namespace WorldDesktop {
internal partial class Studio {
    // Late binding keeps the desktop build independent of Office and speech SDKs.
    internal sealed class Narrator : IDisposable {
        object voice;
        readonly List<object> tokens=new List<object>();
        internal readonly List<string> Names=new List<string>();
        const System.Reflection.BindingFlags Get=System.Reflection.BindingFlags.GetProperty;
        const System.Reflection.BindingFlags Set=System.Reflection.BindingFlags.SetProperty;
        const System.Reflection.BindingFlags Call=System.Reflection.BindingFlags.InvokeMethod;
        static object Send(object obj,string method,System.Reflection.BindingFlags flags,params object[] args){
            return obj.GetType().InvokeMember(method,flags,null,obj,args);
        }
        static void Release(object obj){
            if(obj!=null&&System.Runtime.InteropServices.Marshal.IsComObject(obj))
                System.Runtime.InteropServices.Marshal.ReleaseComObject(obj);
        }
        internal Narrator(object engine){
            voice=engine;object available=null;
            try{
                available=Send(voice,"GetVoices",Call,"","");
                int count=Convert.ToInt32(Send(available,"Count",Get));
                for(int i=0;i<count;i++){
                    var token=Send(available,"Item",Call|Get,i);tokens.Add(token);
                    Names.Add(Convert.ToString(Send(token,"GetDescription",Call,0)));
                }
                if(count==0)throw new InvalidOperationException(Locale.T("No hay voces disponibles."));
            }catch{Dispose();throw;}
            finally{Release(available);}
        }
        internal void Choose(int index){Send(voice,"Voice",Set,tokens[index]);}
        internal void Rate(int rate){Send(voice,"Rate",Set,rate);}
        internal void Play(string passage){Send(voice,"Speak",Call,passage,19);} // async, purge, literal text
        internal bool Done(){return Convert.ToBoolean(Send(voice,"WaitUntilDone",Call,0));}
        internal void Pause(bool pause){Send(voice,pause?"Pause":"Resume",Call);}
        internal void Stop(){Send(voice,"Speak",Call,"",19);}
        public void Dispose(){
            if(voice==null)return;
            try{Stop();}catch(Exception){}
            foreach(var t in tokens)Release(t);tokens.Clear();Release(voice);voice=null;
        }
    }
    internal static List<string> SpeechParts(string source){
        var parts=new List<string>();
        foreach(string row in source.Replace("\uFFFC"," ").Replace('\r','\n').Split('\n')){
            string s=row.Trim();
            for(int i=0;i<s.Length;){
                int end=Math.Min(s.Length,i+420);
                if(end<s.Length){
                    int j=end;
                    while(j>i+140&&".!?。！？…".IndexOf(s[j-1])<0)j--;
                    if(j<=i+140){j=end;while(j>i+140&&!Char.IsWhiteSpace(s[j-1]))j--;}
                    if(j>i+140)end=j;
                    if(Char.IsLowSurrogate(s[end])&&Char.IsHighSurrogate(s[end-1]))end--;
                }
                string part=s.Substring(i,end-i).Trim();
                if(part.Length>0)parts.Add(part);
                i=end;
            }
        }
        return parts;
    }
    static void Listen(Form owner,string source){
        var parts=SpeechParts(source);
        if(parts.Count==0){MessageBox.Show(owner,Locale.T("No hay texto para leer."));return;}
        Narrator speaker;
        try{
            var type=Type.GetTypeFromProgID("SAPI.SpVoice");
            if(type==null)throw new InvalidOperationException();
            speaker=new Narrator(Activator.CreateInstance(type));
        }catch(Exception){MessageBox.Show(owner,Locale.T("No hay voces disponibles."));return;}
        using(speaker)Reader(owner,parts,speaker);
    }
    internal static void Reader(Form owner,List<string> parts,Narrator speaker){
        using(var form=WorkspaceDialog(Locale.T("Lectura en voz alta")))
        using(var tick=new Timer{Interval=140}){
            var header=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(8)};
            var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(8)};
            var voice=new StudioCombo{Width=285,DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName=Locale.T("Voz")};
            voice.Items.AddRange(speaker.Names.Cast<object>().ToArray());voice.SelectedIndex=0;
            var speed=new NumericUpDown{Minimum=-10,Maximum=10,Width=72,AccessibleName=Locale.T("Velocidad")};
            var count=new Label{AutoSize=true,Margin=new Padding(10,8,6,6)};
            header.Controls.AddRange(new Control[]{voice,new Label{Text=Locale.T("Velocidad"),AutoSize=true,Margin=new Padding(6,8,4,6)},speed,count});
            var preview=new RichTextBox{ReadOnly=true,Dock=DockStyle.Fill,BackColor=Surface.Canvas,ForeColor=Surface.Ink,
                Font=new Font("Georgia",16),BorderStyle=BorderStyle.None,DetectUrls=false,HideSelection=false,AccessibleName=form.Text};
            var page=new Panel{Padding=new Padding(24),Dock=DockStyle.Fill,BackColor=Surface.Canvas};
            page.Controls.Add(preview);
            bool playing=false,paused=false;int current=0;
            Button play=null,stop=null,prior=null,next=null;
            Action display=()=>{
                count.Text=(current+1)+" / "+parts.Count;
                prior.Enabled=current>0;next.Enabled=current+1<parts.Count;stop.Enabled=playing;
                play.Text=Locale.T(!playing?"Reproducir":paused?"Reanudar":"Pausa");
                if(preview.Text!=parts[current])preview.Text=parts[current];
            };
            Action<Action> safe=operation=>{
                try{operation();display();}
                catch(Exception){tick.Stop();MessageBox.Show(form,Locale.T("No se pudo reproducir la voz."));form.Close();}
            };
            Action halt=()=>{
                tick.Stop();if(paused)speaker.Pause(false);
                speaker.Stop();playing=paused=false;
            };
            Action start=()=>{
                speaker.Choose(voice.SelectedIndex);speaker.Rate((int)speed.Value);
                speaker.Play(parts[current]);playing=true;paused=false;tick.Start();
            };
            Action<int> jump=where=>safe(()=>{
                bool resume=playing&&!paused;if(playing)halt();current=where;if(resume)start();
            });
            play=Surface.Button("Reproducir",()=>safe(()=>{
                if(!playing)start();else{paused=!paused;speaker.Pause(paused);}
            }),true);
            stop=Surface.Button("Detener",()=>safe(halt));
            prior=Surface.Button("Anterior",()=>jump(current-1));
            next=Surface.Button("Siguiente",()=>jump(current+1));
            speed.ValueChanged+=(s,e)=>safe(()=>speaker.Rate((int)speed.Value));
            voice.SelectedIndexChanged+=(s,e)=>jump(current);
            tick.Tick+=(s,e)=>{
                if(!playing||paused)return;
                safe(()=>{
                    if(!speaker.Done())return;
                    if(current+1<parts.Count){current++;start();}else{tick.Stop();playing=false;current=0;}
                });
            };
            form.FormClosing+=(s,e)=>tick.Stop();
            var close=Surface.Button("Cerrar",()=>form.Close());form.CancelButton=close;
            footer.Controls.AddRange(new Control[]{prior,play,stop,next,close});
            form.Controls.Add(page);form.Controls.Add(header);form.Controls.Add(footer);
            display();form.ShowDialog(owner);
        }
    }
    internal sealed partial class WritingRoom {
        void ReadAloud(){
            Flush();
            if(passage.Count>0){Listen(this,PassageText());return;}
            if(active!=null&&!active.IsDisposed&&active.SelectionLength>0){Listen(this,ManuscriptTables.Plain(active.SelectedText));return;}
            Listen(this,ManuscriptTables.Plain(Draft.Text(Require())));
        }
    }
}
}

namespace WorldDesktop {
internal partial class Studio {
    internal sealed partial class WritingRoom {
        void OpenResearch(D source){
            string location=Research.Verified(host.RootStudio.path,Research.Key(source));
            string ext=Path.GetExtension(location);
            var view=new Panel{BackColor=Surface.Canvas,Padding=new Padding(8)};
            var tools=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(3),WrapContents=true};
            Func<string> locator=()=>"",selection=()=>"";
            try{
                Control content;
                if(ext==".pdf"){
                    var pdf=new ResearchPdf(location);content=pdf;
                    locator=()=>pdf.PageLabel;
                }else if(ext==".mp3"||ext==".wav"||ext==".mp4"){
                    content=ResearchPlayer.Create(location,out locator);
                }else if((ext==".txt"||ext==".md")&&new FileInfo(location).Length<4000000){
                    var box=new RichTextBox{ReadOnly=true,DetectUrls=false,Text=File.ReadAllText(location),Font=new Font("Segoe UI",11),
                        BorderStyle=BorderStyle.None,ForeColor=Surface.Ink,BackColor=Surface.Canvas};
                    selection=()=>box.SelectedText;locator=()=>T("Línea")+" "+(1+box.GetLineFromCharIndex(box.SelectionStart));
                    content=box;
                }else if((ext==".png"||ext==".jpg"||ext==".jpeg")&&new FileInfo(location).Length<16000000){
                    var pic=new PictureBox{SizeMode=PictureBoxSizeMode.Zoom,Image=Image.FromFile(location)};
                    pic.Disposed+=(s,e)=>pic.Image.Dispose();content=pic;
                }else content=new Label{Text=T("Vista previa no disponible.")+"\n"+location,AutoEllipsis=true,Padding=new Padding(8)};
                content.Dock=DockStyle.Fill;view.Controls.Add(content);
                tools.Controls.Add(Surface.Button("Nueva cita",()=>Run(()=>Quote(this,Require(),source,null,locator(),selection())),true));
                tools.Controls.Add(Surface.Button("Bibliografía",()=>Run(()=>ResearchDesk(Research.Key(source)))));
                tools.Controls.Add(Surface.Button("Mostrar archivo",()=>Run(()=>System.Diagnostics.Process.Start("explorer.exe","/select,\""+location+"\""))));
                view.Controls.Add(tools);Side("media",NameOf(source),view);
            }catch{view.Dispose();throw;}
        }
    }

    // The .NET Framework compiler used by the offline installer has no Windows SDK.
    // Bind the OS PDF runtime only when a PDF is opened.
    internal sealed class PdfSource : IDisposable {
        readonly System.Reflection.Assembly runtime;
        readonly Type pdfType;
        readonly FileStream file;
        IDisposable input;
        object document;
        internal int Pages{get;private set;}
        static Type RuntimeType(string name){
            return Type.GetType("Windows.Data.Pdf."+name+", Windows.Data.Pdf, ContentType=WindowsRuntime",true);
        }
        internal PdfSource(string path){
            runtime=System.Reflection.Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
            pdfType=RuntimeType("PdfDocument");
            file=File.OpenRead(path);
            try{input=Wrap(file);}catch{file.Dispose();throw;}
        }
        IDisposable Wrap(Stream stream){
            return (IDisposable)runtime.GetType("System.IO.WindowsRuntimeStreamExtensions",true)
                .GetMethod("AsRandomAccessStream",new[]{typeof(Stream)}).Invoke(null,new object[]{stream});
        }
        static object Invoke(Type type,object instance,string method,params object[] args){
            return type.GetMethods().Single(m=>m.Name==method&&m.GetParameters().Length==args.Length).Invoke(instance,args);
        }
        System.Threading.Tasks.Task AsTask(object op,Type result){
            var convert=runtime.GetType("System.WindowsRuntimeSystemExtensions",true).GetMethods()
                .Single(m=>m.Name=="AsTask"&&m.GetParameters().Length==1&&m.GetParameters()[0].ParameterType.Name==
                    (result==null?"IAsyncAction":"IAsyncOperation`1"));
            if(result!=null)convert=convert.MakeGenericMethod(result);
            return (System.Threading.Tasks.Task)convert.Invoke(null,new[]{op});
        }
        internal async System.Threading.Tasks.Task Load(){
            var load=AsTask(Invoke(pdfType,null,"LoadFromStreamAsync",input),pdfType);
            await load;
            document=load.GetType().GetProperty("Result").GetValue(load,null);
            Pages=Convert.ToInt32(pdfType.GetProperty("PageCount").GetValue(document,null));
            if(Pages<1)throw new InvalidDataException();
        }
        internal async System.Threading.Tasks.Task<Bitmap> Render(int index){
            var page=Invoke(pdfType,document,"GetPage",(uint)index);
            using((IDisposable)page)
            using(var bytes=new MemoryStream())
            using(var output=Wrap(bytes)){
                var pageType=RuntimeType("PdfPage");var optType=RuntimeType("PdfPageRenderOptions");
                var options=Activator.CreateInstance(optType);
                var size=pageType.GetProperty("Size").GetValue(page,null);
                double w=Convert.ToDouble(size.GetType().GetProperty("Width").GetValue(size,null));
                double h=Convert.ToDouble(size.GetType().GetProperty("Height").GetValue(size,null));
                if(!(w>0&&h>0))throw new InvalidDataException();
                double scale=2400/Math.Max(w,h);
                optType.GetProperty("DestinationWidth").SetValue(options,(uint)Math.Max(1,w*scale),null);
                optType.GetProperty("DestinationHeight").SetValue(options,(uint)Math.Max(1,h*scale),null);
                await AsTask(Invoke(pageType,page,"RenderToStreamAsync",output,options),null);
                bytes.Position=0;
                using(var picture=Image.FromStream(bytes))return new Bitmap(picture);
            }
        }
        public void Dispose(){
            document=null;
            try{if(input!=null)input.Dispose();}finally{file.Dispose();}
        }
    }
    internal sealed class ResearchPdf : UserControl {
        readonly Panel area=new Panel{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Surface.Mist};
        readonly PictureBox image=new PictureBox{SizeMode=PictureBoxSizeMode.Zoom};
        readonly NumericUpDown number=new NumericUpDown{Minimum=1,Maximum=1,Value=1,Width=75,AccessibleName=Locale.T("Página")};
        readonly Label total=new Label{AutoSize=true,Margin=new Padding(5,8,5,4)};
        readonly Button prev,next;
        readonly string file;
        PdfSource pdf;
        bool busy,started;
        int shown,zoom=100;
        internal string PageLabel{get{return shown>0?Locale.T("Página")+" "+shown:"";}}
        internal ResearchPdf(string location){
            file=location;
            var tools=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(3)};
            prev=Surface.Button("‹",()=>{if(number.Value>1)number.Value--;});prev.AccessibleName=Locale.T("Anterior");
            next=Surface.Button("›",()=>{if(number.Value<number.Maximum)number.Value++;});next.AccessibleName=Locale.T("Siguiente");
            var scale=new StudioCombo{Width=92,DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Zoom"};
            scale.Items.AddRange(new object[]{"75 %","100 %","125 %","150 %","200 %","300 %"});scale.SelectedIndex=1;
            scale.SelectedIndexChanged+=(s,e)=>{zoom=Int32.Parse(scale.Text.Split(' ')[0]);Fit();};
            area.Controls.Add(image);area.SizeChanged+=(s,e)=>Fit();
            tools.Controls.AddRange(new Control[]{prev,number,total,next,scale});
            Controls.Add(area);Controls.Add(tools);
            number.ValueChanged+=(s,e)=>LoadPage();
            Load+=(s,e)=>{if(!started){started=true;LoadPage();}};
        }
        void Fit(){
            if(image.Image==null)return;
            int width=Math.Max(1,(area.ClientSize.Width-SystemInformation.VerticalScrollBarWidth-12)*zoom/100);
            image.Size=new Size(width,Math.Max(1,(int)Math.Min(50000,width*(double)image.Image.Height/image.Image.Width)));
        }
        async void LoadPage(){
            if(busy||IsDisposed)return;
            busy=true;prev.Enabled=next.Enabled=number.Enabled=false;total.Text="…";
            try{
                if(pdf==null){pdf=new PdfSource(file);await pdf.Load();if(IsDisposed)return;number.Maximum=pdf.Pages;}
                int page=(int)number.Value;
                var frame=await pdf.Render(page-1);
                if(IsDisposed){frame.Dispose();return;}
                var old=image.Image;image.Image=frame;if(old!=null)old.Dispose();
                shown=page;total.Text="/ "+pdf.Pages;
                area.AutoScrollPosition=Point.Empty;Fit();
            }catch(Exception){
                if(!IsDisposed){
                    if(shown>0)number.Value=shown;
                    total.Text=Locale.T("Vista previa no disponible.");
                }
            }finally{
                busy=false;
                if(IsDisposed){if(pdf!=null)pdf.Dispose();}
                else{number.Enabled=shown>0;prev.Enabled=shown>1;next.Enabled=shown>0&&shown<number.Maximum;}
            }
        }
        protected override void Dispose(bool disposing){
            if(disposing){
                if(!busy&&pdf!=null){pdf.Dispose();pdf=null;}
                if(image.Image!=null){image.Image.Dispose();image.Image=null;}
            }
            base.Dispose(disposing);
        }
    }
    internal static class ResearchPlayer {
        static string Stamp(TimeSpan t){return ((long)t.TotalHours).ToString("00")+":"+t.Minutes.ToString("00")+":"+t.Seconds.ToString("00");}
        internal static Control Create(string path,out Func<string> locator){
            var player=new System.Windows.Controls.MediaElement{
                LoadedBehavior=System.Windows.Controls.MediaState.Manual,UnloadedBehavior=System.Windows.Controls.MediaState.Close,
                Stretch=System.Windows.Media.Stretch.Uniform,Volume=0.7};
            var host=new System.Windows.Forms.Integration.ElementHost{Dock=DockStyle.Fill,Child=player,BackColor=Color.Black};
            var panel=new Panel();var controls=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true};
            var clock=new Label{AutoSize=true,Margin=new Padding(6,10,6,6),Text="…"};
            var bar=new TrackBar{Maximum=10000,TickStyle=TickStyle.None,Dock=DockStyle.Bottom,Enabled=false,AccessibleName=Locale.T("Posición")};
            var volume=new TrackBar{Width=100,Maximum=100,Value=70,TickStyle=TickStyle.None,AccessibleName=Locale.T("Volumen de audio")};
            var timer=new Timer{Interval=300};
            bool playing=false;double seconds=0;
            Button toggle=null;
            Action<bool> state=on=>{playing=on;toggle.Text=Locale.T(on?"Pausa":"Reproducir");};
            toggle=Surface.Button("Reproducir",()=>{if(playing)player.Pause();else player.Play();state(!playing);},true);
            var stop=Surface.Button("Detener",()=>{player.Stop();state(false);});
            toggle.Enabled=stop.Enabled=false;
            player.MediaOpened+=(s,e)=>{
                seconds=player.NaturalDuration.HasTimeSpan?player.NaturalDuration.TimeSpan.TotalSeconds:0;
                bar.Enabled=seconds>0;toggle.Enabled=stop.Enabled=true;timer.Start();
            };
            player.MediaEnded+=(s,e)=>{state(false);player.Stop();};
            player.MediaFailed+=(s,e)=>{timer.Stop();toggle.Enabled=stop.Enabled=bar.Enabled=false;clock.Text=Locale.T("Vista previa no disponible.");};
            timer.Tick+=(s,e)=>{
                var t=player.Position;
                if(seconds>0&&!bar.Capture)bar.Value=(int)Math.Max(0,Math.Min(10000,10000*t.TotalSeconds/seconds));
                clock.Text=Stamp(t)+" / "+Stamp(TimeSpan.FromSeconds(seconds));
            };
            bar.Scroll+=(s,e)=>player.Position=TimeSpan.FromSeconds(seconds*bar.Value/10000);
            volume.ValueChanged+=(s,e)=>player.Volume=volume.Value/100.0;
            controls.Controls.AddRange(new Control[]{toggle,stop,clock,new Label{Text=Locale.T("Volumen de audio"),AutoSize=true,Margin=new Padding(6,10,1,6)},volume});
            panel.Controls.Add(host);panel.Controls.Add(bar);panel.Controls.Add(controls);
            panel.Disposed+=(s,e)=>{timer.Dispose();player.Close();};
            locator=()=>Stamp(player.Position);
            player.Source=new Uri(path,UriKind.Absolute);player.Pause();
            return panel;
        }
    }
}
}

namespace WorldDesktop {
internal partial class Studio {
    // Exercised on Windows only. Use locally generated fixtures, never a user's files.
    internal static void VerifyResearch(string report){
        string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"wd-research-"+Model.Id())).FullName;
        try{
            string path=Path.Combine(dir,"Investigación 日本語.pdf");
            using(var output=File.Create(path)){
                var doc=new BookPdf(output,148,210,"Atlas");
                var first=new BookPdf.Sheet();var last=new BookPdf.Sheet();
                last.Content.Append("0 0 0 rg 0 0 420 596 re f\n");
                doc.AddPage(first,"Inicio");doc.AddPage(last,"Fin");doc.Finish();
            }
            Action<Func<bool>> wait=ready=>{
                var clock=System.Diagnostics.Stopwatch.StartNew();
                while(!ready()){
                    Application.DoEvents();System.Threading.Thread.Sleep(12);
                    if(clock.ElapsedMilliseconds>20000)throw new TimeoutException("Visor de investigación");
                }
            };
            using(var form=WorkspaceDialog("PDF")){
                var panel=new ResearchPdf(path){Dock=DockStyle.Fill};
                form.Controls.Add(panel);form.Show();
                var number=Descendants(panel).OfType<NumericUpDown>().Single();
                var image=Descendants(panel).OfType<PictureBox>().Single();
                wait(()=>image.Image!=null);
                if(number.Maximum!=2)throw new InvalidDataException("PDF pages");
                var before=image.Image;number.Value=2;
                wait(()=>image.Image!=before);
                var frame=(Bitmap)image.Image;
                if(frame.GetPixel(frame.Width/2,frame.Height/2).GetBrightness()>0.1)throw new InvalidDataException("PDF content");
                form.Close();
            }
            File.WriteAllText(report,"OK PDF · 2\r\n");
            var wav=Path.Combine(dir,"Audio.wav");
            using(var binary=new BinaryWriter(File.Create(wav))){
                binary.Write(Encoding.ASCII.GetBytes("RIFF"));binary.Write(16036);binary.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                binary.Write(16);binary.Write((short)1);binary.Write((short)1);binary.Write(8000);binary.Write(16000);
                binary.Write((short)2);binary.Write((short)16);binary.Write(Encoding.ASCII.GetBytes("data"));binary.Write(16000);binary.Write(new byte[16000]);
            }
            using(var form=WorkspaceDialog("WAV")){
                Func<string> stamp;var control=ResearchPlayer.Create(wav,out stamp);
                control.Dock=DockStyle.Fill;form.Controls.Add(control);form.Show();
                var play=Descendants(control).OfType<Button>().First(b=>b.Text==Locale.T("Reproducir"));
                wait(()=>play.Enabled);play.PerformClick();
                wait(()=>Descendants(control).OfType<TrackBar>().Any(b=>b.Maximum==10000&&b.Value>0));
                form.Close();
            }
            File.AppendAllText(report,"OK WAV\r\n");
        }finally{Directory.Delete(dir,true);}
    }
}
}

namespace WorldDesktop {
internal partial class Studio {
    void EditGlossary(IWin32Window owner){
        RootStudio.Snapshot();
        var rows=Model.Rows(book,"entries").OrderBy(Model.Name).ToList();
        if(rows.Count==0){MessageBox.Show(owner,Locale.T("Crea una ficha en Universo para definir un término."));return;}
        var pick=Input.Pick(owner,Locale.T("Glosario"),rows.Select(r=>new Item(r,
            (S(r,"publicDefinition")==""?"":"✓  ")+Model.Name(r)+"  ·  "+S(r,"cat"))));
        if(pick==null)return;
        var def=Input.Ask(owner,Locale.T("Glosario")+" · "+Model.Name(pick.Data),Locale.T("Definición pública"),S(pick.Data,"publicDefinition"),true);
        if(def==null||def.Trim()==S(pick.Data,"publicDefinition"))return;
        if(def.Trim()=="")pick.Data.Remove("publicDefinition");else pick.Data["publicDefinition"]=def.Trim();
        Changed();
    }

    void DesignEdition(IWin32Window owner){
        RootStudio.Snapshot();
        var books=saga==null?new List<D>{book}:saga.Books.ToList();
        var docs=books.SelectMany(b=>PublicationPlan.Eligible(b)).ToArray();
        var labels=saga==null?null:saga.ChapterLabels();
        Func<D,string> caption=n=>labels==null?Model.Name(n):labels[n];
        var basis=new D(book);
        if(book.ContainsKey("editionDesign")&&book["editionDesign"] is D)PublicationPlan.Apply(basis,(D)book["editionDesign"]);
        D edition=null;int output=0;
        using(var form=new AtlasWindow(Locale.T("Diseñador editorial"),Locale.T("Continuar"))){
            var main=form.Section("Edición");
            var name=AtlasUi.TextField(Model.Name(book),false);var author=AtlasUi.TextField(S(book,"author"),false);
            AtlasUi.Field(main,"Título",name);AtlasUi.Field(main,"Autor",author);
            var formats=new[]{"Word (.docx)","PDF (.pdf)","EPUB (.epub)","Kindle (.epub)","Final Draft (.fdx)"};
            var format=AtlasUi.Choice(formats,formats[0],false);AtlasUi.Field(main,"Formato",format);
            AtlasUi.Add(main,new Label{AutoSize=true,Text=Locale.T("Word y PDF usan la página definida. EPUB y Kindle adaptan el texto. Final Draft usa formato de guion.")});
            var scope=form.Section("Capítulos");
            AtlasUi.Add(scope,new Label{AutoSize=true,Text=Locale.T("Se respeta el perfil de publicación de cada obra.")});
            var options=new LinkChoices(scope,docs,PublicationPlan.Eligible(book).Select(n=>(object)Draft.Id(n)).ToList(),"capítulos",()=>{},caption);
            var buttons=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Top};
            buttons.Controls.Add(Surface.Button("Marcar todos",()=>{options.SetAll(true);if(saga!=null&&name.Text==Model.Name(book))name.Text=saga.Title;}));
            buttons.Controls.Add(Surface.Button("Desmarcar todos",()=>options.SetAll(false)));
            AtlasUi.Add(scope,buttons);
            var design=form.Section("Composición");
            var presets=AtlasUi.Choice(BookInterior.Choices.Select(i=>i.Name),S(basis,"interior")==""?"":BookInterior.Choices.Where(i=>i.Key==S(basis,"interior")).Select(i=>i.Name).FirstOrDefault()??"");
            AtlasUi.Field(design,"Plantilla",presets);
            var size=new NumericUpDown{Minimum=10,Maximum=48,Value=BookPage.HeadingSize(basis,18),BackColor=Surface.Field,ForeColor=Surface.Ink,Dock=DockStyle.Top};
            var center=new CheckBox{AutoSize=true,Text=Locale.T("Centrar títulos"),Checked=S(basis,"headingCentered")!="0"};
            var summary=new Label{AutoSize=true};
            Action describe=()=>{var p=new BookPage(basis);summary.Text=String.Format("{0} × {1} mm   ·   ↑ {2}   → {3}   ↓ {4}   ← {5} mm",p.Width,p.Height,p.Top,p.Right,p.Bottom,p.Left);};
            AtlasUi.Add(design,Surface.Button("Aplicar plantilla",()=>{
                basis["name"]=name.Text;var preset=BookInterior.Choices[presets.SelectedIndex];preset.Apply(basis);
                size.Value=preset.Heading;center.Checked=preset.Centered;describe();
            }));
            AtlasUi.Add(design,summary);describe();
            AtlasUi.Add(design,Surface.Button("Configurar página…",()=>{EditPageSetup(form,basis);describe();}));
            AtlasUi.Field(design,"Tamaño de títulos (pt)",size);AtlasUi.Add(design,center);
            var headings=form.Section("Títulos y numeración");
            AtlasUi.Add(headings,new Label{AutoSize=true,Text=Locale.T("{title} título · {book} obra · {n} número · {volume} volumen")});
            var inputs=new Dictionary<string,TextBox>();
            Action<string,string,string> field=(key,label,fallback)=>{
                var input=AtlasUi.TextField(S(basis,key)==""?fallback:S(basis,key),false);
                inputs[key]=input;AtlasUi.Field(headings,label,input);
            };
            field("volumePattern","Volumen","{volume} · {book}");field("chapterPattern","Capítulo","{title}");field("scenePattern","Escena","{title}");
            var divider=new CheckBox{AutoSize=true,Text=Locale.T("Separar volúmenes con su título"),Checked=S(basis,"dividerPages")=="1"};
            var reset=new CheckBox{AutoSize=true,Text=Locale.T("Reiniciar la numeración en cada obra"),Checked=S(basis,"resetNumbers")=="1"};
            AtlasUi.Add(headings,divider);AtlasUi.Add(headings,reset);
            var sceneHead=AtlasUi.Choice(new[]{"Título y salto","Separador","Sin título"},S(basis,"sceneHead"));
            AtlasUi.Field(headings,"Escenas en Word",sceneHead);
            var sep=AtlasUi.TextField(S(basis,"separator")==""?"⁂":S(basis,"separator"),false);
            AtlasUi.Field(headings,"Separador",sep);sep.Enabled=sceneHead.SelectedIndex==1;
            sceneHead.SelectedIndexChanged+=(s,e)=>sep.Enabled=sceneHead.SelectedIndex==1;
            var glossary=form.Section("Glosario");
            AtlasUi.Add(glossary,new Label{AutoSize=true,Text=Locale.T("Solo se publican las definiciones marcadas. Edítalas desde Glosario en el menú Archivo.")});
            var terms=new LinkChoices(glossary,PublicationPlan.Terms(book),new L(),"fichas",()=>{},e=>Model.Name(e)+" — "+S(e,"publicDefinition"));
            var check=form.Section("Vista previa");
            var preview=AtlasUi.TextField("",true);preview.Height=300;preview.ReadOnly=true;preview.AccessibleName=Locale.T("Vista previa");
            var save=new CheckBox{AutoSize=true,Text=Locale.T("Recordar el diseño en esta obra"),Checked=book.ContainsKey("editionDesign")};
            AtlasUi.Add(main,save);
            HashSet<string> ids=null;
            Func<bool> prepare=()=>{
                try{
                    form.Feedback.Text="";
                    basis["name"]=name.Text.Trim();basis["author"]=author.Text.Trim();
                    basis["headingPoints"]=(int)size.Value;basis["headingCentered"]=center.Checked?"1":"0";
                    basis["dividerPages"]=divider.Checked?"1":"0";basis["resetNumbers"]=reset.Checked?"1":"0";
                    foreach(var pair in inputs){
                        PublicationPlan.Heading(pair.Value.Text,"A","B",1,1);basis[pair.Key]=pair.Value.Text;
                    }
                    basis["sceneHead"]=sceneHead.SelectedItem.ToString();basis["separator"]=sep.Text.Trim()==""?"⁂":sep.Text.Trim();
                    ids=new HashSet<string>(options.Result(new L()).Cast<string>());
                    edition=PublicationPlan.Build(basis,books,ids,new HashSet<string>(terms.Result(new L()).Cast<string>()));
                    return true;
                }catch(InvalidDataException ex){form.Feedback.Text=ex.Message;return false;}
            };
            AtlasUi.Add(check,Surface.Button("Actualizar vista previa",()=>{
                preview.Clear();if(!prepare())return;
                preview.Text=Model.Name(edition)+"\r\n"+S(edition,"author")+"\r\n\r\n"+String.Join("\r\n",Draft.Nodes(edition).Select((n,i)=>(i+1)+"   "+Model.Name(n)+
                    (S(n,"html")!=""&&!ids.Contains(Draft.Id(n))?"\r\n"+Draft.Text(n):"")));
            },true));AtlasUi.Add(check,preview);
            form.Commit=()=>{
                if(!prepare())return false;
                var all=AllChapters().ToList();
                var issues=Draft.CheckOrder(all,ids).Concat(Draft.World(all,Model.Rows(book,"entries"),ids).Issues).Where(x=>ids.Contains(Draft.Id(x.Scene))).ToList();
                if(issues.Count>0&&MessageBox.Show(form,String.Join("\n",issues.Take(6).Select(i=>i.Describe(ChapterLabel)))+
                    "\n\n"+Locale.T("¿Compilar pese a los avisos de continuidad?"),Locale.T("Dependencias")+" · "+issues.Count,
                    MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return false;
                output=format.SelectedIndex;return true;
            };
            form.SelectPage(0);if(form.ShowDialog(owner)!=DialogResult.OK)return;
            if(save.Checked){book["editionDesign"]=PublicationPlan.Settings(basis);Changed();}
            else if(book.Remove("editionDesign"))Changed();
        }
        var selection=Draft.Nodes(edition).ToArray();
        switch(output){
            case 0:ExportWordSelection(selection,edition);break;
            case 1:ExportPdf(selection,edition);break;
            case 2:case 3:ExportEpub(selection,output==3,edition);break;
            case 4:ExportScreenplay(selection,edition);break;
        }
    }
}
}
