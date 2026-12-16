using K7Mix.Core;
using K7Mix.Core.Spatial;

namespace K7Mix.Tests;

internal static class SceneExtensions
{
    public static SpatialScene Also(this SpatialScene scene, Action<SpatialScene> action)
    {
        action(scene);
        return scene;
    }
}

public sealed class SpatialTests
{
    private static string Dir() => Path.Combine(Path.GetTempPath(), "k7mix-spatial-" + Guid.NewGuid().ToString("N"));

    /// <summary>A mono WAV of band-limited noise, the kind of sound localisation is easy to hear on.</summary>
    internal static string NoiseWav(string directory, string name, double seconds, int seed = 1)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name);
        var random = new Random(seed);
        var frames = (int)(44100 * seconds);
        using var writer = new NAudio.Wave.WaveFileWriter(path, new NAudio.Wave.WaveFormat(44100, 16, 1));
        for (var i = 0; i < frames; i++) writer.WriteSample((float)(random.NextDouble() * 2 - 1) * 0.3f);
        return path;
    }

    private static float[] Render(SpatialScene scene)
    {
        using var renderer = new SpatialRenderer(scene);
        var all = new List<float>();
        var buffer = new float[4096];
        int got;
        while ((got = renderer.Read(buffer, 0, buffer.Length)) > 0) all.AddRange(buffer.Take(got));
        return [.. all];
    }

    private static (double Left, double Right) Energy(float[] stereo)
    {
        double l = 0, r = 0;
        for (var i = 0; i + 1 < stereo.Length; i += 2)
        {
            l += stereo[i] * stereo[i];
            r += stereo[i + 1] * stereo[i + 1];
        }
        return (l, r);
    }

    /// <summary>The lag (right relative to left, in samples) that best lines the ears up.</summary>
    private static int Lag(float[] stereo)
    {
        var best = 0;
        var bestValue = double.MinValue;
        for (var lag = -40; lag <= 40; lag++)
        {
            double s = 0;
            for (var i = 2 * 4410; i < stereo.Length / 2 - 50; i++)
            {
                var j = i + lag;
                s += stereo[i * 2] * stereo[j * 2 + 1];
            }
            if (s > bestValue) { bestValue = s; best = lag; }
        }
        return best;
    }

    private static SpatialScene PointScene(string noise, double azimuth, double elevation = 0, double distance = 1.2)
    {
        var scene = new SpatialScene
        {
            DurationSeconds = 0.6,
            Sources =
            [
                new SpatialSource
                {
                    Id = "n", Audio = noise,
                    Path = [new SpatialKeyframe { Time = 0, Azimuth = azimuth, Elevation = elevation, Distance = distance }],
                },
            ],
        };
        scene.Resolve(Path.GetDirectoryName(noise)!);
        return scene;
    }

    [Fact]
    public void Builtin_hrtf_reads_from_its_sofa_file()
    {
        var set = HrtfSet.Builtin;
        Assert.Equal(1819, set.Count);
        Assert.True(set.Taps is > 64 and <= HrtfSet.MaxTaps);
        // The left ear hears a source on the left first.
        Span<int> idx = stackalloc int[3];
        Span<float> w = stackalloc float[3];
        set.Lookup(Directions.FromSpherical(90, 0), idx, w);
        Assert.True(set.DelayLeft[idx[0]] + 10 < set.DelayRight[idx[0]]);
    }

    [Fact]
    public void Lookup_weights_sum_to_one_and_favour_the_nearest()
    {
        var set = HrtfSet.Builtin;
        Span<int> idx = stackalloc int[3];
        Span<float> w = stackalloc float[3];
        var n = set.Lookup(Directions.FromSpherical(31.3, 7.1), idx, w);
        float total = 0;
        for (var i = 0; i < n; i++) total += w[i];
        Assert.Equal(1f, total, 3);
        Assert.True(w[0] >= w[n - 1]);
    }

    [Fact]
    public void Ear_delays_are_even_ahead_and_grow_smoothly_to_the_side()
    {
        var set = HrtfSet.Builtin;
        var idx = new int[3];
        var w = new float[3];
        double Itd(double azimuth)
        {
            var n = set.Lookup(Directions.FromSpherical(azimuth, 0), idx, w);
            double d = 0;
            for (var i = 0; i < n; i++) d += (set.DelayRight[idx[i]] - set.DelayLeft[idx[i]]) * w[i];
            return d;
        }
        // Straight ahead and behind, both ears hear the sound at once.
        Assert.InRange(Itd(0), -1, 1);
        Assert.InRange(Itd(180), -1, 1);
        // Left and right mirror each other, and the delay never steps back on the way round.
        // (within 1 sample, 23 µs, ahead, where hearing is sharpest; 2 samples
        // further round, as near as the dummy head itself is symmetric)
        for (var az = 0; az <= 90; az += 3)
            Assert.True(Math.Abs(Itd(az) + Itd(-az)) < (az <= 30 ? 1 : 2), $"{az}: {Itd(az)} and {Itd(-az)}");
        for (var az = 3; az <= 81; az += 3)
            Assert.True(Itd(az) > Itd(az - 3) - 0.5, $"{az}: {Itd(az)} after {Itd(az - 3)}");
        // About 0.7-0.8 ms at the side, as for a human head.
        Assert.InRange(Itd(90) / HrtfSet.SampleRate, 0.0006, 0.0009);
    }

    [Fact]
    public void Spherical_harmonics_follow_ambix()
    {
        var y = SphericalHarmonics.Evaluate(1, Directions.FromSpherical(90, 0));
        Assert.Equal(1, y[0], 6);   // W
        Assert.Equal(1, y[1], 6);   // Y: left
        Assert.Equal(0, y[2], 6);   // Z
        Assert.Equal(0, y[3], 6);   // X
        var up = SphericalHarmonics.Evaluate(3, new Vec3(0, 0, 1));
        Assert.Equal(1, up[2], 6);
        Assert.Equal(1, up[6], 6); // n=2, m=0 at the pole is 1 in SN3D
    }

    [Fact]
    public void Rotation_matrix_turns_the_field_with_the_head()
    {
        // A plane wave from the front, heard by a listener who has turned 90° left,
        // arrives from their right.
        var world = SphericalHarmonics.Evaluate(3, Vec3.Forward);
        var toListener = Mat3.FromYawPitchRoll(90, 0, 0).Transposed();
        var m = SphericalHarmonics.RotationMatrix(3, toListener);
        var expected = SphericalHarmonics.Evaluate(3, Directions.FromSpherical(-90, 0));
        for (var o = 0; o < 16; o++)
        {
            double s = 0;
            for (var c = 0; c < 16; c++) s += m[o, c] * world[c];
            Assert.Equal(expected[o], s, 4);
        }
    }

    [Fact]
    public void A_source_on_the_left_is_louder_and_earlier_in_the_left_ear()
    {
        var dir = Dir();
        var noise = NoiseWav(dir, "n.wav", 1);
        var left = Render(PointScene(noise, 90));
        var (l, r) = Energy(left);
        Assert.True(l > 3 * r, $"left {l} right {r}");
        Assert.True(Lag(left) > 10, $"lag {Lag(left)}");

        var right = Render(PointScene(noise, -90));
        var (l2, r2) = Energy(right);
        Assert.True(r2 > 3 * l2);
        Assert.True(Lag(right) < -10);

        var front = Render(PointScene(noise, 0));
        Assert.True(Math.Abs(Lag(front)) <= 2, $"front lag {Lag(front)}");
    }

    [Fact]
    public void Distance_lowers_the_level()
    {
        var dir = Dir();
        var noise = NoiseWav(dir, "n.wav", 1);
        var near = Energy(Render(PointScene(noise, 30, 0, 1)));
        var far = Energy(Render(PointScene(noise, 30, 0, 4)));
        var ratio = (near.Left + near.Right) / (far.Left + far.Right);
        Assert.InRange(ratio, 10, 22); // inverse distance: 16× the energy at a quarter the distance
    }

    [Fact]
    public void A_room_adds_reflections_and_reverb_and_a_moving_source_renders()
    {
        var dir = Dir();
        var noise = NoiseWav(dir, "n.wav", 0.3);
        var scene = new SpatialScene
        {
            DurationSeconds = 1.5,
            Room = new SpatialRoom { Min = [-4, -3, -1.6], Max = [5, 3, 1.6] },
            Sources =
            [
                new SpatialSource
                {
                    Id = "n", Audio = "n.wav", Interpolation = "smooth",
                    Path =
                    [
                        new SpatialKeyframe { Time = 0, Azimuth = 0, Distance = 2 },
                        new SpatialKeyframe { Time = 1, Azimuth = 360 },
                    ],
                },
            ],
        };
        scene.Resolve(dir);
        var wet = Render(scene);
        Assert.Equal((int)(1.5 * 44100) * 2, wet.Length);
        // After the dry sound has stopped (0.3 s plus travel) the room is still sounding.
        double tail = 0;
        for (var i = (int)(0.45 * 44100) * 2; i < (int)(0.7 * 44100) * 2; i++) tail += wet[i] * wet[i];
        Assert.True(tail > 1e-4, $"tail {tail}");
        Assert.All(wet, v => Assert.True(float.IsFinite(v)));
    }

    [Fact]
    public void A_first_order_bed_from_the_left_lands_on_the_left()
    {
        var dir = Dir();
        var noise = NoiseWav(dir, "n.wav", 0.6);
        // Encode the noise as a plane wave from the left: W = s, Y = s, Z = 0, X = 0.
        var silent = Path.Combine(dir, "z.wav");
        using (var w = new NAudio.Wave.WaveFileWriter(silent, new NAudio.Wave.WaveFormat(44100, 16, 1)))
            for (var i = 0; i < 44100 * 0.6; i++) w.WriteSample(0);
        var scene = new SpatialScene
        {
            DurationSeconds = 0.6,
            Beds = [new SpatialBed { Id = "b", Order = 1, Channels = ["n.wav", "n.wav", "z.wav", "z.wav"] }],
        };
        scene.Resolve(dir);
        var (l, r) = Energy(Render(scene));
        Assert.True(l > 2 * r, $"left {l} right {r}");
    }

    [Fact]
    public void Scene_files_round_trip_and_bad_ones_are_refused()
    {
        var dir = Dir();
        NoiseWav(dir, "n.wav", 0.5);
        var path = Path.Combine(dir, "s.k7s");
        File.WriteAllText(path, """
            {
              "format": "k7m-spatial", "version": 1,
              "room": { "min": [-3,-3,-1.5], "max": [3,3,1.5], "walls": { "all": "wood", "floor": [0.1, 0.2, 0.3] } },
              "sources": [ { "id": "fly", "audio": "n.wav", "path": [ { "time": 0, "position": [1, 0, 0] } ] } ]
            }
            """);
        var scene = SpatialScene.Load(path);
        Assert.Equal(Path.Combine(dir, "n.wav"), scene.Sources[0].ResolvedAudio);
        Assert.Equal([0.1, 0.2, 0.3], scene.Room!.Absorption("floor"));
        Assert.Equal(SpatialRoom.Materials["wood"], scene.Room.Absorption("ceiling"));
        // 0.5 s of sound plus the room's tail.
        Assert.True(scene.ComputeDuration(p => StemReaderLength(p)).TotalSeconds > 0.5);

        File.WriteAllText(path, """{ "format": "k7m-spatial", "version": 1, "sources": [ { "id": "a b", "audio": "n.wav", "path": [ { "time": 0 } ] } ] }""");
        Assert.Throws<MixValidationException>(() => SpatialScene.Load(path));
    }

    [Fact]
    public void A_spatial_track_packs_its_sources_hrtf_and_render_and_reopens()
    {
        if (FfmpegAudioEncoder.FindFfmpeg() is null) return;
        var dir = Dir();
        NoiseWav(dir, "a.wav", 0.4, 1);
        NoiseWav(dir, "b.wav", 0.4, 2);
        var scenePath = Path.Combine(dir, "scene.k7s");
        File.WriteAllText(scenePath, """
            {
              "format": "k7m-spatial", "version": 1,
              "room": { "min": [-3,-3,-1.5], "max": [3,3,1.5], "walls": { "all": "plaster" } },
              "sources": [
                { "id": "a", "audio": "a.wav", "path": [ { "time": 0, "azimuth": 90, "distance": 1.5 } ] },
                { "id": "b", "audio": "b.wav", "start": 0.2, "path": [ { "time": 0, "position": [2, -1, 0.5] }, { "time": 0.6, "position": [-2, -1, 0.5] } ] }
              ],
              "beds": [ { "id": "amb", "order": 1, "channels": ["a.wav", "b.wav", "a.wav", "b.wav"], "gainDb": -12 } ]
            }
            """);
        var mix = new MixDocument { Title = "Spatial" };
        var track = new MixTrack { Title = "Scene" };
        track.UseSource(scenePath, FfmpegAudioEncoder.ProbeDuration);
        Assert.True(track.IsSpatial);
        Assert.True(track.Duration.TotalSeconds > 0.6);
        mix.Tracks.Add(track);
        var k7m = Path.Combine(dir, "t.k7m");
        K7mPackage.Save(mix, k7m, false, new FfmpegAudioEncoder());

        using (var zip = System.IO.Compression.ZipFile.OpenRead(k7m))
        {
            var names = zip.Entries.Select(e => e.FullName).ToList();
            Assert.Contains($"audio/{track.Id}.ogg", names);
            Assert.Contains($"spatial/{track.Id}/a.ogg", names);
            Assert.Contains($"spatial/{track.Id}/amb_03.ogg", names);
            Assert.Contains("hrtf/sadie-ii-d1.sofa", names);
        }

        var extract = Path.Combine(dir, "x");
        var loaded = K7mPackage.Load(k7m, extract);
        var t = loaded.Tracks[0];
        Assert.True(t.IsSpatial);
        Assert.Equal(2, t.Spatial!.Sources.Count);
        Assert.Equal(-1, t.Spatial.Sources[1].Path[1].Position![1]);
        Assert.True(File.Exists(t.Spatial.Sources[0].ResolvedAudio));
        Assert.True(File.Exists(t.Spatial.ResolvedHrtf));
        Assert.EndsWith(".ogg", t.OriginalSourcePath);

        // The packed scene renders again from the package alone, with the packed HRTF.
        using (var again = new SpatialRenderer(t.Spatial))
        {
            var buffer = new float[8192];
            Assert.True(again.Read(buffer, 0, buffer.Length) > 0);
        }

        // Re-saving copies the render and the sources rather than making them again.
        var resaved = Path.Combine(dir, "t2.k7m");
        K7mPackage.Save(loaded, resaved, false, new FfmpegAudioEncoder());
        using var z1 = System.IO.Compression.ZipFile.OpenRead(k7m);
        using var z2 = System.IO.Compression.ZipFile.OpenRead(resaved);
        foreach (var name in new[] { $"audio/{track.Id}.ogg", $"spatial/{track.Id}/a.ogg" })
            Assert.Equal(z1.GetEntry(name)!.Length, z2.GetEntry(name)!.Length);
    }

    [Fact]
    public void Sixteen_moving_sources_in_a_room_render_faster_than_real_time()
    {
        var dir = Dir();
        NoiseWav(dir, "n.wav", 1);
        var scene = new SpatialScene
        {
            DurationSeconds = 5,
            Room = new SpatialRoom { Min = [-6, -5, -1.6], Max = [6, 5, 2.4], ReflectionOrder = 2 },
        };
        for (var i = 0; i < 16; i++)
        {
            scene.Sources.Add(new SpatialSource
            {
                Id = $"s{i}", Audio = "n.wav", Loop = true, GainDb = -12,
                Path = [new SpatialKeyframe { Time = 0, Azimuth = i * 22.5, Distance = 2 }, new SpatialKeyframe { Time = 5, Azimuth = i * 22.5 + 360 }],
            });
        }
        scene.Resolve(dir);
        _ = Render(new SpatialScene { DurationSeconds = 0.1, Sources = [scene.Sources[0]] }.Also(s => s.Resolve(dir)));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var output = Render(scene);
        var speed = 5 / watch.Elapsed.TotalSeconds;
        Console.WriteLine($"16 sources: {speed:0.0}x real time");
        Assert.Equal(5 * 44100 * 2, output.Length);
        Assert.True(speed > 1, $"{speed:0.00}x real time");
    }

    [Fact]
    public void The_player_previews_an_unpacked_scene_live()
    {
        var dir = Dir();
        NoiseWav(dir, "n.wav", 0.5);
        var scenePath = Path.Combine(dir, "s.k7s");
        File.WriteAllText(scenePath, """{ "format": "k7m-spatial", "version": 1, "sources": [ { "id": "n", "audio": "n.wav", "path": [ { "time": 0, "azimuth": 90, "distance": 1 } ] } ] }""");
        var mix = new MixDocument { Title = "Live" };
        var track = new MixTrack { Title = "Scene" };
        track.UseSource(scenePath, FfmpegAudioEncoder.ProbeDuration);
        mix.Tracks.Add(track);
        using var player = new MixPlayer(mix);
        player.StartOffline();
        var buffer = new float[2 * 8192];
        player.RenderOffline(buffer);
        double l = 0, r = 0;
        for (var i = 0; i < buffer.Length; i += 2) { l += buffer[i] * buffer[i]; r += buffer[i + 1] * buffer[i + 1]; }
        Assert.True(l > 3 * r && l > 0, $"left {l} right {r}");
    }

    private static TimeSpan StemReaderLength(string path) => FfmpegAudioEncoder.ProbeDuration(path);
}
