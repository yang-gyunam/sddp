# SPDX-License-Identifier: Apache-2.0
"""Verify the pinned upstream inputs and stage the Speaches transcription modules."""
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path
import shutil
import sys
import tarfile
from urllib.request import urlopen


def fetch(record, folder):
    folder.mkdir(parents=True, exist_ok=True)
    output = folder / record["filename"]
    with urlopen(record["url"], timeout=120) as response, output.open("wb") as stream:
        shutil.copyfileobj(response, stream)
    with output.open("rb") as stream:
        actual = hashlib.file_digest(stream, "sha256").hexdigest()
    if actual != record["sha256"]:
        raise ValueError(f"Checksum mismatch for {output.name}")
    return output


def extract(archive, directory):
    destination = directory / archive.name.split(".", 1)[0]
    destination.mkdir()
    with tarfile.open(archive) as stream:
        stream.extractall(destination, filter="data")
    root, = destination.iterdir()
    return root


def download(lock, arch, directory):
    sources = lock["sources"]
    names = ["ffmpeg", "pyav", "speaches"]
    if arch == "amd64":
        names.extend(("ctranslate2", "cpu_features", "spdlog"))
    inputs = [(name, sources[name], directory) for name in names]
    for use, wheels in lock["platforms"][arch].items():
        inputs.extend((name, record, directory / use) for name, record in wheels.items())
    with ThreadPoolExecutor(max_workers=5) as executor:
        downloads = dict(executor.map(lambda item: (item[0], fetch(item[1], item[2])), inputs))
    for name in names:
        root = extract(downloads[name], directory)
        root.rename(directory / name)
    if arch == "amd64":
        for name in ("cpu_features", "spdlog"):
            submodule = directory / "ctranslate2" / "third_party" / name
            if submodule.exists():
                submodule.rmdir()
            (directory / name).rename(submodule)


def stage_speaches(source, output):
    upstream = source / "src/speaches"
    package = output / "python/speaches"
    for path in (
        "__init__.py", "api_types.py", "config.py", "hf_utils.py", "logger.py",
        "model_aliases.py", "model_manager.py", "model_registry.py", "text_utils.py",
        "executors/__init__.py", "executors/whisper/__init__.py",
        "executors/whisper/model_manager.py", "executors/whisper/utils.py",
        "routers/__init__.py", "routers/stt.py",
    ):
        target = package / path
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(upstream / path, target)
    dependencies = (upstream / "dependencies.py").read_text()
    prefix, completion, _ = dependencies.partition("\n\n@lru_cache\ndef get_completion_client(")
    before, piper, synthesis = prefix.partition("\n\n@lru_cache\ndef get_piper_model_manager(")
    _, security, after = synthesis.partition("\n\nsecurity = HTTPBearer()")
    if not (completion and piper and security):
        raise ValueError("Speaches dependency structure changed")
    kept = before + security + after
    for line in (
        "from httpx import ASGITransport, AsyncClient",
        "from openai import AsyncOpenAI",
        "from openai.resources.audio import AsyncSpeech, AsyncTranscriptions",
        "from openai.resources.chat.completions import AsyncCompletions",
        "from speaches.executors.kokoro.model_manager import KokoroModelManager",
        "from speaches.executors.piper.model_manager import PiperModelManager",
        "except av.error.ValueError as e:",
    ):
        if kept.count(line) != 1:
            raise ValueError(f"Speaches dependency patch no longer matches: {line}")
        replacement = "except av.error.FFmpegError as e:" if line.startswith("except") else ""
        kept = kept.replace(line, replacement)
    (package / "dependencies.py").write_text(kept.rstrip() + "\n")
    shutil.copy2(source / "model_aliases.json", output)
    license_path = output / "licenses/speaches/LICENSE"
    license_path.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(source / "LICENSE", license_path)
    audio_path = output / "python/faster_whisper/audio.py"
    audio = audio_path.read_text()
    if audio.count(', metadata_errors="ignore"') != 1:
        raise ValueError("The faster-whisper PyAV compatibility patch no longer matches")
    audio_path.write_text(audio.replace(', metadata_errors="ignore"', ""))


if __name__ == "__main__":
    operation, *args = sys.argv[1:]
    if operation == "download":
        manifest, architecture, target = args
        download(json.loads(Path(manifest).read_text()), architecture, Path(target))
    elif operation == "stage-speaches":
        stage_speaches(*(Path(arg) for arg in args))
    else:
        raise ValueError(f"Unknown operation: {operation}")
