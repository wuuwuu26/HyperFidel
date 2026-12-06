using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Reactive;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Controls.Primitives;
using Avalonia.Styling;
using AvaloniaEllipse = Avalonia.Controls.Shapes.Ellipse;
using AvaloniaPath = Avalonia.Controls.Shapes.Path;
using HyperFidel.Audio;
using HyperFidel.Controls;
using HyperFidel.Library;
using HyperFidel.Localization;
using HyperFidel.Streaming;
using Windows.Media;

namespace HyperFidel;

/// <summary>
/// Dashboard catalog snapshots, recommendation ranking, and the recommendation stage.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>A recently added album for the dashboard, from the local library or a remote server.</summary>
    /// <param name="Id">Album identifier within its source library.</param>
    /// <param name="Title">Album title.</param>
    /// <param name="Artist">Display artist name.</param>
    /// <param name="ArtistId">Album-artist identifier, or <see langword="null"/>.</param>
    /// <param name="AddedAt">Unix timestamp of the most recently added track in the album.</param>
    /// <param name="Server">The owning remote server, or <see langword="null"/> for the local library.</param>
    /// <param name="ArtworkPath">Local artwork file path or authenticated remote artwork URL, or <see langword="null"/>.</param>
    /// <param name="HasArtwork">Whether artwork is available for the album.</param>
    /// <param name="IsFavorite">Whether the album is flagged as a favorite (local flag or client-side remote favorite).</param>
    /// <param name="LogicalAlbumIds">All provider-local album identifiers represented by this logical album.</param>
    /// <param name="LogicalAlbumParts">Source-aware album identities represented by this logical album.</param>
    private sealed record DashboardAlbum(
        long Id,
        string Title,
        string Artist,
        long? ArtistId,
        long AddedAt,
        HyperFidelServerSettings? Server,
        string? ArtworkPath,
        bool HasArtwork,
        bool IsFavorite,
        IReadOnlyList<long>? LogicalAlbumIds = null,
        IReadOnlyList<LogicalAlbumPart>? LogicalAlbumParts = null);

    /// <summary>
    /// Loads the recently added albums for the dashboard, merging the local library with every
    /// configured remote HyperFidel Server and keeping the globally most recent entries.
    /// </summary>
    /// <param name="perSource">Maximum entries to fetch per source and to return overall.</param>
    /// <returns>The merged, recency-sorted recently added albums.</returns>
    private async Task<List<DashboardAlbum>> LoadRecentAlbumsAsync(
        int perSource = 20,
        DashboardBuildMetrics? metrics = null)
    {
        var localTimer = Stopwatch.StartNew();
        var local = await Task.Run(() =>
        {
            using var db = AudioDatabase.OpenDefault();
            return db.GetRecentAlbums(perSource);
        });
        metrics?.Record("recent-albums-local", localTimer.ElapsedMilliseconds);

        var combined = local
            .Select(a => new DashboardAlbum(
                a.Id, a.Title, a.Artist, a.ArtistId, a.AddedAt,
                null, a.ArtworkPath ?? a.ThumbPath, !string.IsNullOrEmpty(a.ArtworkPath ?? a.ThumbPath),
                a.IsFavorite))
            .ToList();

        var servers = _settings.HyperFidelServers ?? [];
        if (servers.Count > 0)
        {
            var remoteTimer = Stopwatch.StartNew();
            var remoteTasks = servers
                .Select(server => (Server: server, Task: _hyperfidelClient.GetRecentAlbumsAsync(server, perSource)))
                .ToList();
            try { await Task.WhenAll(remoteTasks.Select(t => t.Task)); }
            catch { /* Individual failures already yield empty lists. */ }

            foreach (var (server, task) in remoteTasks)
            {
                if (!task.IsCompletedSuccessfully)
                    continue;
                combined.AddRange(task.Result.Select(a => new DashboardAlbum(
                    a.Id, a.Title, a.Artist, a.ArtistId, a.AddedAt,
                    server,
                    a.HasArtwork ? HyperFidelServerClient.GetAlbumArtworkUrl(server, a.Id, 320) : null,
                    a.HasArtwork,
                    IsHyperFidelFavorite(server, "Album", a.Id))));
            }
            metrics?.Record("recent-albums-remote", remoteTimer.ElapsedMilliseconds);
        }

        return MergeDashboardAlbums(combined)
            .OrderByDescending(a => a.AddedAt)
            .Take(perSource)
            .ToList();
    }

    /// <summary>Rejects pending Dashboard refreshes while retaining displayed session sections.</summary>
    private void InvalidateDashboardCatalogCache() =>
        Interlocked.Increment(ref _dashboardCatalogGeneration);

    /// <summary>Loads and ranks compact track candidates for the dashboard recommendation section.</summary>
    /// <param name="metrics">Optional phase-duration collector.</param>
    /// <returns>At most twenty ranked, playable track rows.</returns>
    private async Task<List<ContentRow>> LoadDashboardRecommendationsAsync(
        DashboardBuildMetrics? metrics = null)
    {
        var since = _dashboardRecommendationPeriod switch
        {
            RecommendationPeriod.LastWeek => DateTimeOffset.Now.AddDays(-7).ToUnixTimeSeconds(),
            RecommendationPeriod.LastMonth => DateTimeOffset.Now.AddDays(-30).ToUnixTimeSeconds(),
            _ => (long?)null
        };

        var mood = _dashboardRecommendationMood;
        var localTimer = Stopwatch.StartNew();
        var rows = await Task.Run(() =>
        {
            using var db = AudioDatabase.OpenDefault();
            var genres = db.GetTopGenres(50, since);
            if (genres.Count == 0)
                return new List<ContentRow>();

            var maximumGenreSeconds = Math.Max(1, genres.Max(item => item.Seconds));
            var genreWeights = genres
                .GroupBy(item => NormalizeRecommendationToken(item.Genre), StringComparer.Ordinal)
                .ToDictionary(
                    group => group.Key,
                    group => group.Sum(item => item.Seconds) / maximumGenreSeconds,
                    StringComparer.Ordinal);
            var played = db.GetPlayedTrackIdentities(since)
                .Select(item => RecommendationTrackKey(item.Title, item.Artist))
                .ToHashSet(StringComparer.Ordinal);

            var ranked = db.GetRecommendationTracks(genres.Select(item => item.Genre))
                .Select(track =>
                {
                    var genreScore = SplitRecommendationGenres(track.Genres)
                        .Select(genre => genreWeights.GetValueOrDefault(genre))
                        .DefaultIfEmpty(0)
                        .Max();
                    if (genreScore <= 0)
                        return (Track: track, Score: 0d);

                    var moodFactor = RecommendationMoodFactor(mood, track.Genres, track.Bpm);
                    var heardFactor = played.Contains(
                        RecommendationTrackKey(track.Title, track.Artist))
                        ? 0.35
                        : 1.0;
                    var favoriteBonus = track.IsFavorite ? 0.05 : 0;
                    return (Track: track, Score: genreScore * moodFactor * heardFactor + favoriteBonus);
                })
                .Where(item => item.Score > 0)
                .OrderByDescending(item => item.Score)
                .ThenBy(item => item.Track.Title, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(item => item.Track.Id)
                .Take(20)
                .ToList();

            // The candidate scan is already narrowed to top-genre tracks; hydrate only
            // the ranked rows so full track records are never materialised.
            var details = db.GetTrackListByIds(ranked.Select(item => item.Track.Id))
                .ToDictionary(track => track.Id);
            var result = new List<ContentRow>(ranked.Count);
            foreach (var item in ranked)
            {
                if (!details.TryGetValue(item.Track.Id, out var info))
                    continue;
                var row = ToTrackContentRow(info);
                row.ArtworkPath = item.Track.ArtworkPath;
                row.ThumbnailPath = item.Track.ArtworkPath;
                row.IsFavorite = item.Track.IsFavorite;
                result.Add(row);
            }
            return result;
        });
        metrics?.Record("recommendations-local", localTimer.ElapsedMilliseconds);

        // The dormant remote stand-in has no track-candidate API and contributes
        // no candidates; recommendations are local-only and perform no I/O.
        return rows;
    }

    private static IEnumerable<string> SplitRecommendationGenres(string? genres) =>
        (genres ?? string.Empty)
        .Split(new[] { ';', ',', '/', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(NormalizeRecommendationToken)
        .Where(value => value.Length > 0)
        .Distinct(StringComparer.Ordinal);

    private static string NormalizeRecommendationToken(string? value) =>
        ArtistNameNormalizer.CreateComparisonKey(value);

    private static string RecommendationAlbumKey(string? album, string? artist) =>
        $"{NormalizeRecommendationToken(album)}\u001f{NormalizeRecommendationToken(artist)}";

    private static string RecommendationTrackKey(string? title, string? artist) =>
        $"{NormalizeRecommendationTitle(title)}\u001f{NormalizeRecommendationToken(artist)}";

    private static string NormalizeRecommendationTitle(string? value) =>
        (value ?? string.Empty).Trim().ToUpperInvariant();

    private static List<DashboardAlbum> MergeDashboardAlbums(IEnumerable<DashboardAlbum> albums) =>
        albums
            .Where(album => IsKnownAlbumTitle(album.Title))
            .GroupBy(
                album => RecommendationAlbumKey(album.Title, album.Artist),
                StringComparer.Ordinal)
            .Select(group => MergeDashboardAlbumGroup(group.ToList()))
            .ToList();

    private static DashboardAlbum MergeDashboardAlbumGroup(IReadOnlyList<DashboardAlbum> albums)
    {
        var representative = albums
            .OrderByDescending(album => album.Server is null)
            .ThenByDescending(album => album.HasArtwork)
            .ThenByDescending(album => album.AddedAt)
            .ThenBy(album => album.Id)
            .First();
        var artworkSource = albums.FirstOrDefault(album => album.HasArtwork);
        return representative with
        {
            AddedAt = albums.Max(album => album.AddedAt),
            IsFavorite = albums.Any(album => album.IsFavorite),
            ArtworkPath = artworkSource?.ArtworkPath ?? representative.ArtworkPath,
            HasArtwork = artworkSource is not null || representative.HasArtwork,
            LogicalAlbumIds = albums
                .SelectMany(album => album.LogicalAlbumIds ?? [album.Id])
                .Distinct()
                .ToList(),
            LogicalAlbumParts = albums
                .SelectMany(album => album.LogicalAlbumParts ??
                    [new LogicalAlbumPart(album.Id, album.ArtistId, album.Server)])
                .DistinctBy(part => $"{part.Server?.Id ?? LocalSourceKey}:{part.AlbumId}")
                .ToList()
        };
    }

    private static double RecommendationMoodFactor(
        RecommendationMood mood,
        string? genres,
        double? averageBpm)
    {
        if (mood == RecommendationMood.All)
            return 1;

        var genreText = string.Join(' ', SplitRecommendationGenres(genres));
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

    private static bool ContainsAny(string value, params string[] tokens) =>
        tokens.Any(token => value.Contains(token, StringComparison.Ordinal));

    /// <summary>
    /// Builds the Dashboard recommendation section: period and mood filters, a
    /// List/Stage switch, and ranked playable track rows. The default Stage view
    /// renders a five-position song-card carousel; the List view renders compact
    /// track strips. Either view starts playback at the selected track with the
    /// full recommendation list as its queue.
    /// </summary>
    /// <param name="tracks">Ranked, playable recommendation track rows.</param>
    private void DashboardBuildRecommendations(List<ContentRow> tracks)
    {
        var period = new ComboBox
        {
            MinWidth = 150,
            Height = 30,
            ItemsSource = new[]
            {
                LocalizationManager.Current.PeriodLast7Days,
                LocalizationManager.Current.PeriodLast30Days,
                LocalizationManager.Current.PeriodAllTime
            },
            SelectedIndex = (int)_dashboardRecommendationPeriod
        };
        period.SelectionChanged += DashboardRecommendationPeriod_OnSelectionChanged;

        var mood = new ComboBox
        {
            MinWidth = 150,
            Height = 30,
            ItemsSource = new[]
            {
                LocalizationManager.Current.RecommendationMoodAll,
                LocalizationManager.Current.RecommendationMoodRelaxed,
                LocalizationManager.Current.RecommendationMoodEnergetic,
                LocalizationManager.Current.RecommendationMoodHappy,
                LocalizationManager.Current.RecommendationMoodMelancholic
            },
            SelectedIndex = (int)_dashboardRecommendationMood
        };
        mood.SelectionChanged += DashboardRecommendationMood_OnSelectionChanged;

        var listMode = new RadioButton
        {
            GroupName = "DashboardRecommendationViewMode",
            Content = LocalizationManager.Current.RecommendationListView,
            Theme = FindResource<ControlTheme>("ViewModeRadioTheme"),
            MinWidth = 76,
            Padding = new Thickness(14, 7),
            IsChecked = !_settings.DashboardRecommendationStageView
        };
        var stageMode = new RadioButton
        {
            GroupName = "DashboardRecommendationViewMode",
            Content = LocalizationManager.Current.RecommendationStageView,
            Theme = FindResource<ControlTheme>("ViewModeRadioTheme"),
            MinWidth = 76,
            Padding = new Thickness(14, 7),
            IsChecked = _settings.DashboardRecommendationStageView
        };
        var modeSwitch = new Border
        {
            Padding = new Thickness(3),
            Background = FindResource<IBrush>("AppButtonBrush"),
            BorderBrush = FindResource<IBrush>("AppButtonBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { listMode, stageMode }
            }
        };
        var filters = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { period, mood, modeSwitch }
        };

        var contentHost = new Border();
        void ApplyViewMode()
        {
            contentHost.Child = tracks.Count == 0
                ? DashboardNoDataText(LocalizationManager.Current.RecommendationNoMatches)
                : _settings.DashboardRecommendationStageView
                    ? DashboardCreateRecommendationStage(tracks)
                    : DashboardCreateRecommendationTrackList(tracks);
        }

        listMode.IsCheckedChanged += (_, _) =>
        {
            if (listMode.IsChecked != true || !_settings.DashboardRecommendationStageView)
                return;
            _settings.DashboardRecommendationStageView = false;
            ApplyViewMode();
            _ = Task.Run(() => _settingsStore.Save(_settings));
        };
        stageMode.IsCheckedChanged += (_, _) =>
        {
            if (stageMode.IsChecked != true || _settings.DashboardRecommendationStageView)
                return;
            _settings.DashboardRecommendationStageView = true;
            ApplyViewMode();
            _ = Task.Run(() => _settingsStore.Save(_settings));
        };
        ApplyViewMode();
        DashboardPanel.Children.Add(DashboardBuildMediaSectionCard(
            LocalizationManager.Current.TrackRecommendations,
            null,
            contentHost,
            null,
            filters));
    }

    /// <summary>Builds the List view of ranked recommendation tracks as compact playable strips.</summary>
    /// <param name="tracks">Ranked, playable recommendation track rows.</param>
    /// <returns>A vertically scrolling strip host.</returns>
    private Control DashboardCreateRecommendationTrackList(IReadOnlyList<ContentRow> tracks)
    {
        var panel = new StackPanel { Spacing = 2 };
        foreach (var track in tracks)
            panel.Children.Add(DashboardBuildRecommendationTrackRow(track, tracks));

        return new ScrollViewer
        {
            Content = panel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = 430
        };
    }

    /// <summary>Builds one compact recommendation track row with cover, title and artist.</summary>
    /// <param name="track">The track row to render.</param>
    /// <param name="allTracks">The full ranked list used as the playback queue.</param>
    /// <returns>A playable bordered strip.</returns>
    private Border DashboardBuildRecommendationTrackRow(ContentRow track, IReadOnlyList<ContentRow> allTracks)
    {
        EnsureArtworkHydrated(track, hydrateArtwork: false, hydrateThumbnail: true);
        var row = new Border
        {
            Height = 52,
            Padding = new Thickness(8, 4),
            Background = FindResource<IBrush>("AppSurfaceBrush"),
            BorderBrush = FindResource<IBrush>("AppGridLineBrush"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(4),
            Cursor = new Cursor(StandardCursorType.Hand)
        };

        var grid = new Grid { ColumnDefinitions =
        {
            new ColumnDefinition(GridLength.Auto),
            new ColumnDefinition(new GridLength(1, GridUnitType.Star)),
            new ColumnDefinition(GridLength.Auto)
        } };

        var artFrame = new Border
        {
            Width = 40,
            Height = 40,
            Background = FindResource<IBrush>("AppArtworkPlaceholderBrush"),
            BorderBrush = FindResource<IBrush>("AppArtworkEdgeBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            ClipToBounds = true,
            VerticalAlignment = VerticalAlignment.Center
        };
        var art = new Image
        {
            Width = 40,
            Height = 40,
            Stretch = Stretch.UniformToFill,
            IsHitTestVisible = false,
            Source = track.Thumbnail ?? track.Artwork
        };
        artFrame.Child = art;
        grid.Children.Add(artFrame);

        var texts = new StackPanel
        {
            Margin = new Thickness(10, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 2
        };
        texts.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(track.Title) ? LocalizationManager.Current.Unknown : track.Title,
            FontSize = ResolveFontSize("FontSizeCaption"),
            FontWeight = FontWeight.SemiBold,
            Foreground = FindResource<IBrush>("AppPrimaryTextBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        });
        texts.Children.Add(new TextBlock
        {
            Text = track.Artist ?? string.Empty,
            FontSize = ResolveFontSize("FontSizeMeta"),
            Foreground = FindResource<IBrush>("AppSecondaryTextBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            IsVisible = !string.IsNullOrWhiteSpace(track.Artist)
        });
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);

        if (!string.IsNullOrWhiteSpace(track.Duration))
        {
            var duration = new TextBlock
            {
                Text = track.Duration,
                FontSize = ResolveFontSize("FontSizeMeta"),
                Foreground = FindResource<IBrush>("AppSecondaryTextBrush"),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(duration, 2);
            grid.Children.Add(duration);
        }

        row.Child = grid;
        ToolTip.SetTip(row, track.Title);
        row.PointerReleased += async (_, e) =>
        {
            if (e.GetCurrentPoint(row).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonReleased ||
                FindAncestor<Button>(e.Source as Visual) is not null)
                return;
            e.Handled = true;
            await PlayTrackFromRowsAsync(track, allTracks.ToList());
        };
        return row;
    }

    /// <summary>Builds the tall cover-flow stage used by Dashboard track recommendations.</summary>
    /// <param name="tracks">Ranked recommendation track rows.</param>
    /// <returns>A stage with circular previous/next navigation.</returns>
    private Control DashboardCreateRecommendationStage(IReadOnlyList<ContentRow> tracks)
    {
        _dashboardRecommendationStageIndex = Math.Clamp(
            _dashboardRecommendationStageIndex,
            0,
            Math.Max(0, tracks.Count - 1));
        var stage = new Grid
        {
            Height = 430,
            ClipToBounds = true,
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(new GridLength(1, GridUnitType.Star))
            }
        };
        var previous = DashboardCreateCarouselButton(forward: false);
        var next = DashboardCreateCarouselButton(forward: true);
        previous.Width = next.Width = 32;
        previous.Height = next.Height = 32;
        previous.IsEnabled = next.IsEnabled = tracks.Count > 1;
        var navigation = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Spacing = 8,
            Margin = new Thickness(0, 2, 0, 8),
            Children = { previous, next }
        };
        stage.Children.Add(navigation);

        var viewport = new Grid { ClipToBounds = true };
        Grid.SetRow(viewport, 1);
        stage.Children.Add(viewport);
        var moving = false;
        Grid? deck = null;
        deck = DashboardBuildRecommendationStageDeck(
            tracks,
            _dashboardRecommendationStageIndex,
            direction => _ = MoveAsync(direction));
        viewport.Children.Add(deck);

        async Task MoveAsync(int direction)
        {
            if (moving || tracks.Count < 2)
                return;
            moving = true;
            previous.IsEnabled = next.IsEnabled = false;
            var oldDeck = deck!;
            _dashboardRecommendationStageIndex =
                (_dashboardRecommendationStageIndex + direction + tracks.Count) % tracks.Count;
            var newDeck = DashboardBuildRecommendationStageDeck(
                tracks,
                _dashboardRecommendationStageIndex,
                nextDirection => _ = MoveAsync(nextDirection));
            newDeck.Opacity = 0;
            var oldMotion = new TransformGroup();
            var oldRotate = new RotateTransform();
            var oldTranslate = new TranslateTransform();
            oldMotion.Children.Add(oldRotate);
            oldMotion.Children.Add(oldTranslate);
            oldDeck.RenderTransform = oldMotion;
            oldDeck.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
            var newMotion = new TransformGroup();
            var newRotate = new RotateTransform { Angle = direction * 2.5 };
            var newTranslate = new TranslateTransform { X = direction * 110 };
            newMotion.Children.Add(newRotate);
            newMotion.Children.Add(newTranslate);
            newDeck.RenderTransform = newMotion;
            newDeck.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
            viewport.Children.Add(newDeck);

            var frameCount = MotionPreferences.ResolveStepCount(_settings.ReduceMotion, 15);
            for (var frame = 1; frame <= frameCount; frame++)
            {
                var progress = frame / (double)frameCount;
                var eased = 1 - Math.Pow(1 - progress, 3);
                oldDeck.Opacity = 1 - eased;
                oldTranslate.X = -direction * 110 * eased;
                oldRotate.Angle = -direction * 2.5 * eased;
                newDeck.Opacity = eased;
                newTranslate.X = direction * 110 * (1 - eased);
                newRotate.Angle = direction * 2.5 * (1 - eased);
                await Task.Delay(16);
            }

            viewport.Children.Remove(oldDeck);
            deck = newDeck;
            moving = false;
            previous.IsEnabled = next.IsEnabled = true;
        }

        previous.Click += (_, e) =>
        {
            e.Handled = true;
            _ = MoveAsync(-1);
        };
        next.Click += (_, e) =>
        {
            e.Handled = true;
            _ = MoveAsync(1);
        };
        return stage;
    }

    /// <summary>Builds one static five-position frame of the recommendation stage.</summary>
    /// <param name="tracks">Ranked recommendation track rows.</param>
    /// <param name="centerIndex">Index shown in the center.</param>
    /// <param name="move">Callback receiving minus one or plus one when a side card is selected.</param>
    /// <returns>The arranged cover deck.</returns>
    private Grid DashboardBuildRecommendationStageDeck(
        IReadOnlyList<ContentRow> tracks,
        int centerIndex,
        Action<int> move)
    {
        var deck = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(0.7, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(0.9, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(1.25, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(0.9, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(0.7, GridUnitType.Star))
            }
        };

        foreach (var position in RecommendationStageLayout.Build(centerIndex, tracks.Count))
        {
            var offset = position.Offset;
            var isCenter = position.IsCenter;
            var distance = Math.Abs(offset);
            var track = tracks[position.TrackIndex];
            var card = DashboardBuildRecommendationTrackCard(track, showPlayOverlay: isCenter);
            var scale = distance switch
            {
                0 => 1.18,
                1 => 0.88,
                _ => 0.68
            };
            var transforms = new TransformGroup();
            transforms.Children.Add(new ScaleTransform
            {
                ScaleX = scale * (isCenter ? 1 : 0.78),
                ScaleY = scale
            });
            transforms.Children.Add(new SkewTransform
            {
                AngleY = offset < 0 ? -7 : offset > 0 ? 7 : 0
            });
            transforms.Children.Add(new RotateTransform
            {
                Angle = offset < 0 ? 3.5 : offset > 0 ? -3.5 : 0
            });
            card.RenderTransform = transforms;
            card.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);

            var host = new Border
            {
                MinWidth = isCenter ? 230 : 150,
                Height = isCenter ? 350 : distance == 1 ? 310 : 270,
                Opacity = isCenter ? 1 : distance == 1 ? 0.78 : 0.42,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = card,
                ZIndex = 10 - distance
            };
            var direction = Math.Sign(offset);
            host.PointerReleased += async (_, e) =>
            {
                if (e.GetCurrentPoint(host).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonReleased)
                    return;
                e.Handled = true;
                if (isCenter)
                    await PlayTrackFromRowsAsync(track, tracks.ToList());
                else
                    move(direction);
            };
            Grid.SetColumn(host, offset + 2);
            deck.Children.Add(host);
        }
        return deck;
    }

    /// <summary>
    /// Builds a recommendation song card: the track's own cover in a soft-shadowed
    /// frame, its title in the primary text style, and the artist below. The card
    /// reuses the recently played card visual language without any album navigation.
    /// </summary>
    /// <param name="track">The ranked track row to render.</param>
    /// <param name="showPlayOverlay">Whether to show the hover play affordance; only the centered card plays.</param>
    /// <returns>The bordered song card.</returns>
    private Border DashboardBuildRecommendationTrackCard(ContentRow track, bool showPlayOverlay)
    {
        EnsureArtworkHydrated(track, hydrateArtwork: true, hydrateThumbnail: false);
        const double artSize = 180;
        var card = new Border
        {
            Padding = new Thickness(6),
            Background = Brushes.Transparent,
            CornerRadius = new CornerRadius(4)
        };
        card.Classes.Add("motionCard");

        var stack = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
        var artHost = new Border
        {
            Width = artSize,
            Height = artSize,
            Background = FindResource<IBrush>("AppArtworkPlaceholderBrush"),
            BorderBrush = FindResource<IBrush>("AppArtworkEdgeBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            ClipToBounds = true
        };
        var artContent = new Grid();
        artContent.Children.Add(new HyperFidel.Controls.InitialsAvatar
        {
            DisplayName = string.IsNullOrWhiteSpace(track.Title) ? track.Artist : track.Title,
            FontSize = 44,
            IsHitTestVisible = false
        });
        var artwork = track.Artwork ?? track.Thumbnail;
        if (artwork is not null)
            artContent.Children.Add(new Image
            {
                Source = artwork,
                Width = artSize,
                Height = artSize,
                Stretch = Stretch.UniformToFill,
                IsHitTestVisible = false
            });
        artHost.Child = artContent;
        var artFrame = new Border
        {
            CornerRadius = new CornerRadius(3),
            BoxShadow = BoxShadows.Parse("0 10 22 0 #A6000000"),
            Child = artHost
        };
        artFrame.Classes.Add("coverFrame");
        stack.Children.Add(artFrame);

        if (showPlayOverlay)
        {
            var playOverlay = new Border
            {
                Width = artSize,
                Height = artSize,
                ZIndex = 10,
                Background = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)),
                CornerRadius = new CornerRadius(3),
                IsHitTestVisible = false,
                IsVisible = false,
                Child = new TextBlock
                {
                    Text = "▶",
                    FontSize = 30,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            artContent.Children.Add(playOverlay);
            card.PointerEntered += (_, _) => playOverlay.IsVisible = true;
            card.PointerExited += (_, _) => playOverlay.IsVisible = false;
        }

        stack.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(track.Title) ? LocalizationManager.Current.Unknown : track.Title,
            FontSize = ResolveFontSize("FontSizeCaption"),
            FontWeight = FontWeight.SemiBold,
            Foreground = FindResource<IBrush>("AppPrimaryTextBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(2, 2, 2, 0)
        });
        var artist = new TextBlock
        {
            Text = track.Artist ?? string.Empty,
            FontSize = ResolveFontSize("FontSizeMeta"),
            Foreground = FindResource<IBrush>("AppSecondaryTextBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(2, 0, 2, 0),
            IsVisible = !string.IsNullOrWhiteSpace(track.Artist)
        };
        stack.Children.Add(artist);
        ToolTip.SetTip(card, track.Title);
        card.Child = stack;
        return card;
    }

    private async void DashboardRecommendationPeriod_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { SelectedIndex: >= 0 } box ||
            (RecommendationPeriod)box.SelectedIndex == _dashboardRecommendationPeriod)
        {
            return;
        }
        _dashboardRecommendationPeriod = (RecommendationPeriod)box.SelectedIndex;
        await BuildDashboardAsync();
    }

    private async void DashboardRecommendationMood_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { SelectedIndex: >= 0 } box ||
            (RecommendationMood)box.SelectedIndex == _dashboardRecommendationMood)
        {
            return;
        }
        _dashboardRecommendationMood = (RecommendationMood)box.SelectedIndex;
        await BuildDashboardAsync();
    }
}
