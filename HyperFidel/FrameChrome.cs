using Avalonia;
using Avalonia.Media;

namespace HyperFidel;

/// <summary>
/// Defines the chrome of the floating main-window content frame and the
/// borderless override used by immersive lyrics playback.
/// </summary>
internal static class FrameChrome
{
    /// <summary>Gets the outer margin that separates the frame from the window edges.</summary>
    internal static Thickness Margin { get; } = new(10, 12, 10, 12);

    /// <summary>Gets the corner radius shared by the floating frames.</summary>
    internal static CornerRadius CornerRadius { get; } = new(18);

    /// <summary>Gets the one-pixel hairline border thickness of a floating frame.</summary>
    internal static Thickness BorderThickness { get; } = new(1);

    /// <summary>Gets the soft shadow that lifts a floating frame above the backdrop.</summary>
    internal static BoxShadows Shadow { get; } = BoxShadows.Parse("0 14 36 0 #66000000");

    /// <summary>Gets the frame chrome for the requested presentation.</summary>
    /// <param name="immersive">Whether immersive full-screen playback is active.</param>
    /// <returns>
    /// The chrome to apply: the inset floating frame normally, or zero margin,
    /// radius, border and shadow in immersive playback.
    /// </returns>
    internal static (Thickness Margin, CornerRadius CornerRadius, Thickness BorderThickness, BoxShadows Shadow) For(bool immersive) =>
        immersive
            ? (default, default, default, default)
            : (Margin, CornerRadius, BorderThickness, Shadow);
}
