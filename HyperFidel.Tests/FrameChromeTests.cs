using Avalonia;
using HyperFidel;
using Xunit;

namespace HyperFidel.Tests;

/// <summary>Verifies the floating frame chrome and its immersive override.</summary>
public sealed class FrameChromeTests
{
    /// <summary>The normal frame is inset, rounded, bordered and shadowed.</summary>
    [Fact]
    public void For_Normal_KeepsFloatingChrome()
    {
        var chrome = FrameChrome.For(immersive: false);

        Assert.Equal(new Thickness(10, 12, 10, 12), chrome.Margin);
        Assert.Equal(new CornerRadius(18), chrome.CornerRadius);
        Assert.Equal(new Thickness(1), chrome.BorderThickness);
        Assert.True(chrome.Shadow.Count > 0);
    }

    /// <summary>Immersive playback removes every piece of frame chrome.</summary>
    [Fact]
    public void For_Immersive_RemovesAllChrome()
    {
        var chrome = FrameChrome.For(immersive: true);

        Assert.Equal(default, chrome.Margin);
        Assert.Equal(default, chrome.CornerRadius);
        Assert.Equal(default, chrome.BorderThickness);
        Assert.Equal(0, chrome.Shadow.Count);
    }
}
