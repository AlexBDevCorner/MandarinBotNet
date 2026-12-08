using DiscordBot.FantasyPremierLeague;
using Microsoft.Extensions.Logging;
using Quartz;

namespace DiscordBot.Jobs;

[DisallowConcurrentExecution]
public sealed class FplChatRefreshJob(
    FplChatSnapshots snapshots,
    IFantasyPremierLeagueClient client,
    TimeProvider timeProvider,
    ILogger<FplChatRefreshJob> logger) : IJob
{
    public Task Execute(IJobExecutionContext context) => JobExecutionLogging.RunAsync(
        context,
        timeProvider,
        logger,
        async execution =>
        {
            execution.SetEvent(await snapshots.RefreshAsync(client, context.CancellationToken));
            return new JobExecutionResult("Completed");
        });
}
