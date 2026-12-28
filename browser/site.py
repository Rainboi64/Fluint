"""Puts the web site together, ready for GitHub Pages, and looks for what must not be public. It publishes nothing.

    python3 browser/site.py                                  from output/browser/aot into output/site
    python3 browser/site.py --page output/browser/interpreted/wwwroot
    python3 browser/site.py --address https://rainboi64.github.io/Fluint/ --out /somewhere/else

--address is where the site will be. The card that LinkedIn and others show needs it, and an address of one's own gets a file CNAME, one at github.io does not. All
links within the site are relative, so it works in any folder.

/               the front page, from browser/site
/try/           the program, from a page that browser/run.sh has built
/api, /articles the documentation of 2022, from the branch that GitHub Pages shows
"""
import argparse, getpass, hashlib, io, json, pathlib, re, shutil, subprocess, sys, tarfile, urllib.parse, zipfile

here = pathlib.Path(__file__).resolve().parent
root = here.parent
options = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
options.add_argument("--page", type=pathlib.Path, default=root / "output/browser/aot/wwwroot")
options.add_argument("--address", default="https://fluint.alhalabi.dev/")
options.add_argument("--out", type=pathlib.Path, default=root / "output/site")
options.add_argument("--old", default="origin/gh-pages", help="the branch with the documentation of 2022")
options = options.parse_args()

OLD = ["api", "articles", "fonts", "styles", "toc.html", "logo.svg", "index.json", "search-stopwords.json", "manifest.json", "xrefmap.yml"]
LARGEST = 100 * 1024 * 1024
HOMES = re.compile(rb"(?:/Users/|/home/|[A-Za-z]:[\\/]+Users[\\/]+)([A-Za-z0-9._-]+)")
# Found by its end: that is many times as fast. Two letters at least on each side, because an image has all sorts of bytes in it.
MAIL = re.compile(rb"@[A-Za-z0-9-]{2,}(?:\.[A-Za-z0-9-]+)*\.(?:[a-z]{2,6}|[A-Z]{2,6})\b")
NAME = re.compile(rb"[A-Za-z0-9._%+-]{2,64}$")
# The home that every program of Emscripten believes to have.
NOBODY = {b"web_user"}
# Authors of libraries, who wrote their address into their own copyright notice.
AUTHORS = {b"stapostol@gmail.com", b"eugenesimakin@mail.ru"}
LEVELS = {".level", ".prefab", ".material", ".script", ".fluint"}


def stop(text):
    sys.exit(f"Stopped: {text}")


def git(*words):
    return subprocess.run(["git", *words], cwd=root, check=True, capture_output=True).stdout


def assemble():
    out, page = options.out.resolve(), options.page.resolve()
    if not (page / "_framework").is_dir() or not (page / "load.json").is_file():
        stop(f"{page} is no page that browser/run.sh has built. Build one with browser/run.sh --aot --build-only.")
    # Only ever takes away a site.
    if out.exists() and any(out.iterdir()) and not (out / ".nojekyll").is_file():
        stop(f"{out} is there already and is no site.")
    shutil.rmtree(out, ignore_errors=True)
    out.mkdir(parents=True)

    with tarfile.open(fileobj=io.BytesIO(git("archive", options.old, *OLD))) as old:
        old.extractall(out, filter="data")
    shutil.copytree(here / "site", out, dirs_exist_ok=True, ignore=shutil.ignore_patterns(".*"))
    # GitHub compresses by itself.
    shutil.copytree(page, out / "try", ignore=shutil.ignore_patterns("*.br", "*.gz", ".*"))

    address = options.address.rstrip("/") + "/"
    host = urllib.parse.urlsplit(address).hostname or stop(f"{address} is no address.")
    front = out / "index.html"
    front.write_text(front.read_text().replace("{address}", address))
    (out / ".nojekyll").touch()
    shutil.copy(out / "try/icon.svg", out)
    if not host.endswith(".github.io"):
        (out / "CNAME").write_text(host + "\n")

    shutil.copy(root / "LICENSE", out / "licence.txt")
    dotnet = json.loads((page / "dotnet.json").read_text())
    licences = [(out / "third-party.txt").read_text(), (root / "THIRD-PARTY-NOTICES.md").read_text(), dotnet["licence"], dotnet["notices"]]
    (out / "third-party.txt").write_text("\n\n".join(text.replace("\r", "").strip() for text in licences) + "\n")
    (out / "try/dotnet.json").unlink()
    return out


def mails(text):
    found = ((NAME.search(text, max(end.start() - 64, 0), end.start()), end) for end in MAIL.finditer(text))
    return {name.group() + end.group() for name, end in found if name}


def parts(file):
    """A file, and what is in it when it is an archive."""
    data = file.read_bytes()
    yield "", data
    if file.suffix == ".zip":
        with zipfile.ZipFile(io.BytesIO(data)) as archive:
            for name in archive.namelist():
                yield f" → {name}", archive.read(name)


def names(library):
    """Silk.NET.SPIRV is named by itself, by Silk.NET.* and by Silk.*"""
    words = library.split(".")
    return [library, *(".".join(words[:count]) + ".*" for count in range(1, len(words)))]


def look(out):
    wrong = []
    samples = {hashlib.sha256((root / name).read_bytes()).digest() for name in git("ls-files", "-z", "samples").decode().split("\0") if name}
    credits = mails((out / "third-party.txt").read_bytes()) | AUTHORS
    mine = {pathlib.Path.home().name, getpass.getuser()}
    for file in sorted(file for file in out.rglob("*") if file.is_file()):
        place = file.relative_to(out)
        if file.stat().st_size > LARGEST:
            wrong.append(f"{place} has more than 100 MB, which GitHub does not take")
        for inside, data in parts(file):
            # .NET keeps the texts of a program with two bytes for each letter.
            for text in (data, data.replace(b"\0", b"")):
                homes = {name for name in HOMES.findall(text) if name not in NOBODY}
                homes |= {name.encode() for name in mine if re.search(rb"[\\/]" + re.escape(name.encode()) + rb"[\\/]", text)}
                wrong += [f"{place}{inside} has the home folder of {name.decode()}" for name in sorted(homes)]
                wrong += [f"{place}{inside} has the address {mail.decode()}" for mail in sorted(mails(text) - credits)]
            is_sample = place.parts[:2] == ("try", "samples") and (inside or file.suffix not in (".zip", ".json"))
            if (is_sample or pathlib.PurePath(inside or file.name).suffix in LEVELS) and hashlib.sha256(data).digest() not in samples:
                wrong.append(f"{place}{inside} is not from samples/")
    # Whatever is neither Fluint nor .NET has to be named.
    named = (out / "third-party.txt").read_text()
    for library in {file.name.rsplit(".", 2)[0] for file in (out / "try/_framework").glob("*.wasm")}:
        if not re.match(r"Fluint\.|System\b|Microsoft\.|netstandard|dotnet\.", library) and not any(name in named for name in names(library)):
            wrong.append(f"{library} is on the site and its licence is not in browser/site/third-party.txt")
    # What the front page shows is there.
    for name in re.findall(r'(?:href|src|poster)="(?!https?:|#)([^"?]*)', (out / "index.html").read_text()):
        if not (out / name).exists():
            wrong.append(f"index.html shows {name}, which is not there")
    return list(dict.fromkeys(wrong))


out = assemble()
if wrong := look(out):
    print(*wrong[:40], *([f"and {len(wrong) - 40} more"] if len(wrong) > 40 else []), sep="\n")
    # So that nobody publishes it by mistake.
    (out / "index.html").unlink()
    stop("this must not be public. The site has no front page until it is gone.")
files = [file for file in out.rglob("*") if file.is_file()]
print(f"{out} is ready for {options.address}: {len(files)} files, {sum(file.stat().st_size for file in files) / 1e6:.0f} MB. Nothing private was found.")
