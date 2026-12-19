using System.Xml.Linq;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using D=System.Collections.Generic.Dictionary<string,object>;
using L=System.Collections.Generic.List<object>;

namespace WorldDesktop {
internal sealed class ManuscriptReplacement {
    const string Journal="manuscriptReplacement";
    static readonly string[] Keys={"html","nativeRtf","roles",Footnotes.Key,"comments","proposals"};

    internal sealed class Hit {
        internal readonly D Chapter;
        internal readonly string Source;
        internal readonly int Start,Length;
        internal Hit(D chapter,string source,int start,int length){
            Chapter=chapter;Source=source;Start=start;Length=length;
        }
        internal string Preview(string replacement){
            int left=Math.Max(0,Start-36),end=Start+Length,right=Math.Min(Source.Length,end+60);
            return (left>0?"…":"")+Source.Substring(left,Start-left)+"«"+replacement+"»"+
                Source.Substring(end,right-end)+(right<Source.Length?"…":"");
        }
    }

    internal static string Normalize(string value){return value.Replace("\r\n","\n").Replace('\r','\n');}
    static bool SplitsPair(string value,int index){
        return index>0&&index<value.Length&&Char.IsHighSurrogate(value[index-1])&&Char.IsLowSurrogate(value[index]);
    }
    static bool WordUnit(string value,int index){
        if(index<0||index>=value.Length)return false;
        if(SplitsPair(value,index))index--;
        int category=(int)CharUnicodeInfo.GetUnicodeCategory(value,index);
        return value[index]=='_'||(category>=(int)UnicodeCategory.UppercaseLetter&&category<=(int)UnicodeCategory.OtherNumber);
    }
    internal static IEnumerable<Hit> Find(D chapter,string source,string term,string replacement,bool matchCase,bool wholeWord){
        if(term.Length==0)yield break;
        var comparison=matchCase?StringComparison.Ordinal:StringComparison.OrdinalIgnoreCase;
        for(int p=0;p<=source.Length-term.Length;){
            int found=source.IndexOf(term,p,comparison);
            if(found<0)yield break;
            int end=found+term.Length;
            bool matches=!SplitsPair(source,found)&&!SplitsPair(source,end)&&
                source.IndexOf(ManuscriptImage.Marker,found,term.Length)<0&&
                (!wholeWord||!WordUnit(source,found-1)&&!WordUnit(source,end));
            if(matches&&(replacement.Length!=term.Length||String.CompareOrdinal(source,found,replacement,0,term.Length)!=0))
                yield return new Hit(chapter,source,found,term.Length);
            p=matches?end:found+1;
        }
    }

    internal static List<Hit> Preview(IEnumerable<D> chapters,string term,string replacement,bool matchCase,bool wholeWord){
        var results=new List<Hit>();
        using(var draft=CreateEditor()){
            string empty=draft.Rtf;
            foreach(var chapter in chapters){
                LoadDraft(draft,chapter,empty);
                results.AddRange(Find(chapter,ImagePositions.Text(draft),term,replacement,matchCase,wholeWord));
            }
        }
        return results;
    }
    static RichTextBox CreateEditor(){
        return new RichTextBox{MaxLength=Int32.MaxValue,DetectUrls=false,Font=new Font("Georgia",13)};
    }
    static void LoadDraft(RichTextBox draft,D chapter,string empty){
        if(!Model.S(chapter,"nativeRtf").StartsWith(@"{\rtf",StringComparison.Ordinal))draft.Rtf=empty;
        RichDocument.LoadChapter(draft,chapter);
    }
    static D Snapshot(D chapter){
        var result=new D();
        foreach(string key in Keys)if(chapter.ContainsKey(key))result[key]=chapter[key];
        return result;
    }
    static string Stamp(D state){
        // Native RTF can be created after comments or roles. Always use the same field order.
        return OrderedStamp(Snapshot(state));
    }
    static bool MatchesJournal(D chapter,D record){
        string expected=Model.S(record,"after");
        if(Stamp(chapter)==expected)return true;
        // Older builds appended the newly created RTF field last. Compare every
        // tracked value in that historical order, without changing the chapter.
        var before=(D)record["before"];
        if(before.ContainsKey("nativeRtf")||!chapter.ContainsKey("nativeRtf"))return false;
        var legacy=new D();
        foreach(string key in Keys)if(key!="nativeRtf"&&chapter.ContainsKey(key))legacy[key]=chapter[key];
        legacy["nativeRtf"]=chapter["nativeRtf"];
        return OrderedStamp(legacy)==expected;
    }
    static string OrderedStamp(D state){
        using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(Model.Encode(state))));
    }
    static void Write(D chapter,D state){
        foreach(string key in Keys){
            object value;
            if(state.TryGetValue(key,out value))chapter[key]=value;
            else chapter.Remove(key);
        }
    }

    static int Map(IList<Hit> edits,int[] shifts,int position,int insertedLength,bool trailing){
        int low=0,high=edits.Count;
        while(low<high){
            int middle=(low+high)/2;
            if(edits[middle].Start<position)low=middle+1;else high=middle;
        }
        if(low>0){
            var previous=edits[low-1];
            if(position<previous.Start+previous.Length)return previous.Start+shifts[low-1]+(trailing?insertedLength:0);
        }
        return position+shifts[low];
    }
    static L MapRoles(L previous,string source,IList<Hit> edits,string replacement){
        Func<int,object> role=index=>index<previous.Count?previous[index]:"";
        var result=new L{role(0)};
        int cursor=0,originalLine=0;
        Action<int,bool> consume=(end,copy)=>{
            while(cursor<end){
                if(source[cursor++]!='\n')continue;
                originalLine++;
                if(copy)result.Add(role(originalLine));
            }
        };
        int insertedLines=replacement.Count(ch=>ch=='\n');
        foreach(var hit in edits){
            consume(hit.Start,true);
            for(int i=0;i<insertedLines;i++)result.Add(result.Last());
            consume(hit.Start+hit.Length,false);
        }
        consume(source.Length,true);
        return result;
    }
    static L MapAnnotations(L originals,string key,string source,string result,IList<Hit> edits,int[] shifts,int length){
        var mapped=new L();
        foreach(D original in originals){
            bool isProposal=key=="proposals",isNote=key==Footnotes.Key;
            string quote=Model.S(original,isProposal?"before":"quote");
            if(!isNote&&(!isProposal&&quote==""||!original.ContainsKey("left")||!original.ContainsKey("right"))){
                mapped.Add(original);continue;
            }
            var anchor=new D(original);
            if(isProposal)anchor["quote"]=quote;
            int start=Footnotes.Locate(source,anchor);
            if(start<0){mapped.Add(original);continue;}
            int end=start+quote.Length;
            int moved=Map(edits,shifts,start,length,quote.Length==0);
            int movedEnd=Map(edits,shifts,end,length,true);
            int size=movedEnd-moved;
            if(isProposal&&(size!=quote.Length||String.CompareOrdinal(result,moved,quote,0,size)!=0)||
                !isNote&&!isProposal&&size==0){mapped.Add(original);continue;}
            Footnotes.Anchor(anchor,result,moved,size);
            if(Footnotes.Locate(result,anchor)!=moved){
                if(isNote)throw new InvalidDataException(Locale.T("Una nota al pie quedaría con un anclaje ambiguo. Reduce la selección de coincidencias."));
                mapped.Add(original);continue;
            }
            if(isProposal){
                object previousQuote;
                if(original.TryGetValue("quote",out previousQuote))anchor["quote"]=previousQuote;
                else anchor.Remove("quote");
            }
            mapped.Add(anchor);
        }
        return mapped;
    }

    static D Stage(RichTextBox draft,D chapter,IList<Hit> hits,string replacement,string empty){
        LoadDraft(draft,chapter,empty);
        string source=ImagePositions.Text(draft);
        if(hits.Any(hit=>hit.Source!=source))throw new InvalidDataException(Locale.F("El capítulo «{0}» cambió. Vuelve a revisar la búsqueda.", Model.Name(chapter)));
        int cursor=0;
        var expected=new StringBuilder(source.Length);
        foreach(var hit in hits){
            if(hit.Start<cursor||hit.Length<0||hit.Start>source.Length-hit.Length||
                SplitsPair(source,hit.Start)||SplitsPair(source,hit.Start+hit.Length))
                throw new InvalidDataException(Locale.T("Se solapan dos coincidencias. Repite la búsqueda."));
            expected.Append(source,cursor,hit.Start-cursor).Append(replacement);
            cursor=hit.Start+hit.Length;
        }
        expected.Append(source,cursor,source.Length-cursor);
        for(int i=hits.Count-1;i>=0;i--){
            var hit=hits[i];
            if(hit.Length==0){draft.Select(hit.Start,0);draft.SelectedText=replacement;}
            else NativeType.ReplaceRange(draft,hit.Start,hit.Length,replacement,SplitsPair(source,hit.Start+1));
        }
        string result=ImagePositions.Text(draft);
        if(result!=expected.ToString())throw new InvalidDataException(Locale.F("El editor no pudo aplicar el resultado previsto en «{0}».", Model.Name(chapter)));
        return BuildState(draft,chapter,hits,replacement,source,result);
    }

    static D BuildState(RichTextBox draft,D chapter,IList<Hit> hits,string replacement,string source,string result){
        var state=Snapshot(chapter);
        state["html"]=Model.Html(result);state["nativeRtf"]=draft.Rtf;
        if(state.ContainsKey("roles"))state["roles"]=MapRoles((L)state["roles"],source,hits,replacement);
        var shifts=new int[hits.Count+1];
        for(int i=0;i<hits.Count;i++)shifts[i+1]=shifts[i]+replacement.Length-hits[i].Length;
        foreach(string key in new[]{Footnotes.Key,"comments","proposals"}){
            if(state.ContainsKey(key))state[key]=MapAnnotations((L)state[key],key,source,result,hits,shifts,replacement.Length);
        }
        return state;
    }

    internal static D Last(D book){
        object record;
        return book!=null&&book.TryGetValue(Journal,out record)?record as D:null;
    }
    internal static void Apply(D book,IEnumerable<Hit> selected,string replacement,D acceptance=null){
        if(replacement.IndexOf(ManuscriptImage.Marker)>=0)throw new InvalidDataException(Locale.T("El reemplazo de texto no admite imágenes pegadas."));
        var chapters=Model.Rows(book,"chapters").ToArray();
        var planned=new Dictionary<D,D>();
        var before=new L();
        using(var editor=CreateEditor()){
            string empty=editor.Rtf;
            foreach(var group in selected.GroupBy(hit=>hit.Chapter)){
                var chapter=group.Key;
                if(!chapters.Contains(chapter))throw new InvalidDataException(Locale.T("Uno de los capítulos ya no está en la novela."));
                var state=Stage(editor,chapter,group.OrderBy(hit=>hit.Start).ToArray(),replacement,empty);
                if(acceptance!=null){
                    var proposals=Model.A(state,"proposals");
                    int index=proposals.FindIndex(row=>Model.S((D)row,"id")==Model.S(acceptance,"id"));
                    if(index<0)throw new InvalidDataException(Locale.T("La propuesta ya no está disponible."));
                    var decision=new D((D)proposals[index]);
                    decision["state"]="Aceptada";decision["changedUtc"]=DateTime.UtcNow.ToString("o");
                    proposals[index]=decision;
                }
                planned.Add(chapter,state);
                before.Add(Model.Obj("id",Model.S(chapter,"id"),"before",Model.DecodeObject(Model.Encode(Snapshot(chapter))),
                    "after",Stamp(state),"matches",group.Count()));
            }
        }
        if(planned.Count==0)return;
        Commit(book,chapters,planned,Model.Obj("chapters",before,"operation",acceptance==null?"replacement":"proposal"));
    }
    internal static void ApplyImage(D book,D chapter,int start,int length,ManuscriptImage image){
        var chapters=Model.Rows(book,"chapters").ToArray();
        if(!chapters.Contains(chapter))throw new InvalidDataException(Locale.T("El capítulo ya no está en la novela."));
        using(var draft=CreateEditor()){
            string emptyRtf=draft.Rtf;LoadDraft(draft,chapter,emptyRtf);
            string source=ImagePositions.Text(draft),marker=ManuscriptImage.Marker.ToString();
            if(start<0||start>source.Length-length||length<0||length>1||SplitsPair(source,start)||
                length==1&&source[start]!=ManuscriptImage.Marker)
                throw new InvalidDataException(Locale.T("Selecciona el cursor o una sola imagen."));
            string expected=source.Remove(start,length).Insert(start,marker);
            string result=null;
            // Each attempt starts from the original chapter. Nothing is committed until the RTF round trip succeeds.
            for(int attempt=0;attempt<2;attempt++){
                if(attempt!=0)LoadDraft(draft,chapter,emptyRtf);
                draft.Select(start,length);
                draft.SelectedRtf=attempt==0?image.InlineRtf():image.WindowsRtf();
                result=ImagePositions.Text(draft);
                if(result==expected&&ImagePositions.Read(draft).Contains(start))break;
                if(attempt==1)throw new InvalidDataException((result==expected?"IMAGE_OBJECT ":result.Length!=expected.Length?"IMAGE_LENGTH ":"IMAGE_POSITION ")+Locale.T("El editor no pudo insertar la imagen en esta posición."));
            }
            var state=BuildState(draft,chapter,new[]{new Hit(chapter,source,start,length)},marker,source,result);
            draft.Rtf=(string)state["nativeRtf"];
            if(ImagePositions.Text(draft)!=result||!ImagePositions.Read(draft).Contains(start))
                throw new InvalidDataException(Locale.T("El editor no pudo guardar la imagen en el formato del proyecto."));
            ImagePositions.At(draft,start);
            var journal=Model.Obj("operation","image","chapters",new L{Model.Obj("id",Model.S(chapter,"id"),
                "before",Model.DecodeObject(Model.Encode(Snapshot(chapter))),"after",Stamp(state),"matches",1)});
            Commit(book,chapters,new Dictionary<D,D>{{chapter,state}},journal);
        }
    }
    internal static int ApplyTable(D book,D chapter,int start,int length,int rows,int columns){
        var chapters=Model.Rows(book,"chapters").ToArray();
        if(!chapters.Contains(chapter))throw new InvalidDataException(Locale.T("El capítulo ya no está en la novela."));
        using(var draft=CreateEditor()){
            LoadDraft(draft,chapter,draft.Rtf);
            string source=ImagePositions.Text(draft);
            if(start<0||length<0||start>source.Length-length||SplitsPair(source,start))
                throw new InvalidDataException(Locale.T("Selecciona una posición válida del manuscrito."));
            draft.Select(start,length);
            if(length==0)ManuscriptTables.Insert(draft,rows,columns,new BookPage(book));
            else draft.SelectedText="";
            string result=ImagePositions.Text(draft);
            int inserted=result.Length-source.Length+length;
            if(inserted<0||String.CompareOrdinal(source,0,result,0,start)!=0||
                String.CompareOrdinal(source,start+length,result,start+inserted,source.Length-start-length)!=0)
                throw new InvalidDataException(Locale.T("La operación cambiaría contenido fuera de la tabla."));
            if(length>0&&inserted>0)throw new InvalidDataException(Locale.T("El motor no pudo eliminar la tabla completa."));
            var edit=new Hit(chapter,source,start,length);
            var state=BuildState(draft,chapter,new[]{edit},result.Substring(start,inserted),source,result);
            int caret=draft.SelectionStart;
            draft.Rtf=(string)state["nativeRtf"];
            if(ImagePositions.Text(draft)!=result)
                throw new InvalidDataException(Locale.T("El editor no pudo guardar las celdas y el texto de la tabla."));
            var journal=Model.Obj("operation","table","chapters",new L{Model.Obj("id",Model.S(chapter,"id"),
                "before",Model.DecodeObject(Model.Encode(Snapshot(chapter))),"after",Stamp(state),"matches",1)});
            Commit(book,chapters,new Dictionary<D,D>{{chapter,state}},journal);
            return caret;
        }
    }
    static void Commit(D book,D[] chapters,Dictionary<D,D> planned,D journal){
        var projected=new D(book);
        projected[Journal]=journal;
        projected["chapters"]=chapters.Select(chapter=>{
            D state;
            if(!planned.TryGetValue(chapter,out state))return (object)chapter;
            var copy=new D(chapter);Write(copy,state);return copy;
        }).ToList();
        ValidateStored(projected);ProjectStorage.CheckSize(projected);
        foreach(var pair in planned)Write(pair.Key,pair.Value);
        book[Journal]=journal;
    }
    internal static void Undo(D book){
        var operation=Last(book);
        if(operation==null)throw new InvalidDataException(Locale.T("No hay un cambio de manuscrito por recuperar."));
        var chapters=Model.Rows(book,"chapters").ToDictionary(chapter=>Model.S(chapter,"id"),StringComparer.Ordinal);
        var records=Model.Rows(operation,"chapters").ToArray();
        foreach(var record in records){
            D chapter;
            if(!chapters.TryGetValue(Model.S(record,"id"),out chapter)||!MatchesJournal(chapter,record))
                throw new InvalidDataException(Locale.T("Un capítulo afectado tiene cambios posteriores. Se conserva el estado actual."));
        }
        foreach(var record in records)Write(chapters[Model.S(record,"id")],(D)record["before"]);
        book.Remove(Journal);
    }
    internal static void ValidateStored(D book){
        if(!book.ContainsKey(Journal))return;
        var record=Last(book);
        var records=record!=null&&record.ContainsKey("chapters")?record["chapters"] as L:null;
        if(records==null||records.Count==0)throw new InvalidDataException(Locale.T("Historial de cambios del manuscrito inválido."));
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var row in records){
            var change=row as D;
            string id=Model.S(change,"id");object raw;
            if(id==""||!ids.Add(id)||Model.S(change,"after").Length!=44||!change.TryGetValue("before",out raw)||!(raw is D)||
                !change.ContainsKey("matches")||!(change["matches"] is int)||(int)change["matches"]<=0)
                throw new InvalidDataException(Locale.T("Capítulo inválido en el historial de reemplazo."));
            var before=(D)raw;
            foreach(string key in before.Keys){
                object value=before[key];
                if(!Keys.Contains(key)||((key=="html"||key=="nativeRtf")?!(value is string):
                    !(value is L)||((L)value).Any(item=>key=="roles"?!(item is string):!(item is D))))
                    throw new InvalidDataException(Locale.T("Contenido anterior inválido en el historial de reemplazo."));
            }
            Footnotes.Validate(before);
        }
    }
}

internal sealed class ChapterComparison {
    internal sealed class Difference {
        internal readonly int OldLine,OldCount,NewLine,NewCount;
        internal Difference(int oldLine,int oldCount,int newLine,int newCount){
            OldLine=oldLine;OldCount=oldCount;NewLine=newLine;NewCount=newCount;
        }
        internal string Caption(){
            if(OldCount==0)return "Añadido · actual "+Span(NewLine,NewCount);
            if(NewCount==0)return "Eliminado · anterior "+Span(OldLine,OldCount);
            return "Modificado · anterior "+Span(OldLine,OldCount)+" · actual "+Span(NewLine,NewCount);
        }
        static string Span(int offset,int count){return count==1?(offset+1).ToString():(offset+1)+"–"+(offset+count);}
    }

    readonly string[] before,after;
    readonly int[] oldOffsets,newOffsets;
    readonly List<Difference> changes=new List<Difference>();
    int comparisonBudget=1500000;
    internal IEnumerable<Difference> Differences{get{return changes;}}

    internal ChapterComparison(string[] previous,string[] current){
        before=previous;after=current;
        Compare(0,before.Length,0,after.Length,0);
    }
    internal ChapterComparison(string previous,string current){
        before=previous.Split('\n');after=current.Split('\n');
        oldOffsets=Offsets(before);newOffsets=Offsets(after);
        Compare(0,before.Length,0,after.Length,0);
    }
    static int[] Offsets(string[] lines){
        var offsets=new int[lines.Length+1];
        for(int i=0;i<lines.Length;i++)offsets[i+1]=offsets[i]+lines[i].Length+(i+1<lines.Length?1:0);
        return offsets;
    }
    internal void Select(RichTextBox oldView,RichTextBox newView,Difference change){
        SelectLines(oldView,oldOffsets,change.OldLine,change.OldCount);
        SelectLines(newView,newOffsets,change.NewLine,change.NewCount);
    }
    static void SelectLines(RichTextBox view,int[] offsets,int line,int count){
        int start=offsets[line];view.Select(start,offsets[line+count]-start);view.ScrollToCaret();
    }
    void Add(int oi,int oe,int ni,int ne){
        if(oi!=oe||ni!=ne)changes.Add(new Difference(oi,oe-oi,ni,ne-ni));
    }
    void Compare(int oi,int oe,int ni,int ne,int depth){
        while(oi<oe&&ni<ne&&before[oi]==after[ni]){oi++;ni++;}
        while(oi<oe&&ni<ne&&before[oe-1]==after[ne-1]){oe--;ne--;}
        if(oi==oe||ni==ne){Add(oi,oe,ni,ne);return;}
        int n=oe-oi,m=ne-ni;
        long cells=(long)(n+1)*(m+1);
        if(cells<=comparisonBudget){
            comparisonBudget-=(int)cells;
            var lengths=new int[n+1,m+1];
            for(int i=n-1;i>=0;i--)
                for(int j=m-1;j>=0;j--)
                    lengths[i,j]=before[oi+i]==after[ni+j]?1+lengths[i+1,j+1]:Math.Max(lengths[i+1,j],lengths[i,j+1]);
            int l=0,r=0,oldStart=0,newStart=0;
            while(l<n&&r<m){
                if(before[oi+l]==after[ni+r]){
                    Add(oi+oldStart,oi+l,ni+newStart,ni+r);oldStart=++l;newStart=++r;
                }else if(lengths[l+1,r]>=lengths[l,r+1])l++;
                else r++;
            }
            Add(oi+oldStart,oe,ni+newStart,ne);
            return;
        }
        // Unique lines give reliable anchors without allocating a quadratic table for large chapters.
        if(depth>=32){Add(oi,oe,ni,ne);return;}
        var anchors=Anchors(oi,oe,ni,ne);
        if(anchors.Count==0){Add(oi,oe,ni,ne);return;}
        foreach(var anchor in anchors){
            Compare(oi,anchor.Item1,ni,anchor.Item2,depth+1);oi=anchor.Item1+1;ni=anchor.Item2+1;
        }
        Compare(oi,oe,ni,ne,depth+1);
    }
    static Dictionary<string,int> Unique(string[] lines,int start,int end){
        var found=new Dictionary<string,int>(StringComparer.Ordinal);
        for(int i=start;i<end;i++)found[lines[i]]=found.ContainsKey(lines[i])?-1:i;
        return found;
    }
    List<Tuple<int,int>> Anchors(int oi,int oe,int ni,int ne){
        var old=Unique(before,oi,oe);var next=Unique(after,ni,ne);
        var candidates=new List<Tuple<int,int>>();
        for(int i=oi;i<oe;i++){
            string line=before[i];int match;
            if(line!=""&&old[line]==i&&next.TryGetValue(line,out match)&&match>=0)candidates.Add(Tuple.Create(i,match));
        }
        if(candidates.Count==0)return candidates;
        var tails=new List<int>();var predecessor=new int[candidates.Count];
        for(int i=0;i<candidates.Count;i++){
            int low=0,high=tails.Count;
            while(low<high){
                int mid=(low+high)/2;
                if(candidates[tails[mid]].Item2<candidates[i].Item2)low=mid+1;else high=mid;
            }
            predecessor[i]=low==0?-1:tails[low-1];
            if(low==tails.Count)tails.Add(i);else tails[low]=i;
        }
        var result=new List<Tuple<int,int>>();
        for(int i=tails.Last();i>=0;i=predecessor[i])result.Add(candidates[i]);
        result.Reverse();
        return result;
    }
}

internal sealed class DrawerTab : Button {
    internal DrawerTab(){Text="Inspector";FlatStyle=FlatStyle.Flat;BackColor=Surface.Dark;ForeColor=Surface.ChromeInk;Cursor=Cursors.Hand;TabStop=true;}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        using(var background=new SolidBrush(Focused?Surface.Navy:Surface.Dark))g.FillRectangle(background,e.ClipRectangle);
        int middle=Height/2;var state=g.Save();
        g.TranslateTransform(Width/2f,middle);g.RotateTransform(-90);
        using(var brush=new SolidBrush(Focused?Color.White:Surface.ChromeInk))using(var format=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center})
            g.DrawString(Text,Font,brush,new RectangleF(-Height/2f,-Width/2f,Height,Width),format);
        g.Restore(state);using(var p=new Pen(Surface.Canary,2))g.DrawLine(p,1,middle-14,1,middle+14);
        if(Focused)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-3,-3),Color.White,Surface.Dark);
    }
}

internal sealed class BookPage {
    internal static readonly string[] Papers={"A4","A5","15 × 21 cm","6 × 9 pulgadas","Personalizado"};
    internal static readonly string[] PaperKeys={"A4","A5","150x210","6x9","custom"};
    internal static readonly string[] MarginKeys={"marginTopMm","marginRightMm","marginBottomMm","marginLeftMm"};
    internal static readonly string[] AlignKeys={"left","center","right"};
    internal static readonly string[] AlignLabels={"Izquierda","Centro","Derecha"};
    internal static readonly string[] NumberKeys={"decimal","lowerRoman","upperRoman"};
    internal static readonly string[] NumberLabels={"1, 2, 3","i, ii, iii","I, II, III"};
    static readonly double[] Widths={210,148,150,152.4},Heights={297,210,210,228.6};

    internal readonly string Paper,HeaderAlign,FooterAlign,NumberFormat;
    internal readonly double Width,Height,Top,Right,Bottom,Left;
    internal readonly int FirstNumber;
    internal double ContentWidth {get{return Width-Left-Right;}}
    internal double ContentHeight {get{return Height-Top-Bottom;}}
    internal string PaperLabel {get{return Papers[Array.IndexOf(PaperKeys,Paper)];}}

    internal static int HeadingSize(D book,int fallback){
        int pt;return Int32.TryParse(Model.S(book,"headingPoints"),out pt)&&pt>=10&&pt<=48?pt:fallback;
    }
    internal BookPage(D book){
        int index=Math.Max(0,Array.IndexOf(PaperKeys,Model.S(book,"paper")));Paper=PaperKeys[index];
        Width=index==4?Measure(book,"paperWidthMm",100,450,210):Widths[index];
        Height=index==4?Measure(book,"paperHeightMm",100,450,297):Heights[index];
        double margin=Measure(book,"marginMm",12,35,23);
        Top=Measure(book,MarginKeys[0],8,45,margin);Right=Measure(book,MarginKeys[1],8,45,margin);
        Bottom=Measure(book,MarginKeys[2],8,45,margin);Left=Measure(book,MarginKeys[3],8,45,margin);
        if(ContentWidth<50){Right=Left=Math.Min(margin,(Width-50)/2);}
        if(ContentHeight<50){Top=Bottom=Math.Min(margin,(Height-50)/2);}
        HeaderAlign=Choice(book,"pageHeaderAlign",AlignKeys,"left");
        FooterAlign=Choice(book,"pageFooterAlign",AlignKeys,"center");
        NumberFormat=Choice(book,"pageNumberFormat",NumberKeys,"decimal");
        int first;FirstNumber=Int32.TryParse(Model.S(book,"pageFirstNumber"),out first)&&first>=1&&first<=3999?first:1;
    }
    static string Choice(D book,string key,string[] options,string fallback){
        string value=Model.S(book,key);return Array.IndexOf(options,value)<0?fallback:value;
    }
    static double Measure(D book,string key,double min,double max,double fallback){
        double value;return TryMeasure(Model.S(book,key),min,max,out value)?value:fallback;
    }
    internal static bool TryMeasure(string text,double min,double max,out double value){
        return Double.TryParse(text.Trim().Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out value)
            && value>=min && value<=max;
    }
    internal static string HeaderText(D book){
        return book!=null&&book.ContainsKey("pageHeader")?Model.S(book,"pageHeader"):Model.S(book,"name");
    }
    internal static bool ShowPageNumbers(D book){
        return !String.Equals(Model.S(book,"pageNumbers"),"false",StringComparison.OrdinalIgnoreCase);
    }
    internal string Number(int page){
        long value=(long)FirstNumber+page-1;
        if(NumberFormat=="decimal"||value>3999||value<1)return value.ToString(CultureInfo.InvariantCulture);
        int[] values={1000,900,500,400,100,90,50,40,10,9,5,4,1};
        string[] symbols={"M","CM","D","CD","C","XC","L","XL","X","IX","V","IV","I"};
        var roman=new StringBuilder();
        for(int i=0;i<values.Length;i++)
            while(value>=values[i]){roman.Append(symbols[i]);value-=values[i];}
        return NumberFormat=="lowerRoman"?roman.ToString().ToLowerInvariant():roman.ToString();
    }
    internal static string FooterText(D book,int page){
        string caption=Model.S(book,"pageFooter");
        if(!ShowPageNumbers(book))return caption;
        string number=new BookPage(book).Number(page);
        return caption==""?number:caption+"   ·   "+number;
    }
    internal static ContentAlignment ScreenAlign(string align){
        return align=="right"?ContentAlignment.MiddleRight:align=="center"?ContentAlignment.MiddleCenter:ContentAlignment.MiddleLeft;
    }
    internal static StringAlignment PrintAlign(string align){
        return align=="right"?StringAlignment.Far:align=="center"?StringAlignment.Center:StringAlignment.Near;
    }
    public static int Twips(double mm){return (int)Math.Round(mm*1440.0/25.4);}
    public static int Units(double mm){return (int)Math.Round(mm*100.0/25.4);}
}
internal class PaperText:RichTextBox {
    internal event Action<int> Turn;
    public override string Text {
        get{return IsHandleCreated?ManuscriptTables.Text(this):base.Text;}
        set{base.Text=value;}
    }
    protected override bool ProcessDialogKey(Keys keyData){
        if((keyData==Keys.Tab||keyData==(Keys.Shift|Keys.Tab))&&ManuscriptTables.MoveCell(this,keyData==Keys.Tab))return true;
        return base.ProcessDialogKey(keyData);
    }
    protected override void OnMouseWheel(MouseEventArgs e){if(Turn!=null&&ModifierKeys==Keys.None)Turn(e.Delta>0?-1:1);else if(ModifierKeys!=Keys.Control)base.OnMouseWheel(e);}
}
internal sealed class PageRuler : Control {
    readonly PaperDesk desk;
    readonly bool horizontal;
    internal PageRuler(PaperDesk page,bool across){
        desk=page;horizontal=across;Dock=DockStyle.Fill;Margin=Padding.Empty;TabStop=false;
        AccessibleName=across?Locale.T("Regla horizontal en centímetros"):Locale.T("Regla vertical en centímetros");
        AccessibleRole=AccessibleRole.Graphic;BackColor=Surface.Mist;
        SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);Rectangle sheet=desk.PageBounds;BookPage paper=desk.PageGeometry;
        double mm=horizontal?paper.Width:paper.Height;
        int origin=horizontal?sheet.Left:sheet.Top,length=horizontal?sheet.Width:sheet.Height;
        if(length<=0)return;
        double scale=(double)length/mm;
        Func<double,int> at=unit=>origin+(int)Math.Round(unit*scale);
        int edge=(horizontal?Height:Width)-1;
        var g=e.Graphics;
        using(var margins=new SolidBrush(Surface.Tint))
        using(var line=new Pen(Surface.Muted))
        using(var marker=new Pen(Surface.Navy,2)){
            g.FillRectangle(margins,horizontal?new Rectangle(origin,0,length,Height):new Rectangle(0,origin,Width,length));
            int a=at(horizontal?paper.Left:paper.Top),b=at(mm-(horizontal?paper.Right:paper.Bottom));
            using(var field=new SolidBrush(Surface.Canvas))g.FillRectangle(field,horizontal?new Rectangle(a,0,b-a,Height):new Rectangle(0,a,Width,b-a));
            int step=scale>=3?1:5;
            for(int i=0;i<=mm;i+=step){
                int pos=at(i),tick=i%10==0?7:i%5==0?5:3;
                if(horizontal)g.DrawLine(line,pos,edge,pos,edge-tick);else g.DrawLine(line,edge,pos,edge-tick,pos);
                if(i%10==0 && (scale*10>=Font.Height*1.6 || (i%20==0&&scale*20>=Font.Height*1.6) || i%50==0)){
                    string label=(i/10).ToString();
                    Rectangle box=horizontal?new Rectangle(pos+2,0,Math.Max(16,(int)(scale*10)),edge-5):
                        new Rectangle(0,pos+1,Math.Max(1,edge-6),Font.Height+2);
                    TextRenderer.DrawText(g,label,Font,box,Surface.Muted,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|
                        (horizontal?TextFormatFlags.VerticalCenter:TextFormatFlags.HorizontalCenter));
                }
            }
            foreach(int pos in new[]{a,b}){
                if(horizontal)g.DrawLine(marker,pos,edge,pos,edge-10);else g.DrawLine(marker,edge,pos,edge-10,pos);
            }
        }
    }
}

internal sealed class PaperDesk:ScrollSurface {
    [StructLayout(LayoutKind.Sequential)]struct Position{public int X,Y;}
    [DllImport("user32.dll",EntryPoint="SendMessageW")]static extern IntPtr PointMessage(IntPtr hwnd,int message,IntPtr flag,ref Position pos);
    [DllImport("user32.dll",EntryPoint="SendMessageW")]static extern IntPtr Msg(IntPtr hwnd,int message,IntPtr flag,IntPtr data);
    readonly PaperText editor;
    readonly RichTextBox breakProbe=new RichTextBox{MaxLength=Int32.MaxValue};
    List<int> explicitBreaks=new List<int>();
    List<ManuscriptTables.Row> tableRows=new List<ManuscriptTables.Row>();
    bool breakCacheDirty=true;
    readonly Panel sheet=new PaintedPanel{BackColor=Color.White},clip=new PaintedPanel{BackColor=Color.White};
    readonly Label title=new Label{AutoEllipsis=true,ForeColor=Color.FromArgb(32,40,55),UseMnemonic=false};
    readonly Label header=new Label{ForeColor=Color.FromArgb(78,88,103),UseMnemonic=false,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft},footer=new Label{AutoEllipsis=true,ForeColor=Surface.Muted,TextAlign=ContentAlignment.MiddleCenter};
    D pageProject;
    readonly Timer timer=new Timer{Interval=100};
    readonly List<int> starts=new List<int>(),heights=new List<int>();
    BookPage geometry=new BookPage(null);int current,zoom=100,fontZoom=-1;Font headingFont,marginFont;bool autoFit=true;bool busy,invalid=true;
    internal Action<int,int> CountChanged;
    internal int MeasuredPages{get{LayoutPage();return starts.Count;}}
    internal int ZoomPercent{get{return zoom;}}
    internal Rectangle PageBounds{get{return sheet.Bounds;}}
    internal BookPage PageGeometry{get{return geometry;}}
    internal event Action RulersChanged;
    void RefreshRulers(){if(RulersChanged!=null)RulersChanged();}
    internal Action Rename;
    internal PaperDesk(PaperText input){
        editor=input;Dock=DockStyle.Fill;AutoScroll=true;BackColor=Surface.Desk;
        editor.Dock=DockStyle.None;editor.ScrollBars=RichTextBoxScrollBars.None;editor.WordWrap=true;
        editor.BorderStyle=BorderStyle.None;editor.BackColor=Color.White;
        Controls.Add(sheet);sheet.Controls.Add(clip);clip.Controls.Add(editor);
        title.Cursor=Cursors.Hand;title.DoubleClick+=(s,e)=>{if(Rename!=null)Rename();};sheet.Controls.Add(title);sheet.Controls.Add(header);sheet.Controls.Add(footer);
        sheet.Paint+=(s,e)=>{
            ControlPaint.DrawBorder(e.Graphics,sheet.ClientRectangle,Surface.Line,ButtonBorderStyle.Solid);
            if(current==0)using(var pen=new Pen(Surface.Canary,2))e.Graphics.DrawLine(pen,title.Left,title.Top-5,title.Left+Math.Max(12,title.Height/2),title.Top-5);
        };
        editor.TextChanged+=(s,e)=>InvalidateBreaks();editor.SelectionChanged+=(s,e)=>Schedule(false);
        editor.ContentsResized+=(s,e)=>{if(!busy)Schedule(true);};editor.Turn+=delta=>{
            int pos=-AutoScrollPosition.Y,max=Math.Max(0,AutoScrollMinSize.Height-ClientSize.Height);
            if((delta>0&&pos<max)||(delta<0&&pos>0))ScrollTo(new Point(-AutoScrollPosition.X,Math.Max(0,Math.Min(max,pos+delta*100))));
            else Step(delta);
        };
        timer.Tick+=(s,e)=>{timer.Stop();if(Visible)LayoutPage();};Resize+=(s,e)=>Schedule(false);
        VisibleChanged+=(s,e)=>{if(Visible)Schedule(true);};
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);if(sheet==null)return;
        Rectangle r=sheet.Bounds;
        for(int i=4;i>0;i--){var shadow=new Rectangle(r.Left+i,r.Top+i,r.Width,r.Height);
            using(var pen=new Pen(Color.FromArgb(15,Surface.Dark)))e.Graphics.DrawRectangle(pen,shadow);}
    }
    protected override void ViewportMoved(){base.ViewportMoved();RefreshRulers();}
    internal void Document(D book,D chapter){breakCacheDirty=true;pageProject=book;geometry=new BookPage(book);header.Text=BookPage.HeaderText(book);title.Text=Model.S(chapter,"title");Schedule(true);}
    internal void ScalePage(int percent){autoFit=percent==0;if(percent!=0)zoom=percent;Schedule(true);}
    internal void InvalidateBreaks(){breakCacheDirty=true;Schedule(true);}
    internal void Schedule(bool measure){invalid|=measure;if(!busy&&!IsDisposed&&!timer.Enabled)timer.Start();}
    int ScrollY(){var pos=new Position();PointMessage(editor.Handle,0x4dd,IntPtr.Zero,ref pos);return pos.Y;}
    int Line(int n){return Msg(editor.Handle,0xbb,(IntPtr)n,IntPtr.Zero).ToInt32();}
    int Y(int n,int scroll){return editor.GetPositionFromCharIndex(Math.Max(0,Line(n))).Y+scroll;}
    void Paginate(int first,int rest){
        starts.Clear();heights.Clear();int count=Math.Max(1,Msg(editor.Handle,0xba,IntPtr.Zero,IntPtr.Zero).ToInt32()),scroll=ScrollY();
        if(breakCacheDirty){
            string rtf=editor.Rtf;
            explicitBreaks.Clear();
            if(rtf.IndexOf(@"\pagebb",StringComparison.Ordinal)>=0){
                breakProbe.Rtf=rtf;explicitBreaks=NativeType.PageBreakStarts(breakProbe);
            }
            tableRows.Clear();
            if(rtf.Contains(@"\trowd")){
                try{tableRows=ManuscriptTables.Rows(editor.Text);}
                catch(InvalidDataException){/* Keep the native view available for unsupported pasted tables. */}
            }
            breakCacheDirty=false;
        }
        if(tableRows.Count>0&&PaginateTableRows(first,rest,count,scroll)){invalid=false;return;}
        var forced=explicitBreaks.Select(pos=>editor.GetLineFromCharIndex(pos)).Where(line=>line>0).Distinct().OrderBy(line=>line).ToArray();
        int n=0,k=0;
        while(n<count){
            int pos=Line(n);if(pos<0)break;
            int y=Y(n,scroll),limit=y+(n==0?first:rest);
            starts.Add(pos);heights.Add(y);
            int natural=NextPage(n,count,limit,Y(count-1,scroll)+(int)Math.Ceiling(editor.Font.Height*zoom/100.0),line=>Y(line,scroll));
            while(k<forced.Length&&forced[k]<=n)k++;
            n=k<forced.Length?Math.Min(natural,forced[k]):natural;
        }
        if(starts.Count==0){starts.Add(0);heights.Add(0);}invalid=false;
    }
    bool PaginateTableRows(int first,int rest,int lines,int scroll){
        var units=new List<int>();var tops=new List<int>();
        int rowIndex=0,lastPosition=-1;
        Action<int,int> add=(position,y)=>{
            if(position<=lastPosition)return;
            units.Add(position);tops.Add(tops.Count==0?y:Math.Max(tops[tops.Count-1],y));lastPosition=position;
        };
        Action<ManuscriptTables.Row> addRow=row=>{
            int position=row.CellStart(0);
            add(position,editor.GetPositionFromCharIndex(position).Y+scroll);
        };
        int lastBottom=Y(lines-1,scroll)+(int)Math.Ceiling(editor.Font.Height*zoom/100.0);
        for(int line=0;line<lines;line++){
            int position=Line(line);
            while(rowIndex<tableRows.Count&&position>=tableRows[rowIndex].End)addRow(tableRows[rowIndex++]);
            if(rowIndex<tableRows.Count&&position>=tableRows[rowIndex].Start)continue;
            if(position>=0)add(position,Y(line,scroll));
        }
        for(;rowIndex<tableRows.Count;rowIndex++)addRow(tableRows[rowIndex]);
        if(units.Count==0)return false;
        // An oversized row needs the normal line-by-line viewport.
        for(int i=0;i<units.Count;i++){
            int bottom=i+1<units.Count?tops[i+1]:lastBottom;
            if(bottom-tops[i]>rest)return false;
        }
        int forced=0;
        for(int i=0;i<units.Count;){
            starts.Add(units[i]);heights.Add(tops[i]);
            int limit=tops[i]+(i==0?first:rest);
            int next=NextPage(i,units.Count,limit,lastBottom,line=>tops[line]);
            while(forced<explicitBreaks.Count&&explicitBreaks[forced]<=units[i])forced++;
            if(forced<explicitBreaks.Count){
                int stop=units.BinarySearch(explicitBreaks[forced]);
                if(stop>i)next=Math.Min(next,stop);
            }
            i=next;
        }
        return true;
    }
    internal static int NextPage(int start,int count,int limit,int lastBottom,Func<int,int> top){
        int lo=start+1,hi=count;
        while(lo<hi){
            int mid=lo+(hi-lo)/2;
            if(top(mid)<=limit)lo=mid+1;else hi=mid;
        }
        if(lo<count)return lo-1>start?lo-1:start+1;
        if(start+1<count && lastBottom>limit)return count-1;
        return count;
    }
    internal int CurrentPage{get{return current;}}
    internal void Step(int delta){
        if(!Visible)return;
        LayoutPage();int index=Math.Max(0,Math.Min(starts.Count-1,current+delta));if(index==current)return;
        editor.Select(starts[index],0);ScrollTo(Point.Empty);LayoutPage();editor.Focus();
    }
    void LayoutPage(){
        if(busy||!Visible||ClientSize.Width<10)return;busy=true;
        try{
            float dpi;using(var g=CreateGraphics())dpi=g.DpiX;
            if(autoFit)zoom=Math.Max(35,Math.Min(125,(int)((ClientSize.Width-30)*2540f/(geometry.Width*dpi))));
            if(fontZoom!=zoom){
                var oldHeading=headingFont;var oldMargin=marginFont;
                headingFont=new Font("Georgia",18f*zoom/100,FontStyle.Bold);marginFont=new Font("Segoe UI",9f*zoom/100);
                title.Font=headingFont;header.Font=footer.Font=marginFont;
                if(oldHeading!=null)oldHeading.Dispose();if(oldMargin!=null)oldMargin.Dispose();fontZoom=zoom;
            }
            float scale=dpi*zoom/2540f;
            int w=(int)Math.Round(geometry.Width*scale),h=(int)Math.Round(geometry.Height*scale);
            int left=(int)Math.Round(geometry.Left*scale),right=(int)Math.Round(geometry.Right*scale);
            int top=(int)Math.Round(geometry.Top*scale),bottom=(int)Math.Round(geometry.Bottom*scale),heading=(int)Math.Round(15*scale);
            int width=w-left-right,rest=h-top-bottom,first=rest-heading;
            var extent=new Size(w+28,h+28);
            if(AutoScrollMinSize!=extent)AutoScrollMinSize=extent;
            var scroll=AutoScrollPosition;
            var oldSheet=sheet.Bounds;
            sheet.SetBounds(scroll.X+Math.Max(12,(ClientSize.Width-w)/2),scroll.Y+12,w,h);
            if(oldSheet!=sheet.Bounds)Invalidate(Rectangle.Inflate(Rectangle.Union(oldSheet,sheet.Bounds),5,5));
            if(editor.Size!=new Size(width,rest)){editor.Size=new Size(width,rest);invalid=true;}
            if(Math.Abs(editor.ZoomFactor-zoom/100f)>0.005f){editor.ZoomFactor=zoom/100f;invalid=true;}
            if(invalid)Paginate(first,rest);
            int index=starts.BinarySearch(editor.SelectionStart+editor.SelectionLength);current=Math.Max(0,index<0?~index-1:index);
            bool opening=current==0;int area=opening?first:rest;
            header.TextAlign=BookPage.ScreenAlign(geometry.HeaderAlign);footer.TextAlign=BookPage.ScreenAlign(geometry.FooterAlign);
            header.SetBounds(left,0,width,top);title.Visible=opening;
            title.SetBounds(left,top,width,heading);footer.Text=BookPage.FooterText(pageProject,current+1);
            footer.SetBounds(left,h-bottom,width,bottom);
            if(current+1<starts.Count)area=Math.Min(area,heights[current+1]-heights[current]);
            int target=heights[current]-heights[0];var pos=new Position{Y=target};
            PointMessage(editor.Handle,0x4de,IntPtr.Zero,ref pos);
            clip.SetBounds(left,top+(opening?heading:0),width,Math.Max(1,area));
            editor.Location=new Point(0,ScrollY()-target);
            RefreshRulers();if(CountChanged!=null)CountChanged(current+1,starts.Count);
        }finally{busy=false;}
    }
    protected override void Dispose(bool disposing){if(disposing){timer.Dispose();breakProbe.Dispose();if(headingFont!=null)headingFont.Dispose();if(marginFont!=null)marginFont.Dispose();}base.Dispose(disposing);}
}

internal partial class Studio {
    TreeView chapterTree;bool rebuildingTree;
    PaperDesk desk;Panel deskArea,inspector;ListBox contextLinks;TextBox noteBox;bool bindingDesk;
    ToolStripComboBox families,sizes;ToolStripButton bold,italic,under;Label pager;
    void BuildDesk(){
        chapterTree=new TreeView{Dock=DockStyle.Fill,BackColor=Coal,ForeColor=Color.White,BorderStyle=BorderStyle.None,
            HideSelection=false,ItemHeight=30,ShowLines=false,ShowNodeToolTips=true,AccessibleName=Locale.T("Actos y capítulos")};
        split.Panel1.Controls.Add(chapterTree);split.Panel1.Controls.SetChildIndex(chapterTree,0);
        chapterTree.AfterSelect+=(s,e)=>{var c=e.Node.Tag as D;
            if(rebuildingTree||view!="Manuscrito"||c==null||c==chapter)return;
            Safe(()=>{SetChapter(c);DrawPage();});};
        chapterTree.Visible=false;
        deskArea=new Panel{Dock=DockStyle.Fill};desk=new PaperDesk(text);var canvas=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=2,Margin=Padding.Empty,Padding=Padding.Empty,BackColor=Surface.Line};
        var horizontal=new PageRuler(desk,true);var vertical=new PageRuler(desk,false);
        int gutter=Math.Max(30,Font.Height*2);
        canvas.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,gutter));canvas.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        canvas.RowStyles.Add(new RowStyle(SizeType.Absolute,Font.Height+12));canvas.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        canvas.Controls.Add(new Label{Text=Locale.T("cm"),Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Margin=Padding.Empty,ForeColor=Surface.Navy},0,0);
        desk.Margin=Padding.Empty;canvas.Controls.Add(horizontal,1,0);canvas.Controls.Add(vertical,0,1);canvas.Controls.Add(desk,1,1);
        desk.RulersChanged+=()=>{horizontal.Invalidate();vertical.Invalidate();};desk.Rename=()=>Safe(()=>EditChapter(false));
        BuildDrawer(canvas);
        var track=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,WrapContents=true,BackColor=Surface.Canvas,Padding=new Padding(6,2,6,2)};
        var previous=Surface.Button("←  Página anterior",()=>desk.Step(-1));previous.MinimumSize=new Size(145,42);track.Controls.Add(previous);
        pager=new Label{AutoSize=true,Margin=new Padding(6,8,6,0)};track.Controls.Add(pager);
        var following=Surface.Button("Página siguiente  →",()=>desk.Step(1));following.MinimumSize=new Size(145,42);track.Controls.Add(following);
        track.Controls.Add(ActionButton("Página…",()=>Safe(PageSetup)));
        var pageTips=new ToolTip();track.Disposed+=(s,e)=>pageTips.Dispose();
        string prevText=previous.Text,nextText=following.Text;
        previous.AccessibleName=prevText;following.AccessibleName=nextText;
        pageTips.SetToolTip(previous,prevText);pageTips.SetToolTip(following,nextText);
        Action adjustTrack=()=>{
            int total=TextRenderer.MeasureText(prevText,previous.Font).Width+TextRenderer.MeasureText(nextText,following.Font).Width+
                pager.PreferredWidth+track.Controls[3].PreferredSize.Width+NavigatorPixels(135);
            bool compact=track.ClientSize.Width<total;
            previous.MinimumSize=following.MinimumSize=new Size(compact?48:145,42);
            previous.Text=compact?"←":prevText;following.Text=compact?"→":nextText;
        };
        track.ClientSizeChanged+=(s,e)=>adjustTrack();pager.TextChanged+=(s,e)=>adjustTrack();
        deskArea.Controls.Add(track);desk.CountChanged=(n,t)=>{previous.Enabled=n>1;following.Enabled=n<t;pager.Text=Locale.F("Página {0} de {1}    ·    {2} %", n, t, desk.ZoomPercent);};

        page.Controls.Add(deskArea);page.Controls.SetChildIndex(deskArea,0);deskArea.Visible=false;
        text.SelectionChanged+=(s,e)=>{FormatState();UpdateEditingCommands();};text.TextChanged+=(s,e)=>UpdateEditingCommands();
    }
    Panel paperStage,drawerBody,summaryPane,referencePane,notesPane,reviewPane;
    Button drawerTab,pinReference,clearPin;
    Label drawerTitle,reviewCounts,referenceHint,continuityHint;
    TextBox synopsisBox,referenceFilter,referenceText;
    sealed class ChapterProgress : Button {
        internal int Words,Goal;
        internal ChapterProgress(){
            DoubleBuffered=true;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
            Cursor=Cursors.Hand;BackColor=Surface.Mist;Dock=DockStyle.Top;
            AccessibleName=Locale.T("Objetivo de escritura");
            Height=70;
        }
        internal void UpdateProgress(int words,int goal){
            Words=words;Goal=goal;
            Text=goal>0?Locale.F("{0} / {1} palabras",words,goal):Locale.F("{0} palabras",words);
            AccessibleDescription=Text;Height=Math.Max(66,Font.Height*3+12);Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e){
            if(SystemInformation.HighContrast){base.OnPaint(e);return;}
            var g=e.Graphics;g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Surface.Canvas);Surface.Fill(g,Rectangle.Inflate(ClientRectangle,-1,-1),Surface.Mist,10);
            int d=Math.Min(Height-22,Width/4),left=12;
            int percent=Goal<=0?0:(int)Math.Min(100L,Words*100L/Goal);
            var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix;
            if(d>=32&&Goal>0){
                var r=new Rectangle(left,(Height-d)/2,d,d);
                using(var pen=new Pen(Surface.Line,4))g.DrawEllipse(pen,r);
                if(percent>0)using(var pen=new Pen(Surface.Active,4))g.DrawArc(pen,r,-90,percent*3.6f);
                using(var small=new Font(Font.FontFamily,Math.Max(7,Math.Min(10,d/5f)),FontStyle.Bold))
                    TextRenderer.DrawText(g,percent.ToString()+"%",small,r,Surface.Navy,flags|TextFormatFlags.HorizontalCenter);
                left+=d+14;
            }
            var line=new Rectangle(left,Height/2-Font.Height-2,Math.Max(1,Width-left-8),Font.Height+2);
            TextRenderer.DrawText(g,Locale.T("Objetivo de escritura"),Font,line,Surface.Muted,flags);
            line.Offset(0,line.Height);
            using(var bold=new Font(Font,FontStyle.Bold))TextRenderer.DrawText(g,Text,bold,line,Surface.Ink,flags);
            if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-4,-4));
        }
    }
    SectionStrip drawerMode;
    ChapterProgress goalMeter;
    SplitContainer referenceSplit;
    D inspectedChapter,inspectedBook,pinnedReference;
    bool inspectorBinding,layingDrawer;
    int preferredDrawerWidth=350;
    readonly Timer inspectorIdle=new Timer{Interval=350};
    ViewportPaint repaintDrawer;
    static readonly System.Text.RegularExpressions.Regex WordPattern=new System.Text.RegularExpressions.Regex(
        @"[\p{L}\p{N}][\p{L}\p{M}\p{N}]*(?:[’'-][\p{L}\p{N}][\p{L}\p{M}\p{N}]*)*");
    // Same UTF-16 categories and joiners as WordPattern, without a Match per word.
    static int CountWords(string value){
        int total=0;bool inside=false,join=false;
        foreach(char ch in value){
            if(char.IsLetter(ch)||char.IsNumber(ch)){
                if(!inside&&!join)total++;
                inside=true;join=false;continue;
            }
            if(inside){
                var category=char.GetUnicodeCategory(ch);
                if(category==System.Globalization.UnicodeCategory.NonSpacingMark||
                    category==System.Globalization.UnicodeCategory.SpacingCombiningMark||
                    category==System.Globalization.UnicodeCategory.EnclosingMark)continue;
            }
            join=inside&&(ch=='-'||ch=='’'||ch==(char)39);inside=false;
        }
        return total;
    }
    static void CheckWordCounter(){
        var rng=new Random(134);
        string alphabet="aÉ中3Ⅵ½́⃝ाבカह’-'— 。\r\n🚀";
        for(int i=0;i<512;i++){
            var chars=new char[i%121];
            for(int j=0;j<chars.Length;j++)chars[j]=alphabet[rng.Next(alphabet.Length)];
            string sample=new string(chars);
            if(CountWords(sample)!=WordPattern.Matches(sample).Count)throw new InvalidDataException("Unicode / "+i);
        }
    }
    static Panel Pane(){return new Panel{Dock=DockStyle.Fill,BackColor=Surface.Canvas,Padding=new Padding(10),Visible=false};}
    static Label InspectorLabel(string name){
        var label=new Label{Text=name,Dock=DockStyle.Top,AutoEllipsis=true,ForeColor=Surface.Muted,Padding=new Padding(0,4,0,4)};
        Surface.FitCaption(label);return label;
    }
    static FlowLayoutPanel DrawerActions(){return new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,WrapContents=true,Padding=new Padding(0,5,0,0),BackColor=Surface.Canvas};}
    TextBox DrawerText(string name,bool readOnly){
        return new TextBox{Dock=DockStyle.Fill,Multiline=true,WordWrap=true,ScrollBars=ScrollBars.Vertical,
            AcceptsReturn=true,ReadOnly=readOnly,BackColor=Surface.Canvas,ForeColor=Surface.Ink,
            BorderStyle=BorderStyle.None,AccessibleName=name,Font=new Font("Segoe UI",10)};
    }
    void BuildDrawer(Control canvas){
        paperStage=new PaintedPanel{Dock=DockStyle.Fill};repaintDrawer=new ViewportPaint(paperStage);
        deskArea.Controls.Add(paperStage);paperStage.Controls.Add(canvas);
        inspector=new Panel{BackColor=Surface.Mist,Padding=new Padding(1),Visible=false};
        paperStage.Controls.Add(inspector);inspector.BringToFront();
        drawerTab=new DrawerTab();drawerTab.AccessibleName=Locale.T("Abrir inspector del capítulo");drawerTab.Click+=(s,e)=>OpenDrawer(true);
        paperStage.Controls.Add(drawerTab);drawerTab.BringToFront();
        var grip=new Panel{Dock=DockStyle.Left,Width=7,BackColor=Surface.Line,Cursor=Cursors.VSplit,AccessibleName=Locale.T("Ajustar ancho del inspector")};
        var tips=new ToolTip();tips.SetToolTip(grip,"Arrastra para ajustar el ancho. Con el foco en el inspector: Alt + flechas izquierda/derecha.");
        tips.SetToolTip(drawerTab,"Abrir inspector · Ctrl+Mayús+I");Disposed+=(s,e)=>tips.Dispose();
        grip.Paint+=(s,e)=>{int y=grip.Height/2;using(var pen=new Pen(Surface.Muted))e.Graphics.DrawLine(pen,3,y-12,3,y+12);};
        new DividerDrag(grip,point=>inspector.Visible,point=>-point.X,()=>inspector.Width,
            width=>{preferredDrawerWidth=LogicalWidth(width);LayoutDrawer();},SaveDrawerPreferences);
        var header=new Panel{Dock=DockStyle.Top,BackColor=Surface.Dark,Padding=new Padding(10,4,5,4)};
        var close=Surface.Button("Cerrar",()=>OpenDrawer(false));close.AccessibleName=Locale.T("Cerrar inspector y volver al manuscrito");close.Dock=DockStyle.Right;
        var heading=InspectorLabel("Inspector");heading.Font=new Font("Segoe UI",12,FontStyle.Bold);heading.Dock=DockStyle.Fill;heading.ForeColor=Surface.ChromeInk;heading.TextAlign=ContentAlignment.MiddleLeft;
        header.Controls.Add(heading);header.Controls.Add(close);header.Height=Math.Max(close.PreferredSize.Height,heading.Font.Height)+header.Padding.Vertical;
        drawerTitle=InspectorLabel("");drawerTitle.ForeColor=Surface.Navy;drawerTitle.Padding=new Padding(14,10,10,10);drawerTitle.BackColor=Surface.Tint;
        drawerMode=new SectionStrip(new[]{"Capítulo","Referencias","Notas","Revisión"}.Select(x=>Locale.T(x)).ToArray(),false,0);
        drawerBody=new Panel{Dock=DockStyle.Fill,BackColor=Surface.Canvas};
        summaryPane=Pane();referencePane=Pane();notesPane=Pane();reviewPane=Pane();
        foreach(var pane in new[]{summaryPane,referencePane,notesPane,reviewPane})drawerBody.Controls.Add(pane);
        inspector.Controls.Add(drawerBody);inspector.Controls.Add(drawerMode);inspector.Controls.Add(drawerTitle);inspector.Controls.Add(header);inspector.Controls.Add(grip);

        synopsisBox=DrawerText("Sinopsis del capítulo",false);
        var summaryActions=DrawerActions();
        summaryActions.Controls.Add(Surface.Button("Propiedades…",()=>Safe(()=>EditChapter(false))));
        summaryActions.Controls.Add(Surface.Button("Objetivo…",()=>Safe(()=>{ChapterCount();RefreshDrawerMetrics();})));
        continuityHint=InspectorLabel("Continuidad");continuityHint.Cursor=Cursors.Hand;
        continuityHint.AccessibleName=Locale.T("Revisar continuidad…");tips.SetToolTip(continuityHint,continuityHint.AccessibleName);
        continuityHint.Click+=(s,e)=>Safe(()=>ReviewContinuity(true));
        goalMeter=new ChapterProgress();
        goalMeter.Click+=(s,e)=>Safe(()=>{ChapterCount();RefreshDrawerMetrics();});
        tips.SetToolTip(goalMeter,Locale.T("Objetivo…"));
        var summaryText=new PaintedPanel{Dock=DockStyle.Fill,Padding=new Padding(9,8,7,8),BackColor=Surface.Mist};
        synopsisBox.BackColor=Surface.Mist;summaryText.Controls.Add(synopsisBox);
        summaryPane.Controls.Add(summaryText);summaryPane.Controls.Add(InspectorLabel("Sinopsis"));
        summaryPane.Controls.Add(continuityHint);summaryPane.Controls.Add(goalMeter);summaryPane.Controls.Add(summaryActions);
        summaryPane.AutoScroll=true;
        summaryPane.SizeChanged+=(s,e)=>{
            int min=goalMeter.Height+continuityHint.Height+summaryActions.Height+summaryPane.Padding.Vertical+Font.Height*6;
            if(summaryPane.AutoScrollMinSize.Height!=min)summaryPane.AutoScrollMinSize=new Size(0,min);
        };
        noteBox=DrawerText("Notas privadas del capítulo",false);notesPane.Controls.Add(noteBox);notesPane.Controls.Add(InspectorLabel("Notas de trabajo"));
        synopsisBox.TextChanged+=(s,e)=>WriteDrawerText(synopsisBox,"synopsis");
        noteBox.TextChanged+=(s,e)=>WriteDrawerText(noteBox,"note");

        referenceSplit=new StudioSplit{Dock=DockStyle.Fill,Orientation=Orientation.Horizontal,SplitterWidth=6,BackColor=Surface.Line};
        contextLinks=new ListBox{Dock=DockStyle.Fill,AccessibleName=Locale.T("Referencias del capítulo")};Surface.ListRows(contextLinks,false,false);
        referenceFilter=AtlasUi.TextField("",false);referenceFilter.AccessibleName=Locale.T("Filtrar las referencias del capítulo");
        bool splitReady=false;
        Action sizePreview=()=>{if(!splitReady&&referenceSplit.Visible&&referenceSplit.ClientSize.Height>=150){
            splitReady=true;referenceSplit.SplitterDistance=referenceSplit.ClientSize.Height*2/5;
        }};
        referenceSplit.VisibleChanged+=(s,e)=>sizePreview();referenceSplit.SizeChanged+=(s,e)=>sizePreview();
        referenceSplit.Panel1.Controls.Add(contextLinks);referenceSplit.Panel1.Controls.Add(referenceFilter);
        referenceSplit.Panel1.Controls.Add(InspectorLabel("Filtrar referencias"));
        referenceHint=InspectorLabel("");referenceText=DrawerText("Contenido de la referencia",true);
        referenceSplit.Panel2.Controls.Add(referenceText);referenceSplit.Panel2.Controls.Add(referenceHint);
        var referenceActions=DrawerActions();
        referenceActions.Controls.Add(Surface.Button("Vincular…",()=>Safe(ManageChapterLinks)));
        pinReference=Surface.Button("Fijar ficha",()=>{var it=contextLinks.SelectedItem as Item;if(it!=null){pinnedReference=it.Data;PreviewReference();}});
        clearPin=Surface.Button("Soltar ficha",()=>{pinnedReference=null;PreviewReference();});
        referenceActions.Controls.Add(pinReference);referenceActions.Controls.Add(clearPin);
        referencePane.Controls.Add(referenceSplit);referencePane.Controls.Add(referenceActions);
        referenceFilter.TextChanged+=(s,e)=>{if(!inspectorBinding)RefreshReferenceList();};
        contextLinks.SelectedIndexChanged+=(s,e)=>{if(!inspectorBinding)PreviewReference();};

        var reviewScroll=new ScrollSurface{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Surface.Canvas};
        var reviewStack=AtlasUi.Stack();reviewStack.Padding=new Padding(0);reviewCounts=InspectorLabel("");reviewCounts.AutoSize=true;
        AtlasUi.Add(reviewStack,reviewCounts);
        foreach(var entry in new[]{Choice("Revisar continuidad…",()=>ReviewContinuity(true)),Choice("Comentarios…",Comments),Choice("Proponer sobre la selección…",SuggestEdit),
                Choice("Revisar propuestas…",ReviewEdits),Choice("Notas al pie…",EditFootnotes),Choice("Guardar copia del capítulo…",Checkpoint),Choice("Comparar versiones…",History)}){
            var action=entry.Item2;var command=Surface.Button(entry.Item1,()=>Safe(()=>{action();RefreshInspector();}));
            command.Dock=DockStyle.Top;command.TextAlign=ContentAlignment.MiddleLeft;AtlasUi.Add(reviewStack,command);
        }
        reviewScroll.Controls.Add(reviewStack);reviewPane.Controls.Add(reviewScroll);
        drawerMode.SelectedIndexChanged+=(s,e)=>ShowDrawerMode();
        paperStage.SizeChanged+=(s,e)=>LayoutDrawer();
        inspectorIdle.Tick+=(s,e)=>{inspectorIdle.Stop();if(inspector.Visible)RefreshDrawerMetrics();};
        Disposed+=(s,e)=>inspectorIdle.Dispose();
        ReadDrawerPreferences();ShowDrawerMode();LayoutDrawer();
    }
    int LogicalWidth(int pixels){return Math.Max(240,Math.Min(640,(int)Math.Round(pixels*18.0/Math.Max(1,Font.Height))));}
    void ReadDrawerPreferences(){
        try{using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RecentKey)){
            if(key==null)return;object w=key.GetValue("InspectorWidth");if(w is int)preferredDrawerWidth=Math.Max(240,Math.Min(640,(int)w));
            object mode=key.GetValue("InspectorOpen");if(mode is int)inspectorChoice=(int)mode!=0;
        }}catch(System.Security.SecurityException){}catch(UnauthorizedAccessException){}catch(IOException){}
    }
    void SaveDrawerPreferences(){
        try{using(var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RecentKey)){
            key.SetValue("InspectorWidth",preferredDrawerWidth);if(inspectorChoice.HasValue)key.SetValue("InspectorOpen",inspectorChoice.Value?1:0);
        }}catch(System.Security.SecurityException){}catch(UnauthorizedAccessException){}catch(IOException){}
    }
    void OpenDrawer(bool open,bool remember=true){
        if(book==null||chapter==null||view!="Manuscrito")return;
        if(fullscreen&&open)ToggleFocus();
        inspectorChoice=open;LayoutDrawer();if(remember)SaveDrawerPreferences();
        if(open){RefreshInspector();drawerMode.FocusActive();}else text.Focus();
    }
    void LayoutDrawer(){
        if(layingDrawer||paperStage==null||drawerTab==null||drawerBody==null)return;
        layingDrawer=true;
        try{
            int available=paperStage.ClientSize.Width,height=paperStage.ClientSize.Height;
            if(available<2||height<2)return;
            int rail=Math.Max(26,Font.Height+12);bool open=!fullscreen&&InspectorWanted();
            int desired=preferredDrawerWidth*Font.Height/18;
            int width=Math.Min(available,Math.Max(Math.Min(available,Font.Height*15),Math.Min(desired,available-12)));
            bool overlay=available-width<Font.Height*18;
            var oldBounds=inspector.Bounds;
            bool wasOpen=inspector.Visible,wasTabVisible=drawerTab.Visible;
            var padding=new Padding(0,0,fullscreen?0:open?(overlay?0:width):rail,0);
            if(paperStage.Padding!=padding)paperStage.Padding=padding;
            drawerTitle.Visible=height>=Font.Height*26;
            inspector.Visible=open;drawerTab.Visible=!open&&!fullscreen;
            inspector.SetBounds(available-width,0,width,height);drawerTab.SetBounds(Math.Max(0,available-rail),0,rail,height);
            if(wasOpen!=inspector.Visible||wasTabVisible!=drawerTab.Visible){
                if(open)inspector.BringToFront();else drawerTab.BringToFront();
            }
            if(wasOpen!=inspector.Visible||wasTabVisible!=drawerTab.Visible||open&&oldBounds!=inspector.Bounds)
                repaintDrawer.Request();
        }finally{layingDrawer=false;}
    }
    void WriteDrawerText(TextBox box,string field){
        if(inspectorBinding||chapter==null||chapter!=inspectedChapter||book!=inspectedBook)return;
        if(S(chapter,field)==box.Text)return;chapter[field]=box.Text;Changed();
    }
    void ShowDrawerMode(){
        if(drawerMode==null||drawerBody==null)return;
        int n=drawerMode.SelectedIndex;summaryPane.Visible=n==0;referencePane.Visible=n==1;notesPane.Visible=n==2;reviewPane.Visible=n==3;
        if(n==1)RefreshReferenceList();RefreshDrawerMetrics();
    }
    void RefreshInspector(){
        if(chapter==null||drawerMode==null)return;
        bool switched=inspectedChapter!=chapter,newBook=inspectedBook!=book;
        inspectorBinding=true;
        try{
            if(newBook)pinnedReference=null;
            inspectedBook=book;inspectedChapter=chapter;
            drawerTitle.Text=Model.Name(chapter);
            if(switched){referenceFilter.Clear();contextLinks.Items.Clear();}
            if(noteBox.Text!=S(chapter,"note"))noteBox.Text=S(chapter,"note");
            if(synopsisBox.Text!=S(chapter,"synopsis"))synopsisBox.Text=S(chapter,"synopsis");
            if(switched){noteBox.ClearUndo();synopsisBox.ClearUndo();noteBox.Select(0,0);synopsisBox.Select(0,0);}
        }finally{inspectorBinding=false;}
        if(drawerMode.SelectedIndex==1&&inspector.Visible)RefreshReferenceList();
        if(inspector.Visible)RefreshDrawerMetrics();
    }
    void RefreshDrawerMetrics(){
        if(chapter==null||drawerMode==null)return;
        if(drawerMode.SelectedIndex==0){
            int goal;int.TryParse(S(chapter,"goal"),out goal);int words=CountWords(text.Text);
            goalMeter.UpdateProgress(words,goal);
            string id=S(chapter,"id");
            int pending=ContinuityFindings().Count(f=>f.Status!=ContinuityStatus.Conforms&&S(f.Rule,"exception")==""&&
                (S(f.First,"chapter")==id||S(f.Second,"chapter")==id||S(f.Relief,"chapter")==id));
            continuityHint.ForeColor=pending==0?Surface.Muted:Surface.Error;
            continuityHint.Text=pending==0?Locale.T("Continuidad · sin avisos pendientes"):Locale.F("Continuidad · {0} por revisar", pending);
        }else if(drawerMode.SelectedIndex==3){
            int comments=Model.Rows(chapter,"comments").Count(c=>!String.Equals(S(c,"done"),"true",StringComparison.OrdinalIgnoreCase));
            int proposals=chapter.ContainsKey("proposals")?Model.Rows(chapter,"proposals").Count(c=>S(c,"state")=="Pendiente"):0;
            reviewCounts.Text=Locale.F("{0} comentarios abiertos{1}{2} propuestas pendientes{3}{4} notas al pie{5}{6} versiones", comments, Environment.NewLine, proposals, Environment.NewLine, Footnotes.Read(chapter).Count, Environment.NewLine, A(chapter,"revisions").Count);
        }
    }
    void RefreshReferenceList(){
        if(inspectedChapter!=chapter||chapter==null||contextLinks==null)return;
        var old=contextLinks.SelectedItem as Item;string id=S(chapter,"id");
        inspectorBinding=true;contextLinks.BeginUpdate();
        try{contextLinks.Items.Clear();
            var index=ProjectGraph();
            var linked=index.Incident(id,EdgeDirection.Both).Select(edge=>index.Node(edge.Other(id)))
                .Where(r=>r!=null&&r.ContainsKey("cat")).Distinct();
            foreach(var r in linked){
                string label=Model.Name(r)+"   ·   "+S(r,"cat");
                if(!ContainsText(label,referenceFilter.Text))continue;
                int i=contextLinks.Items.Add(new Item(r,label));if(old!=null&&old.Data==r)contextLinks.SelectedIndex=i;
            }
            if(contextLinks.SelectedIndex<0&&contextLinks.Items.Count>0)contextLinks.SelectedIndex=0;
        }finally{contextLinks.EndUpdate();inspectorBinding=false;}
        PreviewReference();
    }
    void PreviewReference(){
        var item=contextLinks.SelectedItem as Item;var r=pinnedReference??(item==null?null:item.Data);
        clearPin.Visible=pinnedReference!=null;pinReference.Visible=pinnedReference==null;pinReference.Enabled=item!=null;
        if(r==null){referenceHint.Text=Locale.T("Referencias");referenceText.Text=referenceFilter.Text==""?Locale.T("Vincula una ficha para consultarla mientras escribes."):Locale.T("Sin coincidencias.");return;}
        referenceHint.Text=(pinnedReference!=null?"Fijada   ·   ":"")+Model.Name(r);
        var lines=new List<string>{S(r,"cat"),S(r,"desc")};
        var schema=Model.Schema(book,S(r,"cat")).Cast<D>().Where(f=>!Model.IsArchived(f)).ToList();
        var wanted=new HashSet<string>(schema.Where(f=>S(f,"kind")=="ref").Select(f=>S(Model.Fields(r),S(f,"key"))).Where(id=>id!=""));
        var names=new Dictionary<string,string>();if(wanted.Count>0)foreach(var entry in Model.Rows(book,"entries")){
            string id=S(entry,"id");if(wanted.Remove(id))names[id]=Model.Name(entry);if(wanted.Count==0)break;
        }
        foreach(var section in schema.GroupBy(f=>S(f,"group"))){
            var fields=section.Select(f=>new{Label=S(f,"label"),Value=FieldDisplay(r,f,names)}).Where(x=>x.Value!="").ToList();
            if(fields.Count==0)continue;lines.Add(section.Key);foreach(var field in fields)lines.Add(field.Label+"  ·  "+field.Value);
        }
        string output=String.Join(Environment.NewLine+Environment.NewLine,lines.Where(x=>x!=""));if(referenceText.Text!=output)referenceText.Text=output;
    }
    void VerifyInspectorWorkflow(string folder){
        D first=chapter;var next=Model.Chapter("Segundo capítulo","Acto I");A(book,"chapters").Add(next);
        var reference=entity;A(reference,"chapters").Add(S(first,"id"));reference["desc"]="Referencia para continuidad";
        bool? choice=inspectorChoice;
        try{
            Switch("Manuscrito");OpenDrawer(true,false);drawerMode.SelectedIndex=0;Application.DoEvents();drawerMode.Verify();
            synopsisBox.Text=Locale.T("Sinopsis del primero");drawerMode.SelectedIndex=2;noteBox.Text=Locale.T("Nota del primero");
            int caret=Math.Min(3,text.TextLength);text.Select(caret,Math.Min(6,text.TextLength-caret));int length=text.SelectionLength;
            OpenDrawer(false,false);OpenDrawer(true,false);
            if(text.SelectionStart!=caret||text.SelectionLength!=length||noteBox.Text!="Nota del primero")
                throw new InvalidDataException(Locale.T("El inspector perdió la selección o la nota al plegarse."));
            drawerMode.SelectedIndex=1;RefreshReferenceList();
            if(contextLinks.Items.Count!=1)throw new InvalidDataException(Locale.T("Falta la ficha del capítulo."));
            pinReference.PerformClick();SetChapter(next);RefreshDesk();drawerMode.SelectedIndex=2;
            if(noteBox.Text!=""||synopsisBox.Text!="")throw new InvalidDataException(Locale.T("Datos cruzados entre capítulos."));
            noteBox.Text=Locale.T("Nota del segundo");drawerMode.SelectedIndex=1;
            if(contextLinks.Items.Count!=0||pinnedReference!=reference||!referenceText.Text.Contains("Referencia para continuidad"))
                throw new InvalidDataException(Locale.T("La referencia fijada no se conservó correctamente."));
            clearPin.PerformClick();if(pinnedReference!=null)throw new InvalidDataException(Locale.T("No se liberó la ficha."));
            SetChapter(first);RefreshDesk();if(noteBox.Text!="Nota del primero")throw new InvalidDataException(Locale.T("Nota incorrecta al regresar."));
            Sync();string file=Path.Combine(folder,"inspector-prueba-"+Model.Id()+".world");
            try{Model.Save(book,file,false);var saved=Model.Load(file);
                if(Model.Rows(saved,"chapters").First(c=>S(c,"id")==S(first,"id"))["synopsis"].ToString()!="Sinopsis del primero" ||
                    S(Model.Rows(saved,"chapters").First(c=>S(c,"id")==S(next,"id")),"note")!="Nota del segundo")
                    throw new InvalidDataException(Locale.T("Las notas y la sinopsis no sobrevivieron al guardado."));
            }finally{if(File.Exists(file))File.Delete(file);}
            drawerMode.SelectedIndex=0;
        }finally{inspectorChoice=choice;LayoutDrawer();}
    }
    void ManageChapterLinks(){
        if(chapter==null)return;string cid=S(chapter,"id");
        var entries=Model.Rows(book,"entries").ToList();
        var original=entries.Where(r=>A(r,"chapters").Contains(cid)).Select(r=>(object)S(r,"id")).ToList();
        using(var form=new AtlasWindow(Locale.F("Fichas de {0}", Model.Name(chapter)),Locale.T("Aplicar vínculos"))){
            var pick=new LinkChoices(form.Section("Vínculos"),entries,original,"fichas",()=>form.Modified=true);
            form.SelectPage(0);form.Commit=()=>true;if(form.ShowDialog(this)!=DialogResult.OK)return;
            var ids=new HashSet<string>(pick.Result(original).Cast<string>());bool changed=false;
            foreach(var r in entries){var links=A(r,"chapters");bool wanted=ids.Contains(S(r,"id"));if(wanted==links.Contains(cid))continue;
                if(wanted)links.Add(cid);else links.RemoveAll(x=>Object.Equals(x,cid));changed=true;}
            if(changed)Changed();RefreshReferenceList();
        }
    }

    void RefreshDesk(){
        bool writing=view=="Manuscrito";bool active=writing&&chapter!=null;deskArea.Visible=active;
        chapterTree.Visible=writing;nav.Visible=!writing;
        if(writing)RefreshTree();
        if(active){desk.Document(book,chapter);RefreshInspector();FormatState();}
    }
    readonly Dictionary<string,TreeNode> treeNodes=new Dictionary<string,TreeNode>();
    void RefreshTree(){
        rebuildingTree=true;chapterTree.BeginUpdate();
        try{
            if(Model.Rows(book,"chapters").Any(n=>Draft.Parent(n)!=""||n.ContainsKey("kind"))){
                var collapsed=new HashSet<string>(treeNodes.Values.Where(v=>!v.IsExpanded&&v.Nodes.Count>0).Select(v=>Draft.Id(v.Tag as D)));
                treeNodes.Clear();chapterTree.Nodes.Clear();
                TreeNode act=null;
                foreach(var c in Draft.Nodes(book)){
                    TreeNode parent;
                    if(!treeNodes.TryGetValue(Draft.Parent(c),out parent)){
                        if(act==null||act.Text!=ActName(c))act=chapterTree.Nodes.Add(ActName(c));
                        parent=act;
                    }
                    var node=parent.Nodes.Add(Model.Name(c));node.Tag=c;treeNodes.Add(Draft.Id(c),node);
                    node.ToolTipText=Draft.Kind(c)+"  ·  "+S(c,"state")+"  ·  "+Model.Name(c);
                }
                chapterTree.ExpandAll();
                foreach(var id in collapsed)if(treeNodes.ContainsKey(id))treeNodes[id].Collapse(true);
                if(chapter!=null&&treeNodes.ContainsKey(Draft.Id(chapter)))chapterTree.SelectedNode=treeNodes[Draft.Id(chapter)];
                return;
            }
            treeNodes.Clear();
            var chapters=Model.Rows(book,"chapters").ToList();var existing=chapterTree.Nodes.Cast<TreeNode>().SelectMany(a=>a.Nodes.Cast<TreeNode>()).ToList();
            bool rebuild=existing.Count!=chapters.Count;
            for(int i=0;!rebuild&&i<chapters.Count;i++)rebuild=existing[i].Tag!=chapters[i]||
                existing[i].Text!=S(chapters[i],"title")||existing[i].Parent.Text!=ActName(chapters[i]);
            if(rebuild){
                var collapsed=new HashSet<string>(chapterTree.Nodes.Cast<TreeNode>().Where(n=>!n.IsExpanded).Select(n=>n.Text));
                chapterTree.Nodes.Clear();existing.Clear();TreeNode group=null;
                foreach(var c in chapters){string act=ActName(c);
                    if(group==null||group.Text!=act){group=chapterTree.Nodes.Add(act);group.ToolTipText=act;}
                    var item=group.Nodes.Add(S(c,"title"));item.Tag=c;
                    item.ToolTipText=item.Text+" · "+Locale.T(S(c,"state"));existing.Add(item);}
                foreach(TreeNode groupNode in chapterTree.Nodes)if(!collapsed.Contains(groupNode.Text))groupNode.Expand();
            }
            var selected=existing.FirstOrDefault(n=>n.Tag==chapter);if(selected!=null&&chapterTree.SelectedNode!=selected){
                chapterTree.SelectedNode=selected;selected.EnsureVisible();}
        }finally{chapterTree.EndUpdate();rebuildingTree=false;}
    }
    static string ActName(D c){string act=S(c,"act");return act==""?"Manuscrito":act;}
    internal void CheckLivePage(){
        var oldOpacity=Opacity;ShowInTaskbar=false;Opacity=0;
        try{
            book=Model.New("Verificación de páginas");chapter=Model.Chapter("Capítulo de prueba","Acto I");A(book,"chapters").Add(chapter);
            chapter["html"]=Model.Html(String.Join("\n",Enumerable.Repeat("Un párrafo de prueba para medir el folio.",260)));
            LoadText();Switch("Manuscrito");Show();PerformLayout();Application.DoEvents();
            int pages=desk.MeasuredPages;if(pages<2||pages>260)throw new InvalidDataException(Locale.T("Paginación del capítulo extenso."));
            string before=text.Text;desk.Step(1);if(text.SelectionStart==0||before!=text.Text)throw new InvalidDataException(Locale.T("Paso de página sin alterar el manuscrito."));
            desk.Step(-1);if(text.SelectionStart!=0)throw new InvalidDataException(Locale.T("Retorno a la primera página."));
            text.Text="Uno\nDos";text.Select(4,0);ChangePageBreak(true);
            if(desk.MeasuredPages!=2)throw new InvalidDataException(Locale.T("Salto explícito entre dos párrafos cortos."));
            text.Select(0,0);desk.Step(1);
            if(text.SelectionStart!=4)throw new InvalidDataException(Locale.T("Navegación al inicio de la página marcada."));
            ChangePageBreak(false);
            if(desk.MeasuredPages!=1||text.Text!="Uno\nDos")throw new InvalidDataException(Locale.T("Quitar salto conserva ambos párrafos."));
        }finally{Hide();Opacity=oldOpacity;book=null;chapter=null;}
    }
    ToolStripButton ToggleFormat(string label,string name,FontStyle style){
        var b=new ToolStripButton(label){ToolTipText=name,AccessibleName=name,DisplayStyle=ToolStripItemDisplayStyle.Text};
        b.Click+=(s,e)=>Safe(()=>{Style(style);text.Focus();FormatState();desk.Schedule(true);});tools.Items.Add(b);return b;
    }
    void FormatBar(){
        tools.GroupNamed("Estilo");StyleBar();
        RibbonAction(Locale.T("Definir estilos…"),EditBookStyle);
        RibbonAction(Locale.T("Crear desde la selección…"),CaptureParagraphStyle);
        RibbonAction(Locale.T("Desvincular estilo"),()=>{styleChoice.SelectedIndex=0;AssignStyle();});
        tools.GroupNamed("Fuente");
        families=new ToolStripComboBox{AutoSize=false,Width=120,FlatStyle=FlatStyle.Flat,AccessibleName=Locale.T("Familia tipográfica")};
        foreach(var f in new[]{"Georgia","Cambria","Calibri","Arial","Times New Roman","Garamond","Consolas"})families.Items.Add(f);
        sizes=new ToolStripComboBox{AutoSize=false,Width=52,FlatStyle=FlatStyle.Flat,AccessibleName=Locale.T("Tamaño en puntos")};
        foreach(var n in new[]{"9","10","11","12","13","14","16","18","24","32","48"})sizes.Items.Add(n);
        StudioCombo.Style(families.ComboBox);StudioCombo.Style(sizes.ComboBox);
        tools.Items.Add(families);tools.Items.Add(sizes);
        Action face=()=>{string n=families.Text.Trim();if(n.Length==0)return;FormatChange(()=>NativeType.Face(text,n));desk.Schedule(true);};
        Action size=()=>{float n;if(!float.TryParse(sizes.Text,out n)||n<4||n>250)throw new InvalidDataException(Locale.T("Usa un tamaño de 4 a 250 puntos."));
            FormatChange(()=>NativeType.Size(text,n));desk.Schedule(true);};
        BindChoice(families,face);BindChoice(sizes,size);
        bold=ToggleFormat("N","Negrita",FontStyle.Bold);italic=ToggleFormat("K","Cursiva",FontStyle.Italic);under=ToggleFormat("S","Subrayado",FontStyle.Underline);
    }
    void BindChoice(ToolStripComboBox c,Action apply){
        c.ComboBox.SelectionChangeCommitted+=(s,e)=>{if(!bindingDesk)Safe(apply);};
        c.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Safe(apply);}};
    }
    void FormatState(){
        if(bindingDesk||view!="Manuscrito"||chapter==null||bold==null||bold.IsDisposed)return;
        bindingDesk=true;try{
            var roles=chapter.ContainsKey("roles")?A(chapter,"roles"):null;
            int para=roles==null?0:LinesBefore(roleText,Math.Min(text.SelectionStart,roleText.Length));
            string role=roles!=null&&para<roles.Count?Convert.ToString(roles[para]):"";
            styleChoice.SelectedItem=role==""?"Directo":role;
            Font f=text.SelectionFont;families.Text=f==null?"":f.Name;sizes.Text=f==null?"":f.SizeInPoints.ToString("0.#");
            bold.Checked=NativeType.Enabled(text,1);italic.Checked=NativeType.Enabled(text,2);under.Checked=NativeType.Enabled(text,4);
        }finally{bindingDesk=false;}
    }
    void ChangePageBreak(bool enable){
        if(chapter==null||view!="Manuscrito")return;
        int start=text.SelectionStart,length=text.SelectionLength;
        string body=text.Text;
        if(ManuscriptTables.Rows(body).Any(row=>start>=row.Start&&start<row.End))
            throw new InvalidDataException(Locale.T("Coloca el salto de página en un párrafo fuera de la tabla."));
        int paragraph=start==0?0:body.LastIndexOf('\n',start-1)+1;
        if(paragraph==0&&enable){MessageBox.Show(this,Locale.T("El primer párrafo ya abre el capítulo."));return;}
        text.Select(paragraph,0);
        try{
            if(NativeType.HasPageBreak(NativeType.ReadParagraph(text))!=enable){
                NativeType.SetPageBreak(text,enable);
                if(NativeType.HasPageBreak(NativeType.ReadParagraph(text))!=enable)
                    throw new InvalidOperationException(Locale.T("El editor de Windows no pudo aplicar el salto de página."));
                bodyDirty=true;Changed();desk.InvalidateBreaks();
            }
        }finally{text.Select(start,length);text.Focus();FormatState();}
    }
    void PageSetup(){EditPageSetup(this);}
    void EditPageSetup(IWin32Window owner){EditPageSetup(owner,book);}
    void EditPageSetup(IWin32Window owner,D book){
        using(var form=new AtlasWindow(Locale.T("Página del manuscrito"),Locale.T("Aplicar cambios"))){
            var geometry=new BookPage(book);
            var paper=form.Section("Papel y márgenes");
            var size=AtlasUi.Choice(BookPage.Papers,geometry.PaperLabel);AtlasUi.Field(paper,"Papel",size);
            var dimensions=LayoutFields(paper,new[]{"Ancho en mm","Alto en mm"},new[]{geometry.Width,geometry.Height});
            bool editingCustom=geometry.Paper=="custom";
            var customValues=new D(book);customValues["paper"]="custom";
            var savedCustom=new BookPage(customValues);
            string customWidth=savedCustom.Width.ToString("0.##",CultureInfo.CurrentCulture);
            string customHeight=savedCustom.Height.ToString("0.##",CultureInfo.CurrentCulture);
            foreach(var field in dimensions)field.Enabled=editingCustom;
            size.SelectedIndexChanged+=(sender,args)=>{
                if(editingCustom){customWidth=dimensions[0].Text;customHeight=dimensions[1].Text;}
                editingCustom=size.SelectedIndex==4;
                if(editingCustom){dimensions[0].Text=customWidth;dimensions[1].Text=customHeight;}
                else{
                    var preset=new BookPage(new D{{"paper",BookPage.PaperKeys[size.SelectedIndex]}});
                    dimensions[0].Text=preset.Width.ToString("0.##",CultureInfo.CurrentCulture);
                    dimensions[1].Text=preset.Height.ToString("0.##",CultureInfo.CurrentCulture);
                }
                foreach(var field in dimensions)field.Enabled=editingCustom;
            };
            var margins=LayoutFields(paper,new[]{"Superior en mm","Derecho en mm","Inferior en mm","Izquierdo en mm"},
                new[]{geometry.Top,geometry.Right,geometry.Bottom,geometry.Left});
            var preview=new PageLayoutPreview{Height=210,Dock=DockStyle.Top,Margin=new Padding(0,10,0,0)};
            AtlasUi.Add(paper,preview);
            var folios=form.Section("Cabecera y pie");
            var header=AtlasUi.TextField(BookPage.HeaderText(book),false);AtlasUi.Field(folios,"Encabezado (vacío para ocultar)",header);
            var headerAlign=AtlasUi.Choice(BookPage.AlignLabels,BookPage.AlignLabels[Array.IndexOf(BookPage.AlignKeys,geometry.HeaderAlign)]);
            AtlasUi.Field(folios,"Alineación de la cabecera",headerAlign);
            var footer=AtlasUi.TextField(S(book,"pageFooter"),false);AtlasUi.Field(folios,"Texto del pie",footer);
            var footerAlign=AtlasUi.Choice(BookPage.AlignLabels,BookPage.AlignLabels[Array.IndexOf(BookPage.AlignKeys,geometry.FooterAlign)]);
            AtlasUi.Field(folios,"Alineación del pie",footerAlign);
            var numbers=new CheckBox{AutoSize=true,Text=Locale.T("Mostrar números de página"),Checked=BookPage.ShowPageNumbers(book)};
            AtlasUi.Add(folios,numbers);
            var numberFormat=AtlasUi.Choice(BookPage.NumberLabels,BookPage.NumberLabels[Array.IndexOf(BookPage.NumberKeys,geometry.NumberFormat)],false);
            AtlasUi.Field(folios,"Formato del número",numberFormat);
            var first=AtlasUi.TextField(geometry.FirstNumber.ToString(CultureInfo.InvariantCulture),false);first.MaxLength=4;
            AtlasUi.Field(folios,"Primer número de página",first);
            numbers.CheckedChanged+=(sender,args)=>first.Enabled=numberFormat.Enabled=numbers.Checked;
            first.Enabled=numberFormat.Enabled=numbers.Checked;
            var hint=new Label{AutoSize=true,ForeColor=Surface.Muted,Text=Locale.T("El ajuste se aplica al libro. El número se muestra en el pie.")};
            AtlasUi.Add(folios,hint);

            Func<D> draft=()=>{
                var values=new D(book);double width,height;
                values["paper"]=BookPage.PaperKeys[size.SelectedIndex];
                bool customPaper=size.SelectedIndex==4;
                bool validWidth=BookPage.TryMeasure(customPaper?dimensions[0].Text:customWidth,100,450,out width);
                bool validHeight=BookPage.TryMeasure(customPaper?dimensions[1].Text:customHeight,100,450,out height);
                bool validCustom=validWidth&&validHeight;
                if(customPaper&&!validCustom)return null;
                if(validCustom){values["paperWidthMm"]=width;values["paperHeightMm"]=height;}
                var measured=new double[4];
                for(int i=0;i<margins.Length;i++){
                    if(!BookPage.TryMeasure(margins[i].Text,8,45,out measured[i]))return null;
                    values[BookPage.MarginKeys[i]]=measured[i];
                }
                var proposed=new BookPage(values);
                if(proposed.Width-measured[1]-measured[3]<50||proposed.Height-measured[0]-measured[2]<50)return null;
                return values;
            };
            Action update=()=>{
                var values=draft();preview.Geometry=values==null?null:new BookPage(values);preview.Invalidate();form.Feedback.Text="";
            };
            size.SelectedIndexChanged+=(sender,args)=>update();
            foreach(var field in dimensions.Concat(margins))field.TextChanged+=(sender,args)=>update();
            update();
            form.Commit=()=>{
                var values=draft();int firstNumber=geometry.FirstNumber;
                if(values==null){
                    form.SelectPage(0);
                    form.Feedback.Text=Locale.T("Usa papel de 100 a 450 mm y márgenes de 8 a 45 mm. Deja 50 mm como mínimo para el texto.");
                    return false;
                }
                if(numbers.Checked&&(!Int32.TryParse(first.Text,out firstNumber)||firstNumber<1||firstNumber>3999)){
                    form.SelectPage(1);first.Focus();form.Feedback.Text=Locale.T("Introduce un primer número entre 1 y 3999.");return false;
                }
                foreach(string key in BookPage.MarginKeys.Concat(new[]{"paper","paperWidthMm","paperHeightMm"}))
                    if(values.ContainsKey(key))book[key]=values[key];
                book["pageHeader"]=header.Text.Trim();book["pageFooter"]=footer.Text.Trim();
                book["pageHeaderAlign"]=BookPage.AlignKeys[headerAlign.SelectedIndex];book["pageFooterAlign"]=BookPage.AlignKeys[footerAlign.SelectedIndex];
                book["pageNumberFormat"]=BookPage.NumberKeys[numberFormat.SelectedIndex];book["pageFirstNumber"]=firstNumber;book["pageNumbers"]=numbers.Checked;
                return true;
            };
            form.SelectPage(0);
            if(form.ShowDialog(owner)==DialogResult.OK&&book==this.book){Changed();RefreshDesk();}
        }
    }

    static TextBox[] LayoutFields(TableLayoutPanel parent,string[] labels,double[] values){
        var row=new TableLayoutPanel{AutoSize=true,Dock=DockStyle.Top,ColumnCount=2,Margin=Padding.Empty};
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        var fields=new TextBox[labels.Length];
        for(int i=0;i<labels.Length;i++){
            var stack=AtlasUi.Stack();stack.Padding=new Padding(i%2==0?0:8,0,i%2==0?8:0,0);
            fields[i]=AtlasUi.TextField(values[i].ToString("0.##",CultureInfo.CurrentCulture),false);
            fields[i].MaxLength=8;AtlasUi.Field(stack,labels[i],fields[i]);row.Controls.Add(stack,i%2,i/2);
        }
        AtlasUi.Add(parent,row);return fields;
    }

    sealed class PageLayoutPreview : Control {
        internal BookPage Geometry;
        internal PageLayoutPreview(){DoubleBuffered=true;AccessibleName=Locale.T("Vista de los márgenes");}
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);var page=Geometry;if(page==null||Width<30||Height<30)return;
            float scale=(float)Math.Min((Width-24)/page.Width,(Height-24)/page.Height);
            float w=(float)page.Width*scale,h=(float)page.Height*scale,x=(Width-w)/2,y=(Height-h)/2;
            var content=new RectangleF(x+(float)page.Left*scale,y+(float)page.Top*scale,(float)page.ContentWidth*scale,(float)page.ContentHeight*scale);
            using(var paper=new SolidBrush(Surface.Field))
            using(var tint=new SolidBrush(Surface.Tint))
            using(var edge=new Pen(Surface.Muted)){
                e.Graphics.FillRectangle(paper,x,y,w,h);e.Graphics.DrawRectangle(edge,x,y,w,h);
                e.Graphics.FillRectangle(tint,content);e.Graphics.DrawRectangle(edge,content.X,content.Y,content.Width,content.Height);
            }
        }
    }
    sealed class PrintedFootnote {
        internal readonly int Start,End,Number;
        internal readonly string Body;
        internal PrintedFootnote(int start,int end,int number,string body){
            Start=start;End=end;Number=number;Body=body;
        }
    }
    sealed class FootnoteBlock{
        internal readonly string Text,Remaining;
        internal readonly int Height;
        internal FootnoteBlock(string text,string remaining,int height){Text=text;Remaining=remaining;Height=height;}
    }
    internal static int FitPrintedNote(int noteStart,int noteEnd,int noteHeight,int used,int budget,int end,
        Func<int,int,int> measure){
        if(noteStart>=end)return end;
        if(noteEnd<=end && used+noteHeight<=budget){
            int trial=measure(end,used+noteHeight);
            if(trial>=noteEnd)return trial;
        }
        // Cut before the entire callout if it will not fit alongside the note.
        return measure(noteStart,used);
    }
    static FootnoteBlock FitNoteText(Graphics device,Font font,StringFormat format,string prefix,string body,int width,int height){
        string full=prefix+body;
        int chars,lines;
        var measured=device.MeasureString(full,font,new SizeF(width,height),format,out chars,out lines);
        chars=Math.Min(chars,full.Length);
        // Keep the split on a text element boundary, including non-BMP and combining characters.
        if(chars>0&&chars<full.Length){
            int[] elements=StringInfo.ParseCombiningCharacters(full);
            int index=Array.BinarySearch(elements,chars);
            if(index<0)chars=elements[~index-1];
        }
        if(chars<prefix.Length||lines==0)return null;
        return new FootnoteBlock(full.Substring(0,chars),full.Substring(chars),Math.Min(height,Math.Max(1,(int)Math.Ceiling(measured.Height)+2)));
    }
    static void DrawFootnotes(Graphics device,Rectangle margins,Font font,StringFormat format,IList<FootnoteBlock> blocks,int used,bool continuationPage){
        if(blocks.Count==0)return;
        int y=continuationPage?margins.Top:margins.Bottom-used;
        device.DrawLine(Pens.DimGray,margins.Left,y+1,margins.Left+Math.Min(120,margins.Width),y+1);
        y+=8;
        foreach(var block in blocks){
            device.DrawString(block.Text,font,Brushes.Black,new RectangleF(margins.Left,y,margins.Width,block.Height),format);
            y+=block.Height;
        }
    }
    static List<PrintedFootnote> PreparePrintNotes(RichTextBox printText,IList<Tuple<int,D>> notes,int prefix,ref int number,List<int> breaks){
        int shift=0;
        var result=new List<PrintedFootnote>();
        var moves=new List<Tuple<int,int>>();
        foreach(var item in notes){
            int original=prefix+item.Item1;
            int start=original+shift,sequence=++number;
            string marker="\u2060["+sequence.ToString(CultureInfo.InvariantCulture)+"]";
            int size=printText.TextLength;
            printText.Select(start,0);printText.SelectedText=marker;
            int inserted=printText.TextLength-size;
            if(inserted!=marker.Length)throw new InvalidDataException(Locale.T("No se pudo preparar la llamada de una nota al pie."));
            printText.Select(start,inserted);printText.SelectionCharOffset=3;
            result.Add(new PrintedFootnote(start,start+inserted,sequence,Model.S(item.Item2,"body")));
            shift+=inserted;moves.Add(Tuple.Create(original,inserted));
        }
        int index=0,delta=0;
        for(int i=0;i<breaks.Count;i++){
            int boundary=breaks[i];
            while(index<moves.Count&&moves[index].Item1<boundary){delta+=moves[index].Item2;index++;}
            breaks[i]=boundary+delta;
        }
        return result;
    }
    void VerifyPrintNotes(){
        using(var draft=new RichTextBox{Text="Cabecera\n\nRío y bosque",MaxLength=Int32.MaxValue})
        using(var bitmap=new Bitmap(700,900))
        using(var graphics=Graphics.FromImage(bitmap))
        using(var font=new Font("Segoe UI",8))
        using(var format=new StringFormat{FormatFlags=StringFormatFlags.LineLimit|StringFormatFlags.MeasureTrailingSpaces}){
            const int prefix=10;
            var chapter=Model.Chapter("Prueba", "");
            string source=draft.Text.Substring(prefix);
            var first=Footnotes.Create("Nota del río",source,0,3);
            var second=Footnotes.Create(String.Concat(Enumerable.Repeat("Un árbol, un río y un cielo 🌙. ",120)),source,6,6);
            A(chapter,Footnotes.Key).AddRange(new[]{first,second});
            var stops=new List<int>{prefix+4};
            int number=0;
            var markers=PreparePrintNotes(draft,Footnotes.Positions(chapter,source),prefix,ref number,stops);
            if(number!=2||stops[0]!=prefix+4+(markers[0].End-markers[0].Start))
                throw new InvalidDataException(Locale.T("Los indicadores de nota desplazaron mal los saltos."));
            string remaining=S(second,"body");var reconstructed=new System.Text.StringBuilder();
            int pages=0;
            while(remaining!=""){
                string label=pages++==0?"2. ":"2 (continuación). ";
                var block=FitNoteText(graphics,font,format,label,remaining,330,110);
                if(block==null||block.Remaining.Length>=remaining.Length||pages>100)
                    throw new InvalidDataException(Locale.T("Sin avance en la continuación de una nota."));
                var bounds=new Rectangle(15,15,330,118);
                DrawFootnotes(graphics,bounds,font,format,new[]{block},block.Height+8,pages>1);
                reconstructed.Append(block.Text.Substring(label.Length));
                remaining=block.Remaining;
            }
            if(pages<2||reconstructed.ToString()!=S(second,"body"))
                throw new InvalidDataException(Locale.T("La impresión perdió texto de una nota larga."));
        }
    }
    void PrintWork(bool preview,bool all){
        Sync();var chapters=all?PublicationNodes(book).ToList():new List<D>();
        if(!all&&chapter!=null)chapters.Add(chapter);if(chapters.Count==0)return;
        PrintManuscript(chapters,all?S(book,"name"):S(chapter,"title"),null,doc=>{
            if(preview){using(var dlg=new PrintPreviewDialog{Document=doc,Width=960,Height=740,UseAntiAlias=true})dlg.ShowDialog(this);}
            else using(var dlg=new PrintDialog{Document=doc,UseEXDialog=true})if(dlg.ShowDialog(this)==DialogResult.OK)doc.Print();
        });
    }

    void SaveManuscriptPdf(string path,IList<D> chapters,PdfPublication edition=null){
        SaveManuscriptPdf(path,chapters,edition,book);
    }
    void SaveManuscriptPdf(string path,IList<D> chapters,PdfPublication edition,D book){
        if(edition==null)edition=new PdfPublication(Model.Name(book));
        bool replace=File.Exists(path);
        Model.Atomic(path,staged=>{
            using(var output=File.Create(staged))new VectorBookComposer(output,book,edition).Write(chapters);
        },false,replace:replace);
    }

    internal void VerifyPrintTables(string reference,string folder){
        Directory.CreateDirectory(folder);
        foreach(string format in BookPage.PaperKeys){
            var sample=Model.New("Verificación de composición "+format);
            sample["paper"]=format;
            string warning;
            var chapters=WordImport.Read(reference,out warning,sample);
            if(!chapters.Any(item=>S(item,"nativeRtf").Contains(@"\trowd")))
                throw new InvalidDataException(Locale.T("La referencia DOCX no aportó ninguna tabla editable."));
            book=sample;
            try{
                SaveManuscriptPdf(Path.Combine(folder,"composicion-"+format+".pdf"),chapters);
            }finally{book=null;}
        }
    }

    internal void CheckNativePdf(string folder){
        var previous=book;
        book=Model.New("PDF sin impresora");
        try{
            BookInterior.Choices[0].Apply(book);
            var first=Model.Chapter("Árbol", "Parte I");
            first["html"]=Model.Html("Río y bosque. これは物語です。");
            var second=Model.Chapter("Mar", "Parte II");
            second["html"]=Model.Html("Cielo y océano. हिन्दी पाठ।");
            string output=Path.Combine(folder,"motor-pdf.pdf");
            book["paper"]="6x9";
            var edition=new PdfPublication("PDF nativo"){Author="WORL-D",Cover=true,Contents=true,
                Imprint="Créditos",Dedication="A quienes escriben.",Bleed=3};
            SaveManuscriptPdf(output,new[]{first,second},edition);
            string serialization=Encoding.ASCII.GetString(File.ReadAllBytes(output));
            if(!serialization.Contains("/Type /Pages /Count 6")||!serialization.Contains("/Outlines")||
                !serialization.Contains("/FontFile2")||!serialization.Contains("/ToUnicode")||!serialization.Contains("/TrimBox")||
                serialization.Contains("/Subtype /Image"))
                throw new InvalidDataException("El motor PDF no conservó la paginación y los marcadores.");
        }finally{book=previous;}
    }

    void ExportPdf(){ExportPdf(null);}
    void ExportPdf(D[] selection){Sync();ExportPdf(selection,book);}
    void ExportPdf(D[] selection,D book){
        var chapters=selection??PublicationNodes(book);
        if(chapters.Length==0){MessageBox.Show(this,Locale.T("Añade un capítulo para exportar la novela."),Locale.T("Exportar PDF"));return;}
        using(var form=new AtlasWindow(Locale.T("Exportar PDF"),Locale.T("Elegir destino"))){
            var metadata=form.Section("Portada y preliminares");
            AtlasUi.Add(metadata,new Label{AutoSize=true,ForeColor=Surface.Muted,
                Text=Locale.T("El PDF usa el tamaño de papel, los márgenes y la numeración del libro.")});
            var title=AtlasUi.TextField(Model.Name(book),false);title.MaxLength=250;AtlasUi.Field(metadata,"Título",title);
            var author=AtlasUi.TextField(Model.S(book,"author"),false);author.MaxLength=250;AtlasUi.Field(metadata,"Autoría",author);
            var cover=new CheckBox{AutoSize=true,Text=Locale.T("Incluir portada")};AtlasUi.Add(metadata,cover);
            System.Windows.Media.Imaging.BitmapSource illustration=null;
            var coverName=new Label{AutoSize=true,Text=Locale.T("Portada tipográfica"),ForeColor=Surface.Muted};
            AtlasUi.Add(metadata,Surface.Button("Elegir imagen de portada…",()=>Safe(()=>{
                using(var dialog=new OpenFileDialog{Filter=Locale.T("Imágenes PNG o JPEG")+" (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg"}){
                    if(dialog.ShowDialog(form)!=DialogResult.OK)return;
                    using(var file=File.OpenRead(dialog.FileName)){
                        if(file.Length>16000000)throw new InvalidDataException(Locale.T("La imagen de portada supera 16 MB."));
                        using(var bytes=new MemoryStream()){file.CopyTo(bytes);illustration=VectorBookComposer.Bitmap(bytes.ToArray());}
                    }
                    coverName.Text=Path.GetFileName(dialog.FileName);cover.Checked=true;
                }
            })));
            AtlasUi.Add(metadata,Surface.Button("Quitar imagen de portada",()=>{
                illustration=null;coverName.Text=Locale.T("Portada tipográfica");
            }));
            AtlasUi.Add(metadata,coverName);
            var contents=new CheckBox{AutoSize=true,Text=Locale.T("Incluir índice de capítulos"),Checked=true};AtlasUi.Add(metadata,contents);
            var imprint=AtlasUi.TextField("",true);imprint.MaxLength=12000;AtlasUi.Field(metadata,"Créditos",imprint);
            var dedication=AtlasUi.TextField("",true);dedication.MaxLength=12000;AtlasUi.Field(metadata,"Dedicatoria",dedication);
            var bleed=AtlasUi.Choice(new[]{"0 mm","2 mm","3 mm","1/8 pulgada (3,175 mm)","5 mm"},"0 mm");AtlasUi.Field(metadata,"Sangrado por lado",bleed);
            var edition=new PdfPublication(Model.Name(book));
            var options=selection!=null?null:new LinkChoices(form.Section("Capítulos en orden del relato"),chapters,
                chapters.Select(item=>(object)S(item,"id")).ToList(),"capítulos",()=>form.Feedback.Text="");
            D[] selected=chapters;
            form.Commit=()=>{
                if(options!=null){
                    var ids=new HashSet<string>(options.Result(new L()).Cast<string>(),StringComparer.Ordinal);
                    selected=chapters.Where(item=>ids.Contains(S(item,"id"))).ToArray();
                }
                if(selected.Length==0){form.SelectPage(1);form.Feedback.Text=Locale.T("Marca al menos un capítulo.");return false;}
                if(String.IsNullOrWhiteSpace(title.Text)){form.SelectPage(0);title.Focus();form.Feedback.Text=Locale.T("Escribe un título para el libro.");return false;}
                edition.Title=title.Text.Trim();edition.Author=author.Text.Trim();edition.Cover=cover.Checked;
                edition.Contents=contents.Checked;edition.Imprint=imprint.Text.Trim();edition.Dedication=dedication.Text.Trim();
                edition.Bleed=new[]{0.0,2,3,3.175,5}[bleed.SelectedIndex];
                edition.CoverImage=edition.Cover?illustration:null;
                return true;
            };
            form.SelectPage(0);
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            string path=ChoosePath(true,"Documento PDF (*.pdf)|*.pdf","pdf");
            if(path==null)return;
            ProtectProjectFiles(path);
            if(Same(path))throw new InvalidDataException(Locale.T("Selecciona un destino distinto del proyecto."));
            try{
                UseWaitCursor=true;
                SaveManuscriptPdf(path,selected,edition,book);
            }finally{UseWaitCursor=false;}
        }
    }

    void PrintManuscript(IList<D> chapters,string documentName,PrinterSettings printer,Action<PrintDocument> output){
        var g=new BookPage(book);
        using(var doc=new PrintDocument()){
            doc.DocumentName=documentName;
            bool a5=g.Paper=="A5";
            PaperSize paper=null;
            if(printer!=null){
                doc.PrinterSettings=printer;
                var kind=a5?PaperKind.A5:PaperKind.A4;
                if(g.Paper=="A4"||g.Paper=="A5")
                    paper=printer.PaperSizes.Cast<PaperSize>().FirstOrDefault(size=>size.Kind==kind);
                doc.DefaultPageSettings.Landscape=false;
            }
            doc.DefaultPageSettings.PaperSize=paper??new PaperSize(Locale.T(g.PaperLabel),BookPage.Units(g.Width),BookPage.Units(g.Height));
            doc.DefaultPageSettings.Margins=new Margins(BookPage.Units(g.Left),BookPage.Units(g.Right),BookPage.Units(g.Top),BookPage.Units(g.Bottom));
            Action<PrintPageEventArgs> page=null;
            // A new composer is required whenever preview or print starts over.
            doc.BeginPrint+=(sender,args)=>{
                if(page!=null)throw new InvalidOperationException(Locale.T("Ya hay un trabajo de impresión activo."));
                page=ComposePrintPage(chapters);
            };
            doc.PrintPage+=(sender,args)=>page(args);
            doc.EndPrint+=(sender,args)=>{if(page!=null){page(null);page=null;}};
            try{output(doc);}
            finally{if(page!=null)page(null);}
        }
    }

    Action<PrintPageEventArgs> ComposePrintPage(IList<D> chapters){
        // The printer may request pages through multiple paint cycles.
        var session=new PrintComposition(this,chapters);
        return page=>{if(page==null)session.Dispose();else session.Render(page);};
    }

    void ComposeManuscript(IList<D> chapters,Action<Func<PrintPageEventArgs,string>> output){
        using(var session=new PrintComposition(this,chapters))output(session.Render);
    }

    sealed class PrintComposition : IDisposable {
        readonly Studio studio;
        readonly IList<D> chapters;
        readonly BookPage geometry;
        readonly RichTextBox copy=new RichTextBox{MaxLength=Int32.MaxValue,DetectUrls=false};
        readonly Font noteFont=new Font("Segoe UI",8);
        readonly StringFormat noteStyle=new StringFormat{FormatFlags=StringFormatFlags.LineLimit|StringFormatFlags.MeasureTrailingSpaces};
        readonly List<IList<Tuple<int,D>>> chapterNotes=new List<IList<Tuple<int,D>>>();
        int k,offset,num,noteIndex,callout,continuationNumber;
        bool loaded,trailingPage;
        List<int> forced=new List<int>();
        List<PrintedFootnote> notes=new List<PrintedFootnote>();
        string continuation="";

        internal PrintComposition(Studio studio,IList<D> chapters){
            this.studio=studio;this.chapters=chapters;geometry=new BookPage(studio.book);
            try{
                foreach(var item in chapters){
                    if(Footnotes.Read(item).Count==0){chapterNotes.Add(new Tuple<int,D>[0]);continue;}
                    RichDocument.LoadChapter(copy,item);chapterNotes.Add(Footnotes.Positions(item,ImagePositions.Text(copy)));
                }
            }catch{Dispose();throw;}
        }

        public void Dispose(){copy.Dispose();noteFont.Dispose();noteStyle.Dispose();}

        static void EnsurePrintableWidth(RichTextBox copy,PrintPageEventArgs page,D chapter){
            int width=(int)Math.Round(page.MarginBounds.Width*14.4);
            if(ManuscriptTables.MaxWidth(copy)>width+28||
                ImagePositions.Read(copy).Any(position=>ImagePositions.At(copy,position).WidthTwips>width+28))
                throw new InvalidDataException(Locale.F("Una tabla o imagen de «{0}» supera el ancho imprimible. Amplía el papel, reduce los márgenes o ajusta el objeto.",S(chapter,"title")));
        }

        internal string Render(PrintPageEventArgs e){
                string title=loaded?null:S(chapters[k],"title");
                if(!loaded){
                    RichDocument.LoadChapter(copy,chapters[k]);
                    EnsurePrintableWidth(copy,e,chapters[k]);
                    var breaks=NativeType.PageBreakStarts(copy);
                    foreach(int position in breaks){copy.Select(position,0);NativeType.SetPageBreak(copy,false);}
                    copy.Select(0,0);NativeType.SetPageBreak(copy,false);
                    int before=copy.TextLength;
                    copy.SelectedText=S(chapters[k],"title")+"\n\n";
                    int prefix=copy.TextLength-before;
                    forced=breaks.Select(position=>position+prefix).ToList();
                    copy.Select(0,S(chapters[k],"title").Length);
                    var interior=BookInterior.Get(studio.book);
                    using(var heading=new Font("Georgia",interior==null?18:interior.Heading,FontStyle.Bold))
                        copy.SelectionFont=heading;
                    copy.SelectionAlignment=interior!=null&&interior.Centered?HorizontalAlignment.Center:HorizontalAlignment.Left;
                    notes=PreparePrintNotes(copy,chapterNotes[k],prefix,ref callout,forced);noteIndex=0;
                    loaded=true;
                }
                int next=offset;
                var margins=e.MarginBounds;var blocks=new List<FootnoteBlock>();int used=0;
                bool continued=continuation!="";
                if(margins.Width<=0||margins.Height<=8)throw new InvalidOperationException(Locale.T("Los márgenes dejan el folio sin área imprimible."));
                if(continued){
                    var rest=FitNoteText(e.Graphics,noteFont,noteStyle,continuationNumber+" (continuación). ",continuation,
                        margins.Width,margins.Height-8);
                    if(rest==null||rest.Remaining.Length>=continuation.Length)
                        throw new InvalidOperationException(Locale.T("No cabe la continuación de la nota en los márgenes de impresión."));
                    blocks.Add(rest);used=rest.Height+8;continuation=rest.Remaining;
                }else if(trailingPage)trailingPage=false;
                else{
                    int end=forced.FirstOrDefault(position=>position>offset);
                    if(end==0)end=copy.TextLength;
                    Func<int,int,int> measure=(cap,reserved)=>{
                        if(cap<=offset)return offset;
                        var area=new Rectangle(margins.X,margins.Y,margins.Width,margins.Height-reserved);
                        return Math.Min(cap,NativeType.FormatPage(copy,e,area,offset,cap,false));
                    };
                    int available=Math.Max(0,margins.Height*2/5);
                    next=measure(end,0);
                    while(noteIndex<notes.Count&&notes[noteIndex].Start<next){
                        var note=notes[noteIndex];
                        int separator=used==0?8:0;
                        var block=FitNoteText(e.Graphics,noteFont,noteStyle,note.Number+". ",note.Body,margins.Width,
                            Math.Max(1,available-used-separator));
                        int need=block==null?available+1:separator+block.Height;
                        int cut=FitPrintedNote(note.Start,note.End,need,used,available,next,measure);
                        if(cut<note.End){next=cut;break;}
                        blocks.Add(block);used+=need;noteIndex++;next=cut;
                        if(block.Remaining!=""){
                            continuation=block.Remaining;continuationNumber=note.Number;
                            if(noteIndex<notes.Count&&notes[noteIndex].Start<next){
                                next=measure(notes[noteIndex].Start,used);
                                if(next<note.End)throw new InvalidOperationException(Locale.T("No se pudo mantener la llamada junto a la nota."));
                            }
                            break;
                        }
                    }
                    if(next<=offset&&offset<copy.TextLength)
                        throw new InvalidOperationException(Locale.T("No caben el pasaje y la llamada de la nota en el papel y márgenes seleccionados."));
                    if(next>offset){
                        var area=new Rectangle(margins.X,margins.Y,margins.Width,margins.Height-used);
                        int drawn=NativeType.FormatPage(copy,e,area,offset,next,true);
                        if(drawn<next)throw new InvalidOperationException(Locale.T("La impresión cambió respecto al cálculo del folio."));
                    }
                    trailingPage=next>=copy.TextLength&&forced.Contains(copy.TextLength);
                }
                DrawFootnotes(e.Graphics,margins,noteFont,noteStyle,blocks,used,continued);
                num++;
                using(var font=new Font("Segoe UI",9))
                using(var line=new StringFormat{LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,
                    FormatFlags=StringFormatFlags.NoWrap}){
                    line.Alignment=BookPage.PrintAlign(geometry.HeaderAlign);
                    e.Graphics.DrawString(BookPage.HeaderText(studio.book),font,Brushes.DimGray,
                        new RectangleF(e.MarginBounds.Left,0,e.MarginBounds.Width,e.MarginBounds.Top),line);
                    line.Alignment=StringAlignment.Center;
                    e.Graphics.DrawString(BookPage.FooterText(studio.book,num),font,Brushes.DimGray,
                        new RectangleF(e.MarginBounds.Left,e.MarginBounds.Bottom,e.MarginBounds.Width,Math.Max(1,e.PageBounds.Bottom-e.MarginBounds.Bottom)),line);
                }
                offset=next;
                if(offset>=copy.TextLength&&!trailingPage&&continuation==""){k++;offset=0;loaded=false;}
                e.HasMorePages=k<chapters.Count;
                return title;
        }
    }
}
}

namespace WorldDesktop {
internal sealed class WordRevisions {
    readonly XNamespace w;
    int number;
    internal WordRevisions(XNamespace space){w=space;}
    internal static IList<Tuple<int,D>> Positions(D chapter,string content){
        if(!chapter.ContainsKey("proposals"))return new List<Tuple<int,D>>();
        var result=Model.Rows(chapter,"proposals").Where(row=>Model.S(row,"state")=="Pendiente")
            .Select(row=>Tuple.Create(Studio.LocateProposal(content,row),row)).OrderBy(row=>row.Item1).ToList();
        int previousEnd=-1;
        foreach(var pair in result){
            string before=Model.S(pair.Item2,"before"),after=Model.S(pair.Item2,"after");
            if(pair.Item1<0||pair.Item1<previousEnd||!Plain(before)||!Plain(after))
                throw new InvalidDataException(Locale.F("Revisa las propuestas superpuestas, ambiguas o de varios párrafos en «{0}» antes de exportar DOCX.", Model.Name(chapter)));
            previousEnd=pair.Item1+before.Length;
        }
        return result;
    }

    static bool Plain(string text){return text.All(ch=>ch>=' '&&ch!=ManuscriptImage.Marker&&ch!='\ufff9'&&ch!='\ufffb');}
    internal void Emit(XElement paragraph,D change,Action<XElement> original){
        string before=Model.S(change,"before"),after=Model.S(change,"after");
        XElement deleted=null;
        if(before.Length>0){
            deleted=Mark("del",change);
            original(deleted);
            foreach(var text in deleted.Descendants(w+"t"))text.Name=w+"delText";
            paragraph.Add(deleted);
        }
        if(after.Length>0){
            var inserted=Mark("ins",change);
            var style=deleted==null?null:deleted.Descendants(w+"rPr").FirstOrDefault();
            inserted.Add(new XElement(w+"r",style==null?null:new XElement(style),
                new XElement(w+"t",new XAttribute(XNamespace.Xml+"space","preserve"),after)));
            paragraph.Add(inserted);
        }
    }
    XElement Mark(string name,D change){
        string author=Model.S(change,"author"),date=Model.S(change,"createdUtc");
        DateTime parsed;
        return new XElement(w+name,new XAttribute(w+"id",++number),new XAttribute(w+"author",author==""?"WORL-D":author),
            DateTime.TryParse(date,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out parsed)?
                new XAttribute(w+"date",parsed.ToUniversalTime().ToString("o",CultureInfo.InvariantCulture)):null);
    }
    static bool TryText(XElement change,XNamespace w,out string content){
        content="";
        if(change==null||change.Parent==null||change.Parent.Name!=w+"p"||
            !change.HasElements||change.Elements().Any(run=>run.Name!=w+"r"||
                run.Elements().Any(item=>item.Name!=w+"rPr"&&item.Name!=w+(change.Name==w+"del"?"delText":"t"))))return false;
        content=String.Concat(change.Descendants(w+(change.Name==w+"del"?"delText":"t")).Select(item=>item.Value));
        return content!=""&&Plain(content);
    }
    internal static Dictionary<string,D> PrepareImport(XDocument document,XNamespace w,List<string> losses){
        var changes=new Dictionary<string,D>();
        var body=document.Root.Element(w+"body");
        if(body==null)return changes;
        foreach(var item in body.Descendants().Where(node=>node.Name==w+"ins"||node.Name==w+"del").ToArray()){
            if(item.Parent==null)continue;
            string content;
            if(!TryText(item,w,out content))continue;
            bool remove=item.Name==w+"del";
            string author=(string)item.Attribute(w+"author")??"",date=(string)item.Attribute(w+"date")??"";
            string next="";
            // Indentation between revision elements is XML formatting. Never cross
            // an actual run (even a single space), a bookmark or any other markup.
            XNode adjacent=item.NextNode;
            while(adjacent is XText&&!(adjacent is XCData)&&
                ((XText)adjacent).Value.All(ch=>ch==' '||ch=='\t'||ch=='\r'||ch=='\n'))
                adjacent=adjacent.NextNode;
            var sibling=adjacent as XElement;
            if(remove&&sibling!=null&&sibling.Name==w+"ins"&&
                ((string)sibling.Attribute(w+"author")??"")==author&&TryText(sibling,w,out next))sibling.Remove();
            else next="";
            string token="__WORLDREV"+Model.Id()+"__";
            changes.Add(token,Model.Obj("id",Model.Id(),"before",remove?content:"","after",remove?next:content,
                "state","Pendiente","author",author,"createdUtc",date));
            var marker=new XElement(w+"r",new XElement(w+"t",token));
            var original=remove?item.Elements(w+"r").Select(run=>new XElement(run)).ToArray():new XElement[0];
            foreach(var text in original.SelectMany(run=>run.Elements(w+"delText")))text.Name=w+"t";
            item.ReplaceWith(new object[]{marker,original});
        }
        if(body.Descendants().Any(node=>node.Name==w+"ins"||node.Name==w+"del"||node.Name==w+"moveFrom"||node.Name==w+"moveTo"))
            losses.Add("revisiones estructurales fuera del intercambio de texto");
        return changes;
    }
}

internal static class WordImport {
    static readonly System.Xml.Linq.XNamespace W="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    const int MaxPackageBytes=128*1024*1024,MaxMappedXml=48*1024*1024;
    sealed class ImportBuffer:MemoryStream {
        public override void Write(byte[] buffer,int offset,int count){
            if(Position>MaxMappedXml-count)throw new InvalidDataException(Locale.T("La estructura del DOCX supera el límite tras expandir el formato."));
            base.Write(buffer,offset,count);
        }
        public override void WriteByte(byte value){
            if(Position>=MaxMappedXml)throw new InvalidDataException(Locale.T("La estructura del DOCX supera el límite tras expandir el formato."));
            base.WriteByte(value);
        }
    }
    static FileStream OpenPackage(string path){
        var source=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(source.Length<=MaxPackageBytes)return source;
        source.Dispose();
        throw new InvalidDataException(Locale.T("El DOCX supera el límite de 128 MiB."));
    }

    static System.Xml.XmlReader Reader(Stream s){return System.Xml.XmlReader.Create(s,new System.Xml.XmlReaderSettings{DtdProcessing=System.Xml.DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=32000000});}
    static System.Xml.Linq.XDocument ReadXml(System.IO.Compression.ZipArchiveEntry e){
        if(e.Length>32000000)throw new InvalidDataException(Locale.T("La parte XML supera el límite de importación."));
        using(var stream=e.Open())using(var reader=Reader(stream))return System.Xml.Linq.XDocument.Load(reader);
    }
    static string Val(System.Xml.Linq.XElement e,string attr="val"){return e==null?"":(string)e.Attribute(W+attr)??"";}
    static string Escape(string value){
        var b=new System.Text.StringBuilder();
        foreach(char ch in value){if(ch=='{'||ch=='}'||ch=='\\')b.Append('\\').Append(ch);
            else if(ch>=32&&ch<127)b.Append(ch);else b.Append(@"\u").Append((short)ch).Append('?');}
        return b.ToString();
    }
    static int Number(string s,int fallback){int n;return Int32.TryParse(s,out n)?n:fallback;}
    static bool On(System.Xml.Linq.XElement el){return el!=null&&!new[]{"0","false","off","none"}.Contains(Val(el));}
    static Dictionary<string,System.Xml.Linq.XElement> Cascade(IEnumerable<System.Xml.Linq.XElement> nodes){
        var result=new Dictionary<string,System.Xml.Linq.XElement>();foreach(var item in nodes)result[item.Name.LocalName]=item;return result;
    }
    static System.Xml.Linq.XElement Get(Dictionary<string,System.Xml.Linq.XElement> map,string key){
        System.Xml.Linq.XElement e;return map.TryGetValue(key,out e)?e:null;
    }
    static IEnumerable<XElement> ExpandPageBreaks(XElement paragraph){
        if(!paragraph.Elements("run").Elements("page-break").Any()){yield return paragraph;yield break;}
        var format=paragraph.Element("format");
        var current=new XElement("p",new XElement(format));
        foreach(var run in paragraph.Elements("run")){
            XElement pending=null;
            foreach(var part in run.Elements().Where(e=>e.Name!="format")){
                if(part.Name=="page-break"){
                    if(current.Elements("run").Any()||current.Attribute("forced-page")!=null){
                        yield return current;
                        current=new XElement("p",new XElement(format),new XAttribute("continuation","1"));
                    }
                    current.SetAttributeValue("forced-page","1");pending=null;
                }else{
                    if(pending==null){
                        pending=new XElement("run",new XElement(run.Element("format")));current.Add(pending);
                    }
                    pending.Add(new XElement(part));
                }
            }
        }
        yield return current;
    }
    static Dictionary<string,string> ReadFootnotes(System.IO.Compression.ZipArchive zip,List<string> losses){
        var result=new Dictionary<string,string>(StringComparer.Ordinal);
        var relationships=zip.GetEntry("word/_rels/document.xml.rels");
        if(relationships==null)return result;
        XNamespace rel="http://schemas.openxmlformats.org/package/2006/relationships";
        var connection=ReadXml(relationships).Descendants(rel+"Relationship").FirstOrDefault(n=>
            (string)n.Attribute("Type")==Footnotes.Relationship&&(string)n.Attribute("TargetMode")!="External");
        if(connection==null)return result;
        var origin=new Uri("https://package.invalid/word/document.xml");
        Uri target;
        if(!Uri.TryCreate(origin,(string)connection.Attribute("Target"),out target)||
            target.Scheme!=origin.Scheme||target.Authority!=origin.Authority||target.Query!=""||target.Fragment!="")return result;
        var part=zip.GetEntry(Uri.UnescapeDataString(target.AbsolutePath.TrimStart('/')));
        if(part==null)return result;
        var document=ReadXml(part);
        if(document.Root==null||document.Root.Name!=W+"footnotes")throw new InvalidDataException(Locale.T("La parte de notas al pie no es válida."));
        if(document.Descendants().Any(n=>n.Name==W+"rPr"&&n.Parent.Element(W+"footnoteRef")==null||n.Name==W+"drawing"||n.Name==W+"tbl"))
            losses.Add("formato e imágenes dentro de notas al pie, conservadas como texto");
        foreach(var note in document.Root.Elements(W+"footnote").Where(n=>Val(n,"type")==""||Val(n,"type")=="normal")){
            string id=Val(note,"id");
            if(id==""||result.ContainsKey(id))throw new InvalidDataException(Locale.T("El DOCX contiene identificadores de nota inválidos o repetidos."));
            string body=String.Join("\n",note.Descendants(W+"p").Select(p=>String.Concat(p.Descendants()
                .Where(t=>(t.Name==W+"t"||t.Name==W+"tab"||t.Name==W+"br"||t.Name==W+"cr")&&
                    !t.Ancestors(W+"del").Any()&&t.Ancestors(W+"p").FirstOrDefault()==p)
                .Select(t=>t.Name==W+"t"?t.Value:t.Name==W+"tab"?"\t":"\n"))));
            if(body.StartsWith(" ",StringComparison.Ordinal)&&note.Descendants(W+"footnoteRef").Any())body=body.Substring(1);
            result.Add(id,body);
        }
        return result;
    }

    static void RemoveImportMarkers(RichTextBox box,D chapter,Dictionary<string,D> markers){
        if(markers.Count==0)return;
        string original=ImagePositions.Text(box);
        var positions=markers.Select(marker=>new{Token=marker.Key,Data=marker.Value,Offset=original.IndexOf(marker.Key,StringComparison.Ordinal)}).
            OrderBy(marker=>marker.Offset).ToArray();
        if(positions.Any(marker=>marker.Offset<0))throw new InvalidDataException(Locale.T("No se pudieron localizar todas las marcas importadas."));
        for(int i=positions.Length-1;i>=0;i--){
            box.Select(positions[i].Offset,positions[i].Token.Length);box.SelectedText="";
        }
        string clean=ImagePositions.Text(box);int removed=0;
        foreach(var marker in positions){
            int position=marker.Offset-removed;
            removed+=marker.Token.Length;
            var data=marker.Data;
            if(data.ContainsKey("body"))Model.A(chapter,Footnotes.Key).Add(Footnotes.Create(ValText(data,"body"),clean,position,0));
            else if(data.ContainsKey("wrap")){
                if(position>=clean.Length||clean[position]!=ManuscriptImage.Marker)
                    throw new InvalidDataException(Locale.T("La imagen flotante importada perdió su anclaje."));
                WordFloating.SetAnchor(data,ImagePositions.At(box,position),clean,position);
                Model.A(chapter,WordFloating.Key).Add(data);
            }
            else{
                string before=ValText(data,"before");
                if(position>clean.Length-before.Length||String.CompareOrdinal(clean,position,before,0,before.Length)!=0)
                    throw new InvalidDataException(Locale.T("La revisión importada perdió su posición."));
                Footnotes.Anchor(data,clean,position,before.Length);
                Model.A(chapter,"proposals").Add(data);
            }
        }
    }
    static string ValText(D row,string key){return Model.S(row,key);}
    static Dictionary<string,string> PictureParts(System.IO.Compression.ZipArchive zip){
        var result=new Dictionary<string,string>(StringComparer.Ordinal);
        var data=zip.GetEntry("word/_rels/document.xml.rels");
        if(data==null)return result;
        XNamespace rel="http://schemas.openxmlformats.org/package/2006/relationships";
        var origin=new Uri("https://package.invalid/word/document.xml");
        foreach(var relationship in ReadXml(data).Descendants(rel+"Relationship").Where(n=>
            (string)n.Attribute("Type")==WordImages.Relationship&&(string)n.Attribute("TargetMode")!="External")){
            string id=(string)relationship.Attribute("Id"),location=(string)relationship.Attribute("Target");
            Uri target;
            if(String.IsNullOrEmpty(id)||String.IsNullOrEmpty(location)||!Uri.TryCreate(origin,location,out target)||
                target.Scheme!=origin.Scheme||target.Authority!=origin.Authority||target.Query!=""||target.Fragment!="")continue;
            if(result.ContainsKey(id))throw new InvalidDataException(Locale.T("El DOCX contiene identificadores de imágenes repetidos."));
            result.Add(id,Uri.UnescapeDataString(target.AbsolutePath.TrimStart('/')));
        }
        return result;
    }
    static int PictureTwips(XAttribute value){
        long emu;
        if(!Int64.TryParse((string)value,NumberStyles.None,CultureInfo.InvariantCulture,out emu)||emu<=0)return 0;
        return (int)Math.Max(1,Math.Min(144000,Math.Round(emu/635.0)));
    }
    static ManuscriptImage ReadPicture(System.IO.Compression.ZipArchive zip,Dictionary<string,string> parts,XElement picture){
        string path;
        if(!parts.TryGetValue((string)picture.Attribute("id")??"",out path))return null;
        var entry=zip.GetEntry(path);
        if(entry==null||entry.Length==0)return null;
        if(entry.Length>ManuscriptImage.MaxBytes)throw new InvalidDataException(Locale.T("Una imagen del DOCX supera el límite de importación."));
        using(var stream=entry.Open())
        using(var bytes=new MemoryStream()){
            var buffer=new byte[32768];
            int read;
            while((read=stream.Read(buffer,0,buffer.Length))>0){
                if(bytes.Length+read>entry.Length)throw new InvalidDataException(Locale.T("El tamaño de la imagen del DOCX es incorrecto."));
                bytes.Write(buffer,0,read);
            }
            if(bytes.Length!=entry.Length)throw new InvalidDataException(Locale.T("Una imagen del DOCX está incompleta."));
            bytes.Position=0;
            return ManuscriptImage.FromRaster(bytes,PictureTwips(picture.Attribute("cx")),PictureTwips(picture.Attribute("cy")));
        }
    }
    internal static List<D> Read(string path,out string warnings,D destinationBook=null){
        using(var source=OpenPackage(path))
        using(var zip=new System.IO.Compression.ZipArchive(source,System.IO.Compression.ZipArchiveMode.Read,true)){
            if(zip.Entries.Count>10000)throw new InvalidDataException(Locale.T("El DOCX supera el número de partes admitido."));
            if(zip.Entries.GroupBy(part=>part.FullName,StringComparer.OrdinalIgnoreCase).Any(versions=>versions.Count()>1))
                throw new InvalidDataException(Locale.T("El DOCX contiene partes con nombres duplicados."));
            var main=zip.GetEntry("word/document.xml");if(main==null)throw new InvalidDataException(Locale.T("No se encontró un documento de Word."));
            var doc=ReadXml(main);if(doc.Root.Name!=W+"document")throw new InvalidDataException(Locale.T("Variante de DOCX incompatible."));
            var st=zip.GetEntry("word/styles.xml");if(st!=null)doc.Root.Add(ReadXml(st).Root);
            var losses=new List<string>();
            foreach(var pair in new[]{new[]{"pict","dibujos antiguos"},new[]{"hyperlink","destino de enlaces"},new[]{"endnoteReference","notas finales"},new[]{"commentRangeStart","comentarios"},new[]{"fldChar","campos automáticos"},new[]{"numPr","numeración de listas"},new[]{"headerReference","cabeceras"},new[]{"footerReference","pies de página"},new[]{"altChunk","contenido incrustado"}})
                if(doc.Descendants(W+pair[0]).Any())losses.Add(pair[1]);
            if(doc.Descendants(W+"br").Any(b=>Val(b,"type")=="column"))losses.Add("saltos de columna como saltos de línea");
            bool hasFootnoteReferences=doc.Descendants(W+"footnoteReference").Any();
            var notes=hasFootnoteReferences?ReadFootnotes(zip,losses):new Dictionary<string,string>();
            if(doc.Descendants(W+"footnoteReference").Any(n=>new[]{"1","true","on"}.Contains(Val(n,"customMarkFollows"))))
                losses.Add("marcas personalizadas de nota convertidas a numeración");
            var changes=WordRevisions.PrepareImport(doc,W,losses);
            var markers=new Dictionary<string,D>(StringComparer.Ordinal);
            bool relocatedNotes=false,missingNotes=false;
            var transform=new System.Xml.Xsl.XslCompiledTransform();
            using(var sheet=typeof(WordImport).Assembly.GetManifestResourceStream("WorldImport"))
            using(var reader=Reader(sheet))transform.Load(reader,new System.Xml.Xsl.XsltSettings(false,false),null);
            XDocument mapped;
            using(var buffer=new ImportBuffer()){
                using(var input=doc.CreateReader())
                using(var output=System.Xml.XmlWriter.Create(buffer,transform.OutputSettings))transform.Transform(input,output);
                buffer.Position=0;
                using(var input=Reader(buffer))mapped=XDocument.Load(input,LoadOptions.PreserveWhitespace);
            }
            var pictureParts=mapped.Descendants("image").Any()?PictureParts(zip):new Dictionary<string,string>();
            var pictureCache=new Dictionary<Tuple<string,int,int>,ManuscriptImage>();
            long imageBytes=0;
            int chapterPictures=0,unavailablePictures=0,floatingPictures=0,simplifiedFloats=0;
            var chapters=new List<D>();var body=new StringBuilder();string title=Path.GetFileNameWithoutExtension(path);
            var expectedRows=new List<int>();var paper=new BookPage(destinationBook);
            int flattenedTables=0;bool simplifiedTables=false;
            Action<XElement> writePicture=part=>{
                ManuscriptImage image=null;
                if(part.Name=="image"){
                    var key=Tuple.Create((string)part.Attribute("id")??"",PictureTwips(part.Attribute("cx")),PictureTwips(part.Attribute("cy")));
                    if(!pictureCache.TryGetValue(key,out image)){
                        try{image=ReadPicture(zip,pictureParts,part);}
                        catch(InvalidDataException){image=null;}
                        pictureCache.Add(key,image);
                    }
                }
                if(image==null){unavailablePictures++;body.Append("[Imagen no importada]");return;}
                imageBytes+=image.Png.Length;
                if(imageBytes>40L*1024*1024)throw new InvalidDataException(Locale.T("Las imágenes del DOCX superan el límite conjunto de importación."));
                var floating=part.Element("float");
                if(floating!=null){
                    bool simplified;
                    string token="__WORLDFLOAT"+Model.Id()+"__";
                    markers.Add(token,WordFloating.Import(floating,out simplified));body.Append(token);
                    floatingPictures++;if(simplified)simplifiedFloats++;
                }
                body.Append(image.EditorPicture());chapterPictures++;
            };
            Action<XElement> writeMark=part=>{
                string content;
                if(!notes.TryGetValue((string)part.Attribute("id")??"",out content)){missingNotes=true;return;}
                string token="__WORLDFN"+Model.Id()+"__";markers.Add(token,Model.Obj("body",content));body.Append(token);
            };
            var fonts=new List<string>{"Georgia"};var colors=new List<string>();
            var named=new Dictionary<string,D>();var paraRoles=new L();
            foreach(var stNode in mapped.Root.Element("styles").Elements("style")){
                string id=(string)stNode.Attribute("id"),styleName=(string)stNode.Attribute("name");
                if(String.IsNullOrWhiteSpace(id))continue;
                var attributes=Cascade(stNode.Elements(W+"rPr").Elements());
                string font=Val(Get(attributes,"rFonts"),"ascii");
                double points=Number(Val(Get(attributes,"sz")),26)/2.0;
                named[id]=Model.Obj("name",String.IsNullOrWhiteSpace(styleName)?id:styleName,"font",font==""?"Georgia":font,"pt",points);
            }
            Action finish=()=>{
                var table=new System.Text.StringBuilder(@"{\rtf1\ansi\deff0\uc1{\fonttbl");
                for(int i=0;i<fonts.Count;i++)table.Append(@"{\f").Append(i).Append(' ').Append(Escape(fonts[i].Replace(";",""))).Append(";}");
                table.Append(@"}{\colortbl;");
                foreach(var c in colors)table.Append(@"\red").Append(Convert.ToInt32(c.Substring(0,2),16)).Append(@"\green").Append(Convert.ToInt32(c.Substring(2,2),16)).Append(@"\blue").Append(Convert.ToInt32(c.Substring(4,2),16)).Append(';');
                var chap=Model.Chapter(title,"");chap["nativeRtf"]=table.Append('}').Append(body).Append('}').ToString();
                using(var box=new RichTextBox{MaxLength=Int32.MaxValue}){
                    box.Rtf=(string)chap["nativeRtf"];
                    if(markers.Count>0){
                        RemoveImportMarkers(box,chap,markers);
                        chap["nativeRtf"]=box.Rtf;
                    }
                    string content=ImagePositions.Text(box);
                    if(content.Count(ch=>ch==ManuscriptImage.Marker)!=chapterPictures)
                        throw new InvalidDataException(Locale.F("El editor no pudo conservar las imágenes del capítulo «{0}».", title));
                    if(expectedRows.Count>0&&!ManuscriptTables.Rows(content).Select(row=>row.Stops.Length).SequenceEqual(expectedRows))
                        throw new InvalidDataException(Locale.F("El editor no pudo conservar las filas y celdas del capítulo «{0}».", title));
                    chap["html"]=Model.Html(content);
                }
                markers.Clear();expectedRows.Clear();chapterPictures=0;
                chap["roles"]=new L(paraRoles);if(chapters.Count==0)chap["importStyles"]=named.Values.Cast<object>().ToList();paraRoles.Clear();chapters.Add(chap);body.Clear();fonts.Clear();fonts.Add("Georgia");colors.Clear();
            };
            Action<XElement> writeRuns=p=>{
                var fmt=p.Element("format");
                foreach(var run in p.Elements("run")){
                    var style=Cascade(fmt.Elements(W+"rPr").Elements().Concat(run.Element("format").Elements(W+"rPr").Elements()));
                    string font=Val(Get(style,"rFonts"),"ascii");if(font=="")font="Georgia";if(!fonts.Contains(font))fonts.Add(font);
                    body.Append(@"{\plain\f").Append(fonts.IndexOf(font)).Append(@"\fs").Append(Math.Max(2,Math.Min(1000,Number(Val(Get(style,"sz")),26))));
                    foreach(var tag in new[]{"b","i","u","strike"})if(On(Get(style,tag)))body.Append('\\').Append(tag=="u"?"ul":tag);
                    string c=Val(Get(style,"color"));if(System.Text.RegularExpressions.Regex.IsMatch(c,"^[0-9a-fA-F]{6}$")){
                        if(!colors.Contains(c))colors.Add(c);body.Append(@"\cf").Append(colors.IndexOf(c)+1);}
                    string fill=Val(Get(style,"shd"),"fill");string highlight=Val(Get(style,"highlight"));
                    if(highlight!=""&&highlight!="none"){
                        Color tone=Color.FromName(highlight);
                        if(highlight=="darkYellow")fill="808000";
                        else if(highlight=="darkCyan")fill="008080";
                        else if(tone.IsKnownColor)fill=(tone.ToArgb()&0xffffff).ToString("X6");
                    }
                    if(System.Text.RegularExpressions.Regex.IsMatch(fill,"^[0-9a-fA-F]{6}$")){
                        if(!colors.Contains(fill))colors.Add(fill);body.Append(@"\highlight").Append(colors.IndexOf(fill)+1);
                    }
                    body.Append(' ');
                    foreach(var t in run.Elements().Where(x=>x.Name.LocalName!="format")){
                        D proposal;
                        if(t.Name=="t"&&changes.TryGetValue(t.Value,out proposal))markers.Add(t.Value,proposal);
                        if(t.Name=="footnote")writeMark(t);
                        else if(t.Name=="image"||t.Name=="image-unavailable")writePicture(t);
                        else body.Append(t.Name=="br"||t.Name=="page-break"?@"\line ":t.Name=="tab"?@"\tab ":Escape(t.Value));
                    }
                    body.Append('}');
                }
            };
            bool started=false,afterTable=false;int count=0;
            Action<XElement,bool> writeParagraph=(p,canStartChapter)=>{
                var fmt=p.Element("format");var para=Cascade(fmt.Elements(W+"pPr").Elements());
                string name=String.Concat(p.Elements("run").Elements().Where(e=>e.Name=="t"||e.Name=="tab"||e.Name=="br").Select(t=>t.Name=="t"?t.Value:" "));
                if(canStartChapter&&p.Attribute("continuation")==null&&Val(Get(para,"outlineLvl"))=="0"&&name.Trim().Length>0&&
                    !p.Elements("run").Elements().Any(part=>part.Name=="image"||part.Name=="image-unavailable"||
                        part.Name=="t"&&changes.ContainsKey(part.Value))){
                    if(started||count>0){
                        if(afterTable)body.Append(@"\par ");
                        finish();
                    }
                    title=name.Trim();started=true;count=0;afterTable=false;
                    foreach(var mark in p.Elements("run").Elements("footnote")){writeMark(mark);relocatedNotes=true;}
                    return;
                }
                D namedStyle;paraRoles.Add(named.TryGetValue(Val(Get(para,"pStyle")),out namedStyle)?Model.S(namedStyle,"name"):"");
                bool ordinaryBreak=On(Get(para,"pageBreakBefore"))&&p.Attribute("continuation")==null;
                bool breakBefore=count>0&&(ordinaryBreak||p.Attribute("forced-page")!=null);
                if(count++>0&&!afterTable)body.Append(@"\par ");
                afterTable=false;
                body.Append(@"\pard");
                if(breakBefore)body.Append(@"\pagebb");
                string align=Val(Get(para,"jc"));body.Append(align=="center"?@"\qc":align=="right"?@"\qr":align=="both"?@"\qj":@"\ql");
                var ind=Get(para,"ind");var spacing=Get(para,"spacing");
                body.Append(@"\li").Append(Number(Val(ind,"left"),0)).Append(@"\ri").Append(Number(Val(ind,"right"),0))
                    .Append(@"\fi").Append(Number(Val(ind,"firstLine"),-Number(Val(ind,"hanging"),0)))
                    .Append(@"\sb").Append(Number(Val(spacing,"before"),0)).Append(@"\sa").Append(Number(Val(spacing,"after"),0));
                if(Val(spacing,"line")!=""){
                    int line=Number(Val(spacing,"line"),240);string rule=Val(spacing,"lineRule");
                    body.Append(@"\sl").Append(rule=="exact"?-Math.Max(0,line):line)
                        .Append(rule=="exact"||rule=="atLeast"?@"\slmult0":@"\slmult1");
                }
                body.Append(' ');
                writeRuns(p);
            };
            foreach(var block in mapped.Root.Elements().Where(item=>item.Name=="p"||item.Name=="table")){
                if(block.Name=="p"){
                    foreach(var paragraph in ExpandPageBreaks(block))writeParagraph(paragraph,true);
                    continue;
                }
                if(!ManuscriptTables.Supported(block)){
                    flattenedTables++;
                    foreach(var paragraph in block.Descendants("p").SelectMany(ExpandPageBreaks))writeParagraph(paragraph,false);
                    continue;
                }
                if(afterTable){body.Append(@"\par ");paraRoles.Add("");}
                else if(count>0)body.Append(@"\par ");
                else{body.Append(@"\pard\par ");paraRoles.Add("");}
                count++;
                foreach(var row in block.Elements("row")){
                    var cells=row.Elements("cell").ToArray();
                    var widths=ManuscriptTables.InputWidths(block,cells.Length,paper);
                    expectedRows.Add(cells.Length);paraRoles.Add("");
                    ManuscriptTables.RtfRow(body,widths,cell=>{
                        var paragraphs=cells[cell].Elements("p").ToArray();
                        for(int index=0;index<paragraphs.Length;index++){
                            if(index>0)body.Append(@"\par\pard\intbl ");
                            if(paragraphs[index].Descendants("page-break").Any())simplifiedTables=true;
                            if(index>0)paraRoles.Add("");
                            writeRuns(paragraphs[index]);
                        }
                    });
                    paraRoles.Add("");
                }
                body.Append(@"\pard ");
                afterTable=true;
            }
            if(afterTable)body.Append(@"\par ");
            if(started||count>0)finish();
            if(chapters.Count==0)throw new InvalidDataException(Locale.T("El archivo no contiene párrafos importables."));
            if(flattenedTables>0)losses.Add(flattenedTables+" tablas con estructura fuera de alcance conservadas como párrafos");
            if(doc.Descendants(W+"tblHeader").Any(On))losses.Add("encabezados repetidos conservados en la primera fila de la tabla");
            if(simplifiedTables)losses.Add("saltos de página internos de tablas convertidos a saltos de línea");
            if(chapters.Any(c=>Model.S(c,"nativeRtf").Contains(@"\trowd")))
                losses.Add("tablas con bordes, márgenes y altura adaptados al folio de WORL-D");
            if(relocatedNotes)losses.Add("notas de títulos trasladadas al comienzo del capítulo");
            if(missingNotes)losses.Add("referencias de nota sin definición accesible omitidas");
            if(unavailablePictures>0)losses.Add(unavailablePictures+" imágenes flotantes, externas o incompatibles señaladas en el texto");
            if(floatingPictures>0)losses.Add(floatingPictures+" imágenes flotantes visibles en línea al editar, con posición conservada para DOCX");
            if(simplifiedFloats>0)losses.Add(simplifiedFloats+" contornos de imagen ajustados al modo cuadrado");
            warnings=String.Join(", ",losses);
            return chapters;
        }
    }
}
internal partial class Studio{
    void ImportWord(){
        string file=ChoosePath(false,"Documento Word (*.docx)|*.docx","docx");if(file==null)return;
        string warning;List<D> incoming=WordImport.Read(file,out warning,book);
        string info="Se añadirán "+incoming.Count+" capítulos al proyecto. El archivo original se conserva.";
        if(warning!="")info+="\n\nLa importación simplifica u omite estos elementos: "+warning+".";
        if(MessageBox.Show(this,info,Locale.T("Importar DOCX"),MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
        Sync();
        var projected=new D(book);
        SeedStyles(projected);projected["paragraphStyles"]=new L(A(projected,"paragraphStyles"));
        var names=new Dictionary<string,string>();
        foreach(var def in Model.Rows(incoming[0],"importStyles")){
            string original=S(def,"name"),candidate=original;int suffix=1;
            while(true){var old=Styles(projected).FirstOrDefault(s=>S(s,"name")==candidate);
                if(old==null){var copy=new D(def);copy["name"]=candidate;A(projected,"paragraphStyles").Add(copy);break;}
                if(S(old,"font")==S(def,"font")&&S(old,"pt")==S(def,"pt"))break;
                candidate=original+" ("+(++suffix)+")";
            }
            names[original]=candidate;
        }
        foreach(var c in incoming){var roles=A(c,"roles");for(int k=0;k<roles.Count;k++){
            string label=Convert.ToString(roles[k]);if(names.ContainsKey(label))roles[k]=names[label];}c.Remove("importStyles");}
        var chapters=new L(A(book,"chapters"));chapters.AddRange(incoming.Cast<object>());projected["chapters"]=chapters;
        ProjectStorage.CheckSize(projected);
        book["paragraphStyles"]=projected["paragraphStyles"];book["chapters"]=chapters;
        SetChapter(incoming[0]);Switch("Manuscrito");Changed();
    }
}
}

namespace WorldDesktop {
internal partial class Studio{
    void RefreshManuscriptReplacement(HashSet<string> affected){
        if(chapter!=null&&affected.Contains(S(chapter,"id"))){
            int position=text.SelectionStart;
            LoadText();text.Select(Math.Min(position,text.TextLength),0);
        }
        Changed();RefreshView();
        if(view=="Manuscrito"&&chapter!=null){text.Focus();text.ScrollToCaret();desk.Schedule(false);}
    }

    void UndoManuscriptReplacement(){
        var saved=ManuscriptReplacement.Last(book);
        if(saved==null){MessageBox.Show(this,Locale.T("Todavía no hay cambios de composición o reemplazos para deshacer."),Locale.T("Manuscrito"));return;}
        var changes=Model.Rows(saved,"chapters").ToArray();
        int count=changes.Sum(row=>(int)row["matches"]);
        string question=S(saved,"operation")=="table"?"¿Deshacer el último cambio de tabla?":
            S(saved,"operation")=="image"?"¿Deshacer el último cambio de imagen?":
            S(saved,"operation")=="proposal"?"¿Recuperar el texto anterior y dejar pendiente la propuesta aceptada?":
            "¿Recuperar el contenido anterior a los "+count+" reemplazos de "+changes.Length+" capítulos?";
        if(MessageBox.Show(this,question,Locale.T("Deshacer cambio del manuscrito"),MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
        Sync();ManuscriptReplacement.Undo(book);RefreshManuscriptReplacement(new HashSet<string>(changes.Select(row=>S(row,"id")),StringComparer.Ordinal));
    }

    void InsertTable(){
        if(chapter==null)return;
        Switch("Manuscrito");
        using(var form=new Input(Locale.T("Insertar tabla"))){
            form.Add("Filas (1–200)","3");form.Add("Columnas (1–12)","3");
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            int rows,columns;
            if(!Int32.TryParse(form.Get("Filas (1–200)"),out rows)||rows<1||rows>200||
                !Int32.TryParse(form.Get("Columnas (1–12)"),out columns)||columns<1||columns>12)
                throw new InvalidDataException(Locale.T("Introduce de 1 a 200 filas y de 1 a 12 columnas."));
            CommitTable(text.SelectionStart,0,rows,columns);
        }
    }

    void DeleteTable(){
        if(chapter==null)return;
        Switch("Manuscrito");
        var rows=ManuscriptTables.Rows(text.Text);
        int cursor=text.SelectionStart;
        int first=rows.FindIndex(row=>cursor>=row.Start&&cursor<row.End);
        if(first<0){MessageBox.Show(this,Locale.T("Coloca el cursor dentro de la tabla."));return;}
        int last=first;
        while(first>0&&rows[first-1].End==rows[first].Start)first--;
        while(last+1<rows.Count&&rows[last].End==rows[last+1].Start)last++;
        if(MessageBox.Show(this,Locale.T("¿Eliminar esta tabla y su contenido?"),Locale.T("Eliminar tabla"),MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
        CommitTable(rows[first].Start,rows[last].End-rows[first].Start,0,0);
    }

    void CommitTable(int start,int length,int rows,int columns){
        Sync();
        int caret=ManuscriptReplacement.ApplyTable(book,chapter,start,length,rows,columns);
        RefreshManuscriptReplacement(new HashSet<string>(new[]{S(chapter,"id")},StringComparer.Ordinal));
        text.Select(Math.Min(caret,text.TextLength),0);text.Focus();text.ScrollToCaret();desk.Schedule(true);
    }

    void InsertImage(){
        if(chapter==null)return;
        Switch("Manuscrito");
        string path=ChoosePath(false,"Imágenes PNG, JPEG y BMP (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp","png");
        if(path==null)return;
        using(var image=File.OpenRead(path)){
            if(image.Length>ManuscriptImage.MaxBytes)throw new InvalidDataException(Locale.T("La imagen supera el límite de 16 MiB."));
            PlaceImage(ManuscriptImage.FromRaster(image),text.SelectionStart+text.SelectionLength,0);
        }
    }
    void ResizeImage(){
        if(chapter==null)return;
        Switch("Manuscrito");
        int position=text.SelectionStart;
        var positions=ImagePositions.Read(text);
        if(!positions.Contains(position)&&text.SelectionLength==0&&positions.Contains(position-1))position--;
        if(text.SelectionLength>1||!positions.Contains(position)){
            MessageBox.Show(this,Locale.T("Selecciona una imagen o deja el cursor junto a ella."));return;
        }
        PlaceImage(ImagePositions.At(text,position),position,1);
    }
    void SetImageFloating(){
        if(chapter==null)return;
        Switch("Manuscrito");
        int position=text.SelectionStart;
        var pictures=ImagePositions.Read(text);
        if(text.SelectionLength==0&&!pictures.Contains(position)&&pictures.Contains(position-1))position--;
        if(text.SelectionLength>1||!pictures.Contains(position)){
            MessageBox.Show(this,Locale.T("Selecciona una imagen o deja el cursor junto a ella."));return;
        }
        string content=ImagePositions.Text(text);
        var located=WordFloating.Positions(chapter,text,content,pictures);
        D previous;located.TryGetValue(position,out previous);
        const string mode="Disposición en Word",horizontal="Desplazamiento horizontal (cm)",vertical="Desplazamiento vertical (cm)";
        string[] labels={"En línea","Cuadrado","Arriba y abajo","Detrás del texto","Delante del texto"};
        string wrap=S(previous,"wrap");
        int current=previous==null?0:wrap=="wrapTopAndBottom"?2:wrap=="wrapNone"?(S(previous,"behind")=="1"||S(previous,"behind")=="true"?3:4):1;
        using(var form=new Input(Locale.T("Posición de la imagen"))){
            form.Options(mode,labels,labels[current]);
            int x,y;Int32.TryParse(S(previous,"x"),out x);Int32.TryParse(S(previous,"y"),out y);
            form.Add(horizontal,(x/360000m).ToString("0.##",CultureInfo.CurrentCulture));
            form.Add(vertical,(y/360000m).ToString("0.##",CultureInfo.CurrentCulture));
            form.AddInfo(Locale.T("Vista de edición"),Locale.T("La imagen se edita en línea. El ajuste y los desplazamientos se aplican al exportar DOCX."));
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            int selected=Array.IndexOf(labels,form.Get(mode));decimal dx,dy;
            if(selected<0||!Model.TryFieldNumber(form.Get(horizontal),out dx)||!Model.TryFieldNumber(form.Get(vertical),out dy)||
                Math.Abs(dx)>30m||Math.Abs(dy)>30m)throw new InvalidDataException(Locale.T("Introduce desplazamientos de −30 a 30 cm."));
            var layouts=chapter.ContainsKey(WordFloating.Key)?new L(A(chapter,WordFloating.Key)):new L();
            if(previous!=null)layouts.Remove(previous);
            if(selected>0){
                var layout=Model.Obj("id",Model.Id(),"wrap",selected==1?"wrapSquare":selected==2?"wrapTopAndBottom":"wrapNone",
                    "behind",selected==3?"1":"0","hfrom","column","vfrom","paragraph",
                    "x",Math.Round(dx*360000m).ToString(CultureInfo.InvariantCulture),"y",Math.Round(dy*360000m).ToString(CultureInfo.InvariantCulture));
                WordFloating.SetAnchor(layout,ImagePositions.At(text,position),content,position);layouts.Add(layout);
            }
            if(layouts.Count==0)chapter.Remove(WordFloating.Key);else chapter[WordFloating.Key]=layouts;
            Changed();text.Focus();
        }
    }
    void PlaceImage(ManuscriptImage image,int position,int length){
        var page=new BookPage(book);
        string initial=(Math.Min(image.WidthTwips,BookPage.Twips(page.ContentWidth))*2.54/1440).ToString("0.##",CultureInfo.CurrentCulture);
        string size=Input.Ask(this,length==0?"Insertar imagen":"Ajustar imagen",Locale.T("Ancho en centímetros"),initial);
        if(size==null)return;
        decimal width;
        if(!Model.TryFieldNumber(size,out width)||width<0.1m||width>30m)throw new InvalidDataException(Locale.T("Introduce un ancho de 0,1 a 30 cm."));
        var fitting=image.Fit(page,(int)Math.Round(width*1440m/2.54m));
        Sync();ManuscriptReplacement.ApplyImage(book,chapter,position,length,fitting);
        RefreshManuscriptReplacement(new HashSet<string>(new[]{S(chapter,"id")},StringComparer.Ordinal));
        text.Select(position,1);text.Focus();text.ScrollToCaret();desk.Schedule(false);
    }

    void ReviewManuscriptReplacement(bool all,string initial){
        if(book==null)return;
        Sync();
        var available=Model.Rows(book,"chapters").ToArray();
        if(available.Length==0){MessageBox.Show(this,Locale.T("Añade un capítulo para buscar en el manuscrito."));return;}
        using(var form=WorkspaceDialog(Locale.T("Revisar reemplazos del manuscrito")))
        using(var grid=ResultGrid()){
            var search=AtlasUi.TextField(initial,false);
            var replace=AtlasUi.TextField("",false);
            var scope=AtlasUi.Choice(new[]{"Toda la novela","Capítulo actual"},all||chapter==null?"Toda la novela":"Capítulo actual");
            var matchCase=new CheckBox{Text=Locale.T("Distinguir mayúsculas"),AutoSize=true,Margin=new Padding(8,8,4,0)};
            var wholeWord=new CheckBox{Text=Locale.T("Solo palabras completas"),AutoSize=true,Margin=new Padding(8,8,4,0)};
            var count=new Label{Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(6,5,6,9),UseMnemonic=false};
            var options=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(5,2,5,4)};
            var fields=new TableLayoutPanel{ColumnCount=2,RowCount=2,Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(6)};
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            fields.Controls.Add(new Label{Text=Locale.T("Buscar en el manuscrito"),AutoSize=true},0,0);
            fields.Controls.Add(new Label{Text=Locale.T("Reemplazar por"),AutoSize=true},1,0);
            search.AccessibleName=Locale.T("Buscar en el manuscrito");replace.AccessibleName=Locale.T("Reemplazar por");
            search.Margin=replace.Margin=new Padding(0,4,8,3);
            fields.Controls.Add(new FieldFrame(search),0,1);fields.Controls.Add(new FieldFrame(replace),1,1);
            scope.AccessibleName=Locale.T("Alcance del reemplazo");scope.Dock=DockStyle.None;scope.Width=178;
            options.Controls.Add(scope);options.Controls.Add(matchCase);options.Controls.Add(wholeWord);

            var hits=new List<ManuscriptReplacement.Hit>();
            bool[] include=new bool[0];
            string replacement="";
            int marked=0;
            HashSet<string> affected=null;
            grid.ReadOnly=false;grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None;
            grid.Columns.Add(new DataGridViewCheckBoxColumn{HeaderText=Locale.T("Aplicar"),Width=66,SortMode=DataGridViewColumnSortMode.NotSortable});
            foreach(var column in new[]{new {Title="Capítulo",Weight=170f},new {Title="Antes",Weight=335f},new {Title="Después",Weight=335f}})
                grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=column.Title,ReadOnly=true,
                    SortMode=DataGridViewColumnSortMode.NotSortable,MinimumWidth=110,FillWeight=column.Weight,AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill});
            grid.VirtualMode=true;
            grid.CellValueNeeded+=(s,e)=>{
                if(e.RowIndex<0||e.RowIndex>=hits.Count)return;
                var hit=hits[e.RowIndex];
                switch(e.ColumnIndex){
                    case 0:e.Value=include[e.RowIndex];break;
                    case 1:e.Value=Model.Name(hit.Chapter)+" · "+Model.S(hit.Chapter,"act");break;
                    case 2:e.Value=hit.Preview(hit.Source.Substring(hit.Start,hit.Length));break;
                    case 3:e.Value=hit.Preview(replacement);break;
                }
            };
            EnableTableValuePreview(form,grid,2,3);
            var apply=Surface.Button("Aplicar selección",()=>{
                grid.EndEdit();
                if(marked==0)return;
                try{
                    form.UseWaitCursor=true;
                    var selected=hits.Where((hit,index)=>include[index]).ToArray();
                    ManuscriptReplacement.Apply(book,selected,replacement);
                    affected=new HashSet<string>(selected.Select(hit=>S(hit.Chapter,"id")),StringComparer.Ordinal);
                    form.DialogResult=DialogResult.OK;
                }catch(InvalidDataException error){MessageBox.Show(form,error.Message,Locale.T("Reemplazar"),MessageBoxButtons.OK,MessageBoxIcon.Warning);}
                catch(ArgumentException error){MessageBox.Show(form,error.Message,Locale.T("Reemplazar"),MessageBoxButtons.OK,MessageBoxIcon.Warning);}
                finally{form.UseWaitCursor=false;}
            },true);
            var cancel=ActionButton("Cerrar",()=>form.DialogResult=DialogResult.Cancel);
            Action update=()=>{
                apply.Enabled=marked>0;
                count.Text=hits.Count==0?"":Locale.F("{0} de {1} coincidencias marcadas.{2}", marked, hits.Count, (ManuscriptReplacement.Last(book)!=null?" Al aplicar se actualizará el último reemplazo recuperable.":""));
            };
            grid.CellValuePushed+=(s,e)=>{
                if(e.ColumnIndex!=0||e.RowIndex<0||e.RowIndex>=include.Length)return;
                bool selected=Object.Equals(e.Value,true);
                if(include[e.RowIndex]!=selected){include[e.RowIndex]=selected;marked+=selected?1:-1;update();}
            };
            grid.CurrentCellDirtyStateChanged+=(s,e)=>{
                if(grid.IsCurrentCellDirty&&grid.CurrentCell is DataGridViewCheckBoxCell)
                    grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            Action reset=()=>{
                grid.RowCount=0;hits.Clear();include=new bool[0];marked=0;update();
                count.Text=Locale.T("Genera la vista previa para marcar los cambios que quieras aplicar.");
            };
            Action preview=()=>{
                reset();
                string term=ManuscriptReplacement.Normalize(search.Text);
                if(term==""){count.Text=Locale.T("Escribe el texto que quieres buscar.");return;}
                replacement=ManuscriptReplacement.Normalize(replace.Text);
                try{
                    form.UseWaitCursor=true;
                    var chapters=scope.SelectedIndex==1&&chapter!=null?new[]{chapter}:available;
                    hits=ManuscriptReplacement.Preview(chapters,term,replacement,matchCase.Checked,wholeWord.Checked);
                    include=Enumerable.Repeat(true,hits.Count).ToArray();marked=hits.Count;grid.RowCount=hits.Count;
                    update();
                    if(marked==0)count.Text=Locale.T("No hay coincidencias que cambien con este reemplazo.");
                }catch(ArgumentException error){count.Text=error.Message;}
                finally{form.UseWaitCursor=false;}
            };
            var previewButton=ActionButton("Vista previa",preview);options.Controls.Add(previewButton);
            Action<bool> markAll=selected=>{
                grid.EndEdit();
                for(int i=0;i<include.Length;i++)include[i]=selected;
                marked=selected?include.Length:0;grid.InvalidateColumn(0);update();
            };
            var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(4,8,4,0),
                FlowDirection=FlowDirection.RightToLeft};
            footer.Controls.Add(apply);footer.Controls.Add(cancel);
            footer.Controls.Add(ActionButton("Desmarcar todo",()=>markAll(false)));
            footer.Controls.Add(ActionButton("Marcar todo",()=>markAll(true)));
            form.Controls.Add(grid);form.Controls.Add(count);form.Controls.Add(footer);form.Controls.Add(options);form.Controls.Add(fields);
            form.CancelButton=cancel;form.AcceptButton=previewButton;
            search.TextChanged+=(s,e)=>reset();replace.TextChanged+=(s,e)=>reset();
            scope.SelectedIndexChanged+=(s,e)=>reset();matchCase.CheckedChanged+=(s,e)=>reset();wholeWord.CheckedChanged+=(s,e)=>reset();
            reset();form.ActiveControl=search;
            form.ShowDialog(this);
            if(affected!=null)RefreshManuscriptReplacement(affected);
        }
    }

    void SuggestEdit(){
        if(chapter==null)return;Switch("Manuscrito");string selected=text.SelectedText;
        if(selected.Length==0){MessageBox.Show(this,Locale.T("Selecciona el pasaje que quieres revisar."));return;}
        using(var f=new Input(Locale.T("Proponer una revisión"))){
            f.AddInfo(Locale.T("Texto seleccionado"),selected);f.Add("Propuesta",selected,true);
            if(f.ShowDialog(this)!=DialogResult.OK)return;
            string after=ManuscriptReplacement.Normalize(f.Raw("Propuesta"));
            if(selected==after)return;
            string content=ImagePositions.Text(text);
            int start=text.SelectionStart;
            var proposal=Model.Obj("id",Model.Id(),"author",Environment.UserName,"createdUtc",DateTime.UtcNow.ToString("o"),
                "before",selected,"after",after,"state","Pendiente");
            Footnotes.Anchor(proposal,content,start,selected.Length);
            A(chapter,"proposals").Add(proposal);Changed();
        }
    }
    internal static int LocateProposal(string body,D change){
        string q=Model.S(change,"before"),left=Model.S(change,"left"),right=Model.S(change,"right");
        if(!change.ContainsKey("left")||!change.ContainsKey("right"))return -1;
        var anchor=Model.Obj("quote",q,"left",left,"right",right);
        return Footnotes.Locate(body,anchor);
    }
    void ReviewEdits(){
        if(chapter==null)return;Switch("Manuscrito");
        var changes=Model.Rows(chapter,"proposals").Where(c=>S(c,"state")=="Pendiente").ToList();
        if(changes.Count==0){MessageBox.Show(this,Locale.T("No hay propuestas pendientes en este capítulo."));return;}
        var picked=Input.Pick(this,"Revisar propuestas",changes.Select(c=>new Item(c,S(c,"before")+" → "+S(c,"after")+
            (S(c,"author")==""?"":" · "+S(c,"author")))));
        if(picked==null)return;var change=picked.Data;int i=LocateProposal(ImagePositions.Text(text),change);
        if(i>=0){text.Select(i,S(change,"before").Length);text.ScrollToCaret();}
        var answer=MessageBox.Show(this,Locale.F("{0}\n\n→ {1}\n\nSí: aceptar. No: descartar. Cancelar: mantener pendiente.", S(change,"before"), S(change,"after")),Locale.T("Propuesta de revisión"),MessageBoxButtons.YesNoCancel);
        if(answer==DialogResult.Cancel)return;
        if(answer==DialogResult.Yes){
            if(i<0){MessageBox.Show(this,Locale.T("El pasaje o su contexto han cambiado. Revisa manualmente esta propuesta."));return;}
            Sync();string before=ImagePositions.Text(text);
            ManuscriptReplacement.Apply(book,new[]{new ManuscriptReplacement.Hit(chapter,before,i,S(change,"before").Length)},
                ManuscriptReplacement.Normalize(S(change,"after")),change);
            RefreshManuscriptReplacement(new HashSet<string>{S(chapter,"id")});
            return;
        }
        change["state"]="Descartada";
        change["changedUtc"]=DateTime.UtcNow.ToString("o");Changed();
    }
}
}

namespace WorldDesktop {
internal partial class Studio{
    ToolStripComboBox styleChoice;
    string roleText="";
    static IEnumerable<D> Styles(D book){return Model.Rows(book,"paragraphStyles");}
    static void SeedStyles(D book){
        if(book.ContainsKey("paragraphStyles"))return;
        book["paragraphStyles"]=new L{
            Model.Obj("name","Cuerpo","font","Georgia","pt",13),
            Model.Obj("name","Epígrafe","font","Georgia","pt",16),
            Model.Obj("name","Carta","font","Cambria","pt",12)};
    }
    static int LinesBefore(string s,int end){int n=0;for(int i=0;i<end;i++)if(s[i]=='\n')n++;return n;}
    static L Roles(D c,string value){
        var roles=A(c,"roles");int n=LinesBefore(value,value.Length)+1;
        if(roles.Count>n)roles.RemoveRange(n,roles.Count-n);while(roles.Count<n)roles.Add("");return roles;
    }
    void FollowRoles(){
        if(chapter==null||!chapter.ContainsKey("roles"))return;
        string now=text.Text;
        AlignRoles(chapter,roleText,now);roleText=now;
    }
    static void AlignRoles(D chapter,string roleText,string now){
        if(chapter!=null&&chapter.ContainsKey("roles")&&roleText!=now){
            var roles=A(chapter,"roles");int first=0,oldEnd=roleText.Length,newEnd=now.Length;
            while(first<oldEnd&&first<newEnd&&roleText[first]==now[first])first++;
            while(oldEnd>first&&newEnd>first&&roleText[oldEnd-1]==now[newEnd-1]){oldEnd--;newEnd--;}
            int line=LinesBefore(roleText,first),removed=0,added=0;
            for(int i=first;i<oldEnd;i++)if(roleText[i]=='\n')removed++;
            for(int i=first;i<newEnd;i++)if(now[i]=='\n')added++;
            if(line<roles.Count){
                object inherited=roles[line];int delta=added-removed;
                if(delta<0)roles.RemoveRange(line+1,Math.Min(-delta,roles.Count-line-1));
                else if(delta>0)roles.InsertRange(line+1,Enumerable.Repeat(inherited,delta));
            }
            if(removed!=added)Roles(chapter,now);
        }
    }
    static void ApplyType(RichTextBox box,D style){
        float pt;float.TryParse(S(style,"pt"),NumberStyles.Float,CultureInfo.InvariantCulture,out pt);
        NativeType.Face(box,S(style,"font"));NativeType.Size(box,pt>0?pt:13);
    }
    void StyleBar(){
        SeedStyles(book);styleChoice=new ToolStripComboBox{Width=95,AutoSize=false,FlatStyle=FlatStyle.Flat,DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName=Locale.T("Estilo de párrafo")};
        styleChoice.Items.Add("Directo");foreach(var s in Styles(book))styleChoice.Items.Add(S(s,"name"));
        StudioCombo.Style(styleChoice.ComboBox);tools.Items.Add(styleChoice);styleChoice.ComboBox.SelectionChangeCommitted+=(o,e)=>Safe(AssignStyle);
    }
    void AssignStyle(){
        if(bindingDesk||chapter==null)return;string name=Convert.ToString(styleChoice.SelectedItem);
        var style=Styles(book).FirstOrDefault(s=>S(s,"name")==name);
        int start=text.SelectionStart,length=text.SelectionLength;string value=text.Text;
        roleText=value;var roles=Roles(chapter,value);int first=LinesBefore(value,start),last=LinesBefore(value,Math.Max(start,start+length-1));
        string[] lines=value.Split('\n');int offset=0;
        for(int i=0;i<=last;i++){
            if(i>=first){roles[i]=style==null?"":name;if(style!=null){text.Select(offset,lines[i].Length);ApplyType(text,style);}}
            offset+=lines[i].Length+1;
        }
        text.Select(start,length);bodyDirty=true;Changed();desk.InvalidateBreaks();FormatState();text.Focus();
    }
    void CaptureParagraphStyle(){
        var font=text.SelectionFont;if(font==null)throw new InvalidDataException(Locale.T("Coloca el cursor en el texto cuyo tipo y tamaño quieres conservar."));
        string family=font.Name;int points=(int)Math.Round(font.SizeInPoints);
        if(points<4||points>250)throw new InvalidDataException(Locale.T("Elige un tamaño entre 4 y 250 puntos."));
        string name=Input.Ask(this,"Crear estilo de párrafo",Locale.F("Nombre del estilo ({0}, {1} pt)", family, points),"");
        if(name==null)return;
        if(name==""||String.Equals(name,"Directo",StringComparison.CurrentCultureIgnoreCase)||Styles(book).Any(entry=>String.Equals(S(entry,"name"),name,StringComparison.CurrentCultureIgnoreCase)))
            throw new InvalidDataException(Locale.T("Introduce un nombre de estilo único."));
        A(book,"paragraphStyles").Add(Model.Obj("name",name,"font",family,"pt",points));
        styleChoice.Items.Add(name);styleChoice.SelectedItem=name;AssignStyle();
    }
    void EditBookStyle(){
        SeedStyles(book);
        var items=new List<Item>{new Item(null,Locale.T("+ Crear estilo"))};items.AddRange(Styles(book).Select(s=>new Item(s,S(s,"name"))));
        var it=Input.Pick(this,"Estilos de la novela",items);if(it==null)return;var prev=it.Data;
        using(var f=new Input(Locale.T("Definir estilo de párrafo"))){
            if(prev==null)f.Add("Nombre","");else f.AddInfo(Locale.T("Estilo"),S(prev,"name"));
            f.Add("Fuente",prev==null?"Georgia":S(prev,"font"));f.Add("Puntos",prev==null?"13":S(prev,"pt"));
            if(f.ShowDialog(this)!=DialogResult.OK)return;
            string name=prev==null?f.Get("Nombre"):S(prev,"name"),font=f.Get("Fuente");int pt;
            if(name==""||font==""||font.Length>31||!Int32.TryParse(f.Get("Puntos"),out pt)||pt<4||pt>250)
                throw new InvalidDataException(Locale.T("Comprueba el nombre, la fuente (máximo 31 caracteres) y los puntos (4–250)."));
            if(prev==null&&(name=="Directo"||Styles(book).Any(s=>String.Equals(S(s,"name"),name,StringComparison.CurrentCultureIgnoreCase))))
                throw new InvalidDataException(Locale.T("Elige otro nombre de estilo."));
            Sync();var next=Model.Obj("name",name,"font",font,"pt",pt);
            var revised=new Dictionary<D,string>();
            foreach(var c in Model.Rows(book,"chapters").Where(c=>c.ContainsKey("roles")&&A(c,"roles").Contains(name))){
                using(var temp=new RichTextBox{MaxLength=Int32.MaxValue,DetectUrls=false}){
                    RichDocument.LoadChapter(temp,c);var lines=temp.Text.Split('\n');int offset=0;var roles=A(c,"roles");
                    for(int i=0;i<lines.Length;i++){
                        if(i<roles.Count&&Convert.ToString(roles[i])==name){temp.Select(offset,lines[i].Length);ApplyType(temp,next);}
                        offset+=lines[i].Length+1;
                    }
                    revised.Add(c,temp.Rtf);
                }
            }
            if(prev==null)A(book,"paragraphStyles").Add(next);else{prev["font"]=font;prev["pt"]=pt;}
            foreach(var row in revised)row.Key["nativeRtf"]=row.Value;
            int caret=text.SelectionStart;LoadText();text.Select(Math.Min(caret,text.TextLength),0);Changed();RefreshView();
        }
    }
}
}

namespace WorldDesktop {
internal static class WordStyles {
    static readonly XNamespace W="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    internal static XElement Build(D book){
        var root=new XElement(W+"styles",new XAttribute(XNamespace.Xmlns+"w",W.NamespaceName));
        root.Add(new XElement(W+"style",new XAttribute(W+"type","paragraph"),new XAttribute(W+"default","1"),
            new XAttribute(W+"styleId","Normal"),new XElement(W+"name",new XAttribute(W+"val","Normal"))));
        if(!book.ContainsKey("paragraphStyles"))return root;int n=0;
        foreach(var style in Model.Rows(book,"paragraphStyles")){
            double points;if(!Double.TryParse(Model.S(style,"pt"),NumberStyles.Float,CultureInfo.InvariantCulture,out points))points=13;
            string font=Model.S(style,"font");
            root.Add(new XElement(W+"style",new XAttribute(W+"type","paragraph"),new XAttribute(W+"styleId","WD"+n++),
                new XElement(W+"name",new XAttribute(W+"val",Model.S(style,"name"))),new XElement(W+"basedOn",new XAttribute(W+"val","Normal")),
                new XElement(W+"rPr",new XElement(W+"rFonts",new XAttribute(W+"ascii",font),new XAttribute(W+"hAnsi",font)),new XElement(W+"sz",new XAttribute(W+"val",(int)Math.Round(points*2))))));
        }
        return root;
    }
}
}

namespace WorldDesktop {
internal sealed class ReviewSpan {
    internal int A,B,Left,Right;
    internal string Label;
    internal ReviewSpan(int a,int b,int left,int right,string label){
        A=a;B=b;Left=left;Right=right;Label=label;
    }
    internal void Select(RichTextBox oldBox,RichTextBox now){
        oldBox.Select(A,Left);oldBox.ScrollToCaret();
        now.Select(B,Right);now.ScrollToCaret();
    }
    // Preserve every separator and keep combining marks, flags and joined emoji together.
    static readonly Regex tokens=new Regex(@"(?:[\u3400-\u9fff\u3040-\u30ff]\p{M}*|(?:(?![\u3400-\u9fff\u3040-\u30ff])[\p{L}\p{M}\p{N}])+|[ \t]+|\r\n|(?:\uD83C[\uDDE6-\uDDFF]){2}|(?:[\uD800-\uDBFF][\uDC00-\uDFFF]|[\s\S])\p{M}*(?:\uD83C[\uDFFB-\uDFFF])?(?:\u200D(?:[\uD800-\uDBFF][\uDC00-\uDFFF]|[\s\S])\p{M}*(?:\uD83C[\uDFFB-\uDFFF])?)*)");
    static string[] Parts(string s,bool block){
        return (block?Regex.Matches(s,@"[^\n]*\n|[^\n]+$"):tokens.Matches(s)).Cast<Match>().Select(m=>m.Value).ToArray();
    }
    static int[] OffsetsOf(string[] parts){
        int[] offsets=new int[parts.Length+1];
        for(int i=0;i<parts.Length;i++)offsets[i+1]=offsets[i]+parts[i].Length;
        return offsets;
    }
    static string Sample(string s,int at,int len){
        int take=Math.Min(45,len);
        if(take<len&&Char.IsHighSurrogate(s[at+take-1]))take--;
        string sample=s.Substring(at,take).Replace("\n","↵").Replace("\t","⇥");
        return (sample.Trim()==""?sample.Replace(" ","·"):sample)+(take<len?"…":"");
    }
    internal static List<ReviewSpan> TextChanges(string a,string b,bool block){
        var result=new List<ReviewSpan>();
        if(a==b)return result;
        var x=Parts(a,block);var y=Parts(b,block);
        var l=OffsetsOf(x);var r=OffsetsOf(y);
        foreach(var d in new ChapterComparison(x,y).Differences){
            int i=l[d.OldLine],j=r[d.NewLine],u=l[d.OldLine+d.OldCount]-i,v=r[d.NewLine+d.NewCount]-j;
            string label=(u==0?"+ ":(v==0?"− ":"")+Sample(a,i,u))+(v==0?"":(u==0?"":" → ")+Sample(b,j,v));
            result.Add(new ReviewSpan(i,j,u,v,label));
        }
        return result;
    }
    static string StyleOf(RichTextBox box,int start,int length){
        box.Select(start,length);
        var font=box.SelectionFont;
        var ink=box.SelectionColor;var paper=box.SelectionBackColor;
        if(length>1&&(font==null||ink.IsEmpty||paper.IsEmpty||
            !NativeType.UniformFont(box)))return null;
        font=font??box.Font;
        var p=NativeType.ReadParagraph(box);
        return String.Join("\t",new[]{
            font.Name,font.SizeInPoints.ToString("0.##")+" pt",font.Bold?"✓":"–",font.Italic?"✓":"–",
            font.Underline?"✓":"–",font.Strikeout?"✓":"–","#"+(ink.ToArgb()&0xffffff).ToString("X6"),
            "#"+(paper.ToArgb()&0xffffff).ToString("X6"),
            p.Align==4?Locale.T("Justificar"):box.SelectionAlignment.ToString(),
            (p.Start/20.0)+" pt",(p.Offset/20.0)+" pt",(p.Right/20.0)+" pt",
            p.Rule==0?"1":p.Rule==1?"1.5":p.Rule==2?"2":p.Rule==5?(p.Line/20.0)+"×":(p.Line/20.0)+" pt",
            (p.Before/20.0)+" pt",(p.After/20.0)+" pt",p.Number.ToString(),NativeType.HasPageBreak(p)?"✓":"–"});
    }
    static string Describe(string old,string current){
        var from=old.Split('\t');var to=current.Split('\t');
        string[] labels={"Fuente","Tamaño","Negrita","Cursiva","Subrayado","Tachado","Color","Fondo","Alineación",
            "Sangría izquierda","Primera línea","Sangría derecha","Interlineado","Antes","Después","Numeración","Salto de página"};
        return String.Join("   ·   ",Enumerable.Range(0,from.Length).Where(i=>from[i]!=to[i])
            .Select(i=>Locale.T(labels[i])+"  "+from[i]+" → "+to[i]));
    }
    static void FindStyles(List<ReviewSpan> spans,RichTextBox x,RichTextBox y,string text,int a,int b,int length){
        string old=StyleOf(x,a,length),current=StyleOf(y,b,length);
        if(old!=null&&current!=null){
            if(old==current)return;
            string label=Describe(old,current);
            var prior=spans.LastOrDefault();
            if(prior!=null&&prior.A+prior.Left==a&&prior.B+prior.Right==b&&prior.Label==label){
                prior.Left+=length;prior.Right+=length;
            }else spans.Add(new ReviewSpan(a,b,length,length,label));
            return;
        }
        int cut=length/2;
        if(char.IsLowSurrogate(text[a+cut])&&char.IsHighSurrogate(text[a+cut-1]))cut++;
        if(cut==length)return;
        FindStyles(spans,x,y,text,a,b,cut);
        FindStyles(spans,x,y,text,a+cut,b+cut,length-cut);
    }
    internal static List<ReviewSpan> Formats(RichTextBox x,RichTextBox y,List<ReviewSpan> edits){
        x.CreateControl();y.CreateControl();
        string text=x.Text;var spans=new List<ReviewSpan>();int a=0,b=0;
        foreach(var e in edits.Concat(new[]{new ReviewSpan(text.Length,y.TextLength,0,0,"")})){
            while(a<e.A){
                int end=text.IndexOf('\n',a,e.A-a);if(end<0)end=e.A;
                if(end>a)FindStyles(spans,x,y,text,a,b,end-a);
                if(end<e.A)end++;b+=end-a;a=end;
            }
            a=e.A+e.Left;b=e.B+e.Right;
        }
        x.Select(0,0);y.Select(0,0);return spans;
    }
}

internal sealed class ReviewStrip : FlowLayoutPanel {
    readonly RichTextBox left,right;
    readonly StudioCombo mode=new StudioCombo{Width=175,DropDownStyle=ComboBoxStyle.DropDownList};
    readonly StudioCombo list=new StudioCombo{Width=330,DropDownStyle=ComboBoxStyle.DropDownList};
    readonly List<ReviewSpan>[] cache=new List<ReviewSpan>[3];
    readonly Button back,next,restore;
    internal ReviewSpan Current{get{return list.SelectedIndex<0||list.SelectedIndex>=cache[mode.SelectedIndex].Count?null:cache[mode.SelectedIndex][list.SelectedIndex];}}
    internal ReviewStrip(RichTextBox a,RichTextBox b,Button recover){
        left=a;right=b;restore=recover;
        Dock=DockStyle.Top;AutoSize=true;Padding=new Padding(6);BackColor=Surface.Canvas;
        mode.AccessibleName=Locale.T("Comparar");list.AccessibleName=Locale.T("Cambios");
        mode.Items.AddRange(new object[]{Locale.T("Palabras"),Locale.T("Bloques"),Locale.T("Formato")});
        back=Surface.Button("Cambio anterior",()=>{if(list.SelectedIndex>0)list.SelectedIndex--;});
        next=Surface.Button("Cambio siguiente",()=>{if(list.SelectedIndex+1<list.Items.Count)list.SelectedIndex++;});
        Controls.AddRange(new Control[]{mode,list,back,next});
        list.SelectedIndexChanged+=(s,e)=>Navigate();
        mode.SelectedIndexChanged+=(s,e)=>RefreshItems();
        mode.SelectedIndex=0;
    }
    void RefreshItems(){
        int k=mode.SelectedIndex;
        if(cache[k]==null){
            UseWaitCursor=true;
            try{cache[k]=k==2?ReviewSpan.Formats(left,right,cache[0]):ReviewSpan.TextChanges(left.Text,right.Text,k==1);}
            finally{UseWaitCursor=false;}
        }
        list.BeginUpdate();
        try{
            list.Items.Clear();int count=cache[k].Count;
            for(int i=0;i<count;i++)list.Items.Add((i+1)+" / "+count+"   "+cache[k][i].Label);
            if(count==0){list.Items.Add(Locale.T("Sin diferencias"));left.Select(0,0);right.Select(0,0);}
            list.Enabled=count>0;
            list.DropDownWidth=Math.Min(800,Screen.FromControl(this).WorkingArea.Width-40);
            list.SelectedIndex=0;
        }finally{list.EndUpdate();}
        Navigate();
    }
    void Navigate(){
        int i=list.SelectedIndex,count=cache[mode.SelectedIndex].Count;
        back.Enabled=i>0;next.Enabled=i>=0&&i+1<count;
        if(restore!=null)restore.Enabled=i>=0&&i<count&&mode.SelectedIndex!=2;
        if(i>=0&&i<count)Current.Select(left,right);
    }
}
}
