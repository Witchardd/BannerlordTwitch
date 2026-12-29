using System;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Reflection;
using BannerlordTwitch;
using BannerlordTwitch.Helpers;
using BannerlordTwitch.Localization;
using BannerlordTwitch.Util;
using BLTAdoptAHero;
using BLTAdoptAHero.Annotations;
using TaleWorlds.ObjectSystem;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using Helpers;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

namespace BLTAdoptAHero.Actions
{
    [LocDisplayName("{=NGEyUHsh}Clan Management"),
     LocDescription("{=hz2tRydD}Allow viewer to change their clan or make leader decisions"),
     UsedImplicitly]
    public class ClanManagement : HeroCommandHandlerBase
    {
        //private static Harmony harmonyInstance = null;
        //static ClanManagement()
        //{
        //    InitializeHarmony();
        //}

        //private static void InitializeHarmony()
        //{
        //    if (harmonyInstance == null)
        //    {
        //        harmonyInstance = new Harmony("BLTClanManagement");
        //        harmonyInstance.PatchAll();
        //    }
        //}
        [CategoryOrder("Join", 0),
         CategoryOrder("Create", 1),
         CategoryOrder("Lead", 2),
         CategoryOrder("Rename", 3),
         CategoryOrder("Stats", 4),
         CategoryOrder("Party", 5),
         CategoryOrder("Army", 6),
         CategoryOrder("Leave", 7),
         //CategoryOrder("Disband", 6),
         CategoryOrder("Buy Noble Title", 8),
         CategoryOrder("Edit Banner", 9),
         CategoryOrder("Ship", 10),
         CategoryOrder("Home", 11)]
        private class Settings : IDocumentable
        {
            [LocDisplayName("{=pYjIUlTE}Enabled"),
             LocCategory("Join", "{=q5JhpNMF}Join"),
             LocDescription("{=zeD9NYrA}Enable joining clans command"),
             PropertyOrder(1), UsedImplicitly]
            public bool JoinEnabled { get; set; } = true;

            [LocDisplayName("{=jwSrIS8n}Max Heroes"),
             LocCategory("Join", "{=q5JhpNMF}Join"),
             LocDescription("{=nC2MvvB6}Maximum heroes (includes NPC's) before join is disallowed"),
             PropertyOrder(2), UsedImplicitly]
            public int JoinMaxHeroes { get; set; } = 50;

            [LocDisplayName("{=d5WMYSvO}Gold Cost"),
             LocCategory("Join", "{=q5JhpNMF}Join"),
             LocDescription("{=bxuW8r3J}Cost of joining a clan"),
             PropertyOrder(3), UsedImplicitly]
            public int JoinPrice { get; set; } = 150000;

            [LocDisplayName("{=k3ihPbMl}Players Clan?"),
             LocCategory("Join", "{=q5JhpNMF}Join"),
             LocDescription("{=KA3w5CSP}Allow viewers to join the players clan"),
             PropertyOrder(4), UsedImplicitly]
            public bool JoinAllowPlayer { get; set; } = false;

            [LocDisplayName("{=pYjIUlTE}Enabled"),
             LocCategory("Create", "{=9lAIycwE}Create"),
             LocDescription("{=x5aY2Ryn}Enable creating clans command"),
             PropertyOrder(1), UsedImplicitly]
            public bool CreateEnabled { get; set; } = true;

            [LocDisplayName("{=d5WMYSvO}Gold Cost"),
             LocCategory("Create", "{=9lAIycwE}Create"),
             LocDescription("{=KvYA5eAy}Cost of creating a clan"),
             PropertyOrder(2), UsedImplicitly]
            public int CreatePrice { get; set; } = 1000000;

            [LocDisplayName("{=d5WMYSvO}Starting renown"),
             LocCategory("Create", "{=9lAIycwE}Create"),
             LocDescription("{=KvYA5eAy}Starting renown(T1:50, T2:150, T3:350, T4:900, T5:2350, T6:6150)"),
             PropertyOrder(3), UsedImplicitly]
            public int Renown { get; set; } = 100;

            [LocDisplayName("{=pYjIUlTE}Enabled"),
             LocCategory("Lead", "{=TrSSHcbH}Lead"),
             LocDescription("{=KQWPJonx}Enable leading clans command"),
             PropertyOrder(1), UsedImplicitly]
            public bool LeadEnabled { get; set; } = true;

            [LocDisplayName("{=d5WMYSvO}Gold Cost"),
             LocCategory("Lead", "{=TrSSHcbH}Lead"),
             LocDescription("{=7Zqi5Ehg}Cost of leading a clan"),
             PropertyOrder(2), UsedImplicitly]
            public int LeadPrice { get; set; } = 1000000;

            [LocDisplayName("{=xcThCwjr}Challenge Heroes"),
             LocCategory("Lead", "{=TrSSHcbH}Lead"),
             LocDescription("{=LWj6LPyH}Toggle whether or not trying to lead a clan already led by a BLT hero is possible - random chance they win based on skill difference"),
             PropertyOrder(3), UsedImplicitly]
            public bool LeadChallengeHeroes { get; set; } = true;

            [LocDisplayName("{=pYjIUlTE}Enabled"),
             LocCategory("Rename", "{=ugFdRADy}Rename"),
             LocDescription("{=NhJk9hgu}Enable renaming clans command"),
             PropertyOrder(1), UsedImplicitly]
            public bool RenameEnabled { get; set; } = true;

            [LocDisplayName("{=d5WMYSvO}Gold Cost"),
             LocCategory("Rename", "{=ugFdRADy}Rename"),
             LocDescription("{=d2H2BrIG}Cost of renaming a clan"),
             PropertyOrder(2), UsedImplicitly]
            public int RenamePrice { get; set; } = 1000000;

            [LocDisplayName("{=mlayrmHr}Stats"),
             LocCategory("Stats", "{=mlayrmHr}Stats"),
             LocDescription("{=vNGlBZUB}Enable stats command"),
             PropertyOrder(1), UsedImplicitly]
            public bool StatsEnabled { get; set; } = true;

            [LocDisplayName("{=7XUApUQM}Fiefs"),
             LocCategory("Stats", "{=mlayrmHr}Stats"),
             LocDescription("{=KC7IE9Bt}Enable fiefs command"),
             PropertyOrder(2), UsedImplicitly]
            public bool FiefsEnabled { get; set; } = true;

            [LocDisplayName("Enabled"),
             LocCategory("Army", "Army"),
             LocDescription("Enable !clan army commands for independent BLT clans and their member parties."),
             PropertyOrder(1), UsedImplicitly]
            public bool ArmyEnabled { get; set; } = true;

            [LocDisplayName("Gold Cost"),
             LocCategory("Army", "Army"),
             LocDescription("Gold cost to create a clan army made from the leader party plus available clan member parties."),
             PropertyOrder(2), UsedImplicitly]
            public int ArmyPrice { get; set; } = 50000;

            [LocDisplayName("Max Re-issue Attempts"),
             LocCategory("Army", "Army"),
             LocDescription("How many times BLT silently re-issues a drifting clan army order before releasing it."),
             PropertyOrder(3), UsedImplicitly]
            public int ArmyMaxReissueAttempts { get; set; } = 5;

            [LocDisplayName("Army Order Expiry (Days)"),
             LocCategory("Army", "Army"),
             LocDescription("In-game days before a clan army order auto-expires. 0 = no expiry."),
             PropertyOrder(4), UsedImplicitly]
            public float ArmyOrderExpiryDays { get; set; } = 0f;

            [LocDisplayName("Allow Hostile Seizure Without Formal War"),
             LocCategory("Army", "Army"),
             LocDescription("Allow !clan army siege to target non-allied fortifications even when no formal war exists."),
             PropertyOrder(5), UsedImplicitly]
            public bool AllowHostileSeizureWithoutFormalWar { get; set; } = false;

            [LocDisplayName("{=dvp0XkiR}Leave"),
             LocCategory("Leave", "{=dvp0XkiR}Leave"),
             LocDescription("Allow BLTs to leave their clan.   WARNING: Leaving will turn their character into a wanderer, and they may have to buy their Nobility back!"),
             PropertyOrder(1), UsedImplicitly]
            public bool LeaveEnabled { get; set; } = true;

            //[LocDisplayName("{=pYjIUlTE}Enabled"),
            // LocCategory("Disband", "{=TESTING}Disband"),
            // LocDescription("Enable BLTs disbanding an empty clan.   WARNING: Disbanding will turn their character into a wanderer, and they may have to buy their Nobility back!"),
            // PropertyOrder(1), UsedImplicitly]
            //public bool DisbandEnabled { get; set; } = true;

            [LocDisplayName("{=pYjIUlTE}Enabled"),
             LocCategory("Buy Noble Title", "{=moApZJvC}Buy Noble Title"),
             LocDescription("Allow non-noble BLTs to buy their way into being a Lord, allowing their Hero's AI many more clan and kingdom actions.   NOTE: Buying title is needed when joining.Disabling this will simply make BLT's into Lords when joining a clan."),
             PropertyOrder(1), UsedImplicitly]
            public bool BuyTitleEnabled { get; set; } = true;

            [LocDisplayName("{=d5WMYSvO}Gold Cost"),
             LocCategory("Buy Noble Title", "{=moApZJvC}Buy Noble Title"),
             LocDescription("Cost of Becoming a Noble"),
             PropertyOrder(2), UsedImplicitly]
            public int TitlePrice { get; set; } = 200000;

            [LocDisplayName("{=pYjIUlTE}Enabled"),
             LocCategory("Edit Banner", "{=UnFfiM9h}Edit Banner"),
             LocDescription("Edit your banner with a code. Make your banner at https://bannerlord.party/banner"),
             PropertyOrder(1), UsedImplicitly]
            public bool EditBannerEnabled { get; set; } = true;

            [LocDisplayName("{=pYjIUlTE}Enabled"),
             LocCategory("Ship", "{=UnFfiM9h}Ship"),
             LocDescription("Buy ships"),
             PropertyOrder(1), UsedImplicitly]
            public bool BuyShipEnabled { get; set; } = true;

            [LocDisplayName("{=d5WMYSvO}Gold Cost"),
             LocCategory("Ship", "{=moApZJvC}Ship"),
             LocDescription("Cost of buying a light ship. Medium is 2x, Heavy 3x."),
             PropertyOrder(2), UsedImplicitly]
            public int BuyShipPrice { get; set; } = 50000;

            [LocDisplayName("{=pYjIUlTE}Select home"),
             LocCategory("Home", "{=UnFfiM9h}Home"),
             LocDescription("Select home"),
             PropertyOrder(1), UsedImplicitly]
            public bool SelectHome { get; set; } = true;

            public void GenerateDocumentation(IDocumentationGenerator generator)
            {
                var EnabledCommands = new StringBuilder();
                if (JoinEnabled)
                    EnabledCommands = EnabledCommands.Append("{=q5JhpNMF}Join, ".Translate());
                if (CreateEnabled)
                    EnabledCommands = EnabledCommands.Append("{=9lAIycwE}Create, ".Translate());
                if (LeadEnabled)
                    EnabledCommands = EnabledCommands.Append("{=TrSSHcbH}Lead, ".Translate());
                if (RenameEnabled)
                    EnabledCommands = EnabledCommands.Append("{=ugFdRADy}Rename, ".Translate());
                if (StatsEnabled)
                    EnabledCommands = EnabledCommands.Append("{=mlayrmHr}Stats, ".Translate());
                if (FiefsEnabled)
                    EnabledCommands = EnabledCommands.Append("{=7XUApUQM}Fiefs, ".Translate());
                if (ArmyEnabled)
                    EnabledCommands = EnabledCommands.Append("Army, ");
                if (LeaveEnabled)
                    EnabledCommands = EnabledCommands.Append("{=dvp0XkiR}Leave, ".Translate());
                //if (DisbandEnabled)
                //    EnabledCommands = EnabledCommands.Append("{=TESTING}Disband, ".Translate());
                //    Log.ShowInformation("disband");
                if (BuyTitleEnabled)
                    EnabledCommands = EnabledCommands.Append("{=moApZJvC}Buy Noble Title, ".Translate());
                if (EditBannerEnabled)
                    EnabledCommands = EnabledCommands.Append("{=UnFfiM9h}Edit Banner, ".Translate());
                if (BuyShipEnabled)
                    EnabledCommands = EnabledCommands.Append("{=UnFfiM9h}Ship, ".Translate());
                if (SelectHome)
                    EnabledCommands = EnabledCommands.Append("{=UnFfiM9h}Home, ".Translate());
                if (EnabledCommands != null)
                    generator.Value("<strong>Enabled Commands:</strong> {commands}".Translate(("commands", EnabledCommands.ToString().Substring(0, EnabledCommands.ToString().Length - 2))));

                if (JoinEnabled)
                    generator.Value("<strong>" +
                                    "Join Config: " +
                                    "</strong>" +
                                    "Max Heroes={maxHeroes}, ".Translate(("maxHeroes", JoinMaxHeroes)) +
                                    "Price={price}{icon}, ".Translate(("price", JoinPrice.ToString()), ("icon", Naming.Gold)) +
                                    "Allow Join Players Clan?={allowPlayer}".Translate(("allowPlayer", JoinAllowPlayer.ToString())));
                if (CreateEnabled)
                    generator.Value("<strong>" +
                                    "Create Config: " +
                                    "</strong>" +
                                    "Price={price}{icon}, ".Translate(("price", CreatePrice.ToString()), ("icon", Naming.Gold)) +
                                    "Renown={renown}, ".Translate(("renown", Renown)));
                if (LeadEnabled)
                    generator.Value("<strong>" +
                                    "Lead Config: " +
                                    "</strong>" +
                                    "Price={price}{icon}, ".Translate(("price", LeadPrice.ToString()), ("icon", Naming.Gold)) +
                                    "Challenge Heroes?={challengeHeroes}".Translate(("challengeHeroes", LeadChallengeHeroes.ToString())));
                if (RenameEnabled)
                    generator.Value("<strong>" +
                                    "Rename Config: " +
                                    "</strong>" +
                                    "Price={price}{icon}".Translate(("price", RenamePrice.ToString()), ("icon", Naming.Gold)));
                if (ArmyEnabled)
                {
                    generator.Value("<strong>Army Commands:</strong> !clan army create / status / patrol [fief] / siege [fief] / recall / release / disband");
                    generator.Value("<strong>Army Config: </strong>" +
                                    "Price={price}{icon}, ".Translate(("price", ArmyPrice.ToString()), ("icon", Naming.Gold)) +
                                    $"Max Re-issue Attempts={ArmyMaxReissueAttempts}, " +
                                    $"Order Expiry Days={ArmyOrderExpiryDays}, " +
                                    $"Hostile Seizure Without Formal War={AllowHostileSeizureWithoutFormalWar}");
                }
                if (BuyTitleEnabled)
                    generator.Value("<strong>" +
                                    "Buy Noble Title Config: " +
                                    "</strong>" +
                                    "Price={price}{icon}".Translate(("price", TitlePrice.ToString()), ("icon", Naming.Gold)));
                if (EditBannerEnabled)
                    generator.Value("<strong>" +
                                    "Create a banner:" +
                                    "</strong>" +
                                    "(bannerlord.party/banner/)\n" +
                                    "For long banners: !clan banner start -> !clan banner {code} (repeat) -> !clan banner end");
                if (BuyShipEnabled)
                    generator.Value("<strong>" +
                                    "Ship: " +
                                    "</strong>" +
                                    "Light/Medium/Heavy" +
                                    "Price={price}{icon}".Translate(("price", BuyShipPrice.ToString()), ("icon", Naming.Gold)));
            }
        }
        public override Type HandlerConfigType => typeof(Settings);
        //private string ConvertPastebinUrlToRaw(string url)
        //{
        //    if (url.Contains("pastes.io/"))
        //    {
        //        return url.Replace("pastes.io/", "pastes.io/raw/");
        //    }
        //    if (url.Contains("pastesio/"))
        //    {
        //        return url.Replace("pastesio/", "pastes.io/raw/");
        //    }

        //    return url;
        //}

        protected override void ExecuteInternal(Hero adoptedHero, ReplyContext context, object config, Action<string> onSuccess, Action<string> onFailure)
        {
            if (config is not Settings settings) return;
            //var adoptedHero = BLTAdoptAHeroCampaignBehavior.Current.GetAdoptedHero(context.UserName);
            if (adoptedHero == null)
            {
                onFailure(AdoptAHero.NoHeroMessage);
                return;
            }
            if (Mission.Current != null)
            {
                onFailure("{=MPTOZqMS}You cannot manage your clan, as a mission is active!".Translate());
                return;
            }
            //This is deemed annoying and unnecessary in the community, especially since you can't effect being captured or released at all through clan commands, so there are very few possible conflicts or errors from this.
            //if (adoptedHero.HeroState == Hero.CharacterStates.Prisoner)
            //{
            //    onFailure("{=oxNqBy4k}You cannot manage your clan, as you are a prisoner!".Translate());
            //    return;
            //}

            if (context.Args.IsEmpty())
            {
                if (adoptedHero.Clan == null)
                {
                    onFailure("{=B86KnTcu}You are not in a clan".Translate());
                    return;
                }
                onSuccess("{=xMSAI7HK}Your clan is {clanName}".Translate(("clanName", adoptedHero.Clan.Name.ToString())));
                return;
            }

            var splitArgs = context.Args.Split(' ');
            var command = splitArgs[0];
            var desiredName = string.Join(" ", splitArgs.Skip(1)).Trim();
            // Special case: !clan buy title
            if (command.Equals("buy", StringComparison.OrdinalIgnoreCase) &&
                splitArgs.Length > 1 &&
                splitArgs[1].Equals("title", StringComparison.OrdinalIgnoreCase))
            {
                command = "buy title";
            }
            var bannerCodeOrUrl = desiredName;

            string joinCommand = "{=I2jEHyAY}join".Translate();
            string createCommand = "{=ymJh4yMY}create".Translate();
            string leadCommand = "{=pumBg7sU}lead".Translate();
            string renameCommand = "{=ek75vkTT}rename".Translate();
            string statsCommand = "{=VB2W7FoL}stats".Translate();
            string partyCommand = "{=iXrUl79z}party".Translate();
            string fiefsCommand = "{=D909bAhX}fiefs".Translate();
            string armyCommand = "army";
            string leaveCommand = "{=0oxt9iXm}leave".Translate();
            //string disbandCommand = "{=TESTING}disband".Translate();
            string buytitleCommand = "{=jk3WfmjK}buy title".Translate();
            string bannerCommand = "{=15vWZKaM}banner".Translate();
            string shipCommand = "ship";
            string homeCommand = "home";

            switch (command.ToLower())
            {
                case var _ when command.ToLower() == joinCommand:
                    HandleJoinCommand(settings, adoptedHero, desiredName, onSuccess, onFailure);
                    break;
                case var _ when command.ToLower() == createCommand:
                    HandleCreateCommand(settings, adoptedHero, desiredName, onSuccess, onFailure);
                    break;
                case var _ when command.ToLower() == leadCommand:
                    HandleLeadCommand(settings, adoptedHero, onSuccess, onFailure);
                    break;
                case var _ when command.ToLower() == renameCommand:
                    HandleRenameCommand(settings, adoptedHero, desiredName, onSuccess, onFailure);
                    break;
                case var _ when command.ToLower() == statsCommand:
                    HandleStatsCommand(settings, adoptedHero, onSuccess, onFailure);
                    break;
                case var _ when command.ToLower() == partyCommand:
                    HandlePartyCommand(settings, adoptedHero, onSuccess, onFailure);
                    break;
                case var _ when command.ToLower() == armyCommand:
                    HandleArmyCommand(settings, adoptedHero, desiredName, onSuccess, onFailure);
                    break;
                case var _ when command.ToLower() == fiefsCommand:
                    HandleFiefsCommand(settings, adoptedHero, onSuccess, onFailure);
                    break;
                case var _ when command.ToLower() == leaveCommand:
                    HandleLeaveCommand(settings, adoptedHero, onSuccess, onFailure);
                    break;
                //case var _ when command.ToLower() == disbandCommand:
                //    HandleDisbandCommand(settings, adoptedHero, onSuccess, onFailure);
                //    break;
                case var _ when command.ToLower() == buytitleCommand:
                    HandleBuyTitleCommand(settings, adoptedHero, onSuccess, onFailure);
                    break;
                case var _ when command.ToLower() == bannerCommand:
                    {
                        string bannerCode = bannerCodeOrUrl;
                        //if (bannerCodeOrUrl.StartsWith("https://pastes.io/", StringComparison.OrdinalIgnoreCase) || bannerCodeOrUrl.StartsWith("https://pastesio/", StringComparison.OrdinalIgnoreCase))
                        //{
                        //    bannerCodeOrUrl = ConvertPastebinUrlToRaw(bannerCodeOrUrl);
                        //    try
                        //    {
                        //        using var client = new HttpClient();
                        //        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
                        //        bannerCode = client.GetStringAsync(bannerCodeOrUrl).GetAwaiter().GetResult().Trim();
                        //    }
                        //    catch (Exception ex)
                        //    {
                        //        onFailure($"Failed to fetch banner code from URL: {ex.Message}");
                        //        return;
                        //    }
                        //}

                        HandleBannerCommand(settings, adoptedHero, bannerCode, onSuccess, onFailure);
                        break;
                    }
                case var _ when command.ToLower() == shipCommand:
                    HandleShipCommand(settings, adoptedHero, desiredName, onSuccess, onFailure);
                    break;
                case var _ when command.ToLower() == homeCommand:
                    HandleHomeCommand(settings, adoptedHero, desiredName, onSuccess, onFailure);
                    break;
                default:
                    onFailure("{=pkzDqw18}Invalid or empty clan action, try (join/create/lead/rename/stats/party/army/fiefs/leave/buy title/banner/ship/home)".Translate());
                    break;
            }
        }

        private void HandleJoinCommand(Settings settings, Hero adoptedHero, string desiredName, Action<string> onSuccess, Action<string> onFailure)
        {
            if (!settings.JoinEnabled)
            {
                onFailure("{=VupTnRNX}Joining clans is disabled".Translate());
                return;
            }
            if (adoptedHero.IsClanLeader)
            {
                onFailure("{=OrBEbanC}You cannot join another clan as you are the leader of your clan".Translate());
                return;
            }
            if (string.IsNullOrWhiteSpace(desiredName))
            {
                onFailure("{=3ktTpCyC}(join) (clan name)".Translate());
                return;
            }

            var desiredClan = CampaignHelpers.AllHeroes.Select(h => h.Clan).Distinct().FirstOrDefault(c => c?.Name.ToString().Equals(desiredName, StringComparison.OrdinalIgnoreCase) == true);
            if (desiredClan == null)
            {
                onFailure("{=xylTvKyE}Could not find the clan with the name {name}".Translate(("name", desiredName)));
                return;
            }
            if (desiredClan == adoptedHero.Clan)
            {
                onFailure("You already belong to that clan.");
                return;
            }
            if (BLTClanBehavior.Current == null)
            {
                onFailure("Clan parties are unavailable until the campaign is ready.");
                return;
            }
            if (desiredClan.Heroes.Count >= settings.JoinMaxHeroes)
            {
                onFailure("{=aoxW7fmn}The clan {name} is full".Translate(("name", desiredName)));
                return;
            }
            if (desiredClan == Hero.MainHero.Clan && !settings.JoinAllowPlayer)
            {
                onFailure("{=jptOPf36}Joining the players clan is disabled".Translate());
                return;
            }
            if (BLTAdoptAHeroCampaignBehavior.Current.GetHeroGold(adoptedHero) < settings.JoinPrice)
            {
                onFailure(Naming.NotEnoughGold(settings.JoinPrice, BLTAdoptAHeroCampaignBehavior.Current.GetHeroGold(adoptedHero)));
                return;
            }

            BLTAdoptAHeroCampaignBehavior.Current.ChangeHeroGold(adoptedHero, -settings.JoinPrice, true);
            if (desiredClan == Clan.PlayerClan)
            {
                // Player-clan members must be added as companions. Assigning only
                // Hero.Clan leaves an orphaned clan reference which Bannerlord
                // removes from the companion roster during later reconciliation.
                AddCompanionAction.Apply(desiredClan, adoptedHero);
            }
            else
            {
                adoptedHero.CompanionOf = null;
                adoptedHero.Clan = desiredClan;
            }
            BLTClanBehavior.Current.GrantJoinedParty(adoptedHero);
            bool partyCreated = false;
            try { partyCreated = BLTClanBehavior.TryCreateJoinedParty(adoptedHero); }
            catch (Exception ex) { Log.Trace($"Joined party creation deferred for {adoptedHero.Name}: {ex.Message}"); }
            onSuccess("{=T7U1Piwx}Joined clan {name}".Translate(("name", desiredName)) +
                (partyCreated ? " Your party is ready, with an additional clan party slot." :
                    " Your additional party slot is reserved. Your party will form when you are free and ready to lead."));
            Log.ShowInformation("{=WseRTV8W}{heroName} has joined clan {clanName}!".Translate(("heroName", adoptedHero.Name.ToString()), ("clanName", adoptedHero.Clan.Name.ToString())), adoptedHero.CharacterObject, Log.Sound.Horns2);
            if (desiredClan != Clan.PlayerClan
                && !settings.BuyTitleEnabled
                && adoptedHero.Occupation != Occupation.Lord
                && adoptedHero.Clan != null)
            {
                onFailure("{=6yQUu78N}{heroName} has become a noble!".Translate(("heroName", adoptedHero.Name.ToString())));
                adoptedHero.SetNewOccupation(Occupation.Lord);
            }
        }

        private void HandleCreateCommand(Settings settings, Hero adoptedHero, string desiredName, Action<string> onSuccess, Action<string> onFailure)
        {
            if (!settings.CreateEnabled)
            {
                onFailure("{=drmqcbE2}Creating clans is disabled".Translate());
                return;
            }
            if (adoptedHero.IsClanLeader)
            {
                onFailure("{=zZYHVBZ6}You cannot create another clan as you are the leader of your clan".Translate());
                return;
            }
            if (string.IsNullOrWhiteSpace(desiredName))
            {
                onFailure("{=6vTxAMVx}(create) (clan name)".Translate());
                return;
            }
            if (adoptedHero.PartyBelongedTo == Hero.MainHero.PartyBelongedTo || (adoptedHero.PartyBelongedTo != null && Clan.PlayerClan.WarPartyComponents.Select(w => w.MobileParty).Contains(adoptedHero.PartyBelongedTo)))
            {
                onFailure("{=TESTING}You cannot create a clan while in the players party".Translate());
                return;
            }
            

            var fullClanName = $"[BLT Clan] {desiredName}";
            var existingClan = CampaignHelpers.AllHeroes.Select(h => h.Clan).Distinct().FirstOrDefault(c => c?.Name.ToString().Equals(fullClanName, StringComparison.OrdinalIgnoreCase) == true);
            if (existingClan != null)
            {
                onFailure("{=Aae45bKp}A clan with the name {name} already exists".Translate(("name", desiredName)));
                return;
            }
            if (BLTAdoptAHeroCampaignBehavior.Current.GetHeroGold(adoptedHero) < settings.CreatePrice)
            {
                onFailure(Naming.NotEnoughGold(settings.CreatePrice, BLTAdoptAHeroCampaignBehavior.Current.GetHeroGold(adoptedHero)));
                return;
            }

            BLTAdoptAHeroCampaignBehavior.Current.ChangeHeroGold(adoptedHero, -settings.CreatePrice, true);
            if (adoptedHero.Clan == Clan.PlayerClan)
            {
                adoptedHero.CompanionOf = null;
            }
            var newClan = Clan.CreateClan(fullClanName);
            newClan.ChangeClanName(new TextObject(fullClanName), new TextObject(fullClanName));
            newClan.Culture = adoptedHero.Culture;
            newClan.Banner = Banner.CreateRandomBanner();
            //newClan.Initialize(new TextObject(fullClanName), new TextObject(fullClanName), clanCulture, clanBanner);
            newClan.Kingdom = null;
            newClan.AddRenown(settings.Renown, false);
            newClan.SetInitialHomeSettlement(Settlement.All.Where(s => s.Culture == adoptedHero.Culture).SelectRandom() ?? (Settlement.All.SelectRandom()));
            adoptedHero.Clan = newClan;
            if ((adoptedHero.Occupation != Occupation.Lord) && (adoptedHero.Clan != null))
            {
                onSuccess("{=vBmuM0Hn}{heroName} has become a noble!".Translate(("heroName", adoptedHero.Name.ToString())));
                adoptedHero.SetNewOccupation(Occupation.Lord);
            }
            newClan.SetLeader(adoptedHero);
            newClan.IsNoble = true;
            CampaignEventDispatcher.Instance.OnClanCreated(newClan, false);

            adoptedHero.Gold = 50000;
             

            if (!CampaignHelpers.IsEncyclopediaBookmarked(newClan))
                CampaignHelpers.AddEncyclopediaBookmarkToItem(newClan);
            onSuccess("{=omDrEeDx}Created and leading clan {name}".Translate(("name", fullClanName)));
            Log.ShowInformation("{=TsmDfvuz}{heroName} has created and is leading clan {clanName}!".Translate(("heroName", adoptedHero.Name.ToString()), ("clanName", adoptedHero.Clan.Name.ToString())), adoptedHero.CharacterObject, Log.Sound.Horns2);
            //ChangeClanLeaderAction.ApplyWithSelectedNewLeader(newClan, adoptedHero);

            if (adoptedHero?.PartyBelongedTo?.Party?.MobileParty == null && !adoptedHero.IsPartyLeader)
            {
                var newParty = Helpers.MobilePartyHelper.CreateNewClanMobileParty(adoptedHero, newClan);
                
                var retinue = BLTAdoptAHeroCampaignBehavior.Current.GetRetinue(adoptedHero).ToList();
                var retinue2 = BLTAdoptAHeroCampaignBehavior.Current.GetRetinue2(adoptedHero).ToList();
                if (newParty != null)
                {
                    foreach (var retinueTroop in retinue)
                    {
                        if (retinueTroop != null)
                        {
                            newParty.MemberRoster.AddToCounts(retinueTroop, 1);
                        }
                    }
                    foreach (var retinue2Troop in retinue2)
                    {
                        if (retinue2Troop != null)
                        {
                            newParty.MemberRoster.AddToCounts(retinue2Troop, 1);
                        }
                    }
                    float num = 2f * Campaign.Current.EstimatedAverageLordPartySpeed * (float)CampaignTime.HoursInDay;
                    foreach (Settlement settlement in Campaign.Current.Settlements)
                    {
                        if (settlement.IsVillage)
                        {
                            float num2;
                            float distance = Campaign.Current.Models.MapDistanceModel.GetDistance(newParty, settlement, false, newParty.NavigationCapability, out num2);
                            if (distance < num)
                            {
                                foreach (ValueTuple<ItemObject, float> valueTuple in settlement.Village.VillageType.Productions)
                                {
                                    ItemObject item = valueTuple.Item1;
                                    float item2 = valueTuple.Item2;
                                    float num3 = (item.ItemType == ItemObject.ItemTypeEnum.Horse && item.HorseComponent.IsRideable && !item.HorseComponent.IsPackAnimal) ? 7f : (item.IsFood ? 0.1f : 0f);
                                    float num4 = ((float)newParty.MemberRoster.TotalManCount + 2f) / 200f;
                                    float num5 = 1f - distance / num;
                                    int num6 = MBRandom.RoundRandomized(num3 * item2 * num5 * num4);
                                    if (num6 > 0)
                                    {
                                        newParty.ItemRoster.AddToCounts(item, num6);
                                    }
                                }
                            }
                        }
                    }
                }
                //onSuccess("Party created");
            }
        }

        private void HandleLeadCommand(Settings settings, Hero adoptedHero, Action<string> onSuccess, Action<string> onFailure)
        {
            if (!settings.LeadEnabled)
            {
                onFailure("{=OVxeTkYW}Leading clans is disabled".Translate());
                return;
            }
            if (adoptedHero.Clan == null)
            {
                onFailure("{=xH2geJ28}You are not in a clan".Translate());
                return;
            }
            if (adoptedHero.Clan == Hero.MainHero.Clan)
            {
                onFailure("{=jGg5q1JD}You cannot lead the players clan".Translate());
                return;
            }
            if (adoptedHero.IsClanLeader)
            {
                onFailure("{=cRpqnI3B}You are already the leader of your clan".Translate());
                return;
            }
            if ((adoptedHero.Occupation != Occupation.Lord) && (!settings.BuyTitleEnabled))
            {
                onFailure("{=xjAujM6b}You must be a noble to usurp a clan!".Translate());
                return;
            }
            if (BLTAdoptAHeroCampaignBehavior.Current.GetHeroGold(adoptedHero) < settings.LeadPrice)
            {
                onFailure(Naming.NotEnoughGold(settings.LeadPrice, BLTAdoptAHeroCampaignBehavior.Current.GetHeroGold(adoptedHero)));
                return;
            }
            if (adoptedHero.Clan.Leader.Name.Contains(BLTAdoptAHeroModule.Tag) || adoptedHero.Clan.Leader.Name.Contains(BLTAdoptAHeroModule.DevTag))
            {
                if (!settings.LeadEnabled)
                {
                    onFailure("{=L7PFIoD6}Leading clans led by other BLT Heroes is disabled".Translate());
                    return;
                }
                Hero oldLeader = adoptedHero.Clan.Leader;
                if (MBRandom.RandomInt(0, 10) < MBMath.ClampInt(oldLeader.Level - adoptedHero.Level, 0, 10))
                {
                    BLTAdoptAHeroCampaignBehavior.Current.ChangeHeroGold(adoptedHero, -settings.LeadPrice, true);
                    onFailure("{=PlG3BI1y}You have been bested in battle by {oldLeader} and failed to lead your clan".Translate(("oldLeader", oldLeader.Name.ToString())));
                    return;
                }
                else
                {
                    BLTAdoptAHeroCampaignBehavior.Current.ChangeHeroGold(adoptedHero, -settings.LeadPrice, true);
                    adoptedHero.Clan.SetLeader(adoptedHero);
                    Log.ShowInformation("{=ZCYqf89T}{heroName} has usurped {oldLeader} and is now leading clan {clanName}!".Translate(("heroName", adoptedHero.Name.ToString()), ("oldLeader", oldLeader.Name.ToString()), ("clanName", adoptedHero.Clan.Name.ToString())), adoptedHero.CharacterObject, Log.Sound.Horns2);
                    onSuccess("{=nDZKenCx}You have successfully taken over the leadership of your clan".Translate());
                    return;
                }
            }
            BLTAdoptAHeroCampaignBehavior.Current.ChangeHeroGold(adoptedHero, -settings.LeadPrice, true);
            ChangeClanLeaderAction.ApplyWithSelectedNewLeader(adoptedHero.Clan, adoptedHero);
            onSuccess("{=MbMibbNm}You are now the leader of your clan".Translate());
            Log.ShowInformation("{=Zc5EPvQU}{heroName} is now leading clan {clanName}!".Translate(("heroName", adoptedHero.Name.ToString()), ("clanName", adoptedHero.Clan.Name.ToString())), adoptedHero.CharacterObject, Log.Sound.Horns2);
        }

        private void HandleRenameCommand(Settings settings, Hero adoptedHero, string desiredName, Action<string> onSuccess, Action<string> onFailure)
        {
            if (!settings.RenameEnabled)
            {
                onFailure("{=4pDk2rNm}Renaming clans is disabled".Translate());
                return;
            }
            if (string.IsNullOrWhiteSpace(desiredName))
            {
                onFailure("{=vjHYEbRR}(rename) (clan name)".Translate());
                return;
            }
            if (!adoptedHero.IsClanLeader)
            {
                onFailure("{=jQZ93EID}You are not the leader of your clan".Translate());
                return;
            }
            if (BLTAdoptAHeroCampaignBehavior.Current.GetHeroGold(adoptedHero) < settings.RenamePrice)
            {
                onFailure(Naming.NotEnoughGold(settings.RenamePrice, BLTAdoptAHeroCampaignBehavior.Current.GetHeroGold(adoptedHero)));
                return;
            }

            BLTAdoptAHeroCampaignBehavior.Current.ChangeHeroGold(adoptedHero, -settings.RenamePrice, true);
            var fullClanName = $"[BLT Clan] {desiredName}";
            var oldName = adoptedHero.Clan.Name.ToString();
            adoptedHero.Clan.ChangeClanName(new TextObject(fullClanName), new TextObject(fullClanName));
            onSuccess("{=hNtBu8rx}Renamed clan to {name}".Translate(("name", fullClanName)));
            Log.ShowInformation("{=d3tUyvv3}{heroName} has renamed clan {oldName} to {clanName}!".Translate(("heroName", adoptedHero.Name.ToString()), ("oldName", oldName), ("clanName", adoptedHero.Clan.Name.ToString())), adoptedHero.CharacterObject, Log.Sound.Horns2);
        }

        private void HandleStatsCommand(Settings settings, Hero adoptedHero, Action<string> onSuccess, Action<string> onFailure)
        {
            if (!settings.StatsEnabled)
            {
                onFailure("{=9XKKVMKf}Clan stats is disabled".Translate());
                return;
            }
            if (adoptedHero.Clan == null)
            {
                onFailure("{=yPeUCq8t}You are not in a clan".Translate());
                return;
            }

            var clanStats = new StringBuilder();
            clanStats.Append("{=Ki8jvwkw}Clan Name: {name} | ".Translate(("name", adoptedHero.Clan.Name.ToString())));
            clanStats.Append("{=sZcYhSOL}Leader: {leader} | ".Translate(("leader", adoptedHero.Clan.Leader.Name.ToString())));
            if (adoptedHero.Clan.Kingdom != null)
            {
                clanStats.Append("{=ch83d8zT}Kingdom: {kingdom} | ".Translate(("kingdom", adoptedHero.Clan.Kingdom.Name.ToString())));
                clanStats.Append("{=6VFGXqRe}Influence: {influence} | ".Translate(("influence", Math.Round(adoptedHero.Clan.Influence).ToString())));
                if (adoptedHero.Clan.IsUnderMercenaryService)
                {
                    string mercGold = (adoptedHero.Clan.MercenaryAwardMultiplier * Math.Round(adoptedHero.Clan.Influence / 5f)).ToString() + "/" + adoptedHero.Clan.MercenaryAwardMultiplier.ToString();
                    clanStats.Append("{=PbxexPi9}Mercenary💰: {mercenary} | ".Translate(("mercenary", mercGold)));
                }
            }
            clanStats.Append("{=Sg11nEUe}Tier: {tier}({renown}) | ".Translate(("tier", adoptedHero.Clan.Tier.ToString()), ("renown", Math.Round(adoptedHero.Clan.Renown).ToString())));
            clanStats.Append("{=ZFGikYn8}Strength: {strength} | ".Translate(("strength", Math.Round(adoptedHero.Clan.CurrentTotalStrength).ToString())));
            if (adoptedHero.IsPrisoner && adoptedHero.PartyBelongedToAsPrisoner.IsMobile)
                clanStats.Append("{=zVDODxiN}Prisoner: {prisoner} | ".Translate(("prisoner", adoptedHero.PartyBelongedToAsPrisoner.Name.ToString())));
            if (adoptedHero.IsPrisoner && adoptedHero.PartyBelongedToAsPrisoner.IsSettlement)
                clanStats.Append("{=zVDODxiN}Prisoner: {prisoner} | ".Translate(("prisoner", adoptedHero.PartyBelongedToAsPrisoner.Settlement.Name.ToString())));
            int income = Campaign.Current.Models.ClanFinanceModel.CalculateClanGoldChange(adoptedHero.Clan).RoundedResultNumber;
            clanStats.Append("{=SDVLj0nw}Wealth: {wealth}({income}) | ".Translate(("wealth", adoptedHero.Clan.Leader.Gold.ToString()),("income", (income > 0 ? "+" : "")+income)));
            clanStats.Append("{=eHJYAZha}Members: {members} ".Translate(("members", adoptedHero.Clan.Heroes.Count.ToString())));
            int parties = 0;
            int ships = 0;
            if (adoptedHero.Clan.WarPartyComponents.Count > 0)
            {
                foreach (var partyComponent in adoptedHero.Clan.WarPartyComponents)
                {
                    MobileParty party = partyComponent.MobileParty;

                    if (party == null || party.LeaderHero == null) continue;

                    if (party.IsLordParty) parties += 1;
                    ships += party.Ships.Count;
                }
            }
            clanStats.Append("{=Ib213Hp9}| Parties: {cparties}/{mparties} | ".Translate(("cparties", parties), ("mparties", adoptedHero.Clan.WarPartyLimit)));
            clanStats.Append("{=TESTING}Ships: {ships} ".Translate(("ships", ships)));
            if (adoptedHero.Clan.Fiefs.Count >= 1)
            {
                int townCount = 0;
                int castleCount = 0;
                foreach (var settlement in adoptedHero.Clan.Fiefs)
                {
                    if (!settlement.IsCastle)
                    {
                        townCount++;
                    }
                    if (settlement.IsCastle)
                    {
                        castleCount++;
                    }
                }
                clanStats.Append("{=BwuFSJU1}| Towns: {towns} | ".Translate(("towns", (object)townCount)));
                clanStats.Append("{=0rMNNQ7R}Castles: {castles}".Translate(("castles", (object)castleCount)));
            }
            onSuccess("{=TESTING}{stats}".Translate(("stats", clanStats.ToString())));
        }

        private void HandlePartyCommand(Settings settings, Hero adoptedHero, Action<string> onSuccess, Action<string> onFailure)
        {
            var partyStats = new StringBuilder();
            if (!settings.StatsEnabled)
            {
                onFailure("{=9XKKVMKf}Clan stats is disabled".Translate());
                return;
            }
            if (adoptedHero.Clan == null)
            {
                onFailure("{=yPeUCq8t}You are not in a clan".Translate());
                return;
            }
            int count = 0;
            var parties = adoptedHero.Clan.WarPartyComponents;
            var vassals = VassalBehavior.Current?.GetVassalClans(adoptedHero.Clan);
            partyStats.Append($"{adoptedHero.Clan.Name}:");
            foreach (var wparty in parties)
            {
                var party1 = wparty?.MobileParty;
                if (party1 == null || party1.LeaderHero == null)
                    continue;
                count += 1;
                partyStats.Append($"Party({count})[Leader:{party1.LeaderHero.FirstName} - Troops:{party1.MemberRoster.TotalHealthyCount}] | ");
            }
            if (count == 0)
            {
                partyStats.Append("No parties | ");
            }
            if (vassals.Count > 0)
            {
                foreach (Clan vassal in vassals)
                {
                    int vcount = 0;
                    var vparties = vassal.WarPartyComponents;
                    partyStats.Append($"{vassal.Name}:");
                    foreach (var vparty in vparties)
                    {
                        var party2 = vparty?.MobileParty;
                        if (party2 == null || party2.LeaderHero == null)
                            continue;
                        vcount += 1;
                        partyStats.Append($"Party({vcount})[Leader:{party2.LeaderHero.FirstName} - Troops:{party2.MemberRoster.TotalHealthyCount}] | ");
                    }
                    if (vcount == 0)
                    {
                        partyStats.Append("No parties | ");
                    }
                }
            }

            string partyString = partyStats.ToString().TrimEnd('|', ' ');

            onSuccess(partyString);
        }

        private void HandleArmyCommand(Settings settings, Hero adoptedHero, string desiredName,
            Action<string> onSuccess, Action<string> onFailure)
        {
            if (!settings.ArmyEnabled) { onFailure("Clan army commands are disabled"); return; }
            if (adoptedHero.Clan == null) { onFailure("{=yPeUCq8t}You are not in a clan".Translate()); return; }
            if (adoptedHero.Clan.Kingdom != null)
            {
                onFailure("Use !party army while serving a kingdom");
                return;
            }
            if (adoptedHero.Clan.Leader.IsHumanPlayerCharacter)
            {
                onFailure("Cannot manage clan armies in the player's clan");
                return;
            }
            if (adoptedHero.IsPrisoner) { onFailure("You are a prisoner"); return; }

            var leaderParty = GetHeroLeaderParty(adoptedHero);
            if (leaderParty == null || leaderParty.LeaderHero != adoptedHero)
            {
                onFailure("You must be leading a party");
                return;
            }

            var parts = (desiredName ?? string.Empty)
                .Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
            var sub = parts.Length > 0 ? parts[0].ToLowerInvariant() : string.Empty;
            var arg = parts.Length > 1 ? parts[1].Trim() : string.Empty;

            if (string.IsNullOrEmpty(sub))
            {
                onFailure("Specify: create / status / patrol / siege / recall / release / disband");
                return;
            }

            switch (sub)
            {
                case "create":
                    ClanArmyCreate(settings, adoptedHero, leaderParty, onSuccess, onFailure);
                    break;
                case "status":
                    ClanArmyStatus(adoptedHero, leaderParty, onSuccess, onFailure);
                    break;
                case "disband":
                    ClanArmyDisband(leaderParty, onSuccess, onFailure);
                    break;
                case "release":
                    ClanArmyRelease(leaderParty, onSuccess, onFailure);
                    break;
                case "recall":
                    ClanArmyRecall(settings, adoptedHero, leaderParty, onSuccess, onFailure);
                    break;
                case "patrol":
                    ClanArmyPatrol(settings, adoptedHero, leaderParty, arg, onSuccess, onFailure);
                    break;
                case "siege":
                    ClanArmySiege(settings, adoptedHero, leaderParty, arg, onSuccess, onFailure);
                    break;
                default:
                    onFailure("Specify: create / status / patrol / siege / recall / release / disband");
                    break;
            }
        }

        private void ClanArmyCreate(Settings settings, Hero adoptedHero, MobileParty leaderParty,
            Action<string> onSuccess, Action<string> onFailure)
        {
            if (leaderParty.MapEvent != null) { onFailure("Your party is in combat"); return; }
            if (GetLedArmy(leaderParty) != null) { onFailure("Clan army already active"); return; }

            var memberParties = GetAvailableClanMemberParties(adoptedHero.Clan, leaderParty);
            if (memberParties.Count == 0)
            {
                onFailure("No available clan member parties found. Try !party commands instead.");
                return;
            }

            if (BLTAdoptAHeroCampaignBehavior.Current.GetHeroGold(adoptedHero) < settings.ArmyPrice)
            {
                onFailure(Naming.NotEnoughGold(settings.ArmyPrice, BLTAdoptAHeroCampaignBehavior.Current.GetHeroGold(adoptedHero)));
                return;
            }

            foreach (var party in memberParties)
            {
                if (party?.StringId == null) continue;
                PartyOrderBehavior.Current?.CancelOrdersForParty(party.StringId, null, false);
                try { party.Ai.SetDoNotMakeNewDecisions(false); }
                catch (Exception ex) { Log.Error($"[BLT] ClanArmyCreate: AI unlock failed for {party.Name}: {ex}"); }
            }

            var nav = leaderParty.IsCurrentlyAtSea ? MobileParty.NavigationType.Naval : MobileParty.NavigationType.Default;
            var gather = SettlementHelper.FindNearestSettlementToMobileParty(leaderParty, nav)
                         ?? adoptedHero.HomeSettlement
                         ?? adoptedHero.CurrentSettlement;
            if (gather == null)
            {
                onFailure("No suitable gathering point found");
                return;
            }

            BLTAdoptAHeroCampaignBehavior.Current.ChangeHeroGold(adoptedHero, -settings.ArmyPrice, true);
            var army = BLTClanArmyBehavior.CreateClanArmy(
                adoptedHero,
                gather,
                Army.ArmyTypes.Patrolling,
                memberParties.ToMBList());

            if (army == null)
            {
                BLTAdoptAHeroCampaignBehavior.Current.ChangeHeroGold(adoptedHero, settings.ArmyPrice, false);
                onFailure("Clan army creation failed");
                return;
            }

            onSuccess($"Clan army created with {memberParties.Count} clan member parties");
        }

        private void ClanArmyStatus(Hero adoptedHero, MobileParty leaderParty,
            Action<string> onSuccess, Action<string> onFailure)
        {
            var army = GetLedArmy(leaderParty);
            if (army == null) { onFailure("No active clan army"); return; }

            var sb = new StringBuilder();
            sb.Append($"Clan Army: {army.Name} | Str: {(int)army.EstimatedStrength} | ");
            sb.Append($"{army.TotalHealthyMembers} troops / {army.LeaderPartyAndAttachedPartiesCount} parties | ");
            sb.Append($"Cohesion: {(int)army.Cohesion}");
            sb.Append($" | {leaderParty.DefaultBehavior} → {leaderParty.TargetSettlement?.Name?.ToString() ?? leaderParty.TargetParty?.Name?.ToString() ?? "—"}");

            var order = PartyOrderBehavior.Current?.GetActiveOrder(leaderParty.StringId);
            if (order != null)
                sb.Append($" | Order: {order.Type} ({order.ReissueAttempts}/{order.MaxReissueAttempts} re-issues)");

            onSuccess(sb.ToString());
        }

        private void ClanArmyDisband(MobileParty leaderParty,
            Action<string> onSuccess, Action<string> onFailure)
        {
            var army = GetLedArmy(leaderParty);
            if (army == null) { onFailure("No active clan army"); return; }
            if (leaderParty.MapEvent != null) { onFailure("Your clan army is in combat"); return; }

            PartyOrderBehavior.Current?.CancelOrdersForParty(leaderParty.StringId, null, false);
            if (!TryDisbandClanArmySafely(army, leaderParty, onFailure))
                return;
            onSuccess("Clan army disbanded");
        }

        private void ClanArmyRelease(MobileParty leaderParty,
            Action<string> onSuccess, Action<string> onFailure)
        {
            var army = GetLedArmy(leaderParty);
            if (army == null) { onFailure("No active clan army"); return; }
            if (PartyOrderBehavior.Current == null)
            {
                onFailure("Order system not initialized");
                return;
            }
            if (!PartyOrderBehavior.Current.HasActiveOrder(leaderParty.StringId))
            {
                onSuccess($"{army.Name} has no active order");
                return;
            }

            PartyOrderBehavior.Current.CancelOrdersForParty(leaderParty.StringId, null, false);
            try { leaderParty.Ai.SetDoNotMakeNewDecisions(false); }
            catch (Exception ex) { Log.Error($"[BLT] ClanArmyRelease: AI unlock failed for {leaderParty.Name}: {ex}"); }
            onSuccess($"Clan army {army.Name} order released");
        }

        private void ClanArmyRecall(Settings settings, Hero adoptedHero, MobileParty leaderParty,
            Action<string> onSuccess, Action<string> onFailure)
        {
            var target = adoptedHero.Clan.HomeSettlement
                         ?? new PartyManagement().FindBestSettlementToDefend(leaderParty, adoptedHero.Clan.MapFaction);
            if (target == null)
            {
                onFailure("No recall target found");
                return;
            }

            var orderType = target.IsFortification ? PartyOrderType.SmartGuard : PartyOrderType.Patrol;
            IssueClanArmyOrder(settings, adoptedHero, leaderParty, orderType, target, "recalled", onSuccess, onFailure);
        }

        private void ClanArmyPatrol(Settings settings, Hero adoptedHero, MobileParty leaderParty, string desiredName,
            Action<string> onSuccess, Action<string> onFailure)
        {
            Settlement target;
            if (string.IsNullOrWhiteSpace(desiredName))
            {
                target = adoptedHero.Clan.HomeSettlement
                         ?? new PartyManagement().FindBestSettlementToDefend(leaderParty, adoptedHero.Clan.MapFaction);
            }
            else
            {
                target = FindSettlementByNameLoose(desiredName);
            }

            if (target == null)
            {
                onFailure("No patrol target found");
                return;
            }

            var orderType = target.IsFortification ? PartyOrderType.SmartGuard : PartyOrderType.Patrol;
            IssueClanArmyOrder(settings, adoptedHero, leaderParty, orderType, target, "patrolling", onSuccess, onFailure);
        }

        private void ClanArmySiege(Settings settings, Hero adoptedHero, MobileParty leaderParty, string desiredName,
            Action<string> onSuccess, Action<string> onFailure)
        {
            if (string.IsNullOrWhiteSpace(desiredName))
            {
                onFailure("Specify a fortification to siege");
                return;
            }

            var target = FindClanArmySiegeTargetByName(desiredName, adoptedHero, settings.AllowHostileSeizureWithoutFormalWar);
            if (target == null)
            {
                onFailure($"Could not find siege target '{desiredName}'");
                return;
            }

            if (!settings.AllowHostileSeizureWithoutFormalWar
                && !adoptedHero.Clan.MapFaction.IsAtWarWith(target.OwnerClan?.Kingdom ?? target.OwnerClan?.MapFaction ?? target.MapFaction))
            {
                onFailure("Cannot siege: not at war with target owner");
                return;
            }

            if (target.IsUnderSiege)
            {
                var besiegerFaction = target.SiegeEvent?.BesiegerCamp?.LeaderParty?.MapFaction;
                if (besiegerFaction != null && besiegerFaction != adoptedHero.Clan.MapFaction)
                {
                    var besiegerClan = besiegerFaction as Clan;
                    bool allied = besiegerClan != null
                        && BLTClanDiplomacyBehavior.Current?.HasAlliance(adoptedHero.Clan, besiegerClan) == true
                        && besiegerClan.IsAtWarWith(target.MapFaction);
                    if (!allied)
                    {
                        onFailure($"{target.Name} is already under siege by a non-allied faction");
                        return;
                    }
                }
            }

            if (!PartyOrderBehavior.IsSettlementReachable(leaderParty, target))
            {
                var fallback = adoptedHero.Clan.HomeSettlement
                             ?? new PartyManagement().FindBestSettlementToDefend(leaderParty, adoptedHero.Clan.MapFaction);
                if (fallback != null)
                {
                    IssueClanArmyOrder(settings, adoptedHero, leaderParty, PartyOrderType.SmartGuard, fallback, "patrolling", null, null);
                    onFailure($"{target.Name} is not reachable by land — clan army set to patrol instead");
                    return;
                }
                onFailure($"{target.Name} is not reachable by land");
                return;
            }

            IssueClanArmyOrder(settings, adoptedHero, leaderParty, PartyOrderType.Siege, target, "besieging", onSuccess, onFailure);
        }

        private void IssueClanArmyOrder(Settings settings, Hero adoptedHero, MobileParty leaderParty,
            PartyOrderType orderType, Settlement target, string actionLabel,
            Action<string> onSuccess, Action<string> onFailure)
        {
            var army = GetLedArmy(leaderParty);
            if (army == null)
            {
                onFailure?.Invoke("No active clan army. Use !clan army create first.");
                return;
            }
            if (leaderParty.MapEvent != null)
            {
                onFailure?.Invoke("Your clan army is in combat");
                return;
            }

            army.ArmyType = orderType == PartyOrderType.Siege ? Army.ArmyTypes.Besieger : Army.ArmyTypes.Patrolling;
            if (target != null) army.AiBehaviorObject = target;

            if (orderType == PartyOrderType.Siege
                && settings.AllowHostileSeizureWithoutFormalWar
                && !PartyManagement.EnsureWarStateForHostileSiege(adoptedHero, target, onFailure))
            { return; }

            PartyOrderBehavior.IssueOrder(leaderParty, orderType, target);
            leaderParty.Ai.SetDoNotMakeNewDecisions(true);
            PartyOrderBehavior.Current?.RegisterOrder(
                adoptedHero,
                leaderParty,
                orderType,
                target,
                settings.ArmyMaxReissueAttempts,
                settings.ArmyOrderExpiryDays,
                settings.AllowHostileSeizureWithoutFormalWar && orderType == PartyOrderType.Siege);

            onSuccess?.Invoke($"Clan army {actionLabel}" + (target != null ? $" → {target.Name}" : ""));
        }

        private static MobileParty GetHeroLeaderParty(Hero hero)
        {
            var party = hero?.PartyBelongedTo;
            if (party != null && party.LeaderHero == hero) return party;

            var warParty = hero?.Clan?.WarPartyComponents?.FirstOrDefault(wpc => wpc?.Leader == hero);
            return warParty?.MobileParty;
        }

        private static Army GetLedArmy(MobileParty leaderParty) =>
            leaderParty?.Army != null && leaderParty.Army.LeaderParty == leaderParty
                ? leaderParty.Army
                : null;

        private static bool TryDisbandClanArmySafely(Army army, MobileParty leaderParty,
            Action<string> onFailure)
        {
            try
            {
                DisbandArmyAction.ApplyByUnknownReason(army);
                return true;
            }
            catch (Exception ex)
            {
                bool armyAlreadyGone = army == null
                    || leaderParty?.Army != army
                    || !MobileParty.All.Any(p => p?.Army == army);

                if (armyAlreadyGone)
                {
                    Log.Error($"[BLT] ClanManagement.ClanArmyDisband: army disband completed despite engine exception: {ex.GetBaseException().Message}");
                    return true;
                }

                Log.Error($"[BLT] ClanManagement.ClanArmyDisband: failed to disband clan army: {ex}");
                onFailure?.Invoke("Could not disband the clan army right now");
                return false;
            }
        }

        private static List<MobileParty> GetAvailableClanMemberParties(Clan masterClan, MobileParty leaderParty)
        {
            return (masterClan?.WarPartyComponents ?? Enumerable.Empty<WarPartyComponent>())
                .Select(wpc => wpc?.MobileParty)
                .Where(mp => mp != null
                    && mp != leaderParty
                    && mp.ActualClan == masterClan
                    && mp.LeaderHero != null
                    && mp.IsLordParty
                    && mp.MemberRoster.TotalHealthyCount > 0
                    && mp.MapEvent == null
                    && !mp.IsDisbanding
                    && mp.Army == null
                    && mp.AttachedTo == null)
                .Distinct()
                .ToList();
        }

        private static Settlement FindClanArmySiegeTargetByName(string name, Hero hero,
            bool allowHostileSeizureWithoutFormalWar)
        {
            var match = FindSettlementByNameLoose(name);
            if (match == null || !match.IsFortification) return null;

            var targetFaction = match.OwnerClan?.Kingdom ?? match.OwnerClan?.MapFaction ?? match.MapFaction;
            if (targetFaction == null || targetFaction == hero.Clan.MapFaction) return null;

            return match;
        }

        private static Settlement FindSettlementByNameLoose(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            return Settlement.All.FirstOrDefault(s =>
                       s?.Name?.ToString().Equals(name, StringComparison.OrdinalIgnoreCase) == true)
                ?? Settlement.All
                    .Where(s => s?.Name?.ToString().IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                    .OrderBy(s => s.Name.ToString().Length)
                    .ThenBy(s => s.Name.ToString())
                    .FirstOrDefault();
        }

        private void HandleFiefsCommand(Settings settings, Hero adoptedHero, Action<string> onSuccess, Action<string> onFailure)
        {
            if (!settings.FiefsEnabled)
            {
                onFailure("{=6q8NKGam}Clan fiefs is disabled".Translate());
                return;
            }
            if (adoptedHero.Clan == null)
            {
                onFailure("{=yPeUCq8t}You are not in a clan".Translate());
                return;
            }
            if (adoptedHero.Clan.Fiefs.Count == 0)
            {
                onFailure("{=ssqRB9Ye}You have no fiefs".Translate());
                return;
            }
            var fiefList = new StringBuilder();
            string townInfo = "";
            string castleInfo = "";

            foreach (Town f in adoptedHero.Clan.Fiefs)
            {

                int profit = (int)(
                    Campaign.Current.Models.SettlementTaxModel.CalculateTownTax(f, false).ResultNumber +
                    Campaign.Current.Models.ClanFinanceModel.CalculateTownIncomeFromTariffs(adoptedHero.Clan, f, false).ResultNumber +
                    Campaign.Current.Models.ClanFinanceModel.CalculateTownIncomeFromProjects(f) +
                    f.Settlement.BoundVillages.Sum(v => Campaign.Current.Models.ClanFinanceModel.CalculateVillageIncome(adoptedHero.Clan, v, false)) -
                    (f.GarrisonParty?.TotalWage ?? 0)
                    );
                if (f.IsCastle)
                {
                    castleInfo = castleInfo + f.Name.ToString() + "[";
                    castleInfo = castleInfo + "Governor:" + (f?.Governor?.Name?.ToString() ?? "None");
                    castleInfo = castleInfo + ", Income💰:" + profit.ToString();
                    castleInfo = castleInfo + ", M/G⚔:" + ((int)f.Militia).ToString() + "/" + (f.GarrisonParty.MemberRoster.TotalHealthyCount.ToString() ?? "0");
                    if (f.IsUnderSiege && f.Settlement.SiegeEvent != null)
                    {
                        castleInfo += ", UnderSiege] ";
                    }
                    else castleInfo += "] ";
                }
                if (!f.IsCastle)
                {
                    townInfo = townInfo + f.Name.ToString() + "[";
                    townInfo = townInfo + "Governor:" + (f?.Governor?.Name?.ToString() ?? "None");
                    townInfo = townInfo + ", Income💰:" + profit.ToString();
                    townInfo = townInfo + ", M/G⚔:" + ((int)f.Militia).ToString() + "/" + (f.GarrisonParty.MemberRoster.TotalHealthyCount.ToString() ?? "0");
                    if (f.IsUnderSiege && f.Settlement.SiegeEvent != null)
                    {
                        townInfo += ", UnderSiege] ";
                    }
                    else townInfo += "] ";
                }
            }
            fiefList.Append("{=BwuFSJU1}Towns: {towns} | ".Translate(("towns", (object)townInfo)));
            fiefList.Append("{=0rMNNQ7R}Castles: {castles}".Translate(("castles", (object)castleInfo)));
            onSuccess("{=TESTING}{fiefs}".Translate(("fiefs", fiefList.ToString())));
        }

        private void HandleLeaveCommand(Settings settings, Hero adoptedHero, Action<string> onSuccess, Action<string> onFailure)
        {
            if (!settings.LeaveEnabled)
            {
                onFailure("{=5hayZV51}Leaving clans is disabled".Translate());
                return;
            }
            if (adoptedHero.Clan == null)
            {
                onFailure("{=yPeUCq8t}You are not in a clan".Translate());
                return;
            }
            if (adoptedHero.IsClanLeader)
            {
                onFailure("{=cRpqnI3B}You are already the leader of your clan".Translate());
                return;
            }
            var oldParty = adoptedHero.PartyBelongedTo;
            if (oldParty != null && oldParty.MapEvent != null)
            {
                onFailure("Your hero is in battle! Try again later");
                return;
            }
            if (adoptedHero.GovernorOf != null)
            {
                ChangeGovernorAction.RemoveGovernorOf(adoptedHero);
            }
            if (oldParty != null)
            {
                bool wasLeader = oldParty.LeaderHero == adoptedHero;
                oldParty.MemberRoster.RemoveTroop(adoptedHero.CharacterObject, 1, default(UniqueTroopDescriptor), 0);
                if (wasLeader && oldParty.IsLordParty)
                    DisbandPartyAction.StartDisband(oldParty);
            }
            var oldClan = adoptedHero.Clan;
            if (adoptedHero.IsClanLeader)
            {
                ChangeClanLeaderAction.ApplyWithoutSelectedNewLeader(oldClan);
            }
            adoptedHero.SetNewOccupation(Occupation.Wanderer);
            
            adoptedHero.Clan = null;

            var targetSettlement = Settlement.All.Where(s => s.IsTown).SelectRandom();
            EnterSettlementAction.ApplyForCharacterOnly(adoptedHero, targetSettlement);
            onSuccess($"Your hero has left {oldClan.Name}");
        }

        private void HandleShipCommand(Settings settings, Hero adoptedHero, string desiredName, Action<string> onSuccess, Action<string> onFailure)
        {
            if (!settings.BuyShipEnabled)
            {
                onFailure("Ship buying is disabled");
                return;
            }
            if (adoptedHero.Clan == null)
            {
                onFailure("{=yPeUCq8t}You are not in a clan".Translate());
                return;
            }
            var cult = adoptedHero.Culture;
            var clan = adoptedHero.Clan;
            var party = adoptedHero.PartyBelongedTo;
            int limit = Campaign.Current.Models.ClanTierModel.GetPartyLimitForTier(clan, clan.Tier) * 3;
            if (clan.WarPartyComponents.Sum(w => w.Party.Ships.Count()) >= limit)
            {
                onFailure($"Max ships ({limit})");
                return;
            }
            if (party == null || party.MapEvent != null)
            {
                party = clan.WarPartyComponents.Select(p => p.MobileParty).Where(p => p.MapEvent == null).SelectRandom();
            }
            if (party == null)
            {
                onFailure("Your clan has no valid parties");
                return;
            }

            ShipHull.ShipType type;

            switch (desiredName.ToLower())
            {
                case "light":
                    type = ShipHull.ShipType.Light;
                    break;

                case "medium":
                    type = ShipHull.ShipType.Medium;
                    break;

                case "heavy":
                    type = ShipHull.ShipType.Heavy;
                    break;

                default:
                    onFailure("invalid ship type. light/medium/heavy");
                    return;
            }

            var hulls = cult.AvailableShipHulls.Where(h => h.Type == type).ToList();
            if (hulls == null || hulls.Count == 0) 
                hulls = MBObjectManager.Instance.GetObjectTypeList<ShipHull>().Where(h => h.Type == type).ToList();

            var hull = hulls.SelectRandom();
            if (hull == null)
            {
                onFailure("No hulls available");
                return;
            }
            Ship newShip = new Ship(hull);
            ChangeShipOwnerAction.ApplyByProduction(party.Party, newShip);
            onSuccess($"Bought {desiredName.ToLower()} ship: {hull.Name}");
        }

        private void HandleBuyTitleCommand(Settings settings, Hero adoptedHero, Action<string> onSuccess, Action<string> onFailure)
        {
            if ((adoptedHero.Occupation == Occupation.Lord) && (!settings.BuyTitleEnabled))
            {
                onFailure("{=nes7s2UR}Buying Noble Titles is disabled, and you are already a noble!".Translate());
                return;
            }
            if (!settings.BuyTitleEnabled)
            {
                onFailure("{=fHkLWTE4}Buying Noble Titles is disabled".Translate());
                return;
            }
            if (adoptedHero.Occupation == Occupation.Lord)
            {
                onFailure("{=z1XfuFHU}You are already a noble!".Translate());
                return;
            }
            if (adoptedHero.Clan == null)
            {
                onFailure("{=yPeUCq8t}You are not in a clan".Translate());
                return;
            }
            if (BLTAdoptAHeroCampaignBehavior.Current.GetHeroGold(adoptedHero) < settings.TitlePrice)
            {
                onFailure(Naming.NotEnoughGold(settings.TitlePrice, BLTAdoptAHeroCampaignBehavior.Current.GetHeroGold(adoptedHero)));
                return;
            }

            BLTAdoptAHeroCampaignBehavior.Current.ChangeHeroGold(adoptedHero, -settings.TitlePrice, true);
            adoptedHero.SetNewOccupation(Occupation.Lord);
            onSuccess("{=6yQUu78N}{heroName} has become a noble!".Translate(("heroName", adoptedHero.Name.ToString())));
        }

        private Dictionary<Hero, string> _bannerBuffer = new ();
        private void HandleBannerCommand(Settings settings, Hero adoptedHero, string bannerCode, Action<string> onSuccess, Action<string> onFailure)
        {
            if (!settings.EditBannerEnabled)
            {
                onFailure("{=sJdd2kgr}Editing banners is disabled".Translate());
                return;
            }
            if (adoptedHero.Clan == null)
            {
                onFailure("{=yPeUCq8t}You are not in a clan".Translate());
                return;
            }
            if (!adoptedHero.IsClanLeader)
            {
                onFailure("{=jQZ93EID}You are not the leader of your clan".Translate());
                return;
            }
            if (string.IsNullOrWhiteSpace(bannerCode))
            {
                onFailure("{=PSDbhv3a}Make your banner at https://bannerlord.party/banner and paste it directly".Translate());
                return;
            }
            if (bannerCode == "start")
            {
                if (_bannerBuffer.ContainsKey(adoptedHero))
                {
                    onFailure("Banner input already started");
                    return;
                }

                _bannerBuffer[adoptedHero] = "";
                onSuccess("Banner input started. Send lines. Use 'end' to finish.");
                return;
            }
            if (bannerCode == "end")
            {
                if (!_bannerBuffer.TryGetValue(adoptedHero, out string stored))
                {
                    onFailure("Banner input was not started");
                    return;
                }

                bannerCode = stored;
                _bannerBuffer.Remove(adoptedHero);
            }
            else if (_bannerBuffer.TryGetValue(adoptedHero, out string current))
            {
                _bannerBuffer[adoptedHero] = current + bannerCode;
                onSuccess("Line added");
                return;
            }
            try
            {
                if (Banner.TryGetBannerDataFromCode(bannerCode, out var bannerDataList))
                {
                    var newBanner = new Banner(bannerCode);  // creates a Banner object directly from the code                  
                    var color1 = newBanner.GetPrimaryColor();
                    var color2 = newBanner.GetFirstIconColor();


                    adoptedHero.Clan.Banner = newBanner;
                    adoptedHero.Clan.Banner.ChangeBackgroundColor(color1, color2);
                    adoptedHero.Clan.Color = color1;
                    adoptedHero.Clan.Color2 = color2;
                    if (adoptedHero.IsKingdomLeader)
                    {
                        adoptedHero.Clan.Kingdom.Banner = newBanner;
                        adoptedHero.Clan.Kingdom.Banner.ChangeBackgroundColor(color1, color2);
                    }
                }
                onSuccess("{=BiiO7KQx}Banner updated successfully!".Translate());
            }
            catch (Exception ex)
            {
                onFailure($"Failed to update banner: {ex.Message}");
            }
        }

        private void HandleHomeCommand(Settings settings, Hero adoptedHero, string desiredName, Action<string> onSuccess, Action<string> onFailure)
        {
            if (!settings.SelectHome) 
            {
                onFailure("Setting clan home is disabled");
                return;
            }
            if (adoptedHero.Clan == null)
            {
                onFailure("{=yPeUCq8t}You are not in a clan".Translate());
                return;
            }
            if (!adoptedHero.IsClanLeader)
            {
                onFailure("{=jQZ93EID}You are not the leader of your clan".Translate());
                return;
            }
            if (string.IsNullOrEmpty(desiredName))
            {
                onSuccess($"Home is {adoptedHero.Clan.HomeSettlement.Name}");
                return;
            }
            if (adoptedHero.Clan.Fiefs.Count > 0)
            {               
                Settlement newHome = adoptedHero.Clan.Fiefs.FirstOrDefault(t => t.Name.ToString().IndexOf(desiredName, StringComparison.InvariantCultureIgnoreCase) > 0).Settlement;
                if (newHome == null)
                {
                    onFailure($"No settlement named {desiredName}. Choose from your clan fiefs");
                    return;
                }

                // --- Update clan home ---
                var homeProp = typeof(Clan).GetProperty(
                    "HomeSettlement",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
                );
                homeProp.SetValue(adoptedHero.Clan, newHome);

                // --- Update all heroes in clan ---
                foreach (var hero in adoptedHero.Clan.Heroes)
                {
                    hero.UpdateHomeSettlement();
                }

                var vassals = VassalBehavior.Current?.GetVassalClans(adoptedHero.Clan);
                foreach (Clan vassal in vassals)
                {
                    if (vassal.Fiefs.Count > 0) { vassal.ConsiderAndUpdateHomeSettlement(); continue; }

                    var vassalHomeProp = typeof(Clan).GetProperty(
                        "HomeSettlement",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
                    );
                    vassalHomeProp.SetValue(vassal, newHome);

                    foreach (var hero in vassal.Heroes)
                    {
                        hero.UpdateHomeSettlement();
                    }
                }
                onSuccess($"Home updated to {newHome.Name}");
            }
            else
            {
                bool hasKingdom = adoptedHero.Clan.Kingdom != null;
                Settlement newHome = hasKingdom ? adoptedHero.Clan.Kingdom.Fiefs.FirstOrDefault(t => t.Name.ToString().IndexOf(desiredName, StringComparison.InvariantCultureIgnoreCase) >= 0).Settlement : Town.AllFiefs.FirstOrDefault(t => t.Name.ToString().IndexOf(desiredName, StringComparison.InvariantCultureIgnoreCase) >= 0).Settlement;
                if (newHome == null)
                {
                    onFailure($"No settlement named {desiredName}.{(hasKingdom ? " Choose from your kingdoms fiefs" : "")}");
                    return;
                }

                // --- Update clan home ---
                var homeProp = typeof(Clan).GetProperty(
                    "HomeSettlement",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
                );
                homeProp.SetValue(adoptedHero.Clan, newHome);

                // --- Update all heroes in clan ---
                foreach (var hero in adoptedHero.Clan.Heroes)
                {
                    hero.UpdateHomeSettlement();
                }

                var vassals = VassalBehavior.Current?.GetVassalClans(adoptedHero.Clan);
                foreach (Clan vassal in vassals)
                {
                    if (vassal.Fiefs.Count > 0) { vassal.ConsiderAndUpdateHomeSettlement(); continue; }

                    var vassalHomeProp = typeof(Clan).GetProperty(
                        "HomeSettlement",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
                    );
                    vassalHomeProp.SetValue(vassal, newHome);

                    foreach (var hero in vassal.Heroes)
                    {
                        hero.UpdateHomeSettlement();
                    }
                }
                onSuccess($"Home updated to {newHome.Name}");
            }
        }
    }
}
