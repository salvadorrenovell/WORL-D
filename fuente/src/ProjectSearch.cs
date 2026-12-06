using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace WorldDesktop {
internal sealed class SearchSource {
    internal readonly Tuple<string,string> Key;
    internal readonly D Record,Member;
    internal readonly string Section,Label,Raw,Heading;
    internal readonly bool Html,Archived;

    internal SearchSource(D record,string field,string section,string label,string raw,bool html=false,D member=null){
        Record=record;Member=member;Section=section;Label=label;Raw=raw;Html=html;Archived=Model.IsArchived(record);
        Key=Tuple.Create(Model.S(record,"id"),field);
        string context=Model.S(record,section=="Manuscrito"?"act":section=="Universo"?"cat":"when");
        Heading=Model.Name(record)+(context==""?"":" · "+context)+(Archived?" · Archivada":"");
    }
}

internal sealed class SearchHit {
    internal readonly SearchSource Source;
    internal readonly string Content;
    internal readonly int Offset,Length;
    internal SearchHit(SearchSource source,string content,int offset,int length){
        Source=source;Content=content;Offset=offset;Length=length;
    }
    internal string Match {get{return Content.Substring(Offset,Length);}}
    internal string Snippet(){
        int left=Math.Max(0,Offset-38),right=Math.Min(Content.Length,Offset+Length+65);
        if(left>0&&Char.IsLowSurrogate(Content[left])&&Char.IsHighSurrogate(Content[left-1]))left--;
        if(right<Content.Length&&Char.IsLowSurrogate(Content[right])&&Char.IsHighSurrogate(Content[right-1]))right++;
        return ((left>0?"…":"")+Content.Substring(left,Offset-left)+"«"+Match+"»"+
            Content.Substring(Offset+Length,right-Offset-Length)+(right<Content.Length?"…":""))
            .Replace('\r',' ').Replace('\n',' ').Replace(ManuscriptImage.Marker,'◼');
    }
}

internal sealed class SearchPage {
    internal readonly List<SearchHit> Hits=new List<SearchHit>();
    internal long Total;
}

internal sealed class ProjectSearchIndex {
    sealed class Document {
        internal SearchSource Source;
        internal readonly string Content,Folded;
        internal readonly HashSet<ulong> Terms;
        internal Document(SearchSource source){
            Source=source;Content=source.Html?Model.Plain(source.Raw):source.Raw;
            string folded=Content.ToUpperInvariant();
            Folded=folded.Length==Content.Length?folded:null;
            Terms=Folded==null?new HashSet<ulong>():new HashSet<ulong>(Grams(Folded));
        }
    }

    readonly object gate=new object();
    readonly Dictionary<Tuple<string,string>,Document> documents=new Dictionary<Tuple<string,string>,Document>();
    readonly Dictionary<ulong,HashSet<Document>> postings=new Dictionary<ulong,HashSet<Document>>();
    List<Document> order=new List<Document>();
    long version=Int64.MinValue;

    static IEnumerable<ulong> Grams(string value){
        for(int i=2;i<value.Length;i++)yield return ((ulong)value[i-2]<<32)|((ulong)value[i-1]<<16)|value[i];
    }
    void Attach(Document document){
        foreach(ulong gram in document.Terms){
            HashSet<Document> list;
            if(!postings.TryGetValue(gram,out list))postings[gram]=list=new HashSet<Document>();
            list.Add(document);
        }
    }
    void Detach(Document document){
        foreach(ulong gram in document.Terms){
            var list=postings[gram];
            list.Remove(document);
            if(list.Count==0)postings.Remove(gram);
        }
    }

    // The snapshots carry primitive text and stable identities. No document model is read on a worker.
    internal int Synchronize(long revision,IEnumerable<SearchSource> sources){
        lock(gate){
            if(revision<=version)return 0;
            var next=new List<Document>();
            var keys=new HashSet<Tuple<string,string>>();
            int updated=0;
            foreach(var source in sources){
                if(source.Raw.Length==0)continue;
                if(!keys.Add(source.Key))throw new InvalidOperationException(Locale.T("Identificador de búsqueda repetido."));
                Document previous;
                if(documents.TryGetValue(source.Key,out previous)&&source.Raw==previous.Source.Raw&&source.Html==previous.Source.Html){
                    previous.Source=source;next.Add(previous);continue;
                }
                var document=new Document(source);
                if(previous!=null)Detach(previous);
                documents[source.Key]=document;Attach(document);next.Add(document);updated++;
            }
            foreach(var old in documents.Keys.Where(key=>!keys.Contains(key)).ToArray()){
                Detach(documents[old]);documents.Remove(old);
            }
            order=next;version=revision;
            return updated;
        }
    }

    internal SearchPage Find(string query,string section,bool includeArchived,long offset,int capacity,CancellationToken cancel){
        var result=new SearchPage();
        if(query.Length==0)return result;
        string folded=query.ToUpperInvariant();
        bool canIndex=folded.Length==query.Length;
        lock(gate){
            cancel.ThrowIfCancellationRequested();
            HashSet<Document> smallest=null;
            bool missing=false;
            if(canIndex){
                foreach(ulong gram in Grams(folded).Distinct()){
                    HashSet<Document> list;
                    if(!postings.TryGetValue(gram,out list)){missing=true;break;}
                    if(smallest==null||list.Count<smallest.Count)smallest=list;
                }
            }
            foreach(var document in order){
                cancel.ThrowIfCancellationRequested();
                var source=document.Source;
                if(section!=""&&section!=source.Section||!includeArchived&&source.Archived)continue;
                bool indexed=canIndex&&document.Folded!=null;
                if(indexed&&(missing||smallest!=null&&!smallest.Contains(document)))continue;
                var content=indexed?document.Folded:document.Content;
                var term=indexed?folded:query;
                var comparison=indexed?StringComparison.Ordinal:StringComparison.OrdinalIgnoreCase;
                for(int at=0;at<=content.Length-term.Length;){
                    int found=content.IndexOf(term,at,comparison);
                    if(found<0)break;
                    at=found+1;
                    if((result.Total&255)==0)cancel.ThrowIfCancellationRequested();
                    if(result.Total>=offset&&result.Hits.Count<capacity)
                        result.Hits.Add(new SearchHit(source,document.Content,found,term.Length));
                    result.Total++;
                }
            }
        }
        return result;
    }
}
}
