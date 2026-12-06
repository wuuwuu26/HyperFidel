using HyperFidel.Library;
using Microsoft.Data.Sqlite;
using Xunit;

namespace HyperFidel.Core.Tests;

/// <summary>Verifies compact track-level recommendation candidates and heard-track identities.</summary>
public sealed class AudioDatabaseRecommendationTrackTests
{
    /// <summary>Track candidates are per track, resolve artwork with an album fallback, and carry profile favorites.</summary>
    [Fact]
    public void GetRecommendationTracks_ReturnsCompactPerTrackCandidates()
    {
        using var database = CoreTestDatabase.Create("hyperfidel-track-recommendations");
        var previous = AudioDatabase.ActiveProfileId;
        try
        {
            using (var db = database.Open())
            {
                db.Upsert(CreateTrack(database.PathOf("one", "alpha.flac"), "Alpha", "Artist A",
                    "Rock;Pop", 120));
                db.Upsert(CreateTrack(database.PathOf("one", "beta.flac"), "Beta", "Artist A",
                    "Jazz", 90));
                db.Upsert(CreateTrack(database.PathOf("two", "gamma.flac"), "Gamma", "Artist B",
                    "Pop", 0));

                var album = db.GetAlbumsLite().Single(row => row.Album == "Shared album");
                using (var connection = new SqliteConnection($"Data Source={database.DatabasePath}"))
                {
                    connection.Open();
                    using var command = connection.CreateCommand();
                    command.CommandText = """
                        INSERT INTO artworks (content_hash, mime_type, data, original_path, thumb_96_path, thumb_320_path)
                        VALUES ('SYNTHETIC-ALBUM', 'image/jpeg', x'00', '/tmp/album-original.jpg', '/tmp/album-96.jpg', '/tmp/album-320.jpg');
                        UPDATE albums SET artwork_id = last_insert_rowid() WHERE id = $album;
                        """;
                    command.Parameters.AddWithValue("$album", album.Id);
                    command.ExecuteNonQuery();
                }

                var tracks = db.GetTrackList();
                var alpha = tracks.Single(track => track.Title == "Alpha");
                var gammaInfo = tracks.Single(track => track.Title == "Gamma");
                AudioDatabase.SetActiveProfile("alpha");
                db.SetTrackFavorite(alpha.Id, true);

                var candidates = db.GetRecommendationTracks();
                Assert.Equal(3, candidates.Count);
                var alphaCandidate = Assert.Single(candidates, row => row.Title == "Alpha");
                Assert.Equal(alpha.Id, alphaCandidate.Id);
                Assert.Equal("Artist A", alphaCandidate.Artist);
                Assert.Equal(alpha.ArtistId, alphaCandidate.ArtistId);
                Assert.Equal("Rock;Pop", alphaCandidate.Genres);
                Assert.Equal(120d, alphaCandidate.Bpm!.Value);
                Assert.Equal("/tmp/album-320.jpg", alphaCandidate.ArtworkPath);
                Assert.Equal("/tmp/album-96.jpg", alphaCandidate.ThumbnailPath);
                Assert.True(alphaCandidate.IsFavorite);

                var gamma = Assert.Single(candidates, row => row.Title == "Gamma");
                Assert.Equal(gammaInfo.ArtistId, gamma.ArtistId);
                Assert.NotEqual(alphaCandidate.ArtistId, gamma.ArtistId);
                Assert.Null(gamma.Bpm);
                Assert.Null(gamma.ArtworkPath);
                Assert.Null(gamma.ThumbnailPath);
                Assert.False(gamma.IsFavorite);

                AudioDatabase.SetActiveProfile("beta");
                Assert.False(Assert.Single(db.GetRecommendationTracks(), row => row.Title == "Alpha").IsFavorite);
            }
        }
        finally
        {
            AudioDatabase.SetActiveProfile(previous);
        }
    }

    /// <summary>Requested genre tokens bound the candidate scan to matching raw genre cells.</summary>
    [Fact]
    public void GetRecommendationTracks_FiltersByRequestedGenres()
    {
        using var database = CoreTestDatabase.Create("hyperfidel-track-recommendation-genres");
        using var db = database.Open();
        db.Upsert(CreateTrack(database.PathOf("one", "alpha.flac"), "Alpha", "Artist A", "Rock;Pop", 120));
        db.Upsert(CreateTrack(database.PathOf("one", "beta.flac"), "Beta", "Artist A", "Jazz", 90));
        db.Upsert(CreateTrack(database.PathOf("two", "gamma.flac"), "Gamma", "Artist B", "Pop", 0));

        var rock = db.GetRecommendationTracks(new[] { "rock" });
        Assert.Equal("Alpha", Assert.Single(rock).Title);

        var pop = db.GetRecommendationTracks(new[] { "Pop" });
        Assert.Equal(new[] { "Alpha", "Gamma" }, pop.Select(row => row.Title).OrderBy(title => title).ToArray());

        Assert.Empty(db.GetRecommendationTracks(new[] { "Metal" }));
    }

    /// <summary>A candidate limit bounds each genre tier and keeps the most listened tier first.</summary>
    [Fact]
    public void GetRecommendationTracks_BoundsPoolAndPrefersLeadingGenre()
    {
        using var database = CoreTestDatabase.Create("hyperfidel-track-recommendation-limit");
        using var db = database.Open();
        for (var index = 0; index < 8; index++)
        {
            db.Upsert(CreateTrack(database.PathOf("one", $"rock-{index}.flac"), $"Rock {index}",
                "Artist A", "Rock", 120));
        }
        db.Upsert(CreateTrack(database.PathOf("two", "jazz.flac"), "Jazz One", "Artist B", "Jazz", 90));

        var bounded = db.GetRecommendationTracks(new[] { "Jazz", "Rock" }, candidateLimit: 4);

        // Two tiers share a per-tier quota of two, so the single jazz track plus two
        // rock tracks fit inside the requested total bound.
        Assert.Equal(3, bounded.Count);
        Assert.Equal("Jazz", bounded[0].Genres);
        Assert.All(bounded.Skip(1), row => Assert.Equal("Rock", row.Genres));

        // A single tier keeps its own deterministic hash-sampled prefix.
        var rockOnly = db.GetRecommendationTracks(new[] { "Rock" }, candidateLimit: 4);
        Assert.Equal(4, rockOnly.Count);
        Assert.All(rockOnly, row => Assert.Equal("Rock", row.Genres));
        Assert.Equal(
            rockOnly.Select(row => row.Id),
            db.GetRecommendationTracks(new[] { "Rock" }, candidateLimit: 4).Select(row => row.Id));

        Assert.Equal(9, db.GetRecommendationTracks(new[] { "Jazz", "Rock" }).Count);
    }

    /// <summary>Heard-track identities filter by the active profile and optional period.</summary>
    [Fact]
    public void GetPlayedTrackIdentities_RespectsProfileAndPeriod()
    {
        using var database = CoreTestDatabase.Create("hyperfidel-heard-tracks");
        var previous = AudioDatabase.ActiveProfileId;
        try
        {
            using (var db = database.Open())
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                db.Upsert(CreateTrack(database.PathOf("recent.flac"), "Recent", "Artist A", "Rock", 120));
                db.Upsert(CreateTrack(database.PathOf("older.flac"), "Older", "Artist B", "Jazz", 90));

                using (var connection = new SqliteConnection($"Data Source={database.DatabasePath}"))
                {
                    connection.Open();
                    using var command = connection.CreateCommand();
                    command.CommandText = """
                        INSERT INTO play_history (profile_id, track_id, path, started_at, position_seconds, title, subtitle)
                        VALUES
                            ('standard', (SELECT id FROM tracks WHERE title = 'Recent'), '/recent.flac', $now, 120, 'Recent', 'Artist A'),
                            ('standard', (SELECT id FROM tracks WHERE title = 'Older'), '/older.flac', $old, 120, 'Older', 'Artist B'),
                            ('other', (SELECT id FROM tracks WHERE title = 'Older'), '/older.flac', $now, 120, 'Older', 'Artist B');
                        """;
                    command.Parameters.AddWithValue("$now", now);
                    command.Parameters.AddWithValue("$old", now - 60 * 60 * 24 * 40);
                    command.ExecuteNonQuery();
                }

                var recent = db.GetPlayedTrackIdentities(now - 60 * 60 * 24 * 7);
                Assert.Contains(recent, identity => identity.Title == "Recent" && identity.Artist == "Artist A");
                Assert.DoesNotContain(recent, identity => identity.Title == "Older");
                Assert.All(recent, identity => Assert.NotEqual("Artist B", identity.Artist));

                var all = db.GetPlayedTrackIdentities();
                Assert.Equal(2, all.Count);
                Assert.Contains(all, identity => identity.Title == "Older" && identity.Artist == "Artist B");
            }
        }
        finally
        {
            AudioDatabase.SetActiveProfile(previous);
        }
    }

    private static TrackRecord CreateTrack(string path, string title, string artist, string genre, int? bpm) =>
        new()
        {
            Path = path,
            SourcePath = path,
            FileName = Path.GetFileName(path),
            ModifiedAt = 1,
            AddedAt = 1,
            Duration = 180,
            Title = title,
            Artist = artist,
            AlbumArtist = artist,
            Album = title == "Gamma" ? "Other album" : "Shared album",
            Genre = genre,
            Bpm = bpm,
            TrackNumber = 1
        };
}
