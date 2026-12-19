using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using System.Xml.Linq;
using D = System.Collections.Generic.Dictionary<string,object>;

namespace WorldDesktop {
internal static class ManuscriptTables {
    const char RowStart='\uFFF9',RowEnd='\uFFFB',CellEnd='\u0007';
    internal const int MaxColumns=32,MaxRows=1000,MaxCells=16000;
    internal const int Pad=90;

    internal sealed class Row {
        internal readonly int Start,End;
        internal readonly int[] Stops;
        internal Row(int start,int end,int[] stops){Start=start;End=end;Stops=stops;}
        internal int CellStart(int index){return index==0?Start+2:Stops[index-1]+1;}
    }

    [StructLayout(LayoutKind.Sequential)]
    struct GetText {
        public int Bytes,Flags,CodePage;
        public IntPtr DefaultChar,UsedDefaultChar;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RowParameters {
        public byte Size,CellSize,Count,Rows;
        public int Margin,Indent,Height,Flags,Start;
        public byte Level,Index;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CellParameters {
        public int Width;
        public ushort Flags,Shading;
        public short Left,Top,Right,Bottom;
        public uint BorderLeft,BorderTop,BorderRight,BorderBottom,Background,Foreground;
    }

    [DllImport("user32.dll",EntryPoint="SendMessageW")]
    static extern IntPtr GetTextMessage(IntPtr handle,int message,ref GetText parameters,IntPtr buffer);
    [DllImport("user32.dll",EntryPoint="SendMessageW")]
    static extern IntPtr GetRowMessage(IntPtr handle,int message,ref RowParameters parameters,IntPtr cells);

    // Keep storage and caret offsets in the same UTF-16 coordinate space.
    internal static string Text(RichTextBox box){
        int length=box.TextLength;
        if(length==0)return "";
        int bytes=checked((length+1)*2);
        var parameters=new GetText{Bytes=bytes,Flags=4,CodePage=1200}; // GT_RAWTEXT
        IntPtr buffer=Marshal.AllocHGlobal(bytes);
        try{
            int count=GetTextMessage(box.Handle,0x45e,ref parameters,buffer).ToInt32(); // EM_GETTEXTEX
            if(count!=length)throw new InvalidDataException(Locale.T("El texto del editor no coincide con sus posiciones."));
            return Marshal.PtrToStringUni(buffer,count).Replace('\r','\n');
        }finally{Marshal.FreeHGlobal(buffer);}
    }

    internal static string Plain(string text){
        return text.Replace("\uFFF9\n","").Replace("\uFFFB\n","\n").Replace("\uFFFB","\n").Replace(CellEnd,'\t');
    }

    internal static List<Row> Rows(string text){
        var rows=new List<Row>();
        for(int start=text.IndexOf(RowStart);start>=0;){
            if(start+1>=text.Length||text[start+1]!='\n')throw BadStructure();
            int end=text.IndexOf(RowEnd,start+2);
            if(end<0||text.IndexOf(RowStart,start+1,end-start-1)>=0)throw BadStructure();
            var cells=new List<int>();
            for(int i=start+2;i<end;i++)if(text[i]==CellEnd)cells.Add(i);
            if(cells.Count==0||cells[cells.Count-1]!=end-1)throw BadStructure();
            int next=end+1;
            if(next<text.Length&&text[next]=='\n')next++;
            rows.Add(new Row(start,next,cells.ToArray()));
            start=text.IndexOf(RowStart,next);
        }
        return rows;
    }

    internal static bool MoveCell(RichTextBox box,bool forward){
        string source=Text(box);
        if(source.IndexOf(RowStart)<0)return false;
        List<Row> rows;
        try{rows=Rows(source);}catch(InvalidDataException){return false;}
        int caret=box.SelectionStart;
        int index=rows.FindIndex(row=>caret>=row.Start&&caret<row.End);
        if(index<0)return false;
        var current=rows[index];
        int cell=Array.FindIndex(current.Stops,stop=>caret<=stop);
        if(cell<0)cell=current.Stops.Length-1;
        if(forward&&cell+1<current.Stops.Length)box.Select(current.CellStart(cell+1),0);
        else if(!forward&&cell>0)box.Select(current.CellStart(cell-1),0);
        else if(forward&&index+1<rows.Count&&current.End==rows[index+1].Start)box.Select(rows[index+1].CellStart(0),0);
        else if(!forward&&index>0&&rows[index-1].End==current.Start){
            var previous=rows[index-1];box.Select(previous.CellStart(previous.Stops.Length-1),0);
        }else box.Select(forward?current.End:Math.Max(0,current.Start-1),0);
        return true;
    }

    static InvalidDataException BadStructure(){
        return new InvalidDataException(Locale.T("La tabla tiene una estructura que WORL-D no puede convertir, como una tabla anidada."));
    }

    internal static int[] Widths(RichTextBox box,Row row){
        int cellSize=Marshal.SizeOf(typeof(CellParameters)),count=row.Stops.Length;
        if(count>63)throw BadStructure();
        var parameters=new RowParameters{Size=(byte)Marshal.SizeOf(typeof(RowParameters)),CellSize=(byte)cellSize,
            Count=(byte)count,Rows=1,Start=row.Start};
        IntPtr cells=Marshal.AllocHGlobal(cellSize*count);
        try{
            if(GetRowMessage(box.Handle,0x509,ref parameters,cells)!=IntPtr.Zero||parameters.Count!=count)
                throw new InvalidDataException(Locale.T("El editor no pudo leer los anchos de la tabla."));
            var widths=new int[count];
            for(int i=0;i<count;i++){
                var cell=(CellParameters)Marshal.PtrToStructure(IntPtr.Add(cells,cellSize*i),typeof(CellParameters));
                if((cell.Flags&0x7c)!=0||cell.Width<1)throw BadStructure();
                widths[i]=cell.Width;
            }
            return widths;
        }finally{Marshal.FreeHGlobal(cells);}
    }

    internal static long MaxWidth(RichTextBox box){
        long width=0;
        foreach(var row in Rows(Text(box)))
            width=Math.Max(width,Widths(box,row).Sum(value=>(long)value));
        return width;
    }

    internal static int[] Fit(int[] widths,int available){
        if(widths.Length==0||widths.Any(width=>width<1)||widths.Sum(width=>(long)width)>Int32.MaxValue)
            throw new InvalidDataException(Locale.T("Los anchos de la tabla no son válidos."));
        if(available<widths.Length)throw new InvalidDataException(Locale.T("Las columnas no caben en el ancho disponible."));
        int sum=widths.Sum();
        if(sum<=available)return widths;
        int remaining=available,weight=sum;
        var result=new int[widths.Length];
        for(int i=0;i<widths.Length;i++){
            int width=(int)((long)remaining*widths[i]/weight);
            result[i]=Math.Max(1,Math.Min(remaining-(widths.Length-i-1),width));
            remaining-=result[i];weight-=widths[i];
        }
        return result;
    }

    internal static int Available(BookPage page){return BookPage.Twips(page.ContentWidth);}

    internal static void RtfRow(StringBuilder body,int[] widths,Action<int> writeCell){
        body.Append(@"\trowd\trkeep\trgaph").Append(Pad).Append(@"\trleft0");
        int right=0;
        foreach(int width in widths){
            right+=width;
            body.Append(@"\clbrdrt\brdrs\brdrw10\clbrdrl\brdrs\brdrw10\clbrdrb\brdrs\brdrw10\clbrdrr\brdrs\brdrw10\cellx").Append(right);
        }
        body.Append(' ');
        for(int i=0;i<widths.Length;i++){
            body.Append(@"\pard\intbl ");
            writeCell(i);
            body.Append(@"\cell ");
        }
        body.Append(@"\row ");
    }

    internal static string Fragment(int rowCount,int[] widths,bool splitParagraph){
        var rtf=new StringBuilder(@"{\rtf1\ansi\deff0\uc1{\fonttbl{\f0 Georgia;}}\f0\fs26 ");
        if(splitParagraph)rtf.Append(@"\par ");
        for(int i=0;i<rowCount;i++)RtfRow(rtf,widths,cell=>{});
        return rtf.Append(@"\pard\par}").ToString();
    }

    internal static bool Supported(XElement table){
        var rows=table.Elements("row").ToArray();
        int columns=rows.Length==0?0:rows[0].Elements("cell").Count();
        return table.Attribute("complex")==null&&columns>0&&columns<=MaxColumns&&rows.Length<=MaxRows
            &&rows.Length*columns<=MaxCells&&rows.All(row=>row.Elements("cell").Count()==columns);
    }

    internal static int[] InputWidths(XElement table,int columns,BookPage page){
        int available=Available(page);
        var widths=table.Elements("column").Select(column=>{
            int width;
            return Int32.TryParse((string)column.Attribute("width"),NumberStyles.None,CultureInfo.InvariantCulture,out width)
                &&width>=360&&width<=30000?width:0;
        }).ToArray();
        return widths.Length==columns&&widths.All(width=>width>0)?Fit(widths,available):
            Enumerable.Range(0,columns).Select(i=>available*(i+1)/columns-available*i/columns).ToArray();
    }

    internal static XElement WriteWord(XNamespace w,RichTextBox box,D book,IList<Row> rows,
        Action<XElement,int,int> writeCell){
        var grid=new SortedSet<int>();
        var widths=new List<int[]>();
        int available=Available(new BookPage(book));
        foreach(var row in rows){
            var fit=Fit(Widths(box,row),available);
            widths.Add(fit);
            int edge=0;
            foreach(int width in fit){edge+=width;grid.Add(edge);}
        }
        int[] edges=grid.ToArray();
        if(edges.Length>63)throw BadStructure();
        var borders=new XElement(w+"tblBorders",new[]{"top","left","bottom","right","insideH","insideV"}.Select(side=>
            new XElement(w+side,new XAttribute(w+"val","single"),new XAttribute(w+"sz",4),new XAttribute(w+"color","ABB4C4"))));
        var table=new XElement(w+"tbl",new XElement(w+"tblPr",new XElement(w+"tblW",new XAttribute(w+"type","dxa"),
            new XAttribute(w+"w",edges.Last())),borders,new XElement(w+"tblLayout",new XAttribute(w+"type","fixed")),
            new XElement(w+"tblCellMar",new[]{"top","left","bottom","right"}.Select(side=>
                new XElement(w+side,new XAttribute(w+"w",Pad),new XAttribute(w+"type","dxa"))))),
            new XElement(w+"tblGrid",edges.Select((edge,i)=>new XElement(w+"gridCol",new XAttribute(w+"w",edge-(i==0?0:edges[i-1]))))));
        for(int i=0;i<rows.Count;i++){
            var tr=new XElement(w+"tr",new XElement(w+"trPr",new XElement(w+"cantSplit")));table.Add(tr);
            int edge=0,gridIndex=-1;
            for(int c=0;c<widths[i].Length;c++){
                int width=widths[i][c];edge+=width;
                int nextIndex=Array.BinarySearch(edges,edge);
                var props=new XElement(w+"tcPr",new XElement(w+"tcW",new XAttribute(w+"type","dxa"),new XAttribute(w+"w",width)));
                if(nextIndex-gridIndex>1)props.Add(new XElement(w+"gridSpan",new XAttribute(w+"val",nextIndex-gridIndex)));
                gridIndex=nextIndex;
                var cell=new XElement(w+"tc",props);
                writeCell(cell,rows[i].CellStart(c),rows[i].Stops[c]);
                tr.Add(cell);
            }
            if(gridIndex<edges.Length-1)tr.Element(w+"trPr").AddFirst(new XElement(w+"gridAfter",new XAttribute(w+"val",edges.Length-1-gridIndex)));
        }
        return table;
    }

    internal static void Insert(RichTextBox box,int rowCount,int columns,BookPage page){
        int position=box.SelectionStart;
        string original=Text(box);
        var rows=Rows(original);
        if(rows.Any(row=>position>=row.Start&&position<row.End))
            throw new InvalidDataException(Locale.T("Sitúa el cursor fuera de cualquier tabla."));
        bool split=position>0&&original[position-1]!='\n';
        int available=Available(page);
        if(available/columns<540)throw new InvalidDataException(Locale.T("El papel y los márgenes dejan poco ancho para ese número de columnas."));
        var widths=Enumerable.Range(0,columns).Select(i=>available*(i+1)/columns-available*i/columns).ToArray();
        box.Select(position,0);
        box.SelectedRtf=Fragment(rowCount,widths,split);
        var inserted=Rows(Text(box)).SkipWhile(row=>row.Start<position).Take(rowCount).ToArray();
        if(inserted.Length!=rowCount||inserted.Any(row=>row.Stops.Length!=columns))
            throw new InvalidDataException(Locale.T("El motor de texto no conservó la tabla solicitada."));
        box.Select(inserted[0].CellStart(0),0);
    }
}
}
