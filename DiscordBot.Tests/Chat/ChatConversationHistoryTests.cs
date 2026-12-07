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
        history.Remember(firstKey, first, 101, new("Bruno", []), now);
        history.Remember(secondKey, history.Get(secondKey, now), 102, new("Haaland", []), now);
        history.Remember(otherChannelKey, history.Get(otherChannelKey, now), 103, new("Salah", []), now);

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

    [TestCase(false)]
    [TestCase(true)]
    public void Get_AfterManyReplies_KeepsTheNewestTwelveInOrder(bool shared)
    {
        // Arrange
        var history = new ChatConversationHistory();
        var now = DateTimeOffset.UnixEpoch;
        var key = (10UL, 1UL);
        var replies = Enumerable.Range(1, 14).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray();
        const ulong firstReplyId = 101;
        ulong? referencedReplyId = shared ? firstReplyId : null;
        history.Remember(key, history.Get(key, now), firstReplyId, new(replies[0], []), now);
        var originalSession = history.Get(key, now, referencedReplyId);
        for (var index = 1; index < replies.Length; index++)
        {
            history.Remember(key, history.Get(key, now, referencedReplyId), firstReplyId + (ulong)index, new(replies[index], []), now);
        }

        // Act
        var conversation = history.Get(key, now, referencedReplyId);

        // Assert
        conversation.SessionId.Should().Be(originalSession.SessionId);
        conversation.Exchanges.Select(reply => reply.Text).Should().Equal(replies.Skip(2));
    }

    [TestCase(false, 44, true)]
    [TestCase(false, 45, false)]
    [TestCase(true, 44, true)]
    [TestCase(true, 45, false)]
    public void Get_AfterInactivity_ExpiresFromMostRecentReply(bool shared, int idleMinutes, bool retainsHistory)
    {
        // Arrange
        var history = new ChatConversationHistory();
        var now = DateTimeOffset.UnixEpoch;
        var key = (10UL, 1UL);
        const ulong firstReplyId = 101;
        const ulong secondReplyId = 102;
        ulong? referencedReplyId = shared ? firstReplyId : null;
        history.Remember(key, history.Get(key, now), firstReplyId, new("First reply", []), now);
        var first = history.Get(key, now, referencedReplyId);
        var next = now.AddMinutes(40);
        history.Remember(key, history.Get(key, next, referencedReplyId), secondReplyId, new("Second reply", []), next);

        // Act
        var conversation = history.Get(key, next.AddMinutes(idleMinutes), referencedReplyId);

        // Assert
        (conversation.SessionId == first.SessionId).Should().Be(retainsHistory);
        var expected = retainsHistory ? new[] { "First reply", "Second reply" } : [];
        conversation.Exchanges.Select(reply => reply.Text).Should().Equal(expected);
    }

    [Test]
    public void Get_RepliesFromDifferentAuthors_ShareHistoryThroughBothBotAnswers()
    {
        // Arrange
        var history = new ChatConversationHistory();
        var now = DateTimeOffset.UnixEpoch;
        var alice = (10UL, 1UL);
        var bob = (10UL, 2UL);
        history.Remember(alice, history.Get(alice, now), 101, new("Captain Bruno", []), now);
        var bobFollowUp = history.Get(bob, now, referencedReplyId: 101);
        var historyBeforeBob = bobFollowUp.Exchanges;
        history.Remember(bob, bobFollowUp, 102, new("Bruno plays Everton", []), now);

        // Act
        var followUpToFirst = history.Get(alice, now, referencedReplyId: 101);
        var followUpToSecond = history.Get(alice, now, referencedReplyId: 102);

        // Assert
        historyBeforeBob.Select(reply => reply.Text).Should().Equal("Captain Bruno");
        followUpToFirst.SessionId.Should().Be(bobFollowUp.SessionId);
        followUpToSecond.SessionId.Should().Be(bobFollowUp.SessionId);
        followUpToSecond.Exchanges.Select(reply => reply.Text).Should().Equal("Captain Bruno", "Bruno plays Everton");
    }

    [Test]
    public void Get_StandaloneMessagesAndOtherReplyChains_KeepTheirOwnHistory()
    {
        // Arrange
        var history = new ChatConversationHistory();
        var now = DateTimeOffset.UnixEpoch;
        var alice = (10UL, 1UL);
        var bob = (10UL, 2UL);
        var aliceInAnotherChannel = (20UL, 1UL);
        history.Remember(alice, history.Get(alice, now), 101, new("Captain Bruno", []), now);
        history.Remember(alice, history.Get(alice, now), 102, new("Bench Salah", []), now);
        history.Remember(bob, history.Get(bob, now, referencedReplyId: 102), 103, new("Start Saka", []), now);

        // Act
        var alicePersonal = history.Get(alice, now);
        var bobPersonal = history.Get(bob, now);
        var brunoChain = history.Get(bob, now, referencedReplyId: 101);
        var salahChain = history.Get(bob, now, referencedReplyId: 102);
        var crossChannel = history.Get(aliceInAnotherChannel, now, referencedReplyId: 102);

        // Assert
        alicePersonal.Exchanges.Select(reply => reply.Text).Should().Equal("Captain Bruno", "Bench Salah");
        bobPersonal.Exchanges.Should().BeEmpty();
        brunoChain.Exchanges.Select(reply => reply.Text).Should().Equal("Captain Bruno");
        salahChain.Exchanges.Select(reply => reply.Text).Should().Equal("Bench Salah", "Start Saka");
        crossChannel.Exchanges.Should().BeEmpty();
    }
}
