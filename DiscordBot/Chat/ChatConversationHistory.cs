namespace DiscordBot.Chat;

internal sealed class ChatConversationHistory
{
    private const int MaxExchanges = 12;
    private static readonly TimeSpan InactivityWindow = TimeSpan.FromMinutes(45);
    private readonly Dictionary<(ulong ChannelId, ulong AuthorId), ChatConversation> _conversations = [];

    public ChatConversation Get((ulong ChannelId, ulong AuthorId) key, DateTimeOffset now)
    {
        foreach (var expired in _conversations
                     .Where(entry => now - entry.Value.LastReplyAt >= InactivityWindow)
                     .Select(entry => entry.Key)
                     .ToArray())
        {
            _conversations.Remove(expired);
        }

        return _conversations.TryGetValue(key, out var previous) ? previous : new(Guid.NewGuid(), now, []);
    }

    public void Remember(
        (ulong ChannelId, ulong AuthorId) key,
        ChatConversation previous,
        ChatReply reply,
        DateTimeOffset now)
    {
        _conversations[key] = new(previous.SessionId, now, [.. previous.Exchanges.TakeLast(MaxExchanges - 1), reply]);
    }
}

internal sealed record ChatConversation(Guid SessionId, DateTimeOffset LastReplyAt, IReadOnlyList<ChatReply> Exchanges);
