using System.Text.RegularExpressions;
using System.Threading.Channels;
using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Chat;

public sealed partial class DiscordChatHostedService(
    DiscordSocketClient discordClient,
    DiscordChatOptions options,
    OpenCodeGoChatClient chatClient,
    TimeProvider timeProvider,
    ILogger<DiscordChatHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan ChannelCooldown = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan FollowUpWindow = TimeSpan.FromMinutes(5);
    private readonly Dictionary<ulong, DateTimeOffset> _lastAttempt = [];
    private readonly Dictionary<ulong, Conversation> _conversations = [];
    private readonly Channel<IncomingMessage> _queue = Channel.CreateBounded<IncomingMessage>(8);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Enabled)
        {
            return;
        }

        discordClient.MessageReceived += OnMessageReceivedAsync;
        try
        {
            await foreach (var incoming in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                await ReplyAsync(incoming, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            discordClient.MessageReceived -= OnMessageReceivedAsync;
        }
    }

    private Task OnMessageReceivedAsync(SocketMessage message)
    {
        if (message is not SocketUserMessage userMessage ||
            message.Source != MessageSource.User || message.Author.IsBot ||
            message.Channel is not SocketGuildChannel || !options.ChannelIds.Contains(message.Channel.Id) ||
            discordClient.CurrentUser is not { } bot)
        {
            return Task.CompletedTask;
        }

        var addressed = userMessage.ReferencedMessage?.Author.Id == bot.Id ||
            message.MentionedUsers.Any(user => user.Id == bot.Id);
        var text = message.Content
            .Replace(bot.Mention, string.Empty, StringComparison.Ordinal)
            .Replace(FormattableString.Invariant($"<@!{bot.Id}>"), string.Empty, StringComparison.Ordinal)
            .Trim();
        if (ShouldConsiderReply(text, addressed))
        {
            _queue.Writer.TryWrite(new(userMessage, text, addressed));
        }

        return Task.CompletedTask;
    }

    internal static bool ShouldConsiderReply(string text, bool addressedToBot) =>
        !string.IsNullOrWhiteSpace(text) && (addressedToBot || BotReference().IsMatch(text));

    private async Task ReplyAsync(IncomingMessage incoming, CancellationToken cancellationToken)
    {
        var message = incoming.Message;
        var channelId = message.Channel.Id;
        var now = timeProvider.GetUtcNow();
        if (now - message.Timestamp > TimeSpan.FromSeconds(45) ||
            (_lastAttempt.TryGetValue(channelId, out var lastAttempt) && now - lastAttempt < ChannelCooldown))
        {
            return;
        }

        _lastAttempt[channelId] = now;
        var previous = _conversations.TryGetValue(channelId, out var conversation) &&
            conversation.AuthorId == message.Author.Id && now - conversation.RepliedAt <= FollowUpWindow
            ? conversation
            : null;
        var sessionId = previous?.SessionId ?? Guid.NewGuid();

        string? reply;
        try
        {
            reply = await chatClient.ReplyAsync(incoming.Text, incoming.Addressed, sessionId, previous?.Exchange, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Discord chat could not generate a reply in channel {ChannelId}.", channelId);
            reply = incoming.Addressed ? "Не получилось ответить. Попробуй ещё раз чуть позже." : null;
            if (reply is not null)
            {
                await SendReplyAsync(message, reply, cancellationToken);
            }

            return;
        }

        if (reply is not null && await SendReplyAsync(message, reply, cancellationToken))
        {
            _conversations[channelId] = new(message.Author.Id, timeProvider.GetUtcNow(), sessionId, new(incoming.Text, reply));
        }
    }

    private async Task<bool> SendReplyAsync(SocketUserMessage message, string reply, CancellationToken cancellationToken)
    {
        try
        {
            await message.ReplyAsync(reply, allowedMentions: AllowedMentions.None,
                options: new RequestOptions { CancelToken = cancellationToken });
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Discord chat could not send a reply in channel {ChannelId}.", message.Channel.Id);
            return false;
        }
    }

    [GeneratedRegex(@"\b(?:mandarinbot(?:net)?|bot|мандаринбот|бот(?:а|у|ом|е)?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, matchTimeoutMilliseconds: 100)]
    private static partial Regex BotReference();

    private sealed record IncomingMessage(SocketUserMessage Message, string Text, bool Addressed);

    private sealed record Conversation(ulong AuthorId, DateTimeOffset RepliedAt, Guid SessionId, ChatExchange Exchange);
}
