using AwesomeAssertions;
using DiscordBot.Jobs;
using MandarinBotNet.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using Quartz;

namespace DiscordBot.Tests.Chat;

[TestFixture]
public sealed class FplChatSchedulingTests
{
    [Test]
    public void AddMandarinBotScheduling_ChatEnabled_RegistersNonConcurrentRepeatingRefresh()
    {
        // Arrange
        var interval = TimeSpan.FromMinutes(15);
        using var provider = CreateProvider(new DiscordChatOptions { Enabled = true, FplRefreshInterval = interval });

        // Act
        var quartz = provider.GetRequiredService<IOptions<QuartzOptions>>().Value;

        // Assert
        var job = quartz.JobDetails.Should().ContainSingle(detail => detail.JobType == typeof(FplChatRefreshJob)).Subject;
        job.ConcurrentExecutionDisallowed.Should().BeTrue();
        var trigger = quartz.Triggers.Should().ContainSingle(item => item.JobKey.Equals(job.Key)).Subject;
        var refresh = trigger.Should().BeAssignableTo<ISimpleTrigger>().Subject;
        refresh.RepeatInterval.Should().Be(interval);
        refresh.GetFireTimeAfter(refresh.StartTimeUtc).Should().Be(refresh.StartTimeUtc + interval);
    }

    [Test]
    public void AddMandarinBotScheduling_ChatDisabled_DoesNotRegisterRefresh()
    {
        // Arrange
        using var provider = CreateProvider(new DiscordChatOptions());

        // Act
        var quartz = provider.GetRequiredService<IOptions<QuartzOptions>>().Value;

        // Assert
        quartz.JobDetails.Should().NotContain(detail => detail.JobType == typeof(FplChatRefreshJob));
    }

    private static ServiceProvider CreateProvider(DiscordChatOptions chat)
    {
        var options = new MandarinBotOptions { Chat = chat, Schedules = new JobSchedulesOptions { TimeZoneId = "Europe/Riga" } };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Options.Create(options));
        services.AddMandarinBotScheduling();
        return services.BuildServiceProvider();
    }
}
