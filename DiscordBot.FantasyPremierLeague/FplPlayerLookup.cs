using System.Globalization;
using DiscordBot.Chat;
using DiscordBot.Responses;
using Microsoft.Extensions.Logging;

namespace DiscordBot.FantasyPremierLeague;

public sealed class FplPlayerLookup(
    FplChatSnapshots snapshots,
    IFantasyPremierLeagueClient client,
    DiscordChatOptions options,
    TimeProvider timeProvider,
    ILogger<FplPlayerLookup> logger) : IFplPlayerLookup
{
    private const string CatalogueUnavailable = "FPL data is temporarily unavailable.";
    private static readonly string[] Positions = ["GK", "DEF", "MID", "FWD"];

    public async Task<FplPlayerLookupResult> FindAsync(
        string playerName,
        int? gameweek,
        CancellationToken cancellationToken,
        bool includeRecent = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (GetQueryData(gameweek) is not { } query)
        {
            return new(null, CatalogueUnavailable);
        }

        var matches = FindPlayers(query.Bootstrap.Elements, playerName);
        if (matches.Length != 1)
        {
            return new(null, matches.Length == 0 ? "Player not found in the FPL catalogue." : "Player name is ambiguous.")
            {
                Data = query.Context,
                Candidates = matches.Select(player => new FplPlayerCandidate(
                    player.Id, PlayerName(player), FindTeam(query.Bootstrap, player.TeamId), Positions[player.ElementType - 1]))
                    .ToArray()
            };
        }

        var facts = GetFacts(matches[0], query);
        var problem = query.Problem;
        if (includeRecent && !query.Context.IsLastKnown && facts.IsListedForSelection)
        {
            try
            {
                var now = timeProvider.GetUtcNow();
                var seasonStart = DateTimeOffset.FromUnixTimeSeconds(query.Bootstrap.Events.Min(item => item.DeadlineTimeEpoch));
                var history = await client.GetPlayerHistoryAsync(facts.Id, cancellationToken);
                facts = facts with
                {
                    RecentMatches = history.Where(match => match.KickoffUtc >= seasonStart && match.KickoffUtc <= now)
                        .OrderByDescending(match => match.KickoffUtc)
                        .Take(5)
                        .Select(match => new FplRecentMatch(match.Gameweek, match.Minutes, match.Points))
                        .ToArray()
                };
            }
            catch (FantasyPremierLeagueApiException exception)
            {
                logger.LogWarning(exception, "Could not load recent FPL matches for player {PlayerId}.", facts.Id);
                problem = (problem is null ? string.Empty : problem + " ") + "Recent FPL matches are temporarily unavailable.";
            }
        }

        return new(facts, problem) { Data = query.Context };
    }

    public FplRosterResult Search(FplRosterQuery request)
    {
        if (GetQueryData(request.Gameweek) is not { } query)
        {
            return new([], null, request.Position, null, CatalogueUnavailable);
        }

        var club = request.Club is { } clubName
            ? query.Bootstrap.Teams.Find(team => Matches(team.Name, clubName) ||
                Matches(team.ShortName, clubName) || Matches(team.Name, ClubAlias(clubName)))
            : null;
        if (request.Club is not null && club is null)
        {
            return new([], null, request.Position, query.Context, "Club not found in the FPL catalogue.");
        }

        var players = query.Bootstrap.Elements
            .Where(player => (club is null || player.TeamId == club.Id) &&
                (request.Position is null || string.Equals(Positions[player.ElementType - 1], request.Position, StringComparison.Ordinal)) &&
                (request.MaxPriceMillions is null || (player.NowCost > 0 && player.NowCost / 10m <= request.MaxPriceMillions)))
            .Select(player => GetFacts(player, query))
            .Where(player => !request.AvailableOnly || player.IsAvailable)
            .OrderByDescending(player => player.SeasonPoints)
            .ThenBy(player => player.Name, StringComparer.InvariantCultureIgnoreCase)
            .ThenBy(player => player.Id)
            .ToArray();
        return new(players, club?.Name, request.Position, query.Context, query.Problem);
    }

    private QueryData? GetQueryData(int? gameweek)
    {
        if (snapshots.Catalogue is not { } catalogue)
        {
            return null;
        }

        var bootstrap = catalogue.Data;
        var now = timeProvider.GetUtcNow();
        var target = gameweek is int id
            ? bootstrap.Events.Find(candidate => candidate.Id == id)
            : bootstrap.Events.Where(candidate => candidate.DeadlineTimeEpoch > now.ToUnixTimeSeconds())
                .MinBy(candidate => candidate.DeadlineTimeEpoch);
        var fixtureSnapshot = snapshots.Fixtures;
        if (!string.Equals(fixtureSnapshot?.Season, catalogue.Season, StringComparison.Ordinal))
        {
            fixtureSnapshot = null;
        }

        var fixtures = target is not null && fixtureSnapshot is not null
            ? fixtureSnapshot.Data.Where(fixture => fixture.EventId == target.Id).ToArray()
            : [];
        var context = new FplDataContext(
            catalogue.Season, catalogue.CapturedAt, fixtureSnapshot?.CapturedAt,
            now - catalogue.CapturedAt > options.FplMaxDataAge,
            fixtureSnapshot is not null && now - fixtureSnapshot.CapturedAt > options.FplMaxDataAge,
            target?.Id, target?.DeadlineTimeEpoch);
        var problem = target is null
            ? "The requested gameweek or next deadline is unavailable."
            : fixtureSnapshot is null ? "FPL fixtures are temporarily unavailable." : null;
        return new(bootstrap, context, fixtures, problem);
    }

    private static FplPlayerFacts GetFacts(PremierLeagueElement player, QueryData query)
    {
        var fixtures = query.Fixtures
            .Where(fixture => fixture.HomeTeamId == player.TeamId || fixture.AwayTeamId == player.TeamId)
            .Select(fixture =>
            {
                var home = fixture.HomeTeamId == player.TeamId;
                var opponent = FindTeam(query.Bootstrap, home ? fixture.AwayTeamId : fixture.HomeTeamId);
                var difficulty = home ? fixture.HomeTeamDifficulty : fixture.AwayTeamDifficulty;
                return new FplPlayerFixture(opponent, home, difficulty is >= 1 and <= 5 ? difficulty : null);
            })
            .ToArray();
        var listedForSelection = player.Removed != true && player.CanSelect != false;
        return new(
            PlayerName(player), FindTeam(query.Bootstrap, player.TeamId),
            query.Context.Gameweek, query.Context.DeadlineUnixSeconds, player.Status,
            player.ChanceOfPlayingNextRound, player.News, player.Form,
            player.NowCost > 0 ? player.NowCost / 10m : null, fixtures)
        {
            Id = player.Id,
            Position = Positions[player.ElementType - 1],
            IsListedForSelection = listedForSelection,
            CanTransferIn = listedForSelection && player.CanTransact != false && player.NowCost > 0,
            IsAvailable = listedForSelection && player.Status is "a" or "d" && player.ChanceOfPlayingNextRound != 0,
            SeasonPoints = player.TotalPoints,
            SeasonMinutes = player.Minutes,
            SeasonStarts = player.Starts
        };
    }

    private static PremierLeagueElement[] FindPlayers(List<PremierLeagueElement> players, string name)
    {
        var exact = players.Where(player => Matches(player.WebName, name) || Matches(player.SecondName, name) ||
            Matches(PlayerName(player), name) || Matches($"{FirstName(player)} {player.SecondName}".Trim(), name)).ToArray();
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (exact.Length > 0 || words.Length < 2)
        {
            return exact;
        }

        return players.Where(player => Matches(FirstName(player), words[0]) &&
            words.Skip(1).All(word => (player.SecondName ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Any(part => Matches(part, word)))).ToArray();
    }

    private static string ClubAlias(string name) => name.ToUpperInvariant() switch
    {
        "MANCHESTER UNITED" => "Man Utd",
        "MANCHESTER CITY" => "Man City",
        "NEWCASTLE UNITED" => "Newcastle",
        "TOTTENHAM" or "TOTTENHAM HOTSPUR" => "Spurs",
        "WOLVERHAMPTON WANDERERS" => "Wolves",
        _ => name.EndsWith(" FC", StringComparison.OrdinalIgnoreCase) ? name[..^3] : name
    };

    private static string? FindTeam(BootstrapStaticResponse bootstrap, int id) =>
        bootstrap.Teams.Find(team => team.Id == id)?.Name;

    private static string PlayerName(PremierLeagueElement player)
    {
        var fullName = $"{player.FirstName} {player.SecondName}".Trim();
        return fullName.Length == 0 ? player.WebName : fullName;
    }

    private static string FirstName(PremierLeagueElement player) =>
        (player.FirstName ?? string.Empty).Split(' ', 2)[0];

    private static bool Matches(string? candidate, string name) =>
        CultureInfo.InvariantCulture.CompareInfo.Compare(
            candidate, name, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) == 0;

    private sealed record QueryData(
        BootstrapStaticResponse Bootstrap, FplDataContext Context, PremierLeagueFixture[] Fixtures, string? Problem);
}
