using DiscordBot;
using DiscordBot.BenchWarming;
using DiscordBot.Chat;
using DiscordBot.Commands;
using DiscordBot.Deadlines;
using DiscordBot.FantasyPremierLeague;
using DiscordBot.FantasyPremierLeague.Chips;
using DiscordBot.FantasyPremierLeague.ChipWatch;
using DiscordBot.FantasyPremierLeague.Commands;
using DiscordBot.FantasyPremierLeague.Historical;
using DiscordBot.FantasyPremierLeague.Live;
using DiscordBot.FantasyPremierLeague.PriceChanges;
using DiscordBot.FantasyPremierLeague.Recap;
using DiscordBot.FantasyPremierLeague.Recognition;
using DiscordBot.FantasyPremierLeague.Standings;
using DiscordBot.Notifications;
using DiscordBot.PremierLeague;
using DiscordBot.UclFantasy;
using DiscordBot.WelcomeMessages;
using Microsoft.Extensions.DependencyInjection;

namespace MandarinBotNet.Extensions;

public static class MandarinBotServiceCollectionExtensions
{
    public static IServiceCollection AddMandarinBotClients(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddFantasyPremierLeagueClient();
        services.AddUclFantasyClient();

        return services;
    }

    public static IServiceCollection AddMandarinBotCoreServices(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ConfiguredTimeZone>();
        services.AddSingleton<DeadlineSelectionService>();
        services.AddSingleton<ReminderEligibilityService>();
        services.AddSingleton<StandingsPublicationEligibilityService>();
        services.AddSingleton<StandingsChangeService>();
        services.AddSingleton<WinnerSelectionService>();
        services.AddSingleton<ClassicStandingsSnapshotService>();
        services.AddSingleton<PremierLeagueMessageCompositionService>();
        services.AddSingleton<UclFantasyMessageCompositionService>();
        services.AddSingleton<UclStandingsSnapshotService>();
        services.AddSingleton<UclLeagueStandingsProvider>();

        return services;
    }

    public static IServiceCollection AddMandarinBotDiscordServices(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddDiscordGateway();
        services.AddSingleton(new SqliteFplChatSnapshotStore(MandarinBotDataPaths.FplChatSnapshotDatabasePath));
        services.AddSingleton<FplChatSnapshots>();
        services.AddSingleton<IFplPlayerLookup, FplPlayerLookup>();
        services.AddHttpClient(OpenCodeGoChatClient.HttpClientName, (provider, client) =>
        {
            var effort = provider.GetRequiredService<DiscordChatOptions>().ReasoningEffort;
            client.Timeout = TimeSpan.FromSeconds(effort == ChatReasoningEffort.None ? 10 : 30);
        }).RedactLoggedHeaders(["Authorization"]);
        services.AddHttpClient(TavilyWebSearchClient.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(12);
            client.MaxResponseContentBufferSize = 128 * 1024;
        }).RedactLoggedHeaders(["Authorization"]);
        services.AddSingleton<TavilyWebSearchClient>();
        services.AddSingleton<OpenCodeGoChatClient>();
        services.AddHostedService<DiscordChatHostedService>();

        services.AddSingleton<DiscordConnectionReadiness>();
        services.AddSingleton<IDiscordConnectionReadiness>(
            serviceProvider => serviceProvider
                .GetRequiredService<DiscordConnectionReadiness>());
        services.AddSingleton<DiscordNetLogHandler>();
        services.AddSingleton(serviceProvider =>
        {
            var commandOptions = serviceProvider
                .GetRequiredService<DiscordOptions>()
                .Commands;
            return new DiscordCommandRegistrationOptions(
                commandOptions.RegistrationMode,
                commandOptions.GuildId);
        });
        services.AddSingleton<
            IDiscordApplicationCommandClient,
            DiscordApplicationCommandClient>();
        services.AddSingleton<
            IDiscordCommandSynchronizer,
            DiscordCommandSynchronizer>();
        services.AddSingleton<DiscordCommandRegistrationCoordinator>();
        services.AddSingleton<
            IUpcomingDeadlineProvider,
            FantasyPremierLeagueDeadlineProvider>();
        services.AddSingleton<UclFantasyDeadlineProvider>();
        services.AddSingleton<IUpcomingDeadlineProvider>(serviceProvider =>
            serviceProvider.GetRequiredService<UclFantasyDeadlineProvider>());
        services.AddSingleton<IDeadlineCommandHandler, DeadlineCommandHandler>();
        services.AddSingleton<IStandingsCommandHandler, StandingsCommandHandler>();
        services.AddSingleton<IBenchLeagueCommandHandler, BenchLeagueCommandHandler>();
        services.AddSingleton<BenchWarmingQueryService>();
        services.AddSingleton<BenchWarmingMessageComposer>();
        services.AddSingleton<BenchWarmingLeagueCalculationService>();
        services.AddSingleton<FplStatisticsCollectionService>();
        services.AddSingleton<FplGameweekRecapCalculationService>();
        services.AddSingleton<FplGameweekRecapService>();
        services.AddSingleton<FplAchievementCalculationService>();
        services.AddSingleton<FplRecognitionService>();
        services.AddSingleton<FplRecognitionQueryService>();
        services.AddSingleton<FplRecognitionMessageCompositionService>();
        services.AddSingleton<FplLiveInsightsCalculationService>();
        services.AddSingleton<FplLiveInsightsService>();
        services.AddSingleton<FplLiveInsightsMessageComposer>();
        services.AddSingleton<FplLiveHighlightDetectionService>();
        services.AddSingleton<FplLiveNotificationService>();
        services.AddSingleton<FplLiveHighlightMessageComposer>();
        services.AddSingleton<FplPriceChangeService>();
        services.AddSingleton<FplLeaguePriceChangeService>();
        services.AddSingleton<FplPriceChangeMessageCompositionService>();
        services.AddSingleton<FplStandingsSelectionService>();
        services.AddSingleton<ILiveInsightsCommandHandler, LiveInsightsCommandHandler>();
        services.AddSingleton<IProfileCommandHandler, ProfileCommandHandler>();
        services.AddSingleton<IAchievementsCommandHandler, AchievementsCommandHandler>();
        services.AddSingleton<FplChipCatalog>();
        services.AddSingleton<FplChipMessageCompositionService>();
        services.AddSingleton<IChipsCommandHandler, ChipsCommandHandler>();
        services.AddSingleton<IPricesCommandHandler, PricesCommandHandler>();
        services.AddSingleton<FplChipSeasonRules>();
        services.AddSingleton<FplChipUsageService>();
        services.AddSingleton<FplFreeHitOpportunityService>();
        services.AddSingleton<FplChipWatchSelectionService>();
        services.AddSingleton<FplChipWatchNotificationEligibilityService>();
        services.AddSingleton<FplChipWatchService>();
        services.AddSingleton<FplChipWatchMessageCompositionService>();
        services.AddSingleton<IChipWatchCommandHandler, ChipWatchCommandHandler>();
        services.AddSingleton<IUclStandingsCommandHandler, UclStandingsCommandHandler>();
        services.AddSingleton<BotHelpMessageCompositionService>();
        services.AddSingleton<IHelpCommandHandler, HelpCommandHandler>();
        services.AddSingleton<WelcomeMessageTemplateRotator>();
        services.AddSingleton<
            IWelcomeMessageDestinationResolver,
            WelcomeMessageDestinationResolver>();
        services.AddSingleton<IWelcomeMessageHandler, WelcomeMessageHandler>();
        services.AddSingleton(new WelcomeMessageAsset(Path.Combine(
            AppContext.BaseDirectory,
            "Assets",
            "pc7n1.jpg")));

        return services;
    }

    public static IServiceCollection AddMandarinBotStorage(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        var notificationCheckpointStore = new SqliteNotificationCheckpointStore(
            MandarinBotDataPaths.NotificationDatabasePath);
        services.AddSingleton<INotificationCheckpointStore>(
            notificationCheckpointStore);
        services.AddSingleton<IClassicStandingsPublicationStateStore>(
            notificationCheckpointStore);
        services.AddSingleton<IBenchWarmingLeagueStore>(
            new SqliteBenchWarmingLeagueStore(
                MandarinBotDataPaths.BenchWarmingDatabasePath));
        services.AddSingleton<IFplStatisticsStore>(
            new SqliteFplStatisticsStore(
                MandarinBotDataPaths.FplStatisticsDatabasePath));
        services.AddSingleton<IFplRecognitionStore>(
            new SqliteFplRecognitionStore(
                MandarinBotDataPaths.FplRecognitionDatabasePath));
        services.AddSingleton<IFplPriceSnapshotStore>(
            new SqliteFplPriceSnapshotStore(
                MandarinBotDataPaths.FplPriceSnapshotDatabasePath));
        services.AddSingleton<IFplLiveNotificationStateStore>(
            new SqliteFplLiveNotificationStateStore(
                MandarinBotDataPaths.FplLiveNotificationDatabasePath));
        services.AddSingleton<NotificationDeliveryCoordinator>();
        services.AddSingleton<
            IDiscordNotificationPublisher,
            DiscordNotificationPublisher>();

        return services;
    }
}
