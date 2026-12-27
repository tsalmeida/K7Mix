using System.Collections.Concurrent;

namespace K7Mix.Tests;

public class HandOverTests
{
    [Fact]
    public void Files_sent_before_and_after_the_window_is_ready_all_arrive_in_order()
    {
        var name = "K7Mix.Tests." + Guid.NewGuid().ToString("N");
        using var handOver = new HandOver(name);
        Assert.True(HandOver.Send(@"L:\Música\first tape.k7m", name));
        Thread.Sleep(200);

        using var got = new BlockingCollection<string>();
        handOver.Deliver(got.Add);
        Assert.True(got.TryTake(out var first, 5000));
        Assert.Equal(@"L:\Música\first tape.k7m", first);

        Assert.True(HandOver.Send(@"L:\second.k7m", name));
        Assert.True(got.TryTake(out var second, 5000));
        Assert.Equal(@"L:\second.k7m", second);
    }

    [Fact]
    public void Sending_with_nobody_listening_gives_up() =>
        Assert.False(HandOver.Send("x", "K7Mix.Tests." + Guid.NewGuid().ToString("N"), timeoutMs: 100));

    [Fact]
    public void A_picker_starts_in_the_remembered_folder_or_the_nearest_one_left()
    {
        var root = Directory.CreateTempSubdirectory("k7mix-folder-").FullName;
        Assert.Equal(root, PickerFolder.Nearest(root));
        Assert.Equal(root, PickerFolder.Nearest(Path.Combine(root, "gone", "deeper")));
        Assert.Null(PickerFolder.Nearest(null));
        Assert.Null(PickerFolder.Nearest(""));
    }
}
