using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace K7Mix.Core.Spatial;

/// <summary>
/// A track made of sounds placed and moved around the listener: mono sources on
/// paths, Ambisonic beds, a room and its reverb. Written as a <c>.k7s</c> file by
/// whoever composes it, and carried inside a <c>.k7m</c> as the track's
/// <c>spatial</c> block, beside the binaural render every player plays. The
/// normative text is <c>documents/formats/spatial-audio.md</c>.
/// </summary>
public sealed partial class SpatialScene
{
    public const string FormatName = "k7m-spatial";
    public const int CurrentVersion = 1;
    public const string FileExtension = ".k7s";

    public string Format { get; set; } = FormatName;
    public int Version { get; set; } = CurrentVersion;

    /// <summary>The reference renderer the packaged render was made with.</summary>
    public string? Renderer { get; set; } = SpatialRenderer.Id;

    public string? Title { get; set; }

    /// <summary>How long the track lasts. When absent it is worked out from the sounds and the reverb's tail.</summary>
    public double? DurationSeconds { get; set; }

    /// <summary>A level applied to the whole render, in dB.</summary>
    public double GainDb { get; set; }

    /// <summary>
    /// Sound takes time to arrive: a far source is late and a moving one changes
    /// pitch. When false, the direct sound of every source arrives at once and only
    /// reflections lag behind it.
    /// </summary>
    public bool Doppler { get; set; } = true;

    public double SpeedOfSound { get; set; } = 343;

    /// <summary>A SOFA file (relative path), or <see cref="HrtfSet.BuiltinId"/>. Absent means the built-in set.</summary>
    public string? Hrtf { get; set; }

    public SpatialListener? Listener { get; set; }
    public SpatialRoom? Room { get; set; }
    public SpatialReverb? Reverb { get; set; }
    public List<SpatialSource> Sources { get; set; } = [];
    public List<SpatialBed> Beds { get; set; } = [];

    /// <summary>The absolute HRTF path, resolved when the scene was read; null for the built-in set.</summary>
    [JsonIgnore] public string? ResolvedHrtf { get; set; }

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static bool IsSceneFile(string? path) =>
        Path.GetExtension(path ?? "").Equals(FileExtension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads a <c>.k7s</c> file, resolving its sound files against its folder.</summary>
    public static SpatialScene Load(string path)
    {
        if (!File.Exists(path)) throw new MixValidationException($"Scene not found: {path}");
        SpatialScene? scene;
        try { scene = JsonSerializer.Deserialize<SpatialScene>(File.ReadAllText(path, Encoding.UTF8), JsonOptions); }
        catch (JsonException ex) { throw new MixValidationException($"'{Path.GetFileName(path)}' is not a readable scene: {ex.Message}"); }
        if (scene is null) throw new MixValidationException($"'{Path.GetFileName(path)}' is empty.");
        scene.Resolve(Path.GetDirectoryName(Path.GetFullPath(path))!);
        return scene;
    }

    public void Save(string path) =>
        File.WriteAllText(path, ToJson(), new UTF8Encoding(false));

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public SpatialScene Clone()
    {
        var copy = JsonSerializer.Deserialize<SpatialScene>(ToJson(), JsonOptions)!;
        copy.ResolvedHrtf = ResolvedHrtf;
        for (var i = 0; i < Sources.Count; i++) copy.Sources[i].ResolvedAudio = Sources[i].ResolvedAudio;
        for (var i = 0; i < Beds.Count; i++)
        {
            copy.Beds[i].ResolvedAudio = Beds[i].ResolvedAudio;
            copy.Beds[i].ResolvedChannels = Beds[i].ResolvedChannels is null ? null : [.. Beds[i].ResolvedChannels!];
        }
        return copy;
    }

    /// <summary>Points every file the scene names at its absolute path under <paramref name="root"/>, and checks the scene.</summary>
    public void Resolve(string root)
    {
        static string Abs(string root, string relative) =>
            Path.IsPathRooted(relative) ? relative : Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));

        ResolvedHrtf = string.IsNullOrWhiteSpace(Hrtf) || string.Equals(Hrtf, HrtfSet.BuiltinId, StringComparison.OrdinalIgnoreCase)
            ? null
            : Abs(root, Hrtf);
        foreach (var s in Sources)
            s.ResolvedAudio = string.IsNullOrWhiteSpace(s.Audio) ? null : Abs(root, s.Audio);
        foreach (var b in Beds)
        {
            b.ResolvedAudio = string.IsNullOrWhiteSpace(b.Audio) ? null : Abs(root, b.Audio);
            b.ResolvedChannels = b.Channels?.Select(c => Abs(root, c)).ToList();
        }
        Validate();
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,40}$")]
    private static partial Regex IdPattern();

    public void Validate()
    {
        if (!string.Equals(Format, FormatName, StringComparison.OrdinalIgnoreCase))
            throw new MixValidationException($"A scene's format must be '{FormatName}', not '{Format}'.");
        if (Version < 1 || Version > CurrentVersion)
            throw new MixValidationException($"Scene version {Version} is not supported; this app reads version 1 to {CurrentVersion}.");
        if (Sources.Count == 0 && Beds.Count == 0)
            throw new MixValidationException("A scene needs at least one source or bed.");
        if (SpeedOfSound <= 0) throw new MixValidationException("speedOfSound must be above zero.");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in Sources)
        {
            if (!IdPattern().IsMatch(s.Id ?? ""))
                throw new MixValidationException($"Source id '{s.Id}' must be 1–40 letters, digits, '-' or '_'.");
            if (!ids.Add(s.Id!)) throw new MixValidationException($"Source id '{s.Id}' is used twice.");
            if (string.IsNullOrWhiteSpace(s.Audio)) throw new MixValidationException($"Source '{s.Id}' has no audio.");
            if (s.Path.Count == 0) throw new MixValidationException($"Source '{s.Id}' has no path.");
            CheckPath(s.Path, $"source '{s.Id}'");
            if (s.ReferenceDistance <= 0 || s.MinDistance <= 0)
                throw new MixValidationException($"Source '{s.Id}': referenceDistance and minDistance must be above zero.");
        }
        foreach (var b in Beds)
        {
            if (!IdPattern().IsMatch(b.Id ?? ""))
                throw new MixValidationException($"Bed id '{b.Id}' must be 1–40 letters, digits, '-' or '_'.");
            if (!ids.Add(b.Id!)) throw new MixValidationException($"Id '{b.Id}' is used twice.");
            if (b.Order is < 0 or > BinauralDecoder.Order)
                throw new MixValidationException($"Bed '{b.Id}' is order {b.Order}; orders 0 to {BinauralDecoder.Order} are played.");
            var hasFile = !string.IsNullOrWhiteSpace(b.Audio);
            var hasChannels = b.Channels is { Count: > 0 };
            if (hasFile == hasChannels)
                throw new MixValidationException($"Bed '{b.Id}' needs either one multichannel 'audio' file or a 'channels' list, not both.");
            if (hasChannels && b.Channels!.Count != SphericalHarmonics.ChannelCount(b.Order))
                throw new MixValidationException($"Bed '{b.Id}' is order {b.Order}, so it needs {SphericalHarmonics.ChannelCount(b.Order)} channels, not {b.Channels.Count}.");
            if (!b.Normalization.Equals("sn3d", StringComparison.OrdinalIgnoreCase) &&
                !b.Normalization.Equals("n3d", StringComparison.OrdinalIgnoreCase))
                throw new MixValidationException($"Bed '{b.Id}': normalization is 'sn3d' or 'n3d'.");
        }
        if (Listener?.Path is { Count: > 0 } lp) CheckPath(lp, "the listener");
        if (Room is not null)
        {
            if (Room.Min is not { Length: 3 } || Room.Max is not { Length: 3 })
                throw new MixValidationException("A room needs 'min' and 'max' corners, each [x, y, z].");
            for (var a = 0; a < 3; a++)
                if (Room.Max[a] - Room.Min[a] <= 0.1)
                    throw new MixValidationException("A room's max corner must be beyond its min corner on every axis.");
            if (Room.ReflectionOrder is < 0 or > 4)
                throw new MixValidationException("reflectionOrder is 0 to 4.");
            foreach (var wall in Room.Walls.Keys)
                if (!SpatialRoom.WallNames.Contains(wall, StringComparer.OrdinalIgnoreCase) && !wall.Equals("all", StringComparison.OrdinalIgnoreCase))
                    throw new MixValidationException($"'{wall}' is not a wall. Walls are {string.Join(", ", SpatialRoom.WallNames)} (or 'all').");
            foreach (var w in SpatialRoom.WallNames) Room.Absorption(w);
        }
        if (DurationSeconds is <= 0) throw new MixValidationException("durationSeconds must be above zero.");
    }

    private static void CheckPath(List<SpatialKeyframe> path, string what)
    {
        for (var i = 1; i < path.Count; i++)
            if (path[i].Time < path[i - 1].Time)
                throw new MixValidationException($"The path of {what} must be in time order.");
        foreach (var k in path)
            if (k.Position is { } p && p.Length != 3)
                throw new MixValidationException($"A position on the path of {what} must be [x, y, z].");
    }

    /// <summary>The scene's length, measuring its sound files.</summary>
    public TimeSpan Length() => ComputeDuration(StemReader.Length);

    /// <summary>
    /// The scene's length: its own <see cref="DurationSeconds"/>, or else the last
    /// sound's end plus the reverb's tail. A scene whose every sound loops forever
    /// must say how long it is.
    /// </summary>
    public TimeSpan ComputeDuration(Func<string, TimeSpan> probe)
    {
        if (DurationSeconds is { } d) return TimeSpan.FromSeconds(d);
        double end = 0;
        var bounded = false;
        foreach (var s in Sources)
        {
            if (s.End is { } e) { end = Math.Max(end, e); bounded = true; continue; }
            if (s.Loop) continue;
            end = Math.Max(end, s.Start + probe(s.ResolvedAudio ?? s.Audio!).TotalSeconds);
            bounded = true;
        }
        foreach (var b in Beds)
        {
            if (b.End is { } e) { end = Math.Max(end, e); bounded = true; continue; }
            if (b.Loop) continue;
            var file = b.ResolvedAudio ?? b.ResolvedChannels?[0] ?? b.Audio ?? b.Channels![0];
            end = Math.Max(end, b.Start + probe(file).TotalSeconds);
            bounded = true;
        }
        if (!bounded) throw new MixValidationException("Every sound in this scene loops: give it a durationSeconds.");
        return TimeSpan.FromSeconds(end + SpatialRenderer.TailSeconds(this));
    }
}

/// <summary>The listener's path. Without one the listener stands at the origin facing +x.</summary>
public sealed class SpatialListener
{
    public string Interpolation { get; set; } = "linear";
    public List<SpatialKeyframe> Path { get; set; } = [];
}

/// <summary>
/// One point on a path. A position is either <see cref="Position"/> [x, y, z] in
/// metres (x forward, y left, z up), or <see cref="Azimuth"/>, <see cref="Elevation"/>
/// and <see cref="Distance"/> around the origin. A field left out keeps the value of
/// the keyframe before it.
/// </summary>
public sealed class SpatialKeyframe
{
    public double Time { get; set; }
    public double[]? Position { get; set; }

    /// <summary>Degrees counter-clockwise from the front: 90 is left, −90 right. Not wrapped, so 0 → 720 circles twice.</summary>
    public double? Azimuth { get; set; }
    public double? Elevation { get; set; }
    public double? Distance { get; set; }

    /// <summary>Which way the thing faces: degrees counter-clockwise from +x.</summary>
    public double? Yaw { get; set; }
    public double? Pitch { get; set; }

    /// <summary>The listener's roll; ignored on sources.</summary>
    public double? Roll { get; set; }

    /// <summary>A source's level here, in dB, on top of its own gainDb.</summary>
    public double? GainDb { get; set; }

    /// <summary>0 nothing between source and listener, 1 a wall: quieter and duller.</summary>
    public double? Occlusion { get; set; }
}

public sealed class SpatialSource
{
    public string? Id { get; set; }
    public string? Name { get; set; }

    /// <summary>The sound. Mono is played as it is; more channels are mixed to mono.</summary>
    public string? Audio { get; set; }

    /// <summary>Seconds into the scene at which the sound begins.</summary>
    public double Start { get; set; }

    /// <summary>The sound repeats until the scene (or <see cref="End"/>) is over.</summary>
    public bool Loop { get; set; }

    /// <summary>Seconds into the scene at which the sound is cut.</summary>
    public double? End { get; set; }

    public double GainDb { get; set; }

    /// <summary>The distance at which distance costs nothing, in metres.</summary>
    public double ReferenceDistance { get; set; } = 1;

    /// <summary>Closer than this the level stops rising.</summary>
    public double MinDistance { get; set; } = 0.2;

    /// <summary>1 is the inverse-distance law (−6 dB per doubling), 0 no distance loss.</summary>
    public double Rolloff { get; set; } = 1;

    /// <summary>0 a point; up to 360 a sound that surrounds the listener.</summary>
    public double SpreadDegrees { get; set; }

    public SpatialDirectivity? Directivity { get; set; }

    /// <summary>How much of the source feeds the room's reverb, in dB.</summary>
    public double ReverbSendDb { get; set; }

    /// <summary>"linear" or "smooth" (Catmull–Rom through the keyframes).</summary>
    public string Interpolation { get; set; } = "linear";

    public List<SpatialKeyframe> Path { get; set; } = [];

    [JsonIgnore] public string? ResolvedAudio { get; set; }
}

/// <summary>
/// Gain = |(1 − dipole) + dipole · cos θ| ^ power, θ between the way the source faces
/// and the way to the listener: dipole 0 is omnidirectional, 0.5 a cardioid, 1 a figure of eight.
/// </summary>
public sealed class SpatialDirectivity
{
    public double Dipole { get; set; }
    public double Power { get; set; } = 1;
}

/// <summary>
/// An Ambisonic recording played around the listener: AmbiX (ACN order, SN3D),
/// orders 0 to 3. Either one multichannel file, or one mono file per channel.
/// </summary>
public sealed class SpatialBed
{
    public string? Id { get; set; }
    public string? Name { get; set; }
    public int Order { get; set; } = 1;
    public string Normalization { get; set; } = "sn3d";
    public string? Audio { get; set; }
    public List<string>? Channels { get; set; }
    public double GainDb { get; set; }
    public double Start { get; set; }
    public bool Loop { get; set; }
    public double? End { get; set; }

    [JsonIgnore] public string? ResolvedAudio { get; set; }
    [JsonIgnore] public List<string>? ResolvedChannels { get; set; }
}

/// <summary>
/// A shoebox room, axis-aligned in the scene's frame. Walls: front (+x), back (−x),
/// left (+y), right (−y), ceiling (+z), floor (−z). Each wall is a material name or
/// its absorption: one number, or [low, mid, high] for about 400 Hz, 2.5 kHz and 15 kHz.
/// </summary>
public sealed class SpatialRoom
{
    public static readonly string[] WallNames = ["front", "back", "left", "right", "ceiling", "floor"];

    /// <summary>Approximate absorption [low, mid, high] of common surfaces.</summary>
    public static readonly IReadOnlyDictionary<string, double[]> Materials = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["generic"] = [0.10, 0.20, 0.30],
        ["brick"] = [0.03, 0.04, 0.07],
        ["concrete"] = [0.05, 0.07, 0.08],
        ["ceramic"] = [0.01, 0.02, 0.02],
        ["gravel"] = [0.60, 0.70, 0.80],
        ["carpet"] = [0.24, 0.69, 0.73],
        ["glass"] = [0.06, 0.03, 0.02],
        ["plaster"] = [0.12, 0.06, 0.04],
        ["wood"] = [0.11, 0.07, 0.06],
        ["metal"] = [0.20, 0.07, 0.06],
        ["rock"] = [0.13, 0.20, 0.24],
        ["curtain"] = [0.15, 0.55, 0.65],
        ["grass"] = [0.15, 0.45, 0.70],
        ["sand"] = [0.40, 0.60, 0.70],
        ["water"] = [0.01, 0.02, 0.03],
        ["open"] = [1, 1, 1],
    };

    public double[] Min { get; set; } = [-4, -3, -1.6];
    public double[] Max { get; set; } = [4, 3, 1.4];
    public Dictionary<string, JsonElement> Walls { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reflections traced per path, 0 to 4. Each reflection is placed and filtered on its own.</summary>
    public int ReflectionOrder { get; set; } = 2;

    /// <summary>Absorption [low, mid, high] of a wall; a wall not named takes "all", or generic.</summary>
    public double[] Absorption(string wall)
    {
        if (!Walls.TryGetValue(wall, out var value) && !Walls.TryGetValue("all", out value))
            return Materials["generic"];
        double[] bands;
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                var name = value.GetString() ?? "";
                if (!Materials.TryGetValue(name, out var m))
                    throw new MixValidationException($"'{name}' is not a known material. Known: {string.Join(", ", Materials.Keys)}.");
                bands = m;
                break;
            case JsonValueKind.Number:
                var a = value.GetDouble();
                bands = [a, a, a];
                break;
            case JsonValueKind.Array when value.GetArrayLength() == 3:
                bands = [.. value.EnumerateArray().Select(e => e.GetDouble())];
                break;
            default:
                throw new MixValidationException($"Wall '{wall}' must be a material name, a number, or [low, mid, high].");
        }
        if (bands.Any(b => b is < 0 or > 1)) throw new MixValidationException($"Wall '{wall}': absorption is 0 to 1.");
        return bands;
    }

    public double Volume => (Max[0] - Min[0]) * (Max[1] - Min[1]) * (Max[2] - Min[2]);
}

/// <summary>
/// The room's late reverb. Without <see cref="Seconds"/> the reverb time is worked
/// out from the room (Eyring); a scene without a room has reverb only when it gives one.
/// </summary>
public sealed class SpatialReverb
{
    public bool Enabled { get; set; } = true;
    public double? Seconds { get; set; }
    public double GainDb { get; set; }
}
