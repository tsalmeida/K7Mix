using System.Runtime.InteropServices;
using K7Mix.Core;

namespace K7Mix;

/// <summary>
/// <c>K7Mix --box tape.k7m [--into folder]</c>: makes the tape's case and box again, puts them in the
/// file, and writes the sheets to print and the pictures into the folder. No window.
/// </summary>
internal static class BoxCommand
{
    public static int? Run(string[] args)
    {
        if (args is not ["--box", var tape, ..]) return null;
        AttachConsole(-1);
        var work = Path.Combine(Path.GetTempPath(), "k7mix-box-" + Guid.NewGuid().ToString("N"));
        try
        {
            tape = Path.GetFullPath(tape);
            K7mPackage.RefreshBox(tape);
            if (args is [_, _, "--into", var into])
            {
                var mix = K7mPackage.OpenForBox(tape, work);
                into = Path.GetFullPath(into);
                Directory.CreateDirectory(into);
                foreach (var (name, make) in new (string, Func<byte[]>)[]
                         {
                             ("Insert.pdf", () => CassetteBox.Pdf(mix, box: false)),
                             ("Box.pdf", () => CassetteBox.Pdf(mix, insert: false)),
                             ("Jewel case (3D).webp", () => CassetteBox.CaseWebp(mix, 1000)),
                             ("Jewel case (3D, back).webp", () => CassetteBox.CaseWebp(mix, 1000, back: true)),
                             ("Box (front).png", () => CassetteBox.FacePng(mix, BoxPanel.Front, 15)),
                             ("Box (back).png", () => CassetteBox.FacePng(mix, BoxPanel.Back, 15)),
                             ("Box (3D).webp", () => CassetteBox.ShotWebp(mix, 1000)),
                             ("Box (3D, back).webp", () => CassetteBox.ShotWebp(mix, 1000, back: true)),
                             ("Cassette.webp", () => CassetteBox.TapeWebp(mix, 1200)),
                             ("Jewel case and cassette (3D).webp", () => CassetteBox.PairWebp(mix, 1600)),
                         })
                {
                    var file = Path.Combine(into, name);
                    if (file.Length >= 260) throw new MixValidationException($"The path is too long; shorten the folder: {file}");
                    File.WriteAllBytes(file, make());
                }
            }
            Console.WriteLine(tape);
            return 0;
        }
        catch (Exception ex)
        {
            AppLog.Error("Box", ex);
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
        finally
        {
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
        }
    }

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int process);
}
