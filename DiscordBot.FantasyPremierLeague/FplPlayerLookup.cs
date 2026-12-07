using System.Collections.Concurrent;
using System.Globalization;
using DiscordBot.Chat;
using DiscordBot.Responses;
using Microsoft.Extensions.Logging;

namespace DiscordBot.FantasyPremierLeague;

public sealed class FplPlayerLookup(
    IFantasyPremierLeagueClient client,
    TimeProvider timeProvider,
    ILogger<FplPlayerLookup> logger) : IFplPlayerLookup
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(5);
    private readonly ConcurrentDictionary<int, Cached<IReadOnlyList<PremierLeagueFixture>>> _fixtures = new();
    private volatile Cached<BootstrapStaticResponse>? _bootstrap;

    public async Task<FplPlayerLookupResult> FindAsync(
        string playerName,
        int? gameweek,
        CancellationToken cancellationToken)
    {
        try
        {
            var bootstrap = await GetBootstrapAsync(cancellationToken);
            var matches = bootstrap.Elements.Where(player =>
                Matches(player.WebName, playerName) ||
                Matches(player.SecondName, playerName) ||
                Matches(FullName(player), playerName) ||
                Matches($"{FirstName(player)} {player.SecondName}".Trim(), playerName))
                .Take(2).ToArray();

            if (matches.Length == 0 && playerName.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var first, var surname])
            {
                matches = bootstrap.Elements.Where(player => Matches(FirstName(player), first) &&
                    player.SecondName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(part => Matches(part, surname)))
                    .Take(2).ToArray();
            }

            if (matches.Length != 1)
            {
                return new(null, matches.Length == 0 ? "Player not found." : "Player name is ambiguous.");
            }

            var now = timeProvider.GetUtcNow().ToUnixTimeSeconds();
            var target = gameweek is int id
                ? bootstrap.Events.Find(candidate => candidate.Id == id)
                : bootstrap.Events.Where(candidate => candidate.DeadlineTimeEpoch > now)
                    .MinBy(candidate => candidate.DeadlineTimeEpoch);

            var player = matches[0];
            FplPlayerFixture[] playerFixtures = [];
            string? problem = null;
            if (target is null)
            {
                problem = "The requested gameweek or next deadline is unavailable.";
            }
            else
            {
                try
                {
                    var fixtures = await GetFixturesAsync(target.Id, cancellationToken);
                    playerFixtures = fixtures
                        .Where(fixture => fixture.HomeTeamId == player.TeamId || fixture.AwayTeamId == player.TeamId)
                        .Select(fixture =>
                        {
                            var isHome = fixture.HomeTeamId == player.TeamId;
                            var opponentId = isHome ? fixture.AwayTeamId : fixture.HomeTeamId;
                            var difficulty = isHome ? fixture.HomeTeamDifficulty : fixture.AwayTeamDifficulty;
                            return new FplPlayerFixture(
                                FindTeam(bootstrap, opponentId), isHome, difficulty is >= 1 and <= 5 ? difficulty : null);
                        })
                        .ToArray();
                }
                catch (FantasyPremierLeagueApiException exception)
                {
                    logger.LogWarning(exception, "The FPL fixture lookup for Discord chat failed for gameweek {Gameweek}.", target.Id);
                    problem = "FPL fixtures are temporarily unavailable.";
                }
            }

            var name = FullName(player);
            return new(new FplPlayerFacts(
                name.Length == 0 ? player.WebName : name,
                FindTeam(bootstrap, player.TeamId),
                target?.Id,
                target?.DeadlineTimeEpoch,
                player.Status,
                player.ChanceOfPlayingNextRound,
                player.News,
                player.Form,
                player.NowCost > 0 ? player.NowCost / 10m : null,
                playerFixtures), problem);
        }
        catch (FantasyPremierLeagueApiException exception)
        {
            logger.LogWarning(exception, "The FPL player lookup for Discord chat failed.");
            return new(null, "FPL data is temporarily unavailable.");
        }
    }

    private async Task<BootstrapStaticResponse> GetBootstrapAsync(CancellationToken cancellationToken)
    {
        if (_bootstrap is { } cached && cached.ExpiresAt > timeProvider.GetUtcNow())
        {
            return cached.Value;
        }

        var bootstrap = await client.GetBootstrapStaticAsync(cancellationToken);
        _bootstrap = new(bootstrap, timeProvider.GetUtcNow() + CacheDuration);
        return bootstrap;
    }

    private async Task<IReadOnlyList<PremierLeagueFixture>> GetFixturesAsync(int gameweek, CancellationToken cancellationToken)
    {
        if (_fixtures.TryGetValue(gameweek, out var cached) && cached.ExpiresAt > timeProvider.GetUtcNow())
        {
            return cached.Value;
        }

        var fixtures = await client.GetFixturesAsync(gameweek, cancellationToken);
        _fixtures[gameweek] = new(fixtures, timeProvider.GetUtcNow() + CacheDuration);
        return fixtures;
    }

    private static string? FindTeam(BootstrapStaticResponse bootstrap, int id) =>
        bootstrap.Teams.Find(team => team.Id == id)?.Name;

    private static string FullName(PremierLeagueElement player) =>
        $"{player.FirstName} {player.SecondName}".Trim();

    private static string FirstName(PremierLeagueElement player) => player.FirstName.Split(' ', 2)[0];

    private static bool Matches(string candidate, string name) =>
        CultureInfo.InvariantCulture.CompareInfo.Compare(
            candidate, name, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) == 0;

    private sealed record Cached<T>(T Value, DateTimeOffset ExpiresAt);
}
