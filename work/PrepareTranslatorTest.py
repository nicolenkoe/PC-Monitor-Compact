import hashlib
import pathlib

import Translate


work = pathlib.Path(__file__).resolve().parent


archive = work / "en-ru.argosmodel"
with archive.open("rb") as file:
    if hashlib.file_digest(file, "sha256").hexdigest() != Translate.MODEL_SHA256:
        raise ValueError("Unexpected translation model checksum")
Translate.unpack(archive, work / "language")
