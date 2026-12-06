"""Exercise the actual note-boundary decision without a Windows printer driver."""
from ctypes import CDLL, CFUNCTYPE, c_int
from pathlib import Path
import random
import re
import subprocess
from tempfile import TemporaryDirectory

source = (Path(__file__).resolve().parents[1] / "src/Editor.cs").read_text()
body = re.search(
    r"internal static int FitPrintedNote\([^\n]+,\s*Func<int,int,int> measure\)\{\n(.*?)\n    \}",
    source, re.S,
)[1]
with TemporaryDirectory() as temp:
    root = Path(temp)
    native = root / "cut.c"
    native.write_text("int cut(int noteStart,int noteEnd,int noteHeight,int used,int budget,int end,int(*measure)(int,int)){"
                      + body + "\n}")
    out = root / "cut.so"
    subprocess.run(["gcc", "-Wall", "-Wextra", "-Werror", "-fPIC", "-shared", str(native), "-o", str(out)], check=True)
    cb = CFUNCTYPE(c_int, c_int, c_int)
    cut = CDLL(str(out)).cut
    cut.argtypes = [c_int] * 6 + [cb]
    cut.restype = c_int

    fit = cb(lambda end, reserved: min(end, 100-reserved))
    assert cut(90, 94, 20, 0, 40, 100, fit) == 90  # Need room for both the marker and its note.
    assert cut(75, 79, 20, 0, 40, 100, fit) == 80  # Keep a marker entirely inside the room.
    assert cut(77, 82, 5, 0, 40, 80, fit) == 77  # Avoid splitting the marker at a hard page cut.
    assert cut(60, 64, 15, 30, 40, 80, fit) == 60  # A second note exceeds the available area.
    assert cut(80, 84, 15, 20, 40, 80, fit) == 80  # A marker beginning the next page stays there.
    rng = random.Random(672)
    for _ in range(5000):
        line_end = rng.randint(8, 2000)
        end = rng.randint(1, line_end)
        start = rng.randint(0, end+10)
        stop = start + rng.randint(1, 8)
        budget = rng.randint(1, line_end//2)
        used = rng.randint(0, budget)
        height = rng.randint(1, budget+10)
        measure = cb(lambda cap, reserved: min(cap, max(0, line_end - reserved)))
        result = cut(start, stop, height, used, budget, end, measure)
        assert 0 <= result <= end
        assert result <= start or result >= stop, (start, stop, result)
        if result >= stop:
            assert used + height <= budget and result == measure(end, used+height)
    print("OK · 5 casos de límite y 5.000 casos reproducibles sin partir una llamada de nota.")
