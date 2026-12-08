"""Check exhaust character and long-drive consistency using the real prepared bank."""
import json
import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).parent/"vendor"))
import numpy as np
from scipy.io import wavfile

directory=Path(sys.argv[1])
levels={}
for rpm in (850,1800,3300,4700,6000):
    rate,pcm=wavfile.read(directory/f"loaded-rpm-{rpm}.wav")
    samples=pcm[:,0].astype(float)/32768
    frequency=np.fft.rfftfreq(len(samples),1/rate)
    power=abs(np.fft.rfft(samples*np.hanning(len(samples))))**2
    low=(frequency>=25)&(frequency<100)
    voice=(frequency>=100)&(frequency<1250)
    body=(frequency>=25)&(frequency<1250)
    levels[rpm]={"rms":float(np.sqrt(np.mean(samples*samples))),
                 "sub100Fraction":float(power[low].sum()/power.sum()),
                 "combustionFraction":float(power[voice].sum()/power.sum()),
                 "bodyCentroidHz":float((power[body]*frequency[body]).sum()/power[body].sum())}

rate,pcm=wavfile.read(directory/"extended-engine-drive.wav")
samples=pcm[:,0].astype(float)/32768
def rms(a,b):
    section=samples[int(a*rate):int(b*rate)]
    return float(np.sqrt(np.mean(section*section)))
stable_change=20*np.log10(rms(86,90)/rms(65,69))
assert levels[6000]["sub100Fraction"]<.05,"The high engine bank is dominated by low wind/idle-like noise."
assert levels[6000]["combustionFraction"]>.65,"Loaded high RPM must retain combustion/exhaust presence."
assert levels[6000]["bodyCentroidHz"]>levels[3300]["bodyCentroidHz"]*1.1,"The engine must rise in character into the upper RPM bank."
assert levels[6000]["rms"]>levels[3300]["rms"]*.9,"The V8 must not fade away as the blower recording gets stronger."
assert abs(stable_change)<.3,"The engine loses energy or changes character during sustained RPM."
assert rms(39,44)>rms(1,2.8)*1.4,"Loaded driving must have a stronger voice than idle."
assert rms(39,44)>rms(53,54.5)*1.25,"Lifting must release the loaded roar."
report={"status":"PASS","steadyHighRpmChangeDb":float(stable_change),"levels":levels,
        "loadedRms":rms(39,44),"idleRms":rms(1,2.8),"liftRms":rms(53,54.5)}
(directory/"engine-rise-report.json").write_text(json.dumps(report,indent=2),encoding="utf-8")
print(json.dumps(report,indent=2))
