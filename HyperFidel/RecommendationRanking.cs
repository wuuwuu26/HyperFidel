using HyperFidel.Library;

namespace HyperFidel;

/// <summary>Optional mood bias applied to Dashboard recommendation candidates.</summary>
internal enum RecommendationMood
{
    /// <summary>No mood bias.</summary>
    All,

    /// <summary>Prefer calm, lower-tempo music.</summary>
    Relaxed,

    /// <summary>Prefer driving, higher-tempo music.</summary>
    Energetic,

    /// <summary>Prefer bright and upbeat genres.</summary>
    Happy,

    /// <summary>Prefer reflective and melancholic genres.</summary>
    Melancholic
}

/// <summary>A recommendation candidate with its final ranking score.</summary>
/// <param name="Track">Compact candidate metadata.</param>
/// <param name="Score">Final weighted score; always greater than zero.</param>
internal readonly record struct RankedRecommendationTrack(RecommendationTrackInfo Track, double Score);

/// <summary>
/// Pure, deterministic ranking of local Dashboard recommendation candidates.
/// Ranking multiplies the candidate's best listening-genre weight by an optional
/// mood factor and a heard-track de-emphasis, then adds a small favorite bonus.
/// </summary>
internal static class RecommendationRanking
{
    /// <summary>Score multiplier applied to tracks already heard in the selected period.</summary>
    internal const double HeardFactor = 0.35;

    /// <summary>Additive bonus applied to favorite tracks.</summary>
    internal const double FavoriteBonus = 0.05;

    /// <summary>Maximum number of recommendation rows the Dashboard displays.</summary>
    internal const int MaximumResults = 20;

    /// <summary>Normalizes a genre token so weights and candidate tags compare equal.</summary>
    /// <param name="value">Raw genre token, or <see langword="null"/>.</param>
    /// <returns>The shared artist-name comparison key for the token.</returns>
    internal static string NormalizeToken(string? value) =>
        ArtistNameNormalizer.CreateComparisonKey(value);

    /// <summary>Splits a raw genre cell into distinct normalized tokens.</summary>
    /// <param name="genres">Semicolon-, comma-, slash-, or pipe-separated genre cell.</param>
    /// <returns>Distinct normalized tokens in their original order.</returns>
    internal static IEnumerable<string> SplitGenres(string? genres) =>
        (genres ?? string.Empty)
        .Split(new[] { ';', ',', '/', '|' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(NormalizeToken)
        .Where(value => value.Length > 0)
        .Distinct(StringComparer.Ordinal);

    /// <summary>Builds the track-level heard key from title and artist.</summary>
    /// <param name="title">Track title.</param>
    /// <param name="artist">Artist display name.</param>
    /// <returns>An opaque key stable across case and surrounding whitespace.</returns>
    internal static string TrackKey(string? title, string? artist) =>
        $"{NormalizeTitle(title)}\u001f{NormalizeToken(artist)}";

    /// <summary>Normalizes a track title without applying artist-name rules.</summary>
    /// <param name="value">Track title, or <see langword="null"/>.</param>
    /// <returns>The trimmed upper-invariant title.</returns>
    internal static string NormalizeTitle(string? value) =>
        (value ?? string.Empty).Trim().ToUpperInvariant();

    /// <summary>Returns the mood multiplier for a candidate's genres and tempo.</summary>
    /// <param name="mood">Selected mood bias.</param>
    /// <param name="genres">Raw genre cell, or <see langword="null"/>.</param>
    /// <param name="averageBpm">Positive track BPM, or <see langword="null"/>.</param>
    /// <returns><c>1.4</c> for a mood match, <c>0.55</c> otherwise, and <c>1</c> for no bias.</returns>
    internal static double MoodFactor(RecommendationMood mood, string? genres, double? averageBpm)
    {
        if (mood == RecommendationMood.All)
            return 1;

        var genreText = string.Join(' ', SplitGenres(genres));
        var matches = mood switch
        {
            RecommendationMood.Relaxed =>
                averageBpm is > 0 and <= 105 ||
                ContainsAny(genreText, "ambient", "chill", "classical", "jazz", "acoustic", "soul"),
            RecommendationMood.Energetic =>
                averageBpm >= 120 ||
                ContainsAny(genreText, "rock", "metal", "dance", "electronic", "punk", "techno"),
            RecommendationMood.Happy =>
                ContainsAny(genreText, "pop", "disco", "funk", "reggae", "dance", "ska"),
            RecommendationMood.Melancholic =>
                ContainsAny(genreText, "blues", "ambient", "classical", "gothic", "sad", "doom"),
            _ => true
        };
        return matches ? 1.4 : 0.55;
    }

    /// <summary>Ranks candidates and returns only the strongest rows.</summary>
    /// <param name="candidates">Compact candidates already narrowed to matching genres.</param>
    /// <param name="genreWeights">Relative listening weight per normalized genre token.</param>
    /// <param name="mood">Selected mood bias.</param>
    /// <param name="playedTrackKeys">Heard-track keys for the selected period.</param>
    /// <param name="take">Maximum number of rows to return.</param>
    /// <returns>Positive-score rows ordered by score, title, and track identifier.</returns>
    internal static List<RankedRecommendationTrack> Rank(
        IEnumerable<RecommendationTrackInfo> candidates,
        IReadOnlyDictionary<string, double> genreWeights,
        RecommendationMood mood,
        IReadOnlySet<string> playedTrackKeys,
        int take = MaximumResults)
    {
        if (take <= 0)
            return [];

        return candidates
            .Select(track => (Track: track, Score: Score(track, genreWeights, mood, playedTrackKeys)))
            .Where(item => item.Score > 0)
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Track.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.Track.Id)
            .Take(take)
            .Select(item => new RankedRecommendationTrack(item.Track, item.Score))
            .ToList();
    }

    /// <summary>Computes one candidate's weighted score.</summary>
    /// <param name="track">Candidate metadata.</param>
    /// <param name="genreWeights">Relative listening weight per normalized genre token.</param>
    /// <param name="mood">Selected mood bias.</param>
    /// <param name="playedTrackKeys">Heard-track keys for the selected period.</param>
    /// <returns>The weighted score, or zero when no genre weight matches.</returns>
    private static double Score(
        RecommendationTrackInfo track,
        IReadOnlyDictionary<string, double> genreWeights,
        RecommendationMood mood,
        IReadOnlySet<string> playedTrackKeys)
    {
        var genreScore = SplitGenres(track.Genres)
            .Select(genre => genreWeights.GetValueOrDefault(genre))
            .DefaultIfEmpty(0)
            .Max();
        if (genreScore <= 0)
            return 0;

        var moodFactor = MoodFactor(mood, track.Genres, track.Bpm);
        var heardFactor = playedTrackKeys.Contains(TrackKey(track.Title, track.Artist))
            ? HeardFactor
            : 1.0;
        var favoriteBonus = track.IsFavorite ? FavoriteBonus : 0;
        return genreScore * moodFactor * heardFactor + favoriteBonus;
    }

    /// <summary>Returns whether any token occurs in the value.</summary>
    /// <param name="value">Lowercase search text.</param>
    /// <param name="tokens">Tokens to look for.</param>
    /// <returns><see langword="true"/> when at least one token occurs.</returns>
    private static bool ContainsAny(string value, params string[] tokens) =>
        tokens.Any(token => value.Contains(token, StringComparison.Ordinal));
}
