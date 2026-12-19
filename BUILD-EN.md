# Build WORL-D 1.3.9

[Español](COMPILAR.txt)

The Windows x64 application targets .NET Framework 4.8. The reference build used x86-64 GNU/Linux, Python 3.12, GCC and GNU binutils, .NET SDK 8.0.408 with its Roslyn compiler, and Microsoft.NETFramework.ReferenceAssemblies.net48 1.0.3. Replace the example paths with your installed SDK and reference assemblies.

```sh
export SDK=/path/to/dotnet
export CSC="$SDK/sdk/8.0.408/Roslyn/bincore/csc.dll"
export REF=/path/to/references/build/.NETFramework/v4.8
python3 fuente/tools/compilar-net48.py --dotnet "$SDK/dotnet" --compiler "$CSC" --references "$REF"
python3 fuente/tools/build.py --managed-exe fuente/dist/WORL-D.exe
python3 fuente/tools/paquete.py WORL-D_1.3.9_Windows_x64.zip
```

On Windows, `fuente/tools/compilar-windows.cmd` can compile the editor with the installed .NET Framework compiler. Its executable is not expected to be byte-identical to the reference build. The Spanish build guide documents the portable test commands and dependencies. Windows test launchers in the ZIP exercise an installed build without recompiling it.


## Signing a distribution build

This ZIP is unsigned. The included script requires the Windows SDK SignTool,
an authorized code-signing certificate in the current user's personal store and
a timestamp service. Run it on Windows for a new output file. For example,

```powershell
.\fuente\tools\firmar-windows.ps1 -Entrada .\WORL-D.exe -Salida .\WORL-D-signed.exe -HuellaCertificado $thumbprint -ServidorTiempo $timestampUrl
```

Sign the editor first. Use that signed executable as the input to build.py
on the build host. Sign the resulting installer separately on Windows. Set
fuente/dist/WORL-D.exe and fuente/dist/WORL-D-Instalar-Precompilado.exe to
the respective signed files before running paquete.py. Retest the final
package and update its documentation and evidence. Signing changes the hashes.
