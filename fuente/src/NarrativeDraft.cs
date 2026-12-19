using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using D=System.Collections.Generic.Dictionary<string,object>;
using L=System.Collections.Generic.List<object>;

namespace WorldDesktop {
// The canonical manuscript is a preorder traversal. Existing chapter IDs stay valid
// for links, revision anchors, searches and publishing, regardless of nesting.
internal static class Draft {
    internal static readonly string[] Kinds={"Capítulo","Escena","Parte","Acto","Secuencia","Fragmento","Prólogo","Interludio","Epílogo","Apéndice","Carpeta"};
    internal static string Id(D n){return Model.S(n,"id");}
    internal static string Parent(D n){return Model.S(n,"parentId");}
    internal static string Kind(D n){var k=Model.S(n,"kind");return k==""?"Capítulo":k;}
    internal static bool Included(D n){return Model.S(n,"omit")!="1"&&Kind(n)!="Carpeta";}
    internal static List<D> Nodes(D b){return Model.Rows(b,"chapters").ToList();}
    internal static string Text(D n){return Model.Plain(Model.S(n,"html"));}
    static readonly Regex Words=new Regex(@"[\u3400-\u9fff\u3040-\u30ff]|(?:(?![\u3400-\u9fff\u3040-\u30ff])[\p{L}\p{M}\p{N}])+(?:['’\-][\p{L}\p{M}\p{N}]+)*",RegexOptions.Compiled);
    internal static int Count(string s){
        int count=0;for(var m=Words.Match(s);m.Success;m=m.NextMatch())count++;return count;
    }
    internal static void Validate(D book){
        var nodes=Nodes(book);Depths(nodes);
        WritingPlan.Week(book);WritingPlan.Breaks(book);
        foreach(var n in nodes){
            ValidateWorld(n);
            Research.Validate(n);
            if(n.ContainsKey("preparations")){
                var ids=Model.A(n,"preparations");Check(ids.All(x=>x is string&&!String.IsNullOrEmpty((string)x)&&(string)x!=Id(n))&&ids.Count==ids.Distinct().Count());
            }
            if(n.ContainsKey("parentId"))Check(n["parentId"] is string);
        }
        foreach(var e in Model.Rows(book,"entries"))if(e.ContainsKey("storyFacts"))
            foreach(var fact in Model.Rows(e,"storyFacts"))Check(Id(fact)!=""&&Model.S(fact,"scene")!=""&&Model.S(fact,"key")!="");
        if(book.ContainsKey("workDays"))foreach(var d in Model.Rows(book,"workDays")){
            DateTime day;
            Check(DateTime.TryParseExact(Model.S(d,"date"),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out day));
            foreach(string k in new[]{"added","removed","seconds"}){
                if(k=="seconds"&&!d.ContainsKey(k))continue;
                Check(d.ContainsKey(k)&&d[k] is int&&(int)d[k]>=0);
            }
        }
        if(book.ContainsKey("publishIds"))Check(Model.A(book,"publishIds").All(x=>x is string));
    }
    static void Check(bool valid){
        if(!valid)throw new InvalidDataException(Locale.T("Orden incompatible con la estructura. Mueve la rama completa en el Taller narrativo."));
    }
    internal static Dictionary<string,int> Depths(IEnumerable<D> nodes){
        var levels=new Dictionary<string,int>();var stack=new List<string>();
        foreach(var n in nodes){
            string p=Parent(n),id=Id(n);int depth=0;
            if(p!=""){
                int index;Check(levels.TryGetValue(p,out index)&&index<stack.Count&&stack[index]==p);
                depth=index+1;
            }
            Check(id!=""&&!levels.ContainsKey(id)&&depth<=64);
            levels.Add(id,depth);
            if(stack.Count>depth)stack.RemoveRange(depth,stack.Count-depth);
            stack.Add(id);
        }
        return levels;
    }
    internal static List<D> Branch(List<D> nodes,D root){
        int i=nodes.IndexOf(root);Check(i>=0);
        var ids=new HashSet<string>{Id(root)};var result=new List<D>{root};
        for(i++;i<nodes.Count&&ids.Contains(Parent(nodes[i]));i++){
            ids.Add(Id(nodes[i]));result.Add(nodes[i]);
        }
        return result;
    }
    internal static D Add(D book,D parent,string kind,string title){
        Check(!String.IsNullOrWhiteSpace(title)&&!String.IsNullOrWhiteSpace(kind));
        var rows=Nodes(book);int pos=parent==null?rows.Count:rows.IndexOf(parent)+Branch(rows,parent).Count;
        var item=Model.Chapter(title.Trim(),Model.S(parent,"act"));
        item["kind"]=kind.Trim();item["parentId"]=Id(parent);
        rows.Insert(pos,item);Depths(rows);Model.A(book,"chapters").Insert(pos,item);
        return item;
    }
    internal static D Capture(D b){
        return Model.Obj("items",Nodes(b).Select(n=>(object)Model.Obj("id",Id(n),"parentId",Parent(n))).ToList());
    }
    internal static void Restore(D b,D frame){
        var dict=Nodes(b).ToDictionary(Id);
        var order=Model.Rows(frame,"items").ToArray();
        Check(order.Length==dict.Count&&order.All(x=>dict.ContainsKey(Id(x))));
        Depths(order);
        foreach(var n in order)dict[Id(n)]["parentId"]=Parent(n);
        b["chapters"]=order.Select(x=>(object)dict[Id(x)]).ToList();
        b.Remove("chapterOutlineChange");
    }
    // placement: -1 before, 0 last child, +1 after (including all descendants)
    internal static void Move(D b,D n,D target,int placement){
        var all=Nodes(b);var moving=Branch(all,n);
        Check(target!=null&&!moving.Contains(target)&&all.Contains(target));
        all.RemoveRange(all.IndexOf(n),moving.Count);
        int index=all.IndexOf(target)+(placement<0?0:Branch(all,target).Count);
        string parent=placement==0?Id(target):Parent(target);
        var probe=new D(n);probe["parentId"]=parent;
        all.InsertRange(index,moving);all[index]=probe;Depths(all);
        all[index]=n;n["parentId"]=parent;
        b["chapters"]=all.Cast<object>().ToList();b.Remove("chapterOutlineChange");
    }
    internal static void Step(D b,D n,int dir){
        var peers=Nodes(b).Where(x=>Parent(x)==Parent(n)).ToList();
        int i=peers.IndexOf(n)+dir;
        if(i>=0&&i<peers.Count)Move(b,n,peers[i],dir);
    }
    internal static D Duplicate(D b,D n){
        var rows=Nodes(b);var group=Branch(rows,n);
        var clones=group.Select(x=>Model.DecodeObject(Model.Encode(x))).ToList();
        var ids=group.ToDictionary(Id,x=>Model.Id());
        foreach(var c in clones){
            c["id"]=ids[Id(c)];
            if(ids.ContainsKey(Parent(c)))c["parentId"]=ids[Parent(c)];
            c["preparations"]=Needs(c).Select(key=>(object)(ids.ContainsKey(key)?ids[key]:key)).ToList();c.Remove("requires");
            foreach(var copy in Model.Rows(c,"revisions"))copy.Remove("frame");
            c["omit"]="1";
        }
        clones[0]["title"]=Model.Name(n)+" · "+Locale.T("Alternativa");
        Model.A(b,"chapters").InsertRange(rows.IndexOf(n)+group.Count,clones.Cast<object>());
        return clones[0];
    }
    internal static List<D> Arc(IEnumerable<D> nodes,D entry){
        var refs=new HashSet<string>(Model.A(entry,"chapters").Cast<string>());
        return nodes.Where(x=>refs.Contains(Id(x))||Model.S(x,"povId")==Id(entry)).ToList();
    }
    internal static void Version(D node,string label){
        var copy=new D(node);copy.Remove("revisions");
        copy=Model.DecodeObject(Model.Encode(copy));
        copy["workshopVersion"]="1";copy["label"]=label;copy["id"]=Model.Id();
        copy["date"]=DateTime.Now.ToString("yyyy-MM-dd HH:mm");
        copy["time"]=(long)(DateTime.UtcNow-new DateTime(1970,1,1)).TotalMilliseconds;
        Model.A(node,"revisions").Add(copy);
    }
    internal static void RestoreContent(D node,D version){
        var copy=Model.DecodeObject(Model.Encode(version));
        Version(node,Locale.T("Antes de restaurar"));
        foreach(var field in new[]{"html","nativeRtf","roles",Footnotes.Key,"comments","proposals","wordFloatingImages"}){
            if(copy.ContainsKey(field))node[field]=copy[field];else node.Remove(field);
        }
    }
    internal static int Day(D row){
        int day;return Int32.TryParse(Model.S(row,"storyDay"),out day)?day:Int32.MinValue;
    }
    internal static long Moment(D n){
        int day=Day(n);if(day==Int32.MinValue)return Int64.MinValue;
        DateTime time;
        bool valid=DateTime.TryParseExact(Model.S(n,"timeline"),new[]{"H:mm","HH:mm"},CultureInfo.InvariantCulture,DateTimeStyles.None,out time);
        return (long)day*1441+(valid?1+time.Hour*60+time.Minute:0);
    }
    // Empty timeline = shared events. Named timelines include the shared world
    // and their own changes. ID references survive renaming across volumes.
    internal static string Line(D scene){return Model.S(scene,"worldLine").Trim();}
    internal static bool VisibleIn(D source,D target){
        return Line(source)==""||String.Equals(Line(source),Line(target),StringComparison.OrdinalIgnoreCase);
    }
    internal static IEnumerable<D> Moves(D scene){
        return scene.ContainsKey("worldMoves")?Model.Rows(scene,"worldMoves"):Enumerable.Empty<D>();
    }
    internal static IEnumerable<string> Actors(D move){
        foreach(var k in new[]{"who","from","to","asset"}){
            string value=Model.S(move,k);if(value!="")yield return value;
        }
    }
    internal static void ValidateWorld(D n){
        if(n.ContainsKey("worldLine")&&(!(n["worldLine"] is string)||Model.S(n,"worldLine").Length>80))
            throw new InvalidDataException(Locale.T("Cronología alternativa"));
        if(!n.ContainsKey("worldMoves"))return;
        if(!(n["worldMoves"] is L))throw new InvalidDataException(Locale.T("Movimientos de la escena"));
        foreach(var raw in (L)n["worldMoves"]){
            var m=raw as D;
            if(m==null||!ValidMove(m))throw new InvalidDataException(Locale.T("Revisa las fichas y la cantidad."));
        }
    }
    internal static bool ValidMove(D m){
        if(new[]{"who","asset","from","to","kind"}.Any(k=>!m.ContainsKey(k)||!(m[k] is string))||
            !m.ContainsKey("units")||!(m["units"] is int)||(int)m["units"]<=0||String.IsNullOrWhiteSpace(Model.S(m,"who")))return false;
        string asset=Model.S(m,"asset"),from=Model.S(m,"from"),to=Model.S(m,"to");
        switch(Model.S(m,"kind")){
            case "trip":return asset==""&&from!=""&&to!=""&&from!=to;
            case "gain":case "use":return asset!=""&&from==""&&to=="";
            case "give":return asset!=""&&from==""&&to!=""&&to!=Model.S(m,"who");
            default:return false;
        }
    }
    internal static long Minute(D n){
        long time=Moment(n);
        if(time==Int64.MinValue)return time;
        long offset=time-(long)Day(n)*1441;
        return offset==0?Int64.MinValue:(long)Day(n)*1440+offset-1;
    }
    internal sealed class Ledger {
        internal readonly List<OrderIssue> Issues=new List<OrderIssue>();
        internal readonly List<string> Summary=new List<string>();
    }
    sealed class Motion {
        internal D Scene,Move;
        internal string Who,Asset;
        internal long Change;
    }
    internal static Ledger World(List<D> nodes,IEnumerable<D> entries,HashSet<string> included=null,D until=null){
        var result=new Ledger();
        if(!nodes.Any(n=>n.ContainsKey("worldMoves")))return result;
        var labels=entries.ToDictionary(Id,Model.Name);
        var ordered=nodes.Where(n=>n==until||(included==null?Included(n):included.Contains(Id(n)))).OrderBy(Moment);
        var actions=new List<Motion>();
        foreach(var n in ordered){
            if(until!=null&&!VisibleIn(n,until))continue;
            foreach(var m in Moves(n)){
                string who=Model.S(m,"who"),asset=Model.S(m,"asset"),kind=Model.S(m,"kind");
                int amount=(int)m["units"];
                if(Actors(m).Any(id=>!labels.ContainsKey(id))){
                    result.Issues.Add(new OrderIssue{Scene=n,Reason=Locale.T("Falta una ficha vinculada")});continue;
                }
                if(Day(n)==Int32.MinValue||(kind=="trip"&&Minute(n)==Int64.MinValue)){
                    result.Issues.Add(new OrderIssue{Scene=n,Reason=labels[who]+" · "+Locale.T("Indica día y hora (HH:mm).")});continue;
                }
                actions.Add(new Motion{Scene=n,Move=m,Who=who,Asset=asset,Change=kind=="gain"?amount:-amount});
                if(kind=="give")actions.Add(new Motion{Scene=n,Move=m,Who=Model.S(m,"to"),Asset=asset,Change=amount});
            }
            if(n==until)break;
        }
        // Only replay branches touching the same traveller or inventory account.
        foreach(var account in actions.GroupBy(a=>new{a.Who,a.Asset})){
            var byLine=account.ToLookup(a=>Line(a.Scene),StringComparer.OrdinalIgnoreCase);
            var lines=until==null?byLine.Select(g=>g.Key):new[]{Line(until)};
            var seen=new HashSet<Motion>();
            foreach(var branch in lines.OrderBy(l=>l.Length==0?0:1)){
                long balance=0,arrival=0;D previous=null;string destination="";
                string label=labels[account.Key.Who];
                if(account.Key.Asset!="")label+=" · "+labels[account.Key.Asset];
                var stream=branch==""||!byLine.Contains("")?byLine[branch]:
                    account.Where(row=>Line(row.Scene)==""||String.Equals(Line(row.Scene),branch,StringComparison.OrdinalIgnoreCase));
                foreach(var a in stream){
                    string error="";
                    if(a.Asset==""){
                        long start=Minute(a.Scene);
                        if(previous!=null){
                            if(start<arrival)error=Locale.T("Trayectos solapados")+" · "+(arrival-start)+" min";
                            if(destination!=Model.S(a.Move,"from"))error+=(error==""?"":" / ")+Locale.T("Origen incoherente")+" · "+labels[destination]+" ≠ "+labels[Model.S(a.Move,"from")];
                        }
                        arrival=start+(int)a.Move["units"];destination=Model.S(a.Move,"to");
                    }else{
                        balance+=a.Change;
                        if(balance<0&&a.Change<0)error=Locale.T("Saldo negativo")+" · "+balance;
                    }
                    if(error!=""&&seen.Add(a))result.Issues.Add(new OrderIssue{Scene=a.Scene,Source=previous,
                        Reason=(branch==""?"":branch+" · ")+label+" · "+error});
                    previous=a.Scene;
                }
                if(until==null||previous==null)continue;
                if(account.Key.Asset!="")result.Summary.Add(label+"   "+balance);
                else{
                    long day=(long)Math.Floor(arrival/1440.0),clock=arrival-day*1440;
                    result.Summary.Add(label+" → "+labels[destination]+"   ·   "+Locale.T("Llegada")+"   "+
                        Locale.T("Día del universo")+" "+day+"   "+(clock/60).ToString("00")+":"+(clock%60).ToString("00"));
                }
            }
        }
        return result;
    }
    internal static D Fact(D entry,D scene,string key,string value,D observer){
        Check(!String.IsNullOrWhiteSpace(key)&&!String.IsNullOrWhiteSpace(value));
        var fact=Model.Obj("id",Model.Id(),"scene",Id(scene),"key",key.Trim(),"value",value.Trim(),"observer",Id(observer));
        Model.A(entry,"storyFacts").Add(fact);return fact;
    }
    // Reader disclosure follows manuscript order. Facts and character knowledge
    // follow story time, regardless of the volume in which they are revealed.
    internal static List<D> AsOf(D entry,D scene,IList<D> nodes,string observer){
        if(!entry.ContainsKey("storyFacts")||Model.A(entry,"storyFacts").Count==0)return new List<D>();
        return AsOf(entry,scene,nodes,observer,Positions(nodes));
    }
    internal static Dictionary<string,int> Positions(IList<D> nodes){
        return nodes.Select((x,i)=>new{key=Id(x),pos=i}).ToDictionary(p=>p.key,p=>p.pos);
    }
    internal static List<D> AsOf(D entry,D scene,IList<D> nodes,string observer,Dictionary<string,int> index){
        bool reader=observer=="reader";
        Func<D,long> when=f=>reader?index[Model.S(f,"scene")]:Moment(nodes[index[Model.S(f,"scene")]]);
        long now=reader?index[Id(scene)]:Moment(scene);
        if(!entry.ContainsKey("storyFacts")||now==Int64.MinValue)return new List<D>();
        return Model.Rows(entry,"storyFacts").Where(f=>Model.S(f,"observer")==observer&&index.ContainsKey(Model.S(f,"scene"))
            &&VisibleIn(nodes[index[Model.S(f,"scene")]],scene)&&when(f)!=Int64.MinValue&&(when(f)<now||when(f)==now&&index[Model.S(f,"scene")]<=index[Id(scene)]))
            .OrderBy(when).ThenBy(f=>index[Model.S(f,"scene")])
            .GroupBy(f=>Model.S(f,"key"),StringComparer.CurrentCultureIgnoreCase).Select(g=>g.Last()).ToList();
    }
    internal static IEnumerable<string> Needs(D n){
        if(n.ContainsKey("preparations"))return Model.A(n,"preparations").Cast<string>();
        string old=Model.S(n,"requires");
        return old==""?Enumerable.Empty<string>():new[]{old};
    }
    internal static void SetNeeds(IList<D> nodes,D scene,IEnumerable<string> needs){
        var byId=nodes.ToDictionary(Id);
        var selected=needs.Distinct().ToList();
        if(!nodes.Contains(scene)||selected.Any(id=>!byId.ContainsKey(id)))throw new InvalidDataException("Falta una escena de preparación.");
        // Traverse once, iteratively, so large dependency chains cannot overflow the stack.
        var seen=new HashSet<string>();var queue=new Queue<string>(selected);
        while(queue.Count>0){
            string key=queue.Dequeue();
            if(key==Id(scene))throw new InvalidDataException(Locale.T("La selección crearía una dependencia circular."));
            if(!seen.Add(key)||!byId.ContainsKey(key))continue;
            foreach(string parent in Needs(byId[key]))queue.Enqueue(parent);
        }
        scene["preparations"]=selected.Cast<object>().ToList();scene.Remove("requires");
    }
    internal sealed class OrderIssue {
        internal D Scene,Source;
        internal string Reason;
        internal string Describe(Func<D,string> label){
            return label(Scene)+"   ·   "+Reason+(Source==null?"":"   /   "+label(Source));
        }
    }
    internal static IEnumerable<OrderIssue> CheckOrder(List<D> nodes,HashSet<string> included=null){
        var lookup=Positions(nodes);
        if(included==null)included=new HashSet<string>(nodes.Where(Included).Select(Id));
        for(int pos=0;pos<nodes.Count;pos++){
            var n=nodes[pos];if(!included.Contains(Id(n)))continue;
            foreach(string needed in Needs(n)){
                int i;
                if(!lookup.TryGetValue(needed,out i))yield return new OrderIssue{Scene=n,Reason=Locale.T("Falta la escena de preparación")};
                else if(!included.Contains(needed))yield return new OrderIssue{Scene=n,Source=nodes[i],Reason=Locale.T("Preparación excluida")};
                else if(!VisibleIn(nodes[i],n))yield return new OrderIssue{Scene=n,Source=nodes[i],Reason=Locale.T("Preparación en otra cronología")};
                else if(i>=pos)yield return new OrderIssue{Scene=n,Source=nodes[i],Reason=Locale.T("Debe aparecer antes")};
            }
        }
    }
    internal static IEnumerable<string> Alerts(List<D> nodes){
        return CheckOrder(nodes).Select(row=>row.Describe(Model.Name));
    }
    internal static void Track(D book,int delta,DateTime now){
        if(delta==0)return;
        var key=now.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        var days=Model.A(book,"workDays");
        var day=days.Cast<D>().LastOrDefault(d=>Model.S(d,"date")==key);
        if(day==null){day=Model.Obj("date",key,"added",0,"removed",0);days.Add(day);}
        string field=delta>0?"added":"removed";
        day[field]=Convert.ToInt32(day[field])+Math.Abs(delta);
    }
}
}

namespace WorldDesktop {
internal static class Research {
    internal static readonly string[] Fields={"name","author","year","publisher","identifier","tags","notes"};
    internal static string Key(D r){return Model.S(r,"key");}
    internal static bool Manual(string key){return Regex.IsMatch(key,@"\Aref:[a-f0-9A-F]{32}\z");}
    internal static IEnumerable<D> Links(D n){
        foreach(string field in new[]{"resources","bibliography"})
            if(n.ContainsKey(field))foreach(var r in Model.Rows(n,field))yield return r;
    }
    internal static IEnumerable<D> Quotes(D r){
        return r.ContainsKey("citations")?Model.Rows(r,"citations"):Enumerable.Empty<D>();
    }
    internal static void Validate(D n){
        foreach(string field in new[]{"resources","bibliography"}){
            if(!n.ContainsKey(field))continue;
            var rows=n[field] as L;
            if(rows==null)throw new InvalidDataException(Locale.T("Referencia inválida."));
            foreach(var value in rows){
                var r=value as D;
                if(r==null||!(field=="resources"?ProjectMedia.Valid(Key(r)):Manual(Key(r)))||
                    Fields.Any(k=>r.ContainsKey(k)&&!(r[k] is string)))throw new InvalidDataException(Locale.T("Referencia inválida."));
                if(!r.ContainsKey("citations"))continue;
                var quotes=r["citations"] as L;
                if(quotes==null||quotes.Any(q=>!(q is D)||!ValidQuote((D)q)))throw new InvalidDataException(Locale.T("Cita inválida."));
            }
        }
    }
    internal static bool ValidQuote(D q){
        return new[]{"locator","quote","note"}.All(k=>q.ContainsKey(k)&&q[k] is string)&&
            (!String.IsNullOrWhiteSpace(Model.S(q,"quote"))||!String.IsNullOrWhiteSpace(Model.S(q,"note")));
    }
    internal static D Link(D scene,D source){
        string key=Key(source);
        if(!Manual(key)&&!ProjectMedia.Valid(key))throw new InvalidDataException(Locale.T("Referencia inválida."));
        var existing=Links(scene).FirstOrDefault(r=>Key(r)==key);
        if(existing!=null)return existing;
        var link=Model.Obj("id",Model.Id(),"key",key);
        CopyFields(source,link);
        Model.A(scene,Manual(key)?"bibliography":"resources").Add(link);return link;
    }
    internal static void CopyFields(D src,D dest){
        foreach(string field in Fields)dest[field]=Model.S(src,field);
    }
    internal static string Citation(D r,D q){
        var author=Model.S(r,"author");if(author=="")author=Model.Name(r);
        var tail=String.Join(", ",new[]{author,Model.S(r,"year"),Model.S(q,"locator")}.Where(s=>s!=""));
        string text=Model.S(q,"quote");
        return (text==""?"":"«"+text+"» ")+"("+tail+")";
    }
    static string Clean(string s){return Regex.Replace(s,@"[\r\n\t\u0085\u2028\u2029]+"," ").Trim();}
    internal static List<D> Sources(IEnumerable<D> nodes){
        return nodes.SelectMany(Links).GroupBy(Key).Select(g=>g.First()).OrderBy(r=>Model.S(r,"author"),StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(Model.Name,StringComparer.CurrentCultureIgnoreCase).ThenBy(Key,StringComparer.Ordinal).ToList();
    }
    internal static string Export(IEnumerable<D> sources,bool ris){
        var output=new StringBuilder();
        foreach(var r in sources){
            if(ris){
                output.AppendLine("TY  - GEN");
                Action<string,string> tag=(key,value)=>{if(Clean(value)!="")output.AppendLine(key+"  - "+Clean(value));};
                tag("TI",Model.Name(r));tag("AU",Model.S(r,"author"));tag("PY",Model.S(r,"year"));tag("PB",Model.S(r,"publisher"));
                string code=Model.S(r,"identifier");
                tag(code.StartsWith("10.")?"DO":Regex.IsMatch(code,@"^https?://",RegexOptions.IgnoreCase)?"UR":"ID",code);
                output.AppendLine("ER  - ");
            }else output.AppendLine(String.Join(". ",new[]{"author","year","name","publisher","identifier"}.Select(k=>Clean(Model.S(r,k))).Where(x=>x!="")));
            output.AppendLine();
        }
        return output.ToString();
    }
    internal static string Verified(string project,string key){
        if(!ProjectMedia.Valid(key)||String.IsNullOrEmpty(project))throw new InvalidDataException(Locale.T("Referencia inválida."));
        string dir=Path.Combine(Path.GetDirectoryName(project),"WORL-D.media"),file=Path.Combine(dir,key);
        if(!File.Exists(file)||(File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0||
            (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0||Model.Hash(file).Replace("-","")!=key.Substring(0,64))
            throw new IOException(Locale.T("Recurso ausente o modificado. Comprueba WORL-D.media."));
        return file;
    }
}

internal static class ProjectMedia {
    internal static bool Valid(string key){
        return Regex.IsMatch(key,@"\A[A-F0-9]{64}\.(txt|md|pdf|jpg|jpeg|png|docx|wav|mp3|mp4|rtf|webp)\z");
    }
    internal static string[] Keys(IEnumerable<D> nodes){
        return nodes.Where(x=>x.ContainsKey("resources")).SelectMany(x=>Model.Rows(x,"resources"))
            .Select(r=>Model.S(r,"key")).Distinct().ToArray();
    }
    internal static void Add(string source,string folder,string key){
        if(!Valid(key))throw new InvalidDataException("Extensión o nombre de recurso inválido.");
        Directory.CreateDirectory(folder);
        if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)throw new IOException("Carpeta de recursos redirigida.");
        var dest=Path.Combine(folder,key);
        if(!File.Exists(dest)){
            var temp=Path.Combine(folder,Model.Id()+".partial");
            try{
                File.Copy(source,temp,false);
                if(Model.Hash(temp).Replace("-","")!=key.Substring(0,64))throw new IOException("Recurso modificado durante la copia.");
                File.Move(temp,dest);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        if((File.GetAttributes(dest)&FileAttributes.ReparsePoint)!=0||Model.Hash(dest).Replace("-","")!=key.Substring(0,64))
            throw new IOException("El recurso de destino está dañado. Se conserva el original.");
    }
    internal static void Transfer(string[] keys,string previous,string next){
        if(keys.Length==0)return;
        string folder=Path.Combine(Path.GetDirectoryName(next),"WORL-D.media");
        string source=Path.Combine(Path.GetDirectoryName(previous),"WORL-D.media");
        foreach(var key in keys){
            if(!Valid(key))throw new InvalidDataException("Referencia inválida.");
            Add(Path.Combine(source,key),folder,key);
        }
    }
}
}

namespace WorldDesktop {
// Immutable checkpoints beside the working file. All revisions in the vault
// share content-addressed media, but none depend on the working directory.
internal static class ProjectVault {
    internal static string Folder(string file){return Path.GetFullPath(file)+".historial";}
    static string SafeTitle(string text){
        string name=Regex.Replace(text??"",@"[^\p{L}\p{M}\p{N}\- _]"," ").Trim();
        if(name.Length>42)name=name.Substring(0,42).TrimEnd();
        if(name.Length==0)throw new InvalidDataException(Locale.T("Escribe un nombre para la versión."));
        return name;
    }
    static string Digest(byte[] bytes){
        using(var sha=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
    }
    static void CheckFolder(string path){
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("Directorio de versiones redirigido.");
    }
    internal static string Write(string file,string label,byte[] content,string[] keys){
        string title=SafeTitle(label),folder=Folder(file);
        Directory.CreateDirectory(folder);CheckFolder(folder);
        string name=DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss.fff",CultureInfo.InvariantCulture)+"  "+title+"."+Digest(content)+".wdv";
        var destination=Path.Combine(folder,name);
        ProjectMedia.Transfer(keys,file,destination);
        ProjectStorage.CommitPrepared(content,destination,null,false);
        return destination;
    }
    internal static string Caption(string name){
        return Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(name));
    }
    internal static string[] List(string file){
        var folder=Folder(file);
        if(!Directory.Exists(folder))return new string[0];
        CheckFolder(folder);
        return Directory.GetFiles(folder,"*.wdv").OrderByDescending(x=>x,StringComparer.Ordinal).ToArray();
    }
    internal static D Read(string source){
        CheckFolder(Path.GetDirectoryName(Path.GetFullPath(source)));CheckFolder(source);
        string expected=Path.GetExtension(Path.GetFileNameWithoutExtension(source)).TrimStart('.');
        if(!Regex.IsMatch(expected,@"\A[A-F0-9]{64}\z"))throw new InvalidDataException(Locale.T("La versión no ha superado la verificación."));
        string actual;var project=ProjectStorage.Load(source,out actual);
        if(actual.Replace("-","")!=expected)throw new InvalidDataException(Locale.T("La versión no ha superado la verificación."));
        return project;
    }
    internal static string Recover(string source,string destination){
        if(File.Exists(destination)||File.Exists(destination+ProjectStorage.RecoverySuffix)||File.Exists(destination+ProjectStorage.BackupSuffix)
            ||File.Exists(destination+ProjectStorage.OlderBackupSuffix))throw new IOException(Locale.T("Elige otro nombre para crear la copia incremental."));
        var project=Read(source);
        var bytes=ProjectStorage.PrepareCommit(project);
        ProjectMedia.Transfer(ProjectMedia.Keys(Model.Rows(project,"chapters")),source,destination);
        return ProjectStorage.CommitPrepared(bytes,destination,null,false);
    }
}
}

namespace WorldDesktop {
internal static class WritingActivity {
    internal static DateTime Monday(DateTime date){return date.Date.AddDays(-(((int)date.DayOfWeek+6)%7));}
    internal static string DateKey(DateTime day){return day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);}
    internal static int Number(D row,string key){
        int value;return Int32.TryParse(Model.S(row,key),out value)?Math.Max(0,value):0;
    }
    static D ForDate(D book,DateTime date){
        var rows=Model.A(book,"workDays");var key=DateKey(date);
        var row=rows.Cast<D>().LastOrDefault(r=>Model.S(r,"date")==key);
        if(row==null){row=Model.Obj("date",key,"added",0,"removed",0);rows.Add(row);}
        return row;
    }
    // Allocate intervals to local calendar days. Clock duration is monotonic.
    internal static void Record(D book,DateTime end,int seconds){
        if(seconds<=0)return;
        var start=end.AddTicks(-(end.Ticks%TimeSpan.TicksPerSecond)).AddSeconds(-seconds);
        while(seconds>0){
            int span=Math.Min(seconds,(int)Math.Ceiling((start.Date.AddDays(1)-start).TotalSeconds));
            var d=ForDate(book,start);d["seconds"]=checked(Number(d,"seconds")+span);
            start=start.AddSeconds(span);seconds-=span;
        }
    }
    internal static DateTime DateOf(D row){return DateTime.ParseExact(Model.S(row,"date"),"yyyy-MM-dd",CultureInfo.InvariantCulture);}
    internal static IEnumerable<D> Rows(D b){
        return b.ContainsKey("workDays")?Model.Rows(b,"workDays").OrderBy(DateOf):Enumerable.Empty<D>();
    }
    internal static int[] Range(D b,DateTime start,DateTime end){
        var rows=Rows(b).Where(r=>DateOf(r)>=start.Date&&DateOf(r)<end.Date).ToArray();
        return new[]{"added","removed","seconds"}.Select(k=>rows.Sum(d=>Number(d,k))).ToArray();
    }
    internal static string Csv(D b){
        var csv=new StringBuilder("fecha;agregadas;retiradas;netas;segundos\r\n");
        foreach(var d in Rows(b)){
            int a=Number(d,"added"),r=Number(d,"removed");
            csv.AppendFormat(CultureInfo.InvariantCulture,"{0};{1};{2};{3};{4}\r\n",DateKey(DateOf(d)),a,r,a-r,Number(d,"seconds"));
        }
        return csv.ToString();
    }
}
}

namespace WorldDesktop {
internal sealed class WritingPlan {
    internal readonly int Mask;
    internal readonly HashSet<DateTime> Holidays=new HashSet<DateTime>();
    internal readonly DateTime Today;
    internal readonly DateTime? Due,Estimate;
    internal readonly long Goal,Words,Left,TodayNet,Needed,TodayLeft;
    internal readonly int Days,ActiveDays,SampleDays,Streak;
    internal readonly long Added,Removed,Seconds,PreviousNet;
    internal readonly double Pace;
    internal readonly Dictionary<DateTime,long[]> History=new Dictionary<DateTime,long[]>();
    internal static DateTime Parse(string value){
        DateTime date;
        if(!DateTime.TryParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out date))
            throw new InvalidDataException(Locale.T("Comprueba las cantidades y la fecha."));
        return date;
    }
    internal static int Week(D book){
        if(!book.ContainsKey("writingWeek"))return 127;
        int mask=WritingActivity.Number(book,"writingWeek");
        if(!(book["writingWeek"] is int)||mask<1||mask>127)throw new InvalidDataException(Locale.T("Selecciona al menos un día."));
        return mask;
    }
    internal static HashSet<DateTime> Breaks(D book){
        var result=new HashSet<DateTime>();
        if(book.ContainsKey("restDates")){
            var list=book["restDates"] as L;
            if(list==null)throw new InvalidDataException(Locale.T("Comprueba las cantidades y la fecha."));
            foreach(var value in list)result.Add(Parse(value as string));
        }
        return result;
    }
    internal static void Schedule(D book,int mask,string exceptions){
        var dates=Regex.Split(exceptions.Trim(),@"[\s,;]+").Where(s=>s!="").Select(Parse)
            .Distinct().OrderBy(x=>x).Select(d=>(object)WritingActivity.DateKey(d)).ToList();
        Week(Model.Obj("writingWeek",mask));
        book["writingWeek"]=mask;book["restDates"]=dates;
    }
    bool Scheduled(DateTime date){return (Mask&(1<<(((int)date.DayOfWeek+6)%7)))!=0;}
    internal bool Working(DateTime date){return Scheduled(date)&&!Holidays.Contains(date.Date);}
    internal int Count(DateTime first,DateTime last){
        if(first>last)return 0;
        int n=(last-first).Days+1,total=0;
        for(int i=0;i<Math.Min(7,n);i++)if(Scheduled(first.AddDays(i)))total+=n/7+(i<n%7?1:0);
        return total-Holidays.Count(d=>d>=first&&d<=last&&Scheduled(d));
    }
    internal DateTime? Finish(long days){
        if(days<=0)return Today;
        int low=0,high=(DateTime.MaxValue.Date-Today).Days;
        if(Count(Today,DateTime.MaxValue.Date)<days)return null;
        while(low<high){
            int mid=low+(high-low)/2;
            if(Count(Today,Today.AddDays(mid))>=days)high=mid;else low=mid+1;
        }
        return Today.AddDays(low);
    }
    internal long[] At(DateTime day){
        long[] row;return History.TryGetValue(day.Date,out row)?row:new long[3];
    }
    internal WritingPlan(D book,DateTime now,long words){
        Today=now.Date;Mask=Week(book);Holidays=Breaks(book);
        Words=words;Goal=WritingActivity.Number(book,"bookGoal");Left=Math.Max(0,Goal-Words);
        string due=Model.S(book,"deadline");DateTime deadline;
        if(DateTime.TryParseExact(due,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out deadline)){
            Due=deadline;Days=Count(Today,deadline);
        }
        foreach(var d in WritingActivity.Rows(book)){
            var date=WritingActivity.DateOf(d);var row=At(date);History[date]=row;
            row[0]+=WritingActivity.Number(d,"added");row[1]+=WritingActivity.Number(d,"removed");row[2]+=WritingActivity.Number(d,"seconds");
        }
        var today=At(Today);TodayNet=today[0]-today[1];
        // Freeze today's share at the start-of-day word count. Extra work reduces later quotas.
        if(Left>0&&Days>0){
            long start=Math.Max(0,Left+(Working(Today)?TodayNet:0));
            Needed=(start+Days-1)/Days;
            TodayLeft=Working(Today)?Math.Min(Left,Math.Max(0,Needed-TodayNet)):0;
        }
        bool running=true;
        for(int i=1;i<=56;i++){
            DateTime day=Today.AddDays(-i);var row=At(day);
            if(i>28){PreviousNet+=row[0]-row[1];continue;}
            Added+=row[0];Removed+=row[1];Seconds+=row[2];
            bool active=row[0]+row[1]>0;
            if(active)ActiveDays++;
            if(Working(day)){
                SampleDays++;
                if(!active)running=false;
                if(running)Streak++;
            }
        }
        if(SampleDays>0)Pace=(Added-Removed)/(double)SampleDays;
        if(Goal>0&&Left==0)Estimate=Today;
        else if(Goal>0&&ActiveDays>=3&&Pace>0){
            long sessions=(long)Math.Ceiling((Left+(Working(Today)?Math.Min(Pace,Math.Max(0,TodayNet)):0))/Pace);
            Estimate=Finish(sessions);
        }
    }
    // A rolling allocation for the days displayed. The final day absorbs rounding.
    internal long Quota(DateTime day){
        if(!Due.HasValue||day<Today||day>Due.Value||!Working(day)||Days==0||Left==0)return 0;
        if(day==Today)return TodayLeft;
        int remaining=Days-(Working(Today)?1:0);
        long amount=Left-TodayLeft;
        return remaining==0?0:amount/remaining+(Count(Today.AddDays(1),day)<=amount%remaining?1:0);
    }
}

// Timing is measured in active elapsed ticks. Only wall-clock anchors determine
// the calendar bucket, so a timezone or clock correction cannot extend a session.
internal sealed class SessionMeter {
    long mark,fraction;
    DateTime local;
    internal void Anchor(long ticks,DateTime now){mark=ticks;local=now;}
    internal void Reset(long ticks,DateTime now){fraction=0;Anchor(ticks,now);}
    internal int Commit(D book,long ticks,DateTime now,int remaining,bool force,out int pending){
        long elapsed=Math.Max(0,ticks-mark);
        var end=local.AddTicks(elapsed);
        bool jump=Math.Abs((now-end).TotalSeconds)>2;
        long total=elapsed+fraction;
        pending=(int)Math.Min(remaining,total/TimeSpan.TicksPerSecond);
        if(!force&&!jump&&pending<15&&pending<remaining)return 0;
        int seconds=pending;pending=0;
        if(seconds>0){
            long used=seconds*TimeSpan.TicksPerSecond-fraction;
            WritingActivity.Record(book,local.AddTicks(used),seconds);
        }
        fraction=total%TimeSpan.TicksPerSecond;Anchor(ticks,now);return seconds;
    }
}
}

namespace WorldDesktop {
// The edition is a detached projection. No changes to chapter order, titles,
// styles or notes are written back by any exporter.
internal static class PublicationPlan {
    internal static readonly string[] Keys={"paper","paperWidthMm","paperHeightMm","marginMm","marginTopMm",
        "marginRightMm","marginBottomMm","marginLeftMm","pageHeader","pageFooter","pageNumbers","pageFirstNumber",
        "pageNumberFormat","pageHeaderAlign","pageFooterAlign","interior","headingPoints","headingCentered",
        "chapterPattern","scenePattern","volumePattern","resetNumbers","sceneHead","separator","dividerPages"};
    internal static D Settings(D source){
        var settings=new D();
        foreach(string key in Keys)if(source.ContainsKey(key))settings[key]=source[key];
        return settings;
    }
    internal static void Apply(D target,D source){
        foreach(string key in Keys){
            if(source.ContainsKey(key))target[key]=source[key];else target.Remove(key);
        }
    }
    internal static string Heading(string pattern,string name,string book,int number,int volume){
        string text=Regex.Replace(pattern,@"\{(title|book|n|volume)\}",match=>{
            switch(match.Groups[1].Value){
                case "title":return name;
                case "book":return book;
                case "volume":return volume.ToString(CultureInfo.InvariantCulture);
                default:return number.ToString(CultureInfo.InvariantCulture);
            }
        }).Trim();
        if(text==""||text.Length>500||Regex.IsMatch(Regex.Replace(pattern,@"\{(title|book|n|volume)\}",""),@"[{}]"))
            throw new InvalidDataException(Locale.T("Revisa las plantillas de títulos."));
        return text;
    }
    internal static D[] Eligible(D b){
        string mode=Model.S(b,"publishMode");
        var ids=new HashSet<string>(b.ContainsKey("publishIds")?Model.A(b,"publishIds").Cast<string>():Enumerable.Empty<string>());
        return Model.Rows(b,"chapters").Where(x=>mode=="Selección marcada"?ids.Contains(Draft.Id(x)):
            mode=="Borrador completo"?Draft.Kind(x)!="Carpeta":Draft.Included(x)).ToArray();
    }
    internal static IEnumerable<D> Terms(D book){
        return Model.Rows(book,"entries").Where(e=>!String.IsNullOrWhiteSpace(Model.S(e,"publicDefinition")))
            .OrderBy(Model.Name,StringComparer.CurrentCultureIgnoreCase).ThenBy(Draft.Id,StringComparer.Ordinal);
    }
    internal static D Build(D basis,IEnumerable<D> books,HashSet<string> include,HashSet<string> terms){
        var edition=Settings(basis);var chapters=new L();
        edition["name"]=Model.Name(basis).Trim();edition["author"]=Model.S(basis,"author");
        if(Model.Name(edition)=="")throw new InvalidDataException(Locale.T("Escribe un título para el libro."));
        int volume=0,chapter=0,scene=0;var used=new HashSet<string>();
        var styles=new L();edition["paragraphStyles"]=styles;
        var styleNames=new HashSet<string>();
        foreach(var b in books){
            var docs=Eligible(b).Where(n=>include.Contains(Draft.Id(n))).ToList();
            if(docs.Count==0)continue;
            volume++;string name=Model.Name(b);
            if(Model.S(basis,"resetNumbers")=="1")chapter=scene=0;
            if(Model.S(basis,"dividerPages")=="1"){
                var title=Heading(Model.S(basis,"volumePattern"),name,name,volume,volume);
                chapters.Add(Model.Chapter(title,""));
            }
            var renames=new Dictionary<string,string>();
            if(b.ContainsKey("paragraphStyles"))foreach(var original in Model.Rows(b,"paragraphStyles")){
                var style=new D(original);var label=Model.Name(style);var unique=label;
                int suffix=2;while(!styleNames.Add(unique))unique=label+" "+suffix++;
                renames[label]=unique;style["name"]=unique;styles.Add(style);
            }
            foreach(var n in docs){
                if(!used.Add(Draft.Id(n)))throw new InvalidDataException(Locale.T("Selección inválida."));
                var copy=new D(n);
                foreach(string key in new[]{"revisions","resources","bibliography","note","synopsis","worldMoves","comments","proposals"})copy.Remove(key);
                copy=Model.DecodeObject(Model.Encode(copy));
                string kind=Draft.Kind(n);
                if(kind=="Capítulo"||kind=="Escena"){
                    bool isScene=kind=="Escena";
                    copy["title"]=Heading(Model.S(basis,isScene?"scenePattern":"chapterPattern"),Model.Name(n),name,isScene?++scene:++chapter,volume);
                }
                if(copy.ContainsKey("roles")){
                    var roles=Model.A(copy,"roles");
                    for(int i=0;i<roles.Count;i++){
                        string label=Convert.ToString(roles[i]);
                        if(renames.ContainsKey(label))roles[i]=renames[label];
                    }
                }
                chapters.Add(copy);
            }
        }
        if(used.Count==0||!include.SetEquals(used))throw new InvalidDataException(Locale.T("Marca al menos un capítulo."));
        if(terms.Count>0){
            var entries=Terms(basis).Where(e=>terms.Contains(Draft.Id(e))).ToArray();
            if(entries.Length!=terms.Count)throw new InvalidDataException(Locale.T("Selección inválida."));
            var appendix=Model.Chapter(Locale.T("Glosario"),"");
            appendix["html"]=Model.Html(String.Join("\n\n",entries.Select(e=>Model.Name(e)+" — "+Model.S(e,"publicDefinition").Trim())));
            chapters.Add(appendix);
        }
        edition["id"]=Model.Id();edition["chapters"]=chapters;return edition;
    }
}
}
