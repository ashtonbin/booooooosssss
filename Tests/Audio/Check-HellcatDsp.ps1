param([string]$OutputDirectory = 'Temp/RedlineAudioCheck')

$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath([IO.Path]::Combine($PSScriptRoot, '../..'))
$dspSource = [IO.Path]::Combine($projectRoot, 'Assets/Redline/Scripts/HellcatDsp.cs')
if (-not ('Redline.AudioSanity' -as [type])) {
    $testSource = @'
namespace Redline {
    using System.IO;
    public static class AudioSanity {
        public static float[] Steady(float rpm, float throttle, float load, float whine) {
            var dsp = new HellcatDsp(48000);
            var warmup = new float[96000];
            var result = new float[96000];
            dsp.Render(warmup, 2, rpm, throttle, load, 0, 0, .85f, 1, whine);
            dsp.Render(result, 2, rpm, throttle, load, 0, 0, .85f, 1, whine);
            return result;
        }
        public static double Rms(float[] data) {
            double sum = 0;
            foreach (float value in data) {
                if (float.IsNaN(value) || float.IsInfinity(value) || Math.Abs(value) >= 1)
                    throw new Exception("Audio contains invalid or clipped samples.");
                sum += value * value;
            }
            return Math.Sqrt(sum / data.Length);
        }
        public static double DifferenceRms(float[] a, float[] b) {
            double sum = 0;
            for (int i=0; i<a.Length; i++) { double d = a[i]-b[i]; sum += d*d; }
            return Math.Sqrt(sum/a.Length);
        }
        public static double PausedTailRms() {
            var dsp = new HellcatDsp(48000);
            var buffer = new float[96000];
            dsp.Render(buffer,2,6300,1,1,0,0);
            dsp.Render(buffer,2,6300,1,1,0,0,.85f,1,.28f,true);
            double sum=0;
            for(int i=buffer.Length-4800;i<buffer.Length;i++) sum+=buffer[i]*buffer[i];
            return Math.Sqrt(sum/4800);
        }
        public static void WriteWave(string path, float[] data) {
            using (var writer = new BinaryWriter(File.Create(path))) {
                writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
                writer.Write(36+data.Length*2);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
                writer.Write(16); writer.Write((short)1); writer.Write((short)2);
                writer.Write(48000); writer.Write(48000*4); writer.Write((short)4); writer.Write((short)16);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("data")); writer.Write(data.Length*2);
                foreach (float sample in data) writer.Write((short)(Math.Max(-1,Math.Min(1,sample))*32767));
            }
        }
        public static float[] Pull() {
            var dsp = new HellcatDsp(48000);
            var result = new float[48000*2*12];
            var block = new float[960];
            int shift=0;
            for(int frame=0; frame<1200; frame++) {
                double t=frame/100.0;
                float rpm=850, throttle=0, load=.1f;
                if(t>1 && t<10) {
                    double run=t-1;
                    shift=(int)(run/2.5);
                    rpm=(float)(2400+(run%2.5)/2.5*3900);
                    throttle=1; load=1;
                } else if(t>=10) { rpm=(float)(4800-(t-10)*1300); }
                dsp.Render(block,2,rpm,throttle,load,0,0,.85f,1,.28f,false,shift);
                Array.Copy(block,0,result,frame*960,960);
            }
            return result;
        }
    }
}
'@
    Add-Type -TypeDefinition ((Get-Content -LiteralPath $dspSource -Raw) + $testSource)
}

$idle = [Redline.AudioSanity]::Steady(850, 0, .1, .28)
$engine = [Redline.AudioSanity]::Steady(6300, 1, 1, 0)
$loaded = [Redline.AudioSanity]::Steady(6300, 1, 1, .28)
$maxBlower = [Redline.AudioSanity]::Steady(6300, 1, 1, 1)
$idleRms = [Redline.AudioSanity]::Rms($idle)
$engineRms = [Redline.AudioSanity]::Rms($engine)
$loadedRms = [Redline.AudioSanity]::Rms($loaded)
$defaultWhineRatio = [Redline.AudioSanity]::DifferenceRms($engine, $loaded) / $engineRms
$maxWhineRatio = [Redline.AudioSanity]::DifferenceRms($engine, $maxBlower) / $engineRms
$pausedTail = [Redline.AudioSanity]::PausedTailRms()
if ($idleRms -lt .02 -or $engineRms -lt .02) { throw 'The engine is unexpectedly quiet.' }
if ($loadedRms -lt $idleRms) { throw 'A full-load pull should be louder than idle.' }
if ($defaultWhineRatio -gt .15 -or $maxWhineRatio -gt .40) { throw 'The blower is too prominent relative to the V8.' }
if ($pausedTail -gt .00001) { throw 'Pause did not fade to silence.' }

$outputPath = [IO.Path]::GetFullPath([IO.Path]::Combine($projectRoot, $OutputDirectory))
[IO.Directory]::CreateDirectory($outputPath) | Out-Null
[Redline.AudioSanity]::WriteWave([IO.Path]::Combine($outputPath, 'v8-idle.wav'), $idle)
$pull = [Redline.AudioSanity]::Pull()
[Redline.AudioSanity]::Rms($pull) | Out-Null
[Redline.AudioSanity]::WriteWave([IO.Path]::Combine($outputPath, 'v8-pull-and-shifts.wav'), $pull)
[pscustomobject]@{
    Status = 'PASS'; IdleRMS = $idleRms; FullLoadRMS = $loadedRms
    DefaultBlowerToEngineRMS = $defaultWhineRatio
    MaximumBlowerToEngineRMS = $maxWhineRatio
    PausedTailRMS = $pausedTail; PreviewDirectory = $outputPath
} | ConvertTo-Json
