using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DiscordBot.Chat;

internal sealed partial class FplChatTurn(
    string question,
    IReadOnlyDictionary<string, ChatPrompts.RoutingAnswer?>? routing,
    DiscordChatOptions options,
    TimeProvider timeProvider)
{
    private readonly Dictionary<int, (FplPlayerFacts Player, FplDataContext Data)> _evidence = [];
    private readonly Dictionary<FplRosterQuery, FplRosterResult> _rosters = [];
    private readonly List<TavilyWebSearchClient.WebSearchHit> _webHits = [];
    private readonly bool _russian = question.Any(character => character is >= '\u0400' and <= '\u04ff');
    private readonly bool _requiresRoster = ChatPrompts.IsPositive(routing, "fpl_roster") ||
        (!ChatPrompts.IsNegative(routing, "fpl") && FullRosterRequest().IsMatch(question));
    private readonly bool _requiresCurrent = ChatPrompts.IsPositive(routing, "fpl_current");
    private bool _requiresRecommendations = ChatPrompts.IsPositive(routing, "fpl_picks") ||
        (!ChatPrompts.IsNegative(routing, "fpl_picks") && !ChatPrompts.IsNegative(routing, "fpl") && PickRequest().IsMatch(question));
    private FplPlayerLookupResult? _lookup;
    private IReadOnlyList<FplRecommendation>? _recommendations;
    private FplDataContext? _latestData;

    internal void Record(FplPlayerLookupResult result)
    {
        _lookup = result;
        if (result.Data is { } data)
        {
            _latestData = data;
            if (result.Player is { } player)
            {
                RecordEvidence(player, data);
            }
        }
    }

    internal void Record(FplRosterQuery query, FplRosterResult result, bool showAll, int evidenceCount)
    {
        if (showAll || _requiresRoster)
        {
            _rosters[query with { Club = result.Club ?? query.Club }] = result;
        }

        if (result.Data is { } data)
        {
            _latestData = data;
            foreach (var player in result.Players.Take(evidenceCount))
            {
                RecordEvidence(player, data);
            }
        }
    }

    internal void Record(TavilyWebSearchClient.WebSearchResult result) => _webHits.AddRange(result.Results);

    internal string? VerifyRecommendations(IReadOnlyList<FplRecommendation>? recommendations)
    {
        _requiresRecommendations = true;
        _recommendations = null;
        if (recommendations is not { Count: > 0 and <= 5 } ||
            recommendations.Any(item => item is null || item.Action is not ("buy" or "captain" or "hold" or "sell" or "start" or "bench" or "pick" or "avoid") ||
                item.Basis is not (null or "form" or "recent_minutes" or "fixture" or "price" or "points" or "availability")) ||
            recommendations.Select(item => item.PlayerId).Distinct().Count() != recommendations.Count)
        {
            return "Provide one to five different player IDs, with a supported action and optional basis for each.";
        }

        if (GetVerifiedPicks(recommendations) is null)
        {
            return "One or more choices lack fresh, eligible FPL evidence for the same upcoming gameweek. Check the current catalogue and fixtures.";
        }

        _recommendations = recommendations;
        return null;
    }

    internal string? Render(string? modelAnswer)
    {
        var sections = new List<string>(3);
        if (_rosters.Count > 0)
        {
            sections.AddRange(_rosters.Values.Select(RenderRoster));
        }
        else if (_requiresRoster)
        {
            sections.Add(UnableToVerify());
        }

        if (_requiresRecommendations)
        {
            sections.Add(_recommendations is not null && GetVerifiedPicks(_recommendations) is { } picks
                ? RenderRecommendations(picks)
                : RenderVerificationProblem());
        }
        else if (sections.Count == 0 && _latestData is { } older && IsStale(older.CatalogueCapturedAt))
        {
            sections.Add(_lookup?.Player is { } player
                ? string.Concat(SnapshotLine(older), "\n", PlayerLine(player, includeClub: true), "\n", UnableToVerify())
                : RenderVerificationProblem());
        }
        else if (sections.Count == 0 && (_requiresCurrent || _lookup is not null) && _evidence.Count == 0)
        {
            sections.Add(RenderVerificationProblem());
        }

        if (sections.Count == 0)
        {
            return _latestData is { } data && !string.IsNullOrEmpty(modelAnswer)
                ? string.Concat(modelAnswer, "\n\n", SnapshotLine(data))
                : modelAnswer;
        }

        var sources = _webHits.DistinctBy(hit => hit.Url, StringComparer.Ordinal).Take(2)
            .Select(hit => $"{SingleLine(hit.Content ?? hit.Title, 220)} <{hit.Url}>");
        sections.AddRange(sources);
        return string.Join("\n\n", sections);
    }

    private void RecordEvidence(FplPlayerFacts player, FplDataContext data)
    {
        if (_evidence.TryGetValue(player.Id, out var previous) && previous.Data == data &&
            previous.Player.RecentMatches is not null && player.RecentMatches is null)
        {
            return;
        }

        _evidence[player.Id] = (player, data);
    }

    private VerifiedPick[]? GetVerifiedPicks(IReadOnlyList<FplRecommendation> recommendations)
    {
        var verified = new List<VerifiedPick>(recommendations.Count);
        var now = timeProvider.GetUtcNow().ToUnixTimeSeconds();
        foreach (var recommendation in recommendations)
        {
            if (!_evidence.TryGetValue(recommendation.PlayerId, out var entry) ||
                !string.Equals(entry.Data.Season, _latestData?.Season, StringComparison.Ordinal) ||
                entry.Data.CatalogueCapturedAt != _latestData?.CatalogueCapturedAt ||
                IsStale(entry.Data.CatalogueCapturedAt) || entry.Data.DeadlineUnixSeconds is not long deadline || deadline <= now ||
                (verified.Count > 0 && (verified[0].Data.Gameweek != entry.Data.Gameweek ||
                    !string.Equals(verified[0].Data.Season, entry.Data.Season, StringComparison.Ordinal))) ||
                (recommendation.Action is "buy" or "captain" or "start" or "pick" or "hold" &&
                    (!entry.Player.IsListedForSelection ||
                        (recommendation.Action != "hold" &&
                            (!entry.Player.IsAvailable || entry.Player.Fixtures.Count == 0 ||
                                entry.Data.FixturesCapturedAt is not { } captured || IsStale(captured))) ||
                        (recommendation.Action == "buy" && !entry.Player.CanTransferIn))))
            {
                return null;
            }

            verified.Add(new(recommendation, entry.Player, entry.Data));
        }

        return verified.ToArray();
    }

    private string RenderRoster(FplRosterResult roster)
    {
        if (roster.Data is not { } data)
        {
            return UnableToVerify();
        }

        if (roster.Club is null && string.Equals(roster.Problem, "Club not found in the FPL catalogue.", StringComparison.Ordinal))
        {
            return string.Concat(Local("Club not found in the FPL catalogue.", "Клуб не найден в списке FPL."), "\n", SnapshotLine(data));
        }

        var scope = string.Join(" · ", new[] { roster.Club, roster.Position }.OfType<string>());
        var label = Local("FPL players", "Игроки FPL");
        var output = new StringBuilder();
        output.Append(CultureInfo.InvariantCulture, $"**{label} ({roster.Players.Count})**");
        if (scope.Length > 0)
        {
            output.Append(" · ").Append(scope);
        }

        output.Append('\n').Append(SnapshotLine(data));
        if (roster.Club is not null && roster.Players.Count > 0)
        {
            output.Append('\n').Append(FixtureLine(roster.Players[0], data));
        }
        else if (roster.Problem is not null)
        {
            output.Append('\n').Append(FixtureProblem(data));
        }

        foreach (var player in roster.Players)
        {
            output.Append('\n').Append(PlayerLine(player, includeClub: roster.Club is null));
            if (roster.Club is null && data is { Gameweek: not null, FixturesCapturedAt: not null })
            {
                output.Append(" · ").Append(FixtureLine(player, data));
            }
        }

        return output.ToString();
    }

    private string RenderRecommendations(VerifiedPick[] picks)
    {
        var output = new StringBuilder();
        foreach (var pick in picks)
        {
            if (output.Length > 0)
            {
                output.Append('\n');
            }

            output.Append("**").Append(ActionLabel(pick.Recommendation.Action)).Append("** · ")
                .Append(PlayerLine(pick.Player, includeClub: true, pick.Recommendation.Basis))
                .Append(" · ").Append(FixtureLine(pick.Player, pick.Data));
        }

        var oldest = picks.MinBy(pick => pick.Data.CatalogueCapturedAt)!;
        return output.Append('\n').Append(SnapshotLine(oldest.Data)).ToString();
    }

    private string RenderVerificationProblem()
    {
        var message = UnableToVerify();
        if (_lookup is { Player: null, Data: not null, Candidates.Count: > 0 } lookup)
        {
            message = Local("Which player did you mean?", "Кого из игроков ты имеешь в виду?") + " " +
                string.Join(", ", lookup.Candidates.Take(5).Select(player => $"{SingleLine(player.Name)} ({SingleLine(player.Team)})"));
        }
        else if (_lookup is { Player: null, Data: not null })
        {
            message = Local("No matching player in the FPL catalogue.", "Игрок с таким именем не найден в списке FPL.");
        }
        else if (_lookup?.Player is { IsListedForSelection: false } player)
        {
            message = $"{SingleLine(player.Name)} · {Availability(player)}";
        }

        return _latestData is { } data ? string.Concat(message, "\n", SnapshotLine(data)) : message;
    }

    private string PlayerLine(FplPlayerFacts player, bool includeClub, string? basis = null)
    {
        var price = player.CurrentPriceMillions is decimal cost
            ? cost.ToString("£0.0'm'", CultureInfo.InvariantCulture)
            : Local("price unknown", "цена неизвестна");
        var fields = new List<(string Key, string Value)> { ("price", price), ("availability", Availability(player)) };
        if (!string.IsNullOrWhiteSpace(player.FplForm))
        {
            fields.Add(("form", $"{Local("form", "форма")} {SingleLine(player.FplForm, 16)}"));
        }

        if (player.SeasonPoints is int points)
        {
            fields.Add(("points", FormattableString.Invariant($"{points} {Local("pts", "очк.")}")));
        }

        if (player.SeasonMinutes is int minutes)
        {
            fields.Add(("minutes", FormattableString.Invariant($"{minutes} {Local("min", "мин.")}")));
        }

        if (player.SeasonStarts is int starts)
        {
            fields.Add(("starts", FormattableString.Invariant($"{Local("starts", "в старте")} {starts}")));
        }

        if (basis == "recent_minutes" && player.RecentMatches is { Count: > 0 } recent)
        {
            var matches = string.Join(", ", recent.Select(match =>
                FormattableString.Invariant($"GW{match.Gameweek} {match.Minutes} {Local("min", "мин.")}/{match.Points} {Local("pts", "очк.")}")));
            fields.Add(("recent_minutes", matches));
        }

        var name = includeClub ? $"{SingleLine(player.Name)} ({SingleLine(player.Team)}, {player.Position})" : SingleLine(player.Name);
        return string.Join(" · ", fields.OrderByDescending(field => string.Equals(field.Key, basis, StringComparison.Ordinal))
            .Select(field => field.Value).Prepend(name));
    }

    private string Availability(FplPlayerFacts player)
    {
        if (!player.IsListedForSelection)
        {
            return Local("unselectable", "недоступен для выбора");
        }

        var status = player.CurrentStatus switch
        {
            "a" => Local("available", "доступен"),
            "d" => Local("doubtful", "под вопросом"),
            "i" => Local("injured", "травма"),
            "s" => Local("suspended", "дисквалификация"),
            "n" => Local("out of squad", "вне состава"),
            "u" => Local("unavailable", "недоступен"),
            _ => Local("status unknown", "статус неизвестен")
        };
        return player.ChanceOfPlayingNextRound is int chance
            ? FormattableString.Invariant($"{status} ({chance}%)")
            : status;
    }

    private string FixtureLine(FplPlayerFacts player, FplDataContext data)
    {
        if (data is not { Gameweek: not null, FixturesCapturedAt: { } captured })
        {
            return FixtureProblem(data);
        }

        var line = player.Fixtures.Count == 0
            ? Local("no fixture", "без матча")
            : string.Join(", ", player.Fixtures.Select(fixture =>
                $"{SingleLine(fixture.Opponent)} ({(fixture.IsHome ? Local("H", "д") : Local("A", "г"))}{FormatDifficulty(fixture.Difficulty)})"));
        return IsStale(captured)
            ? $"{line} · {Local("last fixture update", "календарь на")} {FormatTime(captured)}"
            : line;
    }

    private string FixtureProblem(FplDataContext data) => data.Gameweek is null
        ? Local("Gameweek unavailable.", "Тур недоступен.")
        : Local("Fixtures unavailable.", "Календарь недоступен.");

    private string SnapshotLine(FplDataContext data)
    {
        var gameweek = data.Gameweek is int round ? FormattableString.Invariant($" · GW{round}") : string.Empty;
        var timeLabel = IsStale(data.CatalogueCapturedAt) ? Local("last known", "последние данные") : Local("as of", "данные на");
        return $"FPL {data.Season}{gameweek} · {timeLabel} {FormatTime(data.CatalogueCapturedAt)}";
    }

    private bool IsStale(DateTimeOffset captured) => timeProvider.GetUtcNow() - captured > options.FplMaxDataAge;

    private string UnableToVerify() => Local("I couldn't verify the requested FPL data.", "Не удалось проверить запрошенные данные FPL.");

    private string ActionLabel(string action) => action switch
    {
        "buy" => Local("Buy", "Купить"),
        "captain" => Local("Captain", "Капитан"),
        "hold" => Local("Hold", "Оставить"),
        "sell" => Local("Sell", "Продать"),
        "start" => Local("Start", "В старт"),
        "bench" => Local("Bench", "На скамейку"),
        "avoid" => Local("Avoid", "Избегать"),
        _ => Local("Pick", "Выбрать")
    };

    private string Local(string english, string russian) => _russian ? russian : english;

    private static string FormatTime(DateTimeOffset date) => date.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    private static string FormatDifficulty(int? difficulty) => difficulty is int value ? FormattableString.Invariant($", FDR {value}") : string.Empty;

    private static string SingleLine(string? value, int limit = 100)
    {
        value = value?.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return value is null ? "?" : value.Length <= limit ? value : string.Concat(value.AsSpan(0, limit - 1), "…");
    }

    [GeneratedRegex(@"\b(?:[Cc]aptaincy|[Cc]aptain (?:[A-Z]|[Tt]his [Gg][Ww])|[Ww]ho (?:should I|to) captain|капитан(?:ить|ом)|кого (?:купить|продать|поставить|выбрать)|[Ss]hould I (?:buy|sell|keep|pick|hold|start|bench) (?:[\p{Lu}][\p{L}.'’-]*[ ]*){1,4}(?:\?|$))",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, matchTimeoutMilliseconds: 100)]
    private static partial Regex PickRequest();

    [GeneratedRegex(@"\b(?:(?:all|every)\b[^.?!\r\n]{0,80}\b(?:defenders?|midfielders?|forwards?|goalkeepers?)|всех (?:защитников|полузащитников|нападающих|вратарей))\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, matchTimeoutMilliseconds: 100)]
    private static partial Regex FullRosterRequest();

    private sealed record VerifiedPick(FplRecommendation Recommendation, FplPlayerFacts Player, FplDataContext Data);
}

internal sealed record FplRecommendation(
    [property: System.Text.Json.Serialization.JsonPropertyName("player_id")] int PlayerId,
    string Action,
    string? Basis);
