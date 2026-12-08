using DiscordBot.Responses;

namespace DiscordBot.FantasyPremierLeague;

public interface IFantasyPremierLeagueClient
{
    Task<BootstrapStaticResponse> GetBootstrapStaticAsync(
        CancellationToken cancellationToken);

    Task<ClassicStandingsResponse> GetClassicStandingsAsync(
        int leagueId,
        CancellationToken cancellationToken);

    Task<HeadToHeadStandingsResponse> GetHeadToHeadStandingsAsync(
        int leagueId,
        CancellationToken cancellationToken);

    Task<EntryEventPicksResponse> GetEntryEventPicksAsync(
        int entryId,
        int eventId,
        CancellationToken cancellationToken);

    Task<EventLiveResponse> GetEventLiveAsync(
        int eventId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PremierLeagueFixture>> GetFixturesAsync(
        int eventId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PremierLeagueFixture>> GetAllFixturesAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException("GetAllFixturesAsync is not implemented in this test double.");

    Task<IReadOnlyList<PlayerHistoryMatch>> GetPlayerHistoryAsync(int playerId, CancellationToken cancellationToken) =>
        throw new NotSupportedException("GetPlayerHistoryAsync is not implemented in this test double.");

    Task<EntryHistoryResponse> GetEntryHistoryAsync(
        int entryId,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException("GetEntryHistoryAsync is not implemented in this test double.");

    Task<EntryResponse> GetEntryAsync(
        int entryId,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException("GetEntryAsync is not implemented in this test double.");
}
