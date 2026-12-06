"""Build the native Windows x64 editor with Roslyn and .NET Framework 4.8 references."""

import argparse
from pathlib import Path
import subprocess


def main():
    root = Path(__file__).resolve().parents[1]
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet", help=".NET host for the Roslyn compiler")
    parser.add_argument("--compiler", required=True, type=Path, help="Roslyn csc.dll")
    parser.add_argument("--references", required=True, type=Path, help=".NET Framework v4.8 reference directory")
    parser.add_argument("--out", default=root / "dist/WORL-D.exe", type=Path, help="output executable")
    args = parser.parse_args()

    assemblies = (
        "mscorlib", "System", "System.Core", "System.Drawing", "System.Windows.Forms",
        "System.Web.Extensions", "System.Xml", "System.Xml.Linq", "System.IO.Compression",
        "System.IO.Compression.FileSystem", "WindowsBase", "PresentationCore",
        "PresentationFramework", "System.Xaml",
    )
    references = [args.references.resolve() / (name + ".dll") for name in assemblies]
    missing = [str(path) for path in references if not path.is_file()]
    if missing:
        parser.error("missing framework references: " + ", ".join(missing))
    compiler = args.compiler.resolve()
    if not compiler.is_file():
        parser.error("missing compiler: " + str(compiler))
    output = args.out.resolve()
    output.parent.mkdir(parents=True, exist_ok=True)
    sources = sorted(path.relative_to(root).as_posix() for path in (root / "src").glob("*.cs"))
    command = [
        args.dotnet, str(compiler), "-nologo", "-noconfig", "-nostdlib+", "-langversion:5",
        "-target:winexe", "-platform:x64", "-optimize+", "-debug-", "-deterministic+",
        "-codepage:65001", "-out:" + str(output), "-win32manifest:src/app.manifest",
        "-win32icon:art/WORL-D.ico", "-resource:src/import.xsl,WorldImport",
        "-resource:src/locales.json,WorldLanguages",
        "-resource:src/epub.xsl,WorldEpub",
        *("-r:" + str(path) for path in references),
        *sources,
    ]
    return subprocess.run(command, cwd=root).returncode


if __name__ == "__main__":
    raise SystemExit(main())
