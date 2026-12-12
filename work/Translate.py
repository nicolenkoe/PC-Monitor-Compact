import base64
import hashlib
import json
import os
import pathlib
import shutil
import subprocess
import sys
import tempfile
import zipfile

MODEL_URL = "https://argos-net.com/v1/translate-en_ru-1_9.argosmodel"
MODEL_SHA256 = "591d743ae103752b88ffc38785c50421320f4eff93c8967e0d3d2e14d4e27811"


def download(url, archive):
    curl = pathlib.Path(os.environ["SystemRoot"]) / "System32" / "curl.exe"
    subprocess.run(
        [str(curl), "--fail", "--location", "--silent", "--show-error",
         "--connect-timeout", "20", "--max-time", "820", "--max-filesize", "500000000",
         "--output", str(archive), url], check=True,
    )


def install(root):
    root.mkdir(parents=True, exist_ok=True)
    if (root / "ready").is_file():
        return
    with tempfile.TemporaryDirectory(dir=root) as folder:
        stage = pathlib.Path(folder)
        vendor = stage / "vendor"
        subprocess.run(
            [sys.executable, "-I", "-m", "pip", "install", "--no-input",
             "--disable-pip-version-check", "--only-binary=:all:", "--index-url", "https://pypi.org/simple",
             "--target", str(vendor), "ctranslate2==4.6.0", "sentencepiece==0.2.1",
             "numpy==2.5.5", "PyYAML==6.0.4", "setuptools==80.9.0"],
            check=True,
        )
        archive = stage / "model.zip"
        download(MODEL_URL, archive)
        with archive.open("rb") as file:
            if hashlib.file_digest(file, "sha256").hexdigest() != MODEL_SHA256:
                raise ValueError("Unexpected translation model checksum")
        unpack(archive, stage / "language")
        for name in ("vendor", "language"):
            destination = root / name
            if destination.exists():
                shutil.rmtree(destination)
            (stage / name).rename(destination)
        (root / "ready").touch()


def unpack(archive, destination, pair=None):
    with zipfile.ZipFile(archive) as package:
        if sum(entry.file_size for entry in package.infolist()) > 1_000_000_000:
            raise ValueError("Translation model is too large")
        metadata = {}
        for entry in package.infolist():
            if pathlib.PurePosixPath(entry.filename).name == "metadata.json" and entry.file_size < 65536:
                metadata = json.loads(package.read(entry))
                break
        if pair and (metadata.get("from_code"), metadata.get("to_code")) != pair:
            raise ValueError("Downloaded model has an unexpected language pair")
        for entry in package.infolist():
            path = pathlib.PurePosixPath(entry.filename)
            relative = path.parts[1:]
            if entry.is_dir() or not relative or relative[0] not in ("model", "sentencepiece.model"):
                continue
            if any(part in (".", "..") or "\\" in part or ":" in part for part in relative):
                raise ValueError("Invalid model filename")
            output = destination.joinpath(*relative)
            output.parent.mkdir(parents=True, exist_ok=True)
            with package.open(entry) as source, output.open("wb") as target:
                shutil.copyfileobj(source, target)
        if not (destination / "model" / "model.bin").is_file() or not (destination / "sentencepiece.model").is_file():
            raise ValueError("Translation model is incomplete")
        (destination / "translation.json").write_text(json.dumps(metadata), encoding="utf-8")


def install_language(root, request):
    source, target, url = request.splitlines()
    if not (source.isascii() and source.isalpha() and len(source) == 2 and target in ("en", "ru")
            and url.startswith("https://argos-net.com/v1/translate-")):
        raise ValueError("Invalid language model request")
    models = root / "models"
    models.mkdir(exist_ok=True)
    destination = models / source
    if destination.exists():
        return
    with tempfile.TemporaryDirectory(dir=models) as folder:
        stage = pathlib.Path(folder)
        archive = stage / "model.zip"
        download(url, archive)
        unpack(archive, stage / "language", (source, target))
        (stage / "language").rename(destination)


def detect(root, source):
    detector = root / "language-detector-v1"
    if not (detector / "py3langid" / "__init__.py").is_file():
        with tempfile.TemporaryDirectory(dir=root) as folder:
            stage = pathlib.Path(folder) / "detector"
            with zipfile.ZipFile(root / "detector.whl") as wheel:
                wheel.extractall(stage)
            stage.rename(detector)
    sys.path[:0] = [str(root / "vendor"), str(detector)]
    from py3langid.langid import LanguageIdentifier, MODEL_FILE

    sample = source[:8000]
    identifier = LanguageIdentifier.from_model_file(MODEL_FILE, norm_probs=True, min_confidence=0.55)
    return identifier.classify(sample)[0]


def translate(root, source, code="en", preserve_lines=False):
    if code != "en":
        language = root / "models" / code
        metadata = json.loads((language / "translation.json").read_text(encoding="utf-8"))
        source = translate_with(root, language, source, metadata.get("target_prefix", ""), preserve_lines)
        if metadata["to_code"] == "ru":
            return source
    return translate_with(root, root / "language", source, preserve_lines=preserve_lines)


def join_wrapped_lines(source):
    lines = []
    for line in source.splitlines():
        text = line.strip()
        if lines and len(lines[-1]) >= 36 and len(text) >= 16 and not lines[-1].endswith((".", "!", "?", ":")):
            lines[-1] += " " + text
        else:
            lines.append(text)
    return lines


def translate_with(root, language, source, prefix="", preserve_lines=False):
    sys.path.insert(0, str(root / "vendor"))
    import ctranslate2
    import sentencepiece

    tokenizer = sentencepiece.SentencePieceProcessor(model_proto=(language / "sentencepiece.model").read_bytes())
    os.chdir(language)
    engine = ctranslate2.Translator("model", device="cpu", intra_threads=2)
    lines = source.split("\n") if preserve_lines else join_wrapped_lines(source)
    tokens = [tokenizer.encode(line, out_type=str) for line in lines if line.strip()]
    results = iter(engine.translate_batch(tokens, target_prefix=[[prefix]] * len(tokens) if prefix else None,
                                          beam_size=2, replace_unknowns=True,
                                          max_batch_size=1024, batch_type="tokens"))
    translated = []
    for line in lines:
        if not line:
            translated.append("")
            continue
        hypothesis = next(results).hypotheses[0]
        if prefix and hypothesis and hypothesis[0] == prefix:
            hypothesis = hypothesis[1:]
        translated.append(tokenizer.decode(hypothesis))
    return "\n".join(translated)


if __name__ == "__main__":
    root = pathlib.Path(sys.argv[2])
    mode = sys.argv[1]
    if mode == "setup":
        install(root)
    else:
        source = base64.b64decode(sys.stdin.buffer.readline()).decode("utf-8")
        if mode == "install-language":
            install_language(root, source)
        elif mode == "detect":
            print(detect(root, source))
        else:
            result = translate(
                root, source, sys.argv[3] if len(sys.argv) > 3 else "en",
                preserve_lines=mode == "translate-fragments").encode("utf-8")
            print(base64.b64encode(result).decode("ascii"))
