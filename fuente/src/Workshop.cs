using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using System.IO;
using D=System.Collections.Generic.Dictionary<string,object>;
using L=System.Collections.Generic.List<object>;

namespace WorldDesktop {
internal partial class Studio {
    void Workshop(bool board){
        foreach(var w in Editors)w.Sync();
        using(var room=new WritingRoom(this)){
            room.Start(board);room.ShowDialog(this);
            foreach(var w in Editors){
                if(w==this&&room.Current!=null&&A(book,"chapters").Contains(room.Current))w.SetChapter(room.Current);
                if(w.chapter==null&&A(w.book,"chapters").Count>0)w.SetChapter(Draft.Nodes(w.book)[0]);
                if(room.Modified.Contains(w.chapter))w.LoadText();
                w.RefreshView();
            }
            if(room.ReturnToManuscript&&room.Current!=null){
                var target=saga==null?this:GoVolume(saga.Owner(room.Current),false);
                target.SetChapter(room.Current);target.Switch("Manuscrito");target.text.Focus();
            }
        }
    }

    // One writer per document. A second view on the same scene is a live mirror.
    internal sealed partial class WritingRoom : Form {
        readonly Studio host;
        readonly D volume;
        readonly TreeView tree=new TreeView();
        readonly StudioSplit navSplit=new StudioSplit(),deskSplit=new StudioSplit();
        readonly Panel manuscript=new Panel(),side=new Panel();
        readonly Label statusLine=new Label();
        readonly Timer idle=new Timer{Interval=420};
        readonly Dictionary<RichTextBox,D> bindings=new Dictionary<RichTextBox,D>();
        readonly HashSet<RichTextBox> pending=new HashSet<RichTextBox>();
        readonly Dictionary<D,TreeNode> branches=new Dictionary<D,TreeNode>();
        readonly Stack<D> undo=new Stack<D>(),redo=new Stack<D>();
        readonly HashSet<D> archived=new HashSet<D>();
        internal readonly HashSet<D> Modified=new HashSet<D>();
        internal D Current;
        internal bool ReturnToManuscript;
        RichTextBox active,secondary;
        List<D> session=new List<D>();
        int page;

        bool rebuilding;
        string sideMode="";
        D pinned;
        readonly ToolStrip headBar=new ToolStrip();
        readonly ToolStripButton previous=new ToolStripButton(),next=new ToolStripButton();
        List<D> Nodes{get{return Draft.Nodes(volume);}}
        List<D> All{get{return host.AllChapters().ToList();}}
        static string T(string s){return Locale.T(s);}
        static string V(D d,string key){return Model.S(d,key);}
        static string NameOf(D d){return Model.Name(d);}
        static string Id(D d){return Draft.Id(d);}
        internal WritingRoom(Studio owner){
            host=owner;volume=host.book;Current=host.chapter??Nodes.FirstOrDefault();
            StudioPalette.Inherit(this);Font=new Font("Segoe UI",10);KeyPreview=true;
            Text="WORL-D    /    "+T("Taller narrativo")+"    ·    "+Model.Name(volume);
            StartPosition=FormStartPosition.CenterParent;
            var bounds=Screen.FromControl(host).WorkingArea;
            Size=new Size(Math.Min(1480,bounds.Width),Math.Min(940,bounds.Height));
            MinimumSize=new Size(Math.Min(730,bounds.Width),Math.Min(490,bounds.Height));
            BackColor=Surface.Mist;ForeColor=Surface.Ink;
            headBar.Dock=DockStyle.Top;headBar.GripStyle=ToolStripGripStyle.Hidden;headBar.Renderer=new StudioRenderer(true);
            headBar.BackColor=Surface.Dark;headBar.Padding=new Padding(8,5,8,5);headBar.CanOverflow=true;
            headBar.Items.Add(new ToolStripLabel("WORL-D"){Font=new Font("Segoe UI",12,FontStyle.Bold),ForeColor=Surface.ChromeInk,Margin=new Padding(8,0,15,0)});
            AddButton("+ Escena",()=>AddNode(true));AddButton("Estructura",()=>EditNode());
            AddButton("Secuencias",()=>Board(0));AddButton("En paralelo",Parallel);
            AddButton("Conexiones",Connections);AddButton("Contexto",Context);AddButton("Guardar",Store);
            ClockInit();BindDrag();KeyPress+=PassageKey;
            KeyDown+=(sender,e)=>{if(PassageCommand(e.KeyData))e.SuppressKeyPress=true;};
            var menu=new MenuStrip{Dock=DockStyle.Top,Renderer=new StudioRenderer(false),BackColor=Surface.Canvas,ForeColor=Surface.Ink,Padding=new Padding(6,4,6,4),CanOverflow=true};
            Action<string,Action> option=null;
            Action<string> group=label=>{
                var root=new ToolStripMenuItem(T(label)){Padding=new Padding(7,4,7,4)};
                menu.Items.Add(root);
                option=(title,run)=>{var item=new ToolStripMenuItem(T(title));item.Click+=(s,e)=>Run(run);root.DropDownItems.Add(item);};
            };
            group("Organizar");option("Nuevo documento raíz…",()=>AddNode(false));option("Nuevo documento hijo…",()=>AddNode(true));
            option("Mover a…",MoveTo);option("Subir",()=>Step(-1));option("Bajar",()=>Step(1));option("Deshacer movimiento",()=>Travel(undo,redo));option("Rehacer movimiento",()=>Travel(redo,undo));
            option("Dividir en el cursor",SplitText);option("Fusionar con la siguiente",MergeText);option("Duplicar como alternativa",Duplicate);
            option("Incluir o excluir rama",ToggleInclude);option("Ir al manuscrito",()=>{ReturnToManuscript=true;Close();});
            group("Lectura");option("Leer rama",()=>Read(Draft.Branch(Nodes,Local())));option("Leer selección",ReadChecked);
            option("Leer volumen",()=>Read(Nodes));option("Leer arco de una ficha…",ReadArc);
            option("Leer saga",()=>Read(All));option("Quitar marcas",()=>{foreach(var t in branches.Values)t.Checked=false;});
            group("Pasaje");option("Marcar extremo · F8",MarkPassage);option("Seleccionar toda la lectura",SelectReading);
            option("Editar pasaje…",EditSelection);option("Copiar pasaje",CopyPassage);option("Color del texto…",TintPassage);option("Borrar pasaje",DeletePassage);
            option("Deshacer edición del pasaje",UndoPassage);option("Cancelar selección",ResetPassage);
            group("Paneles");option("Nueva pestaña…",ChooseTab);option("Duplicar pestaña",()=>NewTab(null));
            option("Cerrar pestaña",()=>CloseTab(tabIndex));option("Abrir en otra ventana",()=>Float(Require(),null));
            option("Segundo documento…",Parallel);option("Otra vista de esta escena",()=>Pin(Require()));
            option("Dividir horizontalmente",()=>Orient(Orientation.Horizontal));option("Dividir verticalmente",()=>Orient(Orientation.Vertical));
            option("Acoplar a la izquierda",()=>DockPanel(DockStyle.Left));option("Acoplar a la derecha",()=>DockPanel(DockStyle.Right));
            option("Acoplar arriba",()=>DockPanel(DockStyle.Top));option("Acoplar abajo",()=>DockPanel(DockStyle.Bottom));
            option("Mostrar u ocultar árbol",()=>navSplit.Panel1Collapsed=!navSplit.Panel1Collapsed);
            option("Guardar espacio…",StoreLayout);option("Espacios guardados",LoadLayout);option("Cerrar panel lateral",CloseSide);option("Modo foco",FocusRoom);
            group("Corcho");option("Conexiones",Connections);option("Orden del manuscrito",()=>Board(0));option("Punto de vista",()=>Board(1));
            option("Estado de escritura",()=>Board(2));option("Líneas argumentales",()=>Board(3));option("Tiempo narrativo",()=>Board(4));
            group("Universo");option("Vincular ficha…",LinkEntry);option("Registrar cambio…",SetFact);
            option("Cronología alternativa",ChooseLine);option("Trayecto",()=>EditMovement(null,"trip"));
            option("Entrada de recursos",()=>EditMovement(null,"gain"));option("Consumo",()=>EditMovement(null,"use"));
            option("Transferencia",()=>EditMovement(null,"give"));option("Movimientos de la escena",MovementLog);
            option("Evolución y conocimiento",Context);option("Historial de hechos…",FactLog);option("Escenas de preparación",RequireEarlier);option("Comprobar dependencias",CheckOrder);
            group("Revisión");option("Guardar versión…",SnapshotNode);option("Guardar versión del libro…",SnapshotVolume);
            option("Versiones del volumen",VolumeHistory);option("Comparar y recuperar…",ReviewNode);option("Indicadores de estilo",InspectStyle);
            option("Lectura en voz alta",ReadAloud);
            group("Trabajo");option("Plan de escritura",Planner);option("Progreso y reparto",Dashboard);
            option("Calendario de escritura",Calendar);option("Pausar o reanudar",ToggleTimer);
            option("Terminar sesión",StopTimer);option("Exportar actividad…",ExportActivity);option("Objetivos…",Goals);option("Añadir referencia…",AddResource);option("Centro de investigación",Resources);
            option("Diseñador editorial…",()=>{Flush();host.DesignEdition(this);});option("Glosario…",()=>{Flush();host.EditGlossary(this);});
            option("Perfil de publicación…",Publication);option("Compilar libro…",Compile);option("Importar desde Scrivener…",ImportProject);
            tree.Dock=DockStyle.Fill;tree.BorderStyle=BorderStyle.None;tree.BackColor=Surface.Canvas;tree.ForeColor=Surface.Ink;
            tree.HideSelection=false;tree.ShowNodeToolTips=true;tree.CheckBoxes=true;tree.ShowLines=false;tree.ItemHeight=Math.Max(30,Font.Height+12);
            tree.DrawMode=TreeViewDrawMode.OwnerDrawText;
            tree.DrawNode+=(sender,e)=>{
                if(e.Node==null)return;
                bool selected=e.Node.IsSelected;
                int left=Math.Max(0,e.Bounds.Left-1);
                var r=new Rectangle(left,e.Bounds.Y,Math.Max(1,tree.ClientSize.Width-left),tree.ItemHeight);
                using(var brush=new SolidBrush(selected?Surface.Active:Surface.Canvas))e.Graphics.FillRectangle(brush,r);
                TextRenderer.DrawText(e.Graphics,e.Node.Text,tree.Font,r,selected?Color.White:(e.Node.ForeColor.IsEmpty?Surface.Ink:e.Node.ForeColor),
                    TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
            };
            tree.AllowDrop=true;tree.AccessibleName=T("Documentos del volumen");
            tree.AfterSelect+=(s,e)=>{if(!rebuilding&&e.Node!=null)Run(()=>Read(new List<D>{(D)e.Node.Tag}));};
            tree.ItemDrag+=(s,e)=>tree.DoDragDrop(e.Item,DragDropEffects.Move);
            tree.DragOver+=(s,e)=>{var target=tree.GetNodeAt(tree.PointToClient(new Point(e.X,e.Y)));
                e.Effect=target!=null&&e.Data.GetDataPresent(typeof(TreeNode))?DragDropEffects.Move:DragDropEffects.None;};
            tree.DragDrop+=(s,e)=>Run(()=>{
                var a=e.Data.GetData(typeof(TreeNode)) as TreeNode;var b=tree.GetNodeAt(tree.PointToClient(new Point(e.X,e.Y)));
                if(a!=null&&b!=null&&a!=b)MoveBranch((D)a.Tag,(D)b.Tag,(e.KeyState&4)!=0?0:-1);
            });
            var strip=new ToolStrip{Dock=DockStyle.Bottom,GripStyle=ToolStripGripStyle.Hidden,BackColor=Surface.Canvas,Renderer=new StudioRenderer(false),Padding=new Padding(5)};
            previous.Text="‹";next.Text="›";previous.AccessibleName=T("Página anterior");next.AccessibleName=T("Página siguiente");
            previous.Click+=(s,e)=>Run(()=>Page(-1));next.Click+=(s,e)=>Run(()=>Page(1));
            var selection=new ToolStripButton(T("Leer selección"));selection.Click+=(s,e)=>Run(ReadChecked);
            strip.Items.AddRange(new ToolStripItem[]{previous,selection,next});
            Prepare(navSplit,Math.Min(282,Width/4));Prepare(deskSplit,Math.Max(260,(Width-300)*55/100));
            navSplit.Panel1.Controls.Add(tree);navSplit.Panel1.Controls.Add(strip);
            navSplit.Panel1.Controls.Add(Banner(T("ESTRUCTURA"),true));
            navSplit.Panel2.Controls.Add(deskSplit);SetupTabs();
            manuscript.Dock=side.Dock=DockStyle.Fill;manuscript.ClientSizeChanged+=(s,e)=>QueueLayout();manuscript.MouseWheel+=(s,e)=>Turn(e.Delta);manuscript.BackColor=Surface.Mist;
            deskSplit.Panel1.Controls.Add(manuscript);deskSplit.Panel2.Controls.Add(side);deskSplit.Panel2Collapsed=true;SetupDock();
            statusLine.Dock=DockStyle.Bottom;statusLine.BackColor=Surface.Dark;statusLine.ForeColor=Surface.ChromeInk;
            statusLine.Padding=new Padding(14,6,14,6);statusLine.AutoEllipsis=true;statusLine.UseMnemonic=false;Surface.FitCaption(statusLine);
            Controls.Add(navSplit);Controls.Add(statusLine);Controls.Add(menu);Controls.Add(headBar);
            idle.Tick+=(s,e)=>Run(Flush);
            FormClosing+=(s,e)=>{try{StopTimer();Flush();SaveWorkspace();closingRoom=true;}catch(Exception ex){e.Cancel=true;Warn(ex);}};
            FormClosed+=(s,e)=>idle.Dispose();
        }
        void AddButton(string title,Action a){
            var b=new ToolStripButton(T(title)){Padding=new Padding(9,6,9,6),ForeColor=Surface.ChromeInk};
            b.Click+=(s,e)=>Run(a);headBar.Items.Add(b);
        }
        readonly ToolStrip tabBar=new ToolStrip{Dock=DockStyle.Top,GripStyle=ToolStripGripStyle.Hidden,
            CanOverflow=true,Renderer=new StudioRenderer(false),BackColor=Surface.Mist,Padding=new Padding(5,3,5,3)};
        readonly List<D> tabs=new List<D>();
        int tabIndex;
        readonly Dictionary<Form,RichTextBox> windows=new Dictionary<Form,RichTextBox>();
        bool closingRoom;
        static int Value(D row,string key,int fallback=0){
            int n;return Int32.TryParse(V(row,key),out n)?n:fallback;
        }
        Point tabStart;
        int grabbedTab=-1,draggedTab=-1;
        void MoveTab(int source,int target){
            if(source==target||source<0||source>=tabs.Count||target<0||target>=tabs.Count)return;
            RememberTab();
            var activeTab=tabs[tabIndex];var item=tabs[source];
            tabs.RemoveAt(source);tabs.Insert(target,item);tabIndex=tabs.IndexOf(activeTab);DrawTabs();
        }
        void SetupTabs(){
            tabBar.AllowDrop=true;
            tabBar.DragOver+=(s,e)=>{
                e.Effect=draggedTab>=0?DragDropEffects.Move:DragDropEffects.None;
            };
            tabBar.DragDrop+=(s,e)=>{
                var dest=tabBar.GetItemAt(tabBar.PointToClient(new Point(e.X,e.Y)));
                if(draggedTab<0||dest==null||!(dest.Tag is int))return;
                int from=draggedTab,to=(int)dest.Tag;
                BeginInvoke((Action)(()=>Run(()=>MoveTab(from,to))));
            };
            tabs.Add(new D());tabBar.AccessibleName=T("Pestañas de lectura");
            Activated+=(s,e)=>{if(active!=null&&!active.IsDisposed&&active.ReadOnly&&passage.Count==0&&bindings.ContainsKey(active))Run(()=>Claim(active,bindings[active]));};
            navSplit.Panel2.Controls.Add(tabBar);
            tree.NodeMouseClick+=(s,e)=>{if(e.Button==MouseButtons.Middle)Run(()=>NewTab((D)e.Node.Tag));};
        }
        void DrawTabs(){
            tabBar.SuspendLayout();
            try{
                while(tabBar.Items.Count>0)tabBar.Items[0].Dispose();
                Action<string,string,Action> action=(text,hint,fn)=>{
                    var button=new ToolStripButton(text){ToolTipText=hint,AccessibleName=hint,Padding=new Padding(7,4,7,4),
                        ForeColor=Surface.Ink,Overflow=ToolStripItemOverflow.Never};
                    button.Click+=(s,e)=>Run(fn);tabBar.Items.Add(button);
                };
                action("+",T("Nueva pestaña…")+"   Ctrl+T",ChooseTab);
                action("↗",T("Abrir en otra ventana")+"   Ctrl+Shift+N",()=>Float(Require(),null));
                if(tabs.Count>1)action("×",T("Cerrar pestaña")+"   Ctrl+W",()=>CloseTab(tabIndex));
                tabBar.Items.Add(new ToolStripSeparator());
                for(int i=0;i<tabs.Count;i++){
                    int slot=i;bool chosen=i==tabIndex;
                    var title=chosen?TabTitle():V(tabs[i],"name");
                    string label=(i+1)+"   "+title;
                    string hint=label;
                    if(label.Length>128)label=label.Substring(0,128)+"…";
                    var button=new ToolStripButton(label.Replace("&","&&")){ToolTipText=hint,AccessibleName=hint,Checked=chosen,
                        Overflow=chosen?ToolStripItemOverflow.Never:ToolStripItemOverflow.AsNeeded,
                        ForeColor=chosen?Surface.Navy:Surface.Ink,Padding=new Padding(9,4,9,4)};
                    if(button.GetPreferredSize(Size.Empty).Width>225){
                        var size=button.GetPreferredSize(Size.Empty);
                        button.AutoSize=false;button.Size=new Size(225,size.Height);
                        while(label.Length>4&&TextRenderer.MeasureText(label+"…",button.Font).Width>198)
                            label=label.Substring(0,label.Length-1);
                        button.Text=label.TrimEnd().Replace("&","&&")+"…";
                    }
                    button.Click+=(s,e)=>Run(()=>GoTab(slot));
                    button.MouseDown+=(s,e)=>{if(e.Button==MouseButtons.Left){grabbedTab=slot;tabStart=Cursor.Position;}};
                    button.MouseMove+=(s,e)=>{
                        if(grabbedTab!=slot||e.Button!=MouseButtons.Left||tabs.Count<2)return;
                        if(Math.Abs(Cursor.Position.X-tabStart.X)<SystemInformation.DragSize.Width)return;
                        grabbedTab=-1;draggedTab=slot;
                        try{tabBar.DoDragDrop("WORL-D.Tab",DragDropEffects.Move);}finally{draggedTab=-1;}
                    };
                    button.Tag=slot;
                    button.MouseUp+=(s,e)=>{if(e.Button==MouseButtons.Middle)Run(()=>CloseTab(slot));};
                    tabBar.Items.Add(button);
                }
            }finally{tabBar.ResumeLayout(true);}
        }
        string TabTitle(){
            if(session.Count==0)return T("Manuscrito");
            return NameOf(session[0])+(session.Count>1?"   +"+(session.Count-1):"");
        }
        void RememberTab(){Flush();tabs[tabIndex]=CaptureLayout(TabTitle());}
        void ChooseTab(){
            var doc=PickDoc(T("Nueva pestaña…"),All);
            if(doc!=null)NewTab(doc);
        }
        internal void NewTab(D doc){
            RememberTab();
            var state=doc==null?CaptureLayout(TabTitle()):Model.Obj("documents",new L{Id(doc)},"active",Id(doc),"width",navSplit.SplitterDistance,"name",NameOf(doc));
            tabs.Add(state);tabIndex=tabs.Count-1;ApplyLayout(state);
        }
        internal void GoTab(int index){
            if(index==tabIndex||index<0||index>=tabs.Count)return;
            RememberTab();tabIndex=index;ApplyLayout(tabs[index]);
        }
        internal void CloseTab(int index){
            if(tabs.Count<=1||index<0||index>=tabs.Count)return;
            RememberTab();bool current=index==tabIndex;
            tabs.RemoveAt(index);if(tabIndex>index||tabIndex==tabs.Count)tabIndex--;
            if(current)ApplyLayout(tabs[tabIndex]);else DrawTabs();
        }
        static void RememberCaret(D state,string key,RichTextBox editor){
            if(editor==null||editor.IsDisposed)return;
            state[key]=editor.SelectionStart;state[key+"Length"]=editor.SelectionLength;
        }
        static void RestoreCaret(D state,string key,RichTextBox editor){
            if(editor==null||editor.IsDisposed)return;
            int pos=Math.Max(0,Math.Min(editor.TextLength,Value(state,key)));
            editor.Select(pos,Math.Max(0,Math.Min(editor.TextLength-pos,Value(state,key+"Length"))));
            if(pos!=0)editor.ScrollToCaret();
        }
        static D Placement(Form form){
            var r=form.WindowState==FormWindowState.Normal?form.Bounds:form.RestoreBounds;
            return Model.Obj("x",r.X,"y",r.Y,"w",r.Width,"h",r.Height,"max",form.WindowState==FormWindowState.Maximized?"1":"0");
        }
        internal static Rectangle FitWindow(Rectangle request,Rectangle area){
            int w=Math.Min(area.Width,Math.Max(380,request.Width)),h=Math.Min(area.Height,Math.Max(280,request.Height));
            return new Rectangle(Math.Max(area.Left,Math.Min(area.Right-w,request.X)),Math.Max(area.Top,Math.Min(area.Bottom-h,request.Y)),w,h);
        }
        void Position(Form form,D state){
            var r=new Rectangle(Math.Max(-100000,Math.Min(100000,Value(state,"x",Left+50))),
                Math.Max(-100000,Math.Min(100000,Value(state,"y",Top+70))),Math.Min(32000,Value(state,"w",650)),Math.Min(32000,Value(state,"h",730)));
            var area=Screen.FromRectangle(r).WorkingArea;
            form.StartPosition=FormStartPosition.Manual;form.Bounds=FitWindow(r,area);
            if(V(state,"max")=="1")form.WindowState=FormWindowState.Maximized;
        }
        void Claim(RichTextBox editor,D doc){
            if(Restricted(doc))return;
            Flush();
            foreach(var pair in bindings.Where(p=>p.Value==doc))pair.Key.ReadOnly=pair.Key!=editor;
        }
        void RefreshWindows(){
            foreach(var pair in windows.ToArray()){
                var editor=pair.Value;var doc=bindings[editor];
                pair.Key.Text=host.ChapterLabel(doc)+"   ·   WORL-D";
                if(!Modified.Contains(doc))continue;
                int at=editor.SelectionStart;bool locked=editor.ReadOnly;
                editor.ReadOnly=true;RichDocument.LoadChapter(editor,doc);editor.ClearUndo();
                editor.Select(Math.Min(at,editor.TextLength),0);editor.ReadOnly=locked||Restricted(doc);
            }
        }
        internal RichTextBox Float(D doc,D state){
            Flush();
            var open=windows.Keys.FirstOrDefault(w=>bindings[windows[w]]==doc);
            if(open!=null){if(open.WindowState==FormWindowState.Minimized)open.WindowState=FormWindowState.Normal;open.Activate();return windows[open];}
            var f=new Form{Text=host.ChapterLabel(doc)+"   ·   WORL-D",BackColor=Surface.Mist,Font=Font,KeyPreview=true,
                MinimumSize=new Size(380,280),ShowInTaskbar=false};
            StudioPalette.Inherit(f);Position(f,state);
            var paper=new Panel{BackColor=Color.White,Dock=DockStyle.Fill,Padding=new Padding(28,24,28,24)};
            var editor=Editor(doc,bindings.Values.Contains(doc));paper.Controls.Add(editor);windows.Add(f,editor);
            var tools=new ToolStrip{Dock=DockStyle.Top,GripStyle=ToolStripGripStyle.Hidden,CanOverflow=true,Renderer=new StudioRenderer(false),BackColor=Surface.Tint,Padding=new Padding(5)};
            Action<string,Action> add=(title,fn)=>{
                var button=new ToolStripButton(T(title)){Padding=new Padding(8,5,8,5),ForeColor=Surface.Ink};
                button.Click+=(s,e)=>Run(fn);tools.Items.Add(button);
            };
            add("Guardar",Store);
            add("Acoplar en paralelo",()=>DockWindow(f,doc,panelEdge));
            add("Mover a una pestaña",()=>{f.Close();if(f.IsDisposed){Activate();NewTab(doc);}});
            if(Restricted(doc))tools.Items.Add(new ToolStripLabel(T("Referencia")));
            var handle=Banner("⠿   "+T("Arrastra a un borde del editor"),true);
            handle.Name="DockHandle";BindDock(handle,edge=>DockWindow(f,doc,edge));
            var choices=new ToolStripDropDownButton(T("Posición"));
            foreach(var edge in new[]{DockStyle.Left,DockStyle.Right,DockStyle.Top,DockStyle.Bottom}){
                var target=edge;choices.DropDownItems.Add(DockCaption(target),null,(s,e)=>Run(()=>DockWindow(f,doc,target)));
            }
            tools.Items.Add(choices);
            f.Controls.Add(paper);f.Controls.Add(handle);f.Controls.Add(tools);
            f.KeyDown+=(s,e)=>{
                if(e.KeyCode==Keys.Escape&&dockGrip!=null){EndDockDrag();e.SuppressKeyPress=true;return;}
                if(e.KeyData==(Keys.Control|Keys.S)){e.SuppressKeyPress=true;Run(Store);}
                if(e.KeyData==(Keys.Control|Keys.W)){e.SuppressKeyPress=true;f.Close();}
            };
            f.Activated+=(s,e)=>Run(()=>{ResetPassage();Claim(editor,doc);});
            f.FormClosing+=(s,e)=>{if(!closingRoom)try{Flush();}catch(Exception ex){e.Cancel=true;Warn(ex);}};
            f.FormClosed+=(s,e)=>{
                windows.Remove(f);bindings.Remove(editor);pending.Remove(editor);
                if(!closingRoom&&!Restricted(doc)){
                    var main=bindings.FirstOrDefault(p=>p.Value==doc);
                    if(main.Key!=null&&passage.Count==0)Claim(main.Key,doc);
                }
            };
            f.Show(this);editor.Focus();RestoreCaret(state,"caret",editor);return editor;
        }
        D Workspace(string name,bool local){
            RememberTab();
            var floating=new L();
            foreach(var pair in windows){
                var item=local?Placement(pair.Key):new D();item["doc"]=Id(bindings[pair.Value]);
                RememberCaret(item,"caret",pair.Value);floating.Add(item);
            }
            var snapshot=Model.Obj("name",name,"tabs",tabs.Cast<object>().ToList(),"selected",tabIndex,"floating",floating);
            if(local)snapshot["window"]=Placement(this);
            return Model.DecodeObject(Model.Encode(snapshot));
        }
        void RestoreWorkspace(D state,bool local){
            Flush();
            if(!state.ContainsKey("tabs")){ApplyLayout(state);return;}
            var docs=All.ToDictionary(Id);
            var valid=Model.Rows(state,"tabs").Where(t=>Model.A(t,"documents").OfType<string>().Any(docs.ContainsKey)).ToList();
            if(valid.Count==0)return;
            foreach(var f in windows.Keys.ToArray())f.Close();
            if(local&&state.ContainsKey("window"))Position(this,(D)state["window"]);
            var chosen=Model.Rows(state,"tabs").ElementAtOrDefault(Math.Max(0,Value(state,"selected")));
            tabs.Clear();tabs.AddRange(valid);tabIndex=Math.Max(0,tabs.IndexOf(chosen));
            ApplyLayout(tabs[tabIndex]);
            foreach(var item in Model.Rows(state,"floating")){
                D doc;if(!docs.TryGetValue(V(item,"doc"),out doc))continue;
                if(windows.Count<12)Float(doc,item);
                else tabs.Add(Model.Obj("name",NameOf(doc),"documents",new L{Id(doc)},"active",Id(doc),"caret",Value(item,"caret")));
            }
            DrawTabs();
            if(active!=null&&!active.IsDisposed){
                Activate();active.Focus();
            }
        }
        void VerifyEdges(){
            var original=secondary;
            original.Focus();original.Select(1,2);
            foreach(var edge in new[]{DockStyle.Bottom,DockStyle.Left,DockStyle.Right,DockStyle.Top}){
                DockPanel(edge,420);Application.DoEvents();
                var placement=DockBounds(edge);
                if(placement.IsEmpty||!deskSplit.Bounds.Contains(placement))
                    throw new InvalidDataException("Invalid docking preview");
                if(side.Parent!=(Leading(edge)?deskSplit.Panel1:deskSplit.Panel2)||manuscript.Parent==side.Parent||
                    secondary!=original||secondary.SelectionStart!=1||secondary.SelectionLength!=2||
                    deskSplit.Orientation!=(HorizontalEdge(edge)?Orientation.Horizontal:Orientation.Vertical)||
                    Math.Abs(deskSplit.SplitterDistance-SplitAt(edge,420))>1)
                    throw new InvalidDataException("Dock panel and caret "+edge);
            }
            if(HitEdge(new Point(deskSplit.Width/2,deskSplit.Height/2))!=DockStyle.None||HitEdge(new Point(-1,15))!=DockStyle.None)
                throw new InvalidDataException("Unexpected docking target");
            var snapshot=CaptureLayout("Panel");
            CloseSide();Application.DoEvents();
            if(!deskSplit.Panel1Collapsed||deskSplit.Panel2Collapsed||!manuscript.Visible)throw new InvalidDataException("Collapsed leading panel");
            ApplyLayout(snapshot);Application.DoEvents();
            if(panelEdge!=DockStyle.Top||splitRatio!=420||secondary==null||secondary.SelectionStart!=1)
                throw new InvalidDataException("Dock restore");
            var doc=pinned;
            DetachPanel();Application.DoEvents();
            var detached=windows.Single();
            if(sideMode!=""||detached.Value.SelectionStart!=1||detached.Value.SelectionLength!=2)
                throw new InvalidDataException("Detached selection");
            DockWindow(detached.Key,doc,DockStyle.Top);Application.DoEvents();
            if(secondary.SelectionStart!=1||secondary.SelectionLength!=2||pinned!=doc)
                throw new InvalidDataException("Redocked selection");
            DockPanel(DockStyle.Top,420);
        }
        internal void VerifySpaces(D first,D other){
            CloseSide();Read(new List<D>{first});Pin(other);Application.DoEvents();
            var primary=mounted[0].Editor;
            primary.Focus();primary.Select(1,2);
            NewTab(other);Application.DoEvents();
            if(tabs.Count!=2||session.Single()!=other||sideMode!="")throw new InvalidDataException("Independent tabs");
            MoveTab(1,0);
            if(tabIndex!=0||session.Single()!=other)throw new InvalidDataException("Reordered active tab");
            MoveTab(0,1);
            mounted[0].Editor.AppendText(" +tab");
            GoTab(0);Application.DoEvents();
            if(session.Single()!=first||pinned!=other||!secondary.Text.EndsWith(" +tab")||mounted[0].Editor.SelectionStart!=1
                ||mounted[0].Editor.SelectionLength!=2)throw new InvalidDataException("Tab state and caret");
            NewTab(null);Application.DoEvents();
            if(pinned!=other||mounted[0].Editor.SelectionStart!=1)throw new InvalidDataException("Duplicated workspace");
            CloseTab(tabIndex);GoTab(0);
            var external=Float(first,null);Application.DoEvents();
            if(external.ReadOnly||!mounted[0].Editor.ReadOnly)throw new InvalidDataException("Multiple writers");
            external.AppendText(" +window");Flush();
            if(!mounted[0].Editor.Text.EndsWith(" +window"))throw new InvalidDataException("Detached synchronization");
            Activate();mounted[0].Editor.Focus();Application.DoEvents();
            if(mounted[0].Editor.ReadOnly||!external.ReadOnly)throw new InvalidDataException("Return writer");
            mounted[0].Editor.AppendText(" +origin");Flush();
            if(!external.Text.EndsWith(" +origin"))throw new InvalidDataException("Reverse synchronization");
            var saved=Workspace("Prueba",true);
            var placement=Model.Rows(saved,"floating").Single();placement["x"]=-80000;placement["y"]=40000;
            CloseTab(1);RestoreWorkspace(saved,true);Application.DoEvents();
            if(tabs.Count!=2||windows.Count!=1||!Screen.AllScreens.Any(s=>s.WorkingArea.IntersectsWith(windows.Keys.Single().Bounds)))
                throw new InvalidDataException("Window outside workspace");
            var bounds=FitWindow(new Rectangle(2000,3000,4000,3000),new Rectangle(-1920,-120,1920,1080));
            if(bounds!=new Rectangle(-1920,-120,1920,1080))throw new InvalidDataException("Negative monitor");
            var frame=windows.Keys.Single();
            var dock=frame.Controls.OfType<ToolStrip>().Single().Items[1];
            dock.PerformClick();Application.DoEvents();
            if(windows.Count!=0||pinned!=first||secondary==null)throw new InvalidDataException("Dock window");
            VerifyEdges();
            var otherWindow=Float(other,null);Application.DoEvents();
            otherWindow.FindForm().Controls.OfType<ToolStrip>().Single().Items[2].PerformClick();
            if(windows.Count!=0||tabs.Count!=3||session.Single()!=other)throw new InvalidDataException("Dock to tab");
            CloseTab(tabIndex);GoTab(0);Float(other,null);Application.DoEvents();
        }
        internal void VerifyResumed(){
            if(tabs.Count!=2||tabIndex!=0||windows.Count!=1||secondary==null||pinned!=session.Single()||panelEdge!=DockStyle.Top||splitRatio!=420)
                throw new InvalidDataException("Resume layout");
        }
        internal string WorkspacePath(){
            var path=host.RootStudio.path;if(String.IsNullOrEmpty(path))return null;
            using(var sha=System.Security.Cryptography.SHA256.Create()){
                var key=BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(path+"|"+Id(volume)))).Replace("-","");
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WORL-D","Taller",key+".json");
            }
        }
        void SaveWorkspace(){
            try{
                var file=WorkspacePath();if(file==null||!Visible)return;
                var json=Model.Encode(Workspace("",true));Directory.CreateDirectory(Path.GetDirectoryName(file));
                Model.Atomic(file,tmp=>File.WriteAllText(tmp,json),false);
            }catch(Exception ex){System.Diagnostics.Trace.WriteLine(ex.Message);}
        }
        void ResumeWorkspace(){
            try{
                var file=WorkspacePath();
                if(file!=null&&File.Exists(file)&&new FileInfo(file).Length<=8388608)
                    RestoreWorkspace(Model.DecodeObject(File.ReadAllText(file)),true);
            }catch(Exception ex){System.Diagnostics.Trace.WriteLine(ex.Message);}
        }
        void Prepare(SplitContainer s,int at){
            s.Width=Width;s.Dock=DockStyle.Fill;s.SplitterWidth=6;s.BackColor=Surface.Line;
            s.SplitterDistance=at;s.Panel1MinSize=130;s.Panel2MinSize=170;
        }
        internal void Start(bool board){
            RefreshTreeView();
            Read(Current==null?new List<D>():new List<D>{Current});
            if(V(volume,"roomOrientation")=="rows")panelEdge=DockStyle.Bottom;
            if(board)Board(0);else Shown+=(s,e)=>ResumeWorkspace();
        }
        void Warn(Exception e){MessageBox.Show(this,e.Message,T("Taller narrativo"),MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        void Run(Action a){try{a();}catch(Exception ex){Warn(ex);}}
        D Require(){if(Current==null)throw new InvalidOperationException(T("Selecciona un documento."));return Current;}
        D Local(){var n=Require();if(!Model.A(volume,"chapters").Contains(n))throw new InvalidOperationException(T("Abre el volumen de origen para cambiar su estructura."));return n;}
        void Store(){TickClock(true);Flush();if(host.Save(host.RootStudio.path==null))statusLine.Text=T("Guardado")+"   ·   "+DateTime.Now.ToShortTimeString();}
        bool PassageCommand(Keys keys){
            if(dockGrip!=null&&keys==Keys.Escape){EndDockDrag();return true;}
            if(dragIndex>=0&&keys==Keys.Escape){CancelDrag();return true;}
            if(manuscript.ContainsFocus){
                if(passage.Count>0){
                    if(keys==(Keys.Control|Keys.V)||keys==(Keys.Shift|Keys.Insert)){Run(()=>ReplacePassage(Clipboard.GetText()));return true;}
                    if(keys==Keys.Enter){Run(()=>ReplacePassage("\n"));return true;}
                    if(keys==Keys.Delete||keys==Keys.Back){Run(DeletePassage);return true;}
                }
                if(keys==(Keys.Control|Keys.Z)&&undoPassage!=null&&active!=null&&!active.IsDisposed&&!active.CanUndo
                    &&bindings.ContainsKey(active)&&undoPassage.Any(c=>c.Node==bindings[active])){Run(UndoPassage);return true;}
            }
            if(keys==Keys.F2&&manuscript.ContainsFocus){Run(EditSelection);return true;}
            if(keys==Keys.F8){Run(MarkPassage);return true;}
            if(keys==(Keys.Control|Keys.Shift|Keys.A)){Run(SelectReading);return true;}
            if(keys==Keys.Escape&&(anchorIndex>=0||passage.Count>0)){ResetPassage();Status();return true;}
            if(passage.Count>0&&(manuscript.ContainsFocus||ActiveControl==null)&&keys==(Keys.Control|Keys.C)){Run(CopyPassage);return true;}
            return false;
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keys){
            if(keys==(Keys.Control|Keys.Shift|Keys.PageUp)||keys==(Keys.Control|Keys.Shift|Keys.PageDown)){
                Run(()=>MoveTab(tabIndex,tabIndex+((keys&Keys.KeyCode)==Keys.PageUp?-1:1)));return true;
            }
            if(keys==(Keys.Control|Keys.T)){Run(ChooseTab);return true;}
            if(keys==(Keys.Control|Keys.W)){Run(()=>CloseTab(tabIndex));return true;}
            if(keys==(Keys.Control|Keys.Shift|Keys.N)){Run(()=>Float(Require(),null));return true;}
            if(keys==(Keys.Control|Keys.Tab)||keys==(Keys.Control|Keys.Shift|Keys.Tab)){
                Run(()=>GoTab((tabIndex+tabs.Count+((keys&Keys.Shift)!=0?-1:1))%tabs.Count));return true;
            }
            if(keys==(Keys.Control|Keys.S)){Run(Store);return true;}
            if(PassageCommand(keys))return true;
            if(keys==Keys.F11){Run(FocusRoom);return true;}
            if(keys==(Keys.Alt|Keys.Right)){Run(()=>Page(1));return true;}
            if(keys==(Keys.Alt|Keys.Left)){Run(()=>Page(-1));return true;}
            if(keys==(Keys.Alt|Keys.Up)){Run(()=>Step(-1));return true;}
            if(keys==(Keys.Alt|Keys.Down)){Run(()=>Step(1));return true;}
            if(keys==Keys.Escape){if(sideMode!="")Run(CloseSide);else Close();return true;}
            return base.ProcessCmdKey(ref msg,keys);
        }
        static Label Banner(string label,bool dark=false){
            var title=new Label{Dock=DockStyle.Top,Text=label,BackColor=dark?Surface.Tint:Surface.Canvas,
                ForeColor=Surface.Navy,Padding=new Padding(14,9,10,8),AutoEllipsis=true,UseMnemonic=false,
                Font=new Font("Segoe UI",10,FontStyle.Bold)};
            Surface.FitCaption(title);return title;
        }
        void RefreshTreeView(){
            var marked=new HashSet<D>(branches.Where(p=>p.Value.Checked).Select(p=>p.Key));
            if(branches.Count==0&&volume.ContainsKey("publishIds")){
                var saved=new HashSet<string>(Model.A(volume,"publishIds").OfType<string>());
                marked.UnionWith(Nodes.Where(x=>saved.Contains(Id(x))));
            }
            var folded=new HashSet<D>(branches.Where(p=>!p.Value.IsExpanded&&p.Value.Nodes.Count>0).Select(p=>p.Key));
            rebuilding=true;tree.BeginUpdate();
            try{
                branches.Clear();tree.Nodes.Clear();var seen=new Dictionary<string,TreeNode>();
                foreach(var n in Nodes){
                    TreeNode parent;
                    var items=seen.TryGetValue(Draft.Parent(n),out parent)?parent.Nodes:tree.Nodes;
                    var node=items.Add((Draft.Included(n)?"":"○  ")+NameOf(n));
                    node.Tag=n;node.Checked=marked.Contains(n);seen[Id(n)]=node;branches[n]=node;
                    node.ToolTipText=T(Draft.Kind(n))+"  ·  "+V(n,"state")+"\n"+V(n,"synopsis");
                    if(!Draft.Included(n))node.ForeColor=Surface.Muted;
                }
                tree.ExpandAll();foreach(var n in folded)if(branches.ContainsKey(n))branches[n].Collapse(true);
                if(Current!=null&&branches.ContainsKey(Current))tree.SelectedNode=branches[Current];
            }finally{tree.EndUpdate();rebuilding=false;}
        }
        void ActivateNode(D n){
            Current=n;rebuilding=true;
            try{tree.SelectedNode=branches.ContainsKey(n)?branches[n]:null;}
            finally{rebuilding=false;}
            if(sideMode=="context")Context();
            if(sideMode=="board"&&grid!=null){grid.Selected=n;grid.Invalidate();}
        }
        static void DisposeChildren(Control c){while(c.Controls.Count>0)c.Controls[0].Dispose();}
        SequenceGrid grid;
        void ClearEditors(Control container){
            Flush();
            foreach(var b in bindings.Keys.Where(container.Contains).ToList())bindings.Remove(b);
            DisposeChildren(container);
            foreach(var pair in bindings)if(passage.Count==0&&pair.Key.ReadOnly&&!Restricted(pair.Value)&&bindings.Values.Count(x=>x==pair.Value)==1)pair.Key.ReadOnly=false;
        }
        static bool Restricted(D n){
            var r=V(n,"nativeRtf");
            return r.Contains(@"\trowd")||r.Contains(@"\pict")||r.Contains(@"\object")||
                new[]{Footnotes.Key,"comments","proposals",WordFloating.Key}.Any(k=>n.ContainsKey(k)&&Model.A(n,k).Count>0);
        }
        RichTextBox Editor(D n,bool mirror){
            var b=new FlowText{Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,Font=new Font("Georgia",13),
                HideSelection=false,DetectUrls=false,MaxLength=Int32.MaxValue,BackColor=Color.White,ForeColor=Color.FromArgb(37,44,55),
                AccessibleName=NameOf(n),ReadOnly=mirror||Restricted(n)||bindings.Any(p=>p.Value==n&&!p.Key.ReadOnly)};
            RichDocument.LoadChapter(b,n);b.ClearUndo();bindings[b]=n;
            b.GotFocus+=(s,e)=>{if(b.ReadOnly&&passage.Count==0&&!Restricted(n))Run(()=>Claim(b,n));};
            b.Enter+=(s,e)=>Run(()=>{
                if(windows.ContainsValue(b)){ResetPassage();Claim(b,n);return;}
                if(b.ReadOnly&&passage.Count==0)Claim(b,n);
                active=b;ActivateNode(n);Status();
            });
            b.TextChanged+=(s,e)=>{
                if(b.ReadOnly)return;
                if(anchorIndex>=0||passage.Count>0)ResetPassage();
                pending.Add(b);idle.Stop();idle.Start();
            };
            return b;
        }
        internal void Flush(){
            idle.Stop();
            foreach(var b in pending.ToArray()){
                var n=bindings[b];var old=Draft.Text(n);var now=b.Text;string rtf=b.Rtf;
                if(archived.Add(n))Draft.Version(n,T("Antes de editar en el taller"));
                AlignRoles(n,old,now);n["nativeRtf"]=rtf;n["html"]=Model.Html(now);
                Draft.Track(host.saga==null?volume:host.saga.Owner(n),Draft.Count(now)-Draft.Count(old),DateTime.Now);
                Modified.Add(n);pending.Remove(b);host.Changed();
                if(sideMode=="board"&&grid!=null)grid.RefreshDocument(n);
                foreach(var pair in bindings.Where(k=>k.Value==n&&k.Key!=b&&k.Key.ReadOnly)){
                    var mirror=pair.Key;int pos=mirror.SelectionStart;mirror.Rtf=rtf;
                    mirror.Select(Math.Min(pos,mirror.TextLength),0);
                }
            }
            Status();
        }
        void Status(){
            if(passage.Count>0){statusLine.Text=passageStatus;return;}
            if(anchorIndex>=0&&anchorIndex<session.Count){
                statusLine.Text=T("Inicio marcado. Sitúa el cursor al final y pulsa F8.")+"   ·   "+NameOf(session[anchorIndex]);return;
            }
            if(Current==null){statusLine.Text=T("Crea el primer documento para empezar.");return;}
            statusLine.Text=String.Format("{0}    /    {1}    ·    {2} {3}    ·    {4}–{5} / {6}    ·    {7}",
                T(Draft.Kind(Current)),host.ChapterLabel(Current),Draft.Count(Draft.Text(Current)),T("palabras"),session.Count==0?0:page+1,
                Math.Min(session.Count,lastVisible+1),session.Count,host.dirty?T("Cambios pendientes"):T("Guardado"));
        }
        void ReadChecked(){Read(Nodes.Where(x=>branches[x].Checked).ToList());}
        void ReadArc(){var value=PickEntry();if(value!=null)Read(Draft.Arc(All,value));}
        internal void Read(List<D> nodes){
            if(nodes.Count==0&&Nodes.Count>0){statusLine.Text=T("La selección está vacía.");return;}
            Flush();session=nodes;page=0;Display();
        }
        // A single scrollbar maps to the whole selection. RichEdit handles exist
        // only for visible sections and the adjacent documents. Offscreen rows
        // retain their measured height. Commit their edits before recycling.
        sealed class FlowText : RichTextBox {
            internal Func<int,bool> Route;
            internal Func<Point,bool> LeaveEditor;
            protected override void WndProc(ref Message m){
                const int mouseMove=0x200;
                if(m.Msg==mouseMove&&LeaveEditor!=null&&(m.WParam.ToInt64()&1)!=0){
                    long packed=m.LParam.ToInt64();
                    var at=new Point(unchecked((short)packed),unchecked((short)(packed>>16)));
                    if((at.Y<0||at.Y>=ClientSize.Height)&&LeaveEditor(at))return;
                }
                base.WndProc(ref m);
            }
            internal void EndLocalSelection(){
                // End RichEdit's own auto-scroll before the viewport takes capture.
                var up=Message.Create(Handle,0x202,IntPtr.Zero,IntPtr.Zero);
                base.WndProc(ref up);
            }
            protected override void OnMouseWheel(MouseEventArgs e){
                if(Route!=null&&Route(e.Delta)){var h=e as HandledMouseEventArgs;if(h!=null)h.Handled=true;return;}
                base.OnMouseWheel(e);
            }
        }
        sealed class Mounted {
            internal Panel Card;
            internal FlowText Editor;
        }
        readonly Dictionary<int,Mounted> mounted=new Dictionary<int,Mounted>();
        int[] heights,offsets;
        bool rendering,queued;
        int lastVisible;
        VScrollBar scroll;
        int Total{get{return offsets[session.Count];}}
        void Recalculate(){
            for(int i=0;i<heights.Length;i++)offsets[i+1]=offsets[i]+heights[i];
        }
        void QueueLayout(){
            if(queued||IsDisposed||!IsHandleCreated||scroll==null||scroll.IsDisposed)return;
            queued=true;BeginInvoke((Action)(()=>{queued=false;if(!IsDisposed&&scroll!=null&&!scroll.IsDisposed)Run(()=>RenderAt(scroll.Value));}));
        }
        // Offsets always refer to the current reading order, not to mounted controls.
        int anchorIndex=-1,anchorOffset;
        sealed class Fragment {
            internal D Node;
            internal string Text;
            internal int From,Length;
        }
        readonly Dictionary<int,Fragment> passage=new Dictionary<int,Fragment>();
        string passageStatus="";
        sealed class PassageChange {
            internal D Node,Before,After;
        }
        List<PassageChange> undoPassage;
        void ResetPassage(){
            anchorIndex=-1;highUnit='\0';passageStatus="";
            if(passage.Count==0){Status();return;}
            passage.Clear();
            foreach(var pair in mounted){
                var b=pair.Value.Editor;
                if(b.IsDisposed)continue;
                b.Select(b.SelectionStart,0);
                b.ReadOnly=Restricted(bindings[b])||bindings.Any(p=>p.Key!=b&&p.Value==bindings[b]&&!p.Key.ReadOnly);
            }
            Status();
        }
        void PaintFragment(int i){
            Fragment f;Mounted slot;
            if(!passage.TryGetValue(i,out f)||!mounted.TryGetValue(i,out slot))return;
            var b=slot.Editor;
            b.ReadOnly=true;
            if((HasMedia(f.Node)?ManuscriptTables.Text(b):b.Text)==f.Text)b.Select(f.From,f.Length);
        }
        void MarkPassage(){
            if(passage.Count>0){ResetPassage();return;}
            Flush();
            if(active==null||active.IsDisposed||active==secondary||!bindings.ContainsKey(active))
                throw new InvalidOperationException(T("Selecciona un documento."));
            int i=session.IndexOf(bindings[active]);
            if(i<0)throw new InvalidOperationException(T("Selecciona un documento."));
            if(anchorIndex<0){
                anchorIndex=i;anchorOffset=active.SelectionStart;
                statusLine.Text=T("Inicio marcado. Sitúa el cursor al final y pulsa F8.")+"   ·   "+NameOf(session[i]);
            }else SelectPassage(anchorIndex,anchorOffset,i,active.SelectionStart);
        }
        void SelectReading(){
            if(session.Count>0){Flush();SelectPassage(0,0,session.Count-1,Draft.Text(session.Last()).Length);}
        }
        static void ValidateCut(string text,int pos){
            if(pos<0||pos>text.Length||pos<text.Length&&char.IsLowSurrogate(text[pos]))
                throw new InvalidOperationException(T("Mueve el cursor fuera del carácter compuesto."));
        }
        internal void SelectPassage(int i,int a,int j,int b,bool allowCaret=false){
            Flush();ResetPassage();
            if(i>j||i==j&&a>b){SelectPassage(j,b,i,a);return;}
            var pieces=new List<Fragment>();int words=0;
            for(int k=i;k<=j;k++){
                var node=session[k];string text=Draft.Text(node);
                int start=k==i?a:0,end=k==j?b:text.Length;
                ValidateCut(text,start);ValidateCut(text,end);
                pieces.Add(new Fragment{Node=node,Text=text,From=start,Length=end-start});
                words+=Draft.Count(text.Substring(start,end-start));
            }
            if(!allowCaret&&pieces.All(x=>x.Length==0))throw new InvalidOperationException(T("La selección está vacía."));
            for(int k=i;k<=j;k++){passage[k]=pieces[k-i];PaintFragment(k);}
            passageStatus=T("Pasaje")+"   ·   "+(i+1)+"–"+(j+1)+"    /    "+words+" "+T("palabras")+"    ·    Ctrl+C    ·    Esc";
            Status();
        }
        IEnumerable<Fragment> CheckedFragments(){
            Flush();
            if(passage.Count==0)throw new InvalidOperationException(T("La selección está vacía."));
            foreach(var item in passage.OrderBy(p=>p.Key)){
                var f=item.Value;
                if(item.Key>=session.Count||session[item.Key]!=f.Node||Draft.Text(f.Node)!=f.Text)
                    throw new InvalidOperationException(T("El texto ha cambiado. Vuelve a seleccionar el pasaje."));
                yield return f;
            }
        }
        internal string PassageText(){
            return String.Join("\n\n",CheckedFragments().Select(f=>ManuscriptTables.Plain(f.Text.Substring(f.From,f.Length))));
        }
        void CopyPassage(){
            var plain=PassageText();var data=new DataObject();
            data.SetText(plain.Replace("\n","\r\n"),TextDataFormat.UnicodeText);
            // Supply rich text only when RichEdit reproduces every character.
            if(passage.Count<=200&&plain.Length<2000000&&!passage.Values.Any(f=>Restricted(f.Node))){
                using(var result=new RichTextBox{DetectUrls=false,MaxLength=Int32.MaxValue})
                using(var part=new RichTextBox{DetectUrls=false,MaxLength=Int32.MaxValue}){
                    int count=0;
                    foreach(var f in CheckedFragments()){
                        if(count++>0)result.AppendText("\n\n");
                        if(f.Length==0)continue;
                        RichDocument.LoadChapter(part,f.Node);if(part.Text!=f.Text)break;
                        part.Select(f.From,f.Length);result.Select(result.TextLength,0);result.SelectedRtf=part.SelectedRtf;
                    }
                    if(result.Text==plain)data.SetText(result.Rtf,TextDataFormat.Rtf);
                }
            }
            Clipboard.SetDataObject(data,true);
        }
        void TintPassage(){
            using(var dialog=new ColorDialog{FullOpen=true,Color=Surface.Navy})
                if(dialog.ShowDialog(this)==DialogResult.OK)EditPassage(dialog.Color);
        }
        void DeletePassage(){
            if(passage.Count>0&&MessageBox.Show(this,T("Se borrará el texto seleccionado. Se conservarán los documentos.")+"\n"+passageStatus,
                T("Borrar pasaje"),MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes)EditPassage(null);
        }
        static readonly string[] PassageKeys={"html","nativeRtf","roles",Footnotes.Key,"comments","proposals",WordFloating.Key};
        static readonly char[] Reserved={'\0','\uFFF9','\uFFFA','\uFFFB','\u0007',ManuscriptImage.Marker};
        static bool HasMedia(D n){
            var r=V(n,"nativeRtf");
            return r.Contains(@"\trowd")||r.Contains(@"\pict")||r.Contains(@"\object")||
                n.ContainsKey(WordFloating.Key)&&Model.A(n,WordFloating.Key).Count>0;
        }
        static InvalidOperationException ProtectedChange(){
            return new InvalidOperationException(T("El cambio afecta a una referencia o a un objeto protegido. Revisa la selección."));
        }
        // Only text outside the cited interval may move its anchor. Never
        // guess a new target for an ambiguous note or an unresolved proposal.
        static void MoveAnchors(D state,string source,string result,int start,int length,int inserted){
            foreach(var key in new[]{Footnotes.Key,"comments","proposals",WordFloating.Key}){
                if(!state.ContainsKey(key))continue;
                foreach(var row in Model.Rows(state,key)){
                    bool proposal=key=="proposals";
                    if(proposal&&V(row,"state")!="Pendiente"&&V(row,"state")!="")continue;
                    string quoted=V(row,proposal?"before":"quote");
                    if(key=="comments"&&quoted.Length==0)continue;
                    if(!row.ContainsKey("left")||!row.ContainsKey("right"))throw ProtectedChange();
                    var anchor=new D(row);anchor["quote"]=quoted;
                    int pos=Footnotes.Locate(source,anchor);
                    if(pos<0)throw ProtectedChange();
                    if(pos>=start+length)pos+=inserted-length;
                    else if(pos+quoted.Length>start||quoted.Length==0&&pos>=start)throw ProtectedChange();
                    Footnotes.Anchor(anchor,result,pos,quoted.Length);
                    if(V(anchor,"quote")!=quoted||Footnotes.Locate(result,anchor)!=pos)throw ProtectedChange();
                    row["left"]=anchor["left"];row["right"]=anchor["right"];
                }
            }
        }
        internal static void CheckSpan(string text,int start,int length,string insert){
            if(insert.IndexOfAny(Reserved)>=0||text.IndexOfAny(Reserved,start,length)>=0)throw ProtectedChange();
            foreach(var row in ManuscriptTables.Rows(text)){
                if(start>=row.End||start+length<row.Start)continue;
                if(start<row.Start||start>=row.End)throw ProtectedChange();
                for(int c=0;c<row.Stops.Length;c++)
                    if(start>=row.CellStart(c)&&start+length<=row.Stops[c])return;
                throw ProtectedChange();
            }
        }
        static string MediaSignature(RichTextBox box,D state,string text){
            var sb=new System.Text.StringBuilder();
            var rows=ManuscriptTables.Rows(text);
            if(V(state,"nativeRtf").Contains(@"\trowd")&&rows.Count==0)throw ProtectedChange();
            foreach(var row in rows)sb.Append("R").Append(String.Join(",",ManuscriptTables.Widths(box,row)));
            int[] positions=ImagePositions.Read(box);
            if(!positions.SequenceEqual(Enumerable.Range(0,text.Length).Where(i=>text[i]==ManuscriptImage.Marker))
                ||positions.Length==0&&V(state,"nativeRtf").Contains(@"\pict"))throw ProtectedChange();
            foreach(int pos in positions){
                var image=ImagePositions.At(box,pos);
                sb.Append("I").Append(WordFloating.Hash(image)).Append("/").Append(image.WidthTwips).Append("/").Append(image.HeightTwips);
            }
            if(state.ContainsKey(WordFloating.Key)){
                var layouts=WordFloating.Positions(state,box,text,positions);
                if(layouts.Count!=Model.A(state,WordFloating.Key).Count)throw ProtectedChange();
                foreach(var at in positions)sb.Append(layouts.ContainsKey(at)?V(layouts[at],"id"):"-").Append("|");
            }
            return sb.ToString();
        }
        static ManuscriptTables.Row VerifyTableRow(string value,string stage){
            var rows=ManuscriptTables.Rows(value);
            if(rows.Count!=1||rows[0].Stops.Length!=2)
                throw new InvalidDataException(stage+" rows="+rows.Count);
            return rows[0];
        }
        void VerifyTablePassage(D node){
            // Use the same insertion and RTF round trip as the manuscript.
            var book=Model.New("QA");var test=Model.Chapter("QA","");
            Model.A(book,"chapters").Add(test);
            const string before="Antes\n";
            test["html"]=Model.Html(before+"Después");
            ManuscriptReplacement.ApplyTable(book,test,before.Length,0,1,2);
            using(var box=new RichTextBox{DetectUrls=false,MaxLength=Int32.MaxValue}){
                RichDocument.LoadChapter(box,test);
                var initial=VerifyTableRow(ManuscriptTables.Text(box),"TABLE_LOAD");
                box.Select(initial.CellStart(0),0);box.SelectedText="Sol";
                string source=ManuscriptTables.Text(box);
                var row=VerifyTableRow(source,"TABLE_INPUT");
                int start=row.CellStart(0);
                if(source.Substring(start,row.Stops[0]-start)!="Sol")throw new InvalidDataException("TABLE_TEXT");
                node["nativeRtf"]=box.Rtf;node["html"]=Model.Html(source);
                Read(new List<D>{node});SelectPassage(0,start,0,start+3);ReplacePassage("Luna");
                VerifyTableRow(Draft.Text(node),"TABLE_REPLACE");
                if(Draft.Text(node)!=source.Remove(start,3).Insert(start,"Luna"))throw new InvalidDataException("TABLE_CHANGED");
                UndoPassage();
                if(Draft.Text(node)!=source)throw new InvalidDataException("TABLE_UNDO");
                int emptyCell=row.CellStart(1);
                SelectPassage(0,emptyCell,0,emptyCell,true);ReplacePassage("Mar");
                if(Draft.Text(node)!=source.Insert(emptyCell,"Mar"))throw new InvalidDataException("TABLE_EMPTY");
                UndoPassage();
                if(Draft.Text(node)!=source)throw new InvalidDataException("TABLE_EMPTY_UNDO");
            }
        }
        void VerifyImagePassage(D node){
            // Never reuse a table's RichEdit buffer for an OLE object.
            var book=Model.New("QA");var test=Model.Chapter("QA","");
            Model.A(book,"chapters").Add(test);
            const string text="Antes  final";const int image=6;
            test["html"]=Model.Html(text);
            using(var bitmap=new Bitmap(24,18))using(var stream=new MemoryStream()){
                using(var g=Graphics.FromImage(bitmap))g.Clear(Color.White);
                bitmap.SetPixel(3,3,Color.Navy);bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);stream.Position=0;
                ManuscriptReplacement.ApplyImage(book,test,image,0,ManuscriptImage.FromRaster(stream));
            }
            using(var box=new RichTextBox{DetectUrls=false,MaxLength=Int32.MaxValue}){
                RichDocument.LoadChapter(box,test);
                string source=ManuscriptTables.Text(box);
                var positions=ImagePositions.Read(box);
                if(positions.Length!=1||positions[0]!=image||source!=text.Insert(image,ManuscriptImage.Marker.ToString()))
                    throw new InvalidDataException("IMAGE_READ count="+positions.Length);
                var layout=Model.Obj("id",Model.Id());
                WordFloating.SetAnchor(layout,ImagePositions.At(box,image),source,image);
                node[WordFloating.Key]=new L{layout};node["nativeRtf"]=box.Rtf;node["html"]=Model.Html(source);
                Read(new List<D>{node});SelectPassage(0,0,0,5);ReplacePassage("Después");
                var anchors=Model.Rows(node,WordFloating.Key).ToList();
                if(anchors.Count!=1||Footnotes.Locate(Draft.Text(node),anchors[0])!=image+2)
                    throw new InvalidDataException("IMAGE_ANCHOR count="+anchors.Count);
                UndoPassage();
                if(Draft.Text(node)!=source)throw new InvalidDataException("IMAGE_UNDO");
            }
        }
        internal void VerifyRichPassages(D node){
            Flush();
            var original=PassageState(node);var failures=new List<Exception>();
            foreach(var kind in new[]{"TABLE","IMAGE"}){
                try{
                    if(kind=="TABLE")VerifyTablePassage(node);else VerifyImagePassage(node);
                }catch(Exception error){failures.Add(new InvalidDataException("RICH_"+kind,error));}
                finally{
                    ResetPassage();undoPassage=null;
                    foreach(var key in PassageKeys)if(original.ContainsKey(key))node[key]=original[key];else node.Remove(key);
                    Read(new List<D>{node});
                }
            }
            if(failures.Count>0)throw new AggregateException("VerifyRichPassages",failures);
        }
        void EditSelection(){EditSelection(null);}
        void EditSelection(string initial){
            if(passage.Count==0){
                if(active==null||active.IsDisposed||active==secondary||!bindings.ContainsKey(active))
                    throw new InvalidOperationException(T("Selecciona el pasaje que quieres revisar."));
                int index=session.IndexOf(bindings[active]);
                if(index<0)throw new InvalidOperationException(T("Selecciona un documento."));
                SelectPassage(index,active.SelectionStart,index,active.SelectionStart+active.SelectionLength,true);
            }
            var plain=PassageText();
            using(var dialog=new Input("Editar pasaje…")){
                dialog.AddInfo(T("Pasaje"),passageStatus);
                dialog.Add("Texto nuevo",initial??(passage.Count==1?plain.Replace("\n","\r\n"):""),true);
                dialog.Shown+=(sender,args)=>{
                    var field=Descendants(dialog).OfType<TextBox>().First();
                    field.Focus();field.Select(field.TextLength,0);
                };
                if(dialog.ShowDialog(this)!=DialogResult.OK){ResetPassage();return;}
                string value=ManuscriptReplacement.Normalize(dialog.Raw("Texto nuevo"));
                if(value==plain){ResetPassage();return;}
                if(value=="")DeletePassage();else ReplacePassage(value);
            }
        }
        static D PassageState(D row){
            var copy=new D();
            foreach(var key in PassageKeys)if(row.ContainsKey(key))copy[key]=row[key];
            return Model.DecodeObject(Model.Encode(copy));
        }
        internal void EditPassage(Color? tint,string replacement=""){
            var pieces=CheckedFragments().Where((f,i)=>f.Length>0||i==0&&replacement.Length>0).ToArray();
            foreach(var f in pieces){
                if(V(f.Node,"nativeRtf").Contains(@"\object"))throw ProtectedChange();
                if(!tint.HasValue)CheckSpan(f.Text,f.From,f.Length,f==pieces[0]?replacement:"");
            }
            if(pieces.Length==0){ResetPassage();return;}
            var changes=new List<PassageChange>();
            using(var box=new RichTextBox{DetectUrls=false,MaxLength=Int32.MaxValue,Font=new Font("Georgia",13)}){
                foreach(var f in pieces){
                    RichDocument.LoadChapter(box,f.Node);
                    string insert=f==pieces[0]?replacement:"";
                    string expected=tint.HasValue?f.Text:f.Text.Remove(f.From,f.Length).Insert(f.From,insert);
                    bool media=HasMedia(f.Node);
                    if((media?ManuscriptTables.Text(box):box.Text)!=f.Text)throw ProtectedChange();
                    string signature=media?MediaSignature(box,f.Node,f.Text):"";
                    var before=PassageState(f.Node);var after=PassageState(f.Node);
                    if(!tint.HasValue){
                        MoveAnchors(after,f.Text,expected,f.From,f.Length,insert.Length);
                        AlignRoles(after,f.Text,expected);
                    }
                    box.Select(f.From,f.Length);
                    if(tint.HasValue)box.SelectionColor=tint.Value;else box.SelectedText=insert;
                    after["nativeRtf"]=box.Rtf;after["html"]=Model.Html(expected);
                    box.Rtf=(string)after["nativeRtf"];
                    if((media?ManuscriptTables.Text(box):box.Text)!=expected||Draft.Text(after)!=expected
                        ||media&&MediaSignature(box,after,expected)!=signature)
                        throw new InvalidDataException(T("La operación alteraría el texto. Se conserva el original."));
                    changes.Add(new PassageChange{Node=f.Node,Before=before,After=after});
                }
            }
            CommitPassage(changes,false);
        }
        internal void UndoPassage(){
            Flush();
            if(undoPassage==null)throw new InvalidOperationException(T("La selección está vacía."));
            var live=new HashSet<D>(All);
            if(undoPassage.Any(c=>!live.Contains(c.Node)||Model.Encode(PassageState(c.Node))!=Model.Encode(c.After)))
                throw new InvalidOperationException(T("Hay cambios posteriores. Usa el historial de cada escena."));
            CommitPassage(undoPassage,true);
        }
        void CommitPassage(List<PassageChange> changes,bool reverse){
            // Prepare all revisions before mutating any manuscript.
            var targets=changes.Select(c=>PassageState(reverse?c.Before:c.After)).ToList();
            var versions=new List<D>();
            foreach(var c in changes){
                var copy=new D(c.Node);copy.Remove("revisions");Draft.Version(copy,T("Antes de editar en el taller"));
                versions.Add(Model.Rows(copy,"revisions").Single());
            }
            ResetPassage();
            for(int i=0;i<changes.Count;i++){
                var c=changes[i];var target=targets[i];
                int delta=Draft.Count(Draft.Text(target))-Draft.Count(Draft.Text(c.Node));
                Model.A(c.Node,"revisions").Add(versions[i]);
                foreach(string key in PassageKeys){
                    if(target.ContainsKey(key))c.Node[key]=target[key];else c.Node.Remove(key);
                }
                Draft.Track(host.saga==null?volume:host.saga.Owner(c.Node),delta,DateTime.Now);
                Modified.Add(c.Node);
            }
            undoPassage=reverse?null:changes;host.Changed();Display();
            if(sideMode=="board"&&grid!=null)foreach(var c in changes)grid.RefreshDocument(c.Node);
        }
        // Capture belongs to the viewport once we leave the original editor.
        // Keep one offscreen origin until the viewport moves again. Its window
        // can still receive queued coordinate queries after mouse capture ends.
        int releasedOrigin=-1,releasePosition;
        readonly Timer dragScroll=new Timer{Interval=40};
        int dragIndex=-1,dragOffset,dragEnd,dragCaret;
        char highUnit;
        void BindDrag(){
            manuscript.MouseMove+=(s,e)=>{if(dragIndex>=0)Run(()=>PreviewDrag(e.Location));};
            manuscript.MouseUp+=(s,e)=>{
                if(dragIndex<0||e.Button!=MouseButtons.Left)return;
                Run(()=>FinishDrag(e.Location));
            };
            manuscript.MouseCaptureChanged+=(s,e)=>{if(!manuscript.Capture&&dragIndex>=0)CancelDrag();};
            dragScroll.Tick+=(s,e)=>{
                if(dragIndex<0)return;
                if((Control.MouseButtons&MouseButtons.Left)==0){CancelDrag();return;}
                var at=manuscript.PointToClient(Cursor.Position);
                int h=manuscript.ClientSize.Height;
                int step=at.Y<24?at.Y-24:at.Y>h-24?at.Y-h+24:0;
                if(step!=0)Run(()=>{RenderAt(scroll.Value+Math.Max(-96,Math.Min(96,step)));PreviewDrag(at);});
            };
            Deactivate+=(s,e)=>CancelDrag();
            FormClosed+=(s,e)=>dragScroll.Dispose();
        }
        void CancelDrag(){
            if(dragIndex<0)return;
            releasedOrigin=dragIndex;releasePosition=scroll.Value;
            dragIndex=-1;dragScroll.Stop();manuscript.Capture=false;
            foreach(var m in mounted.Values)if(!m.Editor.IsDisposed)m.Editor.Select(m.Editor.SelectionStart,0);
            Status();
        }
        static int PointOffset(RichTextBox b,Point at){
            if(at.Y<0)return 0;
            if(at.Y>=b.ClientSize.Height)return b.TextLength;
            int pos=b.GetCharIndexFromPosition(at);
            var end=b.GetPositionFromCharIndex(b.TextLength);
            if(pos>=b.TextLength-1&&(at.Y>end.Y+b.Font.Height||at.Y>=end.Y&&at.X>=end.X))return b.TextLength;
            return pos;
        }
        void DragSource(FlowText b,int i){
            int start=-1;
            b.MouseDown+=(o,e)=>{
                start=-1;
                if(e.Button!=MouseButtons.Left||e.Clicks!=1||ModifierKeys!=Keys.None||anchorIndex>=0)return;
                if(passage.Count>0)ResetPassage();
                start=PointOffset(b,e.Location);
            };
            b.MouseUp+=(o,e)=>start=-1;
            b.LeaveEditor=location=>{
                if(start<0||scroll==null||dragIndex>=0)return false;
                int offset=start;start=-1;
                var at=manuscript.PointToClient(b.PointToScreen(location));
                b.EndLocalSelection();
                Run(()=>{
                    Flush();dragIndex=i;dragOffset=offset;
                    manuscript.Capture=true;dragScroll.Start();PreviewDrag(at);
                });
                return true;
            };
        }
        void PreviewDrag(Point at){
            if(dragIndex<0)return;
            int y=Math.Max(0,Math.Min(manuscript.ClientSize.Height-1,at.Y));
            dragEnd=mounted.Keys.OrderBy(i=>Math.Max(0,Math.Max(mounted[i].Card.Top-y,y-mounted[i].Card.Bottom))).First();
            var target=mounted[dragEnd].Editor;
            dragCaret=PointOffset(target,target.PointToClient(manuscript.PointToScreen(new Point(at.X,y))));
            bool forward=dragIndex<dragEnd||dragIndex==dragEnd&&dragOffset<=dragCaret;
            int first=Math.Min(dragIndex,dragEnd),last=Math.Max(dragIndex,dragEnd);
            foreach(var pair in mounted){
                var b=pair.Value.Editor;int k=pair.Key;
                if(k<first||k>last){if(b.SelectionLength>0)b.Select(b.SelectionStart,0);continue;}
                int from=k==first?(forward?dragOffset:dragCaret):0;
                int to=k==last?(forward?dragCaret:dragOffset):b.TextLength;
                if(b.SelectionStart!=from||b.SelectionLength!=to-from)b.Select(from,to-from);
            }
            statusLine.Text=T("Pasaje")+"   ·   "+(first+1)+"–"+(last+1)+"    ·    Esc";
        }
        void FinishDrag(Point at){
            int start=dragIndex;
            try{PreviewDrag(at);}finally{CancelDrag();}
            var b=mounted[dragEnd].Editor;
            b.Focus();
            if(start==dragEnd){b.Select(Math.Min(dragOffset,dragCaret),Math.Abs(dragOffset-dragCaret));return;}
            if((dragEnd>start&&dragOffset==Draft.Text(session[start]).Length&&dragCaret==0||
                dragEnd<start&&dragOffset==0&&dragCaret==b.TextLength)&&Math.Abs(start-dragEnd)==1)return;
            SelectPassage(start,dragOffset,dragEnd,dragCaret);
        }
        void PassageKey(object sender,KeyPressEventArgs e){
            if(passage.Count==0||!manuscript.ContainsFocus||Char.IsControl(e.KeyChar))return;
            e.Handled=true;
            if(Char.IsHighSurrogate(e.KeyChar)){highUnit=e.KeyChar;return;}
            char previousUnit=highUnit;highUnit='\0';
            if(Char.IsLowSurrogate(e.KeyChar)&&previousUnit==0)return;
            string term=Char.IsLowSurrogate(e.KeyChar)?new string(new[]{previousUnit,e.KeyChar}):e.KeyChar.ToString();
            Run(()=>{if(Restricted(passage[passage.Keys.Min()].Node))EditSelection(term);else ReplacePassage(term);});
        }
        internal void ReplacePassage(string value){
            if(String.IsNullOrEmpty(value))return;
            value=ManuscriptReplacement.Normalize(value);
            if(value.IndexOfAny(Reserved)>=0)
                throw new InvalidDataException(T("El reemplazo de texto no admite imágenes pegadas."));
            new System.Text.UTF8Encoding(false,true).GetByteCount(value);
            int i=passage.Keys.Min(),pos=passage[i].From+value.Length;
            EditPassage(null,value);
            if(scroll!=null)RenderAt(offsets[i]);
            var b=mounted[i].Editor;b.Focus();b.Select(pos,0);b.ScrollToCaret();
            if(scroll!=null){
                int y=manuscript.PointToClient(b.PointToScreen(b.GetPositionFromCharIndex(pos))).Y;
                if(y>manuscript.ClientSize.Height-50)RenderAt(scroll.Value+y-manuscript.ClientSize.Height+60);
            }
        }
        void Turn(int delta){if(scroll!=null&&!scroll.IsDisposed)Run(()=>RenderAt(scroll.Value-Math.Sign(delta)*Math.Max(Font.Height*4,64)));}
        void Mount(int i,int w){
            var n=session[i];
            var b=(FlowText)Editor(n,secondary!=null&&pinned==n&&!secondary.ReadOnly);
            var card=new Panel{Bounds=new Rectangle(0,0,w,heights[i]),Padding=new Padding(14,8,14,10),BackColor=Surface.Mist};
            var paper=new Panel{Dock=DockStyle.Fill,Padding=new Padding(24,16,24,16),BackColor=Color.White};
            var label=Banner((i+1).ToString("00")+"    /    "+host.ChapterLabel(n)+(Restricted(n)?"   ·   "+T("Editar pasaje…")+"  F2":""));
            var body=new Panel{Dock=DockStyle.Fill};body.Controls.Add(paper);body.Controls.Add(label);
            var slot=new Mounted{Card=card,Editor=b};mounted[i]=slot;
            paper.Controls.Add(b);card.Controls.Add(body);
            if(session.Count>1)DragSource(b,i);
            b.MouseDown+=(o,e)=>{
                if(e.Button!=MouseButtons.Left)return;
                if(passage.Count>0){ResetPassage();return;}
                if(anchorIndex>=0&&(ModifierKeys&Keys.Shift)!=0){
                    int end=b.GetCharIndexFromPosition(e.Location);
                    Run(()=>SelectPassage(anchorIndex,anchorOffset,i,end));
                }
            };
            if(session.Count>1){
                b.Route=delta=>{
                    if(heights[i]>=2600){
                        var top=b.GetCharIndexFromPosition(new Point(2,2));
                        var bottom=b.GetCharIndexFromPosition(new Point(Math.Max(2,b.Width-24),Math.Max(2,b.Height-2)));
                        if(delta>0&&top>0||delta<0&&bottom<b.TextLength-1)return false;
                    }
                    Turn(delta);return true;
                };
                b.ContentsResized+=(o,e)=>{
                    Mounted current;
                    if(!mounted.TryGetValue(i,out current)||current!=slot||e.NewRectangle.Height<1)return;
                    int size=Math.Max(174,Math.Min(2600,e.NewRectangle.Height+label.Height+74));
                    if(size!=heights[i]){heights[i]=size;QueueLayout();}
                };
            }else card.Dock=DockStyle.Fill;
            manuscript.Controls.Add(card);PaintFragment(i);
        }
        void RenderAt(int y){
            if(rendering||scroll==null||session.Count<2)return;
            rendering=true;
            try{
                int h=Math.Max(1,manuscript.ClientSize.Height),w=Math.Max(1,manuscript.ClientSize.Width-scroll.Width);
                int oldIndex=Math.Max(0,Math.Min(session.Count-1,page));
                int oldStart=offsets[oldIndex];
                Recalculate();y+=offsets[oldIndex]-oldStart;
                y=Math.Max(0,Math.Min(y,Total-h));
                scroll.Maximum=Math.Max(0,Total-1);scroll.LargeChange=h;scroll.SmallChange=Font.Height*3;scroll.Value=y;
                int first=Array.BinarySearch(offsets,y);if(first<0)first=~first-1;
                int last=first;while(last+1<session.Count&&offsets[last+1]<y+h)last++;
                int start=Math.Max(0,first-1),end=Math.Min(last+1,session.Count-1);
                if(pending.Count>0&&mounted.Any(p=>(p.Key<start||p.Key>end)&&pending.Contains(p.Value.Editor)))Flush();
                if(y!=releasePosition||dragIndex>=0)releasedOrigin=-1;
                foreach(int i in mounted.Keys.Where(k=>k!=dragIndex&&k!=releasedOrigin&&(k<start||k>end)).ToList()){
                    var item=mounted[i];mounted.Remove(i);bindings.Remove(item.Editor);item.Card.Dispose();
                }
                page=first;lastVisible=last;
                if(dragIndex>=0&&(dragIndex<start||dragIndex>end))mounted[dragIndex].Card.Top=-mounted[dragIndex].Card.Height-10;
                for(int i=start;i<=end;i++){
                    if(!mounted.ContainsKey(i))Mount(i,w);
                    var slot=mounted[i];slot.Card.SetBounds(0,offsets[i]-y,w,heights[i]);
                }
                if(secondary!=null&&secondary.ReadOnly&&!Restricted(pinned)&&bindings.Values.Count(n=>n==pinned)==1)secondary.ReadOnly=false;
                previous.Enabled=page>0||y>0;next.Enabled=y+manuscript.Height<Total;
                if(active==null||active.IsDisposed||!active.Focused&&Current!=session[first]&&secondary!=active){
                    active=mounted[first].Editor;ActivateNode(session[first]);Status();
                }
            }finally{rendering=false;}
        }
        internal void Page(int delta){
            Flush();if(scroll==null)return;
            int destination=Math.Max(0,Math.Min(session.Count-1,page+delta));RenderAt(offsets[destination]);
        }
        void Display(){
            CancelDrag();releasedOrigin=-1;Flush();ResetPassage();scroll=null;mounted.Clear();ClearEditors(manuscript);active=null;
            RefreshWindows();DrawTabs();previous.Enabled=next.Enabled=false;lastVisible=page;manuscript.AutoScroll=false;
            if(session.Count==0){manuscript.Controls.Add(Banner(T("Usa «+ Escena» para empezar.")));return;}
            offsets=new int[session.Count+1];heights=new int[session.Count];
            int chars=Math.Max(22,(manuscript.Width-110)/9);
            for(int i=0;i<session.Count;i++){
                string html=V(session[i],"html");
                heights[i]=Math.Max(175,Math.Min(2600,(int)Math.Min(2600L,120L+25L*(html.Length/chars+1))));
            }
            Recalculate();
            if(session.Count>1){
                scroll=new VScrollBar{Dock=DockStyle.Right,AccessibleName=T("Lectura continua")};
                scroll.Scroll+=(s,e)=>Run(()=>RenderAt(e.NewValue));manuscript.Controls.Add(scroll);
                RenderAt(offsets[page]);
            }else Mount(0,manuscript.Width);
            active=mounted[page].Editor;ActivateNode(session[page]);
            if(sideMode=="parallel")Pin(pinned);
            Status();
        }
        DockStyle panelEdge=DockStyle.Right;
        int splitRatio=500;
        Control dockGrip;
        Point dockStart;
        readonly Label dockHint=new Label{Visible=false,AutoSize=false,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleCenter,
            BackColor=Surface.Tint,ForeColor=Surface.Navy,Padding=new Padding(8),UseMnemonic=false};
        static bool HorizontalEdge(DockStyle edge){return edge==DockStyle.Top||edge==DockStyle.Bottom;}
        static bool Leading(DockStyle edge){return edge==DockStyle.Left||edge==DockStyle.Top;}
        static string DockCaption(DockStyle edge){
            switch(edge){
                case DockStyle.Left:return T("Acoplar a la izquierda");
                case DockStyle.Right:return T("Acoplar a la derecha");
                case DockStyle.Top:return T("Acoplar arriba");
                default:return T("Acoplar abajo");
            }
        }
        static DockStyle SavedEdge(D state){
            switch(V(state,"edge")){
                case "Left":return DockStyle.Left;
                case "Right":return DockStyle.Right;
                case "Top":return DockStyle.Top;
                case "Bottom":return DockStyle.Bottom;
                default:return V(state,"axis")=="rows"?DockStyle.Bottom:DockStyle.Right;
            }
        }
        int SpanFor(DockStyle edge){return HorizontalEdge(edge)?deskSplit.ClientSize.Height:deskSplit.ClientSize.Width;}
        int SplitAt(DockStyle edge,int ratio){
            int span=SpanFor(edge);
            return StudioSplit.BoundDistance((span-deskSplit.SplitterWidth)*ratio/1000,span,
                deskSplit.SplitterWidth,deskSplit.Panel1MinSize,deskSplit.Panel2MinSize,0);
        }
        void ApplyRatio(){
            if(sideMode!="")deskSplit.SetDistance(SplitAt(panelEdge,splitRatio));
        }
        void DockPanel(DockStyle edge,int ratio=500){
            if(edge==DockStyle.None)return;
            Flush();
            panelEdge=edge;splitRatio=Math.Max(1,Math.Min(999,ratio));
            if(sideMode==""){Pin(Require());return;}
            deskSplit.SuspendLayout();
            try{
                deskSplit.Panel1Collapsed=false;deskSplit.Panel2Collapsed=false;
                deskSplit.Orientation=HorizontalEdge(edge)?Orientation.Horizontal:Orientation.Vertical;
                var first=Leading(edge)?side:manuscript;var second=Leading(edge)?manuscript:side;
                if(first.Parent!=deskSplit.Panel1)deskSplit.Panel1.Controls.Add(first);
                if(second.Parent!=deskSplit.Panel2)deskSplit.Panel2.Controls.Add(second);
                ApplyRatio();
            }finally{deskSplit.ResumeLayout(true);}
            QueueLayout();
        }
        DockStyle HitEdge(Point p){
            var size=deskSplit.ClientSize;
            if(!deskSplit.ClientRectangle.Contains(p))return DockStyle.None;
            int x=Math.Min(p.X,size.Width-1-p.X),y=Math.Min(p.Y,size.Height-1-p.Y);
            if(x>Math.Min(140,size.Width/4)&&y>Math.Min(120,size.Height/4))return DockStyle.None;
            DockStyle edge=x<y?(p.X<size.Width/2?DockStyle.Left:DockStyle.Right):
                (p.Y<size.Height/2?DockStyle.Top:DockStyle.Bottom);
            return SplitAt(edge,500)<0?DockStyle.None:edge;
        }
        Rectangle DockBounds(DockStyle edge){
            var r=deskSplit.Bounds;int at=SplitAt(edge,500),gap=deskSplit.SplitterWidth;
            if(edge==DockStyle.Left)r.Width=at;
            if(edge==DockStyle.Top)r.Height=at;
            if(edge==DockStyle.Right){r.X+=at+gap;r.Width-=at+gap;}
            if(edge==DockStyle.Bottom){r.Y+=at+gap;r.Height-=at+gap;}
            return r;
        }
        void EndDockDrag(){
            var grip=dockGrip;dockGrip=null;dockHint.Hide();
            if(grip!=null&&!grip.IsDisposed)grip.Capture=false;
        }
        void BindDock(Control grip,Action<DockStyle> drop){
            grip.Cursor=Cursors.SizeAll;grip.AccessibleName=T("Arrastra a un borde del editor");
            grip.MouseDown+=(s,e)=>{
                if(e.Button!=MouseButtons.Left)return;
                dockStart=Cursor.Position;dockGrip=grip;grip.Capture=true;
            };
            grip.MouseMove+=(s,e)=>{
                if(dockGrip!=grip)return;
                var pt=Cursor.Position;
                if(Math.Abs(pt.X-dockStart.X)+Math.Abs(pt.Y-dockStart.Y)<SystemInformation.DragSize.Width){dockHint.Hide();return;}
                var edge=HitEdge(deskSplit.PointToClient(pt));
                if(edge==DockStyle.None){dockHint.Hide();return;}
                var bounds=DockBounds(edge);
                if(dockHint.Visible&&dockHint.Bounds==bounds)return;
                dockHint.Text=DockCaption(edge);dockHint.Bounds=bounds;dockHint.BringToFront();dockHint.Show();
            };
            grip.MouseUp+=(s,e)=>{
                if(dockGrip!=grip||e.Button!=MouseButtons.Left)return;
                var edge=dockHint.Visible?HitEdge(deskSplit.PointToClient(Cursor.Position)):DockStyle.None;
                EndDockDrag();
                if(edge!=DockStyle.None)BeginInvoke((Action)(()=>{if(!grip.IsDisposed)Run(()=>drop(edge));}));
            };
            grip.MouseCaptureChanged+=(s,e)=>{if(dockGrip==grip&&!grip.Capture)EndDockDrag();};
            grip.Disposed+=(s,e)=>{if(dockGrip==grip)EndDockDrag();};
        }
        void SetupDock(){
            navSplit.Panel2.Controls.Add(dockHint);
            dockHint.Paint+=(s,e)=>{
                using(var pen=new Pen(Surface.Active,4))e.Graphics.DrawRectangle(pen,2,2,dockHint.Width-5,dockHint.Height-5);
            };
            deskSplit.UserResized+=()=>{
                int span=SpanFor(panelEdge)-deskSplit.SplitterWidth;
                if(span>0)splitRatio=Math.Min(999,Math.Max(1,(deskSplit.SplitterDistance*1000+span/2)/span));
            };
            deskSplit.ClientSizeChanged+=(s,e)=>ApplyRatio();
        }
        void DetachPanel(){
            if(pinned==null||secondary==null||sideMode!="parallel")return;
            Flush();
            var position=new D();RememberCaret(position,"caret",secondary);
            var editor=Float(pinned,position);
            CloseSide();RestoreCaret(position,"caret",editor);editor.Focus();
        }
        void DockWindow(Form f,D doc,DockStyle edge){
            Flush();var position=new D();RememberCaret(position,"caret",windows[f]);
            f.Close();if(!f.IsDisposed)return;
            Activate();panelEdge=edge;splitRatio=500;Pin(doc);RestoreCaret(position,"caret",secondary);secondary.Focus();
        }
        void Orient(Orientation o){
            DockPanel(o==Orientation.Horizontal?DockStyle.Bottom:DockStyle.Right);
            volume["roomOrientation"]=o==Orientation.Horizontal?"rows":"columns";host.Changed();
        }
        void FocusRoom(){if(!navSplit.Panel1Collapsed){CloseSide();navSplit.Panel1Collapsed=true;}else navSplit.Panel1Collapsed=false;}
        void CloseSide(){
            ClearEditors(side);secondary=null;pinned=null;sideMode="";
            if(side.Parent==deskSplit.Panel1)deskSplit.Panel1Collapsed=true;
            else deskSplit.Panel2Collapsed=true;
        }
        void Side(string mode,string heading,Control content){
            CloseSide();sideMode=mode;DockPanel(panelEdge,splitRatio);
            var bar=Banner("⠿   "+heading,true);bar.Name="DockHandle";BindDock(bar,edge=>DockPanel(edge));
            var close=Surface.Button("×",()=>Run(CloseSide));close.Dock=DockStyle.Right;close.AccessibleName=T("Cerrar panel lateral");
            var top=new Panel{Dock=DockStyle.Top,Height=Math.Max(bar.Height,close.PreferredSize.Height),BackColor=Surface.Tint};
            bar.Dock=DockStyle.Fill;top.Controls.Add(bar);
            if(mode=="parallel"){
                var detach=Surface.Button("↗",()=>Run(DetachPanel));detach.Dock=DockStyle.Right;
                detach.Name="DetachPanel";detach.AccessibleName=T("Abrir en otra ventana");top.Controls.Add(detach);
            }
            top.Controls.Add(close);
            content.Dock=DockStyle.Fill;side.Controls.Add(content);side.Controls.Add(top);
        }
        D PickDoc(string title,IEnumerable<D> list){
            var choice=Input.Pick(this,title,list.Select(n=>new Item(n,host.ChapterLabel(n))));return choice==null?null:choice.Data;
        }
        D PickEntry(){
            var pick=Input.Pick(this,T("Seleccionar ficha"),Model.Rows(volume,"entries").Select(n=>new Item(n,V(n,"cat")+"   /   "+NameOf(n))));
            return pick==null?null:pick.Data;
        }
        void Parallel(){var n=PickDoc(T("Segundo documento…"),All);if(n!=null)Pin(n);}
        internal void Pin(D n){
            CloseSide();bool mirror=bindings.Values.Contains(n);
            var paper=new Panel{BackColor=Color.White,Padding=new Padding(22)};
            Side("parallel",host.ChapterLabel(n)+(mirror?"  ·  "+T("Referencia"):""),paper);
            secondary=Editor(n,mirror);pinned=n;paper.Controls.Add(secondary);
        }
    }
}
}

namespace WorldDesktop {
internal partial class Studio {
    internal static void VerifyReview(){
        var tests=new[]{"","El mar","El mar\n","El mar azul","El  mar\nfin","¿Mar?  ¡Sí!","海と空","नदी का जल","a\u0301","🧑🏽‍🚀","🇪🇸","\n\n","<speak>literal</speak>"};
        int total=0;
        foreach(string old in tests)foreach(string now in tests)foreach(bool blocks in new[]{true,false}){
            string restored=now;
            foreach(var d in ReviewSpan.TextChanges(old,now,blocks).AsEnumerable().Reverse()){
                if((d.A<old.Length&&Char.IsLowSurrogate(old[d.A]))||(d.B<now.Length&&Char.IsLowSurrogate(now[d.B])))
                    throw new InvalidDataException("Unicode boundary");
                restored=restored.Remove(d.B,d.Right).Insert(d.B,old.Substring(d.A,d.Left));
            }
            if(restored!=old)throw new InvalidDataException("Review reconstruction");
            total++;
        }
        var deltas=ReviewSpan.TextChanges("Un río azul y frío.","Un río gris y tibio.",false);
        if(deltas.Count!=2||deltas[0].A!=7||deltas[1].Left!=4)throw new InvalidDataException("Review granularity");
        string longText=new string('x',419)+"🚀"+new string('y',800);
        if(String.Concat(SpeechParts(longText))!=longText||SpeechParts(" \n\t").Count!=0)throw new InvalidDataException("Speech split");
        using(var left=new RichTextBox())using(var right=new RichTextBox()){
            left.CreateControl();right.CreateControl();
            left.Text="Uno dos tres";right.Text="X Uno dos tres";
            right.Select(6,3);right.SelectionFont=new Font(right.Font,FontStyle.Bold);
            var edits=ReviewSpan.TextChanges(left.Text,right.Text,false);
            var styles=ReviewSpan.Formats(left,right,edits);
            if(styles.Count!=1||styles[0].A!=4||styles[0].B!=6||styles[0].Right!=3)
                throw new InvalidDataException("Formatting alignment "+String.Join(",",styles.Select(d=>d.A+"/"+d.B+"/"+d.Right)));
            using(var strip=new ReviewStrip(left,right,null)){
                var mode=strip.Controls.OfType<ComboBox>().First();
                mode.SelectedIndex=2;
                if(left.SelectedText!="dos"||right.SelectedText!="dos")throw new InvalidDataException("Format navigation");
                mode.SelectedIndex=1;mode.SelectedIndex=0;
                if(right.SelectedText!="X ")throw new InvalidDataException("Word navigation");
            }
        }
        Console.WriteLine("OK review "+total+" reconstruction pairs, style alignment and speech split");
    }
    internal static void VerifyWorkshop(){
        VerifyReview();
        var directory=Path.Combine(Path.GetTempPath(),"wd-workshop-"+Model.Id());
        Directory.CreateDirectory(directory);
        try{
            var b=Model.New("Primer volumen");var project=SagaDocument.Start("Prueba",b);
            var other=project.Add("Segundo volumen");
            var first=Draft.Add(b,null,"Capítulo","Inicio");var s=Draft.Add(b,first,"Escena","Carta");
            var last=Draft.Add(b,null,"Capítulo","Final");var peer=Draft.Add(other,null,"Escena","Regreso");
            s["html"]=Model.Html("Sábado");peer["html"]=Model.Html("Fin");var person=Model.Entry("Elena","Personajes");
            Model.A(b,"entries").Add(person);Model.A(person,"chapters").Add(Draft.Id(s));
            using(var owner=new Studio(null)){
                owner.book=b;owner.saga=project;owner.Show();owner.DisplayVolume(b);Application.DoEvents();
                using(var room=new WritingRoom(owner)){
                    room.Start(true);room.Show();room.Read(new List<D>{first,s});room.Pin(peer);Application.DoEvents();
                    var boxes=Descendants(room).OfType<RichTextBox>().ToList();
                    boxes.Single(x=>x.AccessibleName=="Carta").AppendText(" de lluvia");
                    boxes.Single(x=>x.AccessibleName=="Regreso").AppendText(" del viaje");room.Flush();
                    if(!Draft.Text(s).Contains("lluvia")||!Draft.Text(peer).Contains("viaje"))
                        throw new InvalidDataException("Parallel editing");
                    room.Read(new List<D>{s,first,peer});Application.DoEvents();
                    string leftText=Draft.Text(s),rightText=Draft.Text(peer);
                    room.SelectPassage(2,3,0,2);
                    room.ReplacePassage("Érase\r\n東京");
                    if(Draft.Text(s)!=leftText.Substring(0,2)+"Érase\n東京"||Draft.Text(peer)!=rightText.Substring(3)
                        ||Draft.Text(first)!="")throw new InvalidDataException("Multi-paragraph replacement");
                    room.UndoPassage();
                    room.SelectPassage(0,leftText.Length,2,3);room.ReplacePassage("!");
                    if(Draft.Text(s)!=leftText+"!"||Draft.Text(peer)!=rightText.Substring(3))throw new InvalidDataException("Insertion at boundary");
                    room.UndoPassage();
                    if(Draft.Text(s)!=leftText||Draft.Text(peer)!=rightText)throw new InvalidDataException("Replacement undo");
                    room.SelectPassage(0,1,2,2);
                    bool invalid=false;
                    try{room.ReplacePassage("\uFFFC");}catch(InvalidDataException){invalid=true;}
                    if(!invalid||Draft.Text(s)!=leftText||Draft.Text(peer)!=rightText)throw new InvalidDataException("Invalid paste guard");
                    room.SelectPassage(2,3,0,2);
                    if(room.PassageText()!=leftText.Substring(2)+"\n\n\n\n"+rightText.Substring(0,3))throw new InvalidDataException("Reverse range");
                    const string rowSample="\uFFF9\nsol\u0007\u0007\uFFFB\n";
                    WritingRoom.CheckSpan(rowSample,2,3,"mar");
                    WritingRoom.CheckSpan(rowSample,6,0,"luna");
                    foreach(var span in new[]{Tuple.Create(rowSample,2,4),Tuple.Create(rowSample,1,1),Tuple.Create("a\uFFFCb",0,3)}){
                        bool stopped=false;
                        try{WritingRoom.CheckSpan(span.Item1,span.Item2,span.Item3,"X");}catch(InvalidOperationException){stopped=true;}
                        if(!stopped)throw new InvalidDataException("Object boundary replaced");
                    }
                    var foot=Footnotes.Create("Nota",leftText,0,2);
                    var comment=Model.Obj("text","Referencia","id",Model.Id());Footnotes.Anchor(comment,rightText,4,3);
                    var proposal=Model.Obj("id",Model.Id(),"before",rightText.Substring(4,3),"after","con","state","Pendiente");
                    Footnotes.Anchor(proposal,rightText,4,3);
                    Model.A(s,Footnotes.Key).Add(foot);Model.A(peer,"comments").Add(comment);Model.A(peer,"proposals").Add(proposal);
                    room.Read(new List<D>{s,first,peer});Application.DoEvents();
                    string savedNotes=Model.Encode(foot),savedComment=Model.Encode(comment);
                    room.SelectPassage(0,3,2,5);
                    bool prevented=false;
                    try{room.ReplacePassage("X");}catch(InvalidOperationException){prevented=true;}
                    if(!prevented||Draft.Text(s)!=leftText||Draft.Text(peer)!=rightText||Model.Encode(foot)!=savedNotes)
                        throw new InvalidDataException("Overlapping comment was not protected");
                    room.SelectPassage(0,3,2,3);room.ReplacePassage("ñ");
                    var reloaded=Model.Read(Model.Encode(b));
                    var savedScene=Draft.Nodes(reloaded).Single(item=>Draft.Id(item)==Draft.Id(s));
                    if(Footnotes.Locate(Draft.Text(savedScene),Model.Rows(savedScene,Footnotes.Key).Single())!=0)
                        throw new InvalidDataException("Saved footnote anchor");
                    var noteCopy=Model.Rows(s,Footnotes.Key).Single();
                    var commentCopy=Model.Rows(peer,"comments").Single();
                    if(Footnotes.Locate(Draft.Text(s),noteCopy)!=0||Footnotes.Locate(Draft.Text(peer),commentCopy)!=1
                        ||LocateProposal(Draft.Text(peer),Model.Rows(peer,"proposals").Single())!=1)
                        throw new InvalidDataException("Cross-volume annotation anchors");
                    commentCopy["text"]="Posterior";prevented=false;
                    try{room.UndoPassage();}catch(InvalidOperationException){prevented=true;}
                    if(!prevented)throw new InvalidDataException("Undo discarded a comment change");
                    commentCopy["text"]="Referencia";room.UndoPassage();
                    if(Model.Encode(Model.Rows(s,Footnotes.Key).Single())!=savedNotes||Model.Encode(Model.Rows(peer,"comments").Single())!=savedComment)
                        throw new InvalidDataException("Failed to undo anchors");
                    room.SelectPassage(2,0,2,0,true);room.ReplacePassage("Un ");
                    if(LocateProposal(Draft.Text(peer),Model.Rows(peer,"proposals").Single())!=7)
                        throw new InvalidDataException("Caret insertion anchor");
                    room.UndoPassage();
                    Model.A(s,Footnotes.Key).Clear();Model.A(peer,"comments").Clear();Model.A(peer,"proposals").Clear();
                    room.Read(new List<D>{s,first,peer});Application.DoEvents();
                    room.SelectPassage(2,3,0,2);
                    var oldNotes=Model.A(peer,"comments");oldNotes.Add(Model.Obj("quote","Fin"));
                    bool refused=false;
                    try{room.EditPassage(null);}catch(InvalidOperationException){refused=true;}
                    oldNotes.RemoveAt(oldNotes.Count-1);
                    if(!refused||Draft.Text(s)!=leftText||Draft.Text(peer)!=rightText)throw new InvalidDataException("Partial protected deletion");
                    room.EditPassage(Color.Navy);
                    using(var probe=new RichTextBox()){
                        RichDocument.LoadChapter(probe,s);probe.Select(2,1);
                        if(probe.SelectionColor.ToArgb()!=Color.Navy.ToArgb())throw new InvalidDataException("Lost passage color");
                    }
                    if(Draft.Text(s)!=leftText||Draft.Text(peer)!=rightText)throw new InvalidDataException("Color changed text");
                    room.UndoPassage();
                    room.SelectPassage(0,2,2,3);room.EditPassage(null);
                    if(Draft.Text(s)!=leftText.Substring(0,2)||Draft.Text(peer)!=rightText.Substring(3))throw new InvalidDataException("Cross-volume deletion");
                    var savedHtml=peer["html"];peer["html"]=Model.Html("Cambio posterior");refused=false;
                    try{room.UndoPassage();}catch(InvalidOperationException){refused=true;}
                    if(!refused||Draft.Text(peer)!="Cambio posterior"||Draft.Text(s)!=leftText.Substring(0,2))throw new InvalidDataException("Stale undo");
                    peer["html"]=savedHtml;
                    room.UndoPassage();
                    if(Draft.Text(s)!=leftText||Draft.Text(peer)!=rightText)throw new InvalidDataException("Cross-volume undo");
                    if(Environment.OSVersion.Platform==PlatformID.Win32NT)room.VerifyRichPassages(first);
                    room.Read(new List<D>{first,s});Application.DoEvents();
                    var frame=room.SaveFrame("Primer borrador");
                    room.Pin(s);Application.DoEvents();
                    var mirrors=Descendants(room).OfType<RichTextBox>().Where(x=>x.AccessibleName=="Carta").ToArray();
                    var editor=mirrors.Single(x=>!x.ReadOnly);editor.AppendText(" provisional");room.Flush();
                    if(mirrors.Any(x=>!x.Text.Contains("provisional")))throw new InvalidDataException("Live mirror");
                    room.MoveBranch(s,last,0);var extra=Draft.Add(b,null,"Escena","Posterior");
                    room.RecoverFrame(frame);
                    if(Draft.Text(s).Contains("provisional")||Draft.Parent(s)!=Draft.Id(first)||Draft.Included(extra)
                        ||Draft.Arc(Draft.Nodes(b),person).Single()!=s||PublicationNodes(b).Contains(extra))
                        throw new InvalidDataException("Restoring a volume");
                    foreach(var size in new[]{new Size(840,550),new Size(1340,820)}){
                        room.Size=size;
                        for(int mode=0;mode<5;mode++){
                            room.Board(mode);Application.DoEvents();var surface=Descendants(room).OfType<SequenceGrid>().Single();
                            if(surface.Width<95||surface.Height<60)throw new InvalidDataException("Empty sequence board");
                        }
                    }
                    room.Read(new List<D>{s});room.Connections();Application.DoEvents();
                    var chart=Descendants(room).OfType<StoryBoardSurface>().Single();chart.VerifyCards(3);
                    var svgPath=Path.Combine(directory,"relaciones.svg");chart.WriteBoard(svgPath);
                    var drawing=System.Xml.Linq.XDocument.Load(svgPath);
                    System.Xml.Linq.XNamespace ns="http://www.w3.org/2000/svg";
                    if(drawing.Descendants(ns+"g").Count()!=4||!drawing.Descendants(ns+"path").Any()
                        ||!drawing.Descendants(ns+"text").Any(x=>x.Value=="Carta"))throw new InvalidDataException("SVG");
                    room.Context();room.Dashboard();room.Calendar();Application.DoEvents();
                    var longSeries=new List<D>();
                    for(int i=0;i<100;i++){var line=Draft.Add(b,null,"Escena","Escena "+i);longSeries.Add(line);}
                    longSeries[99]["html"]=Model.Html("Fin de lectura");
                    room.Read(longSeries);Application.DoEvents();
                    var head=Descendants(room).OfType<RichTextBox>().Single(x=>x.AccessibleName=="Escena 0");
                    head.AppendText("Prueba de desplazamiento");
                    room.SelectPassage(0,3,99,3);
                    room.Page(99);Application.DoEvents();
                    if(Descendants(room).OfType<RichTextBox>().Count()>20||!Descendants(room).Any(x=>x.AccessibleName=="Escena 99"))
                        throw new InvalidDataException("Virtual editor bounds");
                    var endBox=Descendants(room).OfType<RichTextBox>().Single(x=>x.AccessibleName=="Escena 99");
                    if(endBox.SelectedText!="Fin"||!endBox.ReadOnly||!room.PassageText().EndsWith("Fin"))throw new InvalidDataException("Virtual selection");
                    room.Page(-100);Application.DoEvents();
                    if(!Descendants(room).OfType<RichTextBox>().Single(x=>x.AccessibleName=="Escena 0").Text.Contains("desplazamiento"))
                        throw new InvalidDataException("Lost edits when scrolling");
                    owner.path=Path.Combine(directory,"layout.world");
                    try{
                        room.VerifySpaces(s,peer);room.Close();
                        using(var restoredRoom=new WritingRoom(owner)){
                            restoredRoom.Start(false);restoredRoom.Show();Application.DoEvents();
                            restoredRoom.VerifyResumed();restoredRoom.Close();
                        }
                    }finally{File.Delete(room.WorkspacePath());owner.path=null;}
                }
                var projectFile=Path.Combine(directory,"Test.world");Model.Save(owner.Snapshot(),projectFile,false);
                var reopened=SagaDocument.Read(Model.Load(projectFile));
                if(!Draft.Text(Draft.Nodes(reopened.Books[1])[0]).Contains("viaje"))throw new InvalidDataException("Reopening peer");
                owner.dirty=false;owner.Close();
            }
            var uuid=Guid.NewGuid().ToString();
            var data=Path.Combine(directory,"Files","Data",uuid);Directory.CreateDirectory(data);
            string file=Path.Combine(directory,"test.scrivx");
            string xml="<ScrivenerProject><LabelSettings><Labels><Label ID='1'>Sur</Label></Labels></LabelSettings><StatusSettings><Status ID='3'>Final</Status></StatusSettings><Binder><BinderItem Type='DraftFolder'><Children><BinderItem Type='Text' UUID='"+uuid+"'><Title>La estación</Title><MetaData><Label>1</Label><Status>3</Status></MetaData></BinderItem></Children></BinderItem></Binder></ScrivenerProject>";
            File.WriteAllText(file,xml);File.WriteAllText(Path.Combine(data,"content.rtf"),@"{\rtf1\ansi Al norte.}");
            File.WriteAllText(Path.Combine(data,"synopsis.txt"),"El tren");
            var history=Path.Combine(directory,"Snapshots",uuid+".snapshots");Directory.CreateDirectory(history);
            File.WriteAllText(Path.Combine(history,"1.rtf"),@"{\rtf1\ansi Antes.}");
            var notes=new List<string>();var read=ScrivReader.Read(file,notes).Single();
            if(Draft.Text(read).Trim()!="Al norte."||Model.S(read,"synopsis")!="El tren")throw new InvalidDataException("Scrivener import");
            if(Model.S(read,"state")!="Final"||!Model.S(read,"note").Contains("Sur")||Draft.Text(Model.Rows(read,"revisions").Single()).Trim()!="Antes.")throw new InvalidDataException("Scrivener history");
            File.WriteAllText(Path.Combine(history,"2.rtf"),@"{\rtf1\ansi\object x}");
            try{ScrivReader.Read(file,notes);throw new Exception("object accepted");}catch(InvalidDataException){}
            File.Delete(Path.Combine(history,"2.rtf"));
            Console.WriteLine("OK SCRIVX metadata + snapshot + rejection");
            File.WriteAllText(file,xml.Replace(uuid,"../fuera"));bool rejected=false;
            try{ScrivReader.Read(file,notes);}catch(InvalidDataException){rejected=true;}
            if(!rejected)throw new InvalidDataException("Invalid document ID");
        }finally{Directory.Delete(directory,true);}
    }
}
}

namespace WorldDesktop {
internal partial class Studio {
    internal sealed partial class WritingRoom {
        readonly Timer ticker=new Timer{Interval=1000};
        readonly SessionMeter meter=new SessionMeter();
        bool runningClock;
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool QueryUnbiasedInterruptTime(out long ticks);
        static readonly System.Diagnostics.Stopwatch fallbackClock=System.Diagnostics.Stopwatch.StartNew();
        static long ClockTicks(){
            long value;
            if(Environment.OSVersion.Platform==PlatformID.Win32NT&&QueryUnbiasedInterruptTime(out value))return value;
            return fallbackClock.Elapsed.Ticks;
        }
        void ResumeClock(){
            if(remaining==0||runningClock||!ticker.Enabled)return;
            meter.Anchor(ClockTicks(),DateTime.Now);runningClock=true;
        }
        void PauseClock(){
            if(!runningClock)return;
            TickClock(true);runningClock=false;
        }
        protected override void WndProc(ref Message m){
            if(m.Msg==0x218&&m.WParam.ToInt64()==4&&runningClock){
                Run(()=>{PauseClock();ticker.Stop();DisplayTime();});
            }
            base.WndProc(ref m);
        }
        readonly ToolStripButton timerButton=new ToolStripButton();
        int remaining;
        D sessionOwner;
        void ClockInit(){
            timerButton.Text=T("Sesión");timerButton.ForeColor=Surface.ChromeInk;timerButton.Padding=new Padding(8,6,8,6);
            timerButton.Click+=(s,e)=>Run(ToggleTimer);headBar.Items.Add(timerButton);
            ticker.Tick+=(s,e)=>Run(()=>TickClock(false));
            Deactivate+=(s,e)=>Run(PauseClock);
            Activated+=(s,e)=>ResumeClock();
            FormClosed+=(s,e)=>{ticker.Dispose();runningClock=false;};
        }
        void ToggleTimer(){
            if(remaining>0){
                if(ticker.Enabled){PauseClock();ticker.Stop();}
                else{ticker.Start();ResumeClock();}
                DisplayTime();return;
            }
            string input=Input.Ask(this,"Sesión",T("Duración en minutos"),"25");
            if(input==null)return;int minutes;
            if(!int.TryParse(input,out minutes)||minutes<1||minutes>720)throw new InvalidDataException(T("Elige entre 1 y 720 minutos."));
            sessionOwner=Current==null||host.saga==null?volume:host.saga.Owner(Current);
            remaining=minutes*60;meter.Reset(ClockTicks(),DateTime.Now);runningClock=true;ticker.Start();DisplayTime();
        }
        void DisplayTime(){
            timerButton.Text=remaining==0?T("Sesión"):(ticker.Enabled?"Ⅱ  ":"▶  ")+(remaining/60).ToString("00")+":"+(remaining%60).ToString("00");
            timerButton.ToolTipText=remaining>0?NameOf(sessionOwner)+"   ·   "+T("Pausar o reanudar"):T("Sesión");
        }
        void TickClock(bool force){
            if(remaining==0||!runningClock)return;
            int delta;
            int committed=meter.Commit(sessionOwner,ClockTicks(),DateTime.Now,remaining,force,out delta);
            if(committed>0){remaining-=committed;host.Changed();}
            if(remaining==0){
                runningClock=false;ticker.Stop();DisplayTime();
                statusLine.Text=T("Sesión terminada")+"    ·    "+NameOf(sessionOwner);
            }else{
                int display=remaining-delta;
                timerButton.Text=(ticker.Enabled?"Ⅱ  ":"▶  ")+(display/60).ToString("00")+":"+(display%60).ToString("00");
            }
        }
        void StopTimer(){PauseClock();ticker.Stop();remaining=0;DisplayTime();}
        void ExportActivity(){
            Flush();TickClock(true);
            using(var f=new SaveFileDialog{Filter="CSV (*.csv)|*.csv",DefaultExt="csv",FileName="WORL-D-"+WritingActivity.DateKey(DateTime.Today)+".csv"}){
                if(f.ShowDialog(this)!=DialogResult.OK)return;host.ProtectProjectFiles(f.FileName);
                if(!String.Equals(Path.GetExtension(f.FileName),".csv",StringComparison.OrdinalIgnoreCase)||host.Same(f.FileName))
                    throw new InvalidDataException(T("Elige un nombre de archivo nuevo."));
                string csv=WritingActivity.Csv(volume);
                Model.Atomic(f.FileName,tmp=>File.WriteAllText(tmp,csv,new System.Text.UTF8Encoding(true)),false);
            }
        }
        internal void Calendar(){
            Flush();TickClock(true);var panel=new Panel{Padding=new Padding(12),BackColor=Surface.Canvas,AutoScroll=true};
            var month=new MonthCalendar{MaxSelectionCount=1,FirstDayOfWeek=Day.Monday,ShowWeekNumbers=true,
                MinDate=new DateTime(1800,1,1),MaxDate=new DateTime(9998,12,31),AccessibleName=T("Calendario de escritura")};
            month.BoldedDates=WritingActivity.Rows(volume).Select(WritingActivity.DateOf).ToArray();
            var box=new RichTextBox{ReadOnly=true,BorderStyle=BorderStyle.None,BackColor=Surface.Canvas,ForeColor=Surface.Ink,
                Font=new Font("Segoe UI",10),Height=Font.Height*19,DetectUrls=false};
            var export=Surface.Button("Exportar actividad…",()=>Run(ExportActivity),true);
            panel.Controls.Add(month);panel.Controls.Add(box);panel.Controls.Add(export);
            Action render=()=>{
                DateTime date=month.SelectionStart,monday=WritingActivity.Monday(date),first=new DateTime(date.Year,date.Month,1);
                var sb=new System.Text.StringBuilder();
                Action<string,string,DateTime,DateTime> part=(title,key,from,to)=>{
                    var row=WritingActivity.Range(volume,from,to);int goal=WritingActivity.Number(volume,key);
                    sb.AppendLine(title+"   ·   "+from.ToString("dd MMM")+" – "+to.AddDays(-1).ToString("dd MMM"));
                    sb.AppendLine("+"+row[0]+"   −"+row[1]+"   ·   "+(row[0]-row[1])+(goal>0?" / "+goal:"")+" "+T("palabras"));
                    sb.AppendLine(T("Sesión")+"    "+(row[2]/3600)+" h "+(row[2]/60%60)+" min "+(row[2]%60)+" s\n");
                };
                part(T("Día"),"dayGoal",date,date.AddDays(1));part(T("Semana"),"weekGoal",monday,monday.AddDays(7));part(T("Mes"),"monthGoal",first,first.AddMonths(1));
                box.Text=sb.ToString();
            };
            Action fit=()=>{
                int w=Math.Max(month.Width,panel.ClientSize.Width-44);
                month.Location=new Point(12,12);export.Location=new Point(12,month.Bottom+12);
                box.SetBounds(14,export.Bottom+12,w,Font.Height*18);
            };
            month.DateChanged+=(s,e)=>render();panel.ClientSizeChanged+=(s,e)=>fit();
            Side("calendar",T("Calendario de escritura")+"   ·   "+NameOf(volume),panel);fit();render();
        }
    }
}
}
