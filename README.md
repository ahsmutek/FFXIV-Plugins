# FFXIV Plugins

My [Dalamud](https://github.com/goatcorp/Dalamud) plugins for Final Fantasy XIV. Each plugin
has its own folder; `shared/` holds code compiled into more than one (the shortcut picker
used by Flick Wheel and Job Profiles, the Icon Atlas link used by Flick Wheel and Retainer Cooldown, the map previews and game-map markers of Hunt Map,
PlaceFinder and ClueMage, and the controller navigation most windows use).

Made for my own use and shared as-is, without support or guarantees.

Third-party tools are against the FINAL FANTASY XIV Terms of Service; use at your own risk.
These read game data that can change with any patch, so they may break without notice.

Not affiliated with or endorsed by Square Enix. FINAL FANTASY XIV © SQUARE ENIX CO., LTD.

Every window works with a controller while it has focus, without Dalamud's gamepad mode: D-pad moves,
A presses, X starts typing, B backs out or closes, Y opens an item's menu (its right-click), L1/R1 switch
tabs. The game doesn't see those buttons meanwhile.

## Plugins

### [Retainer Cooldown](RetainerCooldown/)
Your next retainer venture as a native-looking cooldown icon on the HUD, with exact
remaining time and a separate icon once every venture is done. `/retcd`

### [Chocobo Barding](ChocoboBarding/)
Puts barding on your chocobo with one command, so a job macro can switch it with your gear
set: a full set (`/cbarding "Sophic"`), one piece per slot (`/cbarding "Suzaku" "Windswept" "Ice"`),
or the one picked for your job (`/cbarding job`). Only equips barding you own, and works
with the Companion window closed.

### [Flick Wheel](FlickWheel/)
A controller radial menu. Hold `Ctrl + ,`, flick the right stick
toward an entry, let go. Wheels for combat jobs, crafting/gathering jobs, and your own
shortcuts: windows, actions, items, emotes, macros and chat commands. `/flick`

### [Job Profiles](JobProfiles/)
Switches HUD layout, mount and minion whenever your job changes, set per role with per-job
overrides. Also gives pad buttons, combos and keys different actions by job and duty type.
`/jobprofiles`

### [Keep in Mind](KeepInMind/)
A checklist of ingredients to gather or buy by hand. Right-click an item in the
Crafting or Gathering Log and choose **Keep in mind**; the list groups and colours items by
where you get them. `/keepinmind`

### [GlamKit](GlamKit/)
Small glamour helpers, each can be turned off. **Glam Off** in the item menu of glamoured gear opens
the Fitting Room with the item's own look. **Keep for Glam** marks gear you want in the glamour dresser
later: it's bordered in your bags and Armoury Chest and marked in its tooltip until it's in the
dresser. `/glamkit`

### [ControllerKeeper](ControllerKeeper/)
Stops pad freezes when unrelated hardware (a USB stick, a virtual drive) comes and goes,
and keeps the game on the controller you picked. `/controllerkeeper`

### [CatProof](CatProof/)
Locks the keyboard so cats can't type in chat or press hotkeys while you play on a controller. The
controller, mouse and keys sent by software keep working, and a small box with an Unlock button shows
while locked. `/catproof`, also from a macro or Flick Wheel

### [PlaceFinder](PlaceFinder/)
Finds small named places like The Slow Wash without a web search. List your current zone's
places, browse by region or A–Z, or search, all with the D-pad and a map preview. Press A to
open the map with the place flagged. `/place`

### [Hunt Map](HuntMap/)
Finds where any hunt mark can spawn, B to SS rank, starting with the targets of your Elite Mark
Bills. Shows the spots on the game's own map and lets you tick them off with the D-pad. `/huntmap`

### [ClueMage](ClueMage/)
Where to learn every Blue Magic spell: open-world enemies on a map, duties with a Duty Finder shortcut, hunts and the
Masked Carnivale. Marks nearby enemies that teach a spell you haven't learned, on any job, and puts tracked spells' spots
on the game's map. Look up an unlearned spell straight from the Blue Magic Spellbook. `/cluemage`

### [Sundries](Sundries/)
Small quality-of-life helpers, each turned on and set up in one settings window. **Guide Highlight**
borders the mount you're riding in the Mount Guide and the minion you have out in the Minion Guide.
**Minimap Zoom** lets the minimap zoom out past the game's 1.25 limit, down to 0.25, and keeps your zoom
across job changes, zoning and logins. `/sundries`

### [Commendable](Commendable/)
Remembers what other players chose to do for you during a duty (raises, partners, protection, cards, Esuna) and who
used limit breaks, and shows it when the duty ends, so commending is easy. Bookmark players with a note from their
right-click menu. `/commendable`

### [Grounded](Grounded/)
Explore on foot and on ground mounts again after unlocking flying: mounts jump instead of taking off, by default,
per expansion or per zone, with temporary flight for gathering or quests. Your aether current progress is untouched.
`/grounded`, also from a macro or Flick Wheel

### [Icon Atlas](IconAtlas/)
Every game icon ID range, from job actions to map markers and plate frames, with the icons
drawn from your game files. Search ranges or jump to an ID, then inspect and copy an icon's
ID or path. Flick Wheel and Retainer Cooldown open it to choose icons. `/iconatlas`

## Installing

In `/xlsettings` → Experimental → Custom Plugin Repositories, add

```
https://github.com/ahsmutek/FFXIV-Plugins/releases/download/plugins/repo.json
```

and save. Every plugin then shows up in `/xlplugins` and updates like any other. Each push to
`main` rebuilds them all.

## Building

From a plugin's folder:

```sh
dotnet build -c Debug
```

Then add the DLL from `bin\Debug\` as a dev plugin (`/xlsettings` → Experimental → Dev
Plugin Locations).

## License

Copyright © 2026 ahsmutek. Licensed under the
[GNU Affero General Public License v3.0 or later](LICENSE), the same license as Dalamud.
Anything you distribute that's based on these must also be released under the AGPL with
its source. Provided as-is, without warranty.

Icons are from [Tabler Icons](https://github.com/tabler/tabler-icons) (MIT, see
[shared/Icons/LICENSE-tabler-icons.txt](shared/Icons/LICENSE-tabler-icons.txt)).
