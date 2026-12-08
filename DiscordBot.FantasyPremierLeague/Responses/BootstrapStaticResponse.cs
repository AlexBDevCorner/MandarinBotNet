using System.Text.Json.Serialization;

namespace DiscordBot.Responses;

public sealed class BootstrapStaticResponse
{
    [JsonPropertyName("events")]
    public List<PremierLeagueEvent> Events { get; init; } = null!;

    [JsonPropertyName("elements")]
    public List<PremierLeagueElement> Elements { get; init; } = [];

    [JsonPropertyName("teams")]
    public List<PremierLeagueTeam> Teams { get; init; } = [];
}

public sealed class PremierLeagueTeam
{
    [JsonPropertyName("id")]
    public int Id { get; init; }

    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("short_name")]
    public string ShortName { get; init; } = string.Empty;
}

public sealed class PremierLeagueEvent
{
    [JsonPropertyName("id")]
    public int Id { get; init; }

    [JsonPropertyName("is_next")]
    public bool IsNext { get; init; }

    [JsonPropertyName("finished")]
    public bool IsFinished { get; init; }

    [JsonPropertyName("is_current")]
    public bool IsCurrent { get; init; }

    [JsonPropertyName("deadline_time_epoch")]
    public long DeadlineTimeEpoch { get; init; }
}

public sealed class PremierLeagueElement
{
    [JsonPropertyName("id")]
    public int Id { get; init; }

    [JsonPropertyName("team")]
    public int TeamId { get; init; }

    [JsonPropertyName("element_type")]
    public int ElementType { get; init; }

    [JsonPropertyName("web_name")]
    public string WebName { get; init; } = string.Empty;

    [JsonPropertyName("first_name")]
    public string FirstName { get; init; } = string.Empty;

    [JsonPropertyName("second_name")]
    public string SecondName { get; init; } = string.Empty;

    [JsonPropertyName("form")]
    public string? Form { get; init; }

    [JsonPropertyName("now_cost")]
    public int NowCost { get; init; }

    [JsonPropertyName("status")]
    public string Status { get; init; } = string.Empty;

    [JsonPropertyName("chance_of_playing_next_round")]
    public int? ChanceOfPlayingNextRound { get; init; }

    [JsonPropertyName("news")]
    public string News { get; init; } = string.Empty;

    [JsonPropertyName("removed")]
    public bool? Removed { get; init; }

    [JsonPropertyName("can_select")]
    public bool? CanSelect { get; init; }

    [JsonPropertyName("can_transact")]
    public bool? CanTransact { get; init; }

    [JsonPropertyName("total_points")]
    public int? TotalPoints { get; init; }

    [JsonPropertyName("minutes")]
    public int? Minutes { get; init; }

    [JsonPropertyName("starts")]
    public int? Starts { get; init; }
}
