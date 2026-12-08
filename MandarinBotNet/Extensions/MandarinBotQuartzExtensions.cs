using DiscordBot;
using DiscordBot.EventWatch;
using DiscordBot.Jobs;
using DiscordBot.UclFantasy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Quartz;

namespace MandarinBotNet.Extensions;

public static class MandarinBotQuartzExtensions
{
    public static IServiceCollection AddMandarinBotScheduling(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAutonomousWorkDispatcherClient();
        services.AddQuartz();
        services.AddOptions<QuartzOptions>()
            .Configure<IOptions<MandarinBotOptions>>(
                (quartzOptions, botOptions) => ConfigureScheduledJobs(
                    quartzOptions,
                    botOptions.Value));
        services.AddQuartzHostedService(options =>
            options.WaitForJobsToComplete = true);

        return services;
    }

    private static void ConfigureScheduledJobs(
        QuartzOptions quartzOptions,
        MandarinBotOptions options)
    {
        var schedules = options.Schedules;
        var timeZone = JobSchedules.GetTimeZone(schedules);

        if (options.Chat.Enabled)
        {
            var job = new JobKey("FplChatRefresh");
            quartzOptions.AddJob<FplChatRefreshJob>(builder => builder.WithIdentity(job));
            quartzOptions.AddTrigger(trigger => trigger
                .WithIdentity("FplChatRefreshTrigger")
                .ForJob(job)
                .StartNow()
                .WithSimpleSchedule(schedule => schedule
                    .WithInterval(options.Chat.FplRefreshInterval)
                    .RepeatForever()));
        }

        if (schedules.PremierLeagueNotifications.Enabled)
        {
            AddScheduledJob<PremierLeagueNotificationJob>(
                quartzOptions,
                JobSchedules.PremierLeagueNotificationJobKey,
                JobSchedules.PremierLeagueNotificationTriggerName,
                schedules.PremierLeagueNotifications.Cron,
                timeZone);
        }

        if (schedules.UclFantasyNotifications.Enabled)
        {
            AddScheduledJob<UclDeadlineNotificationJob>(
                quartzOptions,
                JobSchedules.UclDeadlineNotificationJobKey,
                JobSchedules.UclDeadlineNotificationTriggerName,
                schedules.UclFantasyNotifications.Cron,
                timeZone);
        }

        if (schedules.ClassicStandings.Enabled)
        {
            AddScheduledJob<PremierLeagueClassicStandingsInformationJob>(
                quartzOptions,
                JobSchedules.PremierLeagueClassicStandingsInformationJobKey,
                JobSchedules.PremierLeagueClassicStandingsInformationTriggerName,
                schedules.ClassicStandings.Cron,
                timeZone);
        }

        if (schedules.HeadToHeadStandings.Enabled)
        {
            AddScheduledJob<PremierLeagueH2hStandingsInformationJob>(
                quartzOptions,
                JobSchedules.PremierLeagueH2hStandingsInformationJobKey,
                JobSchedules.PremierLeagueH2hStandingsInformationTriggerName,
                schedules.HeadToHeadStandings.Cron,
                timeZone);
        }

        if (schedules.BenchWarmingLeague.Enabled)
        {
            AddScheduledJob<BenchWarmingLeagueCalculationJob>(
                quartzOptions,
                JobSchedules.BenchWarmingLeagueCalculationJobKey,
                JobSchedules.BenchWarmingLeagueCalculationTriggerName,
                schedules.BenchWarmingLeague.Cron,
                timeZone);
        }

        if (schedules.FplStatisticsCollection.Enabled)
        {
            AddScheduledJob<FplStatisticsCollectionJob>(
                quartzOptions,
                JobSchedules.FplStatisticsCollectionJobKey,
                JobSchedules.FplStatisticsCollectionTriggerName,
                schedules.FplStatisticsCollection.Cron,
                timeZone);
        }

        if (schedules.FplGameweekRecap.Enabled)
        {
            AddScheduledJob<FplGameweekRecapJob>(
                quartzOptions,
                JobSchedules.FplGameweekRecapJobKey,
                JobSchedules.FplGameweekRecapTriggerName,
                schedules.FplGameweekRecap.Cron,
                timeZone);
        }

        if (schedules.FplLiveInsights.Enabled)
        {
            AddScheduledJob<FplLiveInsightsJob>(
                quartzOptions,
                JobSchedules.FplLiveInsightsJobKey,
                JobSchedules.FplLiveInsightsTriggerName,
                schedules.FplLiveInsights.Cron,
                timeZone);
        }

        if (schedules.FplPriceChanges.Enabled)
        {
            AddScheduledJob<FplPriceChangeJob>(
                quartzOptions,
                JobSchedules.FplPriceChangesJobKey,
                JobSchedules.FplPriceChangesTriggerName,
                schedules.FplPriceChanges.Cron,
                timeZone);
        }

        if (schedules.FplChipWatch.Enabled)
        {
            AddScheduledJob<FplChipWatchJob>(
                quartzOptions,
                JobSchedules.FplChipWatchJobKey,
                JobSchedules.FplChipWatchTriggerName,
                schedules.FplChipWatch.Cron,
                timeZone);
        }

        if (schedules.EventWatch.Enabled)
        {
            AddScheduledJob<EventWatchJob>(
                quartzOptions,
                JobSchedules.EventWatchJobKey,
                JobSchedules.EventWatchTriggerName,
                schedules.EventWatch.Cron,
                timeZone);
        }

        if (schedules.UclStandings.Enabled)
        {
            AddScheduledJob<UclStandingsNotificationJob>(
                quartzOptions,
                JobSchedules.UclStandingsJobKey,
                JobSchedules.UclStandingsTriggerName,
                schedules.UclStandings.Cron,
                timeZone);
        }

        if (options.AutonomousWorkDispatcher.Enabled)
        {
            AddScheduledJob<AutonomousWorkDispatcherJob>(
                quartzOptions,
                JobSchedules.AutonomousWorkDispatcherJobKey,
                JobSchedules.AutonomousWorkDispatcherTriggerName,
                options.AutonomousWorkDispatcher.Cron,
                timeZone);
        }
    }

    private static void AddScheduledJob<TJob>(
        QuartzOptions quartzOptions,
        JobKey jobKey,
        string triggerName,
        string cron,
        TimeZoneInfo timeZone)
        where TJob : IJob
    {
        quartzOptions.AddJob<TJob>(job => job.WithIdentity(jobKey));
        quartzOptions.AddTrigger(trigger => trigger
            .ForJob(jobKey)
            .WithIdentity(triggerName)
            .WithCronSchedule(
                cron,
                schedule => schedule
                    .InTimeZone(timeZone)
                    .WithMisfireHandlingInstructionDoNothing()));
    }
}
