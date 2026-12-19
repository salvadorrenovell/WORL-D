"""Empaquetar solo el editor precompilado, con fuentes, guía y evidencias opcionales."""
import argparse
from pathlib import Path
from hashlib import sha256
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED

root=Path(__file__).resolve().parents[1]
cli=argparse.ArgumentParser(description=__doc__)
cli.add_argument('out',nargs='?',type=Path,default=root/'dist/WORL-D_1.3.9_Windows_x64.zip')
cli.add_argument('--evidence',type=Path)
args=cli.parse_args()
installer=(root/'dist/WORL-D-Instalar-Precompilado.exe').read_bytes()
app=(root/'dist/WORL-D.exe').read_bytes()
if not app.startswith(b'MZ') or not installer.startswith(b'MZ') or installer.count(app)!=1:
    raise SystemExit('El instalador debe contener exactamente una copia del editor compilado.')
items={'LICENSE':(root.parent/'LICENSE').read_bytes(),'WORL-D-Instalar.exe':installer}
for lang in 'es en fr it hi ja zh-Hans zh-Hant'.split():
    name='manuals/WORL-D_'+lang+'.pdf'
    items[name]=(root.parent/name).read_bytes()
for name in ('Abrir_compatibilidad.cmd','WORL-D_User_Manual_EN.pdf','NOVEDADES-CHANGES.txt','NOTICE-MIT.txt','QUICKSTART-EN.md','BUILD-EN.md'):
    path=root.parent/name
    if path.is_file():items[name]=path.read_bytes()
for folder in ["src","tools","tests","art","release"]:
    if folder=="release" and not (root/folder).exists():
        for name in ["LEEME.txt","COMPILAR.txt","Comprobar_saga.cmd","Comprobar_WORL-D.cmd","Comprobar_interfaz.cmd","Comprobar_taller.cmd","WORL-D_Manual_de_uso.pdf"]:
            items[name]=(root.parent/name).read_bytes()
        continue
    for path in sorted((root/folder).iterdir()):
        if folder=="release" and path.name=="WORL-D_Sagas_y_corcho.pdf":continue
        if not path.is_file() or path.suffix=='.pyc':continue
        data=path.read_bytes()
        if folder=='release':
            if path.suffix in ('.txt','.cmd'):data=data.replace(b'\r\n',b'\n').replace(b'\n',b'\r\n')
            items[path.name]=data
        else:items['fuente/'+path.relative_to(root).as_posix()]=data
import re
for name in ('Comprobar_version.cmd','Diagnostico_Windows.cmd'):
    checker=(root.parent/name).read_text(encoding='utf-8')
    checker,count=re.subn(r"(?<=-eq ')[0-9a-f]{64}",sha256(app).hexdigest(),checker)
    assert count==1
    items[name]=checker.replace('\n','\r\n').encode()
if args.evidence:
    for path in sorted(args.evidence.rglob('*')):
        if path.is_file() and path.suffix in ('.json','.txt','.log','.csv'):
            items['Validacion/'+path.relative_to(args.evidence).as_posix()]=path.read_bytes()
items['SHA256SUMS.txt']=''.join(sha256(v).hexdigest()+'  '+k+'\n' for k,v in sorted(items.items())).encode()
args.out.parent.mkdir(parents=True,exist_ok=True)
with ZipFile(args.out,'w') as archive:
    for name,value in sorted(items.items()):
        z=ZipInfo(name,(2026,12,19,0,0,0));z.external_attr=0o100644<<16
        archive.writestr(z,value,compress_type=ZIP_DEFLATED,compresslevel=9)
with ZipFile(args.out) as archive:
    assert archive.testzip() is None
    for name,data in items.items():assert archive.read(name)==data
print(sha256(args.out.read_bytes()).hexdigest(),args.out.name)
