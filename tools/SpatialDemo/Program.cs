using System.Diagnostics;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using K7Mix.Core;
using K7Mix.Core.Spatial;
using NAudio.Wave;

// The binaural demo: spoken directions all round the head, a fly circling it, footsteps
// walking past, claps from a whisper away to across the hall, a fast fly-by, a far bell,
// and a first-order Ambisonic wash of wind, in a 40 × 30 m hall.
var output = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine("documents", "spatial", "demo"));
var stems = Path.Combine(output, "stems");
Directory.CreateDirectory(stems);
const int Rate = 44100;
var random = new Random(7);

void Write(string name, float[] samples, int channels = 1)
{
    using var w = new WaveFileWriter(Path.Combine(stems, name), new WaveFormat(Rate, 16, channels));
    w.WriteSamples(samples, 0, samples.Length);
}

// Spoken cues, in Windows' own voice.
string[] cues = ["In front", "On your left", "Behind you", "On your right", "Above you", "Below you"];
for (var i = 0; i < cues.Length; i++)
{
    using var speech = new SpeechSynthesizer();
    speech.Rate = 0;
    speech.SetOutputToWaveFile(Path.Combine(stems, $"cue{i}.wav"), new SpeechAudioFormatInfo(Rate, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
    speech.Speak(cues[i]);
}

// A fly: a buzzing saw with a wingbeat and an unsteady pitch, 4 s, loops.
{
    var n = Rate * 4;
    var s = new float[n];
    double phase = 0, wobble = 0;
    for (var i = 0; i < n; i++)
    {
        var t = i / (double)Rate;
        wobble += (random.NextDouble() - 0.5) * 0.02;
        wobble *= 0.999;
        var f = 205 + 12 * Math.Sin(2 * Math.PI * 0.5 * t) + 30 * wobble;
        phase += 2 * Math.PI * f / Rate;
        double v = 0;
        for (var k = 1; k * f < 9000; k++) v += Math.Sin(k * phase) / k;
        var beat = 0.75 + 0.25 * Math.Sin(2 * Math.PI * f / 2 * t);
        s[i] = (float)(v * beat * 0.18);
    }
    // a seamless loop: fade the last 50 ms into the first
    var x = Rate / 20;
    for (var i = 0; i < x; i++)
    {
        var a = i / (float)x;
        s[i] = s[i] * a + s[n - x + i] * (1 - a);
    }
    Write("fly.wav", s[..(n - x)]);
}

// Footsteps: two steps, 1.1 s, loops.
{
    var n = (int)(Rate * 1.1);
    var s = new float[n];
    foreach (var start in new[] { 0, n / 2 })
    {
        double lp = 0;
        for (var i = 0; i < Rate / 5; i++)
        {
            var t = i / (double)Rate;
            var noise = random.NextDouble() * 2 - 1;
            lp += 0.25 * (noise - lp);
            var crunch = lp * Math.Exp(-t / 0.018) * 0.9;
            var thump = Math.Sin(2 * Math.PI * 70 * t) * Math.Exp(-t / 0.03) * 0.6;
            var heel = i < Rate / 40 ? 0 : lp * Math.Exp(-(t - 0.025) / 0.012) * 0.4;
            s[start + i] += (float)(crunch + thump + heel);
        }
    }
    Write("steps.wav", s);
}

// A clap.
{
    var n = Rate / 3;
    var s = new float[n];
    double prev = 0;
    for (var i = 0; i < n; i++)
    {
        var t = i / (double)Rate;
        var noise = random.NextDouble() * 2 - 1;
        var hp = noise - prev;
        prev = noise;
        var env = Math.Min(1, t / 0.001) * Math.Exp(-t / 0.022);
        s[i] = (float)(hp * env * 0.7);
    }
    Write("clap.wav", s);
}

// An engine for the fly-by: a low saw and rumble, 3 s, loops.
{
    var n = Rate * 3;
    var s = new float[n];
    double phase = 0, lp = 0;
    for (var i = 0; i < n; i++)
    {
        var f = 92.0 + 2 * Math.Sin(2 * Math.PI * 3 * i / (double)Rate);
        phase += 2 * Math.PI * f / Rate;
        double v = 0;
        for (var k = 1; k * f < 6000; k++) v += Math.Sin(k * phase) / k;
        lp += 0.05 * ((random.NextDouble() * 2 - 1) - lp);
        s[i] = (float)(v * 0.22 + lp * 0.9);
    }
    var x = Rate / 10;
    for (var i = 0; i < x; i++)
    {
        var a = i / (float)x;
        s[i] = s[i] * a + s[n - x + i] * (1 - a);
    }
    Write("engine.wav", s[..(n - x)]);
}

// A bell.
{
    var n = Rate * 5;
    var s = new float[n];
    double[] ratios = [0.5, 1, 1.19, 1.56, 2.0, 2.66, 3.01, 4.1];
    for (var i = 0; i < n; i++)
    {
        var t = i / (double)Rate;
        double v = 0;
        for (var k = 0; k < ratios.Length; k++)
            v += Math.Sin(2 * Math.PI * 523 * ratios[k] * t) * Math.Exp(-t * (0.6 + k * 0.7)) / (1 + k * 0.4);
        s[i] = (float)(v * Math.Min(1, t / 0.002) * 0.25);
    }
    Write("bell.wav", s);
}

// Wind: decorrelated, slowly swelling noise from eight directions, encoded as first-order AmbiX.
{
    var n = Rate * 4;
    var bed = new float[n * 4];
    var dirs = Directions.Fibonacci(8);
    for (var d = 0; d < dirs.Length; d++)
    {
        var y = SphericalHarmonics.Evaluate(1, dirs[d]);
        double lp1 = 0, lp2 = 0;
        var swell = random.NextDouble() * Math.PI * 2;
        for (var i = 0; i < n; i++)
        {
            lp1 += 0.03 * ((random.NextDouble() * 2 - 1) - lp1);
            lp2 += 0.03 * (lp1 - lp2);
            var env = 0.6 + 0.4 * Math.Sin(2 * Math.PI * i / (double)n + swell);
            var v = lp2 * env * 0.5;
            for (var c = 0; c < 4; c++) bed[i * 4 + c] += (float)(v * y[c]);
        }
    }
    var x = Rate / 5;
    for (var i = 0; i < x; i++)
    {
        var a = i / (float)x;
        for (var c = 0; c < 4; c++) bed[i * 4 + c] = bed[i * 4 + c] * a + bed[(n - x + i) * 4 + c] * (1 - a);
    }
    Write("wind-foa.wav", bed[..((n - x) * 4)], 4);
}

SpatialKeyframe At(double t, double az, double el, double dist) => new() { Time = t, Azimuth = az, Elevation = el, Distance = dist };
SpatialKeyframe Pos(double t, double x, double y, double z) => new() { Time = t, Position = [x, y, z] };

var scene = new SpatialScene
{
    Title = "Spatial demo",
    DurationSeconds = 50,
    GainDb = 6,
    Room = new SpatialRoom
    {
        Min = [-20, -15, -1.6],
        Max = [20, 15, 8],
        ReflectionOrder = 2,
        Walls = new(StringComparer.OrdinalIgnoreCase)
        {
            ["all"] = System.Text.Json.JsonSerializer.SerializeToElement("curtain"),
            ["floor"] = System.Text.Json.JsonSerializer.SerializeToElement("wood"),
            ["ceiling"] = System.Text.Json.JsonSerializer.SerializeToElement("plaster"),
        },
    },
};

(double Az, double El)[] cuePlaces = [(0, 0), (90, 0), (180, 0), (-90, 0), (0, 75), (0, -60)];
for (var i = 0; i < cues.Length; i++)
{
    scene.Sources.Add(new SpatialSource
    {
        Id = $"cue{i}", Name = cues[i], Audio = $"stems/cue{i}.wav", Start = 0.5 + 1.6 * i, GainDb = -7,
        Path = [At(0, cuePlaces[i].Az, cuePlaces[i].El, 1.5)],
    });
}
scene.Sources.Add(new SpatialSource
{
    Id = "fly", Name = "Fly", Audio = "stems/fly.wav", Start = 10.5, End = 21, Loop = true, GainDb = -8,
    Interpolation = "smooth",
    Path = [At(10.5, 0, 0, 0.8), At(13, 180, 25, 0.6), At(15.5, 360, -15, 1.0), At(18, 540, 35, 0.45), At(21, 720, 0, 1.2)],
});
scene.Sources.Add(new SpatialSource
{
    Id = "steps", Name = "Footsteps", Audio = "stems/steps.wav", Start = 21.5, End = 30, Loop = true, GainDb = -6,
    Interpolation = "smooth",
    Path = [Pos(21.5, 8, -5, -1.5), Pos(25.5, 0.5, -1.0, -1.5), Pos(30, -7, 4, -1.5)],
});
(double T, double Az, double El, double D)[] claps = [(30.5, 90, 0, 0.25), (31.5, -135, 0, 5), (32.5, 45, 40, 2), (33.5, 0, 0, 12), (34.5, -90, -20, 0.3)];
for (var i = 0; i < claps.Length; i++)
{
    scene.Sources.Add(new SpatialSource
    {
        Id = $"clap{i}", Name = "Clap", Audio = "stems/clap.wav", Start = claps[i].T, GainDb = claps[i].D < 1 ? -26 : -6,
        Path = [At(0, claps[i].Az, claps[i].El, claps[i].D)],
    });
}
scene.Sources.Add(new SpatialSource
{
    Id = "flyby", Name = "Fly-by", Audio = "stems/engine.wav", Start = 35.5, End = 40.5, Loop = true, GainDb = 0,
    Path = [Pos(35.5, 19, 4, 1), Pos(40.5, -19, 4, 1)],
});
scene.Sources.Add(new SpatialSource
{
    Id = "bell", Name = "Bell", Audio = "stems/bell.wav", Start = 41.5, GainDb = 9,
    Path = [Pos(0, -14, 9, 5)],
});
scene.Beds.Add(new SpatialBed { Id = "wind", Name = "Wind", Order = 1, Audio = "stems/wind-foa.wav", Loop = true, GainDb = -14 });

var scenePath = Path.Combine(output, "demo.k7s");
scene.Save(scenePath);
var loaded = SpatialScene.Load(scenePath);

var wav = Path.Combine(Path.GetTempPath(), "k7mix-demo-" + Guid.NewGuid().ToString("N") + ".wav");
var watch = Stopwatch.StartNew();
using (var renderer = new SpatialRenderer(loaded))
{
    Console.WriteLine($"set-up {watch.Elapsed.TotalSeconds:0.00} s");
    watch.Restart();
    renderer.RenderToWav(wav);
    Console.WriteLine($"rendered {renderer.Duration.TotalSeconds:0} s in {watch.Elapsed.TotalSeconds:0.0} s ({renderer.Duration.TotalSeconds / watch.Elapsed.TotalSeconds:0.0}× real time)");
}
float peak = 0;
using (var r = new AudioFileReader(wav))
{
    var buffer = new float[8192];
    int got;
    while ((got = r.Read(buffer, 0, buffer.Length)) > 0)
        for (var i = 0; i < got; i++) peak = Math.Max(peak, Math.Abs(buffer[i]));
}
Console.WriteLine($"peak {20 * Math.Log10(peak):0.0} dBFS");

var ogg = Path.Combine(output, "Spatial demo (binaural).ogg");
using (var file = File.Create(ogg))
    new FfmpegAudioEncoder().EncodeToProfile(wav, file, new MixTrack());
File.Delete(wav);
Console.WriteLine(ogg);

var mix = new MixDocument { Title = "Spatial demo", License = "Demo sounds synthesised by K7 Mix; spoken cues by Windows' speech voice; HRTF SADIE II D1, University of York, Apache-2.0." };
var track = new MixTrack { Title = "Spatial demo", Source = "tools/SpatialDemo" };
track.UseSource(scenePath, FfmpegAudioEncoder.ProbeDuration);
mix.Tracks.Add(track);
var k7m = Path.Combine(output, "Spatial demo.k7m");
K7mPackage.Save(mix, k7m, false, new FfmpegAudioEncoder());
Console.WriteLine(k7m);
