"""Voz local do Pimpolho (Kokoro, roda na CPU, sem internet).

Fala o mesmo "idioma" do Piper, pra o Core usar do mesmo jeito (Speech/TextToSpeech.cs):
  aberto:  kokoro_servidor.py --model M --voices V --voice pf_dora --speed 0.82 --json-input
           (uma linha JSON por fala: {"text": ..., "output_file": ...}; responde o caminho)
  simples: kokoro_servidor.py ... --output_file saida.wav   (texto no stdin)
Gera WAV PCM 16 bits mono; o tom do Pimpolho (mais agudo) o Core põe depois.
"""
import argparse
import json
import sys

import soundfile as sf
from kokoro_onnx import Kokoro


def main() -> int:
    p = argparse.ArgumentParser()
    p.add_argument("--model", required=True)
    p.add_argument("--voices", required=True)
    p.add_argument("--voice", default="pf_dora")
    p.add_argument("--speed", type=float, default=0.82)
    p.add_argument("--lang", default="pt-br")
    p.add_argument("--json-input", action="store_true")
    p.add_argument("--output_file")
    args = p.parse_args()

    kokoro = Kokoro(args.model, args.voices)

    def falar(texto: str, saida: str) -> None:
        audio, rate = kokoro.create(texto, voice=args.voice, speed=args.speed, lang=args.lang)
        sf.write(saida, audio, rate, subtype="PCM_16")

    if not args.json_input:
        falar(sys.stdin.read().strip() or "...", args.output_file)
        return 0

    for linha in sys.stdin:
        linha = linha.strip()
        if not linha:
            continue
        try:
            pedido = json.loads(linha)
            falar(pedido["text"], pedido["output_file"])
            print(pedido["output_file"], flush=True)
        except Exception as erro:  # uma fala ruim não derruba as próximas
            print(f"erro: {erro}", file=sys.stderr, flush=True)
            print("", flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
