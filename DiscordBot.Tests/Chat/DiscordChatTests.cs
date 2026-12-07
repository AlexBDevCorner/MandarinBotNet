using System.Net;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using DiscordBot.Chat;
using DiscordBot.FantasyPremierLeague;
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
    [TestCase(BrunoMessage, false, true)]
    [TestCase("Кого капитанить?", true, true)]
    [TestCase("Бруно наконец-то выстрелит", false, false)]
    [TestCase(" ", true, false)]
    public void ShouldConsiderReply_MessageInOptInChannel_MatchesBotAddress(string message, bool addressed, bool expected)
    {
        DiscordChatHostedService.ShouldConsiderReply(message, addressed).Should().Be(expected);
    }

    [Test]
    public async Task ReplyAsync_IndirectCaptaincyQuestion_FeedsFplFactsAndReasoningToOpenCodeGo()
    {
        // Arrange
        using var fplHandler = new FplHandler();
        using var fplHttp = new HttpClient(fplHandler, disposeHandler: false) { BaseAddress = new Uri("https://fpl.test") };
        var lookup = CreateLookup(fplHttp);
        using var model = new ModelHandler(BrunoToolCall,
            """
            {"choices":[{"message":{"role":"assistant","content":"Я бы рискнул с Бруно: домашний матч против Эвертона."}}]}
            """);
        var chat = CreateChat(model, lookup);

        // Act
        var reply = await chat.ReplyAsync(BrunoMessage, addressedToBot: false, SessionId, history: [], CancellationToken.None);

        // Assert
        (reply?.Text).Should().Be("Я бы рискнул с Бруно: домашний матч против Эвертона.");
        fplHandler.Requests.Should().Equal("/api/bootstrap-static/", "/api/fixtures/?event=12");
        model.Requests.Should().HaveCount(2);
        var firstRequest = model.Requests[0];
        firstRequest.GetProperty("model").GetString().Should().Be("deepseek-v4.1-flash");
        firstRequest.GetProperty("thinking").GetProperty("type").GetString().Should().Be("enabled");
        firstRequest.GetProperty("reasoning_effort").GetString().Should().Be("low");
        firstRequest.GetProperty("messages")[1].GetProperty("content").GetString().Should().Be(BrunoMessage);
        var finalRequest = model.Requests[1];
        finalRequest.GetProperty("tool_choice").GetString().Should().Be("none");
        finalRequest.GetProperty("messages")[2].GetProperty("reasoning_content").GetString().Should().Be("Check the player fixture.");
        var toolMessage = finalRequest.GetProperty("messages")[3];
        toolMessage.GetProperty("tool_call_id").GetString().Should().Be("call_1");
        using var facts = JsonDocument.Parse(toolMessage.GetProperty("content").GetString()!);
        var player = facts.RootElement.GetProperty("player");
        player.GetProperty("name").GetString().Should().Be("Bruno Borges Fernandes");
        player.GetProperty("gameweek").GetInt32().Should().Be(12);
        player.GetProperty("fplForm").GetString().Should().Be("5.6");
        player.GetProperty("fixtures")[0].GetProperty("opponent").GetString().Should().Be("Everton");
        player.GetProperty("fixtures")[0].GetProperty("isHome").GetBoolean().Should().BeTrue();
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

    [TestCase(ChatReasoningEffort.None, "none", "disabled")]
    [TestCase(ChatReasoningEffort.High, "high", "enabled")]
    [TestCase(ChatReasoningEffort.Max, "max", "enabled")]
    public async Task ReplyAsync_ConfiguredReasoning_SendsRequestedEffort(ChatReasoningEffort effort, string expectedEffort, string expectedMode)
    {
        // Arrange
        using var fplHandler = new FplHandler();
        using var fplHttp = new HttpClient(fplHandler, disposeHandler: false);
        using var model = new ModelHandler("""
            {"choices":[{"message":{"role":"assistant","content":"Привет!"}}]}
            """);
        var chat = CreateChat(model, CreateLookup(fplHttp), effort);

        // Act
        await chat.ReplyAsync("Привет, бот", addressedToBot: true, SessionId, history: [], CancellationToken.None);

        // Assert
        var request = model.Requests.Should().ContainSingle().Which;
        request.GetProperty("reasoning_effort").GetString().Should().Be(expectedEffort);
        request.GetProperty("thinking").GetProperty("type").GetString().Should().Be(expectedMode);
    }

    [Test]
    public async Task ReplyAsync_FollowUp_ReplaysMultipleExchangesInOrder()
    {
        // Arrange
        using var fplHandler = new FplHandler();
        using var fplHttp = new HttpClient(fplHandler, disposeHandler: false);
        using var model = new ModelHandler(
            """{"choices":[{"message":{"role":"assistant","content":"Привет!","reasoning_content":"Respond to the greeting."}}]}""",
            """{"choices":[{"message":{"role":"assistant","content":"Конечно.","reasoning_content":"Acknowledge the follow-up."}}]}""",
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
            .Should().Equal("Привет, бот", "Привет!", "Поможешь?", "Конечно.", "Кого капитанить?");
        messages[2].GetProperty("reasoning_content").GetString().Should().Be("Respond to the greeting.");
        messages[4].GetProperty("reasoning_content").GetString().Should().Be("Acknowledge the follow-up.");
    }

    [TestCase("Bruno Guimaraes", "Bruno Guimarães Rodriguez Moura")]
    [TestCase("Gabriel Jesus", "Gabriel Fernando de Jesus")]
    [TestCase("Fernandes", "Mateus Fernandes")]
    public async Task FindAsync_CommonPlayerName_MatchesTheRightFplRecord(string name, string expectedName)
    {
        // Arrange
        using var handler = new FplHandler();
        using var client = new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("https://fpl.test") };
        var lookup = CreateLookup(client);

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
        var lookup = CreateLookup(client);

        // Act
        await lookup.FindAsync("Bruno Fernandes", gameweek: null, CancellationToken.None);
        var result = await lookup.FindAsync("B.Fernandes", gameweek: 12, CancellationToken.None);

        // Assert
        result.Player.Should().NotBeNull();
        handler.Requests.Should().Equal("/api/bootstrap-static/", "/api/fixtures/?event=12");
    }

    [Test]
    public async Task ReplyAsync_FplUnavailable_AllowsAConditionalAnswer()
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
        (reply?.Text).Should().StartWith("Не смог проверить календарь.");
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

    private static OpenCodeGoChatClient CreateChat(
        HttpMessageHandler handler,
        IFplPlayerLookup lookup,
        ChatReasoningEffort effort = ChatReasoningEffort.Low) =>
        new(new ModelClientFactory(handler), new DiscordChatOptions
        {
            OpenCodeGoApiKey = "test-opencode-go-key",
            ReasoningEffort = effort
        }, lookup);

    private static FplPlayerLookup CreateLookup(HttpClient client) =>
        new(new FantasyPremierLeagueClient(client, new FantasyPremierLeagueOptions(), NullLogger<FantasyPremierLeagueClient>.Instance),
            new FixedTimeProvider(), NullLogger<FplPlayerLookup>.Instance);

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class ModelClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class ModelHandler(params string[] responses) : HttpMessageHandler
    {
        public List<JsonElement> Requests { get; } = [];

        public HttpStatusCode StatusCode { get; init; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.RequestUri!.AbsoluteUri.Should().Be("https://opencode.ai/inference/go/openai/v1/chat/completions");
            request.Headers.Authorization!.Scheme.Should().Be("Bearer");
            request.Headers.Authorization.Parameter.Should().Be("test-opencode-go-key");
            request.Headers.UserAgent.ToString().Should().Be("MandarinBotNet/1.0");
            request.Headers.GetValues("x-opencode-session").Should().Equal(SessionId.ToString("N"));
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Requests.Add(json.RootElement.Clone());
            var response = JsonResponse(responses[Requests.Count - 1]);
            response.StatusCode = StatusCode;
            return response;
        }
    }

    private sealed class FplHandler(bool fail = false) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            Requests.Add(path);
            if (fail)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }

            return Task.FromResult(path switch
            {
                "/api/bootstrap-static/" => JsonResponse("""
                    {"events":[{"id":11,"deadline_time_epoch":10},{"id":12,"deadline_time_epoch":1000}],
                     "elements":[{"id":426,"team":1,"web_name":"B.Fernandes","first_name":"Bruno","second_name":"Borges Fernandes","form":"5.6","status":"a"},
                                 {"id":525,"team":2,"web_name":"Fernandes","first_name":"Mateus","second_name":"Fernandes","form":"4.2","status":"a"},
                                 {"id":452,"team":1,"web_name":"Bruno G.","first_name":"Bruno","second_name":"Guimarães Rodriguez Moura"},
                                 {"id":27,"team":1,"web_name":"G.Jesus","first_name":"Gabriel","second_name":"Fernando de Jesus"}],
                     "teams":[{"id":1,"name":"Man Utd"},{"id":2,"name":"Everton"}]}
                    """),
                "/api/fixtures/?event=12" => JsonResponse("""
                    [{"id":120,"event":12,"team_h":1,"team_a":2,"team_h_difficulty":2}]
                    """),
                _ => throw new InvalidOperationException($"Unexpected FPL request {path}.")
            });
        }
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(100);
    }
}
