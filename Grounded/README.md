# Grounded

Explore on foot and on ground mounts again after unlocking flying. While Grounded is on, a mount jumps instead of
taking off, as it does in a zone whose flying you haven't unlocked yet.

## Usage

- `/grounded` opens settings. `/grounded toggle`, `/grounded on` and `/grounded off` turn the restriction on or off,
  and `/grounded status` says whether you can fly where you are. All of them work from a macro or a Flick Wheel
  shortcut; a `/grounded` shortcut without its own icon shows footprints while grounded and a feather otherwise.
- **Where you can fly**: a default (ground only to start with), then a setting per expansion, then per zone. A zone's
  own setting comes first. The zone list has every field zone with aether currents, can be searched, and also shows
  the zone you're in, so places like the Diadem or Island Sanctuary can get a setting too.
- **Temporary flight** allows flying for a while without changing those settings: until you change zone, until you
  dismount, or until you end it. Start or end it in settings or with `/grounded fly`; `/grounded fly zone`,
  `fly dismount` and `fly manual` pick how long. It also ends when Grounded is turned off or the game closes.
- The server info bar shows **Grounded**, **Flight allowed** or **Temporary flight**, and **Grounded** wherever you
  can't fly anyway, such as towns and zones whose flying you haven't unlocked; click it to turn Grounded on or off,
  or right-click it for settings. A notification says when flying becomes allowed or not, on entering a zone you can
  fly in or when you change it. Both can be turned off.
- **Off while away from your home world** (in settings) lets you fly as usual while visiting another world or Data
  Center.

Mounting, dismounting, riding, swimming and jumping are untouched, and so is your aether current progress: Grounded
never allows flying where the game wouldn't. Turning it off or unloading it restores flying at once.

If the restriction starts while you're flying (you turn it on, temporary flight ends, or you fly into a grounded
zone), your mount descends and lands, with the game's "no aether currents beyond this point" message. Over a gap
with no ground below, the descent starts once there is. A dive under way carries on, and cutscenes are left alone.
If the game ties mounted diving to flying, it's off while grounded too, as before unlocking flight.

## How it works

The game asks one function, `Control.GetFlightAllowedStatus`, whether you may fly; its jump handler takes off only
when the answer is `CanFly` and otherwise does an ordinary mounted jump. Grounded hooks that function and answers
`MountedButCannotFly` (the game's own answer before flying is unlocked) while you're grounded and not already flying
or diving.

To land someone already flying, Grounded sets `TerritoryInfo.FlyingDisabled`, the flag for a no-fly area, until you
touch down; the game's flight update then descends as it does at the edge of one. Nothing is sent to the server
beyond your ordinary movement.

## Build

```sh
dotnet build -c Debug
```

Then load `bin\Debug\Grounded.dll` as a Dalamud dev plugin
(`/xlsettings` → Experimental → Dev Plugin Locations).
