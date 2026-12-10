# ClueMage

Shows where to learn every Blue Magic spell, marks nearby enemies that teach one you haven't learned, on any job, and
puts the spots of spells you track on the game's map.

## Usage

`/cluemage` opens it; again brings it back from the game, or hides it. `/cluemage 36` (or `#36`) opens that spellbook
number, `/cluemage blood drain` a spell by name or a search, `/cluemage nearby` the Here tab, `/cluemage tracked` the
Tracked tab and `/cluemage config` the settings.

| Tab | Shows |
|---|---|
| **Here** | Spells learned in your current zone or duty. |
| **Tracked** | The spells you track, per character. |
| **Spells** | Every spell, searchable by name, number, enemy, zone or duty, and filtered by unlearned and by where it's learned. |
| **Settings** | Which expansions the Spells tab shows and whether it leaves out places you can't get to yet, the enemy markers, the game-map spots and the spellbook lookup. |

Opening a spell lists where it's learned: open-world enemies with their zone and map coordinates, hunt marks,
dungeon, trial and raid bosses, Masked Carnivale stages and the Whalaqee Totem. An open-world source shows on a map
you can zoom with the wheel and drag: the ring is where FFXIV Collect places it, a diamond is an enemy that teaches it
in view right now, and the dot is you. **Flag** opens the game's map with a flag there, **Open map** opens it on that
zone, and **Duty Finder** opens the Duty Finder on the duty (you queue yourself). **Track** (or Y/right-click on a list
row) tracks the spell; a learned spell stops being tracked by itself. Sources you haven't unlocked, a duty you can't queue
for yet or a zone with no attuned aetheryte, are greyed out.

The window works with a controller like the others (D-pad, A, B, L1/R1, Y for a row's menu).

## Enemy markers

Enemies within range that teach a spell you haven't learned get its icon over their head, with a gold star for tracked
spells. On Blue Mage, once an enemy has used a spell it teaches, that marker gets a green tick: kill it now to have a
chance to learn it. The marker can instead be the Blue Mage job icon, plain or framed, or any game icon (picked in Icon Atlas if it's
loaded); then an enemy gets one marker however many spells it teaches. Settings also choose which spells get markers, whether they show on jobs other than Blue Mage
and inside duties, and the markers' look and range. Markers hide in cutscenes and while the UI is hidden.

## Game map

Tracked spells' open-world spots show on the game's map and minimap as a blue drop. Each can be turned off in Settings.

## Blue Magic Spellbook

Point at an unlearned spell in the spellbook and click the magnifier on it, or select it with the controller and press X
(the hint under it says so). ClueMage opens on the spell beside the book; B closes it and gives the controller back to the
book. Turn this off in Settings.

## How it works

Spell sources come from [FFXIV Collect](https://ffxivcollect.com)'s spell list, rebuilt into `data/spells.json` by
`data/update-spells.ps1` (run it after a patch adds spells; the plugin itself never goes online). Enemy, zone and duty
names are matched to the game's IDs at load, so enemies are recognised by name ID and zone in any language. Its map
coordinates are rounded, so a ring marks an area rather than a spawn point; sources without coordinates show no map.
`/cluemage debug` logs anything that didn't match, and the spellbook's slots.

An enemy using its spell is seen in the actions the game receives. Enemies use their own copy of a spell, so it's matched
by name, and a boss's spell cast by an untargetable helper counts for the boss; `/cluemage debug` also lists spells no
enemy action is named like.

Learned spells, unlocked duties and attuned aetherytes are read from your character's state, which works on any job. The
spellbook lookup reads the book's slots and the controller's cursor and draws over it, as GlamKit does in Gear Selection;
nothing is added to the game's window, and the game still sees the X press. Map spots are added after the game's own
markers and put back when the game rebuilds them, as in Hunt Map.

The spell data is © 2019 Matt Antonelli, MIT licence (`LICENSE-ffxiv-collect.txt`).

## Build

```sh
dotnet build -c Debug
```

Then load `bin\Debug\ClueMage.dll` as a Dalamud dev plugin
(`/xlsettings` → Experimental → Dev Plugin Locations).
