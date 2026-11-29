using CollimationSCT.Core;
using Xunit;

namespace CollimationSCT.Core.Tests;

public class OpticsValuesTests {
    [Fact]
    public void UsesNinaAndCameraByDefault() {
        var o = OpticsValues.Resolve(750, 3.75, 3.76);
        Assert.Equal(750, o.FocalLengthMM, 9); Assert.Equal(ValueSource.Nina, o.FocalLengthSource);
        Assert.Equal(3.75, o.FRatio, 9); Assert.Equal(ValueSource.Nina, o.FRatioSource);
        Assert.Equal(200, o.ApertureMM, 9);
        Assert.Equal(3.76, o.PixelSizeUm, 9); Assert.Equal(ValueSource.Camera, o.PixelSizeSource);
        Assert.False(o.UsesDefaults);
    }

    [Fact]
    public void OverridesWin() {
        var o = OpticsValues.Resolve(750, 3.75, 3.76, focalLengthOverride: 760, fRatioOverride: 3.8, pixelSizeOverride: 4.63);
        Assert.Equal(760, o.FocalLengthMM, 9); Assert.Equal(ValueSource.Override, o.FocalLengthSource);
        Assert.Equal(3.8, o.FRatio, 9); Assert.Equal(ValueSource.Override, o.FRatioSource);
        Assert.Equal(200, o.ApertureMM, 9);
        Assert.Equal(4.63, o.PixelSizeUm, 9); Assert.Equal(ValueSource.Override, o.PixelSizeSource);
    }

    [Fact]
    public void FocalLengthOverrideKeepsNinaAperture() {
        // only f overridden: aperture stays D = 750/3.75 = 200, N follows
        var o = OpticsValues.Resolve(750, 3.75, 3.76, focalLengthOverride: 800);
        Assert.Equal(200, o.ApertureMM, 9);
        Assert.Equal(4.0, o.FRatio, 9);
        Assert.Equal(ValueSource.Nina, o.FRatioSource);
    }

    [Fact]
    public void ReducerFactorGivesMirrorValues() {
        // profile holds the system with a 0.95x corrector: 950 mm f/4.75 on a 200/1000 mirror
        var o = OpticsValues.Resolve(950, 4.75, 3.76, reducerFactor: 0.95);
        Assert.Equal(1000, o.FocalLengthMM, 6);
        Assert.Equal(5.0, o.FRatio, 6);
        Assert.Equal(200, o.ApertureMM, 6);
    }

    [Fact]
    public void MissingValuesFallBackAndAreFlagged() {
        var o = OpticsValues.Resolve(0, double.NaN, 0);
        Assert.Equal(ValueSource.Default, o.FocalLengthSource);
        Assert.Equal(ValueSource.Default, o.FRatioSource);
        Assert.Equal(ValueSource.Default, o.PixelSizeSource);
        Assert.True(o.UsesDefaults);
        // the defaults are the most common SCT: 8" f/10
        Assert.Equal(2032, o.FocalLengthMM, 9);
        Assert.Equal(10, o.FRatio, 9);
    }
}
