"""Verifica el algoritmo entero de cortes, aislado de RichEdit; no valida sus métricas de Windows.

En Linux se compila con gcc una biblioteca compartida `page.so`. En Windows, donde no hay
gcc, se usa la cadena LLVM/Clang del Android NDK (clang + ld.lld, sin runtimes) para producir
`page.dll`. Ambas vías ejercitan el mismo cuerpo C extraído de `Editor.cs`.
"""
import ctypes
import os
import random
import re
import shutil
import subprocess
import tempfile
from pathlib import Path

root=Path(__file__).resolve().parents[1]
source=(root/'src/Editor.cs').read_text()
body=re.search(r'internal static int NextPage\([^\n]+?\)\{\n(.*?)\n    \}',source,re.S)[1]

def build(path):
    """Devuelve la ruta de la biblioteca con `next`; elige gcc o la cadena clang+lld."""
    (path/'page.c').write_text('int next(int start,int count,int limit,int lastBottom,int(*top)(int)){'+body+'\n}')
    if shutil.which('gcc'):
        out=path/'page.so'
        subprocess.run(['gcc','-fPIC','-shared','-Wall','-Werror',str(path/'page.c'),'-o',str(out)],check=True)
        return out
    ndk=Path(os.environ.get('WORLD_NDK','C:/Program Files (x86)/Android/AndroidNDK/android-ndk-r27c/toolchains/llvm/prebuilt/windows-x86_64/bin'))
    clang,lld=ndk/'clang.exe',ndk/'ld.lld.exe'
    if not clang.exists():raise SystemExit('Sin gcc ni clang: no se puede compilar page.c')
    (path/'page.c').write_text(
        'int DllMainCRTStartup(void*a,unsigned b,void*c){return 1;}\n'
        'int next(int start,int count,int limit,int lastBottom,int(*top)(int)){'+body+'\n}')
    target='--target=x86_64-w64-windows-gnu'
    subprocess.run([str(clang),target,'-nostdlib','-ffreestanding','-Os','-c',str(path/'page.c'),'-o',str(path/'page.o')],check=True)
    out=path/'page.dll'
    subprocess.run([str(clang),target,'-shared','-nostdlib','-Wl,--export-all-symbols',str(path/'page.o'),'-o',str(out)],check=True)
    return out

with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as tmp:
    path=Path(tmp)
    cb=ctypes.CFUNCTYPE(ctypes.c_int,ctypes.c_int)
    next_page=ctypes.CDLL(str(build(path))).next
    next_page.argtypes=[ctypes.c_int]*4+[cb];next_page.restype=ctypes.c_int
    rng=random.Random(4405);cases=[[1],[14]*400,[15,35,1250,23,10],[50,50,50,50]]
    cases.extend([[rng.randint(5,120) for _ in range(rng.randint(1,800))] for _ in range(250)])
    pages=0
    for heights in cases:
        positions=[0]
        for h in heights:positions.append(positions[-1]+h)
        top=cb(positions.__getitem__);start=0
        while start<len(heights):
            room=rng.randint(120,940);limit=positions[start]+room
            expected=start+1
            while expected<len(heights) and positions[expected+1]<=limit:expected+=1
            actual=next_page(start,len(heights),limit,positions[-1],top)
            assert actual==expected and start<actual<=len(heights),(actual,expected)
            start=actual;pages+=1
    print(f'OK · {len(cases)} secuencias de alturas y {pages} páginas; sin omisiones ni bucles.')
