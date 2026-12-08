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
    ILogger<OpenCodeGoChatClient> logger)
{
    public const string HttpClientName = "OpenCodeGoChat";
    private const int MaxReplyLength = 1800;
    private const int MaxToolCalls = 12;
    private const string NoReply = "NO_REPLY";
    private const string FplToolName = "lookup_fpl_player";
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

    private static readonly JsonElement[] FplTools = [JsonSerializer.Deserialize<JsonElement>($$$"""
        {"type":"function","function":{
            "name":"{{{FplToolName}}}",
            "description":"Look up one FPL player's current price in millions of pounds, availability, FPL form and fixtures for a gameweek.",
            "parameters":{"type":"object","properties":{
                "player_name":{"type":"string","description":"Player name in its usual Latin spelling"},
                "gameweek":{"type":"integer","description":"Gameweek explicitly requested by the user. Omit to use the next open deadline."}
            },"required":["player_name"],"additionalProperties":false}
        }}
        """)];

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
        var messages = new List<ChatMessage> { new("system", ChatPrompts.Build(routing, addressedToBot)) };
        foreach (var exchange in history)
        {
            messages.AddRange(exchange.Messages);
        }

        var turnStart = messages.Count;
        messages.Add(new("user", text));
        var reply = await CompleteAsync(client, messages, sessionId, allowTools: true, cancellationToken);
        if (reply.ToolCalls is { Length: > 0 })
        {
            reply = await ResearchAsync(client, messages, sessionId, reply, cancellationToken);
        }

        var answer = reply.Content?.Trim();
        if (!addressedToBot && string.Equals(answer, NoReply, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (string.IsNullOrEmpty(answer) || string.Equals(answer, NoReply, StringComparison.OrdinalIgnoreCase) ||
            reply.ToolCalls is { Length: > 0 })
        {
            throw new InvalidDataException("OpenCode Go returned no reply text.");
        }

        messages.Add(reply);
        var replyText = answer.Length <= MaxReplyLength ? answer : string.Concat(answer.AsSpan(0, MaxReplyLength - 1), "…");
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
                previous_answer = previous?.Text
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
        Guid sessionId,
        ChatMessage reply,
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
                        result = await ExecuteToolAsync(call, research.Token);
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
                    reply = await CompleteAsync(client, messages, sessionId, allowTools: true, research.Token);
                    continue;
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            return await CompleteAsync(client, messages, sessionId, allowTools: false, cancellationToken);
        }

        return reply;
    }

    private async Task<ChatMessage> CompleteAsync(
        HttpClient client,
        IReadOnlyList<ChatMessage> messages,
        Guid sessionId,
        bool allowTools,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, CompletionEndpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.OpenCodeGoApiKey);
        request.Headers.UserAgent.ParseAdd("MandarinBotNet/1.0");
        request.Headers.Add("x-opencode-session", sessionId.ToString("N"));
        var effort = options.ReasoningEffort;
        request.Content = JsonContent.Create(new
        {
            model = "deepseek-v4.1-flash",
            messages,
            thinking = new { type = effort == ChatReasoningEffort.None ? "disabled" : "enabled" },
            reasoning_effort = effort.ToString().ToLowerInvariant(),
            max_tokens = effort switch
            {
                ChatReasoningEffort.None => 250,
                ChatReasoningEffort.Low => 2048,
                ChatReasoningEffort.High => 4096,
                _ => 8192
            },
            tools = webSearch.Enabled ? AllTools : FplTools,
            tool_choice = allowTools ? "auto" : "none"
        }, options: JsonOptions);

        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var completion = await response.Content.ReadFromJsonAsync<ChatCompletion>(JsonOptions, cancellationToken);
        return completion?.Choices?.FirstOrDefault()?.Message
            ?? throw new InvalidDataException("OpenCode Go returned an empty chat completion.");
    }

    private async Task<string> ExecuteToolAsync(ToolCall call, CancellationToken cancellationToken)
    {
        if (call.Type != "function" || call.Function is not { Arguments: { } json } function)
        {
            return """{"error":"Unknown tool call."}""";
        }

        return function.Name switch
        {
            FplToolName => JsonSerializer.Serialize(await ExecuteLookupAsync(json, cancellationToken), JsonOptions),
            WebSearchToolName when webSearch.Enabled =>
                JsonSerializer.Serialize(await ExecuteSearchAsync(json, cancellationToken), JsonOptions),
            _ => """{"error":"Unknown or unavailable tool."}"""
        };
    }

    private async Task<TavilyWebSearchClient.WebSearchResult> ExecuteSearchAsync(string json, CancellationToken cancellationToken)
    {
        SearchArguments? arguments;
        try
        {
            arguments = JsonSerializer.Deserialize<SearchArguments>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return new([], "Invalid web search arguments.");
        }

        var query = arguments?.Query?.Trim();
        return query is { Length: > 0 and <= 400 }
            ? await webSearch.SearchAsync(query, cancellationToken)
            : new([], "The web search query must be between 1 and 400 characters.");
    }

    private async Task<FplPlayerLookupResult> ExecuteLookupAsync(string json, CancellationToken cancellationToken)
    {
        LookupArguments? arguments;
        try
        {
            arguments = JsonSerializer.Deserialize<LookupArguments>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return new(null, "Invalid player lookup arguments.");
        }

        var name = arguments?.PlayerName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 100 || arguments?.Gameweek is < 1 or > 38)
        {
            return new(null, "Invalid player name or gameweek.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            return await playerLookup.FindAsync(name, arguments?.Gameweek, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            return new(null, "FPL lookup timed out.");
        }
    }

    private sealed record ChatCompletion(ChatChoice[]? Choices);

    private sealed record RoutingDecision(Dictionary<string, ChatPrompts.RoutingAnswer?>? Answers);

    private sealed record ChatChoice(ChatMessage? Message);

    private sealed record LookupArguments([property: JsonPropertyName("player_name")] string? PlayerName, int? Gameweek);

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
