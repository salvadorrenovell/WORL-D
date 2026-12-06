"""Verifica el PE distribuido, sus cargas de origen y el catálogo, sin ejecutar Windows."""
from pathlib import Path
import struct
import re
import hashlib
import subprocess
root=Path(__file__).resolve().parents[1]
exe=root/'dist/WORL-D-Instalar.exe'
data=exe.read_bytes()
u16=lambda p:struct.unpack_from('<H',data,p)[0]
u32=lambda p:struct.unpack_from('<I',data,p)[0]
pe=u32(60)
assert data[:2]==b'MZ' and data[pe:pe+4]==b'PE\0\0'
assert u16(pe+4)==0x8664 and u16(pe+24)==0x20b and u16(pe+24+68)==2
assert u32(pe+8)==0
payloads=list((root/'src').glob('*.cs'))+[root/name for name in
    ('src/import.xsl','src/epub.xsl','src/locales.json','src/app.manifest','art/WORL-D.ico')]
for file in payloads:
 assert data.count(file.read_bytes())==1,file
assert b'Las mareas de ceniza' not in data
imports=set(re.findall(r'DLL Name: (\S+)',subprocess.check_output(['objdump','-p',str(exe)],text=True)))
assert imports=={'kernel32.dll','user32.dll','ole32.dll'},imports
model=(root/'src/Model.cs').read_text()
for name,count in {'Personajes':26,'Lugares':22,'Objetos':23,'Tramas':22}.items():
 fields=re.search('"'+name+';([^"]+)"',model)[1].split(';')
 assert sum(len(g.split(':')[1].split('|')) for g in fields)==count
print('OK: PE32+ x64 / Windows GUI, carga íntegra, dependencias, catálogo, sin novela de muestra.')
print(hashlib.sha256(data).hexdigest())
