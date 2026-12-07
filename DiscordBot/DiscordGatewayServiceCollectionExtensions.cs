using Discord;
using Discord.WebSocket;
using DiscordBot.Notifications;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordBot;

public static class DiscordGatewayServiceCollectionExtensions
{
    public static IServiceCollection AddDiscordGateway(this IServiceCollection services)
    {
        services.AddSingleton(provider => new DiscordSocketClient(new DiscordSocketConfig
        {
            GatewayIntents = GatewayIntents.AllUnprivileged |
                GatewayIntents.GuildMembers |
                (provider.GetService<DiscordChatOptions>()?.Enabled == true
                    ? GatewayIntents.MessageContent
                    : GatewayIntents.None)
        }));
        services.AddSingleton<IDiscordGatewayConnection, DiscordGatewayConnection>();
        services.AddSingleton<
            IDiscordNotificationChannelResolver,
            DiscordNotificationChannelResolver>();

        return services;
    }
}
