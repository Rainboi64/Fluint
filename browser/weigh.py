"""Writes how much a page loads before its first picture into its load.json, so that it can say how much is there. And the licence of .NET into
dotnet.json, for site.py.

    python3 weigh.py <folder of the page> <folder of .NET>

"bytes" is what the page counts, "sent" what comes over the network when the server compresses with gzip.
"""
import json, pathlib, sys, zlib

page, dotnet = map(pathlib.Path, sys.argv[1:])
files = [*(page / "_framework").glob("*.wasm"), page / "files.zip"]
scripts = [*(page / "_framework").glob("*.js"), *page.glob("*.js")]


def packed(file):
    pack = zlib.compressobj(6, zlib.DEFLATED, 31)
    return len(pack.compress(file.read_bytes()) + pack.flush())


said = {"bytes": sum(file.stat().st_size for file in files), "sent": sum(map(packed, files + scripts))}
(page / "load.json").write_text(json.dumps(said))
# Of the newest one, which is the one that was built with.
runtime = max((dotnet / "packs/Microsoft.NETCore.App.Runtime.Mono.browser-wasm").iterdir(), key=lambda folder: folder.stat().st_mtime)
(page / "dotnet.json").write_text(json.dumps({"licence": (runtime / "LICENSE.TXT").read_text(), "notices": (runtime / "THIRD-PARTY-NOTICES.TXT").read_text()}))
print(f"A first visit loads {said['sent'] / 1e6:.1f} MB")
