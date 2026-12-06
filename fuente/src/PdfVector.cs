using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace WorldDesktop {
internal sealed class BookPdf {
    internal sealed class EmbeddedFont {
        internal readonly byte[] Bytes;
        internal readonly bool IsSubset;
        internal EmbeddedFont(byte[] bytes,bool subset=false){Bytes=bytes;IsSubset=subset;}
    }

    internal sealed class FontResource {
        sealed class Code {
            internal readonly int Glyph,Width;
            internal readonly string Text;
            internal Code(int glyph,int width,string text){Glyph=glyph;Width=width;Text=text;}
        }
        readonly BookPdf pdf;
        string name;
        readonly int font,descriptor,descendant,fontFile,unicode,map;
        readonly Func<ICollection<ushort>,EmbeddedFont> contents;
        readonly List<Code> codes=new List<Code>{new Code(0,0,"")};
        readonly Dictionary<Tuple<int,string>,int> lookup=new Dictionary<Tuple<int,string>,int>();
        readonly int ascent,descent;
        string bounds="[-1500 -1000 3000 2200]";
        internal string Key{get{return "F"+font;}}
        internal int Id{get{return font;}}

        internal FontResource(BookPdf pdf,string family,int ascent,int descent,Func<ICollection<ushort>,EmbeddedFont> contents){
            this.pdf=pdf;this.ascent=ascent;this.descent=descent;this.contents=contents;
            name="/"+new String(family.Where(ch=>ch>='A'&&ch<='Z'||ch>='a'&&ch<='z'||ch>='0'&&ch<='9'||ch=='-').ToArray());
            if(name=="/")name="/WORL-D";
            font=pdf.Reserve();descendant=pdf.Reserve();descriptor=pdf.Reserve();fontFile=pdf.Reserve();unicode=pdf.Reserve();map=pdf.Reserve();
        }
        internal string Encode(int glyph,int width,string text){
            if(glyph<=0||glyph>65535)throw new InvalidDataException(Locale.T("Una fuente del PDF carece de un carácter necesario."));
            var key=Tuple.Create(glyph,text??"");
            int id;
            if(!lookup.TryGetValue(key,out id)){
                if(codes.Count>=65536)throw new InvalidDataException(Locale.T("Una fuente del PDF supera el número de glifos admitido."));
                id=codes.Count;lookup.Add(key,id);codes.Add(new Code(glyph,width,text??""));
            }
            return id.ToString("X4",CultureInfo.InvariantCulture);
        }

        static int U16(byte[] data,int at){return (data[at]<<8)|data[at+1];}
        static int U32(byte[] data,int at){return (data[at]<<24)|(data[at+1]<<16)|(data[at+2]<<8)|data[at+3];}
        void ReadNaming(byte[] data){
            for(int at=12,n=U16(data,4);n>0&&at<=data.Length-16;n--,at+=16){
                string tag=Encoding.ASCII.GetString(data,at,4);
                int start=U32(data,at+8),length=U32(data,at+12);
                if(start<0||length<0||start>data.Length-length)continue;
                if(tag=="OS/2"&&length>=10&&(U16(data,start+8)&0x0202)!=0)
                    throw new InvalidDataException(Locale.T("La fuente del PDF restringe la incrustación de contornos."));
                if(tag=="head"&&length>=44){
                    int units=U16(data,start+18);
                    if(units>0)bounds="["+String.Join(" ",new[]{36,38,40,42}
                        .Select(field=>Number((short)U16(data,start+field)*1000.0/units)))+"]";
                }
                if(tag!="name"||length<6)continue;
                int strings=U16(data,start+4);
                for(int row=start+6,count=U16(data,start+2);count>0&&row<=start+length-12;row+=12,count--){
                    if(U16(data,row+6)!=6)continue;
                    int bytes=U16(data,row+8),offset=strings+U16(data,row+10);
                    if(offset>length-bytes)continue;
                    string value=(U16(data,row)==1?Encoding.ASCII:Encoding.BigEndianUnicode).GetString(data,start+offset,bytes);
                    if(value!=""&&value.All(ch=>ch>32&&ch<127&&!"()<>[]{}/%#".Contains(ch)))name="/"+value;
                }
            }
        }

        internal void WriteFont(){
            var used=codes.Select(item=>(ushort)item.Glyph).Distinct().ToList();
            var asset=contents(used);var bytes=asset.Bytes;
            if(bytes.Length<12||!(bytes[0]==0&&bytes[1]==1&&bytes[2]==0&&bytes[3]==0))
                throw new InvalidDataException(Locale.T("La fuente no se pudo incrustar como TrueType."));
            ReadNaming(bytes);
            if(asset.IsSubset&&(name.Length<8||name[7]!='+')){
                var prefix=new char[6];int seed=font;
                for(int at=5;at>=0;at--){prefix[at]=(char)('A'+seed%26);seed/=26;}
                name="/"+new String(prefix)+"+"+name.Substring(1);
            }
            pdf.Stream(fontFile,"/Length1 "+bytes.Length,bytes,true);
            var symbols=new byte[codes.Count*2];
            for(int i=1;i<codes.Count;i++){symbols[i*2]=(byte)(codes[i].Glyph>>8);symbols[i*2+1]=(byte)codes[i].Glyph;}
            pdf.Stream(map,"",symbols,true);
            var cmap=new StringBuilder(@"/CIDInit /ProcSet findresource begin
12 dict begin
begincmap
/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def
/CMapName /WORL-UCS def
/CMapType 2 def
1 begincodespacerange
<0000> <FFFF>
endcodespacerange
");
            int[] unicodeCodes=Enumerable.Range(1,codes.Count-1).Where(id=>codes[id].Text!="").ToArray();
            for(int i=0;i<unicodeCodes.Length;i+=100){
                int count=Math.Min(100,unicodeCodes.Length-i);
                cmap.Append(count).Append(" beginbfchar\n");
                for(int j=i;j<i+count;j++){
                    int id=unicodeCodes[j];
                    cmap.Append('<').Append(id.ToString("X4",CultureInfo.InvariantCulture)).Append("> <")
                        .Append(Hex(codes[id].Text)).Append(">\n");
                }
                cmap.Append("endbfchar\n");
            }
            cmap.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
            pdf.Stream(unicode,"",Encoding.ASCII.GetBytes(cmap.ToString()),true);
            pdf.Object(descriptor,"<< /Type /FontDescriptor /FontName "+name+" /Flags 4 /FontBBox "+bounds+
                " /ItalicAngle 0 /Ascent "+ascent+" /Descent "+descent+" /CapHeight "+ascent+" /StemV 80 /FontFile2 "+Ref(fontFile)+" >>");
            pdf.Object(descendant,"<< /Type /Font /Subtype /CIDFontType2 /BaseFont "+name+
                " /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor "+Ref(descriptor)+
                " /CIDToGIDMap "+Ref(map)+" /DW 1000 /W [1 ["+String.Join(" ",codes.Skip(1).Select(c=>Number(c.Width)))+"]] >>");
            pdf.Object(font,"<< /Type /Font /Subtype /Type0 /BaseFont "+name+
                " /Encoding /Identity-H /DescendantFonts ["+Ref(descendant)+"] /ToUnicode "+Ref(unicode)+" >>");
        }
    }

    internal sealed class Sheet {
        internal readonly StringBuilder Content=new StringBuilder();
        internal readonly Dictionary<string,int> Fonts=new Dictionary<string,int>();
        internal readonly Dictionary<string,int> Images=new Dictionary<string,int>();
        internal readonly List<Tuple<double[],int>> Links=new List<Tuple<double[],int>>();
        internal void Use(FontResource font){Fonts[font.Key]=font.Id;}
        internal void Link(double left,double bottom,double right,double top,int chapter){
            Links.Add(Tuple.Create(new[]{left,bottom,right,top},chapter));
        }
    }

    readonly Stream file;
    readonly List<long> offsets=new List<long>();
    readonly List<int> pages=new List<int>();
    readonly List<Tuple<string,int>> chapters=new List<Tuple<string,int>>();
    readonly List<FontResource> fonts=new List<FontResource>();
    readonly List<Tuple<int,double[],int>> annotations=new List<Tuple<int,double[],int>>();
    readonly int catalog,pageTree,info,outline;
    readonly double width,height,bleed;
    readonly string title,author;
    bool finished;

    internal BookPdf(Stream file,double mmWidth,double mmHeight,string title,double bleedMm=0,string author=""){
        this.file=file;this.title=title;this.author=author;
        width=mmWidth*72/25.4;height=mmHeight*72/25.4;bleed=bleedMm*72/25.4;
        catalog=Reserve();pageTree=Reserve();info=Reserve();outline=Reserve();
        Write("%PDF-1.6\n");file.Write(new byte[]{37,226,227,207,211,10},0,6);
    }
    internal static string Number(double value){return value.ToString("0.####",CultureInfo.InvariantCulture);}
    static string Ref(int obj){return obj+" 0 R";}
    internal static string Hex(string text){return BitConverter.ToString(Encoding.BigEndianUnicode.GetBytes(text??"")).Replace("-","");}
    static string PdfText(string text){return "<FEFF"+Hex(text)+">";}
    int Reserve(){offsets.Add(-1);return offsets.Count;}
    void Write(string value){var bytes=Encoding.ASCII.GetBytes(value);file.Write(bytes,0,bytes.Length);}
    void Start(int obj){
        if(offsets[obj-1]>=0)throw new InvalidOperationException("PDF object already written.");
        offsets[obj-1]=file.Position;Write(obj+" 0 obj\n");
    }
    void Object(int id,string content){Start(id);Write(content+"\nendobj\n");}
    void Stream(int id,string dictionary,byte[] content,bool compress){
        if(compress){content=Flate(content);dictionary+=" /Filter /FlateDecode";}
        Start(id);Write("<< "+dictionary+" /Length "+content.Length+" >>\nstream\n");
        file.Write(content,0,content.Length);Write("\nendstream\nendobj\n");
    }
    static byte[] Flate(byte[] data){
        using(var stream=new MemoryStream()){
            stream.WriteByte(0x78);stream.WriteByte(0x9c);
            using(var encoder=new DeflateStream(stream,CompressionLevel.Optimal,true))encoder.Write(data,0,data.Length);
            uint a=1,b=0;
            foreach(byte value in data){a=(a+value)%65521;b=(b+a)%65521;}
            stream.WriteByte((byte)(b>>8));stream.WriteByte((byte)b);
            stream.WriteByte((byte)(a>>8));stream.WriteByte((byte)a);
            return stream.ToArray();
        }
    }
    internal FontResource RegisterFont(string name,int ascent,int descent,Func<ICollection<ushort>,EmbeddedFont> content){
        var resource=new FontResource(this,name,ascent,descent,content);fonts.Add(resource);return resource;
    }
    internal int AddImage(byte[] rgb,byte[] alpha,int wide,int high){
        string dimensions=" /Width "+wide+" /Height "+high+" /BitsPerComponent 8";
        int transparency=0;
        if(alpha!=null){
            transparency=Reserve();
            Stream(transparency,"/Type /XObject /Subtype /Image /ColorSpace /DeviceGray"+dimensions,alpha,true);
        }
        int id=Reserve();
        Stream(id,"/Type /XObject /Subtype /Image /ColorSpace /DeviceRGB"+dimensions+
            (transparency==0?"":" /SMask "+Ref(transparency)),rgb,true);
        return id;
    }
    static string Resources(Dictionary<string,int> items){return String.Join(" ",items.Select(item=>"/"+item.Key+" "+Ref(item.Value)));}
    static string Box(double x0,double y0,double x1,double y1){return "["+String.Join(" ",new[]{x0,y0,x1,y1}.Select(Number))+"]";}
    internal void AddPage(Sheet sheet,string chapterTitle=null){
        if(finished)throw new InvalidOperationException("PDF already finished.");
        int program=Reserve();Stream(program,"",Encoding.ASCII.GetBytes(sheet.Content.ToString()),true);
        int page=Reserve();
        var links=new List<int>();
        foreach(var link in sheet.Links){
            int id=Reserve();links.Add(id);annotations.Add(Tuple.Create(id,link.Item1,link.Item2));
        }
        string media=Box(0,0,width+2*bleed,height+2*bleed);
        Object(page,"<< /Type /Page /Parent "+Ref(pageTree)+" /MediaBox "+media+" /BleedBox "+media+
            " /TrimBox "+Box(bleed,bleed,bleed+width,bleed+height)+" /Resources << /Font << "+Resources(sheet.Fonts)+
            " >> /XObject << "+Resources(sheet.Images)+" >> >> /Contents "+Ref(program)+
            (links.Count==0?"":" /Annots ["+String.Join(" ",links.Select(Ref))+"]")+" >>");
        pages.Add(page);
        if(chapterTitle!=null)chapters.Add(Tuple.Create(chapterTitle,page));
    }
    internal void Finish(){
        if(finished||pages.Count==0)throw new InvalidOperationException(Locale.T("El PDF necesita al menos una página."));
        finished=true;
        foreach(var font in fonts)font.WriteFont();
        Object(pageTree,"<< /Type /Pages /Count "+pages.Count+" /Kids ["+String.Join(" ",pages.Select(Ref))+"] >>");
        Object(info,"<< /Title "+PdfText(title)+" /Author "+PdfText(author)+" /Creator (WORL-D) /Producer (WORL-D) >>");
        foreach(var link in annotations){
            if(link.Item3>=chapters.Count||link.Item3<0)throw new InvalidDataException("PDF link target is missing.");
            var b=link.Item2;
            Object(link.Item1,"<< /Type /Annot /Subtype /Link /Rect "+Box(b[0],b[1],b[2],b[3])+
                " /Border [0 0 0] /Dest ["+Ref(chapters[link.Item3].Item2)+" /Fit] >>");
        }
        var entries=chapters.Select(item=>Reserve()).ToArray();
        Object(outline,"<< /Type /Outlines /Count "+entries.Length+(entries.Length==0?"":" /First "+Ref(entries[0])+
            " /Last "+Ref(entries[entries.Length-1]))+" >>");
        for(int i=0;i<entries.Length;i++){
            string sides=(i>0?" /Prev "+Ref(entries[i-1]):"")+(i+1<entries.Length?" /Next "+Ref(entries[i+1]):"");
            Object(entries[i],"<< /Title "+PdfText(chapters[i].Item1)+" /Parent "+Ref(outline)+sides+
                " /Dest ["+Ref(chapters[i].Item2)+" /Fit] >>");
        }
        Object(catalog,"<< /Type /Catalog /Pages "+Ref(pageTree)+" /Outlines "+Ref(outline)+" >>");
        long index=file.Position;
        Write("xref\n0 "+(offsets.Count+1)+"\n0000000000 65535 f \n");
        foreach(long offset in offsets){
            if(offset<0||offset>=10000000000L)throw new IOException(Locale.T("El PDF supera el tamaño admitido."));
            Write(offset.ToString("0000000000",CultureInfo.InvariantCulture)+" 00000 n \n");
        }
        Write("trailer\n<< /Size "+(offsets.Count+1)+" /Root "+Ref(catalog)+" /Info "+Ref(info)+
            " >>\nstartxref\n"+index.ToString(CultureInfo.InvariantCulture)+"\n%%EOF\n");
    }
}
}
