import os
import re
import sys
import argparse
from pathlib import Path


def clean_dialogue(text: str) -> str:
    cleaned = re.sub(r"\*.*?\*", " ", text)
    cleaned = re.sub(r"\(.*?\)", " ", cleaned)
    cleaned = cleaned.replace("<pause>", " ").replace("<br>", " ").replace("\n", " ")
    return re.sub(r"\s+", " ", cleaned).strip()


def find_kokoro_assets():
    home = Path.home()
    search_dirs = [
        home / "HavenSuite" / "models" / "voices",
        home / "kokoro",
        Path("./models/voices"),
    ]
    for d in search_dirs:
        if not d.exists():
            continue
        for model_name in ("kokoro-v1.0.onnx", "kokoro-v0_19.onnx"):
            m = d / model_name
            v = d / "voices-v1.0.bin"
            if not v.exists():
                v = d / "voices.bin"
            if m.exists() and v.exists():
                return str(m), str(v)
    return None, None


def synthesize_kokoro(text: str, voice: str, output_path: str):
    import soundfile as sf
    from kokoro_onnx import Kokoro

    model_p, voices_p = find_kokoro_assets()
    if not model_p or not voices_p:
        raise FileNotFoundError("Local Kokoro ONNX assets not found in ~/HavenSuite/models/voices or ~/kokoro")

    kokoro = Kokoro(model_p, voices_p)
    samples, sample_rate = kokoro.create(text, voice=voice, speed=0.96, lang="en-us")
    sf.write(output_path, samples, sample_rate)


def main():
    parser = argparse.ArgumentParser(description="Sanctuary 100% Offline Local Kokoro Voice Synthesizer")
    parser.add_argument("--text", required=True)
    parser.add_argument("--voice", default="af_heart")
    parser.add_argument("--output", required=True)
    args = parser.parse_args()

    cleaned = clean_dialogue(args.text) or "Hey there..."
    voice = args.voice.strip().lower()

    kokoro_voices = {
        "af_heart", "af_bella", "af_nicole", "af_sarah", "af_sky",
        "am_adam", "am_michael", "bf_emma", "bf_isabella", "bm_george", "bm_lewis", "af"
    }
    if voice not in kokoro_voices:
        voice = "af_heart"

    # Strict offline synthesis — zero cloud TTS calls
    synthesize_kokoro(cleaned, voice, args.output)
    print(f"DONE:{args.output}")


if __name__ == "__main__":
    main()
