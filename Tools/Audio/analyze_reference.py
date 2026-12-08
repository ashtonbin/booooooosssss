import sys, json
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent/'vendor'))
import numpy as np
from scipy.io import wavfile
from scipy import signal
from PIL import Image, ImageDraw, ImageFont
ROOT=Path(__file__).resolve().parents[2]
OUT=ROOT/'Temp/RedlineReference'
sr,y=wavfile.read(OUT/'source.wav')
# Narrow-band low end resolves stable firing harmonics; broad band exposes chirps and speech transients.
for name,start,end,cap in [('overview',12,132,1600),('reference56',52,100,1200),('reference56wide',52,100,8000),('zoomlow',54,76,700),('zoomhigh',80,92,1500)]:
    f,t,z=signal.stft(y[int(start*sr):int(end*sr)],sr,nperseg=8192,noverlap=7168)
    db=20*np.log10(np.maximum(abs(z),1e-6)); db=db[f<=cap]
    v=np.clip((db+70)/65,0,1)
    # Blue-cyan-yellow simple thermal palette.
    rgb=np.zeros((*v.shape,3),dtype=np.uint8)
    rgb[:,:,0]=(np.clip(2*v-0.55,0,1)*255).astype('u1')
    rgb[:,:,1]=(np.clip(1.5*v-0.12,0,1)*255).astype('u1')
    rgb[:,:,2]=(np.clip(0.6+v-1.4*v*v,0,1)*255).astype('u1')
    im=Image.fromarray(rgb[::-1]).resize((1400,600))
    canvas=Image.new('RGB',(1500,690),'#12191e');canvas.paste(im,(75,40));d=ImageDraw.Draw(canvas)
    for sec in np.arange(np.ceil(start/2)*2,end,2):
        xx=75+(sec-start)/(end-start)*1400
        d.line((xx,640,xx,645),fill='white'); d.text((xx-9,650),str(int(sec)),fill='white')
    for hz in np.linspace(0,cap,9):
        yy=640-hz/cap*600
        d.text((5,yy-6),str(int(hz))+'Hz',fill='white')
    d.text((75,10),name+' | '+str(start)+'-'+str(end)+'s | dB scale -70 to -5',fill='white')
    canvas.save(OUT/(name+'.png'))
rows=[]
for s in np.arange(14,130,.5):
    clip=y[int(s*sr):int((s+1.5)*sr)]
    f,p=signal.welch(clip,sr,nperseg=32768)
    peaks,_=signal.find_peaks(p)
    peaks=peaks[(f[peaks]>20)&(f[peaks]<1500)]
    best=peaks[np.argsort(p[peaks])[-10:][::-1]]
    low=sum(p[(f>20)&(f<600)]); high=sum(p[(f>1000)&(f<8000)])
    rows.append({'start':float(s),'rms':float(np.sqrt(np.mean(clip*clip))),'peaksHz':np.round(f[best],2).tolist(),'lowHighDb':float(10*np.log10((low+1e-9)/(high+1e-9)))})
(OUT/'spectral-windows.json').write_text(json.dumps(rows,indent=2))
print('Wrote spectrograms and spectral-windows.json')
for row in rows:
    if int(row['start']*2)%4==0: print(row)
# Harmonic-comb tracking: firing frequency, not the much louder wind/mic rumble.
from scipy.ndimage import median_filter
f,t,z=signal.stft(y,sr,nperseg=12000,noverlap=9600,nfft=32768)
p=abs(z)**2
freq_candidates=np.arange(40,451,.25)
ks=np.arange(1,7)
idx=np.rint(freq_candidates[:,None]*ks[None,:]/(sr/32768)).astype(int)
weights=1/np.sqrt(ks)
track=[]
for col,sec in enumerate(t):
    if sec<14 or sec>131: continue
    power=p[:,col]
    smooth=median_filter(power,size=43)
    contrast=np.log(np.maximum(power/(smooth+1e-10),.3))
    # Broad maximum across each harmonic's neighbouring bins tolerates small rev changes.
    score=np.zeros(len(freq_candidates))
    for offset in [-1,0,1]:
        score=np.maximum(score,np.sum(contrast[idx+offset]*weights,axis=1))
    score-=np.maximum(0,np.log(freq_candidates/110))*.6
    best=int(np.argmax(score))
    track.append([float(sec),float(freq_candidates[best]),float(score[best])])
np.savetxt(OUT/'firing-track.csv',np.array(track),delimiter=',',header='seconds,firing_hz,confidence',comments='')
tr=np.array(track)
for a,b in [(54.5,56.1),(58.0,58.3),(64,64.4),(65.3,65.7),(67,67.4),(68.8,69.6),(70,71),(72,73),(74,75),(80.5,80.9),(81.7,82.1),(83.5,83.8),(84.7,85.0),(86.7,87.0),(88.7,89.1),(92.5,93.3),(116.2,116.6),(120.5,121),(124.5,125.2)]:
    tt=tr[(tr[:,0]>=a)&(tr[:,0]<=b)]
    print(a,b,'firingHz',np.round(tt[:,1],1).tolist(),'RPM median',round(np.median(tt[:,1])*15),'CV',round(np.std(tt[:,1])/np.mean(tt[:,1]),3),'confidence',round(np.mean(tt[:,2]),2))
anchors=[
 {'name':'idle','start':55.0,'end':56.1,'referenceRpmEstimate':930,'confidence':'medium','basis':'Dominant62.3Hz firingpartial and123.8Hz harmonic; stable tail of idle.'},
 {'name':'low_optional','start':16.5,'end':17.8,'referenceRpmEstimate':1470,'confidence':'medium','basis':'98.1Hz stable firingfamily after engine start; outside requested56s viewpoint, same engine.'},
 {'name':'mid','start':57.9,'end':58.25,'referenceRpmEstimate':3280,'confidence':'medium','basis':'Rotational harmoniccomb54.7Hz, observedorders1,3,4,5,6,8,9.'},
 {'name':'upper_mid','start':86.05,'end':86.4,'referenceRpmEstimate':4700,'confidence':'low','basis':'Blower tone1002-1031Hz; same loadedpull ashigh, estimated~13throtationalorder. Dechirp~3%.'},
 {'name':'high','start':82.7,'end':83.08,'referenceRpmEstimate':6000,'confidence':'medium-low','basis':'Blower tone~1305Hz andenginefamily~200.7/501.7Hz suggestrotational100.3Hz. Plateaubefore83.15shift.'},
]
for a in anchors:
 seg=y[int(a['start']*sr):int(a['end']*sr)]
 a['rms']=float(np.sqrt(np.mean(seg*seg)));a['peak']=float(np.max(abs(seg)))
report={'source':{'url':'https://www.youtube.com/watch?v=nvCuu43W9no','title':'Dodge Demon170 ENGINE RAW AUDIO','channel':'PhilipBlank','durationSeconds':len(y)/sr},'method':'Signalanalysisandvisualspectrograminspection; noaurallisteningclaim. RPMvaluesareuncalibratedestimates, not tachreadings.','anchors':anchors,'preparationNotes':['Dominantwind/microphonerumblebelow~80Hz contaminatesloaded80+section; prefera30Hzgentlehighpassanddynamiclowbandhandling, nothard80Hzcut.','Keepnativeblowerbutreduce~600-1600Hzloadedtone soithaslessRMSthan20-600Hzrumble.','Avoidsourceinherentgearshift83.15-83.4s and87.5-87.8s whencreatingstationaryloops.','Usephasealignedseamcrossfade, normRMSbybank, thenruntimeequalpowercrossfades.','Loop82.7-83.08s hasonly~1%pitchdrift; mid57.9-58.25s ~2-3%, uppermid86.05-86.4s~3%.']}
(OUT/'loop-candidates.json').write_text(json.dumps(report,indent=2))
print(json.dumps(report,indent=2))
# Final four-bank extraction contract for the game integration. Low anchor is a short rising segment.
loop_spec=[
 {'name':'idle','start':55.0,'end':56.1,'rpm':900,'rpmStart':945,'rpmEnd':915,'needsDechirp':False},
 {'name':'low','start':56.90,'end':57.10,'rpm':1800,'rpmStart':1450,'rpmEnd':1950,'needsDechirp':True},
 {'name':'mid','start':57.9,'end':58.25,'rpm':3300,'rpmStart':3300,'rpmEnd':3230,'needsDechirp':True},
 {'name':'high','start':82.70,'end':83.08,'rpm':6000,'rpmStart':6000,'rpmEnd':5960,'needsDechirp':False},
]
(OUT/'loop-spec.json').write_text(json.dumps(loop_spec,indent=2))
print('Final loop-spec.json written. Low anchor requiresordertracking/pitchstabilization.')
