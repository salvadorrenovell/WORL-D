using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Xsl;
using D=System.Collections.Generic.Dictionary<string,object>;
using L=System.Collections.Generic.List<object>;

namespace WorldDesktop {
internal sealed class EpubZip : IDisposable {
    sealed class Part {
        internal byte[] Name;
        internal uint Crc,Size,Packed,Offset;
        internal ushort Method;
    }

    static readonly uint[] CrcTable=BuildTable();
    readonly Stream stream;
    readonly BinaryWriter writer;
    readonly List<Part> entries=new List<Part>();
    readonly HashSet<string> paths=new HashSet<string>(StringComparer.Ordinal);

    internal EpubZip(Stream output){
        stream=output;writer=new BinaryWriter(output,Encoding.ASCII,true);
        Add("mimetype",Encoding.ASCII.GetBytes("application/epub+zip"),false);
    }
    static uint[] BuildTable(){
        var table=new uint[256];
        for(int i=0;i<table.Length;i++){
            uint crc=(uint)i;
            for(int bit=0;bit<8;bit++)crc=(crc&1)!=0?0xedb88320u^(crc>>1):crc>>1;
            table[i]=crc;
        }
        return table;
    }
    static uint Checksum(byte[] bytes){
        uint crc=0xffffffff;
        foreach(byte value in bytes)crc=CrcTable[(int)((crc^value)&255)]^(crc>>8);
        return crc^0xffffffff;
    }
    internal void Add(string name,byte[] content,bool compress=true){
        if(entries.Count>=UInt16.MaxValue-1||!paths.Add(name))throw new InvalidDataException(Locale.T("El EPUB supera el número de recursos admitido."));
        var part=new Part{Name=Encoding.ASCII.GetBytes(name),Offset=checked((uint)stream.Position),
            Size=(uint)content.Length,Crc=Checksum(content)};
        byte[] packed=content;
        if(compress&&content.Length>0){
            using(var target=new MemoryStream()){
                using(var deflate=new DeflateStream(target,CompressionLevel.Optimal,true))
                    deflate.Write(content,0,content.Length);
                if(target.Length<content.Length){packed=target.ToArray();part.Method=8;}
            }
        }
        part.Packed=(uint)packed.Length;
        writer.Write(0x04034b50u);
        WriteHeader(part);
        writer.Write(part.Name);writer.Write(packed);
        entries.Add(part);
    }
    void WriteHeader(Part part){
        writer.Write((ushort)20);writer.Write((ushort)0);writer.Write(part.Method);
        writer.Write((ushort)0);writer.Write((ushort)33);
        writer.Write(part.Crc);writer.Write(part.Packed);writer.Write(part.Size);
        writer.Write((ushort)part.Name.Length);writer.Write((ushort)0);
    }
    internal void Finish(){
        uint start=checked((uint)stream.Position);
        foreach(var part in entries){
            writer.Write(0x02014b50u);writer.Write((ushort)20);WriteHeader(part);
            writer.Write((ushort)0);writer.Write((ushort)0);writer.Write((ushort)0);
            writer.Write(0u);writer.Write(part.Offset);writer.Write(part.Name);
        }
        uint length=checked((uint)(stream.Position-start));
        writer.Write(0x06054b50u);writer.Write((ushort)0);writer.Write((ushort)0);
        writer.Write((ushort)entries.Count);writer.Write((ushort)entries.Count);
        writer.Write(length);writer.Write(start);writer.Write((ushort)0);writer.Flush();
    }
    public void Dispose(){writer.Dispose();}
}

internal static class EpubBook {
    static readonly XNamespace W="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    static readonly XNamespace A="http://schemas.openxmlformats.org/drawingml/2006/main";
    static readonly XNamespace R="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    static readonly XNamespace H="http://www.w3.org/1999/xhtml";
    static readonly XNamespace E="http://www.idpf.org/2007/ops";
    static readonly XNamespace O="http://www.idpf.org/2007/opf";
    static readonly XNamespace DC="http://purl.org/dc/elements/1.1/";
    static readonly XNamespace C="urn:oasis:names:tc:opendocument:xmlns:container";
    static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
    const string Style="body{font-family:serif;line-height:1.55;margin:5%}p{margin:.5em 0}.text{white-space:pre-wrap;tab-size:4}table{border-collapse:collapse;max-width:100%;margin:.8em 0}td{border:1px solid #8a929c;padding:.35em;vertical-align:top}tr{break-inside:avoid}.table-wrap{overflow:auto}"+
        "h1{line-height:1.2}.act{font-size:.85em}img{max-width:100%;height:auto}.cover{text-align:center}"+
        ".page-break{break-before:page;page-break-before:always}.notes{margin-top:2em}.notes aside{margin:1em 0;font-size:.92em}";

    internal static bool ValidLanguage(string language){
        return !String.IsNullOrEmpty(language)&&Regex.IsMatch(language,@"\A[A-Za-z]{1,8}(?:-[A-Za-z0-9]{1,8})*\z",RegexOptions.CultureInvariant);
    }
    static XslCompiledTransform Stylesheet(){
        var transform=new XslCompiledTransform();
        using(var stream=typeof(EpubBook).Assembly.GetManifestResourceStream("WorldEpub")){
            if(stream==null)throw new InvalidDataException(Locale.T("No se encontró la plantilla de exportación EPUB."));
            using(var xml=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null}))
                transform.Load(xml,new XsltSettings(false,false),null);
        }
        return transform;
    }
    static byte[] Xml(XElement root){return Utf8.GetBytes(root.ToString(SaveOptions.DisableFormatting));}
    static XElement Page(string language,string title,string sheet,XElement body){
        return new XElement(H+"html",new XAttribute(XNamespace.Xmlns+"epub",E.NamespaceName),new XAttribute("lang",language),
            new XAttribute(XNamespace.Xml+"lang",language),new XElement(H+"head",new XElement(H+"title",title),
                new XElement(H+"link",new XAttribute("rel","stylesheet"),new XAttribute("href",sheet))),new XElement(H+"body",body));
    }
    static XElement Item(string id,string href,string type,string properties=""){
        var item=new XElement(O+"item",new XAttribute("id",id),new XAttribute("href",href),new XAttribute("media-type",type));
        if(properties!="")item.Add(new XAttribute("properties",properties));
        return item;
    }
    static string Identifier(D book){
        Guid guid;
        return Guid.TryParse(Model.S(book,"id"),out guid)?"urn:uuid:"+guid.ToString("D"):"urn:uuid:"+Guid.NewGuid().ToString("D");
    }
    static string Label(bool es,string spanish,string other){return es?spanish:other;}
    static byte[] Chapter(XslCompiledTransform transform,XElement input){
        using(var result=new MemoryStream()){
            var settings=transform.OutputSettings.Clone();settings.Encoding=Utf8;
            using(var reader=input.CreateReader())
            using(var writer=XmlWriter.Create(result,settings))transform.Transform(reader,null,writer);
            return result.ToArray();
        }
    }
    static IEnumerable<XElement> Paragraphs(XElement source){
        XElement list=null;
        foreach(var paragraph in source.Elements()){
            if(paragraph.Element(W+"pPr")!=null&&paragraph.Element(W+"pPr").Element(W+"numPr")!=null){
                if(list==null)list=new XElement("bullet-list");
                list.Add(new XElement(paragraph));continue;
            }
            if(list!=null){yield return list;list=null;}
            yield return new XElement(paragraph);
        }
        if(list!=null)yield return list;
    }

    internal static void Export(D book,IEnumerable<D> selected,string destination,string title,string author,string language,ManuscriptImage cover,bool kindle=false){
        if(String.IsNullOrWhiteSpace(title)||!ValidLanguage(language))
            throw new InvalidDataException(Locale.T("El EPUB requiere un título y un código de idioma válido."));
        var selection=new HashSet<D>(selected);
        var chapters=Model.Rows(book,"chapters").Where(selection.Contains).ToArray();
        if(chapters.Length==0||chapters.Length!=selection.Count)throw new InvalidDataException(Locale.T("Selecciona al menos un capítulo disponible."));
        var transform=Stylesheet();
        bool spanish=language.Equals("es",StringComparison.OrdinalIgnoreCase)||language.StartsWith("es-",StringComparison.OrdinalIgnoreCase);
        string toc=Label(spanish,"Índice","Contents");
        var list=new XElement(H+"ol");
        var manifest=new XElement(O+"manifest",Item("nav","nav.xhtml","application/xhtml+xml","nav"),Item("style","book.css","text/css"));
        var spine=new XElement(O+"spine");
        XNamespace ncx="http://www.daisy.org/z3986/2005/ncx/";
        var navMap=new XElement(ncx+"navMap");
        if(kindle){
            manifest.Add(Item("ncx","toc.ncx","application/x-dtbncx+xml"));
            spine.SetAttributeValue("toc","ncx");
        }
        var images=new WordImages();
        var notes=new WordFootnotes(W);
        var nextNote=notes.Root.Elements().LastOrDefault();
        string identifier=Identifier(book);
        string modified=DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture);

        Model.Atomic(destination,temp=>{
            using(var file=File.Create(temp))
            using(var archive=new EpubZip(file)){
                archive.Add("META-INF/container.xml",Xml(new XElement(C+"container",new XAttribute("version","1.0"),
                    new XElement(C+"rootfiles",new XElement(C+"rootfile",new XAttribute("full-path","EPUB/book.opf"),
                        new XAttribute("media-type","application/oebps-package+xml"))))));
                string css=Style;
                if(book.ContainsKey("headingPoints"))css+="h1{font-size:"+(BookPage.HeadingSize(book,18)/12.0).ToString("0.##",CultureInfo.InvariantCulture)+
                    "em;text-align:"+(Model.S(book,"headingCentered")=="1"?"center":"left")+"}";
                archive.Add("EPUB/book.css",Utf8.GetBytes(css));
                if(cover!=null){
                    manifest.Add(Item("cover-image","media/cover.png","image/png","cover-image"),Item("cover","cover.xhtml","application/xhtml+xml"));
                    spine.Add(new XElement(O+"itemref",new XAttribute("idref","cover")));
                    archive.Add("EPUB/media/cover.png",cover.Png,false);
                    archive.Add("EPUB/cover.xhtml",Xml(Page(language,title,"book.css",
                        new XElement(H+"section",new XAttribute(E+"type","cover"),new XAttribute("class","cover"),
                            new XElement(H+"img",new XAttribute("src","media/cover.png"),
                                new XAttribute("alt",Label(spanish,"Cubierta de ","Cover of ")+title))))));
                }
                for(int i=0;i<chapters.Length;i++){
                    var chapter=chapters[i];string id="c"+(i+1).ToString("D4",CultureInfo.InvariantCulture);
                    string path="text/"+id+".xhtml",name=Model.Name(chapter),act=Model.S(chapter,"act");
                    if(String.IsNullOrWhiteSpace(name))name=Label(spanish,"Capítulo ","Chapter ")+(i+1).ToString(CultureInfo.InvariantCulture);
                    var blocks=new XElement("blocks");
                    RichDocument.Append(blocks,chapter,W,book,notes,images);
                    var chapterNotes=(nextNote==null?notes.Root.Elements():nextNote.ElementsAfterSelf()).Where(note=>(string)note.Attribute(W+"type")==null).ToArray();
                    nextNote=notes.Root.Elements().LastOrDefault();
                    var input=new XElement("chapter",new XAttribute("title",name),new XAttribute("act",act),new XAttribute("lang",language),
                        new XAttribute("notesTitle",Label(spanish,"Notas","Notes")),new XAttribute("returnTitle",Label(spanish,"Volver al texto","Back to text")),
                        Paragraphs(blocks),chapterNotes.Select(note=>new XElement(note)));
                    var used=new HashSet<string>(blocks.Descendants(A+"blip").Select(blip=>(string)blip.Attribute(R+"embed")),StringComparer.Ordinal);
                    foreach(var asset in images.Media().Where(asset=>used.Contains(asset.Id)))
                        input.Add(new XElement("media",new XAttribute("id",asset.Id),new XAttribute("href",asset.Path)));
                    archive.Add("EPUB/"+path,Chapter(transform,input));
                    manifest.Add(Item(id,path,"application/xhtml+xml"));
                    spine.Add(new XElement(O+"itemref",new XAttribute("idref",id)));
                    string label=act==""?name:act+" · "+name;
                    list.Add(new XElement(H+"li",new XElement(H+"a",new XAttribute("href",path),label)));
                    if(kindle)navMap.Add(new XElement(ncx+"navPoint",new XAttribute("id",id),new XAttribute("playOrder",i+1),
                        new XElement(ncx+"navLabel",new XElement(ncx+"text",label)),new XElement(ncx+"content",new XAttribute("src",path))));
                }
                foreach(var asset in images.Media()){
                    manifest.Add(Item(asset.Id,asset.Path,"image/png"));
                    archive.Add("EPUB/"+asset.Path,asset.Content,false);
                }
                archive.Add("EPUB/nav.xhtml",Xml(Page(language,toc,"book.css",new XElement(H+"nav",new XAttribute(E+"type","toc"),
                    new XAttribute("id","toc"),new XElement(H+"h1",toc),list))));
                var metadata=new XElement(O+"metadata",new XAttribute(XNamespace.Xmlns+"dc",DC.NamespaceName),
                    new XElement(DC+"identifier",new XAttribute("id","publication"),identifier),
                    new XElement(DC+"title",title),new XElement(DC+"language",language),
                    new XElement(O+"meta",new XAttribute("property","dcterms:modified"),modified));
                if(!String.IsNullOrWhiteSpace(author))metadata.Add(new XElement(DC+"creator",author));
                if(kindle&&cover!=null)metadata.Add(new XElement(O+"meta",new XAttribute("name","cover"),new XAttribute("content","cover-image")));
                if(kindle)archive.Add("EPUB/toc.ncx",Xml(new XElement(ncx+"ncx",new XAttribute("version","2005-1"),
                    new XAttribute(XNamespace.Xml+"lang",language),
                    new XElement(ncx+"head",new XElement(ncx+"meta",new XAttribute("name","dtb:uid"),new XAttribute("content",identifier)),
                        new XElement(ncx+"meta",new XAttribute("name","dtb:depth"),new XAttribute("content","1")),
                        new XElement(ncx+"meta",new XAttribute("name","dtb:totalPageCount"),new XAttribute("content","0")),
                        new XElement(ncx+"meta",new XAttribute("name","dtb:maxPageNumber"),new XAttribute("content","0"))),
                    new XElement(ncx+"docTitle",new XElement(ncx+"text",title)),navMap)));
                archive.Add("EPUB/book.opf",Xml(new XElement(O+"package",new XAttribute("version","3.0"),
                    new XAttribute("unique-identifier","publication"),new XAttribute(XNamespace.Xml+"lang",language),metadata,manifest,spine)));
                archive.Finish();
            }
        },false);
    }
}

internal static class ScreenplayBook {
    static readonly Regex Scene=new Regex(@"^(?:INT\./EXT\.|EXT\./INT\.|INT/EXT\.|EXT/INT\.|INT\.|EXT\.|I/E\.)\s+\S",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

    static XElement Paragraph(string type,string value){
        return new XElement("Paragraph",new XAttribute("Type",type),new XElement("Text",value));
    }

    internal static void Append(XElement content,string prose,bool notation){
        bool dialogue=false;
        foreach(string original in Regex.Split(prose.Replace('\f','\n'),@"
|
|
")){
            string line=original.Trim();
            if(line==""&&notation){dialogue=false;continue;}
            string type="Action",value=original;
            if(notation){
                bool scene=Scene.IsMatch(line);
                if(scene||line.Length>1&&line[0]=='.'&&line[1]!='.'){
                    type="Scene Heading";value=scene?line:line.Substring(1).Trim();
                    dialogue=false;
                }else if(line.Length>1&&line[0]=='@'){
                    type="Character";value=line.Substring(1).Trim();dialogue=true;
                }else if(line.Length>1&&line[0]=='>'){
                    type="Transition";value=line.Substring(1).Trim();dialogue=false;
                }else if(line.Length>1&&line[0]=='!'){
                    value=line.Substring(1).TrimStart();dialogue=false;
                }else if(dialogue){
                    type=line.StartsWith("(",StringComparison.Ordinal)&&line.EndsWith(")",StringComparison.Ordinal)?"Parenthetical":"Dialogue";
                }
            }
            content.Add(Paragraph(type,value));
        }
    }

    internal static XDocument Document(string title,string author,IEnumerable<Tuple<string,string>> chapters,bool notation){
        var content=new XElement("Content");
        foreach(var chapter in chapters){
            if(!String.IsNullOrWhiteSpace(chapter.Item1))content.Add(Paragraph("Action",chapter.Item1));
            Append(content,chapter.Item2,notation);
        }
        if(!content.HasElements)content.Add(Paragraph("Action",""));
        var titlePage=new XElement("Content",new XElement("Paragraph",new XAttribute("Alignment","Center"),new XElement("Text",title)));
        if(!String.IsNullOrWhiteSpace(author))titlePage.Add(new XElement("Paragraph",new XAttribute("Alignment","Center"),new XElement("Text",author)));
        return new XDocument(new XDeclaration("1.0","utf-8","no"),
            new XElement("FinalDraft",new XAttribute("DocumentType","Script"),new XAttribute("Template","No"),new XAttribute("Version","3"),
                content,new XElement("TitlePage",titlePage)));
    }

    internal static void Export(D[] chapters,string destination,string title,string author,bool notation){
        var paragraphs=new List<Tuple<string,string>>();
        using(var reader=new RichTextBox{MaxLength=Int32.MaxValue,DetectUrls=false}){
            foreach(var chapter in chapters){
                RichDocument.LoadChapter(reader,chapter);
                string prose=ManuscriptTables.Plain(ImagePositions.Text(reader)).Replace(ManuscriptImage.Marker.ToString(),"");
                paragraphs.Add(Tuple.Create(Model.Name(chapter),prose));
            }
        }
        var document=Document(title,author,paragraphs,notation);
        Model.Atomic(destination,temp=>{
            using(var output=XmlWriter.Create(temp,new XmlWriterSettings{Encoding=new UTF8Encoding(false),Indent=true}))
                document.Save(output);
        },false);
    }
}

internal partial class Studio {
    void CompileBook(){
        Sync();var chapters=PublicationNodes(book);
        if(chapters.Length==0){MessageBox.Show(this,Locale.T("Añade un capítulo para exportar la novela."),Locale.T("Compilar libro"));return;}
        D[] selected=chapters;int output;
        using(var form=new AtlasWindow(Locale.T("Compilar libro"),Locale.T("Continuar"))){
            var page=form.Section("Formato de salida");
            var formats=new[]{"Word (.docx)","PDF (.pdf)","EPUB (.epub)","Kindle (.epub)","Final Draft (.fdx)"};
            var hints=new[]{
                "Documento editable. Usa la configuración de papel, cabecera, pie y numeración del manuscrito.",
                "Páginas de tamaño fijo con texto vectorial. Permite añadir portada, preliminares, índice y sangrado.",
                "Libro electrónico adaptable. El lector controla la tipografía y la paginación.",
                "EPUB adaptable para Kindle con índice de navegación adicional. Compatible como archivo de entrada en KDP.",
                "Guion editable. La prosa se exporta como acción. Puedes activar la interpretación de marcas de guion."
            };
            var format=AtlasUi.Choice(formats,formats[0],false);AtlasUi.Field(page,"Formato de salida",format);
            var hint=new Label{AutoSize=true,ForeColor=Surface.Muted};AtlasUi.Add(page,hint);
            var summary=new Label{AutoSize=true,ForeColor=Surface.Ink,UseMnemonic=false};AtlasUi.Add(page,summary);
            var edit=Surface.Button("Configurar página del libro…",()=>Safe(()=>EditPageSetup(form)));
            AtlasUi.Add(page,edit);
            Action describe=()=>{
                int index=format.SelectedIndex;hint.Text=Locale.T(hints[index]);
                bool fixedPage=index<2;summary.Visible=edit.Visible=fixedPage;
                if(fixedPage){
                    var geometry=new BookPage(book);
                    summary.Text=String.Format(CultureInfo.CurrentCulture,"{0} · {1:0.##} × {2:0.##} mm",Locale.T(geometry.PaperLabel),geometry.Width,geometry.Height);
                }
            };
            edit.Click+=(sender,args)=>describe();format.SelectedIndexChanged+=(sender,args)=>describe();describe();
            var scope=form.Section("Capítulos en orden del relato");
            var options=new LinkChoices(scope,chapters,chapters.Select(item=>(object)S(item,"id")).ToList(),"capítulos",()=>form.Feedback.Text="");
            var buttons=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Top,WrapContents=true,Margin=new Padding(0,8,0,0)};
            buttons.Controls.Add(Surface.Button("Marcar todos",()=>options.SetAll(true)));
            buttons.Controls.Add(Surface.Button("Desmarcar todos",()=>options.SetAll(false)));
            AtlasUi.Add(scope,buttons);
            form.Commit=()=>{
                var ids=new HashSet<string>(options.Result(new L()).Cast<string>(),StringComparer.Ordinal);
                selected=chapters.Where(item=>ids.Contains(S(item,"id"))).ToArray();
                if(selected.Length>0)return true;
                form.SelectPage(1);form.Feedback.Text=Locale.T("Marca al menos un capítulo.");return false;
            };
            form.SelectPage(0);
            if(form.ShowDialog(this)!=DialogResult.OK)return;output=format.SelectedIndex;
        }
        var included=new HashSet<string>(selected.Select(Draft.Id));
        if(saga!=null)foreach(var other in saga.Books.TakeWhile(x=>x!=book))included.UnionWith(PublicationNodes(other).Select(Draft.Id));
        var activeIds=new HashSet<string>(selected.Select(Draft.Id));
        var documents=AllChapters().ToList();
        var issues=Draft.CheckOrder(documents,included).Concat(Draft.World(documents,Model.Rows(book,"entries"),included).Issues).Where(x=>activeIds.Contains(Draft.Id(x.Scene))).ToList();
        if(issues.Count>0&&MessageBox.Show(this,String.Join("\n",issues.Take(6).Select(i=>i.Describe(ChapterLabel)))+
            "\n\n"+Locale.T("¿Compilar pese a los avisos de continuidad?"),Locale.T("Dependencias")+" · "+issues.Count,
            MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        switch(output){
            case 0:ExportWordSelection(selected);break;
            case 1:ExportPdf(selected);break;
            case 2:ExportEpub(selected,false);break;
            case 3:ExportEpub(selected,true);break;
            case 4:ExportScreenplay(selected);break;
        }
    }

    void ExportScreenplay(D[] chapters){ExportScreenplay(chapters,book);}
    void ExportScreenplay(D[] chapters,D book){
        using(var form=new AtlasWindow(Locale.T("Exportar a Final Draft"),Locale.T("Elegir destino"))){
            var page=form.Section("Guion");
            var title=AtlasUi.TextField(Model.Name(book),false);title.MaxLength=250;AtlasUi.Field(page,"Título",title);
            var author=AtlasUi.TextField(S(book,"author"),false);author.MaxLength=250;AtlasUi.Field(page,"Autoría (opcional)",author);
            var syntax=new CheckBox{AutoSize=true,Text=Locale.T("Interpretar marcas de guion")};AtlasUi.Add(page,syntax);
            AtlasUi.Add(page,new Label{AutoSize=true,ForeColor=Surface.Muted,Text=
                Locale.T("INT. y EXT. abren escena. @ identifica al personaje. > indica transición. ! fuerza acción. Deja una línea vacía para cerrar el diálogo.")});
            AtlasUi.Add(page,new Label{AutoSize=true,ForeColor=Surface.Muted,Text=
                Locale.T("Las tablas pasan a texto. El guion conserva la prosa y omite imágenes, notas al pie y maquetación de libro.")});
            form.Commit=()=>{
                if(!String.IsNullOrWhiteSpace(title.Text))return true;
                title.Focus();form.Feedback.Text=Locale.T("Escribe un título para el libro.");return false;
            };
            form.SelectPage(0);
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            string destination=ChoosePath(true,"Guion Final Draft (*.fdx)|*.fdx","fdx");
            if(destination==null)return;
            ProtectProjectFiles(destination);
            ScreenplayBook.Export(chapters,destination,title.Text.Trim(),author.Text.Trim(),syntax.Checked);
        }
    }

    void ExportEpub(){ExportEpub(null,false);}
    void ExportEpub(D[] selection,bool kindle){if(book==null)return;Sync();ExportEpub(selection,kindle,book);}
    void ExportEpub(D[] selection,bool kindle,D book){
        var chapters=selection??PublicationNodes(book);
        if(chapters.Length==0){MessageBox.Show(this,Locale.T("Añade un capítulo para exportar la novela."),Locale.T("Exportar EPUB"));return;}
        using(var form=new AtlasWindow(Locale.T(kindle?"Exportar para Kindle":"Exportar EPUB"),Locale.T("Elegir destino"))){
            var page=form.Section("Publicación");
            AtlasUi.Add(page,new Label{AutoSize=true,ForeColor=Surface.Muted,Text=Locale.T("El texto del EPUB se adapta a la pantalla del lector.")});
            var title=AtlasUi.TextField(S(book,"name"),false);var author=AtlasUi.TextField(S(book,"author"),false);
            var language=AtlasUi.TextField(Locale.Code,false);
            AtlasUi.Field(page,"Título",title);AtlasUi.Field(page,"Autoría (opcional)",author);AtlasUi.Field(page,"Idioma del libro, por ejemplo es o es-ES",language);
            var label=AtlasUi.Title(Locale.T("Cubierta"),13);AtlasUi.Add(page,label);
            var coverName=new Label{Text=Locale.T("Sin cubierta"),AutoSize=true,UseMnemonic=false};AtlasUi.Add(page,coverName);
            ManuscriptImage cover=null;
            var pick=Surface.Button("Elegir imagen de cubierta…",()=>Safe(()=>{
                using(var dialog=new OpenFileDialog{Title=Locale.T("Cubierta del EPUB"),Filter="Imágenes PNG, JPEG y BMP|*.png;*.jpg;*.jpeg;*.bmp"}){
                    if(dialog.ShowDialog(form)!=DialogResult.OK)return;
                    using(var file=File.OpenRead(dialog.FileName)){
                        if(file.Length>ManuscriptImage.MaxBytes)throw new InvalidDataException(Locale.T("La cubierta supera el límite de 16 MiB."));
                        cover=ManuscriptImage.FromRaster(file);
                    }
                    coverName.Text=Path.GetFileName(dialog.FileName);
                }
            }));
            AtlasUi.Add(page,pick);
            AtlasUi.Add(page,Surface.Button("Quitar cubierta",()=>{cover=null;coverName.Text=Locale.T("Sin cubierta");}));
            var options=selection!=null?null:new LinkChoices(form.Section("Capítulos en orden del relato"),chapters,
                chapters.Select(chapter=>(object)S(chapter,"id")).ToList(),"capítulos",()=>form.Feedback.Text="");
            D[] selected=new D[0];
            form.Commit=()=>{
                if(String.IsNullOrWhiteSpace(title.Text)){form.SelectPage(0);title.Focus();form.Feedback.Text=Locale.T("Escribe el título del EPUB.");return false;}
                if(!EpubBook.ValidLanguage(language.Text.Trim())){
                    form.SelectPage(0);language.Focus();form.Feedback.Text=Locale.T("Introduce un código de idioma, por ejemplo es o es-ES.");return false;
                }
                selected=chapters;
                if(options!=null){
                    var ids=new HashSet<string>(options.Result(new L()).Cast<string>(),StringComparer.Ordinal);
                    selected=chapters.Where(chapter=>ids.Contains(S(chapter,"id"))).ToArray();
                }
                if(selected.Length>0)return true;
                form.SelectPage(1);form.Feedback.Text=Locale.T("Marca al menos un capítulo.");return false;
            };
            form.SelectPage(0);
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            string path=ChoosePath(true,"Libro electrónico EPUB (*.epub)|*.epub","epub");
            if(path==null)return;
            ProtectProjectFiles(path);
            if(Same(path))throw new InvalidDataException(Locale.T("Selecciona un destino distinto del proyecto."));
            try{
                UseWaitCursor=true;
                EpubBook.Export(book,selected,path,title.Text.Trim(),author.Text.Trim(),language.Text.Trim(),cover,kindle);
            }finally{UseWaitCursor=false;}
        }
    }
}
}
