using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.IO.Compression;
using System.Xml.Linq;
using System.Security.Cryptography;
using D = System.Collections.Generic.Dictionary<string,object>;
using L = System.Collections.Generic.List<object>;

namespace WorldDesktop {
internal static class EntityTableViews {
    internal const string StoredKey="entityTableViews";
    internal const string NameColumn="core:name", DescriptionColumn="core:description", StatusColumn="core:status";
    internal static string FieldColumn(D field){return "field:"+Model.S(field,"key");}

    internal static IEnumerable<D> List(D book){
        return book.ContainsKey(StoredKey)?Model.Rows(book,StoredKey):Enumerable.Empty<D>();
    }

    internal static string OpenError(D book,D view){
        string category=Model.S(view,"category");
        if(!Model.A(book,"cats").Cast<L>().Any(type=>(string)type[0]==category))
            return "El tipo «"+category+"» de esta vista ya no está disponible.";
        string range=Model.S(view,"range");
        if(range!=""&&(Model.S(view,"minimum")!=""||Model.S(view,"maximum")!="")&&
            !Model.Schema(book,category).Cast<D>().Any(field=>
                !Model.IsArchived(field)&&Model.S(field,"kind")=="number"&&FieldColumn(field)==range))
            return "El campo numérico del intervalo ya no está disponible. Actualiza la vista con un campo activo.";
        return null;
    }

    internal static D Store(D book,D projection,string name,D existing=null){
        name=(name??"").Trim();
        if(name.Length==0||name.Length>100)throw new InvalidDataException(Locale.T("Escribe un nombre de entre 1 y 100 caracteres."));
        string category=Model.S(projection,"category");
        var stored=List(book);
        if(existing!=null&&(!stored.Contains(existing)||Model.S(existing,"category")!=category))
            throw new InvalidDataException(Locale.T("La vista ya no pertenece al tipo actual."));
        if(stored.Any(view=>view!=existing&&Model.S(view,"category")==category&&
            String.Equals(Model.S(view,"name"),name,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException(Locale.T("Ya existe una vista con ese nombre para este tipo."));
        var updated=existing==null?new D():new D(existing);
        foreach(var pair in projection)updated[pair.Key]=pair.Value;
        updated["id"]=existing==null?Model.Id():Model.S(existing,"id");
        updated["name"]=name;
        ValidateView(updated);
        updated["columns"]=Model.Rows(updated,"columns").Select(column=>(object)new D(column)).ToList();
        var list=Model.A(book,StoredKey);
        if(existing==null)list.Add(updated);
        else list[list.IndexOf(existing)]=updated;
        return updated;
    }

    internal static void Remove(D book,D view){
        if(book.ContainsKey(StoredKey))Model.A(book,StoredKey).Remove(view);
    }

    internal static void ValidateStored(D book){
        if(!book.ContainsKey(StoredKey))return;
        var list=book[StoredKey] as L;
        if(list==null)throw new InvalidDataException(Locale.T("Lista de vistas de Universo inválida."));
        var ids=new HashSet<string>();
        foreach(var item in list){
            var view=item as D;
            ValidateView(view);
            if(!ids.Add(Model.S(view,"id")))throw new InvalidDataException(Locale.T("Identificador de vista de Universo repetido."));
        }
    }

    internal static void ValidateView(D view){
        if(view==null||new[]{"id","name","category","text","range","minimum","maximum","sort","order"}.Any(key=>
            !view.ContainsKey(key)||!(view[key] is string))||Model.S(view,"id")==""||Model.S(view,"category")==""||
            String.IsNullOrWhiteSpace(Model.S(view,"name"))||Model.S(view,"name").Length>100)
            throw new InvalidDataException(Locale.T("Vista de Universo inválida."));
        string sort=Model.S(view,"sort"),order=Model.S(view,"order");
        if(sort==""?order!="":order!="asc"&&order!="desc")
            throw new InvalidDataException(Locale.T("Orden de la vista de Universo inválido."));
        string range=Model.S(view,"range"),minimum=Model.S(view,"minimum"),maximum=Model.S(view,"maximum");
        decimal low=Decimal.MinValue,high=Decimal.MaxValue;
        bool validBounds=(minimum==""||Model.TryFieldNumber(minimum,out low))&&
            (maximum==""||Model.TryFieldNumber(maximum,out high))&&low<=high;
        if(!validBounds||range==""&&(minimum!=""||maximum!=""))
            throw new InvalidDataException(Locale.T("Intervalo de la vista de Universo inválido."));
        var columns=view.ContainsKey("columns")?view["columns"] as L:null;
        var keys=new HashSet<string>();
        if(columns==null)throw new InvalidDataException(Locale.T("Columnas de la vista de Universo inválidas."));
        foreach(var item in columns){
            var column=item as D;object width,visible;
            string key=Model.S(column,"key");
            if(key==""||!keys.Add(key)||!column.TryGetValue("width",out width)||!(width is int)||
                (int)width<1||(int)width>32768||!column.TryGetValue("visible",out visible)||!(visible is bool))
                throw new InvalidDataException(Locale.T("Columna de la vista de Universo inválida."));
        }
    }
}

internal static class FieldRules {
    internal static D Of(D field){
        object stored;
        return field!=null&&field.TryGetValue("rules",out stored)?stored as D:null;
    }

    internal static bool Required(D field){
        var rules=Of(field);
        object value;
        return rules!=null&&rules.TryGetValue("required",out value)&&Object.Equals(value,true);
    }
    internal static string Initial(D field,D values,bool fresh){
        string key=Model.S(field,"key");
        return fresh&&!values.ContainsKey(key)?Model.S(Of(field),"default"):Model.S(values,key);
    }

    internal static string CheckLimits(D field,string value,bool required){
        if(String.IsNullOrWhiteSpace(value))return required&&Required(field)?"Completa el campo obligatorio.":null;
        var rules=Of(field);
        if(rules==null)return null;
        string kind=Model.S(field,"kind");
        if(kind=="short"||kind=="long"){
            int maximum;
            if(Int32.TryParse(Model.S(rules,"maxLength"),out maximum)&&value.Length>maximum)
                return "El texto admite hasta "+maximum+" caracteres.";
        }
        if(kind=="number"){
            decimal number,limit;
            if(Model.TryFieldNumber(value,out number)){
                if(Model.TryFieldNumber(Model.S(rules,"min"),out limit)&&number<limit)return "El mínimo es "+Model.S(rules,"min")+".";
                if(Model.TryFieldNumber(Model.S(rules,"max"),out limit)&&number>limit)return "El máximo es "+Model.S(rules,"max")+".";
            }
        }
        return null;
    }

    internal static void ValidateDefinition(D field){
        if(!field.ContainsKey("rules"))return;
        var rules=Of(field);
        if(rules==null)throw new InvalidDataException(Locale.T("Las reglas del campo deben ser un objeto."));
        object required;
        if(rules.TryGetValue("required",out required)&&!(required is bool))
            throw new InvalidDataException(Locale.T("La obligatoriedad del campo no es válida."));
        foreach(string key in new[]{"default","min","max","maxLength"}){
            object value;
            if(rules.TryGetValue(key,out value)&&!(value is string))
                throw new InvalidDataException(Locale.T("Uno de los parámetros del campo no es texto."));
        }
        string kind=Model.S(field,"kind");
        string min=Model.S(rules,"min"),max=Model.S(rules,"max"),length=Model.S(rules,"maxLength");
        decimal low=Decimal.MinValue,high=Decimal.MaxValue;int count;
        if((min!=""||max!="")&&(kind!="number"||
            min!=""&&!Model.TryFieldNumber(min,out low)||max!=""&&!Model.TryFieldNumber(max,out high)||low>high))
            throw new InvalidDataException(Locale.T("Revisa el intervalo numérico."));
        if(length!=""&&((kind!="short"&&kind!="long")||!Int32.TryParse(length,out count)||count<1))
            throw new InvalidDataException(Locale.T("La longitud máxima debe ser un entero positivo en un campo de texto."));
    }

    internal static string Validate(D field,D record,string value,Dictionary<string,D> entries,bool required){
        if(required&&Required(field)&&String.IsNullOrWhiteSpace(value))return "Completa el campo obligatorio.";
        return FieldMigration.ValidateValue(field,record,value,entries);
    }
}

internal sealed class FieldBatch {
    internal sealed class Change {
        internal readonly D Record;
        internal readonly bool HadValue;
        internal readonly object Previous;
        internal readonly string PreviousTarget;
        internal Change(D record,bool hadValue,object previous,string previousTarget){
            Record=record;HadValue=hadValue;Previous=previous;PreviousTarget=previousTarget;
        }
    }

    readonly D book;
    string category;
    readonly string key,kind;
    readonly List<Change> changes=new List<Change>();
    bool applied;
    internal readonly string Value;
    internal IEnumerable<Change> Changes {get{return changes;}}
    internal int Count {get{return changes.Count;}}
    internal D Field {get{return Model.Schema(book,category).Cast<D>().FirstOrDefault(candidate=>Model.S(candidate,"key")==key);}}
    internal string Category {get{return category;}}
    internal static bool Supports(D field){
        if(Model.IsArchived(field))return false;
        switch(Model.S(field,"kind")){
            case "short":case "long":case "number":case "choice":case "ref":return true;
            default:return false;
        }
    }

    // A null candidate clears the key. An existing empty value is still recorded for undo.
    internal FieldBatch(D book,string category,D field,IEnumerable<D> targets,string value){
        this.book=book;this.category=category;Value=value;
        key=Model.S(field,"key");kind=Model.S(field,"kind");
        var records=targets.Distinct().ToList();
        var members=new HashSet<D>(Model.Rows(book,"entries"));
        var index=kind=="ref"?members.ToDictionary(record=>Model.S(record,"id"),StringComparer.Ordinal):null;
        ValidateCandidate(members,records);
        foreach(var record in records){
            if(!members.Contains(record)||Model.S(record,"cat")!=category)
                throw new InvalidDataException(Locale.T("La selección contiene una ficha que ya no pertenece al tipo."));
            object previous;
            bool hadValue=Model.Fields(record).TryGetValue(key,out previous);
            if(hadValue!=(value!=null)||hadValue&&!Object.Equals(previous,value)){
                string target=kind=="ref"?Model.S(Model.Fields(record),key):"";
                D previousRecord;
                bool valid=target!=""&&index.TryGetValue(target,out previousRecord)&&FieldMigration.AcceptsReference(field,record,previousRecord);
                changes.Add(new Change(record,hadValue,previous,valid?target:""));
            }
        }
    }

    void ValidateCandidate(HashSet<D> members,IEnumerable<D> targets){
        var field=Field;
        if(!Supports(field)||Model.S(field,"kind")!=kind)
            throw new InvalidDataException(Locale.T("El campo ya no está disponible para edición por lotes."));
        if(Value!=null&&String.IsNullOrWhiteSpace(Value))throw new InvalidDataException(Locale.T("Escribe un valor o elige quitarlo."));
        var index=kind=="ref"?members.ToDictionary(record=>Model.S(record,"id"),StringComparer.Ordinal):null;
        foreach(var record in targets){
            string error=FieldRules.Validate(field,record,Value,index,true);
            if(error!=null)throw new InvalidDataException(error);
        }
    }

    internal void Apply(){Write(false);}
    internal void Undo(){Write(true);}
    internal void CheckUndo(){ValidateWrite(true);}
    internal void RenameCategory(string previous,string current){if(category==previous)category=current;}

    void ValidateWrite(bool undo){
        if(undo!=applied)throw new InvalidOperationException(Locale.T("La operación ya está en ese estado."));
        var members=new HashSet<D>(Model.Rows(book,"entries"));
        if(!undo)ValidateCandidate(members,changes.Select(change=>change.Record));
        else if(Model.S(Field,"kind")!=kind)
            throw new InvalidDataException(Locale.T("El campo cambió desde la edición por lotes."));
        var references=undo&&kind=="ref"?members.ToDictionary(record=>Model.S(record,"id"),StringComparer.Ordinal):null;
        foreach(var change in changes){
            if(!members.Contains(change.Record)||Model.S(change.Record,"cat")!=category)
                throw new InvalidDataException(Locale.T("Una ficha cambió de tipo o ya no existe."));
            object current;
            bool present=Model.Fields(change.Record).TryGetValue(key,out current);
            if(present!=(undo?Value!=null:change.HadValue)||present&&!Object.Equals(current,undo?Value:change.Previous))
                throw new InvalidDataException(Locale.T("Una de las fichas cambió desde la operación. Se han conservado todos sus valores."));
            D target;
            if(undo&&change.PreviousTarget!=""&&
                (!references.TryGetValue(change.PreviousTarget,out target)||!FieldMigration.AcceptsReference(Field,change.Record,target)))
                throw new InvalidDataException(Locale.T("Ya no está disponible una ficha a la que apuntaba un valor original del lote."));
        }
    }

    void Write(bool undo){
        ValidateWrite(undo);
        foreach(var change in changes){
            var data=Model.Fields(change.Record);
            if(undo?change.HadValue:Value!=null)data[key]=undo?change.Previous:Value;
            else data.Remove(key);
        }
        applied=!undo;
    }
}

internal sealed class FieldMigration {
    internal const string StoredKey="fieldMigrations";
    static readonly string[] ContractKeys={"kind","choices","target","rules"};

    internal sealed class Change {
        internal readonly D Record,Before,After;
        internal readonly object Original;
        internal readonly bool HadOriginal;
        internal object Result;
        internal bool HasResult;
        internal string Problem;
        internal Change(D record,D before,D after,object original,bool hadOriginal=true){
            Record=record;Before=before;After=after;Original=original;HadOriginal=hadOriginal;
        }
    }

    internal sealed class MergeRow {
        internal readonly Change Source,Destination,Incoming;
        internal readonly bool CanKeep;
        internal MergeRow(Change source,Change destination,Change incoming,bool canKeep){
            Source=source;Destination=destination;Incoming=incoming;CanKeep=canKeep;
        }
        internal string JoinedText(){
            string current=Destination.Original as string,incoming=Incoming.Result as string;
            return Model.S(Destination.After,"kind")=="long"&&CanKeep&&Incoming.Problem==null&&
                !String.IsNullOrEmpty(current)&&!String.IsNullOrEmpty(incoming)&&current!=incoming?
                current+"\r\n\r\n"+incoming:null;
        }
    }

    readonly D book;
    readonly L schema,proposed;
    readonly string schemaSnapshot;
    readonly Dictionary<string,D> entries;
    readonly List<D> conversions=new List<D>();
    readonly List<Change> changes=new List<Change>();
    readonly List<MergeRow> mergeRows=new List<MergeRow>();
    internal readonly string Category;
    internal IEnumerable<D> Conversions {get{return conversions;}}
    internal IEnumerable<Change> Changes {get{return changes;}}
    internal IEnumerable<MergeRow> MergeRows {get{return mergeRows;}}
    internal bool IsConversion {get{return conversions.Count>0;}}
    internal static bool HasUndo(D book){return book!=null&&book.ContainsKey(StoredKey)&&Model.A(book,StoredKey).Count>0;}
    internal static D Last(D book){return HasUndo(book)?(D)Model.A(book,StoredKey).Last():null;}
    internal static bool Supports(string kind){return new[]{"short","long","number","choice","ref"}.Contains(kind);}

    internal FieldMigration(D book,string category,L proposed):this(book,category,proposed,null,null){}

    FieldMigration(D book,string category,L proposed,D source,D destination){
        this.book=book;Category=category;this.proposed=proposed;
        schema=Model.Schema(book,category);
        var beforeByKey=schema.Cast<D>().ToDictionary(field=>Model.S(field,"key"),StringComparer.Ordinal);
        foreach(D after in proposed){
            string key=Model.S(after,"key");
            D before;
            if(!beforeByKey.TryGetValue(key,out before))continue;
            bool archive=source==before,scoped=destination==before;
            if(archive||scoped||RequiresConversion(before,after))
                conversions.Add(Model.Obj("key",key,"before",before,"after",after,"archive",archive,"scoped",scoped));
        }
        var proposedKeys=new HashSet<string>(proposed.Cast<D>().Select(field=>Model.S(field,"key")),StringComparer.Ordinal);
        foreach(D removed in schema.Cast<D>().Where(field=>!proposedKeys.Contains(Model.S(field,"key"))))
            conversions.Add(Model.Obj("key",Model.S(removed,"key"),"before",removed,"after",removed,"removed",true));
        if(!IsConversion)return;
        schemaSnapshot=Model.Encode(Model.Obj("schema",schema));
        entries=Model.Rows(book,"entries").ToDictionary(record=>Model.S(record,"id"),StringComparer.Ordinal);
        var records=entries.Values.Where(record=>Model.S(record,"cat")==category).ToArray();
        if(source!=null){
            PrepareMerge(records,source,destination);
            return;
        }
        foreach(var conversion in conversions){
            var before=(D)conversion["before"];var after=(D)conversion["after"];
            string key=Model.S(conversion,"key");
            foreach(var record in records){
                object original;
                if(!Model.Fields(record).TryGetValue(key,out original))continue;
                var change=new Change(record,before,after,original);
                if(!Flag(conversion,"removed"))Suggest(change);
                changes.Add(change);
            }
        }
    }

    internal static FieldMigration Delete(D book,string category,D field){
        var schema=Model.Schema(book,category);
        if(!schema.Contains(field)||!Supports(Model.S(field,"kind")))
            throw new InvalidDataException(Locale.T("Elige un campo existente y compatible."));
        var proposed=new L(schema);
        proposed.Remove(field);
        return new FieldMigration(book,category,proposed);
    }

    internal static FieldMigration Merge(D book,string category,D source,D destination){
        var schema=Model.Schema(book,category);
        if(!schema.Contains(source)||!schema.Contains(destination)||source==destination||
            Model.IsArchived(source)||Model.IsArchived(destination)||
            !Supports(Model.S(source,"kind"))||!Supports(Model.S(destination,"kind")))
            throw new InvalidDataException(Locale.T("Elige dos campos activos y distintos del mismo tipo de ficha."));
        var archived=new D(source);archived["archived"]=true;
        var proposed=new L(schema);
        proposed[proposed.IndexOf(source)]=archived;
        return new FieldMigration(book,category,proposed,source,destination);
    }

    void PrepareMerge(IEnumerable<D> records,D source,D destination){
        var archive=(D)conversions.Single(field=>Flag(field,"archive"))["after"];
        string sourceKey=Model.S(source,"key"),destinationKey=Model.S(destination,"key");
        foreach(var record in records){
            var data=Model.Fields(record);object incoming,existing;
            if(!data.TryGetValue(sourceKey,out incoming))continue;
            bool hadDestination=data.TryGetValue(destinationKey,out existing);
            var removed=new Change(record,source,archive,incoming);
            var target=new Change(record,destination,destination,existing,hadDestination);
            var transfer=new Change(record,source,destination,incoming);
            Suggest(transfer);
            bool canKeep=CheckRaw(destination,record,existing,entries)==null;
            var row=new MergeRow(removed,target,transfer,canKeep);
            if(canKeep&&(!HasContent(incoming)||SameMergeValue(destination,existing,transfer)))
                KeepDestination(row);
            else if(!HasContent(existing)&&transfer.Problem==null)
                UseIncoming(row);
            else
                target.Problem=transfer.Problem??(canKeep?"Los dos campos contienen valores distintos.":"El valor de destino requiere una sustitución.");
            mergeRows.Add(row);
            changes.Add(removed);changes.Add(target);
        }
    }

    static bool HasContent(object value){return value!=null&&!Object.Equals(value,"");}
    static bool Flag(D record,string key){object value;return record.TryGetValue(key,out value)&&Object.Equals(value,true);}

    static bool SameMergeValue(D field,object existing,Change incoming){
        if(incoming.Problem!=null)return false;
        if(Object.Equals(existing,incoming.Result))return true;
        decimal previous,converted;
        return Model.S(field,"kind")=="number"&&HasContent(existing)&&incoming.Result is string&&
            Model.TryFieldNumber(Convert.ToString(existing,System.Globalization.CultureInfo.InvariantCulture),out previous)&&
            Model.TryFieldNumber((string)incoming.Result,out converted)&&previous==converted;
    }

    internal void KeepDestination(MergeRow row){
        if(!row.CanKeep)throw new InvalidDataException(Locale.T("El valor de destino requiere una sustitución."));
        row.Destination.HasResult=row.Destination.HadOriginal;
        row.Destination.Result=row.Destination.Original;
        row.Destination.Problem=null;
    }

    internal void UseIncoming(MergeRow row){
        if(row.Incoming.Problem!=null)throw new InvalidDataException(row.Incoming.Problem);
        row.Destination.HasResult=row.Incoming.HasResult;
        row.Destination.Result=row.Incoming.Result;
        row.Destination.Problem=null;
    }

    static IEnumerable<string> Choices(D field){
        return field.ContainsKey("choices")?Model.A(field,"choices").Cast<string>():Enumerable.Empty<string>();
    }

    static bool RequiresConversion(D before,D after){
        string kind=Model.S(after,"kind");
        return Model.S(before,"kind")!=kind||
            kind=="choice"&&!new HashSet<string>(Choices(after),StringComparer.Ordinal).SetEquals(Choices(before))||
            kind=="ref"&&Model.S(before,"target")!=Model.S(after,"target");
    }

    internal static bool AcceptsReference(D field,D record,D target){
        return target!=null&&target!=record&&(Model.S(field,"target")=="*"||Model.S(target,"cat")==Model.S(field,"target"));
    }

    internal static string ValidateValue(D field,D record,string value,Dictionary<string,D> entries){
        if(String.IsNullOrWhiteSpace(value))return null;
        string limits=FieldRules.CheckLimits(field,value,false);
        if(limits!=null)return limits;
        switch(Model.S(field,"kind")){
            case "short":return value.IndexOfAny(new[]{'\r','\n'})<0?null:"El texto breve admite una sola línea.";
            case "long":return null;
            case "number":
                decimal number;
                return Model.TryFieldNumber(value,out number)?null:"Escribe un número sin separador de miles.";
            case "choice":
                return Choices(field).Contains(value,StringComparer.Ordinal)?null:"El valor no está entre las opciones del campo.";
            case "ref":
                D target;
                return entries.TryGetValue(value,out target)&&AcceptsReference(field,record,target)?null:"Elige otra ficha de un tipo permitido.";
            default:return "El formato de destino no está disponible.";
        }
    }

    static string CheckRaw(D field,D record,object value,Dictionary<string,D> entries){
        if(value==null)return null;
        if(!(value is IConvertible))return "El dato requiere una sustitución manual.";
        return ValidateValue(field,record,Convert.ToString(value,System.Globalization.CultureInfo.InvariantCulture),entries);
    }

    void Suggest(Change change){
        if(change.Original==null||Object.Equals(change.Original,"")){
            change.HasResult=true;change.Result=change.Original;return;
        }
        if(!(change.Original is IConvertible)){
            change.Problem="El dato original requiere una sustitución manual.";return;
        }
        string value=Convert.ToString(change.Original,System.Globalization.CultureInfo.InvariantCulture);
        string next=Model.S(change.After,"kind");
        if(Model.S(change.Before,"kind")=="ref"&&next!="ref"){
            D oldTarget;
            if(next=="number"||!entries.TryGetValue(value,out oldTarget)){
                change.Problem="La referencia original requiere un valor de sustitución.";return;
            }
            value=Model.Name(oldTarget);
            if(String.IsNullOrWhiteSpace(value)){
                change.Problem="La ficha de destino carece de nombre. Elige un valor de sustitución.";return;
            }
        }
        change.Problem=ValidateValue(change.After,change.Record,value,entries);
        if(change.Problem!=null)return;
        change.HasResult=true;change.Result=value;
    }

    internal void Resolve(Change change,string value){
        if(value!=null&&String.IsNullOrWhiteSpace(value))throw new InvalidDataException(Locale.T("Escribe un valor o elige dejar el campo vacío."));
        string problem=ValidateValue(change.After,change.Record,value,entries);
        if(problem!=null)throw new InvalidDataException(problem);
        change.HasResult=value!=null;change.Result=value;change.Problem=null;
    }

    static D Contract(D field){
        var contract=new D();
        foreach(string key in ContractKeys){
            object value;
            if(field.TryGetValue(key,out value))contract[key]=value is L?(object)new L((L)value):value is D?new D((D)value):value;
        }
        return contract;
    }

    internal void Apply(){
        if(changes.Any(change=>change.Problem!=null))throw new InvalidDataException(Locale.T("Resuelve todos los valores pendientes."));
        var current=Model.Rows(book,"entries").ToDictionary(record=>Model.S(record,"id"),StringComparer.Ordinal);
        var records=current.Values.Where(record=>Model.S(record,"cat")==Category).ToArray();
        var members=new HashSet<D>(records);
        if(!IsConversion||Model.Schema(book,Category)!=schema||Model.Encode(Model.Obj("schema",schema))!=schemaSnapshot||
            changes.Any(change=>!members.Contains(change.Record)))
            throw new InvalidDataException(Locale.T("La estructura o las fichas han cambiado. Repite la revisión."));
        var grouped=changes.ToLookup(change=>Model.S(change.Before,"key"),StringComparer.Ordinal);
        var patches=new L();
        foreach(var conversion in conversions){
            string key=Model.S(conversion,"key");var before=(D)conversion["before"];var after=(D)conversion["after"];
            bool scoped=Flag(conversion,"scoped"),archive=Flag(conversion,"archive");
            var snapshots=new L();
            var staged=grouped[key].ToDictionary(change=>change.Record);
            IEnumerable<D> affected=scoped?staged.Keys.AsEnumerable():records;
            foreach(var record in affected){
                Change change;object value;
                bool reviewed=staged.TryGetValue(record,out change);
                bool present=Model.Fields(record).TryGetValue(key,out value);
                if(present!=(reviewed&&change.HadOriginal)||present&&!Object.Equals(change.Original,value))
                    throw new InvalidDataException(Locale.T("Uno de los valores ha cambiado desde la revisión."));
                if(!reviewed)continue;
                if(change.HasResult&&CheckRaw(after,record,change.Result,current)!=null)
                    throw new InvalidDataException(Locale.T("Uno de los valores de destino ya no es válido."));
                if(scoped&&present==change.HasResult&&(!present||Object.Equals(value,change.Result)))continue;
                var snapshot=Model.Obj("id",Model.S(record,"id"));
                if(change.HadOriginal)snapshot["original"]=change.Original;
                if(change.HasResult)snapshot["result"]=change.Result;
                D oldTarget;
                string originalId=Model.S(snapshot,"original");
                if(Model.S(before,"kind")=="ref"&&current.TryGetValue(originalId,out oldTarget)&&AcceptsReference(before,record,oldTarget))
                    snapshot["originalReference"]=true;
                snapshots.Add(snapshot);
            }
            if(scoped&&snapshots.Count==0)continue;
            var patch=Model.Obj("key",key,"label",Model.S(after,"label"),"before",Contract(before),"after",Contract(after),"values",snapshots);
            if(scoped)patch["scoped"]=true;
            if(archive){
                patch["archive"]=true;
                if(before.ContainsKey("archived"))patch["originalArchive"]=before["archived"];
            }
            if(Flag(conversion,"removed")){
                patch["removed"]=true;
                patch["definition"]=before;
                patch["position"]=schema.IndexOf(before);
            }
            patches.Add(patch);
        }
        var saved=Model.Obj("category",Category,"fields",patches);
        if(conversions.Any(conversion=>Flag(conversion,"archive")))saved["operation"]="merge";
        bool removedField=conversions.Any(conversion=>Flag(conversion,"removed"));
        if(removedField)saved["operation"]="delete";
        ValidateMigration(saved);
        if(removedField)saved=Model.DecodeObject(Model.Encode(saved));
        var history=Model.A(book,StoredKey);
        foreach(var change in changes){
            var values=Model.Fields(change.Record);string key=Model.S(change.Before,"key");
            if(change.HasResult)values[key]=change.Result;
            else values.Remove(key);
        }
        schema.Clear();schema.AddRange(proposed);
        history.Add(saved);
    }

    internal static void Undo(D book){
        var saved=Last(book);
        if(saved==null)throw new InvalidDataException(Locale.T("No hay un cambio de campos guardado para deshacer."));
        string category=Model.S(saved,"category");
        var entries=Model.Rows(book,"entries").ToDictionary(record=>Model.S(record,"id"),StringComparer.Ordinal);
        var records=entries.Values.Where(record=>Model.S(record,"cat")==category).ToArray();
        if(!Model.A(book,"cats").Cast<L>().Any(type=>(string)type[0]==category))
            throw new InvalidDataException(Locale.T("El tipo de ficha original ya no existe."));
        var schema=Model.Schema(book,category);
        var fields=schema.Cast<D>().ToDictionary(field=>Model.S(field,"key"),StringComparer.Ordinal);
        var patches=Model.Rows(saved,"fields").ToArray();
        foreach(var patch in patches){
            string key=Model.S(patch,"key");
            D field;
            bool exists=fields.TryGetValue(key,out field);
            if(Flag(patch,"removed")?exists:!exists||Model.Encode(Contract(field))!=Model.Encode(Contract((D)patch["after"]))||
                Flag(patch,"archive")&&!Model.IsArchived(field))
                throw new InvalidDataException(Locale.F("El campo «{0}» cambió después de la operación.", Model.S(patch,"label")));
            var snapshots=Model.Rows(patch,"values").ToDictionary(row=>Model.S(row,"id"),StringComparer.Ordinal);
            foreach(var id in snapshots.Keys){
                D record;
                if(!entries.TryGetValue(id,out record)||Model.S(record,"cat")!=category)
                    throw new InvalidDataException(Locale.T("Una de las fichas afectadas cambió de tipo o ya no existe."));
            }
            IEnumerable<D> affected=Flag(patch,"scoped")?snapshots.Keys.Select(id=>entries[id]):records;
            foreach(var record in affected){
                D previous;object current,expected=null;
                bool recorded=snapshots.TryGetValue(Model.S(record,"id"),out previous);
                bool present=Model.Fields(record).TryGetValue(key,out current);
                if(present!=(recorded&&previous.TryGetValue("result",out expected))||present&&!Object.Equals(current,expected))
                    throw new InvalidDataException(Locale.T("Una ficha tiene un valor posterior a la operación. Se conserva el estado actual."));
                D target;
                if(recorded&&previous.ContainsKey("originalReference")&&Object.Equals(previous["originalReference"],true)&&
                    (!entries.TryGetValue(Model.S(previous,"original"),out target)||!AcceptsReference((D)patch["before"],record,target)))
                    throw new InvalidDataException(Locale.T("El destino original de una referencia ya no está disponible."));
            }
        }
        foreach(var patch in patches){
            string key=Model.S(patch,"key");
            if(Flag(patch,"removed")){
                schema.Insert(Math.Min((int)patch["position"],schema.Count),patch["definition"]);
            }else{
                var field=fields[key];var before=(D)patch["before"];
                foreach(string part in ContractKeys){
                    object value;
                    if(before.TryGetValue(part,out value))field[part]=value;
                    else field.Remove(part);
                }
                if(Flag(patch,"archive")){
                    object archived;
                    if(patch.TryGetValue("originalArchive",out archived))field["archived"]=archived;
                    else field.Remove("archived");
                }
            }
            foreach(var row in Model.Rows(patch,"values")){
                var data=Model.Fields(entries[Model.S(row,"id")]);object original;
                if(row.TryGetValue("original",out original))data[key]=original;
                else data.Remove(key);
            }
        }
        var history=Model.A(book,StoredKey);
        history.RemoveAt(history.Count-1);
        if(history.Count==0)book.Remove(StoredKey);
    }

    internal static void ValidateStored(D book){
        if(!book.ContainsKey(StoredKey))return;
        var history=book[StoredKey] as L;
        if(history==null)throw new InvalidDataException(Locale.T("Historial de conversiones de campos inválido."));
        foreach(var item in history)ValidateMigration(item as D);
    }

    static void ValidateMigration(D saved){
        var patches=saved!=null&&saved.ContainsKey("fields")?saved["fields"] as L:null;
        if(Model.S(saved,"category")==""||patches==null||patches.Count==0)
            throw new InvalidDataException(Locale.T("Registro de conversión de campos inválido."));
        var fields=new HashSet<string>(StringComparer.Ordinal);
        foreach(var item in patches){
            var patch=item as D;string key=Model.S(patch,"key");
            if(key==""||!fields.Add(key))throw new InvalidDataException(Locale.T("Campo duplicado o ausente en la conversión guardada."));
            if(new[]{"scoped","archive","removed"}.Any(flag=>patch.ContainsKey(flag)&&!(patch[flag] is bool))||
                new[]{"scoped","archive","removed"}.Count(flag=>Flag(patch,flag))>1)
                throw new InvalidDataException(Locale.T("Operación de campos guardada inválida."));
            if(Flag(patch,"removed")){
                var definition=patch.ContainsKey("definition")?patch["definition"] as D:null;
                if(Model.S(definition,"key")!=key||Model.S(definition,"label")==""||!Supports(Model.S(definition,"kind"))||
                    !patch.ContainsKey("position")||!(patch["position"] is int)||(int)patch["position"]<0)
                    throw new InvalidDataException(Locale.T("Definición de campo eliminado inválida."));
            }
            foreach(string state in new[]{"before","after"}){
                var contract=patch.ContainsKey(state)?patch[state] as D:null;
                if(!Supports(Model.S(contract,"kind"))||contract.ContainsKey("choices")&&
                    (!(contract["choices"] is L)||((L)contract["choices"]).Any(choice=>!(choice is string))))
                    throw new InvalidDataException(Locale.T("Formato inválido en la conversión guardada."));
            }
            var rows=patch.ContainsKey("values")?patch["values"] as L:null;
            var ids=new HashSet<string>(StringComparer.Ordinal);
            if(rows==null||rows.Any(value=>{
                var row=value as D;string id=Model.S(row,"id");
                return id==""||!ids.Add(id)||!row.ContainsKey("original")&&(!Flag(patch,"scoped")||!row.ContainsKey("result"))||
                    row.ContainsKey("result")&&row["result"]!=null&&!(row["result"] is string)||
                    row.ContainsKey("originalReference")&&!(row["originalReference"] is bool);
            }))throw new InvalidDataException(Locale.T("Valores inválidos en la conversión guardada."));
        }
    }
}

internal static class InteractorTypes {
    const string MetadataKey="interactorTypeMetadata", RemovedKey="removedInteractorTypes";

    internal sealed class Impact {
        internal readonly int Entries,References,Views,History;
        internal Impact(int entries,int references,int views,int history){
            Entries=entries;References=references;Views=views;History=history;
        }
        internal bool CanDelete{get{return Entries==0&&References==0&&History==0;}}
    }

    sealed class RenamePlan {
        internal readonly List<Action> Apply=new List<Action>(),Revert=new List<Action>();
        internal int Entries,Fields,Views,History;
        readonly string oldName,newName;

        internal RenamePlan(string oldName,string newName){this.oldName=oldName;this.newName=newName;}

        internal bool Record(D row,string key){
            if(row==null||Model.S(row,key)!=oldName)return false;
            Add(row,key,newName,oldName);
            return true;
        }

        internal bool Reference(D field){
            return Model.S(field,"kind")=="ref"&&Model.S(field,"target")!="*"&&Record(field,"target");
        }

        internal bool SerializedReference(D binding){
            string raw=Model.S(binding,"contract");
            var contract=Model.DecodeObject(raw);
            if(Model.S(contract,"kind")!="ref"||Model.S(contract,"target")=="*"||Model.S(contract,"target")!=oldName)return false;
            if(oldName==newName)return true;
            contract["target"]=newName;
            Add(binding,"contract",Model.Encode(contract),raw);
            return true;
        }

        void Add(D row,string key,string replacement,string previous){
            if(replacement==previous)return;
            Apply.Add(()=>row[key]=replacement);
            Revert.Add(()=>row[key]=previous);
        }
    }

    static string Name(L type){return (string)type[0];}
    static L Types(D book){return Model.A(book,"cats");}
    static L Find(D book,string name){return Types(book).Cast<L>().FirstOrDefault(type=>Name(type)==name);}
    static D Metadata(D book){
        return book.ContainsKey(MetadataKey)?(D)book[MetadataKey]:new D();
    }
    static D StoredState(D book,string name){
        object raw;
        return book.ContainsKey(MetadataKey)&&((D)book[MetadataKey]).TryGetValue(name,out raw)?(D)raw:null;
    }
    static D State(D book,string name){
        var stored=StoredState(book,name);
        if(stored!=null)return stored;
        string seed=Model.S(book,"id")+"\0"+name;
        string id;
        using(var sha=SHA256.Create())id=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(seed)),0,16).Replace("-","").ToLowerInvariant();
        return Model.Obj("id",id,"role",name,"archived",false);
    }
    static IEnumerable<D> Rows(D record,string key){
        return record.ContainsKey(key)?Model.Rows(record,key):Enumerable.Empty<D>();
    }
    static D Child(D row,string key){return row.ContainsKey(key)?row[key] as D:null;}

    internal static string Id(D book,string name){return Model.S(State(book,name),"id");}
    internal static string Role(D book,string name){
        var stored=StoredState(book,name);
        return stored==null?name:Model.S(stored,"role");
    }
    internal static bool IsArchived(D book,string name){return Model.IsArchived(StoredState(book,name));}
    internal static IEnumerable<string> Active(D book){
        return Types(book).Cast<L>().Select(Name).Where(name=>!IsArchived(book,name));
    }
    internal static string LastDeletedName(D book){
        var last=Rows(book,RemovedKey).LastOrDefault();
        return last==null?"":Name((L)last["definition"]);
    }
    static L RequireType(D book,string name){
        var type=Find(book,name);
        if(type==null)throw new InvalidDataException(Locale.T("El tipo de interactor ya no está disponible."));
        return type;
    }
    static void CheckName(D book,string name,L except=null,bool allowWildcard=false){
        if(name==""||name=="*"&&!allowWildcard||Types(book).Cast<L>().Any(type=>type!=except&&
            String.Equals(Name(type),name,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException(Locale.T("Introduce un nombre de tipo único. «*» se reserva para las referencias a cualquier tipo."));
    }

    internal static void Add(D book,L definition){
        string name=Name(definition);
        CheckName(book,name);
        Model.ValidateSchema(definition);
        var meta=new D(Metadata(book));
        meta.Add(name,Model.Obj("id",Model.Id(),"role",name,"archived",false));
        var projected=new D(book);
        projected["cats"]=new L(Types(book)){definition};projected[MetadataKey]=meta;
        ProjectStorage.CheckSize(projected);
        book["cats"]=projected["cats"];
        book[MetadataKey]=meta;
    }

    internal static void SetArchived(D book,string name,bool archived){
        RequireType(book,name);
        var state=new D(State(book,name));
        state["archived"]=archived;
        var meta=new D(Metadata(book));
        meta[name]=state;
        var projected=new D(book);
        projected[MetadataKey]=meta;
        ProjectStorage.CheckSize(projected);
        book[MetadataKey]=meta;
    }

    static RenamePlan References(D book,string oldName,string newName,L type){
        var plan=new RenamePlan(oldName,newName);
        foreach(var entry in Model.Rows(book,"entries"))if(plan.Record(entry,"cat"))plan.Entries++;
        foreach(L category in Types(book)){
            foreach(D field in (L)category[4])
                if(plan.Reference(field)&&category!=type)plan.Fields++;
        }
        foreach(var view in EntityTableViews.List(book))if(plan.Record(view,"category"))plan.Views++;
        foreach(var record in Rows(book,FieldMigration.StoredKey)){
            bool changed=plan.Record(record,"category");
            foreach(var patch in Model.Rows(record,"fields")){
                foreach(string key in new[]{"before","after","definition"})
                    if(plan.Reference(Child(patch,key)))changed=true;
            }
            if(changed)plan.History++;
        }
        foreach(var record in Rows(book,EntryDeletion.Journal)){
            bool changed=plan.Record(Child(record,"entry"),"cat");
            foreach(string collection in new[]{"changes","required","bindings"})
                foreach(var patch in Model.Rows(record,collection))if(plan.Record(patch,"category"))changed=true;
            foreach(var binding in Model.Rows(record,"bindings"))if(plan.SerializedReference(binding))changed=true;
            if(changed)plan.History++;
        }
        foreach(var record in Rows(book,RemovedKey)){
            var removed=(L)record["definition"];
            if(Name(removed)==oldName)continue; // Its references to itself belong to the deleted identity.
            bool changed=false;
            foreach(D field in (L)removed[4])if(plan.Reference(field))changed=true;
            if(changed)plan.History++;
        }
        return plan;
    }

    internal static Impact Describe(D book,string name){
        var plan=References(book,name,name,RequireType(book,name));
        return new Impact(plan.Entries,plan.Fields,plan.Views,plan.History);
    }

    internal static void Rename(D book,string name,string next){
        next=next.Trim();
        var type=RequireType(book,name);
        if(next==name)return;
        CheckName(book,next,type);
        var orphan=References(book,next,next,null);
        if(orphan.Entries!=0||orphan.Fields!=0||orphan.Views!=0||orphan.History!=0)
            throw new InvalidDataException(Locale.T("Ese nombre ya aparece en referencias a un tipo ausente. Usa otro nombre para evitar unir tipos distintos."));
        var edits=References(book,name,next,type);
        var meta=new D(Metadata(book));
        meta.Remove(name);meta.Add(next,State(book,name));
        var projected=new D(book);
        projected[MetadataKey]=meta;
        type[0]=next;
        try{
            foreach(var change in edits.Apply)change();
            ProjectStorage.CheckSize(projected);
        }catch{
            type[0]=name;
            foreach(var undo in edits.Revert)undo();
            throw;
        }
        book[MetadataKey]=meta;
    }

    internal static void Delete(D book,string name){
        var definition=RequireType(book,name);
        if(!Describe(book,name).CanDelete)
            throw new InvalidDataException(Locale.T("El tipo todavía tiene fichas, referencias de otros tipos o cambios recuperables."));
        var views=EntityTableViews.List(book).Select((view,index)=>Model.Obj("view",view,"position",index)).ToArray();
        var selected=views.Where(row=>Model.S((D)row["view"],"category")==name).Cast<object>().ToList();
        var remainingViews=views.Where(row=>Model.S((D)row["view"],"category")!=name).Select(row=>row["view"]).ToList();
        var definitions=new L(Types(book));definitions.Remove(definition);
        var meta=new D(Metadata(book));meta.Remove(name);
        var removal=Model.DecodeObject(Model.Encode(Model.Obj("definition",definition,"state",State(book,name),
            "position",Types(book).IndexOf(definition),"views",selected)));
        var previous=Rows(book,RemovedKey).Cast<object>().ToList();previous.Add(removal);
        var projected=new D(book);
        projected["cats"]=definitions;projected[MetadataKey]=meta;projected[RemovedKey]=previous;
        if(selected.Count>0)projected[EntityTableViews.StoredKey]=remainingViews;
        ProjectStorage.CheckSize(projected);
        book["cats"]=definitions;book[MetadataKey]=meta;book[RemovedKey]=previous;
        if(selected.Count>0)book[EntityTableViews.StoredKey]=remainingViews;
    }

    internal static string Restore(D book){
        var previous=Rows(book,RemovedKey).ToList();
        if(previous.Count==0)throw new InvalidDataException(Locale.T("No hay ningún tipo eliminado para recuperar."));
        var last=previous[previous.Count-1];
        var definition=(L)last["definition"];
        string name=Name(definition);
        CheckName(book,name,allowWildcard:true);
        var restored=new L(Types(book));
        restored.Insert(Math.Min((int)last["position"],restored.Count),definition);
        var state=(D)last["state"];
        var meta=new D(Metadata(book));meta.Add(name,state);
        var views=EntityTableViews.List(book).Cast<object>().ToList();
        foreach(var row in Model.Rows(last,"views").OrderBy(item=>(int)item["position"])){
            var layout=(D)row["view"];
            if(views.Cast<D>().Any(item=>Model.S(item,"id")==Model.S(layout,"id")||Model.S(item,"category")==name&&
                String.Equals(Model.S(item,"name"),Model.S(layout,"name"),StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException(Locale.T("Una vista guardada ya usa el nombre o la identidad de una vista que se recuperaría."));
            views.Insert(Math.Min((int)row["position"],views.Count),layout);
        }
        previous.RemoveAt(previous.Count-1);
        var projected=new D(book);
        projected["cats"]=restored;projected[MetadataKey]=meta;
        if(views.Count>0)projected[EntityTableViews.StoredKey]=views;
        if(previous.Count==0)projected.Remove(RemovedKey);
        else projected[RemovedKey]=previous.Cast<object>().ToList();
        ProjectStorage.CheckSize(projected);
        book["cats"]=restored;book[MetadataKey]=meta;
        if(views.Count>0)book[EntityTableViews.StoredKey]=views;
        if(previous.Count==0)book.Remove(RemovedKey);
        else book[RemovedKey]=projected[RemovedKey];
        return name;
    }

    internal static void ValidateStored(D book){
        var names=new HashSet<string>(Types(book).Cast<L>().Select(Name),StringComparer.Ordinal);
        var meta=book.ContainsKey(MetadataKey)?book[MetadataKey] as D:new D();
        if(meta==null||meta.Any(pair=>!names.Contains(pair.Key)||!ValidState(pair.Value as D)))
            throw new InvalidDataException(Locale.T("Metadatos de tipos de interactor inválidos."));
        var ids=new HashSet<string>(StringComparer.Ordinal);
        if(names.Any(name=>!ids.Add(Id(book,name))))throw new InvalidDataException(Locale.T("Identidad de tipo de interactor repetida."));
        if(!book.ContainsKey(RemovedKey))return;
        var removed=book[RemovedKey] as L;
        if(removed==null)throw new InvalidDataException(Locale.T("Historial de tipos de interactor inválido."));
        foreach(var value in removed){
            var record=value as D;
            var state=record==null?null:Child(record,"state");
            var definition=record!=null&&record.ContainsKey("definition")?record["definition"] as L:null;
            if(definition==null||definition.Count<5||!(definition[0] is string)||Name(definition)==""||!(definition[4] is L)||
                !ValidState(state)||!ids.Add(Model.S(state,"id"))||!Position(record)||
                !record.ContainsKey("views")||!(record["views"] is L))
                throw new InvalidDataException(Locale.T("Tipo eliminado inválido."));
            Model.ValidateSchema(definition);
            var viewIds=new HashSet<string>(StringComparer.Ordinal);
            foreach(var row in (L)record["views"]){
                var item=row as D;
                var layout=item==null?null:Child(item,"view");
                if(!Position(item)||Model.S(layout,"category")!=Name(definition)||!viewIds.Add(Model.S(layout,"id")))
                    throw new InvalidDataException(Locale.T("Vista recuperable del tipo eliminado inválida."));
                EntityTableViews.ValidateView(layout);
            }
        }
    }

    static bool ValidState(D state){
        Guid id;
        return state!=null&&Guid.TryParseExact(Model.S(state,"id"),"N",out id)&&state.ContainsKey("role")&&state["role"] is string&&
            state.ContainsKey("archived")&&state["archived"] is bool;
    }
    static bool Position(D location){
        object value;
        return location!=null&&location.TryGetValue("position",out value)&&value is int&&(int)value>=0;
    }
}

internal static class Model {
 public static D Obj(params object[] pairs){var d=new D();for(int i=0;i<pairs.Length;i+=2)d[(string)pairs[i]]=pairs[i+1];return d;}
 public static string Id(){return Guid.NewGuid().ToString("N");}
 public static string S(D d,string k){object o;return d!=null&&d.TryGetValue(k,out o)&&o!=null?Convert.ToString(o,System.Globalization.CultureInfo.InvariantCulture):"";}
 public static L A(D d,string k){object o;if(!d.TryGetValue(k,out o)){o=new L();d[k]=o;}if(!(o is L))throw new InvalidDataException(Locale.F("Lista inválida: {0}", k));return (L)o;}
 public static IEnumerable<D> Rows(D d,string k){return A(d,k).Cast<D>();}
 public static D Fields(D d){if(!d.ContainsKey("fields"))d["fields"]=new D();return (D)d["fields"];}
 public static object Normalize(object o){if(o is D)return ((D)o).ToDictionary(k=>k.Key,k=>Normalize(k.Value));if(o is object[]||o is ArrayList)return ((IEnumerable)o).Cast<object>().Select(Normalize).ToList();return o;}
 static JavaScriptSerializer Serializer(){return new JavaScriptSerializer{MaxJsonLength=134217728,RecursionLimit=100};}
 public static string Encode(D d){return Serializer().Serialize(d);}
 static void Require(bool condition,string location){
    if(!condition)throw new InvalidDataException(Locale.F("Estructura de proyecto inválida: {0}.", location));
 }
 static void CheckRows(D owner,string key,string location){
    if(!owner.ContainsKey(key))return;
    Require(owner[key] is L&&((L)owner[key]).All(v=>v is D),location+" / "+key);
 }
 static void CheckStrings(D owner,string key,string location){
    if(!owner.ContainsKey(key))return;
    Require(owner[key] is L&&((L)owner[key]).All(v=>v is string),location+" / "+key);
 }
 internal static D DecodeObject(string json){
    var value=Normalize(Serializer().DeserializeObject(json)) as D;
    Require(value!=null,"objeto");
    return value;
 }
 public static D Read(string json){var book=DecodeObject(json);Validate(book);return book;}
 internal static void Validate(D book){
    if(S(book,"version")=="2"&&book.ContainsKey("volumes")){SagaDocument.Read(book);return;}
    int version;
    if(Int32.TryParse(S(book,"version"),out version)&&version>1)
        throw new ProjectVersionException(S(book,"version"));
    Require(book!=null&&S(book,"version")=="1"&&book.ContainsKey("name")&&book["name"] is string,"cabecera");
    var ids=new HashSet<string>();
    foreach(string key in new[]{"chapters","entries","events"}){
        Require(book.ContainsKey(key),key);CheckRows(book,key,"novela");
        foreach(var row in Rows(book,key)){
            string id=S(row,"id");Require(id!=""&&ids.Add(id),key+" / identificador vacío o repetido");
        }
    }
    NarrativeGraph.ValidateStored(book);
    RelationConstraints.ValidateStored(book);
    Continuity.ValidateRules(book);
    EntityTableViews.ValidateStored(book);
    FieldMigration.ValidateStored(book);
    EntryDeletion.ValidateStored(book);
    ManuscriptReplacement.ValidateStored(book);
    Draft.Validate(book);
    ChapterOutline.ValidateStored(book);
    StoryBoardSettings.ValidateStored(book);
    foreach(var item in Rows(book,"events")){
        CheckStrings(item,"participants","acontecimiento "+Name(item));
        Continuity.ValidateStates(item);
    }
    CheckRows(book,"paragraphStyles","novela");
    foreach(var chapter in Rows(book,"chapters")){
        string location="capítulo "+S(chapter,"title");CheckStrings(chapter,"roles",location);Footnotes.Validate(chapter);
        foreach(var key in new[]{"revisions","comments","proposals",WordFloating.Key})CheckRows(chapter,key,location);
        if(chapter.ContainsKey("revisions"))foreach(var revision in Rows(chapter,"revisions")){
            CheckStrings(revision,"roles",location+" / versión");Footnotes.Validate(revision);
        }
    }
    Require(book.ContainsKey("cats")&&book["cats"] is L,"tipos de ficha");
    var typeNames=new HashSet<string>(StringComparer.Ordinal);
    foreach(var raw in A(book,"cats")){
        var type=raw as L;
        Require(type!=null&&type.Count>0&&type[0] is string&&((string)type[0]).Length>0&&typeNames.Add((string)type[0]),"tipo de ficha");
        while(type.Count<4)type.Add("");
        if(type.Count==4)type.Add(Catalog.Schema((string)type[0]));
        ValidateSchema(type);
    }
    InteractorTypes.ValidateStored(book);
    foreach(var entry in Rows(book,"entries"))ValidateEntry(entry);
 }
 internal static void ValidateSchema(L type){
    Require(type[4] is L,"campos de "+type[0]);var keys=new HashSet<string>();
    foreach(var item in (L)type[4]){
        var field=item as D;
        Require(field!=null&&S(field,"key")!=""&&keys.Add(S(field,"key"))&&S(field,"label")!="","campo de "+type[0]);
        CheckStrings(field,"choices","campo "+S(field,"label"));
        FieldRules.ValidateDefinition(field);
    }
 }
 internal static void ValidateEntry(D entry){
    string location="ficha "+Name(entry);
    Require(!entry.ContainsKey("fields")||entry["fields"] is D,location+" / datos");
    CheckStrings(entry,"links",location);CheckStrings(entry,"chapters",location);
    Fields(entry);A(entry,"links");A(entry,"chapters");
 }
 public static D New(string title){return Obj("version",1,"id",Id(),"name",title,"active","","universeRevision",1,"chapters",new L(),"entries",new L(),"events",new L(),"cats",Catalog.All());}
 public static D Chapter(string title,string act){return Obj("id",Id(),"title",title,"act",act,"state","Borrador","goal",1500,"html","","note","","revisions",new L(),"comments",new L());}
 internal static bool IsArchived(D record){
    return String.Equals(S(record,"archived"),"true",StringComparison.OrdinalIgnoreCase);
 }
 internal static D CopyEntry(D record){
    var copy=DecodeObject(Encode(record));
    copy["id"]=Id();
    copy.Remove("archived");
    return copy;
 }
 internal static bool TryFieldNumber(string value,out decimal number){
    const System.Globalization.NumberStyles symbols=System.Globalization.NumberStyles.AllowLeadingSign |
        System.Globalization.NumberStyles.AllowDecimalPoint;
    return Decimal.TryParse(value.Trim().Replace(',','.'),symbols,System.Globalization.CultureInfo.InvariantCulture,out number);
 }
 public static D Entry(string title,string type){return Obj("id",Id(),"name",title,"cat",type,"desc","","fields",new D(),"links",new L(),"chapters",new L());}
 public static string Plain(string html){
    string value=Regex.Replace(html??"",@"<(br\s*/?|/p|/div|/li|/h[1-6]|/tr)>","\n",RegexOptions.IgnoreCase);
    value=WebUtility.HtmlDecode(Regex.Replace(value,"<[^>]*>",""));
    // Html() serializes one closing paragraph per logical line, including empty lines.
    if(value.EndsWith("\n",StringComparison.Ordinal)&&Regex.IsMatch(html??"",@"</(?:p|div|li|h[1-6]|tr)>$",RegexOptions.IgnoreCase))
        return value.Substring(0,value.Length-1);
    return value;
 }
 public static string Html(string s){return String.Join("",Regex.Split(s,"\r\n|\r|\n").Select(x=>"<p>"+WebUtility.HtmlEncode(x)+"</p>"));}
 public static string Hash(string file){using(var sha=SHA256.Create())using(var f=File.OpenRead(file))return BitConverter.ToString(sha.ComputeHash(f));}
 internal static bool ReplacePreservingOriginal(string source,string destination,string backup=null,Action<string,string,string> replace=null){
    // ReplaceFile can move the old name before it reports a failure. Always give
    // it a unique rescue path so a failed replacement can put the old name back.
    string rescue=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination)),".wd-rescue-"+Id()+".tmp");
    try{
        if(replace==null)File.Replace(source,destination,rescue);
        else replace(source,destination,rescue);
    }
    catch(Exception failure){
        if(!(failure is IOException)&&!(failure is UnauthorizedAccessException))throw;
        if(!File.Exists(destination)&&File.Exists(rescue)){
            try{File.Move(rescue,destination);}
            catch(Exception restore){
                if(!(restore is IOException)&&!(restore is UnauthorizedAccessException))throw;
                throw new IOException(Locale.F("Windows no pudo restaurar el nombre original. El archivo previo se conserva en «{0}».", rescue),
                    new AggregateException(failure,restore));
            }
        }
        throw;
    }
    if(backup==null){
        try{File.Delete(rescue);}catch(IOException){}catch(UnauthorizedAccessException){}
        return true;
    }
    try{
        if(File.Exists(backup))ReplacePreservingOriginal(rescue,backup);
        else File.Move(rescue,backup);
    }catch(Exception failure){
        if(!(failure is IOException)&&!(failure is UnauthorizedAccessException))throw;
        System.Diagnostics.Trace.TraceWarning("Guardado confirmado. Copia anterior conservada en «{0}». {1}",rescue,failure.Message);
        return false;
    }
    return true;
 }
 public static bool Atomic(string dest,Action<string> write,bool backup,Action beforeCommit=null,bool? replace=null){
    var temp=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dest)),".wd-"+Id()+".tmp");
    try{
        write(temp);
        using(var handle=new FileStream(temp,FileMode.Open,FileAccess.Write,FileShare.None))handle.Flush(true);
        if(beforeCommit!=null)beforeCommit();
        if(replace??File.Exists(dest))return ReplacePreservingOriginal(temp,dest,backup?dest+ProjectStorage.BackupSuffix:null);
        File.Move(temp,dest);
        return true;
    }finally{
        try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
 }
 public static string Save(D project,string path,bool backup){
    string expected=ProjectStorage.HashIfPresent(path);
    bool rotate=false;
    if(expected!=null){
        D prior;string digest,reason;
        bool readable=ProjectStorage.TryLoad(path,out prior,out digest,out reason,true);
        if(readable&&digest!=expected)throw new ProjectConflictException();
        rotate=backup&&readable;
    }
    return ProjectStorage.Commit(project,path,expected,rotate);
 }
 public static D LoadSnapshot(string path,out string digest){return ProjectStorage.Load(path,out digest);}
 public static D Load(string path){string digest;return LoadSnapshot(path,out digest);}
 public static IEnumerable<D> AllNodes(D d){return Rows(d,"chapters").Concat(Rows(d,"entries"));}
 public static string Name(D d){return d.ContainsKey("name")?S(d,"name"):S(d,"title");}
 public static L Schema(D p,string type){var c=A(p,"cats").Cast<L>().FirstOrDefault(t=>(string)t[0]==type);return c==null?new L():(L)c[4];}
 public static bool Related(D book,D a,D b){
    return a!=b&&new NarrativeGraph(book).Incident(S(a,"id"),EdgeDirection.Both).Any(edge=>edge.Other(S(a,"id"))==S(b,"id"));
 }
 public static void Docx(D d,string path){XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";var body=new XElement(w+"body");var notes=new WordFootnotes(w);var images=new WordImages();var revisions=new WordRevisions(w);int i=0;foreach(var c in Rows(d,"chapters")){bool scene=S(c,"kind")=="Escena";
        if(scene&&S(d,"sceneHead")=="Separador"){if(i++>0)body.Add(new XElement(w+"p",new XElement(w+"pPr",new XElement(w+"jc",new XAttribute(w+"val","center"))),new XElement(w+"r",new XElement(w+"t",S(d,"separator")))));}
        else if(scene&&S(d,"sceneHead")=="Sin título")i++;
        else{var prop=new XElement(w+"pPr");if(i++>0)prop.Add(new XElement(w+"pageBreakBefore"));if(S(d,"headingCentered")=="1")prop.Add(new XElement(w+"jc",new XAttribute(w+"val","center")));prop.Add(new XElement(w+"outlineLvl",new XAttribute(w+"val",0)));body.Add(new XElement(w+"p",prop,new XElement(w+"r",new XElement(w+"rPr",new XElement(w+"b"),new XElement(w+"sz",new XAttribute(w+"val",2*BookPage.HeadingSize(d,18)))),new XElement(w+"t",S(c,"title")))));}
        RichDocument.Append(body,c,w,d,notes,images,revisions);}
 var geometry=new BookPage(d);
 XNamespace rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
 body.Add(new XElement(w+"sectPr",new XElement(w+"headerReference",new XAttribute(w+"type","default"),new XAttribute(rel+"id","header")),
 new XElement(w+"footerReference",new XAttribute(w+"type","default"),new XAttribute(rel+"id","footer")),new XElement(w+"pgSz",new XAttribute(w+"w",BookPage.Twips(geometry.Width)),new XAttribute(w+"h",BookPage.Twips(geometry.Height))),
 new XElement(w+"pgMar",new XAttribute(w+"top",BookPage.Twips(geometry.Top)),new XAttribute(w+"bottom",BookPage.Twips(geometry.Bottom)),
 new XAttribute(w+"left",BookPage.Twips(geometry.Left)),new XAttribute(w+"right",BookPage.Twips(geometry.Right)),
 new XAttribute(w+"header",BookPage.Twips(geometry.Top/2-2)),new XAttribute(w+"footer",BookPage.Twips(geometry.Bottom/2-2)),new XAttribute(w+"gutter",0)),
 new XElement(w+"pgNumType",new XAttribute(w+"fmt",geometry.NumberFormat),new XAttribute(w+"start",geometry.FirstNumber))));Atomic(path,tmp=>{using(var z=new ZipArchive(new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None),ZipArchiveMode.Create,false)){Zip(z,"[Content_Types].xml","<Types xmlns='http://schemas.openxmlformats.org/package/2006/content-types'><Default Extension='rels' ContentType='application/vnd.openxmlformats-package.relationships+xml'/>"+
 (images.Any?"<Default Extension='png' ContentType='image/png'/>":"")+"<Override PartName='/word/header1.xml' ContentType='application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml'/><Override PartName='/word/footer1.xml' ContentType='application/vnd.openxmlformats-officedocument.wordprocessingml.footer+xml'/><Override PartName='/word/styles.xml' ContentType='application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml'/><Override PartName='/word/numbering.xml' ContentType='application/vnd.openxmlformats-officedocument.wordprocessingml.numbering+xml'/><Override PartName='/word/document.xml' ContentType='application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml'/>"+
 (notes.Any?"<Override PartName='/word/footnotes.xml' ContentType='"+Footnotes.ContentType+"'/>":"")+"</Types>");Zip(z,"_rels/.rels","<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='rId1' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument' Target='word/document.xml'/></Relationships>");Zip(z,"word/_rels/document.xml.rels","<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='header' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/header' Target='header1.xml'/><Relationship Id='footer' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/footer' Target='footer1.xml'/><Relationship Id='styles' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles' Target='styles.xml'/><Relationship Id='list' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/numbering' Target='numbering.xml'/>"+
 (notes.Any?"<Relationship Id='footnotes' Type='"+Footnotes.Relationship+"' Target='footnotes.xml'/>":"")+images.Relationships()+"</Relationships>");Zip(z,"word/header1.xml",new XElement(w+"hdr",new XElement(w+"p", FolioStyle(w,geometry.HeaderAlign), new XElement(w+"r",new XElement(w+"t",new XAttribute(XNamespace.Xml+"space","preserve"),BookPage.HeaderText(d))))).ToString());
 var footer=new XElement(w+"p",FolioStyle(w,geometry.FooterAlign));
 string caption=S(d,"pageFooter");
 if(caption!="")footer.Add(new XElement(w+"r",new XElement(w+"t",new XAttribute(XNamespace.Xml+"space","preserve"),
    caption+(BookPage.ShowPageNumbers(d)?"   ·   ":""))));
 if(BookPage.ShowPageNumbers(d))footer.Add(new XElement(w+"fldSimple",new XAttribute(w+"instr"," PAGE "),new XElement(w+"r",new XElement(w+"t",geometry.Number(1)))));
 if(notes.Any)Zip(z,"word/footnotes.xml",notes.Root.ToString());
 images.Write(z);
 Zip(z,"word/footer1.xml",new XElement(w+"ftr",footer).ToString());
 Zip(z,"word/styles.xml",WordStyles.Build(d).ToString());Zip(z,"word/numbering.xml",RichDocument.Numbering(w).ToString());Zip(z,"word/document.xml",new XElement(w+"document",new XAttribute(XNamespace.Xmlns+"w",w.NamespaceName),body).ToString());}},false);}
 static XElement FolioStyle(XNamespace w,string align){
    return new XElement(w+"pPr",new XElement(w+"spacing",new XAttribute(w+"before",0),new XAttribute(w+"after",0)),
        new XElement(w+"jc",new XAttribute(w+"val",align)),new XElement(w+"rPr",new XElement(w+"sz",new XAttribute(w+"val",18))));
 }
 static void Zip(ZipArchive z,string name,string text){using(var writer=new StreamWriter(z.CreateEntry(name).Open(),new UTF8Encoding(false)))writer.Write(text);}
}
internal static class Catalog{
 static readonly string[] data={
 "Personajes;Identidad:Nombre completo|Alias|Edad|Procedencia|Ocupación|Papel narrativo;Caracterización:Apariencia|Voz y registro|Hábitos|Valores|Contradicciones;Psicología:Objetivo|Conflicto|Motivación profunda|Necesidad interna|Miedo|Secreto|Qué está en juego;Trayectoria:Pasado|Punto de partida|Decisión decisiva|Evolución|Estado final;Vínculos:Facción principal@Facciones|Habilidad distintiva@Habilidades|Lugar de origen@Lugares",
 "Lugares;Identidad:Otros nombres|Tipo de lugar|Ubicación|Escala|Lugar mayor@Lugares;Entorno:Geografía|Clima|Rutas y accesos|Arquitectura|Atmósfera|Sonidos y olores;Sociedad:Habitantes|Costumbres|Autoridad|Facción dominante@Facciones|Recurso clave@Recursos;Narrativa:Historia|Suceso transformador|Peligros|Secreto|Función en la historia|Cambios durante la novela",
 "Objetos;Identidad:Otros nombres|Clase|Aspecto|Materiales|Dimensiones|Rasgos identificativos;Procedencia:Origen|Creador|Propietarios anteriores|Propietario actual@Personajes|Ubicación actual@Lugares;Funcionamiento:Usos|Condiciones de uso|Limitaciones|Coste de utilización|Rareza|Estado;Narrativa:Función en la historia|Valor simbólico|Quién lo busca|Primera aparición|Cambio de manos|Destino final",
 "Tramas;Planteamiento:Premisa|Tipo de trama|Tema|Pregunta dramática|Protagonista@Personajes|Fuerza opositora|Qué está en juego;Desarrollo:Detonante|Objetivo|Obstáculos|Decisión irreversible|Giro|Punto medio|Crisis;Desenlace:Clímax|Resolución|Consecuencias|Hilos abiertos;Continuidad:Subtrama@Tramas|Anticipaciones|Información del lector|Orden de revelación",
 "Relaciones;Vínculo:Naturaleza del vínculo|Primer extremo@*|Segundo extremo@*|Origen|Equilibrio de poder|Tensión|Evolución|Ruptura","Organizaciones;Institución:Propósito|Historia fundacional|Sede@Lugares|Valores|Estructura|Liderazgo@Personajes|Admisión|Recursos|Rituales|Rivalidades|Conflicto interno","Motivaciones;Impulso:Quién la sostiene@*|Deseo consciente|Necesidad subyacente|Origen|Detonante|Contradicción|Precio aceptable","Facciones;Poder:Ideología|Liderazgo@Personajes|Territorio@Lugares|Base social|Recursos|Tácticas|Alianzas|Rivales|Fisuras internas","Recursos;Disponibilidad:Clase|Procedencia@Lugares|Controlado por@*|Obtención|Abundancia|Distribución|Usos|Coste|Escasez","Argumentos;Desarrollo:Proposición central|Pregunta temática|Perspectiva que la defiende@*|Contrapunto|Secuencia causal|Prueba narrativa|Desenlace previsto|Trama asociada@Tramas","Habilidades;Capacidad:Disciplina|Quién la domina@*|Aprendizaje|Condiciones de uso|Alcance|Límites|Coste|Nivel de dominio|Evolución","Lenguas;Idioma:Comunidad|Fonología|Gramática|Escritura|Registros|Léxico","Creencias;Cosmovisión:Doctrina|Origen|Ritos|Autoridades|Disidencias","Pistas;Investigación:Indicio|Lugar del hallazgo@Lugares|Descubridor@Personajes|Interpretación inicial|Significado real|Revelación","Tecnologías;Diseño:Principio|Desarrollador@*|Aplicaciones|Limitaciones|Fallo crítico"};
 public static L All(){return data.Select(x=>(object)new L{x.Split(';')[0],"Layers","8fa9ce","",Schema(x.Split(';')[0])}).ToList();}
 public static L Schema(string n){var result=new L();var spec=data.FirstOrDefault(x=>x.StartsWith(n+";",StringComparison.Ordinal));if(spec==null)return result;foreach(var g in spec.Split(';').Skip(1)){var split=g.Split(':');foreach(var s in split[1].Split('|')){var t=s.Split('@');result.Add(Model.Obj("key",t[0],"label",t[0],"group",split[0],"kind",t.Length==1?"long":"ref","target",t.Length==1?"*":t[1],"choices",new L()));}}return result;}
}
}

namespace WorldDesktop {
internal static class RichDocument {
    static XElement Value(XNamespace w,string tag,object value){
        return new XElement(w+tag,new XAttribute(w+"val",value));
    }
    public static XElement Numbering(XNamespace w){
        var level=new XElement(w+"lvl",new XAttribute(w+"ilvl",0),
            Value(w,"start",1),Value(w,"numFmt","bullet"),Value(w,"lvlText","•"),
            Value(w,"lvlJc","left"),new XElement(w+"pPr",new XElement(w+"ind",new XAttribute(w+"left",720),new XAttribute(w+"hanging",360))));
        return new XElement(w+"numbering",new XElement(w+"abstractNum",new XAttribute(w+"abstractNumId",0),level),
            new XElement(w+"num",new XAttribute(w+"numId",1),Value(w,"abstractNumId",0)));
    }
    internal static void LoadChapter(RichTextBox box,D chapter){
        string rtf=Model.S(chapter,"nativeRtf");
        if(rtf.StartsWith(@"{\rtf",StringComparison.Ordinal)){box.Rtf=rtf;return;}
        box.Text=Model.Plain(Model.S(chapter,"html"));
    }
    public static void Append(XElement body,D chapter,XNamespace w,D book,WordFootnotes notes,WordImages images,WordRevisions revisions=null){
        using(var box=new RichTextBox{MaxLength=Int32.MaxValue,DetectUrls=false,Font=new Font("Georgia",13)}){
            LoadChapter(box,chapter);
            string content=ImagePositions.Text(box);int start=0,index=0,markerIndex=0;
            var markers=Footnotes.Positions(chapter,content);
            var pictures=CheckPictures(box,chapter,content);int pictureIndex=0;
            var floats=revisions==null?new Dictionary<int,D>():WordFloating.Positions(chapter,box,content,pictures);
            var changes=revisions==null?new List<Tuple<int,D>>():WordRevisions.Positions(chapter,content);
            int nextChange=0;
            var styles=book.ContainsKey("paragraphStyles")?Model.Rows(book,"paragraphStyles").Select(x=>Model.S(x,"name")).ToList():new List<string>();
            var roles=chapter.ContainsKey("roles")?Model.A(chapter,"roles"):new L();
            Action<XElement,int,int,bool> writeParagraph=(parent,from,end,inCell)=>{
                int startPosition=from;
                box.Select(startPosition,Math.Min(1,end-startPosition));
                var props=new XElement(w+"pPr");
                if(!inCell&&index<roles.Count){int n=styles.IndexOf(Convert.ToString(roles[index]));if(n>=0)props.Add(Value(w,"pStyle","WD"+n));}
                var metrics=NativeType.ReadParagraph(box);
                if(!inCell&&startPosition>0&&NativeType.HasPageBreak(metrics))props.Add(new XElement(w+"pageBreakBefore"));
                if(box.SelectionBullet)props.Add(new XElement(w+"numPr",Value(w,"ilvl",0),Value(w,"numId",1)));
                int rule=metrics.Rule;
                long line=rule==0?240:rule==1?360:rule==2?480:rule==5?12L*metrics.Line:metrics.Line;
                var spacing=new XElement(w+"spacing",new XAttribute(w+"before",Math.Max(0,metrics.Before)),new XAttribute(w+"after",Math.Max(0,metrics.After)));
                if(line>0){spacing.Add(new XAttribute(w+"line",line));spacing.Add(new XAttribute(w+"lineRule",rule==3?"atLeast":rule==4?"exact":"auto"));}
                props.Add(spacing);
                int hanging=metrics.Offset;
                if(metrics.Start!=0||metrics.Right!=0||hanging!=0){
                    var ind=new XElement(w+"ind",new XAttribute(w+"left",metrics.Start+hanging),new XAttribute(w+"right",metrics.Right));
                    if(hanging!=0)ind.Add(new XAttribute(w+(hanging>0?"hanging":"firstLine"),Math.Abs((long)hanging)));
                    props.Add(ind);
                }
                var align=metrics.Align;
                props.Add(Value(w,"jc",align==3?"center":align==2?"right":align==4?"both":"left"));
                var para=new XElement(w+"p",props);parent.Add(para);
                int cursor=startPosition;
                Action<int> before=until=>{
                    while(markerIndex<markers.Count&&markers[markerIndex].Item1<=until){
                        var marker=markers[markerIndex++];
                        if(marker.Item1>cursor)AppendContent(para,w,box,content,cursor,marker.Item1,pictures,ref pictureIndex,images,floats);
                        para.Add(notes.AddReference(Model.S(marker.Item2,"body")));cursor=Math.Max(cursor,marker.Item1);
                    }
                    if(until>cursor)AppendContent(para,w,box,content,cursor,until,pictures,ref pictureIndex,images,floats);
                    cursor=until;
                };
                while(nextChange<changes.Count&&changes[nextChange].Item1<=end){
                    var change=changes[nextChange++];
                    int position=change.Item1,length=Model.S(change.Item2,"before").Length;
                    if(position<cursor||position+length>end)
                        throw new InvalidDataException(Locale.T("Una propuesta atraviesa una división de párrafo o celda."));
                    before(position);
                    if(markerIndex<markers.Count&&markers[markerIndex].Item1<position+length)
                        throw new InvalidDataException(Locale.T("Una propuesta abarca una llamada a nota al pie. Revísala antes de exportar."));
                    revisions.Emit(para,change.Item2,deleted=>AppendRange(deleted,w,box,content,position,length));
                    cursor=position+length;
                }
                before(end);
            };
            var tableRows=ManuscriptTables.Rows(content);
            int nextRow=0;
            while(start<=content.Length){
                if(nextRow<tableRows.Count&&start==tableRows[nextRow].Start){
                    int first=nextRow;
                    do{
                        var row=tableRows[nextRow++];
                        for(int i=row.Start;i<row.End;i++)if(content[i]=='\n')index++;
                        start=row.End;
                    }while(nextRow<tableRows.Count&&tableRows[nextRow].Start==start);
                    body.Add(ManuscriptTables.WriteWord(w,box,book,tableRows.GetRange(first,nextRow-first),(cell,from,until)=>{
                        int cursor=from;
                        while(cursor<=until){
                            int end=content.IndexOf('\n',cursor,until-cursor);
                            if(end<0)end=until;
                            writeParagraph(cell,cursor,end,true);
                            if(end==until)break;
                            cursor=end+1;
                        }
                    }));
                    if(start==content.Length)break;
                    continue;
                }
                int endOfParagraph=content.IndexOf('\n',start);
                if(endOfParagraph<0)endOfParagraph=content.Length;
                if(nextRow<tableRows.Count&&tableRows[nextRow].Start<endOfParagraph)
                    throw new InvalidDataException(Locale.T("La tabla interrumpe un párrafo del manuscrito."));
                writeParagraph(body,start,endOfParagraph,false);
                index++;
                if(endOfParagraph==content.Length)break;
                start=endOfParagraph+1;
            }
            if(nextChange!=changes.Count)throw new InvalidDataException(Locale.T("Quedaron propuestas fuera de un párrafo exportable."));
        }
    }
    static int[] CheckPictures(RichTextBox box,D chapter,string content){
        string rtf=Model.S(chapter,"nativeRtf");
        if(content.IndexOf(ManuscriptImage.Marker)<0&&rtf.IndexOf(@"\pict",StringComparison.Ordinal)<0&&rtf.IndexOf(@"\object",StringComparison.Ordinal)<0)
            return new int[0];
        var positions=ImagePositions.Read(box);
        if(positions.Length!=content.Count(ch=>ch==ManuscriptImage.Marker)||
            !positions.SequenceEqual(positions.Distinct().OrderBy(position=>position))||
            positions.Any(position=>position<0||position>=content.Length||content[position]!=ManuscriptImage.Marker))
            throw new InvalidDataException(Locale.F("No se pudieron conservar todos los objetos del capítulo «{0}».", Model.Name(chapter)));
        return positions;
    }
    static void AppendContent(XElement para,XNamespace w,RichTextBox box,string content,int start,int end,
        int[] pictures,ref int pictureIndex,WordImages images,Dictionary<int,D> floating){
        while(pictureIndex<pictures.Length&&pictures[pictureIndex]<end){
            int position=pictures[pictureIndex++];
            if(position>start)AppendRange(para,w,box,content,start,position-start);
            D layout;floating.TryGetValue(position,out layout);
            para.Add(images.Add(ImagePositions.At(box,position),layout));start=position+1;
        }
        if(end>start)AppendRange(para,w,box,content,start,end-start);
    }
    static string Hex(Color c){return (c.ToArgb()&0xffffff).ToString("X6");}
    static void AppendRange(XElement p,XNamespace w,RichTextBox box,string content,int start,int length){
        box.Select(start,length);
        Font font=box.SelectionFont;
        Color ink=box.SelectionColor, background=box.SelectionBackColor;
        if(length>1&&(font==null||ink.IsEmpty||background.IsEmpty||!NativeType.UniformFont(box))){
            int first=length/2;
            if(char.IsHighSurrogate(content[start+first-1])&&char.IsLowSurrogate(content[start+first]))first++;
            if(first<length){
                AppendRange(p,w,box,content,start,first);
                AppendRange(p,w,box,content,start+first,length-first);return;
            }
        }
        font=font??box.Font;
        var props=new XElement(w+"rPr",new XElement(w+"rFonts",new XAttribute(w+"ascii",font.Name),
            new XAttribute(w+"hAnsi",font.Name),new XAttribute(w+"eastAsia",font.Name)));
        if(font.Bold)props.Add(new XElement(w+"b"));
        if(font.Italic)props.Add(new XElement(w+"i"));
        if(font.Strikeout)props.Add(new XElement(w+"strike"));
        if(!ink.IsEmpty)props.Add(Value(w,"color",Hex(ink)));
        props.Add(Value(w,"sz",(int)Math.Round(font.SizeInPoints*2)));
        if(font.Underline)props.Add(Value(w,"u","single"));
        if(!background.IsEmpty&&background.ToArgb()!=box.BackColor.ToArgb())
            props.Add(new XElement(w+"shd",new XAttribute(w+"val","clear"),new XAttribute(w+"fill",Hex(background))));
        var run=new XElement(w+"r",props);p.Add(run);
        int mark=start,end=start+length;
        for(int i=start;i<end;i++){
            char ch=content[i];
            if(ch!='\t'&&ch!='\v')continue;
            if(i>mark)run.Add(new XElement(w+"t",new XAttribute(XNamespace.Xml+"space","preserve"),content.Substring(mark,i-mark)));
            run.Add(new XElement(w+(ch=='\t'?"tab":"br")));mark=i+1;
        }
        if(mark<end)run.Add(new XElement(w+"t",new XAttribute(XNamespace.Xml+"space","preserve"),content.Substring(mark,end-mark)));
    }
}
}
