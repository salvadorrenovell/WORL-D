using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using D=System.Collections.Generic.Dictionary<string,object>;
using L=System.Collections.Generic.List<object>;

namespace WorldDesktop {
internal sealed class LibraryProject {
    internal readonly string Path,Title,ProjectId;
    internal readonly string[] Volumes;
    internal LibraryProject(string path,string title,string projectId,IEnumerable<string> volumes=null){
        Volumes=volumes==null?new string[0]:volumes.ToArray();
        Path=NovelLibrary.ProjectPath(path);Title=title;ProjectId=projectId;
    }
}

internal sealed class NovelLibrary {
    internal static readonly string[] States={"Sin clasificar","Planificación","Borrador","Revisión","Terminado","Publicado"};
    readonly D data;
    Dictionary<string,D> paths;
    internal NovelLibrary(D data){this.data=data;}
    Dictionary<string,D> Paths{
        get{
            if(paths==null)paths=Novels.ToDictionary(row=>Value(row,"path"),StringComparer.OrdinalIgnoreCase);
            return paths;
        }
    }
    internal D FindPath(string path){
        D row;return Paths.TryGetValue(path,out row)?row:null;
    }
    internal static NovelLibrary Empty(){return new NovelLibrary(Model.Obj("format",1,"sagas",new L(),"novels",new L()));}
    internal D Data{get{return data;}}
    internal IEnumerable<D> Novels{get{return Model.Rows(data,"novels");}}
    internal IEnumerable<D> Sagas{get{return Model.Rows(data,"sagas");}}
    internal D Novel(string id){return Novels.FirstOrDefault(row=>Value(row,"id")==id);}
    internal D Saga(string id){return Sagas.FirstOrDefault(row=>Value(row,"id")==id);}
    internal static string Value(D row,string field){return Model.S(row,field);}
    internal static bool Flag(D row,string field){object v;return row!=null&&row.TryGetValue(field,out v)&&Object.Equals(true,v);}
    internal static string Label(D novel){
        string label=Value(novel,"label");
        return label!=""?label:Value(novel,"title");
    }
    internal static string ProjectPath(string file){
        if(!Path.IsPathRooted(file)||!String.Equals(Path.GetExtension(file),".world",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Locale.T("La biblioteca admite archivos de proyecto .world."));
        return Path.GetFullPath(file);
    }
    static string Limited(string value,int length){
        value=(value??"").Trim();
        if(value.Length>length)throw new InvalidDataException(Locale.T("Un campo de la biblioteca supera su longitud admitida."));
        return value;
    }
    static string Stamp(){return DateTime.UtcNow.ToString("o",CultureInfo.InvariantCulture);}

    internal D Observe(LibraryProject project,bool opened){
        var entry=FindPath(project.Path);
        if(entry==null){
            entry=Model.Obj("id",Model.Id(),"path",project.Path,"title",Limited(project.Title,1000),"project",project.ProjectId,
                "saga","","label","","author","","tags","","notes","","state",0,"favorite",false,"archived",false,"opened","");
            Model.A(data,"novels").Add(entry);Paths.Add(project.Path,entry);
        }else{
            VerifyIdentity(entry,project);
            if(project.ProjectId!=""){
                entry["project"]=project.ProjectId;
                if(project.Title!="")entry["title"]=Limited(project.Title,1000);
            }
        }
        if(project.ProjectId!="")entry["volumeTitles"]=project.Volumes.Cast<object>().ToList();
        if(opened)entry["opened"]=Stamp();
        return entry;
    }
    static void VerifyIdentity(D entry,LibraryProject project){
        var identity=Value(entry,"project");
        if(identity!=""&&project.ProjectId!=""&&identity!=project.ProjectId)
            throw new InvalidDataException(Locale.T("El archivo corresponde a otra novela. Conserva su ficha o retírala antes de añadir ese archivo."));
    }

    internal void Relink(string id,LibraryProject project){
        var entry=RequireNovel(id);
        VerifyIdentity(entry,project);
        var existing=FindPath(project.Path);
        if(existing!=null&&existing!=entry)
            throw new InvalidDataException(Locale.T("Ese archivo ya está en la biblioteca."));
        Paths.Remove(Value(entry,"path"));
        entry["volumeTitles"]=project.Volumes.Cast<object>().ToList();
        entry["path"]=project.Path;entry["title"]=Limited(project.Title,1000);entry["project"]=project.ProjectId;Paths.Add(project.Path,entry);
    }

    internal D SaveSaga(string id,string name,string description){
        name=Limited(name,120);description=Limited(description,5000);
        if(name=="")throw new InvalidDataException(Locale.T("Escribe el nombre de la saga."));
        if(Sagas.Any(existing=>Value(existing,"id")!=id&&String.Equals(Value(existing,"name"),name,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException(Locale.T("Ya existe una saga con ese nombre."));
        var row=id==""?Model.Obj("id",Model.Id()):RequireSaga(id);
        row["name"]=name;row["description"]=description;
        if(id=="")Model.A(data,"sagas").Add(row);
        return row;
    }
    internal void RemoveSaga(string id){
        var saga=RequireSaga(id);
        foreach(var entry in Volumes(id))entry["saga"]="";
        Model.A(data,"sagas").Remove(saga);
    }
    internal void Assign(string id,string saga){
        var row=RequireNovel(id);
        if(saga!="")RequireSaga(saga);
        if(Value(row,"saga")==saga)return;
        row["saga"]=saga;
        var novels=Model.A(data,"novels");
        novels.Remove(row);novels.Add(row);
    }
    internal void Edit(string id,string label,string author,string tags,string notes,int state,string saga){
        var row=RequireNovel(id);
        row["label"]=Limited(label,250);row["author"]=Limited(author,250);
        row["tags"]=Limited(tags,400);row["notes"]=Limited(notes,10000);
        if(state<0||state>=States.Length)throw Invalid();
        row["state"]=state;
        Assign(id,saga);
    }
    internal IList<D> Volumes(string saga){return Novels.Where(row=>Value(row,"saga")==saga).ToList();}
    internal void MoveVolume(string id,int position){
        var entry=RequireNovel(id);
        var saga=Value(entry,"saga");RequireSaga(saga);
        var volumes=Volumes(saga);
        if(position<1||position>volumes.Count)throw new InvalidDataException(Locale.T("La posición queda fuera del orden de la saga."));
        var anchor=volumes[position-1];
        if(anchor==entry)return;
        var list=Model.A(data,"novels");
        bool after=volumes.IndexOf(anchor)>volumes.IndexOf(entry);
        list.Remove(entry);list.Insert(list.IndexOf(anchor)+(after?1:0),entry);
    }
    internal void Remove(string id){
        var entry=RequireNovel(id);Paths.Remove(Value(entry,"path"));Model.A(data,"novels").Remove(entry);
    }
    internal void Toggle(string id,string flag){
        var row=RequireNovel(id);
        if(flag!="favorite"&&flag!="archived")throw Invalid();
        row[flag]=!Flag(row,flag);
    }
    D RequireNovel(string id){return Novel(id)??Missing();}
    D RequireSaga(string id){return Saga(id)??Missing();}
    static D Missing(){throw new InvalidDataException(Locale.T("El registro ya no está en la biblioteca."));}
    static InvalidDataException Invalid(){return new InvalidDataException(Locale.T("El catálogo de la biblioteca no es válido."));}
    static bool Text(D row,string key,int limit){
        object raw;return row.TryGetValue(key,out raw)&&raw is string&&((string)raw).Length<=limit;
    }

    internal void Validate(){
        object format,sagaList,novelList;
        if(!data.TryGetValue("format",out format)||!Object.Equals(1,format)||
            !data.TryGetValue("sagas",out sagaList)||!(sagaList is L)||!data.TryGetValue("novels",out novelList)||!(novelList is L))
            throw Invalid();
        var sagaIds=new HashSet<string>(StringComparer.Ordinal);
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var novelIds=new HashSet<string>(StringComparer.Ordinal);
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(object item in (L)sagaList){
            var row=item as D;
            if(row==null||!Text(row,"id",80)||!Text(row,"name",120)||!Text(row,"description",5000)||
                Value(row,"id")==""||Value(row,"name")==""||!sagaIds.Add(Value(row,"id"))||!names.Add(Value(row,"name")))throw Invalid();
        }
        foreach(object item in (L)novelList){
            var row=item as D;
            object status,favorite,archive;
            if(row==null||!Text(row,"id",80)||!Text(row,"title",1000)||!Text(row,"project",120)||!Text(row,"path",32767)||
                !Text(row,"saga",80)||!Text(row,"label",250)||!Text(row,"author",250)||!Text(row,"tags",400)||!Text(row,"notes",10000)||
                !Text(row,"opened",60)||!row.TryGetValue("state",out status)||!(status is int)||(int)status<0||(int)status>=States.Length||
                !row.TryGetValue("favorite",out favorite)||!(favorite is bool)||
                !row.TryGetValue("archived",out archive)||!(archive is bool)||
                Value(row,"id")==""||!novelIds.Add(Value(row,"id"))||
                (Value(row,"saga")!=""&&!sagaIds.Contains(Value(row,"saga")))||
                !paths.Add(ProjectPath(Value(row,"path"))))
                throw Invalid();
            Titles(row);
        }
    }

    internal static string[] Titles(D entry){
        object raw;
        if(entry==null||!entry.TryGetValue("volumeTitles",out raw))return new string[0];
        var titles=raw as L;
        if(titles==null||titles.Any(t=>!(t is string)))throw Invalid();
        return titles.Cast<string>().ToArray();
    }
    internal IEnumerable<D> Search(string query,string shelf,string saga){
        var terms=query.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
        var comparer=CultureInfo.CurrentCulture.CompareInfo;
        var names=Sagas.ToDictionary(row=>Value(row,"id"),row=>Value(row,"name"));
        foreach(var novel in Novels){
            bool archived=Flag(novel,"archived");
            if(shelf=="archived"?!archived:archived)continue;
            if(saga!=""&&Value(novel,"saga")!=saga)continue;
            if(shelf=="favorite"&&!Flag(novel,"favorite")||shelf=="recent"&&Value(novel,"opened")==""||
                shelf=="standalone"&&Titles(novel).Length>0||shelf=="series"&&Titles(novel).Length==0)continue;
            if(terms.Length>0){
                string sagaName;names.TryGetValue(Value(novel,"saga"),out sagaName);
                string haystack=String.Join(" ",new[]{Label(novel),Value(novel,"title"),Value(novel,"author"),Value(novel,"tags"),sagaName,String.Join(" ",Titles(novel))});
                if(!terms.All(term=>comparer.IndexOf(haystack,term,CompareOptions.IgnoreCase|CompareOptions.IgnoreNonSpace)>=0))continue;
            }
            yield return novel;
        }
    }
}

internal sealed class NovelLibraryStorage {
    const int MaxBytes=16*1024*1024;
    readonly string file;
    readonly Func<IEnumerable<string>> previous;
    internal string FileName{get{return file;}}
    internal NovelLibraryStorage(string file,Func<IEnumerable<string>> previous){
        this.file=file;this.previous=previous;
    }
    internal static NovelLibraryStorage ForUser(Func<IEnumerable<string>> previous){
        return new NovelLibraryStorage(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WORL-D","Biblioteca","catalogo.json"),previous);
    }
    static NovelLibrary Inspect(string path){
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
            if(stream.Length>MaxBytes)throw new InvalidDataException(Locale.T("El catálogo supera 16 MiB."));
            using(var input=new StreamReader(stream,new UTF8Encoding(false,true))){
                NovelLibrary catalog;
                try{catalog=new NovelLibrary(Model.DecodeObject(input.ReadToEnd()));catalog.Validate();}
                catch(InvalidDataException error){throw Broken(error);}
                catch(ArgumentException error){throw Broken(error);}
                catch(InvalidOperationException error){throw Broken(error);}
                catch(NotSupportedException error){throw Broken(error);}
                return catalog;
            }
        }
    }
    static InvalidDataException Broken(Exception error){
        return new InvalidDataException(Locale.T("No se pudo leer el catálogo de la biblioteca."),error);
    }
    internal NovelLibrary Load(out bool recovered){
        recovered=false;
        if(!File.Exists(file)&&!File.Exists(file+".bak")){
            var migrated=NovelLibrary.Empty();
            int rank=0;
            foreach(string item in previous()){
                try{
                    var entry=migrated.Observe(new LibraryProject(item,Path.GetFileNameWithoutExtension(item),""),false);
                    entry["opened"]=DateTime.UtcNow.AddSeconds(-rank++).ToString("o",CultureInfo.InvariantCulture);
                }catch(ArgumentException){}catch(NotSupportedException){}catch(InvalidDataException){}
            }
            return migrated;
        }
        try{return Inspect(file);}
        catch(FileNotFoundException){if(!File.Exists(file+".bak"))throw;}
        catch(InvalidDataException){if(!File.Exists(file+".bak"))throw;}
        var backup=Inspect(file+".bak");recovered=true;return backup;
    }

    internal NovelLibrary Update(Action<NovelLibrary> edit){
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        using(ProjectStorage.AcquireLease(file)){
            bool recovered;
            var catalog=Load(out recovered);
            edit(catalog);catalog.Validate();
            byte[] bytes=new UTF8Encoding(false).GetBytes(Model.Encode(catalog.Data));
            if(bytes.Length>MaxBytes)throw new InvalidDataException(Locale.T("El catálogo supera 16 MiB."));
            if(recovered&&File.Exists(file))File.Copy(file,file+".rescate-"+Model.Id());
            Model.Atomic(file,path=>File.WriteAllBytes(path,bytes),!recovered&&File.Exists(file));
            return catalog;
        }
    }
}

internal static class LibraryChecks {
    static void Check(bool success,string operation){
        if(!success)throw new InvalidDataException("Biblioteca · "+operation);
    }
    static void Reject(Action operation){
        bool rejected=false;
        try{operation();}catch(InvalidDataException){rejected=true;}
        Check(rejected,"validación de archivo o posición");
    }
    internal static void Run(string folder){
        Directory.CreateDirectory(folder);
        string firstPath=Path.Combine(folder,"El río.world"),nextPath=Path.Combine(folder,"La isla.world");
        string movedPath=Path.Combine(folder,"Río restaurado.world"),copyPath=Path.Combine(folder,"Río copia.world");
        const string firstId="project-one",secondId="project-two";
        string file=Path.Combine(folder,"catalogo.json");
        var store=new NovelLibraryStorage(file,()=>new[]{firstPath,nextPath});
        bool recovered;
        var migrated=store.Load(out recovered);
        Check(!recovered&&migrated.Novels.Count()==2&&
            String.CompareOrdinal(NovelLibrary.Value(migrated.FindPath(firstPath),"opened"),NovelLibrary.Value(migrated.FindPath(nextPath),"opened"))>0,
            "migración y orden de proyectos recientes");
        string saga="",first="",second="";
        store.Update(catalog=>{
            saga=NovelLibrary.Value(catalog.SaveSaga("","El Faro","Una saga de costa"),"id");
            first=NovelLibrary.Value(catalog.Observe(new LibraryProject(firstPath,"El río",firstId),true),"id");
            second=NovelLibrary.Value(catalog.Observe(new LibraryProject(nextPath,"La isla",secondId),true),"id");
            catalog.Edit(first,"","Ana López","histórica, costa","Borrador",2,saga);
            catalog.Assign(second,saga);catalog.MoveVolume(second,1);catalog.Toggle(first,"favorite");
            catalog.Observe(new LibraryProject(copyPath,"El río (copia)",firstId,new[]{"Bruma","Océano"}),false);
            Check(catalog.Search("oceano","series","").Single()==catalog.FindPath(copyPath)&&catalog.Search("","standalone","").Count()==2,
                "búsqueda por título de volumen y distinción entre colección y saga");
            Check(catalog.Novels.Count()==3,"se conserva Guardar como con el mismo identificador interno");
        });
        store.Update(catalog=>{
            var expected=new[]{second,first};
            Check(catalog.Volumes(saga).Select(row=>NovelLibrary.Value(row,"id")).SequenceEqual(expected),"orden de los volúmenes");
            Check(catalog.Search("rio lopez","favorite","").Single()==catalog.Novel(first),"búsqueda por título y autoría");
            Reject(()=>catalog.MoveVolume(first,0));
            Reject(()=>catalog.Relink(first,new LibraryProject(movedPath,"Novela ajena",secondId)));
            Reject(()=>catalog.Relink(first,new LibraryProject(copyPath,"Copia",firstId)));
            catalog.Relink(first,new LibraryProject(movedPath,"El río",firstId));
            Check(catalog.FindPath(firstPath)==null&&catalog.FindPath(movedPath)==catalog.Novel(first),"localización por archivo");
            catalog.Toggle(first,"archived");
            Check(catalog.Search("","archived","").Single()==catalog.Novel(first),"archivo local de novelas");
        });
        byte[] committed=File.ReadAllBytes(file);
        Reject(()=>store.Update(catalog=>catalog.Assign(first,"sagaausente")));
        Check(File.ReadAllBytes(file).SequenceEqual(committed),"una edición rechazada no cambia el catálogo");
        var fresh=store.Load(out recovered);
        Check(!recovered&&NovelLibrary.Flag(fresh.Novel(first),"archived")&&
            NovelLibrary.Value(fresh.Novel(first),"path")==movedPath,"persistencia al volver a abrir");
        File.WriteAllText(file,"{ilegible");
        var backup=store.Load(out recovered);
        Check(recovered&&backup.Saga(saga)!=null&&backup.FindPath(firstPath)!=null,"lectura del respaldo");
        store.Update(catalog=>catalog.RemoveSaga(saga));
        var standalone=store.Load(out recovered);
        Check(!recovered&&!standalone.Sagas.Any()&&standalone.Novels.Count()==3&&
            standalone.Novels.All(row=>NovelLibrary.Value(row,"saga")=="")&&
            Directory.GetFiles(folder,"catalogo.json.rescate-*").Length==1,"disolución de saga y conservación del catálogo dañado");
        Check(Directory.GetFiles(folder,"*.world").Length==0,"el catálogo no cambia archivos de novela");
    }
}

}
