"""Verify the real sampled DSP output from Check-SampledEngine.ps1."""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent / "vendor"))
import numpy as np
from scipy.io import wavfile


directory = Path(sys.argv[1] if len(sys.argv) > 1 else "Temp/SampledEngineCheck")
levels = {}
signals = {}
for name in ("whine-0", "whine-default", "whine-1", "whine-isolated"):
    rate, pcm = wavfile.read(directory / (name + ".wav"))
    samples = pcm[:, 0].astype(np.float64) / 32768
    signals[name] = samples
    frequencies = np.fft.rfftfreq(len(samples), 1 / rate)
    power = np.abs(np.fft.rfft(samples * np.hanning(len(samples)))) ** 2

    def band(low, high):
        return float(np.sum(power[(frequencies >= low) & (frequencies < high)]))

    levels[name] = {
        "rms": float(np.sqrt(np.mean(samples ** 2))),
        "peak": float(np.max(np.abs(samples))),
        "v8Energy": band(25, 600),
        "blowerEnergy": band(1230, 1410) + band(2470, 2790) + band(3740, 4160),
    }

off, normal, full = [levels[name] for name in ("whine-0", "whine-default", "whine-1")]
blower_range_db = 10 * np.log10(full["blowerEnergy"] / off["blowerEnergy"])
v8_change_db = 10 * np.log10(full["v8Energy"] / off["v8Energy"])
full_blower = signals["whine-1"] - signals["whine-0"]
default_blower = signals["whine-default"] - signals["whine-0"]
gain_range_db = 20 * np.log10(np.sqrt(np.mean(full_blower**2)) / np.sqrt(np.mean(default_blower**2)))
reconstruction_error = float(np.max(np.abs(full_blower-signals["whine-isolated"])))
assert off["blowerEnergy"] < normal["blowerEnergy"] < full["blowerEnergy"], "Whine must increase monotonically."
assert abs(gain_range_db-20*np.log10(1/.22))<.1, "Whine level must follow its selected gain."
assert reconstruction_error < 3/32768, "Changing the blower must leave the exhaust unchanged."
assert levels["whine-isolated"]["rms"]>.06, "Full blower volume must remain clearly audible."
assert abs(v8_change_db) < .5, "Whine control must preserve the V8's low-frequency weight."
assert all(value["peak"] < .9 for value in levels.values()), "Output must retain headroom."
report = {"status": "PASS", "blowerAdjustmentDb": float(blower_range_db),
          "defaultToFullBlowerGainDb":float(gain_range_db),"stemReconstructionError":reconstruction_error,
          "v8ChangeDb": float(v8_change_db), "levels": levels}
(directory / "whine-mix-report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
print(json.dumps(report, indent=2))
