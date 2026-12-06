"""Empaqueta el instalador construido y sus fuentes con marcas temporales fijas."""
from pathlib import Path
from hashlib import sha256
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED
import sys
root=Path(__file__).resolve().parents[1]
output=Path(sys.argv[1]) if len(sys.argv)>1 else root/'dist'/'WORL-D_Escritorio_0.8.0_Windows_x64.zip'
docs=root if (root/'RUTA.md').is_file() else root.parent
items={name:(docs/name).read_bytes() for name in ['LEEME.txt','ESTUDIO_Y_ACEPTACION.md','RUTA.md']}
items['WORL-D-Instalar.exe']=(root/'dist'/'WORL-D-Instalar.exe').read_bytes()
for folder in ['src','tools','tests','art']:
    for path in sorted((root/folder).iterdir()):
        if path.is_file():items['fuente/'+path.relative_to(root).as_posix()]=path.read_bytes()
items['SHA256SUMS.txt']=''.join(sha256(v).hexdigest()+'  '+k+'\n' for k,v in sorted(items.items())).encode()
output.parent.mkdir(parents=True,exist_ok=True)
with ZipFile(output,'w') as archive:
    for name,value in sorted(items.items()):archive.writestr(ZipInfo(name),value,compress_type=ZIP_DEFLATED)
with ZipFile(output) as archive:
    assert archive.testzip() is None
    for name,data in items.items():assert archive.read(name)==data
print(sha256(output.read_bytes()).hexdigest(),output.name)
