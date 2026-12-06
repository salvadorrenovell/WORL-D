"""Rebuild the Windows setup with GCC for x86-64 Linux and GNU binutils."""
from pathlib import Path
import argparse
import os, subprocess, hashlib, struct
from tempfile import TemporaryDirectory
parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument("--managed-exe",type=Path,help="Windows GUI x64 assembly built and verified on a build machine")
args=parser.parse_args()
managed=args.managed_exe.resolve() if args.managed_exe else None
if managed:
    data=managed.read_bytes()
    try:
        pe=struct.unpack_from("<I",data,60)[0]
        if (data[:2]!=b"MZ" or data[pe:pe+4]!=b"PE\0\0" or
            struct.unpack_from("<H",data,pe+4)[0]!=0x8664 or
            struct.unpack_from("<H",data,pe+24)[0]!=0x20b or
            struct.unpack_from("<H",data,pe+24+68)[0]!=2 or
            not struct.unpack_from("<I",data,pe+24+112+14*8)[0]):
            raise ValueError()
    except (ValueError,struct.error):
        parser.error("--managed-exe requires a Windows GUI x64 PE with a CLR header")
root=Path(__file__).resolve().parents[1]
dist=root/'dist';dist.mkdir(exist_ok=True)
os.environ.update(LC_ALL='C', TZ='UTC', SOURCE_DATE_EPOCH='0')
def run(*a):subprocess.run(list(map(str,a)),check=True)
with TemporaryDirectory() as td:
 os.chdir(td)
 dlls={'kernel32':'CreateFileW CloseHandle WriteFile FlushFileBuffers CreateDirectoryW RemoveDirectoryW DeleteFileW GetTempPathW GetWindowsDirectoryW GetFileAttributesW CreateProcessW WaitForSingleObject GetExitCodeProcess ExitProcess','user32':'MessageBoxW','ole32':'CoCreateGuid StringFromGUID2'}
 for dll,names in dlls.items():
  names=names.split()
  Path(dll+'.s').write_text(''.join(f'.globl {n}\n{n}: ret\n' for n in names))
  Path(dll+'.def').write_text('EXPORTS\n'+'\n'.join(names)+'\n')
  run('as','--64',dll+'.s','-o',dll+'.elf')
  run('objcopy','-O','pe-x86-64',dll+'.elf',dll+'.o')
  run('ld','-mi386pep','--no-insert-timestamp','--shared','-e','0',dll+'.o',dll+'.def','-o',dll+'.dll','--out-implib','lib'+dll+'.a')
 assets={"code_"+file.stem.lower():"src/"+file.name for file in sorted((root/"src").glob("*.cs"))}
 for file,symbol in {'ProjectStorage': 'code_storage', 'RecoveryJournal': 'code_recovery', 'NarrativeGraph': 'code_graph', 'ProjectSearch': 'code_search', 'Desktop': 'code_ui', 'Program': 'code_main'}.items():assets[symbol]=assets.pop("code_"+file.lower())
 assets.update(import_sheet="src/import.xsl",epub_sheet="src/epub.xsl",locale_table="src/locales.json",
               manifest="src/app.manifest",app_icon="art/WORL-D.ico")
 if managed:assets={"application":managed}
 for sym,file in assets.items():
  Path(sym+'.bin').write_bytes((root/file).read_bytes())
  Path(sym+'.s').write_text(f'.section .rodata,"a"\n.balign 4\n.globl {sym}\n{sym}: .incbin "{sym}.bin"\n{sym}_end: .byte 0\n.balign 4\n.globl {sym}_size\n{sym}_size: .long {sym}_end-{sym}\n')
  run('as','--64',sym+'.s','-o',sym+'.o')
 run('gcc','-std=c11',*(['-DWD_PREBUILT'] if managed else []),'-m64','-mabi=ms','-mno-red-zone','-fshort-wchar','-ffreestanding','-fno-builtin','-fno-stack-protector','-fno-asynchronous-unwind-tables','-fno-ident','-fpie','-Os','-c',root/'src/setup.c','-o','setup.o')
 out=dist/('WORL-D-Instalar-Precompilado.exe' if managed else 'WORL-D-Instalar.exe')
 run('ld','-mi386pep','--no-insert-timestamp','--subsystem','windows:6.02','--dynamicbase','--nxcompat','--high-entropy-va','-e','start','-s','-o',out,'setup.o',*[s+'.o' for s in assets],'-L.',*['-l'+d for d in dlls])
 print(hashlib.sha256(out.read_bytes()).hexdigest(),out.name)
