import os
from pathlib import Path
import shutil
import struct
import sys
import zipfile


def add_tree(archive, source, destination, excluded=()):
    for path in sorted(source.rglob("*")):
        relative = path.relative_to(source)
        if not path.is_file() or path.is_symlink() or path.suffix.lower() in (".lib", ".pdb", ".pyc") or any(
            part in excluded or part in ("__pycache__", "include") for part in relative.parts
        ):
            continue
        archive.write(path, destination + "/" + relative.as_posix())


def add_modules(archive, source, destination, names):
    for item in sorted(source.iterdir()):
        stem = item.name.split("-", 1)[0].split(".", 1)[0].lower()
        if stem not in names:
            continue
        if item.is_dir():
            add_tree(archive, item, destination + "/" + item.name)
        elif not item.is_symlink():
            archive.write(item, destination + "/" + item.name)


def main(app, stub, payload, output):
    local = Path(os.environ["LOCALAPPDATA"])
    python = local / "Programs" / "Python" / "Python312"
    translation = local / "PC Monitor Compact" / "translator-en-ru-v1"
    voice = local / "VoiceCodexLocal" / "Helper" / "venv" / "Lib" / "site-packages"
    with zipfile.ZipFile(payload, "w", zipfile.ZIP_DEFLATED, compresslevel=3, allowZip64=True) as archive:
        archive.write(app, "app/" + app.name)
        for name in ("python.exe", "python3.dll", "python312.dll", "vcruntime140.dll",
                     "vcruntime140_1.dll", "LICENSE.txt"):
            archive.write(python / name, "runtime/Python312/" + name)
        add_tree(archive, python / "DLLs", "runtime/Python312/DLLs")
        add_tree(archive, python / "Lib", "runtime/Python312/Lib", ("site-packages", "test", "tests"))
        base = "translator-en-ru-v1"
        add_modules(archive, translation / "vendor", base + "/vendor",
                    {"ctranslate2", "numpy", "sentencepiece", "setuptools", "pkg_resources",
                     "pyyaml", "yaml", "_yaml", "_distutils_hack"})
        add_tree(archive, translation / "language", base + "/language")
        archive.writestr(base + "/ready", "")
        add_modules(archive, voice, "silero-v5.6/runtime",
                    {"torch", "torchgen", "functorch", "filelock", "fsspec", "jinja2", "markupsafe",
                     "mpmath", "networkx", "numpy", "sympy", "typing_extensions", "setuptools",
                     "pkg_resources", "_distutils_hack", "packaging"})
        with zipfile.ZipFile(Path(__file__).with_name("en-ru.argosmodel")) as original_model:
            readme = next(name for name in original_model.namelist() if name.endswith("/README.md"))
            archive.writestr("notices/Argos-en-ru.txt", original_model.read(readme))
        archive.writestr("notices/Components.txt",
                         "Python: https://docs.python.org/3/license.html\n"
                         "PyTorch: https://github.com/pytorch/pytorch/blob/v2.8.0/LICENSE\n"
                         "Argos model: https://github.com/argosopentech/argos-translate/issues/533\n"
                         "Silero voice files are not included. https://github.com/snakers4/silero-models\n")
    combine(stub, payload, output)


def combine(stub, payload, output):
    with output.open("wb") as file, stub.open("rb") as launcher, payload.open("rb") as components:
        shutil.copyfileobj(launcher, file)
        offset = file.tell()
        shutil.copyfileobj(components, file)
        file.write(struct.pack("<q", offset))
        file.write(b"PCMCSETUPV1")


if __name__ == "__main__":
    if sys.argv[1] == "--refresh-app":
        app, stub, payload, output = (Path(value) for value in sys.argv[2:])
        entry = "app/" + app.name
        with zipfile.ZipFile(payload, "a", zipfile.ZIP_DEFLATED, compresslevel=3, allowZip64=True) as archive:
            archive.filelist = [info for info in archive.filelist if info.filename != entry]
            archive.NameToInfo.pop(entry, None)
            archive.write(app, entry)
        combine(stub, payload, output)
    else:
        main(*(Path(value) for value in sys.argv[1:]))
