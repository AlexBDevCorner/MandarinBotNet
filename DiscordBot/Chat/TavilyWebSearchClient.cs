using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Chat;

public sealed class TavilyWebSearchClient(
    IHttpClientFactory httpClientFactory,
    DiscordChatOptions options,
    ILogger<TavilyWebSearchClient> logger)
{
    public const string HttpClientName = "TavilyWebSearch";
    private const int MaxResults = 4;
    private static readonly Uri SearchEndpoint = new("https://api.tavily.com/search");

    internal bool Enabled => !string.IsNullOrEmpty(options.TavilyApiKey);

    internal async Task<WebSearchResult> SearchAsync(string query, CancellationToken cancellationToken)
    {
        using var client = httpClientFactory.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Post, SearchEndpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.TavilyApiKey);
        request.Content = JsonContent.Create(new
        {
            query,
            max_results = MaxResults,
            search_depth = "basic",
            include_published_date = true
        });

        try
        {
            using var response = await client.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            var search = await response.Content.ReadFromJsonAsync<WebSearchResult>(cancellationToken);
            if (search?.Results is not { } results)
            {
                logger.LogWarning("Tavily web search returned a response without results.");
                return new([], "Web search returned an invalid response.");
            }

            var hits = results
                .Where(hit => hit is { Url.Length: > 0 and <= 2048 } &&
                    Uri.TryCreate(hit.Url, UriKind.Absolute, out var url) &&
                    url.Scheme is "http" or "https")
                .Take(MaxResults)
                .Select(hit => hit.Content is { Length: > 700 } content ? hit with { Content = content[..700] } : hit)
                .ToArray();
            return new(hits);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Tavily web search timed out.");
            return new([], "Web search timed out.");
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning("Tavily web search failed with status {StatusCode} and error {HttpError}.",
                exception.StatusCode, exception.HttpRequestError);
            return new([], "Web search is temporarily unavailable.");
        }
        catch (JsonException)
        {
            logger.LogWarning("Tavily web search returned invalid JSON.");
            return new([], "Web search returned an invalid response.");
        }
    }

    internal sealed record WebSearchResult(WebSearchHit[] Results, string? Error = null);

    internal sealed record WebSearchHit(
        string? Title,
        string? Url,
        string? Content,
        [property: JsonPropertyName("published_date")] string? PublishedDate);
}
