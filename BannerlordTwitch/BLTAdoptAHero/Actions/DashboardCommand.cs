using System;
using BannerlordTwitch;
using BannerlordTwitch.Localization;
using BannerlordTwitch.Rewards;
using BLTAdoptAHero.UI;
using BLTOverlay;
using JetBrains.Annotations;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

namespace BLTAdoptAHero.Actions
{
    [LocDisplayName("{=BLTDashboardCommand}Dashboard"),
     LocDescription("{=BLTDashboardCommandDesc}Gives viewers the shared campaign dashboard link. Viewers sign in with Twitch on the page to use buttons."),
     UsedImplicitly]
    public class DashboardCommand : ICommandHandler
    {
        public class Settings
        {
            [LocDisplayName("{=BLTDashboardPublicUrl}Public Dashboard URL"),
             LocDescription("{=BLTDashboardPublicUrlDesc}Public dashboard base URL. Leave blank to use the automatic public tunnel when enabled."),
             PropertyOrder(1), UsedImplicitly]
            public string PublicDashboardUrl { get; set; } = "https://blt-dashboard.com";

            [LocDisplayName("{=BLTDashboardAutoTunnel}Auto Start Public Tunnel"),
             LocDescription("{=BLTDashboardAutoTunnelDesc}Start a Cloudflare quick tunnel automatically when this command needs a public dashboard link."),
             PropertyOrder(2), UsedImplicitly]
            public bool AutoStartPublicTunnel { get; set; } = false;

            [LocDisplayName("{=BLTDashboardTunnelPath}Tunnel Executable Path"),
             LocDescription("{=BLTDashboardTunnelPathDesc}Optional path to cloudflared.exe. Leave blank to use the installed default or PATH."),
             PropertyOrder(3), UsedImplicitly]
            public string TunnelExecutablePath { get; set; } = string.Empty;

            [LocDisplayName("{=BLTDashboardTwitchClientId}Viewer Twitch Client ID"),
             LocDescription("{=BLTDashboardTwitchClientIdDesc}Twitch app Client ID used when viewers sign in on the dashboard. Register https://blt-dashboard.com/dashboard.html as an OAuth redirect URL for this app."),
             PropertyOrder(4), UsedImplicitly]
            public string ViewerTwitchClientId { get; set; } = string.Empty;

            [LocDisplayName("{=BLTDashboardRedirectUrl}Viewer Auth Redirect URL"),
             LocDescription("{=BLTDashboardRedirectUrlDesc}Optional exact dashboard.html redirect URL registered on your Twitch app. Leave blank to use the public dashboard link."),
             PropertyOrder(5), UsedImplicitly]
            public string ViewerAuthRedirectUrl { get; set; } = "https://blt-dashboard.com/dashboard.html";

            [LocDisplayName("{=BLTDashboardSessionHours}Session Lifetime Hours"),
             LocDescription("{=BLTDashboardSessionHoursDesc}How long a Twitch-authenticated dashboard button session remains valid."),
             PropertyOrder(6), UsedImplicitly]
            public int TokenLifetimeHours { get; set; } = 12;
        }

        public Type HandlerConfigType => typeof(Settings);

        public void Execute(ReplyContext context, object config)
        {
            var settings = config as Settings ?? new Settings();
            var publicDashboardUrl = settings.PublicDashboardUrl;
            var manualUrlLooksLikeQuickTunnel = publicDashboardUrl?.IndexOf(
                ".trycloudflare.com",
                StringComparison.OrdinalIgnoreCase) >= 0;

            if (settings.AutoStartPublicTunnel &&
                (string.IsNullOrWhiteSpace(publicDashboardUrl) || manualUrlLooksLikeQuickTunnel))
            {
                DashboardTunnelService.EnsureStarted(settings.TunnelExecutablePath);
                publicDashboardUrl = DashboardTunnelService.PublicUrl;

                if (string.IsNullOrWhiteSpace(publicDashboardUrl))
                {
                    var error = DashboardTunnelService.LastError;
                    ActionManager.SendReply(context, string.IsNullOrWhiteSpace(error)
                        ? $"@{context.UserName} dashboard tunnel is starting. Try !dashboard again in a few seconds."
                        : $"@{context.UserName} dashboard tunnel could not start: {error}");
                    return;
                }
            }

            var redirectUrl = string.IsNullOrWhiteSpace(settings.ViewerAuthRedirectUrl)
                ? CampaignDashboardHub.NormalizeDashboardUrl(publicDashboardUrl)
                : settings.ViewerAuthRedirectUrl;
            CampaignDashboardHub.ConfigureDashboardAuth(
                settings.ViewerTwitchClientId,
                redirectUrl,
                settings.TokenLifetimeHours);

            var link = CampaignDashboardHub.CreateSharedLink(
                publicDashboardUrl,
                tokenLifetimeHours: settings.TokenLifetimeHours,
                includeAuthQuery: false);

            ActionManager.SendReply(context, $"BLT dashboard: {link}");
        }
    }
}
