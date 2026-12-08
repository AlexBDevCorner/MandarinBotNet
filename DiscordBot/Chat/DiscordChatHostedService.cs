using System.Text;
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
    private const int MaxDiscordReplyLength = 2000;
    private static readonly TimeSpan ChannelCooldown = TimeSpan.FromSeconds(5);
    private readonly Dictionary<ulong, DateTimeOffset> _lastAttempt = [];
    private readonly ChatConversationHistory _history = new();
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

        var referencedMessage = userMessage.ReferencedMessage;
        var referencedReplyId = userMessage.Type == MessageType.Reply &&
            (referencedMessage is null || referencedMessage.Author.Id == bot.Id) &&
            userMessage.Reference?.MessageId is { IsSpecified: true } target ? target.Value : (ulong?)null;
        var addressed = referencedMessage?.Author.Id == bot.Id ||
            message.MentionedUsers.Any(user => user.Id == bot.Id);
        var text = message.Content
            .Replace(bot.Mention, string.Empty, StringComparison.Ordinal)
            .Replace(FormattableString.Invariant($"<@!{bot.Id}>"), string.Empty, StringComparison.Ordinal)
            .Trim();
        if (ShouldConsiderReply(text, addressed || referencedReplyId.HasValue))
        {
            _queue.Writer.TryWrite(new(userMessage, text, addressed, referencedReplyId));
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

        var key = (channelId, message.Author.Id);
        var conversation = _history.Get(key, now, incoming.ReferencedReplyId);
        var addressed = incoming.Addressed || conversation.IsShared;
        if (!ShouldConsiderReply(incoming.Text, addressed))
        {
            return;
        }

        _lastAttempt[channelId] = now;
        ChatReply? reply;
        try
        {
            reply = await chatClient.ReplyAsync(incoming.Text, addressed, conversation.SessionId,
                conversation.Exchanges, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Discord chat could not generate a reply in channel {ChannelId}.", channelId);
            if (addressed)
            {
                await SendReplyAsync(message, "Не получилось ответить. Попробуй ещё раз чуть позже.", cancellationToken);
            }

            return;
        }

        if (reply is not null && await SendReplyAsync(message, reply.Text, cancellationToken) is { } replyId)
        {
            _history.Remember(key, conversation, replyId, reply, timeProvider.GetUtcNow());
        }
    }

    private async Task<ulong?> SendReplyAsync(SocketUserMessage message, string reply, CancellationToken cancellationToken)
    {
        try
        {
            var request = new RequestOptions { CancelToken = cancellationToken };
            if (reply.Length > MaxDiscordReplyLength)
            {
                using var attachment = new MemoryStream(Encoding.UTF8.GetBytes(reply), writable: false);
                var caption = reply.Split('\n', 3)[0];
                var uploaded = await message.Channel.SendFileAsync(attachment, "fpl-results.txt", caption,
                    allowedMentions: AllowedMentions.None, options: request,
                    messageReference: new MessageReference(message.Id, message.Channel.Id));
                return uploaded.Id;
            }

            var sent = await message.ReplyAsync(reply, allowedMentions: AllowedMentions.None, options: request);
            return sent.Id;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Discord chat could not send a reply in channel {ChannelId}.", message.Channel.Id);
            return null;
        }
    }

    [GeneratedRegex(@"\b(?:mandarinbot(?:net)?|bot|мандаринбот|бот(?:а|у|ом|е)?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, matchTimeoutMilliseconds: 100)]
    private static partial Regex BotReference();

    private sealed record IncomingMessage(SocketUserMessage Message, string Text, bool Addressed, ulong? ReferencedReplyId);
}
