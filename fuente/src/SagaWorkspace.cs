using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace WorldDesktop {
internal partial class Studio {
    // All editors use the same STA, file lease, recovery clock and save transaction.
    SagaDocument saga;
    Studio parentStudio;
    Studio RootStudio { get {return parentStudio??this;} }
    readonly List<Studio> companions=new List<Studio>();
    readonly ToolStrip volumeBar=new ToolStrip{Dock=DockStyle.Top,GripStyle=ToolStripGripStyle.Hidden,
        CanOverflow=true,Padding=new Padding(6,3,6,3),Renderer=new StudioRenderer(false)};
    bool pendingUniverse,closingSession;
    IEnumerable<Studio> Editors {get{return new[]{RootStudio}.Concat(RootStudio.companions).ToArray();}}
    IEnumerable<D> AllChapters(){return saga==null?Model.Rows(book,"chapters"):saga.Chapters;}
    string ChapterLabel(D row){
        return saga==null?Model.Name(row):Model.Name(saga.Owner(row))+"  /  "+Model.Name(row);
    }
    void InitSeries(){
        volumeBar.MinimumSize=new Size(0,Font.Height+24);volumeBar.BackColor=Surface.Mist;volumeBar.AccessibleName=Locale.T("Volúmenes");volumeBar.Visible=false;
        work.Controls.Add(volumeBar);
        Activated+=(s,e)=>{if(pendingUniverse)Safe(RefreshUniverse);};
        FormClosed+=(s,e)=>{
            recovery.Stop();recovery.Dispose();inspectorIdle.Stop();
            if(parentStudio!=null)parentStudio.companions.Remove(this);
        };
    }
    void RefreshUniverse(){
        pendingUniverse=false;
        if(book==null||saga==null)return;
        if(entity!=null&&!A(book,"entries").Contains(entity))entity=null;
        if(currentEvent!=null&&!A(book,"events").Contains(currentEvent))currentEvent=null;
        if(node!=null)node=ProjectGraph().Node(S(node,"id"));
        if(view!="Manuscrito")RefreshView();
        else if(inspector.Visible){
            if(pinnedReference!=null&&!A(book,"entries").Contains(pinnedReference))pinnedReference=null;
            RefreshInspector();
        }
    }
    void ShareChanges(bool bodyOnly){
        if(saga==null)return;
        // The text buffer is local to this volume. Only structural edits can
        // replace collections shared by the other volumes.
        if(!bodyOnly)saga.Publish(book);
        foreach(var other in Editors){
            if(other==this)continue;
            bool firstEdit=!other.dirty;
            other.editRevision++;other.dirty=true;other.pendingUniverse=true;
            other.undoRelation=null;other.lastFieldBatch=null;other.continuityIndex=null;other.continuityBook=null;
            if(firstEdit||!bodyOnly)other.UpdateStatus();
        }
        var root=RootStudio;
        if(root.path!=null&&!root.recovery.Enabled)root.recovery.Start();
    }
    D Snapshot(){
        Sync();
        if(saga==null)return book;
        foreach(var window in companions)window.Sync();
        return saga.Pack();
    }
    void EndSeries(){
        closingSession=true;
        try{
            foreach(var child in companions.ToArray())child.Close();
            companions.Clear();saga=null;pendingUniverse=false;volumeBar.Visible=false;
        }finally{closingSession=false;}
    }
    void NewSeries(){
        if(parentStudio!=null){RootStudio.NewSeries();return;}
        string name=Input.Ask(this,Locale.T("Nueva saga"),Locale.T("Nombre de la saga"),"");
        if(!String.IsNullOrWhiteSpace(name))CreateDocument(name.Trim());
    }
    void MakeSeries(){
        if(saga!=null){AddVolume();return;}
        string name=Input.Ask(this,Locale.T("Crear saga"),Locale.T("Nombre de la saga"),"");
        if(String.IsNullOrWhiteSpace(name))return;
        Sync();saga=SagaDocument.Start(name,book);Changed();UpdateBars();
    }
    void AddVolume(){
        if(saga==null){MakeSeries();return;}
        var title=Input.Ask(this,Locale.T("Nuevo volumen"),Locale.T("Título de la novela"),"");
        if(String.IsNullOrWhiteSpace(title))return;
        var volume=saga.Add(title);
        Changed();UpdateBars();GoVolume(volume,false);
    }
    void EditVolume(){
        if(saga==null){MakeSeries();return;}
        using(var form=new Input(Locale.T("Gestionar saga"))){
            form.Add("Nombre de la saga",saga.Title);
            form.Add("Título de la novela",Model.Name(book));
            form.Add("Posición",(saga.Books.IndexOf(book)+1).ToString());
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            string name=form.Get("Nombre de la saga").Trim(),title=form.Get("Título de la novela").Trim();
            if(name=="")throw new InvalidDataException(Locale.T("Escribe el nombre de la saga."));
            saga.NameAvailable(title,book);
            int position;
            if(!Int32.TryParse(form.Get("Posición"),out position)||position<1||position>saga.Books.Count)
                throw new InvalidDataException(Locale.F("Posición en la saga (1–{0})",saga.Books.Count));
            saga.Move(book,position-1);saga.Title=name;book["name"]=title;
            Changed();UpdateBars();UpdateChrome();
        }
    }
    void UpdateBars(){
        foreach(var window in Editors){window.BuildVolumeBar();window.UpdateStatus();}
    }
    void BuildVolumeBar(){
        volumeBar.SuspendLayout();
        try{
            while(volumeBar.Items.Count>0)volumeBar.Items[0].Dispose();
            volumeBar.Visible=saga!=null&&!fullscreen;
            if(saga==null)return;
            var options=new ToolStripDropDownButton(ShortTitle(saga.Title,26)){
                ToolTipText=saga.Title,Padding=new Padding(8,5,8,5),Overflow=ToolStripItemOverflow.Never};
            options.DropDown.Renderer=new StudioRenderer(false);
            options.DropDownItems.Add(Locale.T("Buscar en la saga"),null,(s,e)=>Safe(SearchSaga));
            options.DropDownItems.Add(Locale.T("Gestionar saga…"),null,(s,e)=>Safe(EditVolume));
            options.DropDownItems.Add(Locale.T("Nuevo volumen"),null,(s,e)=>Safe(AddVolume));
            options.DropDownItems.Add(Locale.T("Organizar ventanas"),null,(s,e)=>Safe(TileWindows));
            options.DropDownItems.Add(Locale.T("Guardar versión del proyecto…"),null,(s,e)=>Safe(SaveProjectVersion));
            options.DropDownItems.Add(Locale.T("Recuperar versión del proyecto…"),null,(s,e)=>Safe(RecoverProjectVersion));
            options.DropDownItems.Add(new ToolStripSeparator());
            volumeBar.Items.Add(options);
            var find=new ToolStripButton(Locale.T("Buscar en la saga"),Surface.Glyph("Buscar",Surface.Navy)){
                Alignment=ToolStripItemAlignment.Right,DisplayStyle=ToolStripItemDisplayStyle.Image,
                ToolTipText=Locale.T("Buscar en la saga")+"   Ctrl+Alt+F",Padding=new Padding(8,4,8,4)};
            find.Click+=(s,e)=>Safe(SearchSaga);volumeBar.Items.Add(find);
            var plus=new ToolStripButton("＋"){ToolTipText=Locale.T("Nuevo volumen"),AccessibleName=Locale.T("Nuevo volumen"),
                Padding=new Padding(7,4,7,4),Alignment=ToolStripItemAlignment.Right,Overflow=ToolStripItemOverflow.Never};
            plus.Click+=(s,e)=>Safe(AddVolume);volumeBar.Items.Add(plus);
            var pop=new ToolStripDropDownButton(Locale.T("Otra ventana"),Surface.Glyph("Panel",Surface.Navy)){
                Padding=new Padding(7,4,7,4),Alignment=ToolStripItemAlignment.Right,Enabled=saga.Books.Count>1,Overflow=ToolStripItemOverflow.Never};
            pop.DropDown.Renderer=new StudioRenderer(false);
            volumeBar.Items.Add(pop);
            int i=0;
            foreach(var volume in saga.Books){
                string title=(++i).ToString("00")+"   "+Model.Name(volume);
                var tab=new ToolStripButton(ShortTitle(title,26)){ToolTipText=title,Checked=volume==book,Padding=new Padding(9,5,9,5),Margin=new Padding(2)};
                tab.Click+=(s,e)=>Safe(()=>GoVolume(volume,false));
                volumeBar.Items.Add(tab);
                options.DropDownItems.Add(title.Replace("&","&&"),null,(s,e)=>Safe(()=>GoVolume(volume,false)));
                if(volume!=book)pop.DropDownItems.Add(title.Replace("&","&&"),null,(s,e)=>Safe(()=>GoVolume(volume,true)));
            }
        }finally{volumeBar.ResumeLayout(true);}
    }
    static string ShortTitle(string name,int max){
        var info=new System.Globalization.StringInfo(name);
        return (info.LengthInTextElements>max?info.SubstringByTextElements(0,max-1)+"…":name).Replace("&","&&");
    }
    Studio GoVolume(D volume,bool separate){
        if(volume==null||saga==null||!saga.Books.Contains(volume))throw new InvalidDataException(Locale.T("La estructura de la saga no es válida."));
        var target=Editors.FirstOrDefault(w=>w.book==volume);
        if(target!=null){
            if(target.WindowState==FormWindowState.Minimized)target.WindowState=FormWindowState.Normal;
            target.Activate();return target;
        }
        if(!separate){
            Sync();if(parentStudio==null)saga.Current=volume;
            DisplayVolume(volume);return this;
        }
        var host=RootStudio;
        var added=new Studio(null){parentStudio=host,saga=saga,path=host.path,dirty=host.dirty,StartPosition=FormStartPosition.Manual};
        try{
            var area=Screen.FromControl(this).WorkingArea;
            added.Bounds=new Rectangle(Math.Max(area.Left,Math.Min(Left+36,area.Right-added.Width)),
                Math.Max(area.Top,Math.Min(Top+36,area.Bottom-added.Height)),Math.Min(area.Width,added.Width),Math.Min(area.Height,added.Height));
            host.companions.Add(added);added.DisplayVolume(volume);added.Show();return added;
        }catch{host.companions.Remove(added);added.Dispose();throw;}
    }
    void DisplayVolume(D volume){
        book=volume;view="Manuscrito";fullscreen=false;pendingUniverse=false;bodyDirty=false;pinnedReference=null;
        currentEvent=node=null;globalGraph=false;undoRelation=null;lastFieldBatch=null;
        indexedBook=indexedSearchBook=continuityBook=null;projectSearch=null;searchPreparation=null;continuityIndex=null;
        chapter=Model.Rows(book,"chapters").FirstOrDefault(c=>S(c,"id")==S(book,"active"))??Model.Rows(book,"chapters").FirstOrDefault();
        entity=Model.Rows(book,"entries").FirstOrDefault(r=>!Model.IsArchived(r));
        ResetFilter();LoadText();BuildVolumeBar();RefreshView();
        if(chapter!=null)text.Focus();
    }
    void TileWindows(){
        var windows=Editors.ToArray();if(windows.Length<2)return;var area=Screen.FromControl(this).WorkingArea;
        int cols=Math.Min(windows.Length,Math.Max(1,area.Width/windows.Max(w=>w.MinimumSize.Width)));
        int rows=(windows.Length+cols-1)/cols;
        if(area.Height/rows<windows.Max(w=>w.MinimumSize.Height)){
            MessageBox.Show(this,Locale.T("No hay espacio suficiente para todas las ventanas."),"WORL-D");return;
        }
        for(int i=0;i<windows.Length;i++){
            windows[i].WindowState=FormWindowState.Normal;
            windows[i].Bounds=new Rectangle(area.X+i%cols*(area.Width/cols),area.Y+i/cols*(area.Height/rows),area.Width/cols,area.Height/rows);
        }
    }
    // Also callable on a clean Windows desktop, without opening the user's projects.
    internal static void VerifySeries(){
        string folder=Path.Combine(Path.GetTempPath(),"wd-series-"+Model.Id());
        Directory.CreateDirectory(folder);
        try{
            string file=Path.Combine(folder,"Libros.world");
            var first=Model.New("Primer volumen");var project=SagaDocument.Start("Ensayo",first);
            var second=project.Add("Segundo volumen");
            var a=Model.Chapter("Enero","I");var b=Model.Chapter("Enero","II");
            A(first,"chapters").Add(a);A(second,"chapters").Add(b);
            var hero=Model.Entry("Elena","Personajes");A(first,"entries").Add(hero);
            A(hero,"chapters").Add(S(a,"id"));A(hero,"chapters").Add(S(b,"id"));
            Model.Save(project.Pack(),file,false);
            using(var host=new Studio(null)){
                try{
                    host.Show();host.Open(file);Application.DoEvents();
                    var other=host.GoVolume(host.saga.Books[1],true);Application.DoEvents();
                    if(other==host||host.GoVolume(other.book,true)!=other||host.companions.Count!=1)
                        throw new InvalidDataException("Duplicate editor for a volume.");
                    host.text.Text="Aurora sur";other.text.Text="Aurora norte";
                    var person=Model.Rows(other.book,"entries").Single();
                    person["name"]="Eleanor";other.Changed();
                    var graph=host.ProjectGraph();
                    if(graph.Broken.Any()||BoardAppearances(graph,S(person,"id")).Count!=3||host.entity!=person)
                        throw new InvalidDataException("Lost cross-volume links.");
                    var snapshot=host.Snapshot();
                    Model.Validate(snapshot);
                    var index=new ProjectSearchIndex();
                    index.Synchronize(host.editRevision,host.SearchSources(true));
                    if(index.Find("Aurora","Manuscrito",true,0,10,System.Threading.CancellationToken.None).Total!=2)
                        throw new InvalidDataException("Incomplete series index.");
                    if(!other.Save(false)||other.dirty||host.dirty)throw new IOException("Save from child failed.");
                    other.text.Text="Cambios al cerrar";other.Close();Application.DoEvents();
                    if(host.companions.Count!=0||!host.dirty)throw new InvalidDataException("Lost pending changes on close.");
                    host.GoVolume(host.saga.Books[1],false);
                    if(host.text.Text.Trim()!="Cambios al cerrar"||!host.Save(false))
                        throw new InvalidDataException("Unable to resume a closed volume.");
                    host.Open(file);
                    var books=host.saga.Books;
                    if(books.Count!=2||host.book!=books[1]||Model.Name(host.entity)!="Eleanor"||
                        Model.Plain(S(Model.Rows(books[0],"chapters").Single(),"html")).Trim()!="Aurora sur"||
                        Model.Plain(S(Model.Rows(books[1],"chapters").Single(),"html")).Trim()!="Cambios al cerrar")
                        throw new InvalidDataException("Reopened manuscripts are inconsistent.");
                    var restored=SagaDocument.Read(Model.Load(file+".bak"));
                    if(Model.Plain(S(Model.Rows(restored.Books[1],"chapters").Single(),"html")).Trim()!="Aurora norte")
                        throw new InvalidDataException("Missing backup of the other volume.");
                }finally{
                    host.DrainBeforeTransition();host.EndSeries();host.dirty=false;host.Close();
                }
            }
            CheckStoryBoard();
        }finally{Directory.Delete(folder,true);}
    }
}
}

namespace WorldDesktop {
internal partial class Studio {
    void SaveProjectVersion(){
        if(parentStudio!=null){RootStudio.SaveProjectVersion();return;}
        if(path==null&&!Save(true))return;
        var title=Input.Ask(this,"Guardar versión del proyecto…",Locale.T("Nombre de la copia"),"");
        if(String.IsNullOrWhiteSpace(title))return;
        var data=Snapshot();var bytes=ProjectStorage.PrepareCommit(data);
        var keys=ProjectMedia.Keys(Model.Rows(data,"chapters"));var location=path;
        string created=SavingOnWorker(()=>ProjectVault.Write(location,title,bytes,keys));
        MessageBox.Show(this,ProjectVault.Caption(created)+"\n\n"+ProjectVault.Folder(location),Locale.T("Versión guardada"),MessageBoxButtons.OK,MessageBoxIcon.Information);
    }
    void RecoverProjectVersion(){
        if(parentStudio!=null){RootStudio.RecoverProjectVersion();return;}
        string source=null;
        if(path!=null){
            var choices=ProjectVault.List(path).Select(f=>new Item(Model.Obj("path",f),ProjectVault.Caption(f))).ToList();
            if(choices.Count>0){
                choices.Add(new Item(null,Locale.T("Abrir otra versión…")));
                var pick=Input.Pick(this,"Recuperar versión del proyecto…",choices);
                if(pick==null)return;
                source=pick.Data==null?null:S(pick.Data,"path");
            }
        }
        if(source==null){
            using(var f=new OpenFileDialog{Filter="WORL-D (*.wdv)|*.wdv",CheckFileExists=true}){
                if(f.ShowDialog(this)!=DialogResult.OK)return;
                source=f.FileName;
            }
        }
        var previous=ProjectVault.Read(source);
        int volumes=S(previous,"version")=="2"?A(previous,"volumes").Count:1;
        string summary=Model.Name(previous)+"\n"+ProjectVault.Caption(source)+"\n\n"+
            volumes+" "+Locale.T("Volúmenes")+"   ·   "+A(previous,"chapters").Count+" "+Locale.T("documentos")+"   ·   "+
            A(previous,"entries").Count+" "+Locale.T("fichas")+"\n\n"+Locale.T("Se creará una copia independiente. El original se conservará.");
        if(MessageBox.Show(this,summary,Locale.T("Recuperar versión del proyecto…"),MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
        var target=ChoosePath(true,World,"world");if(target==null)return;
        ProtectProjectFiles(target);
        if(Same(target)||File.Exists(target))throw new IOException(Locale.T("Elige un nombre de archivo nuevo."));
        SavingOnWorker(()=>ProjectVault.Recover(source,target));
        if(MessageBox.Show(this,Locale.T("¿Abrir la copia recuperada?")+"\n"+target,"WORL-D",MessageBoxButtons.YesNo)==DialogResult.Yes)Open(target);
    }
}
}
