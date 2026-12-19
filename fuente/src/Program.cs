using System;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Linq;
using System.Windows.Forms;
using System.Reflection;
using System.IO.Compression;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using D = System.Collections.Generic.Dictionary<string,object>;
using L = System.Collections.Generic.List<object>;

[assembly: AssemblyTitle("WORL-D")]
[assembly: AssemblyProduct("WORL-D")]
[assembly: AssemblyVersion("1.3.9.0")]
[assembly: AssemblyFileVersion("1.3.9.0")]
[assembly: AssemblyInformationalVersion("1.3.9-preview.10")]

namespace WorldDesktop {
internal static class Program {
 internal static bool VerificationMode{get;private set;}
 const string UnKey=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\WORL-D-Nativo";
 const string Types=@"Software\Classes\";
 static string Folder{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","WORL-D");}}
 internal static string InstallPath{get{return Exe;}}
 static string Exe{get{return Path.Combine(Folder,"WORL-D.exe");}}
 static string Shortcut{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"WORL-D.lnk");}}
 [DllImport("shell32.dll")] static extern void SHChangeNotify(int e,uint flags,IntPtr a,IntPtr b);
 static void Start(string file,string arg){Process.Start(new ProcessStartInfo(file,arg){UseShellExecute=false});}
 static void Link(string location){
    var type=Type.GetTypeFromProgID("WScript.Shell",true);
    object shell=Activator.CreateInstance(type),link=null;
    try{
        link=type.InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,shell,new object[]{location});
        var linkType=link.GetType();
        linkType.InvokeMember("TargetPath",BindingFlags.SetProperty,null,link,new object[]{Exe});
        linkType.InvokeMember("WorkingDirectory",BindingFlags.SetProperty,null,link,new object[]{Folder});
        linkType.InvokeMember("IconLocation",BindingFlags.SetProperty,null,link,new object[]{Exe+",0"});
        linkType.InvokeMember("Save",BindingFlags.InvokeMethod,null,link,new object[0]);
    }finally{
        if(link!=null)Marshal.FinalReleaseComObject(link);
        Marshal.FinalReleaseComObject(shell);
    }
 }

 sealed class InstallationChanges {
    readonly System.Collections.Generic.Stack<Action> rollback=new System.Collections.Generic.Stack<Action>();

    internal void Register(string path,string name,string value){
        RememberMissingRegistryKeys(path);
        using(var key=Registry.CurrentUser.CreateSubKey(path)){
            bool existed=key.GetValueNames().Contains(name,StringComparer.OrdinalIgnoreCase);
            object original=key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
            RegistryValueKind kind=existed?key.GetValueKind(name):RegistryValueKind.None;
            rollback.Push(()=>{
                using(var current=Registry.CurrentUser.OpenSubKey(path,true)){
                    if(current==null)throw new IOException("Desapareció una clave durante la restauración de la instalación.");
                    if(existed)current.SetValue(name,original,kind);
                    else current.DeleteValue(name,false);
                }
            });
            key.SetValue(name,value,RegistryValueKind.String);
        }
    }

    void RememberMissingRegistryKeys(string path){
        var missing=new System.Collections.Generic.List<string>();
        string part=path;
        int separator;
        while((separator=part.LastIndexOf('\\'))>=0){
            using(var key=Registry.CurrentUser.OpenSubKey(part)){if(key!=null)break;}
            missing.Add(part);part=part.Substring(0,separator);
        }
        foreach(string created in missing.AsEnumerable().Reverse()){
            string keyPath=created;
            rollback.Push(()=>{
                bool empty;
                using(var key=Registry.CurrentUser.OpenSubKey(keyPath)){
                    empty=key!=null&&key.ValueCount==0&&key.SubKeyCount==0;
                }
                if(empty)Registry.CurrentUser.DeleteSubKey(keyPath,false);
            });
        }
    }

    internal void PublishShortcut(string shortcut,string staged,string original){
        Model.Atomic(shortcut,temp=>File.Copy(staged,temp),false);
        rollback.Push(()=>{
            if(File.Exists(original))Model.Atomic(shortcut,temp=>File.Copy(original,temp),false);
            else File.Delete(shortcut);
        });
    }

    internal void RestoreExecutableOnFailure(string path,string prior){
        rollback.Push(()=>{
            if(prior==null)File.Delete(path);
            else Model.Atomic(path,tmp=>File.Copy(prior,tmp),false);
        });
    }

    internal void Rollback(Exception failure){
        var errors=new System.Collections.Generic.List<Exception>{failure};
        while(rollback.Count>0){
            try{rollback.Pop()();}
            catch(Exception undoFailure){errors.Add(undoFailure);}
        }
        if(errors.Count>1)throw new AggregateException("La instalación falló y parte de la integración no pudo restaurarse.",errors);
    }
 }

 static void RegisterInstallation(InstallationChanges changes){
    changes.Register(UnKey,"DisplayName",Locale.T("WORL-D Escritorio"));
    changes.Register(UnKey,"DisplayVersion",Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
    changes.Register(UnKey,"InstallLocation",Folder);
    changes.Register(UnKey,"DisplayIcon",Exe);
    changes.Register(UnKey,"UninstallString","\""+Exe+"\" --uninstall");
    changes.Register(Types+"WORL-D.Novela","",Locale.T("Proyecto de WORL-D"));
    changes.Register(Types+@"WORL-D.Novela\DefaultIcon","",Exe+",0");
    changes.Register(Types+@"WORL-D.Novela\shell\open\command","","\""+Exe+"\" \"%1\"");
    changes.Register(Types+@".world\OpenWithProgids","WORL-D.Novela","");
    string current;
    using(var key=Registry.CurrentUser.OpenSubKey(Types+".world"))
        current=key==null?"":Convert.ToString(key.GetValue(""));
    if(String.IsNullOrEmpty(current))changes.Register(Types+".world","","WORL-D.Novela");
 }

 static void PublishInstallation(string source,string destination,string shortcut,Action<string> createShortcut,
        Action<InstallationChanges> register,Action verify=null){
    string id=Model.Id();
    string staging=Path.Combine(Path.GetDirectoryName(shortcut),".wd-"+id+".lnk");
    string previous=Path.Combine(Path.GetDirectoryName(shortcut),".wd-"+id+".bak");
    string rescue=Path.Combine(Path.GetDirectoryName(destination),".wd-"+id+".restore");
    var changes=new InstallationChanges();
    bool keepBackup=false;
    try{
        bool replacing=File.Exists(destination);
        if(replacing)File.Copy(destination,rescue);
        createShortcut(staging);
        if(File.Exists(shortcut))File.Copy(shortcut,previous);
        changes.PublishShortcut(shortcut,staging,previous);
        register(changes);
        Model.Atomic(destination,temporary=>{
            File.Copy(source,temporary);
            if(Model.Hash(source)!=Model.Hash(temporary))throw new IOException("La copia del ejecutable no coincide con el paquete.");
        },true,null,replacing);
        changes.RestoreExecutableOnFailure(destination,replacing?rescue:null);
        if(Model.Hash(source)!=Model.Hash(destination))throw new IOException(Locale.T("No se pudo verificar el archivo instalado."));
        if(verify!=null)verify();
    }catch(Exception failure){
        try{changes.Rollback(failure);}
        catch{keepBackup=true;throw;}
        throw;
    }finally{
        foreach(string file in keepBackup?new[]{staging}:new[]{staging,previous,rescue}){
            try{File.Delete(file);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
 }
 static void VerifyRuntime(){
    const string sample="Río — ñ";
    using(var editor=new RichTextBox{Text=sample}){
        string rtf=editor.Rtf;
        editor.Clear();editor.Rtf=rtf;
        Assert(ImagePositions.Text(editor)==sample,"disponibilidad de RichEdit y del texto Unicode");
    }
 }
 internal static readonly Version Release=Assembly.GetExecutingAssembly().GetName().Version;
 internal static string Revision {get{return Release.ToString(3);}}
 internal static string ActionFor(Version installed){
    if(installed==null)return "Instalar";
    int order=installed.CompareTo(Release);
    return order<0?"Actualizar":order==0?"Reinstalar":"Instalar versión anterior";
 }
 static Version Installed(){
    if(!File.Exists(Exe))return null;
    try{return AssemblyName.GetAssemblyName(Exe).Version;}
    catch(BadImageFormatException){return new Version(0,0,0,0);}
 }
 internal static void VerifyUpgradeActions(){
    Assert(ActionFor(null)=="Instalar"&&ActionFor(Release)=="Reinstalar"&&
        ActionFor(new Version(1,3,8,0))=="Actualizar"&&ActionFor(new Version(1,10,0,0))=="Instalar versión anterior",
        "comparación numérica de versiones");
 }
 static bool Busy(){
    if(!File.Exists(Exe))return false;
    foreach(var app in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Exe))){
        using(app){
            try{if(String.Equals(app.MainModule.FileName,Exe,StringComparison.OrdinalIgnoreCase))return true;}
            catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
        }
    }
    try{using(File.Open(Exe,FileMode.Open,FileAccess.ReadWrite,FileShare.None))return false;}
    catch(IOException){return true;}
 }
 static int Install(){
    var prior=Installed();
    var priorDigest=ProjectStorage.HashIfPresent(Exe);
    string chosen=Locale.Choose(null,true,prior);
    if(chosen==null)return 0;
    Locale.Use(chosen);
    if(prior!=null&&(prior>Release||prior.Major==0&&prior.Minor==0&&prior.Build==0)&&
        MessageBox.Show(Locale.T("Se sustituirá la instalación actual. ¿Continuar?"),"WORL-D",MessageBoxButtons.YesNo,
          MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return 0;
    VerifyRuntime();Directory.CreateDirectory(Folder);
    using(ProjectStorage.AcquireLease(Exe)){
        while(Busy())if(MessageBox.Show(Locale.T("Guarda el trabajo y cierra WORL-D para continuar."),"WORL-D",
            MessageBoxButtons.RetryCancel,MessageBoxIcon.Information)!=DialogResult.Retry)return 0;
        if(!Object.Equals(prior,Installed())||ProjectStorage.HashIfPresent(Exe)!=priorDigest)throw new IOException(Locale.T("La instalación ha cambiado. Vuelve a abrir el instalador."));
        PublishInstallation(Application.ExecutablePath,Exe,Shortcut,Link,changes=>{
            RegisterInstallation(changes);
            changes.Register(Locale.RegistryPath,Locale.RegistryValue,chosen);
        },()=>{
            if(!Release.Equals(Installed()))throw new IOException(Locale.T("No se pudo verificar el archivo instalado."));
        });
    }
    SHChangeNotify(0x08000000,0,IntPtr.Zero,IntPtr.Zero);
    if(Locale.InstalledPrompt(prior)){
        try{Start(Exe,"");}
        catch(System.ComponentModel.Win32Exception error){MessageBox.Show(error.Message,Locale.T("WORL-D instalado"),MessageBoxButtons.OK,MessageBoxIcon.Warning);}
    }
    return 0;
 }
 static int Uninstall(){if(MessageBox.Show(Locale.T("¿Desinstalar WORL-D de este equipo? Tus archivos de novela seguirán en sus carpetas."),"WORL-D",MessageBoxButtons.YesNo)!=DialogResult.Yes)return 0;var temp=Path.Combine(Path.GetTempPath(),"wd-maintenance-"+Guid.NewGuid().ToString("N")+".exe");File.Copy(Exe,temp);Start(temp,"--finish-uninstall "+Process.GetCurrentProcess().Id);return 0;}
 static int Finish(string pid){int n;if(!Int32.TryParse(pid,out n))return 1;try{using(var old=Process.GetProcessById(n))if(!old.WaitForExit(10000))throw new IOException("Cierra WORL-D para completar la desinstalación.");}catch(ArgumentException){}using(ProjectStorage.AcquireLease(Exe)){File.Delete(Exe);File.Delete(Exe+ProjectStorage.BackupSuffix);File.Delete(Shortcut);Registry.CurrentUser.DeleteSubKeyTree(UnKey,false);Registry.CurrentUser.DeleteSubKeyTree(Types+"WORL-D.Novela",false);using(var k=Registry.CurrentUser.OpenSubKey(Types+".world",true))if(k!=null&&Convert.ToString(k.GetValue(""))=="WORL-D.Novela")k.DeleteValue("",false);using(var k=Registry.CurrentUser.OpenSubKey(Types+@".world\OpenWithProgids",true))if(k!=null)k.DeleteValue("WORL-D.Novela",false);}if(Directory.Exists(Folder)&&!Directory.EnumerateFileSystemEntries(Folder).Any())Directory.Delete(Folder);SHChangeNotify(0x08000000,0,IntPtr.Zero,IntPtr.Zero);MessageBox.Show(Locale.T("WORL-D se ha desinstalado."),"WORL-D");return 0;}
 static void Assert(bool b,string what){if(!b)throw new InvalidDataException("Comprobación fallida: "+what);}
 internal static void VerifyFileTransaction(string folder){
    string source=Path.Combine(folder,"src.exe"),dest=Path.Combine(folder,"dst.exe"),link=Path.Combine(folder,"qa.lnk");
    File.WriteAllText(source,"B");
    foreach(bool existing in new[]{false,true}){
        if(existing){File.WriteAllText(dest,"A");File.WriteAllText(link,"L");}
        bool rejected=false;
        try{PublishInstallation(source,dest,link,p=>File.WriteAllText(p,"N"),changes=>{},()=>{
            Assert(File.ReadAllText(dest)=="B","QA staging");
            throw new InvalidDataException("forced verification failure");
        });}catch(InvalidDataException ex){rejected=ex.Message=="forced verification failure";}
        Assert(rejected&&File.Exists(dest)==existing&&File.Exists(link)==existing&&
            (!existing||(File.ReadAllText(dest)=="A"&&File.ReadAllText(link)=="L")),"QA rollback");
    }
    PublishInstallation(source,dest,link,p=>File.WriteAllText(p,"N"),changes=>{});
    Assert(File.ReadAllText(dest)=="B"&&File.ReadAllText(dest+".bak")=="A"&&File.ReadAllText(link)=="N","QA update");
 }
 static void CheckInstallationRollback(string folder){
    VerifyFileTransaction(folder);
    string scope=@"Software\WORL-D-QA-"+Model.Id(),child=scope+@"\Shell\Open";
    string incoming=Path.Combine(folder,"nuevo.exe"),current=Path.Combine(folder,"instalado.exe");
    string shortcut=Path.Combine(folder,"Prueba á.lnk");
    File.WriteAllText(incoming,"binario nuevo");
    Action<string> stage=path=>File.WriteAllText(path,"acceso nuevo");
    try{
        bool failed=false;
        try{
            PublishInstallation(incoming,current,shortcut,stage,changes=>{
                changes.Register(child,"","nuevo");
                throw new IOException("Fallo de registro inyectado.");
            });
        }catch(IOException){failed=true;}
        using(var absent=Registry.CurrentUser.OpenSubKey(scope)){
            Assert(failed&&absent==null&&!File.Exists(current)&&!File.Exists(shortcut),"primera instalación revierte sus cambios");
        }
        File.WriteAllText(current,"binario anterior");File.WriteAllText(shortcut,"acceso anterior");
        using(var existing=Registry.CurrentUser.CreateSubKey(scope))existing.SetValue("Versión",17,RegistryValueKind.DWord);
        Action<InstallationChanges> update=changes=>{changes.Register(scope,"Versión","18");changes.Register(child,"","nuevo");};
        using(var lockFile=new FileStream(current,FileMode.Open,FileAccess.Read,FileShare.Read)){
            failed=false;
            try{PublishInstallation(incoming,current,shortcut,stage,update);}
            catch(IOException){failed=true;}catch(UnauthorizedAccessException){failed=true;}
        }
        using(var existing=Registry.CurrentUser.OpenSubKey(scope))
        using(var absent=Registry.CurrentUser.OpenSubKey(child)){
            Assert(failed&&File.ReadAllText(current)=="binario anterior"&&File.ReadAllText(shortcut)=="acceso anterior"&&
                existing.GetValueKind("Versión")==RegistryValueKind.DWord&&Object.Equals(existing.GetValue("Versión"),17)&&
                absent==null,"actualización bloqueada conserva binario, acceso y valor de registro");
        }
        failed=false;
        try{PublishInstallation(incoming,current,shortcut,stage,update,()=>{throw new InvalidDataException("QA");});}
        catch(InvalidDataException){failed=true;}
        using(var key=Registry.CurrentUser.OpenSubKey(scope))
            Assert(failed&&File.ReadAllText(current)=="binario anterior"&&File.ReadAllText(shortcut)=="acceso anterior"&&
                Object.Equals(key.GetValue("Versión"),17),"verificación final restaura ejecutable, acceso y registro");
        PublishInstallation(incoming,current,shortcut,stage,update);
        Assert(Model.Hash(current)==Model.Hash(incoming)&&File.ReadAllText(shortcut)=="acceso nuevo"&&
            File.ReadAllText(current+ProjectStorage.BackupSuffix)=="binario anterior","actualización verificada con generación anterior");
    }finally{Registry.CurrentUser.DeleteSubKeyTree(scope,false);}
 }
 static void CheckManuscriptTables(string folder){
    var book=Model.New("Verificación de tablas");
    var chapter=Model.Chapter("Registros","");Model.A(book,"chapters").Add(chapter);
    const string before="Antes de la tabla",after="Después de la tabla";
    chapter["html"]=Model.Html(before+"\n"+after);
    int start=before.Length+1;
    ManuscriptReplacement.ApplyTable(book,chapter,start,0,52,3);
    using(var editor=new RichTextBox{MaxLength=Int32.MaxValue}){
        RichDocument.LoadChapter(editor,chapter);
        var rows=ManuscriptTables.Rows(ManuscriptTables.Text(editor));
        Assert(rows.Count==52&&rows.All(row=>row.Stops.Length==3),"filas y celdas vacías de una tabla larga");
        editor.Select(rows[0].CellStart(0),0);editor.SelectedText="Árbol 🜁 — α";
        rows=ManuscriptTables.Rows(ManuscriptTables.Text(editor));
        editor.Select(rows[51].CellStart(2),0);editor.SelectedText="Última celda";
        chapter["nativeRtf"]=editor.Rtf;chapter["html"]=Model.Html(ManuscriptTables.Text(editor));
    }
    string world=Path.Combine(folder,"tablas.world");Model.Save(book,world,false);
    book=Model.Load(world);chapter=Model.Rows(book,"chapters").Single();
    string docx=Path.Combine(folder,"tablas.docx");Model.Docx(book,docx);
    System.Xml.Linq.XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    using(var package=new ZipArchive(File.OpenRead(docx),ZipArchiveMode.Read,false))
    using(var stream=package.GetEntry("word/document.xml").Open()){
        var body=System.Xml.Linq.XDocument.Load(stream).Root.Element(w+"body");
        var table=body.Elements(w+"tbl").Single();
        var rows=table.Elements(w+"tr").ToArray();
        Assert(rows.Length==52&&rows.All(row=>row.Elements(w+"tc").Count()==3),"tabla DOCX rectangular");
        Assert(rows[0].Elements(w+"tc").First().Value=="Árbol 🜁 — α"&&rows[0].Elements(w+"tc").ElementAt(1).Value==""
            &&rows[51].Elements(w+"tc").Last().Value=="Última celda","Unicode, celda vacía y final del DOCX");
        Assert(String.Concat(table.ElementsBeforeSelf(w+"p").Select(p=>p.Value)).Contains(before)&&
            String.Concat(table.ElementsAfterSelf(w+"p").Select(p=>p.Value)).Contains(after),"orden entre prosa y tabla");
    }
    string warning;
    var imported=WordImport.Read(docx,out warning,book).Single();
    using(var editor=new RichTextBox{MaxLength=Int32.MaxValue}){
        RichDocument.LoadChapter(editor,imported);
        string raw=ManuscriptTables.Text(editor);
        var rows=ManuscriptTables.Rows(raw);
        Assert(rows.Count==52&&rows[0].Stops[1]==rows[0].CellStart(1)&&raw.Contains("Última celda"),"ida y vuelta de la tabla");
    }
 }
 static void CheckPdfOutput(string folder){
    string output=Path.Combine(folder,"manuscrito.pdf");
    File.WriteAllText(output,"PDF anterior");
    bool refused=false;
    try{Model.Atomic(output,staged=>{
        using(var stream=File.Create(staged))new BookPdf(stream,148,210,"Sin páginas").Finish();
    },false);}
    catch(InvalidOperationException){refused=true;}
    Assert(refused&&File.ReadAllText(output)=="PDF anterior","salida PDF incompleta protegida");
    Model.Atomic(output,staged=>{
        using(var stream=File.Create(staged)){
            var pdf=new BookPdf(stream,152.4,228.6,"Río · 日本語",3);
            pdf.AddPage(new BookPdf.Sheet(),"Capítulo 1");pdf.AddPage(new BookPdf.Sheet(),"Capítulo 2");pdf.Finish();
        }
    },false);
    string pdfText=Encoding.ASCII.GetString(File.ReadAllBytes(output));
    Assert(pdfText.StartsWith("%PDF-1.6",StringComparison.Ordinal)&&pdfText.Contains("/Type /Pages /Count 2")&&
        pdfText.Contains("/Outlines")&&pdfText.EndsWith("%%EOF\n",StringComparison.Ordinal),"salida PDF paginada y con índice");
    Assert(!Directory.EnumerateFiles(folder,".wd-*.tmp*").Any(),"limpieza de exportaciones PDF");
 }
 static void CheckRichExport(string folder){
    var book=Model.New("Tipografía");var chapter=Model.Chapter("Capítulo","");Model.A(book,"chapters").Add(chapter);
    using(var editor=new RichTextBox()){
        editor.Text="Río azul\nSegunda línea";
        editor.Select(0,3);NativeType.Toggle(editor,System.Drawing.FontStyle.Bold);
        editor.SelectionColor=System.Drawing.Color.Navy;
        NativeType.Paragraph(editor,0,0,0,3);
        editor.Select(4,4);NativeType.Toggle(editor,System.Drawing.FontStyle.Italic);
        chapter["nativeRtf"]=editor.Rtf;
    }
    string file=Path.Combine(folder,"formato.docx");Model.Docx(book,file);
    string warning;var reopened=WordImport.Read(file,out warning);
    Assert(reopened.Count==1 && Model.S(reopened[0],"title")=="Capítulo","título DOCX de ida y vuelta");
    Assert(Model.Plain(Model.S(reopened[0],"html"))=="Río azul\nSegunda línea","intercambio DOCX completo");
    var proposal=Model.Obj("before","sol","left","el ","right"," sale");
    Assert(Studio.LocateProposal("el sol sale",proposal)==3,"localizar propuesta");
    Assert(Studio.LocateProposal("el sol sale y el sol sale",proposal)==-1,"evitar pasajes ambiguos");
    using(var zip=new ZipArchive(File.OpenRead(file),ZipArchiveMode.Read,false))
    using(var input=zip.GetEntry("word/document.xml").Open()){
        var document=System.Xml.Linq.XDocument.Load(input);
        System.Xml.Linq.XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var paragraphs=document.Descendants(w+"p").Skip(1).ToList();
        Assert(paragraphs.Count==2,"párrafos del DOCX");
        Assert(String.Concat(paragraphs[0].Descendants(w+"t").Select(t=>t.Value))=="Río azul","texto mixto sin pérdidas");
        Assert(String.Concat(paragraphs[0].Elements(w+"r").Where(r=>r.Descendants(w+"b").Any()).SelectMany(r=>r.Elements(w+"t")).Select(t=>t.Value))=="Río","negrita por tramo");
        Assert(String.Concat(paragraphs[0].Elements(w+"r").Where(r=>r.Descendants(w+"i").Any()).SelectMany(r=>r.Elements(w+"t")).Select(t=>t.Value))=="azul","cursiva por tramo");
        Assert(paragraphs[0].Descendants(w+"spacing").Any(x=>(string)x.Attribute(w+"line")=="480"),"interlineado doble");
        Assert(paragraphs[0].Descendants(w+"color").Any(x=>(string)x.Attribute(w+"val")=="000080"),"color de letra");
    }
 }
 static void CheckExplicitPageBreaks(string folder){
    var book=Model.New("Folios");var chapter=Model.Chapter("Capítulo","I");
    Model.A(book,"chapters").Add(chapter);
    using(var editor=new RichTextBox{MaxLength=Int32.MaxValue})
    using(var reopened=new RichTextBox{MaxLength=Int32.MaxValue}){
        editor.Text="Página uno\nPágina dos\n";
        editor.Select(11,0);NativeType.SetPageBreak(editor,true);
        reopened.Rtf=editor.Rtf;
        Assert(NativeType.PageBreakStarts(reopened).SequenceEqual(new[]{11}),"salto de página en la ida y vuelta RTF");
        chapter["nativeRtf"]=reopened.Rtf;
        reopened.Select(11,0);NativeType.SetPageBreak(reopened,false);
        Assert(NativeType.PageBreakStarts(reopened).Count==0,"quitar salto de página");
        string file=Path.Combine(folder,"saltos.docx");Model.Docx(book,file);
        using(var archive=new ZipArchive(File.OpenRead(file),ZipArchiveMode.Read,false))
        using(var stream=archive.GetEntry("word/document.xml").Open()){
            System.Xml.Linq.XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var doc=System.Xml.Linq.XDocument.Load(stream);
            var paragraphs=doc.Descendants(w+"p").ToArray();
            Assert(paragraphs.Length==4&&paragraphs[2].Element(w+"pPr").Element(w+"pageBreakBefore")!=null,
                "salto exportado en el segundo párrafo");
        }
        string warning;var imported=WordImport.Read(file,out warning);
        reopened.Rtf=Model.S(imported.Single(),"nativeRtf");
        Assert(NativeType.PageBreakStarts(reopened).SequenceEqual(new[]{11}),"salto conservado en ida y vuelta DOCX");
    }
 }
 static void CheckFootnotes(string folder){
    var book=Model.New("Notas");
    var first=Model.Chapter("Primero","I");var second=Model.Chapter("Segundo","I");
    Model.A(book,"chapters").AddRange(new[]{first,second});
    first["html"]=Model.Html("El río. Después.");second["html"]=Model.Html("Límite.");
    var note=Footnotes.Create("Río\nReferencia de prueba",Model.Plain(Model.S(first,"html")),3,3);
    var other=Footnotes.Create("Nota del segundo",Model.Plain(Model.S(second,"html")),7,0);
    Model.A(first,Footnotes.Key).Add(note);Model.A(second,Footnotes.Key).Add(other);
    Assert(Footnotes.Locate("El río. Después.",note)==3&&Footnotes.Locate("El río. Editado.",note)<0,"anclaje de nota con contexto");
    var repeated=String.Concat(Enumerable.Repeat(new string('x',48)+"a"+new string('y',48),2));
    var ambiguous=Footnotes.Create("prueba",repeated,48,1);
    Assert(Footnotes.Locate(repeated,ambiguous)<0,"las notas no adivinan entre dos pasajes idénticos");
    string project=Path.Combine(folder,"notas.world");Model.Save(book,project,false);
    var closed=Model.Load(project);
    Assert(Model.S(Footnotes.Read(Model.Rows(closed,"chapters").First()).Single(),"id")==Model.S(note,"id"),"identidad de nota al reabrir");
    string docx=Path.Combine(folder,"notas.docx");Model.Docx(closed,docx);
    using(var archive=new ZipArchive(File.OpenRead(docx),ZipArchiveMode.Read,false)){
        System.Xml.Linq.XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        using(var reference=archive.GetEntry("word/document.xml").Open()){
            var doc=System.Xml.Linq.XDocument.Load(reference);
            var ids=doc.Descendants(w+"footnoteReference").Select(n=>(int)n.Attribute(w+"id")).ToArray();
            Assert(ids.SequenceEqual(new[]{1,2}),"marcas de nota numeradas en todo el manuscrito");
        }
        using(var body=archive.GetEntry("word/footnotes.xml").Open()){
            var doc=System.Xml.Linq.XDocument.Load(body);
            var ids=doc.Descendants(w+"footnote").Where(n=>n.Attribute(w+"type")==null).Select(n=>(int)n.Attribute(w+"id")).ToArray();
            Assert(ids.SequenceEqual(new[]{1,2}),"definiciones enlazadas a las marcas de nota");
        }
    }
    string warning;var reopened=WordImport.Read(docx,out warning);
    var restored=Footnotes.Read(reopened[0]).Single();
    Assert(Model.S(restored,"body")=="Río\nReferencia de prueba","cuerpo Unicode de la nota importada");
    string text=Model.Plain(Model.S(reopened[0],"html"));
    Assert(text=="El río. Después."&&Footnotes.Locate(text,restored)==6,"importar nota en la posición original sin marcas en el texto");
    string old=Model.Hash(docx);first["html"]=Model.Html("El río. Editado.");bool blocked=false;
    try{Model.Docx(book,docx);}catch(InvalidDataException){blocked=true;}
    Assert(blocked&&Model.Hash(docx)==old,"el anclaje ambiguo no sobrescribe la exportación existente");
 }
 internal static void CheckPageBoundary(){
    Assert(NativeType.PageEnd(25,2,25,25)==25&&NativeType.PageEnd(26,2,25,25)==25&&
        NativeType.PageEnd(24,2,25,25)==24&&NativeType.PageEnd(12,2,12,25)==12,"PRINT_BOUNDARY");
    foreach(int bad in new[]{-1,1,27}){
        try{NativeType.PageEnd(bad,2,25,25);}
        catch(InvalidDataException){continue;}
        Assert(false,"PRINT_RANGE");
    }
 }
 static void CheckManuscriptImages(string folder){
    CheckPageBoundary();
    var book=Model.New("Ilustraciones");
    var chapter=Model.Chapter("La costa","I");
    const string source="Texto antes.\n\nTexto después.";
    int position=source.IndexOf('\n')+1;
    chapter["html"]=Model.Html(source);Model.A(book,"chapters").Add(chapter);
    var note=Footnotes.Create("Referencia cercana a la ilustración",source,position+1,5);
    Model.A(chapter,Footnotes.Key).Add(note);
    ManuscriptImage image;
    using(var bitmap=new System.Drawing.Bitmap(80,40))
    using(var bytes=new MemoryStream()){
        using(var graphics=System.Drawing.Graphics.FromImage(bitmap))graphics.Clear(System.Drawing.Color.Red);
        bitmap.Save(bytes,System.Drawing.Imaging.ImageFormat.Png);bytes.Position=0;
        image=ManuscriptImage.FromRaster(bytes);
    }
    Assert(ManuscriptImage.ReadPicture(image.InlineRtf()).Width==80,"leer los datos PNG del fragmento RTF");
    var geometry=new BookPage(book);
    var sized=image.Fit(geometry,2880);
    ManuscriptReplacement.ApplyImage(book,chapter,position,0,sized);
    string body=source.Insert(position,ManuscriptImage.Marker.ToString());
    Assert(Model.Plain(Model.S(chapter,"html"))==body&&Footnotes.Locate(body,Footnotes.Read(chapter).Single())==position+2,
        "insertar en el lugar preciso y conservar el anclaje de la nota");
    string path=Path.Combine(folder,"imagen.world");Model.Save(book,path,false);
    var reopened=Model.Load(path);var reopenedChapter=Model.Rows(reopened,"chapters").Single();
    using(var copy=new RichTextBox())
    using(var screen=System.Drawing.Graphics.FromHwnd(IntPtr.Zero))
    using(var page=new System.Drawing.Bitmap((int)Math.Ceiling(6.4*screen.DpiX),(int)Math.Ceiling(7.6*screen.DpiY)))
    using(var surface=System.Drawing.Graphics.FromImage(page)){
        RichDocument.LoadChapter(copy,reopenedChapter);
        var imageAt=ImagePositions.At(copy,position);
        Assert(ImagePositions.Text(copy)==body&&ImagePositions.Read(copy).SequenceEqual(new[]{position})&&
            Math.Abs(imageAt.WidthTwips-sized.WidthTwips)<=25,"la imagen conserva la posición y medidas al reabrir");
        var bounds=new System.Drawing.Rectangle(20,20,600,700);
        surface.Clear(System.Drawing.Color.White);
        var print=new System.Drawing.Printing.PrintPageEventArgs(surface,bounds,
            new System.Drawing.Rectangle(0,0,640,760),null);
        int expected=body.Length;
        int measured=NativeType.FormatPage(copy,print,bounds,0,expected,false);
        int drawn=NativeType.FormatPage(copy,print,bounds,0,expected,true);
        Assert(measured==expected&&drawn==expected&&copy.TextLength==expected,
            "PRINT_COVERAGE "+measured+" / "+drawn+" / "+expected+" · el recorrido de impresión contiene el capítulo ilustrado completo");
        bool rendered=false;
        for(int y=0;y<page.Height&&!rendered;y+=4)
            for(int x=0;x<page.Width&&!rendered;x+=4){
                var pixel=page.GetPixel(x,y);
                rendered=pixel.R>200&&pixel.G<50&&pixel.B<50;
            }
        Assert(rendered,"PRINT_PIXELS · la impresión dibuja los píxeles de la ilustración");
    }
    string docx=Path.Combine(folder,"imagen.docx");Model.Docx(reopened,docx);
    using(var zip=new ZipArchive(File.OpenRead(docx),ZipArchiveMode.Read,false)){
        Assert(zip.Entries.Count(entry=>entry.FullName.StartsWith("word/media/",StringComparison.Ordinal))==1,
            "el DOCX lleva la imagen incrustada");
        using(var document=zip.GetEntry("word/document.xml").Open()){
            var xml=System.Xml.Linq.XDocument.Load(document);
            Assert(xml.Descendants().Count(node=>node.Name.LocalName=="inline")==1,"la ilustración queda en línea en el DOCX");
        }
    }
    string losses;
    var imported=WordImport.Read(docx,out losses).Single();
    using(var copy=new RichTextBox()){
        RichDocument.LoadChapter(copy,imported);
        Assert(ImagePositions.Read(copy).SequenceEqual(new[]{position})&&ImagePositions.Text(copy)==body,
            "exportar a DOCX e importar recupera la misma posición");
    }
    var layout=Model.Obj("id",Model.Id(),"wrap","wrapSquare","hfrom","column","halign","right",
        "vfrom","paragraph","y","91440","behind","0");
    using(var actual=new RichTextBox()){
        RichDocument.LoadChapter(actual,reopenedChapter);
        WordFloating.SetAnchor(layout,ImagePositions.At(actual,position),body,position);
    }
    Model.A(reopenedChapter,WordFloating.Key).Add(layout);
    string anchored=Path.Combine(folder,"imagen-flotante.docx");
    Model.Docx(reopened,anchored);
    var importedFloat=WordImport.Read(anchored,out losses).Single();
    var layoutAgain=Model.Rows(importedFloat,WordFloating.Key).Single();
    Assert(Model.S(layoutAgain,"wrap")=="wrapSquare"&&Model.S(layoutAgain,"halign")=="right"&&
        Model.S(layoutAgain,"y")=="91440"&&Footnotes.Locate(body,layoutAgain)==position&&
        Model.Plain(Model.S(importedFloat,"html"))==body,"intercambio de imagen flotante y posición de Word");
    ManuscriptReplacement.ApplyImage(reopened,reopenedChapter,position,1,image.Fit(geometry,1440));
    Assert(Model.Plain(Model.S(reopenedChapter,"html"))==body,"redimensionar conserva la posición y el texto");
    ManuscriptReplacement.Undo(reopened);
    Assert(Model.S(reopenedChapter,"nativeRtf")==Model.S(chapter,"nativeRtf"),"deshacer redimensionamiento restaura el RTF anterior");
 }
 static void CheckWordReview(string folder){
    var book=Model.New("Revisión DOCX");
    var chapter=Model.Chapter("Capítulo de revisión","I");
    const string source="Antes del río. Después, nada.";
    chapter["html"]=Model.Html(source);Model.A(book,"chapters").Add(chapter);
    string author="Edición de prueba";
    var replacement=Model.Obj("id",Model.Id(),"before","río","after","mar","author",author,"state","Pendiente");
    int start=source.IndexOf("río",StringComparison.Ordinal);
    Footnotes.Anchor(replacement,source,start,3);Model.A(chapter,"proposals").Add(replacement);
    var insertion=Model.Obj("id",Model.Id(),"before","","after"," ¡Adiós!","author",author,"state","Pendiente");
    Footnotes.Anchor(insertion,source,source.Length,0);Model.A(chapter,"proposals").Add(insertion);
    string path=Path.Combine(folder,"con-control-de-cambios.docx");
    Model.Docx(book,path);
    string warnings;
    var imported=WordImport.Read(path,out warnings).Single();
    Assert(Model.Plain(Model.S(imported,"html"))==source,"proyección sin aceptar cambios de Word");
    var proposals=Model.Rows(imported,"proposals").ToArray();
    Assert(proposals.Length==2&&Model.S(proposals[0],"before")=="río"&&Model.S(proposals[0],"after")=="mar"&&
        Model.S(proposals[1],"before")==""&&Model.S(proposals[1],"after")==" ¡Adiós!"&&Model.S(proposals[0],"author")==author,
        "ida y vuelta de reemplazo, adición, autor y Unicode en las revisiones OOXML");
    var reopened=Model.New("Tras importación");Model.A(reopened,"chapters").Add(imported);
    int point=Studio.LocateProposal(source,proposals[1]);
    Assert(point==source.Length,"anclaje de inserción al final");
    ManuscriptReplacement.Apply(reopened,new[]{new ManuscriptReplacement.Hit(imported,source,point,0)}," ¡Adiós!",proposals[1]);
    Assert(Model.Plain(Model.S(imported,"html"))==source+" ¡Adiós!"&&
        Model.S(Model.Rows(imported,"proposals").Last(),"state")=="Aceptada","aceptación de una inserción de Word");
    ManuscriptReplacement.Undo(reopened);
    Assert(Model.Plain(Model.S(imported,"html"))==source&&Model.S(Model.Rows(imported,"proposals").Last(),"state")=="Pendiente",
        "la reversión restaura el texto y la propuesta pendiente");
 }
 static void CheckManuscriptReview(string folder){
    var book=Model.New("Revisión de la novela");
    var start=Model.Chapter("La llegada","I");var end=Model.Chapter("La salida","II");var aside=Model.Chapter("Sin cambios","II");
    Model.A(book,"chapters").AddRange(new[]{start,end,aside});
    const string first="Puerto al alba.\nOtro puerto y un aeropuerto.";
    const string second="En el puerto empieza la travesía.";
    start["html"]=Model.Html(first);end["html"]=Model.Html(second);aside["html"]=Model.Html("PUERTO de otras escenas.");
    start["roles"]=new L{"Cuerpo","Carta"};
    using(var box=new RichTextBox())
    using(var bold=new System.Drawing.Font(box.Font,System.Drawing.FontStyle.Bold)){
        box.Text=first;box.Select(0,6);box.SelectionFont=bold;
        start["nativeRtf"]=box.Rtf;
    }
    var footnote=Footnotes.Create("Aclaración del mapa",first,0,6);
    Model.A(start,Footnotes.Key).Add(footnote);
    var comment=Footnotes.Create("Revisar el nombre",first,0,6);
    comment["text"]="Revisar el nombre";Model.A(start,"comments").Add(comment);
    string firstRtf=Model.S(start,"nativeRtf"),before=Model.Encode(book);
    var scope=new[]{start,end};
    var hits=ManuscriptReplacement.Preview(scope,"puerto","bahía",false,true);
    Assert(hits.Count==3&&Model.Encode(book)==before,"vista previa literal por palabra en el alcance elegido");
    Assert(ManuscriptReplacement.Find(start,"𐐀puerto puerto","puerto","bahía",false,true).Count()==1,"límite de palabra Unicode");
    end["html"]=Model.Html(second+" editado");
    string stale=Model.Encode(book);bool rejected=false;
    try{ManuscriptReplacement.Apply(book,hits,"bahía");}catch(InvalidDataException){rejected=true;}
    Assert(rejected&&Model.Encode(book)==stale,"el reemplazo obsoleto no modifica ningún capítulo");
    end["html"]=Model.Html(second);
    ManuscriptReplacement.Apply(book,hits.Where(hit=>hit.Chapter!=start||hit.Start==0),"bahía");
    Assert(Model.Plain(Model.S(start,"html"))=="bahía al alba.\nOtro puerto y un aeropuerto."&&
        Model.Plain(Model.S(end,"html"))=="En el bahía empieza la travesía."&&
        Model.Plain(Model.S(aside,"html"))=="PUERTO de otras escenas."&&Model.A(start,"roles").SequenceEqual(new[]{"Cuerpo","Carta"}),
        "se sustituyen solo las coincidencias marcadas y se conservan los párrafos");
    string current=Model.Plain(Model.S(start,"html"));
    var moved=Footnotes.Read(start).Single();
    Assert(Footnotes.Locate(current,moved)==0&&Model.S(moved,"quote")=="bahía"&&Model.S(moved,"id")==Model.S(footnote,"id")&&
        Model.S(Model.Rows(start,"comments").Single(),"quote")=="bahía","reubicar notas y comentarios sin perder sus identidades");
    using(var box=new RichTextBox()){
        RichDocument.LoadChapter(box,start);box.Select(0,5);
        Assert(box.SelectionFont!=null&&box.SelectionFont.Bold,"el reemplazo hereda el formato del pasaje");
    }
    string path=Path.Combine(folder,"revision-de-novela.world");
    Model.Save(book,path,false);
    var reopened=Model.Load(path);
    Model.Docx(reopened,Path.Combine(folder,"revision-de-novela.docx"));
    var chapters=Model.Rows(reopened,"chapters").ToArray();
    string editedHtml=Model.S(chapters[1],"html");chapters[1]["html"]=Model.Html("Cambio posterior");
    stale=Model.Encode(reopened);rejected=false;
    try{ManuscriptReplacement.Undo(reopened);}catch(InvalidDataException){rejected=true;}
    Assert(rejected&&Model.Encode(reopened)==stale,"deshacer respeta una edición posterior en otro capítulo");
    chapters[1]["html"]=editedHtml;
    var later=Model.A(chapters[1],"comments");
    later.Add(Model.Obj("text","Anotación posterior","id",Model.Id()));
    stale=Model.Encode(reopened);rejected=false;
    try{ManuscriptReplacement.Undo(reopened);}catch(InvalidDataException){rejected=true;}
    Assert(rejected&&Model.Encode(reopened)==stale,"deshacer protege comentarios posteriores en el segundo capítulo");
    later.RemoveAt(later.Count-1);
    ManuscriptReplacement.Undo(reopened);
    Assert(Model.S(chapters[0],"nativeRtf")==firstRtf&&Model.S(Footnotes.Read(chapters[0]).Single(),"quote")=="Puerto"&&
        Model.Plain(Model.S(chapters[1],"html"))==second&&ManuscriptReplacement.Last(reopened)==null,"deshacer tras reabrir restaura texto, formato y anclajes");
    var diff=new ChapterComparison("Inicio\nConservar\nEliminar\nFinal","Inicio\nAñadir\nConservar\nFinal").Differences.ToArray();
    Assert(diff.Length==2&&diff[0].OldCount==0&&diff[0].NewLine==1&&diff[1].NewCount==0&&diff[1].OldLine==2,
        "la comparación separa adiciones y eliminaciones y localiza sus párrafos");
    var large=Enumerable.Range(0,3500).Select(n=>"Párrafo "+n).ToArray();
    var revised=(string[])large.Clone();revised[1]="Inicio revisado";revised[3498]="Final revisado";
    Assert(new ChapterComparison(String.Join("\n",large),String.Join("\n",revised)).Differences.Count()==2,
        "comparar capítulos largos localiza cambios distantes con memoria acotada");
 }
 static void CheckNarrativeModel(string folder){
    var book=Model.New("Nombre original");var chapter=Model.Chapter("Capítulo","I");
    Model.A(book,"chapters").Add(chapter);
    var entry=Model.Entry("Juramento","Personajes");Model.A(entry,"chapters").Add(Model.S(chapter,"id"));
    Model.Fields(entry)["propio"]="legado";
    entry["archived"]=true;var copy=Model.CopyEntry(entry);
    Assert(Model.IsArchived(entry)&&!Model.IsArchived(copy)&&Model.S(entry,"id")!=Model.S(copy,"id"),"identidad y estado de ficha duplicada");
    Model.Fields(copy)["propio"]="otro";
    Assert(Model.S(Model.Fields(entry),"propio")=="legado"&&Model.A(copy,"chapters").Contains(Model.S(chapter,"id")),"duplicado independiente conserva vínculos salientes");
    decimal first,second,invalid;
    Assert(Model.TryFieldNumber("2,5",out first)&&Model.TryFieldNumber("2.5",out second)&&first==second,"mismo valor con coma y punto");
    Assert(!Model.TryFieldNumber("2.000,50",out invalid),"separador de miles ambiguo rechazado");
    Assert(BookPage.HeaderText(book)=="Nombre original"&&BookPage.ShowPageNumbers(book),"valores de folio predeterminados");
    book["pageHeader"]="Cabecera Ω";book["pageFooter"]="Borrador";book["pageNumbers"]=false;
    string export=Path.Combine(folder,"folios.docx");Model.Docx(book,export);
    using(var zip=new ZipArchive(File.OpenRead(export),ZipArchiveMode.Read,false)){
        using(var reader=new StreamReader(zip.GetEntry("word/header1.xml").Open()))
            Assert(reader.ReadToEnd().Contains("Cabecera Ω"),"encabezado personalizado en DOCX");
        using(var reader=new StreamReader(zip.GetEntry("word/footer1.xml").Open())){
            string xml=reader.ReadToEnd();
            Assert(xml.Contains("Borrador")&&!xml.Contains("fldSimple"),"pie personalizado con número oculto");
        }
    }
 }
 static void CheckFieldBatch(string folder){
    var book=Model.New("Edición de universo");
    const string category="Personajes",key="peso";
    var first=Model.Entry("Primera",category);var second=Model.Entry("Segunda",category);
    var empty=Model.Entry("Valor vacío",category);var excluded=Model.Entry("Fuera del filtro",category);
    var place=Model.Entry("Lugar del diálogo","Lugares");
    Model.A(book,"entries").AddRange(new[]{first,second,empty,excluded,place});
    var schema=Model.Schema(book,category);
    var number=Model.Obj("key",key,"kind","number","label","Peso");
    var choice=Model.Obj("key","afiliacion","kind","choice","label","Afiliación","choices",new L{"Civil","Militar"});
    var reference=Model.Obj("key","lugar","kind","ref","label","Lugar","target","Lugares");
    var anyReference=Model.Obj("key","referencia","kind","ref","label","Referencia","target","*");
    schema.AddRange(new[]{number,choice,reference,anyReference});
    Model.Fields(first)[key]=12;Model.Fields(empty)[key]="";Model.Fields(excluded)[key]="5,6";
    Model.Fields(first)["desconocido"]="Conservar";
    var selected=new[]{first,second,empty,first};
    string original=Model.Encode(book);
    var assign=new FieldBatch(book,category,number,selected,"1,25");
    Assert(assign.Count==3&&Model.Encode(book)==original,"vista previa del lote sin tocar el proyecto");
    foreach(var invalid in new[]{
        new {Field=number,Value="1.000,50"},
        new {Field=choice,Value="Opción retirada"},
        new {Field=reference,Value=Model.S(first,"id")},
        new {Field=anyReference,Value=Model.S(second,"id")}}){
        bool rejected=false;
        try{new FieldBatch(book,category,invalid.Field,selected,invalid.Value);}catch(InvalidDataException){rejected=true;}
        Assert(rejected&&Model.Encode(book)==original,"rechazar valor inválido sin modificar una sola ficha");
    }
    Model.Fields(second)[key]="Cambio antes de confirmar";
    bool stale=false;
    try{assign.Apply();}catch(InvalidDataException){stale=true;}
    Assert(stale&&Object.Equals(Model.Fields(first)[key],12),"la confirmación vencida no modifica ninguna ficha");
    Model.Fields(second).Remove(key);
    assign.Apply();
    Assert(selected.All(record=>Model.S(Model.Fields(record),key)=="1,25")&&Model.S(Model.Fields(excluded),key)=="5,6",
        "aplicar solo al alcance y conservar el número original escrito");
    Assert(new FieldBatch(book,category,number,selected,"1,25").Count==0,"omitir valores que ya coinciden");
    Model.Fields(second)[key]="2";
    bool conflict=false;
    try{assign.Undo();}catch(InvalidDataException){conflict=true;}
    Assert(conflict&&Model.S(Model.Fields(first),key)=="1,25"&&Model.S(Model.Fields(second),key)=="2",
        "deshacer en conflicto no ejecuta una parte del lote");
    Model.Fields(second)[key]="1,25";Model.Fields(first)["desconocido"]="Editado aparte";
    schema[schema.IndexOf(number)]=Model.Obj("key",key,"kind","number","label","Peso revisado");
    assign.Undo();
    Assert(Object.Equals(Model.Fields(first)[key],12)&&!Model.Fields(second).ContainsKey(key)&&
        Object.Equals(Model.Fields(empty)[key],"")&&Model.S(Model.Fields(first),"desconocido")=="Editado aparte",
        "deshacer tras renombrar un campo conserva tipo, ausencia, vacío y ediciones ajenas");
    number=(D)schema.First(field=>Model.S((D)field,"key")==key);
    var clear=new FieldBatch(book,category,number,selected,null);
    Assert(clear.Count==2,"el lote distingue valor vacío de clave ausente");
    clear.Apply();Assert(selected.All(record=>!Model.Fields(record).ContainsKey(key)),"quitar el valor del campo");
    clear.Undo();
    var linked=new FieldBatch(book,category,reference,selected,Model.S(place,"id"));
    var chosen=new FieldBatch(book,category,choice,selected,"Civil");
    linked.Apply();chosen.Apply();
    string path=Path.Combine(folder,"edicion-por-lotes.world");
    Model.Save(book,path,false);
    var loaded=Model.Load(path);
    Assert(Model.Related(loaded,Model.Rows(loaded,"entries").First(),Model.Rows(loaded,"entries").Last())&&
        Model.S(Model.Fields(Model.Rows(loaded,"entries").First()),"afiliacion")=="Civil",
        "guardar y reabrir el proyecto conserva opciones y referencias editadas");
    linked.Undo();
    Assert(!Model.Related(book,first,place)&&Model.S(Model.Fields(first),"afiliacion")=="Civil",
        "revertir referencia actualiza el grafo sin tocar otro lote");
 }
 static void CheckFieldRulesAndEntryMerge(string folder){
    var book=Model.New("Fichas");
    var first=Model.Entry("Primer nombre","Personajes");var second=Model.Entry("Nombre publicado","Personajes");
    var origin=Model.Entry("Testigo","Personajes");
    Model.A(book,"entries").AddRange(new[]{first,second,origin});
    var number=Model.Obj("key","reputacion","kind","number","label","Reputación",
        "rules",Model.Obj("required",true,"default","5,5","min","0","max","10"));
    var summary=Model.Obj("key","resumen-breve","kind","short","label","Resumen breve","rules",Model.Obj("maxLength","5"));
    Model.Schema(book,"Personajes").AddRange(new[]{number,summary});
    FieldRules.ValidateDefinition(number);FieldRules.ValidateDefinition(summary);
    var values=Model.Fields(first);
    Assert(FieldRules.Initial(number,values,true)=="5,5"&&FieldRules.Initial(number,values,false)==""&&
        FieldRules.CheckLimits(summary,"abcde",true)==null&&FieldRules.CheckLimits(summary,"abcdef",true)!=null,
        "poner valores iniciales en fichas nuevas y respetar los límites de texto");
    values["reputacion"]="7";Model.Fields(second)["reputacion"]="8";
    string original=Model.Encode(book);
    foreach(string invalid in new[]{"","-1","10,1"}){
        bool rejected=false;
        try{new FieldBatch(book,"Personajes",number,new[]{first,second},invalid);}
        catch(InvalidDataException){rejected=true;}
        Assert(rejected&&Model.Encode(book)==original,"rechazar marcado obligatorio o valor fuera de rango sin editar fichas");
    }
    first["desc"]="Nota de origen";second["desc"]="Nota de destino";values["resumen-breve"]="costa";
    Model.A(origin,"links").Add(Model.S(first,"id"));
    var merge=new EntryDeletion(book,first,second,true,false);
    Assert(merge.Dependencies.Any(row=>row.Result.Contains("valor de destino")),"vista previa del conflicto de fusión");
    merge.Apply();
    Assert(!Model.Rows(book,"entries").Contains(first)&&Model.S(Model.Fields(second),"reputacion")=="8"&&
        Model.S(Model.Fields(second),"resumen-breve")=="costa"&&Model.S(second,"desc").Contains("Nota de origen")&&
        Model.A(origin,"links").SequenceEqual(new[]{Model.S(second,"id")}),"fusión de datos, descripción y referencias");
    string path=Path.Combine(folder,"fusion-de-fichas.world");Model.Save(book,path,false);
    var loaded=Model.Load(path);EntryDeletion.Undo(loaded);
    Assert(Model.Rows(loaded,"entries").Count()==3&&Model.Rows(loaded,"entries").First(row=>Model.Name(row)=="Nombre publicado")["desc"].Equals("Nota de destino"),
        "recuperación de ambas fichas después de guardar y reabrir");
 }
 static void CheckInteractorTypes(string folder){
    const string original="Lugares",renamed="Territorios",person="Personajes";
    var book=Model.New("Tipos adaptables");
    string legacy=Model.Encode(book),id=InteractorTypes.Id(book,original);
    Assert(id==InteractorTypes.Id(Model.Read(legacy),original)&&Model.Encode(book)==legacy,
        "identidad determinista de los tipos históricos sin modificar el proyecto");
    var origin=Model.Entry("Refugio original",original);var next=Model.Entry("Refugio nuevo",original);
    var actor=Model.Entry("Iria",person);
    string originId=Model.S(origin,"id"),nextId=Model.S(next,"id"),actorId=Model.S(actor,"id");
    Model.A(book,"entries").AddRange(new[]{origin,next,actor});
    actor["notaPersonal"]=original;
    var score=Model.Obj("key","aforo","label","Aforo","kind","number");
    Model.Schema(book,original).Add(score);Model.Fields(next)["aforo"]="2";
    string scoreColumn=EntityTableViews.FieldColumn(score);
    string savedView=Model.S(EntityTableViews.Store(book,Model.Obj("category",original,"text","","range",scoreColumn,
        "minimum","1","maximum","8","sort",scoreColumn,"order","asc",
        "columns",new L{Model.Obj("key",scoreColumn,"visible",true,"width",172)}),"Refugios pequeños"),"id");
    var side=Model.Obj("key","destino-secundario","label","Destino secundario","kind","ref","target",original);
    Model.Schema(book,person).Add(side);
    Model.Fields(actor)["Lugar de origen"]=originId;Model.Fields(actor)["destino-secundario"]=nextId;
    var ev=Model.Obj("id",Model.Id(),"title","Llegada","place",originId);
    Model.A(book,"events").Add(ev);
    FieldMigration.Delete(book,person,side).Apply();
    new EntryDeletion(book,origin,next).Apply();
    var batch=new FieldBatch(book,original,score,new[]{next},"3");batch.Apply();
    Assert(InteractorTypes.Describe(book,original).Entries==1&&InteractorTypes.Describe(book,original).History==2,
        "impacto de un cambio de nombre con registros, vistas e historial");
    InteractorTypes.Rename(book,original,renamed);
    batch.RenameCategory(original,renamed);batch.Undo();
    Assert(InteractorTypes.Id(book,renamed)==id&&InteractorTypes.Role(book,renamed)==original&&
        Model.S(next,"cat")==renamed&&Model.S(Model.Fields(next),"aforo")=="2"&&Model.S(actor,"notaPersonal")==original&&
        Model.S(ev,"place")==nextId,"cambio de nombre conserva identidad, función, edición por lotes y texto libre");
    bool blocked=false;
    string current=Model.Encode(book);
    try{InteractorTypes.Delete(book,renamed);}catch(InvalidDataException){blocked=true;}
    Assert(blocked&&Model.Encode(book)==current,"la revisión bloquea el borrado de un tipo con dependencias");
    InteractorTypes.Rename(book,renamed,"TERRITORIOS");
    InteractorTypes.SetArchived(book,"TERRITORIOS",true);
    string path=Path.Combine(folder,"tipos.world");Model.Save(book,path,false);
    var loaded=Model.Load(path);
    Assert(InteractorTypes.Id(loaded,"TERRITORIOS")==id&&InteractorTypes.IsArchived(loaded,"TERRITORIOS")&&
        !InteractorTypes.Active(loaded).Contains("TERRITORIOS"),"archivar y renombrar conserva la identidad al reabrir");
    var view=EntityTableViews.List(loaded).Single();
    Assert(Model.S(view,"id")==savedView&&Model.S(view,"category")=="TERRITORIOS"&&
        EntityTableViews.OpenError(loaded,view)==null,"la vista sigue usando la misma columna y el mismo filtro");
    FieldMigration.Undo(loaded);
    var restoredField=Model.Schema(loaded,person).Cast<D>().Single(item=>Model.S(item,"key")=="destino-secundario");
    var restoredEntry=EntryDeletion.Undo(loaded);
    var linkedActor=Model.Rows(loaded,"entries").Single(item=>Model.S(item,"id")==actorId);
    var graph=new NarrativeGraph(loaded);
    Assert(Model.S(restoredField,"target")=="TERRITORIOS"&&Model.S(restoredEntry,"cat")=="TERRITORIOS"&&
        Model.S(restoredEntry,"id")==originId&&Model.S(Model.Fields(linkedActor),"destino-secundario")==nextId&&
        Model.S(Model.Fields(linkedActor),"Lugar de origen")==originId&&Model.S(Model.Rows(loaded,"events").Single(),"place")==originId&&
        graph.Incident(actorId,EdgeDirection.Outgoing,EdgeKind.Field).Any(edge=>edge.Target==originId),
        "los historiales restauran tipos, contratos y relaciones sin dejar vínculos antiguos");
    InteractorTypes.SetArchived(loaded,"TERRITORIOS",false);
    Assert(InteractorTypes.Active(loaded).Contains("TERRITORIOS"),"reactivación del tipo");
 }

 static void CheckDeletedInteractorType(string folder){
    var book=Model.New("Tipos eliminados");
    const string name="Señales";
    var schema=new L{Model.Obj("key","destino","label","Destino","kind","ref","target","Lugares"),
        Model.Obj("key","precedente","label","Precedente","kind","ref","target",name)};
    InteractorTypes.Add(book,new L{name,"Layers","8fa9ce","",schema});
    string id=InteractorTypes.Id(book,name);
    int position=Model.A(book,"cats").Count-1;
    var layout=EntityTableViews.Store(book,Model.Obj("category",name,"text","estrellas","range","","minimum","","maximum","",
        "sort","","order","","columns",new L{Model.Obj("key",EntityTableViews.NameColumn,"visible",true,"width",185)}),"Avisos");
    InteractorTypes.SetArchived(book,name,true);
    var external=Model.Obj("key","senal","label","Señal","kind","ref","target",name);
    var objects=Model.Schema(book,"Objetos");objects.Add(external);
    Assert(!InteractorTypes.Describe(book,name).CanDelete,"una referencia de otro tipo impide eliminar su destino");
    objects.Remove(external);
    InteractorTypes.Delete(book,name);
    Assert(Model.Schema(book,name).Count==0&&!EntityTableViews.List(book).Any()&&InteractorTypes.LastDeletedName(book)==name,
        "retirar un tipo libre y sus vistas sin perder la capacidad de recuperarlo");
    InteractorTypes.Rename(book,"Lugares","Regiones");
    string path=Path.Combine(folder,"tipo-eliminado.world");Model.Save(book,path,false);
    var loaded=Model.Load(path);
    InteractorTypes.Add(loaded,new L{name,"Layers","8fa9ce","",new L()});
    string collision=Model.Encode(loaded);
    bool blocked=false;
    try{InteractorTypes.Restore(loaded);}catch(InvalidDataException){blocked=true;}
    Assert(blocked&&Model.Encode(loaded)==collision,"recuperación no sustituye un tipo posterior con el mismo nombre");
    InteractorTypes.Rename(loaded,name,"Señales nuevas");
    Assert(InteractorTypes.Restore(loaded)==name&&InteractorTypes.Id(loaded,name)==id&&InteractorTypes.IsArchived(loaded,name)&&
        Model.Encode(EntityTableViews.List(loaded).Single())==Model.Encode(layout)&&
        ((L)Model.A(loaded,"cats")[position])[0].Equals(name)&&InteractorTypes.LastDeletedName(loaded)=="",
        "recuperar identidad, estado, posición y vista originales tras reabrir");
    var restored=Model.Schema(loaded,name).Cast<D>().ToArray();
    Assert(Model.S(restored[0],"target")=="Regiones"&&Model.S(restored[1],"target")==name,
        "la recuperación actualiza referencias externas y conserva referencias a sí mismo");
 }

 static void CheckEntityTableViews(string folder){
    var book=Model.New("Vistas de Universo");
    const string category="Personajes";
    var score=Model.Obj("key","valor-a","label","Valor","kind","number","group","Perfil");
    var otherScore=Model.Obj("key","valor-b","label","Valor","kind","number","group","Trayectoria");
    Model.Schema(book,category).AddRange(new[]{score,otherScore});
    var first=Model.Entry("El juramento",category);
    var second=Model.Entry("La ciudad",category);
    Model.Fields(first)["valor-a"]="2";Model.Fields(second)["valor-a"]="10";
    Model.A(book,"entries").AddRange(new[]{first,second});
    string legacy=Model.Encode(book);
    Assert(!EntityTableViews.List(book).Any()&&Model.Encode(Model.Read(legacy))==legacy,
        "abrir proyecto anterior sin añadir vistas automáticamente");
    string scoreKey=EntityTableViews.FieldColumn(score),otherKey=EntityTableViews.FieldColumn(otherScore);
    var columns=new L{Model.Obj("key",scoreKey,"visible",true,"width",170),
        Model.Obj("key",EntityTableViews.DescriptionColumn,"visible",false,"width",240),
        Model.Obj("key",otherKey,"visible",true,"width",125)};
    var projection=Model.Obj("category",category,"text","juramento","range",scoreKey,"minimum","1,5","maximum","10.25",
        "sort",scoreKey,"order","desc","columns",columns);
    var saved=EntityTableViews.Store(book,projection,"Escenas principales");
    string id=Model.S(saved,"id");
    ((D)columns[0])["width"]=180;
    Assert(Object.Equals(Model.Rows(saved,"columns").First()["width"],170),"cada vista guarda su propia proyección");
    var renamedField=Model.Obj("key","valor-a","label","Influencia","kind","number","group","Trama");
    Model.Schema(book,category)[Model.Schema(book,category).IndexOf(score)]=renamedField;
    Assert(EntityTableViews.OpenError(book,saved)==null&&EntityTableViews.FieldColumn(renamedField)==scoreKey,
        "el intervalo conserva su campo tras cambiar la etiqueta y la sección");
    renamedField["archived"]=true;
    Assert(EntityTableViews.OpenError(book,saved)!=null,"una etiqueta homónima no sustituye un intervalo archivado");
    renamedField.Remove("archived");
    bool duplicate=false;
    try{EntityTableViews.Store(book,projection," escenas principales ");}catch(InvalidDataException){duplicate=true;}
    Assert(duplicate&&EntityTableViews.List(book).Count()==1,"evitar nombres duplicados para el mismo tipo");
    var updated=new D(projection);updated["text"]="ciudad";
    saved=EntityTableViews.Store(book,updated,"Escenas de ciudad",saved);
    Assert(Model.S(saved,"id")==id,"actualizar la vista conserva identidad");
    var invalid=new D(updated);
    invalid["minimum"]="20";
    bool invalidRange=false;
    try{EntityTableViews.Store(book,invalid,"Fuera de rango",saved);}catch(InvalidDataException){invalidRange=true;}
    Assert(invalidRange&&EntityTableViews.List(book).Single()==saved,"rechazar intervalo inválido conserva la vista actual");
    string path=Path.Combine(folder,"vistas-del-universo.world");
    Model.Save(book,path,false);
    var loaded=Model.Load(path);
    var reopened=EntityTableViews.List(loaded).Single();
    Assert(Model.Encode(reopened)==Model.Encode(saved)&&EntityTableViews.OpenError(loaded,reopened)==null,
        "reabrir restaura filtros, orden, anchuras y visibilidad");
    Assert(Model.Rows(loaded,"entries").Select(Model.Encode).SequenceEqual(new[]{first,second}.Select(Model.Encode)),
        "guardar vistas no modifica ni duplica las fichas");
    EntityTableViews.Remove(loaded,reopened);
    Assert(!EntityTableViews.List(loaded).Any()&&Model.Rows(loaded,"entries").Count()==2,"eliminar solo la configuración guardada");
 }
 static void CheckFieldMigration(string folder){
    var book=Model.New("Conversión de campos");
    const string category="Personajes",key="influencia";
    var original=Model.Obj("key",key,"kind","long","label","Influencia","group","Política");
    var schema=Model.Schema(book,category);
    schema.Add(original);
    var legacy=Model.Entry("Legado",category);var fraction=Model.Entry("Decimal",category);
    var unknown=Model.Entry("Sin cifra",category);var empty=Model.Entry("Vacío",category);
    var absent=Model.Entry("Ausente",category);
    var place=Model.Entry("Sede","Lugares");var homonym=Model.Entry("Sede",category);
    Model.A(book,"entries").AddRange(new[]{legacy,fraction,unknown,empty,absent,place,homonym});
    Model.Fields(legacy)[key]=12;Model.Fields(fraction)[key]="2,5";Model.Fields(unknown)[key]="Desconocido";
    Model.Fields(empty)[key]="";Model.Fields(unknown)["otro"]="Conservar";
    unknown["archived"]=true;
    string before=Model.Encode(book);
    var numeric=new D(original);numeric["kind"]="number";
    var proposed=new L(schema);proposed[proposed.IndexOf(original)]=numeric;
    var draft=new FieldMigration(book,category,proposed);
    Assert(draft.IsConversion&&draft.Changes.Count()==4&&Model.Encode(book)==before,"revisar o cancelar no altera las fichas ni el esquema");
    var unresolved=draft.Changes.Single(change=>change.Problem!=null);
    Assert(unresolved.Record==unknown,"incluir las fichas archivadas en el impacto");
    bool blocked=false;
    try{draft.Apply();}catch(InvalidDataException){blocked=true;}
    Assert(blocked&&Model.Encode(book)==before,"bloquear la conversión si hay incompatibles");
    blocked=false;
    try{draft.Resolve(unresolved,"1.000,25");}catch(InvalidDataException){blocked=true;}
    Assert(blocked&&unresolved.Problem!=null,"rechazar una sustitución numérica ambigua");
    draft.Resolve(unresolved,null);
    draft.Apply();
    Assert(Model.S(Model.Fields(legacy),key)=="12"&&Model.S(Model.Fields(fraction),key)=="2,5"&&
        !Model.Fields(unknown).ContainsKey(key)&&Model.S(Model.Fields(unknown),"otro")=="Conservar","aplicar conversiones y vaciado explícito");
    var reference=new D(numeric);reference["kind"]="ref";reference["target"]="Lugares";
    var secondSchema=new L(schema);secondSchema[secondSchema.IndexOf(numeric)]=reference;
    var second=new FieldMigration(book,category,secondSchema);
    var pending=second.Changes.Where(change=>change.Problem!=null).ToArray();
    Assert(pending.Length==2,"no adivinar referencias a partir de números");
    blocked=false;
    try{second.Resolve(pending[0],Model.S(homonym,"id"));}catch(InvalidDataException){blocked=true;}
    Assert(blocked,"el homónimo de otro tipo no satisface la referencia");
    foreach(var change in pending)second.Resolve(change,Model.S(place,"id"));
    second.Apply();
    Assert(Model.Related(book,legacy,place)&&Model.Related(book,fraction,place),"la conversión actualiza las referencias del grafo");
    string path=Path.Combine(folder,"conversion-de-campos.world");
    Model.Save(book,path,false);
    var loaded=Model.Load(path);
    var rows=Model.Rows(loaded,"entries").ToDictionary(record=>Model.S(record,"id"));
    var loadedLegacy=rows[Model.S(legacy,"id")];var loadedFraction=rows[Model.S(fraction,"id")];
    var loadedUnknown=rows[Model.S(unknown,"id")];var loadedEmpty=rows[Model.S(empty,"id")];var loadedAbsent=rows[Model.S(absent,"id")];
    var loadedSchema=Model.Schema(loaded,category).Cast<D>().Single(field=>Model.S(field,"key")==key);
    loadedSchema["label"]="Influencia revisada";
    Model.Fields(loadedUnknown)[key]=Model.S(place,"id");
    string edited=Model.Encode(loaded);
    blocked=false;
    try{FieldMigration.Undo(loaded);}catch(InvalidDataException){blocked=true;}
    Assert(blocked&&Model.Encode(loaded)==edited,"deshacer detecta nuevas entradas de datos y evita una reversión parcial");
    Model.Fields(loadedUnknown).Remove(key);
    FieldMigration.Undo(loaded);
    Assert(Model.S(loadedSchema,"kind")=="number"&&Model.S(loadedSchema,"label")=="Influencia revisada"&&
        Model.S(Model.Fields(loadedFraction),key)=="2,5"&&FieldMigration.HasUndo(loaded),"reabrir y deshacer la conversión más reciente");
    FieldMigration.Undo(loaded);
    Assert(Model.S(loadedSchema,"kind")=="long"&&Object.Equals(Model.Fields(loadedLegacy)[key],12)&&
        Object.Equals(Model.Fields(loadedUnknown)[key],"Desconocido")&&Object.Equals(Model.Fields(loadedEmpty)[key],"")&&
        !Model.Fields(loadedAbsent).ContainsKey(key)&&!FieldMigration.HasUndo(loaded),"restaurar contenido exacto y ausencia tras deshacer dos conversiones");
 }
 static void CheckFieldMerge(string folder){
    var book=Model.New("Fusión de campos");
    const string category="Personajes",sourceKey="peso-anterior",targetKey="peso-activo";
    var source=Model.Obj("key",sourceKey,"label","Peso","group","Perfil","kind","number","archived",false);
    var target=Model.Obj("key",targetKey,"label","Peso","group","Medidas","kind","number");
    Model.Schema(book,category).AddRange(new[]{source,target});
    var onlySource=Model.Entry("Solo origen",category);var onlyTarget=Model.Entry("Solo destino",category);
    var same=Model.Entry("Coincidente",category);var clash=Model.Entry("Distinto",category);
    var invalid=Model.Entry("Legado incompatible",category);var otherType=Model.Entry("Otro tipo","Lugares");
    clash["archived"]=true;
    Model.A(book,"entries").AddRange(new[]{onlySource,onlyTarget,same,clash,invalid,otherType});
    Model.Fields(onlySource)[sourceKey]=12;
    Model.Fields(onlyTarget)[targetKey]="88";
    Model.Fields(same)[sourceKey]="2,5";Model.Fields(same)[targetKey]="2.50";
    Model.Fields(clash)[sourceKey]="10";Model.Fields(clash)[targetKey]="7";
    Model.Fields(invalid)[sourceKey]="Peso desconocido";Model.Fields(otherType)[sourceKey]="Dato propio";
    var layout=EntityTableViews.Store(book,Model.Obj("category",category,"text","","range",EntityTableViews.FieldColumn(source),
        "minimum","2","maximum","20","sort","","order","","columns",new L()),"Con rango");
    string before=Model.Encode(book);
    var merge=FieldMigration.Merge(book,category,source,target);
    var rows=merge.MergeRows.ToDictionary(row=>row.Source.Record);
    Assert(rows.Count==4&&Model.Encode(book)==before&&EntityTableViews.OpenError(book,layout)==null,
        "previsualizar fusión de fichas activas y archivadas sin cambiar la novela");
    Assert(rows[same].Destination.Problem==null&&Object.Equals(rows[same].Destination.Result,"2.50"),
        "igualdad decimal conserva la escritura del destino");
    bool blocked=false;
    try{merge.Apply();}catch(InvalidDataException){blocked=true;}
    Assert(blocked&&Model.Encode(book)==before,"la fusión queda bloqueada con conflictos pendientes");
    blocked=false;
    try{merge.UseIncoming(rows[invalid]);}catch(InvalidDataException){blocked=true;}
    Assert(blocked&&rows[invalid].Destination.Problem!=null,"no copiar un valor incompatible con el destino");
    merge.UseIncoming(rows[clash]);merge.Resolve(rows[invalid].Destination,"20,5");
    merge.Apply();
    Assert(Model.IsArchived(Model.Schema(book,category).Cast<D>().Single(field=>Model.S(field,"key")==sourceKey))&&
        rows.Keys.All(entry=>!Model.Fields(entry).ContainsKey(sourceKey))&&Object.Equals(Model.Fields(onlySource)[targetKey],"12")&&
        Object.Equals(Model.Fields(clash)[targetKey],"10")&&Object.Equals(Model.Fields(invalid)[targetKey],"20,5")&&
        Model.S(Model.Fields(otherType),sourceKey)=="Dato propio","archivar el origen y llenar únicamente el destino del tipo seleccionado");
    Assert(EntityTableViews.OpenError(book,layout)!=null,"el intervalo del origen archivado requiere revisión");
    string path=Path.Combine(folder,"fusion-de-campos.world");
    Model.Save(book,path,false);
    var reopened=Model.Load(path);
    var entries=Model.Rows(reopened,"entries").ToDictionary(entry=>Model.S(entry,"id"));
    var loadedSource=entries[Model.S(onlySource,"id")];var loadedTarget=entries[Model.S(onlyTarget,"id")];
    var loadedSame=entries[Model.S(same,"id")];var loadedClash=entries[Model.S(clash,"id")];
    Model.Fields(loadedTarget)[targetKey]="98";
    Model.Fields(loadedSame)[targetKey]="2,6";
    Model.Fields(loadedClash)[targetKey]="11";
    string edited=Model.Encode(reopened);
    blocked=false;
    try{FieldMigration.Undo(reopened);}catch(InvalidDataException){blocked=true;}
    Assert(blocked&&Model.Encode(reopened)==edited,"deshacer detecta ediciones posteriores en resultados afectados");
    Model.Fields(loadedClash)[targetKey]="10";
    FieldMigration.Undo(reopened);
    var restoredField=Model.Schema(reopened,category).Cast<D>().Single(field=>Model.S(field,"key")==sourceKey);
    Assert(!FieldMigration.HasUndo(reopened)&&Object.Equals(restoredField["archived"],false)&&
        Object.Equals(Model.Fields(loadedSource)[sourceKey],12)&&!Model.Fields(loadedSource).ContainsKey(targetKey)&&
        Model.S(Model.Fields(loadedClash),targetKey)=="7"&&Model.S(Model.Fields(loadedTarget),targetKey)=="98"&&
        Model.S(Model.Fields(loadedSame),targetKey)=="2,6","deshacer tras reabrir restaura presencia y valores y respeta ediciones ajenas");
    Assert(EntityTableViews.OpenError(reopened,EntityTableViews.List(reopened).Single())==null,"el intervalo recupera su campo original");

    var record=entries[Model.S(onlySource,"id")];var place=entries[Model.S(otherType,"id")];
    var firstRef=Model.Obj("key","sede-anterior","kind","ref","label","Sede anterior","target","Lugares");
    var secondRef=Model.Obj("key","sede","kind","ref","label","Sede","target","Lugares");
    Model.Schema(reopened,category).AddRange(new[]{firstRef,secondRef});
    string recordId=Model.S(record,"id"),placeId=Model.S(place,"id");
    Model.Fields(record)["sede-anterior"]=placeId;Model.Fields(record)["sede"]=placeId;
    Model.A(record,"links").Add(placeId);
    FieldMigration.Merge(reopened,category,firstRef,secondRef).Apply();
    var graph=new NarrativeGraph(reopened);
    Assert(graph.Incident(recordId,EdgeDirection.Outgoing,EdgeKind.Field).Single().FieldKey=="sede"&&
        graph.Incident(recordId,EdgeDirection.Outgoing,EdgeKind.Legacy).Count()==1,"el grafo conserva la referencia de destino y las relaciones independientes");
    FieldMigration.Undo(reopened);
    Assert(new NarrativeGraph(reopened).Incident(recordId,EdgeDirection.Outgoing,EdgeKind.Field).Count()==2,
        "deshacer recupera las dos referencias de campo originales");

    var firstText=Model.Obj("key","nota-original","kind","long","label","Nota de origen");
    var secondText=Model.Obj("key","nota-activa","kind","long","label","Nota de destino");
    Model.Schema(reopened,category).AddRange(new[]{firstText,secondText});
    Model.Fields(record)["nota-original"]="Primera nota";Model.Fields(record)["nota-activa"]="Segunda nota";
    var texts=FieldMigration.Merge(reopened,category,firstText,secondText);
    var textRow=texts.MergeRows.Single();
    Assert(textRow.Destination.Problem!=null&&textRow.JoinedText()=="Segunda nota\r\n\r\nPrimera nota",
        "conservar ambos textos es una decisión explícita");
    texts.Resolve(textRow.Destination,textRow.JoinedText());
    texts.Apply();
    Assert(Model.S(Model.Fields(record),"nota-activa")=="Segunda nota\r\n\r\nPrimera nota","la fusión conserva los dos textos completos");
 }
 static void CheckEntryDeletion(string folder){
    var book=Model.New("Borrado reversible");
    var victim=Model.Entry("Puerto antiguo","Lugares");var replacement=Model.Entry("Puerto nuevo","Lugares");
    var nearby=Model.Entry("Faro","Lugares");var actor=Model.Entry("Cartógrafa","Personajes");
    var chapter=Model.Chapter("La arribada","I");
    string old=Model.S(victim,"id"),next=Model.S(replacement,"id"),near=Model.S(nearby,"id");
    string person=Model.S(actor,"id"),chapterId=Model.S(chapter,"id");
    victim["extra"]="Datos originales";
    Model.A(book,"entries").AddRange(new[]{actor,victim,replacement,nearby});
    Model.A(book,"chapters").Add(chapter);
    Model.Schema(book,"Lugares").Add(Model.Obj("key","siguiente","kind","ref","label","Siguiente lugar","target","Lugares"));
    Model.Schema(book,"Lugares").Add(Model.Obj("key","detalle","kind","long","label","Detalle"));
    Model.Fields(victim)["detalle"]="Un detalle del puerto";
    Model.Fields(victim)["siguiente"]=near;Model.Fields(replacement)["siguiente"]=old;
    Model.Fields(actor)["Lugar de origen"]=old;
    Model.A(victim,"links").AddRange(new[]{near,next});Model.A(victim,"chapters").Add(chapterId);
    Model.A(replacement,"links").Add(old);
    Model.A(actor,"links").AddRange(new[]{old,next,old});
    var ev=Model.Obj("id",Model.Id(),"title","La travesía","place",old,"chapter",chapterId,
        "participants",new L{person,old,next,old},"when","Día 1");
    string eventId=Model.S(ev,"id");
    Model.A(book,"events").Add(ev);
    var move=Model.Obj("id","ruta","from",eventId,"to",old,"type","Ruta","direction","forward","notes","Original");
    var duplicate=Model.Obj("id","linde-antigua","from",old,"to",near,"type","Colinda","direction","both","notes","Historial de esta linde");
    var existing=Model.Obj("id","linde-nueva","from",near,"to",next,"type","COLINDA","direction","both");
    var self=Model.Obj("id","entre-puertos","from",next,"to",old,"type","Mismo puerto","direction","forward");
    var promotion=Model.Obj("id","cronica","from",old,"to",chapterId,"type","Figura en","direction","forward");
    string relationKey=NarrativeGraph.StoredKey;
    Model.A(book,relationKey).AddRange(new[]{move,duplicate,existing,self,promotion});
    string initial=Model.Encode(book);
    var draft=new EntryDeletion(book,victim,replacement);
    Assert(draft.Dependencies.Count()>=12&&draft.Dependencies.Any(row=>row.Result.Contains("equivalente"))&&
        Model.Encode(book)==initial,"la revisión enumera dependencias y no escribe en la novela");
    Model.Fields(actor)["Lugar de origen"]=near;
    string stale=Model.Encode(book);bool blocked=false;
    try{draft.Apply();}catch(InvalidDataException){blocked=true;}
    Assert(blocked&&Model.Encode(book)==stale,"bloquear un borrado con una revisión obsoleta");
    Model.Fields(actor)["Lugar de origen"]=old;
    new EntryDeletion(book,victim,replacement).Apply();
    Assert(!Model.Rows(book,"entries").Contains(victim)&&Model.S(ev,"place")==next&&Model.S(ev,"chapter")==chapterId&&
        Model.A(ev,"participants").SequenceEqual(new[]{person,next})&&Model.A(actor,"links").SequenceEqual(new[]{next})&&
        Model.S(Model.Fields(actor),"Lugar de origen")==next,"reasignar campos, participantes y lugar sin duplicar vínculos");
    Assert(Model.A(replacement,"links").SequenceEqual(new[]{near})&&Model.A(replacement,"chapters").Contains(chapterId)&&
        Model.S(Model.Fields(replacement),"siguiente")==near,"combinar vínculos salientes y aprovechar un campo liberado");
    var graph=new NarrativeGraph(book);
    Assert(graph.Node(old)==null&&!graph.Broken.Any()&&Model.S(move,"to")==next&&Model.S(promotion,"from")==next&&
        Model.Rows(book,relationKey).Count()==3&&!Model.Rows(book,relationKey).Contains(duplicate),"reasignar relaciones por ID y retirar duplicados o autorreferencias");
    string path=Path.Combine(folder,"ficha-eliminada.world");
    Model.Save(book,path,false);
    var reopened=Model.Load(path);
    var restoredEvent=Model.Rows(reopened,"events").Single();
    restoredEvent["participants"]=new L{person};
    string edited=Model.Encode(reopened);
    blocked=false;
    try{EntryDeletion.Undo(reopened);}catch(InvalidDataException){blocked=true;}
    Assert(blocked&&Model.Encode(reopened)==edited,"el deshacer no pisa cambios posteriores en vínculos afectados");
    restoredEvent["participants"]=new L{person,next};
    var changedFormat=Model.Schema(reopened,"Lugares").Cast<D>().Single(definition=>Model.S(definition,"key")=="detalle");
    changedFormat["kind"]="number";
    edited=Model.Encode(reopened);
    blocked=false;
    try{EntryDeletion.Undo(reopened);}catch(InvalidDataException){blocked=true;}
    Assert(blocked&&Model.Encode(reopened)==edited,"el deshacer exige un formato compatible con los valores originales");
    changedFormat["kind"]="long";
    var movedRelation=Model.Rows(reopened,relationKey).Single(row=>Model.S(row,"id")=="ruta");
    movedRelation["notes"]="Nota escrita después del borrado";
    var restored=EntryDeletion.Undo(reopened);
    var originalRows=Model.Rows(reopened,relationKey).ToArray();
    var linkedActor=Model.Rows(reopened,"entries").Single(row=>Model.S(row,"id")==person);
    Assert(Model.S(restored,"id")==old&&Model.S(restored,"extra")=="Datos originales"&&
        Model.Rows(reopened,"entries").Select(row=>Model.S(row,"id")).SequenceEqual(new[]{person,old,next,near})&&
        originalRows.Select(row=>Model.S(row,"id")).SequenceEqual(new[]{"ruta","linde-antigua","linde-nueva","entre-puertos","cronica"})&&
        Model.S(movedRelation,"notes")=="Nota escrita después del borrado"&&Model.S(originalRows[1],"notes")=="Historial de esta linde"&&
        Model.A(linkedActor,"links").SequenceEqual(new[]{old,next,old}),"recuperar tras reabrir preserva ficha, relaciones, orden, valores y notas ajenas");
    Assert(EntryDeletion.Last(reopened)==null&&!new NarrativeGraph(reopened).Broken.Any(),"el historial se consume al restaurar la ficha");

    new EntryDeletion(reopened,restored,linkedActor).Apply();
    Assert(Model.S(restoredEvent,"place")==""&&!Model.Fields(linkedActor).ContainsKey("Lugar de origen")&&
        !Model.A(linkedActor,"links").Contains(person),"retirar ubicaciones incompatibles y autorreferencias al sustituir por otro tipo");
    restored=EntryDeletion.Undo(reopened);
    new EntryDeletion(reopened,restored,null).Apply();
    Assert(Model.S(restoredEvent,"place")==""&&!Model.A(restoredEvent,"participants").Contains(old)&&
        new NarrativeGraph(reopened).Node(old)==null&&!new NarrativeGraph(reopened).Broken.Any(),"el borrado sin sustituta retira todas las dependencias");
    restored=EntryDeletion.Undo(reopened);
    var field=Model.Schema(reopened,"Personajes").Cast<D>().Single(row=>Model.S(row,"key")=="Lugar de origen");
    var batch=new FieldBatch(reopened,"Personajes",field,new[]{linkedActor},next);
    batch.Apply();
    new EntryDeletion(reopened,restored,null).Apply();
    blocked=false;
    try{batch.Undo();}catch(InvalidDataException){blocked=true;}
    Assert(blocked&&Model.S(Model.Fields(linkedActor),"Lugar de origen")==next,"deshacer un lote no recrea una referencia a una ficha eliminada");
    EntryDeletion.Undo(reopened);batch.Undo();
    Assert(Model.S(Model.Fields(linkedActor),"Lugar de origen")==old,"recuperar el destino habilita el deshacer previo");
 }
 static void CheckNarrativeGraph(){
    var book=Model.New("Grafo");var source=Model.Entry("Homónimo","Personajes");
    var target=Model.Entry("Homónimo","Facciones");var tail=Model.Entry("Final","Organizaciones");
    var chapter=Model.Chapter("Firma","Acto II");
    Model.A(book,"entries").AddRange(new[]{source,target,tail});Model.A(book,"chapters").Add(chapter);
    string a=Model.S(source,"id"),b=Model.S(target,"id"),c=Model.S(tail,"id");
    Model.A(source,"links").AddRange(new[]{b,b,"ausente"});
    Model.Fields(source)["Facción principal"]=b;Model.A(source,"chapters").Add(Model.S(chapter,"id"));
    var row=Model.Obj("id","r1","from",a,"to",b,"type","Aliado","direction","both");
    Model.A(book,NarrativeGraph.StoredKey).AddRange(new[]{
        row,Model.Obj("id","r2","from",b,"to",c,"type","Sirve a","direction","forward"),
        Model.Obj("id","r3","from",c,"to",a,"type","Vigila a","direction","forward")});
    var graph=new NarrativeGraph(Model.Read(Model.Encode(book)));
    var outA=graph.Incident(a,EdgeDirection.Outgoing).ToArray();
    Assert(outA.Length==5&&outA.Count(e=>e.Other(a)==b)==3,"procedencias distintas sin duplicar vínculo legado");
    Assert(graph.Broken.Count()==1&&graph.Broken.Single().Target=="ausente","identificar vínculo roto");
    bool cut;
    var reached=graph.Explore(a,EdgeDirection.Outgoing,EdgeKind.Typed,2,20,out cut);
    Assert(!cut&&reached.Count==2&&reached[0].Node==b&&reached[1].Node==c&&reached[1].Depth==2,"recorrido de dos saltos con ciclo");
    Assert(graph.Incident(b,EdgeDirection.Outgoing,EdgeKind.Typed).Any(e=>e.Mutual&&e.Other(b)==a),"lectura de la relación mutua");
    Assert(graph.Route(a,c,EdgeDirection.Outgoing,EdgeKind.Typed,out cut).Count==2,"ruta más corta");
    graph.Explore(a,EdgeDirection.Outgoing,EdgeKind.Typed,2,1,out cut);
    Assert(cut,"límite de expansión informado");
    string edgeId=outA.Single(e=>e.Kind==EdgeKind.Typed).Id;
    target["name"]="Otro nombre";row["note"]="Acuerdo provisional";
    var renamed=new NarrativeGraph(Model.Read(Model.Encode(book)));
    Assert(renamed.Label(b).StartsWith("Otro nombre")&&renamed.Incident(a,EdgeDirection.Outgoing,EdgeKind.Typed).Single().Id==edgeId,
        "conservar identidad al renombrar nodo y editar relación");
 }
 static void CheckEpub(string folder){
    var book=Model.New("La isla & el río");
    var first=Model.Chapter("Árbol 🜁","Parte I");var omitted=Model.Chapter("Capítulo excluido","Parte I");
    var third=Model.Chapter("La noche","Parte II");
    Model.A(book,"chapters").AddRange(new[]{first,omitted,third});
    const string passage="El río azul.\n\nDespués, la costa.";
    first["html"]=Model.Html(passage);omitted["html"]=Model.Html("Contenido privado");
    third["html"]=Model.Html("La noche");
    Model.A(first,Footnotes.Key).Add(Footnotes.Create("Nota Unicode á",passage,3,3));
    Model.A(first,"comments").Add(Model.Obj("text","Anotación interna"));
    ManuscriptImage cover;
    using(var bitmap=new System.Drawing.Bitmap(40,60))
    using(var file=new MemoryStream()){
        bitmap.Save(file,System.Drawing.Imaging.ImageFormat.Png);file.Position=0;cover=ManuscriptImage.FromRaster(file);
    }
    ManuscriptReplacement.ApplyImage(book,first,passage.IndexOf('\n')+1,0,cover);
    string path=Path.Combine(folder,"publicacion.epub");
    string snapshot=Model.Encode(book);
    EpubBook.Export(book,new[]{third,first},path,"La isla & el río","Autora de prueba","es-ES",cover);
    Assert(Model.Encode(book)==snapshot,"exportar EPUB no modifica la novela");
    using(var file=File.OpenRead(path))
    using(var reader=new BinaryReader(file)){
        Assert(reader.ReadUInt32()==0x04034b50u,"cabecera del primer registro EPUB");
        file.Position=6;
        Assert(reader.ReadUInt16()==0&&reader.ReadUInt16()==0,"mimetype EPUB sin compresión ni descriptor");
        file.Position=26;
        Assert(reader.ReadUInt16()==8&&reader.ReadUInt16()==0&&Encoding.ASCII.GetString(reader.ReadBytes(8))=="mimetype"&&
            Encoding.ASCII.GetString(reader.ReadBytes(20))=="application/epub+zip","mimetype EPUB como primer archivo y sin extras");
    }
    using(var zip=new ZipArchive(File.OpenRead(path),ZipArchiveMode.Read,false)){
        Func<string,System.Xml.Linq.XDocument> load=part=>{
            using(var file=zip.GetEntry(part).Open())return System.Xml.Linq.XDocument.Load(file,
                System.Xml.Linq.LoadOptions.PreserveWhitespace);
        };
        System.Xml.Linq.XNamespace opf="http://www.idpf.org/2007/opf";
        System.Xml.Linq.XNamespace dc="http://purl.org/dc/elements/1.1/";
        System.Xml.Linq.XNamespace html="http://www.w3.org/1999/xhtml";
        System.Xml.Linq.XNamespace epub="http://www.idpf.org/2007/ops";
        var package=load("EPUB/book.opf");
        Assert(package.Descendants(dc+"creator").Single().Value=="Autora de prueba"&&
            package.Descendants(dc+"language").Single().Value=="es-ES"&&package.Descendants(dc+"title").Single().Value=="La isla & el río",
            "metadatos EPUB del autor y la edición");
        Assert(package.Descendants(opf+"itemref").Select(row=>(string)row.Attribute("idref")).SequenceEqual(new[]{"cover","c0001","c0002"})&&
            package.Descendants(opf+"item").All(row=>zip.GetEntry("EPUB/"+(string)row.Attribute("href"))!=null),
            "la cubierta y los capítulos seleccionados están en el orden de lectura");
        var nav=load("EPUB/nav.xhtml");
        Assert(nav.Descendants(html+"a").Select(row=>row.Value).SequenceEqual(new[]{"Parte I · Árbol 🜁","Parte II · La noche"})&&
            nav.Descendants(html+"a").All(row=>zip.GetEntry("EPUB/"+(string)row.Attribute("href"))!=null),"índice navegable del EPUB");
        var chapter=load("EPUB/text/c0001.xhtml");
        var marker=chapter.Descendants(html+"a").Single(row=>(string)row.Attribute(epub+"type")=="noteref");
        var annotation=chapter.Descendants(html+"aside").Single();
        Assert((string)marker.Attribute("href")=="#"+(string)annotation.Attribute("id")&&
            (string)annotation.Descendants(html+"a").Single().Attribute("href")=="#"+(string)marker.Attribute("id")&&
            annotation.Value.Contains("Nota Unicode á")&&!chapter.Root.Value.Contains("Anotación interna"),"notas enlazadas y omisión de anotaciones privadas");
        var image=chapter.Descendants(html+"img").Single();
        string media=(string)image.Attribute("src");
        Assert(media.StartsWith("../",StringComparison.Ordinal)&&zip.GetEntry("EPUB/"+media.Substring(3))!=null,"ilustración del capítulo dentro del EPUB");
    }
    string hash=Model.Hash(path);
    first["html"]=Model.Html("Pasaje sin anclaje.");first.Remove("nativeRtf");
    bool blocked=false;
    try{EpubBook.Export(book,new[]{first},path,"La isla","Autora","es",null);}catch(InvalidDataException){blocked=true;}
    Assert(blocked&&Model.Hash(path)==hash,"fallo de exportación conserva el EPUB anterior");
 }
 static void CheckCompilation(string folder){
    var book=Model.New("Libro & guion");var first=Model.Chapter("Árbol", "Parte I");var second=Model.Chapter("Segundo capítulo", "");
    Model.A(book,"chapters").AddRange(new[]{first,second});
    first["html"]=Model.Html("EXT. BOSQUE - DÍA\n@LÍA\n(en voz baja)\n¿Estás ahí? こんにちは\n\n> CORTE A:\n! Δ acción");
    second["html"]=Model.Html("Excluir del guion");
    var legacy=new BookPage(book);
    Assert(legacy.Left==23&&legacy.Top==23&&legacy.FirstNumber==1,"geometría de proyectos anteriores");
    book["paper"]="custom";book["paperWidthMm"]=156.5;book["paperHeightMm"]=234;
    book["marginLeftMm"]=29;book["marginRightMm"]=17;book["marginTopMm"]=20;book["marginBottomMm"]=24;
    book["pageHeader"]="Cabecera á";book["pageHeaderAlign"]="right";book["pageFooter"]="Pie";
    book["pageFooterAlign"]="left";book["pageFirstNumber"]=7;book["pageNumberFormat"]="lowerRoman";
    var layout=new BookPage(book);
    Assert(layout.ContentWidth==110.5&&layout.ContentHeight==190&&BookPage.FooterText(book,2)=="Pie   ·   viii","márgenes independientes y folios romanos");
    string docx=Path.Combine(folder,"compilacion.docx");Model.Docx(book,docx);
    using(var zip=new ZipArchive(File.OpenRead(docx),ZipArchiveMode.Read,false)){
        Func<string,System.Xml.Linq.XElement> read=part=>{
            using(var file=zip.GetEntry("word/"+part+".xml").Open())return System.Xml.Linq.XElement.Load(file);
        };
        System.Xml.Linq.XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var section=read("document").Descendants(w+"sectPr").Single();var margins=section.Element(w+"pgMar");
        Assert((int)margins.Attribute(w+"left")==BookPage.Twips(29)&&(int)margins.Attribute(w+"right")==BookPage.Twips(17)&&
            (int)margins.Attribute(w+"top")==BookPage.Twips(20)&&(int)margins.Attribute(w+"bottom")==BookPage.Twips(24),"márgenes DOCX");
        Assert((int)section.Element(w+"pgSz").Attribute(w+"w")==BookPage.Twips(156.5)&&
            (int)section.Element(w+"pgNumType").Attribute(w+"start")==7&&
            (string)section.Element(w+"pgNumType").Attribute(w+"fmt")=="lowerRoman","papel personalizado y numeración DOCX");
        Assert((string)read("header1").Descendants(w+"jc").Single().Attribute(w+"val")=="right"&&
            (string)read("footer1").Descendants(w+"jc").Single().Attribute(w+"val")=="left"&&
            read("footer1").Descendants(w+"fldSimple").Single().Value=="vii","alineación y campo editable DOCX");
    }
    string kindle=Path.Combine(folder,"compilacion-kindle.epub");
    EpubBook.Export(book,new[]{second,first},kindle,"Libro & guion","Autora","es",null,true);
    using(var zip=new ZipArchive(File.OpenRead(kindle),ZipArchiveMode.Read,false)){
        using(var file=zip.GetEntry("EPUB/toc.ncx").Open()){
            var document=System.Xml.Linq.XElement.Load(file);var ns=document.Name.Namespace;
            Assert(document.Descendants(ns+"content").Select(row=>(string)row.Attribute("src")).SequenceEqual(
                new[]{"text/c0001.xhtml","text/c0002.xhtml"}),"NCX de Kindle en orden de lectura");
        }
    }
    string fdx=Path.Combine(folder,"compilacion.fdx");
    ScreenplayBook.Export(new[]{first},fdx,"Libro & guion","Autora",true);
    var script=System.Xml.Linq.XElement.Load(fdx);
    Assert(script.Element("Content").Elements("Paragraph").Select(row=>(string)row.Attribute("Type")).SequenceEqual(
        new[]{"Action","Scene Heading","Character","Parenthetical","Dialogue","Transition","Action"}),"párrafos editables FDX");
    Assert(script.Value.Contains("¿Estás ahí? こんにちは")&&!script.Value.Contains("Excluir del guion"),"selección y Unicode FDX");
 }
 static void CheckChapterOutline(string folder){
    var book=Model.New("Escaleta");
    var first=Model.Chapter("La llegada","I");var second=Model.Chapter("La llegada","II");var third=Model.Chapter("La despedida","III");
    Model.A(book,"chapters").AddRange(new[]{first,second,third});
    first["html"]=Model.Html("Texto que se conserva.");Model.A(first,"roles").Add("Cuerpo");
    var early=Model.Obj("id",Model.Id(),"title","Primer suceso","chapter",Model.S(first,"id"),
        "timeAxis","Días","timeStart","1","timeEnd","1","timePrecision","point");
    var late=Model.Obj("id",Model.Id(),"title","Segundo suceso","chapter",Model.S(second,"id"),
        "timeAxis","Días","timeStart","2","timeEnd","2","timePrecision","point");
    Model.A(book,"events").AddRange(new[]{early,late});
    var actor=Model.Entry("El viajero","Personajes");Model.A(book,"entries").Add(actor);
    Model.A(actor,"chapters").Add(Model.S(first,"id"));
    var outline=new ChapterOutline(book);var rows=outline.Rows.ToArray();
    string original=Model.Encode(book);
    outline.Move(rows[0],rows[2],true);outline.MoveTo(rows[2],0);
    rows[1].Edit("title","Llegada revisada");rows[1].Edit("state","En revisión");
    rows[1].Edit("synopsis","Un indicio abre el segundo acto.");rows[1].Edit("goal","inválido");
    Assert(outline.HasChanges&&Model.Encode(book)==original,"reordenar y editar la escaleta prepara el cambio sin tocar la novela");
    bool blocked=false;
    try{outline.Apply();}catch(InvalidDataException){blocked=true;}
    Assert(blocked&&Model.Encode(book)==original,"un objetivo inválido impide aplicar todo el lote");
    rows[1].Edit("goal","2700");
    second["state"]="Otra edición";string conflict=Model.Encode(book);blocked=false;
    try{outline.Apply();}catch(InvalidDataException){blocked=true;}
    Assert(blocked&&Model.Encode(book)==conflict,"la escaleta no sobrescribe un dato que cambió durante la revisión");
    second["state"]="Borrador";
    outline.Apply();
    Assert(Model.Rows(book,"chapters").SequenceEqual(new[]{third,second,first})&&Model.S(second,"goal")=="2700"&&
        Model.S(second,"synopsis")=="Un indicio abre el segundo acto."&&Model.Related(book,actor,first),
        "el nuevo orden conserva identidades, sinopsis y referencias");
    Assert(Continuity.OrderedEvents(book,true).SequenceEqual(new[]{late,early})&&
        Continuity.OrderedEvents(book,false).SequenceEqual(new[]{early,late}),"ordenar el relato conserva las fechas diegéticas");
    string docx=Path.Combine(folder,"escaleta.docx");
    Model.Docx(book,docx);
    using(var zip=new ZipArchive(File.OpenRead(docx),ZipArchiveMode.Read,false))
    using(var stream=zip.GetEntry("word/document.xml").Open()){
        var doc=System.Xml.Linq.XDocument.Load(stream);
        System.Xml.Linq.XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var outlineTitles=doc.Descendants(w+"p").Where(p=>p.Descendants(w+"outlineLvl").Any())
            .Select(p=>String.Concat(p.Descendants(w+"t").Select(node=>node.Value)));
        Assert(outlineTitles.SequenceEqual(new[]{"La despedida","Llegada revisada","La llegada"}),"el DOCX sigue el nuevo orden editorial");
    }
    string path=Path.Combine(folder,"escaleta.world");Model.Save(book,path,false);
    var reopened=Model.Load(path);var f=Model.Rows(reopened,"chapters").Single(row=>Model.S(row,"id")==Model.S(first,"id"));
    var s=Model.Rows(reopened,"chapters").Single(row=>Model.S(row,"id")==Model.S(second,"id"));
    s["state"]="Aprobado";string edited=Model.Encode(reopened);blocked=false;
    try{ChapterOutline.Undo(reopened);}catch(InvalidDataException){blocked=true;}
    Assert(blocked&&Model.Encode(reopened)==edited,"deshacer conserva una edición posterior de un dato afectado");
    s["state"]="En revisión";f["html"]=Model.Html("Texto posterior.");
    ChapterOutline.Undo(reopened);
    Assert(Model.Rows(reopened,"chapters").Select(row=>Model.S(row,"id")).SequenceEqual(new[]{first,second,third}.Select(row=>Model.S(row,"id")))&&
        !s.ContainsKey("synopsis")&&Model.S(s,"goal")=="1500"&&Model.Plain(Model.S(f,"html"))=="Texto posterior."&&
        ChapterOutline.Last(reopened)==null,"deshacer después de reabrir restaura el orden y preserva el texto nuevo");
 }
 static void CheckContinuity(){
    var book=Model.New("Continuidad");
    var act1=Model.Chapter("Después","I");var act2=Model.Chapter("Antes","II");
    Model.A(book,"chapters").AddRange(new[]{act1,act2});
    var events=Model.A(book,"events");var rules=Model.A(book,Continuity.Rules);
    Func<string,string,string,D> make=(id,first,chapter)=>Model.Obj("id",id,"title",id,"timeAxis","era · días",
        "timeStart",first,"timePrecision","point","chapter",chapter);
    var death=make("muerte","10",Model.S(act2,"id"));var presence=make("aparición","20",Model.S(act1,"id"));
    var rise=make("regreso","15","");var flashback=make("recuerdo","5",Model.S(act1,"id"));
    var discovery=make("revelación","20","");var use=make("conocimiento","12","");
    var place1=make("puerto","11","");place1["timeEnd"]="19";place1["timePrecision"]="span";
    var place2=make("sierra","17","");place2["timeEnd"]="23";place2["timePrecision"]="span";
    var unknown=make("sin fecha","","");events.AddRange(new[]{death,presence,rise,flashback,discovery,use,place1,place2,unknown});
    rules.AddRange(new[]{
        Model.Obj("id","r1","kind",Continuity.ExistenceRule,"first","muerte","second","aparición"),
        Model.Obj("id","r2","kind",Continuity.ExistenceRule,"first","muerte","second","aparición","relief","regreso"),
        Model.Obj("id","r3","kind",Continuity.ExistenceRule,"first","muerte","second","recuerdo"),
        Model.Obj("id","r4","kind",Continuity.KnowledgeRule,"first","revelación","second","conocimiento"),
        Model.Obj("id","r5","kind",Continuity.OverlapRule,"first","puerto","second","sierra"),
        Model.Obj("id","r6","kind",Continuity.BeforeRule,"first","sin fecha","second","aparición")});
    var expected=new[]{ContinuityStatus.Conflict,ContinuityStatus.Conforms,ContinuityStatus.Conforms,
        ContinuityStatus.Conflict,ContinuityStatus.Conflict,ContinuityStatus.Undetermined};
    Assert(Continuity.Evaluate(Model.Read(Model.Encode(book))).Select(f=>f.Status).SequenceEqual(expected),"casos de continuidad declarada");
    Model.A(book,"chapters").Reverse();
    Assert(Continuity.Evaluate(book).Select(f=>f.Status).SequenceEqual(expected),"cambiar el relato no altera el orden diegético");
    place2["timePrecision"]="window";
    Assert(Continuity.Evaluate(book)[4].Status==ContinuityStatus.Possible,"ventana de incertidumbre");
    place1["declaredState"]="Ubicación";place1["stateValue"]="Puerto";
    place2["declaredState"]="ubicación";place2["stateValue"]="Sierra";
    var exclusive=Model.Obj("id","r7","kind",Continuity.ExclusiveStateRule,"first","puerto","second","sierra");
    rules.Add(exclusive);
    var reopened=Model.Read(Model.Encode(book));
    Assert(Continuity.Evaluate(reopened).Last().Status==ContinuityStatus.Possible,"valores excluyentes con incertidumbre");
    var index=new ContinuityIndex(book);
    var initial=index.Findings().ToArray();
    place2["timePrecision"]="span";
    Assert(index.UpdateEvent(place2)==2&&index.Findings().Last().Status==ContinuityStatus.Conflict,
        "un cambio recalcula sólo las dos reglas que dependen de la sierra");
    Assert(Object.ReferenceEquals(initial[0],index.Findings().First()),"regla sin dependencia conserva el resultado calculado");
    place2["stateValue"]="Puerto";
    Assert(index.UpdateEvent(place2)==2&&index.Findings().Last().Status==ContinuityStatus.Conforms,
        "pueden coincidir dos declaraciones con el mismo valor");
    place1[Continuity.StatesKey]=new L{Model.Obj("id","custodia1","name","Custodia","value","Iria","source","Capítulo I","perspective","Cronista")};
    place2[Continuity.StatesKey]=new L{Model.Obj("id","custodia2","name","Custodia","value","Noa","source","Capítulo II","perspective","Cronista")};
    exclusive["state"]="Custodia";index.UpdateRule(exclusive);
    Assert(index.Findings().Last().Status==ContinuityStatus.Conflict&&
        Continuity.Evaluate(Model.Read(Model.Encode(book))).Last().Status==ContinuityStatus.Conflict,
        "vigencia simultánea de un segundo estado y persistencia de su regla");
    exclusive["second"]="conocimiento";index.UpdateRule(exclusive);
    Assert(index.UpdateEvent(place2)==1&&index.UpdateEvent(use)==2,"una regla editada cambia sus dependencias");
    Assert(index.Findings().Select(result=>result.Status).SequenceEqual(Continuity.Evaluate(book).Select(result=>result.Status)),
        "el resultado incremental coincide con la evaluación completa");
 }

 static void CheckRelationConstraints(){
    var book=Model.New("Reglas del grafo");
    var a=Model.Entry("A","Personajes");var b=Model.Entry("B","Personajes");var c=Model.Entry("C","Personajes");
    Model.A(book,"entries").AddRange(new[]{a,b,c});
    Func<D,D,string,D> link=(from,to,direction)=>Model.Obj("id",Model.Id(),"from",Model.S(from,"id"),
        "to",Model.S(to,"id"),"type","Depende de","direction",direction);
    var stored=Model.A(book,NarrativeGraph.StoredKey);
    var first=link(a,b,"forward");var second=link(b,c,"forward");
    stored.Add(first);stored.Add(second);
    RelationConstraints.Configure(book,"depende de",1,1,true);
    var loaded=Model.Read(Model.Encode(book));
    Assert(RelationConstraints.Policies(loaded).Count()==1,"reglas por tipo persistentes");
    foreach(var candidate in new[]{link(c,a,"forward"),link(a,c,"forward"),link(c,b,"both")}){
        bool refused=false;
        try{RelationConstraints.CheckChange(book,null,candidate);}catch(InvalidDataException){refused=true;}
        Assert(refused,"cardinalidad y prohibición de ciclos");
    }
    string before=Model.Encode(book);bool blocked=false;
    try{new EntryDeletion(book,a,c).Apply();}catch(InvalidDataException){blocked=true;}
    Assert(blocked&&Model.Encode(book)==before,"reasignar una ficha no introduce un ciclo ni altera datos parcialmente");
    new EntryDeletion(book,a,null).Apply();
    var alternative=link(c,b,"forward");
    RelationConstraints.Configure(book,"Depende de",0,1,false);
    RelationConstraints.CheckChange(book,null,alternative);stored.Add(alternative);
    string edited=Model.Encode(book);blocked=false;
    try{EntryDeletion.Undo(book);}catch(InvalidDataException){blocked=true;}
    Assert(blocked&&Model.Encode(book)==edited,"recuperación respeta las restricciones vigentes");
 }

 static void CheckFieldDeletion(string dir){
    var book=Model.New("Borrado de campo");
    var schema=Model.Schema(book,"Personajes");
    var field=schema.Cast<D>().First(item=>Model.S(item,"kind")=="ref"&&Model.S(item,"target")=="Lugares");
    string key=Model.S(field,"key");
    int position=schema.IndexOf(field);
    var actor=Model.Entry("Iria","Personajes");var place=Model.Entry("Cala","Lugares");
    var empty=Model.Entry("Sin lugar","Personajes");var missing=Model.Entry("Sin valor","Personajes");
    Model.Fields(actor)[key]=Model.S(place,"id");Model.Fields(empty)[key]="";
    Model.A(book,"entries").AddRange(new[]{actor,place,empty,missing});
    var draft=FieldMigration.Delete(book,"Personajes",field);
    Assert(draft.Changes.Count()==2&&schema.Contains(field)&&Model.Fields(actor).ContainsKey(key),"previsualización sin pérdida de campos");
    draft.Apply();
    Assert(!schema.Contains(field)&&!Model.Fields(actor).ContainsKey(key)&&!Model.Fields(empty).ContainsKey(key),"eliminación de definición y valores");
    string path=Path.Combine(dir,"campo-eliminado.world");Model.Save(book,path,false);
    var saved=Model.Load(path);
    var affected=Model.Rows(saved,"entries").ToDictionary(row=>Model.Name(row));
    Model.Fields(affected["Iria"])["datoPosterior"]="conservar";
    FieldMigration.Undo(saved);
    Assert(Model.S((D)Model.Schema(saved,"Personajes")[position],"key")==key&&
        Model.S(Model.Fields(affected["Iria"]),key)==Model.S(affected["Cala"],"id")&&
        Model.S(Model.Fields(affected["Iria"]),"datoPosterior")=="conservar"&&
        Model.Fields(affected["Sin lugar"]).ContainsKey(key)&&!Model.Fields(affected["Sin valor"]).ContainsKey(key),
        "recuperación del campo original, ID, referencia, valor vacío y cambios posteriores");
 }
 static void CheckIncrementalProject(string folder){
    if(!RecoveryJournal.Available())throw new InvalidOperationException("Windows SQLite es necesario para la prueba integral del archivo incremental.");
    string path=Path.Combine(folder,"incremental.world");
    var book=Model.New("Primer guardado");
    Model.A(book,"chapters").Add(Model.Chapter("Texto persistente","I"));
    var entry=Model.Entry("Nombre original","Personajes");Model.A(book,"entries").Add(entry);
    using(ProjectStorage.AcquireLease(path)){
        string first=ProjectStorage.CommitIncremental(ProjectStorage.PrepareCommit(book),path,null,false);
        Assert(RecoveryJournal.IsJournal(path)&&!ProjectStorage.HasDifferentContent(Model.Load(path),book),"abrir un WORLD SQLite desde la misma entrada de proyecto");
        entry["name"]="Nombre editado";
        string second=ProjectStorage.CommitIncremental(ProjectStorage.PrepareCommit(book),path,first,true);
        Assert(first==Model.Hash(path+ProjectStorage.BackupSuffix)&&!ProjectStorage.HasDifferentContent(Model.Load(path),book),"actualizar el registro cambiado y conservar el primer archivo exacto");
        entry["name"]="Tercer guardado";
        bool rejected=false;
        try{ProjectStorage.CommitIncremental(ProjectStorage.PrepareCommit(book),path,second,true,step=>{
            if(step=="recovery-before-commit")throw new IOException("Error deliberado de escritura");
        });}catch(IOException){rejected=true;}
        var afterFailure=Model.Load(path);
        Assert(rejected&&Model.Name(Model.Rows(afterFailure,"entries").Single())=="Nombre editado"&&
            first==Model.Hash(path+ProjectStorage.BackupSuffix),"un fallo transaccional deja el principal y el respaldo en la versión anterior");
        ProjectStorage.CommitIncremental(ProjectStorage.PrepareCommit(book),path,Model.Hash(path),true);
        Assert(second==Model.Hash(path+ProjectStorage.BackupSuffix)&&first==Model.Hash(path+ProjectStorage.OlderBackupSuffix),
            "rotar las dos generaciones del proyecto incremental");
    }
 }
 static void CheckStorage(string dir){
    var p=Model.New("Prueba de conservación");
    string file=Path.Combine(dir,"conservacion.world");
    string old=Model.Save(p,file,false);p["name"]="Segunda edición";string latest=Model.Save(p,file,true);
    string digest;var reloaded=Model.LoadSnapshot(file,out digest);
    Assert(digest==latest&&Model.S(reloaded,"name")=="Segunda edición","huella de los bytes leídos");
    File.WriteAllText(file,"{");string backup=file+".bak";
    var saved=Model.LoadSnapshot(backup,out digest);Assert(digest==old,"respaldo intacto");
    Model.Save(saved,file,false);Assert(Model.Hash(backup)==old,"restauración conserva respaldo");
    CheckProjectCommit(dir);
    string previousFile=Path.Combine(dir,"reemplazo-principal.world");
    string incomingFile=Path.Combine(dir,"reemplazo-temporal.world");
    string backupFile=previousFile+ProjectStorage.BackupSuffix;
    File.WriteAllText(previousFile,"anterior");File.WriteAllText(incomingFile,"nuevo");File.WriteAllText(backupFile,"respaldo previo");
    bool moved=false;
    try{Model.ReplacePreservingOriginal(incomingFile,previousFile,backupFile,(source,destination,rescue)=>{
        File.Move(destination,rescue);
        throw new IOException("Windows apartó el original antes de devolver un error.");
    });}catch(IOException){moved=true;}
    Assert(moved&&File.ReadAllText(previousFile)=="anterior"&&File.ReadAllText(backupFile)=="respaldo previo"&&
        File.ReadAllText(incomingFile)=="nuevo","un fallo posterior a apartar el destino restaura su nombre y conserva el respaldo");
    foreach(var payload in new[]{"","a\n","\n\n"," Río  \n\n"})Assert(Model.Plain(Model.Html(payload))==payload,"párrafos vacíos y espacios");
    p["chapters"]=new L{null};bool refused=false;
    try{Model.Read(Model.Encode(p));}catch(InvalidDataException){refused=true;}
    Assert(refused,"validar registros antes de adoptar el proyecto");
 }
 static void CheckProjectCommit(string dir){
    var project=Model.New("Inicial");
    string file=Path.Combine(dir,"transaccion.world");
    using(ProjectStorage.AcquireLease(file)){
        string initial=ProjectStorage.Commit(project,file,null,true);
        project["name"]="Segunda";string second=ProjectStorage.Commit(project,file,initial,true);
        project["name"]="Tercera";string third=ProjectStorage.Commit(project,file,second,true);
        string previous=Model.Hash(file+ProjectStorage.BackupSuffix);
        string older=Model.Hash(file+ProjectStorage.OlderBackupSuffix);
        Assert(previous==second&&older==initial,"rotación de dos generaciones");
        bool collision=false;
        try{ProjectStorage.Commit(project,file,second,true);}catch(ProjectConflictException){collision=true;}
        Assert(collision&&Model.Hash(file)==third&&Model.Hash(file+ProjectStorage.BackupSuffix)==previous
            &&Model.Hash(file+ProjectStorage.OlderBackupSuffix)==older,"conflicto conserva las tres generaciones");
        var invalid=new D(project);invalid["chapters"]=new L{null};
        bool invalidSave=false;
        try{ProjectStorage.Commit(invalid,file,third,true);}catch(InvalidDataException){invalidSave=true;}
        Assert(invalidSave&&Model.Hash(file)==third&&Model.Hash(file+ProjectStorage.BackupSuffix)==previous&&
            Model.Hash(file+ProjectStorage.OlderBackupSuffix)==older,"validación anterior a cualquier cambio en disco");
        using(var blocker=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
            bool denied=false;
            try{ProjectStorage.Commit(project,file,third,true);}catch(IOException){denied=true;}
            catch(UnauthorizedAccessException){denied=true;}
            Assert(denied&&Model.Hash(file)==third&&Model.Hash(file+ProjectStorage.BackupSuffix)==previous&&
                Model.Hash(file+ProjectStorage.OlderBackupSuffix)==older,"archivo sin permiso de reemplazo conserva tres generaciones");
        }
        bool locked=false;
        try{using(ProjectStorage.AcquireLease(file)){}}
        catch(IOException){locked=true;}
        Assert(locked,"bloqueo de escritura exclusivo");
        bool stopped=false;
        try{Model.Atomic(file,temp=>File.WriteAllText(temp,"{"),false,()=>{throw new IOException("Fallo inyectado");});}
        catch(IOException){stopped=true;}
        Assert(stopped&&Model.Hash(file)==third,"fallo antes del reemplazo conserva el original");
        var task=ProjectStorage.CaptureRecovery(project,file,third);
        project["name"]="Cuarta";task.GetAwaiter().GetResult();
        var copy=Model.Load(file+ProjectStorage.RecoverySuffix);var saved=Model.Load(file);
        Assert(Model.S(copy,"name")=="Tercera"&&!ProjectStorage.HasDifferentContent(copy,saved),"instantánea fija e igualdad con el guardado");
        ProjectStorage.CaptureRecovery(project,file,third).GetAwaiter().GetResult();
        copy=Model.Load(file+ProjectStorage.RecoverySuffix);
        Assert(ProjectStorage.HasDifferentContent(copy,saved),"distinguir cambios recuperables");
        if(RecoveryJournal.Available()){
            Assert(RecoveryJournal.IsJournal(file+ProjectStorage.RecoverySuffix),"formato SQLite de recuperación");
            var chapter=Model.Chapter("Árbol", "I");Model.A(project,"chapters").Add(chapter);
            chapter["pasado"]="Conservar";ProjectStorage.CaptureRecovery(project,file,third).GetAwaiter().GetResult();
            var recovered=Model.Load(file+ProjectStorage.RecoverySuffix);
            Assert(Model.S(Model.Rows(recovered,"chapters").Single(),"pasado")=="Conservar","fila nueva con campos desconocidos");
            Model.A(project,"chapters").Clear();ProjectStorage.CaptureRecovery(project,file,third).GetAwaiter().GetResult();
            Assert(!Model.Rows(Model.Load(file+ProjectStorage.RecoverySuffix),"chapters").Any(),"eliminar fila de recuperación");
            Assert(Model.Hash(file)==third,"el diario no modifica el original");
        }
        ProjectStorage.ClearRecovery(file);
    }
    using(ProjectStorage.AcquireLease(file)){}
    string future=Path.Combine(dir,"version-futura.world");
    project["version"]=2;File.WriteAllText(future,Model.Encode(project));
    string bytes=Model.Hash(future);bool unsupported=false;
    D ignored;string digest,reason;
    try{ProjectStorage.TryLoad(future,out ignored,out digest,out reason,true);}
    catch(ProjectVersionException){unsupported=true;}
    Assert(unsupported&&Model.Hash(future)==bytes,"formato posterior protegido");
    unsupported=false;
    try{Model.Save(Model.New("Sobrescritura"),future,false);}catch(ProjectVersionException){unsupported=true;}
    Assert(unsupported&&Model.Hash(future)==bytes,"guardar tampoco pisa un formato posterior");
    string damaged=Path.Combine(dir,"principal-daño.world");
    Model.Save(Model.New("Edición de respaldo"),damaged,false);
    Model.Save(Model.New("Edición anterior al daño"),damaged,true);
    string intact=Model.Hash(damaged+ProjectStorage.BackupSuffix);
    File.WriteAllText(damaged,"{");
    Model.Save(Model.New("Edición restaurada"),damaged,true);
    Assert(Model.Hash(damaged+ProjectStorage.BackupSuffix)==intact,"el principal dañado no reemplaza el respaldo sano");
 }

 static readonly string[] DurabilityPhases={"save-before-publish","save-after-publish","save-after-rotation",
    "recovery-before-commit","recovery-after-commit","recovery-before-migration","recovery-after-migration"};

 static int DurabilityWorker(string directory,string phase){
    if(!DurabilityPhases.Contains(phase))return 2;
    string projectFile=Path.Combine(directory,"ensayo.world");
    string digest;
    using(ProjectStorage.AcquireLease(projectFile)){
        var project=Model.LoadSnapshot(projectFile,out digest);project["name"]="Confirmación nueva";
        Action<string> reached=step=>{
            if(step!=phase)return;
            File.WriteAllText(Path.Combine(directory,"frontera.txt"),step);
            System.Threading.Thread.Sleep(30000);
            throw new TimeoutException("La prueba de durabilidad no detuvo el proceso en la frontera prevista.");
        };
        if(phase.StartsWith("save-",StringComparison.Ordinal))ProjectStorage.Commit(project,projectFile,digest,true,reached);
        else ProjectStorage.CaptureRecovery(project,projectFile,digest,reached).GetAwaiter().GetResult();
    }
    return 3;
 }

 static void CheckDurability(string report){
    const int repetitions=30;
    string root=Path.Combine(Path.GetTempPath(),"wd-durabilidad-"+Model.Id());
    Directory.CreateDirectory(root);
    File.WriteAllText(report,"frontera,ensayo,resultado"+Environment.NewLine,Encoding.UTF8);
    try{
        if(!RecoveryJournal.Available())throw new InvalidOperationException("Windows SQLite es necesario para la prueba de durabilidad.");
        foreach(string phase in DurabilityPhases){
            for(int attempt=1;attempt<=repetitions;attempt++){
                string path=Path.Combine(root,phase+"-"+attempt);Directory.CreateDirectory(path);
                try{
                    CheckDurabilityBoundary(path,phase);
                    File.AppendAllText(report,phase+","+attempt+",OK"+Environment.NewLine);
                }catch{
                    File.AppendAllText(report,phase+","+attempt+",FALLO"+Environment.NewLine);
                    throw;
                }
            }
        }
    }finally{Directory.Delete(root,true);}
 }

 static void CheckDurabilityBoundary(string directory,string phase){
    string file=Path.Combine(directory,"ensayo.world"),recovery=file+ProjectStorage.RecoverySuffix;
    var project=Model.New("Primer respaldo");
    string oldest=Model.Save(project,file,false);
    project["name"]="Respaldo anterior";string previous=Model.Save(project,file,true);
    project["name"]="Principal anterior";string baseline=Model.Save(project,file,true);
    bool primary=phase.StartsWith("save-",StringComparison.Ordinal);
    bool legacy=phase.EndsWith("-migration",StringComparison.Ordinal);
    if(!primary){
        var recovered=new D(project);recovered["name"]="Recuperación anterior";recovered[ProjectStorage.RecoveryBaseKey]=baseline;
        if(legacy)File.WriteAllText(recovery,Model.Encode(recovered),new UTF8Encoding(false));
        else ProjectStorage.CaptureRecovery(recovered,file,baseline).GetAwaiter().GetResult();
    }
    var info=new ProcessStartInfo(Application.ExecutablePath,"--durability-worker \""+directory+"\" "+phase){UseShellExecute=false};
    using(var child=Process.Start(info)){
        try{
            var elapsed=Stopwatch.StartNew();
            string marker=Path.Combine(directory,"frontera.txt");
            while(!File.Exists(marker)&&!child.HasExited&&elapsed.Elapsed<TimeSpan.FromSeconds(15))
                System.Threading.Thread.Sleep(20);
            Assert(File.Exists(marker)&&!child.HasExited,"proceso alcanzó "+phase);
        }finally{
            if(!child.HasExited){
                try{child.Kill();}catch(InvalidOperationException){}
                if(!child.WaitForExit(10000))throw new TimeoutException("El proceso de prueba sigue activo.");
            }
        }
    }
    using(ProjectStorage.AcquireLease(file)){
        bool replaced=primary&&phase!="save-before-publish";
        string expectedName=replaced?"Confirmación nueva":"Principal anterior";
        Assert(Model.S(Model.Load(file),"name")==expectedName&&(replaced||Model.Hash(file)==baseline),"estado principal en "+phase);
        var backup=Model.Hash(file+ProjectStorage.BackupSuffix);
        var older=Model.Hash(file+ProjectStorage.OlderBackupSuffix);
        Assert(backup==(replaced?baseline:previous),"respaldo válido en "+phase);
        Assert(older==(phase=="save-after-rotation"?previous:oldest),"respaldo secundario válido en "+phase);
        if(!primary){
            bool confirmed=phase.StartsWith("recovery-after-",StringComparison.Ordinal);
            var recovered=Model.Load(recovery);
            Assert(Model.S(recovered,"name")==(confirmed?"Confirmación nueva":"Recuperación anterior")&&
                Model.S(recovered,ProjectStorage.RecoveryBaseKey)==baseline,"diario recuperable en "+phase);
            Assert(RecoveryJournal.IsJournal(recovery)==(!legacy||confirmed),"formato reconocido tras la interrupción de migración");
        }
    }
 }
 static void CheckRichMedia(string dir){
    var failures=new System.Collections.Generic.List<Exception>();
    try{CheckManuscriptImages(dir);}catch(Exception ex){failures.Add(ex);}
    try{CheckManuscriptTables(dir);}catch(Exception ex){failures.Add(ex);}
    if(failures.Count!=0)throw new AggregateException("RichMedia",failures);
 }
 static void SelfTest(){
    var dir=Path.Combine(Path.GetTempPath(),"wd-test-"+Model.Id());
    Directory.CreateDirectory(dir);
    var failures=new System.Collections.Generic.List<Exception>();
    Action<string,Action> check=(name,action)=>{
        try{action();}
        catch(Exception ex){failures.Add(new InvalidDataException(name,ex));}
    };
    try{
        check("Locale.Verify",()=>Locale.Verify());
        check("VerifyUpgradeActions",()=>VerifyUpgradeActions());
        check("Locale.VerifySetupLayout",()=>Locale.VerifySetupLayout());
        check("LibraryChecks.Run",()=>LibraryChecks.Run(Path.Combine(dir,"biblioteca")));
        check("CheckStorage",()=>CheckStorage(dir));
        check("CheckIncrementalProject",()=>CheckIncrementalProject(dir));
        check("CheckInstallationRollback",()=>CheckInstallationRollback(dir));
        check("CheckRichExport",()=>CheckRichExport(dir));
        check("CheckExplicitPageBreaks",()=>CheckExplicitPageBreaks(dir));
        check("CheckFootnotes",()=>CheckFootnotes(dir));
        check("CheckRichMedia",()=>CheckRichMedia(dir));
        check("CheckManuscriptReview",()=>CheckManuscriptReview(dir));
        check("CheckWordReview",()=>CheckWordReview(dir));
        check("CheckNarrativeModel",()=>CheckNarrativeModel(dir));
        check("CheckFieldBatch",()=>CheckFieldBatch(dir));
        check("CheckFieldRulesAndEntryMerge",()=>CheckFieldRulesAndEntryMerge(dir));
        check("CheckInteractorTypes",()=>CheckInteractorTypes(dir));
        check("CheckDeletedInteractorType",()=>CheckDeletedInteractorType(dir));
        check("CheckEntityTableViews",()=>CheckEntityTableViews(dir));
        check("Studio.CheckTableViewLayout",()=>Studio.CheckTableViewLayout());
        check("CheckFieldMigration",()=>CheckFieldMigration(dir));
        check("CheckFieldMerge",()=>CheckFieldMerge(dir));
        check("CheckFieldDeletion",()=>CheckFieldDeletion(dir));
        check("CheckEntryDeletion",()=>CheckEntryDeletion(dir));
        check("CheckNarrativeGraph",()=>CheckNarrativeGraph());
        check("CheckRelationConstraints",()=>CheckRelationConstraints());
        check("CheckChapterOutline",()=>CheckChapterOutline(dir));
        check("CheckEpub",()=>CheckEpub(dir));
        check("CheckCompilation",()=>CheckCompilation(dir));
        check("CheckPdfOutput",()=>CheckPdfOutput(dir));
        check("Studio.CheckStoryBoard",()=>Studio.CheckStoryBoard());
        check("CheckContinuity",()=>CheckContinuity());
        check("CheckProjectSession",()=>CheckProjectSession(dir,check));
        if(failures.Count!=0)throw new AggregateException("WORL-D",failures);
    }finally{Directory.Delete(dir,true);}
 }
 static void CheckProjectSession(string dir,Action<string,Action> check){
    var p=Model.New("Verificación");Assert(Model.A(p,"chapters").Count+Model.A(p,"entries").Count+Model.A(p,"events").Count==0,"novela vacía");Assert(Catalog.Schema("Personajes").Count==26,"campos de personaje");var c=Model.Chapter("Capítulo de prueba","Parte I");c["html"]="<p>Árbol &amp; río</p>";Model.A(p,"chapters").Add(c);var a=Model.Entry("A","Personajes");var b=Model.Entry("B","Lugares");Model.A(p,"entries").Add(a);Model.A(p,"entries").Add(b);Model.Fields(a)["Lugar de origen"]=Model.S(b,"id");Model.A(a,"chapters").Add(Model.S(c,"id"));p["datoDesconocido"]="Conservar";string path=Path.Combine(dir,"prueba.world");Model.Save(p,path,false);var second=Model.Load(path);Assert(Model.Encode(second)==Model.Encode(p),"ida y vuelta de JSON");Assert(Model.Related(p,a,b)&&Model.Related(p,c,a),"relaciones");Assert(Model.Plain(Model.S(c,"html"))=="Árbol & río","Unicode y entidades");p["name"]="Versión posterior";Model.Save(p,path,true);Assert(Model.S(Model.Load(path+".bak"),"name")=="Verificación","respaldo anterior");Model.Docx(p,path+".docx");using(var z=new ZipArchive(File.OpenRead(path+".docx"),ZipArchiveMode.Read,false))Assert(z.GetEntry("word/document.xml")!=null,"exportación DOCX");using(var edit=new RichTextBox()){edit.Text="Texto del motor nativo";string rtf=edit.Rtf;edit.Clear();edit.Rtf=rtf;Assert(edit.Text=="Texto del motor nativo","RichEdit RTF");}using(var studio=new Studio(null)){Assert(studio.Text=="WORL-D","arranque sin novela");check("CheckProjectSearch",()=>studio.CheckProjectSearch(p,a,b));check("CheckNavigation",studio.CheckNavigation);check("CheckNavigator",studio.CheckNavigator);check("CheckLivePage",studio.CheckLivePage);check("CheckNativePdf",()=>studio.CheckNativePdf(dir));}
 }
 internal static void PerformanceSample(string file){
    var project=Model.New("QA");
    var paragraph=String.Join(" ",Enumerable.Repeat("Un libro de la saga.",40));
    var body=String.Join("\n",Enumerable.Repeat(paragraph,5));
    for(int i=1;i<=150;i++){
        var c=Model.Chapter("QA "+i,"QA "+((i-1)/10+1));
        c["html"]=Model.Html(body);
        Model.A(project,"chapters").Add(c);
        var entry=Model.Entry("QA "+i,"Personajes");
        Model.A(entry,"chapters").Add(Model.S(c,"id"));
        Model.A(project,"entries").Add(entry);
    }
    Model.Save(project,file,false);
 }
 [STAThread] static int Main(string[] args){AppContext.SetSwitch("Switch.System.Windows.Forms.DoNotLoadLatestRichEditControl",false);VerificationMode=args.Any(value=>value.StartsWith("--verify",StringComparison.Ordinal)||value=="--self-test");Locale.Initialize(VerificationMode);StudioPalette.Initialize(VerificationMode);if(args.Length==2&&args[0]=="--verify-layout")Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);try{
 if(args.Length==2&&args[0]=="--verify-research"){
    try{File.WriteAllText(args[1],"",Encoding.UTF8);Studio.VerifyResearch(args[1]);return 0;}
    catch(Exception error){File.AppendAllText(args[1],error.ToString(),Encoding.UTF8);return 1;}
 }
 if(args.Length==2&&args[0]=="--verify-workshop"){
    try{Studio.VerifyWorkshop();File.WriteAllText(args[1],"OK · Taller, escenas, versiones, publicación e importación.",Encoding.UTF8);return 0;}
    catch(Exception error){File.WriteAllText(args[1],error.ToString(),Encoding.UTF8);return 1;}
 }
 if(args.Length==2&&args[0]=="--verify-series"){
    try{Studio.VerifySeries();File.WriteAllText(args[1],"OK · Saga, dos editores, relaciones, búsqueda, guardado, reapertura, respaldo y corcho.",Encoding.UTF8);return 0;}
    catch(Exception error){File.WriteAllText(args[1],error.ToString(),Encoding.UTF8);return 1;}
 }
 if(args.Length==3&&args[0]=="--verify-performance"){
    string folder=Path.Combine(Path.GetTempPath(),"wd-rendimiento-"+Model.Id());
    try{
        Directory.CreateDirectory(folder);
        string copy=Path.Combine(folder,"corpus.world");
        if(args[1]=="--sample")PerformanceSample(copy);else File.Copy(args[1],copy);
        using(var studio=new Studio(null))studio.VerifyPerformance(copy,args[2]);
        return 0;
    }catch(Exception error){File.WriteAllText(args[2]+".error.txt",error.ToString(),Encoding.UTF8);return 1;}
    finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
 }if(args.Length==3&&args[0]=="--durability-worker"){
    try{return DurabilityWorker(args[1],args[2]);}catch{return 1;}
 }if(args.Length==2&&args[0]=="--verify-durability"){
    try{CheckDurability(args[1]);return 0;}
    catch(Exception error){File.WriteAllText(args[1]+".error.txt",error.ToString(),Encoding.UTF8);return 1;}
 }if(args.Length==3&&args[0]=="--verify-print-tables"){
    Directory.CreateDirectory(args[2]);
    string report=Path.Combine(args[2],"composicion.txt");
    try{using(var studio=new Studio(null))studio.VerifyPrintTables(args[1],args[2]);File.WriteAllText(report,"PDF de referencia emitidos. Verificación visual pendiente.",Encoding.UTF8);return 0;}
    catch(Exception error){File.WriteAllText(report,error.ToString(),Encoding.UTF8);return 1;}
 }if(args.Length==3&&args[0]=="--verify-open"){
    try{using(var studio=new Studio(null))studio.VerifyInstalledProject(args[1]);File.WriteAllText(args[2],"OK: apertura sin modificación del proyecto.",Encoding.UTF8);return 0;}
    catch(Exception error){File.WriteAllText(args[2],error.ToString(),Encoding.UTF8);return 1;}
 }if(args.Length==2&&args[0]=="--verify-library"){
    string folder=Path.Combine(Path.GetTempPath(),"wd-biblioteca-"+Model.Id());
    try{LibraryChecks.Run(folder);File.WriteAllText(args[1],"OK: catálogo, sagas, relocalización y recuperación.",Encoding.UTF8);return 0;}
    catch(Exception error){File.WriteAllText(args[1],error.ToString(),Encoding.UTF8);return 1;}
    finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
 }if(args.Length==2&&args[0]=="--verify-layout"){
    try{
        Directory.CreateDirectory(args[1]);
        var failureLog=Path.Combine(args[1],"callback.txt");
        Exception callback=null;
        Application.ThreadException+=(sender,e)=>{
            if(callback==null)callback=e.Exception;
            try{File.AppendAllText(failureLog,e.Exception.ToString()+Environment.NewLine,Encoding.UTF8);}catch(IOException){}
        };
        Action<string> stage=value=>File.WriteAllText(Path.Combine(args[1],"fase.txt"),value);
        stage("UI_START");
        Exception failure=null;
        bool completed=false;
        using(var studio=new Studio(null)){
            studio.StartPosition=FormStartPosition.Manual;
            studio.Bounds=Screen.PrimaryScreen.WorkingArea;
            studio.Shown+=(sender,e)=>studio.BeginInvoke(new Action(()=>{
                try{
                    stage("UI_CHECK");
                    studio.VerifyWorkspace(args[1]);
                    completed=true;
                }catch(Exception error){failure=error;}
                finally{
                    stage("UI_CLOSE");
                    studio.CloseVerification();
                }
            }));
            studio.FormClosed+=(sender,e)=>stage("UI_CLOSED");
            Application.Run(studio);
            stage("UI_DISPOSE");
        }
        stage("UI_EXIT");
        if(failure!=null)throw new InvalidOperationException("VerifyWorkspace",failure);
        if(!completed)throw new InvalidOperationException("UI_INTERRUPTED");
        if(callback!=null)throw new InvalidOperationException("UI_CALLBACK",callback);
        return 0;
    }
    catch(Exception error){Directory.CreateDirectory(args[1]);File.WriteAllText(Path.Combine(args[1],"error.txt"),error.ToString(),Encoding.UTF8);return 1;}
 }if(args.Length==2&&args[0]=="--verify"){try{SelfTest();File.WriteAllText(args[1],"OK: pruebas del proyecto, editor e intercambio.",Encoding.UTF8);return 0;}catch(Exception error){File.WriteAllText(args[1],error.ToString(),Encoding.UTF8);return 1;}}if(args.Length==1&&args[0]=="--install")return Install();if(args.Length==1&&args[0]=="--uninstall")return Uninstall();if(args.Length==2&&args[0]=="--finish-uninstall")return Finish(args[1]);if(args.Length==1&&args[0]=="--self-test"){SelfTest();MessageBox.Show(Locale.T("Comprobaciones superadas."),"WORL-D");return 0;}Application.Run(new Studio(args.Length==1?args[0]:null));return 0;}catch(Exception ex){if(args.Length==1&&args[0]=="--install"){try{File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"instalacion.txt"),ex.ToString(),Encoding.UTF8);}catch(IOException){}catch(UnauthorizedAccessException){}}MessageBox.Show(ex.Message,"WORL-D",MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}}
}
}
