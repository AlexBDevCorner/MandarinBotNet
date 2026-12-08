namespace DiscordBot.Chat;

public interface IFplPlayerLookup
{
    Task<FplPlayerLookupResult> FindAsync(string playerName, int? gameweek, CancellationToken cancellationToken, bool includeRecent = false);

    FplRosterResult Search(FplRosterQuery query);
}

public sealed record FplPlayerLookupResult(FplPlayerFacts? Player, string? Problem = null)
{
    public FplDataContext? Data { get; init; }

    public IReadOnlyList<FplPlayerCandidate>? Candidates { get; init; }
}

public sealed record FplPlayerCandidate(int Id, string Name, string? Team, string Position);

public sealed record FplRosterQuery(string? Club, string? Position, decimal? MaxPriceMillions, bool AvailableOnly, int? Gameweek);

public sealed record FplRosterResult(
    IReadOnlyList<FplPlayerFacts> Players,
    string? Club,
    string? Position,
    FplDataContext? Data,
    string? Problem);

public sealed record FplDataContext(
    string Season,
    DateTimeOffset CatalogueCapturedAt,
    DateTimeOffset? FixturesCapturedAt,
    bool IsLastKnown,
    bool FixturesAreLastKnown,
    int? Gameweek,
    long? DeadlineUnixSeconds);

public sealed record FplPlayerFacts(
    string Name,
    string? Team,
    int? Gameweek,
    long? DeadlineUnixSeconds,
    string CurrentStatus,
    int? ChanceOfPlayingNextRound,
    string CurrentNews,
    string? FplForm,
    decimal? CurrentPriceMillions,
    IReadOnlyList<FplPlayerFixture> Fixtures)
{
    public int Id { get; init; }

    public string Position { get; init; } = string.Empty;

    public bool IsListedForSelection { get; init; }

    public bool CanTransferIn { get; init; }

    public bool IsAvailable { get; init; }

    public int? SeasonPoints { get; init; }

    public int? SeasonMinutes { get; init; }

    public int? SeasonStarts { get; init; }

    public IReadOnlyList<FplRecentMatch>? RecentMatches { get; init; }
}

public sealed record FplPlayerFixture(string? Opponent, bool IsHome, int? Difficulty);

public sealed record FplRecentMatch(int Gameweek, int Minutes, int Points);
