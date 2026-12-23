using NAudio.Vorbis;
using NAudio.Wave;

namespace K7Mix.Core;

/// <summary>
/// An Ogg Vorbis track that goes back to its first sample exactly. NVorbis lands 704
/// samples late when it seeks to 0 in a file whose first block is a short one (a track
/// that opens on an attack), so every loop of it would jump by 16 ms. Going back to the
/// start therefore opens the file again.
/// </summary>
internal sealed class VorbisTrackStream(string path) : WaveStream
{
    private VorbisWaveReader _reader = new(path);
    private bool _touched;

    public override WaveFormat WaveFormat => _reader.WaveFormat;
    public override long Length => _reader.Length;

    public override long Position
    {
        get => _reader.Position;
        set
        {
            if (value != 0)
            {
                _touched = true;
                _reader.Position = value;
                return;
            }
            if (!_touched) return;
            var fresh = new VorbisWaveReader(path);
            _reader.Dispose();
            _reader = fresh;
            _touched = false;
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        _touched = true;
        return _reader.Read(buffer, offset, count);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _reader.Dispose();
        base.Dispose(disposing);
    }
}
