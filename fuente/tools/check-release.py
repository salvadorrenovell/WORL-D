"""Summarize evidence required by the WORL-D master plan. This tool never publishes."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import sys

parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument("directory",type=Path,help="candidate evidence directory")
args=parser.parse_args()
root=args.directory.resolve()
manifest=root/"candidata.json"
data=json.loads(manifest.read_text(encoding="utf-8")) if manifest.is_file() else {}
sha=data.get("sha256","")
def checked_file(name,expected):
    if not isinstance(name,str) or not re.fullmatch(r"[a-fA-F0-9]{64}",str(expected)):
        return False
    file=(root/name).resolve()
    if not file.is_relative_to(root) or not file.is_file():
        return False
    digest=hashlib.sha256()
    with file.open("rb") as stream:
        for chunk in iter(lambda:stream.read(1024*1024),b""):
            digest.update(chunk)
    return digest.hexdigest()==expected.lower()

candidate_ok=checked_file(data.get("archivo"),sha)
cases=data.get("casos",{})
missing=[]
for milestone in range(12):
    group=[]
    for number in range(1,5):
        case_id=f"H{milestone:02d}.{number}"
        case=cases.get(case_id,{})
        if not (candidate_ok and case.get("estado")=="aprobado" and case.get("candidata")==sha and
                isinstance(case.get("responsable"),str) and case["responsable"].strip() and
                checked_file(case.get("archivo"),case.get("sha256"))):
            group.append(case_id)
    missing.extend(group)
    print(f"H{milestone:02d}", "pendiente: "+", ".join(group) if group else "evidencia registrada")
approvals=data.get("acta",{})
approved=(approvals.get("candidata")==sha and
          all(isinstance(approvals.get(key),str) and approvals[key].strip() for key in ("producto","tecnica")) and
          checked_file(approvals.get("archivo"),approvals.get("sha256")))
if not candidate_ok:
    print("Candidata: pendiente de verificar el archivo y su huella.")
if not approved:
    print("Acta: pendiente de acreditar autorización técnica y de producto.")
print("La documentación se puede revisar para autorización." if not missing and approved else "Distribución estable pendiente.")
sys.exit(0 if not missing and approved else 2)
