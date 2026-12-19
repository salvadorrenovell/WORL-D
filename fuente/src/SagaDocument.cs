using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using D=System.Collections.Generic.Dictionary<string,object>;
using L=System.Collections.Generic.List<object>;

namespace WorldDesktop {
// A saga owns a single universe and an ordered set of manuscripts. The editor
// sees one normal volume at a time. Never serialize the projections as copies.
internal sealed class SagaDocument {
    static readonly string[] Shared={"entries","events","cats","universeRevision","interactorTypeMetadata",
        "removedInteractorTypes","relationEdges","relationConstraints","continuityRules","entityTableViews",
        "entryDeletions","fieldMigrations","storyBoard"};
    internal readonly List<D> Books=new List<D>();
    internal readonly string Id;
    internal string Title;
    internal D Current;
    static string S(D d,string key){return Model.S(d,key);}
    static void Check(bool ok){
        if(!ok)throw new InvalidDataException(Locale.T("La estructura de la saga no es válida."));
    }
    SagaDocument(string id,string name){Id=id;Title=name;}
    internal static SagaDocument Start(string title,D first){
        Check(!String.IsNullOrWhiteSpace(title)&&S(first,"version")=="1");
        var series=new SagaDocument(S(first,"id"),title.Trim());
        series.Current=first;series.Books.Add(first);
        return series;
    }
    internal D Add(string name){
        NameAvailable(name,null);
        var next=Model.New(name.Trim());
        Bind(Current,next);Books.Add(next);
        return next;
    }
    internal void NameAvailable(string name,D except){
        if(String.IsNullOrWhiteSpace(name)||Books.Any(b=>b!=except&&String.Equals(S(b,"name").Trim(),name.Trim(),StringComparison.CurrentCultureIgnoreCase)))
            throw new InvalidDataException(Locale.T("Elige otro título para el volumen."));
    }
    internal void Move(D volume,int index){
        Check(index>=0&&index<Books.Count&&Books.Contains(volume));
        Books.Remove(volume);Books.Insert(index,volume);
    }
    static void Bind(D source,D other){
        foreach(var key in Shared){
            object value;
            if(source.TryGetValue(key,out value))other[key]=value;
            else other.Remove(key);
        }
    }
    // Some tools replace a whole collection after validating a transaction.
    internal void Publish(D source){
        Check(Books.Contains(source));
        foreach(var other in Books)if(other!=source)Bind(source,other);
    }
    internal IEnumerable<D> Chapters{get{return Books.SelectMany(b=>Model.Rows(b,"chapters"));}}
    // A snapshot per dialog avoids scanning all volumes once per visible row.
    internal Dictionary<D,string> ChapterLabels(){
        var labels=new Dictionary<D,string>();
        foreach(var volume in Books){
            string prefix=Model.Name(volume)+"  /  ";
            foreach(var node in Model.Rows(volume,"chapters"))labels.Add(node,prefix+Model.Name(node));
        }
        return labels;
    }
    internal D Owner(D chapter){return Books.FirstOrDefault(b=>Model.A(b,"chapters").Contains(chapter));}
    internal D Universe(D volume){
        var graph=new D(volume);
        graph["chapters"]=Chapters.Cast<object>().ToList();
        return graph;
    }
    internal D Pack(){
        var data=Model.Obj("version",2,"id",Id,"name",Title,"current",S(Current,"id"),"volumes",new L(),"chapters",new L());
        Bind(Current,data);
        foreach(var book in Books){
            var local=new D(book);
            foreach(string key in Shared)local.Remove(key);
            var chapters=Model.A(book,"chapters");
            local.Remove("chapters");local["chapterIds"]=chapters.Cast<D>().Select(c=>(object)S(c,"id")).ToList();
            Model.A(data,"chapters").AddRange(chapters);
            Model.A(data,"volumes").Add(local);
        }
        return data;
    }
    internal static SagaDocument Read(D data){
        Check(S(data,"version")=="2"&&S(data,"id")!=""&&!String.IsNullOrWhiteSpace(S(data,"name")));
        foreach(string key in new[]{"chapters","entries","events","cats","volumes"})
            Check(data.ContainsKey(key)&&data[key] is L);
        var used=new HashSet<string>();
        var ids=new HashSet<string>();
        var names=new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        var chapters=new Dictionary<string,D>();
        foreach(var key in new[]{"entries","events","chapters"}){
            foreach(var raw in Model.A(data,key)){
                var row=raw as D;string id=S(row,"id");
                Check(id!=""&&used.Add(id));
                if(key=="chapters")chapters.Add(id,row);
            }
        }
        var result=new SagaDocument(S(data,"id"),S(data,"name"));
        foreach(var raw in Model.A(data,"volumes")){
            var local=raw as D;
            Check(local!=null&&S(local,"version")=="1"&&S(local,"id")!=""&&ids.Add(S(local,"id"))
                &&local.ContainsKey("name")&&local["name"] is string&&!String.IsNullOrWhiteSpace(S(local,"name"))&&names.Add(S(local,"name").Trim())&&local.ContainsKey("chapterIds")&&local["chapterIds"] is L
                &&!local.ContainsKey("chapters")&&!local.ContainsKey("volumes")&&!Shared.Any(local.ContainsKey));
            var book=new D(local);book.Remove("chapterIds");Bind(data,book);
            var list=new L();
            foreach(object item in Model.A(local,"chapterIds")){
                string id=item as string;Check(id!=null&&chapters.ContainsKey(id));
                list.Add(chapters[id]);chapters.Remove(id);
            }
            book["chapters"]=list;
            Model.Validate(book);
            result.Books.Add(book);
            if(S(local,"id")==S(data,"current"))result.Current=book;
        }
        Check(result.Current!=null&&chapters.Count==0);
        return result;
    }
}
}
