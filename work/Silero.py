import base64
import hashlib
import html
import io
import os
import pathlib
import re
import shutil
import subprocess
import sys
import tempfile
import wave

MODEL_NAME = "v5_6_ru.pt"
MODEL_SHA256 = "04cc9b1d08ce38bcaa9d02c488d80d3e6806d17f7eaa7c95982f36a3cbf50b2e"
MODEL_URL = "https://models.silero.ai/models/tts/ru/v5_6_ru.pt"
SPEAKERS = {"baya", "eugene", "aidar", "xenia", "kseniya"}


def verify(model):
    with model.open("rb") as file:
        if hashlib.file_digest(file, "sha256").hexdigest() != MODEL_SHA256:
            raise ValueError("SILERO_INVALID_MODEL")


def prepare_model(root, source=None):
    model = root / MODEL_NAME
    root.mkdir(parents=True, exist_ok=True)
    if model.exists() and source is None:
        verify(model)
        return model
    with tempfile.TemporaryDirectory(dir=root) as folder:
        stage = pathlib.Path(folder) / MODEL_NAME
        if source is not None:
            shutil.copyfile(source, stage)
        else:
            curl = pathlib.Path(os.environ["SystemRoot"]) / "System32" / "curl.exe"
            subprocess.run([str(curl), "--fail", "--location", "--silent", "--show-error",
                            "--connect-timeout", "20", "--max-time", "820", "--max-filesize", "200000000",
                            "--output", str(stage), MODEL_URL], check=True)
        verify(stage)
        stage.replace(model)
    return model


def prepare_runtime(root):
    runtime = root / "runtime"
    if (runtime / "torch" / "__init__.py").is_file():
        return
    root.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=root) as folder:
        stage = pathlib.Path(folder) / "runtime"
        subprocess.run([sys.executable, "-I", "-m", "pip", "install", "--no-input",
                        "--only-binary=:all:", "--disable-pip-version-check", "--index-url",
                        "https://download.pytorch.org/whl/cpu", "--target", str(stage),
                        "torch==2.8.0+cpu"], check=True)
        if not (stage / "torch" / "__init__.py").is_file():
            raise RuntimeError("PyTorch installation is incomplete")
        if runtime.exists():
            shutil.rmtree(runtime)
        stage.rename(runtime)


def load(root, model_path):
    if (root / "runtime").is_dir():
        sys.path.insert(0, str(root / "runtime"))
    import torch

    verify(model_path)
    torch.set_num_threads(2)
    model_file = model_path.open("rb")
    try:
        model = torch.package.PackageImporter(model_file).load_pickle("tts_models", "model")
        return torch, model_file, model
    except Exception:
        model_file.close()
        raise


def render(torch, model, voice, text, speed=2, volume=100):
    if voice not in SPEAKERS:
        raise ValueError("Unsupported Silero speaker")
    number_names = ("ноль", "один", "два", "три", "четыре", "пять", "шесть", "семь", "восемь", "девять")
    text = re.sub(r"(?<!\w)\d(?:\.\d){1,5}(?!\w)",
                  lambda match: " точка ".join(number_names[int(digit)] for digit in match.group().split(".")),
                  text)
    words = re.sub(r"\s+", " ", text).strip().split(" ")
    chunks = []
    current = ""
    for word in words:
        if len(current) + len(word) + 1 > 420 and current:
            chunks.append(current)
            current = word
        else:
            current = (current + " " + word).strip()
    if current:
        chunks.append(current)
    buffer = io.BytesIO()
    with wave.open(buffer, "wb") as stream:
        stream.setparams((1, 2, 24000, 0, "NONE", "not compressed"))
        with torch.inference_mode():
            for chunk in chunks:
                if not any(char.isalpha() for char in chunk):
                    chunk = " ".join(number_names[int(char)] if char in "0123456789" else char for char in chunk)
                rates = ("x-slow", "slow", "medium", "fast", "x-fast")
                if speed == 2:
                    audio = model.apply_tts(text=chunk, speaker=voice, sample_rate=24000, put_accent=True, put_yo=True)
                else:
                    ssml = f'<speak><prosody rate="{rates[speed]}">{html.escape(chunk)}</prosody></speak>'
                    audio = model.apply_tts(ssml_text=ssml, speaker=voice, sample_rate=24000, put_accent=True, put_yo=True)
                pcm = (audio.detach().cpu().clamp(-1, 1) * (32767 * volume / 100)).to(torch.int16).numpy()
                stream.writeframes(pcm.tobytes())
    return buffer.getvalue()


def speak(root, model_path, voice, text, speed=2, volume=100):
    torch, model_file, model = load(root, model_path)
    with model_file:
        return render(torch, model, voice, text, speed, volume)


def serve(root, model_path):
    torch, model_file, model = load(root, model_path)
    with model_file:
        print("SILERO_READY", flush=True)
        for line in sys.stdin.buffer:
            try:
                voice, speed, volume, text = line.decode("ascii").strip().split(" ", 3)
                speech = base64.b64decode(text).decode("utf-8")
                output = render(torch, model, voice, speech, int(speed), int(volume))
                print("OK " + base64.b64encode(output).decode("ascii"), flush=True)
            except Exception as error:
                print("ERR " + base64.b64encode(str(error).encode("utf-8")).decode("ascii"), flush=True)


if __name__ == "__main__":
    mode, location = sys.argv[1:3]
    root = pathlib.Path(location)
    try:
        if mode == "model":
            prepare_model(root, pathlib.Path(sys.argv[3]) if len(sys.argv) > 3 else None)
        elif mode == "runtime":
            prepare_runtime(root)
        elif mode == "serve":
            serve(root, pathlib.Path(sys.argv[3]))
        else:
            speech = base64.b64decode(sys.stdin.buffer.readline()).decode("utf-8")
            output = speak(root, pathlib.Path(sys.argv[3]), sys.argv[4], speech,
                           int(sys.argv[5]) if len(sys.argv) > 5 else 2,
                           int(sys.argv[6]) if len(sys.argv) > 6 else 100)
            print(base64.b64encode(output).decode("ascii"))
    except Exception as error:
        if mode == "model" and isinstance(error, subprocess.CalledProcessError):
            print("SILERO_DOWNLOAD_FAILED", file=sys.stderr)
        raise
