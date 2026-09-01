(function () {
    var refreshButton = document.getElementById("refresh-button");
    var searchFilter = document.getElementById("dashboard-filter");
    var twitchAuthButton = document.getElementById("twitch-auth-button");
    var latestSnapshot = null;
    var selectedHeroId = "";
    var selectedClanId = "";
    var dashboardToken = "";
    var dashboardViewer = "";
    var dashboardViewerDisplay = "";
    var twitchClientId = "";
    var twitchRedirectUrl = "";
    var dashboardSessionHours = 12;
    var pendingTwitchAccessToken = "";
    var dashboardCommandCooldownUntil = 0;
    var dashboardCommandCooldownTimer = null;
    var dashboardHub = null;
    var heroSort = {
        key: "gold",
        direction: "desc"
    };

    hydrateSelectionFromUrl();

    function hydrateSelectionFromUrl() {
        var params = new URLSearchParams(window.location.search);
        selectedHeroId = params.get("hero") || "";
        selectedClanId = params.get("clan") || "";
        dashboardToken = window.sessionStorage ? (sessionStorage.getItem("bltDashboardToken") || "") : "";
        dashboardViewerDisplay = window.sessionStorage ? (sessionStorage.getItem("bltDashboardViewer") || "") : "";
        dashboardViewer = normalizeViewerName(dashboardViewerDisplay);
        var isTwitchRedirectReturn = !!window.location.hash && window.location.hash.indexOf("access_token=") >= 0;
        twitchClientId = params.get("clientId") ||
            (isTwitchRedirectReturn && window.sessionStorage ? (sessionStorage.getItem("bltDashboardClientId") || "") : "");
        twitchRedirectUrl = params.get("redirect") ||
            (isTwitchRedirectReturn && window.sessionStorage ? (sessionStorage.getItem("bltDashboardRedirect") || "") : "");
        if (twitchClientId === "spo54cze6gxb3zs5qrq4njistimg87" ||
            /^https?:\/\/localhost:18211\/?/i.test(twitchRedirectUrl)) {
            twitchClientId = "";
            twitchRedirectUrl = "";
        }
        dashboardSessionHours = Math.max(1, parseInt(
            params.get("sessionHours") ||
            (isTwitchRedirectReturn && window.sessionStorage ? (sessionStorage.getItem("bltDashboardSessionHours") || "") : "") ||
            "12",
            10) || 12);
        if (params.get("clientId")) {
            storeAuthSettings();
        }
        if (params.get("filter") && searchFilter) {
            searchFilter.value = params.get("filter");
        }

        consumeTwitchRedirect();
    }

    function pushSelectionToUrl() {
        var params = new URLSearchParams(window.location.search);
        if (selectedHeroId) {
            params.set("hero", selectedHeroId);
        } else {
            params.delete("hero");
        }

        if (selectedClanId) {
            params.set("clan", selectedClanId);
        } else {
            params.delete("clan");
        }

        var filter = (searchFilter.value || "").trim();
        if (filter) {
            params.set("filter", filter);
        } else {
            params.delete("filter");
        }

        var query = params.toString();
        var newUrl = window.location.pathname + (query ? "?" + query : "");
        window.history.replaceState({}, "", newUrl);
    }

    function consumeTwitchRedirect() {
        if (!window.location.hash || window.location.hash.indexOf("access_token=") < 0) {
            return;
        }

        var hashParams = new URLSearchParams(window.location.hash.substring(1));
        pendingTwitchAccessToken = hashParams.get("access_token") || "";
        window.history.replaceState({}, "", window.location.pathname + window.location.search);
    }

    function storeAuthSettings() {
        if (!window.sessionStorage) {
            return;
        }

        if (twitchClientId) {
            sessionStorage.setItem("bltDashboardClientId", twitchClientId);
        }

        if (twitchRedirectUrl) {
            sessionStorage.setItem("bltDashboardRedirect", twitchRedirectUrl);
        }

        sessionStorage.setItem("bltDashboardSessionHours", String(dashboardSessionHours || 12));
    }

    function applyDashboardAuthConfig(config) {
        if (!config) {
            return;
        }

        var configuredClientId = pick(config, "ClientId", "clientId") || "";
        var configuredRedirectUrl = pick(config, "RedirectUrl", "redirectUrl") || "";
        var configuredSessionHours = parseInt(pick(config, "SessionHours", "sessionHours") || "", 10);

        if (configuredClientId) {
            twitchClientId = configuredClientId;
        }

        if (configuredRedirectUrl) {
            twitchRedirectUrl = configuredRedirectUrl;
        }

        if (configuredSessionHours > 0) {
            dashboardSessionHours = configuredSessionHours;
        }

        if (twitchClientId) {
            storeAuthSettings();
        }

        updateBattleBoardState();
    }

    function beginTwitchAuth() {
        if (!twitchClientId) {
            setBattleBoardMessage("Viewer Twitch sign-in is not configured. Add a Viewer Twitch Client ID in BLT Configure > dashboard (DashboardCommand).", true);
            return;
        }

        storeAuthSettings();
        var redirect = twitchRedirectUrl || (window.location.origin + window.location.pathname + window.location.search);
        var authUrl = "https://id.twitch.tv/oauth2/authorize" +
            "?client_id=" + encodeURIComponent(twitchClientId) +
            "&redirect_uri=" + encodeURIComponent(redirect) +
            "&response_type=token" +
            "&scope=";

        window.location.href = authUrl;
    }

    function completeTwitchAuth(accessToken) {
        if (!accessToken) {
            return;
        }

        if (!dashboardHub || !dashboardHub.server) {
            pendingTwitchAccessToken = accessToken;
            return;
        }

        setBattleBoardMessage("Verifying Twitch sign-in...", false);
        dashboardHub.server.authorizeViewer(accessToken, dashboardSessionHours).fail(function () {
            setBattleBoardMessage("Could not verify Twitch sign-in with BLT.", true);
        });
    }

    function storeDashboardSession(token, viewerName) {
        dashboardToken = token || "";
        dashboardViewerDisplay = (viewerName || "").replace(/^@/, "").trim();
        dashboardViewer = normalizeViewerName(dashboardViewerDisplay);
        if (window.sessionStorage) {
            if (dashboardToken) {
                sessionStorage.setItem("bltDashboardToken", dashboardToken);
                sessionStorage.setItem("bltDashboardViewer", dashboardViewerDisplay);
            } else {
                sessionStorage.removeItem("bltDashboardToken");
                sessionStorage.removeItem("bltDashboardViewer");
            }
        }
    }

    function setBattleBoardMessage(message, isError) {
        var result = document.getElementById("battle-board-result");
        if (result) {
            result.textContent = message || "";
            result.classList.toggle("error", !!isError);
        }
    }

    function updateBattleBoardState() {
        var status = document.getElementById("battle-board-status");
        var buttons = Array.prototype.slice.call(document.querySelectorAll("[data-dashboard-command]"));
        var enabled = !!dashboardToken;
        var isCoolingDown = Date.now() < dashboardCommandCooldownUntil;

        buttons.forEach(function (button) {
            button.disabled = !enabled || isCoolingDown;
        });

        if (status) {
            status.textContent = enabled
                ? "Signed in as @" + dashboardViewerDisplay + "."
                : "Sign in with Twitch to use buttons.";
        }

        if (twitchAuthButton) {
            twitchAuthButton.textContent = enabled && dashboardViewerDisplay
                ? "Signed In: @" + dashboardViewerDisplay
                : "Sign In With Twitch";
        }
    }

    function runDashboardCommand(command) {
        if (!dashboardToken) {
            setBattleBoardMessage("Sign in with Twitch to use dashboard buttons.", true);
            return;
        }

        if (!dashboardHub || !dashboardHub.server) {
            setBattleBoardMessage("Dashboard is still connecting.", true);
            return;
        }

        var now = Date.now();
        if (now < dashboardCommandCooldownUntil) {
            setBattleBoardMessage("Buttons are cooling down.", true);
            return;
        }

        dashboardCommandCooldownUntil = now + 1000;
        updateBattleBoardState();
        window.clearTimeout(dashboardCommandCooldownTimer);
        dashboardCommandCooldownTimer = window.setTimeout(updateBattleBoardState, 1000);

        setBattleBoardMessage("Sending !" + command + "...", false);
        dashboardHub.server.executeCommand(dashboardToken, command).fail(function () {
            setBattleBoardMessage("Could not send command to BLT.", true);
        });
    }

    function formatNumber(value) {
        return new Intl.NumberFormat().format(value || 0);
    }

    function escapeHtml(value) {
        return String(value || "")
            .replace(/&/g, "&amp;")
            .replace(/</g, "&lt;")
            .replace(/>/g, "&gt;")
            .replace(/"/g, "&quot;");
    }

    function normalizeViewerName(value) {
        return String(value || "").replace(/^@/, "").trim().toLowerCase();
    }

    function brightenColor(hex, mix) {
        var value = String(hex || "").replace("#", "");
        if (value.length !== 6) {
            return "#dce6f2";
        }

        var r = parseInt(value.substring(0, 2), 16);
        var g = parseInt(value.substring(2, 4), 16);
        var b = parseInt(value.substring(4, 6), 16);

        if (Number.isNaN(r) || Number.isNaN(g) || Number.isNaN(b)) {
            return "#dce6f2";
        }

        var blend = typeof mix === "number" ? mix : 0.35;
        r = Math.round(r + (255 - r) * blend);
        g = Math.round(g + (255 - g) * blend);
        b = Math.round(b + (255 - b) * blend);

        return "#" + [r, g, b].map(function (component) {
            return component.toString(16).padStart(2, "0");
        }).join("");
    }

    function setText(id, value) {
        var element = document.getElementById(id);
        if (element) {
            element.textContent = value;
        }
    }

    function pick(obj, pascalName, camelName) {
        if (!obj) {
            return undefined;
        }

        if (Object.prototype.hasOwnProperty.call(obj, pascalName)) {
            return obj[pascalName];
        }

        return obj[camelName];
    }

    function toArray(value) {
        if (!value) {
            return [];
        }

        if (Array.isArray(value)) {
            return value;
        }

        if (Array.isArray(value.$values)) {
            return value.$values;
        }

        if (typeof value.length === "number" && typeof value !== "string") {
            try {
                return Array.prototype.slice.call(value);
            } catch (e) {
            }
        }

        return [value];
    }

    function compareValues(left, right, direction) {
        var modifier = direction === "asc" ? 1 : -1;
        if (typeof left === "number" && typeof right === "number") {
            return (left - right) * modifier;
        }

        return String(left).localeCompare(String(right), undefined, { sensitivity: "base" }) * modifier;
    }

    function normalizeHeroValue(hero, key) {
        var map = {
            heroName: pick(hero, "HeroName", "heroName"),
            className: pick(hero, "ClassName", "className"),
            status: pick(hero, "Status", "status"),
            clan: pick(hero, "Clan", "clan"),
            kingdom: pick(hero, "Kingdom", "kingdom"),
            gold: Number(pick(hero, "Gold", "gold")) || 0,
            level: Number(pick(hero, "Level", "level")) || 0,
            kills: Number(pick(hero, "Kills", "kills")) || 0
        };

        return map[key] || "";
    }

    function updateSortButtons() {
        var sortButtons = Array.prototype.slice.call(document.querySelectorAll(".sort-button"));
        sortButtons.forEach(function (button) {
            button.classList.remove("sort-asc", "sort-desc");
            if (button.getAttribute("data-sort-key") === heroSort.key) {
                button.classList.add(heroSort.direction === "asc" ? "sort-asc" : "sort-desc");
            }
        });
    }

    function getAllHeroes(snapshot) {
        return toArray(pick(snapshot, "AdoptedHeroes", "adoptedHeroes"));
    }

    function getAllClans(snapshot) {
        return toArray(pick(snapshot, "Clans", "clans"));
    }

    function getFilterValue() {
        return (searchFilter.value || "").trim().toLowerCase();
    }

    function getFilteredHeroes(snapshot) {
        var filter = getFilterValue();
        var heroes = getAllHeroes(snapshot);
        if (!filter) {
            return heroes;
        }

        return heroes.filter(function (hero) {
            return [
                pick(hero, "HeroName", "heroName"),
                pick(hero, "ViewerName", "viewerName"),
                pick(hero, "ClassName", "className"),
                pick(hero, "Status", "status"),
                pick(hero, "Clan", "clan"),
                pick(hero, "Kingdom", "kingdom")
            ].some(function (value) {
                return String(value || "").toLowerCase().indexOf(filter) >= 0;
            });
        });
    }

    function findSelectedHero(snapshot) {
        var filteredHeroes = getFilteredHeroes(snapshot);
        var heroes = filteredHeroes.length ? filteredHeroes : getAllHeroes(snapshot);
        var hero = heroes.find(function (item) {
            return pick(item, "HeroId", "heroId") === selectedHeroId;
        }) || null;

        if (!hero && dashboardViewer) {
            hero = heroes.find(function (item) {
                return normalizeViewerName(pick(item, "ViewerName", "viewerName")) === dashboardViewer;
            }) || getAllHeroes(snapshot).find(function (item) {
                return normalizeViewerName(pick(item, "ViewerName", "viewerName")) === dashboardViewer;
            }) || null;

            if (hero) {
                selectedHeroId = pick(hero, "HeroId", "heroId") || "";
            }
        }

        if (!hero && heroes.length > 0) {
            hero = heroes[0];
            selectedHeroId = pick(hero, "HeroId", "heroId") || "";
        }

        return hero;
    }

    function findSelectedClan(snapshot, hero) {
        var clans = getAllClans(snapshot);
        var clan = clans.find(function (item) {
            return pick(item, "ClanId", "clanId") === selectedClanId;
        }) || null;

        if (!clan && hero) {
            var heroClanId = pick(hero, "ClanId", "clanId");
            clan = clans.find(function (item) {
                return pick(item, "ClanId", "clanId") === heroClanId;
            }) || null;
            selectedClanId = heroClanId || "";
        }

        if (!clan && clans.length > 0) {
            clan = clans[0];
            selectedClanId = pick(clan, "ClanId", "clanId") || "";
        }

        return clan;
    }

    function renderHeroDetails(snapshot) {
        var hero = findSelectedHero(snapshot);
        pushSelectionToUrl();

        var panel = document.getElementById("hero-spotlight");
        if (!hero) {
            setText("hero-match", "No hero selected");
            panel.className = "hero-spotlight empty";
            panel.textContent = "No adopted heroes found.";
            return null;
        }

        setText("hero-match", "Selected " + (pick(hero, "HeroName", "heroName") || "hero"));

        panel.className = "hero-spotlight";
        panel.innerHTML =
            "<div class=\"hero-name\">" + escapeHtml(pick(hero, "HeroName", "heroName")) + "</div>" +
            "<div class=\"hero-meta\">" +
                "<div class=\"status-badge\">" + escapeHtml(pick(hero, "Status", "status")) + "</div>" +
                "<div class=\"subtle\">Owned by @" + escapeHtml(pick(hero, "ViewerName", "viewerName")) + "</div>" +
                clanPill(hero) +
            "</div>" +
            "<div class=\"spotlight-stats\">" +
                statCard("Gold", formatNumber(pick(hero, "Gold", "gold"))) +
                statCard("Level", pick(hero, "Level", "level")) +
                statCard("Kills", formatNumber(pick(hero, "Kills", "kills"))) +
                statCard("Battles", formatNumber(pick(hero, "Battles", "battles"))) +
            "</div>" +
            "<div class=\"detail-grid\">" +
                detail("Class", pick(hero, "ClassName", "className")) +
                detail("Culture", pick(hero, "Culture", "culture")) +
                detail("Clan", clanLink(hero)) +
                detail("Kingdom", pick(hero, "Kingdom", "kingdom")) +
                detail("Health", pick(hero, "Health", "health") + " / " + pick(hero, "MaxHealth", "maxHealth")) +
                detail("Age", pick(hero, "Age", "age")) +
                detail("Location", pick(hero, "Location", "location")) +
                detail("Top Skills", pick(hero, "TopSkills", "topSkills")) +
                detail("Retinue", pick(hero, "RetinueCount", "retinueCount") + " / " + pick(hero, "Retinue2Count", "retinue2Count")) +
                detail("Summons", formatNumber(pick(hero, "Summons", "summons"))) +
                detail("Deaths", formatNumber(pick(hero, "Deaths", "deaths"))) +
                detail("Family", formatNumber(pick(hero, "FamilyCount", "familyCount"))) +
            "</div>" +
            renderStatSection("Attributes", toArray(pick(hero, "Attributes", "attributes")), "attribute-grid") +
            renderStatSection("Skills", toArray(pick(hero, "Skills", "skills")), "skill-grid");

        return hero;
    }

    function clanPill(hero) {
        var clanId = pick(hero, "ClanId", "clanId");
        var clanName = pick(hero, "Clan", "clan");
        if (!clanId || !clanName || clanName === "No clan") {
            return "";
        }

        return "<button class=\"entity-pill clan-link\" type=\"button\" data-clan-id=\"" + escapeHtml(clanId) + "\">" +
            escapeHtml(clanName) +
            "</button>";
    }

    function clanLink(hero) {
        var clanId = pick(hero, "ClanId", "clanId");
        var clanName = pick(hero, "Clan", "clan");
        if (!clanId || !clanName || clanName === "No clan") {
            return escapeHtml(clanName || "No clan");
        }

        return "<button class=\"entity-link clan-link\" type=\"button\" data-clan-id=\"" + escapeHtml(clanId) + "\">" +
            escapeHtml(clanName) +
            "</button>";
    }

    function renderClanDetails(snapshot, hero) {
        var clan = findSelectedClan(snapshot, hero);
        pushSelectionToUrl();

        var panel = document.getElementById("clan-details");
        if (!clan) {
            setText("clan-match", "No clan selected");
            panel.className = "clan-details empty";
            panel.textContent = "No clan data available.";
            return;
        }

        setText("clan-match", "Selected " + (pick(clan, "Name", "name") || "clan"));

        panel.className = "clan-details";
        panel.innerHTML =
            "<div class=\"clan-name\">" + escapeHtml(pick(clan, "Name", "name")) + "</div>" +
            "<div class=\"hero-meta\">" +
                "<div class=\"status-badge\">" + escapeHtml(pick(clan, "Status", "status")) + "</div>" +
                "<div class=\"subtle\">Leader: " + escapeHtml(pick(clan, "Leader", "leader")) + "</div>" +
            "</div>" +
            "<div class=\"spotlight-stats clan-stats\">" +
                statCard("Tier", pick(clan, "Tier", "tier")) +
                statCard("Renown", formatNumber(pick(clan, "Renown", "renown"))) +
                statCard("Influence", formatNumber(pick(clan, "Influence", "influence"))) +
                statCard("Members", formatNumber(pick(clan, "Members", "members"))) +
            "</div>" +
            "<div class=\"detail-grid clan-grid\">" +
                detail("Culture", pick(clan, "Culture", "culture")) +
                detail("Kingdom", pick(clan, "Kingdom", "kingdom")) +
                detail("Parties", formatNumber(pick(clan, "Parties", "parties"))) +
                detail("Settlements", formatNumber(pick(clan, "Settlements", "settlements"))) +
                detail("Adopted Heroes", formatNumber(pick(clan, "AdoptedHeroes", "adoptedHeroes"))) +
                detail("Owned Upgrades", formatNumber(toArray(pick(clan, "OwnedUpgrades", "ownedUpgrades")).length)) +
            "</div>" +
            renderBonusSection(toArray(pick(clan, "ActiveBonuses", "activeBonuses"))) +
            renderUpgradeColumns(clan);
    }

    function renderBonusSection(bonuses) {
        if (!bonuses.length) {
            return "";
        }

        return "<div class=\"stat-section\">" +
            "<h3>Active Bonuses</h3>" +
            "<div class=\"bonus-grid\">" +
            bonuses.map(function (bonus) {
                return "<div class=\"bonus-chip\"><span>" + escapeHtml(pick(bonus, "Label", "label")) + "</span><strong>" +
                    escapeHtml(pick(bonus, "Value", "value")) + "</strong></div>";
            }).join("") +
            "</div>" +
        "</div>";
    }

    function renderUpgradeColumns(clan) {
        var ownedUpgrades = toArray(pick(clan, "OwnedUpgrades", "ownedUpgrades"));
        var availableUpgrades = toArray(pick(clan, "AvailableUpgrades", "availableUpgrades"));
        var purchased = summarizePurchasedUpgrades(ownedUpgrades);
        var available = summarizeAvailableUpgrades(availableUpgrades, ownedUpgrades);

        return "<div class=\"stat-section\">" +
            "<h3>Clan Upgrades</h3>" +
            "<div class=\"upgrade-columns\">" +
                renderUpgradeColumn("Purchased", purchased, "owned") +
                renderUpgradeColumn("Available", available, "available") +
            "</div>" +
        "</div>";
    }

    function summarizePurchasedUpgrades(upgrades) {
        var grouped = {};
        upgrades.forEach(function (upgrade) {
            var key = getUpgradeFamilyKey(upgrade);
            var current = grouped[key];
            if (!current || getUpgradeProgress(upgrade) > getUpgradeProgress(current)) {
                grouped[key] = upgrade;
            }
        });

        return Object.keys(grouped)
            .map(function (key) { return grouped[key]; })
            .sort(compareUpgradeNames);
    }

    function summarizeAvailableUpgrades(availableUpgrades, ownedUpgrades) {
        var ownedByFamily = {};
        ownedUpgrades.forEach(function (upgrade) {
            var key = getUpgradeFamilyKey(upgrade);
            var progress = getUpgradeProgress(upgrade);
            if (!ownedByFamily[key] || progress > ownedByFamily[key]) {
                ownedByFamily[key] = progress;
            }
        });

        var grouped = {};
        availableUpgrades.forEach(function (upgrade) {
            var key = getUpgradeFamilyKey(upgrade);
            var upgrades = grouped[key] || [];
            upgrades.push(upgrade);
            grouped[key] = upgrades;
        });

        return Object.keys(grouped).map(function (key) {
            var sorted = grouped[key].slice().sort(function (left, right) {
                return getUpgradeProgress(left) - getUpgradeProgress(right);
            });
            var currentOwned = ownedByFamily[key] || 0;
            var nextUpgrade = sorted.find(function (upgrade) {
                return getUpgradeProgress(upgrade) > currentOwned;
            });
            return nextUpgrade || sorted[0];
        }).sort(compareUpgradeNames);
    }

    function getUpgradeFamilyKey(upgrade) {
        var name = String(pick(upgrade, "Name", "name") || "").trim();
        var id = String(pick(upgrade, "Id", "id") || "").trim();

        var nameBase = name.replace(/\s+(?:\d+|[IVXLCDM]+)$/i, "").trim();
        if (nameBase && nameBase !== name) {
            return "name:" + nameBase.toLowerCase();
        }

        var idBase = id.replace(/(?:_|-)\d+$/i, "").trim();
        if (idBase && idBase !== id) {
            return "id:" + idBase.toLowerCase();
        }

        return "name:" + (name || id || "upgrade").toLowerCase();
    }

    function getUpgradeProgress(upgrade) {
        var name = String(pick(upgrade, "Name", "name") || "").trim();
        var id = String(pick(upgrade, "Id", "id") || "").trim();
        var nameMatch = name.match(/\s+(\d+|[IVXLCDM]+)$/i);
        if (nameMatch) {
            return parseUpgradeRankToken(nameMatch[1]);
        }

        var idMatch = id.match(/(?:_|-)(\d+)$/i);
        if (idMatch) {
            return parseInt(idMatch[1], 10);
        }

        return 1;
    }

    function parseUpgradeRankToken(token) {
        if (/^\d+$/.test(token)) {
            return parseInt(token, 10);
        }

        var roman = token.toUpperCase();
        var values = { I: 1, V: 5, X: 10, L: 50, C: 100, D: 500, M: 1000 };
        var total = 0;
        for (var i = 0; i < roman.length; i += 1) {
            var current = values[roman[i]] || 0;
            var next = values[roman[i + 1]] || 0;
            total += current < next ? -current : current;
        }
        return total || 1;
    }

    function compareUpgradeNames(left, right) {
        return String(pick(left, "Name", "name") || "").localeCompare(
            String(pick(right, "Name", "name") || ""),
            undefined,
            { sensitivity: "base" }
        );
    }

    function renderUpgradeColumn(title, upgrades, stateClass) {
        return "<div class=\"upgrade-column\">" +
            "<div class=\"upgrade-column-title\">" + escapeHtml(title) + " <span>" + upgrades.length + "</span></div>" +
            (upgrades.length
                ? "<div class=\"upgrade-list\">" + upgrades.map(function (upgrade) {
                    var description = pick(upgrade, "Description", "description") || "No description.";
                    var cost = pick(upgrade, "Cost", "cost") || "No cost";
                    return "<div class=\"upgrade-card " + stateClass + "\">" +
                        "<strong class=\"upgrade-name-only\">" + escapeHtml(pick(upgrade, "Name", "name")) + "</strong>" +
                        "<div class=\"upgrade-tooltip\" role=\"tooltip\">" +
                            "<div class=\"upgrade-tooltip-line\">" + escapeHtml(description) + "</div>" +
                            "<div class=\"upgrade-tooltip-line upgrade-tooltip-cost\">Cost: " + escapeHtml(cost) + "</div>" +
                        "</div>" +
                    "</div>";
                }).join("") + "</div>"
                : "<div class=\"stack-list empty\">None</div>") +
        "</div>";
    }

    function renderInventory(hero) {
        var panel = document.getElementById("inventory-details");
        if (!hero) {
            panel.className = "inventory-details empty";
            panel.textContent = "No hero selected.";
            return;
        }

        setText("inventory-match", "Showing " + (pick(hero, "HeroName", "heroName") || "inventory"));

        var items = toArray(pick(hero, "EquipmentItems", "equipmentItems"));
        var battle = items.filter(function (item) { return pick(item, "Section", "section") === "Battle"; });

        panel.className = "inventory-details";
        panel.innerHTML = renderBattleInventory(battle);
    }

    function renderBattleInventory(items) {
        var itemMap = {};
        items.forEach(function (item) {
            itemMap[pick(item, "Slot", "slot")] = item;
        });

        var armorSlots = ["Head", "Cape", "Body", "Gloves", "Legs", "Horse", "Harness"];
        var weaponSlots = ["Slot 1", "Slot 2", "Slot 3", "Slot 4"];

        return "<div class=\"inventory-section\">" +
            "<h3>Battle Gear</h3>" +
            "<div class=\"inventory-layout\">" +
                renderInventoryColumn("Armor", armorSlots, itemMap) +
                renderInventoryColumn("Weapons", weaponSlots, itemMap) +
            "</div>" +
        "</div>";
    }

    function renderInventoryColumn(title, slots, itemMap) {
        return "<div class=\"inventory-column\">" +
            "<div class=\"inventory-column-title\">" + escapeHtml(title) + "</div>" +
            "<div class=\"inventory-column-grid\">" +
                slots.map(function (slot) {
                    return renderInventoryCard(slot, itemMap[slot] || null);
                }).join("") +
            "</div>" +
        "</div>";
    }

    function renderInventoryCard(slot, item) {
        var itemName = item ? pick(item, "ItemName", "itemName") : "Empty";
        var tags = item ? toArray(pick(item, "Tags", "tags")) : [];

        return "<div class=\"inventory-card\">" +
            "<span>" + escapeHtml(slot) + "</span>" +
            "<strong>" + escapeHtml(itemName) + "</strong>" +
            (tags.length ? "<div class=\"tag-row\">" + tags.map(function (tag) {
                return "<span class=\"item-tag\">" + escapeHtml(tag) + "</span>";
            }).join("") + "</div>" : "") +
        "</div>";
    }

    function statCard(label, value) {
        return "<div class=\"spotlight-stat\"><label>" + escapeHtml(label) + "</label><strong>" + escapeHtml(value) + "</strong></div>";
    }

    function detail(label, value) {
        return "<div><span>" + escapeHtml(label) + "</span>" + value + "</div>";
    }

    function renderStatSection(title, stats, gridClass) {
        if (!stats || !stats.length) {
            return "";
        }

        return "<div class=\"stat-section\">" +
            "<h3>" + escapeHtml(title) + "</h3>" +
            "<div class=\"stat-grid " + gridClass + "\">" +
            stats.map(function (stat) {
                return "<div class=\"stat-chip\">" +
                    "<span>" + escapeHtml(pick(stat, "Label", "label")) + "</span>" +
                    "<strong>" + formatNumber(pick(stat, "Value", "value")) + "</strong>" +
                "</div>";
            }).join("") +
            "</div>" +
        "</div>";
    }

    function renderHeroes(snapshot) {
        var heroes = getFilteredHeroes(snapshot).slice().sort(function (left, right) {
            return compareValues(
                normalizeHeroValue(left, heroSort.key),
                normalizeHeroValue(right, heroSort.key),
                heroSort.direction
            );
        });

        setText("hero-count", formatNumber(heroes.length) + " heroes");

        var rows = heroes.map(function (hero) {
            var heroId = pick(hero, "HeroId", "heroId");
            var clanId = pick(hero, "ClanId", "clanId");
            var selectedClass = heroId === selectedHeroId ? " class=\"selected-row\"" : "";
            var clanName = pick(hero, "Clan", "clan");
            var clanCell = (!clanId || clanName === "No clan")
                ? escapeHtml(clanName || "No clan")
                : "<button class=\"entity-link clan-link\" type=\"button\" data-clan-id=\"" + escapeHtml(clanId) + "\">" +
                    escapeHtml(clanName) +
                  "</button>";

            return "<tr" + selectedClass + ">" +
                "<td><button class=\"entity-link hero-link\" type=\"button\" data-hero-id=\"" + escapeHtml(heroId) + "\">" +
                    escapeHtml(pick(hero, "HeroName", "heroName")) +
                "</button></td>" +
                "<td>" + escapeHtml(pick(hero, "ClassName", "className")) + "</td>" +
                "<td>" + escapeHtml(pick(hero, "Status", "status")) + "</td>" +
                "<td>" + clanCell + "</td>" +
                "<td>" + escapeHtml(pick(hero, "Kingdom", "kingdom")) + "</td>" +
                "<td class=\"numeric-cell\">" + formatNumber(pick(hero, "Gold", "gold")) + "</td>" +
                "<td class=\"numeric-cell\">" + formatNumber(pick(hero, "Level", "level")) + "</td>" +
                "<td class=\"numeric-cell\">" + formatNumber(pick(hero, "Kills", "kills")) + "</td>" +
            "</tr>";
        }).join("");

        document.getElementById("heroes-table").innerHTML = rows;
        updateSortButtons();
    }

    function renderKingdoms(snapshot) {
        var kingdoms = toArray(pick(snapshot, "Kingdoms", "kingdoms"));
        setText("kingdom-count", formatNumber(kingdoms.length) + " kingdoms");

        var cards = kingdoms.map(function (kingdom) {
            return "<div class=\"kingdom-card\">" +
                "<div class=\"kingdom-header\">" +
                    "<div class=\"kingdom-name\">" + escapeHtml(pick(kingdom, "Name", "name")) + "</div>" +
                    "<div class=\"kingdom-color\" style=\"background:" + escapeHtml(pick(kingdom, "Color1", "color1")) + ";\"></div>" +
                "</div>" +
                "<div class=\"subtle\">" + escapeHtml(pick(kingdom, "Ruler", "ruler")) + "</div>" +
                "<div class=\"kingdom-meta\">" +
                    metaCell("Strength", formatNumber(pick(kingdom, "Strength", "strength"))) +
                    metaCell("Wars", formatNumber(pick(kingdom, "Wars", "wars"))) +
                    metaCell("Clans", formatNumber(pick(kingdom, "Clans", "clans"))) +
                    metaCell("Fiefs", formatNumber(pick(kingdom, "Fiefs", "fiefs"))) +
                    metaCell("Culture", escapeHtml(pick(kingdom, "Culture", "culture"))) +
                    metaCell("Capital", escapeHtml(pick(kingdom, "Capital", "capital"))) +
                "</div>" +
            "</div>";
        }).join("");

        document.getElementById("kingdoms-grid").innerHTML = cards;
    }

    function metaCell(label, value) {
        return "<div><span>" + escapeHtml(label) + "</span><div>" + value + "</div></div>";
    }

    function renderWars(snapshot) {
        var wars = toArray(pick(snapshot, "Wars", "wars"));
        var kingdoms = toArray(pick(snapshot, "Kingdoms", "kingdoms"));
        var kingdomColors = {};

        kingdoms.forEach(function (kingdom) {
            kingdomColors[pick(kingdom, "Name", "name")] = brightenColor(pick(kingdom, "Color1", "color1"), 0.42);
        });

        setText("war-count", formatNumber(wars.length) + " active");

        var container = document.getElementById("wars-list");
        if (!wars.length) {
            container.className = "stack-list empty";
            container.textContent = "No active wars.";
            return;
        }

        container.className = "stack-list";
        container.innerHTML = wars.map(function (war) {
            var kingdomA = pick(war, "KingdomA", "kingdomA");
            var kingdomB = pick(war, "KingdomB", "kingdomB");
            var strengthA = Number(pick(war, "StrengthA", "strengthA")) || 0;
            var strengthB = Number(pick(war, "StrengthB", "strengthB")) || 0;
            var classA = strengthA > strengthB ? "war-strength-high" : (strengthA < strengthB ? "war-strength-low" : "war-strength-equal");
            var classB = strengthB > strengthA ? "war-strength-high" : (strengthB < strengthA ? "war-strength-low" : "war-strength-equal");

            return "<div class=\"war-row\">" +
                "<div class=\"war-matchup\">" +
                    "<span class=\"war-name\" style=\"color:" + escapeHtml(kingdomColors[kingdomA] || "#dce6f2") + ";\">" + escapeHtml(kingdomA) + "</span>" +
                    "<span class=\"war-vs\">vs</span>" +
                    "<span class=\"war-name\" style=\"color:" + escapeHtml(kingdomColors[kingdomB] || "#dce6f2") + ";\">" + escapeHtml(kingdomB) + "</span>" +
                "</div>" +
                "<div class=\"war-strength\"><span class=\"" + classA + "\">" + formatNumber(strengthA) + "</span> / <span class=\"" + classB + "\">" + formatNumber(strengthB) + "</span></div>" +
            "</div>";
        }).join("");
    }

    function renderCultures(snapshot) {
        var cultures = toArray(pick(snapshot, "Cultures", "cultures"));
        setText("culture-count", formatNumber(cultures.length) + " cultures");

        var rows = cultures.map(function (culture) {
            return "<tr>" +
                "<td>" + escapeHtml(pick(culture, "Name", "name")) + "</td>" +
                "<td>" + formatNumber(pick(culture, "Kingdoms", "kingdoms")) + "</td>" +
                "<td>" + formatNumber(pick(culture, "Clans", "clans")) + "</td>" +
                "<td>" + formatNumber(pick(culture, "Fiefs", "fiefs")) + "</td>" +
                "<td>" + formatNumber(pick(culture, "Towns", "towns")) + "</td>" +
                "<td>" + formatNumber(pick(culture, "Castles", "castles")) + "</td>" +
                "<td>" + formatNumber(pick(culture, "Villages", "villages")) + "</td>" +
                "<td>" + formatNumber(pick(culture, "AdoptedHeroes", "adoptedHeroes")) + "</td>" +
            "</tr>";
        }).join("");

        document.getElementById("cultures-table").innerHTML = rows;
    }

    function renderSnapshot(snapshot) {
        latestSnapshot = snapshot;
        if (!snapshot) {
            setText("campaign-meta", "Campaign data unavailable.");
            return;
        }

        var overview = pick(snapshot, "Overview", "overview") || {};

        setText(
            "campaign-meta",
            pick(snapshot, "CampaignDate", "campaignDate") + " | " +
            (pick(snapshot, "IsInMission", "isInMission") ? "In mission" : "Campaign map") + " | " +
            "Player clan: " + (pick(overview, "PlayerClan", "playerClan") || "No clan") + " | " +
            "Player kingdom: " + (pick(overview, "PlayerKingdom", "playerKingdom") || "Independent")
        );

        var hero = renderHeroDetails(snapshot);
        renderClanDetails(snapshot, hero);
        renderInventory(hero);
        renderHeroes(snapshot);
        renderKingdoms(snapshot);
        renderWars(snapshot);
        renderCultures(snapshot);
    }

    searchFilter.addEventListener("input", function () {
        pushSelectionToUrl();
        if (latestSnapshot) {
            renderSnapshot(latestSnapshot);
        }
    });

    document.addEventListener("click", function (event) {
        var sortButton = event.target.closest(".sort-button");
        if (sortButton) {
            var key = sortButton.getAttribute("data-sort-key");
            if (heroSort.key === key) {
                heroSort.direction = heroSort.direction === "asc" ? "desc" : "asc";
            } else {
                heroSort.key = key;
                heroSort.direction = key === "gold" || key === "level" || key === "kills" ? "desc" : "asc";
            }

            if (latestSnapshot) {
                renderHeroes(latestSnapshot);
            } else {
                updateSortButtons();
            }
            return;
        }

        var heroButton = event.target.closest(".hero-link");
        if (heroButton) {
            selectedHeroId = heroButton.getAttribute("data-hero-id") || "";
            if (latestSnapshot) {
                var hero = getAllHeroes(latestSnapshot).find(function (item) {
                    return pick(item, "HeroId", "heroId") === selectedHeroId;
                });
                selectedClanId = hero ? (pick(hero, "ClanId", "clanId") || "") : selectedClanId;
                renderSnapshot(latestSnapshot);
            }
            return;
        }

        var clanButton = event.target.closest(".clan-link");
        if (clanButton) {
            selectedClanId = clanButton.getAttribute("data-clan-id") || "";
            pushSelectionToUrl();
            if (latestSnapshot) {
                renderSnapshot(latestSnapshot);
            }
            return;
        }

        var commandButton = event.target.closest("[data-dashboard-command]");
        if (commandButton) {
            runDashboardCommand(commandButton.getAttribute("data-dashboard-command") || "");
        }
    });

    var hub = $.connection.campaignDashboard;
    dashboardHub = hub;
    hub.client.updateDashboard = renderSnapshot;
    hub.client.dashboardAuthConfig = applyDashboardAuthConfig;
    hub.client.dashboardCommandResult = function (result) {
        var ok = pick(result, "Ok", "ok");
        var message = pick(result, "Message", "message") || "";
        setBattleBoardMessage(message, !ok);
    };
    hub.client.dashboardAuthResult = function (result) {
        var ok = pick(result, "Ok", "ok");
        var message = pick(result, "Message", "message") || "";
        if (ok) {
            storeDashboardSession(
                pick(result, "Token", "token") || "",
                pick(result, "UserName", "userName") || ""
            );
            if (latestSnapshot) {
                selectedHeroId = "";
                selectedClanId = "";
                renderSnapshot(latestSnapshot);
            }
        }

        setBattleBoardMessage(message, !ok);
        updateBattleBoardState();
    };

    refreshButton.addEventListener("click", function () {
        hub.server.refresh();
    });

    if (twitchAuthButton) {
        twitchAuthButton.addEventListener("click", beginTwitchAuth);
    }

    $.connection.hub.start().done(function () {
        updateSortButtons();
        updateBattleBoardState();
        hub.server.getDashboardAuthConfig().done(applyDashboardAuthConfig);
        if (pendingTwitchAccessToken) {
            var token = pendingTwitchAccessToken;
            pendingTwitchAccessToken = "";
            completeTwitchAuth(token);
        }
        hub.server.refresh();
        window.setInterval(function () {
            hub.server.refresh();
        }, 2000);
    }).fail(function () {
        setText("campaign-meta", "Could not connect to BLT dashboard host.");
    });

    updateBattleBoardState();
})();
