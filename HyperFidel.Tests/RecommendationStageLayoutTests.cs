using Xunit;

namespace HyperFidel.Tests;

/// <summary>Verifies the circular Dashboard recommendation stage layout.</summary>
public sealed class RecommendationStageLayoutTests
{
    /// <summary>A single track stays centered and playable.</summary>
    [Fact]
    public void Build_SingleTrack_CentersPlayableCard()
    {
        var positions = RecommendationStageLayout.Build(0, 1);

        var position = Assert.Single(positions);
        Assert.Equal(0, position.Offset);
        Assert.Equal(0, position.TrackIndex);
        Assert.True(position.IsCenter);
    }

    /// <summary>Two tracks keep a centered card and show the other once.</summary>
    [Fact]
    public void Build_TwoTracks_KeepsCenterAndDeduplicates()
    {
        var positions = RecommendationStageLayout.Build(0, 2);

        Assert.Equal(2, positions.Count);
        Assert.Single(positions, position => position.IsCenter);
        Assert.Contains(positions, position => position.IsCenter && position.TrackIndex == 0);
        Assert.Equal(2, positions.Select(position => position.TrackIndex).Distinct().Count());
    }

    /// <summary>Five tracks fill all five columns with distinct indices.</summary>
    [Fact]
    public void Build_FiveTracks_FillsFiveColumns()
    {
        var positions = RecommendationStageLayout.Build(2, 5);

        Assert.Equal(5, positions.Count);
        Assert.Equal(Enumerable.Range(0, 5), positions.Select(position => position.TrackIndex).OrderBy(index => index));
        Assert.Equal(new[] { -2, -1, 0, 1, 2 }, positions.Select(position => position.Offset).OrderBy(offset => offset));
    }

    /// <summary>The center index wraps and every direction stays valid.</summary>
    [Fact]
    public void Build_WrapsCenterIndex()
    {
        var positions = RecommendationStageLayout.Build(-1, 3);

        var center = Assert.Single(positions, position => position.IsCenter);
        Assert.Equal(2, center.TrackIndex);
        Assert.All(positions, position => Assert.InRange(position.TrackIndex, 0, 2));
    }

    /// <summary>No tracks produce no positions.</summary>
    [Fact]
    public void Build_NoTracks_ReturnsEmpty()
    {
        Assert.Empty(RecommendationStageLayout.Build(0, 0));
    }
}
