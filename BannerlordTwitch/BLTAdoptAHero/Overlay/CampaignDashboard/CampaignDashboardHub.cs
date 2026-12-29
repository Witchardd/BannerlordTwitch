using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using BannerlordTwitch;
using BannerlordTwitch.Helpers;
using BannerlordTwitch.Util;
using BLTAdoptAHero.Actions;
using BLTAdoptAHero.Actions.Upgrades;
using BLTAdoptAHero.Achievements;
using BLTAdoptAHero.Powers;
using Microsoft.AspNet.SignalR;
using Microsoft.AspNet.SignalR.Hubs;
using Newtonsoft.Json;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace BLTAdoptAHero.UI
{
    [HubName("campaignDashboard")]
    public class CampaignDashboardHub : Hub
    {
        private class DashboardToken
        {
            public string UserName { get; set; }
            public DateTime ExpiresAt { get; set; }
            public DateTime LastCommandAt { get; set; }
        }

        private static readonly ConcurrentDictionary<string, DashboardToken> ViewerTokens = new();
        private static readonly TimeSpan DefaultTokenLifetime = TimeSpan.FromHours(12);
        private static readonly HttpClient TwitchAuthClient = new HttpClient();
        private static readonly object DashboardAuthLock = new object();
        private static DashboardAuthData DashboardAuth = new DashboardAuthData
        {
            SessionHours = 12
        };

        private class TwitchValidateResponse
        {
            [JsonProperty("login")]
            public string Login { get; set; }

            [JsonProperty("user_name")]
            public string UserName { get; set; }

            [JsonProperty("expires_in")]
            public int ExpiresIn { get; set; }
        }

        public class DashboardSnapshot
        {
            public string GeneratedAt { get; set; }
            public string CampaignDate { get; set; }
            public bool IsInMission { get; set; }
            public OverviewData Overview { get; set; }
            public List<HeroData> AdoptedHeroes { get; set; } = new();
            public List<ClanData> Clans { get; set; } = new();
            public List<KingdomData> Kingdoms { get; set; } = new();
            public List<WarData> Wars { get; set; } = new();
            public List<CultureData> Cultures { get; set; } = new();
        }

        public class DashboardAuthData
        {
            public string ClientId { get; set; }
            public string RedirectUrl { get; set; }
            public int SessionHours { get; set; }
        }

        public class OverviewData
        {
            public int AdoptedHeroes { get; set; }
            public int Kingdoms { get; set; }
            public int Wars { get; set; }
            public int Towns { get; set; }
            public int Castles { get; set; }
            public int Villages { get; set; }
            public string PlayerClan { get; set; }
            public string PlayerKingdom { get; set; }
        }

        public class HeroData
        {
            public class StatData
            {
                public string Label { get; set; }
                public int Value { get; set; }
            }

            public class EquipmentItemData
            {
                public string Section { get; set; }
                public string Slot { get; set; }
                public string ItemName { get; set; }
                public List<string> Tags { get; set; } = new();
            }

            public class PowerData
            {
                public string Group { get; set; }
                public string Name { get; set; }
                public string Description { get; set; }
                public bool IsUnlocked { get; set; }
                public string Requirements { get; set; }
            }

            public class FamilyMemberData
            {
                public string HeroId { get; set; }
                public string Name { get; set; }
                public string Relationship { get; set; }
                public string Status { get; set; }
                public string Culture { get; set; }
                public string Clan { get; set; }
                public string Location { get; set; }
                public string SpouseId { get; set; }
                public string SpouseName { get; set; }
                public int Age { get; set; }
                public int Health { get; set; }
                public int MaxHealth { get; set; }
                public List<StatData> Skills { get; set; } = new();
                public List<StatData> Attributes { get; set; } = new();
                public List<string> AvailableOptions { get; set; } = new();
            }

            public string HeroId { get; set; }
            public string ViewerName { get; set; }
            public string HeroName { get; set; }
            public string ClassName { get; set; }
            public string ClassDescription { get; set; }
            public string ClassMount { get; set; }
            public string ActivePowerName { get; set; }
            public string ActivePowerStatus { get; set; }
            public int ClassLevel { get; set; }
            public int ActivePowerDuration { get; set; }
            public int ActivePowerRemaining { get; set; }
            public string Culture { get; set; }
            public string ClanId { get; set; }
            public string Clan { get; set; }
            public string Kingdom { get; set; }
            public string Status { get; set; }
            public string Location { get; set; }
            public string TopSkills { get; set; }
            public List<StatData> Skills { get; set; } = new();
            public List<StatData> Attributes { get; set; } = new();
            public List<EquipmentItemData> EquipmentItems { get; set; } = new();
            public List<string> ClassEquipment { get; set; } = new();
            public List<PowerData> Powers { get; set; } = new();
            public List<FamilyMemberData> FamilyMembers { get; set; } = new();
            public int Gold { get; set; }
            public int Level { get; set; }
            public int Age { get; set; }
            public int Health { get; set; }
            public int MaxHealth { get; set; }
            public int Kills { get; set; }
            public int Deaths { get; set; }
            public int Summons { get; set; }
            public int Battles { get; set; }
            public int RetinueCount { get; set; }
            public int Retinue2Count { get; set; }
            public int FamilyCount { get; set; }
        }

        public class ClanData
        {
            public class BonusData
            {
                public string Label { get; set; }
                public string Value { get; set; }
            }

            public class UpgradeData
            {
                public string Id { get; set; }
                public string Name { get; set; }
                public string Description { get; set; }
                public string Cost { get; set; }
                public int TierLevel { get; set; }
                public string Status { get; set; }
                public string Reason { get; set; }
            }

            public class FiefData
            {
                public class BuildingData
                {
                    public string Id { get; set; }
                    public string Description { get; set; }
                    public double ConstructionCost { get; set; }
                    public int MaxLevel { get; set; }
                    public bool IsDefault { get; set; }
                    public string Name { get; set; }
                    public int Level { get; set; }
                    public int Progress { get; set; }
                    public int QueuePosition { get; set; }
                    public bool IsDaily { get; set; }
                }

                public string SettlementId { get; set; }
                public string Name { get; set; }
                public string Type { get; set; }
                public string Culture { get; set; }
                public string Governor { get; set; }
                public int Prosperity { get; set; }
                public int Loyalty { get; set; }
                public int Security { get; set; }
                public int Food { get; set; }
                public int Militia { get; set; }
                public int Garrison { get; set; }
                public int WallLevel { get; set; }
                public int ConstructionBoost { get; set; }
                public int ConstructionGold { get; set; }
                public double Construction { get; set; }
                public List<BuildingData> Buildings { get; set; } = new();
                public List<string> AvailableOptions { get; set; } = new();
                public List<UpgradeData> OwnedUpgrades { get; set; } = new();
                public List<UpgradeData> AvailableUpgrades { get; set; } = new();
                public List<UpgradeData> LockedUpgrades { get; set; } = new();
            }

            public string ClanId { get; set; }
            public string Name { get; set; }
            public string Leader { get; set; }
            public string LeaderHeroId { get; set; }
            public string Culture { get; set; }
            public string Kingdom { get; set; }
            public string Status { get; set; }
            public int Tier { get; set; }
            public int Renown { get; set; }
            public int Influence { get; set; }
            public int Members { get; set; }
            public int Parties { get; set; }
            public int Settlements { get; set; }
            public int AdoptedHeroes { get; set; }
            public List<BonusData> ActiveBonuses { get; set; } = new();
            public List<UpgradeData> OwnedUpgrades { get; set; } = new();
            public List<UpgradeData> AvailableUpgrades { get; set; } = new();
            public List<UpgradeData> LockedUpgrades { get; set; } = new();
            public List<FiefData> Fiefs { get; set; } = new();
        }

        public class KingdomData
        {
            public string Name { get; set; }
            public string Ruler { get; set; }
            public string Culture { get; set; }
            public string Capital { get; set; }
            public string Color1 { get; set; }
            public string Color2 { get; set; }
            public int Strength { get; set; }
            public int Clans { get; set; }
            public int Fiefs { get; set; }
            public int Towns { get; set; }
            public int Castles { get; set; }
            public int Wars { get; set; }
        }

        public class WarData
        {
            public string KingdomA { get; set; }
            public string KingdomB { get; set; }
            public int StrengthA { get; set; }
            public int StrengthB { get; set; }
        }

        public class CultureData
        {
            public string Name { get; set; }
            public int Kingdoms { get; set; }
            public int Clans { get; set; }
            public int Fiefs { get; set; }
            public int Towns { get; set; }
            public int Castles { get; set; }
            public int Villages { get; set; }
            public int AdoptedHeroes { get; set; }
        }

        public override System.Threading.Tasks.Task OnConnected()
        {
            Clients.Caller.dashboardAuthConfig(GetDashboardAuthConfigData());
            var snapshot = BuildSnapshot();
            if (snapshot != null)
            {
                Clients.Caller.updateDashboard(snapshot);
            }
            return base.OnConnected();
        }

        public void Refresh()
        {
            var snapshot = BuildSnapshot();
            if (snapshot != null)
            {
                Clients.Caller.updateDashboard(snapshot);
            }
        }

        public DashboardAuthData GetDashboardAuthConfig()
        {
            return GetDashboardAuthConfigData();
        }

        public void ExecuteCommand(string token, string command)
        {
            if (!TryGetToken(token, out var tokenEntry))
            {
                Clients.Caller.dashboardCommandResult(new
                {
                    Ok = false,
                    Message = "Sign in with Twitch to use dashboard buttons."
                });
                return;
            }

            command = NormalizeDashboardCommand(command);
            if (!IsAllowedDashboardCommand(command))
            {
                Clients.Caller.dashboardCommandResult(new
                {
                    Ok = false,
                    Message = "That dashboard command is not enabled."
                });
                return;
            }

            var userName = tokenEntry.UserName;
            var now = DateTime.UtcNow;
            lock (tokenEntry)
            {
                if (now - tokenEntry.LastCommandAt < TimeSpan.FromSeconds(1))
                {
                    Clients.Caller.dashboardCommandResult(new
                    {
                        Ok = false,
                        Message = "Buttons are cooling down."
                    });
                    return;
                }

                tokenEntry.LastCommandAt = now;
            }

            OverlayCommandRouter.ExecuteRaw(command, userName);
            Clients.Caller.dashboardCommandResult(new
            {
                Ok = true,
                Message = "Sent !" + command + " as @" + userName
            });
        }

        public void SubmitClanUpgradePurchase(string token, string clanId, string upgradeId)
            => QueueUpgradePurchase(token, upgradeId, clanId, null);

        public void SubmitFiefUpgradePurchase(string token, string settlementId, string upgradeId)
            => QueueUpgradePurchase(token, upgradeId, null, settlementId ?? string.Empty);

        public void SubmitFiefProject(string token, string settlementId, string buildingId,
            string action, int amount, int expectedReserve)
        {
            var caller = Clients.Caller;
            void Reply(bool ok, string message)
                => caller.dashboardPurchaseResult(new { Ok = ok, Message = message });
            if (!TryGetToken(token, out var entry)) { Reply(false, "Sign in with Twitch to manage projects."); return; }
            lock (entry)
            {
                if (DateTime.UtcNow - entry.LastCommandAt < TimeSpan.FromSeconds(1))
                { Reply(false, "Buttons are cooling down."); return; }
                entry.LastCommandAt = DateTime.UtcNow;
            }
            MainThreadSync.Run(() =>
            {
                try
                {
                    var command = OverlayCommandRouter.FindEnabledCommand("fief");
                    if (command?.Handler != nameof(ManageFief) || command.ModeratorOnly)
                    { Reply(false, "The fief management command is unavailable or restricted."); return; }
                    var hero = TryGetCampaignBehavior<BLTAdoptAHeroCampaignBehavior>()?.GetAdoptedHero(entry.UserName);
                    new ManageFief().ManageDashboardProject(hero, settlementId, buildingId, action, amount,
                        expectedReserve, message => Reply(true, message), message => Reply(false, message));
                }
                catch (Exception ex)
                {
                    Log.Exception("Dashboard fief project", ex, noRethrow: true);
                    Reply(false, "Could not update the project. Refresh before trying again.");
                }
            });
        }

        private void QueueUpgradePurchase(string token, string upgradeId, string clanId, string settlementId)
        {
            var caller = Clients.Caller;
            void Reply(bool ok, string message)
                => caller.dashboardPurchaseResult(new { Ok = ok, Message = message });

            if (!TryGetToken(token, out var tokenEntry))
            {
                Reply(false, "Sign in with Twitch to purchase upgrades.");
                return;
            }

            lock (tokenEntry)
            {
                var now = DateTime.UtcNow;
                if (now - tokenEntry.LastCommandAt < TimeSpan.FromSeconds(1))
                {
                    Reply(false, "Buttons are cooling down.");
                    return;
                }

                tokenEntry.LastCommandAt = now;
            }

            MainThreadSync.Run(() =>
            {
                try
                {
                    var command = OverlayCommandRouter.FindEnabledCommand("upgrade");
                    if (command?.Handler != nameof(UpgradeAction) ||
                        command.HandlerConfig is not UpgradeAction.Settings settings || !settings.Enabled)
                    {
                        Reply(false, "The BLT upgrade command is unavailable or disabled.");
                        return;
                    }

                    if (command.ModeratorOnly)
                    {
                        Reply(false, "This upgrade command is restricted to moderators in chat.");
                        return;
                    }

                    var hero = TryGetCampaignBehavior<BLTAdoptAHeroCampaignBehavior>()?.GetAdoptedHero(tokenEntry.UserName);
                    new UpgradeAction().PurchaseFromDashboard(hero, settings, upgradeId, clanId, settlementId,
                        message => Reply(true, message), message => Reply(false, message));
                }
                catch (Exception ex)
                {
                    Log.Exception("Dashboard upgrade purchase", ex, noRethrow: true);
                    Reply(false, "BLT could not complete the upgrade purchase. Check the game log.");
                }
            });
        }

        public void AuthorizeViewer(string accessToken, int tokenLifetimeHours)
        {
            var cleanToken = (accessToken ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(cleanToken))
            {
                Clients.Caller.dashboardAuthResult(new
                {
                    Ok = false,
                    Message = "Twitch sign-in did not return a token."
                });
                return;
            }

            try
            {
                var request = new HttpRequestMessage(HttpMethod.Get, "https://id.twitch.tv/oauth2/validate");
                request.Headers.Add("Authorization", "OAuth " + cleanToken);
                var response = TwitchAuthClient.SendAsync(request).GetAwaiter().GetResult();
                if (!response.IsSuccessStatusCode)
                {
                    Clients.Caller.dashboardAuthResult(new
                    {
                        Ok = false,
                        Message = "Twitch sign-in could not be verified."
                    });
                    return;
                }

                var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                var twitchUser = JsonConvert.DeserializeObject<TwitchValidateResponse>(body);
                var userName = !string.IsNullOrWhiteSpace(twitchUser?.Login)
                    ? twitchUser.Login
                    : twitchUser?.UserName;

                if (string.IsNullOrWhiteSpace(userName))
                {
                    Clients.Caller.dashboardAuthResult(new
                    {
                        Ok = false,
                        Message = "Twitch sign-in did not include a viewer name."
                    });
                    return;
                }

                var session = CreateViewerSession(userName, tokenLifetimeHours);
                Clients.Caller.dashboardAuthResult(new
                {
                    Ok = true,
                    Token = session,
                    UserName = userName,
                    Message = "Signed in as @" + userName
                });
            }
            catch (Exception ex)
            {
                Log.Exception(nameof(CampaignDashboardHub) + "." + nameof(AuthorizeViewer), ex, noRethrow: true);
                Clients.Caller.dashboardAuthResult(new
                {
                    Ok = false,
                    Message = "Twitch sign-in failed."
                });
            }
        }

        public static string CreateSharedLink(
            string publicBaseUrl,
            string viewerTwitchClientId = null,
            string viewerAuthRedirectUrl = null,
            int tokenLifetimeHours = 12,
            bool includeAuthQuery = true)
        {
            var baseUrl = NormalizeDashboardUrl(publicBaseUrl);

            var separator = baseUrl.Contains("?") ? "&" : "?";
            var redirectUrl = string.IsNullOrWhiteSpace(viewerAuthRedirectUrl)
                ? baseUrl
                : viewerAuthRedirectUrl.Trim();

            var link = baseUrl;

            if (includeAuthQuery)
            {
                link += separator + "sessionHours=" + Math.Max(1, tokenLifetimeHours);

                if (!string.IsNullOrWhiteSpace(viewerTwitchClientId))
                {
                    link += "&clientId=" + Uri.EscapeDataString(viewerTwitchClientId.Trim()) +
                        "&redirect=" + Uri.EscapeDataString(redirectUrl);
                }
            }

            return link;
        }

        public static string NormalizeDashboardUrl(string publicBaseUrl)
        {
            var baseUrl = string.IsNullOrWhiteSpace(publicBaseUrl)
                ? "http://localhost:8087/dashboard.html"
                : publicBaseUrl.Trim();

            if (!baseUrl.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
            {
                baseUrl = baseUrl.TrimEnd('/') + "/dashboard.html";
            }

            return baseUrl;
        }

        public static void ConfigureDashboardAuth(string viewerTwitchClientId, string viewerAuthRedirectUrl, int tokenLifetimeHours)
        {
            lock (DashboardAuthLock)
            {
                DashboardAuth = new DashboardAuthData
                {
                    ClientId = (viewerTwitchClientId ?? string.Empty).Trim(),
                    RedirectUrl = (viewerAuthRedirectUrl ?? string.Empty).Trim(),
                    SessionHours = Math.Max(1, tokenLifetimeHours)
                };
            }
        }

        private static DashboardAuthData GetDashboardAuthConfigData()
        {
            // Direct visits to the public URL must work before anyone runs !dashboard.
            if (OverlayCommandRouter.FindEnabledCommand("dashboard")?.HandlerConfig is DashboardCommand.Settings settings &&
                !string.IsNullOrWhiteSpace(settings.ViewerTwitchClientId))
            {
                return new DashboardAuthData
                {
                    ClientId = settings.ViewerTwitchClientId.Trim(),
                    RedirectUrl = string.IsNullOrWhiteSpace(settings.ViewerAuthRedirectUrl)
                        ? NormalizeDashboardUrl(settings.PublicDashboardUrl)
                        : settings.ViewerAuthRedirectUrl.Trim(),
                    SessionHours = Math.Max(1, settings.TokenLifetimeHours)
                };
            }

            lock (DashboardAuthLock)
            {
                return new DashboardAuthData
                {
                    ClientId = DashboardAuth.ClientId,
                    RedirectUrl = DashboardAuth.RedirectUrl,
                    SessionHours = Math.Max(1, DashboardAuth.SessionHours)
                };
            }
        }

        public static void NotifyUpdated()
        {
            try
            {
                var snapshot = BuildSnapshot();
                if (snapshot == null)
                {
                    return;
                }

                GlobalHost.ConnectionManager
                    .GetHubContext<CampaignDashboardHub>()
                    .Clients.All.updateDashboard(snapshot);
            }
            catch (Exception ex)
            {
                Log.Exception(nameof(CampaignDashboardHub) + "." + nameof(NotifyUpdated), ex, noRethrow: true);
            }
        }

        private static bool TryGetTokenUser(string token, out string userName)
        {
            if (TryGetToken(token, out var entry))
            {
                userName = entry.UserName;
                return !string.IsNullOrWhiteSpace(userName);
            }

            userName = null;
            return false;
        }

        private static bool TryGetToken(string token, out DashboardToken entry)
        {
            entry = null;
            if (string.IsNullOrWhiteSpace(token))
            {
                return false;
            }

            if (!ViewerTokens.TryGetValue(token.Trim(), out entry) || entry == null)
            {
                return false;
            }

            if (entry.ExpiresAt < DateTime.UtcNow)
            {
                ViewerTokens.TryRemove(token.Trim(), out _);
                return false;
            }

            return !string.IsNullOrWhiteSpace(entry.UserName);
        }

        private static string CreateViewerSession(string userName, int tokenLifetimeHours)
        {
            var token = Guid.NewGuid().ToString("N");
            var hours = tokenLifetimeHours <= 0 ? DefaultTokenLifetime.TotalHours : tokenLifetimeHours;
            ViewerTokens[token] = new DashboardToken
            {
                UserName = userName,
                ExpiresAt = DateTime.UtcNow.AddHours(hours)
            };

            return token;
        }

        private static string NormalizeDashboardCommand(string command)
            => string.Join(" ", (command ?? string.Empty)
                .Trim()
                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));

        private static bool IsAllowedDashboardCommand(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
            {
                return false;
            }

            var parts = command.Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
            var name = parts[0].ToLowerInvariant();
            var args = parts.Length > 1 ? parts[1].Trim().ToLowerInvariant() : string.Empty;

            if ((name == "summon" || name == "power" || name == "heal") && string.IsNullOrEmpty(args))
            {
                return true;
            }

            if (name != "formation")
            {
                return false;
            }

            if (string.IsNullOrEmpty(args))
            {
                return true;
            }

            if (int.TryParse(args, out var formationNumber))
            {
                return formationNumber >= 1 && formationNumber <= 8;
            }

            return args == "detach"
                || args == "attach"
                || args == "charge"
                || args == "hold"
                || args == "follow"
                || args == "front"
                || args == "back"
                || args == "gate"
                || args == "walls";
        }

        private static DashboardSnapshot BuildSnapshot()
        {
            try
            {
                var campaign = Campaign.Current;
                var behavior = TryGetCampaignBehavior<BLTAdoptAHeroCampaignBehavior>();
                if (campaign == null || behavior == null)
                {
                    return null;
                }

                var adoptedHeroes = BLTAdoptAHeroCampaignBehavior.GetAllAdoptedHeroes()
                    .Where(h => h != null)
                    .OrderByDescending(h => h.Level)
                    .ThenByDescending(behavior.GetHeroGold)
                    .ToList();
                var clans = adoptedHeroes
                    .Select(h => h.Clan)
                    .Where(c => c != null)
                    .GroupBy(c => c.StringId)
                    .Select(g => g.First())
                    .OrderBy(c => c.Name?.ToString() ?? c.StringId)
                    .ToList();

                var kingdoms = Kingdom.All
                    .Where(k => k != null && !k.IsEliminated)
                    .OrderByDescending(k => k.CurrentTotalStrength)
                    .ToList();

                var settlements = campaign.Settlements.ToList();
                var wars = BuildWars(kingdoms);

                return new DashboardSnapshot
                {
                    GeneratedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    CampaignDate = CampaignTime.Now.ToString(),
                    IsInMission = Mission.Current != null,
                    Overview = new OverviewData
                    {
                        AdoptedHeroes = adoptedHeroes.Count,
                        Kingdoms = kingdoms.Count,
                        Wars = wars.Count,
                        Towns = settlements.Count(s => s.IsTown),
                        Castles = settlements.Count(s => s.IsCastle),
                        Villages = settlements.Count(s => s.IsVillage),
                        PlayerClan = Hero.MainHero?.Clan?.Name?.ToString() ?? "No clan",
                        PlayerKingdom = Hero.MainHero?.Clan?.Kingdom?.Name?.ToString() ?? "Independent",
                    },
                    AdoptedHeroes = adoptedHeroes.Select(h => BuildHeroData(h, behavior)).ToList(),
                    Clans = clans.Select(c => BuildClanData(c, adoptedHeroes)).ToList(),
                    Kingdoms = kingdoms.Select(BuildKingdomData).ToList(),
                    Wars = wars,
                    Cultures = BuildCultureRows(kingdoms, settlements, adoptedHeroes),
                };
            }
            catch (NullReferenceException)
            {
                return null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
            catch (Exception ex)
            {
                Log.Exception(nameof(CampaignDashboardHub) + "." + nameof(BuildSnapshot), ex, noRethrow: true);
                return null;
            }
        }

        private static HeroData BuildHeroData(Hero hero, BLTAdoptAHeroCampaignBehavior behavior)
        {
            var heroClass = behavior.GetClass(hero);
            var classConfig = GlobalHeroClassConfig.Get();
            var activeStatus = GetActivePowerStatus(hero, heroClass);

            return new HeroData
            {
                HeroId = GetHeroId(hero),
                ViewerName = behavior.GetHeroOwnerName(hero) ?? hero.FirstName?.ToString() ?? hero.Name?.ToString() ?? "Unknown",
                HeroName = hero.Name?.ToString() ?? "Unknown",
                ClassName = heroClass?.Name?.ToString() ?? "No class",
                ClassDescription = heroClass?.Description?.ToString() ?? "No class selected.",
                ClassMount = heroClass?.MountDescription ?? string.Empty,
                ClassLevel = heroClass == null ? 0 : classConfig?.GetHeroClassLevel(hero) ?? 0,
                ClassEquipment = heroClass?.SlotItemNames?.ToList() ?? new List<string>(),
                ActivePowerName = heroClass?.ActivePower?.Name?.ToString() ?? "No active power",
                ActivePowerStatus = activeStatus.status,
                ActivePowerDuration = activeStatus.duration,
                ActivePowerRemaining = activeStatus.remaining,
                Powers = GetPowerData(hero, heroClass),
                FamilyMembers = GetFamilyMembers(hero),
                Culture = hero.Culture?.Name?.ToString() ?? "Unknown",
                ClanId = hero.Clan?.StringId ?? string.Empty,
                Clan = hero.Clan?.Name?.ToString() ?? "No clan",
                Kingdom = hero.Clan?.Kingdom?.Name?.ToString() ?? "Independent",
                Status = GetHeroStatus(hero),
                Location = GetHeroLocation(hero),
                TopSkills = GetTopSkills(hero),
                Skills = GetAllSkills(hero),
                Attributes = GetAllAttributes(hero),
                EquipmentItems = GetEquipmentItems(hero),
                Gold = behavior.GetHeroGold(hero),
                Level = hero.Level,
                Age = (int)Math.Truncate(hero.Age),
                Health = hero.HitPoints,
                MaxHealth = hero.MaxHitPoints,
                Kills = behavior.GetAchievementTotalStat(hero, AchievementStatsData.Statistic.TotalKills),
                Deaths = behavior.GetAchievementTotalStat(hero, AchievementStatsData.Statistic.TotalDeaths),
                Summons = behavior.GetAchievementTotalStat(hero, AchievementStatsData.Statistic.Summons),
                Battles = behavior.GetAchievementTotalStat(hero, AchievementStatsData.Statistic.Battles),
                RetinueCount = behavior.GetRetinue(hero).Count(),
                Retinue2Count = behavior.GetRetinue2(hero).Count(),
                FamilyCount = CountFamily(hero),
            };
        }

        private static (string status, int duration, int remaining) GetActivePowerStatus(Hero hero, HeroClassDef heroClass)
        {
            if (heroClass?.ActivePower == null)
            {
                return ("No active power", 0, 0);
            }

            try
            {
                var duration = heroClass.ActivePower.DurationRemaining(hero);
                if (heroClass.ActivePower.IsActive(hero))
                {
                    return ("Active", (int)Math.Ceiling(duration.duration), (int)Math.Ceiling(duration.remaining));
                }

                var activation = heroClass.ActivePower.CanActivate(hero);
                return activation.canActivate
                    ? ("Ready", (int)Math.Ceiling(duration.duration), 0)
                    : (activation.failReason ?? "Unavailable", (int)Math.Ceiling(duration.duration), 0);
            }
            catch
            {
                return ("Unavailable", 0, 0);
            }
        }

        private static List<HeroData.PowerData> GetPowerData(Hero hero, HeroClassDef heroClass)
        {
            var powers = new List<HeroData.PowerData>();
            if (heroClass == null)
            {
                return powers;
            }

            foreach (var item in heroClass.PassivePower?.Powers ?? new System.Collections.ObjectModel.ObservableCollection<PassivePowerGroupItem>())
            {
                var power = item.Power as HeroPowerDefBase;
                if (power != null)
                {
                    powers.Add(BuildPowerData("Passive", power, item.IsUnlocked(hero), item.Requirements.Select(r => r.ToString())));
                }
            }

            foreach (var item in heroClass.ActivePower?.Powers ?? new System.Collections.ObjectModel.ObservableCollection<ActivePowerGroupItem>())
            {
                var power = item.Power as HeroPowerDefBase;
                if (power != null)
                {
                    powers.Add(BuildPowerData("Active", power, item.IsUnlocked(hero), item.Requirements.Select(r => r.ToString())));
                }
            }

            return powers;
        }

        private static HeroData.PowerData BuildPowerData(
            string group,
            HeroPowerDefBase power,
            bool isUnlocked,
            IEnumerable<string> requirements)
        {
            var requirementList = requirements.Where(r => !string.IsNullOrWhiteSpace(r)).ToList();
            return new HeroData.PowerData
            {
                Group = group,
                Name = power.Name?.ToString() ?? "Unnamed power",
                Description = power.Description?.ToString() ?? string.Empty,
                IsUnlocked = isUnlocked,
                Requirements = requirementList.Count == 0 ? "None" : string.Join(" + ", requirementList),
            };
        }

        private static List<HeroData.FamilyMemberData> GetFamilyMembers(Hero hero)
        {
            var family = new List<(Hero member, string relationship)>();
            if (hero.Spouse != null)
            {
                family.Add((hero.Spouse, "Spouse"));
            }

            if (hero.Father != null)
            {
                family.Add((hero.Father, "Father"));
            }

            if (hero.Mother != null)
            {
                family.Add((hero.Mother, "Mother"));
            }

            foreach (var child in (IEnumerable<Hero>)hero.Children ?? Enumerable.Empty<Hero>())
            {
                family.Add((child, "Child"));
                foreach (var grandchild in (IEnumerable<Hero>)child.Children ?? Enumerable.Empty<Hero>())
                {
                    family.Add((grandchild, "Grandchild"));
                }
            }

            return family
                .Where(entry => entry.member != null)
                .GroupBy(entry => GetHeroId(entry.member))
                .Select(group => BuildFamilyMemberData(group.First().member, group.First().relationship))
                .OrderBy(member => GetRelationshipOrder(member.Relationship))
                .ThenByDescending(member => member.Age)
                .ThenBy(member => member.Name)
                .ToList();
        }

        private static HeroData.FamilyMemberData BuildFamilyMemberData(Hero member, string relationship)
        {
            var options = new List<string> { "View skills" };
            if (relationship == "Spouse")
            {
                options.Add("Rename");
                options.Add("Change appearance");
                options.Add("Have child");
            }
            else if (relationship == "Child")
            {
                options.Add("Rename");
                options.Add("Change appearance");
                if (member.Spouse == null && !member.IsDead)
                {
                    options.Add("Arrange marriage");
                }
            }

            return new HeroData.FamilyMemberData
            {
                HeroId = GetHeroId(member),
                Name = member.Name?.ToString() ?? "Unknown",
                Relationship = relationship,
                Status = GetHeroStatus(member),
                Culture = member.Culture?.Name?.ToString() ?? "Unknown",
                Clan = member.Clan?.Name?.ToString() ?? "No clan",
                Location = GetHeroLocation(member),
                SpouseId = GetHeroId(member.Spouse),
                SpouseName = member.Spouse?.Name?.ToString() ?? "None",
                Age = (int)Math.Truncate(member.Age),
                Health = member.HitPoints,
                MaxHealth = member.MaxHitPoints,
                Skills = GetAllSkills(member),
                Attributes = GetAllAttributes(member),
                AvailableOptions = options,
            };
        }

        private static int GetRelationshipOrder(string relationship)
            => relationship switch
            {
                "Spouse" => 0,
                "Child" => 1,
                "Grandchild" => 2,
                "Father" => 3,
                "Mother" => 3,
                _ => 4,
            };

        private static ClanData BuildClanData(Clan clan, IEnumerable<Hero> adoptedHeroes)
        {
            var config = GlobalCommonConfig.Get();
            var upgradeBehavior = TryGetCampaignBehavior<UpgradeBehavior>();
            var ownedIds = new HashSet<string>(upgradeBehavior?.GetClanUpgrades(clan) ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            var allUpgrades = config?.ClanUpgrades?.ToList() ?? new List<ClanUpgrade>();

            var owned = new List<ClanData.UpgradeData>();
            var available = new List<ClanData.UpgradeData>();
            var locked = new List<ClanData.UpgradeData>();

            foreach (var upgrade in allUpgrades.OrderBy(u => u.Name))
            {
                bool isOwned = ownedIds.Contains(upgrade.ID);
                bool isEligible = IsClanUpgradeEligible(clan, upgrade);
                bool requirementsMet = AreUpgradeRequirementsMet(ownedIds, upgrade);

                var entry = new ClanData.UpgradeData
                {
                    Id = upgrade.ID,
                    Name = upgrade.Name,
                    Description = upgrade.Description,
                    Cost = upgrade.GetCostString(),
                    TierLevel = upgrade.TierLevel,
                    Status = isOwned ? (isEligible ? "Owned" : "Owned (inactive)") : (requirementsMet && isEligible ? "Available" : "Locked"),
                    Reason = GetClanUpgradeReason(clan, upgrade, isOwned, isEligible, requirementsMet),
                };

                if (isOwned)
                {
                    owned.Add(entry);
                }
                else if (requirementsMet && isEligible)
                {
                    available.Add(entry);
                }
                else
                {
                    locked.Add(entry);
                }
            }

            return new ClanData
            {
                ClanId = clan.StringId,
                Name = clan.Name?.ToString() ?? "Unknown clan",
                Leader = clan.Leader?.Name?.ToString() ?? "Unknown",
                LeaderHeroId = GetHeroId(clan.Leader),
                Culture = clan.Culture?.Name?.ToString() ?? "Unknown",
                Kingdom = clan.Kingdom?.Name?.ToString() ?? (clan.IsUnderMercenaryService ? "Mercenary service" : "Independent"),
                Status = GetClanStatus(clan),
                Tier = clan.Tier,
                Renown = (int)Math.Round(clan.Renown),
                Influence = (int)Math.Round(clan.Influence),
                Members = clan.Heroes?.Count ?? 0,
                Parties = clan.WarPartyComponents?.Count ?? 0,
                Settlements = clan.Settlements?.Count ?? 0,
                AdoptedHeroes = adoptedHeroes.Count(h => h.Clan == clan),
                ActiveBonuses = GetClanBonuses(clan),
                OwnedUpgrades = owned,
                AvailableUpgrades = available,
                LockedUpgrades = locked,
                Fiefs = clan.Settlements?
                    .Where(settlement => settlement != null && (settlement.IsTown || settlement.IsCastle))
                    .OrderBy(settlement => settlement.Name?.ToString() ?? settlement.StringId)
                    .Select(BuildFiefData)
                    .ToList() ?? new List<ClanData.FiefData>(),
            };
        }

        private static ClanData.FiefData BuildFiefData(Settlement settlement)
        {
            var town = settlement.Town;
            var buildings = town?.Buildings?.ToList() ?? new List<TaleWorlds.CampaignSystem.Settlements.Buildings.Building>();
            var queue = town?.BuildingsInProgress?.ToList() ?? new List<TaleWorlds.CampaignSystem.Settlements.Buildings.Building>();
            var config = GlobalCommonConfig.Get();
            var upgradeBehavior = TryGetCampaignBehavior<UpgradeBehavior>();
            var ownedIds = new HashSet<string>(upgradeBehavior?.GetFiefUpgrades(settlement) ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            bool isCapital = CapitalBehavior.Current?.IsCapital(settlement, settlement.OwnerClan) == true;
            if (isCapital && settlement.OwnerClan != null)
            {
                ownedIds.UnionWith(CapitalBehavior.Current?.GetCapitalUpgrades(settlement.OwnerClan) ?? new List<string>());
            }

            var ownedUpgrades = new List<ClanData.UpgradeData>();
            var availableUpgrades = new List<ClanData.UpgradeData>();
            var lockedUpgrades = new List<ClanData.UpgradeData>();
            foreach (var upgrade in config?.FiefUpgrades?.OrderBy(item => item.Name) ?? Enumerable.Empty<FiefUpgrade>())
            {
                bool isOwned = ownedIds.Contains(upgrade.ID);
                bool isEligible = (!upgrade.CoastalOnly || settlement.HasPort)
                                  && (!upgrade.CapitalOnly || isCapital);
                bool requirementsMet = AreUpgradeRequirementsMet(ownedIds, upgrade);
                var entry = new ClanData.UpgradeData
                {
                    Id = upgrade.ID,
                    Name = upgrade.Name,
                    Description = upgrade.Description,
                    Cost = upgrade.GetCostString(),
                    TierLevel = upgrade.TierLevel,
                    Status = isOwned ? "Owned" : requirementsMet && isEligible ? "Available" : "Locked",
                    Reason = GetFiefUpgradeReason(upgrade, isOwned, isEligible, requirementsMet),
                };

                if (isOwned)
                {
                    ownedUpgrades.Add(entry);
                }
                else if (requirementsMet && isEligible)
                {
                    availableUpgrades.Add(entry);
                }
                else
                {
                    lockedUpgrades.Add(entry);
                }
            }

            return new ClanData.FiefData
            {
                SettlementId = settlement.StringId,
                Name = settlement.Name?.ToString() ?? "Unknown settlement",
                Type = settlement.IsTown ? "Town" : settlement.IsCastle ? "Castle" : settlement.IsVillage ? "Village" : "Settlement",
                Culture = settlement.Culture?.Name?.ToString() ?? "Unknown",
                Governor = town?.Governor?.Name?.ToString() ?? "None",
                Prosperity = (int)Math.Round(town?.Prosperity ?? 0),
                Loyalty = (int)Math.Round(town?.Loyalty ?? 0),
                Security = (int)Math.Round(town?.Security ?? 0),
                Food = (int)Math.Round(town?.FoodStocks ?? 0),
                Militia = (int)Math.Round(settlement.Militia),
                Garrison = town?.GarrisonParty?.MemberRoster?.TotalHealthyCount ?? 0,
                WallLevel = town?.GetWallLevel() ?? 0,
                ConstructionBoost = town?.BoostBuildingProcess ?? 0,
                ConstructionGold = settlement.OwnerClan?.Leader?.Gold ?? 0,
                Construction = Math.Round(town?.Construction ?? 0, 2),
                Buildings = buildings.Select(building => new ClanData.FiefData.BuildingData
                {
                    Id = building.BuildingType.StringId,
                    Description = building.BuildingType.Explanation?.ToString() ?? string.Empty,
                    ConstructionCost = building.CurrentLevel >= TaleWorlds.CampaignSystem.Settlements.Buildings.BuildingType.MaxLevel
                        || building.BuildingType.IsDailyProject ? 0 : building.GetConstructionCost(),
                    MaxLevel = TaleWorlds.CampaignSystem.Settlements.Buildings.BuildingType.MaxLevel,
                    IsDefault = building.IsCurrentlyDefault,
                    Name = building.Name?.ToString() ?? "Unknown building",
                    Level = building.CurrentLevel,
                    Progress = building.CurrentLevel >= TaleWorlds.CampaignSystem.Settlements.Buildings.BuildingType.MaxLevel
                        ? 100
                        : building.GetConstructionCost() <= 0
                            ? 0
                            : (int)Math.Max(0, Math.Min(100, building.BuildingProgress / building.GetConstructionCost() * 100)),
                    QueuePosition = queue.IndexOf(building) + 1,
                    IsDaily = building.BuildingType?.IsDailyProject == true,
                }).ToList(),
                AvailableOptions = town == null
                    ? new List<string> { "View settlement" }
                    : new List<string> { "Set construction queue", "Change construction boost" },
                OwnedUpgrades = ownedUpgrades,
                AvailableUpgrades = availableUpgrades,
                LockedUpgrades = lockedUpgrades,
            };
        }

        private static string GetFiefUpgradeReason(FiefUpgrade upgrade, bool isOwned, bool isEligible, bool requirementsMet)
        {
            if (isOwned)
            {
                return "Purchased";
            }

            if (!requirementsMet)
            {
                return "Requires: " + string.Join(", ", upgrade.RequiredUpgradeIDs);
            }

            if (!isEligible)
            {
                if (upgrade.CoastalOnly)
                {
                    return "Coastal settlements only";
                }

                if (upgrade.CapitalOnly)
                {
                    return "Active capital only";
                }
            }

            return "Ready to buy";
        }

        private static KingdomData BuildKingdomData(Kingdom kingdom)
        {
            return new KingdomData
            {
                Name = kingdom.Name?.ToString() ?? "Unknown",
                Ruler = kingdom.Leader?.Name?.ToString() ?? kingdom.RulingClan?.Leader?.Name?.ToString() ?? "Unknown",
                Culture = kingdom.Culture?.Name?.ToString() ?? "Unknown",
                Capital = kingdom.RulingClan?.HomeSettlement?.Name?.ToString() ?? "None",
                Color1 = GetKingdomColor(kingdom, true),
                Color2 = GetKingdomColor(kingdom, false),
                Strength = (int)Math.Round(kingdom.CurrentTotalStrength),
                Clans = kingdom.Clans.Count,
                Fiefs = kingdom.Fiefs.Count,
                Towns = kingdom.Fiefs.Count(f => f.IsTown),
                Castles = kingdom.Fiefs.Count(f => f.IsCastle),
                Wars = Kingdom.All.Count(other => other != kingdom && kingdom.IsAtWarWith(other)),
            };
        }

        private static List<WarData> BuildWars(IEnumerable<Kingdom> kingdoms)
        {
            var wars = new List<WarData>();
            foreach (var kingdom in kingdoms)
            {
                foreach (var other in kingdoms)
                {
                    if (kingdom == other || !kingdom.IsAtWarWith(other))
                    {
                        continue;
                    }

                    if (string.CompareOrdinal(kingdom.StringId, other.StringId) >= 0)
                    {
                        continue;
                    }

                    wars.Add(new WarData
                    {
                        KingdomA = kingdom.Name?.ToString() ?? "Unknown",
                        KingdomB = other.Name?.ToString() ?? "Unknown",
                        StrengthA = (int)Math.Round(kingdom.CurrentTotalStrength),
                        StrengthB = (int)Math.Round(other.CurrentTotalStrength),
                    });
                }
            }

            return wars
                .OrderByDescending(w => w.StrengthA + w.StrengthB)
                .ToList();
        }

        private static CultureData BuildCultureData(
            CultureObject culture,
            IEnumerable<Kingdom> kingdoms,
            IEnumerable<Settlement> settlements,
            IEnumerable<Hero> adoptedHeroes)
        {
            return new CultureData
            {
                Name = culture.Name?.ToString() ?? "Unknown",
                Kingdoms = kingdoms.Count(k => k.Culture == culture),
                Clans = Clan.All.Count(c => c != null && !c.IsEliminated && c.Culture == culture),
                Fiefs = settlements.Count(s => s.Culture == culture && (s.IsTown || s.IsCastle || s.IsVillage)),
                Towns = settlements.Count(s => s.Culture == culture && s.IsTown),
                Castles = settlements.Count(s => s.Culture == culture && s.IsCastle),
                Villages = settlements.Count(s => s.Culture == culture && s.IsVillage),
                AdoptedHeroes = adoptedHeroes.Count(h => h.Culture == culture),
            };
        }

        private static List<CultureData> BuildCultureRows(
            IEnumerable<Kingdom> kingdoms,
            IEnumerable<Settlement> settlements,
            IEnumerable<Hero> adoptedHeroes)
        {
            var rows = new List<CultureData>();
            foreach (var culture in CampaignHelpers.MainCultures
                         .Where(c => c != null)
                         .OrderBy(c => c.Name.ToString()))
            {
                if (string.Equals(culture.StringId, "empire", StringComparison.OrdinalIgnoreCase))
                {
                    var empireKingdoms = kingdoms
                        .Where(k => k.Culture == culture)
                        .OrderBy(k => k.Name.ToString())
                        .ToList();

                    foreach (var empireKingdom in empireKingdoms)
                    {
                        rows.Add(BuildEmpireKingdomCultureData(empireKingdom, settlements, adoptedHeroes));
                    }

                    if (empireKingdoms.Count == 0)
                    {
                        rows.Add(BuildCultureData(culture, kingdoms, settlements, adoptedHeroes));
                    }

                    continue;
                }

                rows.Add(BuildCultureData(culture, kingdoms, settlements, adoptedHeroes));
            }

            return rows;
        }

        private static CultureData BuildEmpireKingdomCultureData(
            Kingdom kingdom,
            IEnumerable<Settlement> settlements,
            IEnumerable<Hero> adoptedHeroes)
        {
            return new CultureData
            {
                Name = kingdom.Name?.ToString() ?? "Empire",
                Kingdoms = 1,
                Clans = kingdom.Clans.Count,
                Fiefs = settlements.Count(s => s.OwnerClan?.Kingdom == kingdom && (s.IsTown || s.IsCastle || s.IsVillage)),
                Towns = settlements.Count(s => s.OwnerClan?.Kingdom == kingdom && s.IsTown),
                Castles = settlements.Count(s => s.OwnerClan?.Kingdom == kingdom && s.IsCastle),
                Villages = settlements.Count(s => s.OwnerClan?.Kingdom == kingdom && s.IsVillage),
                AdoptedHeroes = adoptedHeroes.Count(h => h.Clan?.Kingdom == kingdom),
            };
        }

        private static string GetTopSkills(Hero hero)
        {
            var skills = CampaignHelpers.AllSkillObjects
                .OrderByDescending(skill => hero.GetSkillValue(skill))
                .Take(3)
                .Select(skill => $"{SkillXP.GetShortSkillName(skill)} {hero.GetSkillValue(skill)}")
                .ToList();

            return skills.Count == 0 ? "No skills" : string.Join(", ", skills);
        }

        private static List<HeroData.StatData> GetAllSkills(Hero hero)
        {
            return CampaignHelpers.AllSkillObjects
                .Where(skill => skill != null)
                .OrderByDescending(skill => hero.GetSkillValue(skill))
                .ThenBy(skill => skill.Name?.ToString() ?? skill.StringId)
                .Select(skill => new HeroData.StatData
                {
                    Label = skill.Name?.ToString() ?? skill.StringId,
                    Value = hero.GetSkillValue(skill),
                })
                .ToList();
        }

        private static List<HeroData.StatData> GetAllAttributes(Hero hero)
        {
            return CampaignHelpers.AllAttributes
                .Select(attribute => new HeroData.StatData
                {
                    Label = attribute?.Name?.ToString() ?? attribute?.StringId ?? "Unknown",
                    Value = hero.GetAttributeValue(attribute),
                })
                .ToList();
        }

        private static List<HeroData.EquipmentItemData> GetEquipmentItems(Hero hero)
        {
            var items = new List<HeroData.EquipmentItemData>();

            items.AddRange(GetEquipmentItemsForSection(hero.BattleEquipment, "Battle"));
            items.AddRange(GetEquipmentItemsForSection(hero.CivilianEquipment, "Civilian"));

            return items;
        }

        private static IEnumerable<HeroData.EquipmentItemData> GetEquipmentItemsForSection(Equipment equipment, string section)
        {
            foreach (var (element, index) in equipment.YieldEquipmentSlots())
            {
                if (!ShouldShowEquipmentSlot(index))
                {
                    continue;
                }

                yield return new HeroData.EquipmentItemData
                {
                    Section = section,
                    Slot = GetEquipmentSlotName(index),
                    ItemName = GetEquipmentItemName(element),
                    Tags = GetEquipmentItemTags(element),
                };
            }
        }

        private static bool ShouldShowEquipmentSlot(EquipmentIndex index)
            => index is EquipmentIndex.Head
                or EquipmentIndex.Cape
                or EquipmentIndex.Body
                or EquipmentIndex.Gloves
                or EquipmentIndex.Leg
                or EquipmentIndex.Horse
                or EquipmentIndex.HorseHarness
                or EquipmentIndex.Weapon0
                or EquipmentIndex.Weapon1
                or EquipmentIndex.Weapon2
                or EquipmentIndex.Weapon3;

        private static string GetEquipmentSlotName(EquipmentIndex index)
            => index switch
            {
                EquipmentIndex.Head => "Head",
                EquipmentIndex.Cape => "Cape",
                EquipmentIndex.Body => "Body",
                EquipmentIndex.Gloves => "Gloves",
                EquipmentIndex.Leg => "Legs",
                EquipmentIndex.Horse => "Horse",
                EquipmentIndex.HorseHarness => "Harness",
                EquipmentIndex.Weapon0 => "Slot 1",
                EquipmentIndex.Weapon1 => "Slot 2",
                EquipmentIndex.Weapon2 => "Slot 3",
                EquipmentIndex.Weapon3 => "Slot 4",
                _ => index.ToString(),
            };

        private static string GetEquipmentItemName(EquipmentElement element)
        {
            if (element.IsEmpty || element.Item == null)
            {
                return "Empty";
            }

            bool isCustom = IsCustomItemModifierRegistered(element.ItemModifier);
            if (isCustom || element.ItemModifier != null)
            {
                return RewardHelpers.GetItemNameAndModifiers(element);
            }

            return element.Item.Name?.ToString() ?? element.Item.StringId ?? "Unknown item";
        }

        private static List<string> GetEquipmentItemTags(EquipmentElement element)
        {
            var tags = new List<string>();
            if (element.IsEmpty || element.Item == null)
            {
                return tags;
            }

            if (IsCustomItemModifierRegistered(element.ItemModifier))
            {
                tags.Add("Custom");
            }
            else if (element.ItemModifier != null)
            {
                tags.Add("Modified");
            }

            return tags;
        }

        private static string GetHeroId(Hero hero)
            => hero?.StringId
               ?? (hero == null ? string.Empty : $"{hero.Name?.ToString() ?? "hero"}:{hero.Age}:{hero.Level}");

        private static bool AreUpgradeRequirementsMet(HashSet<string> ownedIds, UpgradeBase upgrade)
            => upgrade.RequiredUpgradeIDs == null
               || upgrade.RequiredUpgradeIDs.Count == 0
               || upgrade.RequiredUpgradeIDs.All(ownedIds.Contains);

        private static bool IsClanUpgradeEligible(Clan clan, ClanUpgrade upgrade)
        {
            if (clan == null || upgrade == null)
            {
                return false;
            }

            bool isIndependent = clan.Kingdom == null && !clan.IsUnderMercenaryService;
            var upgradeBehavior = TryGetCampaignBehavior<UpgradeBehavior>();
            bool countIndependentAsLords = upgradeBehavior?.IndependentClansCountAsLords ?? true;
            bool countIndependentAsMercs = upgradeBehavior?.IndependentClansCountAsMercs ?? false;

            if (upgrade.LordOnly)
            {
                if (clan.IsUnderMercenaryService)
                {
                    return false;
                }

                if (isIndependent && !countIndependentAsLords)
                {
                    return false;
                }
            }

            if (upgrade.MercOnly)
            {
                bool qualifies = clan.IsUnderMercenaryService || (isIndependent && countIndependentAsMercs);
                if (!qualifies)
                {
                    return false;
                }
            }

            return true;
        }

        private static string GetClanUpgradeReason(Clan clan, ClanUpgrade upgrade, bool isOwned, bool isEligible, bool requirementsMet)
        {
            if (isOwned)
            {
                return isEligible ? "Purchased" : "Purchased, but currently inactive for this clan state";
            }

            if (!requirementsMet)
            {
                return "Requires: " + string.Join(", ", upgrade.RequiredUpgradeIDs);
            }

            if (!isEligible)
            {
                if (upgrade.LordOnly)
                {
                    return "Only available to lord-style clans";
                }

                if (upgrade.MercOnly)
                {
                    return "Only available to mercenary-style clans";
                }
            }

            return "Ready to buy";
        }

        private static List<ClanData.BonusData> GetClanBonuses(Clan clan)
        {
            var upgradeBehavior = TryGetCampaignBehavior<UpgradeBehavior>();
            if (clan == null || upgradeBehavior == null)
            {
                return new List<ClanData.BonusData>();
            }

            var bonuses = new List<ClanData.BonusData>();
            void AddInt(string label, int value)
            {
                if (value != 0)
                {
                    bonuses.Add(new ClanData.BonusData { Label = label, Value = (value > 0 ? "+" : "") + value });
                }
            }

            void AddFloat(string label, float value, string suffix = "")
            {
                if (Math.Abs(value) > 0.0001f)
                {
                    bonuses.Add(new ClanData.BonusData
                    {
                        Label = label,
                        Value = (value > 0 ? "+" : "") + Math.Round(value, 2) + suffix
                    });
                }
            }

            AddFloat("Renown / day", upgradeBehavior.GetClanRenownDaily(clan));
            AddFloat("Influence / day", upgradeBehavior.GetClanInfluenceDaily(clan));
            AddInt("Party size", upgradeBehavior.GetClanPartySizeBonus(clan));
            AddFloat("Party speed", upgradeBehavior.GetClanPartySpeedBonus(clan));
            AddInt("Retinue size", upgradeBehavior.GetClanRetinueSizeBonus(clan));
            AddInt("Max parties", upgradeBehavior.GetClanPartyAmountBonus(clan));
            AddInt("Max vassals", upgradeBehavior.GetClanMaxVassalsBonus(clan));
            AddInt("Merc income", upgradeBehavior.GetFlatClanMercBonus(clan));

            return bonuses;
        }

        private static string GetClanStatus(Clan clan)
        {
            if (clan == null)
            {
                return "No clan";
            }

            if (clan.IsEliminated)
            {
                return "Eliminated";
            }

            if (clan.IsUnderMercenaryService)
            {
                return "Mercenary";
            }

            if (clan.Kingdom?.RulingClan == clan)
            {
                return "Ruling clan";
            }

            if (clan.Kingdom != null)
            {
                return "Kingdom clan";
            }

            return "Independent";
        }

        private static string GetHeroStatus(Hero hero)
        {
            if (hero.IsDead)
            {
                return "Dead";
            }

            if (hero.IsPrisoner)
            {
                return hero.PartyBelongedToAsPrisoner?.Name?.ToString() is string prison && !string.IsNullOrWhiteSpace(prison)
                    ? "Prisoner at " + prison
                    : "Prisoner";
            }

            if (hero.IsWounded)
            {
                return "Wounded";
            }

            if (hero.Clan?.Kingdom?.Leader == hero)
            {
                return "Kingdom leader";
            }

            if (hero.Clan?.Leader == hero)
            {
                return "Clan leader";
            }

            if (hero.GovernorOf != null)
            {
                return "Governor of " + hero.GovernorOf.Name;
            }

            if (hero.PartyBelongedTo?.LeaderHero == hero)
            {
                return "Leading party";
            }

            return "Active";
        }

        private static string GetHeroLocation(Hero hero)
        {
            if (hero.CurrentSettlement != null)
            {
                return hero.CurrentSettlement.Name?.ToString() ?? "Unknown";
            }

            if (hero.GovernorOf != null)
            {
                return hero.GovernorOf.Name?.ToString() ?? "Unknown";
            }

            if (hero.PartyBelongedToAsPrisoner?.Settlement != null)
            {
                return hero.PartyBelongedToAsPrisoner.Settlement.Name?.ToString() ?? "Unknown";
            }

            if (hero.PartyBelongedTo != null)
            {
                return hero.PartyBelongedTo.Name?.ToString() ?? "Unknown";
            }

            return hero.LastKnownClosestSettlement?.Name?.ToString() ?? "Unknown";
        }

        private static int CountFamily(Hero hero)
        {
            int count = 0;
            if (hero.Spouse != null)
            {
                count++;
            }

            if (hero.Children != null)
            {
                count += hero.Children.Count;
                foreach (var child in hero.Children)
                {
                    if (child.Children != null)
                    {
                        count += child.Children.Count;
                    }
                }
            }

            return count;
        }

        private static string GetKingdomColor(Kingdom kingdom, bool first)
        {
            uint color = first
                ? (kingdom.Color != 0 && (kingdom.Color & 0x00FFFFFF) != 0 ? kingdom.Color : kingdom.RulingClan?.Color ?? 0xFF888888)
                : (kingdom.Color2 != 0 && (kingdom.Color2 & 0x00FFFFFF) != 0 ? kingdom.Color2 : kingdom.RulingClan?.Color2 ?? 0xFF666666);

            return "#" + (color | 0xFF000000).ToString("X8").Substring(2);
        }

        private static TBehavior TryGetCampaignBehavior<TBehavior>() where TBehavior : CampaignBehaviorBase
        {
            try
            {
                return Campaign.Current?.GetCampaignBehavior<TBehavior>();
            }
            catch (NullReferenceException)
            {
                return null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        private static bool IsCustomItemModifierRegistered(ItemModifier itemModifier)
        {
            if (itemModifier == null)
            {
                return false;
            }

            try
            {
                return TryGetCampaignBehavior<BLTCustomItemsCampaignBehavior>()?.IsRegistered(itemModifier) == true;
            }
            catch (NullReferenceException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }
}
