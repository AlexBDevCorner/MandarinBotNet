namespace DiscordBot.Chat;

public interface IFplPlayerLookup
{
    Task<FplPlayerLookupResult> FindAsync(string playerName, int? gameweek, CancellationToken cancellationToken);
}

public sealed record FplPlayerLookupResult(FplPlayerFacts? Player, string? Problem = null);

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
    IReadOnlyList<FplPlayerFixture> Fixtures);

public sealed record FplPlayerFixture(string? Opponent, bool IsHome, int? Difficulty);
