using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using D = System.Collections.Generic.Dictionary<string,object>;
using L = System.Collections.Generic.List<object>;

namespace WorldDesktop {
internal static class Footnotes {
    internal const string Key="footnotes";
    internal const string Relationship="http://schemas.openxmlformats.org/officeDocument/2006/relationships/footnotes";
    internal const string ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.footnotes+xml";
    const int Context=48;
    internal static IList<D> Read(D chapter){
        return chapter.ContainsKey(Key)?Model.Rows(chapter,Key).ToList():(IList<D>)new D[0];
    }
    internal static void Validate(D chapter){
        if(!chapter.ContainsKey(Key))return;
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var value in Model.A(chapter,Key)){
            var note=value as D;
            if(note==null||Model.S(note,"id")==""||!ids.Add(Model.S(note,"id"))||
                !new[]{"body","quote","left","right"}.All(k=>note.ContainsKey(k)&&note[k] is string))
                throw new InvalidDataException(Locale.F("Nota al pie inválida en {0}.", Model.Name(chapter)));
        }
    }
    static bool SplitsSurrogate(string text,int offset){
        return offset>0&&offset<text.Length&&Char.IsHighSurrogate(text[offset-1])&&Char.IsLowSurrogate(text[offset]);
    }
    internal static void Anchor(D note,string source,int start,int length){
        if(start<0||length<0||start>source.Length-length||SplitsSurrogate(source,start)||SplitsSurrogate(source,start+length))
            throw new InvalidDataException(Locale.T("Vuelve a seleccionar el pasaje completo de la nota."));
        int left=Math.Max(0,start-Context);
        if(SplitsSurrogate(source,left))left--;
        int end=start+length,right=Math.Min(source.Length,end+Context);
        if(SplitsSurrogate(source,right))right++;
        note["quote"]=source.Substring(start,length);
        note["left"]=source.Substring(left,start-left);
        note["right"]=source.Substring(end,right-end);
    }
    internal static D Create(string body,string source,int start,int length){
        var note=Model.Obj("id",Model.Id(),"body",body);
        Anchor(note,source,start,length);
        return note;
    }
    internal static int Locate(string source,D note){
        string quote=Model.S(note,"quote"),left=Model.S(note,"left"),right=Model.S(note,"right");
        // Search the joined context once, so identical citations cannot silently resolve to the wrong passage.
        string key=left+quote+right;
        if(key=="")return source.Length==0?0:-1;
        int found=-1;
        for(int p=0;p<=source.Length-key.Length;){
            int i=source.IndexOf(key,p,StringComparison.Ordinal);if(i<0)break;
            if((left!=""||i==0)&&(right!=""||i+key.Length==source.Length)){
                if(found>=0)return -1;
                found=i+left.Length;
            }
            p=i+1;
        }
        return found;
    }    internal static IList<Tuple<int,D>> Positions(D chapter,string source){
        return Read(chapter).Select(note=>{
            int start=Locate(source,note);
            if(start<0)throw new InvalidDataException(Locale.F("Hay una nota al pie sin anclaje inequívoco en «{0}». Revísala antes de continuar.", Model.Name(chapter)));
            return Tuple.Create(start+Model.S(note,"quote").Length,note);
        }).OrderBy(marker=>marker.Item1).ToList();
    }

}
internal sealed class WordFootnotes {
    readonly XNamespace w;
    internal readonly XElement Root;
    int count;
    internal WordFootnotes(XNamespace space){w=space;Root=new XElement(w+"footnotes");}
    internal bool Any{get{return count>0;}}
    XElement Mark(XName name){
        return new XElement(w+"r",new XElement(w+"rPr",new XElement(w+"vertAlign",new XAttribute(w+"val","superscript"))),new XElement(name));
    }
    internal XElement AddReference(string body){
        if(!Any){
            Root.Add(Special(-1,"separator","separator"));
            Root.Add(Special(0,"continuationSeparator","continuationSeparator"));
        }
        int id=++count;
        var note=new XElement(w+"footnote",new XAttribute(w+"id",id));
        string[] lines=body.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
        for(int i=0;i<lines.Length;i++){
            var p=new XElement(w+"p");note.Add(p);
            if(i==0)p.Add(Mark(w+"footnoteRef"));
            var fragments=(i==0?" "+lines[i]:lines[i]).Split('\t');
            var run=new XElement(w+"r");p.Add(run);
            for(int j=0;j<fragments.Length;j++){
                if(j>0)run.Add(new XElement(w+"tab"));
                if(fragments[j]!="")run.Add(new XElement(w+"t",new XAttribute(XNamespace.Xml+"space","preserve"),fragments[j]));
            }
        }
        Root.Add(note);
        var marker=Mark(w+"footnoteReference");marker.Element(w+"footnoteReference").SetAttributeValue(w+"id",id);
        return marker;
    }
    XElement Special(int id,string type,string mark){
        return new XElement(w+"footnote",new XAttribute(w+"type",type),new XAttribute(w+"id",id),
            new XElement(w+"p",new XElement(w+"r",new XElement(w+mark))));
    }
}
}
