using System.Text.Json.Serialization;

namespace DiscordBot.Responses;

public sealed class PlayerHistoryResponse
{
    [JsonPropertyName("history")]
    public List<PlayerHistoryMatch>? History { get; init; }
}

public sealed record PlayerHistoryMatch(
    [property: JsonPropertyName("round")] int Gameweek,
    [property: JsonPropertyName("kickoff_time")] DateTimeOffset KickoffUtc,
    [property: JsonPropertyName("minutes")] int Minutes,
    [property: JsonPropertyName("total_points")] int Points);
