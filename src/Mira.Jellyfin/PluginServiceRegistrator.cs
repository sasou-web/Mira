using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Controller.Subtitles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Mira.Jellyfin.LivePlay;

namespace Mira.Jellyfin;

/// <summary>
/// What the extension adds to Jellyfin's services: « Mira » among its subtitle providers (<see cref="MiraSubtitleProvider"/>),
/// the loop of « Sous-titres automatiques » (<see cref="SubtitleAutomation"/>), « Sync automatically » read ahead (<see cref="SubtitlePrefetch"/>), a subtitle file added said at once to the devices watching (<see cref="SubtitleNews"/>), the texts Jellyfin keeps out of a video under their tracks' numbers of now (<see cref="SubtitleNumbers"/>), the episode order of each series
/// (<see cref="TvdbOrders"/>), a title refreshed without all its extras at once (<see cref="TitleRefresh"/>), a name without the code a download tool put before its file's (<see cref="TitleNameRepair"/>), what is finished ticked on AniList and MyAnimeList (<see cref="AnimeListsService"/>), a video still arriving sent to an iPhone (<see cref="LiveStreams"/>), the guard of what comes in through
/// Tailscale Funnel (<see cref="TunnelGuard"/>), the groups of « Watch together » (<see cref="SyncPlayGroups"/>), the title a party's guest may reach (<see cref="PartyTitles"/>) and the
/// sweep of the guests' accounts from Jellyfin's start (<see cref="GuestCleanupService"/>).
/// </summary>
public sealed class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<ISubtitleProvider, MiraSubtitleProvider>();
        serviceCollection.AddHostedService<SubtitleAutomation>();
        serviceCollection.AddHostedService<SubtitlePrefetch>();
        serviceCollection.AddSingleton<SubtitleNumbers>();
        serviceCollection.AddHostedService(services => services.GetRequiredService<SubtitleNumbers>());
        serviceCollection.Configure<MvcOptions>(options => options.Filters.AddService<SubtitleNumbers>());
        serviceCollection.AddHostedService<SubtitleNews>();
        serviceCollection.AddSingleton<TitleRefresh>();
        serviceCollection.AddHostedService(services => services.GetRequiredService<TitleRefresh>());
        serviceCollection.AddHostedService<TvdbOrders>();
        serviceCollection.AddHostedService<TitleNameRepair>();
        serviceCollection.AddSingleton<AnimeListsService>();
        serviceCollection.AddHostedService(services => services.GetRequiredService<AnimeListsService>());
        serviceCollection.AddSingleton<LiveStreams>();
        serviceCollection.AddHostedService(services => services.GetRequiredService<LiveStreams>());
        serviceCollection.AddTransient<IStartupFilter, TunnelGuard>();
        serviceCollection.AddSingleton<SyncPlayGroups>();
        serviceCollection.AddSingleton<PartyTitles>();
        serviceCollection.AddHostedService<GuestCleanupService>();
        // The guard's second lock, before every controller of Jellyfin and of the extension.
        serviceCollection.AddSingleton<TunnelLock>();
        serviceCollection.Configure<MvcOptions>(options => options.Filters.AddService<TunnelLock>(int.MinValue));
    }
}
