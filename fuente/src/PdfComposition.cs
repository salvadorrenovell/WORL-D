using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace WorldDesktop {
internal sealed class PdfPublication {
    internal string Title,Author="",Imprint="",Dedication="";
    internal BitmapSource CoverImage;
    internal bool Cover,Contents;
    internal double Bleed;
    internal PdfPublication(string title){Title=title;}
}

internal sealed class PdfWpfDrawing {
    readonly BookPdf pdf;
    readonly Dictionary<string,BookPdf.FontResource> fonts=new Dictionary<string,BookPdf.FontResource>();
    readonly Dictionary<BitmapSource,int> images=new Dictionary<BitmapSource,int>();
    internal PdfWpfDrawing(BookPdf pdf){this.pdf=pdf;}

    static string N(double value){return BookPdf.Number(value);}
    static string MatrixValues(Matrix m){return String.Join(" ",new[]{m.M11,m.M12,m.M21,m.M22,m.OffsetX,m.OffsetY}.Select(N));}
    static string PointValues(Point p){return N(p.X)+" "+N(p.Y);}
    static Color Ink(Brush brush){
        var solid=brush as SolidColorBrush;
        if(solid==null)throw new InvalidDataException(Locale.T("El PDF encontró un relleno de página no compatible."));
        var color=solid.Color;double alpha=color.A/255.0*solid.Opacity;
        return Color.FromRgb((byte)(255+(color.R-255)*alpha),(byte)(255+(color.G-255)*alpha),(byte)(255+(color.B-255)*alpha));
    }
    static string Channels(Color color){return N(color.R/255.0)+" "+N(color.G/255.0)+" "+N(color.B/255.0);}
    static string PathData(Geometry geometry){
        var path=geometry.GetFlattenedPathGeometry(.12,ToleranceType.Absolute);
        var text=new System.Text.StringBuilder();
        foreach(var figure in path.Figures){
            text.Append(PointValues(figure.StartPoint)).Append(" m\n");
            foreach(var segment in figure.Segments){
                var line=segment as LineSegment;
                var poly=segment as PolyLineSegment;
                if(line!=null)text.Append(PointValues(line.Point)).Append(" l\n");
                else if(poly!=null)foreach(var point in poly.Points)text.Append(PointValues(point)).Append(" l\n");
            }
            if(figure.IsClosed)text.Append("h\n");
        }
        return text.ToString();
    }

    BookPdf.FontResource Font(GlyphTypeface face){
        var key=face.FontUri.ToString()+":"+String.Join("/",face.FaceNames.Values)+":"+face.StyleSimulations;
        BookPdf.FontResource resource;
        if(fonts.TryGetValue(key,out resource))return resource;
        string rights=face.EmbeddingRights.ToString();
        string family=face.Win32FamilyNames.Values.FirstOrDefault()??"WORL-D";
        if(rights.IndexOf("Restricted",StringComparison.OrdinalIgnoreCase)>=0||rights.IndexOf("BitmapsOnly",StringComparison.OrdinalIgnoreCase)>=0)
            throw new InvalidDataException(Locale.F("La fuente «{0}» no permite incrustar sus contornos. Elige otra fuente para exportar.",family));
        bool canSubset=rights.IndexOf("NoSubsetting",StringComparison.OrdinalIgnoreCase)<0;
        resource=pdf.RegisterFont(family,(int)Math.Round(face.Baseline*1000),(int)Math.Round((face.Baseline-face.Height)*1000),used=>{
            if(canSubset){
                try{return new BookPdf.EmbeddedFont(face.ComputeSubset(used),true);}
                catch(System.Runtime.InteropServices.COMException){}
                catch(InvalidOperationException){}
                catch(NotSupportedException){}
            }
            using(var font=face.GetFontStream())using(var bytes=new MemoryStream()){
                font.CopyTo(bytes);return new BookPdf.EmbeddedFont(bytes.ToArray());
            }
        });
        fonts.Add(key,resource);
        return resource;
    }

    static string[] Clusters(GlyphRun run){
        int count=run.GlyphIndices.Count;
        var mapped=new string[count];
        if(run.Characters==null)return mapped;
        if(run.ClusterMap!=null&&run.ClusterMap.Count==run.Characters.Count){
            for(int i=0;i<run.Characters.Count;){
                int first=run.ClusterMap[i],last=i+1;
                while(last<run.Characters.Count&&run.ClusterMap[last]==first)last++;
                if(first<count)mapped[first]=String.Concat(run.Characters.Skip(i).Take(last-i));
                i=last;
            }
        }else{
            for(int i=0;i<Math.Min(count,run.Characters.Count);i++)mapped[i]=run.Characters[i].ToString();
        }
        return mapped;
    }

    void Glyphs(BookPdf.Sheet sheet,GlyphRunDrawing drawing){
        var run=drawing.GlyphRun;
        if(run==null||run.GlyphIndices.Count==0)return;
        var face=run.GlyphTypeface;
        var font=Font(face);
        var chars=Clusters(run);
        sheet.Use(font);
        var command=sheet.Content;
        command.Append(Channels(Ink(drawing.ForegroundBrush))).Append(" rg\nBT /").Append(font.Key).Append(' ')
            .Append(N(run.FontRenderingEmSize)).Append(" Tf\n");
        bool bold=(face.StyleSimulations&StyleSimulations.BoldSimulation)!=0;
        bool italic=(face.StyleSimulations&StyleSimulations.ItalicSimulation)!=0;
        if(bold)command.Append(Channels(Ink(drawing.ForegroundBrush))).Append(" RG ")
            .Append(N(run.FontRenderingEmSize*.024)).Append(" w 2 Tr\n");
        bool rtl=(run.BidiLevel&1)!=0;
        double advance=0;bool actualText=false;
        for(int i=0;i<run.GlyphIndices.Count;i++){
            int glyph=run.GlyphIndices[i];double width=run.AdvanceWidths[i];
            Point offset=run.GlyphOffsets==null||run.GlyphOffsets.Count<=i?new Point():run.GlyphOffsets[i];
            string value=chars[i];
            if(value!=null){
                if(actualText)command.Append("EMC\n");
                actualText=value.Length>1||i+1<chars.Length&&chars[i+1]==null;
                if(actualText)command.Append("/Span << /ActualText <FEFF").Append(BookPdf.Hex(value)).Append("> >> BDC\n");
            }
            if(glyph==0){
                if(String.IsNullOrWhiteSpace(value)||value.All(Char.IsControl)){advance+=width;continue;}
                throw new InvalidDataException(Locale.F("La fuente no contiene un carácter necesario para el PDF: {0}",value));
            }
            string hex=font.Encode(glyph,(int)Math.Round(face.AdvanceWidths[(ushort)glyph]*1000),value);
            double x=run.BaselineOrigin.X+(rtl?-advance-width-offset.X:advance+offset.X);
            double y=run.BaselineOrigin.Y-offset.Y;
            command.Append(italic?"1 0 0.21 -1 ":"1 0 0 -1 ").Append(N(x)).Append(' ').Append(N(y))
                .Append(" Tm <").Append(hex).Append("> Tj\n");
            advance+=width;
        }
        if(actualText)command.Append("EMC\n");
        if(bold)command.Append("0 Tr\n");
        command.Append("ET\n");
    }

    internal void Image(BookPdf.Sheet sheet,BitmapSource source,Rect area){
        if(area.IsEmpty||area.Width<=0||area.Height<=0)return;
        int id;
        if(!images.TryGetValue(source,out id)){
            var input=new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);
            int w=input.PixelWidth,h=input.PixelHeight;
            if(w<=0||h<=0||(long)w*h>16000000)
                throw new InvalidDataException(Locale.T("Una ilustración supera el tamaño admitido para el PDF."));
            var rgba=new byte[w*h*4];input.CopyPixels(rgba,w*4,0);
            var rgb=new byte[w*h*3];var alpha=new byte[w*h];bool transparent=false;
            for(int i=0;i<alpha.Length;i++){
                rgb[3*i]=rgba[4*i+2];rgb[3*i+1]=rgba[4*i+1];rgb[3*i+2]=rgba[4*i];
                alpha[i]=rgba[4*i+3];if(alpha[i]!=255)transparent=true;
            }
            id=pdf.AddImage(rgb,transparent?alpha:null,w,h);
            images.Add(source,id);
        }
        string name="Im"+id;
        sheet.Images[name]=id;
        sheet.Content.Append("q ").Append(N(area.Width)).Append(" 0 0 ").Append(N(-area.Height)).Append(' ')
            .Append(N(area.X)).Append(' ').Append(N(area.Bottom)).Append(" cm /").Append(name).Append(" Do Q\n");
    }

    void Draw(BookPdf.Sheet sheet,Drawing item){
        if(item==null)return;
        var command=sheet.Content;
        command.Append("q\n");
        var group=item as DrawingGroup;
        var glyph=item as GlyphRunDrawing;
        var drawing=item as GeometryDrawing;
        var image=item as ImageDrawing;
        if(group!=null){
            if(group.Transform!=null&&!group.Transform.Value.IsIdentity)command.Append(MatrixValues(group.Transform.Value)).Append(" cm\n");
            if(group.ClipGeometry!=null)command.Append(PathData(group.ClipGeometry)).Append("W* n\n");
            foreach(var child in group.Children)Draw(sheet,child);
        }else if(glyph!=null)Glyphs(sheet,glyph);
        else if(image!=null&&image.ImageSource is BitmapSource)Image(sheet,(BitmapSource)image.ImageSource,image.Rect);
        else if(drawing!=null&&drawing.Geometry!=null){
            if(drawing.Brush!=null){
                command.Append(Channels(Ink(drawing.Brush))).Append(" rg\n").Append(PathData(drawing.Geometry))
                    .Append(drawing.Geometry is PathGeometry&&((PathGeometry)drawing.Geometry).FillRule==FillRule.Nonzero?"f\n":"f*\n");
            }
            if(drawing.Pen!=null&&drawing.Pen.Brush!=null&&drawing.Pen.Thickness>0)
                command.Append(Channels(Ink(drawing.Pen.Brush))).Append(" RG ").Append(N(drawing.Pen.Thickness))
                    .Append(" w\n").Append(PathData(drawing.Geometry)).Append("S\n");
        }
        command.Append("Q\n");
    }

    internal void Visual(BookPdf.Sheet sheet,Visual visual){
        var command=sheet.Content;
        var transform=VisualTreeHelper.GetTransform(visual);
        Matrix matrix=transform==null?Matrix.Identity:transform.Value;
        var offset=VisualTreeHelper.GetOffset(visual);matrix.Translate(offset.X,offset.Y);
        command.Append("q\n");if(!matrix.IsIdentity)command.Append(MatrixValues(matrix)).Append(" cm\n");
        var clip=VisualTreeHelper.GetClip(visual);
        if(clip!=null)command.Append(PathData(clip)).Append("W* n\n");
        Draw(sheet,VisualTreeHelper.GetDrawing(visual));
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(visual);i++){
            var child=VisualTreeHelper.GetChild(visual,i) as Visual;
            if(child!=null)Visual(sheet,child);
        }
        command.Append("Q\n");
    }

    internal void Text(BookPdf.Sheet sheet,string text,Typeface face,double size,double x,double y,double width,TextAlignment alignment=TextAlignment.Left){
        if(String.IsNullOrEmpty(text))return;
        var type=new FormattedText(text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,face,size,Brushes.Black,1){
            MaxTextWidth=Math.Max(1,width),MaxLineCount=1,Trimming=TextTrimming.CharacterEllipsis,TextAlignment=alignment
        };
        var layer=new DrawingGroup();
        using(var render=layer.Open())render.DrawText(type,new Point(x,y));
        Draw(sheet,layer);
    }
}

internal sealed class VectorBookComposer {
    static readonly XNamespace W="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    static readonly XNamespace A="http://schemas.openxmlformats.org/drawingml/2006/main";
    static readonly XNamespace WP="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    static readonly XNamespace R="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    readonly BookPdf pdf;
    readonly PdfWpfDrawing drawing;
    readonly D book;
    readonly PdfPublication edition;
    readonly double width,height,left,top,right,bottom,bodyWidth,bodyHeight,bleed;
    readonly BookPage geometry;
    readonly BookInterior style;
    readonly Typeface serif=new Typeface("Georgia");
    readonly Typeface sans=new Typeface("Segoe UI");
    Dictionary<string,BitmapSource> images;
    int bodyNumber;
    static double Dip(double mm){return mm*96/25.4;}
    static double Twips(XElement item,string attribute,double fallback=0){
        double value;
        return item!=null&&Double.TryParse((string)item.Attribute(W+attribute),NumberStyles.Float,CultureInfo.InvariantCulture,out value)?
            value/15:fallback;
    }
    static string Val(XElement item){return item==null?"":(string)item.Attribute(W+"val")??"";}
    static SolidColorBrush ColorBrush(string value){
        int palette;
        if(value==null||value.Length!=6||!Int32.TryParse(value,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out palette))return null;
        return new SolidColorBrush(Color.FromRgb((byte)(palette>>16),(byte)(palette>>8),(byte)palette));
    }

    internal VectorBookComposer(Stream file,D book,PdfPublication edition){
        this.book=book;this.edition=edition;style=BookInterior.Get(book);
        var size=new BookPage(book);
        geometry=size;width=Dip(size.Width);height=Dip(size.Height);bleed=Dip(edition.Bleed);
        left=Dip(size.Left);top=Dip(size.Top);right=Dip(size.Right);bottom=Dip(size.Bottom);
        bodyWidth=Dip(size.ContentWidth);bodyHeight=Dip(size.ContentHeight);
        pdf=new BookPdf(file,size.Width,size.Height,edition.Title,edition.Bleed,edition.Author);
        drawing=new PdfWpfDrawing(pdf);
    }

    FlowDocument Document(){
        var doc=new FlowDocument{
            PageWidth=width,PageHeight=height,ColumnWidth=bodyWidth,ColumnGap=0,
            PagePadding=new Thickness(left,top,right,bottom),FontFamily=new FontFamily("Georgia"),FontSize=17.3333,
            Foreground=Brushes.Black,IsColumnWidthFlexible=false,IsHyphenationEnabled=false
        };
        doc.Language=System.Windows.Markup.XmlLanguage.GetLanguage(Locale.Code);
        return doc;
    }

    Paragraph Header(string text,double size,bool center){
        return new Paragraph(new Run(text)){FontSize=size,FontWeight=FontWeights.Bold,
            TextAlignment=center?TextAlignment.Center:TextAlignment.Left,KeepWithNext=true,Margin=new Thickness(0,0,0,15)};
    }

    Paragraph ParagraphFrom(XElement node,bool inCell=false,double cellWidth=0){
        var paragraph=new Paragraph{Margin=new Thickness(0),LineStackingStrategy=LineStackingStrategy.MaxHeight};
        var layout=node.Element(W+"pPr");
        if(layout!=null){
            string align=Val(layout.Element(W+"jc"));
            paragraph.TextAlignment=align=="center"?TextAlignment.Center:align=="right"?TextAlignment.Right:align=="both"?TextAlignment.Justify:TextAlignment.Left;
            var spacing=layout.Element(W+"spacing");
            var indent=layout.Element(W+"ind");
            double max=(inCell?cellWidth:bodyWidth)/2;
            paragraph.Margin=new Thickness(Math.Min(max,Math.Max(0,Twips(indent,"left"))),
                Math.Max(0,Twips(spacing,"before")),Math.Min(max,Math.Max(0,Twips(indent,"right"))),Math.Max(0,Twips(spacing,"after")));
            paragraph.TextIndent=Math.Max(-max,Math.Min(max,Twips(indent,"firstLine")-Twips(indent,"hanging")));
            double absolute=Twips(spacing,"line");string rule=spacing==null?"":(string)spacing.Attribute(W+"lineRule")??"";
            if(absolute>0&&rule!="auto")paragraph.LineHeight=absolute;
            if(!inCell&&layout.Element(W+"pageBreakBefore")!=null)paragraph.BreakPageBefore=true;
            if(layout.Element(W+"numPr")!=null)paragraph.Inlines.Add(new Run("•  "));
        }
        double largest=0;
        foreach(var run in node.Elements(W+"r")){
            var props=run.Element(W+"rPr");
            foreach(var part in run.Elements()){
                if(part.Name==W+"rPr")continue;
                if(part.Name==W+"br"){paragraph.Inlines.Add(new LineBreak());continue;}
                if(part.Name==W+"drawing"){AddImage(paragraph,part,inCell?cellWidth:bodyWidth);continue;}
                string value=part.Name==W+"footnoteReference"?"["+((string)part.Attribute(W+"id"))+"]":
                    part.Name==W+"t"?part.Value:part.Name==W+"tab"?"\t":"";
                if(value=="")continue;
                var content=new Run(value);
                if(props!=null){
                    var font=props.Element(W+"rFonts");
                    string family=font==null?"":(string)font.Attribute(W+"ascii")??"";
                    if(family!=""&&!family.Contains("#")&&!family.Contains("/")&&!family.Contains(@"\"))content.FontFamily=new FontFamily(family);
                    double points;
                    if(Double.TryParse(Val(props.Element(W+"sz")),NumberStyles.Float,CultureInfo.InvariantCulture,out points))
                        content.FontSize=Math.Max(4,Math.Min(120,points*2/3));
                    if(props.Element(W+"b")!=null)content.FontWeight=FontWeights.Bold;
                    if(props.Element(W+"i")!=null)content.FontStyle=FontStyles.Italic;
                    bool underline=props.Element(W+"u")!=null,strike=props.Element(W+"strike")!=null;
                    if(underline||strike){
                        var decorations=new TextDecorationCollection();
                        if(underline)foreach(var mark in TextDecorations.Underline)decorations.Add(mark);
                        if(strike)foreach(var mark in TextDecorations.Strikethrough)decorations.Add(mark);
                        content.TextDecorations=decorations;
                    }
                    var ink=ColorBrush(Val(props.Element(W+"color")));
                    var shade=props.Element(W+"shd");
                    if(ink!=null)content.Foreground=ink;
                    if(shade!=null)content.Background=ColorBrush((string)shade.Attribute(W+"fill"));
                    if(Val(props.Element(W+"vertAlign"))=="superscript"){content.BaselineAlignment=BaselineAlignment.Superscript;content.FontSize*=.75;}
                }
                largest=Math.Max(largest,content.FontSize);
                paragraph.Inlines.Add(content);
            }
        }
        if(layout!=null){
            var spacing=layout.Element(W+"spacing");var value=Twips(spacing,"line");
            if(spacing!=null&&(string)spacing.Attribute(W+"lineRule")=="auto"&&Math.Abs(value-16)>1)
                paragraph.LineHeight=Math.Min(240,Math.Max(1,largest)*1.24*value/16);
        }
        return paragraph;
    }

    void AddImage(Paragraph paragraph,XElement item,double lineWidth){
        var part=item.Descendants(A+"blip").FirstOrDefault();var extent=item.Descendants(WP+"extent").FirstOrDefault();
        BitmapSource bitmap;
        string id=part==null?"":(string)part.Attribute(R+"embed")??"";
        if(extent==null||!images.TryGetValue(id,out bitmap))throw new InvalidDataException(Locale.T("No se pudo recuperar una ilustración del manuscrito."));
        double wide=Parse((string)extent.Attribute("cx"))/9525;double high=Parse((string)extent.Attribute("cy"))/9525;
        if(wide<=0||high<=0)return;
        double scale=Math.Min(1,Math.Min(lineWidth/wide,(bodyHeight-40)/high));
        var image=new System.Windows.Controls.Image{Source=bitmap,Width=wide*scale,Height=high*scale,Stretch=Stretch.Uniform};
        paragraph.Inlines.Add(new InlineUIContainer(image));
    }
    static double Parse(string value){
        double number;return Double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out number)?number:0;
    }
    Table TableFrom(XElement node){
        var table=new Table{CellSpacing=0,Margin=new Thickness(0,5,0,6)};
        var grid=node.Element(W+"tblGrid").Elements(W+"gridCol").Select(col=>Twips(col,"w")).ToArray();
        double ratio=Math.Min(1,(bodyWidth)/Math.Max(1,grid.Sum()));
        foreach(double col in grid)table.Columns.Add(new TableColumn{Width=new GridLength(col*ratio)});
        var rows=new TableRowGroup();table.RowGroups.Add(rows);
        foreach(var rowNode in node.Elements(W+"tr")){
            var row=new TableRow();rows.Rows.Add(row);int column=0;
            foreach(var cellNode in rowNode.Elements(W+"tc")){
                var property=cellNode.Element(W+"tcPr");
                int span=(int)Parse(property==null?"":Val(property.Element(W+"gridSpan")));
                span=Math.Max(1,span);
                var cell=new TableCell{ColumnSpan=span,BorderBrush=new SolidColorBrush(Color.FromRgb(170,178,187)),
                    BorderThickness=new Thickness(.5),Padding=new Thickness(6)};
                row.Cells.Add(cell);
                double cellWidth=Math.Max(1,grid.Skip(column).Take(span).Sum()*ratio-12);
                foreach(var para in cellNode.Elements(W+"p"))cell.Blocks.Add(ParagraphFrom(para,true,cellWidth));
                column+=span;
            }
        }
        return table;
    }

    DocumentPaginator Chapter(D chapter,WordFootnotes notes){
        int before=notes.Root.Elements(W+"footnote").Count();
        var body=new XElement(W+"body");var assets=new WordImages();
        RichDocument.Append(body,chapter,W,book,notes,assets);
        images=assets.Media().ToDictionary(asset=>asset.Id,asset=>Bitmap(asset.Content));
        var doc=Document();
        doc.Blocks.Add(Header(Model.Name(chapter),BookPage.HeadingSize(book,style==null?18:style.Heading)*4.0/3,book.ContainsKey("headingCentered")?Model.S(book,"headingCentered")=="1":style!=null&&style.Centered));
        foreach(var child in body.Elements()){
            if(child.Name==W+"p")doc.Blocks.Add(ParagraphFrom(child));
            else if(child.Name==W+"tbl")doc.Blocks.Add(TableFrom(child));
        }
        var endNotes=notes.Root.Elements(W+"footnote").Skip(before).Where(note=>Parse((string)note.Attribute(W+"id"))>0).ToArray();
        if(endNotes.Length>0){
            var title=Header(Locale.T("Notas del capítulo"),15,false);title.Margin=new Thickness(0,16,0,7);doc.Blocks.Add(title);
            foreach(var note in endNotes){
                bool first=true;
                foreach(var text in note.Elements(W+"p")){
                    var paragraph=ParagraphFrom(text);paragraph.FontSize=13.333;paragraph.Margin=new Thickness(0,0,0,5);
                    if(first){
                        var label=new Run((string)note.Attribute(W+"id")+". ");
                        if(paragraph.Inlines.FirstInline==null)paragraph.Inlines.Add(label);
                        else paragraph.Inlines.InsertBefore(paragraph.Inlines.FirstInline,label);
                        first=false;
                    }
                    doc.Blocks.Add(paragraph);
                }
            }
        }
        return Paginate(doc);
    }

    static DocumentPaginator Paginate(FlowDocument doc){
        var pages=((IDocumentPaginatorSource)doc).DocumentPaginator;
        pages.PageSize=new Size(doc.PageWidth,doc.PageHeight);
        pages.ComputePageCount();
        return pages;
    }
    internal static BitmapSource Bitmap(byte[] data){
        using(var source=new MemoryStream(data,false)){
            var bitmap=new BitmapImage();
            bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.StreamSource=source;bitmap.EndInit();bitmap.Freeze();
            return bitmap;
        }
    }

    BookPdf.Sheet Begin(){
        var sheet=new BookPdf.Sheet();
        sheet.Content.Append("q .75 0 0 -.75 ").Append(BookPdf.Number(bleed*.75)).Append(' ')
            .Append(BookPdf.Number((height+bleed)*.75)).Append(" cm\n");
        return sheet;
    }
    void End(BookPdf.Sheet page,string title=null){page.Content.Append("Q\n");pdf.AddPage(page,title);}
    void Cover(){
        var page=Begin();
        if(edition.CoverImage!=null){
            var img=edition.CoverImage;
            double scale=Math.Max((width+2*bleed)/img.PixelWidth,(height+2*bleed)/img.PixelHeight);
            double w=img.PixelWidth*scale,h=img.PixelHeight*scale;
            drawing.Image(page,img,new Rect((width-w)/2,(height-h)/2,w,h));
        }else{
            var doc=Document();
            var title=Header(edition.Title,42,true);title.Margin=new Thickness(0,height*.22,0,26);doc.Blocks.Add(title);
            if(edition.Author!="")doc.Blocks.Add(new Paragraph(new Run(edition.Author)){FontSize=20,TextAlignment=TextAlignment.Center});
            var pages=Paginate(doc);
            if(pages.PageCount>1)throw new InvalidDataException(Locale.T("El texto de portada no cabe en una página."));
            using(var cover=pages.GetPage(0))drawing.Visual(page,cover.Visual);
        }
        End(page);
    }
    void Preliminary(string title,string text,bool center){
        if(String.IsNullOrWhiteSpace(text))return;
        var doc=Document();doc.Blocks.Add(Header(title,23,center));
        foreach(string value in text.Replace("\r\n","\n").Split('\n'))
            doc.Blocks.Add(new Paragraph(new Run(value)){TextAlignment=center?TextAlignment.Center:TextAlignment.Left,
                Margin=new Thickness(0,0,0,8)});
        var pages=Paginate(doc);
        for(int i=0;i<pages.PageCount;i++){
            var sheet=Begin();using(var page=pages.GetPage(i))drawing.Visual(sheet,page.Visual);End(sheet);
        }
    }

    void Contents(IList<D> chapters,int[] start){
        int i=0;
        while(i<chapters.Count){
            var sheet=Begin();
            double y=top;
            drawing.Text(sheet,Locale.T("Índice"),serif,26,left,y,bodyWidth);
            y+=46;
            while(i<chapters.Count&&y+24<=height-bottom){
                drawing.Text(sheet,Model.Name(chapters[i]),serif,15,left,y,bodyWidth-54);
                drawing.Text(sheet,geometry.Number(start[i]),sans,14,width-right-50,y,50,TextAlignment.Right);
                sheet.Link((left+bleed)*.75,(height+bleed-y-23)*.75,(width-right+bleed)*.75,(height+bleed-y)*.75,i);
                i++;y+=24;
            }
            End(sheet);
        }
    }

    static TextAlignment Align(string value){
        return value=="right"?TextAlignment.Right:value=="center"?TextAlignment.Center:TextAlignment.Left;
    }

    internal void Write(IList<D> chapters){
        if(edition.Cover)Cover();
        Preliminary(Locale.T("Créditos"),edition.Imprint,false);
        Preliminary(Locale.T("Dedicatoria"),edition.Dedication,true);
        int[] starts=new int[chapters.Count];
        if(edition.Contents){
            int next=1;var notes=new WordFootnotes(W);
            for(int i=0;i<chapters.Count;i++){starts[i]=next;next+=Chapter(chapters[i],notes).PageCount;}
            Contents(chapters,starts);
        }
        var finalNotes=new WordFootnotes(W);
        for(int i=0;i<chapters.Count;i++){
            if(edition.Contents&&starts[i]!=bodyNumber+1)throw new InvalidDataException(Locale.T("Cambió la paginación del índice. Vuelve a exportar."));
            var pages=Chapter(chapters[i],finalNotes);
            for(int j=0;j<pages.PageCount;j++){
                var sheet=Begin();
                var page=pages.GetPage(j);
                if(page==DocumentPage.Missing)throw new InvalidDataException(Locale.T("No se pudo componer una página del libro."));
                using(page)drawing.Visual(sheet,page.Visual);
                if(j==0&&sheet.Fonts.Count==0)
                    throw new InvalidDataException(Locale.T("La página de apertura del capítulo no contiene texto vectorial."));
                bodyNumber++;
                drawing.Text(sheet,BookPage.HeaderText(book),sans,11,left,(top-14)/2,bodyWidth,Align(geometry.HeaderAlign));
                drawing.Text(sheet,BookPage.FooterText(book,bodyNumber),sans,11,left,height-bottom+(bottom-14)/2,bodyWidth,Align(geometry.FooterAlign));
                End(sheet,j==0?Model.Name(chapters[i]):null);
            }
        }
        pdf.Finish();
    }
}

}
