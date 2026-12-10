using System.Net;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using DiscordBot.Chat;
using DiscordBot.FantasyPremierLeague;
using DiscordBot.Responses;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace DiscordBot.Tests.Chat;

[TestFixture]
public sealed class DiscordChatTests
{
    private static readonly Guid SessionId = Guid.Parse("22395e74-b0f4-4cca-a70d-ddf04e2dd45e");
    private const string BrunoMessage = "вот если бы бот мог мне сказать, что Бруно Фернандеш наконец-то выстрелит и мне его надо было сделать капитаном";
    private const string BrunoToolCall = """
        {"choices":[{"message":{"role":"assistant","content":null,"reasoning_content":"Check the player fixture.","tool_calls":[
            {"id":"call_1","type":"function","function":{"name":"lookup_fpl_player","arguments":"{\"player_name\":\"Bruno Fernandes\"}"}}
        ]}}]}
        """;
    private const string CitySearch = "Premier League Manchester City disciplinary case latest official update";
    private const string FollowUpSearch = "Manchester City disciplinary case independent commission statement";
    private const string CitySearchResult = """
        {"results":[{"title":"Case update","url":"https://league.test/case-update",
        "content":"The commission has not yet published a decision.","published_date":"2026-12-05"}]}
        """;
    private static readonly DateTimeOffset SeasonStart = new(2026, 8, 15, 11, 0, 0, TimeSpan.Zero);
    private readonly TestTimeProvider _clock = new();
    private string _directory = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), "MandarinBotNet.Tests", Guid.NewGuid().ToString("N"));
        _clock.Now = SeasonStart.AddDays(73);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [TestCase(BrunoMessage, false, true)]
    [TestCase("Кого капитанить?", true, true)]
    [TestCase("Бруно наконец-то выстрелит", false, false)]
    [TestCase(" ", true, false)]
    public void ShouldConsiderReply_MessageInOptInChannel_MatchesBotAddress(string message, bool addressed, bool expected)
    {
        DiscordChatHostedService.ShouldConsiderReply(message, addressed).Should().Be(expected);
    }

    [TestCase("Кого капитанить?", 0.98, 0.01, true, false)]
    [TestCase("Who won the election?", 0.02, 0.97, false, true)]
    [TestCase("How do I make pancakes?", 0.02, 0.01, false, false)]
    [TestCase("Who won the election, and should I sell Bruno?", 0.91, 0.94, true, true)]
    [TestCase("What about Bruno?", 0.55, 0.01, true, false)]
    public async Task ReplyAsync_JevScores_ComposesPromptForRelevantModes(
        string text, double fpl, double publicAffairs, bool includeFpl, bool includePublicAffairs)
    {
        // Arrange
        using var fplHandler = new FplHandler();
        using var fplHttp = new HttpClient(fplHandler, disposeHandler: false);
        using var model = new ModelHandler("""{"choices":[{"message":{"role":"assistant","content":"An answer."}}]}""")
        {
            DecisionResponse = JsonSerializer.Serialize(new
            {
                answers = new { fpl = new { type = "noul", noul = fpl }, public_affairs = new { type = "noul", noul = publicAffairs } }
            })
        };
        var chat = CreateChat(model, CreateLookup(fplHttp));

        // Act
        await chat.ReplyAsync(text, addressedToBot: true, SessionId, history: [], CancellationToken.None);

        // Assert
        var decision = model.DecisionRequests.Should().ContainSingle().Which;
        decision.GetProperty("model").GetString().Should().Be("jev-1.14");
        decision.GetProperty("state").GetProperty("latest_message").GetString().Should().Be(text);
        var questions = decision.GetProperty("questions");
        questions.GetProperty("fpl").GetProperty("type").GetString().Should().Be("noul");
        var publicAffairsQuestion = questions.GetProperty("public_affairs");
        publicAffairsQuestion.GetProperty("type").GetString().Should().Be("noul");
        publicAffairsQuestion.GetProperty("instructions").GetString().Should().Contain("religion").And.Contain("geopolitics");
        var prompt = model.Requests.Should().ContainSingle().Which.GetProperty("messages")[0].GetProperty("content").GetString()!;
        prompt.Should().Contain("Outside FPL, be lively and opinionated");
        prompt.Contains("For captaincy advice", StringComparison.Ordinal).Should().Be(includeFpl);
        prompt.Contains("progressive, socially liberal stance", StringComparison.Ordinal).Should().Be(includePublicAffairs);
    }

    [TestCase(HttpStatusCode.ServiceUnavailable, "{}")]
    [TestCase(HttpStatusCode.OK, "invalid JSON")]
    public async Task ReplyAsync_JevUnavailable_UsesCombinedPrompt(HttpStatusCode status, string body)
    {
        // Arrange
        using var fplHandler = new FplHandler();
        using var fplHttp = new HttpClient(fplHandler, disposeHandler: false);
        using var model = new ModelHandler("""{"choices":[{"message":{"role":"assistant","content":"An answer."}}]}""")
        {
            DecisionStatusCode = status,
            DecisionResponse = body
        };
        var chat = CreateChat(model, CreateLookup(fplHttp));

        // Act
        var reply = await chat.ReplyAsync("What about Bruno?", addressedToBot: true, SessionId, history: [], CancellationToken.None);

        // Assert
        (reply?.Text).Should().Be("An answer.");
        var prompt = model.Requests.Should().ContainSingle().Which.GetProperty("messages")[0].GetProperty("content").GetString();
        prompt.Should().Contain("For captaincy advice").And.Contain("For politics and public affairs");
    }

    [Test]
    public async Task ReplyAsync_IndirectCaptaincyQuestion_FeedsFplFactsAndReasoningToOpenCodeGo()
    {
        // Arrange
        using var fplHandler = new FplHandler();
        using var fplHttp = new HttpClient(fplHandler, disposeHandler: false) { BaseAddress = new Uri("https://fpl.test") };
        var lookup = await CreateWarmLookupAsync(fplHttp);
        using var model = new ModelHandler(BrunoToolCall, Recommendation(426, "captain"),
            """
            {"choices":[{"message":{"role":"assistant","content":"Я бы также выбрал Салаха."}}]}
            """);
        var chat = CreateChat(model, lookup);

        // Act
        var reply = await chat.ReplyAsync(BrunoMessage, addressedToBot: false, SessionId, history: [], CancellationToken.None);

        // Assert
        (reply?.Text).Should().Contain("**Капитан** · Bruno Borges Fernandes")
            .And.Contain("Everton (д, FDR 2)").And.NotContain("Салаха");
        fplHandler.Requests.Should().Equal("/api/bootstrap-static/", "/api/fixtures/");
        model.Requests.Should().HaveCount(3);
        var firstRequest = model.Requests[0];
        firstRequest.GetProperty("model").GetString().Should().Be("kimi-k3");
        firstRequest.GetProperty("reasoning_effort").GetString().Should().Be("max");
        firstRequest.GetProperty("messages")[1].GetProperty("content").GetString().Should().Be(BrunoMessage);
        firstRequest.GetProperty("tools").EnumerateArray().Select(tool => tool.GetProperty("function").GetProperty("name").GetString())
            .Should().Equal("lookup_fpl_player", "search_fpl_players", "recommend_fpl_players");
        var finalRequest = model.Requests[1];
        finalRequest.GetProperty("tool_choice").GetString().Should().Be("auto");
        finalRequest.GetProperty("messages")[2].GetProperty("reasoning_content").GetString().Should().Be("Check the player fixture.");
        var toolMessage = finalRequest.GetProperty("messages")[3];
        toolMessage.GetProperty("tool_call_id").GetString().Should().Be("call_1");
        using var facts = JsonDocument.Parse(toolMessage.GetProperty("content").GetString()!);
        var player = facts.RootElement.GetProperty("player");
        player.GetProperty("id").GetInt32().Should().Be(426);
        player.GetProperty("name").GetString().Should().Be("Bruno Borges Fernandes");
        player.GetProperty("gameweek").GetInt32().Should().Be(12);
        player.GetProperty("fplForm").GetString().Should().Be("5.6");
        player.GetProperty("currentPriceMillions").GetDecimal().Should().Be(9.3m);
        player.GetProperty("seasonMinutes").GetInt32().Should().Be(990);
        player.GetProperty("seasonStarts").GetInt32().Should().Be(11);
        player.GetProperty("fixtures")[0].GetProperty("opponent").GetString().Should().Be("Everton");
        player.GetProperty("fixtures")[0].GetProperty("isHome").GetBoolean().Should().BeTrue();
    }

    [Test]
    public async Task ReplyAsync_MixedQuestion_UsesFplFactsAndMultipleWebSearches()
    {
        // Arrange
        using var fplHandler = new FplHandler();
        using var fplHttp = new HttpClient(fplHandler, disposeHandler: false) { BaseAddress = new Uri("https://fpl.test") };
        using var search = new SearchHandler(CitySearchResult);
        using var model = new ModelHandler(BrunoToolCall,
            SearchCompletion((CitySearch, "case_1")),
            SearchCompletion((FollowUpSearch, "case_2")),
            Recommendation(426, "hold"),
            """
            {"choices":[{"message":{"role":"assistant","content":"I'd keep Bruno. See the [case update](https://league.test/case-update)."}}]}
            """);
        var chat = CreateChat(model, await CreateWarmLookupAsync(fplHttp), searchHandler: search);

        // Act
        var reply = await chat.ReplyAsync("Should I keep Bruno? Any update on City's case?", addressedToBot: true,
            SessionId, history: [], CancellationToken.None);

        // Assert
        (reply?.Text).Should().Contain("https://league.test/case-update").And.Contain("**Hold** · Bruno Borges Fernandes");
        fplHandler.Requests.Should().Equal("/api/bootstrap-static/", "/api/fixtures/");
        search.Queries.Should().Equal(CitySearch, FollowUpSearch);
        model.Requests[0].GetProperty("tools").EnumerateArray()
            .Select(tool => tool.GetProperty("function").GetProperty("name").GetString())
            .Should().Equal("lookup_fpl_player", "search_fpl_players", "recommend_fpl_players", "search_web");
        model.Requests[2].GetProperty("tool_choice").GetString().Should().Be("auto");
        var messages = model.Requests[3].GetProperty("messages").EnumerateArray().ToArray();
        messages.Where(message => message.GetProperty("role").GetString() == "tool")
            .Select(message => message.GetProperty("tool_call_id").GetString())
            .Should().Equal("call_1", "case_1", "case_2");
        using var evidence = JsonDocument.Parse(messages[^1].GetProperty("content").GetString()!);
        var source = evidence.RootElement.GetProperty("results")[0];
        source.GetProperty("url").GetString().Should().Be("https://league.test/case-update");
        source.GetProperty("content").GetString().Should().Be("The commission has not yet published a decision.");
        source.GetProperty("published_date").GetString().Should().Be("2026-12-05");
    }

    [Test]
    public async Task ReplyAsync_WebSearchUnavailable_AllowsAnAnswerWithUncertainty()
    {
        // Arrange
        using var fplHandler = new FplHandler();
        using var fplHttp = new HttpClient(fplHandler, disposeHandler: false);
        using var search = new SearchHandler("{}") { StatusCode = HttpStatusCode.TooManyRequests };
        using var model = new ModelHandler(SearchCompletion((CitySearch, "case_1")),
            """{"choices":[{"message":{"role":"assistant","content":"I couldn't verify the status of the case."}}]}""");
        var chat = CreateChat(model, CreateLookup(fplHttp), searchHandler: search);

        // Act
        var reply = await chat.ReplyAsync("What's the latest on City's case?", addressedToBot: true,
            SessionId, history: [], CancellationToken.None);

        // Assert
        (reply?.Text).Should().Be("I couldn't verify the status of the case.");
        model.Requests[1].GetProperty("messages")[3].GetProperty("content").GetString()
            .Should().Contain("Web search is temporarily unavailable.");
    }

    [Test]
    public async Task ReplyAsync_ResearchCallBudgetExhausted_RequestsFinalAnswerWithCollectedEvidence()
    {
        // Arrange
        using var fplHandler = new FplHandler();
        using var fplHttp = new HttpClient(fplHandler, disposeHandler: false);
        using var search = new SearchHandler(CitySearchResult);
        var searches = Enumerable.Range(1, 13).Select(index => (
            FormattableString.Invariant($"{CitySearch} {index}"),
            FormattableString.Invariant($"case_{index}"))).ToArray();
        using var model = new ModelHandler(SearchCompletion(searches),
            """{"choices":[{"message":{"role":"assistant","content":"Here is what I could verify."}}]}""");
        var chat = CreateChat(model, CreateLookup(fplHttp), searchHandler: search);

        // Act
        var reply = await chat.ReplyAsync("What's the latest on City's case?", addressedToBot: true,
            SessionId, history: [], CancellationToken.None);

        // Assert
        (reply?.Text).Should().Be("Here is what I could verify.");
        search.Queries.Should().HaveCount(12);
        var finalRequest = model.Requests[1];
        finalRequest.GetProperty("tool_choice").GetString().Should().Be("none");
        var toolMessages = finalRequest.GetProperty("messages").EnumerateArray().Skip(3).ToArray();
        toolMessages.Should().HaveCount(13);
        toolMessages[^1].GetProperty("tool_call_id").GetString().Should().Be("case_13");
        toolMessages[^1].GetProperty("content").GetString().Should().Contain("research budget was reached");
    }

    [TestCase("NO_REPLY", false, null)]
    [TestCase("Привет!", true, "Привет!")]
    public async Task ReplyAsync_ModelReturnsText_SkipsFplLookup(string modelOutput, bool addressed, string? expected)
    {
        // Arrange
        using var fplHandler = new FplHandler();
        using var fplHttp = new HttpClient(fplHandler, disposeHandler: false) { BaseAddress = new Uri("https://fpl.test") };
        using var model = new ModelHandler($$$"""
            {"choices":[{"message":{"role":"assistant","content":"{{{modelOutput}}}"}}]}
            """);
        var chat = CreateChat(model, CreateLookup(fplHttp));

        // Act
        var reply = await chat.ReplyAsync("Привет, бот", addressed, SessionId, history: [], CancellationToken.None);

        // Assert
        (reply?.Text).Should().Be(expected);
        fplHandler.Requests.Should().BeEmpty();
        model.Requests.Should().ContainSingle();
    }

    [TestCase(ChatReasoningEffort.None, null, "disabled")]
    [TestCase(ChatReasoningEffort.Low, "low", "enabled")]
    [TestCase(ChatReasoningEffort.High, "high", "enabled")]
    [TestCase(ChatReasoningEffort.Max, "max", "enabled")]
    public async Task ReplyAsync_ConfiguredReasoning_UsesMaxForKimiAndConfiguredEffortForGlm(
        ChatReasoningEffort effort, string? expectedEffort, string expectedMode)
    {
        // Arrange
        using var fplHandler = new FplHandler();
        using var fplHttp = new HttpClient(fplHandler, disposeHandler: false);
        using var model = new ModelHandler("{}", """
            {"choices":[{"message":{"role":"assistant","content":"Привет!"}}]}
            """) { CompletionStatuses = [HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK] };
        var chat = CreateChat(model, CreateLookup(fplHttp), effort);

        // Act
        await chat.ReplyAsync("Привет, бот", addressedToBot: true, SessionId, history: [], CancellationToken.None);

        // Assert
        model.Requests.Should().HaveCount(2);
        var primary = model.Requests[0];
        primary.GetProperty("reasoning_effort").GetString().Should().Be("max");
        primary.TryGetProperty("thinking", out _).Should().BeFalse();
        var fallback = model.Requests[1];
        (fallback.TryGetProperty("reasoning_effort", out var configuredEffort) ? configuredEffort.GetString() : null)
            .Should().Be(expectedEffort);
        fallback.GetProperty("thinking").GetProperty("type").GetString().Should().Be(expectedMode);
    }

    [Test]
    public async Task ReplyAsync_FollowUp_ReplaysMultipleExchangesInOrder()
    {
        // Arrange
        using var fplHandler = new FplHandler();
        using var fplHttp = new HttpClient(fplHandler, disposeHandler: false);
        using var model = new ModelHandler(
            """{"choices":[{"message":{"role":"assistant","content":"Привет!","reasoning_content":"Respond to the greeting."}}]}""",
            """{"choices":[{"message":{"role":"assistant","content":"  Конечно.  ","reasoning_content":"Acknowledge the follow-up."}}]}""",
            """{"choices":[{"message":{"role":"assistant","content":"Давай сравним."}}]}""");
        var chat = CreateChat(model, CreateLookup(fplHttp));

        // Act
        var first = await chat.ReplyAsync("Привет, бот", addressedToBot: true, SessionId, history: [], CancellationToken.None);
        var second = await chat.ReplyAsync("Поможешь?", addressedToBot: true, SessionId, [first!], CancellationToken.None);
        await chat.ReplyAsync("Кого капитанить?", addressedToBot: true, SessionId, [first!, second!], CancellationToken.None);

        // Assert
        (first?.Text).Should().Be("Привет!");
        var messages = model.Requests[2].GetProperty("messages");
        messages.EnumerateArray().Skip(1).Select(message => message.GetProperty("content").GetString())
            .Should().Equal("Привет, бот", "Привет!", "Поможешь?", "  Конечно.  ", "Кого капитанить?");
        messages[2].GetProperty("reasoning_content").GetString().Should().Be("Respond to the greeting.");
        messages[4].GetProperty("reasoning_content").GetString().Should().Be("Acknowledge the follow-up.");
        var state = model.DecisionRequests[2].GetProperty("state");
        state.GetProperty("previous_question").GetString().Should().Be("Поможешь?");
        state.GetProperty("previous_answer").GetString().Should().Be("Конечно.");
        state.GetProperty("latest_message").GetString().Should().Be("Кого капитанить?");
    }

    [TestCase("Bruno Guimaraes", "Bruno Guimarães Rodriguez Moura")]
    [TestCase("Gabriel Jesus", "Gabriel Fernando de Jesus")]
    [TestCase("Fernandes", "Mateus Fernandes")]
    public async Task FindAsync_CommonPlayerName_MatchesTheRightFplRecord(string name, string expectedName)
    {
        // Arrange
        using var handler = new FplHandler();
        using var client = new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("https://fpl.test") };
        var lookup = await CreateWarmLookupAsync(client);

        // Act
        var result = await lookup.FindAsync(name, gameweek: null, CancellationToken.None);

        // Assert
        (result.Player?.Name).Should().Be(expectedName);
    }

    [Test]
    public async Task FindAsync_SecondLookupForSameGameweek_ReusesCachedData()
    {
        // Arrange
        using var handler = new FplHandler();
        using var client = new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("https://fpl.test") };
        var lookup = await CreateWarmLookupAsync(client);

        // Act
        await lookup.FindAsync("Bruno Fernandes", gameweek: null, CancellationToken.None);
        var result = await lookup.FindAsync("B.Fernandes", gameweek: 12, CancellationToken.None);

        // Assert
        result.Player.Should().NotBeNull();
        handler.Requests.Should().Equal("/api/bootstrap-static/", "/api/fixtures/");
    }

    [TestCase(39, false, "The requested gameweek or next deadline is unavailable.")]
    [TestCase(12, true, "FPL fixtures are temporarily unavailable.")]
    public async Task FindAsync_FixturesUnavailable_StillReturnsCurrentPrice(int gameweek, bool failFixtures, string expectedProblem)
    {
        // Arrange
        using var handler = new FplHandler(failFixtures: failFixtures);
        using var client = new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("https://fpl.test") };
        var lookup = await CreateWarmLookupAsync(client, failFixtures);

        // Act
        var result = await lookup.FindAsync("Bruno Fernandes", gameweek, CancellationToken.None);

        // Assert
        (result.Player?.CurrentPriceMillions).Should().Be(9.3m);
        result.Player!.Fixtures.Should().BeEmpty();
        result.Problem.Should().Be(expectedProblem);
    }

    [Test]
    public async Task FindAsync_PriceMissingFromFpl_LeavesPriceUnknown()
    {
        // Arrange
        using var handler = new FplHandler();
        using var client = new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("https://fpl.test") };
        var lookup = await CreateWarmLookupAsync(client);

        // Act
        var result = await lookup.FindAsync("Gabriel Jesus", gameweek: null, CancellationToken.None);

        // Assert
        result.Player.Should().NotBeNull();
        result.Player!.CurrentPriceMillions.Should().BeNull();
    }

    [Test]
    public async Task ReplyAsync_FplUnavailable_WithholdsCurrentPickAdvice()
    {
        // Arrange
        using var handler = new FplHandler(fail: true);
        using var fplHttp = new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("https://fpl.test") };
        using var model = new ModelHandler(BrunoToolCall,
            """
            {"choices":[{"message":{"role":"assistant","content":"Не смог проверить календарь. Если у Бруно домашний матч, я бы рассмотрел его."}}]}
            """);
        var chat = CreateChat(model, CreateLookup(fplHttp));

        // Act
        var reply = await chat.ReplyAsync(BrunoMessage, addressedToBot: false, SessionId, history: [], CancellationToken.None);

        // Assert
        (reply?.Text).Should().Be("Не удалось проверить запрошенные данные FPL.");
        model.Requests[1].GetProperty("messages")[3].GetProperty("content").GetString()
            .Should().Contain("FPL data is temporarily unavailable.");
    }

    [Test]
    public async Task ReplyAsync_OpenCodeGoRejectsKey_ReportsProviderFailure()
    {
        // Arrange
        using var fplHandler = new FplHandler();
        using var fplHttp = new HttpClient(fplHandler, disposeHandler: false);
        using var model = new ModelHandler("{}") { StatusCode = HttpStatusCode.Forbidden };
        var chat = CreateChat(model, CreateLookup(fplHttp));

        // Act
        Func<Task> respond = () => chat.ReplyAsync("Привет, бот", addressedToBot: true, SessionId, history: [], CancellationToken.None);

        // Assert
        var error = await respond.Should().ThrowAsync<HttpRequestException>();
        error.Which.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        model.Requests.Should().ContainSingle();
        fplHandler.Requests.Should().BeEmpty();
    }

    [TestCase(HttpStatusCode.TooManyRequests)]
    [TestCase(HttpStatusCode.ServiceUnavailable)]
    public async Task ReplyAsync_KimiTemporarilyUnavailable_UsesGlmForOneTurn(HttpStatusCode unavailable)
    {
        // Arrange
        using var fplHandler = new FplHandler();
        using var fplHttp = new HttpClient(fplHandler, disposeHandler: false);
        const string answer = """{"choices":[{"message":{"role":"assistant","content":"Hello!"}}]}""";
        using var model = new ModelHandler("""{"error":{"code":"inference_failed"}}""", answer, answer)
        {
            CompletionStatuses = [unavailable, HttpStatusCode.OK, HttpStatusCode.OK]
        };
        var chat = CreateChat(model, CreateLookup(fplHttp), ChatReasoningEffort.None);

        // Act
        var first = await chat.ReplyAsync("Hi!", addressedToBot: true, SessionId, history: [], CancellationToken.None);
        await chat.ReplyAsync("Still there?", addressedToBot: true, SessionId, [first!], CancellationToken.None);

        // Assert
        first!.Text.Should().Be("Hello!");
        model.Requests.Select(request => request.GetProperty("model").GetString())
            .Should().Equal("kimi-k3", "glm-5.3-flash", "kimi-k3");
        var fallback = model.Requests[1];
        fallback.GetProperty("messages").GetRawText().Should().Be(model.Requests[0].GetProperty("messages").GetRawText());
        fallback.GetProperty("thinking").GetProperty("type").GetString().Should().Be("disabled");
        fallback.TryGetProperty("reasoning_effort", out _).Should().BeFalse();
        fallback.GetProperty("tool_choice").GetString().Should().Be("auto");
        var replayedAnswer = model.Requests[2].GetProperty("messages")[2];
        replayedAnswer.GetProperty("content").GetString().Should().Be("Hello!");
        replayedAnswer.GetProperty("reasoning_content").GetString().Should().BeEmpty();
    }

    [Test]
    public async Task ReplyAsync_KimiFailsDuringResearch_GlmKeepsEvidenceAndFinishesWithToolsDisabled()
    {
        // Arrange
        using var fplHandler = new FplHandler();
        using var fplHttp = new HttpClient(fplHandler, disposeHandler: false);
        using var search = new SearchHandler(CitySearchResult);
        var searches = Enumerable.Range(1, 12).Select(index => (
            FormattableString.Invariant($"{FollowUpSearch} {index}"),
            FormattableString.Invariant($"follow_up_{index}"))).ToArray();
        using var model = new ModelHandler(SearchCompletion((CitySearch, "case_1")), "{}", SearchCompletion(searches),
            """{"choices":[{"message":{"role":"assistant","content":"Here is what I could verify."}}]}""")
        {
            CompletionStatuses = [HttpStatusCode.OK, HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK, HttpStatusCode.OK]
        };
        var chat = CreateChat(model, CreateLookup(fplHttp), searchHandler: search);

        // Act
        var reply = await chat.ReplyAsync("What's the latest on City's case?", addressedToBot: true,
            SessionId, history: [], CancellationToken.None);

        // Assert
        reply!.Text.Should().Be("Here is what I could verify.");
        model.Requests.Select(request => request.GetProperty("model").GetString())
            .Should().Equal("kimi-k3", "kimi-k3", "glm-5.3-flash", "glm-5.3-flash");
        model.Requests[2].GetProperty("messages")[3].GetProperty("content").GetString().Should().Contain("case-update");
        model.Requests[2].GetProperty("reasoning_effort").GetString().Should().Be("low");
        search.Queries.Should().Equal(new[] { CitySearch }.Concat(searches.Take(11).Select(item => item.Item1)));
        var finalRequest = model.Requests[3];
        finalRequest.TryGetProperty("tool_choice", out _).Should().BeFalse();
        finalRequest.TryGetProperty("tools", out _).Should().BeFalse();
    }

    [Test]
    public async Task ReplyAsync_GoAllowanceExhausted_ReportsFailureWithoutSwitchingModels()
    {
        // Arrange
        using var fplHandler = new FplHandler();
        using var fplHttp = new HttpClient(fplHandler, disposeHandler: false);
        using var model = new ModelHandler("""{"error":{"type":"GoUsageLimitError"}}""")
        {
            StatusCode = HttpStatusCode.TooManyRequests
        };
        var chat = CreateChat(model, CreateLookup(fplHttp));

        // Act
        Func<Task> act = () => chat.ReplyAsync("Hi!", addressedToBot: true, SessionId, history: [], CancellationToken.None);

        // Assert
        var error = await act.Should().ThrowAsync<HttpRequestException>();
        error.Which.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        model.Requests.Should().ContainSingle();
    }

    [Test]
    public async Task ReplyAsync_BothModelsTemporarilyUnavailable_ReportsFallbackFailure()
    {
        // Arrange
        using var fplHandler = new FplHandler();
        using var fplHttp = new HttpClient(fplHandler, disposeHandler: false);
        using var model = new ModelHandler("{}", "{}")
        {
            CompletionStatuses = [HttpStatusCode.ServiceUnavailable, HttpStatusCode.TooManyRequests]
        };
        var chat = CreateChat(model, CreateLookup(fplHttp));

        // Act
        Func<Task> act = () => chat.ReplyAsync("Hi!", addressedToBot: true, SessionId, history: [], CancellationToken.None);

        // Assert
        var error = await act.Should().ThrowAsync<HttpRequestException>();
        error.Which.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        model.Requests.Select(request => request.GetProperty("model").GetString())
            .Should().Equal("kimi-k3", "glm-5.3-flash");
    }

    [Test]
    public async Task ReplyAsync_AllLiverpoolDefenders_RendersEveryMatchIncludingUnavailablePlayers()
    {
        // Arrange
        using var handler = new FplHandler();
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://fpl.test") };
        var lookup = await CreateWarmLookupAsync(client);
        using var model = new ModelHandler(
            ToolCompletion("search_fpl_players", "roster", new { club = "Liverpool", position = "DEF", show_all = true }),
            """{"choices":[{"message":{"role":"assistant","content":"Only Jacquet."}}]}""");
        var chat = CreateChat(model, lookup);

        // Act
        var reply = await chat.ReplyAsync("Покажи всех защитников Ливерпуля в ФПЛ", addressedToBot: true,
            SessionId, history: [], CancellationToken.None);

        // Assert
        reply!.Text.Should().Contain("Игроки FPL (3)").And.Contain("Ronald Araújo").And.Contain("Jérémy Jacquet")
            .And.Contain("Conor Bradley · £4.9m · травма").And.NotContain("Curtis Jones").And.NotContain("Only Jacquet");
        handler.Requests.Should().Equal("/api/bootstrap-static/", "/api/fixtures/");
    }

    [Test]
    public async Task ReplyAsync_CompleteListExceedsModelSample_RendersAllRows()
    {
        // Arrange
        using var handler = new FplHandler();
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://fpl.test") };
        var lookup = await CreateWarmLookupAsync(client);
        using var model = new ModelHandler(
            ToolCompletion("search_fpl_players", "roster", new { position = "DEF", show_all = true }),
            """{"choices":[{"message":{"role":"assistant","content":"Here is a shortlist."}}]}""");
        var chat = CreateChat(model, lookup);

        // Act
        var reply = await chat.ReplyAsync("Show me all FPL defenders", addressedToBot: true, SessionId, history: [], CancellationToken.None);

        // Assert
        reply!.Text.Should().Contain("FPL players (60)").And.Contain("Player 9-9").And.NotContain("shortlist");
        using var sample = JsonDocument.Parse(model.Requests[1].GetProperty("messages")[3].GetProperty("content").GetString()!);
        sample.RootElement.GetProperty("players").GetArrayLength().Should().Be(20);
        sample.RootElement.GetProperty("complete").GetBoolean().Should().BeFalse();
    }

    [Test]
    public async Task ReplyAsync_ModelAnswersSalahFromMemory_RejectsUnverifiedPick()
    {
        // Arrange
        using var handler = new FplHandler();
        using var client = new HttpClient(handler, disposeHandler: false);
        const string modelAdvice = """{"choices":[{"message":{"role":"assistant","content":"Pick Mohamed Salah."}}]}""";
        using var model = new ModelHandler(modelAdvice);
        var chat = CreateChat(model, CreateLookup(client));
        ChatReply previous = new("Pick Mohamed Salah.", [new("user", "Who should I captain?"), new("assistant", "Pick Mohamed Salah.")]);

        // Act
        var reply = await chat.ReplyAsync("Should I pick Salah?", addressedToBot: true,
            SessionId, [previous], CancellationToken.None);

        // Assert
        reply!.Text.Should().Be("I couldn't verify the requested FPL data.");
        model.Requests.Should().ContainSingle();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ReplyAsync_PlayerAbsentOrRemoved_RejectsRecommendationEvenWhenModelSubmitsAnId(bool removedPlayer)
    {
        // Arrange
        using var handler = new FplHandler(removedPlayer: removedPlayer);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://fpl.test") };
        var lookup = await CreateWarmLookupAsync(client);
        using var model = new ModelHandler(
            ToolCompletion("lookup_fpl_player", "salah", new { player_name = "Mohamed Salah" }),
            Recommendation(removedPlayer ? 7 : 426, "pick"),
            """{"choices":[{"message":{"role":"assistant","content":"Pick Mohamed Salah."}}]}""");
        var chat = CreateChat(model, lookup);

        // Act
        var reply = await chat.ReplyAsync("Should I pick Salah?", addressedToBot: true, SessionId, history: [], CancellationToken.None);

        // Assert
        reply!.Text.Should().Contain(removedPlayer ? "unselectable" : "No matching player");
        reply.Text.Should().NotContain("Pick Mohamed Salah.");
        model.Requests[2].GetProperty("messages")[5].GetProperty("content").GetString()
            .Should().Contain("lack fresh, eligible FPL evidence");
    }

    [Test]
    public async Task FindAsync_RecentStatsRequested_FetchesOnlyTheNamedPlayer()
    {
        // Arrange
        using var handler = new FplHandler();
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://fpl.test") };
        var lookup = await CreateWarmLookupAsync(client);

        // Act
        var result = await lookup.FindAsync("Bruno Fernandes", null, CancellationToken.None, includeRecent: true);

        // Assert
        result.Player!.RecentMatches.Should().Equal(new FplRecentMatch(11, 90, 8), new FplRecentMatch(10, 78, 4));
        handler.Requests.Should().Equal("/api/bootstrap-static/", "/api/fixtures/", "/api/element-summary/426/");
    }

    [Test]
    public async Task FindAsync_AmbiguousName_OffersCandidateIdsAndClubs()
    {
        // Arrange
        using var handler = new FplHandler();
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://fpl.test") };
        var lookup = await CreateWarmLookupAsync(client);

        // Act
        var result = await lookup.FindAsync("Turner", null, CancellationToken.None);

        // Assert
        result.Player.Should().BeNull();
        result.Candidates.Should().Equal(new FplPlayerCandidate(8, "Alex Turner", "Man Utd", "FWD"),
            new FplPlayerCandidate(9, "David Turner", "Everton", "FWD"));
    }

    [Test]
    public async Task Search_ClubPositionBudgetAndAvailability_ReturnsOnlyMatchingEligibleRows()
    {
        // Arrange
        using var handler = new FplHandler();
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://fpl.test") };
        var lookup = await CreateWarmLookupAsync(client);

        // Act
        var result = lookup.Search(new("LIV", "DEF", 5.3m, true, null));

        // Assert
        result.Players.Should().ContainSingle().Which.Id.Should().Be(5);
        result.Club.Should().Be("Liverpool");
    }

    [Test]
    public async Task Search_RefreshFailsOrCatalogueIncomplete_RestartReadsLastGoodSnapshot()
    {
        // Arrange
        using var handler = new FplHandler();
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://fpl.test") };
        var snapshots = CreateSnapshots();
        var captureTime = _clock.Now;
        await snapshots.RefreshAsync(CreateFplClient(client), CancellationToken.None);
        _clock.Now = captureTime.AddMinutes(31);
        handler.IncompleteCatalogue = true;

        // Act
        Func<Task> refresh = () => snapshots.RefreshAsync(CreateFplClient(client), CancellationToken.None);
        await refresh.Should().ThrowAsync<InvalidDataException>();
        var result = CreateLookup(client).Search(new("LIV", "DEF", 5.5m, false, 12));

        // Assert
        result.Players.Select(player => player.Id).Should().Equal(3, 5, 6);
        result.Data!.CatalogueCapturedAt.Should().Be(captureTime);
        result.Data.IsLastKnown.Should().BeTrue();
        handler.Requests.Should().Equal("/api/bootstrap-static/", "/api/fixtures/", "/api/bootstrap-static/");
    }

    [Test]
    public async Task ReplyAsync_StaleCatalogueFromDisk_WithholdsCurrentPickAdvice()
    {
        // Arrange
        using var handler = new FplHandler();
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://fpl.test") };
        await CreateWarmLookupAsync(client);
        _clock.Now = _clock.Now.AddMinutes(31);
        using var model = new ModelHandler(BrunoToolCall, Recommendation(426, "captain"),
            """{"choices":[{"message":{"role":"assistant","content":"Captain Bruno Fernandes."}}]}""");
        var chat = CreateChat(model, CreateLookup(client));

        // Act
        var reply = await chat.ReplyAsync("Should I captain Bruno Fernandes?", addressedToBot: true, SessionId, history: [],
            CancellationToken.None);

        // Assert
        reply!.Text.Should().Contain("couldn't verify").And.Contain("last known").And.NotContain("Captain Bruno");
        handler.Requests.Should().Equal("/api/bootstrap-static/", "/api/fixtures/");
    }

    [Test]
    public async Task Search_NewSeasonWithoutFixtures_NeverJoinsPreviousSeasonFixtures()
    {
        // Arrange
        using var handler = new FplHandler();
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://fpl.test") };
        var snapshots = CreateSnapshots();
        await snapshots.RefreshAsync(CreateFplClient(client), CancellationToken.None);
        handler.Start = SeasonStart.AddYears(1);
        handler.FailFixtures = true;
        _clock.Now = _clock.Now.AddMinutes(15);

        // Act
        Func<Task> refresh = () => snapshots.RefreshAsync(CreateFplClient(client), CancellationToken.None);
        await refresh.Should().ThrowAsync<FantasyPremierLeagueApiException>();
        var result = CreateLookup(client).Search(new("Liverpool", "DEF", null, false, 12));

        // Assert
        result.Data!.Season.Should().Be("2027/28");
        result.Data.FixturesCapturedAt.Should().BeNull();
        result.Players.Should().OnlyContain(player => player.Fixtures.Count == 0);
        result.Problem.Should().Be("FPL fixtures are temporarily unavailable.");
    }

    private OpenCodeGoChatClient CreateChat(
        HttpMessageHandler handler,
        IFplPlayerLookup lookup,
        ChatReasoningEffort effort = ChatReasoningEffort.Low,
        HttpMessageHandler? searchHandler = null)
    {
        var factory = new ChatClientFactory(handler, searchHandler);
        var options = new DiscordChatOptions
        {
            OpenCodeGoApiKey = "test-opencode-go-key",
            TavilyApiKey = searchHandler is null ? string.Empty : "test-tavily-key",
            ReasoningEffort = effort
        };
        return new(factory, options, lookup, new TavilyWebSearchClient(factory, options, NullLogger<TavilyWebSearchClient>.Instance), _clock,
            NullLogger<OpenCodeGoChatClient>.Instance);
    }

    private static string SearchCompletion(params (string Query, string Id)[] searches) => JsonSerializer.Serialize(new
    {
        choices = new[]
        {
            new
            {
                message = new
                {
                    role = "assistant",
                    tool_calls = searches.Select(search => new
                    {
                        id = search.Id,
                        type = "function",
                        function = new { name = "search_web", arguments = JsonSerializer.Serialize(new { query = search.Query }) }
                    })
                }
            }
        }
    });

    private static string Recommendation(int playerId, string action) =>
        ToolCompletion("recommend_fpl_players", "recommend", new { recommendations = new[] { new { player_id = playerId, action } } });

    private static string ToolCompletion<T>(string name, string id, T arguments) => JsonSerializer.Serialize(new
    {
        choices = new[]
        {
            new
            {
                message = new
                {
                    role = "assistant",
                    tool_calls = new[] { new { id, type = "function", function = new { name, arguments = JsonSerializer.Serialize(arguments) } } }
                }
            }
        }
    });

    private FplChatSnapshots CreateSnapshots() =>
        new(new SqliteFplChatSnapshotStore(Path.Combine(_directory, "fpl-chat-snapshots.db")),
            _clock, NullLogger<FplChatSnapshots>.Instance);

    private static FantasyPremierLeagueClient CreateFplClient(HttpClient client) =>
        new(client, new FantasyPremierLeagueOptions(), NullLogger<FantasyPremierLeagueClient>.Instance);

    private FplPlayerLookup CreateLookup(HttpClient client, FplChatSnapshots? snapshots = null) =>
        new(snapshots ?? CreateSnapshots(), CreateFplClient(client), new DiscordChatOptions(), _clock,
            NullLogger<FplPlayerLookup>.Instance);

    private async Task<FplPlayerLookup> CreateWarmLookupAsync(HttpClient client, bool failFixtures = false)
    {
        var snapshots = CreateSnapshots();
        if (failFixtures)
        {
            Func<Task> refresh = () => snapshots.RefreshAsync(CreateFplClient(client), CancellationToken.None);
            await refresh.Should().ThrowAsync<FantasyPremierLeagueApiException>();
        }
        else
        {
            await snapshots.RefreshAsync(CreateFplClient(client), CancellationToken.None);
        }

        return CreateLookup(client, snapshots);
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class ChatClientFactory(HttpMessageHandler model, HttpMessageHandler? search) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => name switch
        {
            OpenCodeGoChatClient.HttpClientName => new(model, disposeHandler: false),
            TavilyWebSearchClient.HttpClientName when search is not null => new(search, disposeHandler: false),
            _ => throw new InvalidOperationException($"Unexpected client {name}.")
        };
    }

    private sealed class SearchHandler(string responseBody) : HttpMessageHandler
    {
        public List<string> Queries { get; } = [];

        public HttpStatusCode StatusCode { get; init; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.RequestUri!.AbsoluteUri.Should().Be("https://api.tavily.com/search");
            request.Headers.Authorization!.Scheme.Should().Be("Bearer");
            request.Headers.Authorization.Parameter.Should().Be("test-tavily-key");
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Queries.Add(json.RootElement.GetProperty("query").GetString()!);
            var response = JsonResponse(responseBody);
            response.StatusCode = StatusCode;
            return response;
        }
    }

    private sealed class ModelHandler(params string[] responses) : HttpMessageHandler
    {
        public List<JsonElement> Requests { get; } = [];
        public List<JsonElement> DecisionRequests { get; } = [];

        public HttpStatusCode StatusCode { get; init; } = HttpStatusCode.OK;
        public IReadOnlyList<HttpStatusCode> CompletionStatuses { get; init; } = [];
        public HttpStatusCode DecisionStatusCode { get; init; } = HttpStatusCode.OK;
        public string DecisionResponse { get; init; } = """{"answers":{}}""";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization!.Scheme.Should().Be("Bearer");
            request.Headers.Authorization.Parameter.Should().Be("test-opencode-go-key");
            request.Headers.UserAgent.ToString().Should().Be("MandarinBotNet/1.0");
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            if (request.RequestUri!.AbsoluteUri == "https://opencode.ai/inference/go/systemone/v1/systemone")
            {
                DecisionRequests.Add(json.RootElement.Clone());
                var decision = JsonResponse(DecisionResponse);
                decision.StatusCode = DecisionStatusCode;
                return decision;
            }

            request.RequestUri.AbsoluteUri.Should().Be("https://opencode.ai/inference/go/openai/v1/chat/completions");
            request.Headers.GetValues("x-opencode-session").Should().Equal(SessionId.ToString("N"));
            var index = Requests.Count;
            Requests.Add(json.RootElement.Clone());
            var response = JsonResponse(responses[index]);
            response.StatusCode = index < CompletionStatuses.Count ? CompletionStatuses[index] : StatusCode;
            return response;
        }
    }

    private sealed class FplHandler(bool fail = false, bool failFixtures = false, bool removedPlayer = false) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        public bool IncompleteCatalogue { get; set; }

        public bool FailFixtures { get; set; } = failFixtures;

        public DateTimeOffset Start { get; set; } = SeasonStart;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            Requests.Add(path);
            if (fail || (FailFixtures && path.StartsWith("/api/fixtures/", StringComparison.Ordinal)))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }

            return Task.FromResult(path switch
            {
                "/api/bootstrap-static/" => JsonResponse(JsonSerializer.Serialize(Catalogue())),
                "/api/fixtures/" => JsonResponse(JsonSerializer.Serialize(Fixtures())),
                "/api/element-summary/426/" => JsonResponse(JsonSerializer.Serialize(new
                {
                    history = new[]
                    {
                        new PlayerHistoryMatch(10, Start.AddDays(64), 78, 4),
                        new PlayerHistoryMatch(11, Start.AddDays(71), 90, 8)
                    }
                })),
                _ => throw new InvalidOperationException($"Unexpected FPL request {path}.")
            });
        }

        private BootstrapStaticResponse Catalogue()
        {
            var teams = Enumerable.Range(1, 20).Select(id => new PremierLeagueTeam
            {
                Id = id,
                Name = id switch { 1 => "Man Utd", 2 => "Everton", 3 => "Liverpool", 4 => "Leeds", _ => $"Club {id}" },
                ShortName = id == 3 ? "LIV" : string.Empty
            }).ToList();
            List<PremierLeagueElement> players =
            [
                new() { Id = 426, TeamId = 1, ElementType = 3, WebName = "B.Fernandes", FirstName = "Bruno", SecondName = "Borges Fernandes",
                    Form = "5.6", Status = "a", NowCost = 93, Minutes = 990, Starts = 11, TotalPoints = 71 },
                new() { Id = 525, TeamId = 2, ElementType = 3, WebName = "Fernandes", FirstName = "Mateus", SecondName = "Fernandes",
                    Form = "4.2", Status = "a" },
                new() { Id = 452, TeamId = 1, ElementType = 3, WebName = "Bruno G.", FirstName = "Bruno", SecondName = "Guimarães Rodriguez Moura" },
                new() { Id = 27, TeamId = 1, ElementType = 4, WebName = "G.Jesus", FirstName = "Gabriel", SecondName = "Fernando de Jesus" },
                new() { Id = 3, TeamId = 3, ElementType = 2, FirstName = "Ronald", SecondName = "Araújo", NowCost = 55, Status = "a", TotalPoints = 42 },
                new() { Id = 5, TeamId = 3, ElementType = 2, FirstName = "Jérémy", SecondName = "Jacquet", NowCost = 52, Status = "a", TotalPoints = 38 },
                new() { Id = 6, TeamId = 3, ElementType = 2, FirstName = "Conor", SecondName = "Bradley", NowCost = 49, Status = "i", ChanceOfPlayingNextRound = 0, TotalPoints = 5 },
                new() { Id = 10, TeamId = 3, ElementType = 3, FirstName = "Curtis", SecondName = "Jones", Status = "a" },
                new() { Id = 8, TeamId = 1, ElementType = 4, FirstName = "Alex", SecondName = "Turner", Status = "a" },
                new() { Id = 9, TeamId = 2, ElementType = 4, FirstName = "David", SecondName = "Turner", Status = "a" }
            ];
            if (removedPlayer)
            {
                players.Add(new() { Id = 7, TeamId = 3, ElementType = 3, FirstName = "Mohamed", SecondName = "Salah", Removed = true, Status = "a" });
            }

            players.AddRange(teams.SelectMany(team => Enumerable.Range(0, 11).Select(index => new PremierLeagueElement
            {
                Id = 1000 + (team.Id * 20) + index,
                TeamId = team.Id,
                ElementType = team.Id == 3 && index % 4 == 1 ? 3 : (index % 4) + 1,
                WebName = $"Player {team.Id}-{index}",
                Status = "a"
            })));

            return new()
            {
                Teams = teams,
                Elements = IncompleteCatalogue ? [] : players,
                Events = Enumerable.Range(1, 38).Select(id => new PremierLeagueEvent
                {
                    Id = id,
                    DeadlineTimeEpoch = Start.AddDays((id - 1) * 7).ToUnixTimeSeconds()
                }).ToList()
            };
        }

        private static IEnumerable<PremierLeagueFixture> Fixtures() =>
            from home in Enumerable.Range(1, 20)
            from away in Enumerable.Range(1, 20)
            where home != away
            select new PremierLeagueFixture
            {
                Id = (home * 20) + away,
                HomeTeamId = home,
                AwayTeamId = away,
                HomeTeamDifficulty = 2,
                AwayTeamDifficulty = 3,
                EventId = (home, away) switch { (1, 2) or (3, 4) => 12, (4, 3) => null, _ => 1 }
            };
    }

    private sealed class TestTimeProvider : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
