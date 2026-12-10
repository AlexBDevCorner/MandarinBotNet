using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Chat;

public sealed class OpenCodeGoChatClient(
    IHttpClientFactory httpClientFactory,
    DiscordChatOptions options,
    IFplPlayerLookup playerLookup,
    TavilyWebSearchClient webSearch,
    TimeProvider timeProvider,
    ILogger<OpenCodeGoChatClient> logger)
{
    public const string HttpClientName = "OpenCodeGoChat";
    private const int MaxReplyLength = 1800;
    private const int MaxToolCalls = 12;
    private const int MaxRosterRowsForModel = 20;
    private const string NoReply = "NO_REPLY";
    private const string PrimaryModel = "kimi-k3";
    private const string FallbackModel = "glm-5.3-flash";
    private const string FplToolName = "lookup_fpl_player";
    private const string FplRosterToolName = "search_fpl_players";
    private const string FplRecommendationToolName = "recommend_fpl_players";
    private const string WebSearchToolName = "search_web";
    private const string ResearchBudgetError = """{"error":"The research budget was reached. Answer with the evidence gathered and explain any remaining gaps."}""";
    private static readonly TimeSpan ClassificationTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ResearchTimeout = TimeSpan.FromMinutes(2);
    private static readonly Uri DecisionEndpoint = new("https://opencode.ai/inference/go/systemone/v1/systemone");
    private static readonly Uri CompletionEndpoint = new("https://opencode.ai/inference/go/openai/v1/chat/completions");

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly JsonElement[] FplTools =
    [
        JsonSerializer.Deserialize<JsonElement>($$$"""
        {"type":"function","function":{
            "name":"{{{FplToolName}}}",
            "description":"Verify one player in the current FPL catalogue. Returns ID, price, availability, form, points, minutes, starts and fixtures.",
            "parameters":{"type":"object","properties":{
                "player_name":{"type":"string","description":"Player name in its usual Latin spelling"},
                "gameweek":{"type":"integer","minimum":1,"maximum":38,"description":"Explicit gameweek. Omit to use the next open deadline."},
                "include_recent":{"type":"boolean","description":"Include minutes and points from the player's last five recorded matches this season."}
            },"required":["player_name"],"additionalProperties":false}
        }}
        """),
        JsonSerializer.Deserialize<JsonElement>($$$"""
        {"type":"function","function":{
            "name":"{{{FplRosterToolName}}}",
            "description":"Query the entire current FPL catalogue in one call. Use this for club rosters, positional searches and budget shortlists.",
            "parameters":{"type":"object","properties":{
                "club":{"type":"string","description":"FPL club name or short code in Latin spelling (e.g. Liverpool or LIV)."},
                "position":{"type":"string","enum":["GK","DEF","MID","FWD"]},
                "max_price_millions":{"type":"number","minimum":0.1},
                "available_only":{"type":"boolean","description":"Set only when the user asks to exclude unavailable players."},
                "gameweek":{"type":"integer","minimum":1,"maximum":38,"description":"Explicit gameweek. Omit to use the next open deadline."},
                "show_all":{"type":"boolean","description":"Set when asked for a complete list. Discord will display every matching row."}
            },"additionalProperties":false}
        }}
        """),
        JsonSerializer.Deserialize<JsonElement>($$$"""
        {"type":"function","function":{
            "name":"{{{FplRecommendationToolName}}}",
            "description":"Publish actionable FPL choices backed by current-turn player evidence. Use after a lookup or roster search.",
            "parameters":{"type":"object","properties":{
                "recommendations":{"type":"array","minItems":1,"maxItems":5,"items":{"type":"object","properties":{
                    "player_id":{"type":"integer"},
                    "action":{"type":"string","enum":["buy","captain","hold","sell","start","bench","pick","avoid"]},
                    "basis":{"type":"string","enum":["form","recent_minutes","fixture","price","points","availability"]}
                },"required":["player_id","action"],"additionalProperties":false}}
            },"required":["recommendations"],"additionalProperties":false}
        }}
        """)
    ];

    private static readonly JsonElement[] AllTools =
    [
        .. FplTools,
        JsonSerializer.Deserialize<JsonElement>($$$"""
            {"type":"function","function":{
                "name":"{{{WebSearchToolName}}}",
                "description":"Search the public web for news, official updates, and other information outside FPL. Returns source links and excerpts.",
                "parameters":{"type":"object","properties":{
                    "query":{"type":"string","description":"A focused public web search query, up to 400 characters.","maxLength":400}
                },"required":["query"],"additionalProperties":false}
            }}
            """)
    ];

    internal async Task<ChatReply?> ReplyAsync(
        string text,
        bool addressedToBot,
        Guid sessionId,
        IReadOnlyList<ChatReply> history,
        CancellationToken cancellationToken)
    {
        using var client = httpClientFactory.CreateClient(HttpClientName);
        var routing = await ClassifyAsync(client, text, history.LastOrDefault(), cancellationToken);
        var turn = new FplChatTurn(text, routing, options, timeProvider);
        var messages = new List<ChatMessage> { new("system", ChatPrompts.Build(routing, addressedToBot)) };
        foreach (var exchange in history)
        {
            messages.AddRange(exchange.Messages);
        }

        var turnStart = messages.Count;
        messages.Add(new("user", text));
        var route = new CompletionRoute(sessionId);
        var reply = await CompleteAsync(client, messages, route, allowTools: true, cancellationToken);
        if (reply.ToolCalls is { Length: > 0 })
        {
            reply = await ResearchAsync(client, messages, route, reply, turn, cancellationToken);
        }

        var answer = reply.Content?.Trim();
        var noReply = string.Equals(answer, NoReply, StringComparison.OrdinalIgnoreCase);
        if (!addressedToBot && noReply)
        {
            return null;
        }

        if (reply.ToolCalls is { Length: > 0 })
        {
            throw new InvalidDataException("OpenCode Go returned no reply text.");
        }

        var replyText = turn.Render(noReply || string.IsNullOrEmpty(answer) ? null : Truncate(answer, MaxReplyLength));
        if (string.IsNullOrEmpty(replyText))
        {
            throw new InvalidDataException("OpenCode Go returned no reply text.");
        }

        // Kimi expects its original assistant messages when replaying conversation history.
        messages.Add(reply);
        return new(replyText, messages.GetRange(turnStart, messages.Count - turnStart));
    }

    private async Task<IReadOnlyDictionary<string, ChatPrompts.RoutingAnswer?>?> ClassifyAsync(
        HttpClient client,
        string text,
        ChatReply? previous,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ClassificationTimeout);
        using var request = new HttpRequestMessage(HttpMethod.Post, DecisionEndpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.OpenCodeGoApiKey);
        request.Headers.UserAgent.ParseAdd("MandarinBotNet/1.0");
        request.Content = JsonContent.Create(new
        {
            model = "jev-1.14",
            state = new
            {
                latest_message = text,
                previous_question = previous?.Messages.FirstOrDefault()?.Content,
                previous_answer = previous is null ? null : Truncate(previous.Text, MaxReplyLength)
            },
            questions = ChatPrompts.RoutingQuestions
        }, options: JsonOptions);

        try
        {
            using var response = await client.SendAsync(request, timeout.Token);
            response.EnsureSuccessStatusCode();
            var decision = await response.Content.ReadFromJsonAsync<RoutingDecision>(JsonOptions, timeout.Token);
            return decision?.Answers;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or IOException ||
            (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogDebug("Jev chat routing failed with {FailureType}. Using the combined prompt.", exception.GetType().Name);
            return null;
        }
    }

    private async Task<ChatMessage> ResearchAsync(
        HttpClient client,
        List<ChatMessage> messages,
        CompletionRoute route,
        ChatMessage reply,
        FplChatTurn turn,
        CancellationToken cancellationToken)
    {
        using var research = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        research.CancelAfter(ResearchTimeout);
        var remainingCalls = MaxToolCalls;
        while (reply.ToolCalls is { Length: > 0 } calls)
        {
            messages.Add(reply);
            foreach (var call in calls)
            {
                var result = ResearchBudgetError;
                if (remainingCalls > 0 && !research.IsCancellationRequested)
                {
                    remainingCalls--;
                    try
                    {
                        result = await ExecuteToolAsync(call, turn, research.Token);
                    }
                    catch (OperationCanceledException) when (research.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                    {
                    }
                }

                messages.Add(new("tool", result, ToolCallId: call.Id));
            }

            if (remainingCalls > 0 && !research.IsCancellationRequested)
            {
                try
                {
                    reply = await CompleteAsync(client, messages, route, allowTools: true, research.Token);
                    continue;
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            return await CompleteAsync(client, messages, route, allowTools: false, cancellationToken);
        }

        return reply;
    }

    private async Task<ChatMessage> CompleteAsync(
        HttpClient client,
        IReadOnlyList<ChatMessage> messages,
        CompletionRoute route,
        bool allowTools,
        CancellationToken cancellationToken)
    {
        using var response = await SendCompletionAsync(client, messages, route, allowTools, cancellationToken);
        if (route.Model == PrimaryModel && await CanFailOverAsync(response, cancellationToken))
        {
            logger.LogWarning("OpenCode Go model {PrimaryModel} returned HTTP {StatusCode}. Switching this reply to {FallbackModel}.",
                PrimaryModel, (int)response.StatusCode, FallbackModel);
            route.Model = FallbackModel;
            using var fallback = await SendCompletionAsync(client, messages, route, allowTools, cancellationToken);
            return await ReadCompletionAsync(fallback, cancellationToken);
        }

        return await ReadCompletionAsync(response, cancellationToken);
    }

    private static async Task<bool> CanFailOverAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.StatusCode != HttpStatusCode.TooManyRequests)
        {
            return response.StatusCode == HttpStatusCode.ServiceUnavailable;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        return !body.Contains("\"GoUsageLimitError\"", StringComparison.Ordinal);
    }

    private async Task<HttpResponseMessage> SendCompletionAsync(
        HttpClient client,
        IReadOnlyList<ChatMessage> messages,
        CompletionRoute route,
        bool allowTools,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, CompletionEndpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.OpenCodeGoApiKey);
        request.Headers.UserAgent.ParseAdd("MandarinBotNet/1.0");
        request.Headers.Add("x-opencode-session", route.SessionId.ToString("N"));
        var useKimi = route.Model == PrimaryModel;
        var effort = useKimi ? ChatReasoningEffort.Max : options.ReasoningEffort;
        // A GLM reply with thinking disabled still needs a reasoning field in Kimi's history.
        var requestMessages = useKimi
            ? messages.Select(message => message is { Role: "assistant", ReasoningContent: null }
                ? message with { ReasoningContent = string.Empty }
                : message)
            : messages;
        // GLM accepts automatic tool selection. Omit tools entirely when requesting a final answer.
        var toolChoice = allowTools ? "auto" : useKimi ? "none" : null;
        request.Content = JsonContent.Create(new
        {
            model = route.Model,
            messages = requestMessages,
            thinking = useKimi ? null : new { type = effort == ChatReasoningEffort.None ? "disabled" : "enabled" },
            reasoning_effort = effort == ChatReasoningEffort.None ? null : effort.ToString().ToLowerInvariant(),
            max_tokens = effort switch
            {
                ChatReasoningEffort.None => 250,
                ChatReasoningEffort.Low => 2048,
                ChatReasoningEffort.High => 4096,
                _ => 8192
            },
            tools = toolChoice is null ? null : webSearch.Enabled ? AllTools : FplTools,
            tool_choice = toolChoice
        }, options: JsonOptions);

        return await client.SendAsync(request, cancellationToken);
    }

    private static async Task<ChatMessage> ReadCompletionAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        response.EnsureSuccessStatusCode();
        var completion = await response.Content.ReadFromJsonAsync<ChatCompletion>(JsonOptions, cancellationToken);
        return completion?.Choices?.FirstOrDefault()?.Message
            ?? throw new InvalidDataException("OpenCode Go returned an empty chat completion.");
    }

    private async Task<string> ExecuteToolAsync(ToolCall call, FplChatTurn turn, CancellationToken cancellationToken)
    {
        if (call.Type != "function" || call.Function is not { Arguments: { } json } function)
        {
            return """{"error":"Unknown tool call."}""";
        }

        switch (function.Name)
        {
            case FplToolName:
                var lookup = await ExecuteLookupAsync(json, cancellationToken);
                turn.Record(lookup);
                return JsonSerializer.Serialize(lookup, JsonOptions);
            case FplRosterToolName:
                return ExecuteRosterSearch(json, turn);
            case FplRecommendationToolName:
                var error = turn.VerifyRecommendations(ParseArguments<RecommendationArguments>(json)?.Recommendations);
                return JsonSerializer.Serialize(new { accepted = error is null, error }, JsonOptions);
            case WebSearchToolName when webSearch.Enabled:
                var search = await ExecuteSearchAsync(json, cancellationToken);
                turn.Record(search);
                return JsonSerializer.Serialize(search, JsonOptions);
            default:
                return """{"error":"Unknown or unavailable tool."}""";
        }
    }

    private async Task<TavilyWebSearchClient.WebSearchResult> ExecuteSearchAsync(string json, CancellationToken cancellationToken)
    {
        var query = ParseArguments<SearchArguments>(json)?.Query?.Trim();
        return query is { Length: > 0 and <= 400 }
            ? await webSearch.SearchAsync(query, cancellationToken)
            : new([], "The web search query must be between 1 and 400 characters.");
    }

    private async Task<FplPlayerLookupResult> ExecuteLookupAsync(string json, CancellationToken cancellationToken)
    {
        var arguments = ParseArguments<LookupArguments>(json);
        var name = arguments?.PlayerName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 100 || arguments?.Gameweek is < 1 or > 38)
        {
            return new(null, "Invalid player name or gameweek.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            return await playerLookup.FindAsync(name, arguments?.Gameweek, timeout.Token, arguments?.IncludeRecent == true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            return new(null, "FPL lookup timed out.");
        }
    }

    private string ExecuteRosterSearch(string json, FplChatTurn turn)
    {
        var arguments = ParseArguments<RosterArguments>(json);
        var club = arguments?.Club?.Trim();
        var position = arguments?.Position?.Trim().ToUpperInvariant();
        if (arguments is null || club is { Length: 0 or > 100 } ||
            position is not (null or "GK" or "DEF" or "MID" or "FWD") ||
            arguments.Gameweek is < 1 or > 38 || arguments.MaxPriceMillions is <= 0 ||
            (club is null && position is null && arguments.MaxPriceMillions is null))
        {
            return """{"error":"Provide a club, FPL position or positive price ceiling, and a valid gameweek if needed."}""";
        }

        var query = new FplRosterQuery(club, position, arguments.MaxPriceMillions, arguments.AvailableOnly, arguments.Gameweek);
        var result = playerLookup.Search(query);
        turn.Record(query, result, arguments.ShowAll, MaxRosterRowsForModel);
        var players = result.Players.Take(MaxRosterRowsForModel).ToArray();
        return JsonSerializer.Serialize(new
        {
            result.Club,
            result.Position,
            result.Data,
            result.Problem,
            totalMatches = result.Players.Count,
            complete = result.Players.Count == players.Length,
            players
        }, JsonOptions);
    }

    private static T? ParseArguments<T>(string json) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Truncate(string value, int limit) =>
        value.Length <= limit ? value : string.Concat(value.AsSpan(0, limit - 1), "…");

    private sealed class CompletionRoute(Guid sessionId)
    {
        public Guid SessionId { get; } = sessionId;
        public string Model { get; set; } = PrimaryModel;
    }

    private sealed record ChatCompletion(ChatChoice[]? Choices);

    private sealed record RoutingDecision(Dictionary<string, ChatPrompts.RoutingAnswer?>? Answers);

    private sealed record ChatChoice(ChatMessage? Message);

    private sealed record LookupArguments(
        [property: JsonPropertyName("player_name")] string? PlayerName,
        int? Gameweek,
        [property: JsonPropertyName("include_recent")] bool IncludeRecent);

    private sealed record RosterArguments(
        string? Club,
        string? Position,
        [property: JsonPropertyName("max_price_millions")] decimal? MaxPriceMillions,
        [property: JsonPropertyName("available_only")] bool AvailableOnly,
        int? Gameweek,
        [property: JsonPropertyName("show_all")] bool ShowAll);

    private sealed record RecommendationArguments(FplRecommendation[]? Recommendations);

    private sealed record SearchArguments(string? Query);
}

internal sealed record ChatReply(string Text, IReadOnlyList<ChatMessage> Messages);

internal sealed record ChatMessage(
    string Role,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Content,
    [property: JsonPropertyName("tool_calls")] ToolCall[]? ToolCalls = null,
    [property: JsonPropertyName("tool_call_id")] string? ToolCallId = null,
    [property: JsonPropertyName("reasoning_content")] string? ReasoningContent = null);

internal sealed record ToolCall(string Id, string Type, ToolFunction? Function);

internal sealed record ToolFunction(string Name, string? Arguments);
