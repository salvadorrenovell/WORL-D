using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Drawing;
using System.Drawing.Printing;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Text;
using System.Text.RegularExpressions;
using D = System.Collections.Generic.Dictionary<string,object>;
using L = System.Collections.Generic.List<object>;

namespace WorldDesktop {
internal class Item {
 public D Data;
 public string Text;
 readonly string display;
 public Item(D d,string t,string display=null){Data=d;Text=t;this.display=display;}
 public override string ToString(){return display??Text;}
}
internal class Input:Form {
 readonly DialogFields native;
 internal static bool Native{get{return Environment.OSVersion.Platform==PlatformID.Win32NT&&!SystemInformation.HighContrast&&Environment.GetEnvironmentVariable("WORL_D_COMPAT")!="1";}}
 internal static Item[] FilterChoices(IEnumerable<Item> options,string query){
    string[] words=query.Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries);
    return options.Where(option=>{
        string shown=option.ToString()??"",raw=option.Text??"";
        foreach(string term in words)
            if(shown.IndexOf(term,StringComparison.CurrentCultureIgnoreCase)<0&&raw.IndexOf(term,StringComparison.CurrentCultureIgnoreCase)<0)return false;
        return true;
    }).ToArray();
 }

 internal static void VerifyDialogs(Action<string,Form> snapshot=null){
    var first=new Item(Model.Entry("A","Personajes"),"Alpha dos","Río norte");
    var second=new Item(Model.Entry("B","Lugares"),"Alpha tres","Río sur");
    var rows=new[]{first,second};
    if(FilterChoices(rows,"norte alpha").Single()!=first||FilterChoices(rows,"SUR").Single()!=second||
       FilterChoices(rows,"").Length!=2||FilterChoices(rows,"zz123").Length!=0)
        throw new InvalidDataException("Selector / filtro");
    string initial=Locale.Code;
    try{
        foreach(string code in new[]{"es","en","fr","it","hi","ja","zh-Hans","zh-Hant"}){
            Locale.Use(code);
            using(var f=new Input("Editar capítulo")){
                f.Add("Título"," A & 雪 ");
                f.Add("Sinopsis","A\r\nRío",true);
                f.Options("Estado",new[]{"Borrador","Revisión"},"Revisión");
                f.AddInfo("Notas","हिन्दी · 日本語");
                var days=f.WritingDays(85);
                var reference=f.Reference("Personajes",rows.ToList(),Draft.Id(first.Data));
                var hit=new SearchHit(null,"A\nRío",2,3);
                f.ShowMatch("Sinopsis",hit,true);
                f.Size=new Size(440,365);
                f.Show();Application.DoEvents();
                if(f.Get("Título")!="A & 雪"||f.Raw("Título")!=" A & 雪 "||f.Get("Estado")!="Revisión"||
                    ManuscriptReplacement.Normalize(f.Raw("Sinopsis"))!="A\nRío"||days()!=85||reference()!=first.Data)
                    throw new InvalidDataException("Input / "+code);
                if(f.native!=null)f.native.Verify();
                if(snapshot!=null&&(code=="es"||code=="ja"||code=="hi"))snapshot("Input-"+code,f);
                f.Close();
            }
        }
        using(var form=new AtlasWindow("QA","Aceptar")){
            form.Section("Capítulo");form.Section("Notas");form.Section("Revisión");
            form.SelectPage(0);form.Show();Application.DoEvents();
            form.SelectPage(2);Application.DoEvents();form.VerifyPage(2);
            form.SelectPage(1);Application.DoEvents();form.VerifyPage(1);form.Close();
        }
    }finally{Locale.Use(initial);}
 }
 sealed class Option {
    internal readonly string Value;
    internal Option(string value){Value=value;}
    public override string ToString(){return Locale.T(Value);}
 }
 FlowLayoutPanel rows=new ScrollStack{Dock=DockStyle.Fill,AutoScroll=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(12)};
 Dictionary<string,Control> fields=new Dictionary<string,Control>();
 public Input(string title){
    StudioPalette.Inherit(this);
    if(Native){
        Text=Locale.T(title);Font=new Font("Segoe UI",10);StartPosition=FormStartPosition.CenterParent;
        Size=new Size(600,540);MinimumSize=new Size(360,285);MinimizeBox=false;
        native=DialogFields.Create(this);rows.Dispose();return;
    }
    rows.BackColor=Surface.Canvas;Padding=new Padding(12);Text=Locale.T(title);Font=new Font("Segoe UI",10);Size=new Size(500,460);MinimizeBox=false;StartPosition=FormStartPosition.CenterParent;var bottom=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(6)};var ok=Surface.Button("Aceptar",()=>DialogResult=DialogResult.OK,true);var cancel=Surface.Button("Cancelar",()=>DialogResult=DialogResult.Cancel);bottom.Controls.Add(ok);bottom.Controls.Add(cancel);CancelButton=cancel;AcceptButton=ok;Controls.Add(rows);Controls.Add(bottom);}
 public void Add(string name,string val,bool multi=false){if(native!=null){native.TextField(name,val??"",multi);return;}Control c=new TextBox{Text=val??"",Multiline=multi,ScrollBars=multi?ScrollBars.Vertical:ScrollBars.None,AcceptsReturn=multi,BorderStyle=BorderStyle.FixedSingle,Height=multi?86:26};Put(name,c);}
 void Put(string name,Control c){
 var label=new Label{Text=Locale.T(name),AutoSize=true,Margin=new Padding(3,9,3,2),UseMnemonic=false};
 Action fitLabel=()=>label.MaximumSize=new Size(Math.Max(1,rows.ClientSize.Width-rows.Padding.Horizontal-27),0);
 rows.ClientSizeChanged+=(s,e)=>fitLabel();fitLabel();rows.Controls.Add(label);
 var frame=new FieldFrame(c);frame.Dock=DockStyle.None;Action fitWidth=()=>frame.Width=Math.Max(1,rows.ClientSize.Width-rows.Padding.Horizontal-c.Margin.Horizontal-SystemInformation.VerticalScrollBarWidth);
 rows.ClientSizeChanged+=(sender,args)=>fitWidth();fitWidth();c.AccessibleName=Locale.T(name);rows.Controls.Add(frame);fields.Add(name,c);}
 internal Func<int> WritingDays(int mask){
    if(native!=null)return native.Days(mask);
    var culture=CultureInfo.GetCultureInfo(Locale.Code);
    var panel=new FlowLayoutPanel{AutoSize=true,WrapContents=true,Margin=new Padding(3,5,3,10)};
    var checks=new List<CheckBox>();
    rows.Controls.Add(new Label{Text=Locale.T("Días de escritura"),AutoSize=true,Margin=new Padding(3,8,3,3)});
    for(int i=0;i<7;i++){
        var day=(DayOfWeek)((i+1)%7);
        var box=new CheckBox{AutoSize=true,Checked=(mask&(1<<i))!=0,Text=culture.DateTimeFormat.GetAbbreviatedDayName(day),
            AccessibleName=culture.DateTimeFormat.GetDayName(day)};
        checks.Add(box);panel.Controls.Add(box);
    }
    Action fit=()=>panel.MaximumSize=new Size(Math.Max(1,rows.ClientSize.Width-rows.Padding.Horizontal-32),0);
    rows.ClientSizeChanged+=(s,e)=>fit();fit();rows.Controls.Add(panel);
    return ()=>checks.Select((b,i)=>b.Checked?1<<i:0).Sum();
 }
 internal Func<D> Reference(string title,List<Item> items,string initial){
    var current=items.FirstOrDefault(x=>Draft.Id(x.Data)==initial);
    if(native!=null){
        native.Reference(title,current==null?Locale.T("Seleccionar ficha"):current.Text,()=>{
            var selected=Pick(this,title,items);
            if(selected!=null)current=selected;
            return current==null?Locale.T("Seleccionar ficha"):current.Text;
        });
        return ()=>current==null?null:current.Data;
    }
    Button field=null;
    field=Surface.Button("Seleccionar ficha",()=>{
        var choice=Pick(this,Locale.T(title),items);
        if(choice==null)return;
        current=choice;field.Text=current.Text;
    });
    field.AutoSize=false;field.UseMnemonic=false;field.AutoEllipsis=true;
    if(current!=null)field.Text=current.Text;
    field.TextAlign=ContentAlignment.MiddleLeft;
    field.AccessibleName=Locale.T(title);
    var label=new Label{AutoSize=true,Text=Locale.T(title),Margin=new Padding(3,9,3,2)};
    Action fit=()=>{
        int width=Math.Max(1,rows.ClientSize.Width-rows.Padding.Horizontal-6-SystemInformation.VerticalScrollBarWidth);
        label.MaximumSize=new Size(width,0);field.Width=width;field.Height=field.Font.Height+20;
    };
    rows.ClientSizeChanged+=(s,e)=>fit();field.FontChanged+=(s,e)=>fit();
    rows.Controls.Add(label);rows.Controls.Add(field);fit();
    return ()=>current==null?null:current.Data;
 }
 public void Options(string key,IEnumerable<string> options,string val){
    if(native!=null){native.Options(key,options.ToArray(),val);return;}
    var c=new StudioCombo{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat};
    foreach(var value in options){
        int added=c.Items.Add(new Option(value));
        if(value==val)c.SelectedIndex=added;
    }
    if(c.SelectedIndex<0&&c.Items.Count>0)c.SelectedIndex=0;
    Put(key,c);
 }
 public void AddInfo(string title,string value){if(native!=null){native.Info(title,value);return;}rows.Controls.Add(new Label{AutoSize=true,Text=Locale.T(title),ForeColor=Surface.Muted});rows.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(420,0),Text=value,Margin=new Padding(3,0,3,12)});}
 public string Raw(string k){
    if(native!=null)return native.Get(k);
    var control=fields[k];
    var combo=control as ComboBox;var selection=combo==null?null:combo.SelectedItem as Option;
    return selection==null?control.Text:selection.Value;
 }
 public string Get(string k){return Raw(k).Trim();}
 public void ShowMatch(string key,SearchHit hit,bool readOnly=false){
    if(native!=null){native.Match(key,hit,readOnly);return;}
    var box=(TextBox)fields[key];
    box.ReadOnly=readOnly;
    Shown+=(s,e)=>Studio.SelectSearchMatch(box,hit);
 }
 public static string Ask(IWin32Window owner,string title,string label,string initial,bool multi=false){using(var f=new Input(title)){f.Add(label,initial,multi);return f.ShowDialog(owner)==DialogResult.OK?f.Get(label):null;}}
 public static Item Pick(IWin32Window owner,string title,IEnumerable<Item> items){
    var all=items.ToList();
    if(Native)return DialogFields.Pick(owner,title,all);
    using(var form=new Form{Text=Locale.T(title),StartPosition=FormStartPosition.CenterParent,Size=new Size(500,475),
        MinimumSize=new Size(380,310),Font=new Font("Segoe UI",10),BackColor=Surface.Canvas,Padding=new Padding(12)}){
        var query=new TextBox{Dock=DockStyle.Top,AccessibleName=Locale.T("Filtrar opciones"),BorderStyle=BorderStyle.FixedSingle};
        var results=new ListBox{Dock=DockStyle.Fill,AccessibleName=Locale.T("Opciones")};
        Surface.ListRows(results,false,false);
        var bottom=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(0,6,0,0)};
        var ok=Surface.Button("Elegir",()=>{if(results.SelectedItem!=null)form.DialogResult=DialogResult.OK;},true);
        var cancel=Surface.Button("Cancelar",()=>form.DialogResult=DialogResult.Cancel);
        var hint=new Label{Dock=DockStyle.Top,Text=Locale.T("Filtrar opciones"),Height=25,ForeColor=Surface.Muted};
        Surface.FitCaption(hint);bottom.Controls.Add(ok);bottom.Controls.Add(cancel);
        Action filter=()=>{
            var selected=results.SelectedItem as Item;results.BeginUpdate();
            try{results.Items.Clear();results.Items.AddRange(FilterChoices(all,query.Text));
                if(selected!=null)results.SelectedItem=selected;
                if(results.SelectedIndex<0&&results.Items.Count>0)results.SelectedIndex=0;
                ok.Enabled=results.SelectedItem!=null;
            }finally{results.EndUpdate();}
        };
        query.TextChanged+=(s,e)=>filter();results.DoubleClick+=(s,e)=>{if(ok.Enabled)ok.PerformClick();};
        query.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Down&&results.Items.Count>0){e.SuppressKeyPress=true;results.Focus();}};
        form.Controls.Add(results);form.Controls.Add(query);form.Controls.Add(hint);form.Controls.Add(bottom);
        form.AcceptButton=ok;form.CancelButton=cancel;form.Shown+=(s,e)=>query.Focus();filter();
        return form.ShowDialog(owner)==DialogResult.OK?results.SelectedItem as Item:null;
    }
 }

}
internal partial class Studio:Form {
 static Color Coal{get{return Surface.Dark;}}
 static Color Blue{get{return Surface.Active;}}
 static readonly Color Yellow=Color.FromArgb(235,222,140);
 readonly Panel welcome=new PaintedPanel{Dock=DockStyle.Fill},work=new PaintedPanel{Dock=DockStyle.Fill,Padding=new Padding(12),BackColor=Surface.Dark};readonly StudioSplit split=new StudioSplit{Dock=DockStyle.Fill,FixedPanel=FixedPanel.Panel1};
 readonly ListBox nav=new ListBox{Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,IntegralHeight=false};
 readonly Panel page=new PaintedPanel{Dock=DockStyle.Fill,Padding=new Padding(17)};readonly PaperText text=new PaperText{Dock=DockStyle.Fill,MaxLength=Int32.MaxValue,AcceptsTab=true,HideSelection=false,EnableAutoDragDrop=false,DetectUrls=false,BorderStyle=BorderStyle.FixedSingle,BackColor=Color.White,ForeColor=Color.Black,Font=new Font("Georgia",13)};
 readonly Label head=new Label{Dock=DockStyle.Top,Height=47,Font=new Font("Georgia",17),TextAlign=ContentAlignment.MiddleLeft};readonly CommandBand tools=new CommandBand();readonly Label status=new Label{Dock=DockStyle.Bottom,Height=28,BackColor=Coal,ForeColor=Yellow,TextAlign=ContentAlignment.MiddleLeft};
 readonly Timer recovery=new Timer{Interval=1800};readonly MenuStrip menu=new MenuStrip();readonly ListView details=new ListView{Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,GridLines=false};readonly MapCanvas graph=new MapCanvas();
 D book,chapter,entity,node;string path,hash,view="Manuscrito";bool mute,dirty,bodyDirty,fullscreen,preserveBackup;FileStream lease;Icon logo;
 static string S(D d,string k){return Model.S(d,k);} static L A(D d,string k){return Model.A(d,k);}
 public Studio(string initial){StudioPalette.Inherit(this);Text="WORL-D";MinimumSize=new Size(820,550);Size=new Size(1120,750);StartPosition=FormStartPosition.CenterScreen;Font=new Font("Segoe UI",10);logo=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);Icon=logo;
 Controls.Add(work);Controls.Add(welcome);Controls.Add(status);Controls.Add(menu);MainMenuStrip=menu;
 SetMenus();BuildHeader();BuildHome();
 work.Controls.Add(split);split.Panel1.BackColor=Coal;split.Panel1.Padding=new Padding(9);nav.BackColor=Coal;nav.ForeColor=Surface.ChromeInk;nav.Font=new Font("Segoe UI",11);nav.ItemHeight=25;split.Panel1.Controls.Add(nav);split.Panel2.Controls.Add(page);page.BackColor=Surface.Mist;page.Controls.Add(text);page.Controls.Add(details);page.Controls.Add(graph);page.Controls.Add(tools);page.Controls.Add(head);details.Columns.Add("Campo",220);details.Columns.Add("Valor",460);
 BuildStudioNavigation();BuildDesk();SetupDossier();BuildChrome();InitSeries();
 nav.SelectedIndexChanged+=(s,e)=>Safe(()=>{if(!mute)SelectNav();});details.DoubleClick+=(s,e)=>Safe(EditDetail);graph.NodeClick+=d=>Safe(()=>{node=d;globalGraph=false;RefreshView();});text.TextChanged+=(s,e)=>{if(!mute&&chapter!=null){FollowRoles();bodyDirty=true;Changed(true);}};recovery.Tick+=(s,e)=>{WriteRecovery();};FormClosing+=(s,e)=>{try{if(parentStudio!=null){if(!parentStudio.closingSession)Sync();return;}if(!LeaveBook()){e.Cancel=true;return;}DrainBeforeTransition();EndSeries();if(dirty)ProjectStorage.ClearRecovery(path);if(lease!=null)lease.Dispose();}catch(Exception ex){e.Cancel=true;Error(ex);}};
 Shown+=(s,e)=>{LayoutNavigator();if(initial!=null)Safe(()=>Open(initial));};RefreshView();}
 Button Btn(string name,Action a){var b=new Button{Text=name,Width=225,Height=37,BackColor=Blue,ForeColor=Color.White,FlatStyle=FlatStyle.Flat};b.Click+=(s,e)=>Safe(a);return b;}
 void Safe(Action a){try{a();}catch(Exception e){Error(e);}}
 void Error(Exception e){MessageBox.Show(this,e.Message,"WORL-D",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
 void Tool(string s,Action a){var b=tools.Items.Add(s);b.Click+=(o,e)=>Safe(a);}
 ToolStripMenuItem M(string n){var m=new ToolStripMenuItem(n);menu.Items.Add(m);return m;}
 void Cmd(ToolStripMenuItem m,string name,Action a,Keys key=Keys.None,bool needs=true){commands.Add(new CommandEntry{Section=m.Text,Label=name,Shortcut=key,NeedsProject=needs,Execute=a});var i=new ToolStripMenuItem(name);i.ShortcutKeys=key;i.Click+=(s,e)=>Safe(()=>{if(!needs||book!=null)a();});m.DropDownItems.Add(i);m.DropDownOpening+=(s,e)=>i.Enabled=!needs||book!=null;}
 void AboutWorld(){
    using(var form=new AtlasWindow(Locale.T("Acerca de WORL-D"),Locale.T("Cerrar"))){
        var page=form.Section("WORL-D");
        AtlasUi.Add(page,AtlasUi.Title("WORL-D   "+Program.Revision,22));
        AtlasUi.Add(page,new Label{AutoSize=true,Text="Windows x64   /   GNU GPL v3   /   Salvador Renovell"});
        var info=AtlasUi.TextField(System.Diagnostics.FileVersionInfo.GetVersionInfo(Application.ExecutablePath).ProductVersion+
            "\r\n"+Application.ExecutablePath+"\r\nSHA-256   "+Model.Hash(Application.ExecutablePath),true);
        info.Height=140;info.ReadOnly=true;AtlasUi.Field(page,"Compilación",info);
        const string url="https://github.com/salvadorrenovell/WORL-D";
        AtlasUi.Add(page,Surface.Button("GitHub  ↗",()=>Safe(()=>System.Diagnostics.Process.Start(url))));
        form.SelectPage(0);form.Commit=()=>true;form.ShowDialog(this);
    }
 }
 void SetMenus(){var a=M(Locale.T("Archivo"));Cmd(a,Locale.T("Nueva novela…"),NewBook,Keys.Control|Keys.N,false);Cmd(a,Locale.T("Abrir proyecto…"),()=>Open(null),Keys.Control|Keys.O,false);Cmd(a,Locale.T("Volver a la biblioteca"),ReturnToLibrary,Keys.Control|Keys.Shift|Keys.E);Cmd(a,Locale.T("Guardar"),()=>Save(false),Keys.Control|Keys.S);Cmd(a,Locale.T("Guardar como…"),()=>Save(true),Keys.Control|Keys.Shift|Keys.S);Cmd(a,Locale.T("Guardar versión del proyecto…"),SaveProjectVersion);Cmd(a,Locale.T("Recuperar versión del proyecto…"),RecoverProjectVersion,Keys.None,false);Cmd(a,Locale.T("Guardar copia incremental…"),()=>Save(true,true));Cmd(a,Locale.T("Compilar libro…"),CompileBook);Cmd(a,Locale.T("Diseñador editorial…"),()=>DesignEdition(this));Cmd(a,Locale.T("Glosario…"),()=>EditGlossary(this));Cmd(a,Locale.T("Exportar manuscrito DOCX…"),()=>Export("docx"));Cmd(a,Locale.T("Exportar libro EPUB…"),ExportEpub);Cmd(a,Locale.T("Exportar manuscrito PDF…"),ExportPdf);Cmd(a,Locale.T("Exportar capítulos seleccionados…"),ExportSelectedChapters);Cmd(a,Locale.T("Exportar capítulo RTF…"),()=>Export("rtf"));Cmd(a,Locale.T("Exportar manuscrito TXT…"),()=>Export("txt"));Cmd(a,Locale.T("Importar manuscrito DOCX…"),ImportWord);Cmd(a,Locale.T("Importar capítulo RTF…"),ImportRtf);Cmd(a,Locale.T("Importar Markdown…"),ImportMarkdown);Cmd(a,Locale.T("Configurar página del libro…"),PageSetup);Cmd(a,Locale.T("Plantillas de interior…"),ChooseBookInterior);Cmd(a,Locale.T("Vista previa del libro…"),()=>PrintWork(true,true));Cmd(a,Locale.T("Imprimir libro…"),()=>PrintWork(false,true));Cmd(a,Locale.T("Vista previa del capítulo…"),()=>PrintWork(true,false));Cmd(a,Locale.T("Imprimir capítulo…"),()=>PrintWork(false,false),Keys.Control|Keys.P);Cmd(a,Locale.T("Salir"),Close,Keys.None,false);
 a=M(Locale.T("Saga"));Cmd(a,Locale.T("Nueva saga…"),NewSeries,Keys.None,false);
 Cmd(a,Locale.T("Crear saga"),MakeSeries);Cmd(a,Locale.T("Nuevo volumen"),AddVolume);
 Cmd(a,Locale.T("Buscar en la saga"),SearchSaga,Keys.Control|Keys.Alt|Keys.F);Cmd(a,Locale.T("Gestionar saga…"),EditVolume);Cmd(a,Locale.T("Organizar ventanas"),TileWindows);
 a=M(Locale.T("Ayuda"));Cmd(a,Locale.T("Acerca de WORL-D"),AboutWorld,Keys.None,false);
 a=M(Locale.T("Opciones"));Cmd(a,Locale.T("Idioma de la aplicación…"),ChangeLanguage,Keys.None,false);Cmd(a,Locale.T("Tema de la interfaz…"),AppearanceOptions,Keys.None,false);Cmd(a,Locale.T("Mostrar u ocultar panel de proyecto"),ToggleNavigator);
 a=M(Locale.T("Manuscrito"));Cmd(a,Locale.T("Ir a capítulo"),JumpToChapter,Keys.Control|Keys.J);Cmd(a,Locale.T("Taller narrativo"),()=>Workshop(false),Keys.Control|Keys.Shift|Keys.T);Cmd(a,Locale.T("Corcho de secuencias"),()=>Workshop(true));Cmd(a,Locale.T("Importar desde Scrivener…"),ImportScriv);Cmd(a,Locale.T("Ver capítulos"),()=>Switch("Manuscrito"));Cmd(a,Locale.T("Escaleta…"),OpenOutline,Keys.Control|Keys.Shift|Keys.O);Cmd(a,Locale.T("Corcho visual…"),OpenStoryBoard,Keys.Control|Keys.Shift|Keys.B);Cmd(a,Locale.T("Plantillas de estructura…"),ApplyStoryStructure);Cmd(a,Locale.T("Deshacer cambio de escaleta…"),UndoOutline);Cmd(a,Locale.T("Crear capítulo…"),()=>EditChapter(true));Cmd(a,Locale.T("Editar capítulo…"),()=>EditChapter(false));Cmd(a,Locale.T("Mover capítulo antes"),()=>MoveChapter(-1));Cmd(a,Locale.T("Mover capítulo después"),()=>MoveChapter(1));Cmd(a,Locale.T("Nota del capítulo…"),Note);Cmd(a,Locale.T("Comentarios de revisión…"),Comments);Cmd(a,Locale.T("Notas al pie…"),EditFootnotes);Cmd(a,Locale.T("Insertar imagen…"),InsertImage);Cmd(a,Locale.T("Ajustar imagen…"),ResizeImage);Cmd(a,Locale.T("Posición de imagen en DOCX…"),SetImageFloating);Cmd(a,Locale.T("Definir estilos de la novela…"),EditBookStyle);Cmd(a,Locale.T("Ortografía y revisión…"),SpellReview,Keys.F7);Cmd(a,Locale.T("Proponer corrección a la selección…"),SuggestEdit);Cmd(a,Locale.T("Aceptar o descartar propuestas…"),ReviewEdits);Cmd(a,Locale.T("Vincular ficha a este capítulo…"),LinkCurrentChapter);Cmd(a,Locale.T("Guardar copia del capítulo…"),Checkpoint);Cmd(a,Locale.T("Historial del capítulo…"),History);Cmd(a,Locale.T("Mostrar u ocultar inspector"),()=>OpenDrawer(!inspector.Visible),Keys.Control|Keys.Shift|Keys.I);Cmd(a,Locale.T("Modo foco"),ToggleFocus,Keys.F11);
 a=M(Locale.T("Edición"));Cmd(a,Locale.T("Pegar solo texto"),PastePlain,Keys.Control|Keys.Shift|Keys.V);Cmd(a,Locale.T("Buscar en toda la novela…"),SearchProject,Keys.Control|Keys.Shift|Keys.F);Cmd(a,Locale.T("Buscar…"),Find,Keys.Control|Keys.F);Cmd(a,Locale.T("Reemplazar…"),ReplaceMany,Keys.Control|Keys.H);Cmd(a,Locale.T("Reemplazar en toda la novela…"),()=>ReviewManuscriptReplacement(true,text.SelectedText));Cmd(a,Locale.T("Deshacer último cambio del manuscrito…"),UndoManuscriptReplacement);Cmd(a,Locale.T("Negrita"),()=>Style(FontStyle.Bold),Keys.Control|Keys.B);Cmd(a,Locale.T("Cursiva"),()=>Style(FontStyle.Italic),Keys.Control|Keys.I);Cmd(a,Locale.T("Subrayado"),()=>Style(FontStyle.Underline),Keys.Control|Keys.U);Cmd(a,Locale.T("Fuente…"),FontDialog);Cmd(a,Locale.T("Color…"),TextColor);Cmd(a,Locale.T("Deshacer"),()=>UndoEdit(false),Keys.Control|Keys.Z);Cmd(a,Locale.T("Rehacer"),()=>UndoEdit(true),Keys.Control|Keys.Y);
 a=M(Locale.T("Universo"));Cmd(a,Locale.T("Tabla de interactores…"),EntityTable);Cmd(a,Locale.T("Ver fichas"),()=>Switch("Universo"));Cmd(a,Locale.T("Crear ficha…"),()=>EditEntity(true));Cmd(a,Locale.T("Editar ficha…"),()=>EditEntity(false));Cmd(a,Locale.T("Eliminar ficha…"),DeleteEntry);Cmd(a,Locale.T("Recuperar última ficha eliminada…"),RestoreDeletedEntry);Cmd(a,Locale.T("Relacionar fichas…"),()=>Links(false));Cmd(a,Locale.T("Vincular capítulos…"),()=>Links(true));Cmd(a,Locale.T("Diseñar interactores"),()=>Switch("Tipos"));Cmd(a,Locale.T("Nuevo tipo…"),NewType);Cmd(a,Locale.T("Añadir campo…"),NewField);Cmd(a,Locale.T("Fusionar campos…"),MergeFields);Cmd(a,Locale.T("Deshacer último cambio de campos…"),UndoFieldMigration);Cmd(a,Locale.T("Mapa de vínculos"),()=>Switch("Mapa"));
 a=M(Locale.T("Cronología"));Cmd(a,Locale.T("Ver acontecimientos"),()=>Switch("Cronología"));Cmd(a,Locale.T("Añadir acontecimiento…"),()=>EditEvent(true));Cmd(a,Locale.T("Editar acontecimiento…"),()=>EditEvent(false));Cmd(a,Locale.T("Declarar regla de continuidad…"),EditContinuityRule);Cmd(a,Locale.T("Revisar continuidad…"),()=>ReviewContinuity(false));}
 void Switch(string v){if(v=="Universo"&&view!="Universo")ResetFilter();Sync();view=v;if(v!="Manuscrito")fullscreen=false;RefreshView();}
 void ChangeLanguage(){
    string language=Locale.Choose(this,false);
    if(language==null||language==Locale.Code)return;
    Locale.Save(language);
    MessageBox.Show(this,Locale.T("El idioma se aplicará cuando vuelvas a abrir WORL-D."),"WORL-D");
 }
 void Sync(){if(!bodyDirty||chapter==null)return;var now=text.Text;var before=Draft.Text(chapter);
    Draft.Track(book,Draft.Count(now)-Draft.Count(before),DateTime.Now);
    chapter["nativeRtf"]=text.Rtf;chapter["html"]=Model.Html(now);bodyDirty=false;}
 void LoadText(){mute=true;try{text.Clear();if(chapter!=null){var r=S(chapter,"nativeRtf");if(r.StartsWith(@"{\rtf",StringComparison.Ordinal)){try{text.Rtf=r;}catch(ArgumentException){text.Text=Model.Plain(S(chapter,"html"));}}else text.Text=Model.Plain(S(chapter,"html"));}text.ClearUndo();roleText=text.Text;bodyDirty=false;}finally{mute=false;}}
 System.Threading.Tasks.Task recoveryWrite;
 long editRevision,recoveryRevision;
 void Changed(){Changed(false);}
 void Changed(bool bodyOnly){
    bool firstEdit=!dirty;
    dirty=true;editRevision++;ShareChanges(bodyOnly);
    if(drawerMode!=null&&inspector.Visible&&(drawerMode.SelectedIndex==3||drawerMode.SelectedIndex==0)){inspectorIdle.Stop();inspectorIdle.Start();}
    if(parentStudio==null&&path!=null&&!recovery.Enabled)recovery.Start();
    if(firstEdit||!bodyOnly)UpdateStatus();
 }
 void WriteRecovery(){
    recovery.Stop();
    if(!dirty||path==null)return;
    if(recoveryWrite!=null&&!recoveryWrite.IsCompleted){recovery.Start();return;}
    try{
        DrainRecovery();
        if(recoveryRevision==editRevision)return;
        recoveryWrite=ProjectStorage.CaptureRecovery(Snapshot(),path,hash);recoveryRevision=editRevision;
        recovery.Start();
    }catch(Exception ex){
        status.Text=Locale.F("Copia de recuperación pendiente · {0}", ex.Message);
        recovery.Start();
    }
 }
 void DrainRecovery(){
    var pending=recoveryWrite;
    if(pending==null)return;
    recoveryWrite=null;
    try{pending.GetAwaiter().GetResult();}
    catch{recoveryRevision=-1;throw;}
 }
 void DrainBeforeTransition(){
    try{DrainRecovery();}
    catch(Exception ex){status.Text=Locale.F("Copia de recuperación pendiente · {0}", ex.Message);}
 }
 void UpdateStatus(){if(quickSave!=null)quickSave.Enabled=book!=null&&dirty;Text=book==null?"WORL-D":(dirty?"* ":"")+S(book,"name")+(saga==null?"":"   /   "+saga.Title)+" — WORL-D";status.Text=book==null?Locale.T("WORL-D Escritorio"):Locale.T(view)+"    ·    "+Locale.T(dirty?"Cambios pendientes":"Guardado")+"    ·    "+Locale.F("{0} capítulos",A(book,"chapters").Count)+"    ·    "+Locale.F("{0} fichas",A(book,"entries").Count);}
 string ChoosePath(bool save,string filter,string def){using(FileDialog f=save?(FileDialog)new SaveFileDialog{OverwritePrompt=true}:new OpenFileDialog{CheckFileExists=true}){f.Filter=filter;f.DefaultExt=def;f.AddExtension=true;return f.ShowDialog(this)==DialogResult.OK?Path.GetFullPath(f.FileName):null;}}
 const string World="Proyecto WORL-D (*.world)|*.world|Todos los archivos (*.*)|*.*";
 bool Same(string p){return String.Equals(path,p,StringComparison.OrdinalIgnoreCase);}
 void ProtectProjectFiles(string destination){
    if(path==null)return;
    foreach(var suffix in ProjectStorage.Sidecars)
        if(String.Equals(path+suffix,destination,StringComparison.OrdinalIgnoreCase))
            throw new IOException(Locale.T("Este archivo pertenece al respaldo o al bloqueo del proyecto. Elige otro nombre."));
 }
 bool LeaveBook(){if(!dirty)return true;var r=MessageBox.Show(this,Locale.T("¿Guardar los cambios antes de continuar?"),"WORL-D",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);if(r==DialogResult.Yes)return Save(false);return r==DialogResult.No;}
 void Adopt(D incoming,string file,FileStream hold,string digest,bool recovered,bool protectedBackup){
    string previous=path;
    bool discarded=dirty&&!Same(file);
    var oldLease=lease;
    incoming.Remove(ProjectStorage.RecoveryBaseKey);
    var openedSeries=S(incoming,"version")=="2"?SagaDocument.Read(incoming):null;
    EndSeries();saga=openedSeries;
    if(saga!=null)incoming=saga.Current;
    chapterSelections.Clear();indexedSearchBook=null;projectSearch=null;searchPreparation=null;currentEvent=null;continuityIndex=null;continuityBook=null;undoRelation=null;lastFieldBatch=null;globalGraph=false;book=incoming;path=file;hash=digest;lease=hold;preserveBackup=protectedBackup;
    chapter=Model.Rows(book,"chapters").FirstOrDefault(c=>S(c,"id")==S(book,"active"))
        ??Model.Rows(book,"chapters").FirstOrDefault();
    entity=Model.Rows(book,"entries").FirstOrDefault(r=>!Model.IsArchived(r));ResetFilter();node=null;dirty=bodyDirty=false;
    fullscreen=false;view="Manuscrito";recovery.Stop();recoveryRevision=editRevision;
    if(discarded)ProjectStorage.ClearRecovery(previous);
    if(oldLease!=null&&oldLease!=hold)oldLease.Dispose();
    LoadText();BuildVolumeBar();RefreshView();
    Remember(file);if(recovered)Changed();
 }
 void NewBook(){if(parentStudio!=null){RootStudio.NewBook();return;}CreateDocument(null);}
 void CreateDocument(string seriesName){
    var name=Input.Ask(this,seriesName==null?Locale.T("Nueva novela"):seriesName+"  /  01",Locale.T("Título de la novela"),"");if(String.IsNullOrWhiteSpace(name))return;
    string file=ChoosePath(true,World,"world");if(file==null)return;
    ProtectProjectFiles(file);if(Same(file))throw new IOException(Locale.T("Elige otro archivo para la nueva novela."));
    if(!LeaveBook())return;
    DrainBeforeTransition();
    FileStream hold=null;
    try{
        var incoming=Model.New(name);
        if(seriesName!=null)incoming=SagaDocument.Start(seriesName,incoming).Pack();
        byte[] snapshot=ProjectStorage.PrepareCommit(incoming);
        string digest=SavingOnWorker(()=>{
            hold=ProjectStorage.AcquireLease(file);
            string expected=ProjectStorage.HashIfPresent(file);
            string saved=ProjectStorage.CommitPrepared(snapshot,file,expected,IsReadableProject(file));
            ProjectStorage.ClearRecovery(file);
            return saved;
        });
        Adopt(incoming,file,hold,digest,false,false);
    }
    finally{if(hold!=null&&hold!=lease)hold.Dispose();}
 }
 static bool IsReadableProject(string file){
    D ignored;string digest,reason;
    return ProjectStorage.TryLoad(file,out ignored,out digest,out reason,true);
 }
 void Open(string given){
    if(parentStudio!=null){RootStudio.Open(given);return;}
    string file=given==null?ChoosePath(false,World,"world"):Path.GetFullPath(given);if(file==null)return;
    if(!LeaveBook())return;
    DrainBeforeTransition();
    bool discardHere=Same(file)&&dirty;
    var hold=Same(file)?lease:ProjectStorage.AcquireLease(file);
    try{
        D main;string digest,reason;bool valid=ProjectStorage.TryLoad(file,out main,out digest,out reason,true);
        D incoming=main;bool recovered=false;
        if(!valid){
            string originalDigest=ProjectStorage.HashIfPresent(file);
            var options=new List<Item>();
            foreach(string suffix in new[]{ProjectStorage.RecoverySuffix,ProjectStorage.BackupSuffix,ProjectStorage.OlderBackupSuffix}){
                D copy;string ignored,why;
                if(ProjectStorage.TryLoad(file+suffix,out copy,out ignored,out why))
                    options.Add(new Item(copy,(suffix==ProjectStorage.RecoverySuffix?"Recuperación automática":suffix==ProjectStorage.BackupSuffix?"Guardado anterior":"Segundo guardado anterior")+" · "+
                        S(copy,"name")+" · "+File.GetLastWriteTime(file+suffix).ToString("g")));
            }
            if(options.Count==0)throw new InvalidDataException(Locale.F("No se pudo abrir la novela ni sus copias. {0}", reason));
            var pick=Input.Pick(this,"Archivo principal ilegible · Elegir una copia",options);
            if(pick==null)return;
            incoming=pick.Data;digest=originalDigest;recovered=true;
        }else if(!discardHere&&File.Exists(file+ProjectStorage.RecoverySuffix)){
            D copy;string ignored,why;
            if(ProjectStorage.TryLoad(file+ProjectStorage.RecoverySuffix,out copy,out ignored,out why)&&S(copy,"id")==S(main,"id")&&ProjectStorage.HasDifferentContent(copy,main)){
                string baseHash=S(copy,ProjectStorage.RecoveryBaseKey);
                string prompt=baseHash!=""&&baseHash!=digest
                    ?"La copia automática parte de una edición distinta al archivo actual. ¿Abrir la copia en vez del archivo guardado?"
                    :"Existe una copia automática de esta novela. ¿Abrirla?";
                var answer=MessageBox.Show(this,prompt,Locale.T("Recuperar novela"),MessageBoxButtons.YesNoCancel);
                if(answer==DialogResult.Cancel)return;
                if(answer==DialogResult.Yes){incoming=copy;recovered=true;}
            }
        }
        Adopt(incoming,file,hold,digest,recovered,!valid);
        if(discardHere&&!recovered)ProjectStorage.ClearRecovery(file);
    }finally{if(hold!=lease)hold.Dispose();}
 }
 bool Save(bool asNew,bool incremental=false){
    if(parentStudio!=null)return RootStudio.Save(asNew,incremental);
    Sync();string file=asNew?ChoosePath(true,World,"world"):path;if(file==null)return false;
    ProtectProjectFiles(file);bool same=Same(file);
    if(incremental&&same)throw new IOException(Locale.T("Elige otro nombre para crear la copia incremental."));
    var mediaKeys=same?new string[0]:ProjectMedia.Keys(AllChapters());
    var pending=recoveryWrite;
    recovery.Stop();
    FileStream hold=same?lease:null;
    try{
        byte[] snapshot=ProjectStorage.PrepareCommit(Snapshot());
        string previous=path,capturedHash=hash;
        bool protect=preserveBackup;
        bool backupPending=false;
        string digest=SavingOnWorker(()=>{
            if(pending!=null){
                try{pending.GetAwaiter().GetResult();}catch(Exception){/* The explicit save writes a fresh snapshot. */}
            }
            if(!same){hold=ProjectStorage.AcquireLease(file);ProjectMedia.Transfer(mediaKeys,previous,file);}
            string expected=same?capturedHash:ProjectStorage.HashIfPresent(file);
            bool rotate=same?!protect:IsReadableProject(file);
            bool useIncremental=incremental||(same&&!protect&&RecoveryJournal.IsJournal(file));
            Action delayed=()=>backupPending=true;
            string saved=useIncremental
                ?ProjectStorage.CommitIncremental(snapshot,file,expected,rotate,backupDelayed:delayed)
                :ProjectStorage.CommitPrepared(snapshot,file,expected,rotate,backupDelayed:delayed);
            ProjectStorage.ClearRecovery(previous);
            if(!same)ProjectStorage.ClearRecovery(file);
            return saved;
        });
        recoveryWrite=null;
        var previousLease=lease;
        path=file;hash=digest;lease=hold;dirty=false;preserveBackup=false;recovery.Stop();
        if(previousLease!=null&&previousLease!=hold)previousLease.Dispose();
        foreach(var other in companions){other.path=path;other.dirty=false;other.UpdateStatus();}
        if(!same)Remember(file);else if(saga!=null)RecordLibraryProject(file);UpdateStatus();
        if(backupPending)status.Text+=Locale.T(" · Respaldo anterior conservado en un archivo de rescate junto al proyecto.");
        return true;
    }catch(ProjectConflictException conflict){
        MessageBox.Show(this,conflict.Message,Locale.T("Guardar novela"));
        return false;
    }finally{
        if(hold!=null&&hold!=lease)hold.Dispose();
        if(dirty&&path!=null)recovery.Start();
    }
 }
 string SavingOnWorker(Func<string> write){
    using(var form=new Form{Text=Locale.T("Guardando novela"),FormBorderStyle=FormBorderStyle.FixedDialog,ClientSize=new Size(370,94),
        StartPosition=FormStartPosition.CenterParent,ControlBox=false,ShowInTaskbar=false,BackColor=Surface.Mist,Padding=new Padding(16)}){
        var caption=new Label{Text=Locale.T("Confirmando el archivo y sus respaldos…"),Dock=DockStyle.Fill};
        var progress=new ProgressBar{Dock=DockStyle.Bottom,Style=ProgressBarStyle.Marquee,Height=12};
        form.Controls.Add(caption);form.Controls.Add(progress);
        bool done=false;Exception failure=null;string digest=null;
        form.FormClosing+=(sender,args)=>args.Cancel=!done;
        form.Shown+=async (sender,args)=>{
            try{digest=await System.Threading.Tasks.Task.Run(write);}
            catch(Exception error){failure=error;}
            finally{done=true;form.Close();}
        };
        form.ShowDialog(this);
        if(failure!=null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        return digest;
    }
 }
 void Export(string kind){Sync();if(kind=="rtf"&&chapter==null)return;
 if(kind!="docx"&&(kind=="rtf"?Footnotes.Read(chapter).Count>0:Model.Rows(book,"chapters").Any(c=>Footnotes.Read(c).Count>0))&&
    MessageBox.Show(this,Locale.T("Este formato omite las notas al pie. ¿Continuar con la exportación?"),Locale.T("Exportar manuscrito"),MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
 string p=ChoosePath(true,kind.ToUpperInvariant()+" (*."+kind+")|*."+kind,kind);if(p==null)return;ProtectProjectFiles(p);if(Same(p))throw new IOException(Locale.T("Selecciona un archivo de exportación distinto del proyecto."));if(kind=="docx"){var copy=new D(book);copy["chapters"]=PublicationNodes(book).Cast<object>().ToList();Model.Docx(copy,p);}else if(kind=="rtf")Model.Atomic(p,t=>text.SaveFile(t,RichTextBoxStreamType.RichText),false);else Model.Atomic(p,t=>File.WriteAllText(t,String.Join("\r\n\r\n",PublicationNodes(book).Select(c=>S(c,"title")+"\r\n\r\n"+ManuscriptTables.Plain(Model.Plain(S(c,"html"))).Replace(ManuscriptImage.Marker.ToString(),"[Imagen]"))),Encoding.UTF8),false);}
 readonly Dictionary<string,Tuple<int,int>> chapterSelections=new Dictionary<string,Tuple<int,int>>(StringComparer.Ordinal);
 void ExportSelectedChapters(){
    Sync();var chapters=Model.Rows(book,"chapters").ToList();if(chapters.Count==0)return;
    using(var form=new AtlasWindow(Locale.T("Exportar capítulos a DOCX"),Locale.T("Elegir destino"))){
        var options=new LinkChoices(form.Section("Capítulos en orden del relato"),chapters,new L(),"capítulos",()=>form.Modified=true);
        var selected=new List<D>();form.SelectPage(0);
        form.Commit=()=>{
            var ids=new HashSet<string>(options.Result(new L()).Cast<string>(),StringComparer.Ordinal);
            selected=chapters.Where(c=>ids.Contains(S(c,"id"))).ToList();
            if(selected.Count>0)return true;
            form.Feedback.Text=Locale.T("Marca al menos un capítulo.");return false;
        };
        if(form.ShowDialog(this)!=DialogResult.OK)return;
        ExportWordSelection(selected);
    }
 }
 void ExportWordSelection(IEnumerable<D> selected){ExportWordSelection(selected,book);}
 void ExportWordSelection(IEnumerable<D> selected,D book){
    string destination=ChoosePath(true,"Documento Word (*.docx)|*.docx","docx");
    if(destination==null)return;ProtectProjectFiles(destination);
    if(Same(destination))throw new IOException(Locale.T("Selecciona un archivo de exportación distinto del proyecto."));
    var copy=new D(book);copy["chapters"]=selected.Cast<object>().ToList();
    Model.Docx(copy,destination);
 }
 void SetChapter(D next){
    if(chapter==next)return;
    Sync();
    if(chapter!=null)chapterSelections[S(chapter,"id")]=Tuple.Create(text.SelectionStart,text.SelectionLength);
    chapter=next;
    if(next!=null)book["active"]=S(next,"id");
    LoadText();
    Tuple<int,int> selection;
    if(next!=null&&chapterSelections.TryGetValue(S(next,"id"),out selection)){
        int start=Math.Min(selection.Item1,text.TextLength);
        text.Select(start,Math.Min(selection.Item2,text.TextLength-start));
    }
 }

 void SelectNav(){var i=nav.SelectedItem as Item;if(i==null)return;if(view=="Manuscrito")SetChapter(i.Data);else if(view=="Universo")entity=i.Data;else if(view=="Mapa")node=i.Data;else if(view=="Cronología")currentEvent=i.Data;DrawPage();}
 void RefreshView(){if(book==null)UpdateChrome();welcome.Visible=book==null;work.Visible=book!=null;UpdateStatus();if(book==null)return;mute=true;var prev=nav.SelectedItem as Item;nav.Items.Clear();IEnumerable<Item> items;if(view=="Tipos")items=A(book,"cats").Cast<L>().Select(t=>new Item(null,(string)t[0],Locale.T((string)t[0])));else {IEnumerable<D> r=view=="Mapa"?ProjectGraph().Nodes:view=="Cronología"?Continuity.OrderedEvents(book,chronologyStoryOrder):Model.Rows(book,view=="Manuscrito"?"chapters":view=="Universo"?"entries":"events");if(view=="Universo")r=r.Where(MatchesUniverseFilter);items=r.Select(x=>new Item(x,view=="Universo"?EntryListLabel(x):view=="Mapa"?ProjectGraph().Label(S(x,"id"))+" · "+ShortNodeId(x):Model.Name(x)));}var current=view=="Manuscrito"?chapter:view=="Universo"?entity:view=="Mapa"?node:view=="Cronología"?currentEvent:null;foreach(var i in items){int ix=nav.Items.Add(i);if((current!=null&&current==i.Data)||(current==null&&prev!=null&&i.Text==prev.Text))nav.SelectedIndex=ix;}if(nav.SelectedIndex<0&&nav.Items.Count>0)nav.SelectedIndex=0;mute=false;var sel=nav.SelectedItem as Item;if(view=="Mapa"&&sel!=null)node=sel.Data;if(view=="Universo")entity=sel==null?null:sel.Data;if(view=="Cronología")currentEvent=sel==null?null:sel.Data;DrawPage();}
 void Detail(string key,string value,object tag){var item=new ListViewItem(key);item.SubItems.Add(value??"");item.Tag=tag;details.Items.Add(item);}
 void DrawPage(){if(book==null)return;dossier.Visible=false;tools.BeginGroups();try{details.Items.Clear();details.Groups.Clear();empty.Visible=false;text.Visible=view=="Manuscrito"&&chapter!=null;graph.Visible=view=="Mapa";details.Visible=view!="Mapa"&&(view!="Manuscrito"||chapter==null);head.Text=view;var sel=nav.SelectedItem as Item;
 if(view=="Manuscrito"){head.Text=chapter==null?Locale.T("Manuscrito vacío"):S(chapter,"title");if(chapter!=null){WritingTools();}}
 if(view=="Universo"){
    tools.GroupNamed("Universo");Tool(Locale.T("Nueva ficha"),()=>EditEntity(true));Tool(Locale.T("Comparar en tabla"),EntityTable);
    if(EntryDeletion.Last(book)!=null)Tool(Locale.T("Recuperar ficha…"),RestoreDeletedEntry);
    if(entity!=null){
        var commands=new List<Tuple<string,Action>>();
        if(!InteractorTypes.IsArchived(book,S(entity,"cat")))commands.Add(Choice("Duplicar…",DuplicateEntry));
        commands.Add(Choice("Fusionar ficha…",()=>MergeEntries(entity)));
        commands.Add(Choice(Model.IsArchived(entity)?"Restaurar ficha":"Archivar ficha",ToggleEntryArchive));
        commands.Add(Choice("Eliminar ficha…",DeleteEntry));
        Drop("Ficha",commands.ToArray());
        tools.GroupNamed("Conexiones");Tool(Locale.T("Fichas vinculadas"),()=>Links(false));Tool(Locale.T("Capítulos"),()=>Links(true));Tool(Locale.T("Relaciones tipadas…"),()=>ManageRelations(entity));
        head.Text=Model.Name(entity);ReadDossier(head.Text,S(entity,"cat")+(Model.IsArchived(entity)?" · Archivada":""),S(entity,"desc"),NarrativeFacts(entity),()=>EditEntity(false));}
 }
 if(view=="Tipos"){tools.GroupNamed("Diseño");Tool(Locale.T("Crear tipo"),NewType);
    if(sel!=null&&MergeableFields(sel.Text).Skip(1).Any())Tool(Locale.T("Fusionar campos…"),MergeFields);
    if(sel!=null&&Model.Schema(book,sel.Text).Cast<D>().Any(field=>FieldMigration.Supports(S(field,"kind"))))
        Tool(Locale.T("Eliminar campo…"),()=>DeleteSchemaField(sel.Text));
    if(FieldMigration.HasUndo(book))Tool(Locale.T("Deshacer cambio de campos…"),UndoFieldMigration);
    if(sel!=null){
        string selected=sel.Text;
        bool archived=InteractorTypes.IsArchived(book,selected);
        Tool(Locale.T("Duplicar estructura…"),()=>DesignType(true,selected));
        tools.GroupNamed("Ciclo del tipo");
        Tool(Locale.T("Renombrar…"),()=>RenameInteractorType(selected));
        Tool(archived?Locale.T("Reactivar tipo"):Locale.T("Archivar tipo"),()=>ToggleInteractorType(selected));
        Tool(Locale.T("Eliminar tipo…"),()=>DeleteInteractorType(selected));
        head.Text=selected;
        var schema=Model.Schema(book,selected).Cast<D>().GroupBy(f=>S(f,"group"));
        ReadDossier(selected,archived?"Tipo archivado":"Tipo de interactor",
            archived?"Las fichas existentes se pueden consultar y editar. Reactiva el tipo para crear fichas nuevas.":"",
            schema.Select(g=>new KeyValuePair<string,string>(g.Key,String.Join("   ·   ",g.Select(f=>S(f,"label")+
                (Model.IsArchived(f)?" (archivado)":""))))),()=>DesignType(false));
    }
    if(InteractorTypes.LastDeletedName(book)!="")Tool(Locale.T("Recuperar último tipo"),RestoreInteractorType);
 }
 if(view=="Cronología"){
    tools.GroupNamed("Cronología");Tool(Locale.T("Línea temporal"),VisualTimeline);Tool(Locale.T("Crear acontecimiento"),()=>EditEvent(true));
    Drop(chronologyStoryOrder?"Orden del relato":"Tiempo diegético",Choice("Orden del relato",()=>ChangeChronologyOrder(true)),
        Choice("Tiempo diegético",()=>ChangeChronologyOrder(false)));
    tools.GroupNamed("Continuidad");Tool(Locale.T("Declarar regla…"),EditContinuityRule);Tool(Locale.T("Revisar continuidad…"),()=>ReviewContinuity(false));
    if(sel!=null){
        head.Text=Model.Name(sel.Data);var c=AllChapters().FirstOrDefault(x=>S(x,"id")==S(sel.Data,"chapter"));
        var facts=new List<KeyValuePair<string,string>>{new KeyValuePair<string,string>("Tiempo diegético",Continuity.DescribeTime(sel.Data))};
        if(c!=null)facts.Add(new KeyValuePair<string,string>("Capítulo del relato",ChapterLabel(c)));
        foreach(string key in new[]{"declaredState","stateValue","perspective","factSource"}){
            string value=S(sel.Data,key);if(value!="")facts.Add(new KeyValuePair<string,string>(
                key=="declaredState"?"Estado declarado":key=="stateValue"?"Valor":key=="perspective"?"Perspectiva":"Fuente",value));
        }
        foreach(var state in Continuity.ExtraStates(sel.Data)){
            facts.Add(new KeyValuePair<string,string>(S(state,"name"),String.Join(Environment.NewLine,new[]{
                S(state,"value"),S(state,"perspective")==""?"":"Perspectiva · "+S(state,"perspective"),
                S(state,"source")==""?"":"Fuente · "+S(state,"source")}.Where(part=>part!=""))));
        }
        var index=ProjectGraph();
        if(S(sel.Data,"place")!="")facts.Add(new KeyValuePair<string,string>("Lugar",index.Label(S(sel.Data,"place"))));
        if(sel.Data.ContainsKey("participants"))facts.Add(new KeyValuePair<string,string>("Participantes",
            String.Join(Environment.NewLine,A(sel.Data,"participants").Cast<string>().Select(index.Label))));
        ReadDossier(head.Text,"Acontecimiento   ·   "+S(sel.Data,"when"),S(sel.Data,"desc"),facts,()=>EditEvent(false));
    }
 }
 if(view=="Mapa")DrawGraph();
 }finally{tools.FinishGroups();}UpdateStudioNavigation();RefreshDesk();UpdateChrome();}
 void EditChapter(bool fresh){if(!fresh&&chapter==null)return;using(var f=new Input(fresh?Locale.T("Crear capítulo"):Locale.T("Editar capítulo"))){f.Add("Título",fresh?"":S(chapter,"title"));f.Add("Acto o parte",fresh?"":S(chapter,"act"));f.Add("Estado",fresh?"Borrador":S(chapter,"state"));if(f.ShowDialog(this)!=DialogResult.OK||f.Get("Título")=="")return;var c=fresh?Model.Chapter(f.Get("Título"),f.Get("Acto o parte")):chapter;c["title"]=f.Get("Título");c["act"]=f.Get("Acto o parte");c["state"]=f.Get("Estado");if(fresh)A(book,"chapters").Add(c);SetChapter(c);Switch("Manuscrito");Changed();text.Focus();}}
 void MoveChapter(int delta){
    if(book==null||chapter==null)return;
    if(Model.Rows(book,"chapters").Any(n=>Draft.Parent(n)!="")){Sync();Draft.Step(book,chapter,delta);Changed();RefreshView();return;}
    var outline=new ChapterOutline(book);
    var current=outline.Rows.FirstOrDefault(row=>row.Record==chapter);
    if(current==null)return;
    outline.MoveTo(current,outline.Position(current)+delta);
    if(!outline.HasChanges)return;
    Sync();outline.Apply();Changed();RefreshView();
 }
 TextBox InspectorEditingBox(){return new[]{noteBox,synopsisBox,referenceFilter}.FirstOrDefault(b=>b!=null&&b.Focused);}
 void PastePlain(){
    if(chapter==null||view!="Manuscrito"||!Clipboard.ContainsText(TextDataFormat.UnicodeText))return;
    var local=InspectorEditingBox();if(local!=null)local.SelectedText=Clipboard.GetText(TextDataFormat.UnicodeText);
    else{text.SelectedText=Clipboard.GetText(TextDataFormat.UnicodeText);text.Focus();}
 }
 void UndoEdit(bool redo){
    var local=InspectorEditingBox();if(local!=null){if(!redo&&local.CanUndo)local.Undo();return;}
    if(chapter==null||view!="Manuscrito")return;
    if(redo){if(!text.CanRedo)return;text.Redo();}else{if(!text.CanUndo)return;text.Undo();}
    bodyDirty=true;Changed();desk.InvalidateBreaks();FormatState();
 }
 void Style(FontStyle s){FormatChange(()=>NativeType.Toggle(text,s));}
 void Align(HorizontalAlignment a){FormatChange(()=>text.SelectionAlignment=a);}
 void FontDialog(){if(!text.Visible)return;using(var f=new FontDialog{Font=text.SelectionFont??text.Font,FontMustExist=true})if(f.ShowDialog(this)==DialogResult.OK){text.SelectionFont=f.Font;bodyDirty=true;Changed();}}
 void TextColor(){if(!text.Visible)return;using(var f=new ColorDialog())if(f.ShowDialog(this)==DialogResult.OK){text.SelectionColor=f.Color;bodyDirty=true;Changed();}}
 void Find(){
    if(chapter==null)return;
    Switch("Manuscrito");
    using(var form=new Input(Locale.T("Buscar en el capítulo"))){
        form.Add("Buscar",text.SelectedText);
        if(form.ShowDialog(this)!=DialogResult.OK)return;
        string query=form.Raw("Buscar");
        if(query.Length==0)return;
        string body=text.Text;
        int offset=body.IndexOf(query,Math.Min(body.Length,text.SelectionStart+text.SelectionLength),StringComparison.OrdinalIgnoreCase);
        if(offset<0)offset=body.IndexOf(query,StringComparison.OrdinalIgnoreCase);
        if(offset<0){MessageBox.Show(this,Locale.T("No se encontraron coincidencias."));return;}
        text.Select(offset,query.Length);text.Focus();text.ScrollToCaret();
    }
 }
 void Note(){if(chapter==null)return;var v=Input.Ask(this,"Nota del capítulo",S(chapter,"title"),S(chapter,"note"),true);if(v!=null){chapter["note"]=v;Changed();RefreshInspector();}}
 void Comments(){
    if(chapter==null)return;
    var comments=A(chapter,"comments");var choices=new List<Item>{new Item(null,Locale.T("+ Añadir comentario"))};
    choices.AddRange(comments.Cast<D>().Select(c=>new Item(c,(String.Equals(S(c,"done"),"true",StringComparison.OrdinalIgnoreCase)?"[Resuelto] ":"[Abierto] ")+S(c,"text"))));
    var chosen=Input.Pick(this,"Comentarios del capítulo",choices);
    if(chosen==null)return;
    if(chosen.Data==null){
        int start=text.SelectionStart;
        string quote=text.SelectedText,source=text.Text;
        var body=Input.Ask(this,"Comentario",quote.Length>0?Locale.T("Comentario sobre la selección"):Locale.T("Comentario sobre el capítulo"),"",true);
        if(String.IsNullOrEmpty(body))return;
        var record=Model.Obj("id",Model.Id(),"text",body,"quote",quote,"done",false,
            "author",Environment.UserName,"createdUtc",DateTime.UtcNow.ToString("o"));
        if(quote.Length>0){
            int end=start+quote.Length;
            record["left"]=source.Substring(Math.Max(0,start-48),Math.Min(48,start));
            record["right"]=source.Substring(end,Math.Min(48,source.Length-end));
        }
        comments.Add(record);Changed();return;
    }
    EditComment(chosen.Data);
 }

 void EditComment(D comment,SearchHit hit=null){
    using(var form=new Input(Locale.T("Comentario del capítulo"))){
        if(hit==null)form.AddInfo(Locale.T("Texto"),S(comment,"text"));
        else{form.Add("Texto",S(comment,"text"),true);form.ShowMatch("Texto",hit,true);}
        form.AddInfo(Locale.T("Pasaje"),S(comment,"quote"));
        if(S(comment,"author")!="")form.AddInfo(Locale.T("Autor local"),S(comment,"author"));
        var actions=new List<string>{"Cambiar estado"};
        if(comment.ContainsKey("left")&&S(comment,"quote")!="")actions.Add("Ir al pasaje");
        form.Options("Acción",actions,actions[0]);
        if(form.ShowDialog(this)!=DialogResult.OK)return;
        if(form.Get("Acción")=="Ir al pasaje"){
            var anchor=new D(comment);anchor["before"]=S(comment,"quote");
            int offset=LocateProposal(text.Text,anchor);
            if(offset<0){MessageBox.Show(this,Locale.T("El pasaje ha cambiado o su ubicación es ambigua. El comentario se conserva."));return;}
            text.Select(offset,S(comment,"quote").Length);text.Focus();text.ScrollToCaret();desk.Schedule(false);return;
        }
        comment["done"]=!String.Equals(S(comment,"done"),"true",StringComparison.OrdinalIgnoreCase);
        comment["changedUtc"]=DateTime.UtcNow.ToString("o");
        Changed();
    }
 }

 void EditFootnotes(){
    if(chapter==null||view!="Manuscrito")return;
    string source=text.Text;int start=text.SelectionStart,length=text.SelectionLength;
    var notes=Footnotes.Read(chapter);
    var choices=new List<Item>{new Item(null,Locale.T("+ Añadir nota en la selección o el cursor"))};
    foreach(var item in notes){
        string body=S(item,"body");
        string preview=body.Split('\n')[0].TrimEnd('\r');
        choices.Add(new Item(item,(Footnotes.Locate(source,item)<0?"[Revisar anclaje] ":"")+preview));
    }
    var selected=Input.Pick(this,"Notas al pie",choices);
    if(selected==null)return;
    var note=selected.Data;
    if(note==null){
        string body=Input.Ask(this,"Añadir nota al pie",Locale.T("Texto de la nota"),"",true);
        if(String.IsNullOrWhiteSpace(body))return;
        A(chapter,Footnotes.Key).Add(Footnotes.Create(body,source,start,length));Changed();return;
    }
    EditFootnote(note);
 }
 void EditFootnote(D note,SearchHit hit=null){
    string source=text.Text;int start=text.SelectionStart,length=text.SelectionLength;
    int anchor=Footnotes.Locate(source,note);
    const string edit="Guardar texto", jump="Ir al pasaje", connect="Volver a anclar", delete="Quitar nota";
    using(var form=new Input(Locale.T("Editar nota al pie"))){
        form.Add("Texto de la nota",S(note,"body"),true);
        if(hit!=null)form.ShowMatch("Texto de la nota",hit);
        form.AddInfo(Locale.T("Pasaje"),S(note,"quote"));
        form.AddInfo(Locale.T("Anclaje"),anchor<0?Locale.T("Hace falta elegir de nuevo el pasaje o el cursor."):Locale.T("Localizado."));
        var actions=new List<string>{edit,connect,delete};
        if(anchor>=0)actions.Insert(1,jump);
        form.Options("Acción",actions,actions[0]);
        if(form.ShowDialog(this)!=DialogResult.OK)return;
        string action=form.Get("Acción");
        if(action==jump){
            text.Select(anchor,S(note,"quote").Length);text.Focus();text.ScrollToCaret();desk.Schedule(false);return;
        }
        if(action==delete){
            if(MessageBox.Show(this,Locale.T("¿Quitar esta nota al pie?"),Locale.T("Notas al pie"),MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
            Take("Antes de quitar una nota al pie");A(chapter,Footnotes.Key).Remove(note);
        }else{
            string body=form.Raw("Texto de la nota");
            if(String.IsNullOrWhiteSpace(body))throw new InvalidDataException(Locale.T("La nota al pie necesita texto."));
            if(action==connect)Footnotes.Anchor(note,source,start,length);
            note["body"]=body;
        }
        Changed();
    }
 }
 void LinkCurrentChapter(){ManageChapterLinks();}
 void Take(string name){Sync();var l=A(chapter,"revisions");l.Add(Model.Obj("id",Model.Id(),"time",(long)(DateTime.UtcNow-new DateTime(1970,1,1)).TotalMilliseconds,"label",name,"date",DateTime.Now.ToString("yyyy-MM-dd HH:mm"),"title",S(chapter,"title"),"html",S(chapter,"html"),"nativeRtf",text.Rtf,"roles",chapter.ContainsKey("roles")?new L(A(chapter,"roles")):new L(),
        Footnotes.Key,Footnotes.Read(chapter).Select(note=>(object)new D(note)).ToList()));while(l.Count>40){int drop=l.FindIndex(v=>S(v as D,"frame")=="");if(drop<0||drop==l.Count-1)break;l.RemoveAt(drop);}Changed();}
 void Checkpoint(){if(chapter==null)return;var name=Input.Ask(this,"Guardar copia del capítulo",Locale.T("Nombre de la copia"),"Revisión");if(!String.IsNullOrEmpty(name))Take(name);}
 void History(){if(chapter==null)return;var i=Input.Pick(this,"Historial del capítulo",Model.Rows(chapter,"revisions").Reverse().Select(r=>new Item(r,S(r,"label")+"   "+S(r,"date"))));if(i==null)return;if(!ReviewRevision(i.Data))return;Take("Antes de restaurar");foreach(var k in new[]{"title","html","nativeRtf"})chapter[k]=S(i.Data,k);chapter["roles"]=i.Data.ContainsKey("roles")?new L(A(i.Data,"roles")):new L();
        if(i.Data.ContainsKey(Footnotes.Key))chapter[Footnotes.Key]=Footnotes.Read(i.Data).Select(note=>(object)new D(note)).ToList();
        LoadText();Changed();RefreshView();}
 void EditEntity(bool fresh){if(fresh||entity!=null)EditRecord(fresh,"");}
 void EditDetail(){if(view=="Universo"&&entity!=null)EditRecord(false,"");else if(view=="Tipos")DesignType(false);else if(view=="Cronología")EditEvent(false);}
 void NewType(){DesignType(true);}
 void NewField(){if(view!="Tipos")Switch("Tipos");DesignType(false);}
 void Links(bool chapters){if(entity!=null)EditRecord(false,chapters?"chapters":"links");}
    bool chronologyStoryOrder;
    D currentEvent;
    static readonly string[] PrecisionLabels={"Instante","Intervalo exacto","Ventana incierta"};
    static readonly string[] PrecisionCodes={"point","span","window"};

    void VisualTimeline(){
        var events=Continuity.OrderedEvents(book,chronologyStoryOrder).ToArray();
        if(events.Length==0){EditEvent(true);return;}
        using(var form=new Form{Text=Locale.T("Cronología")+" · "+Locale.T(chronologyStoryOrder?"Orden del relato":"Tiempo diegético"),
            Size=new Size(1020,680),MinimumSize=new Size(500,400),StartPosition=FormStartPosition.CenterParent,Font=Font,BackColor=Surface.Canvas}){
            var track=new ListBox{Dock=DockStyle.Fill,DrawMode=DrawMode.OwnerDrawFixed,IntegralHeight=false,
                ItemHeight=Math.Min(240,Font.Height*4+20),AccessibleName=Locale.T("Cronología"),BackColor=Surface.Canvas,ForeColor=Surface.Ink,
                BorderStyle=BorderStyle.None};
            var filter=AtlasUi.TextField("",false);filter.AccessibleName=Locale.T("Buscar");
            var periods=events.ToDictionary(x=>x,x=>Continuity.TimeOf(x));
            var bounds=periods.Values.Where(x=>x!=null).GroupBy(x=>x.Axis,StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g=>g.Key,g=>new[]{g.Min(x=>(decimal)x.From),g.Max(x=>(decimal)x.To)},StringComparer.OrdinalIgnoreCase);
            track.DrawItem+=(s,e)=>{
                if(e.Index<0||e.Index>=track.Items.Count)return;
                D ev=((Item)track.Items[e.Index]).Data;var time=periods[ev];var r=e.Bounds;var g=e.Graphics;
                bool selected=(e.State&DrawItemState.Selected)!=0;
                using(var brush=new SolidBrush(selected?Surface.Tint:Surface.Canvas))g.FillRectangle(brush,r);
                int y=r.Top+r.Height/2;using(var pen=new Pen(Surface.Line,2))g.DrawLine(pen,26,r.Top,26,r.Bottom);
                using(var dot=new SolidBrush(selected?Surface.Active:Surface.Navy))g.FillEllipse(dot,19,y-7,14,14);
                var flags=TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter;
                int width=Math.Max(1,r.Width-74);
                TextRenderer.DrawText(g,Model.Name(ev),Font,new Rectangle(50,r.Top+6,width,Font.Height+7),Surface.Ink,flags);
                TextRenderer.DrawText(g,Continuity.DescribeTime(ev),Font,new Rectangle(50,r.Top+Font.Height+14,width,Font.Height+7),Surface.Muted,flags);
                if(time!=null){
                    var span=bounds[time.Axis];decimal scale=(width-8)/Math.Max(1m,span[1]-span[0]);
                    int start=(int)((time.From-span[0])*scale),end=(int)((time.To-span[0])*scale);
                    Surface.Fill(g,new Rectangle(50,r.Bottom-19,width,8),Surface.Line,4);
                    Surface.Fill(g,new Rectangle(50+start,r.Bottom-19,Math.Max(8,end-start),8),time.Uncertain?Surface.Canary:Surface.Active,4);
                }
                if(track.Focused&&selected)e.DrawFocusRectangle();
            };
            Action update=()=>{
                track.BeginUpdate();
                try{
                    track.Items.Clear();
                    foreach(var ev in events){
                        string text=Model.Name(ev)+" · "+Continuity.DescribeTime(ev);
                        if(text.IndexOf(filter.Text,StringComparison.CurrentCultureIgnoreCase)<0)continue;
                        int pos=track.Items.Add(new Item(ev,text));if(ev==currentEvent)track.SelectedIndex=pos;
                    }
                    if(track.SelectedIndex<0&&track.Items.Count>0)track.SelectedIndex=0;
                }finally{track.EndUpdate();}
            };
            filter.TextChanged+=(s,e)=>update();update();
            Action go=()=>{if(track.SelectedIndex>=0)form.DialogResult=DialogResult.OK;};
            var open=Surface.Button("Abrir",go,true);open.Dock=DockStyle.Bottom;form.AcceptButton=open;
            track.DoubleClick+=(s,e)=>go();
            var title=AtlasUi.Title(form.Text,16);title.Dock=DockStyle.Top;title.Padding=new Padding(8);
            form.Controls.Add(track);form.Controls.Add(open);form.Controls.Add(new FieldFrame(filter));form.Controls.Add(title);
            form.Padding=new Padding(18);form.KeyPreview=true;form.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape)form.Close();};
            if(form.ShowDialog(this)==DialogResult.OK)ShowEvent(((Item)track.SelectedItem).Data);
        }
    }
    void ChangeChronologyOrder(bool story){
        chronologyStoryOrder=story;
        RefreshView();
    }
    void ShowEvent(D record){
        if(record==null)return;
        currentEvent=record;Switch("Cronología");
    }
    void EditEvent(bool fresh,IWin32Window owner=null,D targetRecord=null){
        var record=fresh?Model.Obj("id",Model.Id()):targetRecord??currentEvent;
        if(record==null)return;
        using(var form=new AtlasWindow(fresh?Locale.T("Crear acontecimiento"):Locale.T("Editar acontecimiento"),fresh?Locale.T("Crear acontecimiento"):Locale.T("Aplicar cambios"))){
            var panel=form.Section("Acontecimiento");var title=AtlasUi.TextField(S(record,"title"),false);
            var moment=AtlasUi.TextField(S(record,"when"),false);var description=AtlasUi.TextField(S(record,"desc"),true);
            AtlasUi.Field(panel,"Título",title);AtlasUi.Field(panel,"Momento narrativo",moment);AtlasUi.Field(panel,"Qué sucede",description);
            var chapters=AllChapters().ToList();var chapterBox=new StudioCombo{Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList};
            chapterBox.Items.Add("Sin capítulo");foreach(var c in chapters)chapterBox.Items.Add(ChapterLabel(c)+" · "+ActName(c));
            string previous=S(record,"chapter");int index=chapters.FindIndex(c=>S(c,"id")==previous)+1;
            if(previous!=""&&index==0)index=chapterBox.Items.Add("Referencia conservada · "+previous);
            chapterBox.SelectedIndex=index;AtlasUi.Field(panel,"Capítulo vinculado",chapterBox);
            var time=form.Section("Tiempo diegético");
            var axis=AtlasUi.TextField(S(record,"timeAxis"),false);
            var from=AtlasUi.TextField(S(record,"timeStart"),false);var to=AtlasUi.TextField(S(record,"timeEnd"),false);
            int precisionIndex=Math.Max(0,Array.IndexOf(PrecisionCodes,S(record,"timePrecision")));
            var precision=AtlasUi.Choice(PrecisionLabels,PrecisionLabels[precisionIndex]);
            AtlasUi.Field(time,"Eje y unidad (por ejemplo, Rebelión · días)",axis);
            AtlasUi.Field(time,"Inicio (entero, vacío si se desconoce)",from);AtlasUi.Field(time,"Fin (opcional)",to);
            AtlasUi.Field(time,"Precisión",precision);
            var context=form.Section("Hechos declarados");
            var state=AtlasUi.TextField(S(record,"declaredState"),false);
            var value=AtlasUi.TextField(S(record,"stateValue"),true);
            var perspective=AtlasUi.TextField(S(record,"perspective"),false);
            var source=AtlasUi.TextField(S(record,"factSource"),false);
            AtlasUi.Field(context,"Estado (por ejemplo, ubicación o posesión)",state);
            AtlasUi.Field(context,"Valor declarado",value);AtlasUi.Field(context,"Perspectiva",perspective);AtlasUi.Field(context,"Fuente",source);
            var entries=Model.Rows(book,"entries").ToList();var places=entries.Where(r=>InteractorTypes.Role(book,S(r,"cat"))=="Lugares").ToList();
            var place=new StudioCombo{Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList};place.Items.Add("Sin lugar");
            foreach(var item in places)place.Items.Add(EntryListLabel(item)+" · "+ShortNodeId(item));
            string oldPlace=S(record,"place");int selectedPlace=places.FindIndex(r=>S(r,"id")==oldPlace)+1;
            if(oldPlace!=""&&selectedPlace==0)selectedPlace=place.Items.Add("Referencia conservada · "+oldPlace);
            place.SelectedIndex=selectedPlace;AtlasUi.Field(context,"Lugar",place);
            var savedParticipants=record.ContainsKey("participants")?A(record,"participants"):new L();
            var participants=new LinkChoices(form.Section("Participantes"),entries,savedParticipants,"participantes",()=>form.Modified=true);
            var states=form.Section("Estados adicionales");
            var stateGrid=ResultGrid();
            stateGrid.Dock=DockStyle.Top;stateGrid.Height=250;
            stateGrid.AccessibleName=Locale.T("Estados adicionales del acontecimiento");
            stateGrid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
            stateGrid.SelectionMode=DataGridViewSelectionMode.CellSelect;
            stateGrid.ReadOnly=false;
            stateGrid.Columns.Add("name","Estado");
            stateGrid.Columns.Add("value","Valor");
            stateGrid.Columns.Add("perspective","Perspectiva");
            stateGrid.Columns.Add("source","Fuente");
            foreach(var fact in Continuity.ExtraStates(record)){
                int row=stateGrid.Rows.Add(S(fact,"name"),S(fact,"value"),S(fact,"perspective"),S(fact,"source"));
                stateGrid.Rows[row].Tag=fact;
            }
            var stateActions=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true};
            stateActions.Controls.Add(Surface.Button("Añadir estado",()=>{
                int row=stateGrid.Rows.Add("","","","");
                stateGrid.CurrentCell=stateGrid.Rows[row].Cells[0];
                stateGrid.Focus();stateGrid.BeginEdit(true);form.Modified=true;
            }));
            var removeState=Surface.Button("Quitar estado",()=>{
                if(stateGrid.CurrentRow==null)return;
                stateGrid.CancelEdit();stateGrid.Rows.Remove(stateGrid.CurrentRow);form.Modified=true;
            });
            removeState.Enabled=stateGrid.Rows.Count>0;
            stateGrid.RowsAdded+=(sender,args)=>removeState.Enabled=true;
            stateGrid.RowsRemoved+=(sender,args)=>removeState.Enabled=stateGrid.Rows.Count>0;
            stateActions.Controls.Add(removeState);
            AtlasUi.Add(states,stateActions);AtlasUi.Add(states,stateGrid);
            stateGrid.CellValueChanged+=(sender,args)=>form.Modified=true;
            foreach(var c in new[]{title,moment,description,axis,from,to,state,value,perspective,source})c.TextChanged+=(sender,args)=>form.Modified=true;
            foreach(var c in new ComboBox[]{chapterBox,precision,place})c.SelectedIndexChanged+=(sender,args)=>form.Modified=true;
            form.SelectPage(0);
            form.Commit=()=>{
                if(title.Text.Trim()==""){form.SelectPage(0);form.Feedback.Text=Locale.T("Escribe el título.");title.Focus();return false;}
                string format=PrecisionCodes[precision.SelectedIndex];Continuity.Period period;
                if(!Continuity.ReadPeriod(axis.Text.Trim(),from.Text.Trim(),to.Text.Trim(),format,out period)){
                    form.SelectPage(1);form.Feedback.Text=Locale.T("Revisa el eje, el inicio, el fin y la precisión.");from.Focus();return false;
                }
                stateGrid.EndEdit();
                var facts=new L();
                foreach(DataGridViewRow row in stateGrid.Rows){
                    if(row.IsNewRow||row.Cells.Cast<DataGridViewCell>().All(cell=>String.IsNullOrWhiteSpace(Convert.ToString(cell.Value))))continue;
                    var fact=row.Tag as D;
                    var edited=fact==null?Model.Obj("id",Model.Id()):new D(fact);
                    foreach(string field in new[]{"name","value","perspective","source"})
                        edited[field]=Convert.ToString(row.Cells[field].Value).Trim();
                    facts.Add(edited);
                }
                try{Continuity.ValidateStates(Model.Obj("declaredState",state.Text,Continuity.StatesKey,facts));}
                catch(InvalidDataException error){form.SelectPage(4);form.Feedback.Text=error.Message;return false;}
                int i=chapterBox.SelectedIndex,location=place.SelectedIndex;
                record["chapter"]=i==0?"":i>chapters.Count?previous:S(chapters[i-1],"id");
                record["place"]=location==0?"":location>places.Count?oldPlace:S(places[location-1],"id");
                record["participants"]=participants.Result(savedParticipants);
                record["title"]=title.Text.Trim();record["when"]=moment.Text;record["desc"]=description.Text;
                record["timeAxis"]=axis.Text.Trim();record["timeStart"]=from.Text.Trim();record["timeEnd"]=to.Text.Trim();record["timePrecision"]=format;
                record["declaredState"]=state.Text;record["stateValue"]=value.Text;record["perspective"]=perspective.Text;record["factSource"]=source.Text;
                if(facts.Count==0)record.Remove(Continuity.StatesKey);
                else record[Continuity.StatesKey]=facts;
                return true;};
            if(form.ShowDialog(owner??this)!=DialogResult.OK)return;
            if(fresh)A(book,"events").Add(record);
            if(continuityBook==book&&continuityIndex!=null)continuityIndex.UpdateEvent(record);
            Changed();if(owner==null)ShowEvent(record);
        }
    }

    ContinuityIndex continuityIndex;
    D continuityBook;
    IEnumerable<ContinuityFinding> ContinuityFindings(){
        if(continuityBook!=book||continuityIndex==null){
            continuityIndex=new ContinuityIndex(book);continuityBook=book;
        }
        return continuityIndex.Findings();
    }
    static string EventDescription(D ev){
        if(ev==null)return "Acontecimiento ausente";
        return Model.Name(ev)+" · "+Continuity.DescribeTime(ev)+" · "+ShortNodeId(ev);
    }
    void EditContinuityRule(){EditContinuityRule(null);}
    void EditContinuityRule(D existing){
        var events=Model.Rows(book,"events").ToList();
        if(events.Count<2){MessageBox.Show(this,Locale.T("Se necesitan dos acontecimientos para declarar una regla."));return;}
        string[] kinds={Continuity.BeforeRule,Continuity.KnowledgeRule,Continuity.OverlapRule,Continuity.ExistenceRule,Continuity.ExclusiveStateRule};
        var captions=kinds.Select(Continuity.RuleLabel).ToArray();
        var choices=events.Select(ev=>EventDescription(ev)+" · "+S(ev,"id")).ToList();
        string none="Sin regreso declarado";
        int kindIndex=Math.Max(0,Array.IndexOf(kinds,S(existing,"kind")));
        int firstIndex=events.FindIndex(e=>S(e,"id")==S(existing,"first"));
        int secondIndex=events.FindIndex(e=>S(e,"id")==S(existing,"second"));
        int reliefIndex=events.FindIndex(e=>S(e,"id")==S(existing,"relief"));
        using(var form=new Input(existing==null?Locale.T("Declarar regla de continuidad"):Locale.T("Editar regla de continuidad"))){
            form.Options("Regla",captions,captions[kindIndex]);
            form.Options("Primero (causa, revelación, estado o muerte)",choices,choices[firstIndex<0?0:firstIndex]);
            form.Options("Segundo (efecto, conocimiento, estado o aparición)",choices,choices[secondIndex<0?1:secondIndex]);
            form.Options("Regreso opcional (sólo para aparición tras muerte)",new[]{none}.Concat(choices),reliefIndex<0?none:choices[reliefIndex]);
            form.Add("Estado a comparar (sólo para valores excluyentes)",S(existing,"state"));
            form.Add("Motivo de la regla",S(existing,"reason"),true);
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            int first=choices.IndexOf(form.Get("Primero (causa, revelación, estado o muerte)"));
            int second=choices.IndexOf(form.Get("Segundo (efecto, conocimiento, estado o aparición)"));
            int relief=choices.IndexOf(form.Get("Regreso opcional (sólo para aparición tras muerte)"));
            int kind=Array.IndexOf(captions,form.Get("Regla"));
            if(first<0||second<0||first==second||kind<0||relief==first||relief==second)
                throw new InvalidDataException(Locale.T("Elige acontecimientos distintos."));
            var rule=existing??Model.Obj("id",Model.Id());
            rule["kind"]=kinds[kind];rule["first"]=S(events[first],"id");rule["second"]=S(events[second],"id");
            rule["relief"]=kinds[kind]==Continuity.ExistenceRule&&relief>=0?S(events[relief],"id"):"";
            rule["state"]=kinds[kind]==Continuity.ExclusiveStateRule?form.Get("Estado a comparar (sólo para valores excluyentes)"):"";
            rule["reason"]=form.Raw("Motivo de la regla");
            if(existing==null)A(book,Continuity.Rules).Add(rule);
            else if(S(rule,"exception")!=""){
                A(rule,"exceptionHistory").Add(Model.Obj("when",DateTime.UtcNow.ToString("o"),
                    "action","retirada al editar la regla","reason",S(rule,"exception")));
                rule["exception"]="";
            }
            if(continuityBook==book&&continuityIndex!=null)continuityIndex.UpdateRule(rule);
            Changed();DrawPage();
        }
    }
    void ReviewContinuity(bool forChapter){
        var findings=ContinuityFindings().Where(f=>!forChapter||S(f.First,"chapter")==S(chapter,"id")||
            S(f.Second,"chapter")==S(chapter,"id")||S(f.Relief,"chapter")==S(chapter,"id")).ToList();
        if(findings.Count==0){MessageBox.Show(this,Locale.T("No hay reglas de continuidad asociadas a esta vista."));return;}
        var rows=findings.Select(f=>new Item(f.Rule,ContinuityFinding.Label(f.Status)+" · "+Continuity.RuleLabel(S(f.Rule,"kind"))+
            " · "+Model.S(f.First,"title")+" / "+Model.S(f.Second,"title")+(S(f.Rule,"exception")!=""?" · Excepción":""))).ToList();
        var choice=Input.Pick(this,"Continuidad narrativa",rows);
        if(choice==null)return;
        var selected=findings[rows.IndexOf(choice)];
        var commands=new List<string>{"Abrir primer acontecimiento","Abrir segundo acontecimiento",
            S(selected.Rule,"exception")==""?"Registrar excepción":"Retirar excepción"};
        if(selected.Relief!=null)commands.Add("Abrir regreso declarado");
        commands.Add("Editar regla");
        using(var form=new Input(ContinuityFinding.Label(selected.Status))){
            form.AddInfo(Locale.T("Regla"),Continuity.RuleLabel(S(selected.Rule,"kind")));
            if(S(selected.Rule,"state")!="")form.AddInfo(Locale.T("Estado comparado"),S(selected.Rule,"state"));
            form.AddInfo(Locale.T("Resultado"),selected.Reason);
            form.AddInfo(Locale.T("Primero"),EventDescription(selected.First));
            form.AddInfo(Locale.T("Segundo"),EventDescription(selected.Second));
            if(selected.Relief!=null)form.AddInfo(Locale.T("Regreso"),EventDescription(selected.Relief));
            form.AddInfo(Locale.T("Motivo de la regla"),S(selected.Rule,"reason"));
            form.AddInfo(Locale.T("Excepción"),S(selected.Rule,"exception"));
            form.Options("Acción",commands,commands[0]);
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            string action=form.Get("Acción");
            if(action==commands[0]){ShowEvent(selected.First);return;}
            if(action==commands[1]){ShowEvent(selected.Second);return;}
            if(action=="Abrir regreso declarado"){ShowEvent(selected.Relief);return;}
            if(action=="Editar regla"){EditContinuityRule(selected.Rule);return;}
            bool remove=action=="Retirar excepción";
            string reason=Input.Ask(this,action,Locale.T("Motivo para dejar constancia"),"",true);
            if(String.IsNullOrWhiteSpace(reason))return;
            A(selected.Rule,"exceptionHistory").Add(Model.Obj("when",DateTime.UtcNow.ToString("o"),
                "action",remove?"retirada":"registrada","reason",reason));
            selected.Rule["exception"]=remove?"":reason;
            Changed();DrawPage();
        }
    }

}
internal class MapCanvas:ScrollSurface {
    D root;List<D> nodes=new List<D>();Dictionary<D,string> captions;bool overview;int selected,zoom=100;string notice="";
    public event Action<D> NodeClick;
    int CardHeight{get{return Math.Max(46,Font.Height*2*zoom/100+18);}}
    int Columns{get{return ClientSize.Width>=640?2:1;}}
    Rectangle Card(int index){
        int columns=Columns,gap=12,left=42;
        int width=Math.Max(96,(ClientSize.Width-left-16-gap*(columns-1))/columns);
        return new Rectangle(left+(index%columns)*(width+gap),CardHeight+43+(index/columns)*(CardHeight+gap),width,CardHeight);
    }
    void Extent(){
        Size desired=root==null?Size.Empty:new Size(0,nodes.Count==0?CardHeight+68:Card(nodes.Count-1).Bottom+18);
        if(desired!=AutoScrollMinSize)AutoScrollMinSize=desired;
    }
    public MapCanvas(){
        Dock=DockStyle.Fill;DoubleBuffered=true;AutoScroll=true;BackColor=Surface.Mist;TabStop=true;AccessibleName=Locale.T("Mapa de relaciones");
        SetStyle(ControlStyles.Selectable,true);Resize+=(s,e)=>{Extent();Invalidate();};
        MouseClick+=(s,e)=>{Focus();Point p=new Point(e.X-AutoScrollPosition.X,e.Y-AutoScrollPosition.Y);
            for(int i=0;i<nodes.Count;i++)if(Card(i).Contains(p)){selected=i;OpenSelected();break;}};
    }
    public void Display(D r,List<D> related,Dictionary<D,string> labels=null,bool global=false,int scale=100,string summary=""){
        root=r;nodes=related;captions=labels;overview=global;zoom=scale;notice=summary;selected=0;ScrollTo(Point.Empty);Extent();Invalidate();
    }
    protected override void ViewportMoved(){
        // This surface draws its own cards. Invalidate the full client immediately,
        // so rapid offset changes cannot leave a copied strip until a later callback.
        if(IsHandleCreated&&!IsDisposed)Invalidate();
    }
    void OpenSelected(){if(selected>=0&&selected<nodes.Count&&NodeClick!=null)NodeClick(nodes[selected]);}
    protected override bool IsInputKey(Keys key){
        return key==Keys.Left||key==Keys.Right||key==Keys.Up||key==Keys.Down||base.IsInputKey(key);
    }
    protected override void OnKeyDown(KeyEventArgs e){
        base.OnKeyDown(e);if(nodes.Count==0)return;
        if(e.KeyCode==Keys.Enter)OpenSelected();
        else{
            int delta=e.KeyCode==Keys.Right?1:e.KeyCode==Keys.Left?-1:e.KeyCode==Keys.Down?Columns:e.KeyCode==Keys.Up?-Columns:0;
            if(delta==0)return;selected=Math.Max(0,Math.Min(nodes.Count-1,selected+delta));
            var r=Card(selected);int top=-AutoScrollPosition.Y;
            if(r.Top<top)ScrollTo(new Point(0,r.Top));
            else if(r.Bottom>top+ClientSize.Height)ScrollTo(new Point(0,r.Bottom-ClientSize.Height));
            Invalidate();
        }
        e.Handled=true;
    }
    void PaintCard(Graphics g,Rectangle r,D record,bool primary,bool focus,Font cardFont){
        Surface.Fill(g,r,primary?Surface.Dark:Surface.Canvas,9);
        if(focus)using(var path=Surface.Round(r,9))using(var pen=new Pen(Surface.Navy,2))g.DrawPath(pen,path);
        string type;
        if(captions==null||!captions.TryGetValue(record,out type))
            type=record.ContainsKey("cat")?Model.S(record,"cat"):record.ContainsKey("chapter")?"Acontecimiento":"Capítulo";
        var flags=TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.PreserveGraphicsTranslateTransform;
        TextRenderer.DrawText(g,type,cardFont,new Rectangle(r.X+13,r.Y+6,r.Width-24,cardFont.Height+2),primary?Surface.Canary:Surface.Navy,flags);
        TextRenderer.DrawText(g,Model.Name(record),cardFont,new Rectangle(r.X+13,r.Y+cardFont.Height+9,r.Width-24,cardFont.Height+4),primary?Surface.ChromeInk:Surface.Ink,flags);
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);if(root==null)return;var g=e.Graphics;
        var saved=g.Save();
        try{
        Point origin=AutoScrollPosition;
        g.TranslateTransform(origin.X,origin.Y);
        var parent=new Rectangle(16,12,Math.Max(100,ClientSize.Width-32),CardHeight);
        using(var scaled=new Font(Font.FontFamily,Font.Size*zoom/100f,Font.Style)){
        PaintCard(g,parent,root,true,false,scaled);
        TextRenderer.DrawText(g,notice,Font,new Rectangle(16,parent.Bottom+4,parent.Width,Font.Height+6),Surface.Muted,
            TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.PreserveGraphicsTranslateTransform);
        if(nodes.Count==0){g.DrawString("Sin nodos para estos filtros.",Font,Brushes.DimGray,20,parent.Bottom+24);return;}
        int first=Math.Max(0,(-origin.Y-CardHeight-43)/(CardHeight+12))*Columns;
        int end=Math.Min(nodes.Count,first+(ClientSize.Height/(CardHeight+12)+3)*Columns);
        using(var line=new Pen(Surface.Line,2)){
            if(!overview)g.DrawLine(line,28,parent.Bottom,28,Card(nodes.Count-1).Top+CardHeight/2);
            for(int i=first;i<end;i++){var r=Card(i);int y=r.Top+r.Height/2;
                if(!overview)g.DrawLine(line,i%Columns==0?28:r.Left-12,y,r.Left,y);PaintCard(g,r,nodes[i],false,Focused&&i==selected,scaled);}
        }
        }
        }finally{g.Restore(saved);}
    }
}

}

namespace WorldDesktop {
internal partial class Studio {
    static Form WorkspaceDialog(string title) {
        return new Form { Text=title, StartPosition=FormStartPosition.CenterParent,
            Size=new Size(1000,620), MinimumSize=new Size(630,400), BackColor=Surface.Mist,ForeColor=Surface.Ink, Padding=new Padding(12), Font=new Font("Segoe UI",10) };
    }
    static DataGridView ResultGrid() {
        return new PaintedGrid { Dock=DockStyle.Fill, ReadOnly=true, AllowUserToAddRows=false,
            AllowUserToDeleteRows=false, RowHeadersVisible=false, MultiSelect=false,
            SelectionMode=DataGridViewSelectionMode.FullRowSelect, AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.DisplayedCellsExceptHeaders,
            BackgroundColor=Surface.Canvas, BorderStyle=BorderStyle.None, CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal, GridColor=Surface.Line, ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None, EnableHeadersVisualStyles=false, ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize, AlternatingRowsDefaultCellStyle=new DataGridViewCellStyle{BackColor=Surface.Mist},ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{Padding=new Padding(9,7,9,7),BackColor=Surface.Active,ForeColor=Color.White,SelectionBackColor=Surface.Active,SelectionForeColor=Color.White}, DefaultCellStyle=new DataGridViewCellStyle{BackColor=Surface.Canvas,ForeColor=Surface.Ink,SelectionBackColor=Surface.Tint,SelectionForeColor=Surface.Ink,Padding=new Padding(9,5,9,5)}, AccessibleName=Locale.T("Resultados") };
    }
    static void AddColumn(DataGridView grid,string label,int width) {
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText=Locale.T(label),Width=width,
            SortMode=DataGridViewColumnSortMode.Automatic });
    }
    static Button ActionButton(string title,Action action) {
        return Surface.Button(title,action);
    }
    static bool ContainsText(string value,string query) {
        return value.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0;
    }
    Dictionary<string,string> EntityNames() {
        return Model.Rows(book,"entries").ToDictionary(e=>S(e,"id"),e=>S(e,"name"));
    }
    static string FieldDisplay(D record,D field,Dictionary<string,string> names) {
        string v=S(Model.Fields(record),S(field,"key")), name;
        return S(field,"kind")=="ref" && names.TryGetValue(v,out name)?name:v;
    }
    internal void CheckProjectSearch(D sample,D source,D target){
        book=sample;
        var index=new ProjectSearchIndex();
        var cancel=System.Threading.CancellationToken.None;
        var second=Model.Chapter("La carta","II");
        var ev=Model.Obj("id",Model.Id(),"title","Sello narrativo","desc","","when","Tras el asedio");
        try{
            target["name"]="Referencia narrativa única";
            if(index.Synchronize(1,SearchSources())==0||
                !index.Find("NARRATIVA","Universo",true,0,20,cancel).Hits.Any(hit=>hit.Source.Record==source)||
                !index.Find("& río","Manuscrito",true,0,20,cancel).Hits.Any(hit=>hit.Source.Label=="Texto"&&hit.Offset==6))
                throw new InvalidDataException(Locale.T("La búsqueda perdió Unicode, entidades HTML o el nombre de una referencia."));
            target["name"]="Destino renombrado";
            if(index.Synchronize(2,SearchSources())!=2||index.Find("narrativa","Universo",true,0,10,cancel).Total!=0||
                index.Find("destino renombrado","Universo",true,0,10,cancel).Total!=2)
                throw new InvalidDataException(Locale.T("El índice no actualizó exclusivamente la ficha renombrada y su referencia."));
            source["archived"]=true;
            if(index.Synchronize(3,SearchSources())!=0||index.Find("destino renombrado","Universo",false,0,10,cancel).Total!=1)
                throw new InvalidDataException(Locale.T("El filtro de archivadas perdió el estado actualizado de una ficha."));
            source.Remove("archived");
            second["html"]=Model.Html("Sello y sello");second["note"]="Sobre el sello";
            var footnote=Footnotes.Create("El sello de plata","Sello y sello",0,5);
            A(second,Footnotes.Key).Add(footnote);
            A(second,"comments").Add(Model.Obj("text","Comprobar el sello"));
            A(sample,"chapters").Add(second);A(sample,"events").Add(ev);
            index.Synchronize(4,SearchSources());
            var first=index.Find("sello","Manuscrito",true,0,2,cancel);
            var rest=index.Find("SELLO","Manuscrito",true,2,20,cancel);
            var hits=first.Hits.Concat(rest.Hits).ToArray();
            var occurrences=hits.Where(hit=>hit.Source.Record==second&&hit.Source.Label=="Texto").Select(hit=>hit.Offset).ToArray();
            if(first.Total!=5||rest.Total!=5||first.Hits.Count!=2||!occurrences.SequenceEqual(new[]{0,8})||
                !hits.Any(hit=>hit.Source.Member==footnote&&hit.Match=="sello")||
                !hits.Any(hit=>hit.Source.Label=="Comentario")||index.Find("sello","Cronología",true,0,2,cancel).Total!=1)
                throw new InvalidDataException(Locale.T("La búsqueda perdió resultados paginados, filtros o identidad de anotación."));
            if(index.Find("ll","Manuscrito",true,0,2,cancel).Total<5)
                throw new InvalidDataException(Locale.T("La búsqueda perdió coincidencias cortas."));
            A(sample,"chapters").Remove(second);A(sample,"events").Remove(ev);
            index.Synchronize(5,SearchSources());
            if(index.Find("sello","",true,0,200,cancel).Total!=0)
                throw new InvalidDataException(Locale.T("Se conservaron entradas de búsqueda de registros eliminados."));
            using(var canceled=new System.Threading.CancellationTokenSource()){
                canceled.Cancel();bool stopped=false;
                try{index.Find("a","",true,0,20,canceled.Token);}catch(OperationCanceledException){stopped=true;}
                if(!stopped)throw new InvalidDataException(Locale.T("La búsqueda desatendió la cancelación."));
            }
            var large=new ProjectSearchIndex();
            var manuscript=Enumerable.Range(0,300).Select(i=>Model.Chapter("Capítulo "+i,"")).ToArray();
            string paragraph=String.Join(" ",Enumerable.Range(0,500).Select(i=>"palabra"+i));
            Func<IEnumerable<SearchSource>> corpus=()=>manuscript.Select(record=>
                new SearchSource(record,"html","Manuscrito","Texto",S(record,"html"),true));
            foreach(var record in manuscript)record["html"]=Model.Html(paragraph);
            if(large.Synchronize(1,corpus())!=300||large.Find("palabra499","",true,200,200,cancel).Hits.Count!=100)
                throw new InvalidDataException(Locale.T("El índice perdió resultados en 150.000 palabras."));
            manuscript[177]["html"]=Model.Html(paragraph+" brújula de latón");
            var refreshed=large.Synchronize(2,corpus());
            if(refreshed!=1||large.Find("BRÚJULA DE LATÓN","",true,0,20,cancel).Hits.Single().Source.Record!=manuscript[177])
                throw new InvalidDataException(Locale.T("La edición de un capítulo provocó una actualización incorrecta del índice."));
        }finally{A(sample,"chapters").Remove(second);A(sample,"events").Remove(ev);source.Remove("archived");book=null;}
    }
    FieldBatch lastFieldBatch;

    FieldBatch PrepareFieldBatch(IWin32Window owner,string category,D[] records) {
        var fields=Model.Schema(book,category).Cast<D>().Where(FieldBatch.Supports);
        var selection=Input.Pick(owner,Locale.T("Campo que se va a editar"),fields.Select(candidate=>
            new Item(candidate,S(candidate,"label")+" · "+S(candidate,"group"))));
        if(selection==null)return null;
        var field=selection.Data;
        string title=S(field,"label")+" · "+records.Length+" fichas";
        string kind=S(field,"kind");
        string value;
        if(kind=="ref"||kind=="choice"){
            var options=new List<Item>{new Item(null,Locale.T("Quitar el valor"))};
            if(kind=="ref"){
                var targets=new HashSet<D>(records);
                string target=S(field,"target");
                options.AddRange(Model.Rows(book,"entries")
                    .Where(record=>!targets.Contains(record)&&(target=="*"||S(record,"cat")==target))
                    .OrderBy(Model.Name).Select(record=>new Item(
                        Model.Obj("value",S(record,"id")),EntryListLabel(record)+" · "+ShortNodeId(record))));
            }else if(field.ContainsKey("choices")){
                options.AddRange(A(field,"choices").Cast<string>().Where(option=>!String.IsNullOrWhiteSpace(option))
                    .Select(option=>new Item(Model.Obj("value",option),option)));
            }
            var optionSelected=Input.Pick(owner,title,options);
            if(optionSelected==null)return null;
            value=optionSelected.Data==null?null:S(optionSelected.Data,"value");
        }else{
            using(var form=new AtlasWindow(title,Locale.T("Revisar cambios"))){
                var section=form.Section("Valor del campo");
                var action=AtlasUi.Choice(new[]{"Asignar valor","Quitar el valor"},"Asignar valor");
                var input=AtlasUi.TextField("",kind=="long");
                AtlasUi.Field(section,"Acción",action);AtlasUi.Field(section,"Nuevo valor",input);
                if(kind=="number")AtlasUi.Add(section,new Label{AutoSize=true,Text=Locale.T("Admite coma o punto decimal, sin separador de miles.")});
                action.SelectedIndexChanged+=(s,e)=>{input.Enabled=action.SelectedIndex==0;form.Feedback.Text="";};
                input.TextChanged+=(s,e)=>form.Feedback.Text="";
                FieldBatch draft=null;
                form.Commit=()=>{
                    try{
                        draft=new FieldBatch(book,category,field,records,action.SelectedIndex==0?input.Text:null);
                        return true;
                    }catch(InvalidDataException error){form.Feedback.Text=error.Message;input.Focus();return false;}
                };
                form.SelectPage(0);
                return form.ShowDialog(owner)==DialogResult.OK?draft:null;
            }
        }
        return new FieldBatch(book,category,field,records,value);
    }

    static string BatchValue(object value,bool assigned,bool reference,Dictionary<string,string> names){
        if(!assigned)return "Sin asignar";
        string label=Convert.ToString(value);
        if(String.IsNullOrEmpty(label))return "Vacío";
        if(!reference)return label;
        string name;
        return names.TryGetValue(label,out name)?name+" · "+label:"Referencia no encontrada · "+label;
    }

    static bool ConfirmFieldBatch(IWin32Window owner,FieldBatch batch,bool undo,Dictionary<string,string> names){
        using(var form=WorkspaceDialog(undo?Locale.T("Revisar el deshacer"):Locale.T("Revisar edición por lotes")))
        using(var grid=ResultGrid()){
            string action=undo?"Deshacer cambios":"Aplicar cambios";
            bool reference=S(batch.Field,"kind")=="ref";
            string next=BatchValue(batch.Value,batch.Value!=null,reference,names);
            AddColumn(grid,Locale.T("Ficha"),250);AddColumn(grid,Locale.T("Valor actual"),280);AddColumn(grid,Locale.T("Resultado"),280);
            grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None;
            grid.Columns[1].AutoSizeMode=grid.Columns[2].AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;
            foreach(var change in batch.Changes){
                string previous=BatchValue(change.Previous,change.HadValue,reference,names);
                string title=Model.Name(change.Record)+" · "+ShortNodeId(change.Record);
                if(Model.IsArchived(change.Record))title+=" · Archivada";
                grid.Rows.Add(title,undo?next:previous,undo?previous:next);
            }
            EnableTableValuePreview(form,grid,1,2);
            var header=new Label{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(8,6,8,12),UseMnemonic=false,
                Text=Locale.F("{0}  /  {1}  ·  {2} fichas con cambios\nPulsa Entrar o haz doble clic en un valor para leerlo completo.", batch.Category, S(batch.Field,"label"), batch.Count)};
            var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(4,8,4,0),
                FlowDirection=FlowDirection.RightToLeft};
            var apply=Surface.Button(action,()=>form.DialogResult=DialogResult.OK,true);
            var cancel=Surface.Button("Cancelar",()=>form.DialogResult=DialogResult.Cancel);
            footer.Controls.Add(apply);footer.Controls.Add(cancel);
            form.CancelButton=cancel;
            form.Controls.Add(grid);form.Controls.Add(footer);form.Controls.Add(header);
            form.ActiveControl=cancel;
            return form.ShowDialog(owner)==DialogResult.OK;
        }
    }

    static void EnableTableValuePreview(Form owner,DataGridView grid,params int[] valueColumns){
        Action<int,int> showValue=(row,column)=>{
            if(row<0||!valueColumns.Contains(column))return;
            using(var detail=WorkspaceDialog(grid.Columns[column].HeaderText))
            using(var content=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,
                Text=Convert.ToString(grid.Rows[row].Cells[column].Value)}){
                detail.Controls.Add(content);detail.ShowDialog(owner);
            }
        };
        grid.CellDoubleClick+=(s,e)=>showValue(e.RowIndex,e.ColumnIndex);
        grid.KeyDown+=(s,e)=>{
            if(e.KeyCode!=Keys.Enter||grid.CurrentCell==null)return;
            e.SuppressKeyPress=true;showValue(grid.CurrentCell.RowIndex,grid.CurrentCell.ColumnIndex);
        };
    }

    static int TableColumnWidth(int width,float scale){
        return Math.Max(1,Math.Min(32768,(int)Math.Round(width*scale)));
    }

    static L CaptureTableColumns(DataGridView grid){
        using(var graphics=grid.CreateGraphics()){
            float scale=96f/graphics.DpiX;
            return grid.Columns.Cast<DataGridViewColumn>().OrderBy(column=>column.DisplayIndex)
                .Select(column=>(object)Model.Obj("key",column.Name,"visible",column.Visible,
                    "width",TableColumnWidth(column.Width,scale))).ToList();
        }
    }

    static void ApplyTableColumns(DataGridView grid,D projection){
        var columns=grid.Columns.Cast<DataGridViewColumn>().ToDictionary(column=>column.Name,StringComparer.Ordinal);
        grid.CurrentCell=null;
        int position=1;
        using(var graphics=grid.CreateGraphics()){
            float scale=graphics.DpiX/96f;
            foreach(var setting in Model.Rows(projection,"columns")){
                DataGridViewColumn column;
                if(!columns.TryGetValue(S(setting,"key"),out column))continue;
                column.Width=Math.Max(column.MinimumWidth,TableColumnWidth((int)setting["width"],scale));
                if(column.Name==EntityTableViews.NameColumn)continue;
                column.DisplayIndex=position++;
                column.Visible=(bool)setting["visible"];
            }
        }
    }

    static void CompareTableNumbers(DataGridViewSortCompareEventArgs order){
        var left=order.CellValue1;var right=order.CellValue2;
        if(left is decimal&&right is decimal)order.SortResult=((decimal)left).CompareTo((decimal)right);
        else if(left is decimal)order.SortResult=-1;
        else if(right is decimal)order.SortResult=1;
        else order.SortResult=String.Compare(Convert.ToString(left),Convert.ToString(right),StringComparison.CurrentCultureIgnoreCase);
        order.Handled=true;
    }

    internal static void CheckTableViewLayout(){
        using(var grid=ResultGrid()){
            AddColumn(grid,Locale.T("Nombre"),190);grid.Columns[0].Name=EntityTableViews.NameColumn;grid.Columns[0].Frozen=true;
            AddColumn(grid,Locale.T("Valor"),140);grid.Columns[1].Name="field:perfil";
            AddColumn(grid,Locale.T("Valor"),140);grid.Columns[2].Name="field:historia";
            AddColumn(grid,Locale.T("Estado"),105);grid.Columns[3].Name=EntityTableViews.StatusColumn;
            grid.Rows.Add("A",10m,1m,"Activa");grid.Rows.Add("B",2m,20m,"Activa");
            grid.SortCompare+=(s,e)=>{if(e.Column.Index==1)CompareTableNumbers(e);};
            var projection=Model.Obj("columns",new L{
                Model.Obj("key","field:historia","visible",true,"width",180),
                Model.Obj("key","field:perfil","visible",true,"width",175),
                Model.Obj("key","field:archivado","visible",true,"width",110),
                Model.Obj("key",EntityTableViews.StatusColumn,"visible",false,"width",105)
            });
            ApplyTableColumns(grid,projection);
            var savedColumns=CaptureTableColumns(grid).Cast<D>().ToArray();
            if(grid.Columns[0].DisplayIndex!=0||!grid.Columns[0].Visible||grid.Columns[3].Visible||
                S(savedColumns[1],"key")!="field:historia"||S(savedColumns[2],"key")!="field:perfil"||
                Math.Abs((int)savedColumns[1]["width"]-180)>1)
                throw new InvalidDataException(Locale.T("La vista no restauró las columnas por su clave estable."));
            grid.Sort(grid.Columns[1],System.ComponentModel.ListSortDirection.Ascending);
            if(!Object.Equals(grid.Rows[0].Cells[1].Value,2m)||!Object.Equals(grid.Rows[1].Cells[1].Value,10m))
                throw new InvalidDataException(Locale.T("La columna numérica no conservó el orden decimal."));
        }
    }

    static void ConfigureTableColumns(IWin32Window owner,DataGridView grid){
        using(var form=WorkspaceDialog(Locale.T("Columnas de Universo")))
        using(var options=new CheckedListBox{Dock=DockStyle.Fill,CheckOnClick=true,IntegralHeight=false,
            AccessibleName=Locale.T("Columnas visibles y orden"),BorderStyle=BorderStyle.None}){
            form.Size=new Size(660,500);
            foreach(var column in grid.Columns.Cast<DataGridViewColumn>().Where(candidate=>candidate.Name!=EntityTableViews.NameColumn)
                .OrderBy(candidate=>candidate.DisplayIndex)){
                string label=column.HeaderText+(column.ToolTipText==""?"":" · "+column.ToolTipText);
                options.Items.Add(new Item(Model.Obj("column",column),label),column.Visible);
            }
            Action<int> move=offset=>{
                int index=options.SelectedIndex,next=index+offset;
                if(index<0||next<0||next>=options.Items.Count)return;
                var item=options.Items[index];
                var state=options.GetItemCheckState(index);
                options.Items.RemoveAt(index);options.Items.Insert(next,item);options.SetItemCheckState(next,state);
                options.SelectedIndex=next;
            };
            var up=ActionButton("Subir",()=>move(-1));
            var down=ActionButton("Bajar",()=>move(1));
            Action update=()=>{
                up.Enabled=options.SelectedIndex>0;
                down.Enabled=options.SelectedIndex>=0&&options.SelectedIndex<options.Items.Count-1;
            };
            options.SelectedIndexChanged+=(s,e)=>update();
            var heading=new Label{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(8,6,8,12),UseMnemonic=false,
                Text=Locale.T("Nombre queda fijo a la izquierda. Los filtros también buscan en columnas ocultas.")};
            var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(4,8,4,0),
                FlowDirection=FlowDirection.RightToLeft};
            var apply=Surface.Button("Aplicar",()=>form.DialogResult=DialogResult.OK,true);
            var cancel=ActionButton("Cancelar",()=>form.DialogResult=DialogResult.Cancel);
            footer.Controls.Add(apply);footer.Controls.Add(cancel);footer.Controls.Add(down);footer.Controls.Add(up);
            form.CancelButton=cancel;
            form.Controls.Add(options);form.Controls.Add(footer);form.Controls.Add(heading);
            if(options.Items.Count>0)options.SelectedIndex=0;
            update();
            if(form.ShowDialog(owner)!=DialogResult.OK)return;
            grid.CurrentCell=null;
            for(int i=0;i<options.Items.Count;i++){
                var column=(DataGridViewColumn)((Item)options.Items[i]).Data["column"];
                column.DisplayIndex=i+1;column.Visible=options.GetItemChecked(i);
            }
        }
    }

    D ManageEntityTableViews(IWin32Window owner,D projection){
        using(var form=WorkspaceDialog(Locale.T("Vistas guardadas de Universo")))
        using(var list=new ListBox{Dock=DockStyle.Fill,AccessibleName=Locale.T("Vistas guardadas")}){
            form.Size=new Size(820,525);
            Surface.ListRows(list,false,false);
            D opened=null;
            Func<D> selected=()=>{var item=list.SelectedItem as Item;return item==null?null:item.Data;};
            var hint=new Label{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(8,6,8,12),UseMnemonic=false};
            string category=S(projection,"category");
            Action<D> refresh=select=>{
                var views=EntityTableViews.List(book).OrderBy(view=>S(view,"category")).ThenBy(view=>S(view,"name")).ToList();
                list.BeginUpdate();
                try{
                    list.Items.Clear();
                    foreach(var view in views){
                        int index=list.Items.Add(new Item(view,S(view,"name")+" · "+S(view,"category")));
                        if(view==select)list.SelectedIndex=index;
                    }
                    hint.Text=projection==null?Locale.T("La vista actual solo se puede guardar con un tipo y filtros válidos."):
                        views.Count==0?Locale.T("Todavía no hay vistas guardadas. Guarda la configuración de la tabla actual."):
                        Locale.T("Selecciona una vista para abrirla. Las vistas se conservan al guardar la novela.");
                }finally{list.EndUpdate();}
            };
            Action<D,D,string> store=(layout,previous,name)=>{
                if(layout==null||name==null)return;
                try{
                    var stored=EntityTableViews.Store(book,layout,name,previous);
                    Changed();refresh(stored);
                }catch(InvalidDataException error){hint.Text=error.Message;}
            };
            var open=Surface.Button("Abrir",()=>{
                var view=selected();if(view==null)return;
                string error=EntityTableViews.OpenError(book,view);
                if(error!=null){hint.Text=error;return;}
                opened=view;form.DialogResult=DialogResult.OK;
            },true);
            var save=ActionButton("Guardar nueva…",()=>store(projection,null,Input.Ask(form,Locale.T("Guardar vista"),"Nombre de la vista","")));
            var update=ActionButton("Actualizar…",()=>{
                var view=selected();
                if(view!=null&&MessageBox.Show(form,Locale.F("¿Guardar la configuración actual de la tabla en «{0}»?", S(view,"name")),
                    Locale.T("Actualizar vista"),MessageBoxButtons.OKCancel,MessageBoxIcon.Question)==DialogResult.OK)
                    store(projection,view,S(view,"name"));
            });
            var rename=ActionButton("Renombrar…",()=>{
                var view=selected();
                if(view!=null)store(view,view,Input.Ask(form,Locale.T("Renombrar vista"),"Nombre de la vista",S(view,"name")));
            });
            var remove=ActionButton("Eliminar…",()=>{
                var view=selected();
                if(view!=null&&MessageBox.Show(form,Locale.F("¿Eliminar la vista «{0}»?", S(view,"name")),
                    Locale.T("Eliminar vista"),MessageBoxButtons.OKCancel,MessageBoxIcon.Question)==DialogResult.OK){
                    EntityTableViews.Remove(book,view);Changed();refresh(null);
                }
            });
            var close=ActionButton("Cerrar",()=>form.DialogResult=DialogResult.Cancel);
            Action actions=()=>{
                var view=selected();
                open.Enabled=rename.Enabled=remove.Enabled=view!=null;
                update.Enabled=projection!=null&&view!=null&&S(view,"category")==category;
            };
            save.Enabled=projection!=null;
            list.SelectedIndexChanged+=(s,e)=>actions();
            list.MouseDoubleClick+=(s,e)=>{if(list.IndexFromPoint(e.Location)>=0)open.PerformClick();};
            var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(4,8,4,0)};
            footer.Controls.Add(open);footer.Controls.Add(save);footer.Controls.Add(update);
            footer.Controls.Add(rename);footer.Controls.Add(remove);footer.Controls.Add(close);
            form.AcceptButton=open;form.CancelButton=close;
            form.Controls.Add(list);form.Controls.Add(footer);form.Controls.Add(hint);
            refresh(null);actions();
            return form.ShowDialog(owner)==DialogResult.OK?opened:null;
        }
    }

    void EntityTable() {
        if(book==null)return;
        Sync();
        bool modified=false;
        using(var form=WorkspaceDialog(Locale.T("Tabla de interactores")))
        using(var grid=ResultGrid()) {
            grid.MultiSelect=true;
            grid.AllowUserToOrderColumns=true;
            grid.TabIndex=2;
            var viewBar=new FlowLayoutPanel {Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(5),BackColor=Surface.Mist,TabIndex=0};
            var bar=new FlowLayoutPanel {Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(5),BackColor=Surface.Mist,TabIndex=1};
            var actionBar=new FlowLayoutPanel {Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(5),BackColor=Surface.Mist,TabIndex=3};
            var type=new StudioCombo {DropDownStyle=ComboBoxStyle.DropDownList,Width=160,AccessibleName=Locale.T("Tipo de interactor")};
            var filter=new TextBox {Width=155,AccessibleName=Locale.T("Filtrar filas")};
            var rangeField=new StudioCombo{Width=150,DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName=Locale.T("Campo numérico del intervalo")};
            var minimum=new TextBox{Width=70,AccessibleName=Locale.T("Mínimo incluido")};
            var maximum=new TextBox{Width=70,AccessibleName=Locale.T("Máximo incluido")};
            var rangeColumns=new List<int>();
            var fields=new List<D>();
            bool rebuildingRange=false;
            bool validFilter=false;
            int visible=0;
            var count=new Label {AutoSize=true,Margin=new Padding(7)};
            var names=EntityNames();
            D chosen=null;
            Action open=()=>{
                var row=grid.CurrentRow??(grid.SelectedRows.Count==1?grid.SelectedRows[0]:null);
                if(row!=null&&row.Visible){chosen=(D)row.Tag;form.Close();}
            };
            Func<D,object[]> values=record=>{
                var cells=new List<object>{S(record,"name"),S(record,"desc"),Model.IsArchived(record)?"Archivada":"Activa"};
                foreach(var field in fields){
                    string value=FieldDisplay(record,field,names);decimal number;
                    cells.Add(S(field,"kind")=="number"&&Model.TryFieldNumber(value,out number)?(object)number:(value==""?null:value));
                }
                return cells.ToArray();
            };
            Action refresh=null;
            Action<bool> batchEdit=allVisible=>{
                var rows=allVisible?grid.Rows.Cast<DataGridViewRow>():grid.SelectedRows.Cast<DataGridViewRow>();
                var records=rows.Where(row=>row.Visible).OrderBy(row=>row.Index).Select(row=>(D)row.Tag).ToArray();
                if(!validFilter||records.Length==0)return;
                try{
                    var batch=PrepareFieldBatch(form,Convert.ToString(type.SelectedItem),records);
                    if(batch==null)return;
                    if(batch.Count==0){
                        MessageBox.Show(form,Locale.T("Las fichas ya tienen ese valor."),Locale.T("Edición por lotes"),MessageBoxButtons.OK,MessageBoxIcon.Information);
                        return;
                    }
                    if(!ConfirmFieldBatch(form,batch,false,names))return;
                    batch.Apply();
                    lastFieldBatch=batch;
                    modified=true;Changed();refresh();
                }catch(InvalidDataException error){
                    MessageBox.Show(form,error.Message,Locale.T("Edición por lotes"),MessageBoxButtons.OK,MessageBoxIcon.Warning);
                }
            };
            var selectedButton=ActionButton("Editar selección…",()=>batchEdit(false));
            var visibleButton=ActionButton("Editar visibles…",()=>batchEdit(true));
            var undoButton=ActionButton("Deshacer último lote…",()=>{
                var batch=lastFieldBatch;
                if(batch==null)return;
                try{
                    batch.CheckUndo();
                    if(!ConfirmFieldBatch(form,batch,true,names))return;
                    batch.Undo();
                    lastFieldBatch=null;
                    modified=true;Changed();refresh();
                }catch(InvalidDataException error){
                    MessageBox.Show(form,error.Message,Locale.T("Deshacer edición por lotes"),MessageBoxButtons.OK,MessageBoxIcon.Warning);
                }
            });
            Action updateActions=()=>{
                if(rebuildingRange)return;
                int selected=grid.SelectedRows.Cast<DataGridViewRow>().Count(row=>row.Visible);
                bool editable=validFilter&&fields.Any(FieldBatch.Supports);
                selectedButton.Enabled=editable&&selected>0;
                visibleButton.Enabled=editable&&visible>0;
                undoButton.Enabled=lastFieldBatch!=null;
                count.Text=validFilter?Locale.F("{0} de {1} visibles · {2} seleccionadas", visible, grid.Rows.Count, selected):Locale.T("Revisa el intervalo");
            };
            foreach(L t in A(book,"cats"))type.Items.Add((string)t[0]);
            Action filterRows=()=>{
                if(rebuildingRange)return;
                string q=filter.Text.Trim();
                decimal low=Decimal.MinValue,high=Decimal.MaxValue;
                int index=rangeField.SelectedIndex>0?rangeColumns[rangeField.SelectedIndex-1]:-1;
                validFilter=index<0||(minimum.Text.Trim()==""||Model.TryFieldNumber(minimum.Text,out low))&&
                    (maximum.Text.Trim()==""||Model.TryFieldNumber(maximum.Text,out high))&&low<=high;
                if(!validFilter){updateActions();return;}
                bool hasBounds=index>=0&&(minimum.Text.Trim()!=""||maximum.Text.Trim()!="");
                rebuildingRange=true;visible=0;
                try{
                    grid.CurrentCell=null;
                    foreach(DataGridViewRow row in grid.Rows){
                        bool matchesText=q.Length==0||row.Cells.Cast<DataGridViewCell>().Any(c=>ContainsText(Convert.ToString(c.Value),q));
                        object value=hasBounds?row.Cells[index].Value:null;
                        bool show=matchesText&&(!hasBounds||value is decimal&&(decimal)value>=low&&(decimal)value<=high);
                        if(!show&&row.Selected)row.Selected=false;
                        row.Visible=show;
                        if(show)visible++;
                    }
                }finally{rebuildingRange=false;}
                updateActions();
            };
            refresh=()=>{
                if(grid.Columns.Count==0){updateActions();return;}
                var column=grid.SortedColumn;
                var direction=grid.SortOrder;
                foreach(DataGridViewRow row in grid.Rows){
                    var cells=values((D)row.Tag);
                    for(int i=3;i<cells.Length;i++)row.Cells[i].Value=cells[i];
                }
                if(column!=null&&direction!=SortOrder.None)grid.Sort(column,direction==SortOrder.Ascending?
                    System.ComponentModel.ListSortDirection.Ascending:System.ComponentModel.ListSortDirection.Descending);
                filterRows();
            };
            Action rebuild=()=>{
                grid.Rows.Clear(); grid.Columns.Clear(); string cat=Convert.ToString(type.SelectedItem);
                fields.Clear();fields.AddRange(Model.Schema(book,cat).Cast<D>().Where(f=>!Model.IsArchived(f)));
                AddColumn(grid,Locale.T("Nombre"),190);grid.Columns[0].Name=EntityTableViews.NameColumn;
                AddColumn(grid,Locale.T("Descripción"),225);grid.Columns[1].Name=EntityTableViews.DescriptionColumn;
                AddColumn(grid,Locale.T("Estado"),105);grid.Columns[2].Name=EntityTableViews.StatusColumn;
                rangeColumns.Clear();rangeField.Items.Clear();rangeField.Items.Add("Sin intervalo");
                minimum.Clear();maximum.Clear();
                foreach(var field in fields) {
                    AddColumn(grid,S(field,"label"),145);
                    int column=grid.Columns.Count-1;
                    grid.Columns[column].Name=EntityTableViews.FieldColumn(field);
                    grid.Columns[column].ToolTipText=S(field,"group");
                    if(S(field,"kind")=="number"){rangeColumns.Add(column);rangeField.Items.Add(S(field,"group")+" · "+S(field,"label"));}
                }
                rangeField.SelectedIndex=0;
                foreach(var record in Model.Rows(book,"entries").Where(e=>S(e,"cat")==cat))
                    grid.Rows[grid.Rows.Add(values(record))].Tag=record;
                grid.ClearSelection();
                grid.Columns[0].Frozen=true;
            };
            Func<D> capture=()=>{
                if(!validFilter||type.SelectedIndex<0)return null;
                int rangeIndex=rangeField.SelectedIndex-1;
                var column=grid.SortedColumn;
                string order=grid.SortOrder==SortOrder.Ascending?"asc":grid.SortOrder==SortOrder.Descending?"desc":"";
                return Model.Obj("category",Convert.ToString(type.SelectedItem),"text",filter.Text,
                    "range",rangeIndex<0?"":grid.Columns[rangeColumns[rangeIndex]].Name,
                    "minimum",rangeIndex<0?"":minimum.Text.Trim(),"maximum",rangeIndex<0?"":maximum.Text.Trim(),
                    "sort",column==null||order==""?"":column.Name,"order",column==null?"":order,"columns",CaptureTableColumns(grid));
            };
            var columnsButton=ActionButton("Columnas…",()=>ConfigureTableColumns(form,grid));
            var viewsButton=ActionButton("Vistas guardadas…",()=>{
                var projection=ManageEntityTableViews(form,capture());
                if(projection==null)return;
                rebuildingRange=true;grid.SuspendLayout();
                try{
                    type.SelectedItem=S(projection,"category");
                    rebuild();
                    filter.Text=S(projection,"text");
                    int rangeIndex=rangeColumns.FindIndex(i=>grid.Columns[i].Name==S(projection,"range"));
                    rangeField.SelectedIndex=rangeIndex+1;
                    if(rangeIndex>=0){minimum.Text=S(projection,"minimum");maximum.Text=S(projection,"maximum");}
                    ApplyTableColumns(grid,projection);
                    string sortKey=S(projection,"sort");
                    var sort=grid.Columns.Cast<DataGridViewColumn>().FirstOrDefault(column=>column.Name==sortKey);
                    if(sort!=null)grid.Sort(sort,S(projection,"order")=="desc"?
                        System.ComponentModel.ListSortDirection.Descending:System.ComponentModel.ListSortDirection.Ascending);
                }finally{grid.ResumeLayout();rebuildingRange=false;}
                filterRows();
            });
            viewBar.Controls.Add(columnsButton);viewBar.Controls.Add(viewsButton);
            bar.Controls.Add(new Label{Text=Locale.T("Tipo"),AutoSize=true,Margin=new Padding(6)});
            bar.Controls.Add(type);bar.Controls.Add(new Label{Text=Locale.T("Filtrar"),AutoSize=true,Margin=new Padding(6)});
            bar.Controls.Add(filter);bar.Controls.Add(rangeField);
            bar.Controls.Add(new Label{Text=Locale.T("Mín."),AutoSize=true,Margin=new Padding(6)});bar.Controls.Add(minimum);
            bar.Controls.Add(new Label{Text=Locale.T("Máx."),AutoSize=true,Margin=new Padding(6)});bar.Controls.Add(maximum);
            bar.Controls.Add(count);
            actionBar.Controls.Add(ActionButton("Abrir ficha",open));
            actionBar.Controls.Add(selectedButton);actionBar.Controls.Add(visibleButton);actionBar.Controls.Add(undoButton);
            minimum.Enabled=maximum.Enabled=false;
            rangeField.SelectedIndexChanged+=(a,b)=>{minimum.Enabled=maximum.Enabled=rangeField.SelectedIndex>0;filterRows();};
            minimum.TextChanged+=(a,b)=>filterRows();maximum.TextChanged+=(a,b)=>filterRows();
            grid.SortCompare+=(s,e)=>{
                if(rangeColumns.Contains(e.Column.Index))CompareTableNumbers(e);
            };
            grid.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0)open();};
            grid.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;open();}};
            grid.SelectionChanged+=(s,e)=>updateActions();
            form.Controls.Add(grid);form.Controls.Add(actionBar);form.Controls.Add(bar);form.Controls.Add(viewBar);
            type.SelectedIndexChanged+=(s,e)=>{
                if(rebuildingRange)return;
                rebuildingRange=true;
                try{rebuild();}finally{rebuildingRange=false;}
                filterRows();
            };
            filter.TextChanged+=(s,e)=>filterRows();
            if(type.Items.Count>0){int i=type.Items.IndexOf(S(entity,"cat"));type.SelectedIndex=Math.Max(i,0);}
            updateActions();form.ActiveControl=filter;form.ShowDialog(this);
            if(chosen!=null)ShowEntry(chosen);
            else if(modified)DrawPage();
        }
    }
    D indexedSearchBook;
    ProjectSearchIndex projectSearch;
    long searchRevision;
    System.Threading.Tasks.Task<ProjectSearchIndex> searchPreparation;

    IEnumerable<SearchSource> SearchSources(bool entireSeries=false){
        var names=EntityNames();
        foreach(var c in entireSeries?AllChapters():Model.Rows(book,"chapters")){
            foreach(var field in new[]{Tuple.Create("title","Título"),Tuple.Create("act","Acto"),Tuple.Create("state","Estado"),
                Tuple.Create("note","Nota"),Tuple.Create("synopsis","Sinopsis")})
                yield return new SearchSource(c,field.Item1,"Manuscrito",field.Item2,S(c,field.Item1));
            yield return new SearchSource(c,"html","Manuscrito","Texto",S(c,"html"),true);
            foreach(var note in Footnotes.Read(c))
                yield return new SearchSource(c,"footnote:"+S(note,"id"),"Manuscrito","Nota al pie",S(note,"body"),false,note);
            if(c.ContainsKey("comments")){
                int i=0;
                foreach(var comment in Model.Rows(c,"comments"))
                    yield return new SearchSource(c,"comment:"+(i++),"Manuscrito","Comentario",S(comment,"text"),false,comment);
            }
        }
        foreach(var entry in Model.Rows(book,"entries")){
            yield return new SearchSource(entry,"name","Universo","Nombre",S(entry,"name"));
            yield return new SearchSource(entry,"desc","Universo","Descripción",S(entry,"desc"));
            foreach(var field in Model.Schema(book,S(entry,"cat")).Cast<D>().Where(f=>!Model.IsArchived(f)))
                yield return new SearchSource(entry,"field:"+S(field,"key"),"Universo",S(field,"label"),FieldDisplay(entry,field,names));
        }
        foreach(var ev in Model.Rows(book,"events")){
            foreach(var field in new[]{Tuple.Create("title","Título"),Tuple.Create("when","Momento"),Tuple.Create("desc","Descripción"),
                Tuple.Create("declaredState","Estado declarado"),Tuple.Create("stateValue","Valor declarado"),
                Tuple.Create("perspective","Perspectiva"),Tuple.Create("factSource","Fuente")})
                yield return new SearchSource(ev,field.Item1,"Cronología",field.Item2,S(ev,field.Item1));
            foreach(var state in Continuity.ExtraStates(ev))
                foreach(string field in new[]{"name","value","perspective","source"})
                    yield return new SearchSource(ev,"state:"+S(state,"id")+":"+field,"Cronología",S(state,"name"),S(state,field));
            string name;
            if(names.TryGetValue(S(ev,"place"),out name))yield return new SearchSource(ev,"place","Cronología","Lugar",name);
            if(ev.ContainsKey("participants"))
                foreach(string id in A(ev,"participants").Cast<string>().Distinct(StringComparer.Ordinal))
                    if(names.TryGetValue(id,out name))yield return new SearchSource(ev,"participant:"+id,"Cronología","Participante",name);
        }
    }

    System.Threading.Tasks.Task<ProjectSearchIndex> PrepareProjectSearch(){
        if(indexedSearchBook!=book){indexedSearchBook=book;projectSearch=new ProjectSearchIndex();searchPreparation=null;}
        if(searchPreparation!=null&&searchRevision==editRevision&&!searchPreparation.IsFaulted)return searchPreparation;
        var sources=SearchSources().ToArray();
        var index=projectSearch;
        long revision=editRevision;searchRevision=revision;
        searchPreparation=System.Threading.Tasks.Task.Run(()=>{index.Synchronize(revision,sources);return index;});
        return searchPreparation;
    }

    internal static void SelectSearchMatch(TextBoxBase box,SearchHit hit){
        LocateSearchMatch(box.Text,hit,box.Select);
        box.Focus();box.ScrollToCaret();
    }
    internal static void LocateSearchMatch(string displayed,SearchHit hit,Action<int,int> select){
        int start=hit.Offset,length=hit.Length;
        if(displayed!=hit.Content&&ManuscriptReplacement.Normalize(displayed)==ManuscriptReplacement.Normalize(hit.Content)){
            int first=ManuscriptReplacement.Normalize(hit.Content.Substring(0,start)).Length;
            int last=first+ManuscriptReplacement.Normalize(hit.Match).Length;
            Func<int,int> locate=position=>{
                int raw=0;
                for(int counted=0;counted<position&&raw<displayed.Length;counted++,raw++)
                    if(displayed[raw]=='\r'&&raw+1<displayed.Length&&displayed[raw+1]=='\n')raw++;
                return raw;
            };
            start=locate(first);length=locate(last)-start;
        }
        if(start+length<=displayed.Length&&ManuscriptReplacement.Normalize(displayed.Substring(start,length))==ManuscriptReplacement.Normalize(hit.Match))
            select(start,length);
    }

    void OpenSearchHit(SearchHit hit){
        var source=hit.Source;
        if(source.Section=="Universo"){ShowEntry(source.Record);return;}
        if(source.Section=="Cronología"){ShowEvent(source.Record);return;}
        SetChapter(source.Record);Switch("Manuscrito");
        if(source.Key.Item2=="html"){
            SelectSearchMatch(text,hit);desk.Schedule(false);
        }else if(source.Label=="Nota al pie")EditFootnote(source.Member,hit);
        else if(source.Label=="Comentario")EditComment(source.Member,hit);
        else if(source.Key.Item2=="note"||source.Key.Item2=="synopsis"){
            OpenDrawer(true,false);drawerMode.SelectedIndex=source.Key.Item2=="note"?2:0;
            SelectSearchMatch(source.Key.Item2=="note"?noteBox:synopsisBox,hit);
        }
    }

    void SearchProject(){FindInBooks(false);}
    void SearchSaga(){FindInBooks(saga!=null);}
    void FindInBooks(bool all){
        foreach(var editor in Editors)editor.Sync();
        var volumeNames=new Dictionary<D,string>();
        System.Threading.Tasks.Task<ProjectSearchIndex> prepared;
        if(all){
            foreach(var volume in saga.Books)
                foreach(var c in Model.Rows(volume,"chapters"))volumeNames[c]=Model.Name(volume);
            var sources=SearchSources(true).ToArray();
            long revision=editRevision;
            prepared=System.Threading.Tasks.Task.Run(()=>{
                var index=new ProjectSearchIndex();index.Synchronize(revision,sources);return index;
            });
        }else prepared=PrepareProjectSearch();
        const int pageSize=200;
        using(var form=WorkspaceDialog(all?Locale.T("Buscar en la saga"):Locale.T("Buscar en toda la novela")))
        using(var grid=ResultGrid())
        using(var debounce=new Timer{Interval=170}){
            var input=new TextBox{Width=280,BackColor=Surface.Field,ForeColor=Surface.Ink,AccessibleName=Locale.T("Texto que buscar")};
            var scope=new StudioCombo{DropDownStyle=ComboBoxStyle.DropDownList,Width=145,AccessibleName=Locale.T("Sección de la búsqueda")};
            scope.LocalizedItems=true;scope.Items.AddRange(new[]{all?"Saga":"Toda la novela","Manuscrito","Universo","Cronología"});scope.SelectedIndex=0;
            var archived=new CheckBox{Text=Locale.T("Incluir archivadas"),Checked=true,AutoSize=true,Margin=new Padding(8,7,5,4)};
            var count=new Label{AutoSize=true,Margin=new Padding(8,7,5,4),AccessibleName=Locale.T("Estado de la búsqueda")};
            var panel=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(8,4,8,7)};
            panel.Controls.Add(input);panel.Controls.Add(scope);panel.Controls.Add(archived);
            var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(5,7,5,0)};
            var results=new SearchPage();
            long page=0;
            bool closing=false,replace=false,loading=false;
            int generation=0;
            SearchHit chosen=null;
            System.Threading.CancellationTokenSource active=null;
            grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None;
            foreach(var column in new[]{Tuple.Create("Sección",110f),Tuple.Create("Documento o ficha",220f),Tuple.Create("Campo",158f),Tuple.Create("Fragmento",370f)})
                grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=column.Item1,ReadOnly=true,MinimumWidth=96,
                    AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill,FillWeight=column.Item2,SortMode=DataGridViewColumnSortMode.NotSortable});
            grid.VirtualMode=true;
            grid.CellValueNeeded+=(s,e)=>{
                if(e.RowIndex<0||e.RowIndex>=results.Hits.Count)return;
                var hit=results.Hits[e.RowIndex];
                switch(e.ColumnIndex){
                    case 0:e.Value=Locale.T(hit.Source.Section);break;
                    case 1:e.Value=(volumeNames.ContainsKey(hit.Source.Record)?volumeNames[hit.Source.Record]+"  /  ":"")+hit.Source.Heading;break;
                    case 2:e.Value=Locale.T(hit.Source.Label);break;
                    case 3:e.Value=hit.Snippet();break;
                }
            };
            Action open=()=>{
                if(loading||grid.CurrentRow==null||grid.CurrentRow.Index>=results.Hits.Count)return;
                chosen=results.Hits[grid.CurrentRow.Index];form.Close();
            };
            var openButton=Surface.Button("Abrir resultado",open,true);
            Action run=null;
            var previous=ActionButton("Página anterior",()=>{if(page>0){page--;run();}});
            var next=ActionButton("Página siguiente",()=>{if((page+1)*pageSize<results.Total){page++;run();}});
            Action actions=()=>{
                openButton.Enabled=!loading&&grid.CurrentRow!=null&&results.Hits.Count>0;
                previous.Enabled=!loading&&page>0;
                next.Enabled=!loading&&(page+1)*pageSize<results.Total;
            };
            Action invalidate=()=>{
                generation++;
                if(active!=null)active.Cancel();
                loading=true;grid.RowCount=0;results=new SearchPage();actions();
            };
            run=async ()=>{
                debounce.Stop();invalidate();int ticket=generation;
                string term=input.Text.Trim(),section=scope.SelectedIndex>0?Convert.ToString(scope.SelectedItem):"";
                bool includeArchived=archived.Checked;
                if(term==""){loading=false;count.Text=Locale.T("Escribe para buscar.");actions();return;}
                long skip=page*pageSize;
                var request=new System.Threading.CancellationTokenSource();active=request;var cancellation=request.Token;
                count.Text=Locale.T("Buscando…");
                try{
                    var index=await prepared;
                    if(closing||cancellation.IsCancellationRequested)return;
                    var answer=await System.Threading.Tasks.Task.Run(()=>index.Find(term,section,includeArchived,skip,pageSize,cancellation),cancellation);
                    if(closing||generation!=ticket)return;
                    results=answer;grid.RowCount=answer.Hits.Count;
                    if(answer.Hits.Count>0)grid.CurrentCell=grid.Rows[0].Cells[0];
                    count.Text=answer.Total==0?Locale.T("Sin coincidencias."):Locale.F("{0}–{1} de {2} coincidencias", (skip+1), (skip+answer.Hits.Count), answer.Total);
                }catch(OperationCanceledException){}
                catch(Exception error){if(!closing&&generation==ticket)count.Text=error.Message;}
                finally{
                    if(active==request)active=null;
                    request.Dispose();
                    if(!closing&&generation==ticket){loading=false;actions();}
                }
            };
            Action schedule=()=>{page=0;invalidate();count.Text=input.Text.Trim()==""?Locale.T("Escribe para buscar."):Locale.T("Buscando…");debounce.Stop();debounce.Start();};
            input.TextChanged+=(s,e)=>schedule();scope.SelectedIndexChanged+=(s,e)=>schedule();archived.CheckedChanged+=(s,e)=>schedule();
            debounce.Tick+=(s,e)=>run();
            var replaceButton=ActionButton("Reemplazar en manuscrito…",()=>{replace=true;form.Close();});
            var close=ActionButton("Cerrar",()=>form.Close());
            footer.Controls.Add(openButton);footer.Controls.Add(previous);footer.Controls.Add(next);if(!all)footer.Controls.Add(replaceButton);
            footer.Controls.Add(close);footer.Controls.Add(count);
            grid.SelectionChanged+=(s,e)=>actions();
            grid.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0)open();};
            grid.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;open();}};
            input.KeyDown+=(s,e)=>{
                if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;if(loading)run();else open();}
                if(e.KeyCode==Keys.Down&&grid.RowCount>0){e.SuppressKeyPress=true;grid.Focus();}
            };
            form.FormClosed+=(s,e)=>{closing=true;debounce.Stop();if(active!=null)active.Cancel();};
            form.Controls.Add(grid);form.Controls.Add(footer);form.Controls.Add(panel);form.CancelButton=close;
            count.Text=Locale.T("Escribe para buscar.");actions();form.ActiveControl=input;form.ShowDialog(this);
            if(chosen!=null){
                var volume=all&&chosen.Source.Section=="Manuscrito"?saga.Owner(chosen.Source.Record):book;
                var target=volume==book?this:GoVolume(volume,false);
                target.OpenSearchHit(chosen);
            }
            else if(replace)ReviewManuscriptReplacement(true,input.Text);
        }
    }
    static RichTextBox RevisionPane(Panel panel,string title,string content,string rtf) {
        var paper=new Panel{Dock=DockStyle.Fill,Padding=new Padding(20,18,20,18),BackColor=SystemColors.Window};
        var box=new RichTextBox{ReadOnly=true,Dock=DockStyle.Fill,BackColor=SystemColors.Window,ForeColor=SystemColors.WindowText,
            MaxLength=Int32.MaxValue,BorderStyle=BorderStyle.None,DetectUrls=false,HideSelection=false,
            AccessibleName=title,Font=new Font("Georgia",12),Text=content};
        if(rtf.StartsWith(@"{\rtf",StringComparison.Ordinal)){try{box.Rtf=rtf;}catch(ArgumentException){box.Text=content;}}
        paper.Controls.Add(box);panel.Controls.Add(paper);
        var label=new Label{Dock=DockStyle.Top,Text=title,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft,Padding=new Padding(8,5,8,5),AutoEllipsis=true};
        Surface.FitCaption(label);panel.Controls.Add(label);
        return box;
    }
    bool ReviewRevision(D previous) {
        using(var f=WorkspaceDialog(Locale.T("Comparar copias del capítulo"))) {
            var panes=new StudioSplit{Dock=DockStyle.Fill,Width=960,SplitterDistance=480};
            var oldView=RevisionPane(panes.Panel1,S(previous,"label")+" · "+S(previous,"date"),Model.Plain(S(previous,"html")),S(previous,"nativeRtf"));
            var newView=RevisionPane(panes.Panel2,"Capítulo actual",text.Text,text.Rtf);
            var navigation=new ReviewStrip(oldView,newView,null);
            var actions=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=FlowDirection.RightToLeft};
            var close=ActionButton("Cerrar",()=>f.Close());f.CancelButton=close;
            actions.Controls.Add(close);actions.Controls.Add(ActionButton("Restaurar copia seleccionada",()=>{
                if(MessageBox.Show(f,Locale.T("El texto actual se guardará en el historial antes de restaurar."),Locale.T("Restaurar capítulo"),MessageBoxButtons.OKCancel)==DialogResult.OK)f.DialogResult=DialogResult.OK;
            }));
            f.Controls.Add(panes);f.Controls.Add(actions);f.Controls.Add(navigation);

            return f.ShowDialog(this)==DialogResult.OK;
        }
    }
}
}

namespace WorldDesktop {
internal partial class Studio {
    readonly Dictionary<string,ToolStripButton> sectionButtons=new Dictionary<string,ToolStripButton>();
    readonly Label listHeading=new Label{Dock=DockStyle.Top,Height=35,TextAlign=ContentAlignment.MiddleLeft,ForeColor=Yellow};
    readonly TableLayoutPanel empty=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=1,BackColor=Surface.Canvas};
    readonly Label emptyTitle=new Label{AutoSize=true,ForeColor=Surface.Ink,Font=new Font("Segoe UI",18)};
    readonly Label emptyHint=new Label{AutoSize=true,MaximumSize=new Size(370,0),Margin=new Padding(3,4,3,14)};
    Button firstAction;
    ToolStripButton quickSave;
    Action emptyAction;

    void BuildStudioNavigation() {
        split.Panel1.Controls.Add(listHeading);nav.AccessibleName=Locale.T("Elementos de la sección");
        text.AccessibleName=Locale.T("Texto del capítulo");details.AccessibleName=Locale.T("Campos de la ficha o elemento");
        details.HideSelection=false;
        details.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter&&view=="Universo"){e.SuppressKeyPress=true;Safe(EditDetail);}};
        details.Resize+=(s,e)=>{if(details.Columns.Count==2)details.Columns[1].Width=Math.Max(150,details.ClientSize.Width-details.Columns[0].Width-5);};

        var intro=new FlowLayoutPanel{AutoSize=true,Anchor=AnchorStyles.None,FlowDirection=FlowDirection.TopDown,WrapContents=false};
        firstAction=Surface.Button("",()=>Safe(()=>{if(emptyAction!=null)emptyAction();}),true);
        intro.Controls.Add(emptyTitle);intro.Controls.Add(emptyHint);intro.Controls.Add(firstAction);empty.Controls.Add(intro);
        page.Controls.Add(empty);page.Controls.SetChildIndex(empty,0);empty.Visible=false;
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {
        if(book!=null&&keyData==(Keys.Control|Keys.F1)){FoldRibbon();return true;}
        if(book!=null&&keyData==(Keys.Control|Keys.J)){Safe(JumpToChapter);return true;}
        if(book!=null&&keyData==(Keys.Control|Keys.Shift|Keys.L)){ToggleNavigator();return true;}
        if(!split.Panel1Collapsed&&split.Panel1.ContainsFocus&&
            (keyData==(Keys.Alt|Keys.Left)||keyData==(Keys.Alt|Keys.Right))){
            ChangeNavigatorWidth(keyData==(Keys.Alt|Keys.Left)?-24:24);
            return true;
        }
        if(inspector!=null&&inspector.ContainsFocus){
            if(keyData==(Keys.Control|Keys.PageDown)||keyData==(Keys.Control|Keys.PageUp)){
                drawerMode.MoveBy(keyData==(Keys.Control|Keys.PageDown)?1:-1);return true;
            }
            if(keyData==Keys.Escape){OpenDrawer(false);return true;}
            if(keyData==(Keys.Alt|Keys.Left)||keyData==(Keys.Alt|Keys.Right)){
                preferredDrawerWidth=Math.Max(240,Math.Min(640,preferredDrawerWidth+(keyData==(Keys.Alt|Keys.Left)?32:-32)));
                LayoutDrawer();SaveDrawerPreferences();return true;
            }
        }
        if(fullscreen&&keyData==Keys.Escape){Safe(ToggleFocus);return true;}
        if(keyData==(Keys.Control|Keys.K)){CommandPalette();return true;}
        if(book!=null){
            string[] sections={"Manuscrito","Universo","Mapa","Cronología","Tipos"};
            int digit=(int)(keyData & Keys.KeyCode)-(int)Keys.D1;
            if((keyData & Keys.Modifiers)==Keys.Control && digit>=0 && digit<sections.Length){
                Safe(()=>Switch(sections[digit]));return true;
            }
            if(keyData==Keys.F6){
                if(!split.Panel1Collapsed && !nav.ContainsFocus && !chapterTree.ContainsFocus){if(view=="Manuscrito")chapterTree.Focus();else nav.Focus();}
                else if(empty.Visible)firstAction.Focus();
                else if(text.Visible)text.Focus();
                else if(details.Visible)details.Focus();
                else tools.Focus();
                return true;
            }
        }
        return base.ProcessCmdKey(ref msg,keyData);
    }
    static IEnumerable<Control> Descendants(Control root){
        foreach(Control child in root.Controls){yield return child;foreach(Control nested in Descendants(child))yield return nested;}
    }
    void CheckDossierEditing(){
        book=Model.New("Prueba del organizador");
        var type=new L{"Ensayo","Layers","8fa9ce","",new L{Model.Obj("key","points","label","Puntos","kind","number","group","Datos","choices",new L())}};
        A(book,"cats").Add(type);
        var r=Model.Entry("Inicial","Ensayo");Model.Fields(r)["legado"]="persistente";
        A(book,"entries").Add(r);entity=r;ResetFilter();Switch("Universo");
        var fresh=Model.Entry("","Ensayo");
        for(int pass=0;pass<3;pass++){
            bool cancel=pass==0,create=pass==2;
            D target=create?fresh:r;
            Exception failure=null;
            using(var t=new Timer{Interval=100}){
                t.Tick+=(sender,args)=>{
                    var window=Application.OpenForms.OfType<AtlasWindow>().FirstOrDefault();
                    if(window==null)return;
                    t.Stop();
                    try{
                        var inputs=Descendants(window).OfType<TextBox>().ToList();
                        inputs.First(input=>input.AccessibleName=="Nombre").Text=create?Locale.T("Ficha nueva"):Locale.T("Revisada");
                        var number=inputs.First(input=>input.AccessibleName=="Puntos");
                        if(cancel){window.Modified=false;window.DialogResult=DialogResult.Cancel;return;}
                        number.Text=Locale.T("abc");
                        if(window.Commit()||Model.Name(target)!=(create?"":"Inicial"))
                            throw new InvalidDataException(Locale.T("Se aceptó un número inválido."));
                        number.Text="12";
                        if(!window.Commit())throw new InvalidDataException(Locale.T("La ficha válida no se pudo aplicar."));
                        window.Modified=false;window.DialogResult=DialogResult.OK;
                    }catch(Exception error){failure=error;window.Modified=false;window.DialogResult=DialogResult.Cancel;}
                };
                t.Start();EditEntryDraft(target,create,"");
            }
            if(failure!=null)throw failure;
            if(cancel&&Model.Name(r)!="Inicial")throw new InvalidDataException(Locale.T("Cancelar modificó la ficha."));
        }
        var records=Model.Rows(Model.Read(Model.Encode(book)),"entries").ToArray();
        if(records.Length!=2||Model.Name(records[0])!="Revisada"||
            S(Model.Fields(records[0]),"points")!="12"||S(Model.Fields(records[0]),"legado")!="persistente"||
            Model.Name(records[1])!="Ficha nueva"||S(Model.Fields(records[1]),"points")!="12")
            throw new InvalidDataException(Locale.T("Error en el recorrido de creación, edición y reapertura."));
        book=null;entity=null;indexedSearchBook=null;projectSearch=null;searchPreparation=null;lastFieldBatch=null;recovery.Stop();dirty=false;
    }
    void VerifyWritingRibbon(){
        var tabs=tools.selector.Names;
        string[] names={"Edición","Estilo","Fuente","Composición","Vista","Revisión"};
        if(!tabs.SequenceEqual(names.Select(Locale.T)))throw new InvalidDataException(Locale.T("Secciones de la cinta incompletas."));
        foreach(var tab in tabs){
            tools.selector.SelectedIndex=Array.IndexOf(tools.selector.Names,tab);tools.PerformLayout();Application.DoEvents();tools.selector.Verify();
            var shown=Descendants(tools).OfType<ToolStrip>().Where(strip=>strip.Visible).ToArray();
            if(shown.Length!=1||shown[0].Items.Count<3||tools.selector.Height<36)throw new InvalidDataException(Locale.F("Cinta incompleta en {0}", tab));
            foreach(ToolStripItem item in shown[0].Items)
                if(item.Bounds.Left<0||item.Bounds.Bottom>shown[0].ClientSize.Height||item.Bounds.Right>shown[0].ClientSize.Width)
                    throw new InvalidDataException(Locale.F("Control fuera de la cinta: {0}", item.AccessibleName));
        }
        tools.selector.SelectedIndex=0;text.Focus();text.Select(text.TextLength,0);
        string before=text.Text;text.SelectedText=" añadido";string after=text.Text;UpdateEditingCommands();
        ribbonUndo.PerformClick();if(text.Text!=before)throw new InvalidDataException(Locale.T("Deshacer no recuperó el texto anterior."));
        ribbonRedo.PerformClick();if(text.Text!=after)throw new InvalidDataException(Locale.T("Rehacer perdió la operación."));
        ribbonUndo.PerformClick();
    }
    void CaptureWorkspace(string path,Rectangle region){
        using(var image=new Bitmap(region.Width,region.Height)){
            using(var graphics=Graphics.FromImage(image))graphics.CopyFromScreen(region.Location,Point.Empty,region.Size);
            image.Save(path,System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    void WaitForMapFrame(){
        // Drain pending layout and painting without forcing a fresh redraw of damaged pixels.
        Application.DoEvents();
        graph.Update();
        if(Environment.OSVersion.Platform==PlatformID.Win32NT){
            GdiFlush();
            DwmFlush();
        }
    }
    internal static int MapDifferences(Bitmap a,Bitmap b,out Rectangle bounds){
        bounds=Rectangle.Empty;
        if(a.Size!=b.Size)throw new InvalidDataException("MAP_GEOMETRY");
        var rect=new Rectangle(Point.Empty,a.Size);
        var mode=System.Drawing.Imaging.ImageLockMode.ReadOnly;
        var format=System.Drawing.Imaging.PixelFormat.Format24bppRgb;
        var left=a.LockBits(rect,mode,format);
        try{
            var right=b.LockBits(rect,mode,format);
            try{
                int changed=0,minX=a.Width,minY=a.Height,maxX=-1,maxY=-1;
                byte[] source=new byte[a.Width*3],target=new byte[source.Length];
                for(int y=0;y<a.Height;y++){
                    Marshal.Copy(IntPtr.Add(left.Scan0,y*left.Stride),source,0,source.Length);
                    Marshal.Copy(IntPtr.Add(right.Scan0,y*right.Stride),target,0,target.Length);
                    for(int i=0;i<source.Length;i+=3){
                        if(source[i]==target[i]&&source[i+1]==target[i+1]&&source[i+2]==target[i+2])continue;
                        int x=i/3;changed++;
                        minX=Math.Min(minX,x);maxX=Math.Max(maxX,x);minY=Math.Min(minY,y);maxY=y;
                    }
                }
                if(changed!=0)bounds=Rectangle.FromLTRB(minX,minY,maxX+1,maxY+1);
                return changed;
            }finally{b.UnlockBits(right);}
        }finally{a.UnlockBits(left);}
    }
    void VerifyScrollRepaint(string folder){
        if(StudioSplit.BoundDistance(80,900,10,216,430,560)!=216||
            StudioSplit.BoundDistance(800,900,10,216,430,560)!=460||
            StudioSplit.BoundDistance(300,600,10,216,430,560)!=-1)
            throw new InvalidDataException("Los límites del divisor permiten solapar los paneles.");
        var before=Path.Combine(folder,"mapa-antes-de-desplazar.png");
        var after=Path.Combine(folder,"mapa-tras-desplazar.png");
        bool hidden=navigatorHidden;
        int width=split.SplitterDistance;
        try{
            navigatorHidden=false;LayoutNavigator();width=split.SplitterDistance;
            var records=Enumerable.Range(1,120).Select(i=>Model.Entry("Nodo de prueba "+i,"Personajes")).ToList();
            graph.Display(entity,records,null,true,100,"Prueba de desplazamiento");
            graph.Focus();WaitForMapFrame();
            int height=graph.ClientSize.Height;
            var area=graph.ClientRectangle;
            area.Inflate(-7,-7);area.Width-=SystemInformation.VerticalScrollBarWidth;
            var desktop=graph.RectangleToScreen(area);
            CaptureWorkspace(before,desktop);
            for(int i=1;i<=36;i++){
                graph.ScrollTo(new Point(0,i*Math.Max(71,height/36+1)));Application.DoEvents();
            }
            if(graph.AutoScrollPosition.Y>=-height)
                throw new InvalidDataException("La prueba no pudo desplazar el mapa más allá de la primera pantalla.");
            int movedWidth=StudioSplit.BoundDistance(width+32,split.ClientSize.Width,split.SplitterWidth,
                split.Panel1MinSize,split.Panel2MinSize,split.MaximumDistance);
            if(movedWidth==width)movedWidth=StudioSplit.BoundDistance(width-32,split.ClientSize.Width,
                split.SplitterWidth,split.Panel1MinSize,split.Panel2MinSize,split.MaximumDistance);
            if(movedWidth<0||movedWidth==width)
                throw new InvalidDataException("La ventana no deja espacio para comprobar el movimiento del separador.");
            for(int i=0;i<8;i++){
                split.SetDistance(movedWidth);Application.DoEvents();
                if(split.SplitterDistance==width)throw new InvalidDataException("MAP_SPLITTER");
                split.SetDistance(width);Application.DoEvents();
            }
            graph.ScrollTo(Point.Empty);WaitForMapFrame();
            if(split.SplitterDistance!=width||graph.AutoScrollPosition!=Point.Empty||
                graph.RectangleToScreen(area)!=desktop||graph.ClientSize.Height!=height)
                throw new InvalidDataException("MAP_GEOMETRY");
            CaptureWorkspace(after,desktop);
            using(var initial=new Bitmap(before))using(var final=new Bitmap(after)){
                Rectangle bounds;int count=MapDifferences(initial,final,out bounds);
                if(count!=0)throw new InvalidDataException("MAP_PIXELS "+count+" "+bounds);
            }
        }finally{
            split.SetDistance(width);navigatorHidden=hidden;LayoutNavigator();graph.ScrollTo(Point.Empty);DrawPage();
        }
    }

    void VerifyDropDowns(string folder){
        foreach(var tab in tools.selector.Names){
            tools.selector.SelectedIndex=Array.IndexOf(tools.selector.Names,tab);tools.PerformLayout();Application.DoEvents();tools.selector.Verify();
            var strip=Descendants(tools).OfType<ToolStrip>().Single(item=>item.Visible);
            foreach(var dropdown in strip.Items.OfType<ToolStripDropDownButton>()){
                dropdown.ShowDropDown();
                try{
                    Application.DoEvents();
                    var menu=dropdown.DropDown;
                    if(!menu.Visible||menu.Width<80||menu.Height<16||!Screen.FromControl(strip).Bounds.Contains(menu.Bounds))
                        throw new InvalidDataException(Locale.F("Desplegable fuera de pantalla en {0} / {1}", tab, dropdown.Text));
                    foreach(var item in menu.Items.Cast<ToolStripItem>().Where(item=>item.Available)){
                        int required=TextRenderer.MeasureText(item.Text,item.Font).Width+12;
                        if(item.Width<required)throw new InvalidDataException(Locale.F("Texto cortado en {0} / {1} / {2}", tab, dropdown.Text, item.Text));
                    }
                    string name=tab+"-"+dropdown.Text;
                    CaptureWorkspace(Path.Combine(folder,"desplegable-"+String.Concat(name.Select(ch=>Path.GetInvalidFileNameChars().Contains(ch)?'-':ch))+".png"),menu.Bounds);
                }finally{dropdown.HideDropDown();}
            }
        }
    }

    internal void CloseVerification(){
        if(!Program.VerificationMode)throw new InvalidOperationException();
        // This form contains only generated QA data. Follow the normal close/dispose lifecycle.
        recovery.Stop();dirty=false;Close();
    }
    internal void VerifyWorkspace(string folder){
        Directory.CreateDirectory(folder);
        string log=Path.Combine(folder,"matriz.csv");
        var failures=new List<string>();
        var monitor=Screen.PrimaryScreen;
        PerformLayout();Application.DoEvents();
        int dpi;
        using(var graphics=CreateGraphics())dpi=(int)Math.Round(graphics.DpiX);
        int width=monitor.Bounds.Width,height=monitor.Bounds.Height,scale=(int)Math.Round(dpi*100.0/96);
        string observed=width+"x"+height+"@"+scale;
        Action<string,string,string> logRow=(scope,result,detail)=>File.AppendAllText(log,
            width+","+height+","+scale+","+ClientSize.Width+",\""+scope+"\","+result+",\""+detail.Replace("\"","\"\"").Replace("\r"," ").Replace("\n"," ")+"\""+Environment.NewLine);
        File.WriteAllText(log,"ancho_pantalla,alto_pantalla,escala_pct,ancho_cliente,vista,resultado,detalle"+Environment.NewLine);
        Action<string,Action> check=(scope,action)=>{
            try{action();logRow(scope,"OK","");}
            catch(Exception error){failures.Add(scope+": "+error.Message);logRow(scope,"FALLO",error.Message);}
        };
        try{
            string expected=Environment.GetEnvironmentVariable("WD_QA_SCREEN");
            if(!String.IsNullOrEmpty(expected)&&!String.Equals(expected,observed,StringComparison.OrdinalIgnoreCase)){
                logRow("Entorno","NO_EJECUTADO","Configuración solicitada "+expected+"; observada "+observed);
                throw new InvalidDataException(Locale.F("La sesión de Windows usa {0}. Se solicitó {1}.", observed, expected));
            }
            check("Ctrl+K / Biblioteca",CheckActionSearch);
            logRow("UI","INFO",Input.Native?"WPF + WinForms":"WinForms");
            check("Input / Atlas",()=>Input.VerifyDialogs((name,window)=>{
                window.Update();Application.DoEvents();
                var rect=window.RectangleToScreen(window.ClientRectangle);
                if(Screen.FromControl(window).Bounds.Contains(rect))CaptureWorkspace(Path.Combine(folder,name+".png"),rect);
            }));
            if(Input.Native)check("WPF / Tipos",()=>WindowsFields.Category(this,Model.New("QA"),()=>null,true));
            check("Unicode / Recuento",CheckWordCounter);
            check("Biblioteca / Catálogo y distribución",()=>VerifyLibraryWorkspace(folder));
            check("Universo / Crear y editar ficha",CheckDossierEditing);
            check("Manuscrito / Composición de notas",VerifyPrintNotes);
            check("Instalación / Idiomas y tamaños",Locale.VerifySetupLayout);
            check("Manuscrito / Cinta e inspector (8 idiomas)",SectionStrip.VerifyMatrix);
            book=Model.New("Verificación de interfaz");
            chapter=Model.Chapter("Capítulo de prueba","Acto I");A(book,"chapters").Add(chapter);
            chapter["html"]=Model.Html("Texto de prueba para las reglas y la composición.");
            entity=Model.Entry("Ficha de prueba","Personajes");A(book,"entries").Add(entity);node=entity;
            A(book,"events").Add(Model.Obj("id",Model.Id(),"title","Encuentro","when","Día uno","chapter",S(chapter,"id"),"desc","Prueba de cronología."));
            LoadText();
            foreach(string section in new[]{"Manuscrito","Universo","Mapa","Cronología","Tipos"}){
                Switch(section);PerformLayout();Application.DoEvents();
                check(section+" / Captura",()=>CaptureWorkspace(Path.Combine(folder,section+"-"+observed+".png"),RectangleToScreen(ClientRectangle)));
                check(section+" / Cabecera y pie",()=>{
                    if(!breadcrumb.Visible||!status.Visible||head.ClientSize.Height<head.Font.Height||
                        status.ClientSize.Height-status.Padding.Vertical<status.Font.Height)
                        throw new InvalidDataException(Locale.T("Recorte de cabecera o pie."));
                });
                if(section=="Mapa")check("Mapa / Repintado tras desplazar y mover separador",()=>VerifyScrollRepaint(folder));
                if(section!="Manuscrito")continue;
                check(section+" / Folio",()=>{
                    if(desk.MeasuredPages<1||desk.PageBounds.Width<=0)throw new InvalidDataException(Locale.T("Hoja sin dimensiones."));
                });
                check(section+" / Ctrl+K",CheckActionSearch);
                if(verifyDesktop!=null)check(section+" / WPF",verifyDesktop);
                check(section+" / Cinta",VerifyWritingRibbon);
                check(section+" / Desplegables",()=>VerifyDropDowns(folder));
                check(section+" / Inspector",()=>VerifyInspectorWorkflow(folder));
            }
        }finally{recovery.Stop();}
        if(failures.Count>0)throw new InvalidDataException(String.Join(Environment.NewLine,failures));
    }
    internal void VerifyInstalledProject(string filename){
        var full=Path.GetFullPath(filename);
        string original=Model.Hash(full);
        try{
            Open(full);
            if(book==null||!Same(full)||hash!=original||dirty)
                throw new InvalidDataException(Locale.T("La aplicación instalada no abrió el proyecto guardado."));
            if(chapter!=null&&!Model.S(chapter,"nativeRtf").StartsWith(@"{\rtf",StringComparison.Ordinal)
                &&ImagePositions.Text(text)!=Model.Plain(S(chapter,"html")))
                throw new InvalidDataException(Locale.T("La aplicación instalada no cargó el cuerpo del capítulo previsto."));
            if(Model.Hash(full)!=original)
                throw new InvalidDataException(Locale.T("La apertura modificó el archivo existente."));
        }finally{
            if(lease!=null){lease.Dispose();lease=null;}
        }
    }
    internal void VerifyPerformance(string projectFile,string report){
        const int trials=30;
        var samples=new List<Tuple<string,int,double,long>>();
        Action<string,int,Action> sample=(operation,trial,action)=>{
            var elapsed=Stopwatch.StartNew();action();elapsed.Stop();
            if(trial>0){
                using(var process=Process.GetCurrentProcess())
                    samples.Add(Tuple.Create(operation,trial,elapsed.Elapsed.TotalMilliseconds,process.WorkingSet64));
            }
        };
        try{
            Show();
            sample("apertura_primera_sesion",1,()=>{Open(projectFile);Application.DoEvents();});
            if(book==null||chapter==null)throw new InvalidDataException(Locale.T("La medición necesita un proyecto con manuscrito."));
            var chapters=Model.Rows(book,"chapters").ToArray();
            var entries=Model.Rows(book,"entries").ToArray();
            if(chapters.Length<2||entries.Length==0)throw new InvalidDataException(Locale.T("La medición necesita dos capítulos y una ficha."));
            var search=new ProjectSearchIndex();
            var cancel=System.Threading.CancellationToken.None;
            string query=WordPattern.Matches(text.Text).Cast<Match>().Select(match=>match.Value).FirstOrDefault(word=>word.Length>=3);
            if(query==null)throw new InvalidDataException(Locale.T("El capítulo inicial debe contener texto de referencia."));
            sample("construccion_indice",1,()=>search.Synchronize(1,SearchSources()));
            string root=S(entries[0],"id");
            for(int i=0;i<=trials;i++){
                sample("cambio_capitulo",i,()=>{
                    SetChapter(chapters[(i+1)%chapters.Length]);DrawPage();
                    if(desk.MeasuredPages<1)throw new InvalidDataException(Locale.T("Folio sin páginas durante la medición."));
                    Update();
                });
                sample("edicion_y_repintado",i,()=>{
                    text.Select(text.TextLength,0);text.SelectedText=" x";text.Update();
                });
                sample("busqueda",i,()=>{
                    if(search.Find(query,"Manuscrito",false,0,20,cancel).Total==0)
                        throw new InvalidDataException(Locale.T("La búsqueda dejó de encontrar su término de control."));
                });
                sample("mapa_local",i,()=>{
                    bool truncated;
                    if(ProjectGraph().Explore(root,EdgeDirection.Both,null,2,500,out truncated).Count==0&&
                        ProjectGraph().Node(root)==null)throw new InvalidDataException(Locale.T("El mapa perdió el nodo de control."));
                });
                sample("guardado_durable",i,()=>{
                    if(!Save(false))throw new IOException(Locale.T("Falló un guardado del proyecto de prueba."));
                });
            }
            if(Model.Hash(projectFile)!=hash)throw new InvalidDataException(Locale.T("El proyecto confirmado no coincide con su huella."));
        }finally{
            var csv=new StringBuilder("operacion,ensayo,milisegundos,rss_bytes"+Environment.NewLine);
            foreach(var item in samples)csv.AppendLine(String.Format(CultureInfo.InvariantCulture,
                "{0},{1},{2:F3},{3}",item.Item1,item.Item2,item.Item3,item.Item4));
            File.WriteAllText(report,csv.ToString(),Encoding.UTF8);
            recovery.Stop();
            DrainBeforeTransition();
            if(lease!=null){lease.Dispose();lease=null;}
            Hide();
        }
    }
    internal void CheckNavigation() {
        book=Model.New("Prueba de navegación");
        try {
            foreach(var section in new[]{"Manuscrito","Universo","Mapa","Cronología","Tipos"}){
                Switch(section);
                if(!sectionButtons[section].Checked ||sectionButtons.Values.Count(b=>b.Checked)!=1)
                    throw new InvalidDataException(Locale.T("Selección de sección incorrecta."));
                if(section!="Tipos" && (emptyAction==null || firstAction.Text.Length==0 || nav.Items.Count!=0))
                    throw new InvalidDataException(Locale.T("Inicio de sección incompleto."));
            }
            chapter=Model.Chapter("Capítulo de prueba","");A(book,"chapters").Add(chapter);
            Switch("Manuscrito");
            if(nav.Items.Count!=1 || chapterTree.SelectedNode==null || chapterTree.SelectedNode.Tag!=chapter)
                throw new InvalidDataException(Locale.T("El capítulo no aparece en el espacio de escritura."));
        } finally { book=null;chapter=null; }
    }
    void ShowFirstAction(string title,string hint,string caption,Action action) {
        details.Visible=graph.Visible=text.Visible=false;tools.Visible=false;empty.Visible=true;
        emptyTitle.Text=title;emptyHint.Text=hint;firstAction.Text=caption;emptyAction=action;
    }
    void UpdateStudioNavigation() {
        foreach(var pair in sectionButtons)pair.Value.Checked=pair.Key==view;
        tools.Visible=true;
        string heading=view=="Manuscrito"?"Capítulos":view=="Universo"?"Fichas":view=="Cronología"?"Acontecimientos":view=="Tipos"?"Tipos de interactor":"Nodos del mapa";
        listHeading.Text=Locale.T(heading)+"  ·  "+nav.Items.Count;
        if(view=="Manuscrito"&&chapter==null){
            head.Text=S(book,"name");
            ShowFirstAction(Locale.T("Tu primer capítulo"),Locale.T("Crea un capítulo para empezar a escribir. Puedes ordenar los capítulos más adelante."),Locale.T("Crear capítulo"),()=>EditChapter(true));
        }else if(view=="Universo"&&entity==null){
            head.Text=Locale.T("Universo");
            if(nav.Items.Count==0&&(finder.Text!=""||typeFilter.SelectedIndex>0||archiveFilter.SelectedIndex>0||Model.Rows(book,"entries").Any())){ShowFirstAction(Locale.T("Sin coincidencias"),Locale.T("Cambia el texto o el tipo para recuperar las fichas."),Locale.T("Quitar filtros"),()=>{ResetFilter();RefreshView();});return;}
            ShowFirstAction(Locale.T("Tu primera ficha"),Locale.T("Elige un tipo para describir un personaje, un lugar u otro elemento de tu novela."),Locale.T("Crear ficha"),()=>EditEntity(true));
        }else if(view=="Cronología"&&nav.Items.Count==0){
            ShowFirstAction(Locale.T("El primer acontecimiento"),Locale.T("Registra cuándo sucede y, si quieres, vincúlalo con un capítulo."),Locale.T("Crear acontecimiento"),()=>EditEvent(true));
        }else if(view=="Mapa"&&node==null){
            ShowFirstAction(Locale.T("Mapa de relaciones"),Locale.T("Crea una ficha para empezar. Al relacionarla con otras fichas o capítulos, podrás recorrer los vínculos aquí."),Locale.T("Crear ficha"),()=>EditEntity(true));
        }
    }
}
}

namespace WorldDesktop {
internal partial class Studio {
    void Drop(string title,params Tuple<string,Action>[] items){
        var drop=new ToolStripDropDownButton(Locale.T(title));drop.DropDown.Renderer=new StudioRenderer(false);
        foreach(var pair in items){
            var action=pair.Item2;
            drop.DropDownItems.Add(Locale.T(pair.Item1),null,(s,e)=>Safe(action));
        }
        if(title=="Párrafo")drop.DropDownOpening+=(sender,args)=>{
            var metrics=NativeType.ReadParagraph(text);
            var align=metrics.Align;
            short[] values={1,3,4,2};
            for(int i=0;i<values.Length;i++)((ToolStripMenuItem)drop.DropDownItems[i]).Checked=(metrics.Mask&8)!=0&&align==values[i];
            ((ToolStripMenuItem)drop.DropDownItems[4]).Checked=text.SelectionBullet;
        };
        tools.Items.Add(drop);
    }
    static Tuple<string,Action> Choice(string name,Action action){return Tuple.Create(name,action);}
    void FormatChange(Action apply){
        if(chapter==null||view!="Manuscrito")return;
        apply();bodyDirty=true;Changed();desk.Schedule(true);FormatState();UpdateEditingCommands();text.Focus();
    }
    ToolStripButton ribbonUndo,ribbonRedo,ribbonCut,ribbonCopy;
    ToolStripButton RibbonAction(string label,Action action,string icon=null){
        var button=new ToolStripButton(label){AccessibleName=label,ToolTipText=label,AutoToolTip=false};
        if(icon!=null){button.Image=Surface.Glyph(icon,Surface.Navy);button.DisplayStyle=ToolStripItemDisplayStyle.ImageAndText;}
        button.Click+=(s,e)=>Safe(action);tools.Items.Add(button);return button;
    }
    void UpdateEditingCommands(){
        if(ribbonUndo==null||ribbonUndo.IsDisposed||ribbonCopy==null||ribbonCopy.IsDisposed)return;
        ribbonUndo.Enabled=text.CanUndo;ribbonRedo.Enabled=text.CanRedo;
        ribbonCut.Enabled=ribbonCopy.Enabled=text.SelectionLength>0;
    }
    void SelectParagraph(){
        string body=text.Text;int at=text.SelectionStart;
        int start=at==0?0:body.LastIndexOf('\n',at-1)+1;int end=body.IndexOf('\n',at);
        text.Select(start,(end<0?body.Length:end)-start);text.Focus();
    }
    void PageJump(){
        int total=desk.MeasuredPages;
        string raw=Input.Ask(this,"Ir a página",Locale.F("Página del capítulo (1–{0})", total),(desk.CurrentPage+1).ToString());
        if(raw==null)return;int pageNumber;
        if(!Int32.TryParse(raw,out pageNumber)||pageNumber<1||pageNumber>total)throw new InvalidDataException(Locale.F("La página debe estar entre 1 y {0}.", total));
        desk.Step(pageNumber-1-desk.CurrentPage);
    }
    void WritingTools(){
        tools.GroupNamed("Edición");
        RibbonAction(Locale.T("Taller narrativo"),()=>Workshop(false),"Taller");
        ribbonUndo=RibbonAction(Locale.T("Deshacer"),()=>{UndoEdit(false);UpdateEditingCommands();},"Deshacer");
        ribbonRedo=RibbonAction(Locale.T("Rehacer"),()=>{UndoEdit(true);UpdateEditingCommands();},"Rehacer");
        ribbonCut=RibbonAction(Locale.T("Cortar"),()=>{text.Cut();text.Focus();},"Cortar");
        ribbonCopy=RibbonAction(Locale.T("Copiar"),()=>{text.Copy();text.Focus();},"Copiar");
        Drop("Pegar",Choice("Con formato",()=>{text.Focus();text.Paste();}),Choice("Solo texto",()=>{text.Focus();PastePlain();}));
        Drop("Seleccionar",Choice("Párrafo actual",SelectParagraph),Choice("Todo el capítulo",()=>{text.SelectAll();text.Focus();}));
        RibbonAction(Locale.T("Buscar…"),Find);RibbonAction(Locale.T("Reemplazar…"),ReplaceMany);
        if(ManuscriptReplacement.Last(book)!=null)RibbonAction(Locale.T("Deshacer cambio…"),UndoManuscriptReplacement);
        FormatBar();
        RibbonAction(Locale.T("Color…"),TextColor);RibbonAction(Locale.T("Tachar"),()=>Style(FontStyle.Strikeout));
        Drop("Resaltado",Choice("Amarillo",()=>FormatChange(()=>text.SelectionBackColor=Yellow)),
            Choice("Quitar resaltado",()=>FormatChange(()=>text.SelectionBackColor=Color.Empty)));
        RibbonAction(Locale.T("Fuente y tamaño…"),FontDialog);
        tools.GroupNamed("Composición");
        Drop("Párrafo",Choice("Alinear a la izquierda",()=>Align(HorizontalAlignment.Left)),
            Choice("Centrar",()=>Align(HorizontalAlignment.Center)),Choice("Justificar",()=>FormatChange(()=>NativeType.Justify(text))),
            Choice("Alinear a la derecha",()=>Align(HorizontalAlignment.Right)),Choice("Activar o quitar viñetas",()=>FormatChange(()=>text.SelectionBullet=!text.SelectionBullet)));
        RibbonAction(Locale.T("Sangrías e interlineado…"),ParagraphLayout);
        Drop("Insertar",Choice("Raya de diálogo",()=>text.SelectedText="—"),Choice("Comillas angulares",()=>WrapSelection("«","»")),
            Choice("Separador de escena",()=>text.SelectedText="\n⁂\n"),Choice("Espacio inseparable",()=>text.SelectedText="\u00a0"),Choice("Imagen desde archivo…",InsertImage),
            Choice("Ajustar imagen seleccionada…",ResizeImage),Choice("Posición de imagen en DOCX…",SetImageFloating));
        Drop("Salto de página",Choice("Antes del párrafo actual",()=>ChangePageBreak(true)),
            Choice("Quitar del párrafo actual",()=>ChangePageBreak(false)));
        Drop("Tabla",Choice("Insertar tabla…",InsertTable),Choice("Eliminar tabla…",DeleteTable));
        RibbonAction(Locale.T("Notas al pie…"),EditFootnotes);
        RibbonAction(Locale.T("Papel y márgenes…"),PageSetup);
        RibbonAction(Locale.T("Plantillas de interior…"),ChooseBookInterior);
        tools.GroupNamed("Vista");
        Drop("Zoom",new[]{0,75,100,125,150,200}.Select(percent=>Choice(percent==0?"Ajustar al ancho":percent+" %",()=>{desk.ScalePage(percent);text.Focus();})).ToArray());
        RibbonAction(Locale.T("Ir a página…"),PageJump);
        RibbonAction(Locale.T("Escaleta…"),OpenOutline);
        RibbonAction(Locale.T("Corcho visual…"),OpenStoryBoard);
        Drop("Navegar",Choice("Primera página",()=>desk.Step(-desk.MeasuredPages)),Choice("Última página",()=>desk.Step(desk.MeasuredPages)));
        RibbonAction(Locale.T("Inspector"),()=>OpenDrawer(!inspector.Visible));RibbonAction(Locale.T("Modo foco"),ToggleFocus);
        RibbonAction(Locale.T("Vista previa…"),()=>PrintWork(true,false));
        tools.GroupNamed("Revisión");
        RibbonAction(Locale.T("Ortografía"),SpellReview);RibbonAction(Locale.T("Comentarios…"),Comments);
        RibbonAction(Locale.T("Proponer corrección…"),SuggestEdit);RibbonAction(Locale.T("Revisar propuestas…"),ReviewEdits);
        Drop("Historial",Choice("Guardar copia del capítulo…",Checkpoint),Choice("Comparar y restaurar…",History));
        RibbonAction(Locale.T("Lectura en voz alta"),()=>Listen(this,ManuscriptTables.Plain(text.SelectionLength>0?text.SelectedText:text.Text)));
        RibbonAction(Locale.T("Recuento y objetivo…"),ChapterCount);
        UpdateEditingCommands();
    }
    void ChapterCount(){
        var words=WordPattern;
        int count=words.Matches(text.Text).Count;
        int goal;int.TryParse(S(chapter,"goal"),out goal);
        using(var f=new Input(Locale.T("Recuento del capítulo"))){
            f.AddInfo(S(chapter,"title"),Locale.F("{0} palabras", count));
            if(text.SelectionLength>0)f.AddInfo(Locale.T("Selección"),Locale.F("{0} palabras", words.Matches(text.SelectedText).Count));
            if(goal>0)f.AddInfo(Locale.T("Progreso"),Locale.F("{0} de {1} palabras ({2} %)", count, goal, Math.Round(100.0*count/goal)));
            f.Add("Objetivo de palabras",goal.ToString());
            if(f.ShowDialog(this)!=DialogResult.OK)return;
            int value;
            if(!int.TryParse(f.Get("Objetivo de palabras"),out value)||value<0)throw new InvalidDataException(Locale.T("Introduce un objetivo entero de cero o más palabras."));
            if(value!=goal){chapter["goal"]=value;Changed();}
        }
    }
    void WrapSelection(string left,string right){
        int pos=text.SelectionStart,n=text.SelectionLength;
        text.Select(pos+n,0);text.SelectedText=right;
        text.Select(pos,0);text.SelectedText=left;
        text.Select(pos+left.Length,n);text.Focus();
    }
    void ParagraphLayout(){
        var distances=new[]{"Mantener","0 cm","0,5 cm","1 cm","1,5 cm","2 cm","2,5 cm","3 cm"};
        var spacing=new[]{"Mantener","Sencillo","1,5 líneas","Doble"};
        using(var f=new Input(Locale.T("Párrafo"))){
            f.Options("Margen izquierdo",distances,distances[0]);f.Options("Margen derecho",distances,distances[0]);
            f.Options("Sangría de primera línea",distances,distances[0]);f.Options("Interlineado",spacing,spacing[0]);
            if(f.ShowDialog(this)!=DialogResult.OK)return;
            int left=Array.IndexOf(distances,f.Get("Margen izquierdo")),right=Array.IndexOf(distances,f.Get("Margen derecho"));
            int first=Array.IndexOf(distances,f.Get("Sangría de primera línea")),line=Array.IndexOf(spacing,f.Get("Interlineado"));
            FormatChange(()=>NativeType.Paragraph(text,left,right,first,line));
        }
    }
    void ReplaceMany(){ReviewManuscriptReplacement(false,text.SelectedText);}
    void ImportRtf(){
        string file=ChoosePath(false,"Documento RTF (*.rtf)|*.rtf","rtf");if(file==null)return;
        using(var temp=new RichTextBox{MaxLength=Int32.MaxValue,DetectUrls=false}){
            temp.LoadFile(file,RichTextBoxStreamType.RichText);
            var fresh=Model.Chapter(Path.GetFileNameWithoutExtension(file),"");
            fresh["nativeRtf"]=temp.Rtf;fresh["html"]=Model.Html(temp.Text);
            A(book,"chapters").Add(fresh);SetChapter(fresh);Switch("Manuscrito");Changed();text.Focus();
        }
    }

}
internal static class NativeType {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr flag,IntPtr data);
    static void SendStruct<T>(RichTextBox box,int message,int flag,ref T value) where T:struct{
        IntPtr p=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(T)));
        try{Marshal.StructureToPtr(value,p,false);SendMessage(box.Handle,message,(IntPtr)flag,p);
            value=(T)Marshal.PtrToStructure(p,typeof(T));}finally{Marshal.FreeHGlobal(p);}
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct CharFmt{
        public uint Size,Mask,Effects;public int Height,Offset,Color;public byte Charset,Pitch;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string Face;
    }
    internal static bool UniformFont(RichTextBox box){
        var fmt=new CharFmt{Size=(uint)Marshal.SizeOf(typeof(CharFmt)),Face=""};
        SendStruct(box,0x43a,1,ref fmt);
        const uint needed=0xE000000F; // Size, foreground, face and four emphasis attributes.
        return (fmt.Mask&needed)==needed;
    }
    internal static bool Enabled(RichTextBox box,uint mask){
        var f=new CharFmt{Size=(uint)Marshal.SizeOf(typeof(CharFmt)),Face=""};SendStruct(box,0x43a,1,ref f);
        return (f.Mask&mask)!=0&&(f.Effects&mask)!=0;
    }
    internal static void ReplaceRange(RichTextBox box,int start,int length,string replacement,bool firstIsPair){
        if(replacement.Length==0){box.Select(start,length);box.SelectedText="";return;}
        var format=new CharFmt{Size=(uint)Marshal.SizeOf(typeof(CharFmt)),Face=""};
        box.Select(start,firstIsPair?2:1);
        SendStruct(box,0x43a,1,ref format);
        var background=box.SelectionBackColor;
        box.Select(start,length);box.SelectedText=replacement;
        box.Select(start,replacement.Length);
        SendStruct(box,0x444,1,ref format);
        box.SelectionBackColor=background;
    }
    internal static void Face(RichTextBox box,string name){
        var f=new CharFmt{Size=(uint)Marshal.SizeOf(typeof(CharFmt)),Face=name.Substring(0,Math.Min(31,name.Length)),Mask=0x20000000};
        SendStruct(box,0x444,1,ref f);
    }
    internal static void Size(RichTextBox box,float points){
        var f=new CharFmt{Size=(uint)Marshal.SizeOf(typeof(CharFmt)),Face="",Height=(int)Math.Round(points*20),Mask=0x80000000};
        SendStruct(box,0x444,1,ref f);
    }
    internal static short Alignment(RichTextBox box){return ReadParagraph(box).Align;}
    internal static void Justify(RichTextBox box){var p=ReadParagraph(box);p.Mask=8;p.Align=4;SendStruct(box,0x447,0,ref p);}
    internal static void Toggle(RichTextBox box,FontStyle style){
        uint bit=style==FontStyle.Bold?1u:style==FontStyle.Italic?2u:style==FontStyle.Underline?4u:8u;
        var fmt=new CharFmt{Size=(uint)Marshal.SizeOf(typeof(CharFmt)),Face=""};
        SendStruct(box,0x43a,1,ref fmt);
        bool enabled=(fmt.Mask&bit)!=0&&(fmt.Effects&bit)!=0;
        fmt.Mask=bit;fmt.Effects=enabled?0u:bit;SendStruct(box,0x444,1,ref fmt);
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct ParaFmt {
        public uint Size,Mask;public short Number,Effects;public int Start,Right,Offset;public short Align,Tabs;
        [MarshalAs(UnmanagedType.ByValArray,SizeConst=32)]public int[] Stops;
        public int Before,After,Line;public short Style;public byte Rule,Outline;
        public ushort Shade,Weight,NumStart,NumStyle,NumTab,Space,Width,Borders;
    }
    internal static ParaFmt ReadParagraph(RichTextBox box){
        var p=new ParaFmt{Size=(uint)Marshal.SizeOf(typeof(ParaFmt)),Stops=new int[32]};
        SendStruct(box,0x43d,0,ref p);return p;
    }
    const uint PageBreakMask=0x00080000;
    const short PageBreakEffect=0x0008;
    internal static bool HasPageBreak(NativeType.ParaFmt format){
        return (format.Mask&PageBreakMask)!=0&&(format.Effects&PageBreakEffect)!=0;
    }
    internal static void SetPageBreak(RichTextBox box,bool enabled){
        var format=ReadParagraph(box);
        format.Mask=PageBreakMask;format.Effects=enabled?PageBreakEffect:(short)0;
        SendStruct(box,0x447,0,ref format);
    }
    internal static List<int> PageBreakStarts(RichTextBox box){
        var starts=new List<int>();
        if(box.Rtf.IndexOf(@"\pagebb",StringComparison.Ordinal)<0)return starts;
        string content=ManuscriptTables.Text(box);
        int selection=box.SelectionStart,length=box.SelectionLength;
        try{
            for(int i=content.IndexOf('\n');i>=0;i=content.IndexOf('\n',i+1)){
                box.Select(i+1,0);if(HasPageBreak(ReadParagraph(box)))starts.Add(i+1);
            }
        }finally{box.Select(selection,length);}
        return starts;
    }
    internal static int LineSpacing(RichTextBox box){
        var p=ReadParagraph(box);return p.Rule==1?360:p.Rule==2?480:p.Rule==0?240:0;
    }
    internal static void Paragraph(RichTextBox box,int left,int right,int first,int line){
        var p=ReadParagraph(box);p.Mask=0;
        int offset=first>0?-(int)Math.Round((first-1)*720/2.54):p.Offset;
        if(left>0||first>0){
            int rest=left>0?(int)Math.Round((left-1)*720/2.54):p.Start+p.Offset;
            p.Mask|=5;p.Start=rest-offset;p.Offset=offset;
        }
        if(right>0){p.Mask|=2;p.Right=(int)Math.Round((right-1)*720/2.54);}
        // RichEdit only persists line spacing through bLineSpacingRule=5 (multiple); rules 1/2
        // are written as \sl0 and lost on the RTF round trip. "line" is 1=single,2=1.5,3=double,
        // so dyLineSpacing=20*multiplier (20=single,30=1.5,40=double) → RTF \sl240/360/480\slmult1.
        if(line>0){p.Mask|=0x100;p.Rule=5;p.Line=(line+1)*10;}
        if(p.Mask!=0)SendStruct(box,0x447,0,ref p);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Rect {public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]
    struct PageRange {public IntPtr Device,Target;public Rect Area,Page;public int Start,End;}
    static Rect Twips(Rectangle bounds){
        return new Rect{Left=(int)Math.Round(bounds.Left*14.4),Top=(int)Math.Round(bounds.Top*14.4),
            Right=(int)Math.Round(bounds.Right*14.4),Bottom=(int)Math.Round(bounds.Bottom*14.4)};
    }
    // RichEdit may report the implicit final paragraph after the last stored UTF-16 unit.
    // Never round up a short page or accept a stray position outside the document.
    internal static int PageEnd(int returned,int offset,int end,int length){
        if(returned<offset||(long)returned>length+1L)
            throw new InvalidDataException("PRINT_RANGE "+returned+" / "+offset+" / "+end+" / "+length);
        if(end==length&&returned>length)return length;
        return returned;
    }
    internal static int FormatPage(RichTextBox box,PrintPageEventArgs e,Rectangle bounds,int offset,int end,bool render){
        IntPtr dc=e.Graphics.GetHdc();IntPtr data=IntPtr.Zero;
        try{
            var range=new PageRange{Device=dc,Target=dc,Area=Twips(bounds),Page=Twips(e.PageBounds),Start=offset,End=end};
            data=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(PageRange)));Marshal.StructureToPtr(range,data,false);
            int returned=SendMessage(box.Handle,0x439,render?(IntPtr)1:IntPtr.Zero,data).ToInt32();
            return PageEnd(returned,offset,end,box.TextLength);
        }finally{
            ReleasePages(box);
            if(data!=IntPtr.Zero)Marshal.FreeHGlobal(data);
            e.Graphics.ReleaseHdc(dc);
        }
    }
    internal static void ReleasePages(RichTextBox box){SendMessage(box.Handle,0x439,IntPtr.Zero,IntPtr.Zero);}
}
}
namespace WorldDesktop {
internal static class AtlasUi {
    internal static Label Title(string text,int size){
        return new Label{Text=text,AutoSize=true,Font=new Font("Segoe UI",size,FontStyle.Bold),ForeColor=Surface.Ink,
            Margin=new Padding(0,6,0,8),UseMnemonic=false};
    }
    internal static TableLayoutPanel Stack(){
        var table=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,Padding=new Padding(16),BackColor=Surface.Canvas};
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));return table;
    }
    internal static void Add(TableLayoutPanel stack,Control c){
        int row=stack.RowCount++;stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));stack.Controls.Add(c,0,row);
    }
    internal static TextBox TextField(string value,bool longForm){
        return new TextBox{Text=value,Dock=DockStyle.Top,BackColor=Surface.Field,ForeColor=Surface.Ink,Multiline=longForm,AcceptsReturn=longForm,
            Height=longForm?74:26,ScrollBars=longForm?ScrollBars.Vertical:ScrollBars.None,BorderStyle=BorderStyle.FixedSingle,Margin=new Padding(0,0,0,10)};
    }
    internal static ComboBox Choice(IEnumerable<string> names,string selected,bool localize=true){
        var box=new StudioCombo{Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList,Margin=new Padding(0,0,0,10),LocalizedItems=localize};
        foreach(string value in names)box.Items.Add(value);
        box.SelectedItem=selected;if(box.SelectedIndex<0 && box.Items.Count>0)box.SelectedIndex=0;
        return box;
    }
    internal static void Field(TableLayoutPanel stack,string name,Control c){
        c.AccessibleName=Locale.T(name);Add(stack,new Label{Text=Locale.T(name),AutoSize=true,ForeColor=Surface.Muted,Margin=new Padding(0,7,0,4),UseMnemonic=false});Add(stack,new FieldFrame(c));
    }
}
internal sealed class AtlasWindow : Form {
    readonly ListBox index=new ListBox{Dock=DockStyle.Left,Width=164,AccessibleName=Locale.T("Secciones")};
    readonly Panel body=new Panel{Dock=DockStyle.Fill,BackColor=Surface.Canvas};
    readonly List<Panel> pages=new List<Panel>();
    internal readonly Label Feedback=new Label{AutoSize=true,ForeColor=Surface.Error,Margin=new Padding(8,10,8,2)};
    internal Func<bool> Commit;
    internal bool Modified;
    Control nativeIndex;
    Action<int> selectNative;
    Action focusNative;
    internal AtlasWindow(string title,string apply){
        Text=title;Font=new Font("Segoe UI",10);Size=new Size(880,660);MinimumSize=new Size(580,420);StartPosition=FormStartPosition.CenterParent;
        StudioPalette.Inherit(this);Surface.ListRows(index,false,false);
        var heading=AtlasUi.Title(title,18);heading.MaximumSize=new Size(Math.Max(1,ClientSize.Width),0);ClientSizeChanged+=(s,e)=>heading.MaximumSize=new Size(Math.Max(1,ClientSize.Width),0);heading.BackColor=Surface.Dark;heading.ForeColor=Surface.ChromeInk;heading.Padding=new Padding(16,6,16,6);heading.Dock=DockStyle.Top;
        ClientSizeChanged+=(s,e)=>Feedback.MaximumSize=new Size(Math.Max(100,ClientSize.Width-48),0);
        Feedback.MaximumSize=new Size(Math.Max(100,ClientSize.Width-48),0);
        var footer=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Bottom,Padding=new Padding(8),FlowDirection=FlowDirection.RightToLeft,BackColor=Surface.Mist};
        var save=Surface.Button(apply,()=>{if(Commit!=null&&Commit()){Modified=false;DialogResult=DialogResult.OK;}},true);
        var cancel=Surface.Button("Cancelar",()=>DialogResult=DialogResult.Cancel);
        CancelButton=cancel;footer.Controls.Add(save);footer.Controls.Add(cancel);footer.Controls.Add(Feedback);
        Controls.Add(body);Controls.Add(index);Controls.Add(footer);Controls.Add(heading);
        index.SelectedIndexChanged+=(s,e)=>{
            for(int i=0;i<pages.Count;i++)pages[i].Visible=i==index.SelectedIndex;
            if(selectNative!=null)selectNative(index.SelectedIndex);
        };
        if(Input.Native)Load+=(s,e)=>{
            if(pages.Count==0)return;
            if(index.SelectedIndex<0)index.SelectedIndex=0;
            nativeIndex=DialogFields.Navigation(this,index,heading,body,out selectNative,out focusNative);
            SelectPage(index.SelectedIndex);
        };
        FormClosing+=(s,e)=>{if(Modified&&DialogResult!=DialogResult.OK&&MessageBox.Show(this,Locale.T("¿Descartar los cambios de esta ventana?"),Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes){e.Cancel=true;DialogResult=DialogResult.None;}};
    }
    internal TableLayoutPanel Section(string name){
        var page=new ScrollSurface{Dock=DockStyle.Fill,AutoScroll=true,Visible=false,BackColor=Surface.Canvas};var stack=AtlasUi.Stack();
        Action wrap=()=>{
            int width=Math.Max(1,page.ClientSize.Width-stack.Padding.Horizontal-SystemInformation.VerticalScrollBarWidth);
            foreach(Control child in stack.Controls){
                var label=child as Label;
                if(label!=null)label.MaximumSize=new Size(Math.Max(1,width-label.Margin.Horizontal),0);
            }
        };
        page.ClientSizeChanged+=(s,e)=>wrap();
        stack.ControlAdded+=(s,e)=>wrap();
        page.Controls.Add(stack);pages.Add(page);body.Controls.Add(page);index.Items.Add(Locale.T(name));return stack;
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData){
        if(pages.Count>1&&(keyData==(Keys.Control|Keys.PageDown)||keyData==(Keys.Control|Keys.PageUp))){
            int delta=keyData==(Keys.Control|Keys.PageDown)?1:-1;
            SelectPage((index.SelectedIndex+delta+pages.Count)%pages.Count);
            if(focusNative!=null)focusNative();else index.Focus();return true;
        }
        return base.ProcessCmdKey(ref msg,keyData);
    }
    internal void VerifyPage(int n){
        if(index.SelectedIndex!=n||!pages[n].Visible||pages.Count(x=>x.Visible)!=1||
            (nativeIndex!=null&&(!nativeIndex.Visible||nativeIndex.Bounds.IntersectsWith(body.Bounds))))
            throw new InvalidDataException("Atlas / "+n);
    }
    internal void SelectPage(int n){
        index.Visible=nativeIndex==null&&pages.Count>1;index.SelectedIndex=n;
        if(nativeIndex!=null){nativeIndex.Visible=pages.Count>1;selectNative(n);}
    }
}
internal sealed class LinkChoices {
    readonly List<Item> candidates;
    readonly HashSet<string> checkedIds;
    readonly CheckedListBox list=new CheckedListBox{Dock=DockStyle.Top,Height=245,BackColor=Surface.Canvas,ForeColor=Surface.Ink,CheckOnClick=true,IntegralHeight=false,BorderStyle=BorderStyle.None};
    bool rebuilding;
    readonly Action refresh,changed;
    internal LinkChoices(TableLayoutPanel page,IEnumerable<D> records,L old,string label,Action changed,Func<D,string> display=null){
        this.changed=changed;checkedIds=new HashSet<string>(old.Cast<string>());
        var labels=records.Select(r=>new Item(r,(display==null?Model.Name(r):display(r))+(r.ContainsKey("cat")?"  ·  "+Model.S(r,"cat"):
            Model.S(r,"act")==""?"":"  ·  "+Model.S(r,"act")))).ToList();
        var repeated=new HashSet<string>(labels.GroupBy(r=>r.Text,StringComparer.CurrentCultureIgnoreCase)
            .Where(g=>g.Count()>1).Select(g=>g.Key),StringComparer.CurrentCultureIgnoreCase);
        candidates=labels.Select(item=>repeated.Contains(item.Text)
            ?new Item(item.Data,item.Text+"  ·  "+Model.S(item.Data,"id")):item).ToList();
        var filter=AtlasUi.TextField("",false);AtlasUi.Field(page,"Buscar "+label,filter);
        list.AccessibleName=Locale.T(label);list.HorizontalScrollbar=true;AtlasUi.Add(page,list);
        refresh=()=>{rebuilding=true;list.BeginUpdate();try{list.Items.Clear();
            foreach(var item in candidates.Where(i=>i.Text.IndexOf(filter.Text,StringComparison.CurrentCultureIgnoreCase)>=0))
                list.Items.Add(item,checkedIds.Contains(Model.S(item.Data,"id")));
        }finally{list.EndUpdate();rebuilding=false;}};
        list.ItemCheck+=(s,e)=>{if(rebuilding)return;string id=Model.S(((Item)list.Items[e.Index]).Data,"id");
            if(e.NewValue==CheckState.Checked)checkedIds.Add(id);else checkedIds.Remove(id);changed();};
        filter.TextChanged+=(s,e)=>refresh();refresh();
    }
    internal void SetAll(bool enabled){
        checkedIds.Clear();
        if(enabled)checkedIds.UnionWith(candidates.Select(item=>Model.S(item.Data,"id")));
        refresh();changed();
    }
    internal L Result(L original){
        var previous=new HashSet<string>(original.Cast<string>());
        var result=original.Cast<string>().Where(checkedIds.Contains).Cast<object>().ToList();
        foreach(var item in candidates){var id=Model.S(item.Data,"id");if(checkedIds.Contains(id)&&!previous.Contains(id))result.Add(id);}
        return result;
    }
}
internal partial class Studio {
    string ChooseCategory(IWin32Window owner=null){
        if(Input.Native)return WindowsFields.Category(owner??this,book,()=>{
            int before=A(book,"cats").Count;DesignType(true);
            return A(book,"cats").Count>before?(string)((L)A(book,"cats").Last())[0]:null;
        },false);
        using(var form=new Form{Text=Locale.T("Crear ficha"),Size=new Size(730,540),MinimumSize=new Size(450,360),StartPosition=FormStartPosition.CenterParent,BackColor=Surface.Mist,Padding=new Padding(18),Font=Font}){
            string choice=null;var title=AtlasUi.Title(Locale.T("¿Qué quieres crear?"),19);title.Dock=DockStyle.Top;
            var filter=AtlasUi.TextField("",false);filter.AccessibleName=Locale.T("Buscar tipo de ficha");
            var tiles=new ScrollStack{Dock=DockStyle.Fill,AutoScroll=true,Padding=new Padding(0,8,0,8)};
            var hint=new Label{Text=Locale.T("Buscar tipo de ficha"),Dock=DockStyle.Top,AutoSize=true,ForeColor=Surface.Muted};
            Action paint=()=>{tiles.SuspendLayout();try{while(tiles.Controls.Count>0)tiles.Controls[0].Dispose();
                foreach(string type in InteractorTypes.Active(book)){
                    if(!ContainsText(type,filter.Text))continue;
                    var tile=new CategoryTile(type,InteractorTypes.Role(book,type),Model.Schema(book,type).Count);
                    tile.Click+=(s,e)=>{choice=type;form.DialogResult=DialogResult.OK;};tiles.Controls.Add(tile);
                }
                if(tiles.Controls.Count==0)tiles.Controls.Add(new Label{Text=Locale.T("Sin tipos activos que coincidan"),AutoSize=true});
            }finally{tiles.ResumeLayout();}};
            filter.TextChanged+=(s,e)=>paint();
            filter.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter&&tiles.Controls.Count==1&&tiles.Controls[0] is Button){e.SuppressKeyPress=true;((Button)tiles.Controls[0]).PerformClick();}};
            var design=Surface.Button("Diseñar un tipo propio…",()=>{
                int before=A(book,"cats").Count;DesignType(true);
                if(A(book,"cats").Count>before){choice=(string)((L)A(book,"cats").Last())[0];form.DialogResult=DialogResult.OK;}
            });var actions=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true};actions.Controls.Add(design);
            form.Controls.Add(tiles);form.Controls.Add(actions);form.Controls.Add(filter);form.Controls.Add(hint);form.Controls.Add(title);
            paint();form.Shown+=(s,e)=>filter.Focus();return form.ShowDialog(owner??this)==DialogResult.OK?choice:null;
        }
    }
    void EditRecord(bool fresh,string initial){
        string type=fresh?ChooseCategory():S(entity,"cat");if(type==null||(!fresh&&entity==null))return;
        EditEntryDraft(fresh?Model.Entry("",type):entity,fresh,initial);
    }
    void EditEntryDraft(D record,bool fresh,string initial,IWin32Window owner=null){
        string type=S(record,"cat");
        if(fresh&&InteractorTypes.IsArchived(book,type))
            throw new InvalidDataException(Locale.F("Reactiva el tipo «{0}» antes de crear más fichas.", type));
        var known=Model.Fields(record);var entries=Model.Rows(book,"entries").Where(r=>r!=record).ToList();
        var references=entries.ToDictionary(item=>S(item,"id"),StringComparer.Ordinal);
        using(var window=new AtlasWindow((fresh?"Crear ficha":"Editar ficha")+" · "+type,fresh?Locale.T("Crear ficha"):Locale.T("Aplicar cambios"))){
            var profile=window.Section("Resumen");var name=AtlasUi.TextField(S(record,"name"),false);var description=AtlasUi.TextField(S(record,"desc"),true);
            AtlasUi.Field(profile,"Nombre",name);AtlasUi.Field(profile,"Descripción",description);
            name.TextChanged+=(s,e)=>window.Modified=true;description.TextChanged+=(s,e)=>window.Modified=true;
            var capture=new List<Action<D>>();int npage=0;
            foreach(var section in Model.Schema(book,type).Cast<D>().Where(f=>!Model.IsArchived(f)).GroupBy(f=>S(f,"group"))){
                var stack=window.Section(section.Key==""?"Detalles":section.Key);int sectionIndex=++npage;
                foreach(var field in section){
                    string key=S(field,"key"),label=S(field,"label"),kind=S(field,"kind");
                    string original=FieldRules.Initial(field,known,fresh);
                    Control control;Func<string> read;
                    if(kind=="ref"){
                        var box=new StudioCombo{Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList,AutoCompleteMode=AutoCompleteMode.SuggestAppend,AutoCompleteSource=AutoCompleteSource.ListItems};
                        var options=entries.Where(r=>S(field,"target")=="*"||S(r,"cat")==S(field,"target"));
                        box.Items.Add(new Item(null,Locale.T("Sin asignar")));int index=0;
                        foreach(var r in options){int ix=box.Items.Add(new Item(r,Model.Name(r)+" · "+S(r,"cat")));if(S(r,"id")==original)index=ix;}
                        if(original!=""&&index==0)index=box.Items.Add(new Item(null,"Referencia conservada · "+original));
                        box.SelectedIndex=index;read=()=>{var it=(Item)box.SelectedItem;return box.SelectedIndex==0?"":it.Data==null?original:S(it.Data,"id");};
                        box.SelectedIndexChanged+=(s,e)=>window.Modified=true;control=box;
                    }else if(kind=="choice"){
                        var options=new[]{""}.Concat(field.ContainsKey("choices")?A(field,"choices").Cast<string>():Enumerable.Empty<string>()).Concat(new[]{original}).Distinct();
                        var box=AtlasUi.Choice(options,original,false);read=()=>box.Text;box.SelectedIndexChanged+=(s,e)=>window.Modified=true;control=box;
                    }else{
                        var box=AtlasUi.TextField(original,kind=="long");read=()=>box.Text;box.TextChanged+=(s,e)=>window.Modified=true;control=box;
                    }
                    AtlasUi.Field(stack,FieldRules.Required(field)?Locale.F("{0} (obligatorio)",Locale.T(label)):label,control);
                    capture.Add(values=>{
                        string value=read();
                        if(!fresh&&value==original&&!FieldRules.Required(field))return;
                        if(FieldMigration.Supports(kind)){
                            string error=FieldRules.Validate(field,record,value,references,true);
                            if(error!=null){
                                window.SelectPage(sectionIndex);control.Focus();
                                throw new InvalidDataException("«"+label+"» · "+error);
                            }
                        }
                        if(value!=""||known.ContainsKey(key))values[key]=value;
                    });
                }
            }
            var links=new LinkChoices(window.Section("Fichas vinculadas"),entries,A(record,"links"),"fichas",()=>window.Modified=true);
            var chapters=new LinkChoices(window.Section("Capítulos"),AllChapters(),A(record,"chapters"),"capítulos",()=>window.Modified=true,ChapterLabel);
            window.SelectPage(initial=="links"?npage+1:initial=="chapters"?npage+2:0);
            window.Commit=()=>{
                if(name.Text.Trim()==""){window.SelectPage(0);name.Focus();window.Feedback.Text=Locale.T("Escribe un nombre.");return false;}
                var values=new D(known);try{foreach(var fetch in capture)fetch(values);}catch(InvalidDataException ex){window.Feedback.Text=ex.Message;return false;}
                var newLinks=links.Result(A(record,"links"));var newChapters=chapters.Result(A(record,"chapters"));
                record["name"]=name.Text.Trim();record["desc"]=description.Text;record["fields"]=values;record["links"]=newLinks;record["chapters"]=newChapters;
                return true;};
            if(window.ShowDialog(owner??this)!=DialogResult.OK)return;
            if(fresh)A(book,"entries").Add(record);
            Changed();if(owner==null)ShowEntry(record);
        }
    }
}
}
namespace WorldDesktop {
internal partial class Studio{
    readonly Panel dossier=new ScrollSurface{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Surface.Mist,Padding=new Padding(8)};
    readonly TextBox finder=new TextBox{Dock=DockStyle.Top,BackColor=Surface.Field,ForeColor=Surface.Ink,BorderStyle=BorderStyle.FixedSingle,AccessibleName=Locale.T("Filtrar fichas por nombre o tipo")};
    readonly ComboBox typeFilter=new StudioCombo{Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName=Locale.T("Tipo de ficha")};
    readonly ComboBox archiveFilter=new StudioCombo{Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName=Locale.T("Estado de fichas")};
    bool filtering;
    bool MatchesUniverseFilter(D r){
        int scope=archiveFilter.SelectedIndex;
        if(scope==0&&Model.IsArchived(r)||scope==1&&!Model.IsArchived(r))return false;
        return (typeFilter.SelectedIndex<=0||S(r,"cat")==typeFilter.Text)&&
            ContainsText(Model.Name(r)+" "+S(r,"cat"),finder.Text.Trim());
    }
    static string EntryListLabel(D r){
        return Model.Name(r)+" · "+Locale.T(S(r,"cat"))+(Model.IsArchived(r)?" · "+Locale.T("Archivada"):"");
    }
    void ShowEntry(D record){
        entity=record;ResetFilter();Switch("Universo");
    }
    void DuplicateEntry(){
        if(entity==null)return;
        var copy=Model.CopyEntry(entity);copy["name"]=Model.Name(entity)+" (copia)";
        EditEntryDraft(copy,true,"");
    }
    void ToggleEntryArchive(){
        var record=entity;if(record==null)return;
        bool archive=!Model.IsArchived(record);
        var links=ProjectGraph().Incident(S(record,"id"),EdgeDirection.Both).ToList();
        int chapters=links.Count(e=>e.Kind==EdgeKind.Chapter);
        if(archive&&links.Count>0&&MessageBox.Show(this,Locale.F("La ficha tiene {0} vínculos, {1} con capítulos. Los vínculos seguirán activos.", links.Count, chapters),
            Locale.T("Archivar ficha"),MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
        record["archived"]=archive;Changed();ShowEntry(record);
    }
    void DeleteEntry(){
        if(book==null)return;
        var record=view=="Universo"?entity:null;
        if(record==null){
            var choice=Input.Pick(this,"Ficha que quieres eliminar",Model.Rows(book,"entries").OrderBy(Model.Name)
                .Select(row=>new Item(row,EntryListLabel(row)+" · "+ShortNodeId(row))));
            if(choice==null)return;
            record=choice.Data;
        }
        using(var form=WorkspaceDialog(Locale.T("Revisar borrado de ficha")))
        using(var grid=ResultGrid()){
            var heading=new Label{Dock=DockStyle.Top,AutoSize=true,UseMnemonic=false,Padding=new Padding(8,6,8,12)};
            form.ClientSizeChanged+=(s,e)=>heading.MaximumSize=new Size(Math.Max(1,form.ClientSize.Width-form.Padding.Horizontal),0);
            heading.MaximumSize=new Size(Math.Max(1,form.ClientSize.Width-form.Padding.Horizontal),0);
            AddColumn(grid,Locale.T("Dependencia"),230);AddColumn(grid,Locale.T("Ficha o acontecimiento"),300);AddColumn(grid,Locale.T("Resultado"),350);
            grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None;
            foreach(DataGridViewColumn column in grid.Columns){
                column.FillWeight=column.Width;column.MinimumWidth=130;column.AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;
            }
            EnableTableValuePreview(form,grid,0,1,2);
            EntryDeletion plan=null;
            Action<D> review=destination=>{
                var draft=new EntryDeletion(book,record,destination,allChapters:AllChapters());
                var dependencies=draft.Dependencies.ToArray();
                grid.SuspendLayout();
                try{
                    grid.Rows.Clear();
                    foreach(var dependency in dependencies)grid.Rows.Add(dependency.Kind,dependency.Location,dependency.Result);
                }finally{grid.ResumeLayout();}
                heading.Text=Locale.F("{0} · {1}\n{2}\n{3} dependencias. La ficha y sus vínculos se podrán recuperar desde Universo.", EntryListLabel(record), ShortNodeId(record), (destination==null?"Retirar los vínculos de esta ficha.":"Reasignar los vínculos compatibles a "+EntryListLabel(destination)+
                        " · "+ShortNodeId(destination)+". Retirar los demás."), dependencies.Length);
                plan=draft;
            };
            var controls=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(4,0,4,8)};
            var pick=ActionButton("Elegir sustituta…",()=>{
                var choices=new[]{new Item(null,Locale.T("Retirar los vínculos"))}.Concat(Model.Rows(book,"entries").Where(row=>row!=record)
                    .OrderBy(Model.Name).Select(row=>new Item(row,EntryListLabel(row)+" · "+ShortNodeId(row))));
                var selected=Input.Pick(form,Locale.T("Reasignar dependencias"),choices);
                if(selected!=null)review(selected.Data);
            });
            pick.Enabled=Model.Rows(book,"entries").Any(row=>row!=record);
            controls.Controls.Add(pick);
            var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(4,8,4,0),
                FlowDirection=FlowDirection.RightToLeft};
            var apply=Surface.Button("Eliminar ficha",()=>form.DialogResult=DialogResult.OK,true);
            var cancel=ActionButton("Cancelar",()=>form.DialogResult=DialogResult.Cancel);
            footer.Controls.Add(apply);footer.Controls.Add(cancel);
            form.CancelButton=cancel;
            form.Controls.Add(grid);form.Controls.Add(footer);form.Controls.Add(controls);form.Controls.Add(heading);
            review(null);form.ActiveControl=cancel;
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            plan.Apply();
        }
        if(entity==record)entity=null;
        if(node==record)node=null;
        undoRelation=null;Changed();RefreshView();
    }

    void RestoreDeletedEntry(){
        var saved=EntryDeletion.Last(book);
        if(saved==null){MessageBox.Show(this,Locale.T("Todavía no hay fichas eliminadas para recuperar."),Locale.T("Recuperar ficha"));return;}
        var record=(D)saved["entry"];
        if(MessageBox.Show(this,Locale.F("¿Recuperar «{0}» y restaurar sus vínculos originales?", Model.Name(record)),
            Locale.T("Recuperar ficha"),MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
        var restored=EntryDeletion.Undo(book,AllChapters());
        undoRelation=null;Changed();ShowEntry(restored);
    }
    void MergeEntries(D source){
        if(source==null||!Model.Rows(book,"entries").Contains(source))return;
        var destinations=Model.Rows(book,"entries").Where(row=>row!=source&&S(row,"cat")==S(source,"cat"))
            .OrderBy(Model.Name).Select(row=>new Item(row,EntryListLabel(row)+" · "+ShortNodeId(row))).ToArray();
        if(destinations.Length==0){MessageBox.Show(this,Locale.T("Necesitas otra ficha del mismo tipo."));return;}
        var picked=Input.Pick(this,"Ficha que se conserva",destinations);
        if(picked==null)return;
        D target=picked.Data;
        bool preferSource;
        using(var selection=new Input(Locale.T("Fusionar fichas"))){
            selection.AddInfo(Locale.T("Origen"),Model.Name(source));selection.AddInfo(Locale.T("Destino"),Model.Name(target));
            const string conflicting="Campos con valores diferentes";
            selection.Options(conflicting,new[]{"Conservar el valor de destino","Tomar el valor de origen"},"Conservar el valor de destino");
            selection.AddInfo(Locale.T("Descripción"),Locale.T("Se incorpora al destino la descripción de origen. La fusión queda en el historial de fichas."));
            if(selection.ShowDialog(this)!=DialogResult.OK)return;
            preferSource=selection.Get(conflicting)=="Tomar el valor de origen";
        }
        var plan=new EntryDeletion(book,source,target,true,preferSource,AllChapters());
        using(var form=WorkspaceDialog(Locale.T("Revisar fusión de fichas")))
        using(var grid=ResultGrid()){
            AddColumn(grid,Locale.T("Dependencia o dato"),240);AddColumn(grid,Locale.T("Destino"),240);AddColumn(grid,Locale.T("Resultado"),330);
            grid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
            foreach(var change in plan.Dependencies)grid.Rows.Add(change.Kind,change.Location,change.Result);
            EnableTableValuePreview(form,grid,0,1,2);
            var actions=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=FlowDirection.RightToLeft};
            var apply=Surface.Button("Confirmar fusión",()=>form.DialogResult=DialogResult.OK,true);
            var cancel=Surface.Button("Cancelar",()=>form.DialogResult=DialogResult.Cancel);
            actions.Controls.Add(apply);actions.Controls.Add(cancel);
            form.Controls.Add(grid);form.Controls.Add(actions);
            form.CancelButton=cancel;form.ActiveControl=cancel;
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            plan.Apply();
        }
        if(node==source)node=target;
        undoRelation=null;Changed();ShowEntry(target);
    }
    void FilterEntries(){
        if(filtering||book==null||view!="Universo")return;
        filtering=true;mute=true;
        try{
            nav.BeginUpdate();nav.Items.Clear();
            foreach(var r in Model.Rows(book,"entries")){
                if(!MatchesUniverseFilter(r))continue;
                int index=nav.Items.Add(new Item(r,EntryListLabel(r)));if(entity==r)nav.SelectedIndex=index;
            }
            if(nav.SelectedIndex<0&&nav.Items.Count>0)nav.SelectedIndex=0;
            entity=nav.SelectedItem==null?null:((Item)nav.SelectedItem).Data;
        }finally{nav.EndUpdate();mute=false;filtering=false;}
        DrawPage();
    }
    void ResetFilter(){
        filtering=true;try{typeFilter.Items.Clear();typeFilter.Items.Add("Todos los tipos");
            foreach(L c in A(book,"cats"))typeFilter.Items.Add((string)c[0]);typeFilter.SelectedIndex=0;archiveFilter.SelectedIndex=Model.IsArchived(entity)?1:0;finder.Clear();
        }finally{filtering=false;}
    }
    void SetupDossier(){
        page.Controls.Add(dossier);page.Controls.SetChildIndex(dossier,0);dossier.Visible=false;
        archiveFilter.Items.AddRange(new[]{ "Fichas activas", "Fichas archivadas", "Todas las fichas" });archiveFilter.SelectedIndex=0;
        split.Panel1.Controls.Add(finder);split.Panel1.Controls.Add(typeFilter);split.Panel1.Controls.Add(archiveFilter);
        finder.TextChanged+=(s,e)=>FilterEntries();typeFilter.SelectedIndexChanged+=(s,e)=>FilterEntries();
        archiveFilter.SelectedIndexChanged+=(s,e)=>FilterEntries();
        finder.Visible=typeFilter.Visible=archiveFilter.Visible=false;
    }
    void ReadDossier(string title,string category,string intro,IEnumerable<KeyValuePair<string,string>> facts,Action edit){
        details.Visible=false;dossier.Visible=true;dossier.SuspendLayout();
        try{while(dossier.Controls.Count>0)dossier.Controls[0].Dispose();
            var stack=AtlasUi.Stack();
            var badge=new Label{Text="  "+category+"  ",AutoSize=true,UseMnemonic=false,BackColor=Surface.Tint,ForeColor=Surface.Navy,Padding=new Padding(7),Margin=new Padding(0,0,0,8)};
            AtlasUi.Add(stack,badge);
            var heading=AtlasUi.Title(title,23);AtlasUi.Add(stack,heading);
            var text=new Label{AutoSize=true,Text=intro,ForeColor=Surface.Muted,Margin=new Padding(0,0,0,12),UseMnemonic=false};
            if(intro!="")AtlasUi.Add(stack,text);
            AtlasUi.Add(stack,Surface.Button(view=="Tipos"?"Editar estructura":view=="Cronología"?"Editar acontecimiento":"Editar ficha",edit,true));
            var labels=new List<Label>{text,badge,heading};
            var cards=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Top,WrapContents=true,Margin=new Padding(0,14,0,0)};
            foreach(var pair in facts){
                var card=AtlasUi.Stack();card.Dock=DockStyle.None;card.BackColor=Surface.Mist;card.Margin=new Padding(0,0,8,8);
                var keyTitle=AtlasUi.Title(pair.Key,11);keyTitle.ForeColor=Surface.Navy;AtlasUi.Add(card,keyTitle);
                card.Paint+=(sender,args)=>{using(var marker=new SolidBrush(Surface.Active))args.Graphics.FillRectangle(marker,0,0,4,card.Height);};
                var val=new Label{AutoSize=true,Text=pair.Value,UseMnemonic=false,ForeColor=Surface.Ink};
                AtlasUi.Add(card,val);card.Tag=val;cards.Controls.Add(card);
            }
            AtlasUi.Add(stack,cards);
            Action fitCards=()=>{int width=Math.Max(120,cards.ClientSize.Width);int cardWidth=(width>=630?width/2:width)-10;
                foreach(TableLayoutPanel card in cards.Controls){
                    var limit=new Size(cardWidth,0);
                    if(card.MinimumSize.Width!=cardWidth){card.MaximumSize=limit;card.MinimumSize=limit;}
                    var val=(Label)card.Tag;int wrap=Math.Max(80,cardWidth-card.Padding.Horizontal-8);
                    if(val.MaximumSize.Width!=wrap){val.MaximumSize=new Size(wrap,0);card.Controls[0].MaximumSize=new Size(wrap,0);}
                }};
            cards.ClientSizeChanged+=(s,e)=>fitCards();
            stack.SizeChanged+=(s,e)=>{int width=Math.Max(120,stack.ClientSize.Width-stack.Padding.Horizontal-5);
                if(cards.MaximumSize.Width!=width)cards.MaximumSize=new Size(width,0);
                foreach(var lbl in labels)if(lbl.MaximumSize.Width!=width)lbl.MaximumSize=new Size(width,0);};
            dossier.Controls.Add(stack);dossier.AutoScrollPosition=Point.Empty;
        }finally{dossier.ResumeLayout(true);}
    }
    NarrativeGraph indexedGraph;
    D indexedBook;
    long indexedRevision=-1;
    EdgeDirection graphDirection=EdgeDirection.Both;
    EdgeKind? graphKind;
    bool globalGraph;
    int graphDepth=1,graphZoom=100;
    Action undoRelation;
    NarrativeGraph ProjectGraph(){
        if(indexedBook!=book||indexedRevision!=editRevision){
            indexedGraph=new NarrativeGraph(saga==null?book:saga.Universe(book));indexedBook=book;indexedRevision=editRevision;
        }
        return indexedGraph;
    }
    void DrawGraph(){
        var index=ProjectGraph();
        tools.GroupNamed("Mapa");
        Tool(Locale.T("Corcho visual…"),OpenStoryBoard);
        Tool(Locale.T("Abrir nodo"),()=>OpenGraphRecord(node));
        Tool(globalGraph?Locale.T("Ver entorno"):Locale.T("Ver todos"),()=>{globalGraph=!globalGraph;DrawPage();});
        Drop("Dirección",Choice("Entrantes y salientes",()=>FilterGraph(EdgeDirection.Both,graphKind,graphDepth)),
            Choice("Salientes",()=>FilterGraph(EdgeDirection.Outgoing,graphKind,graphDepth)),
            Choice("Entrantes",()=>FilterGraph(EdgeDirection.Incoming,graphKind,graphDepth)));
        Drop("Origen del vínculo",Choice("Todos",()=>FilterGraph(graphDirection,null,graphDepth)),
            Choice("Relación tipada",()=>FilterGraph(graphDirection,EdgeKind.Typed,graphDepth)),
            Choice("Vínculo de ficha",()=>FilterGraph(graphDirection,EdgeKind.Legacy,graphDepth)),
            Choice("Referencia de campo",()=>FilterGraph(graphDirection,EdgeKind.Field,graphDepth)),
            Choice("Capítulo",()=>FilterGraph(graphDirection,EdgeKind.Chapter,graphDepth)),
            Choice("Acontecimiento",()=>FilterGraph(graphDirection,EdgeKind.Event,graphDepth)));
        Drop("Alcance",Choice("1 salto",()=>FilterGraph(graphDirection,graphKind,1)),
            Choice("2 saltos",()=>FilterGraph(graphDirection,graphKind,2)),Choice("3 saltos",()=>FilterGraph(graphDirection,graphKind,3)));
        Drop("Zoom",new[]{80,100,125,150}.Select(percent=>Choice(percent+" %",()=>{graphZoom=percent;DrawPage();})).ToArray());
        tools.GroupNamed("Relaciones");
        Tool(Locale.T("Editar relaciones…"),()=>ManageRelations(node));
        if(node!=null&&node.ContainsKey("cat"))Tool(Locale.T("Fusionar ficha…"),()=>MergeEntries(node));
        Tool(Locale.T("Buscar ruta…"),FindGraphRoute);
        Tool(Locale.T("Vínculos rotos…"),ShowBrokenLinks);
        Tool(Locale.T("Reglas por tipo…"),EditRelationConstraints);
        if(undoRelation!=null)Tool(Locale.T("Deshacer relación"),()=>{undoRelation();undoRelation=null;Changed();DrawPage();});
        if(node==null){graph.Display(null,new List<D>());return;}
        string root=S(node,"id");
        bool truncated=false;
        var captions=new Dictionary<D,string>();
        List<D> related;
        string scope;
        if(globalGraph){
            related=index.Nodes.Where(r=>r!=node&&(graphKind==null&&graphDirection==EdgeDirection.Both||
                    index.Incident(S(r,"id"),graphDirection,graphKind).Any())).Take(501).ToList();
            truncated=related.Count>500;if(truncated)related.RemoveAt(500);
            scope="Vista general";
        }else{
            var neighbours=index.Explore(root,graphDirection,graphKind,graphDepth,500,out truncated);
            related=neighbours.Select(h=>index.Node(h.Node)).ToList();
            var direct=index.Incident(root,graphDirection,graphKind).GroupBy(edge=>edge.Other(root))
                .ToDictionary(g=>g.Key,g=>g.Count(),StringComparer.Ordinal);
            foreach(var hop in neighbours){
                string extra=hop.Depth==1?(direct[hop.Node]>1?" · "+direct[hop.Node]+" vínculos":""):" · "+hop.Depth+" saltos, vía "+Model.Name(index.Node(hop.Parent));
                captions[index.Node(hop.Node)]=hop.Edge.DirectionFrom(hop.Parent)+" "+hop.Edge.Label+extra;
            }
            scope=(graphDirection==EdgeDirection.Outgoing?"Salientes":graphDirection==EdgeDirection.Incoming?"Entrantes":"Ambas direcciones")+
                " · "+graphDepth+" saltos";
        }
        head.Text=Locale.F("{0} · {1}{2} · {3}{4} nodos{5}", Model.Name(node), scope, (graphKind.HasValue?" · "+EdgeKindLabel(graphKind.Value):""), related.Count, (truncated?"+":""), (index.Broken.Any()?" · Hay vínculos rotos":""));
        graph.Display(node,related,captions,globalGraph||graphDepth>1,graphZoom,
            truncated?"Límite de 500 nodos. Reduce el alcance o aplica un filtro.":related.Count+" nodos en la vista");
    }
    static string EdgeKindLabel(EdgeKind kind){
        if(kind==EdgeKind.Typed)return "Relación tipada";
        if(kind==EdgeKind.Legacy)return "Vínculo de ficha";
        if(kind==EdgeKind.Field)return "Campo";
        if(kind==EdgeKind.Chapter)return "Capítulo";
        return "Acontecimiento";
    }
    void FilterGraph(EdgeDirection direction,EdgeKind? kind,int depth){
        graphDirection=direction;graphKind=kind;graphDepth=depth;DrawPage();
    }
    void OpenGraphRecord(D record){
        if(record==null)return;
        if(record.ContainsKey("cat")){ShowEntry(record);return;}
        if(A(book,"events").Contains(record))ShowEvent(record);
        else{
            var volume=saga==null?book:saga.Owner(record);if(volume==null)return;
            var target=volume==book?this:GoVolume(volume,false);
            target.SetChapter(record);target.Switch("Manuscrito");
        }
    }
    void ShowBrokenLinks(){
        var index=ProjectGraph();
        var rows=index.Broken.Select(edge=>new Item(index.Node(edge.Source)??index.Node(edge.Target),
            index.Label(edge.Source)+" → "+index.Label(edge.Target)+" · "+edge.Label)).ToList();
        if(rows.Count==0){MessageBox.Show(this,Locale.T("No se detectaron vínculos con extremos ausentes."));return;}
        var picked=Input.Pick(this,"Vínculos con origen o destino ausente",rows);
        if(picked!=null)OpenGraphRecord(picked.Data);
    }
    void FindGraphRoute(){
        if(node==null)return;
        var index=ProjectGraph();var root=S(node,"id");
        var target=Input.Pick(this,"Destino de la ruta",index.Nodes.Where(r=>r!=node)
            .Select(r=>new Item(r,index.Label(S(r,"id"))+" · "+ShortNodeId(r))));
        if(target==null)return;
        bool truncated;var route=index.Route(root,S(target.Data,"id"),graphDirection,graphKind,out truncated);
        if(route.Count==0){
            MessageBox.Show(this,truncated?Locale.T("Se revisaron 5.000 nodos sin encontrar una ruta."):Locale.T("No hay ruta con la dirección y el origen seleccionados."));return;
        }
        var stops=route.Select(h=>new Item(index.Node(h.Node),index.Label(h.Parent)+" "+
            h.Edge.DirectionFrom(h.Parent)+" "+index.Label(h.Node)+" · "+h.Edge.Label));
        var selected=Input.Pick(this,"Ruta · "+route.Count+" vínculos",stops);
        if(selected!=null)OpenGraphRecord(selected.Data);
    }
    static string ShortNodeId(D row){
        string id=S(row,"id");return id.Substring(0,Math.Min(8,id.Length));
    }
    void ManageRelations(D origin){
        if(origin==null)return;
        var index=ProjectGraph();string sourceId=S(origin,"id");
        var items=new List<Item>{new Item(null,Locale.T("+ Crear relación tipada"))};
        var incident=index.Incident(sourceId,EdgeDirection.Both).ToList();
        items.AddRange(incident.Select(edge=>new Item(edge.Record,edge.DirectionFrom(sourceId)+" "+edge.Label+" · "+
            index.Label(edge.Other(sourceId))+" · "+EdgeKindLabel(edge.Kind))));
        var choice=Input.Pick(this,"Relaciones de "+Model.Name(origin),items);
        if(choice==null)return;
        int choiceIndex=items.IndexOf(choice);var selectedEdge=choiceIndex==0?null:incident[choiceIndex-1];
        if(selectedEdge!=null&&selectedEdge.Record==null){
            OpenGraphRecord(index.Node(selectedEdge.Source)??index.Node(selectedEdge.Target));return;
        }
        EditTypedRelation(origin,selectedEdge==null?null:selectedEdge.Record);
    }
    void EditRelationConstraints(){
        var policies=RelationConstraints.Policies(book).ToArray();
        var types=policies.Concat(RelationConstraints.Edges(book)).Select(row=>S(row,"type")).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(item=>item,StringComparer.CurrentCultureIgnoreCase);
        var add=new Item(null,Locale.T("Configurar otro tipo…"));
        var choice=Input.Pick(this,"Reglas de las relaciones",new[]{add}.Concat(types.Select(type=>new Item(
            policies.FirstOrDefault(row=>String.Equals(S(row,"type"),type,StringComparison.OrdinalIgnoreCase)),type))));
        if(choice==null)return;
        var current=choice.Data;
        using(var form=new Input(Locale.T("Cardinalidad y ciclos"))){
            bool fresh=choice==add;
            if(fresh)form.Add("Tipo de relación","");
            else form.AddInfo(Locale.T("Tipo"),choice.Text);
            form.Add("Máximo de destinos por nodo (0 sin límite)",current==null?"0":S(current,"outgoing"));
            form.Add("Máximo de orígenes por nodo (0 sin límite)",current==null?"0":S(current,"incoming"));
            form.Options("Ciclos",new[]{"Permitir","Impedir"},S(current,"acyclic")=="True"?"Impedir":"Permitir");
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            int outgoing,incoming;
            if(!Int32.TryParse(form.Get("Máximo de destinos por nodo (0 sin límite)"),out outgoing)||
                !Int32.TryParse(form.Get("Máximo de orígenes por nodo (0 sin límite)"),out incoming))
                throw new InvalidDataException(Locale.T("Introduce límites enteros."));
            string name=fresh?form.Get("Tipo de relación"):choice.Text;
            RelationConstraints.Configure(book,name,outgoing,incoming,form.Get("Ciclos")=="Impedir");
            Changed();DrawPage();
        }
    }
    void EditTypedRelation(D origin,D previous,D preferredTarget=null,IWin32Window owner=null){
        var index=ProjectGraph();string source=previous==null?S(origin,"id"):S(previous,"from");
        string oldTarget=S(previous,"to");var allowed=index.Nodes.Where(r=>S(r,"id")!=source).ToList();
        var targets=allowed.Select(r=>index.Label(S(r,"id"))+" · "+S(r,"id")).ToList();
        int old=allowed.FindIndex(r=>S(r,"id")==(preferredTarget==null?oldTarget:S(preferredTarget,"id")));
        if(oldTarget!=""&&old<0){old=allowed.Count;allowed.Add(null);targets.Add("Destino ausente · "+oldTarget);}
        if(targets.Count==0){MessageBox.Show(this,Locale.T("Crea otro nodo para establecer la relación."));return;}
        using(var form=new Input(previous==null?Locale.T("Crear relación"):Locale.T("Editar relación"))){
            form.AddInfo(Locale.T("Origen"),index.Label(source));
            form.Options("Destino",targets,old<0?targets[0]:targets[old]);
            form.Add("Tipo de relación",S(previous,"type"));
            form.Options("Dirección",new[]{"Del origen al destino","Mutua"},S(previous,"direction")=="both"?"Mutua":"Del origen al destino");
            form.Add("Notas de la relación",S(previous,"note"),true);
            if(previous!=null)form.Options("Acción",new[]{"Guardar cambios","Quitar relación"},"Guardar cambios");
            if(form.ShowDialog(owner??this)!=DialogResult.OK)return;
            var stored=A(book,NarrativeGraph.StoredKey);
            if(previous!=null&&form.Get("Acción")=="Quitar relación"){
                int oldIndex=stored.IndexOf(previous);stored.RemoveAt(oldIndex);
                undoRelation=()=>{RelationConstraints.CheckChange(book,null,previous);stored.Insert(Math.Min(oldIndex,stored.Count),previous);};
            }else{
                string type=form.Get("Tipo de relación");
                if(type=="")throw new InvalidDataException(Locale.T("Indica el tipo de relación."));
                var selected=allowed[targets.IndexOf(form.Get("Destino"))];
                string target=selected==null?oldTarget:S(selected,"id"),direction=form.Get("Dirección")=="Mutua"?"both":"forward";
                if(stored.Cast<D>().Any(r=>r!=previous&&S(r,"direction")==direction&&String.Equals(S(r,"type"),type,StringComparison.OrdinalIgnoreCase)&&
                    (S(r,"from")==source&&S(r,"to")==target||direction=="both"&&S(r,"from")==target&&S(r,"to")==source)))
                    throw new InvalidDataException(Locale.T("Ya existe una relación con ese tipo, extremos y dirección."));
                var data=previous==null?Model.Obj("id",Model.Id(),"from",source):new D(previous);
                data["to"]=target;data["type"]=type;data["direction"]=direction;data["note"]=form.Raw("Notas de la relación");
                RelationConstraints.CheckChange(book,previous,data);
                if(previous==null){
                    stored.Add(data);undoRelation=()=>stored.Remove(data);
                }else{
                    var oldData=new D(previous);
                    foreach(var pair in data)previous[pair.Key]=pair.Value;
                    undoRelation=()=>{
                        RelationConstraints.CheckChange(book,previous,oldData);
                        previous.Clear();foreach(var pair in oldData)previous.Add(pair.Key,pair.Value);
                    };
                }
            }
            Changed();DrawPage();
        }
    }
    IEnumerable<KeyValuePair<string,string>> NarrativeFacts(D r){
        var fields=Model.Fields(r);var names=EntityNames();
        foreach(var group in Model.Schema(book,S(r,"cat")).Cast<D>().Where(f=>!Model.IsArchived(f)).GroupBy(f=>S(f,"group"))){
            var lines=group.Select(f=>new{Label=S(f,"label"),Value=FieldDisplay(r,f,names)}).Where(x=>x.Value!="").Select(x=>x.Label+"   ·   "+x.Value).ToArray();
            if(lines.Length>0)yield return new KeyValuePair<string,string>(group.Key,String.Join(Environment.NewLine,lines));
        }
        var index=ProjectGraph();string id=S(r,"id");
        var incident=index.Incident(id,EdgeDirection.Both).ToList();
        var links=incident.Take(16).Select(e=>e.DirectionFrom(id)+" "+e.Label+" · "+index.Label(e.Other(id))).ToList();
        if(incident.Count>links.Count)links.Add("Consulta "+(incident.Count-links.Count)+" vínculos más en el mapa.");
        if(links.Count>0)yield return new KeyValuePair<string,string>("Relaciones",String.Join(Environment.NewLine,links));
    }
    static readonly string[] FieldCodes={"short","long","number","choice","ref"};
    static readonly string[] FieldNames={"Texto breve","Texto extenso","Número","Lista de opciones","Referencia"};
    static string FieldFormatLabel(D field){
        int index=Array.IndexOf(FieldCodes,S(field,"kind"));
        return index<0?S(field,"kind"):FieldNames[index];
    }

    void ResolveMigrationValue(IWin32Window owner,FieldMigration migration,FieldMigration.Change change){
        string kind=S(change.After,"kind");
        if(kind=="choice"||kind=="ref"){
            var choices=new List<Item>();
            if(kind=="choice"){
                choices.AddRange(A(change.After,"choices").Cast<string>().Select(value=>new Item(Model.Obj("value",value),value)));
            }else{
                choices.AddRange(Model.Rows(book,"entries").Where(record=>FieldMigration.AcceptsReference(change.After,change.Record,record))
                    .OrderBy(Model.Name).Select(record=>new Item(Model.Obj("value",S(record,"id")),EntryListLabel(record)+" · "+ShortNodeId(record))));
            }
            choices.Add(new Item(null,Locale.T("Dejar el campo vacío")));
            var selected=Input.Pick(owner,Locale.F("Resultado en {0}", Model.Name(change.Record)),choices);
            if(selected!=null)migration.Resolve(change,selected.Data==null?null:S(selected.Data,"value"));
            return;
        }
        using(var form=new AtlasWindow(Locale.T("Editar resultado"),Locale.T("Aceptar valor"))){
            var body=form.Section("Valor de la ficha");
            AtlasUi.Add(body,AtlasUi.Title(S(change.After,"label")+" · "+Model.Name(change.Record),14));
            if(change.Problem!=null)AtlasUi.Add(body,new Label{AutoSize=true,Text=change.Problem});
            var action=AtlasUi.Choice(new[]{"Asignar valor","Dejar el campo vacío"},"Asignar valor");
            var input=AtlasUi.TextField(change.Result as string??"",kind=="long");
            AtlasUi.Field(body,"Acción",action);AtlasUi.Field(body,"Valor nuevo",input);
            action.SelectedIndexChanged+=(s,e)=>{input.Enabled=action.SelectedIndex==0;form.Feedback.Text="";};
            input.TextChanged+=(s,e)=>form.Feedback.Text="";
            form.Commit=()=>{
                try{migration.Resolve(change,action.SelectedIndex==0?input.Text:null);return true;}
                catch(InvalidDataException error){form.Feedback.Text=error.Message;input.Focus();return false;}
            };
            form.SelectPage(0);
            form.ShowDialog(owner);
        }
    }

    bool ReviewFieldMigration(IWin32Window owner,FieldMigration migration){
        using(var form=WorkspaceDialog(Locale.T("Revisar conversión de campos")))
        using(var grid=ResultGrid()){
            var names=EntityNames();
            var groups=migration.Changes.ToLookup(change=>S(change.After,"key"),StringComparer.Ordinal);
            var conversions=migration.Conversions.ToArray();
            var blockedViews=new HashSet<string>(StringComparer.Ordinal);
            var heading=new Label{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(8,6,8,12),UseMnemonic=false};
            AddColumn(grid,Locale.T("Campo y formato"),210);AddColumn(grid,Locale.T("Ficha"),150);AddColumn(grid,Locale.T("Valor original"),185);
            AddColumn(grid,Locale.T("Resultado"),185);AddColumn(grid,Locale.T("Estado"),170);
            grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None;
            foreach(DataGridViewColumn column in grid.Columns){
                column.FillWeight=column.Width;column.MinimumWidth=105;column.AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;
            }
            Action<DataGridViewRow,FieldMigration.Change> update=(row,change)=>{
                row.Cells[3].Value=change.Problem!=null?"Pendiente":BatchValue(change.Result,change.HasResult,S(change.After,"kind")=="ref",names);
                row.Cells[4].Value=change.Problem??(change.HasResult?"Listo":"Quitar valor");
                row.Cells[4].Style.ForeColor=change.Problem==null?Surface.Ink:Color.Maroon;
            };
            int pending=migration.Changes.Count(change=>change.Problem!=null);
            foreach(var conversion in conversions){
                var before=(D)conversion["before"];var after=(D)conversion["after"];
                string key=S(conversion,"key"),caption=S(after,"label")+" · "+FieldFormatLabel(before)+" → "+FieldFormatLabel(after);
                if(S(before,"kind")=="number"&&(S(after,"kind")!="number"||Model.IsArchived(after))){
                    foreach(var layout in EntityTableViews.List(book).Where(candidate=>S(candidate,"category")==migration.Category&&
                        S(candidate,"range")==EntityTableViews.FieldColumn(after)&&(S(candidate,"minimum")!=""||S(candidate,"maximum")!="")))
                        blockedViews.Add(S(layout,"id"));
                }
                foreach(var change in groups[key]){
                    string recordName=Model.Name(change.Record)+" · "+ShortNodeId(change.Record);
                    if(Model.IsArchived(change.Record))recordName+=" · Archivada";
                    string original=MigrationValue(change.Original,change.HadOriginal,before,names);
                    var row=grid.Rows[grid.Rows.Add(caption,recordName,original)];
                    row.Tag=change;update(row,change);
                }
                if(!groups[key].Any())grid.Rows.Add(caption,"Sin valores asignados","","","Listo");
            }
            EnableTableValuePreview(form,grid,0,1,2,3,4);
            var apply=Surface.Button("Aplicar conversión",()=>form.DialogResult=DialogResult.OK,true);
            var cancel=ActionButton("Volver al diseño",()=>form.DialogResult=DialogResult.Cancel);
            var edit=ActionButton("Resolver valor…",()=>{
                var row=grid.CurrentRow;var change=row==null?null:row.Tag as FieldMigration.Change;
                if(change==null)return;
                bool wasPending=change.Problem!=null;
                try{ResolveMigrationValue(form,migration,change);}
                catch(InvalidDataException error){MessageBox.Show(form,error.Message,Locale.T("Resolver valor"),MessageBoxButtons.OK,MessageBoxIcon.Warning);return;}
                if(wasPending&&change.Problem==null)pending--;
                update(row,change);
            });
            var next=ActionButton("Siguiente pendiente",()=>{
                int current=grid.CurrentRow==null?-1:grid.CurrentRow.Index;
                var row=grid.Rows.Cast<DataGridViewRow>().Where(candidate=>candidate.Tag is FieldMigration.Change&&
                    ((FieldMigration.Change)candidate.Tag).Problem!=null).OrderBy(candidate=>candidate.Index<=current).FirstOrDefault();
                if(row!=null)grid.CurrentCell=row.Cells[4];
            });
            Action status=()=>{
                edit.Enabled=grid.CurrentRow!=null&&grid.CurrentRow.Tag is FieldMigration.Change;
                next.Enabled=pending>0;
                apply.Enabled=pending==0;
                heading.Text=Locale.F("{0} · {1} campos · {2} valores revisados{3}{4}", migration.Category, conversions.Length, migration.Changes.Count(), (pending>0?"\nResuelve los "+pending+" valores pendientes antes de aplicar.":"\nPulsa Entrar en una celda para leerla completa."), (blockedViews.Count>0?"\n"+blockedViews.Count+" vistas guardadas requerirán revisar su intervalo.":""));
            };
            edit.Click+=(s,e)=>status();grid.CurrentCellChanged+=(s,e)=>status();
            var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(4,8,4,0),
                FlowDirection=FlowDirection.RightToLeft};
            footer.Controls.Add(apply);footer.Controls.Add(cancel);footer.Controls.Add(edit);footer.Controls.Add(next);
            form.CancelButton=cancel;
            form.Controls.Add(grid);form.Controls.Add(footer);form.Controls.Add(heading);
            status();form.ActiveControl=grid;
            return form.ShowDialog(owner)==DialogResult.OK;
        }
    }

    static string MigrationValue(object value,bool present,D field,Dictionary<string,string> names){
        return value is D||value is L?Model.Encode(Model.Obj("valor",value)):BatchValue(value,present,S(field,"kind")=="ref",names);
    }

    IEnumerable<D> MergeableFields(string category){
        return Model.Schema(book,category).Cast<D>().Where(field=>!Model.IsArchived(field)&&FieldMigration.Supports(S(field,"kind")));
    }

    void MergeFields(){
        if(book==null)return;
        var type=view=="Tipos"?nav.SelectedItem as Item:null;
        if(type==null||!MergeableFields(type.Text).Skip(1).Any()){
            var types=A(book,"cats").Cast<L>().Select(category=>(string)category[0])
                .Where(category=>MergeableFields(category).Skip(1).Any()).Select(category=>new Item(null,category));
            var choices=types.ToArray();
            if(choices.Length==0){MessageBox.Show(this,Locale.T("Necesitas dos campos activos en un mismo tipo de ficha."),Locale.T("Fusionar campos"));return;}
            type=Input.Pick(this,"Tipo de ficha",choices);
            if(type==null)return;
        }
        string name=type.Text;
        var fields=MergeableFields(name).Select(field=>
            new Item(field,S(field,"label")+" · "+S(field,"group")+" · "+FieldFormatLabel(field))).ToArray();
        using(var form=new AtlasWindow(Locale.F("Fusionar campos · {0}", name),Locale.T("Revisar fusión"))){
            var page=form.Section("Origen y destino");
            var source=new StudioCombo{Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList};
            var target=new StudioCombo{Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList};
            source.Items.AddRange(fields);
            target.Enabled=false;
            AtlasUi.Field(page,"Campo de origen",source);
            AtlasUi.Field(page,"Campo de destino",target);
            AtlasUi.Add(page,new Label{AutoSize=true,MaximumSize=new Size(460,0),
                Text=Locale.T("El destino conserva su formato y su lugar en las fichas. El origen se archiva y puedes recuperarlo con el historial.")});
            source.SelectedIndexChanged+=(s,e)=>{
                var previous=target.SelectedItem;
                target.Items.Clear();
                target.Items.AddRange(fields.Where(item=>item!=source.SelectedItem).ToArray());
                if(previous!=source.SelectedItem)target.SelectedItem=previous;
                target.Enabled=source.SelectedItem!=null;
                form.Feedback.Text="";
            };
            target.SelectedIndexChanged+=(s,e)=>form.Feedback.Text="";
            form.Commit=()=>{
                var from=source.SelectedItem as Item;var into=target.SelectedItem as Item;
                if(from==null||into==null){form.Feedback.Text=Locale.T("Selecciona el origen y el destino.");return false;}
                try{
                    var migration=FieldMigration.Merge(book,name,from.Data,into.Data);
                    if(!ReviewFieldMerge(form,migration,from.Data,into.Data))return false;
                    migration.Apply();return true;
                }catch(InvalidDataException error){form.Feedback.Text=error.Message;return false;}
            };
            form.SelectPage(0);
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            Changed();RefreshView();
        }
    }

    void ResolveFieldMerge(IWin32Window owner,FieldMigration migration,FieldMigration.MergeRow row){
        var options=new List<Item>();
        string joined=row.JoinedText();
        if(row.CanKeep&&row.Destination.HadOriginal)options.Add(new Item(Model.Obj("action","keep"),Locale.T("Conservar valor de destino")));
        if(row.Incoming.Problem==null)options.Add(new Item(Model.Obj("action","use"),Locale.T("Usar valor de origen")));
        if(joined!=null)options.Add(new Item(Model.Obj("action","join"),Locale.T("Conservar ambos textos")));
        options.Add(new Item(Model.Obj("action","edit"),Locale.T("Introducir otro valor…")));
        options.Add(new Item(Model.Obj("action","clear"),Locale.T("Dejar destino vacío")));
        var selected=Input.Pick(owner,Locale.F("Resultado en {0}", Model.Name(row.Destination.Record)),options);
        if(selected==null)return;
        switch(S(selected.Data,"action")){
            case "keep":migration.KeepDestination(row);break;
            case "use":migration.UseIncoming(row);break;
            case "join":migration.Resolve(row.Destination,joined);break;
            case "edit":ResolveMigrationValue(owner,migration,row.Destination);break;
            case "clear":migration.Resolve(row.Destination,null);break;
        }
    }

    bool ReviewFieldMerge(IWin32Window owner,FieldMigration migration,D from,D into){
        using(var form=WorkspaceDialog(Locale.T("Revisar fusión de campos")))
        using(var grid=ResultGrid()){
            var names=EntityNames();
            var rows=migration.MergeRows.ToArray();
            int pending=rows.Count(row=>row.Destination.Problem!=null);
            string sourceColumn=EntityTableViews.FieldColumn(from);
            var layouts=EntityTableViews.List(book).Where(layout=>S(layout,"category")==migration.Category).ToArray();
            int intervals=layouts.Count(layout=>S(layout,"range")==sourceColumn&&(S(layout,"minimum")!=""||S(layout,"maximum")!=""));
            int projections=layouts.Count(layout=>S(layout,"sort")==sourceColumn||
                Model.Rows(layout,"columns").Any(setting=>S(setting,"key")==sourceColumn&&Object.Equals(setting["visible"],true)));
            var heading=new Label{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(8,6,8,12),UseMnemonic=false};
            form.ClientSizeChanged+=(s,e)=>heading.MaximumSize=new Size(Math.Max(1,form.ClientSize.Width-form.Padding.Horizontal),0);
            heading.MaximumSize=new Size(Math.Max(1,form.ClientSize.Width-form.Padding.Horizontal),0);
            string originTitle=String.Join(" · ",new[]{S(from,"group"),S(from,"label")}.Where(value=>value!=""));
            string destinationTitle=String.Join(" · ",new[]{S(into,"group"),S(into,"label")}.Where(value=>value!=""));
            AddColumn(grid,Locale.T("Ficha"),170);AddColumn(grid,Locale.T("Valor de origen"),185);AddColumn(grid,Locale.T("Valor de destino"),185);
            AddColumn(grid,Locale.T("Resultado"),185);AddColumn(grid,Locale.T("Estado"),200);
            grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None;
            foreach(DataGridViewColumn column in grid.Columns){
                column.FillWeight=column.Width;column.MinimumWidth=105;column.AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;
            }
            Action<DataGridViewRow,FieldMigration.MergeRow> update=(line,row)=>{
                var destination=row.Destination;
                line.Cells[3].Value=destination.Problem!=null?"Pendiente":MigrationValue(destination.Result,destination.HasResult,into,names);
                line.Cells[4].Value=destination.Problem??"Listo";
                line.Cells[4].Style.ForeColor=destination.Problem==null?Surface.Ink:Color.Maroon;
            };
            foreach(var row in rows){
                var record=row.Source.Record;
                string label=Model.Name(record)+" · "+ShortNodeId(record)+(Model.IsArchived(record)?" · Archivada":"");
                var line=grid.Rows[grid.Rows.Add(label,MigrationValue(row.Source.Original,true,from,names),
                    MigrationValue(row.Destination.Original,row.Destination.HadOriginal,into,names))];
                line.Tag=row;update(line,row);
            }
            EnableTableValuePreview(form,grid,0,1,2,3,4);
            var apply=Surface.Button("Aplicar fusión",()=>form.DialogResult=DialogResult.OK,true);
            var cancel=ActionButton("Volver",()=>form.DialogResult=DialogResult.Cancel);
            var edit=ActionButton("Resolver valor…",()=>{
                var line=grid.CurrentRow;var row=line==null?null:line.Tag as FieldMigration.MergeRow;
                if(row==null)return;
                bool wasPending=row.Destination.Problem!=null;
                try{ResolveFieldMerge(form,migration,row);}
                catch(InvalidDataException error){MessageBox.Show(form,error.Message,Locale.T("Resolver valor"),MessageBoxButtons.OK,MessageBoxIcon.Warning);return;}
                if(wasPending&&row.Destination.Problem==null)pending--;
                update(line,row);
            });
            var next=ActionButton("Siguiente pendiente",()=>{
                int current=grid.CurrentRow==null?-1:grid.CurrentRow.Index;
                var line=grid.Rows.Cast<DataGridViewRow>().Where(candidate=>candidate.Tag is FieldMigration.MergeRow&&
                    ((FieldMigration.MergeRow)candidate.Tag).Destination.Problem!=null).OrderBy(candidate=>candidate.Index<=current).FirstOrDefault();
                if(line!=null)grid.CurrentCell=line.Cells[4];
            });
            Action status=()=>{
                edit.Enabled=grid.CurrentRow!=null&&grid.CurrentRow.Tag is FieldMigration.MergeRow;
                next.Enabled=pending>0;apply.Enabled=pending==0;
                heading.Text=Locale.F("{0} → {1} · {2} fichas con datos en el origen{3}{4}{5}", originTitle, destinationTitle, rows.Length, (pending>0?"\nResuelve los "+pending+" resultados pendientes.":"\nEl origen quedará archivado. Pulsa Entrar para leer una celda completa."), (projections>0?"\nEl origen se omitirá en las columnas o el orden de "+projections+" vistas.":""), (intervals>0?"\n"+intervals+" vistas requerirán actualizar el intervalo.":""));
            };
            edit.Click+=(s,e)=>status();grid.CurrentCellChanged+=(s,e)=>status();
            var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(4,8,4,0),
                FlowDirection=FlowDirection.RightToLeft};
            footer.Controls.Add(apply);footer.Controls.Add(cancel);footer.Controls.Add(edit);footer.Controls.Add(next);
            form.CancelButton=cancel;
            form.Controls.Add(grid);form.Controls.Add(footer);form.Controls.Add(heading);
            status();form.ActiveControl=rows.Length==0?cancel:(Control)grid;
            return form.ShowDialog(owner)==DialogResult.OK;
        }
    }

    void SelectInteractorType(string name){
        Switch("Tipos");
        for(int i=0;i<nav.Items.Count;i++){
            if(((Item)nav.Items[i]).Text!=name)continue;
            nav.SelectedIndex=i;
            break;
        }
    }

    void RenameInteractorType(string name){
        var impact=InteractorTypes.Describe(book,name);
        using(var form=new Input(Locale.T("Renombrar tipo de interactor"))){
            form.Add("Nombre",name);
            form.AddInfo(Locale.T("Fichas"),impact.Entries.ToString());
            form.AddInfo(Locale.T("Campos de otros tipos que apuntan aquí"),impact.References.ToString());
            form.AddInfo(Locale.T("Vistas guardadas"),impact.Views.ToString());
            form.AddInfo(Locale.T("Operaciones recuperables que se actualizan"),impact.History.ToString());
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            string next=form.Get("Nombre");
            if(next==name)return;
            Sync();
            InteractorTypes.Rename(book,name,next);
            if(lastFieldBatch!=null)lastFieldBatch.RenameCategory(name,next);
            Changed();SelectInteractorType(next);
        }
    }

    void ToggleInteractorType(string name){
        Sync();
        InteractorTypes.SetArchived(book,name,!InteractorTypes.IsArchived(book,name));
        Changed();SelectInteractorType(name);
    }

    void DeleteInteractorType(string name){
        var impact=InteractorTypes.Describe(book,name);
        if(!impact.CanDelete){
            var blockers=new List<string>();
            if(impact.Entries>0)blockers.Add(impact.Entries+" fichas, incluidas las archivadas");
            if(impact.References>0)blockers.Add(impact.References+" campos de otros tipos que apuntan a éste");
            if(impact.History>0)blockers.Add(impact.History+" operaciones recuperables que dependen de él");
            MessageBox.Show(this,Locale.F("Para retirar el tipo «{0}» sin perder datos, revisa estas dependencias:\n\n{1}\n\nPuedes archivarlo y conservar sus fichas, referencias e historial.", name, String.Join("\n",blockers)),
                Locale.T("Eliminar tipo"),MessageBoxButtons.OK,MessageBoxIcon.Information);
            return;
        }
        string views=impact.Views==0?"":Environment.NewLine+"Se retirarán también "+impact.Views+" vistas de este tipo.";
        if(MessageBox.Show(this,Locale.F("¿Eliminar el tipo «{0}»?{1}{2}Puedes recuperar su estructura y sus vistas desde Tipos.", name, views, Environment.NewLine), Locale.T("Eliminar tipo"),
            MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
        Sync();InteractorTypes.Delete(book,name);Changed();RefreshView();
    }

    void RestoreInteractorType(){
        Sync();
        string name=InteractorTypes.Restore(book);
        Changed();SelectInteractorType(name);
    }

    void DeleteSchemaField(string category){
        var choices=Model.Schema(book,category).Cast<D>().Where(definition=>FieldMigration.Supports(S(definition,"kind")))
            .Select(definition=>{
                string identity=S(definition,"key");
                return new Item(definition,S(definition,"label")+" · "+S(definition,"group")+" · "+identity.Substring(0,Math.Min(8,identity.Length)));
            }).ToArray();
        if(choices.Length==0)return;
        var selected=Input.Pick(this,"Eliminar campo de "+category,choices);
        if(selected==null)return;
        var field=selected.Data;
        var draft=FieldMigration.Delete(book,category,field);
        string column=EntityTableViews.FieldColumn(field);
        var affected=EntityTableViews.List(book).Where(view=>S(view,"category")==category&&
            (S(view,"range")==column||S(view,"sort")==column||Model.Rows(view,"columns").Any(item=>S(item,"key")==column))).ToArray();
        using(var form=new Input(Locale.F("Eliminar {0}", S(field,"label")))){
            form.AddInfo(Locale.T("Fichas con el campo presente"),draft.Changes.Count().ToString());
            form.AddInfo(Locale.T("Vistas guardadas"),affected.Length==0?Locale.T("Ninguna"):String.Join(", ",affected.Take(8).Select(view=>S(view,"name")))+
                (affected.Length>8?" y "+(affected.Length-8)+" más":""));
            form.AddInfo(Locale.T("Resultado"),S(field,"kind")=="ref"?Locale.T("Se retira el campo y sus referencias de las fichas y del mapa."):
                Locale.T("Se retira el campo y sus valores de las fichas."));
            form.AddInfo(Locale.T("Recuperación"),Locale.T("Deshacer cambio de campos recupera la definición y los datos aunque cierres la novela."));
            if(form.ShowDialog(this)!=DialogResult.OK)return;
        }
        draft.Apply();Changed();RefreshView();
    }

    void UndoFieldMigration(){
        var saved=FieldMigration.Last(book);
        if(saved==null){MessageBox.Show(this,Locale.T("Todavía no hay cambios de campos para deshacer."),Locale.T("Campos de Universo"));return;}
        var fields=Model.Rows(saved,"fields").ToArray();
        bool merge=S(saved,"operation")=="merge";
        bool deletion=S(saved,"operation")=="delete";
        string title=(merge?"Deshacer fusión · ":deletion?"Recuperar campo eliminado · ":"Deshacer conversión · ")+S(saved,"category");
        string list=String.Join("\n",fields.Take(8).Select(field=>S(field,"label")+" · "+Model.A(field,"values").Count+" valores"));
        if(fields.Length>8)list+="\nY "+(fields.Length-8)+" campos más.";
        string explanation=deletion?"Se recuperará el campo con sus valores y referencias originales.":
            merge?"Se recuperará el campo de origen y se restaurarán los valores afectados.":
            "Se restaurará el formato y los valores originales de estos campos.";
        if(MessageBox.Show(this,explanation+"\n\n"+list,
            title,MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
        FieldMigration.Undo(book);Changed();RefreshView();
    }

    bool EditFieldRules(IWin32Window owner,D field,D previous,out D configured){
        configured=null;
        using(var form=new Input(Locale.T("Reglas del campo"))){
            const string mandatory="Obligatoriedad",initial="Valor por defecto",minimum="Mínimo",maximum="Máximo",length="Longitud máxima";
            string kind=S(field,"kind");
            form.Options(mandatory,new[]{"Opcional","Obligatorio"},S(previous,"required")=="True"?"Obligatorio":"Opcional");
            string value=S(previous,"default");
            var choices=new Dictionary<string,string>{{"Sin valor por defecto",""}};
            var entries=Model.Rows(book,"entries").ToDictionary(item=>S(item,"id"),StringComparer.Ordinal);
            if(kind=="choice"){
                foreach(string option in A(field,"choices"))choices["Opción · "+option]=option;
            }else if(kind=="ref"){
                foreach(var target in entries.Values.Where(item=>FieldMigration.AcceptsReference(field,null,item)).OrderBy(Model.Name))
                    choices[EntryListLabel(target)+" · "+S(target,"id")]=S(target,"id");
            }
            if(kind=="choice"||kind=="ref")
                form.Options(initial,choices.Keys,choices.FirstOrDefault(pair=>pair.Value==value).Key);
            else form.Add(initial,value,kind=="long");
            if(kind=="number"){
                form.Add(minimum,S(previous,"min"));form.Add(maximum,S(previous,"max"));
            }
            if(kind=="long"||kind=="short")form.Add(length,S(previous,"maxLength"));
            form.AddInfo(Locale.T("Aplicación"),Locale.T("El valor por defecto se aplica a nuevas fichas. El editor valida los valores al guardar la ficha."));
            if(form.ShowDialog(owner)!=DialogResult.OK)return false;
            var candidate=Model.Obj("required",form.Get(mandatory)=="Obligatorio",
                "default",kind=="choice"||kind=="ref"?choices[form.Raw(initial)]:kind=="long"?form.Raw(initial):form.Get(initial));
            if(kind=="number"){candidate["min"]=form.Get(minimum);candidate["max"]=form.Get(maximum);}
            if(kind=="long"||kind=="short")candidate["maxLength"]=form.Get(length);
            field["rules"]=candidate;
            FieldRules.ValidateDefinition(field);
            string problem=FieldRules.Validate(field,null,S(candidate,"default"),entries,false);
            if(problem!=null)throw new InvalidDataException(problem);
            configured=candidate;
            return true;
        }
    }

    void DesignType(bool fresh,string template=null){
        var item=nav.SelectedItem as Item;if(!fresh&&(view!="Tipos"||item==null))return;
        string original=fresh?(template==null?"":template+" (copia)"):item.Text;
        var existing=fresh?(template==null?new L():Model.Schema(book,template)):Model.Schema(book,original);
        using(var form=new AtlasWindow(fresh?Locale.T("Crear tipo de interactor"):Locale.F("Diseñar {0}", original),fresh?Locale.T("Crear tipo"):Locale.T("Aplicar estructura"))){
            var page1=form.Section("Estructura");var name=AtlasUi.TextField(original,false);name.ReadOnly=!fresh;AtlasUi.Field(page1,"Nombre del tipo",name);
            var grid=new DataGridView{Dock=DockStyle.Top,Height=260,AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,
                AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize,
                BackgroundColor=Surface.Canvas,BorderStyle=BorderStyle.None,SelectionMode=DataGridViewSelectionMode.CellSelect,
                EnableHeadersVisualStyles=false,GridColor=Surface.Line,ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{BackColor=Surface.Tint,ForeColor=Surface.Ink}};
            grid.Columns.Add("label",Locale.T("Campo"));grid.Columns.Add("section",Locale.T("Sección"));
            grid.Columns.Add(new DataGridViewComboBoxColumn{Name="kind",HeaderText=Locale.T("Formato"),
                DataSource=FieldNames.Select(value=>new {Key=value,Caption=Locale.T(value)}).ToArray(),
                ValueMember="Key",DisplayMember="Caption"});
            grid.Columns.Add(new DataGridViewCheckBoxColumn{Name="archived",HeaderText=Locale.T("Archivado")});
            grid.RowTemplate.Height=Math.Max(28,form.Font.Height+10);AtlasUi.Add(page1,grid);
            AtlasUi.Add(page1,new Label{AutoSize=true,Text=Locale.T("Cambia el formato de un campo para revisar cómo se convertirán sus valores.")});
            var configs=new Dictionary<DataGridViewRow,string[]>();
            var rules=new Dictionary<DataGridViewRow,D>();
            Action<D> append=field=>{string k=field==null?"short":S(field,"kind");int ix=Array.IndexOf(FieldCodes,k);
                int i=grid.Rows.Add(field==null?"":S(field,"label"),field==null?"Detalles":S(field,"group"),FieldNames[Math.Max(0,ix)],field!=null&&Model.IsArchived(field));
                var row=grid.Rows[i];row.Tag=field;row.Cells[2].ReadOnly=ix<0;
                rules[row]=FieldRules.Of(field);
                string destination=S(field,"target");
                configs[row]=new[]{field!=null&&field.ContainsKey("choices")?String.Join(Environment.NewLine,A(field,"choices").Cast<string>()):"",destination==""?"*":destination};};
            foreach(D field in existing)append(field);
            var add=Surface.Button("+ Añadir campo",()=>{append(null);grid.CurrentCell=grid.Rows[grid.Rows.Count-1].Cells[0];grid.BeginEdit(true);form.Modified=true;});
            AtlasUi.Add(page1,add);
            AtlasUi.Add(page1,Surface.Button("Reglas del campo seleccionado…",()=>Safe(()=>{
                grid.EndEdit();
                var row=grid.CurrentRow;
                if(row==null||row.Cells[2].ReadOnly)return;
                int index=Array.IndexOf(FieldNames,Convert.ToString(row.Cells[2].Value));
                if(index<0)return;
                var field=Model.Obj("kind",FieldCodes[index],"target",configs[row][1],
                    "choices",configs[row][0].Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
                        .Select(line=>line.Trim()).Where(line=>line!="").Distinct().Cast<object>().ToList());
                D configured;
                if(EditFieldRules(form,field,rules[row],out configured)){rules[row]=configured;form.Modified=true;}
            })));
            var optionBox=AtlasUi.TextField("",true);
            var target=AtlasUi.Choice(new[]{"*"}.Concat(A(book,"cats").Cast<L>().Select(t=>(string)t[0])),"*");
            var optionLabel=new Label{Text=Locale.T("Opciones del campo seleccionado (una por línea)"),AutoSize=true};
            var targetLabel=new Label{Text=Locale.T("Tipo de ficha de destino"),AutoSize=true};
            AtlasUi.Add(page1,optionLabel);AtlasUi.Add(page1,optionBox);AtlasUi.Add(page1,targetLabel);AtlasUi.Add(page1,target);
            DataGridViewRow active=null;bool binding=false;
            Action show=()=>{binding=true;try{active=grid.CurrentRow;bool has=active!=null&&configs.ContainsKey(active);
                string kind=has?Convert.ToString(active.Cells[2].Value):"";
                optionBox.Visible=optionLabel.Visible=kind==FieldNames[3];target.Visible=targetLabel.Visible=kind==FieldNames[4];
                optionBox.Text=has?configs[active][0]:"";
                target.SelectedIndex=has?Math.Max(0,target.Items.IndexOf(configs[active][1])):0;
            }finally{binding=false;}};
            optionBox.TextChanged+=(s,e)=>{if(!binding&&active!=null){configs[active][0]=optionBox.Text;form.Modified=true;}};
            target.SelectedIndexChanged+=(s,e)=>{if(!binding&&active!=null){configs[active][1]=target.Text;form.Modified=true;}};
            grid.CurrentCellChanged+=(s,e)=>show();grid.CurrentCellDirtyStateChanged+=(s,e)=>{if(grid.IsCurrentCellDirty&&(grid.CurrentCell is DataGridViewComboBoxCell||grid.CurrentCell is DataGridViewCheckBoxCell))grid.CommitEdit(DataGridViewDataErrorContexts.Commit);};
            grid.CellValueChanged+=(s,e)=>{form.Modified=true;show();};grid.CellBeginEdit+=(s,e)=>form.Modified=true;name.TextChanged+=(s,e)=>form.Modified=true;
            form.SelectPage(0);show();
            form.Commit=()=>{grid.EndEdit();string title=name.Text.Trim();
                if(title==""||(fresh&&A(book,"cats").Cast<L>().Any(c=>String.Equals((string)c[0],title,StringComparison.CurrentCultureIgnoreCase)))){
                    form.Feedback.Text=Locale.T("Introduce un nombre de tipo único.");name.Focus();return false;}
                var labels=new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);var fields=new L();
                var retired=new List<string>();
                var referenceCandidates=Model.Rows(book,"entries").ToDictionary(row=>S(row,"id"),StringComparer.Ordinal);
                foreach(DataGridViewRow row in grid.Rows){
                    string label=Convert.ToString(row.Cells[0].Value).Trim();var old=row.Tag as D;
                    if(label==""&&old==null)continue;
                    string group=Convert.ToString(row.Cells[1].Value).Trim();
                    if(label==""||!labels.Add(group+"\u001f"+label)){form.Feedback.Text=Locale.T("Revisa los nombres repetidos dentro de la sección.");grid.CurrentCell=row.Cells[0];return false;}
                    bool archive=Object.Equals(row.Cells[3].Value,true);
                    if(!fresh&&old!=null&&!Model.IsArchived(old)&&archive){
                        int impacted=Model.Rows(book,"entries").Count(r=>S(r,"cat")==original&&S(Model.Fields(r),S(old,"key"))!="");
                        retired.Add(label+" · "+impacted+" fichas con valor");
                    }
                    int selectedKind=Array.IndexOf(FieldNames,Convert.ToString(row.Cells[2].Value));
                    string kind=row.Cells[2].ReadOnly?S(old,"kind"):FieldCodes[selectedKind];
                    var options=configs[row][0].Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim()).Where(x=>x!="").Distinct().Cast<object>().ToList();
                    if(kind=="choice"&&options.Count==0){grid.CurrentCell=row.Cells[0];form.Feedback.Text=Locale.T("Añade opciones a la lista.");return false;}
                    var f=old==null?Model.Obj("key",Model.Id(),"kind",kind,"target","*","choices",new L()):new D(old);
                    if(fresh&&old!=null)f["key"]=Model.Id();
                    f["label"]=label;f["group"]=group;f["archived"]=archive;
                    if(kind=="choice")f["choices"]=options;if(kind=="ref")f["target"]=configs[row][1];
                    if(rules[row]!=null)f["rules"]=rules[row];else f.Remove("rules");
                    try{
                        FieldRules.ValidateDefinition(f);
                        string problem=FieldRules.Validate(f,null,S(FieldRules.Of(f),"default"),referenceCandidates,false);
                        if(problem!=null)throw new InvalidDataException(Locale.F("Valor por defecto · {0}", problem));
                    }catch(InvalidDataException error){
                        grid.CurrentCell=row.Cells[0];form.Feedback.Text=label+" · "+error.Message;return false;
                    }
                    fields.Add(f);
                }
                if(retired.Count>0&&MessageBox.Show(form,Locale.F("Los campos archivados se ocultarán de las fichas y la tabla. Los valores se conservan. Puedes restaurarlos desde esta estructura.\n\n{0}", String.Join("\n",retired)),
                    Locale.T("Archivar campos"),MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return false;
                if(fresh){
                    try{InteractorTypes.Add(book,new L{title,"Layers","8fa9ce","",fields});}
                    catch(InvalidDataException error){form.Feedback.Text=error.Message;return false;}
                }
                else {
                    var migration=new FieldMigration(book,original,fields);
                    if(migration.IsConversion){
                        if(!ReviewFieldMigration(form,migration))return false;
                        try{migration.Apply();}
                        catch(InvalidDataException error){form.Feedback.Text=error.Message;return false;}
                    }else{existing.Clear();existing.AddRange(fields);}
                }
                return true;};
            if(form.ShowDialog(Form.ActiveForm??this)!=DialogResult.OK)return;
            Changed();Switch("Tipos");for(int i=0;i<nav.Items.Count;i++)if(nav.Items[i].ToString()==name.Text.Trim()){nav.SelectedIndex=i;break;}
        }
    }
}
}
