"""Verify offline localization coverage and .NET positional format arguments."""

import json
from pathlib import Path
import re
from string import Formatter


ROOT = Path(__file__).resolve().parents[1]
formatter = Formatter()


def distinct(pairs):
    result = {}
    for key, value in pairs:
        assert key not in result, key
        result[key] = value
    return result


catalog = json.loads((ROOT / "src/locales.json").read_text(encoding="utf-8"), object_pairs_hook=distinct)
for source, variants in catalog.items():
    assert source and len(variants) == 7 and all(text.strip() for text in variants), source

expected = {
    "Instalar WORL-D": (
        "Install WORL-D", "Installer WORL-D", "Installa WORL-D", "WORL-D इंस्टॉल करें",
        "WORL-D をインストール", "安装 WORL-D", "安裝 WORL-D",
    ),
    "Panel de proyecto": (
        "Project panel", "Panneau du projet", "Pannello del progetto", "प्रोजेक्ट पैनल",
        "プロジェクトパネル", "项目面板", "專案面板",
    ),
}
for source, variants in expected.items():
    assert tuple(catalog[source]) == variants, source

literal = re.compile(r'Locale\.(?P<call>[TF])\(\s*(?P<source>"(?:[^"\\]|\\.)*")')
literal_count = 0
for source_file in (ROOT / "src").glob("*.cs"):
    for match in literal.finditer(source_file.read_text(encoding="utf-8-sig")):
        key = json.loads(match["source"])
        if not key:
            continue
        assert key in catalog, (source_file.name, key)
        if match["call"] == "F":
            positions = sorted(field for _, field, _, _ in formatter.parse(key) if field is not None)
            for sentence in catalog[key]:
                actual = sorted(field for _, field, _, _ in formatter.parse(sentence) if field is not None)
                assert positions == actual, (source_file.name, key, sentence)
        literal_count += 1
print(f"OK: 8 idiomas, {len(catalog)} textos y {literal_count} usos explícitos comprobados.")
workshop=(ROOT/"src/Workshop.cs").read_text(encoding="utf-8")
labels=set(re.findall(r'(?:group|option|AddButton)\("([^"]+)"',workshop))
assert labels and not (labels-set(catalog)), sorted(labels-set(catalog))
print(f"OK: {len(labels)} acciones y menús del Taller con traducciones en el catálogo.")
