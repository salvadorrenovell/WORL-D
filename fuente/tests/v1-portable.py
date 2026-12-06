"""Exercise the platform-independent portions of the production parser, PDF and review code."""
import argparse
import json
from pathlib import Path
import subprocess
import tempfile

from fontTools import subset
from fontTools.ttLib import TTFont
from pypdf import PdfReader

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--dotnet", type=Path, required=True)
parser.add_argument("--compiler", type=Path, required=True)
parser.add_argument("--out", type=Path, required=True)
parser.add_argument("--font", type=Path, default=Path("/usr/share/fonts/truetype/liberation/LiberationSerif-Regular.ttf"))
args = parser.parse_args()
out = args.out.resolve()
out.mkdir(parents=True, exist_ok=True)
src = Path(__file__).resolve().parents[1] / "src"
runtime = next((args.dotnet.resolve().parent / "shared/Microsoft.NETCore.App").glob("8.*"))

def tap(name, start, end):
    return (src/name).read_text(encoding="utf-8").split(start, 1)[1].split(end,1)[0]

imports = """using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;
using D=System.Collections.Generic.Dictionary<string,object>;
using L=System.Collections.Generic.List<object>;
"""
markdown = "internal static class MarkdownImport" + tap(
    "MarkdownImport.cs", "internal static class MarkdownImport", "internal partial class Studio")
pdf = (src/"PdfVector.cs").read_text(encoding="utf-8").split("namespace WorldDesktop {",1)[1].rstrip()[:-1]
pdf += "internal sealed class BookInterior" + tap("BookPdf.cs", "internal sealed class BookInterior", "internal partial class Studio")
page = "internal sealed class BookPage" + tap("Editor.cs", "internal sealed class BookPage", "internal class PaperText")
page = page.split("    internal static ContentAlignment ScreenAlign", 1)[0] + "    public static int Twips" + page.split("    public static int Twips", 1)[1]
proof = "internal static class Proofreading" + tap("Proofreading.cs", "internal static class Proofreading", "internal partial class Studio")
board = "internal static class StoryBoardSettings" + tap("StoryBoard.cs", "internal static class StoryBoardSettings", "internal sealed class StoryBoardSurface")
structure = "internal static class StoryStructure" + tap("StoryStructure.cs", "internal static class StoryStructure", "internal partial class Studio")
row = "internal static void RtfRow" + tap("Tables.cs", "internal static void RtfRow", "internal static string Fragment")
stubs = """
internal static class Locale {
    internal static string T(string value){return value;}
    internal static string F(string value,params object[] args){return String.Format(value,args);}
}
internal static class Model {
    internal static string S(D record,string key){object value;return record.TryGetValue(key,out value)?Convert.ToString(value):"";}
    internal static string Name(D record){return S(record,"name");}
    internal static D Chapter(string title,string part){return new D{{"title",title},{"act",part},{"id",Guid.NewGuid().ToString()}};}
}
internal static class ProjectStorage {internal static void CheckSize(D record){}}
internal static class Surface {internal static Color Dark{get{return Color.Black;}}}
internal sealed class StudioPalette {
    internal string Key="light";
    internal static readonly StudioPalette Current=new StudioPalette();
}
internal enum EdgeKind { Typed, Legacy, Field, Chapter, Event }
internal sealed class NarrativeEdge {
    internal string Id;internal EdgeKind Kind;
}
internal static class ManuscriptTables {
    const int Pad=90;
    internal const int MaxColumns=32,MaxRows=1000,MaxCells=16000;
"""
checks = r'''
internal static class Checks {
    static void Check(bool value,string label){if(!value)throw new Exception(label);}
    static void MustThrow(Action action){
        bool failed=false;
        try{action();}catch(InvalidDataException){failed=true;}
        Check(failed,"Se esperaba un error de validación.");
    }
    static void VectorLine(BookPdf.Sheet page,BookPdf.FontResource font,Dictionary<char,Tuple<int,int>> widths,string text,int y){
        page.Use(font);page.Content.Append("BT /"+font.Key+" 20 Tf 40 "+y+" Td <");
        foreach(char ch in text){var metrics=widths[ch];page.Content.Append(font.Encode(metrics.Item1,metrics.Item2,ch.ToString()));}
        page.Content.Append("> Tj ET\n");
    }
    static int Main(string[] args){
        string input="# Inicio\n\nRío **fuerte** *leve* \x60literal\x60 [ancla](https://example.invalid/a) ![dibujo](remoto.png)\n\n"+
            "> cita\n\n- uno\n- dos\n\n"+"\x60\x60\x60"+"\n# en código\n"+"\x60\x60\x60"+
            "\n\n| A | B |\n| --- | :---: |\n| 日本語 |  |\n\n# Fin\n\n{\\rtf} 🌙";
        var parsed=MarkdownImport.Parse(input,"Prueba",1,5000);
        Check(parsed.Count==2&&parsed[0].Title=="Inicio"&&parsed[1].Title=="Fin","División H1 y bloques protegidos.");
        var text=parsed[0].Rtf;
        Check(text.Contains(@"{\b fuerte}")&&text.Contains(@"{\i leve}")&&text.Contains(@"{\f1 literal}"),"Formato en línea.");
        Check(text.Contains(@"\trowd")&&text.Contains(@"\u26085?")&&text.Contains(@"\cell "),"Tabla editable y Unicode.");
        Check(text.Contains("ancla")&&text.Contains("example.invalid")&&text.Contains("dibujo")&&text.Contains("remoto.png"),"Importación local.");
        Check(parsed[1].Rtf.Contains(@"\{\\rtf\}")&&parsed[1].Rtf.Contains(@"\u-10180?\u-8423?"),"Escape de RTF y UTF-16.");
        Check(MarkdownImport.Parse("Uno\n===\nTexto\n\nDos\n===\nTexto","Base",1,6000).Count==2,"Encabezados Setext.");
        Check(MarkdownImport.Parse(input,"Base",0,6000).Count==1&&MarkdownImport.Parse("## Uno\n\nxx\n## Dos\n\nzz","Base",2,6000).Count==2,"Modos de importación.");
        Check(MarkdownImport.Parse("# C#\ntexto","Base",1,6000)[0].Title=="C#","El cierre ATX exige un espacio.");
        MustThrow(()=>MarkdownImport.Parse("A\0B","Base",1,6000));
        MustThrow(()=>MarkdownImport.Parse("  \n","Base",1,6000));
        foreach(int i in Enumerable.Range(0,8)){
            string proof=i<=4?"un un texto  breve":"いち。。二  句";
            var found=Proofreading.Review(proof,i,false,true,CancellationToken.None);
            Check(found.Issues.Count==2,"Reglas tipográficas del idioma "+i);
            Check(found.Issues.All(issue=>proof.Substring(issue.Start,issue.Length)==issue.Source),"Posiciones de revisión.");
        }
        var book=new D{{"name","Prueba"}};
        BookInterior.Choices[0].Apply(book);
        Check(BookInterior.Get(book).Key=="novel"&&Model.S(book,"paper")=="A5"&&Model.S(book,"pageHeader")=="","Plantilla A5.");
        BookInterior.Choices[2].Apply(book);
        Check(Model.S(book,"paper")=="A4"&&Model.S(book,"pageHeader")=="Prueba","Plantilla A4.");
        Check(StoryStructure.Create(1).Count==5&&StoryStructure.Create(0).All(c=>Model.S(c,"synopsis")!=""),"Estructura editable.");
        var edge=new NarrativeEdge{Id="typed",Kind=EdgeKind.Typed};
        StoryBoardSettings.StoreLocation(book,"chapter",new Point(-30,800));
        StoryBoardSettings.StoreColor(book,"kind/Typed",Color.Green);
        StoryBoardSettings.StoreColor(book,"typed",Color.Blue);
        Check(StoryBoardSettings.Location(book,"chapter")==new Point(14,800),"Casillas del corcho.");
        Check(StoryBoardSettings.ColorOf(book,edge).ToArgb()==Color.Blue.ToArgb(),"Color por enlace sobre color por tipo.");
        StoryBoardSettings.StoreColor(book,"typed",null);
        Check(StoryBoardSettings.ColorOf(book,edge).ToArgb()==Color.Green.ToArgb(),"Restablecer color de vínculo.");
        var view=StoryBoardView.Create("mapa",4,3,2,1,2,2,"Lugares","uno");
        StoryBoardSettings.SaveView(book,"Investigación",view);
        Check(StoryBoardSettings.Views(book).Single().Value==view,"Guardar vistas del corcho.");
        var catalog=Enumerable.Range(0,325).Select(i=>Model.Chapter(i.ToString(),"")).ToList();
        Check(StoryBoardView.Slice(catalog,3).Count==25&&Model.S(StoryBoardView.Slice(catalog,2)[0],"title")=="200","Paginación del corcho.");
        view["depth"]=3;Check(!StoryBoardView.Valid(view),"Validación de vistas persistidas.");view["depth"]=2;
        var widths=File.ReadAllLines(args[2]).Select(line=>line.Split(';')).ToDictionary(fields=>(char)Int32.Parse(fields[0]),
            fields=>Tuple.Create(Int32.Parse(fields[1]),Int32.Parse(fields[2])));
        using(var stream=File.Create(args[1])){
            var writer=new BookPdf(stream,152.4,228.6,"Libro · 日本語",3,"Autora");
            var font=writer.RegisterFont("TestFont",850,-250,used=>new BookPdf.EmbeddedFont(File.ReadAllBytes(args[0]),true));
            var index=new BookPdf.Sheet();
            VectorLine(index,font,widths,"Índice",645);
            index.Link(44,628,414,660,0);
            writer.AddPage(index);
            var first=new BookPdf.Sheet();
            VectorLine(first,font,widths,"Río y árbol — 6 × 9",645);
            writer.AddPage(first,"Inicio");
            var second=new BookPdf.Sheet();
            VectorLine(second,font,widths,"Capítulo final",645);
            int image=writer.AddImage(new byte[]{102,70,100,102,70,100},new byte[]{255,120},2,1);
            second.Images["Im"+image]=image;
            second.Content.Append("q 120 0 0 60 45 300 cm /Im"+image+" Do Q\n");
            writer.AddPage(second,"Final · हिन्दी");
            writer.Finish();
        }
        Console.WriteLine("OK: Markdown, PDF, plantillas, tipografía en ocho idiomas y persistencia de ajustes del corcho.");
        return 0;
    }
}
'''
with tempfile.TemporaryDirectory() as tmp:
    temp = Path(tmp)
    code = temp / "Test.cs"
    code.write_text(imports+markdown+pdf+page+proof+board+structure+stubs+row+"}\n"+checks,encoding="utf-8")
    assembly = temp / "Test.dll"
    subprocess.run([str(args.dotnet),str(args.compiler),"-nologo","-noconfig","-nostdlib+",
        "-langversion:5","-out:"+str(assembly),*[f"-r:{p}" for p in runtime.glob("*.dll")],str(code)],check=True)
    (temp/"Test.runtimeconfig.json").write_text(json.dumps({"runtimeOptions":{"tfm":"net8.0",
        "framework":{"name":"Microsoft.NETCore.App","version":runtime.name}}}))
    font_path=args.font.resolve()
    if not font_path.is_file():
        fallback=Path("/usr/share/fonts/truetype/liberation2")/font_path.name
        font_path=fallback.resolve()
    font=TTFont(font_path)
    cmap=font.getBestCmap()
    scale=1000/font["head"].unitsPerEm
    metrics=temp/"metrics.txt"
    metrics.write_text("\n".join(f"{ord(ch)};{font.getGlyphID(cmap[ord(ch)])};{round(font['hmtx'][cmap[ord(ch)]][0]*scale)}"
        for ch in sorted(set("ÍndiceRío y árbol — 6 × 9Capítulo final"))))
    edition=out/"motor-vectorial.pdf"
    used=set(map(ord,"ÍndiceRío y árbol — 6 × 9Capítulo final"))
    subsetter=subset.Subsetter(options=subset.Options(retain_gids=True))
    subsetter.populate(unicodes=used)
    subsetter.subset(font)
    subset_path=temp/"font.ttf"
    font.save(subset_path)
    job=edition
    subprocess.run([str(args.dotnet),str(assembly),str(subset_path),str(job),str(metrics)],check=True)

reader = PdfReader(job, strict=True)
assert len(reader.pages)==3 and reader.metadata.title=="Libro · 日本語"
assert [item.title for item in reader.outline]==["Inicio","Final · हिन्दी"]
assert [reader.get_destination_page_number(item) for item in reader.outline]==[1,2]
assert "Río y árbol — 6 × 9" in reader.pages[1].extract_text()
assert "Capítulo final" in reader.pages[2].extract_text()
assert reader.pages[0]["/Annots"][0].get_object()["/Dest"][0].idnum==reader.pages[1].indirect_reference.idnum
for sheet in reader.pages:
    assert abs(float(sheet.trimbox.width)-432)<.001
    assert abs(float(sheet.trimbox.height)-648)<.001
    assert abs(float(sheet.bleedbox.width)-(432+6*72/25.4))<.001
    assert abs(float(sheet.trimbox.left)-3*72/25.4)<.001
    for face in sheet["/Resources"]["/Font"].values():
        face=face.get_object()
        assert face["/Subtype"]=="/Type0" and face["/BaseFont"][7]=="+"
        assert face["/DescendantFonts"][0].get_object()["/FontDescriptor"]["/FontFile2"].get_data()[:4]==b"\0\x01\0\0"
        assert b"beginbfchar" in face["/ToUnicode"].get_data()
assert not reader.pages[1].images and len(reader.pages[2].images)==1
print("OK: texto extraíble, fuente TrueType incrustada, índice que enlaza capítulos y sangrado 6 × 9.")
