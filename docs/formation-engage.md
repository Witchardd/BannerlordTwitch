# Formation Engage and shortcuts

`!form` is an alias for the enabled `!formation` command. It resolves to the
same command object, including its moderator restriction and detachment setting.
An explicitly configured `form` command takes precedence; disabling it blocks
the shortcut. No command or reward configuration needs to be duplicated.

| Command | Result |
| --- | --- |
| `!formation engage` or `!form eng` | Automatically detach and skirmish independently. |
| `!formation charge` or `!form char` | Existing detached charge behavior. |
| `!form detach` | Detach without issuing Engage. |
| `!form attach` | Rejoin the current formation. |
| `!form hold`, `!form follow` | Existing detached movement orders. |
| `!form 2` | Existing formation selection, respecting the configured class filter. |

`char` and `eng` work with either command name. Command and order matching are
case insensitive. Other prefixes are not guessed.

Engage requires a deployed hero under AI control and an active enemy. It uses
BLT's existing detachment bookkeeping, preserving the parent formation instead
of creating or rearranging divisions. It survives external formation transfers
and resumes after RTS returns a borrowed hero to AI.

Native detached AI heavily reduces ranged behavior. Engage instead restores
normal combat behavior, increases ranged preference outside immediate melee
danger, selects an ammunition-bearing ranged weapon, and enables fire at will.
It prefers a bow/crossbow/firearm/sling over throwing weapons when both have
ammunition. Normal weapon switching remains available for close combat.

Once per second, the hero evaluates the nearest active enemy. Native missile
range (or a projectile-speed estimate while switching weapons) determines an
approach/retreat position: 60% of range, capped at 70 meters for ranged weapons
and 22 meters for throwables. A tolerance band reduces movement oscillation.
Native navigation handles reachable movement and allows small adjustments for
a clear shot. Empty ammunition falls back to normal charge combat; picking up
ammunition allows Engage to resume ranged behavior. Engage does not provide
ammunition or guarantee a clear firing lane.

Changing orders or reattaching restores the firing order that preceded Engage.
Commands remain blocked during deployment, tournaments, naval missions, and
player control, using the existing FormationCommand safeguards.

Validation: Release builds succeeded; 24 shortcut/spacing policy checks and 36
admin/detachment lifecycle checks passed. The latter include automatic detach,
repeated Engage, mission ticks, formation transfer, player control, RTS resume,
and no-enemy failure. Live battle verification remains necessary for bow,
crossbow, throwable, mounted weapon use, ammunition exhaustion, pathfinding,
and changing from Engage back to Charge/Hold/Follow/Attach.
