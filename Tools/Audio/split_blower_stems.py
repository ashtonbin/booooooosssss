"""Extract phase-matched blower stems from the prepared, quantized engine loops.

python Tools/Audio/split_blower_stems.py --spec Tools/Audio/engine-loop-spec.json
The original rpm_*.wav files are never rewritten by this command. Each blower WAV
has exactly the original loop's length, sample rate, phase and amplitude scale.
The playback residual is original minus blower; do not normalize the stem alone.
"""
import argparse
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent / "vendor"))
import numpy as np
from scipy.io import wavfile


def rms(samples):
    return float(np.sqrt(np.mean(np.asarray(samples, dtype=np.float64) ** 2)))


def decode_pcm(samples):
    if samples.ndim != 1:
        raise ValueError("Prepared engine loops must be mono.")
    if samples.dtype != np.int16:
        raise ValueError("Prepared engine loops must be PCM16.")
    return samples.astype(np.float64) / 32768


def write_blower_stem(file, rate, pcm, item):
    """A smooth frequency mask performs circular, zero-phase tonal extraction.

    Because the source is an already spliced periodic loop, the DFT's periodic
    boundary is intentional. Filtering adds no causal delay or edge padding.
    The small selected families leave the low V8 firing band in the residual.
    """
    original = decode_pcm(pcm)
    frequencies = np.fft.rfftfreq(len(original), 1 / rate)
    mask = np.zeros(len(frequencies))
    measured = []
    for band in item.get("blowerBands", []):
        minimum, maximum = band["targetPeakHz"]
        # Calibrate to a local spectral peak within the measured source range.
        spectrum = np.abs(np.fft.rfft(original * np.hanning(len(original))))
        candidates = np.flatnonzero((frequencies >= minimum) & (frequencies <= maximum))
        if not len(candidates):
            raise ValueError("Blower target range contains no FFT bins.")
        peak = int(candidates[np.argmax(spectrum[candidates])])
        center = float(frequencies[peak])
        width, transition = band["halfWidthHz"], band["transitionHz"]
        distance = np.abs(frequencies - center)
        shoulder = np.clip((distance - width) / transition, 0, 1)
        selection = .5 + .5 * np.cos(np.pi * shoulder)
        mask = np.maximum(mask, selection)
        measured.append({"peakHz": center, "crankOrder": center / (item["rpm"] / 60),
            "halfWidthHz": width, "transitionHz": transition})
    stem = np.fft.irfft(np.fft.rfft(original) * mask, n=len(original))
    if np.max(np.abs(stem)) > .999:
        raise ValueError("Blower stem exceeds PCM16 range; do not normalize stems independently.")
    stem_pcm = np.clip(np.round(stem * 32768), -32768, 32767).astype(np.int16)
    path = Path(file).with_name("blower_" + Path(file).stem[4:] + ".wav")
    wavfile.write(path, rate, stem_pcm)
    quantized = decode_pcm(stem_pcm)
    residual = original - quantized
    original_spectrum = np.fft.rfft(original)
    stem_spectrum = np.fft.rfft(quantized)
    low = (frequencies >= 25) & (frequencies <= 600)
    denominator = max(float(np.sum(np.abs(original_spectrum[low]) ** 2)), 1e-15)
    low_fraction = float(np.sum(np.abs(stem_spectrum[low]) ** 2)) / denominator
    return {"blowerFile": path.name, "blowerRms": rms(quantized),
        "blowerToOriginalRms": rms(quantized) / max(rms(original), 1e-15),
        "blowerPeak": float(np.max(np.abs(quantized))),
        "blowerBandsMeasured": measured,
        "blowerLowBandEnergyFraction": low_fraction,
        "blowerQuantizationRms": rms(stem - quantized),
        "residualRms": rms(residual),
        "residualSeamStep": float(abs(residual[0] - residual[-1])),
        "stemReconstructionMaximumError": float(np.max(np.abs(original - (residual + quantized))))}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--spec", required=True)
    parser.add_argument("--output", default="Assets/Redline/Resources/EngineAudio")
    args = parser.parse_args()
    spec = json.loads(Path(args.spec).read_text(encoding="utf-8-sig"))
    out = Path(args.output)
    manifest_file = out / "Source.json"
    report = json.loads(manifest_file.read_text(encoding="utf-8-sig"))
    items = {item["rpm"]: item for item in spec["loops"]}
    for entry in report["loops"]:
        file = out / entry["file"]
        rate, pcm = wavfile.read(file)
        entry.update(write_blower_stem(file, rate, pcm, items[entry["rpm"]]))
    manifest_file.write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(json.dumps(report, indent=2))


if __name__ == "__main__":
    main()
