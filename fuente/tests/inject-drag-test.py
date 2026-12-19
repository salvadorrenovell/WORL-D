"""Instrument a disposable Mono test copy only. Run in an isolated Xvfb display.

Do not run this fixture against a personal display. XTest sends actual input.
The injected code is excluded from production, Windows and installer builds.
"""
from pathlib import Path
import argparse

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("copy", type=Path, help="Workshop.cs in the Mono adapter staging directory")
target = parser.parse_args().copy.resolve()
tests = Path(__file__).resolve().parent
if target == (tests.parent / "src/Workshop.cs").resolve():
    parser.error("Use a disposable source copy")
fixture = (tests / "drag-xvfb.cs.inc").read_text(encoding="utf-8")
source = target.read_text(encoding="utf-8")
if "void ProbeLong()" in source:
    parser.error("Already instrumented")
for marker, addition in [
    ("int dragIndex=", fixture),
    ("internal static void VerifyWorkshop(){", "        WritingRoom.ProbeBoard();\n"),
    ("string leftText=Draft.Text", "                    room.Probe();\n"),
    ("var frame=windows.Keys.Single();", "            ProbeEdges(frame);frame=Float(first,null).FindForm();Application.DoEvents();\n"),
    ("room.Context();room.Dashboard();room.Calendar();", "                    room.ProbeInventory(last,person);room.ProbeSpeech();room.ProbeReview(last);room.ProbeResearch(last,peer);room.ProbePlanner(last,peer);room.ProbeDesigner();\n"),
    ("head.AppendText", "                    room.ProbeLong();\n"),
]:
    if source.count(marker) != 1:
        parser.error("Unknown workshop layout")
    pos = source.index("\n", source.index(marker)) + 1
    source = source[:pos] + addition + source[pos:]
target.write_text(source, encoding="utf-8")
