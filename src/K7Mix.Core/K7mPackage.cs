using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using K7Mix.Core.Spatial;

namespace K7Mix.Core;

public static class K7mPackage
{
    public const string ManifestName = "manifest.json";
    public const string SourceSnapshotName = "source/entry.md";
    public const int CurrentVersion = MixDocument.ManifestVersion;
    public const string MidiDirectory = "midi";
    public const string SpatialDirectory = "spatial";
    public const string HrtfDirectory = "hrtf";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static void Save(MixDocument mix, string path, bool lockedCopy, IAudioEncoder encoder)
    {
        if (mix.Locked && !lockedCopy)
            throw new MixValidationException("This mix is locked. Export a locked copy from the editable original, or open an editable file.");

        if (!MixValidator.CanExport(mix, out var issues))
            throw new MixValidationException(issues.ToString());

        var working = mix.Clone();
        working.Locked = lockedCopy || mix.Locked;

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (string.IsNullOrWhiteSpace(directory))
            throw new MixValidationException("The output path could not be resolved.");
        Directory.CreateDirectory(directory);

        var temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        var backup = File.Exists(path) ? path + ".bak-" + Guid.NewGuid().ToString("N") : null;
        try
        {
            if (File.Exists(path) && backup is not null)
                File.Copy(path, backup, overwrite: false);

            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                PackAssets(working, zip, encoder);
                var manifest = ManifestDto.From(working);
                var json = JsonSerializer.Serialize(manifest, JsonOptions);
                WriteText(zip, ManifestName, json);
                if (!string.IsNullOrWhiteSpace(working.SourceMarkdownSnapshot))
                    WriteText(zip, SourceSnapshotName, working.SourceMarkdownSnapshot);
                WriteText(zip, "licenses/NOTICE.txt",
                    LegalNotice.PackagingDoesNotGrantPermission + Environment.NewLine + Environment.NewLine +
                    LegalNotice.LockIsNotEncryption + Environment.NewLine);
            }

            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
        }
        catch
        {
            if (File.Exists(temp))
            {
                try { File.Delete(temp); } catch { /* keep the previous file */ }
            }
            if (backup is not null && File.Exists(backup) && !File.Exists(path))
                File.Move(backup, path);
            throw;
        }
        finally
        {
            if (backup is not null && File.Exists(backup) && File.Exists(path))
            {
                try { File.Delete(backup); } catch { /* leftover backup is harmless */ }
            }
        }
    }

    public static MixDocument Load(string path, string extractDirectory)
    {
        if (!File.Exists(path))
            throw new MixValidationException($"Package not found: {path}");

        Directory.CreateDirectory(extractDirectory);
        ZipFile.ExtractToDirectory(path, extractDirectory, overwriteFiles: true);
        var manifestPath = Path.Combine(extractDirectory, ManifestName);
        if (!File.Exists(manifestPath))
            throw new MixValidationException("This file is not a .k7m package: manifest.json is missing.");

        var json = File.ReadAllText(manifestPath, Encoding.UTF8);
        var dto = JsonSerializer.Deserialize<ManifestDto>(json, JsonOptions)
                  ?? throw new MixValidationException("manifest.json could not be read.");
        if (!string.Equals(dto.Format, MixDocument.FormatName, StringComparison.OrdinalIgnoreCase))
            throw new MixValidationException($"Unsupported format '{dto.Format}'.");
        if (dto.FormatVersion < 1 || dto.FormatVersion > CurrentVersion)
        {
            throw new MixValidationException(
                $"Unsupported .k7m format version {dto.FormatVersion}. " +
                $"This app reads versions 1 to {CurrentVersion}.");
        }

        var mix = dto.ToDocument(extractDirectory);
        var snapshot = Path.Combine(extractDirectory, SourceSnapshotName.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(snapshot))
            mix.SourceMarkdownSnapshot = File.ReadAllText(snapshot, Encoding.UTF8);
        ValidateRequiredFiles(mix, extractDirectory);
        foreach (var track in mix.Tracks)
        {
            if (track.IsMidi)
            {
                // A MIDI track's length is the notes', not the manifest's say-so.
                try { track.Duration = KacPiano.Duration(track.OriginalSourcePath!); }
                catch (MixValidationException ex)
                {
                    throw new MixValidationException($"MIDI track '{track.Title}' cannot be played: {ex.Message}");
                }
                continue;
            }
            if (track.Duration > TimeSpan.Zero) continue;
            var audio = track.OriginalSourcePath
                ?? (string.IsNullOrWhiteSpace(track.PackagedAudioPath)
                    ? null
                    : Path.Combine(extractDirectory, track.PackagedAudioPath.Replace('/', Path.DirectorySeparatorChar)));
            if (string.IsNullOrWhiteSpace(audio) || !File.Exists(audio)) continue;
            try { track.Duration = FfmpegAudioEncoder.ProbeDuration(audio); }
            catch { /* leave zero; the player will report it */ }
        }
        return mix;
    }

    /// <summary>
    /// The tape's title, colours and track list without unpacking its audio, for a
    /// list of tapes. The document's file paths lead nowhere, except those of its
    /// artwork when it is given a folder to put it in. Null when unreadable.
    /// </summary>
    public static MixDocument? Peek(string path, string? artwork = null)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            using var json = zip.GetEntry(ManifestName)?.Open();
            if (json is null) return null;
            if (artwork is not null)
            {
                foreach (var entry in zip.Entries.Where(e => e.Name is not ("" or "." or "..") && e.FullName == "artwork/" + e.Name))
                {
                    Directory.CreateDirectory(Path.Combine(artwork, "artwork"));
                    entry.ExtractToFile(Path.Combine(artwork, "artwork", entry.Name), overwrite: true);
                }
            }
            return JsonSerializer.Deserialize<ManifestDto>(json, JsonOptions)?.ToDocument(artwork ?? "");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException
                                       or MixValidationException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void ValidateRequiredFiles(MixDocument mix, string root)
    {
        foreach (var track in mix.Tracks)
        {
            if (string.IsNullOrWhiteSpace(track.PackagedAudioPath))
                throw new MixValidationException($"Track '{track.Title}' has no packaged audio path.");
            var audio = Path.Combine(root, track.PackagedAudioPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(audio))
                throw new MixValidationException($"Packaged audio missing: {track.PackagedAudioPath}");
        }
    }

    private static void PackAssets(MixDocument mix, ZipArchive zip, IAudioEncoder encoder)
    {
        var hrtfs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < mix.Tracks.Count; i++)
        {
            var track = mix.Tracks[i];
            if (track.Spatial is not null)
            {
                PackSpatial(track, zip, encoder, hrtfs);
                continue;
            }
            var source = track.OriginalSourcePath ?? AbsoluteFrom(null, track.PackagedAudioPath);
            if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
                throw new MixValidationException($"Track '{track.Title}' has no audio file to package.");

            if (track.IsMidi)
            {
                // Stored as it is: the file is the track, and its bytes are its sound.
                var midi = $"{MidiDirectory}/{track.Id}.mid";
                WriteBytes(zip, midi, File.ReadAllBytes(source));
                track.PackagedAudioPath = midi;
                track.Synth ??= KacPiano.Id;
                continue;
            }

            var dest = $"audio/{track.Id}{PlaybackProfile.FileExtension}";

            using var output = new MemoryStream();
            encoder.EncodeToProfile(source, output, track);
            WriteBytes(zip, dest, output.ToArray());
            track.PackagedAudioPath = dest;
            track.EncodedProfile = PlaybackProfile.Id;
        }

        PackBox(mix, zip);

        if (!string.IsNullOrWhiteSpace(mix.LicenseDocumentPath) && File.Exists(mix.LicenseDocumentPath))
        {
            var name = "licenses/mix" + Path.GetExtension(mix.LicenseDocumentPath);
            WriteBytes(zip, name, File.ReadAllBytes(mix.LicenseDocumentPath));
            mix.LicenseDocuments.Add(name);
        }

        foreach (var track in mix.Tracks)
        {
            if (string.IsNullOrWhiteSpace(track.LicenseDocumentPath) || !File.Exists(track.LicenseDocumentPath))
                continue;
            var name = $"licenses/{track.Id}{Path.GetExtension(track.LicenseDocumentPath)}";
            WriteBytes(zip, name, File.ReadAllBytes(track.LicenseDocumentPath));
            mix.LicenseDocuments.Add(name);
        }
    }

    /// <summary>
    /// A spatial track: each source as a mono Ogg Vorbis file, each Ambisonic bed as
    /// one mono file per channel, the HRTF the render used, and the binaural render
    /// itself as the track's audio. A scene that came from a package is not rendered
    /// again; its render is the audio already there.
    /// </summary>
    private static void PackSpatial(MixTrack track, ZipArchive zip, IAudioEncoder encoder, HashSet<string> hrtfs)
    {
        var scene = track.Spatial!;
        var packed = scene.Clone();
        var folder = $"{SpatialDirectory}/{track.Id}";
        for (var s = 0; s < scene.Sources.Count; s++)
        {
            var source = scene.Sources[s];
            var file = source.ResolvedAudio ?? source.Audio;
            if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
                throw new MixValidationException($"'{track.Title}': the sound of source '{source.Id}' is missing ({file}).");
            var name = $"{folder}/{source.Id}.ogg";
            using var output = new MemoryStream();
            encoder.EncodeStem(file, output, null);
            WriteBytes(zip, name, output.ToArray());
            packed.Sources[s].Audio = name;
        }
        for (var b = 0; b < scene.Beds.Count; b++)
        {
            var bed = scene.Beds[b];
            var names = new List<string>();
            for (var c = 0; c < SphericalHarmonics.ChannelCount(bed.Order); c++)
            {
                var file = bed.ResolvedChannels?[c] ?? bed.ResolvedAudio ?? bed.Audio;
                if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
                    throw new MixValidationException($"'{track.Title}': a channel of bed '{bed.Id}' is missing ({file}).");
                var name = $"{folder}/{bed.Id}_{c:00}.ogg";
                using var output = new MemoryStream();
                encoder.EncodeStem(file, output, bed.ResolvedChannels is null ? c : null);
                WriteBytes(zip, name, output.ToArray());
                names.Add(name);
            }
            packed.Beds[b].Channels = names;
            packed.Beds[b].Audio = null;
        }

        string hrtf;
        if (scene.ResolvedHrtf is null)
        {
            hrtf = $"{HrtfDirectory}/{HrtfSet.BuiltinFileName}";
            if (hrtfs.Add(hrtf))
            {
                using var builtin = HrtfSet.OpenBuiltin();
                using var bytes = new MemoryStream();
                builtin.CopyTo(bytes);
                WriteBytes(zip, hrtf, bytes.ToArray());
            }
        }
        else
        {
            if (!File.Exists(scene.ResolvedHrtf))
                throw new MixValidationException($"'{track.Title}': its HRTF file is missing ({scene.ResolvedHrtf}).");
            hrtf = $"{HrtfDirectory}/{Path.GetFileName(scene.ResolvedHrtf)}";
            if (hrtfs.Add(hrtf)) WriteBytes(zip, hrtf, File.ReadAllBytes(scene.ResolvedHrtf));
        }
        packed.Hrtf = hrtf;
        packed.Renderer = SpatialRenderer.Id;

        var dest = $"audio/{track.Id}{PlaybackProfile.FileExtension}";
        var source2 = track.OriginalSourcePath;
        using (var output = new MemoryStream())
        {
            if (SpatialScene.IsSceneFile(source2) || source2 is null || !File.Exists(source2))
            {
                var wav = Path.Combine(Path.GetTempPath(), "k7mix-" + Guid.NewGuid().ToString("N") + ".wav");
                try
                {
                    using (var renderer = new SpatialRenderer(scene)) renderer.RenderToWav(wav);
                    encoder.EncodeToProfile(wav, output, track);
                }
                finally
                {
                    try { File.Delete(wav); } catch { /* temp */ }
                }
            }
            else encoder.EncodeToProfile(source2, output, track);
            WriteBytes(zip, dest, output.ToArray());
        }
        track.PackagedAudioPath = dest;
        track.EncodedProfile = PlaybackProfile.Id;
        track.SourceExtension = SpatialScene.FileExtension;
        track.Spatial = packed;
    }

    public const string BoxPrintName = "box/box.pdf", InsertPrintName = "box/insert.pdf", BoxPictureName = "box/box.webp";

    /// <summary>
    /// The artwork, no larger than print needs, and what is made from it: the sheet for the
    /// plastic case, the box to fold, and the picture of the case with its tape. A few hundred kilobytes.
    /// </summary>
    private static void PackBox(MixDocument mix, ZipArchive zip)
    {
        var look = mix.Appearance;
        // The box is drawn from the pictures where they are now, before the paths point into the package.
        var sheet = CassetteBox.Pdf(mix, insert: false);
        var insert = CassetteBox.Pdf(mix, box: false);
        var picture = CassetteBox.PairWebp(mix, 1000);
        look.FrontArtworkPath = Pack(look.FrontArtworkPath, "artwork/front.jpg", ArtworkCrop.ForPrint);
        look.BackArtworkPath = Pack(look.BackArtworkPath, "artwork/back.jpg", ArtworkCrop.ForPrint);
        look.LogoPath = Pack(look.LogoPath, "artwork/logo.png", File.ReadAllBytes);
        WriteBytes(zip, BoxPrintName, sheet);
        WriteBytes(zip, InsertPrintName, insert);
        WriteBytes(zip, BoxPictureName, picture);

        string? Pack(string? path, string name, Func<string, byte[]> read)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            WriteBytes(zip, name, read(path));
            return name;
        }
    }

    /// <summary>
    /// Makes a finished tape's box again from what the tape holds, and puts it in the
    /// file. The audio is not touched, and a locked tape is refused.
    /// </summary>
    public static void RefreshBox(string path)
    {
        var folder = Path.Combine(Path.GetTempPath(), "k7mix-box-" + Guid.NewGuid().ToString("N"));
        var temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            var mix = OpenForBox(path, folder);
            if (mix.Locked) throw new MixValidationException("This mix is locked.");
            File.Copy(path, temp);
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Update))
            {
                foreach (var old in zip.Entries.Where(IsBox).ToList()) old.Delete();
                PackBox(mix, zip);
                using var reader = new StreamReader(zip.GetEntry(ManifestName)!.Open(), Encoding.UTF8);
                var manifest = System.Text.Json.Nodes.JsonNode.Parse(reader.ReadToEnd())!;
                reader.Dispose();
                var written = JsonSerializer.SerializeToNode(ManifestDto.From(mix), JsonOptions)!;
                manifest["appearance"] = written["appearance"]!.DeepClone(); // the artwork's names; the rest stays as it was
                zip.GetEntry(ManifestName)!.Delete();
                WriteText(zip, ManifestName, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>The tape's title, colours, tracks and pictures, without unpacking its audio.</summary>
    public static MixDocument OpenForBox(string path, string folder)
    {
        using var zip = ZipFile.OpenRead(path);
        Directory.CreateDirectory(folder);
        foreach (var entry in zip.Entries.Where(e => IsBox(e) && e.Name.Length > 0))
            entry.ExtractToFile(Path.Combine(Directory.CreateDirectory(Path.Combine(folder, Path.GetDirectoryName(entry.FullName)!)).FullName, entry.Name), overwrite: true);
        using var json = zip.GetEntry(ManifestName)?.Open()
            ?? throw new MixValidationException("This file is not a .k7m package: manifest.json is missing.");
        return JsonSerializer.Deserialize<ManifestDto>(json, JsonOptions)!.ToDocument(folder);
    }

    private static bool IsBox(ZipArchiveEntry entry)
    {
        var parts = entry.FullName.Split('/');
        return parts.Length == 2 && (parts[0] is "artwork" or "box") && parts[1] == entry.Name && entry.Name is not (".." or ".");
    }

    private static string? AbsoluteFrom(string? root, string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return null;
        if (Path.IsPathRooted(relative)) return relative;
        if (string.IsNullOrWhiteSpace(root)) return relative;
        return Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
    }

    private static void WriteText(ZipArchive zip, string name, string text) =>
        WriteBytes(zip, name, Encoding.UTF8.GetBytes(text));

    private static void WriteBytes(ZipArchive zip, string name, byte[] bytes)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
        using var stream = entry.Open();
        stream.Write(bytes);
    }

    public static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}

internal sealed class ManifestDto
{
    public string Format { get; set; } = MixDocument.FormatName;
    public int FormatVersion { get; set; } = MixDocument.ManifestVersion;
    public bool Locked { get; set; }
    public string Title { get; set; } = "";
    public string? Subtitle { get; set; }
    public string? Description { get; set; }
    public string? SourceUrl { get; set; }
    public string? License { get; set; }
    public string? SideALabel { get; set; }
    public string? SideBLabel { get; set; }
    public int? SideBStartTrack { get; set; }
    public AppearanceDto Appearance { get; set; } = new();
    public List<TrackDto> Tracks { get; set; } = [];
    public List<string> LicenseDocuments { get; set; } = [];
    public Dictionary<string, string> UnknownFields { get; set; } = new();
    public string LegalNotice { get; set; } = Core.LegalNotice.PackagingDoesNotGrantPermission;

    public static ManifestDto From(MixDocument mix) => new()
    {
        Format = MixDocument.FormatName,
        FormatVersion = mix.RequiredVersion,
        Locked = mix.Locked,
        Title = mix.Title,
        Subtitle = string.IsNullOrWhiteSpace(mix.Subtitle) ? null : mix.Subtitle,
        Description = mix.Description,
        SourceUrl = mix.SourceUrl,
        License = mix.License,
        SideALabel = mix.SideALabel,
        SideBLabel = mix.SideBLabel,
        SideBStartTrack = mix.SideBStartTrack,
        Appearance = new AppearanceDto
        {
            Font = mix.Appearance.Font.Id,
            FontFamily = mix.Appearance.Font.Bundled ? null : mix.Appearance.Font.FamilyName,
            FontScreenFamily = mix.Appearance.Font.Bundled ? null : mix.Appearance.Font.ScreenFamily,
            TextColor = mix.Appearance.TextColor.ToHex(),
            TapeColor = mix.Appearance.TapeColor.ToHex(),
            StickerColor = mix.Appearance.StickerColor.ToHex(),
            FrontArtwork = mix.Appearance.FrontArtworkPath,
            BackArtwork = mix.Appearance.BackArtworkPath,
            Logo = mix.Appearance.LogoPath,
            BrandFont = mix.Appearance.BrandFont?.Id,
            BrandFontFamily = mix.Appearance.BrandFont is { Bundled: false } brand ? brand.FamilyName : null,
            BrandWords = mix.Appearance.BrandWords.Count == 0 ? null : [.. mix.Appearance.BrandWords],
            Stripes = mix.Appearance.Stripes.Count == 0 ? null : mix.Appearance.Stripes.Select(c => c.ToHex()).ToList(),
        },
        Tracks = mix.Tracks.Select(t => new TrackDto
        {
            Id = t.Id,
            Title = t.Title,
            Codename = string.IsNullOrWhiteSpace(t.Codename) ? null : t.Codename,
            License = t.License,
            Source = t.Source,
            Kind = t.IsMidi ? "midi" : null,
            Audio = t.IsMidi ? null : t.PackagedAudioPath,
            Midi = t.IsMidi ? t.PackagedAudioPath : null,
            Synth = t.IsMidi ? t.Synth ?? KacPiano.Id : null,
            DurationSeconds = t.Duration.TotalSeconds,
            SourceExtension = t.SourceExtension,
            SourceSha256 = t.SourceSha256,
            EncodedProfile = t.IsMidi ? null : t.EncodedProfile,
            TransitionIn = t.TransitionIn.ToToken(),
            Loop = t.Loop,
            Part = t.Part == TrackPart.Main ? null : t.Part.ToString().ToLowerInvariant(),
            Unlisted = t.Unlisted ? true : null,
            GainDb = t.GainDb == 0 ? null : t.GainDb,
            Spatial = t.Spatial,
        }).ToList(),
        LicenseDocuments = [.. mix.LicenseDocuments],
        UnknownFields = new Dictionary<string, string>(mix.UnknownFields, StringComparer.OrdinalIgnoreCase),
    };

    public MixDocument ToDocument(string root)
    {
        var mix = new MixDocument
        {
            Title = Title,
            Subtitle = Subtitle ?? "",
            Description = Description ?? "",
            SourceUrl = SourceUrl ?? "",
            License = License ?? "",
            SideALabel = SideALabel ?? "",
            SideBLabel = SideBLabel ?? "",
            SideBStartTrack = SideBStartTrack,
            Locked = Locked,
        };
        // A standard Logarktos face this computer's catalog does not list is set
        // by the family name the package carries, not refused.
        mix.Appearance.Font = !CassetteFont.TryParse(Appearance.Font, out _) && !string.IsNullOrWhiteSpace(Appearance.FontFamily)
            ? CassetteFont.FromFamily(Appearance.FontFamily, Appearance.FontScreenFamily)
            : CassetteFont.Parse(Appearance.Font);
        if (!string.IsNullOrWhiteSpace(Appearance.BrandFont))
            mix.Appearance.BrandFont = !CassetteFont.TryParse(Appearance.BrandFont, out _) && !string.IsNullOrWhiteSpace(Appearance.BrandFontFamily)
                ? CassetteFont.FromFamily(Appearance.BrandFontFamily)
                : CassetteFont.Parse(Appearance.BrandFont);
        mix.Appearance.BrandWords.AddRange(Appearance.BrandWords ?? []);
        mix.Appearance.TextColor = HexColor.Parse(Appearance.TextColor ?? "#000000", "textColor");
        mix.Appearance.TapeColor = HexColor.Parse(Appearance.TapeColor ?? "#1E1E22", "tapeColor");
        mix.Appearance.StickerColor = HexColor.Parse(Appearance.StickerColor ?? "#CDBA9E", "stickerColor");
        mix.Appearance.FrontArtworkPath = Combine(root, Appearance.FrontArtwork);
        mix.Appearance.BackArtworkPath = Combine(root, Appearance.BackArtwork);
        mix.Appearance.LogoPath = Combine(root, Appearance.Logo);
        mix.Appearance.Stripes.AddRange((Appearance.Stripes ?? []).Select(s => HexColor.Parse(s, "stripes")));
        foreach (var kv in UnknownFields) mix.UnknownFields[kv.Key] = kv.Value;
        mix.LicenseDocuments.AddRange(LicenseDocuments);
        foreach (var t in Tracks)
        {
            var midi = string.Equals(t.Kind, "midi", StringComparison.OrdinalIgnoreCase);
            if (!midi && !string.IsNullOrWhiteSpace(t.Kind) &&
                !string.Equals(t.Kind, "audio", StringComparison.OrdinalIgnoreCase))
                throw new MixValidationException($"Track '{t.Title}' is of an unknown kind '{t.Kind}'.");
            var file = midi ? t.Midi : t.Audio;
            mix.Tracks.Add(new MixTrack
            {
                Id = string.IsNullOrWhiteSpace(t.Id) ? MixTrack.NewId() : t.Id,
                Title = t.Title ?? "",
                Codename = t.Codename ?? "",
                License = t.License ?? "",
                Source = t.Source ?? "",
                Duration = TimeSpan.FromSeconds(t.DurationSeconds),
                TransitionIn = TransitionParser.Parse(t.TransitionIn, mix.Tracks.Count),
                Loop = t.Loop,
                Part = TrackCsv.PartOf(t.Part),
                Unlisted = t.Unlisted ?? false,
                PackagedAudioPath = file,
                OriginalSourcePath = Combine(root, file),
                SourceExtension = t.SourceExtension,
                SourceSha256 = t.SourceSha256,
                EncodedProfile = t.EncodedProfile ?? PlaybackProfile.Id,
                Kind = midi ? TrackKind.Midi : TrackKind.Audio,
                Synth = midi ? t.Synth ?? KacPiano.Id : null,
                GainDb = t.GainDb ?? 0,
                Spatial = ResolveScene(t, root),
            });
        }
        if (FormatVersion < 2) MigrateTransitionsToVersion2(mix);
        return mix;
    }

    /// <summary>
    /// Version 1 stored a boundary on the outgoing track, so track <em>i</em> held
    /// the transition into track <em>i+1</em> and the last track's value was never
    /// used. Version 2 stores it on the incoming track, which frees the first
    /// track's slot for the loop back to the start. Shift each value one place
    /// forward and leave the loop back at none: a version 1 tape stopped at the end
    /// rather than looping, so it has no such boundary to carry over.
    /// </summary>
    private void MigrateTransitionsToVersion2(MixDocument mix)
    {
        for (var i = mix.Tracks.Count - 1; i >= 1; i--)
            mix.Tracks[i].TransitionIn = TransitionParser.Parse(Tracks[i - 1].TransitionOut, i);
        if (mix.Tracks.Count > 0)
            mix.Tracks[0].TransitionIn = TrackTransition.None;
    }

    /// <summary>
    /// A spatial track's scene, its files resolved inside the package. A scene this
    /// reader cannot use leaves the track an ordinary audio track: its audio is the
    /// render, and that plays either way.
    /// </summary>
    private static SpatialScene? ResolveScene(TrackDto t, string root)
    {
        if (t.Spatial is null) return null;
        try
        {
            t.Spatial.Resolve(root);
            return t.Spatial;
        }
        catch (MixValidationException)
        {
            return null;
        }
    }

    private static string? Combine(string root, string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return null;
        return Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
    }
}

internal sealed class AppearanceDto
{
    public string? Font { get; set; }
    public string? FontFamily { get; set; }
    public string? FontScreenFamily { get; set; }
    public string? TextColor { get; set; }
    public string? TapeColor { get; set; }
    public string? StickerColor { get; set; }
    public string? FrontArtwork { get; set; }
    public string? BackArtwork { get; set; }

    /// <summary>A maker's mark for the box: a PNG on nothing.</summary>
    public string? Logo { get; set; }

    /// <summary>The maker's own face, and the words at the title's ends that take it.</summary>
    public string? BrandFont { get; set; }
    public string? BrandFontFamily { get; set; }
    public List<string>? BrandWords { get; set; }

    /// <summary>The colours of the stripes on the box and the label.</summary>
    public List<string>? Stripes { get; set; }
}

internal sealed class TrackDto
{
    public string? Id { get; set; }
    public string? Title { get; set; }
    public string? Codename { get; set; }
    public string? License { get; set; }
    public string? Source { get; set; }
    /// <summary>"midi" for a MIDI track (format version 3); absent or "audio" otherwise.</summary>
    public string? Kind { get; set; }
    public string? Audio { get; set; }

    /// <summary>A MIDI track's Standard MIDI File, midi/&lt;id&gt;.mid.</summary>
    public string? Midi { get; set; }

    /// <summary>The synth profile a MIDI track is played with (kac-piano-1).</summary>
    public string? Synth { get; set; }

    /// <summary>Playback level in dB, applied when the track plays.</summary>
    public double? GainDb { get; set; }
    public double DurationSeconds { get; set; }
    public string? SourceExtension { get; set; }
    public string? SourceSha256 { get; set; }
    public string? EncodedProfile { get; set; }

    /// <summary>The boundary that brings playback into this track.</summary>
    public string? TransitionIn { get; set; }

    /// <summary>Play this track through twice before moving on.</summary>
    public bool Loop { get; set; }

    /// <summary>"intro" or "outro" for the track before or after the loop; absent for every other.</summary>
    public string? Part { get; set; }

    /// <summary>Plays, but is not printed in the track list.</summary>
    public bool? Unlisted { get; set; }

    /// <summary>A spatial track's scene (see spatial-audio.md); its audio is the binaural render.</summary>
    public SpatialScene? Spatial { get; set; }

    /// <summary>
    /// Read only, for format version 1, which stored the boundary on the outgoing
    /// track. Never written: leaving it null keeps it out of the manifest.
    /// </summary>
    public string? TransitionOut { get; set; }
}
