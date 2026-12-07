using System.Globalization;
using AwesomeAssertions;
using DiscordBot.Chat;
using NUnit.Framework;

namespace DiscordBot.Tests.Chat;

[TestFixture]
public sealed class ChatConversationHistoryTests
{
    [Test]
    public void Get_InterleavedReplies_KeepsEachPersonAndChannelSeparate()
    {
        // Arrange
        var history = new ChatConversationHistory();
        var now = DateTimeOffset.UnixEpoch;
        var firstKey = (10UL, 1UL);
        var secondKey = (10UL, 2UL);
        var otherChannelKey = (20UL, 1UL);
        var first = history.Get(firstKey, now);
        history.Remember(firstKey, first, new("Bruno", []), now);
        history.Remember(secondKey, history.Get(secondKey, now), new("Haaland", []), now);
        history.Remember(otherChannelKey, history.Get(otherChannelKey, now), new("Salah", []), now);

        // Act
        var one = history.Get(firstKey, now);
        var two = history.Get(secondKey, now);
        var otherChannel = history.Get(otherChannelKey, now);

        // Assert
        one.SessionId.Should().Be(first.SessionId);
        new[] { one.SessionId, two.SessionId, otherChannel.SessionId }.Should().OnlyHaveUniqueItems();
        one.Exchanges.Select(reply => reply.Text).Should().Equal("Bruno");
        two.Exchanges.Select(reply => reply.Text).Should().Equal("Haaland");
        otherChannel.Exchanges.Select(reply => reply.Text).Should().Equal("Salah");
    }

    [Test]
    public void Get_AfterManyReplies_KeepsTheNewestTwelveInOrder()
    {
        // Arrange
        var history = new ChatConversationHistory();
        var now = DateTimeOffset.UnixEpoch;
        var key = (10UL, 1UL);
        var replies = Enumerable.Range(1, 14).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray();
        var originalSession = history.Get(key, now);
        history.Remember(key, originalSession, new(replies[0], []), now);
        foreach (var reply in replies.Skip(1))
        {
            history.Remember(key, history.Get(key, now), new(reply, []), now);
        }

        // Act
        var conversation = history.Get(key, now);

        // Assert
        conversation.SessionId.Should().Be(originalSession.SessionId);
        conversation.Exchanges.Select(reply => reply.Text).Should().Equal(replies.Skip(2));
    }

    [TestCase(44, true)]
    [TestCase(45, false)]
    public void Get_AfterInactivity_ExpiresFromMostRecentReply(int idleMinutes, bool retainsHistory)
    {
        // Arrange
        var history = new ChatConversationHistory();
        var now = DateTimeOffset.UnixEpoch;
        var key = (10UL, 1UL);
        var first = history.Get(key, now);
        history.Remember(key, first, new("First reply", []), now);
        var next = now.AddMinutes(40);
        history.Remember(key, history.Get(key, next), new("Second reply", []), next);

        // Act
        var conversation = history.Get(key, next.AddMinutes(idleMinutes));

        // Assert
        (conversation.SessionId == first.SessionId).Should().Be(retainsHistory);
        var expected = retainsHistory ? new[] { "First reply", "Second reply" } : [];
        conversation.Exchanges.Select(reply => reply.Text).Should().Equal(expected);
    }
}
