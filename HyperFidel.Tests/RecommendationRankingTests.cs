using HyperFidel.Library;
using Xunit;

namespace HyperFidel.Tests;

/// <summary>Verifies the pure, deterministic Dashboard recommendation ranking.</summary>
public sealed class RecommendationRankingTests
{
    /// <summary>Heard tracks keep their genre score but are de-emphasized below unheard peers.</summary>
    [Fact]
    public void Rank_DeemphasizesHeardTracksAtTrackLevel()
    {
        var heard = CreateTrack(1, "Known Song", "Artist A");
        var fresh = CreateTrack(2, "Fresh Song", "Artist A");
        var played = new HashSet<string>(StringComparer.Ordinal)
        {
            RecommendationRanking.TrackKey(heard.Title, heard.Artist)
        };

        var ranked = RecommendationRanking.Rank(
            [heard, fresh],
            new Dictionary<string, double>(StringComparer.Ordinal) { ["rock"] = 1.0 },
            RecommendationMood.All,
            played);

        Assert.Equal(fresh.Id, ranked[0].Track.Id);
        Assert.Equal(RecommendationRanking.HeardFactor, ranked[1].Score, 6);
        Assert.Equal(1.0, ranked[0].Score, 6);
    }

    /// <summary>A favorite bonus breaks an otherwise equal score.</summary>
    [Fact]
    public void Rank_AppliesFavoriteBonus()
    {
        var plain = CreateTrack(1, "Alpha", "Artist A", isFavorite: false);
        var favorite = CreateTrack(2, "Beta", "Artist A", isFavorite: true);

        var ranked = RecommendationRanking.Rank(
            [plain, favorite],
            new Dictionary<string, double>(StringComparer.Ordinal) { ["rock"] = 1.0 },
            RecommendationMood.All,
            new HashSet<string>());

        Assert.Equal(favorite.Id, ranked[0].Track.Id);
        Assert.Equal(1.0 + RecommendationRanking.FavoriteBonus, ranked[0].Score, 6);
    }

    /// <summary>Candidates without a matching genre weight are dropped.</summary>
    [Fact]
    public void Rank_IgnoresUnweightedGenres()
    {
        var ranked = RecommendationRanking.Rank(
            [CreateTrack(1, "Song", "Artist A", genre: "Polka")],
            new Dictionary<string, double>(StringComparer.Ordinal) { ["rock"] = 1.0 },
            RecommendationMood.All,
            new HashSet<string>());

        Assert.Empty(ranked);
    }

    /// <summary>The result is capped and equal scores tie-break by title then identifier.</summary>
    [Fact]
    public void Rank_CapsResultsAndUsesDeterministicTieBreak()
    {
        var b = CreateTrack(2, "Bravo", "Artist A");
        var a = CreateTrack(1, "Alpha", "Artist A");
        var c = CreateTrack(3, "Charlie", "Artist A");
        var weights = new Dictionary<string, double>(StringComparer.Ordinal) { ["rock"] = 1.0 };

        var ranked = RecommendationRanking.Rank([b, a, c], weights, RecommendationMood.All,
            new HashSet<string>(), take: 2);

        Assert.Equal(new[] { a.Id, b.Id }, ranked.Select(item => item.Track.Id));
    }

    /// <summary>The mood bias rewards a matching tempo without excluding other candidates.</summary>
    [Fact]
    public void MoodFactor_RewardsMatchingTempo()
    {
        Assert.Equal(1.4, RecommendationRanking.MoodFactor(RecommendationMood.Energetic, "rock", 130), 6);
        Assert.Equal(0.55, RecommendationRanking.MoodFactor(RecommendationMood.Energetic, "jazz", 80), 6);
        Assert.Equal(1.0, RecommendationRanking.MoodFactor(RecommendationMood.All, "jazz", 80), 6);
    }

    /// <summary>Track keys ignore case and surrounding whitespace, and genre cells split on every separator.</summary>
    [Fact]
    public void Tokens_NormalizeCaseWhitespaceAndSeparators()
    {
        Assert.Equal(
            RecommendationRanking.TrackKey("Song", "Artist"),
            RecommendationRanking.TrackKey("  song ", " ARTIST "));

        Assert.Equal(
            new[] { "rock", "pop" },
            RecommendationRanking.SplitGenres("Rock; rock / Pop").ToArray());
    }

    /// <summary>Builds a compact candidate with a matching rock genre.</summary>
    /// <param name="id">Track identifier.</param>
    /// <param name="title">Track title.</param>
    /// <param name="artist">Artist display name.</param>
    /// <param name="genre">Raw genre cell.</param>
    /// <param name="bpm">Track BPM, or <see langword="null"/>.</param>
    /// <param name="isFavorite">Whether the track is a favorite.</param>
    /// <returns>The compact candidate.</returns>
    private static RecommendationTrackInfo CreateTrack(
        long id,
        string title,
        string artist,
        string genre = "Rock",
        double? bpm = null,
        bool isFavorite = false) =>
        new(id, title, artist, null, genre, bpm, null, null, isFavorite);
}
