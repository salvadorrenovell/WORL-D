using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace WorldDesktop {
internal sealed class LibraryWorkspace : UserControl {
    sealed class Shelf {
        internal readonly string Key,Saga,Text;
        internal Shelf(string key,string saga,string text){Key=key;Saga=saga;Text=text;}
        public override string ToString(){return Text;}
    }

    readonly NovelLibraryStorage store;
    readonly Action<string> open;
    readonly PaintedGrid grid;
    readonly ListBox shelves=new ListBox{Dock=DockStyle.Fill,AccessibleName=Locale.T("Estanterías de la biblioteca")};
    readonly Label count,pathHint,note;
    readonly ComboBox state,sort;
    readonly TextBox query;
    readonly Button newSaga,sagaEdit,edit,link,move,show,favorite,archive,remove,openSelected,add,addFolder;
    readonly ToolTip hints=new ToolTip();
    NovelLibrary catalog;
    IList<D> rows=new List<D>();
    Dictionary<string,string> sagaNames=new Dictionary<string,string>();
    Dictionary<string,int> volumeNumbers=new Dictionary<string,int>();
    bool busy,refreshing;
    string loadWarning="";

    internal static Color CoverColor(string title){
        uint h=0;foreach(char c in title)h=unchecked(h*31+c);
        var colors=new[]{0x374D86,0x276061,0x803C59,0x52437B,0x274358,0x8B523C};
        return Color.FromArgb(unchecked((int)0xff000000)|colors[h%colors.Length]);
    }
    Control gallery;Action refreshGallery;bool covers;
    internal LibraryWorkspace(NovelLibraryStorage store,Action<string> create,Action<string> open,Action createSeries=null){
        this.store=store;this.open=open;
        Dock=DockStyle.Fill;Padding=new Padding(18);BackColor=Surface.Mist;ForeColor=Surface.Ink;
        Disposed+=(s,e)=>hints.Dispose();
        var banner=new LibraryBanner{Dock=DockStyle.Top,Height=96};
        var heading=AtlasUi.Title(Locale.T("Biblioteca"),21);
        heading.Dock=DockStyle.Top;heading.BackColor=Color.Transparent;heading.ForeColor=Surface.ChromeInk;
        heading.Padding=new Padding(16,9,10,2);
        var headerActions=Flow(DockStyle.Bottom,Surface.Dark,new Padding(12,1,7,5));
        headerActions.BackColor=Color.Transparent;
        headerActions.Controls.Add(Surface.Button("Nueva novela",()=>Run(()=>create(SelectedShelf.Saga)),true));
        if(createSeries!=null)headerActions.Controls.Add(Surface.Button("Nueva saga…",()=>Run(createSeries)));
        headerActions.Controls.Add(Surface.Button("Abrir proyecto…",()=>Run(()=>open(null))));
        add=Surface.Button("Añadir proyectos…",()=>AddFiles(false));headerActions.Controls.Add(add);
        addFolder=Surface.Button("Añadir carpeta…",()=>AddFiles(true));headerActions.Controls.Add(addFolder);
        banner.Controls.Add(headerActions);banner.Controls.Add(heading);
        Action headerSize=()=>banner.Height=heading.PreferredHeight+headerActions.Height+7;
        banner.SizeChanged+=(s,e)=>headerSize();headerActions.SizeChanged+=(s,e)=>headerSize();headerSize();

        var split=new StudioSplit{Dock=DockStyle.Fill,Width=1020,Panel1MinSize=158,Panel2MinSize=390,
            SplitterWidth=8,SplitterDistance=212,FixedPanel=FixedPanel.Panel1,MaximumDistance=360};
        var panel=new PaintedPanel{Dock=DockStyle.Fill,BackColor=Surface.Canvas,Padding=new Padding(10,9,10,10)};
        var caption=AtlasUi.Title(Locale.T("Estanterías"),13);caption.Dock=DockStyle.Top;
        var manage=Flow(DockStyle.Bottom,Surface.Canvas,new Padding(0,5,0,0));
        newSaga=Surface.Button("Nueva colección…",()=>Run(()=>EditSaga("")));manage.Controls.Add(newSaga);
        sagaEdit=Surface.Button("Editar colección…",()=>Run(()=>EditSaga(SelectedShelf.Saga)));
        manage.Controls.Add(sagaEdit);
        Surface.ListRows(shelves,false,false);
        panel.Controls.Add(shelves);panel.Controls.Add(manage);panel.Controls.Add(caption);split.Panel1.Controls.Add(panel);

        var top=Flow(DockStyle.Top,Surface.Canvas,new Padding(8,6,8,7));
        query=AtlasUi.TextField("",false);query.MaxLength=250;
        query.AccessibleName=Locale.T("Buscar proyectos");query.Margin=new Padding(3,5,10,2);
        var search=new Label{AutoSize=true,Text=Locale.T("Buscar proyectos"),Margin=new Padding(4,9,5,0)};
        state=Choice(new[]{"Todos los estados"}.Concat(NovelLibrary.States),"Estado editorial",145);
        sort=Choice(new[]{"Orden de biblioteca","Última apertura","Título"},"Orden de la lista",151);
        var searchFrame=new FieldFrame(query){Dock=DockStyle.None,Width=195,Margin=new Padding(3,3,7,3)};
        top.Controls.AddRange(new Control[]{search,searchFrame,state,sort});

        grid=new PaintedGrid{Dock=DockStyle.Fill,VirtualMode=true,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
            AllowUserToResizeRows=false,RowHeadersVisible=false,MultiSelect=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,
            BorderStyle=BorderStyle.None,BackgroundColor=Surface.Canvas,GridColor=Surface.Line,CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal,
            EnableHeadersVisualStyles=false,ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize,
            AccessibleName=Locale.T("Novelas de la biblioteca")};
        grid.RowTemplate.Height=Math.Max(68,Font.Height*4);
        grid.CellPainting+=(sender,args)=>{
            if(args.RowIndex<0||args.ColumnIndex!=0||args.RowIndex>=rows.Count||SystemInformation.HighContrast)return;
            args.PaintBackground(args.ClipBounds,true);
            string title=NovelLibrary.Label(rows[args.RowIndex]);
            int height=args.CellBounds.Height-16;
            var bounds=new Rectangle(args.CellBounds.Left+10,args.CellBounds.Top+8,height*2/3,height);
            Surface.Fill(args.Graphics,bounds,CoverColor(title),4);
            using(var pen=new Pen(Surface.Canary,2))args.Graphics.DrawLine(pen,bounds.Left+5,bounds.Y+4,bounds.Left+5,bounds.Bottom-4);
            var label=Rectangle.FromLTRB(bounds.Right+12,args.CellBounds.Top,args.CellBounds.Right-4,args.CellBounds.Bottom);
            if(label.Width>0)TextRenderer.DrawText(args.Graphics,Convert.ToString(args.FormattedValue),args.CellStyle.Font,label,Surface.Ink,
                TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
            args.Handled=true;
        };
        grid.DefaultCellStyle=new DataGridViewCellStyle{Font=Font,BackColor=Surface.Canvas,ForeColor=Surface.Ink,SelectionBackColor=Surface.Tint,
            SelectionForeColor=Surface.Ink,Padding=new Padding(8,4,8,4)};
        grid.AlternatingRowsDefaultCellStyle=new DataGridViewCellStyle{Font=Font,BackColor=Surface.Mist};
        grid.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{Font=Font,BackColor=Surface.Dark,ForeColor=Surface.ChromeInk,Padding=new Padding(8,5,8,5)};
        AddColumn("Proyecto",190,120);AddColumn("Colección",110,90);AddColumn("Estado editorial",80,80);AddColumn("Última apertura",90,85);
        grid.CellValueNeeded+=(s,e)=>ReadCell(e);
        grid.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0)OpenSelection();};
        grid.SelectionChanged+=(s,e)=>{if(!refreshing)ShowSelection();};
        grid.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;OpenSelection();}};

        var footer=Flow(DockStyle.Bottom,Surface.Mist,new Padding(1,5,0,0));
        openSelected=Surface.Button("Abrir proyecto",OpenSelection,true);
        edit=Surface.Button("Ficha de biblioteca…",()=>Run(EditNovel));
        move=Surface.Button("Mover volumen…",()=>Run(MoveVolume));
        favorite=Surface.Button("Marcar como favorita",()=>Toggle("favorite"));
        archive=Surface.Button("Archivar novela",()=>Toggle("archived"));
        link=Surface.Button("Cambiar ubicación…",()=>Run(Relink));
        remove=Surface.Button("Retirar de la biblioteca…",()=>Run(Remove));
        show=Surface.Button("Abrir carpeta del proyecto",()=>Run(ShowFolder));
        footer.Controls.AddRange(new Control[]{openSelected,edit,move,favorite,archive,link,show,remove});

        var details=new TableLayoutPanel{Dock=DockStyle.Bottom,ColumnCount=1,AutoSize=true,BackColor=Surface.Canvas,Padding=new Padding(10,7,8,5)};
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        count=DetailLabel(true);pathHint=DetailLabel(false);note=DetailLabel(false);
        AtlasUi.Add(details,count);AtlasUi.Add(details,pathHint);AtlasUi.Add(details,note);
        var listing=new PaintedPanel{Dock=DockStyle.Fill,BackColor=Surface.Canvas,Padding=new Padding(9,8,9,0)};
        listing.Controls.Add(grid);listing.Controls.Add(details);listing.Controls.Add(top);
        var introduction=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=1,BackColor=Surface.Canvas,AutoScroll=true};
        var prompts=new FlowLayoutPanel{AutoSize=true,Anchor=AnchorStyles.None,WrapContents=false,FlowDirection=FlowDirection.TopDown,Padding=new Padding(15)};
        var introTitle=AtlasUi.Title(Locale.T("Biblioteca"),24);
        var introBody=new Label{AutoSize=true,ForeColor=Surface.Muted,UseMnemonic=false,
            Text=Locale.T("Varios manuscritos, un universo compartido."),Margin=new Padding(1,1,1,14)};
        prompts.Controls.Add(introTitle);prompts.Controls.Add(introBody);
        prompts.Controls.Add(Surface.Button("Nueva novela",()=>Run(()=>create(SelectedShelf.Saga)),true));
        if(createSeries!=null)prompts.Controls.Add(Surface.Button("Crear saga",()=>Run(createSeries),true));
        prompts.Controls.Add(Surface.Button("Abrir proyecto…",()=>Run(()=>open(null))));
        introduction.Controls.Add(prompts,0,0);
        listing.Controls.Add(introduction);introduction.BringToFront();
        introduction.SizeChanged+=(s,e)=>introBody.MaximumSize=introTitle.MaximumSize=new Size(Math.Max(180,introduction.ClientSize.Width-84),0);
        emptyCatalog=introduction;searchTools=top;aboutSelection=details;
        Button galleryButton=null;
        if(Input.Native){
            var toggle=Surface.Button("Galería",()=>{});
            toggle.Click+=(sender,args)=>Run(()=>{
                if(gallery==null){
                    gallery=BookGallery.Create(()=>rows,index=>{
                        if(index<0||index>=rows.Count||busy)return;
                        Run(()=>{grid.CurrentCell=grid.Rows[index].Cells[0];OpenSelection();});
                    },out refreshGallery);
                    gallery.Visible=false;listing.Controls.Add(gallery);listing.Controls.SetChildIndex(gallery,listing.Controls.GetChildIndex(grid));
                }
                covers=!covers;toggle.Text=Locale.T(covers?"Lista":"Galería");ShowSelection();
                if(covers)refreshGallery();
            });
            galleryButton=toggle;top.Controls.Add(toggle);
        }
        split.Panel2.Controls.Add(listing);
        Controls.Add(split);Controls.Add(footer);Controls.Add(banner);

        state.SelectedIndexChanged+=(s,e)=>RefreshRows();
        sort.SelectedIndexChanged+=(s,e)=>RefreshRows();
        shelves.SelectedIndexChanged+=(s,e)=>{if(!refreshing)RefreshRows();};
        var timer=new Timer{Interval=120};
        Disposed+=(s,e)=>timer.Dispose();
        // Keep the search interaction responsive for local libraries with many rows.
        timer.Tick+=(s,e)=>{timer.Stop();RefreshRows();};
        query.TextChanged+=(s,e)=>{timer.Stop();timer.Start();};
        Reload();
        if(galleryButton!=null&&!Program.VerificationMode){
            EventHandler onVisible=null;
            onVisible=(s,e)=>{if(!Visible||!IsHandleCreated||rows.Count==0)return;VisibleChanged-=onVisible;HandleCreated-=onVisible;BeginInvoke((Action)(()=>{if(!IsDisposed&&Visible&&!covers)galleryButton.PerformClick();}));};
            VisibleChanged+=onVisible;HandleCreated+=onVisible;
        }
    }

    internal void VerifyLayout(){
        var available=RectangleToScreen(ClientRectangle);
        if(rows.Count==0||grid.DisplayRectangle.Width<240||grid.DisplayRectangle.Height<75||
            !available.Contains(grid.RectangleToScreen(grid.ClientRectangle)))
            throw new InvalidDataException("La lista de novelas no cabe en la biblioteca.");
        foreach(var button in new[]{openSelected,edit,move,favorite,archive,link,show,remove,add,addFolder,newSaga,sagaEdit}){
            if(!available.Contains(button.RectangleToScreen(button.ClientRectangle)))
                throw new InvalidDataException("Un comando queda fuera de la biblioteca: "+button.Text);
        }
    }

    static FlowLayoutPanel Flow(DockStyle dock,Color colour,Padding padding){
        return new FlowLayoutPanel{Dock=dock,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,
            BackColor=colour,Padding=padding};
    }
    static Label DetailLabel(bool bold){
        return new Label{Dock=DockStyle.Top,Height=22,AutoEllipsis=true,UseMnemonic=false,ForeColor=bold?Surface.Ink:Surface.Muted,
            TextAlign=ContentAlignment.MiddleLeft,Margin=new Padding(0,0,0,3)};
    }
    static ComboBox Choice(IEnumerable<string> names,string label,int width){
        var box=AtlasUi.Choice(names,"");
        box.Dock=DockStyle.None;box.Width=width;box.Margin=new Padding(3,4,6,2);box.AccessibleName=Locale.T(label);
        return box;
    }
    void AddColumn(string label,int weight,int minimum){
        grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=Locale.T(label),MinimumWidth=minimum,
            AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill,FillWeight=weight,SortMode=DataGridViewColumnSortMode.NotSortable});
    }
    Shelf SelectedShelf{get{return shelves.SelectedItem as Shelf??new Shelf("all","","");}}
    D Selected{
        get{
            var row=grid.CurrentRow;
            return row!=null&&row.Index>=0&&row.Index<rows.Count?rows[row.Index]:null;
        }
    }
    static string V(D row,string key){return NovelLibrary.Value(row,key);}
    void Run(Action action){
        try{action();}catch(Exception error){MessageBox.Show(this,error.Message,Locale.T("Biblioteca"),MessageBoxButtons.OK,MessageBoxIcon.Warning);}
    }

    internal void Reload(){
        bool recovered;
        try{
            catalog=store.Load(out recovered);
            loadWarning=recovered?Locale.T("Se ha abierto el respaldo del catálogo. Los archivos de novela siguen en sus carpetas."):"";
        }catch(Exception error){
            catalog=null;loadWarning=error.Message;
        }
        ApplyCatalog(SelectedShelf.Saga,V(Selected,"id"));
    }
    void ApplyCatalog(string saga,string selected){
        var prior=SelectedShelf.Key;
        refreshing=true;
        try{
            sagaNames=catalog==null?new Dictionary<string,string>():catalog.Sagas.ToDictionary(row=>V(row,"id"),row=>V(row,"name"));
            volumeNumbers.Clear();
            if(catalog!=null)
                foreach(var group in catalog.Novels.Where(row=>V(row,"saga")!="").GroupBy(row=>V(row,"saga")))
                    foreach(var volume in group.Select((row,position)=>Tuple.Create(V(row,"id"),position+1)))volumeNumbers.Add(volume.Item1,volume.Item2);
            var options=new List<Shelf>{
                new Shelf("all","",Locale.T("Todos los proyectos")),
                new Shelf("recent","",Locale.T("Proyectos recientes")),
                new Shelf("favorite","",Locale.T("Favoritas")),
                new Shelf("series","",Locale.T("Sagas")),
                new Shelf("standalone","",Locale.T("Novelas independientes")),
                new Shelf("archived","",Locale.T("Archivadas"))
            };
            var totals=catalog==null?new Dictionary<string,int>():catalog.Novels.Where(row=>!NovelLibrary.Flag(row,"archived"))
                .GroupBy(row=>V(row,"saga")).ToDictionary(group=>group.Key,group=>group.Count());
            foreach(var pair in sagaNames.OrderBy(item=>item.Value,StringComparer.CurrentCultureIgnoreCase)){
                int total;totals.TryGetValue(pair.Key,out total);
                options.Add(new Shelf("saga",pair.Key,pair.Value+" · "+total.ToString(CultureInfo.CurrentCulture)));
            }
            shelves.BeginUpdate();
            try{
                shelves.Items.Clear();shelves.Items.AddRange(options.ToArray());
                int index=options.FindIndex(value=>saga!=""?value.Saga==saga:value.Key==prior&&prior!="saga");
                shelves.SelectedIndex=Math.Max(0,index);
            }finally{shelves.EndUpdate();}
        }finally{refreshing=false;}
        RefreshRows(selected);
    }
    void RefreshRows(string select=null){
        if(refreshing)return;
        var key=select??V(Selected,"id");
        var shelf=SelectedShelf;
        var result=catalog==null?Enumerable.Empty<D>():catalog.Search(query.Text,shelf.Key,shelf.Saga);
        if(state.SelectedIndex>0)result=result.Where(row=>(int)row["state"]==state.SelectedIndex-1);
        if(sort.SelectedIndex==2)result=result.OrderBy(NovelLibrary.Label,StringComparer.CurrentCultureIgnoreCase);
        else if(sort.SelectedIndex==1||shelf.Key=="recent")result=result.OrderByDescending(row=>V(row,"opened"),StringComparer.Ordinal)
            .ThenBy(NovelLibrary.Label,StringComparer.CurrentCultureIgnoreCase);
        refreshing=true;
        try{
            rows=result.ToList();
            grid.RowCount=0;grid.RowCount=rows.Count;
            if(rows.Count>0){
                int newIndex=0;
                for(int i=0;i<rows.Count;i++)if(V(rows[i],"id")==key){newIndex=i;break;}
                grid.CurrentCell=grid.Rows[newIndex].Cells[0];
            }
        }finally{refreshing=false;}
        ShowSelection();if(covers)refreshGallery();
    }
    void ReadCell(DataGridViewCellValueEventArgs e){
        if(e.RowIndex<0||e.RowIndex>=rows.Count)return;
        var row=rows[e.RowIndex];
        if(e.ColumnIndex==0){
            int n=NovelLibrary.Titles(row).Length;
            e.Value=(NovelLibrary.Flag(row,"favorite")?"★  ":"")+NovelLibrary.Label(row)+(n==0?"":"    ·    "+Locale.T("Saga")+"  × "+n);
        }
        else if(e.ColumnIndex==1){
            string saga;int volume;
            e.Value=sagaNames.TryGetValue(V(row,"saga"),out saga)&&volumeNumbers.TryGetValue(V(row,"id"),out volume)?
                Locale.F("{0} · Vol. {1}",saga,volume):"";
        }else if(e.ColumnIndex==2)e.Value=Locale.T(NovelLibrary.States[(int)row["state"]]);
        else if(e.ColumnIndex==3){
            DateTime stamp;
            e.Value=DateTime.TryParse(V(row,"opened"),CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out stamp)?
                stamp.ToLocalTime().ToString("g",CultureInfo.CurrentCulture):"";
        }
    }
    readonly Control emptyCatalog,searchTools,aboutSelection;
    void ShowFooterActions(bool showActions){
        foreach(var item in new[]{openSelected,edit,move,favorite,archive,link,show,remove})item.Visible=showActions;
    }
    void ShowSelection(){
        var row=Selected;
        bool canEdit=catalog!=null&&!busy,has=row!=null;
        newSaga.Enabled=canEdit;sagaEdit.Enabled=canEdit&&SelectedShelf.Saga!="";
        ShowFooterActions(has);
        bool first=catalog!=null&&!catalog.Novels.Any()&&!busy;
        if(emptyCatalog!=null){
            emptyCatalog.Visible=first;grid.Visible=aboutSelection.Visible=!first&&!covers;searchTools.Visible=!first;
            if(gallery!=null)gallery.Visible=covers&&!first;
            if(covers)ShowFooterActions(false);
        }
        openSelected.Enabled=edit.Enabled=favorite.Enabled=archive.Enabled=link.Enabled=remove.Enabled=show.Enabled=canEdit&&has;
        move.Enabled=canEdit&&has&&V(row,"saga")!="";
        add.Enabled=addFolder.Enabled=canEdit;
        archive.Text=Locale.T(NovelLibrary.Flag(row,"archived")?"Restaurar novela":"Archivar novela");
        favorite.Text=Locale.T(NovelLibrary.Flag(row,"favorite")?"Quitar de favoritas":"Marcar como favorita");
        string group=SelectedShelf.Saga;var saga=catalog==null||group==""?null:catalog.Saga(group);
        count.Text=(saga==null?"":V(saga,"name")+" · ")+Locale.F("{0} proyectos en esta vista",rows.Count);
        if(busy){note.Text=Locale.T("Comprobando los archivos seleccionados…");return;}
        string file=V(row,"path");
        pathHint.Text=file;
        hints.SetToolTip(pathHint,file);
        note.Text=loadWarning!=""?loadWarning:!has?(catalog!=null&&catalog.Novels.Any()?Locale.T("Sin coincidencias"):Locale.T("Abre o añade una novela para empezar tu biblioteca.")):
            String.Join(" · ",new[]{V(row,"author"),V(row,"tags"),V(row,"notes")}.Where(value=>value!=""));
        var volumes=NovelLibrary.Titles(row);
        if(loadWarning==""&&volumes.Length>0)note.Text=String.Join("   /   ",volumes)+(note.Text==""?"":"   ·   "+note.Text);
        if(note.Text==""&&saga!=null)note.Text=V(saga,"description");
        hints.SetToolTip(note,note.Text);
    }
    void Update(Action<NovelLibrary> editCatalog,string saga=null,string select=null){
        string oldShelf=SelectedShelf.Saga;var oldSelection=Selected;
        catalog=store.Update(editCatalog);loadWarning="";
        ApplyCatalog(saga??oldShelf,select??V(oldSelection,"id"));
    }
    void OpenSelection(){
        var entry=Selected;
        if(entry==null||busy)return;
        Run(()=>{
            var file=V(entry,"path");
            if(File.Exists(file)){open(file);return;}
            if(MessageBox.Show(this,Locale.T("No se encuentra el archivo de novela. ¿Quieres buscarlo en otra carpeta?"),
                Locale.T("Cambiar ubicación"),MessageBoxButtons.OKCancel,MessageBoxIcon.Warning)==DialogResult.OK)
                Relink();
        });
    }

    void Toggle(string flag){
        var entry=Selected;if(entry!=null)Run(()=>Update(value=>value.Toggle(V(entry,"id"),flag)));
    }
    void MoveVolume(){
        var row=Selected;if(row==null||V(row,"saga")=="")return;
        int previous=volumeNumbers[V(row,"id")],maximum=catalog.Volumes(V(row,"saga")).Count;
        var answer=Input.Ask(this,Locale.T("Mover volumen"),Locale.F("Posición en la colección (1–{0})",maximum),previous.ToString(CultureInfo.CurrentCulture));
        if(answer==null)return;
        int position;
        if(!Int32.TryParse(answer,out position)||position<1||position>maximum)
            throw new InvalidDataException(Locale.T("Posición no válida."));
        if(position!=previous)Update(value=>value.MoveVolume(V(row,"id"),position));
    }
    void EditNovel(){
        var row=Selected;if(row==null)return;
        using(var form=new AtlasWindow(Locale.T("Ficha de biblioteca"),Locale.T("Aplicar cambios"))){
            var page=form.Section("Ficha de biblioteca");
            var novelName=AtlasUi.Title(V(row,"title"),14);AtlasUi.Add(page,novelName);
            var label=AtlasUi.TextField(V(row,"label"),false);label.MaxLength=250;AtlasUi.Field(page,"Título en la biblioteca",label);
            var author=AtlasUi.TextField(V(row,"author"),false);author.MaxLength=250;AtlasUi.Field(page,"Autoría",author);
            var tags=AtlasUi.TextField(V(row,"tags"),false);tags.MaxLength=400;AtlasUi.Field(page,"Etiquetas",tags);
            var notes=AtlasUi.TextField(V(row,"notes"),true);notes.MaxLength=10000;notes.Height=105;AtlasUi.Field(page,"Notas de biblioteca",notes);
            var stage=AtlasUi.Choice(NovelLibrary.States,NovelLibrary.States[(int)row["state"]]);AtlasUi.Field(page,"Estado editorial",stage);
            var sagas=sagaNames.OrderBy(pair=>pair.Value,StringComparer.CurrentCultureIgnoreCase).ToList();
            var series=AtlasUi.Choice(new[]{Locale.T("Sin colección")}.Concat(sagas.Select(pair=>pair.Value)),"",false);
            series.SelectedIndex=sagas.FindIndex(pair=>pair.Key==V(row,"saga"))+1;
            AtlasUi.Field(page,"Colección",series);
            form.Commit=()=>true;form.SelectPage(0);
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            string target=series.SelectedIndex==0?"":sagas[series.SelectedIndex-1].Key;
            Update(value=>value.Edit(V(row,"id"),label.Text,author.Text,tags.Text,notes.Text,stage.SelectedIndex,target),
                SelectedShelf.Saga!=""?target:null,V(row,"id"));
        }
    }
    void EditSaga(string id){
        if(catalog==null)return;
        var saga=catalog.Saga(id);
        bool remove=false;
        using(var form=new AtlasWindow(Locale.T(saga==null?"Nueva colección…":"Editar colección…"),Locale.T("Guardar"))){
            var page=form.Section("Colección");
            var name=AtlasUi.TextField(V(saga,"name"),false);name.MaxLength=120;AtlasUi.Field(page,"Nombre",name);
            var description=AtlasUi.TextField(V(saga,"description"),true);description.MaxLength=5000;
            AtlasUi.Field(page,"Descripción",description);
            if(saga!=null)AtlasUi.Add(page,Surface.Button("Disolver colección…",()=>{
                if(MessageBox.Show(form,Locale.T("¿Disolver la colección y conservar los proyectos?"),
                    Locale.T("Disolver colección…"),MessageBoxButtons.OKCancel,MessageBoxIcon.Question)==DialogResult.OK){
                    remove=true;form.DialogResult=DialogResult.OK;
                }
            }));
            form.Commit=()=>{
                if(String.IsNullOrWhiteSpace(name.Text)){form.Feedback.Text=Locale.T("Escribe un nombre.");return false;}
                return true;
            };
            form.SelectPage(0);
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            if(remove){Update(value=>value.RemoveSaga(id),"");return;}
            D saved=null;
            catalog=store.Update(value=>saved=value.SaveSaga(id,name.Text,description.Text));
            loadWarning="";ApplyCatalog(V(saved,"id"),"");
        }
    }
    void Remove(){
        var row=Selected;if(row==null)return;
        if(MessageBox.Show(this,Locale.T("¿Retirar la ficha? El archivo .world permanecerá en su carpeta."),
            Locale.T("Retirar de la biblioteca"),MessageBoxButtons.OKCancel,MessageBoxIcon.Question)==DialogResult.OK)
            Update(value=>value.Remove(V(row,"id")));
    }
    void ShowFolder(){
        var row=Selected;if(row==null)return;
        string folder=Path.GetDirectoryName(V(row,"path"));
        if(!Directory.Exists(folder))throw new IOException(Locale.T("No se encuentra la carpeta del proyecto."));
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder){UseShellExecute=true});
    }
    void Relink(){
        var row=Selected;if(row==null)return;
        using(var dialog=new OpenFileDialog{Filter=Locale.T("Proyectos WORL-D (*.world)")+"|*.world",CheckFileExists=true}){
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            var project=ReadProject(dialog.FileName);
            Update(value=>value.Relink(V(row,"id"),project));
        }
    }
    static LibraryProject ReadProject(string file){
        file=NovelLibrary.ProjectPath(file);
        D project;string digest,reason;
        if(!ProjectStorage.TryLoad(file,out project,out digest,out reason,true))throw new InvalidDataException(reason);
        return new LibraryProject(file,Model.Name(project),Model.S(project,"id"),Model.S(project,"version")=="2"?Model.Rows(project,"volumes").Select(Model.Name):null);
    }
    async void AddFiles(bool folder){
        if(catalog==null||busy)return;
        try{
            string[] files;string saga=SelectedShelf.Saga;
            if(folder){
                using(var dialog=new FolderBrowserDialog{Description=Locale.T("Añadir carpeta"),ShowNewFolderButton=false}){
                    if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                    files=Directory.EnumerateFiles(dialog.SelectedPath,"*.world",SearchOption.TopDirectoryOnly).ToArray();
                }
            }else{
                using(var dialog=new OpenFileDialog{Filter=Locale.T("Proyectos WORL-D (*.world)")+"|*.world",Multiselect=true,CheckFileExists=true}){
                    if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                    files=dialog.FileNames;
                }
            }
            if(files.Length==0){MessageBox.Show(this,Locale.T("No se encontraron archivos .world en la carpeta."));return;}
            busy=true;ShowSelection();
            var accepted=new List<LibraryProject>();var failed=new List<string>();
            await Task.Run(()=>{
                foreach(string file in files){
                    try{accepted.Add(ReadProject(file));}
                    catch(Exception error){failed.Add(Path.GetFileName(file)+" · "+error.Message);}
                }
            });
            if(IsDisposed)return;
            int imported=0;
            if(accepted.Count>0)Update(value=>{
                foreach(var project in accepted){
                    try{
                        bool isNew=value.FindPath(project.Path)==null;
                        var row=value.Observe(project,false);
                        if(isNew&&saga!=""&&value.Saga(saga)!=null)value.Assign(V(row,"id"),saga);
                        if(isNew)imported++;
                    }catch(InvalidDataException error){failed.Add(Path.GetFileName(project.Path)+" · "+error.Message);}
                }
            });
            busy=false;ShowSelection();
            note.Text=Locale.F("{0} añadidas · {1} ya registradas · {2} con incidencias",imported,files.Length-imported-failed.Count,failed.Count);
            hints.SetToolTip(note,note.Text);
            if(failed.Count>0){
                using(var report=new Input(Locale.T("Incidencias al añadir proyectos"))){
                    report.AddInfo(Locale.T("Archivos"),note.Text);
                    report.Add("Detalle",String.Join(Environment.NewLine,failed),true);
                    report.ShowDialog(this);
                }
            }
        }catch(Exception error){
            if(!IsDisposed)MessageBox.Show(this,error.Message,Locale.T("Añadir proyectos"),MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }finally{
            if(busy){busy=false;if(!IsDisposed)ShowSelection();}
        }
    }
}

internal partial class Studio {
    NovelLibraryStorage novelLibrary;
    LibraryWorkspace libraryWorkspace;
    string newNovelSaga="";
    void BuildHome(){
        novelLibrary=NovelLibraryStorage.ForUser(ReadRecent);
        libraryWorkspace=new LibraryWorkspace(novelLibrary,NewLibraryNovel,Open,NewSeries);
        welcome.Controls.Add(libraryWorkspace);
    }
    void VerifyLibraryWorkspace(string folder){
        string catalogFile=Path.Combine(folder,"muestra-biblioteca-"+Model.Id()+".json");
        var store=new NovelLibraryStorage(catalogFile,()=>new string[0]);
        store.Update(catalog=>{
            string saga=S(catalog.SaveSaga("","La costa","Serie de verificación"),"id");
            for(int i=1;i<=5;i++){
                var title="Novela de prueba "+i;
                var entry=catalog.Observe(new LibraryProject(Path.Combine(folder,title+".world"),title,Model.Id()),false);
                if(i<=3)catalog.Assign(S(entry,"id"),saga);
            }
        });
        using(var view=new LibraryWorkspace(store,saga=>{},file=>{},()=>{})){
            welcome.Controls.Add(view);view.BringToFront();
            try{
                PerformLayout();Application.DoEvents();view.VerifyLayout();
                CaptureWorkspace(Path.Combine(folder,"Biblioteca.png"),view.RectangleToScreen(view.ClientRectangle));
            }finally{welcome.Controls.Remove(view);}
        }
    }
    void NewLibraryNovel(string saga){
        newNovelSaga=saga;
        try{NewBook();}finally{newNovelSaga="";}
    }
    void RecordLibraryProject(string file){
        if(novelLibrary==null||book==null||String.IsNullOrEmpty(file))return;
        if(Program.VerificationMode)return;
        try{
            var project=new LibraryProject(file,saga==null?Model.Name(book):saga.Title,saga==null?S(book,"id"):saga.Id,saga==null?null:saga.Books.Select(Model.Name));
            novelLibrary.Update(value=>{
                bool added=value.FindPath(project.Path)==null;
                var entry=value.Observe(project,true);
                if(added&&newNovelSaga!=""&&value.Saga(newNovelSaga)!=null)value.Assign(S(entry,"id"),newNovelSaga);
            });
        }
        catch(Exception error){
            status.Text+=" · "+Locale.T("La biblioteca no pudo registrar el proyecto.");
            System.Diagnostics.Trace.TraceWarning(error.Message);
        }
    }
    void ReturnToLibrary(){
        if(parentStudio!=null){RootStudio.ReturnToLibrary();return;}
        if(book!=null){
            if(!LeaveBook())return;
            DrainBeforeTransition();EndSeries();
            if(dirty)ProjectStorage.ClearRecovery(path);
            if(lease!=null){lease.Dispose();lease=null;}
            recovery.Stop();book=chapter=entity=node=null;path=hash=null;dirty=bodyDirty=fullscreen=false;
            indexedBook=null;indexedGraph=null;indexedSearchBook=null;projectSearch=null;searchPreparation=null;
            currentEvent=null;continuityBook=null;continuityIndex=null;undoRelation=null;lastFieldBatch=null;chapterSelections.Clear();
            LoadText();RefreshView();
        }
        libraryWorkspace.Reload();libraryWorkspace.Focus();
    }
}
}

namespace WorldDesktop {
using UI=System.Windows;
using W=System.Windows.Controls;
using Media=System.Windows.Media;
using Host=System.Windows.Forms.Integration.ElementHost;
internal static class BookGallery {
    internal static Media.Brush Brush(Color color){
        var b=new Media.SolidColorBrush(Media.Color.FromRgb(color.R,color.G,color.B));b.Freeze();return b;
    }
    internal static W.TextBlock Label(string value,int size,Color color){
        return new W.TextBlock{Text=value,FontSize=size,Foreground=Brush(color),TextWrapping=UI.TextWrapping.Wrap,
            Margin=new UI.Thickness(0,4,0,4),FontFamily=new Media.FontFamily("Segoe UI")};
    }
    internal static Control Create(Func<IList<D>> data,Action<int> open,out Action refresh){
        var panel=new W.WrapPanel{Margin=new UI.Thickness(6)};
        var scroll=new W.ScrollViewer{Content=panel,VerticalScrollBarVisibility=W.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=W.ScrollBarVisibility.Disabled,Background=Brush(Surface.Mist)};
        var root=new W.DockPanel{Background=Brush(Surface.Mist)};
        var nav=new W.StackPanel{Orientation=W.Orientation.Horizontal,HorizontalAlignment=UI.HorizontalAlignment.Center};
        W.DockPanel.SetDock(nav,W.Dock.Bottom);root.Children.Add(nav);root.Children.Add(scroll);
        var prev=new W.Button{Content="←",MinWidth=56,MinHeight=32,Margin=new UI.Thickness(6)};
        var next=new W.Button{Content="→",MinWidth=56,MinHeight=32,Margin=new UI.Thickness(6)};
        UI.Automation.AutomationProperties.SetName(prev,Locale.T("Página anterior"));
        UI.Automation.AutomationProperties.SetName(next,Locale.T("Página siguiente"));
        var count=Label("",14,Surface.Ink);count.VerticalAlignment=UI.VerticalAlignment.Center;
        nav.Children.Add(prev);nav.Children.Add(count);nav.Children.Add(next);
        int page=0;const int limit=24;
        Action paint=()=>{
            var rows=data();int pages=Math.Max(1,(rows.Count+limit-1)/limit);page=Math.Min(page,pages-1);
            prev.IsEnabled=page>0;next.IsEnabled=page+1<pages;count.Text=(page+1)+"  /  "+pages;
            panel.Children.Clear();scroll.ScrollToTop();
            for(int i=page*limit;i<Math.Min(rows.Count,(page+1)*limit);i++){
                int index=i;var item=rows[i];string title=NovelLibrary.Label(item);
                var card=new W.StackPanel{Width=164,Margin=new UI.Thickness(8)};
                var cover=new W.Grid{Height=178,ClipToBounds=true};
                var accent=LibraryWorkspace.CoverColor(title);
                cover.Background=Brush(accent);
                for(int ring=0;ring<4;ring++)cover.Children.Add(new UI.Shapes.Ellipse{
                    Stroke=Brush(Color.White),Opacity=.24,StrokeThickness=1,Width=90+ring*25,Height=90+ring*25,
                    VerticalAlignment=UI.VerticalAlignment.Bottom,HorizontalAlignment=UI.HorizontalAlignment.Right,
                    Margin=new UI.Thickness(0,0,-36,-27)});
                var titleText=Label(title,18,Color.White);titleText.FontFamily=new Media.FontFamily("Georgia");
                titleText.FontWeight=UI.FontWeights.Bold;titleText.Margin=new UI.Thickness(17,21,12,16);
                titleText.TextTrimming=UI.TextTrimming.CharacterEllipsis;cover.Children.Add(titleText);
                cover.Children.Add(new W.Border{Background=Brush(Surface.Canary),Height=4,Width=36,
                    HorizontalAlignment=UI.HorizontalAlignment.Left,VerticalAlignment=UI.VerticalAlignment.Bottom,Margin=new UI.Thickness(17,0,0,11)});
                card.Children.Add(cover);
                string status=Locale.T(NovelLibrary.States[(int)item["state"]]);
                var n=NovelLibrary.Titles(item).Length;
                card.Children.Add(Label((NovelLibrary.Flag(item,"favorite")?"★  ":"")+(n>0?Locale.T("Saga")+" × "+n+"   ·   ":"")+status,13,Surface.Navy));
                var button=new W.Button{Content=card,Margin=new UI.Thickness(7),Background=Brush(Surface.Canvas),
                    BorderBrush=Brush(Surface.Line),ToolTip=title,Cursor=UI.Input.Cursors.Hand};
                UI.Automation.AutomationProperties.SetName(button,title+" · "+status);
                button.Click+=(s,e)=>open(index);panel.Children.Add(button);
            }
            if(rows.Count==0)panel.Children.Add(Label(Locale.T("Sin coincidencias"),16,Surface.Muted));
        };
        prev.Click+=(s,e)=>{if(page>0)page--;paint();};next.Click+=(s,e)=>{page++;paint();};
        refresh=()=>{page=0;paint();};
        return new Host{Dock=DockStyle.Fill,Child=root,AccessibleName=Locale.T("Galería")};
    }
}
}

namespace WorldDesktop {
using UI=System.Windows;
using W=System.Windows.Controls;
using Media=System.Windows.Media;
using Host=System.Windows.Forms.Integration.ElementHost;
internal static class ChapterReader {
    internal static Control Create(out Action<string,string,string> display){
        if(Input.Native)
            return WindowsPreview(out display);
        var text=new TextBox{ReadOnly=true,Multiline=true,WordWrap=true,Dock=DockStyle.Fill,BackColor=Surface.Canvas,
            ForeColor=Surface.Ink,Font=new Font("Georgia",12),BorderStyle=BorderStyle.None,ScrollBars=ScrollBars.Vertical,
            AccessibleName=Locale.T("Vista previa")};
        display=(title,summary,body)=>{
            text.Text=String.Join("\r\n\r\n",new[]{title,summary,body}.Where(x=>x!="")).Replace("\r\n","\n").Replace("\n","\r\n");
            text.Select(0,0);text.ScrollToCaret();
        };
        return text;
    }
    static Control WindowsPreview(out Action<string,string,string> display){
        var stack=new W.StackPanel{Margin=new UI.Thickness(22)};
        var reader=new W.ScrollViewer{Content=stack,Background=BookGallery.Brush(Surface.Canvas),
            VerticalScrollBarVisibility=W.ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=W.ScrollBarVisibility.Disabled};
        UI.Automation.AutomationProperties.SetName(reader,Locale.T("Vista previa"));
        var title=BookGallery.Label("",24,Surface.Ink);title.FontWeight=UI.FontWeights.SemiBold;
        var summary=BookGallery.Label("",15,Surface.Navy);summary.LineHeight=23;
        var body=BookGallery.Label("",17,Surface.Ink);body.FontFamily=new Media.FontFamily("Georgia");body.LineHeight=28;
        body.Margin=new UI.Thickness(0,15,0,26);
        stack.Children.Add(title);stack.Children.Add(summary);stack.Children.Add(body);
        display=(heading,note,prose)=>{
            title.Text=heading;summary.Text=note;body.Text=prose;
            summary.Visibility=note.Length==0?UI.Visibility.Collapsed:UI.Visibility.Visible;reader.ScrollToTop();
        };
        return new Host{Dock=DockStyle.Fill,Child=reader,AccessibleName=Locale.T("Vista previa")};
    }
}
}
