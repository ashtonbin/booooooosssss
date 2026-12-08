param(
    [string]$ProjectRoot = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent),
    [string]$BankManifest = '',
    [string]$UnityEditorRoot = 'C:/Program Files/Unity/Hub/Editor/6000.3.21f1/Editor'
)
$ErrorActionPreference = 'Stop'
$checkDirectory = Join-Path $ProjectRoot 'Temp/SampledEngineCheck'
New-Item -ItemType Directory -Path $checkDirectory -Force | Out-Null
$assembly = Join-Path $checkDirectory 'SampledEnginePure.dll'
$source = Join-Path $ProjectRoot 'Assets/Redline/Scripts/SampledEngineDsp.cs'
$runtime = Join-Path $UnityEditorRoot 'Data/NetCoreRuntime/dotnet.exe'
$compiler = Join-Path $UnityEditorRoot 'Data/DotNetSdkRoslyn/csc.dll'
$framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
& $runtime $compiler /nologo /target:library "/out:$assembly" "/reference:$framework/mscorlib.dll" "/reference:$framework/System.dll" $source
if ($LASTEXITCODE -ne 0) { throw 'Sampled engine compilation failed.' }
Add-Type -Path $assembly
$testSource = @'
using System;
using System.IO;
using System.Collections.Generic;
using Redline;
namespace RedlineAudioChecks {
    public sealed class Results {
        public string Status = "PASS";
        public double Pitch900Hz, Pitch2000Hz, Pitch3600Hz, Pitch6400Hz;
        public double IdleRms, LoadedRms, PausedRms;
        public double RawSeamStep, SmoothedSeamStep, SweepMaximumStep;
        public double FullLoadPeak;
        public long AllocatedRenderBytes = -1;
    }
    public static class Checks {
        const int Rate = 48000;
        static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
        static float[] Tone(float rpm, double seconds) {
            int n = (int)(Rate * seconds);
            var samples = new float[n];
            double frequency = rpm / 60.0 * 2;
            for (int i = 0; i < n; i++) {
                double phase = Math.PI * 2 * frequency * i / Rate;
                samples[i] = (float)(Math.Sin(phase) * .2 + Math.Sin(phase * 2) * .025);
            }
            return samples;
        }
        static EngineSampleLoop[] Bank() {
            return new[] {
                new EngineSampleLoop(Tone(900, 1), Rate, 900, 1, 0),
                new EngineSampleLoop(Tone(1800, 1), Rate, 1800, 1, 0),
                new EngineSampleLoop(Tone(3600, 1), Rate, 3600, 1, 0),
                new EngineSampleLoop(Tone(5400, 1), Rate, 5400, 1, 0)
            };
        }
        public static double Rms(float[] data, int tailSamples) {
            double sum = 0;
            int start = tailSamples > 0 ? Math.Max(0, data.Length - tailSamples) : 0;
            for (int i = start; i < data.Length; i++) sum += data[i] * data[i];
            return Math.Sqrt(sum / (data.Length - start));
        }
        static double MaxStep(float[] data) {
            double maximum = 0;
            for (int i = 2; i < data.Length; i += 2) maximum = Math.Max(maximum, Math.Abs(data[i] - data[i - 2]));
            return maximum;
        }
        static double Pitch(SampledEngineDsp dsp, float rpm) {
            var buffer = new float[Rate * 2];
            dsp.Render(buffer, 2, rpm, 1, 1, 0, 0);
            dsp.Render(buffer, 2, rpm, 1, 1, 0, 0);
            int crossings = 0;
            for (int i = 2; i < buffer.Length; i += 2) if (buffer[i - 2] <= 0 && buffer[i] > 0) crossings++;
            Require(Math.Abs(crossings - rpm / 30.0) < 2.1, "The source pitch did not follow RPM at " + rpm);
            return crossings;
        }
        public static Results Run() {
            var r = new Results();
            var dsp = new SampledEngineDsp(Rate, Bank());
            r.Pitch900Hz = Pitch(dsp, 900); r.Pitch2000Hz = Pitch(dsp, 2000);
            r.Pitch3600Hz = Pitch(dsp, 3600); r.Pitch6400Hz = Pitch(dsp, 6400);
            var buffer = new float[Rate * 2];
            dsp.Render(buffer, 2, 3000, 0, 0, 0, 0); dsp.Render(buffer, 2, 3000, 0, 0, 0, 0);
            r.IdleRms = Rms(buffer, 0);
            dsp.Render(buffer, 2, 3000, 1, 1, 0, 0); dsp.Render(buffer, 2, 3000, 1, 1, 0, 0);
            r.LoadedRms = Rms(buffer, 0);
            Require(r.LoadedRms > r.IdleRms * 1.35, "Loaded engine must sound louder than coast at the same RPM.");
            foreach (float value in buffer) {
                Require(!float.IsNaN(value) && !float.IsInfinity(value) && Math.Abs(value) < .9, "Nonfinite or clipped output.");
                r.FullLoadPeak = Math.Max(r.FullLoadPeak, Math.Abs(value));
            }
            dsp.Render(buffer, 2, 3000, 1, 1, 0, 0, .85f, 1, .28f, true);
            r.PausedRms = Rms(buffer, 4800);
            Require(r.PausedRms < .000001, "Pause must fade the engine to silence.");
            float[] roughLoop = Tone(1800, .173);
            var raw = new SampledEngineDsp(Rate, new[] { new EngineSampleLoop(roughLoop, Rate, 1800, 1, 0) });
            var smooth = new SampledEngineDsp(Rate, new[] { new EngineSampleLoop(roughLoop, Rate, 1800, 1, 10) });
            raw.Render(buffer, 2, 1800, 1, 1, 0, 0); raw.Render(buffer, 2, 1800, 1, 1, 0, 0); r.RawSeamStep = MaxStep(buffer);
            smooth.Render(buffer, 2, 1800, 1, 1, 0, 0); smooth.Render(buffer, 2, 1800, 1, 1, 0, 0); r.SmoothedSeamStep = MaxStep(buffer);
            Require(r.SmoothedSeamStep < r.RawSeamStep * .60, "Seam overlap must suppress a recording's loop discontinuity.");
            dsp = new SampledEngineDsp(Rate, Bank());
            var small = new float[1024];
            float previous = 0;
            for (int block = 0; block < 800; block++) {
                dsp.Render(small, 2, 800 + block * 8, 1, 1, 0, 0, .85f, 1, .28f, false, block >= 400 ? 1 : 0);
                for (int i = 0; i < small.Length; i += 2) {
                    r.SweepMaximumStep = Math.Max(r.SweepMaximumStep, Math.Abs(small[i] - previous)); previous = small[i];
                }
            }
            Require(r.SweepMaximumStep < .08, "RPM-band transitions or shifts introduced a sharp click.");
            // When exposed by the host CLR, measure only repeated Render calls: all
            // arrays, bank construction and test infrastructure live outside this span.
            var allocationMethod = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Type.EmptyTypes);
            if (allocationMethod != null) {
                var allocated = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), allocationMethod);
                dsp.Render(small, 2, 3000, 1, 1, 0, 0);
                long before = allocated();
                for (int i = 0; i < 1000; i++) dsp.Render(small, 2, 3000, 1, 1, 0, 0);
                r.AllocatedRenderBytes = allocated() - before;
                Require(r.AllocatedRenderBytes == 0, "Render allocated on the audio thread.");
            }
            return r;
        }
        public static float[] ReadMonoWave(string file, out int sampleRate) {
            using (var reader = new BinaryReader(File.OpenRead(file))) {
                Require(new string(reader.ReadChars(4)) == "RIFF", "Expected RIFF WAV: " + file);
                reader.ReadInt32(); Require(new string(reader.ReadChars(4)) == "WAVE", "Expected WAV: " + file);
                int format = 0, channels = 0, bits = 0; sampleRate = 0; byte[] bytes = null;
                while (reader.BaseStream.Position + 8 <= reader.BaseStream.Length) {
                    string name = new string(reader.ReadChars(4)); int size = reader.ReadInt32();
                    long end = reader.BaseStream.Position + size;
                    Require(size >= 0 && end <= reader.BaseStream.Length, "Malformed WAV chunk.");
                    if (name == "fmt ") {
                        format = reader.ReadUInt16(); channels = reader.ReadUInt16(); sampleRate = reader.ReadInt32();
                        reader.ReadInt32(); reader.ReadUInt16(); bits = reader.ReadUInt16();
                        if (format == 65534 && size >= 40) { reader.ReadUInt16(); reader.ReadUInt16(); reader.ReadInt32(); format = reader.ReadUInt16(); }
                    } else if (name == "data") bytes = reader.ReadBytes(size);
                    reader.BaseStream.Position = end + (size & 1);
                }
                Require(bytes != null && channels > 0 && sampleRate > 0, "WAV has no decoded audio.");
                Require((format == 1 && (bits == 16 || bits == 24 || bits == 32)) || (format == 3 && bits == 32), "Use PCM16/24/32 or float32 WAV.");
                int width = bits / 8, frames = bytes.Length / width / channels;
                var result = new float[frames];
                for (int i = 0; i < frames; i++) {
                    double sum = 0;
                    for (int c = 0; c < channels; c++) {
                        int offset = (i * channels + c) * width;
                        if (format == 3) sum += BitConverter.ToSingle(bytes, offset);
                        else if (bits == 16) sum += BitConverter.ToInt16(bytes, offset) / 32768.0;
                        else if (bits == 24) { int sample = bytes[offset] | bytes[offset + 1] << 8 | bytes[offset + 2] << 16; if ((sample & 0x800000) != 0) sample |= unchecked((int)0xff000000); sum += sample / 8388608.0; }
                        else sum += BitConverter.ToInt32(bytes, offset) / 2147483648.0;
                    }
                    result[i] = (float)(sum / channels);
                }
                return result;
            }
        }
        public static EngineSampleLoop LoadLoop(string file, string blowerFile, float rpm, float gain) {
            int rate, blowerRate;
            float[] mono = ReadMonoWave(file, out rate);
            float[] blower = string.IsNullOrEmpty(blowerFile) ? null : ReadMonoWave(blowerFile, out blowerRate);
            return new EngineSampleLoop(mono, rate, rpm, gain, 0, blower);
        }
        static float[] Steady(EngineSampleLoop[] bank, float whine, float rumble, float rpm = 6000) {
            var dsp = new SampledEngineDsp(Rate, bank);
            var buffer = new float[Rate * 2];
            for (int i = 0; i < 3; i++) dsp.Render(buffer, 2, rpm, 1, 1, 0, 0, .8f, rumble, whine);
            return buffer;
        }
        public static void CheckWhineControl(string directory, EngineSampleLoop[] bank) {
            float[] off = Steady(bank, 0, 1), normal = Steady(bank, .22f, 1), full = Steady(bank, 1, 1);
            float[] isolated = Steady(bank, 1, 0), silent = Steady(bank, 0, 0);
            Require(Rms(isolated, 0) > .005, "The actual recording must have an independently audible blower stem.");
            Require(Rms(silent, 4800) < .000001, "Zero rumble and zero whine must fully silence both stems.");
            var difference = new float[off.Length];
            for (int i = 0; i < off.Length; i++) difference[i] = full[i] - off[i];
            Require(Rms(difference, 0) > .005, "Whine zero and one must audibly differ with the real bank.");
            WriteWave(Path.Combine(directory, "whine-0.wav"), off);
            WriteWave(Path.Combine(directory, "whine-default.wav"), normal);
            WriteWave(Path.Combine(directory, "whine-1.wav"), full);
            WriteWave(Path.Combine(directory, "whine-isolated.wav"), isolated);
            // Abrupt control edits must be smoothed across adjacent samples/blocks.
            var dsp = new SampledEngineDsp(Rate, bank);
            var buffer = new float[960];
            for (int i = 0; i < 100; i++) dsp.Render(buffer, 2, 6000, 1, 1, 0, 0, .8f, 1, 0);
            float previous = buffer[buffer.Length - 2];
            dsp.Render(buffer, 2, 6000, 1, 1, 0, 0, .8f, 1, 1);
            Require(Math.Abs(buffer[0] - previous) < .10, "Changing blower volume introduced a block-boundary click.");
            Console.WriteLine("Recorded blower: isolated RMS=" + Rms(isolated, 0).ToString("F5")
                + ", both controls at zero=" + Rms(silent, 4800).ToString("G3"));
        }
        static void WriteWave(string path, float[] samples) {
            using (var writer = new BinaryWriter(File.Create(path))) {
                writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + samples.Length * 2);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16);
                writer.Write((short)1); writer.Write((short)2); writer.Write(Rate); writer.Write(Rate * 4); writer.Write((short)4); writer.Write((short)16);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("data")); writer.Write(samples.Length * 2);
                foreach (float sample in samples) writer.Write((short)(Math.Max(-1, Math.Min(1, sample)) * 32767));
            }
        }
        public static void CheckExtendedDrive(string directory, EngineSampleLoop[] bank) {
            const int seconds = 91;
            var all = new float[Rate * seconds * 2];
            var block = new float[960];
            var dsp = new SampledEngineDsp(Rate, bank);
            for (int frame=0; frame<Rate*seconds; frame+=480) {
                double t=frame/(double)Rate;
                float rpm, throttle=1, load=1, speed=40; int shift=0;
                if (t<3) { rpm=850; throttle=load=speed=0; }
                else if (t<12) { rpm=(float)(850+(t-3)/9*5400); speed=(float)((t-3)/9*19); }
                else if (t<21) { rpm=(float)(4200+(t-12)/9*2050); shift=1; }
                else if (t<30) { rpm=(float)(4200+(t-21)/9*2050); shift=2; }
                else if (t<50) { rpm=5000; shift=2; }
                else if (t<55) { rpm=(float)(5000-(t-50)/5*1700); throttle=load=0; shift=2; }
                else if (t<61) { rpm=(float)(3300+(t-55)/6*2700); shift=2; }
                else { rpm=6000; shift=2; }
                dsp.Render(block,2,rpm,throttle,load,speed,0,.8f,1,.22f,false,shift);
                Array.Copy(block,0,all,frame*2,block.Length);
            }
            Require(Math.Abs(dsp.CurrentRpm-6000)<2,"The sustained engine playback drifted away from requested RPM.");
            foreach(float sample in all) Require(Math.Abs(sample)<.9f&&!float.IsNaN(sample),"Extended driving clipped or produced invalid audio.");
            WriteWave(Path.Combine(directory,"extended-engine-drive.wav"),all);
            foreach(float rpm in new[]{850f,1800f,3300f,4700f,6000f})
                WriteWave(Path.Combine(directory,"loaded-rpm-"+rpm+".wav"),Steady(bank,0,1,rpm));
            dsp.Render(new float[Rate*2],2,6000,1,1,40,0,.8f,1,.22f,true,2);
            dsp.Render(block,2,6000,1,1,40,0,.8f,1,.22f,true,2);
            Require(Rms(block,0)<.000001,"Pause failed after an extended drive.");
            Console.WriteLine("91-second pull, shifts, sustained load, lift and reapplication: PASS");
        }
        public static void WritePreview(string path, EngineSampleLoop[] bank) {
            var dsp = new SampledEngineDsp(Rate, bank);
            using (var writer = new BinaryWriter(File.Create(path))) {
                int totalFrames = Rate * 14;
                writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + totalFrames * 4);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16);
                writer.Write((short)1); writer.Write((short)2); writer.Write(Rate); writer.Write(Rate * 4); writer.Write((short)4); writer.Write((short)16);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("data")); writer.Write(totalFrames * 4);
                var block = new float[960];
                for (int frame = 0; frame < totalFrames; frame += block.Length / 2) {
                    double seconds = frame / (double)Rate;
                    float rpm = seconds < 2 ? 850 : seconds < 6 ? (float)(850 + (seconds - 2) / 4 * 5400) : seconds < 6.8 ? (float)(6250 - (seconds - 6) / .8 * 2200) : seconds < 10 ? (float)(4050 + (seconds - 6.8) / 3.2 * 2200) : (float)(6250 - (seconds - 10) / 4 * 5400);
                    float throttle = seconds < 2 || seconds >= 10 ? 0 : 1;
                    dsp.Render(block, 2, rpm, throttle, throttle, 0, 0, .85f, 1, .22f, false, seconds >= 6 ? 1 : 0);
                    int count = Math.Min(block.Length, (totalFrames - frame) * 2);
                    for (int i = 0; i < count; i++) writer.Write((short)(Math.Max(-1, Math.Min(1, block[i])) * 32767));
                }
            }
        }
    }
}
'@
Add-Type -TypeDefinition $testSource -ReferencedAssemblies $assembly -Language CSharp
$result = [RedlineAudioChecks.Checks]::Run()
$result | ConvertTo-Json
if ($BankManifest) {
    $manifestPath = [IO.Path]::GetFullPath($BankManifest)
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    $manifestDirectory = Split-Path $manifestPath -Parent
    $loops = @()
    foreach ($entry in $manifest.loops) {
        $wavePath = Join-Path $manifestDirectory $entry.file
        $gain = if ($null -eq $entry.gain) { 1.0 } else { [float]$entry.gain }
        $blowerPath = if ($entry.blowerFile) { Join-Path $manifestDirectory $entry.blowerFile } else { '' }
        $loops += [RedlineAudioChecks.Checks]::LoadLoop($wavePath, $blowerPath, [float]$entry.rpm, $gain)
    }
    $preview = Join-Path $checkDirectory 'sampled-engine-drive-preview.wav'
    [RedlineAudioChecks.Checks]::WritePreview($preview, [Redline.EngineSampleLoop[]]$loops)
    [RedlineAudioChecks.Checks]::CheckWhineControl($checkDirectory, [Redline.EngineSampleLoop[]]$loops)
    [RedlineAudioChecks.Checks]::CheckExtendedDrive($checkDirectory, [Redline.EngineSampleLoop[]]$loops)
    & python (Join-Path $PSScriptRoot 'check_whine_mix.py') $checkDirectory
    if ($LASTEXITCODE -ne 0) { throw 'Recorded blower mix verification failed.' }
    & python (Join-Path $PSScriptRoot 'check_engine_rise.py') $checkDirectory
    if ($LASTEXITCODE -ne 0) { throw 'Extended engine rise verification failed.' }
    Write-Output ('Actual-source preview: ' + $preview)
}
