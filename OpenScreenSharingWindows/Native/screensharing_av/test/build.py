#!/usr/bin/env python3
"""Builds the decoder test into the given directory: build.py OUTPUT. Needs zig and the built DLL."""
import pathlib
import re
import shutil
import subprocess
import sys

here = pathlib.Path(__file__).resolve().parent
native = here.parent.parent
root = native.parent.parent
output = pathlib.Path(sys.argv[1])
output.mkdir(parents=True, exist_ok=True)

source = (here / "fake_nvidia.c").read_text()
cuda, cuvid = source.split("#else\n", 1)
loader = (native / "nv-codec-headers/ffnvcodec/dynlink_loader.h").read_text()
symbols = sorted(set(re.findall(r'"(cu\w+)"', loader)))
compiler = ["zig", "cc", "-target", "x86_64-windows-gnu", "-fno-sanitize=undefined"]
for name, text, is_cuvid in (("nvcuda", cuda, False), ("nvcuvid", cuvid, True)):
    implemented = set(re.findall(r"X int (\w+)\(", text))
    exports = [s if s in implemented else s + "=zero" for s in symbols if s.startswith("cuvid") == is_cuvid]
    definition = output / f"{name}.def"
    definition.write_text(f"LIBRARY {name}.dll\nEXPORTS\n" + "".join(f"  {e}\n" for e in exports))
    defines = [] if is_cuvid else ["-DCUDA"]
    subprocess.run([*compiler, "-shared", *defines, f"-I{native / 'nv-codec-headers'}", "-o", str(output / f"{name}.dll"),
                    str(here / "fake_nvidia.c"), str(definition)], check=True)

# The app's own probe pictures double as test streams.
probes = (root / "OpenScreenSharingWindows/Session/DecoderCapabilities.cs").read_text()
header = ""
for name in ("Main", "FullChroma", "Hdr"):
    for part in ("ParameterSets", "Frame"):
        literal = re.search(rf"const string {name}{part} =(.*?);", probes, re.S).group(1)
        data = bytes.fromhex("".join(re.findall(r'"([0-9a-f]*)"', literal)))
        header += f"static const unsigned char {name}{part}[] = {{{','.join(map(str, data))}}};\n"
(output / "probes.h").write_text(header)
subprocess.run([*compiler, f"-I{here.parent}", f"-I{output}", "-o", str(output / "decoder_test.exe"), str(here / "decoder_test.c")], check=True)
shutil.copy(root / "build/screensharing_av-windows/runtimes/win-x64/native/screensharing_av.dll", output)
