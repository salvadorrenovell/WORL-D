"""Run the production SQL against the local SQLite engine, including process interruption."""
import json
from pathlib import Path
import re
import sqlite3
import subprocess
import sys
import tempfile

source = (Path(__file__).resolve().parents[1] / "src/RecoveryJournal.cs").read_text()
commands = dict(re.findall(r'(Create|Rows|Put|Delete|Begin|End) = "([^"]+)"', source))

BASE = [(0,"",0,json.dumps({"name":"Novela","version":1,"dato":"mío"})),
        (1,"c1",0,json.dumps({"id":"c1","title":"El río","note":"Texto original"})),
        (2,"f1",0,json.dumps({"id":"f1","fields":{"propio":"©"}})),
        (3,"a1",0,json.dumps({"id":"a1","chapter":"c1"}))]
CHANGED = [(0,"",0,BASE[0][3]),
           (1,"c1",0,json.dumps({"id":"c1","title":"El río","note":"Cambiado"})),
           (1,"c2",1,json.dumps({"id":"c2","title":"Capítulo nuevo"})),
           (2,"f1",0,BASE[2][3])]
def connect(path):
    db = sqlite3.connect(path, isolation_level=None)
    db.execute("PRAGMA journal_mode=DELETE")
    db.execute("PRAGMA synchronous=FULL")
    return db
def modify(db):
    db.execute(commands["Delete"], (3, "a1"))
    db.executemany(commands["Put"], CHANGED[1:3])
def initialize(path):
    with connect(path) as db:
        db.execute(commands["Create"])
        db.execute(commands["Begin"])
        db.executemany(commands["Put"], BASE)
        db.execute(commands["End"])
    db.close()
def child(path, phase):
    with connect(path) as db:
        db.execute(commands["Begin"])
        # A small cache and a large write make SQLite spill before COMMIT.
        db.execute("PRAGMA cache_size=12")
        db.execute(commands["Put"],(2,"huge",1,json.dumps({"x":"x"*2000000})))
        modify(db)
        db.execute(commands["Delete"],(2,"huge"))
        if phase=="confirmed":
            db.execute(commands["End"])
        else:
            assert Path(str(path)+"-journal").stat().st_size>512
        print(phase, flush=True)
        sys.stdin.read()
def stress(path, size):
    chapter_count, entry_count = 300, 10000 * size
    text = " ".join(["palabra"] * (500 * size))
    chapters = [(1, f"c{i}", i, json.dumps({"id": f"c{i}", "html": text})) for i in range(chapter_count)]
    entries = [(2, f"e{i}", i, json.dumps({"id": f"e{i}", "links": [f"e{(i+j)%entry_count}" for j in range(1,6)]}))
               for i in range(entry_count)]
    initialize(path)
    with connect(path) as db:
        db.execute("DELETE FROM snapshot")
        db.execute(commands["Begin"])
        db.executemany(commands["Put"], [BASE[0], *chapters, *entries])
        db.execute(commands["End"])
        for i in range(30):
            db.execute(commands["Begin"])
            db.execute(commands["Put"], (1, "c0", 0, json.dumps({"id":"c0","html":text,"edit":i})))
            db.execute(commands["End"])
        rows=db.execute(commands["Rows"]).fetchall()
        assert rows[0]==BASE[0] and rows[2:chapter_count+1]==chapters[1:] and rows[chapter_count+1:]==entries
        assert json.loads(rows[1][3])["edit"]==29 and db.execute("PRAGMA integrity_check").fetchone()==("ok",)
    db.close()
    print(f"OK estrés {size}×: {150000*size} palabras, {entry_count} fichas y {entry_count*5} vínculos. 30 commits.")
if len(sys.argv)>1:
    child(Path(sys.argv[1]),sys.argv[2])
else:
    with tempfile.TemporaryDirectory() as d:
        for i in range(30):
            for phase in ("interrupted","confirmed"):
                db_path=Path(d)/f"{phase}-{i}.db"
                initialize(db_path)
                proc=subprocess.Popen([sys.executable,__file__,str(db_path),phase],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True)
                try:
                    assert proc.stdout.readline().strip()==phase
                finally:
                    proc.kill()
                    proc.communicate(timeout=10)
                with connect(db_path) as db:
                    assert db.execute("PRAGMA integrity_check").fetchone()==("ok",)
                    rows=db.execute(commands["Rows"]).fetchall()
                    assert rows==(BASE if phase=="interrupted" else CHANGED),(phase,i)
                db.close()
        for size in (1,2):
            stress(Path(d)/f"escala-{size}.db", size)
    print("OK: 30 interrupciones antes de COMMIT y 30 después. Estado anterior o confirmado intacto.")
    print("Motor SQLite local:",sqlite3.sqlite_version)
