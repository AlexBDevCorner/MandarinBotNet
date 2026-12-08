using System.Text.Json;
using DiscordBot.Responses;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace DiscordBot.FantasyPremierLeague;

public sealed class FplChatSnapshots(
    SqliteFplChatSnapshotStore store,
    TimeProvider timeProvider,
    ILogger<FplChatSnapshots> logger)
{
    private const string CatalogueKind = "catalogue";
    private const string FixturesKind = "fixtures";
    private volatile CatalogueSnapshot? _catalogue;
    private volatile FixtureSnapshot? _fixtures;
    private readonly Lazy<SavedSnapshots> _saved = new(() => LoadSavedSnapshots(store, logger, timeProvider.GetUtcNow()));

    internal CatalogueSnapshot? Catalogue => _catalogue ?? _saved.Value.Catalogue;

    internal FixtureSnapshot? Fixtures => _fixtures ?? _saved.Value.Fixtures;

    // Called by the non-concurrent Quartz refresh job. Readers always see whole snapshots.
    public async Task<string> RefreshAsync(IFantasyPremierLeagueClient client, CancellationToken cancellationToken)
    {
        var previous = Catalogue;
        var capturedAt = timeProvider.GetUtcNow();
        var bootstrap = await client.GetBootstrapStaticAsync(cancellationToken);
        ValidateCatalogue(bootstrap);
        var season = FplSeasonName.FromEvents(bootstrap.Events);
        if (previous is not null && string.CompareOrdinal(season, previous.Season) < 0)
        {
            throw new InvalidDataException("FPL returned an older season than the saved player catalogue.");
        }

        var catalogue = new CatalogueSnapshot(season, capturedAt, bootstrap);
        _catalogue = catalogue;
        WriteSaved(CatalogueKind, catalogue);

        capturedAt = timeProvider.GetUtcNow();
        var fixtures = await client.GetAllFixturesAsync(cancellationToken);
        ValidateFixtures(bootstrap, fixtures);
        var snapshot = new FixtureSnapshot(season, capturedAt, fixtures);
        _fixtures = snapshot;
        WriteSaved(FixturesKind, snapshot);
        return season;
    }

    private static void ValidateCatalogue(BootstrapStaticResponse bootstrap)
    {
        if (bootstrap.Events is not { Count: 38 } ||
            bootstrap.Events.Any(item => item is not { Id: >= 1 and <= 38, DeadlineTimeEpoch: > 0 }) ||
            bootstrap.Events.Select(item => item.Id).Distinct().Count() != bootstrap.Events.Count ||
            bootstrap.Teams is not { Count: 20 } ||
            bootstrap.Teams.Any(team => team is not { Id: > 0 } || string.IsNullOrWhiteSpace(team.Name)) ||
            bootstrap.Teams.Select(team => team.Id).Distinct().Count() != bootstrap.Teams.Count ||
            bootstrap.Elements is null ||
            bootstrap.Elements.Any(player => player is not { Id: > 0, ElementType: >= 1 and <= 4 } ||
                (string.IsNullOrWhiteSpace(player.WebName) && string.IsNullOrWhiteSpace(player.SecondName))) ||
            bootstrap.Elements.Select(player => player.Id).Distinct().Count() != bootstrap.Elements.Count)
        {
            throw new InvalidDataException("FPL returned an incomplete or invalid player catalogue.");
        }

        var playersByTeam = bootstrap.Elements.ToLookup(player => player.TeamId);
        if (playersByTeam.Count != bootstrap.Teams.Count ||
            bootstrap.Teams.Any(team => playersByTeam[team.Id].Count() < 11 ||
                playersByTeam[team.Id].Select(player => player.ElementType).Distinct().Count() != 4))
        {
            throw new InvalidDataException("The FPL player catalogue did not cover all clubs and positions.");
        }
    }

    private static void ValidateFixtures(BootstrapStaticResponse bootstrap, IReadOnlyList<PremierLeagueFixture> fixtures)
    {
        var teams = bootstrap.Teams.Select(team => team.Id).ToHashSet();
        var firstDeadline = DateTimeOffset.FromUnixTimeSeconds(bootstrap.Events.Min(gameweek => gameweek.DeadlineTimeEpoch));
        if (fixtures.Count != teams.Count * (teams.Count - 1) ||
            fixtures.Any(fixture => fixture is not { Id: > 0 } ||
                fixture.EventId is < 1 or > 38 || fixture.HomeTeamId == fixture.AwayTeamId ||
                !teams.Contains(fixture.HomeTeamId) || !teams.Contains(fixture.AwayTeamId) ||
                fixture.KickoffTimeUtc < firstDeadline) ||
            fixtures.Select(fixture => fixture.Id).Distinct().Count() != fixtures.Count ||
            fixtures.Select(fixture => (fixture.HomeTeamId, fixture.AwayTeamId)).Distinct().Count() != fixtures.Count)
        {
            throw new InvalidDataException("FPL returned an incomplete or invalid fixture list for the current player catalogue.");
        }
    }

    private static SavedSnapshots LoadSavedSnapshots(SqliteFplChatSnapshotStore store, ILogger logger, DateTimeOffset now)
    {
        var catalogue = ReadSaved<CatalogueSnapshot>(store, logger, CatalogueKind, snapshot =>
        {
            if (snapshot.Data is not { } bootstrap || snapshot.CapturedAt == default || snapshot.CapturedAt > now)
            {
                throw new InvalidDataException("The saved FPL player catalogue is missing data or a valid timestamp.");
            }

            ValidateCatalogue(bootstrap);
            if (!string.Equals(snapshot.Season, FplSeasonName.FromEvents(bootstrap.Events), StringComparison.Ordinal))
            {
                throw new InvalidDataException("The saved FPL player catalogue has an invalid season.");
            }

            return snapshot;
        });
        var fixtures = catalogue is null ? null : ReadSaved<FixtureSnapshot>(store, logger, FixturesKind, snapshot =>
        {
            if (!string.Equals(snapshot.Season, catalogue.Season, StringComparison.Ordinal))
            {
                return null;
            }

            if (snapshot.Data is null || snapshot.CapturedAt == default || snapshot.CapturedAt > now)
            {
                throw new InvalidDataException("The saved FPL fixtures are missing data or a valid timestamp.");
            }

            ValidateFixtures(catalogue.Data, snapshot.Data);
            return snapshot;
        });
        return new(catalogue, fixtures);
    }

    private static T? ReadSaved<T>(
        SqliteFplChatSnapshotStore store, ILogger logger, string kind, Func<T, T?> validate) where T : class
    {
        try
        {
            return store.Read<T>(kind) is { } snapshot ? validate(snapshot) : null;
        }
        catch (Exception exception) when (exception is SqliteException or JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Could not read the saved FPL chat {SnapshotKind} snapshot.", kind);
            return null;
        }
    }

    private void WriteSaved<T>(string kind, T snapshot)
    {
        try
        {
            store.Write(kind, snapshot);
        }
        catch (Exception exception) when (exception is SqliteException or IOException or UnauthorizedAccessException)
        {
            logger.LogError(exception, "Could not persist the FPL chat {SnapshotKind} snapshot.", kind);
        }
    }

    internal sealed record CatalogueSnapshot(string Season, DateTimeOffset CapturedAt, BootstrapStaticResponse Data);

    internal sealed record FixtureSnapshot(string Season, DateTimeOffset CapturedAt, IReadOnlyList<PremierLeagueFixture> Data);

    private sealed record SavedSnapshots(CatalogueSnapshot? Catalogue, FixtureSnapshot? Fixtures);
}
