using LocalCompare.Core;
using LocalCompare.Desktop.Logic;

namespace LocalCompare.Engine.Tests;

public class DesktopMediaTests
{
    [Fact]
    public void MaximumBgraChannelIncludesAlphaAndToleranceIsInclusive()
    {
        var a = new PixelFrame(4, 1, [
            10, 20, 30, 255,  10, 10, 10, 255,  0, 0, 0, 0,  0, 0, 0, 0]);
        var b = new PixelFrame(4, 1, [
            10, 20, 30, 255,  14,  6, 13, 255,  0, 0, 0, 5,  0, 0, 255, 0]);
        var diff = new PixelComparison(a, b);
        Assert.Equal(4, diff.Total);
        Assert.Equal(3, diff.CountAbove(0));
        Assert.Equal(2, diff.CountAbove(4));
        Assert.Equal(1, diff.CountAbove(64));
        Assert.Equal(0, diff.CountAbove(255));
        Assert.NotEqual(diff.Heatmap(3)[6], diff.Heatmap(4)[6]);
    }

    [Fact]
    public void DifferentDimensionsCompareUnionAndLeaveEmptyCornerTransparent()
    {
        var wide = new PixelFrame(2, 1, new byte[8]);
        var tall = new PixelFrame(1, 2, new byte[8]);
        var diff = new PixelComparison(wide, tall);
        Assert.Equal((2, 2, 3), (diff.Width, diff.Height, diff.Total));
        Assert.Equal(2, diff.CountAbove(0));
        Assert.Equal(2, diff.CountAbove(64));
        var map = diff.Heatmap(0);
        Assert.Equal(16, map.Length);
        Assert.Equal(255, map[7]);
        Assert.Equal(255, map[11]);
        Assert.Equal(0, map[15]);
        Assert.Equal(diff.CountAbove(0), new PixelComparison(tall, wide).CountAbove(0));
    }

    [Fact]
    public void MissingPictureCountsEvenTransparentPixelsAsDifferent()
    {
        var frame = new PixelFrame(3, 2, new byte[24]);
        var diff = new PixelComparison(null, frame);
        Assert.Equal(6, diff.CountAbove(64));
        Assert.Equal(diff.Heatmap(0), new PixelComparison(frame, null).Heatmap(0));
        Assert.Equal(0, new PixelComparison(frame, frame).CountAbove(0));
    }

    [Fact]
    public void PixelBuffersRejectInvalidSizesAndSupportCancellation()
    {
        Assert.Throws<ArgumentException>(() => new PixelFrame(1, 2, new byte[4]));
        Assert.Throws<ArgumentOutOfRangeException>(() => PixelFrame.CheckSize(int.MaxValue, 2));
        var frame = new PixelFrame(1, 1, new byte[4]);
        Assert.Throws<OperationCanceledException>(() => new PixelComparison(frame, frame, new(true)));
        var diff = new PixelComparison(frame, frame);
        Assert.Throws<OperationCanceledException>(() => diff.Heatmap(0, new(true)));
    }

    [Fact]
    public void HexNavigationKeepsAbsoluteOffsetsAcrossRowsAndWraps()
    {
        HexDiffBlock[] blocks = [new(0, 3), new(7, 2), new(1L << 36, 500)];
        Assert.Equal(0, HexNavigation.FindBlock(blocks, -1, 1));
        Assert.Equal(1, HexNavigation.FindBlock(blocks, 0, 1));
        Assert.Equal(2, HexNavigation.FindBlock(blocks, 0, -1));
        Assert.Equal(0, HexNavigation.FindBlock(blocks, 1L << 36, 1));
        Assert.Equal(1, HexNavigation.FindBlock(blocks, 100, -1));
        Assert.Equal(-1, HexNavigation.FindBlock([], 0, 1));
        Assert.True(HexNavigation.TryParseOffset(" 0x1000000000 ", (1L << 36) + 1, out long offset));
        Assert.Equal(1L << 36, offset);
        Assert.False(HexNavigation.TryParseOffset("FF", 255, out _));
        Assert.False(HexNavigation.TryParseOffset("FFFFFFFFFFFFFFFF", long.MaxValue, out _));
        Assert.False(HexNavigation.TryParseOffset("0", 0, out _));
    }
}
