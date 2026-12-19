using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using System.Xml.Linq;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace WorldDesktop {
internal sealed class ManuscriptImage {
    internal const int MaxBytes=16*1024*1024;
    internal const char Marker='\uFFFC';
    const int MaxSide=2400;
    const long MaxPixels=40000000;
    readonly byte[] png;
    internal readonly int Width,Height,WidthTwips,HeightTwips;
    internal byte[] Png {get{return png;}}

    ManuscriptImage(byte[] png,int width,int height,int widthTwips,int heightTwips){
        this.png=png;Width=width;Height=height;WidthTwips=widthTwips;HeightTwips=heightTwips;
    }

    internal static ManuscriptImage FromRaster(Stream source,int width=0,int height=0){
        try{
            using(var image=Image.FromStream(source,false,true)){
                if(!new[]{ImageFormat.Png.Guid,ImageFormat.Jpeg.Guid,ImageFormat.Bmp.Guid}.Contains(image.RawFormat.Guid))
                    throw new InvalidDataException(Locale.T("La imagen debe ser PNG, JPEG o BMP."));
                if(image.Width<1||image.Height<1||(long)image.Width*image.Height>MaxPixels)
                    throw new InvalidDataException(Locale.T("La imagen supera el tamaño de píxeles admitido."));
                return Rasterize(image,width,height);
            }
        }catch(ArgumentException error){throw new InvalidDataException(Locale.T("El archivo de imagen no se puede leer."),error);}
        catch(ExternalException error){throw new InvalidDataException(Locale.T("No se pudo procesar la imagen."),error);}
        catch(OutOfMemoryException error){throw new InvalidDataException(Locale.T("El editor no pudo decodificar la imagen."),error);}
    }

    static ManuscriptImage Rasterize(Image original,int width,int height){
        double scale=Math.Min(1,MaxSide/(double)Math.Max(original.Width,original.Height));
        int pixelsWide=Math.Max(1,(int)Math.Round(original.Width*scale));
        int pixelsHigh=Math.Max(1,(int)Math.Round(original.Height*scale));
        if(width<=0)width=Math.Max(1,(int)Math.Min(144000,Math.Round(original.Width*15.0)));
        if(height<=0)height=Math.Max(1,(int)Math.Min(144000,Math.Round(width*(double)original.Height/original.Width)));
        using(var bitmap=new Bitmap(pixelsWide,pixelsHigh,PixelFormat.Format32bppPArgb))
        using(var output=new MemoryStream()){
            using(var graphics=Graphics.FromImage(bitmap)){
                graphics.CompositingMode=System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                graphics.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(original,0,0,pixelsWide,pixelsHigh);
            }
            bitmap.Save(output,ImageFormat.Png);
            if(output.Length>MaxBytes)throw new InvalidDataException(Locale.T("La imagen normalizada supera el límite de importación."));
            return new ManuscriptImage(output.ToArray(),pixelsWide,pixelsHigh,width,height);
        }
    }

    internal ManuscriptImage Fit(BookPage page,int requestedWidth){
        int availableWidth=BookPage.Twips(page.ContentWidth),availableHeight=BookPage.Twips(page.ContentHeight)-720;
        double scale=Math.Min(Math.Min(requestedWidth,availableWidth)/(double)WidthTwips,availableHeight/(double)HeightTwips);
        return new ManuscriptImage(png,Width,Height,Math.Max(1,(int)Math.Round(WidthTwips*scale)),Math.Max(1,(int)Math.Round(HeightTwips*scale)));
    }
    internal string PictureRtf(){return Picture(@"\pngblip",png,Width,Height);}
    string Picture(string encoding,byte[] data,int width,int height){
        const string hex="0123456789ABCDEF";
        var rtf=new StringBuilder(data.Length*2+128).Append(@"{\pict").Append(encoding).Append(@"\picw").Append(width).Append(@"\pich").Append(height)
            .Append(@"\picwgoal").Append(WidthTwips).Append(@"\pichgoal").Append(HeightTwips).Append(' ');
        for(int i=0;i<data.Length;i++){
            if(i%64==0)rtf.Append('\n');
            rtf.Append(hex[data[i]>>4]).Append(hex[data[i]&15]);
        }
        return rtf.Append('}').ToString();
    }
    internal string InlineRtf(){return @"{\rtf1\ansi "+PictureRtf()+"}";}

    [DllImport("gdiplus.dll",ExactSpelling=true)]
    static extern uint GdipEmfToWmfBits(IntPtr emf,uint length,[Out] byte[] bytes,int mode,int flags);
    // Older RichEdit engines can silently discard pngblip. Convert only our own decoded pixels.
    string WindowsPicture(){
        using(var input=new MemoryStream(png,false))
        using(var bitmap=Image.FromStream(input))
        using(var reference=Graphics.FromHwnd(IntPtr.Zero))
        using(var stream=new MemoryStream()){
            Metafile file;
            IntPtr dc=reference.GetHdc();
            try{file=new Metafile(stream,dc,new Rectangle(0,0,Width,Height),MetafileFrameUnit.Pixel,EmfType.EmfOnly);}
            finally{reference.ReleaseHdc(dc);}
            using(file){
                using(var canvas=Graphics.FromImage(file)){
                    canvas.PageUnit=GraphicsUnit.Pixel;
                    canvas.FillRectangle(Brushes.White,0,0,Width,Height);
                    canvas.DrawImage(bitmap,new Rectangle(0,0,Width,Height),0,0,Width,Height,GraphicsUnit.Pixel);
                }
                IntPtr handle=file.GetHenhmetafile();
                try{
                    uint size=GdipEmfToWmfBits(handle,0,null,8,0);
                    if(size==0||size>MaxBytes)throw new InvalidDataException("IMAGE_WMF_SIZE");
                    byte[] data=new byte[(int)size];
                    if(GdipEmfToWmfBits(handle,size,data,8,0)!=size)throw new InvalidDataException("IMAGE_WMF_WRITE");
                    return Picture(@"\wmetafile8",data,Math.Max(1,(int)Math.Round(WidthTwips*2540.0/1440)),
                        Math.Max(1,(int)Math.Round(HeightTwips*2540.0/1440)));
                }finally{DeleteEnhMetaFile(handle);}
            }
        }
    }
    internal string WindowsRtf(){return @"{\rtf1\ansi "+WindowsPicture()+"}";}
    [ThreadStatic] static bool? acceptsPng;
    internal string EditorPicture(){
        if(Environment.OSVersion.Platform!=PlatformID.Win32NT)return PictureRtf();
        if(!acceptsPng.HasValue){
            using(var probe=new RichTextBox{DetectUrls=false,MaxLength=Int32.MaxValue}){
                probe.Rtf=InlineRtf();
                acceptsPng=ImagePositions.Text(probe)==Marker.ToString()&&ImagePositions.Read(probe).SequenceEqual(new[]{0});
            }
        }
        return acceptsPng.Value?PictureRtf():WindowsPicture();
    }

    // RichEdit may serialize the same bitmap as a PNG, JPEG, EMF or WMF picture.
    // A selected picture never needs to open an OLE stream or follow a reference to a file.
    internal static ManuscriptImage ReadPicture(string rtf){
        const string signature=@"{\pict";
        for(int p=0;(p=rtf.IndexOf(signature,p,StringComparison.Ordinal))>=0;p+=signature.Length){
            int body=p+signature.Length;
            if(body>=rtf.Length||Char.IsLetter(rtf[body]))continue;
            var tags=new Dictionary<string,int>(StringComparer.Ordinal);
            using(var bytes=new MemoryStream()){
                int depth=1,high=-1;
                for(int i=body;i<rtf.Length&&depth>0;){
                    char ch=rtf[i++];
                    if(ch=='{'){depth++;continue;}
                    if(ch=='}'){depth--;continue;}
                    if(ch=='\\'){
                        if(i==rtf.Length)break;
                        if(!AsciiLetter(rtf[i])){i++;continue;}
                        int start=i;
                        while(i<rtf.Length&&AsciiLetter(rtf[i]))i++;
                        string name=rtf.Substring(start,i-start);
                        int digits=i;
                        if(i<rtf.Length&&rtf[i]=='-')i++;
                        while(i<rtf.Length&&rtf[i]>='0'&&rtf[i]<='9')i++;
                        int value=0;
                        if(i>digits&&!Int32.TryParse(rtf.Substring(digits,i-digits),NumberStyles.Integer,CultureInfo.InvariantCulture,out value))
                            throw new InvalidDataException(Locale.T("Medida de imagen RTF inválida."));
                        if(i<rtf.Length&&rtf[i]==' ')i++;
                        if(name=="bin"){
                            if(value<0||value>MaxBytes||value>rtf.Length-i)throw new InvalidDataException(Locale.T("Bloque de imagen RTF inválido."));
                            if(depth==1)for(int j=0;j<value;j++){
                                if(rtf[i+j]>255)throw new InvalidDataException(Locale.T("Bloque binario de imagen RTF inválido."));
                                bytes.WriteByte((byte)rtf[i+j]);
                            }
                            i+=value;
                        }else if(depth==1)tags[name]=value;
                        continue;
                    }
                    if(depth!=1||Char.IsWhiteSpace(ch))continue;
                    int digit=Hex(ch);
                    if(digit<0)throw new InvalidDataException(Locale.T("Datos de imagen RTF inválidos."));
                    if(high<0)high=digit;
                    else {bytes.WriteByte((byte)(high*16+digit));high=-1;}
                    if(bytes.Length>MaxBytes)throw new InvalidDataException(Locale.T("La imagen RTF supera el límite de importación."));
                }
                if(depth!=0||high>=0||bytes.Length==0)throw new InvalidDataException(Locale.T("Imagen RTF incompleta."));
                int width=Goal(tags,"picwgoal","picscalex"),height=Goal(tags,"pichgoal","picscaley");
                if(tags.ContainsKey("pngblip")||tags.ContainsKey("jpegblip")){
                    bytes.Position=0;return FromRaster(bytes,width,height);
                }
                if(tags.ContainsKey("emfblip")||tags.ContainsKey("wmetafile")){
                    var data=tags.ContainsKey("wmetafile")?ConvertMetafile(bytes.ToArray(),width,height):bytes.ToArray();
                    using(var stream=new MemoryStream(data))
                    using(var metafile=new Metafile(stream))return Rasterize(metafile,width,height);
                }
            }
        }
        throw new InvalidDataException(Locale.T("El objeto incrustado no contiene una imagen compatible."));
    }
    static bool AsciiLetter(char c){return c>='a'&&c<='z'||c>='A'&&c<='Z';}
    static int Hex(char c){
        if(c>='0'&&c<='9')return c-'0';
        c=Char.ToLowerInvariant(c);return c>='a'&&c<='f'?c-'a'+10:-1;
    }
    static int Goal(Dictionary<string,int> tags,string name,string scale){
        int size,factor;
        if(!tags.TryGetValue(name,out size)||size<=0)return 0;
        if(!tags.TryGetValue(scale,out factor)||factor<=0)factor=100;
        return (int)Math.Max(1,Math.Min(144000,Math.Round((double)size*factor/100)));
    }
    [StructLayout(LayoutKind.Sequential)]
    struct MetaPicture {public int Mode,X,Y;public IntPtr Handle;}
    [DllImport("gdi32.dll")] static extern IntPtr SetWinMetaFileBits(uint length,byte[] content,IntPtr dc,ref MetaPicture picture);
    [DllImport("gdi32.dll")] static extern uint GetEnhMetaFileBits(IntPtr handle,uint size,byte[] output);
    [DllImport("gdi32.dll")] static extern bool DeleteEnhMetaFile(IntPtr handle);
    static byte[] ConvertMetafile(byte[] data,int width,int height){
        var picture=new MetaPicture{Mode=8,X=(int)Math.Round(width*2540.0/1440),Y=(int)Math.Round(height*2540.0/1440)};
        IntPtr handle=SetWinMetaFileBits((uint)data.Length,data,IntPtr.Zero,ref picture);
        if(handle==IntPtr.Zero)throw new InvalidDataException(Locale.T("El dibujo RTF no se pudo convertir a imagen."));
        try{
            uint size=GetEnhMetaFileBits(handle,0,null);
            if(size==0||size>MaxBytes)throw new InvalidDataException(Locale.T("El dibujo RTF supera el límite de importación."));
            var emf=new byte[(int)size];
            if(GetEnhMetaFileBits(handle,size,emf)!=size)throw new InvalidDataException(Locale.T("La imagen RTF no se pudo leer."));
            return emf;
        }finally{DeleteEnhMetaFile(handle);}
    }
}

internal static class ImagePositions {
    [StructLayout(LayoutKind.Sequential)]
    struct RichObject {
        public int Size,Position;public Guid ClassId;
        public IntPtr Ole,Storage,Site;
        public int Width,Height,Aspect,Flags,User;
    }
    [ComImport,Guid("00020D00-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IRichEditOle {
        [PreserveSig] int GetClientSite(out IntPtr site);
        [PreserveSig] int GetObjectCount();
        [PreserveSig] int GetLinkCount();
        [PreserveSig] int GetObject(int number,ref RichObject item,int flags);
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wparam,ref IntPtr output);
    internal static int[] Read(RichTextBox box){
        IntPtr pointer=IntPtr.Zero;
        const int getOleInterface=0x043C;
        if(SendMessage(box.Handle,getOleInterface,IntPtr.Zero,ref pointer)==IntPtr.Zero||pointer==IntPtr.Zero)
            throw new InvalidDataException(Locale.T("No se pudieron comprobar las imágenes del editor."));
        IRichEditOle view=null;
        try{
            view=(IRichEditOle)Marshal.GetTypedObjectForIUnknown(pointer,typeof(IRichEditOle));
            int count=view.GetObjectCount();
            if(count<0||count>100000)throw new InvalidDataException(Locale.T("Número de objetos incrustados inválido."));
            var positions=new int[count];
            for(int i=0;i<count;i++){
                var item=new RichObject{Size=Marshal.SizeOf(typeof(RichObject))};
                if(view.GetObject(i,ref item,0)!=0)throw new InvalidDataException(Locale.T("No se encontró la posición de una imagen incrustada."));
                positions[i]=item.Position;
            }
            return positions;
        }finally{
            if(view!=null)Marshal.ReleaseComObject(view);
            Marshal.Release(pointer);
        }
    }
    internal static string Text(RichTextBox box){return ManuscriptTables.Text(box);}
    internal static ManuscriptImage At(RichTextBox box,int position){
        if(position<0||position>=box.TextLength)
            throw new InvalidDataException(Locale.T("La posición de la imagen no coincide con el texto del capítulo."));
        int start=box.SelectionStart,length=box.SelectionLength;
        try{box.Select(position,1);return ManuscriptImage.ReadPicture(box.SelectedRtf);}
        catch(ArgumentException error){throw new InvalidDataException(Locale.T("El objeto no se pudo convertir a imagen."),error);}
        catch(ExternalException error){throw new InvalidDataException(Locale.T("El objeto no se pudo convertir a imagen."),error);}
        finally{box.Select(start,length);}
    }
}

internal static class WordFloating {
    internal const string Key="wordFloatingImages";
    static readonly XNamespace Wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    static readonly string[] Horizontal={"character","column","insideMargin","leftMargin","margin","outsideMargin","page","rightMargin"};
    static readonly string[] Vertical={"bottomMargin","insideMargin","line","margin","outsideMargin","page","paragraph","topMargin"};
    static readonly string[] Wrap={"wrapSquare","wrapTopAndBottom","wrapNone"};
    static string S(D row,string key){return Model.S(row,key);}
    static string Choice(string value,string[] options,string fallback){return options.Contains(value)?value:fallback;}
    static int Offset(string raw){
        int value;
        return Int32.TryParse(raw,System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out value)?value:0;
    }

    internal static D Import(XElement part,out bool simplified){
        string wrap=(string)part.Attribute("wrap")??"";
        simplified=!Wrap.Contains(wrap);
        var result=Model.Obj("id",Model.Id());
        foreach(var attr in part.Attributes())result[attr.Name.LocalName]=attr.Value;
        result["wrap"]=Choice(wrap,Wrap,"wrapSquare");
        return result;
    }
    internal static string Hash(ManuscriptImage image){
        using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(image.Png));
    }
    internal static void SetAnchor(D layout,ManuscriptImage image,string content,int position){
        layout["hash"]=Hash(image);
        Footnotes.Anchor(layout,content,position,1);
    }
    internal static Dictionary<int,D> Positions(D chapter,RichTextBox editor,string content,int[] positions){
        var result=new Dictionary<int,D>();
        if(!chapter.ContainsKey(Key)||positions.Length==0)return result;
        var hashes=positions.ToDictionary(position=>position,position=>Hash(ImagePositions.At(editor,position)));
        foreach(var row in Model.Rows(chapter,Key)){
            string hash=S(row,"hash");
            int position=Footnotes.Locate(content,row);
            string at;
            if(!hashes.TryGetValue(position,out at)||at!=hash||result.ContainsKey(position)){
                var matching=positions.Where(index=>hashes[index]==hash&&!result.ContainsKey(index)).ToArray();
                if(matching.Length==0)continue;
                if(matching.Length!=1)
                    throw new InvalidDataException(Locale.F("Hay imágenes idénticas con un anclaje flotante ambiguo en «{0}».", Model.Name(chapter)));
                position=matching[0];
            }
            result.Add(position,row);
        }
        return result;
    }
    internal static XElement Frame(D layout,XElement extent,XElement properties,XElement graphic,int number){
        var horizontal=Position("positionH",S(layout,"hfrom"),Horizontal,"column",S(layout,"halign"),S(layout,"x"));
        var vertical=Position("positionV",S(layout,"vfrom"),Vertical,"paragraph",S(layout,"valign"),S(layout,"y"));
        string wrap=Choice(S(layout,"wrap"),Wrap,"wrapSquare");
        XElement wrapping=new XElement(Wp+wrap);
        if(wrap=="wrapSquare")wrapping.Add(new XAttribute("wrapText",Choice(S(layout,"side"),
            new[]{"bothSides","left","right","largest"},"bothSides")));
        return new XElement(Wp+"anchor",new XAttribute("distT",0),new XAttribute("distB",0),
            new XAttribute("distL",114300),new XAttribute("distR",114300),
            new XAttribute("simplePos",0),new XAttribute("relativeHeight",number),
            new XAttribute("behindDoc",S(layout,"behind")=="1"||S(layout,"behind")=="true"?1:0),
            new XAttribute("locked",0),new XAttribute("layoutInCell",1),new XAttribute("allowOverlap",1),
            new XElement(Wp+"simplePos",new XAttribute("x",0),new XAttribute("y",0)),
            horizontal,vertical,extent,
            new XElement(Wp+"effectExtent",new XAttribute("l",0),new XAttribute("t",0),new XAttribute("r",0),new XAttribute("b",0)),
            wrapping,properties,graphic);
    }
    static XElement Position(string tag,string relative,string[] valid,string fallback,string align,string offset){
        var allowed=tag=="positionH"?new[]{"left","center","right","inside","outside"}:new[]{"top","center","bottom","inside","outside"};
        return new XElement(Wp+tag,new XAttribute("relativeFrom",Choice(relative,valid,fallback)),
            allowed.Contains(align)?new XElement(Wp+"align",align):new XElement(Wp+"posOffset",Offset(offset)));
    }
}

internal sealed class WordImages {
    internal const string Relationship="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";
    static readonly XNamespace W="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    static readonly XNamespace A="http://schemas.openxmlformats.org/drawingml/2006/main";
    static readonly XNamespace WP="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    static readonly XNamespace PIC="http://schemas.openxmlformats.org/drawingml/2006/picture";
    static readonly XNamespace R="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    readonly Dictionary<string,int> parts=new Dictionary<string,int>(StringComparer.Ordinal);
    readonly List<byte[]> images=new List<byte[]>();
    int number;
    internal bool Any{get{return images.Count>0;}}
    static string Id(int index){return "wdImage"+index;}
    static string Part(int index){return "media/imagen-"+index+".png";}
    internal sealed class Asset {
        internal readonly string Id,Path;
        internal readonly byte[] Content;
        internal Asset(string id,string path,byte[] content){Id=id;Path=path;Content=content;}
    }
    internal IEnumerable<Asset> Media(){
        for(int i=0;i<images.Count;i++)yield return new Asset(Id(i+1),Part(i+1),images[i]);
    }
    internal XElement Add(ManuscriptImage image,D layout=null){
        string hash;
        using(var sha=SHA256.Create())hash=Convert.ToBase64String(sha.ComputeHash(image.Png));
        int index;
        if(!parts.TryGetValue(hash,out index)){
            images.Add(image.Png);index=images.Count;parts.Add(hash,index);
        }
        string name="Imagen "+(++number);
        long cx=image.WidthTwips*635L,cy=image.HeightTwips*635L;
        var drawing=new XElement(PIC+"pic",
            new XElement(PIC+"nvPicPr",new XElement(PIC+"cNvPr",new XAttribute("id",0),new XAttribute("name",name)),new XElement(PIC+"cNvPicPr")),
            new XElement(PIC+"blipFill",new XElement(A+"blip",new XAttribute(R+"embed",Id(index))),
                new XElement(A+"stretch",new XElement(A+"fillRect"))),
            new XElement(PIC+"spPr",new XElement(A+"xfrm",
                new XElement(A+"off",new XAttribute("x",0),new XAttribute("y",0)),
                new XElement(A+"ext",new XAttribute("cx",cx),new XAttribute("cy",cy))),
                new XElement(A+"prstGeom",new XAttribute("prst","rect"),new XElement(A+"avLst"))));
        var extent=new XElement(WP+"extent",new XAttribute("cx",cx),new XAttribute("cy",cy));
        var properties=new XElement(WP+"docPr",new XAttribute("id",number),new XAttribute("name",name));
        var graphic=new XElement(A+"graphic",new XElement(A+"graphicData",new XAttribute("uri",PIC.NamespaceName),drawing));
        var frame=layout==null?new XElement(WP+"inline",extent,properties,graphic):
            WordFloating.Frame(layout,extent,properties,graphic,number);
        return new XElement(W+"r",new XElement(W+"drawing",frame));
    }
    internal string Relationships(){
        var xml=new StringBuilder();
        for(int i=1;i<=images.Count;i++)xml.Append("<Relationship Id='").Append(Id(i))
            .Append("' Type='").Append(Relationship).Append("' Target='").Append(Part(i)).Append("'/>");
        return xml.ToString();
    }
    internal void Write(ZipArchive zip){
        for(int i=0;i<images.Count;i++)using(var stream=zip.CreateEntry("word/"+Part(i+1),CompressionLevel.NoCompression).Open())
            stream.Write(images[i],0,images[i].Length);
    }
}
}
