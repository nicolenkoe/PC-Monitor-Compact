import io
from pathlib import Path
import subprocess
import sys
import tempfile
import time
import wave

root = Path(__file__).resolve().parent
sys.path.insert(0, str(root / "voice-preview-codec"))
import lameenc

text = (
    "Текущий голос начинает читать раньше. Программа готовит первую часть текста и запускает её, "
    "пока синтезируется продолжение. На прогретой модели первая часть была готова за ноль целых "
    "восемь десятых секунды, весь тестовый отрывок — за пять целых семь десятых секунды."
)

def synthesize(model):
    executable = root / "piper-preview-engine" / "piper" / "piper.exe"
    if executable.is_file():
        with tempfile.TemporaryDirectory(dir=root) as folder:
            wav = Path(folder) / "sample.wav"
            subprocess.run(
                [str(executable), "--model", str(model), "--output_file", str(wav)],
                input=(text + "\n").encode("utf-8"), cwd=executable.parent, check=True,
                creationflags=subprocess.CREATE_NO_WINDOW,
            )
            return io.BytesIO(wav.read_bytes())
    from piper import PiperVoice

    sample = io.BytesIO()
    with wave.open(sample, "wb") as file:
        PiperVoice.load(model).synthesize_wav(text, file)
    sample.seek(0)
    return sample


for voice in sys.argv[1:] or ("irina", "mari", "sova200"):
    model = root / f"piper-preview-{voice}.onnx"
    started = time.monotonic()
    sample = synthesize(model)
    with wave.open(sample, "rb") as file:
        duration = file.getnframes() / file.getframerate()
        encoder = lameenc.Encoder()
        encoder.set_in_sample_rate(file.getframerate())
        encoder.set_channels(file.getnchannels())
        encoder.set_bit_rate(40)
        encoder.set_quality(2)
        result = encoder.encode(file.readframes(file.getnframes())) + encoder.flush()
    output = root.parent / "outputs" / f"piper-{voice}-sample.mp3"
    output.write_bytes(result)
    print(f"{voice}: {duration:.1f} s of audio, rendered in {time.monotonic() - started:.2f} s", flush=True)
