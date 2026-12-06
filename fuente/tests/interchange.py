"""Ejerce la transformación del producto con DOCX WordprocessingML y un escritor independiente."""
from pathlib import Path
from io import BytesIO
from PIL import Image
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from copy import deepcopy
from subprocess import run
from time import perf_counter
from docx import Document
from docx.enum.style import WD_STYLE_TYPE
from docx.enum.text import WD_BREAK
from docx.shared import Pt
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from lxml import etree as ET

ROOT=Path(__file__).resolve().parents[1]
W='{http://schemas.openxmlformats.org/wordprocessingml/2006/main}'
sheet=ET.XSLT(ET.parse(str(ROOT/'src/import.xsl')),access_control=ET.XSLTAccessControl.DENY_ALL)
epub=ET.XSLT(ET.parse(str(ROOT/'src/epub.xsl')),access_control=ET.XSLTAccessControl.DENY_ALL)
def scan(path):
    with ZipFile(path) as file:
        body=ET.fromstring(file.read('word/document.xml'))
        body.append(ET.fromstring(file.read('word/styles.xml')))
    return sheet(body)
with TemporaryDirectory() as tmp:
    base=Path(tmp)
    d=Document()
    style=d.styles.add_style('Carta',WD_STYLE_TYPE.PARAGRAPH)
    style.base_style=d.styles['Normal'];style.font.name='Georgia';style.font.italic=True
    d.add_heading('Capítulo primero',1)
    p=d.add_paragraph(style='Carta');p.add_run('Árbol 🜁 — «sí»').bold=True
    p.add_run().add_tab();p.add_run('Fin.').add_break();p.add_run('Otra línea.')
    d.add_paragraph('');d.add_paragraph('Dos  espacios.')
    d.save(base/'origen.docx')
    result=scan(base/'origen.docx')
    assert len(result.xpath('/manuscript/p'))==4
    named=result.xpath('/manuscript/styles/style[@name="Carta"]')
    assert len(named)==1 and named[0].findall(f'{W}rPr/{W}rFonts')[-1].get(W+'ascii')=='Georgia'
    para=result.xpath('/manuscript/p')[1]
    assert para.find(f'format/{W}rPr/{W}i') is not None
    assert para.find(f'run/format/{W}rPr/{W}b') is not None
    assert len(para.findall('run/tab'))==len(para.findall('run/br'))==1
    assert 'Árbol 🜁 — «sí»' in ''.join(para.itertext())
    assert result.xpath('string(/manuscript/p[last()]/run/t)')=='Dos  espacios.'
    for out,fmt in [('odt','odt'),('rescrito','docx')]:
        target=base/out;target.mkdir()
        source=base/'origen.docx' if fmt=='odt' else base/'odt/origen.odt'
        run(['soffice','-env:UserInstallation='+ (base/'lo').as_uri(),'--headless','--convert-to',fmt,'--outdir',str(target),str(source)],check=True,capture_output=True,timeout=60)
    result=scan(base/'rescrito/origen.docx')
    strings=''.join(result.xpath('//run/t/text()'))
    assert 'Árbol 🜁 — «sí»' in strings and 'Dos  espacios.' in strings
    print('OK · DOCX generado y DOCX reescrito por LibreOffice: texto, Unicode y espacios.')
    # Explicit page boundaries must stay distinguishable from ordinary line breaks.
    cuts=Document()
    p=cuts.add_paragraph()
    p.add_run('Antes').add_break(WD_BREAK.PAGE)
    p.add_run('Después').add_break(WD_BREAK.LINE)
    p.add_run('Misma página')
    cuts.add_paragraph('Página siguiente').paragraph_format.page_break_before=True
    cuts.save(base/'saltos.docx')
    mapped=scan(base/'saltos.docx')
    assert len(mapped.xpath('/manuscript/p/run/page-break'))==1
    assert len(mapped.xpath('/manuscript/p/run/br'))==1
    assert mapped.xpath('/manuscript/p/format/w:pPr/w:pageBreakBefore',namespaces={'w':W[1:-1]})
    assert mapped.xpath('//run/t/text()')==['Antes','Después','Misma página','Página siguiente']
    print('OK · DOCX: salto explícito en un tramo y salto antes de párrafo distinguidos del salto de línea.')
    notes=Document()
    annotated=notes.add_paragraph()
    annotated.add_run("río")
    mark=OxmlElement("w:footnoteReference");mark.set(qn("w:id"),"23")
    annotated.add_run()._r.append(mark)
    annotated.add_run(" azul")
    notes.save(base/'anclaje.docx')
    projected=scan(base/'anclaje.docx')
    assert projected.xpath("//run/footnote/@id")==["23"]
    assert projected.xpath("//run/t/text()")==["río"," azul"]
    print("OK · DOCX: referencia de nota al pie conservada entre los dos tramos de texto.")
    picture_doc=Document()
    illustrated=picture_doc.add_paragraph()
    with BytesIO() as bitmap:
        Image.new("RGB",(48,24),"red").save(bitmap,"PNG")
        bitmap.seek(0)
        illustrated.add_run("Antes ")
        illustrated.add_run().add_picture(bitmap,width=Pt(120))
        illustrated.add_run(" después.")
    picture_doc.save(base/'ilustracion.docx')
    transformed=scan(base/'ilustracion.docx')
    content=transformed.xpath("//p/run/*[not(self::format)]")
    assert [part.tag for part in content]==["t","image","t"]
    assert content[0].text=="Antes " and content[2].text==" después."
    assert content[1].get("cx")==str(120*12700) and content[1].get("cy")==str(60*12700)
    with ZipFile(base/'ilustracion.docx') as package:
        rel=ET.fromstring(package.read("word/_rels/document.xml.rels"))
        match=[part for part in rel if part.get("Id")==content[1].get("id")]
        assert len(match)==1 and package.read("word/"+match[0].get("Target")).startswith(b"\x89PNG")
        body=ET.fromstring(package.read("word/document.xml"))
        inline=body.find(".//{http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing}inline")
        wp="{http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing}"
        inline.tag=wp+"anchor"
        horizontal=ET.SubElement(inline,wp+"positionH",relativeFrom="page")
        ET.SubElement(horizontal,wp+"posOffset").text="914400"
        vertical=ET.SubElement(inline,wp+"positionV",relativeFrom="paragraph")
        ET.SubElement(vertical,wp+"align").text="top"
        ET.SubElement(inline,wp+"wrapSquare",wrapText="right")
        floating=sheet(body).xpath("//run/image/float")[0]
        assert floating.get("wrap")=="wrapSquare" and floating.get("side")=="right"
        assert floating.get("hfrom")=="page" and floating.get("x")=="914400"
        assert floating.get("vfrom")=="paragraph" and floating.get("valign")=="top"
        assert not sheet(body).xpath("//run/image-unavailable")
    print("OK · DOCX: imagen en línea, dimensiones, relación y posición entre dos tramos.")
    source=ET.fromstring(f"""
    <chapter lang="es" title="El río &amp; la isla" act="Parte II" notesTitle="Notas" returnTitle="Volver al texto"
        xmlns:w="{W[1:-1]}" xmlns:wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing"
        xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
        xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
        <w:p><w:pPr><w:pageBreakBefore/><w:jc w:val="both"/></w:pPr>
            <w:r><w:rPr><w:b/><w:i/><w:sz w:val="39"/></w:rPr><w:t>Árbol  🜁</w:t><w:tab/><w:t>mar</w:t><w:br/><w:t>luz</w:t></w:r>
            <w:r><w:footnoteReference w:id="7"/></w:r>
            <w:r><w:drawing><wp:inline><wp:extent cx="952500" cy="476250"/><wp:docPr name="Mapa"/>
                <a:graphic><a:blip r:embed="wdImage1"/></a:graphic></wp:inline></w:drawing></w:r>
            <w:r><w:t>final</w:t></w:r>
        </w:p>
        <bullet-list><w:p><w:r><w:t>Norte</w:t></w:r></w:p><w:p><w:r><w:t>Sur</w:t></w:r></w:p></bullet-list>
        <w:footnote w:id="7"><w:p><w:r><w:footnoteRef/></w:r><w:r><w:t> Nota de autor.</w:t></w:r></w:p></w:footnote>
        <media id="wdImage1" href="media/imagen-1.png"/>
    </chapter>""".encode())
    converted=epub(source)
    H='http://www.w3.org/1999/xhtml'
    ns={'h':H,'epub':'http://www.idpf.org/2007/ops'}
    assert converted.xpath('string(//h:h1)',namespaces=ns)=='El río & la isla'
    assert converted.xpath('//h:ul/h:li/h:span/text()',namespaces=ns)==['Norte','Sur']
    assert converted.xpath('string(//h:p[@class="page-break"]/@style)',namespaces=ns)=='text-align:justify;'
    assert converted.xpath('//h:span[contains(@style,"font-size:1.5em")]/text()',namespaces=ns)==['Árbol  🜁\tmar','luz']
    assert converted.xpath('//h:p/h:img/@src',namespaces=ns)==['../media/imagen-1.png']
    assert converted.xpath('//h:img/@width|//h:img/@height',namespaces=ns)==['100','50']
    assert converted.xpath('//h:p/h:img/following-sibling::h:span/text()',namespaces=ns)==['final']
    assert converted.xpath('//h:a[@epub:type="noteref" and @id="ref-7"]/@href',namespaces=ns)==['#note-7']
    assert converted.xpath('//h:aside[@id="note-7"]/h:p/h:a/@href',namespaces=ns)==['#ref-7']
    source.remove(source.find("media"))
    try:
        epub(source)
    except ET.XSLTApplyError:
        pass
    else:
        raise AssertionError("El EPUB omitió una ilustración sin advertirlo.")
    print("OK · EPUB: XHTML refluible, Unicode, estilos, listas, saltos, orden de imágenes y enlaces de ida y vuelta en las notas.")
    # Same transform on 150k words; 300 chapter headings, a large but bounded test.
    d=Document()
    for n in range(300):
        d.add_heading('Capítulo '+str(n+1),1)
        for k in range(10):d.add_paragraph(' '.join(['bosque']*50))
    d.save(base/'extenso.docx');start=perf_counter();r=scan(base/'extenso.docx')
    assert len(r.xpath('/manuscript/p'))==3300
    assert sum(t.count('bosque') for t in r.xpath('//run/t/text()'))==150000
    print(f'OK · 300 capítulos, 3.300 párrafos, 150.000 palabras. Lectura XML y transformación: {perf_counter()-start:.2f} s.')
