"""Genera y verifica referencias DOCX sin utilizar el exportador de WORL-D."""
from argparse import ArgumentParser
from pathlib import Path
from subprocess import run
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from docx import Document
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Mm, Pt, RGBColor
from lxml import etree

ROOT = Path(__file__).resolve().parents[1]
W = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}"
PRE = "Comienzo del manuscrito de prueba."
POST = "Último párrafo — después de la tabla."
UNICODE = "Árbol 🜁 — «ξενία»"
ROWS = 76


def element(name, **attributes):
    result = OxmlElement("w:" + name)
    for attr, value in attributes.items():
        result.set(qn("w:" + attr), str(value))
    return result


def make(path, paper):
    document = Document()
    section = document.sections[0]
    width, height = (210, 297) if paper == "A4" else (148, 210)
    section.page_width, section.page_height = Mm(width), Mm(height)
    section.top_margin = section.bottom_margin = section.left_margin = section.right_margin = Mm(18)
    normal = document.styles["Normal"]
    normal.font.name, normal.font.size = "Times New Roman", Pt(12)
    normal.paragraph_format.space_after = Pt(4)
    for name in ("Heading 1", "Title", "Footer"):
        document.styles[name].font.name = "Times New Roman"
        document.styles[name].font.color.rgb = RGBColor.from_string("20252F")
    document.styles["Heading 1"].font.size = Pt(17)
    document.core_properties.title = "WORL-D · Referencia de tablas " + paper
    document.core_properties.subject = "Corpus de intercambio DOCX"
    document.add_heading("WORL-D · Tablas " + paper, level=1)
    document.add_paragraph(PRE)
    document.add_paragraph("La tabla cruza varios folios. Las celdas vacías y los saltos internos forman parte de la prueba.")
    table = document.add_table(rows=ROWS, cols=3)
    table.style = "Table Grid"
    table.autofit = False
    widths = (27, width - 36 - 54, 27)
    for column, mm in zip(table.columns, widths):
        column.width = Mm(mm)
    for i, row in enumerate(table.rows):
        row._tr.get_or_add_trPr().append(element("cantSplit"))
        for cell, mm in zip(row.cells, widths):
            cell.width = Mm(mm)
        if i == 0:
            row._tr.get_or_add_trPr().append(element("tblHeader"))
            for cell, label in zip(row.cells, ("Registro", "Texto de referencia", "Estado")):
                cell.paragraphs[0].add_run(label).bold = True
                cell._tc.get_or_add_tcPr().append(element("shd", val="clear", fill="E6EBF5"))
            continue
        row.cells[0].text = f"{i:02d}"
        if i % 7:
            if i == 1:
                run = row.cells[1].paragraphs[0].add_run(UNICODE)
                run.font.name = "Noto Sans Symbols"
            else:
                row.cells[1].text = f"Entrada {i:02d}. Río, sal y arena."
        if i % 11 == 0:
            row.cells[1].add_paragraph("Segundo párrafo de la celda.")
        if i % 3:
            row.cells[2].text = "Revisado" if i % 2 else "Pendiente"
    document.add_paragraph(POST)
    footer = section.footer.paragraphs[0]
    footer.alignment = 1
    footer.add_run("Página ")
    field = element("fldSimple", instr="PAGE")
    footer._p.append(field)
    document.save(path)


def project(path, sheet):
    with ZipFile(path) as package:
        body = etree.fromstring(package.read("word/document.xml"))
        body.append(etree.fromstring(package.read("word/styles.xml")))
    return sheet(body)


def verify(reference, sheet):
    mapped = project(reference, sheet)
    table = mapped.find("table")
    assert table is not None and table.get("complex") is None
    rows = table.findall("row")
    assert len(rows) == ROWS and all(len(row.findall("cell")) == 3 for row in rows)
    assert rows[1].findall("cell")[1].xpath("string(p/run/t)") == UNICODE
    assert not rows[7].findall("cell")[1].xpath("p/run/t")
    assert len(rows[11].findall("cell")[1].findall("p")) == 2
    assert mapped.xpath("/manuscript/p[last()]/run/t/text()") == [POST]
    assert len(table.findall("column")) == 3
    return mapped


def exercise(destination):
    sheet = etree.XSLT(etree.parse(str(ROOT / "src/import.xsl")), access_control=etree.XSLTAccessControl.DENY_ALL)
    for paper in ("A4", "A5"):
        reference = destination / f"WORL-D_Referencia_tablas_{paper}.docx"
        make(reference, paper)
        verify(reference, sheet)
        with TemporaryDirectory() as temp:
            scratch = Path(temp)
            out = scratch / "PDF"
            out.mkdir()
            office = ["soffice", "-env:UserInstallation=" + (scratch / "profile").as_uri(), "--headless"]
            run([*office, "--convert-to", "pdf", "--outdir", str(out), str(reference)], check=True, capture_output=True, timeout=60)
            pdf = out / reference.with_suffix(".pdf").name
            info = run(["pdfinfo", str(pdf)], check=True, capture_output=True, text=True).stdout
            pages = int(next(line.split()[1] for line in info.splitlines() if line.startswith("Pages:")))
            assert pages >= 2
            extract = run(["pdftotext", "-layout", str(pdf), "-"], check=True, capture_output=True, text=True).stdout
            assert PRE in extract and POST in extract
            run([*office, "--convert-to", "odt", "--outdir", str(scratch), str(reference)], check=True, capture_output=True, timeout=60)
            run([*office, "--convert-to", "docx", "--outdir", str(scratch), str(scratch / reference.with_suffix(".odt").name)],
                check=True, capture_output=True, timeout=60)
            verify(scratch / reference.name, sheet)
        print(f"OK · {paper}: {ROWS} filas, 3 columnas, {pages} páginas en LibreOffice, Unicode y celdas vacías tras reescritura.")
    with TemporaryDirectory() as temp:
        path = Path(temp) / "fuera-de-alcance.docx"
        document = Document()
        table = document.add_table(rows=2, cols=2)
        table.cell(0, 0).merge(table.cell(0, 1)).text = "Encabezado combinado"
        table.cell(1, 0).add_table(rows=1, cols=1).cell(0, 0).text = "Tabla interior"
        document.add_paragraph(POST)
        document.save(path)
        mapped = project(path, sheet)
        assert mapped.xpath("table/@complex") == ["1"]
        assert mapped.xpath("table/p/run/t/text()") == ["Encabezado combinado", "Tabla interior"]
        assert mapped.xpath("p/run/t/text()") == [POST]
    print("OK · Estructuras combinadas o anidadas identificadas para conversión a párrafos.")


if __name__ == "__main__":
    parser = ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path)
    args = parser.parse_args()
    if args.out:
        args.out.mkdir(parents=True, exist_ok=True)
        exercise(args.out.resolve())
    else:
        with TemporaryDirectory() as folder:
            exercise(Path(folder))
