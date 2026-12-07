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
        {"choices":[{"message":{"role":"assistant","content":null,"tool_calls":[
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
    public async Task ReplyAsync_IndirectCaptaincyQuestion_FeedsFplFactsToOpenCodeGo()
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
        var reply = await chat.ReplyAsync(BrunoMessage, addressedToBot: false, SessionId, previous: null, CancellationToken.None);

        // Assert
        reply.Should().Be("Я бы рискнул с Бруно: домашний матч против Эвертона.");
        fplHandler.Requests.Should().Equal("/api/bootstrap-static/", "/api/fixtures/?event=12");
        model.Requests.Should().HaveCount(2);
        var firstRequest = model.Requests[0];
        firstRequest.GetProperty("model").GetString().Should().Be("deepseek-v4.1-flash");
        firstRequest.GetProperty("thinking").GetProperty("type").GetString().Should().Be("disabled");
        firstRequest.GetProperty("messages")[1].GetProperty("content").GetString().Should().Be(BrunoMessage);
        var finalRequest = model.Requests[1];
        finalRequest.GetProperty("tool_choice").GetString().Should().Be("none");
        var toolMessage = finalRequest.GetProperty("messages")[3];
        toolMessage.GetProperty("tool_call_id").GetString().Should().Be("call_1");
        using var facts = JsonDocument.Parse(toolMessage.GetProperty("content").GetString()!);
        var player = facts.RootElement.GetProperty("player");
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
        var reply = await chat.ReplyAsync("Привет, бот", addressed, SessionId, previous: null, CancellationToken.None);

        // Assert
        reply.Should().Be(expected);
        fplHandler.Requests.Should().BeEmpty();
        model.Requests.Should().ContainSingle();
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
        var reply = await chat.ReplyAsync(BrunoMessage, addressedToBot: false, SessionId, previous: null, CancellationToken.None);

        // Assert
        reply.Should().StartWith("Не смог проверить календарь.");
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
        Func<Task> respond = () => chat.ReplyAsync("Привет, бот", addressedToBot: true, SessionId, previous: null, CancellationToken.None);

        // Assert
        var error = await respond.Should().ThrowAsync<HttpRequestException>();
        error.Which.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        model.Requests.Should().ContainSingle();
        fplHandler.Requests.Should().BeEmpty();
    }

    private static OpenCodeGoChatClient CreateChat(HttpMessageHandler handler, IFplPlayerLookup lookup) =>
        new(new ModelClientFactory(handler), new DiscordChatOptions { OpenCodeGoApiKey = "test-opencode-go-key" }, lookup);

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
                     "elements":[{"id":10,"team":1,"web_name":"B.Fernandes","first_name":"Bruno Miguel","second_name":"Fernandes","form":"5.6","status":"a"}],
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
