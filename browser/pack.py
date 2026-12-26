"""Packs the samples so that a page can open them one at a time.

    python3 pack.py <samples folder> <folder for the packed ones>

Every sample becomes the .zip file of a whole project, the same as a person can drop into the page. A folder with levels already is one. A
.json file has operations of the level editor instead of a level, and gets the materials, images and scripts whose names are in it. Those in the folder start come first, for the start screen:
with a title, a place and a picture.
"""
import json, pathlib, re, shutil, sys, zipfile

samples, out = map(pathlib.Path, sys.argv[1:])
materials = samples / "materials"
out.mkdir(parents=True, exist_ok=True)


def write(name, files):
    with zipfile.ZipFile(out / f"{name}.zip", "w", zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
        for path, file in sorted(files.items()):
            # Without the time of today, so that the same samples give the same file.
            archive.writestr(zipfile.ZipInfo(path), file.read_bytes(), zipfile.ZIP_DEFLATED)
    return {"name": name, "title": name.replace("-", " "), "size": (out / f"{name}.zip").stat().st_size}


def needed(first):
    """A file and what it names, and what those name. The folder that it is in comes before the common ones."""
    own = first.parent
    files, waiting = {}, [first]
    while waiting:
        for name in set(re.findall(r'"([^"\\]+)"', waiting.pop().read_text())):
            for path, file in ((f"materials/{name}.material", own / "materials" / f"{name}.material"), (f"scripts/{name}.script", own / "scripts" / f"{name}.script"),
                               (f"materials/{name}.material", materials / "materials" / f"{name}.material"), (f"materials/{name}.script", materials / "materials" / f"{name}.script"),
                               (f"scripts/{name}.script", samples / "scripts" / f"{name}.script"), (name, materials / name)):
                if file.is_file() and path not in files:
                    files[path] = file
                    if file.suffix in (".material", ".script"):
                        waiting.append(file)
    return files


listed = []
start = sorted((json.loads(file.read_text())["place"], file.parent.name, file.parent) for file in samples.glob("start/*/sample.json"))
for place, name, folder in start:
    files = {str(file.relative_to(folder)): file for file in folder.rglob("*") if file.is_file() and not file.name.startswith(".")}
    title = json.loads(files.pop("sample.json").read_text())["title"]
    if picture := files.pop("sample.jpg", None):
        shutil.copy(picture, out / f"{name}.jpg")
    listed.append({**write(name, files), "title": title, "place": place})
taken = {name for _, name, _ in start}
for folder in ("machines", "loose", "scripts", "levels"):
    for file in sorted((samples / folder).glob("*.json")):
        if file.stem in taken:
            continue
        listed.append(write(file.stem, {"operations.json": file, **needed(file)}))
for folder in sorted(samples.iterdir()):
    if folder.name not in taken and folder.is_dir() and list(folder.glob("levels/*.level")):
        listed.append(write(folder.name, {str(file.relative_to(folder)): file for file in folder.rglob("*") if file.is_file() and not file.name.startswith(".")}))
(out / "samples.json").write_text(json.dumps(listed))
print(f"{len(listed)} samples, {sum(sample['size'] for sample in listed) // 1024} KB")
