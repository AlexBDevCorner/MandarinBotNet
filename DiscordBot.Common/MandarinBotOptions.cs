using DiscordBot.Commands;

namespace DiscordBot;

public sealed class MandarinBotOptions
{
    public const string SectionName = "Bot";

    public DiscordOptions Discord { get; init; } = new();

    public DiscordChatOptions Chat { get; init; } = new();

    public FantasyPremierLeagueOptions FantasyPremierLeague { get; init; } = new();

    public UclFantasyOptions UclFantasy { get; init; } = new();

    public JobSchedulesOptions Schedules { get; init; } = new();

    public NotificationOptions Notifications { get; init; } = new();

    public EventWatchOptions EventWatch { get; init; } = new();

    public WelcomeMessageOptions WelcomeMessages { get; init; } = new();

    public AutonomousWorkDispatcherOptions AutonomousWorkDispatcher { get; init; } = new();
}

public sealed class DiscordChatOptions
{
    public bool Enabled { get; init; }

    public List<ulong> ChannelIds { get; init; } = [];

    public string OpenCodeGoApiKey { get; init; } = string.Empty;

    public string TavilyApiKey { get; init; } = string.Empty;

    public ChatReasoningEffort ReasoningEffort { get; init; } = ChatReasoningEffort.Low;

    public TimeSpan FplRefreshInterval { get; init; } = TimeSpan.FromMinutes(15);

    public TimeSpan FplMaxDataAge { get; init; } = TimeSpan.FromMinutes(30);
}

public enum ChatReasoningEffort
{
    None,
    Low,
    High,
    Max
}

public sealed class DiscordOptions
{
    public string Token { get; init; } = string.Empty;

    public TimeSpan ReadinessTimeout { get; init; } = TimeSpan.FromSeconds(30);

    public DiscordCommandOptions Commands { get; init; } = new();
}

public sealed class DiscordCommandOptions
{
    public DiscordCommandRegistrationMode RegistrationMode { get; init; } =
        DiscordCommandRegistrationMode.Disabled;

    public ulong? GuildId { get; init; }
}

public sealed class FantasyPremierLeagueOptions
{
    public const int DefaultMaxStandingsPages = 10;
    public const string DefaultRecognitionRuleVersion = "v1";
    public const int DefaultLargeBenchPointsThreshold = 8;
    public const int DefaultCaptainSuccessEffectivePointsThreshold = 20;
    public const int DefaultCaptainDisasterPointsThreshold = 2;
    public const int DefaultCaptainDisasterViceCaptainPointsThreshold = 8;
    public const int DefaultTransferCostAchievementThreshold = 8;
    public const int DefaultLiveNotificationCooldownMinutes = 60;
    public const int DefaultSignificantLiveRankChange = 2;
    public const int DefaultAutomaticSubstitutionHighlightPoints = 5;

    public int ClassicLeagueId { get; init; }

    public int HeadToHeadLeagueId { get; init; }

    public int MaxStandingsPages { get; init; } = DefaultMaxStandingsPages;

    public string RecognitionRuleVersion { get; init; } = DefaultRecognitionRuleVersion;

    public int LargeBenchPointsThreshold { get; init; } =
        DefaultLargeBenchPointsThreshold;

    public int CaptainSuccessEffectivePointsThreshold { get; init; } =
        DefaultCaptainSuccessEffectivePointsThreshold;

    public int CaptainDisasterPointsThreshold { get; init; } =
        DefaultCaptainDisasterPointsThreshold;

    public int CaptainDisasterViceCaptainPointsThreshold { get; init; } =
        DefaultCaptainDisasterViceCaptainPointsThreshold;

    public int TransferCostAchievementThreshold { get; init; } =
        DefaultTransferCostAchievementThreshold;

    public int LiveNotificationCooldownMinutes { get; init; } =
        DefaultLiveNotificationCooldownMinutes;

    public int SignificantLiveRankChange { get; init; } =
        DefaultSignificantLiveRankChange;

    public int AutomaticSubstitutionHighlightPoints { get; init; } =
        DefaultAutomaticSubstitutionHighlightPoints;

    public FplChipWatchOptions ChipWatch { get; init; } = new();
}

public sealed class FplChipWatchOptions
{
    public const int DefaultMinimumNotificationScore = 60;
    public const int DefaultNotificationWindowStartHours = 36;
    public const int DefaultNotificationWindowEndHours = 18;

    public int MinimumNotificationScore { get; init; } =
        DefaultMinimumNotificationScore;

    public int NotificationWindowStartHours { get; init; } =
        DefaultNotificationWindowStartHours;

    public int NotificationWindowEndHours { get; init; } =
        DefaultNotificationWindowEndHours;
}

public sealed class UclFantasyOptions
{
    public const int DefaultLeagueId = 25247707;
    public const int DefaultMaxStandingsPages = 10;
    public const int MaxMaxStandingsPages = 20;
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 50;
    public const int DefaultOptType = 1;
    public const int DefaultPhaseId = 1;

    public int LeagueId { get; init; } = DefaultLeagueId;

    public int MaxStandingsPages { get; init; } = DefaultMaxStandingsPages;

    public int PageSize { get; init; } = DefaultPageSize;

    public int OptType { get; init; } = DefaultOptType;

    public int PhaseId { get; init; } = DefaultPhaseId;

    /// <summary>
    /// Pinned UCL matchday for the standings request. Zero means
    /// auto-detect the current matchday from the public fixtures feed so
    /// standings stay current across matchdays without a config change.
    /// </summary>
    public int MatchdayId { get; init; }
}

public sealed class JobSchedulesOptions
{
    public string TimeZoneId { get; init; } = string.Empty;

    public ScheduledJobOptions PremierLeagueNotifications { get; init; } = new();

    public ScheduledJobOptions UclFantasyNotifications { get; init; } = new();

    public ScheduledJobOptions ClassicStandings { get; init; } = new();

    public ScheduledJobOptions HeadToHeadStandings { get; init; } = new();

    public ScheduledJobOptions BenchWarmingLeague { get; init; } = new();

    public ScheduledJobOptions FplStatisticsCollection { get; init; } = new();

    public ScheduledJobOptions FplGameweekRecap { get; init; } = new();

    public ScheduledJobOptions FplLiveInsights { get; init; } = new();

    public ScheduledJobOptions FplPriceChanges { get; init; } = new()
    {
        Cron = "0 0 12-22 * * ?"
    };

    public ScheduledJobOptions FplChipWatch { get; init; } = new()
    {
        Cron = "0 0 6,12,18 * * ?"
    };

    public ScheduledJobOptions EventWatch { get; init; } = new()
    {
        Cron = "0 0/10 * * * ?"
    };

    public ScheduledJobOptions UclStandings { get; init; } = new()
    {
        Cron = "0 0/15 * * * ?"
    };

    public bool HasEnabledJobs =>
        PremierLeagueNotifications.Enabled ||
        UclFantasyNotifications.Enabled ||
        ClassicStandings.Enabled ||
        HeadToHeadStandings.Enabled ||
        BenchWarmingLeague.Enabled ||
        FplStatisticsCollection.Enabled ||
        FplGameweekRecap.Enabled ||
        FplLiveInsights.Enabled ||
        FplPriceChanges.Enabled ||
        FplChipWatch.Enabled ||
        EventWatch.Enabled ||
        UclStandings.Enabled;

    public bool HasEnabledNotificationJobs =>
        PremierLeagueNotifications.Enabled ||
        UclFantasyNotifications.Enabled ||
        ClassicStandings.Enabled ||
        HeadToHeadStandings.Enabled ||
        BenchWarmingLeague.Enabled ||
        FplGameweekRecap.Enabled ||
        FplLiveInsights.Enabled ||
        FplPriceChanges.Enabled ||
        FplChipWatch.Enabled ||
        UclStandings.Enabled;
}

public sealed class ScheduledJobOptions
{
    public bool Enabled { get; init; }

    public string Cron { get; init; } = string.Empty;
}

public sealed class NotificationOptions
{
    public List<NotificationTargetOptions> Targets { get; init; } = [];
}

public sealed class NotificationTargetOptions
{
    public ulong GuildId { get; init; }

    public ulong ChannelId { get; init; }

    public bool MentionEveryone { get; init; }
}

public sealed class WelcomeMessageOptions
{
    public bool Enabled { get; init; }

    public ulong GuildId { get; init; }

    public ulong ChannelId { get; init; }
}
