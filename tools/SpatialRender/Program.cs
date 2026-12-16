using K7Mix.Core.Spatial;
using NAudio.Wave;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: SpatialRender <scene.k7s> <out.wav>");
    return 2;
}
var scene = SpatialScene.Load(Path.GetFullPath(args[0]));
using var renderer = new SpatialRenderer(scene);
using var writer = new WaveFileWriter(Path.GetFullPath(args[1]), renderer.WaveFormat);
var buffer = new float[SpatialRenderer.BlockSize * 2 * 64];
float peak = 0;
int got;
while ((got = renderer.Read(buffer, 0, buffer.Length)) > 0)
{
    for (var i = 0; i < got; i++) peak = Math.Max(peak, Math.Abs(buffer[i]));
    writer.WriteSamples(buffer, 0, got);
}
Console.WriteLine($"peak {peak:F4}");
return peak >= 1f ? 3 : 0;
