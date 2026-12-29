# BLT and Anno Domini 1401

Inspected installation: `AD1401P` v0.1.0 and `AD1401.WarSails`.

## Implemented integration

- All four BLT module manifests load after the optional Anno Domini modules. BLT still works when Anno Domini is absent.
- BLT wraps the most recently registered damage, party size, party speed, and clan tier models. This preserves the conversion's models and bundled combat changes before applying BLT bonuses.
- New viewer heroes prefer a town matching their historical culture, with a fallback when that culture has no town.
- Cultural equipment selection respects the purchased tier and exact-tier requests in Anno Domini instead of always selecting the culture's highest tier.
- Both retinue systems support short historical levy/household trees. Non-Anno trees inspect every upgrade branch, rather than only the first branch.
- Disabled militia and elite-militia options no longer add ranged militia anyway. Missing militia entries are handled independently.
- Existing native spawning continues to use the conversion's troop equipment. The installed WholeKits patch explicitly skips heroes, so it should preserve BLT hero equipment while handling troop kits normally.
- The TAOM race/equipment restrictions remain specific to TAOM; they do not apply to this historical conversion.

## Installed-data checks

The offline audit found 34 main cultures and 353 wanderer templates. All wanderer culture references, main-culture basic/elite troop roots, and troop upgrade targets resolved. Tests also cover optional load order, short/asymmetric retinue trees, and absence of mandatory Anno assembly dependencies.

These checks establish file/API compatibility, not complete gameplay certification.

## Launcher preparation

Enable `AD1401P` and `AD1401.WarSails`, with their required native modules and NavalDLC. BLT follows them in load order.

The conversion bundles several mods. Its manifest declares the separate **Ben's Armory** and **BannerColorPersistence** modules incompatible; both were selected in the saved launcher configuration during this audit. Disable those separate copies when using Anno Domini. Inspect the conversion's dependency/incompatibility list before retaining other mods from the previous campaign setup.

The launcher selection and saved campaigns are not changed by this patch.

## Required live validation

In a separate Anno campaign/save, check:

1. Adoption in two historical cultures; initial location and appearance.
2. Class selection, purchased equipment tiers, cultural equipment, and mounted classes.
3. Primary/secondary retinue recruitment and upgrades, with militia toggles both off and on.
4. Deployment summoning, reinforcement summoning, formation changes, detach/charge, and battle rewards.
5. Ship summoning with the War Sails module enabled.
6. Joining the player's clan, viewer parties, clans/kingdoms, family, and dashboard fief upgrades/projects.
7. Save/reload persistence for heroes, equipment, gold, XP, powers, retinue, and parties.

Twitch OAuth, channel-point recovery, the dashboard tunnel, and OBS overlays remain the existing integration. Cross-conversion roster migration still needs explicit culture/race mapping; this patch does not silently convert an existing roster's identity.
