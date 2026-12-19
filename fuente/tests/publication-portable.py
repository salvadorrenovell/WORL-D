"""Verify the publication serializers with independent XML and ZIP readers.

RichEdit is replaced by a fixture paragraph feeder. The Windows self-test
exercises the native extraction path and the Windows PDF composer.
"""
import argparse
import json
from pathlib import Path
import subprocess
import tempfile
from xml.etree import ElementTree as XML
from zipfile import ZipFile, ZIP_STORED

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--dotnet", type=Path, required=True)
parser.add_argument("--compiler", type=Path, required=True)
args = parser.parse_args()
runtime = next((args.dotnet.resolve().parent / "shared/Microsoft.NETCore.App").glob("8.*"))
src = Path(__file__).resolve().parents[1] / "src"


def between(file, start, end):
    return start + (src / file).read_text(encoding="utf-8").split(start, 1)[1].split(end, 1)[0]


epub = between("Epub.cs", "internal sealed class EpubZip", "internal static class ScreenplayBook")
screenplay = between("Epub.cs", "internal static class ScreenplayBook", "    internal static void Export(D[] chapters") + "}\n"
page = between("Editor.cs", "internal sealed class BookPage", "    internal static ContentAlignment ScreenAlign")
page += between("Editor.cs", "    public static int Twips", "internal class PaperText")
word = between("Model.cs", " public static void Docx(D d", "\ninternal static class Catalog")
imports = (src / "Epub.cs").read_text(encoding="utf-8").split("namespace WorldDesktop", 1)[0].replace("using System.Windows.Forms;\n", "")
fixtures = r"""
static class Locale {internal static string T(string value){return value;}}
static class Model {
    internal static string S(D item,string key){object value;return item!=null&&item.TryGetValue(key,out value)?Convert.ToString(value):"";}
    internal static string Name(D item){return S(item,"title");}
    internal static IEnumerable<D> Rows(D item,string key){return ((L)item[key]).Cast<D>();}
    internal static void Atomic(string dest,Action<string> action,bool backup){action(dest);}
"""
bridge = r"""
sealed class ManuscriptImage {internal byte[] Png;}
sealed class WordFootnotes {
    internal WordFootnotes(XNamespace w){Root=new XElement(w+"footnotes");}
    internal readonly XElement Root;
    internal bool Any{get{return false;}}
}
static class Footnotes {internal const string ContentType="",Relationship="";}
sealed class WordRevisions {internal WordRevisions(XNamespace w){}}
sealed class WordImages {
    internal sealed class Asset {internal string Id="",Path="";internal byte[] Content=new byte[0];}
    internal IEnumerable<Asset> Media(){return new Asset[0];}
    internal bool Any{get{return false;}}
    internal void Write(ZipArchive output){}
    internal string Relationships(){return "";}
}
static class WordStyles {
    internal static XElement Build(D book){return new XElement(Test.W+"styles");}
}
static class RichDocument {
    internal static XElement Numbering(XNamespace w){return new XElement(w+"numbering");}
    internal static void Append(XElement root,D chapter,XNamespace w,D book,WordFootnotes notes,WordImages images,WordRevisions revisions=null){
        foreach(var line in Model.S(chapter,"fixture").Split('\n'))root.Add(new XElement(w+"p",new XElement(w+"r",new XElement(w+"t",line))));
    }
}
static class Test {
    internal static readonly XNamespace W="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    static void Check(bool value,string label){if(!value)throw new Exception(label);}
    static void Main(string[] args){
        CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("es-ES");
        var first=new D{{"title","Río 🌒"},{"act","I"},{"fixture","INT. CASA - NOCHE\n@LÍA\n(en voz baja)\nÉcoute & こんにちは\n\n> CORTE A:\n! Acción"}};
        var hidden=new D{{"title","Fuera de la edición"},{"fixture","Omitir esta página"}};
        var last=new D{{"title","El final"},{"fixture","Fin & שלום"}};
        var book=new D{{"id",Guid.NewGuid().ToString()},{"name","Río"},{"chapters",new L{first,hidden,last}},{"marginMm",28}};
        var legacy=new BookPage(book);Check(legacy.Top==28&&legacy.Left==28&&legacy.Number(2)=="2","Legacy margins and numbering");
        book["paper"]="custom";book["paperWidthMm"]=156.5;book["paperHeightMm"]=234;
        book["marginTopMm"]=20;book["marginRightMm"]=17;book["marginBottomMm"]=24;book["marginLeftMm"]=29;
        book["pageHeader"]="Cabecera á";book["pageHeaderAlign"]="right";book["pageFooter"]="Pie";
        book["pageFooterAlign"]="left";book["pageFirstNumber"]=7;book["pageNumberFormat"]="lowerRoman";
        var layout=new BookPage(book);
        Check(layout.ContentWidth==110.5&&layout.ContentHeight==190&&BookPage.FooterText(book,2)=="Pie   ·   viii","Editorial geometry and folio");
        book["paperWidthMm"]=100;book["marginRightMm"]=45;book["marginLeftMm"]=45;
        var inconsistent=new BookPage(book);Check(inconsistent.ContentWidth>=50,"Protect usable area on invalid stored settings");
        book["paperWidthMm"]=156.5;book["marginRightMm"]=17;book["marginLeftMm"]=29;
        EpubBook.Export(book,new[]{last,first},Path.Combine(args[0],"novel.epub"),"Río & Mar","Autora","es-ES",null);
        EpubBook.Export(book,new[]{last,first},Path.Combine(args[0],"kindle.epub"),"Río & Mar","Autora","es-ES",null,true);
        var selected=new[]{Tuple.Create(Model.Name(first),Model.S(first,"fixture")),Tuple.Create(Model.Name(last),Model.S(last,"fixture"))};
        ScreenplayBook.Document("Río & Mar","Autora",selected,true).Save(Path.Combine(args[0],"script.fdx"));
        ScreenplayBook.Document("Río & Mar","Autora",selected,false).Save(Path.Combine(args[0],"prose.fdx"));
        book["chapters"]=new L{first,last};
        Model.Docx(book,Path.Combine(args[0],"book.docx"));
        var design=new D(book);design["headingPoints"]=23;design["headingCentered"]="1";
        Model.Docx(design,Path.Combine(args[0],"designed.docx"));
        EpubBook.Export(design,new[]{first,last},Path.Combine(args[0],"designed.epub"),"Libro","A","es",null);
        last["kind"]="Escena";book["sceneHead"]="Separador";book["separator"]="⁂";
        Model.Docx(book,Path.Combine(args[0],"scene.docx"));
        book["sceneHead"]="Sin título";Model.Docx(book,Path.Combine(args[0],"nohead.docx"));
    }
}
}
"""
# BookPage handles corrupt settings as well as validated dialog input. Small
# legacy pages must retain usable text area even when the legacy margin is large.
with tempfile.TemporaryDirectory() as work:
    temp = Path(work)
    code = temp / "Publication.cs"
    code.write_text(imports + "namespace WorldDesktop {\n" + epub + screenplay + page + fixtures + word + bridge, encoding="utf-8")
    assembly = temp / "Publication.dll"
    subprocess.run([str(args.dotnet), str(args.compiler), "-nologo", "-noconfig", "-nostdlib+",
        "-langversion:5", f"-out:{assembly}", f"-resource:{src / 'epub.xsl'},WorldEpub",
        *[f"-r:{path}" for path in runtime.glob("*.dll")], str(code)], check=True)
    (temp / "Publication.runtimeconfig.json").write_text(json.dumps({
        "runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":runtime.name}}}))
    subprocess.run([str(args.dotnet), str(assembly), str(temp)], check=True)
    opf = "{http://www.idpf.org/2007/opf}"
    ncx = "{http://www.daisy.org/z3986/2005/ncx/}"
    for filename in ("novel.epub", "kindle.epub"):
        with ZipFile(temp / filename) as zip:
            first = zip.infolist()[0]
            assert first.filename == "mimetype" and first.compress_type == ZIP_STORED
            assert zip.read("mimetype") == b"application/epub+zip" and zip.testzip() is None
            package = XML.fromstring(zip.read("EPUB/book.opf"))
            records = {item.attrib["id"]: item.attrib["href"] for item in package.findall(f"./{opf}manifest/{opf}item")}
            for path in records.values():
                assert "EPUB/" + path in zip.namelist()
            assert [row.attrib["idref"] for row in package.findall(f"./{opf}spine/{opf}itemref")] == ["c0001", "c0002"]
            assert "こんにちは" in zip.read("EPUB/" + records["c0001"]).decode()
            if filename == "kindle.epub":
                assert package.find(opf + "spine").attrib["toc"] == "ncx"
                navigation = XML.fromstring(zip.read("EPUB/" + records["ncx"]))
                assert [elem.attrib["src"] for elem in navigation.iter(ncx + "content")] == [records["c0001"], records["c0002"]]
            else:
                assert "ncx" not in records
    script = XML.parse(temp / "script.fdx").getroot()
    assert script.tag == "FinalDraft" and script.attrib["DocumentType"] == "Script"
    assert script.findtext("TitlePage/Content/Paragraph/Text") == "Río & Mar"
    assert [row.attrib["Type"] for row in script.findall("Content/Paragraph")] == [
        "Action", "Scene Heading", "Character", "Parenthetical", "Dialogue", "Transition", "Action", "Action", "Action"]
    assert script.findtext("Content/Paragraph[@Type='Dialogue']/Text") == "Écoute & こんにちは"
    prose = XML.parse(temp / "prose.fdx").getroot()
    assert all(row.attrib["Type"] == "Action" for row in prose.findall("Content/Paragraph"))
    assert prose.findtext("Content/Paragraph[3]/Text") == "@LÍA"
    with ZipFile(temp / "designed.docx") as archive:
        w = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}"
        header = XML.fromstring(archive.read("word/document.xml")).find(f".//{w}p")
        assert header.find(f".//{w}sz").attrib[w+"val"]=="46" and header.find(f".//{w}jc").attrib[w+"val"]=="center"
    with ZipFile(temp / "designed.epub") as archive:
        assert any(b"1.92em;text-align:center" in archive.read(n) for n in archive.namelist() if n.endswith(".css"))
    print("OK designer DOCX and EPUB heading size and alignment")
    with ZipFile(temp / "book.docx") as zip:
        w = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}"
        section = XML.fromstring(zip.read("word/document.xml")).find(f".//{w}sectPr")
        for side, mm in {"top":20,"right":17,"bottom":24,"left":29}.items():
            assert int(section.find(w + "pgMar").attrib[w + side]) == round(mm * 1440 / 25.4)
        assert int(section.find(w + "pgSz").attrib[w + "w"]) == round(156.5 * 1440 / 25.4)
        assert section.find(w + "pgNumType").attrib == {w + "start":"7", w + "fmt":"lowerRoman"}
        header, footer = (XML.fromstring(zip.read(f"word/{part}1.xml")) for part in ("header","footer"))
        assert header.find(f".//{w}jc").attrib[w + "val"] == "right"
        assert footer.find(f".//{w}jc").attrib[w + "val"] == "left"
        assert footer.find(f".//{w}fldSimple/{w}r/{w}t").text == "vii"
    for name in ("scene","nohead"):
        with ZipFile(temp / (name+".docx")) as archive:
            root=XML.fromstring(archive.read("word/document.xml"))
            strings=[item.text for item in root.iter(w+"t")]
            assert "Fin & שלום" in strings and "El final" not in strings
            assert ("⁂" in strings)==(name=="scene")
            assert not list(root.iter(w+"pageBreakBefore"))
print("OK: DOCX sin títulos internos de escena, con y sin separador.")
print("OK: DOCX con geometría independiente, EPUB estándar y Kindle con NCX, FDX con grupos de guion y prosa Unicode.")
