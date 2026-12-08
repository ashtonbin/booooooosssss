"""Prepare steady sections of the supplied recording as phase-matched engine loops.

python Tools/Audio/prepare_engine_loops.py --input recording.wav --spec loops.json
The spec has a loops array with name, start, end, and rpm for each stable source region.
"""
import argparse
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent / "vendor"))
import numpy as np
from scipy import signal
from scipy.io import wavfile
from split_blower_stems import write_blower_stem


def rms(x):
    return float(np.sqrt(np.mean(np.asarray(x, dtype=np.float64) ** 2)))


def circular_splice(x, rate, rpm, minimum_seconds=0):
    """Choose a matching combustion phase, then overlap the seam without a silence gap."""
    overlap = int(rate * min(.025, 20 / rpm))
    minimum = int(rate * max(.10, min(.40, 180 / rpm), minimum_seconds))
    if len(x) < minimum + overlap * 3:
        raise ValueError("Loop region is too short for a stable phase-matched splice.")
    head = x[:overlap]
    begin = max(minimum, len(x) - int(rate * .35) - overlap)
    end = len(x) - overlap
    matches = signal.correlate(x[begin:end + overlap], head, mode="valid", method="fft")
    energy = np.convolve(x[begin:end + overlap] ** 2, np.ones(overlap), mode="valid")
    correlation = matches / np.sqrt(np.maximum(energy * np.sum(head ** 2), 1e-12))
    cut = begin + int(np.argmax(correlation))
    loop = np.copy(x[:cut])
    tail = x[cut:cut + overlap]
    fade = .5 - .5 * np.cos(np.linspace(0, np.pi, overlap))
    loop[:overlap] = tail * (1 - fade) + loop[:overlap] * fade
    return loop, float(np.max(correlation))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--input", required=True)
    parser.add_argument("--spec", required=True)
    parser.add_argument("--output", default="Assets/Redline/Resources/EngineAudio")
    args = parser.parse_args()
    rate, recording = wavfile.read(args.input)
    original_dtype = recording.dtype
    recording = recording.astype(np.float64)
    if np.issubdtype(original_dtype, np.integer):
        recording /= max(abs(np.iinfo(original_dtype).min), np.iinfo(original_dtype).max)
    if recording.ndim > 1:
        recording = recording.mean(axis=1)
    if rate != 48000:
        from math import gcd
        divisor = gcd(rate, 48000)
        recording = signal.resample_poly(recording, 48000 // divisor, rate // divisor)
        rate = 48000
    # Remove microphone handling/DC, retain the V8's weight, and soften harsh recording fizz.
    recording = signal.sosfiltfilt(signal.butter(2, 29, "highpass", fs=rate, output="sos"), recording)
    recording = signal.sosfiltfilt(signal.butter(3, 6500, "lowpass", fs=rate, output="sos"), recording)
    bass = signal.sosfiltfilt(signal.butter(2, 185, "lowpass", fs=rate, output="sos"), recording)
    recording += bass * (10 ** (2.5 / 20) - 1)
    spec = json.loads(Path(args.spec).read_text(encoding="utf-8-sig"))
    out = Path(args.output)
    out.mkdir(parents=True, exist_ok=True)
    report = {"source": spec.get("source"), "sampleRate": rate, "loops": []}
    for item in spec["loops"]:
        start, end, rpm = item["start"], item["end"], item["rpm"]
        region = recording[int(start * rate):int(end * rate)]
        if item.get("needsDechirp", False):
            # Re-time a short sweep by its integrated crank phase. The extracted
            # instrument then holds its note instead of revving on each loop.
            rpm_start, rpm_end = item["rpmStart"], item["rpmEnd"]
            duration = len(region) / rate
            slope = (rpm_end - rpm_start) / duration
            output_duration = duration * (rpm_start + rpm_end) * .5 / rpm
            output_time = np.arange(int(output_duration * rate)) / rate
            if abs(slope) < 1e-6:
                input_time = output_time * rpm / rpm_start
            else:
                input_time = (np.sqrt(rpm_start ** 2 + 2 * slope * rpm * output_time) - rpm_start) / slope
            region = np.interp(input_time * rate, np.arange(len(region)), region)
        region -= np.mean(region)
        # Loaded pulls contain much more microphone/wind energy than the close idle
        # recording. Remove it per anchor rather than making all RPMs sound bassy.
        # Filtering after pitch stabilization keeps this cutoff in the bank's native
        # RPM domain, with no change to the existing low/mid recordings.
        low_cut = item.get("lowCutHz", 0)
        if low_cut:
            region = signal.sosfiltfilt(signal.butter(2, low_cut, "highpass", fs=rate, output="sos"), region)
        if rms(region) < .001:
            raise ValueError("Source region is effectively silent: " + item["name"])
        # Gentle saturation evens out individual combustion hits, rather than a pumping gate.
        region = np.tanh(region / rms(region) * .23)
        loop, match = circular_splice(region, rate, rpm, item.get("minimumLoopSeconds", 0))
        loop -= np.mean(loop)
        loop *= .19 / max(rms(loop), 1e-6)
        if np.max(np.abs(loop)) > .9:
            loop *= .9 / np.max(np.abs(loop))
        file = out / ("rpm_" + str(int(rpm)).zfill(4) + ".wav")
        pcm = np.round(loop * 32767).astype(np.int16)
        wavfile.write(file, rate, pcm)
        report["loops"].append({"file": file.name, "sourceStart": start, "sourceEnd": end,
            "referenceRpm": rpm, "rpm": rpm, "gain": 1, "seconds": len(loop) / rate, "seamCorrelation": match,
            "pitchStabilized": item.get("needsDechirp", False),
            "lowCutHz": low_cut,
            "rms": rms(loop), "peak": float(np.max(np.abs(loop))),
            "seamStep": float(abs(loop[0] - loop[-1])),
            **write_blower_stem(file, rate, pcm, item)})
    (out / "Source.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(json.dumps(report, indent=2))


if __name__ == "__main__":
    main()
