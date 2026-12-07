namespace DiscordBot.Chat;

internal sealed class ChatConversationHistory
{
    private static readonly TimeSpan InactivityWindow = TimeSpan.FromMinutes(45);
    private readonly Dictionary<(ulong ChannelId, ulong AuthorId), ChatConversation> _personalConversations = [];
    private readonly Dictionary<(ulong ChannelId, ulong MessageId), ChatConversation> _conversationsByReply = [];

    public ChatConversation Get((ulong ChannelId, ulong AuthorId) key, DateTimeOffset now, ulong? referencedReplyId = null)
    {
        RemoveExpired(_personalConversations, now);
        RemoveExpired(_conversationsByReply, now);

        if (referencedReplyId is { } replyId && _conversationsByReply.TryGetValue((key.ChannelId, replyId), out var shared))
        {
            return shared;
        }

        return _personalConversations.TryGetValue(key, out var personal) ? personal : new(now);
    }

    public void Remember(
        (ulong ChannelId, ulong AuthorId) key,
        ChatConversation conversation,
        ulong replyId,
        ChatReply reply,
        DateTimeOffset now)
    {
        if (!conversation.IsShared)
        {
            conversation.Add(reply, now);
            _personalConversations[key] = conversation;
            conversation = new(now, isShared: true);
        }

        conversation.Add(reply, now);
        _conversationsByReply[(key.ChannelId, replyId)] = conversation;
    }

    private static void RemoveExpired<TKey>(Dictionary<TKey, ChatConversation> conversations, DateTimeOffset now) where TKey : notnull
    {
        foreach (var expired in conversations
                     .Where(entry => now - entry.Value.LastReplyAt >= InactivityWindow)
                     .Select(entry => entry.Key)
                     .ToArray())
        {
            conversations.Remove(expired);
        }
    }
}

internal sealed class ChatConversation(DateTimeOffset now, bool isShared = false)
{
    private const int MaxExchanges = 12;

    public Guid SessionId { get; } = Guid.NewGuid();
    public bool IsShared { get; } = isShared;
    public DateTimeOffset LastReplyAt { get; private set; } = now;
    public IReadOnlyList<ChatReply> Exchanges { get; private set; } = [];

    public void Add(ChatReply reply, DateTimeOffset repliedAt)
    {
        Exchanges = [.. Exchanges.TakeLast(MaxExchanges - 1), reply];
        LastReplyAt = repliedAt;
    }
}
