namespace HyperFidel;

/// <summary>One rendered position in the circular Dashboard recommendation stage.</summary>
/// <param name="Offset">Column offset from the center, from -2 to 2.</param>
/// <param name="TrackIndex">Index into the circular track list.</param>
/// <param name="IsCenter">Whether this position is the centered, playable card.</param>
internal readonly record struct RecommendationStagePosition(int Offset, int TrackIndex, bool IsCenter);

/// <summary>
/// Computes the five-position Dashboard recommendation stage layout. The center
/// position is always present so a one- or two-track result stays playable, and
/// each track appears at most once even when the list is shorter than five.
/// </summary>
internal static class RecommendationStageLayout
{
    /// <summary>Builds the distinct stage positions, ordered center first then alternating sides.</summary>
    /// <param name="centerIndex">Index of the centered track; wrapped into range.</param>
    /// <param name="count">Number of available tracks.</param>
    /// <returns>The stage positions, empty when no tracks are available.</returns>
    internal static IReadOnlyList<RecommendationStagePosition> Build(int centerIndex, int count)
    {
        if (count <= 0)
            return [];

        centerIndex = ((centerIndex % count) + count) % count;
        var positions = new List<RecommendationStagePosition>(Math.Min(5, count));
        var usedIndices = new HashSet<int>();
        foreach (var offset in new[] { 0, -1, 1, -2, 2 })
        {
            var trackIndex = ((centerIndex + offset) % count + count) % count;
            if (!usedIndices.Add(trackIndex))
                continue;
            positions.Add(new RecommendationStagePosition(offset, trackIndex, offset == 0));
        }
        return positions;
    }
}
