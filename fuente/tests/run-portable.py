"""Rebuild from clean sources, run independent gates and retain logs for every failure."""
import argparse
from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
import platform
import shutil
import subprocess
import sys
import tempfile
import time

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("out", type=Path, help="directory for run evidence")
args = parser.parse_args()
out = args.out.resolve()
out.mkdir(parents=True, exist_ok=True)
source = Path(__file__).resolve().parents[1]
record = {"started_utc": datetime.now(timezone.utc).isoformat(), "platform": platform.platform(),
          "python": sys.version, "cases": {}, "sources": {}}
def run(name, args, folder, timeout=180):
    start = time.monotonic()
    key = out / (name + ".log")
    with key.open("w", encoding="utf-8") as log:
        try:
            proc = subprocess.run(args,cwd=folder,stdout=log,stderr=subprocess.STDOUT,timeout=timeout)
            code = proc.returncode
        except (OSError, subprocess.TimeoutExpired) as error:
            print(error,file=log)
            code = -1
    record["cases"][name] = {"exit": code, "elapsed_s": round(time.monotonic()-start,3), "log": key.name}
    print(name, "OK" if code==0 else "FALLO", flush=True)
    return code==0

with tempfile.TemporaryDirectory() as temp:
    temp=Path(temp)
    tree = temp / "fuente"
    for folder in ("src","tests","tools","art"):
        shutil.copytree(source/folder,tree/folder)
        for item in sorted((tree/folder).rglob("*")):
            if item.is_file():
                record["sources"][item.relative_to(tree).as_posix()]=hashlib.sha256(item.read_bytes()).hexdigest()
    commands = [
        ("construccion", [sys.executable,"tools/build.py"]),
        ("paginacion", [sys.executable,"tests/pagination.py"]),
        ("cortes_de_notas", [sys.executable,"tests/print_cuts.py"]),
        ("intercambio", [sys.executable,"tests/interchange.py"]),
        ("tablas_de_referencia", [sys.executable,"tests/table_corpus.py"]),
        ("recuperacion", [sys.executable,"tests/recovery_sql.py"]),
        ("idiomas", [sys.executable,"tests/locales.py"]),
    ]
    for name, args in commands:
        run(name,args,tree)
    if record["cases"]["construccion"]["exit"]==0:
        run("estructura_pe",[sys.executable,"tests/verify.py"],tree)
        exe=tree/"dist"/"WORL-D-Instalar.exe"
        record["installer_sha256"]=hashlib.sha256(exe.read_bytes()).hexdigest()
        if run("reconstruccion",[sys.executable,"tools/build.py"],tree):
            identical=hashlib.sha256(exe.read_bytes()).hexdigest()==record["installer_sha256"]
            record["cases"]["identidad"]={"exit":0 if identical else 1}
    setup=temp/"setup_test"
    if run("compilar_simulador",["gcc","-fshort-wchar","tests/setup_flow.c","-o",str(setup)],tree):
        run("instalacion_simulada",[str(setup)],tree)
    setup_prebuilt=temp/"setup_prebuilt"
    if run("compilar_simulador_precompilado",["gcc","-DWD_PREBUILT","-fshort-wchar","tests/setup_flow.c","-o",str(setup_prebuilt)],tree):
        run("instalacion_precompilada_simulada",[str(setup_prebuilt)],tree)
record["evidence_scope"]="GNU/Linux: regresiones portátiles. Windows, uso humano y autorización requieren evidencia propia."
(out/"resultado.json").write_text(json.dumps(record,ensure_ascii=False,indent=2)+"\n",encoding="utf-8")
sys.exit(0 if all(case["exit"]==0 for case in record["cases"].values()) else 1)
