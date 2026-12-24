using K7Mix.Core;

namespace K7Mix.Tests;

public class ArtworkCropTests
{
    [Fact]
    public void A_picture_that_is_too_wide_loses_its_sides_evenly()
    {
        // 2:1 into 1:1 keeps the full height and half the width, centred.
        var crop = ArtworkCrop.CenterCrop(400, 200, 1.0);
        Assert.Equal(200, crop.Width);
        Assert.Equal(200, crop.Height);
        Assert.Equal(100, crop.X);
        Assert.Equal(0, crop.Y);
    }

    [Fact]
    public void A_picture_that_is_too_tall_loses_its_top_and_bottom_evenly()
    {
        var crop = ArtworkCrop.CenterCrop(200, 400, 1.0);
        Assert.Equal(200, crop.Width);
        Assert.Equal(200, crop.Height);
        Assert.Equal(0, crop.X);
        Assert.Equal(100, crop.Y);
    }

    [Fact]
    public void A_picture_already_at_the_target_keeps_all_of_itself()
    {
        // This is what makes re-saving a package leave the artwork alone, and how
        // someone who wants to choose the framing does it: supply the right shape.
        var crop = ArtworkCrop.CenterCrop(710, 1110, CassetteBoxDieline.FrontAspect);
        Assert.Equal((0, 0, 710, 1110), (crop.X, crop.Y, crop.Width, crop.Height));
    }

    [Fact]
    public void Cropping_is_idempotent()
    {
        var first = ArtworkCrop.CenterCrop(1234, 567, CassetteBoxDieline.FrontAspect);
        var second = ArtworkCrop.CenterCrop(first.Width, first.Height, CassetteBoxDieline.FrontAspect);
        Assert.Equal(0, second.X);
        Assert.Equal(0, second.Y);
        Assert.Equal(first.Width, second.Width);
        Assert.Equal(first.Height, second.Height);
    }

    [Fact]
    public void A_degenerate_size_is_returned_untouched_rather_than_throwing()
    {
        var crop = ArtworkCrop.CenterCrop(0, 0, CassetteBoxDieline.FrontAspect);
        Assert.Equal(0, crop.Width);
        Assert.Equal(0, crop.Height);
    }
}
