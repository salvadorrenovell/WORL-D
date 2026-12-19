using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using D = System.Collections.Generic.Dictionary<string,object>;
using L = System.Collections.Generic.List<object>;

namespace WorldDesktop {
internal enum EdgeKind { Typed, Legacy, Field, Chapter, Event }
internal enum EdgeDirection { Both, Outgoing, Incoming }

internal sealed class NarrativeEdge {
    internal readonly string Id,Source,Target,Label,FieldKey;
    internal readonly EdgeKind Kind;
    internal readonly bool Mutual;
    internal readonly D Record;
    internal NarrativeEdge(string id,string source,string target,EdgeKind kind,string label,
        bool mutual=false,string fieldKey="",D record=null){
        Id=id;Source=source;Target=target;Kind=kind;Label=label;FieldKey=fieldKey;Mutual=mutual;Record=record;
    }
    internal string Other(string node){return Source==node?Target:Source;}
    internal string DirectionFrom(string node){return Mutual?"↔":Source==node?"→":"←";}
}

internal sealed class NarrativeHop {
    internal readonly string Node,Parent;
    internal readonly NarrativeEdge Edge;
    internal readonly int Depth;
    internal NarrativeHop(string node,string parent,NarrativeEdge edge,int depth){
        Node=node;Parent=parent;Edge=edge;Depth=depth;
    }
}

internal sealed class NarrativeGraph {
    internal const string StoredKey="relationEdges";
    readonly Dictionary<string,D> nodes=new Dictionary<string,D>(StringComparer.Ordinal);
    readonly Dictionary<string,List<NarrativeEdge>> outgoing=new Dictionary<string,List<NarrativeEdge>>(StringComparer.Ordinal);
    readonly Dictionary<string,List<NarrativeEdge>> incoming=new Dictionary<string,List<NarrativeEdge>>(StringComparer.Ordinal);
    readonly HashSet<string> eventNodes=new HashSet<string>(StringComparer.Ordinal);
    readonly List<NarrativeEdge> broken=new List<NarrativeEdge>();
    internal IEnumerable<NarrativeEdge> Broken{get{return broken;}}
    internal int NodeCount{get{return nodes.Count;}}

    static string S(D d,string key){return Model.S(d,key);}
    static string DerivedId(params string[] values){
        return String.Concat(values.Select(v=>v.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)+":"+v));
    }
    internal NarrativeGraph(D book){
        foreach(var record in Model.AllNodes(book))nodes.Add(S(record,"id"),record);
        foreach(var item in Model.Rows(book,"events")){
            string id=S(item,"id");nodes.Add(id,item);eventNodes.Add(id);
        }
        foreach(var scene in Model.Rows(book,"chapters")){
            string id=S(scene,"id"),parent=Draft.Parent(scene);
            if(parent!="")Add(new NarrativeEdge(DerivedId("contains",parent,id),parent,id,EdgeKind.Chapter,"Contiene"));
            foreach(string dependency in Draft.Needs(scene))Add(new NarrativeEdge(DerivedId("needs",id,dependency),dependency,id,EdgeKind.Chapter,"Prepara"));
        }
        var schemas=Model.A(book,"cats").Cast<L>().ToDictionary(c=>(string)c[0],c=>((L)c[4]).Cast<D>().Where(f=>S(f,"kind")=="ref").ToArray(),StringComparer.Ordinal);
        foreach(var record in Model.Rows(book,"entries")){
            string id=S(record,"id");
            AddCollection(record,id,"links",EdgeKind.Legacy,"Vínculo de ficha");
            AddCollection(record,id,"chapters",EdgeKind.Chapter,"Aparece en capítulo");
            D[] schema;
            if(!schemas.TryGetValue(S(record,"cat"),out schema))continue;
            var fields=Model.Fields(record);
            foreach(var field in schema){
                string key=S(field,"key"),target=S(fields,key);
                if(target!="")Add(new NarrativeEdge(DerivedId("field",id,key),id,target,EdgeKind.Field,S(field,"label"),fieldKey:key));
            }
        }
        foreach(var record in Model.Rows(book,"events")){
            string source=S(record,"id"),target=S(record,"chapter");
            if(target!="")Add(new NarrativeEdge(DerivedId("event",source),source,target,EdgeKind.Event,"Acontecimiento del capítulo"));
            string place=S(record,"place");
            if(place!="")Add(new NarrativeEdge(DerivedId("place",source),source,place,EdgeKind.Event,"Lugar del acontecimiento"));
            if(record.ContainsKey("participants"))AddCollection(record,source,"participants",EdgeKind.Event,"Participante");
        }
        if(book.ContainsKey(StoredKey))
            foreach(var row in Model.Rows(book,StoredKey))Add(new NarrativeEdge(
                DerivedId("typed",S(row,"id")),S(row,"from"),S(row,"to"),EdgeKind.Typed,S(row,"type"),
                S(row,"direction")=="both",record:row));
    }
    internal static void ValidateStored(D book){
        object raw;if(!book.TryGetValue(StoredKey,out raw))return;
        var list=raw as L;if(list==null)throw new InvalidDataException(Locale.T("Relaciones explícitas inválidas."));
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(object value in list){
            var row=value as D;
            if(row==null||S(row,"id")==""||!ids.Add(S(row,"id"))||S(row,"from")==""||S(row,"to")==""||
                S(row,"type").Trim()==""||(S(row,"direction")!="forward"&&S(row,"direction")!="both"))
                throw new InvalidDataException(Locale.T("Relación explícita incompleta o con identificador repetido."));
        }
    }
    void AddCollection(D record,string source,string field,EdgeKind kind,string caption){
        foreach(string target in Model.A(record,field).Cast<string>().Where(id=>id!="").Distinct(StringComparer.Ordinal))
            Add(new NarrativeEdge(DerivedId(field,source,target),source,target,kind,caption));
    }
    static void AddTo(Dictionary<string,List<NarrativeEdge>> index,string key,NarrativeEdge edge){
        List<NarrativeEdge> edges;
        if(!index.TryGetValue(key,out edges))index[key]=edges=new List<NarrativeEdge>();
        edges.Add(edge);
    }
    void Add(NarrativeEdge edge){
        AddTo(outgoing,edge.Source,edge);AddTo(incoming,edge.Target,edge);
        if(!nodes.ContainsKey(edge.Source)||!nodes.ContainsKey(edge.Target))broken.Add(edge);
    }
    internal D Node(string id){D value;return nodes.TryGetValue(id,out value)?value:null;}
    internal string Label(string id){
        var record=Node(id);
        if(record==null)return "Nodo ausente · "+id;
        string type=record.ContainsKey("cat")?S(record,"cat"):eventNodes.Contains(id)?"Acontecimiento":Draft.Kind(record);
        return Model.Name(record)+" · "+type+(Model.IsArchived(record)?" · Archivada":"");
    }
    static IEnumerable<NarrativeEdge> From(Dictionary<string,List<NarrativeEdge>> index,string id){
        List<NarrativeEdge> edges;
        return index.TryGetValue(id,out edges)?(IEnumerable<NarrativeEdge>)edges:Enumerable.Empty<NarrativeEdge>();
    }
    internal IEnumerable<NarrativeEdge> Incident(string id,EdgeDirection direction,EdgeKind? kind=null){
        var sent=From(outgoing,id);var received=From(incoming,id);
        IEnumerable<NarrativeEdge> edges=direction==EdgeDirection.Outgoing?sent.Concat(received.Where(e=>e.Mutual)):
            direction==EdgeDirection.Incoming?received.Concat(sent.Where(e=>e.Mutual)):sent.Concat(received);
        return edges.Where(e=>!kind.HasValue||e.Kind==kind.Value).Distinct();
    }
    internal IEnumerable<D> Nodes{get{return nodes.Values;}}
    internal List<NarrativeHop> Explore(string root,EdgeDirection direction,EdgeKind? kind,int depth,int limit,out bool truncated){
        truncated=false;
        var result=new List<NarrativeHop>();if(Node(root)==null)return result;
        var seen=new HashSet<string>(StringComparer.Ordinal){root};
        var queue=new Queue<NarrativeHop>();queue.Enqueue(new NarrativeHop(root,"",null,0));
        while(queue.Count>0){
            var current=queue.Dequeue();if(current.Depth>=depth)continue;
            foreach(var edge in Incident(current.Node,direction,kind)){
                string other=edge.Other(current.Node);
                if(Node(other)==null||!seen.Add(other))continue;
                if(result.Count==limit){truncated=true;return result;}
                var hop=new NarrativeHop(other,current.Node,edge,current.Depth+1);
                result.Add(hop);queue.Enqueue(hop);
            }
        }
        return result;
    }
    internal List<NarrativeHop> Route(string root,string destination,EdgeDirection direction,EdgeKind? kind,out bool truncated){
        var found=Explore(root,direction,kind,Int32.MaxValue,5000,out truncated).ToDictionary(h=>h.Node,StringComparer.Ordinal);
        var path=new List<NarrativeHop>();NarrativeHop hop;
        if(!found.TryGetValue(destination,out hop))return path;
        while(hop!=null){
            path.Add(hop);
            found.TryGetValue(hop.Parent,out hop);
        }
        path.Reverse();return path;
    }
}

internal static class RelationConstraints {
    const string Key="relationConstraints";
    static string S(D row,string key){return Model.S(row,key);}
    static bool SameType(string first,string second){return String.Equals(first.Trim(),second.Trim(),StringComparison.OrdinalIgnoreCase);}
    internal static IEnumerable<D> Policies(D book){
        return book.ContainsKey(Key)?Model.Rows(book,Key):Enumerable.Empty<D>();
    }
    internal static IEnumerable<D> Edges(D book){
        return book.ContainsKey(NarrativeGraph.StoredKey)?Model.Rows(book,NarrativeGraph.StoredKey):Enumerable.Empty<D>();
    }

    internal static void ValidateStored(D book){
        if(!book.ContainsKey(Key))return;
        var list=book[Key] as L;
        if(list==null)throw new InvalidDataException(Locale.T("Restricciones de relaciones inválidas."));
        var types=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var value in list){
            var rule=value as D;
            string type=S(rule,"type").Trim();
            if(type==""||!types.Add(type)||!rule.ContainsKey("acyclic")||!(rule["acyclic"] is bool)||
                !ValidLimit(rule,"outgoing")||!ValidLimit(rule,"incoming"))
                throw new InvalidDataException(Locale.F("Restricción inválida o duplicada para «{0}».", type));
        }
    }

    static bool ValidLimit(D rule,string key){
        return rule.ContainsKey(key)&&rule[key] is int&&(int)rule[key]>=0;
    }

    internal static void Configure(D book,string type,int outgoing,int incoming,bool acyclic){
        type=type.Trim();
        if(type==""||outgoing<0||incoming<0)throw new InvalidDataException(Locale.T("Indica un tipo y límites enteros no negativos."));
        var policies=Policies(book).Where(row=>!SameType(S(row,"type"),type)).Cast<object>().ToList();
        if(outgoing!=0||incoming!=0||acyclic){
            var next=Model.Obj("type",type,"outgoing",outgoing,"incoming",incoming,"acyclic",acyclic);
            Ensure(next,Edges(book));
            policies.Add(next);
        }
        if(policies.Count==0)book.Remove(Key);
        else book[Key]=policies;
    }

    internal static void CheckChange(D book,D previous,D replacement){
        var policy=Policies(book).FirstOrDefault(row=>SameType(S(row,"type"),S(replacement,"type")));
        if(policy!=null)Ensure(policy,Edges(book).Where(row=>row!=previous).Concat(new[]{replacement}));
    }

    internal static void CheckProjection(D book,IEnumerable<D> edges){
        var policies=Policies(book).ToArray();
        if(policies.Length==0)return;
        var rows=edges.ToArray();
        foreach(var policy in policies)Ensure(policy,rows);
    }

    static void Ensure(D policy,IEnumerable<D> edges){
        string type=S(policy,"type");
        int outgoing=(int)policy["outgoing"],incoming=(int)policy["incoming"];
        bool acyclic=(bool)policy["acyclic"];
        var successors=new Dictionary<string,HashSet<string>>(StringComparer.Ordinal);
        var predecessors=new Dictionary<string,int>(StringComparer.Ordinal);
        Action<string,string> connect=(origin,target)=>{
            HashSet<string> targets;
            if(!successors.TryGetValue(origin,out targets))successors[origin]=targets=new HashSet<string>(StringComparer.Ordinal);
            if(!predecessors.ContainsKey(origin))predecessors[origin]=0;
            if(!predecessors.ContainsKey(target))predecessors[target]=0;
            if(!targets.Add(target))return;
            predecessors[target]++;
            if(outgoing>0&&targets.Count>outgoing)
                throw new InvalidDataException(Locale.F("«{0}» admite hasta {1} destinos por nodo. Revisa {2}.", type, outgoing, origin));
            if(incoming>0&&predecessors[target]>incoming)
                throw new InvalidDataException(Locale.F("«{0}» admite hasta {1} orígenes por nodo. Revisa {2}.", type, incoming, target));
        };
        foreach(var row in edges.Where(item=>SameType(S(item,"type"),type))){
            string origin=S(row,"from"),target=S(row,"to");
            connect(origin,target);
            if(S(row,"direction")=="both")connect(target,origin);
        }
        if(!acyclic)return;
        var ready=new Queue<string>(predecessors.Where(pair=>pair.Value==0).Select(pair=>pair.Key));
        int visited=0;
        while(ready.Count>0){
            string id=ready.Dequeue();
            visited++;
            HashSet<string> targets;
            if(!successors.TryGetValue(id,out targets))continue;
            foreach(string target in targets)if(--predecessors[target]==0)ready.Enqueue(target);
        }
        if(visited!=predecessors.Count)throw new InvalidDataException(Locale.F("Estas relaciones forman un ciclo. «{0}» exige una estructura sin ciclos.", type));
    }
}

internal sealed class EntryDeletion {
    internal const string Journal="entryDeletions";

    internal sealed class Impact {
        internal readonly string Kind,Location,Result;
        internal Impact(string kind,string location,string result){Kind=kind;Location=location;Result=result;}
    }

    readonly D book,entry,replacement;
    readonly bool merge,preferSource;
    readonly string id,replacementId;
    readonly D snapshot;
    readonly string preview;
    readonly Dictionary<string,D> nodes,entries;
    readonly HashSet<string> chapters;
    readonly IEnumerable<D> scopeChapters;
    readonly Dictionary<string,D[]> references;
    readonly Dictionary<Tuple<string,string,string>,D> changes=new Dictionary<Tuple<string,string,string>,D>();
    readonly Dictionary<Tuple<string,string>,D> bindings=new Dictionary<Tuple<string,string>,D>();
    readonly Dictionary<string,D> required=new Dictionary<string,D>(StringComparer.Ordinal);
    readonly List<Impact> impact=new List<Impact>();
    readonly L removedRelations=new L();
    internal IEnumerable<Impact> Dependencies {get{return impact;}}

    static string S(D row,string key){return Model.S(row,key);}
    static string Caption(D row){return Model.Name(row)+" · "+S(row,"id").Substring(0,Math.Min(8,S(row,"id").Length));}
    static IEnumerable<D> Relations(D book){
        return book.ContainsKey(NarrativeGraph.StoredKey)?Model.Rows(book,NarrativeGraph.StoredKey):Enumerable.Empty<D>();
    }
    internal static D Last(D book){
        return book!=null&&book.ContainsKey(Journal)?Model.Rows(book,Journal).LastOrDefault():null;
    }

    internal EntryDeletion(D book,D entry,D replacement,bool merge=false,bool preferSource=false,IEnumerable<D> allChapters=null){
        scopeChapters=allChapters??Model.Rows(book,"chapters");
        this.book=book;this.entry=entry;this.replacement=replacement;id=S(entry,"id");replacementId=S(replacement,"id");
        this.merge=merge;this.preferSource=preferSource;
        entries=Model.Rows(book,"entries").ToDictionary(row=>S(row,"id"),StringComparer.Ordinal);
        D member;
        if(!entries.TryGetValue(id,out member)||member!=entry||replacement!=null&&
            (replacement==entry||!entries.TryGetValue(replacementId,out member)||member!=replacement))
            throw new InvalidDataException(Locale.T("La ficha o su sustituta ya no está disponible."));
        if(merge&&(replacement==null||S(replacement,"cat")!=S(entry,"cat")))
            throw new InvalidDataException(Locale.T("Para fusionar, elige dos fichas del mismo tipo."));
        nodes=entries.Values.Concat(scopeChapters).Concat(Model.Rows(book,"events"))
            .ToDictionary(row=>S(row,"id"),StringComparer.Ordinal);
        chapters=new HashSet<string>(scopeChapters.Select(row=>S(row,"id")),StringComparer.Ordinal);
        references=Model.A(book,"cats").Cast<L>().ToDictionary(type=>(string)type[0],
            type=>((L)type[4]).Cast<D>().Where(field=>S(field,"kind")=="ref").ToArray(),StringComparer.Ordinal);
        foreach(D field in Model.Schema(book,S(entry,"cat")))
            if(S(Model.Fields(entry),S(field,"key"))!="")RequireField(entry,field);
        if(scopeChapters.Any(scene=>Draft.Moves(scene).Any(m=>Draft.Actors(m).Contains(id))))
            throw new InvalidDataException(Locale.T("Revisa los movimientos antes de eliminar o fusionar la ficha."));
        foreach(var scene in scopeChapters.Where(n=>S(n,"povId")==id)){
            Set("chapter",scene,"povId",replacement==null?"":replacementId);
            Report("Punto de vista",Caption(scene),replacement!=null,null);
        }
        foreach(var narrator in entries.Values.Where(n=>n.ContainsKey("storyFacts"))){
            if(Model.Rows(narrator,"storyFacts").Any(f=>S(f,"observer")==id)&&narrator!=entry)
                throw new InvalidDataException("La ficha observa cambios en «"+Model.Name(narrator)+"». Revisa su historial de hechos antes de eliminarla.");
        }
        if(merge&&entry.ContainsKey("storyFacts")&&Model.A(entry,"storyFacts").Count>0)
            throw new InvalidDataException("La ficha tiene un historial de hechos. Archívala para conservarlo o revisa los hechos antes de fusionarla.");
        PlanEntries();
        PlanEvents();
        PlanRelations();
        if(merge)PlanContent();
        snapshot=Model.Obj("entry",entry,"position",Model.A(book,"entries").IndexOf(entry),
            "changes",changes.Values.Cast<object>().ToList(),"relations",removedRelations,
            "required",required.Values.Cast<object>().ToList(),"bindings",bindings.Values.Cast<object>().ToList());
        if(merge)snapshot["kind"]="merge";
        preview=Model.Encode(snapshot);
    }

    void PlanContent(){
        var schema=Model.Schema(book,S(entry,"cat")).Cast<D>().ToDictionary(field=>S(field,"key"),StringComparer.Ordinal);
        foreach(var pair in Model.Fields(entry)){
            D field;
            schema.TryGetValue(pair.Key,out field);
            string value=pair.Value as string;
            if(value==null&&field!=null&&S(field,"kind")=="number"&&pair.Value is IFormattable)
                value=((IFormattable)pair.Value).ToString(null,System.Globalization.CultureInfo.InvariantCulture);
            if(pair.Value!=null&&value==null)
                Report("Campo «"+pair.Key+"»",Caption(replacement),false,"formato antiguo conservado al recuperar la ficha de origen");
            if(String.IsNullOrWhiteSpace(value))continue;
            string destination=PlannedReference(replacement,pair.Key);
            if(destination==value)continue;
            if(destination!=""&&!preferSource){
                Report("Campo «"+(field==null?pair.Key:S(field,"label"))+"»",Caption(replacement),false,"se mantiene el valor de destino");
                continue;
            }
            if(field!=null&&FieldMigration.Supports(S(field,"kind"))){
                if(S(field,"kind")=="ref"&&(value==id||value==replacementId))continue;
                string problem=FieldRules.Validate(field,replacement,value,entries,false);
                if(problem!=null){
                    Report("Campo «"+S(field,"label")+"»",Caption(replacement),false,problem+" El original queda recuperable.");
                    continue;
                }
                RequireField(replacement,field);
                if(S(field,"kind")=="ref")RequireNode(value);
            }
            Set("field",replacement,pair.Key,value);
            Report("Campo «"+(field==null?pair.Key:S(field,"label"))+"»",Caption(replacement),true,"conservar el dato de origen");
        }
        string source=S(entry,"desc"),target=S(replacement,"desc");
        if(source!=""&&source!=target){
            Set("entry",replacement,"desc",target==""?source:target+Environment.NewLine+Environment.NewLine+source);
            Report("Descripción",Caption(replacement),true,"incorporar la descripción de origen");
        }
    }

    D[] Fields(D owner){
        D[] fields;
        return references.TryGetValue(S(owner,"cat"),out fields)?fields:new D[0];
    }
    void RequireField(D owner,D field){
        string category=S(owner,"cat"),key=S(field,"key");
        bindings[Tuple.Create(category,key)]=Model.Obj("category",category,"key",key,"contract",FieldContract(field));
    }
    static string FieldContract(D field){
        string kind=S(field,"kind");
        var contract=Model.Obj("kind",kind);
        if(kind=="ref")contract["target"]=S(field,"target");
        if(kind=="choice")contract["choices"]=field.ContainsKey("choices")?
            Model.A(field,"choices").Cast<string>().Distinct(StringComparer.Ordinal).OrderBy(value=>value,StringComparer.Ordinal).Cast<object>().ToList():new L();
        if(field.ContainsKey("rules"))contract["rules"]=field["rules"];
        return Model.Encode(contract);
    }
    void RequireNode(string key){
        D node;
        if(key!=""&&key!=id&&nodes.TryGetValue(key,out node))
            required[key]=Model.Obj("id",key,"category",S(node,"cat"),
                "scope",entries.ContainsKey(key)?"entry":chapters.Contains(key)?"chapter":"event");
    }
    string NameOf(string key){
        D node;
        return nodes.TryGetValue(key,out node)?Caption(node):"Destino ausente · "+key;
    }
    void Report(string kind,string location,bool reassigned,string reason=null){
        if(reassigned)RequireNode(replacementId);
        string action=reassigned?"Reasignar a "+Caption(replacement):"Retirar";
        impact.Add(new Impact(kind,location,reason==null?action:action+" · "+reason));
    }

    static D Container(string scope,D owner){return scope=="field"?Model.Fields(owner):owner;}
    void Set(string scope,D owner,string key,object value){
        string ownerId=S(owner,"id");
        var index=Tuple.Create(scope,ownerId,key);
        D patch;
        if(!changes.TryGetValue(index,out patch)){
            patch=Model.Obj("scope",scope,"id",ownerId,"key",key);
            if(scope=="field")patch["category"]=S(owner,"cat");
            if(scope=="relation"){
                patch["type"]=S(owner,"type");patch["direction"]=S(owner,"direction");
                patch["other"]=S(owner,key=="from"?"to":"from");
            }
            object original;
            if(Container(scope,owner).TryGetValue(key,out original))patch["before"]=original;
            changes.Add(index,patch);
        }
        if(value==null)patch.Remove("after");
        else patch["after"]=value;
    }
    L PlannedList(string scope,D owner,string key){
        D patch;
        return changes.TryGetValue(Tuple.Create(scope,S(owner,"id"),key),out patch)?new L((L)patch["after"]):new L(Model.A(owner,key));
    }
    string PlannedReference(D owner,string key){
        D patch;
        return changes.TryGetValue(Tuple.Create("field",S(owner,"id"),key),out patch)?S(patch,"after"):S(Model.Fields(owner),key);
    }
    void ReplaceInList(string scope,D owner,string key,string kind,bool allowed,string reason){
        if(!owner.ContainsKey(key))return;
        var old=Model.A(owner,key);
        if(!old.Contains(id))return;
        bool assign=replacement!=null&&allowed,existing=assign&&old.Contains(replacementId);
        var result=new L();
        foreach(var value in old){
            if(!Object.Equals(value,id))result.Add(value);
            else if(assign&&!existing){result.Add(replacementId);existing=true;}
        }
        Set(scope,owner,key,result);
        Report(kind,Caption(owner),assign,assign&&old.Contains(replacementId)?"el destino ya figuraba":replacement!=null&&!assign?reason:null);
    }
    void TransferOutgoing(string key,string kind,Func<string,bool> valid){
        var next=replacement==null?null:PlannedList("entry",replacement,key);
        var existing=next==null?null:new HashSet<object>(next);
        bool changed=false;
        foreach(string value in Model.A(entry,key).Cast<string>().Where(value=>value!="").Distinct(StringComparer.Ordinal)){
            RequireNode(value);
            bool assign=replacement!=null&&value!=id&&value!=replacementId&&valid(value);
            bool added=assign&&existing.Add(value);
            if(added){next.Add(value);changed=true;}
            Report(kind,NameOf(value),assign,assign&&!added?"el destino ya tenía este vínculo":
                replacement!=null&&!assign?"el vínculo sería inválido":null);
        }
        if(changed)Set("entry",replacement,key,next);
    }
    void PlanEntries(){
        foreach(var owner in entries.Values.Where(row=>row!=entry)){
            ReplaceInList("entry",owner,"links","Vínculo entrante",owner!=replacement,"evita vincular la ficha consigo misma");
            ReplaceInList("entry",owner,"chapters","Enlace de capítulo inválido",false,"requiere un capítulo");
            foreach(var field in Fields(owner)){
                string key=S(field,"key");
                if(S(Model.Fields(owner),key)!=id)continue;
                bool assign=FieldMigration.AcceptsReference(field,owner,replacement);
                RequireField(owner,field);
                Set("field",owner,key,assign?replacementId:null);
                Report("Campo «"+S(field,"label")+"»",Caption(owner),assign,replacement!=null&&!assign?"formato de referencia incompatible":null);
            }
        }
        TransferOutgoing("links","Vínculo saliente",entries.ContainsKey);
        TransferOutgoing("chapters","Participación en capítulo",chapters.Contains);
        var available=replacement==null?new D[0]:Fields(replacement);
        foreach(var field in Fields(entry)){
            string key=S(field,"key"),value=S(Model.Fields(entry),key);
            if(value=="")continue;
            RequireField(entry,field);RequireNode(value);
            var destination=available.FirstOrDefault(candidate=>S(candidate,"key")==key&&!Model.IsArchived(candidate));
            D target;
            bool assign=destination!=null&&value!=id&&entries.TryGetValue(value,out target)&&
                FieldMigration.AcceptsReference(destination,replacement,target);
            string previous=assign?PlannedReference(replacement,key):"";
            bool compatible=assign&&(previous==""||previous==value);
            if(compatible){
                RequireField(replacement,destination);
                if(previous=="")Set("field",replacement,key,value);
            }
            Report("Referencia saliente «"+S(field,"label")+"»",NameOf(value),compatible,
                compatible&&previous==value?"el destino ya tenía esta referencia":
                assign&&!compatible?"el destino conserva su valor actual":
                replacement!=null&&!assign?"el destino carece de un campo compatible":null);
        }
    }
    void PlanEvents(){
        foreach(var ev in Model.Rows(book,"events")){
            ReplaceInList("event",ev,"participants","Participante",true,null);
            if(S(ev,"place")==id){
                bool assign=InteractorTypes.Role(book,S(replacement,"cat"))=="Lugares";
                Set("event",ev,"place",assign?replacementId:"");
                Report("Lugar de acontecimiento",Caption(ev),assign,replacement!=null&&!assign?"el destino debe ser un lugar":null);
            }
            if(S(ev,"chapter")==id){
                Set("event",ev,"chapter","");
                Report("Capítulo de acontecimiento inválido",Caption(ev),false,"requiere un capítulo");
            }
        }
    }
    static Tuple<string,string,string,string> RelationKey(D relation,string from,string to){
        string direction=S(relation,"direction");
        if(direction=="both"&&StringComparer.Ordinal.Compare(from,to)>0){string swap=from;from=to;to=swap;}
        return Tuple.Create(direction,S(relation,"type").ToUpperInvariant(),from,to);
    }
    void PlanRelations(){
        var relations=Relations(book).ToArray();
        var occupied=new HashSet<Tuple<string,string,string,string>>(relations.Where(row=>S(row,"from")!=id&&S(row,"to")!=id)
            .Select(row=>RelationKey(row,S(row,"from"),S(row,"to"))));
        for(int i=0;i<relations.Length;i++){
            var row=relations[i];string from=S(row,"from"),to=S(row,"to");
            if(from!=id&&to!=id)continue;
            string other=from==id?to:from;RequireNode(other);
            string nextFrom=from==id?replacementId:from,nextTo=to==id?replacementId:to;
            bool assign=replacement!=null&&other!=id&&other!=replacementId&&nodes.ContainsKey(other);
            bool collision=assign&&!occupied.Add(RelationKey(row,nextFrom,nextTo));
            if(assign&&!collision){
                if(from==id)Set("relation",row,"from",nextFrom);
                if(to==id)Set("relation",row,"to",nextTo);
            }else removedRelations.Add(Model.Obj("position",i,"record",row));
            string relationId=S(row,"id");
            Report("Relación «"+S(row,"type")+"» · "+relationId.Substring(0,Math.Min(8,relationId.Length)),NameOf(other),assign&&!collision,
                collision?"ya existe una relación equivalente":replacement!=null&&!assign?"el vínculo sería inválido":null);
        }
    }

    internal void Apply(){
        var current=new EntryDeletion(book,entry,replacement,merge,preferSource,scopeChapters);
        if(current.preview!=preview)throw new InvalidDataException(Locale.T("Las dependencias han cambiado. Repite la revisión."));
        current.Commit();
    }
    void Commit(){
        var saved=Model.DecodeObject(preview);
        ValidateOperation(saved);
        var locations=Locations(book,scopeChapters);
        var omitted=new HashSet<string>(removedRelations.Cast<D>().Select(row=>S((D)row["record"],"id")),StringComparer.Ordinal);
        var kept=locations["relation"].Values.Where(row=>!omitted.Contains(S(row,"id")));
        ReviewRelationProjection(book,kept,Model.Rows(snapshot,"changes"),"after");
        var history=Model.A(book,Journal);
        foreach(var patch in Model.Rows(snapshot,"changes"))WritePatch(locations,patch,"after");
        if(removedRelations.Count>0){
            var relations=Model.A(book,NarrativeGraph.StoredKey);
            foreach(D removed in removedRelations)relations.Remove(removed["record"]);
        }
        Model.A(book,"entries").Remove(entry);
        history.Add(saved);
    }

    static Dictionary<string,Dictionary<string,D>> Locations(D book,IEnumerable<D> allChapters){
        return new Dictionary<string,Dictionary<string,D>>{
            {"entry",Model.Rows(book,"entries").ToDictionary(row=>S(row,"id"),StringComparer.Ordinal)},
            {"chapter",(allChapters??Model.Rows(book,"chapters")).ToDictionary(row=>S(row,"id"),StringComparer.Ordinal)},
            {"event",Model.Rows(book,"events").ToDictionary(row=>S(row,"id"),StringComparer.Ordinal)},
            {"relation",Relations(book).ToDictionary(row=>S(row,"id"),StringComparer.Ordinal)}
        };
    }
    static D PatchContainer(Dictionary<string,Dictionary<string,D>> locations,D patch){
        string scope=S(patch,"scope");D owner;
        if(!locations[scope=="field"?"entry":scope].TryGetValue(S(patch,"id"),out owner))
            throw new InvalidDataException(Locale.T("Ya no está disponible una ficha, un acontecimiento o una relación afectados."));
        if(scope=="field"&&S(owner,"cat")!=S(patch,"category"))
            throw new InvalidDataException(Locale.T("Una ficha vinculada ha cambiado de tipo."));
        if(scope=="relation"&&(S(owner,"type")!=S(patch,"type")||S(owner,"direction")!=S(patch,"direction")||
            S(owner,S(patch,"key")=="from"?"to":"from")!=S(patch,"other")))
            throw new InvalidDataException(Locale.T("Una relación reasignada ha cambiado desde el borrado."));
        return Container(scope,owner);
    }
    static void WritePatch(Dictionary<string,Dictionary<string,D>> locations,D patch,string state){
        var container=PatchContainer(locations,patch);string key=S(patch,"key");object value;
        if(patch.TryGetValue(state,out value))container[key]=value;
        else container.Remove(key);
    }
    static void ReviewRelationProjection(D book,IEnumerable<D> edges,IEnumerable<D> changes,string state){
        if(!RelationConstraints.Policies(book).Any())return;
        var endpoints=changes.Where(patch=>S(patch,"scope")=="relation").ToLookup(patch=>S(patch,"id"),StringComparer.Ordinal);
        RelationConstraints.CheckProjection(book,edges.Select(edge=>{
            var edits=endpoints[S(edge,"id")];
            if(!edits.Any())return edge;
            var copy=new D(edge);
            foreach(var edit in edits)copy[S(edit,"key")]=edit[state];
            return copy;
        }));
    }
    static bool SameValue(object a,object b){
        if(a is L||b is L)return a is L&&b is L&&((L)a).SequenceEqual((L)b);
        return Object.Equals(a,b);
    }

    internal static D Undo(D book,IEnumerable<D> scopeChapters=null){
        var saved=Last(book);
        if(saved==null)throw new InvalidDataException(Locale.T("No hay una ficha eliminada para recuperar."));
        var entry=(D)saved["entry"];string id=S(entry,"id");
        var locations=Locations(book,scopeChapters);
        if(new[]{"entry","chapter","event"}.Any(scope=>locations[scope].ContainsKey(id)))
            throw new InvalidDataException(Locale.T("Ya existe un registro con el identificador de la ficha eliminada."));
        foreach(var item in Model.Rows(saved,"required")){
            D node;
            if(!locations[S(item,"scope")].TryGetValue(S(item,"id"),out node)||S(node,"cat")!=S(item,"category"))
                throw new InvalidDataException(Locale.T("Un extremo original de la ficha ha desaparecido o ha cambiado de tipo."));
        }
        foreach(var binding in Model.Rows(saved,"bindings")){
            if(!Model.Schema(book,S(binding,"category")).Cast<D>().Any(field=>
                S(field,"key")==S(binding,"key")&&FieldContract(field)==S(binding,"contract")))
                throw new InvalidDataException(Locale.T("Un campo afectado ha cambiado de formato."));
        }
        var patches=Model.Rows(saved,"changes").ToArray();
        foreach(var patch in patches){
            var container=PatchContainer(locations,patch);object value,expected;
            bool present=container.TryGetValue(S(patch,"key"),out value);
            if(present!=patch.TryGetValue("after",out expected)||present&&!SameValue(value,expected))
                throw new InvalidDataException(Locale.T("Se modificó uno de los vínculos afectados. Se conserva el estado actual."));
        }
        var restored=Model.Rows(saved,"relations").ToArray();
        foreach(var removed in restored)
            if(locations["relation"].ContainsKey(S((D)removed["record"],"id")))
                throw new InvalidDataException(Locale.T("Una relación original ya existe con el mismo identificador."));
        ReviewRelationProjection(book,locations["relation"].Values.Concat(restored.Select(row=>(D)row["record"])),patches,"before");
        foreach(var patch in patches)WritePatch(locations,patch,"before");
        if(restored.Length>0){
            var relations=Model.A(book,NarrativeGraph.StoredKey);
            foreach(var removed in restored.OrderBy(row=>(int)row["position"]))
                relations.Insert(Math.Min((int)removed["position"],relations.Count),removed["record"]);
        }
        var entries=Model.A(book,"entries");
        entries.Insert(Math.Min((int)saved["position"],entries.Count),entry);
        var history=Model.A(book,Journal);history.RemoveAt(history.Count-1);
        if(history.Count==0)book.Remove(Journal);
        return entry;
    }

    internal static void ValidateStored(D book){
        if(!book.ContainsKey(Journal))return;
        var history=book[Journal] as L;
        if(history==null)throw new InvalidDataException(Locale.T("Historial de fichas eliminadas inválido."));
        foreach(var operation in history)ValidateOperation(operation as D);
    }
    static bool Position(D row){
        object pos;
        return row!=null&&row.TryGetValue("position",out pos)&&pos is int&&(int)pos>=0;
    }
    static void ValidateOperation(D saved){
        var entry=saved!=null&&saved.ContainsKey("entry")?saved["entry"] as D:null;
        if(!Position(saved)||S(entry,"id")=="")
            throw new InvalidDataException(Locale.T("Ficha eliminada inválida."));
        foreach(string collection in new[]{"changes","relations","required","bindings"}){
            if(!saved.ContainsKey(collection)||!(saved[collection] is L)||((L)saved[collection]).Any(row=>!(row is D)))
                throw new InvalidDataException(Locale.T("Dependencias de una ficha eliminada inválidas."));
        }
        Model.ValidateEntry(entry);
        NarrativeGraph.ValidateStored(Model.Obj(NarrativeGraph.StoredKey,Model.Rows(saved,"relations").Select(row=>
            row.ContainsKey("record")?row["record"]:null).ToList()));
        if(Model.Rows(saved,"relations").Any(row=>!Position(row)))
            throw new InvalidDataException(Locale.T("Posición inválida de una relación eliminada."));
        var seen=new HashSet<Tuple<string,string,string>>();
        foreach(var patch in Model.Rows(saved,"changes")){
            string scope=S(patch,"scope"),id=S(patch,"id"),key=S(patch,"key");
            bool collection=scope=="entry"&&(key=="links"||key=="chapters")||scope=="event"&&key=="participants";
            bool scalar=scope=="chapter"&&key=="povId"||scope=="event"&&(key=="place"||key=="chapter")||scope=="relation"&&(key=="from"||key=="to")||
                scope=="entry"&&key=="desc"&&S(saved,"kind")=="merge";
            bool validKey=id!=""&&key!=""&&(collection||scalar||scope=="field")&&seen.Add(Tuple.Create(scope,id,key));
            bool validValues=collection?new[]{"before","after"}.All(label=>patch.ContainsKey(label)&&patch[label] is L&&
                ((L)patch[label]).All(value=>value is string)):!patch.ContainsKey("after")||patch["after"] is string;
            bool validOwner=scope!="field"||S(patch,"category")!="";
            bool validRelation=scope!="relation"||(new[]{"before","after","other","type"}.All(label=>S(patch,label)!="")&&
                (S(patch,"direction")=="forward"||S(patch,"direction")=="both"));
            if(!validKey||!validValues||!validOwner||!validRelation)
                throw new InvalidDataException(Locale.T("Cambio de vínculo guardado inválido."));
        }
        if(Model.Rows(saved,"required").Any(row=>S(row,"id")==""||!new[]{"entry","chapter","event"}.Contains(S(row,"scope")))||
            Model.Rows(saved,"bindings").Any(row=>S(row,"key")==""||S(row,"category")==""||S(row,"contract")==""))
            throw new InvalidDataException(Locale.T("Referencia guardada inválida."));
    }
}
}
