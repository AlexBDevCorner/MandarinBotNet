using AwesomeAssertions;
using DiscordBot.Commands;
using DiscordBot.Notifications;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NUnit.Framework;

namespace DiscordBot.Tests;

[TestFixture]
public sealed class MandarinBotOptionsTests
{
    [Test]
    public void Defaults_NoExplicitConfiguration_CannotScheduleOrBroadcast()
    {
        // Arrange
        var options = new MandarinBotOptions();

        // Act
        var hasEnabledJobs = options.Schedules.HasEnabledJobs;

        // Assert
        hasEnabledJobs.Should().BeFalse();
        options.Notifications.Targets.Should().BeEmpty();
        options.Discord.Commands.RegistrationMode.Should()
            .Be(DiscordCommandRegistrationMode.Disabled);
        options.WelcomeMessages.Enabled.Should().BeFalse();
        options.Chat.Enabled.Should().BeFalse();
        options.Chat.TavilyApiKey.Should().BeEmpty();
        options.Chat.ReasoningEffort.Should().Be(ChatReasoningEffort.Low);
        options.Chat.FplRefreshInterval.Should().Be(TimeSpan.FromMinutes(15));
        options.Chat.FplMaxDataAge.Should().Be(TimeSpan.FromMinutes(30));
        new NotificationTargetOptions().MentionEveryone.Should().BeFalse();
        options.Schedules.FplGameweekRecap.Enabled.Should().BeFalse();
        options.Schedules.FplLiveInsights.Enabled.Should().BeFalse();
        options.Schedules.FplPriceChanges.Enabled.Should().BeFalse();
        options.Schedules.FplPriceChanges.Cron.Should().Be("0 0 12-22 * * ?");
        options.FantasyPremierLeague.MaxStandingsPages.Should().Be(
            FantasyPremierLeagueOptions.DefaultMaxStandingsPages);
        options.FantasyPremierLeague.RecognitionRuleVersion.Should().Be(
            FantasyPremierLeagueOptions.DefaultRecognitionRuleVersion);
        options.FantasyPremierLeague.TransferCostAchievementThreshold.Should().Be(
            FantasyPremierLeagueOptions.DefaultTransferCostAchievementThreshold);
        options.FantasyPremierLeague.LiveNotificationCooldownMinutes.Should().Be(
            FantasyPremierLeagueOptions.DefaultLiveNotificationCooldownMinutes);
        options.FantasyPremierLeague.SignificantLiveRankChange.Should().Be(
            FantasyPremierLeagueOptions.DefaultSignificantLiveRankChange);
        options.FantasyPremierLeague.AutomaticSubstitutionHighlightPoints.Should().Be(
            FantasyPremierLeagueOptions.DefaultAutomaticSubstitutionHighlightPoints);
    }

    [Test]
    public void Validate_WebSearchKeyWithWhitespace_ReturnsActionablePath()
    {
        // Arrange
        var options = new MandarinBotOptions
        {
            Discord = new DiscordOptions { Token = "test-token" },
            Chat = new DiscordChatOptions
            {
                Enabled = true,
                OpenCodeGoApiKey = "test-api-key",
                ChannelIds = [42UL],
                TavilyApiKey = "invalid key"
            }
        };
        var validator = new MandarinBotOptionsValidator(requireOperationalConfiguration: false);

        // Act
        var result = validator.Validate(null, options);

        // Assert
        result.Failures.Should().Contain(failure => failure.Contains("Bot:Chat:TavilyApiKey"));
    }

    [TestCase("", 42UL, ChatReasoningEffort.Low, "Bot:Chat:OpenCodeGoApiKey")]
    [TestCase("test-api-key", 0UL, ChatReasoningEffort.Low, "Bot:Chat:ChannelIds")]
    [TestCase("test-api-key", 42UL, (ChatReasoningEffort)99, "Bot:Chat:ReasoningEffort")]
    public void Validate_EnabledChatWithInvalidSetting_ReturnsActionablePath(
        string apiKey, ulong channelId, ChatReasoningEffort effort, string expectedPath)
    {
        // Arrange
        var options = new MandarinBotOptions
        {
            Discord = new DiscordOptions { Token = "test-token" },
            Chat = new DiscordChatOptions
            {
                Enabled = true,
                OpenCodeGoApiKey = apiKey,
                ChannelIds = [channelId],
                ReasoningEffort = effort
            }
        };
        var validator = new MandarinBotOptionsValidator(requireOperationalConfiguration: false);

        // Act
        var result = validator.Validate(null, options);

        // Assert
        result.Failures.Should().Contain(failure => failure.Contains(expectedPath));
    }

    [TestCase(0, 30)]
    [TestCase(31, 30)]
    public void Validate_ChatRefreshIntervalOutsideFreshnessWindow_ReturnsActionablePath(int refreshMinutes, int maxAgeMinutes)
    {
        // Arrange
        var options = new MandarinBotOptions
        {
            Discord = new DiscordOptions { Token = "test-token" },
            Chat = new DiscordChatOptions
            {
                Enabled = true,
                OpenCodeGoApiKey = "test-api-key",
                ChannelIds = [42UL],
                FplRefreshInterval = TimeSpan.FromMinutes(refreshMinutes),
                FplMaxDataAge = TimeSpan.FromMinutes(maxAgeMinutes)
            }
        };
        var validator = new MandarinBotOptionsValidator(requireOperationalConfiguration: false);

        // Act
        var result = validator.Validate(null, options);

        // Assert
        result.Failures.Should().Contain(failure => failure.Contains("Bot:Chat:FplRefreshInterval"));
    }

    [Test]
    public async Task ValidateOnStart_MissingProductionConfiguration_FailsWithActionablePaths()
    {
        // Arrange
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Environment.EnvironmentName = Environments.Production;
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Bot:Schedules:TimeZoneId"] = "Europe/Riga",
            ["Bot:Schedules:PremierLeagueNotifications:Cron"] = "0 0 * * * ?",
            ["Bot:Schedules:UclFantasyNotifications:Cron"] = "0 0 * * * ?",
            ["Bot:Schedules:ClassicStandings:Cron"] = "0 0 17 * * ?",
            ["Bot:Schedules:HeadToHeadStandings:Cron"] = "0 0 17 * * ?",
            ["Bot:Schedules:BenchWarmingLeague:Cron"] = "0 0 18 * * ?",
            ["Bot:Schedules:FplStatisticsCollection:Cron"] = "0 0 19 * * ?",
            ["Bot:Schedules:FplGameweekRecap:Cron"] = "0 0 20 * * ?",
            ["Bot:Schedules:FplLiveInsights:Cron"] = "0 0/15 * * * ?"
        });
        builder.Services.AddMandarinBotConfiguration(
            builder.Configuration,
            builder.Environment);
        using var host = builder.Build();

        // Act
        Func<Task> start = () => host.StartAsync();

        // Assert
        var exception = await start.Should().ThrowAsync<OptionsValidationException>();
        exception.Which.Failures.Should().Contain(failure =>
            failure.Contains("Bot:Discord:Token"));
        exception.Which.Failures.Should().Contain(failure =>
            failure.Contains("enable at least one job"));
    }

    [Test]
    public void Validate_EnabledClassicJobWithoutLeagueOrTarget_ReturnsBothFailures()
    {
        // Arrange
        var options = CreateValidOptions(
            leagueOptions: new FantasyPremierLeagueOptions(),
            schedules: new JobSchedulesOptions
            {
                TimeZoneId = "Europe/Riga",
                PremierLeagueNotifications = ValidSchedule(enabled: false, "0 0 * * * ?"),
                UclFantasyNotifications = ValidSchedule(enabled: false, "0 0 * * * ?"),
                ClassicStandings = ValidSchedule(enabled: true, "0 0 17 * * ?"),
                HeadToHeadStandings = ValidSchedule(enabled: false, "0 0 17 * * ?"),
                BenchWarmingLeague = ValidSchedule(enabled: false, "0 0 18 * * ?"),
                FplStatisticsCollection = ValidSchedule(enabled: false, "0 0 19 * * ?"),
                FplGameweekRecap = ValidSchedule(enabled: false, "0 0 20 * * ?"),
                FplLiveInsights = ValidSchedule(enabled: false, "0 0/15 * * * ?"),
                FplPriceChanges = ValidSchedule(enabled: false, "0 0 12-22 * * ?")
            },
            targets: []);
        var validator = new MandarinBotOptionsValidator(
            requireOperationalConfiguration: true);

        // Act
        var result = validator.Validate(null, options);

        // Assert
        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(failure =>
            failure.Contains("ClassicLeagueId"));
        result.Failures.Should().Contain(failure =>
            failure.Contains("Targets"));
    }

    [Test]
    public void Validate_EnabledBenchWarmingJobWithoutClassicLeague_ReturnsFailure()
    {
        // Arrange
        var options = CreateValidOptions(
            leagueOptions: new FantasyPremierLeagueOptions
            {
                ClassicLeagueId = 0,
                HeadToHeadLeagueId = 456
            },
            schedules: new JobSchedulesOptions
            {
                TimeZoneId = "Europe/Riga",
                PremierLeagueNotifications = ValidSchedule(enabled: false, "0 0 * * * ?"),
                UclFantasyNotifications = ValidSchedule(enabled: false, "0 0 * * * ?"),
                ClassicStandings = ValidSchedule(enabled: false, "0 0 17 * * ?"),
                HeadToHeadStandings = ValidSchedule(enabled: false, "0 0 17 * * ?"),
                BenchWarmingLeague = ValidSchedule(enabled: true, "0 0 18 * * ?"),
                FplStatisticsCollection = ValidSchedule(enabled: false, "0 0 19 * * ?"),
                FplGameweekRecap = ValidSchedule(enabled: false, "0 0 20 * * ?"),
                FplLiveInsights = ValidSchedule(enabled: false, "0 0/15 * * * ?")
            });
        var validator = new MandarinBotOptionsValidator(
            requireOperationalConfiguration: true);

        // Act
        var result = validator.Validate(null, options);

        // Assert
        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(failure =>
            failure.Contains("bench warming league job is enabled"));
    }

    [Test]
    public void Validate_EnabledGameweekRecapWithoutClassicLeague_ReturnsFailure()
    {
        // Arrange
        var options = CreateValidOptions(
            leagueOptions: new FantasyPremierLeagueOptions
            {
                ClassicLeagueId = 0,
                HeadToHeadLeagueId = 456
            },
            schedules: new JobSchedulesOptions
            {
                TimeZoneId = "Europe/Riga",
                PremierLeagueNotifications = ValidSchedule(enabled: false, "0 0 * * * ?"),
                UclFantasyNotifications = ValidSchedule(enabled: false, "0 0 * * * ?"),
                ClassicStandings = ValidSchedule(enabled: false, "0 0 17 * * ?"),
                HeadToHeadStandings = ValidSchedule(enabled: false, "0 0 17 * * ?"),
                BenchWarmingLeague = ValidSchedule(enabled: false, "0 0 18 * * ?"),
                FplStatisticsCollection = ValidSchedule(enabled: false, "0 0 19 * * ?"),
                FplGameweekRecap = ValidSchedule(enabled: true, "0 0 20 * * ?"),
                FplLiveInsights = ValidSchedule(enabled: false, "0 0/15 * * * ?")
            });
        var validator = new MandarinBotOptionsValidator(
            requireOperationalConfiguration: true);

        // Act
        var result = validator.Validate(null, options);

        // Assert
        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(failure =>
            failure.Contains("FPL gameweek recap job is enabled"));
    }

    [Test]
    public void Validate_EnabledLiveInsightsWithoutClassicLeague_ReturnsFailure()
    {
        // Arrange
        var options = CreateValidOptions(
            leagueOptions: new FantasyPremierLeagueOptions
            {
                ClassicLeagueId = 0,
                HeadToHeadLeagueId = 456
            },
            schedules: new JobSchedulesOptions
            {
                TimeZoneId = "Europe/Riga",
                PremierLeagueNotifications = ValidSchedule(enabled: false, "0 0 * * * ?"),
                UclFantasyNotifications = ValidSchedule(enabled: false, "0 0 * * * ?"),
                ClassicStandings = ValidSchedule(enabled: false, "0 0 17 * * ?"),
                HeadToHeadStandings = ValidSchedule(enabled: false, "0 0 17 * * ?"),
                BenchWarmingLeague = ValidSchedule(enabled: false, "0 0 18 * * ?"),
                FplStatisticsCollection = ValidSchedule(enabled: false, "0 0 19 * * ?"),
                FplGameweekRecap = ValidSchedule(enabled: false, "0 0 20 * * ?"),
                FplLiveInsights = ValidSchedule(enabled: true, "0 0/15 * * * ?")
            });
        var validator = new MandarinBotOptionsValidator(
            requireOperationalConfiguration: true);

        // Act
        var result = validator.Validate(null, options);

        // Assert
        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(failure =>
            failure.Contains("FPL live insights job is enabled"));
    }

    [Test]
    public void Validate_EnabledPriceChangesWithoutNotificationTarget_ReturnsFailure()
    {
        // Arrange
        var options = CreateValidOptions(
            schedules: new JobSchedulesOptions
            {
                TimeZoneId = "Europe/Riga",
                PremierLeagueNotifications = ValidSchedule(enabled: false, "0 0 * * * ?"),
                UclFantasyNotifications = ValidSchedule(enabled: false, "0 0 * * * ?"),
                ClassicStandings = ValidSchedule(enabled: false, "0 0 17 * * ?"),
                HeadToHeadStandings = ValidSchedule(enabled: false, "0 0 17 * * ?"),
                BenchWarmingLeague = ValidSchedule(enabled: false, "0 0 18 * * ?"),
                FplStatisticsCollection = ValidSchedule(enabled: false, "0 0 19 * * ?"),
                FplGameweekRecap = ValidSchedule(enabled: false, "0 0 20 * * ?"),
                FplLiveInsights = ValidSchedule(enabled: false, "0 0/15 * * * ?"),
                FplPriceChanges = ValidSchedule(enabled: true, "0 0 12-22 * * ?")
            },
            targets: []);
        var validator = new MandarinBotOptionsValidator(
            requireOperationalConfiguration: true);

        // Act
        var result = validator.Validate(null, options);

        // Assert
        result.Failed.Should().BeTrue();
        result.Failures.Should().ContainSingle(failure =>
            failure.Contains("Bot:Notifications:Targets"));
    }

    [Test]
    public void Validate_InvalidLiveInsightThresholds_ReturnsActionableFailures()
    {
        // Arrange
        var options = CreateValidOptions(
            leagueOptions: new FantasyPremierLeagueOptions
            {
                LargeBenchPointsThreshold = 0,
                CaptainSuccessEffectivePointsThreshold = 0,
                CaptainDisasterPointsThreshold = 10,
                CaptainDisasterViceCaptainPointsThreshold = 10,
                TransferCostAchievementThreshold = 0,
                LiveNotificationCooldownMinutes = 0,
                SignificantLiveRankChange = 0,
                AutomaticSubstitutionHighlightPoints = 0
            });
        var validator = new MandarinBotOptionsValidator(
            requireOperationalConfiguration: true);

        // Act
        var result = validator.Validate(null, options);

        // Assert
        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(failure =>
            failure.Contains("LargeBenchPointsThreshold"));
        result.Failures.Should().Contain(failure =>
            failure.Contains("CaptainSuccessEffectivePointsThreshold"));
        result.Failures.Should().Contain(failure =>
            failure.Contains("CaptainDisasterViceCaptainPointsThreshold"));
        result.Failures.Should().Contain(failure =>
            failure.Contains("TransferCostAchievementThreshold"));
        result.Failures.Should().Contain(failure =>
            failure.Contains("LiveNotificationCooldownMinutes"));
        result.Failures.Should().Contain(failure =>
            failure.Contains("SignificantLiveRankChange"));
        result.Failures.Should().Contain(failure =>
            failure.Contains("AutomaticSubstitutionHighlightPoints"));
    }

    [Test]
    public void Validate_MultipleDistinctTargets_ReturnsSuccess()
    {
        // Arrange
        var options = CreateValidOptions(
            targets:
            [
                new NotificationTargetOptions
                {
                    GuildId = 100,
                    ChannelId = 101
                },
                new NotificationTargetOptions
                {
                    GuildId = 200,
                    ChannelId = 201,
                    MentionEveryone = true
                }
            ]);
        var validator = new MandarinBotOptionsValidator(
            requireOperationalConfiguration: true);

        // Act
        var result = validator.Validate(null, options);

        // Assert
        result.Succeeded.Should().BeTrue();
    }

    [Test]
    public void Validate_EnabledHistoricalCollectionWithoutNotificationTarget_ReturnsSuccess()
    {
        // Arrange
        var options = CreateValidOptions(
            schedules: new JobSchedulesOptions
            {
                TimeZoneId = "Europe/Riga",
                PremierLeagueNotifications = ValidSchedule(enabled: false, "0 0 * * * ?"),
                UclFantasyNotifications = ValidSchedule(enabled: false, "0 0 * * * ?"),
                ClassicStandings = ValidSchedule(enabled: false, "0 0 17 * * ?"),
                HeadToHeadStandings = ValidSchedule(enabled: false, "0 0 17 * * ?"),
                BenchWarmingLeague = ValidSchedule(enabled: false, "0 0 18 * * ?"),
                FplStatisticsCollection = ValidSchedule(enabled: true, "0 0 19 * * ?"),
                FplGameweekRecap = ValidSchedule(enabled: false, "0 0 20 * * ?"),
                FplLiveInsights = ValidSchedule(enabled: false, "0 0/15 * * * ?")
            },
            targets: []);
        var validator = new MandarinBotOptionsValidator(
            requireOperationalConfiguration: true);

        // Act
        var result = validator.Validate(null, options);

        // Assert
        result.Succeeded.Should().BeTrue();
        options.Schedules.HasEnabledJobs.Should().BeTrue();
        options.Schedules.HasEnabledNotificationJobs.Should().BeFalse();
    }

    [Test]
    public void Validate_DuplicateGuildAndChannelTarget_ReturnsFailure()
    {
        // Arrange
        var options = CreateValidOptions(
            targets:
            [
                new NotificationTargetOptions { GuildId = 100, ChannelId = 101 },
                new NotificationTargetOptions { GuildId = 100, ChannelId = 101 }
            ]);
        var validator = new MandarinBotOptionsValidator(
            requireOperationalConfiguration: true);

        // Act
        var result = validator.Validate(null, options);

        // Assert
        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(failure => failure.Contains("duplicates"));
    }

    [Test]
    public void Validate_NonPositiveStandingsPageLimit_ReturnsFailure()
    {
        // Arrange
        var options = CreateValidOptions(
            leagueOptions: new FantasyPremierLeagueOptions
            {
                ClassicLeagueId = 123,
                HeadToHeadLeagueId = 456,
                MaxStandingsPages = 0
            });
        var validator = new MandarinBotOptionsValidator(
            requireOperationalConfiguration: true);

        // Act
        var result = validator.Validate(null, options);

        // Assert
        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(failure =>
            failure.Contains("MaxStandingsPages"));
    }

    [Test]
    public void Bind_IndexedEnvironmentStyleTargets_PreservesIndependentSettings()
    {
        // Arrange
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Bot:Notifications:Targets:0:GuildId"] = "100",
                ["Bot:Notifications:Targets:0:ChannelId"] = "101",
                ["Bot:Notifications:Targets:0:MentionEveryone"] = "false",
                ["Bot:Notifications:Targets:1:GuildId"] = "200",
                ["Bot:Notifications:Targets:1:ChannelId"] = "201",
                ["Bot:Notifications:Targets:1:MentionEveryone"] = "true"
            })
            .Build();

        // Act
        var options = configuration
            .GetSection(MandarinBotOptions.SectionName)
            .Get<MandarinBotOptions>();

        // Assert
        options.Should().NotBeNull();
        options!.Notifications.Targets.Should().HaveCount(2);
        options.Notifications.Targets[0].MentionEveryone.Should().BeFalse();
        options.Notifications.Targets[1].Should().BeEquivalentTo(
            new NotificationTargetOptions
            {
                GuildId = 200,
                ChannelId = 201,
                MentionEveryone = true
            });
    }

    [Test]
    public void Defaults_UclStandingsJobDisabledWithQuarterHourCron()
    {
        // Arrange
        var options = new MandarinBotOptions();

        // Assert
        options.Schedules.UclStandings.Enabled.Should().BeFalse();
        options.Schedules.UclStandings.Cron.Should().Be("0 0/15 * * * ?");
        options.UclFantasy.LeagueId.Should().Be(UclFantasyOptions.DefaultLeagueId);
        options.UclFantasy.MaxStandingsPages.Should().Be(
            UclFantasyOptions.DefaultMaxStandingsPages);
        options.UclFantasy.PageSize.Should().Be(UclFantasyOptions.DefaultPageSize);
        options.UclFantasy.OptType.Should().Be(UclFantasyOptions.DefaultOptType);
        options.UclFantasy.PhaseId.Should().Be(UclFantasyOptions.DefaultPhaseId);
        options.UclFantasy.MatchdayId.Should().Be(0);
    }

    [Test]
    public void Validate_EnabledUclStandingsWithoutLeagueOrTarget_ReturnsBothFailures()
    {
        // Arrange
        var options = CreateValidOptions(
            uclFantasy: new UclFantasyOptions { LeagueId = 0 },
            schedules: new JobSchedulesOptions
            {
                TimeZoneId = "Europe/Riga",
                PremierLeagueNotifications = ValidSchedule(enabled: false, "0 0 * * * ?"),
                UclFantasyNotifications = ValidSchedule(enabled: false, "0 0 * * * ?"),
                ClassicStandings = ValidSchedule(enabled: false, "0 0 17 * * ?"),
                HeadToHeadStandings = ValidSchedule(enabled: false, "0 0 17 * * ?"),
                BenchWarmingLeague = ValidSchedule(enabled: false, "0 0 18 * * ?"),
                FplStatisticsCollection = ValidSchedule(enabled: false, "0 0 19 * * ?"),
                FplGameweekRecap = ValidSchedule(enabled: false, "0 0 20 * * ?"),
                FplLiveInsights = ValidSchedule(enabled: false, "0 0/15 * * * ?"),
                FplPriceChanges = ValidSchedule(enabled: false, "0 0 12-22 * * ?"),
                UclStandings = ValidSchedule(enabled: true, "0 0/15 * * * ?")
            },
            targets: []);
        var validator = new MandarinBotOptionsValidator(
            requireOperationalConfiguration: true);

        // Act
        var result = validator.Validate(null, options);

        // Assert
        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(failure =>
            failure.Contains("UclFantasy:LeagueId"));
        result.Failures.Should().Contain(failure =>
            failure.Contains("Targets"));
    }

    [Test]
    public void Validate_InvalidUclFantasyPageBounds_ReturnsFailures()
    {
        // Arrange
        var options = CreateValidOptions(
            uclFantasy: new UclFantasyOptions
            {
                LeagueId = 25247707,
                MaxStandingsPages = 0,
                PageSize = 100,
                OptType = 0,
                PhaseId = 0,
                MatchdayId = -1
            });
        var validator = new MandarinBotOptionsValidator(
            requireOperationalConfiguration: true);

        // Act
        var result = validator.Validate(null, options);

        // Assert
        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(failure =>
            failure.Contains("UclFantasy:MaxStandingsPages"));
        result.Failures.Should().Contain(failure =>
            failure.Contains("UclFantasy:PageSize"));
        result.Failures.Should().Contain(failure =>
            failure.Contains("UclFantasy:OptType"));
        result.Failures.Should().Contain(failure =>
            failure.Contains("UclFantasy:PhaseId"));
        result.Failures.Should().Contain(failure =>
            failure.Contains("UclFantasy:MatchdayId"));
    }

    [Test]
    public void Validate_UclFantasyMaxStandingsPagesAboveMaximum_ReturnsFailure()
    {
        // Arrange: fetch bound must stay reachable from /uclstandings pages.
        var options = CreateValidOptions(
            uclFantasy: new UclFantasyOptions
            {
                LeagueId = 25247707,
                MaxStandingsPages = UclFantasyOptions.MaxMaxStandingsPages + 1,
                PageSize = UclFantasyOptions.MaxPageSize,
                OptType = 1,
                PhaseId = 1,
                MatchdayId = 0
            });
        var validator = new MandarinBotOptionsValidator(
            requireOperationalConfiguration: true);

        // Act
        var result = validator.Validate(null, options);

        // Assert
        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(failure =>
            failure.Contains("UclFantasy:MaxStandingsPages"));
    }

    [Test]
    public void Validate_UclFantasyLargerSupportedFetchBound_ReturnsSuccess()
    {
        // Arrange: MaxStandingsPages=11 with PageSize=50 (550 members, 55
        // display pages) is supported and must remain within the Discord cap.
        var options = CreateValidOptions(
            uclFantasy: new UclFantasyOptions
            {
                LeagueId = 25247707,
                MaxStandingsPages = 11,
                PageSize = 50,
                OptType = 1,
                PhaseId = 1,
                MatchdayId = 0
            });
        var validator = new MandarinBotOptionsValidator(
            requireOperationalConfiguration: true);

        // Act
        var result = validator.Validate(null, options);

        // Assert
        result.Succeeded.Should().BeTrue();
        var displayPages = (11 * 50 +
            DiscordBot.UclFantasy.UclFantasyMessageCompositionService.StandingsPageSize - 1) /
            DiscordBot.UclFantasy.UclFantasyMessageCompositionService.StandingsPageSize;
        displayPages.Should().Be(55);
        displayPages.Should().BeLessThanOrEqualTo(
            DiscordBot.Commands.DiscordApplicationCommands.UclStandingsMaxPage);
    }

    [TestCase(NotificationTypes.Deadline24Hours, true)]
    [TestCase(NotificationTypes.Deadline1Hour, true)]
    [TestCase(NotificationTypes.UclDeadline24Hours, true)]
    [TestCase(NotificationTypes.UclDeadline1Hour, true)]
    [TestCase(NotificationTypes.ClassicStandings, false)]
    [TestCase(NotificationTypes.UclStandings, false)]
    [TestCase(NotificationTypes.HeadToHeadStandings, false)]
    [TestCase(NotificationTypes.BenchWarmingStandings, false)]
    [TestCase(NotificationTypes.FplGameweekRecap, false)]
    [TestCase(NotificationTypes.FplLiveInsights, false)]
    [TestCase(NotificationTypes.FplPriceChanges, false)]
    public void AllowsEveryoneMention_ReturnsExpectedPolicyForNotificationType(
        string notificationType,
        bool expected)
    {
        // Act
        var allowsMention = NotificationTypes.AllowsEveryoneMention(notificationType);

        // Assert
        allowsMention.Should().Be(expected);
    }

    private static MandarinBotOptions CreateValidOptions(
        FantasyPremierLeagueOptions? leagueOptions = null,
        JobSchedulesOptions? schedules = null,
        List<NotificationTargetOptions>? targets = null,
        UclFantasyOptions? uclFantasy = null)
    {
        return new MandarinBotOptions
        {
            Discord = new DiscordOptions
            {
                Token = "test-token",
                ReadinessTimeout = TimeSpan.FromSeconds(30)
            },
            FantasyPremierLeague = leagueOptions ??
                new FantasyPremierLeagueOptions
                {
                    ClassicLeagueId = 123,
                    HeadToHeadLeagueId = 456
                },
            UclFantasy = uclFantasy ??
                new UclFantasyOptions
                {
                    LeagueId = 25247707
                },
            Schedules = schedules ?? new JobSchedulesOptions
            {
                TimeZoneId = "Europe/Riga",
                PremierLeagueNotifications = ValidSchedule(enabled: true, "0 0 * * * ?"),
                UclFantasyNotifications = ValidSchedule(enabled: true, "0 0 * * * ?"),
                ClassicStandings = ValidSchedule(enabled: true, "0 0 17 * * ?"),
                HeadToHeadStandings = ValidSchedule(enabled: true, "0 0 17 * * ?"),
                BenchWarmingLeague = ValidSchedule(enabled: true, "0 0 18 * * ?"),
                FplStatisticsCollection = ValidSchedule(enabled: false, "0 0 19 * * ?"),
                FplGameweekRecap = ValidSchedule(enabled: false, "0 0 20 * * ?"),
                FplLiveInsights = ValidSchedule(enabled: false, "0 0/15 * * * ?")
            },
            Notifications = new NotificationOptions
            {
                Targets = targets ??
                [
                    new NotificationTargetOptions
                    {
                        GuildId = 100,
                        ChannelId = 101
                    }
                ]
            }
        };
    }

    private static ScheduledJobOptions ValidSchedule(bool enabled, string cron)
    {
        return new ScheduledJobOptions
        {
            Enabled = enabled,
            Cron = cron
        };
    }
}
