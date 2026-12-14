import sys
import os
import re
import argparse
import asyncio

def clean_dialogue(text: str) -> str:
    # Strip asterisks *actions*
    cleaned = re.sub(r"\*.*?\*", " ", text)
    # Strip parentheticals (stage directions)
    cleaned = re.sub(r"\(.*?\)", " ", cleaned)
    # Strip pause/macro tags
    cleaned = cleaned.replace("<pause>", " ").replace("<br>", " ").replace("\n", " ")
    # Normalize whitespace
    cleaned = re.sub(r"\s+", " ", cleaned).strip()
    return cleaned

async def synthesize_edge(text: str, voice: str, output_path: str):
    import edge_tts
    # Pacing: -4% relaxed rate, +1Hz vocal warmth
    communicate = edge_tts.Communicate(text, voice, rate="-4%", pitch="+1Hz")
    await communicate.save(output_path)

def synthesize_kokoro(text: str, voice: str, output_path: str):
    import soundfile as sf
    from kokoro_onnx import Kokoro
    model_p = r"C:\Users\admin\kokoro\kokoro-v0_19.onnx"
    voices_p = r"C:\Users\admin\kokoro\voices.bin"
    kokoro = Kokoro(model_p, voices_p)
    samples, sample_rate = kokoro.create(text, voice=voice, speed=0.96, lang="en-us")
    sf.write(output_path, samples, sample_rate)

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--text", required=True)
    parser.add_argument("--voice", default="en-US-AvaMultilingualNeural")
    parser.add_argument("--output", required=True)
    args = parser.parse_args()

    cleaned = clean_dialogue(args.text)
    if not cleaned:
        cleaned = "Hey there..."

    voice = args.voice.strip()

    # Kokoro voice check
    kokoro_voices = ["af_heart", "af_bella", "af_nicole", "af_sarah", "af_sky", "am_adam", "am_michael", "bf_emma", "bf_isabella", "bm_george", "bm_lewis", "af"]
    if voice.lower() in kokoro_voices:
        synthesize_kokoro(cleaned, voice.lower(), args.output)
    else:
        # Fallback / High-end Multilingual Neural Voice
        asyncio.run(synthesize_edge(cleaned, voice, args.output))

    print(f"DONE:{args.output}")

if __name__ == "__main__":
    main()
