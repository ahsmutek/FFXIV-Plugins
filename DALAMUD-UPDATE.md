# After a Dalamud update

## Every update

- [ ] Refresh the local dev Dalamud, which the SDK builds against: extract
      `https://goatcorp.github.io/dalamud-distrib/latest.zip` into `%APPDATA%\XIVLauncher\addon\Hooks\dev`.
      Its `Dalamud.dll` version should match the newest `Hooks\<version>` folder.
- [ ] Build every plugin in Debug and fix errors and new obsolete warnings (usually ClientStructs renames):
      ```powershell
      Get-ChildItem */*.csproj | ForEach-Object { dotnet build $_ -c Debug }
      ```
- [ ] Load each plugin from `bin\Debug\` and check `/xllog` for load or hook errors.
- [ ] Smoke-test what relies on game memory:
  - [ ] **GlamKit**, **Keep in Mind**: item tooltip lines (both hook the same `Generate` signature, so fix both together)
  - [ ] **Sundries** Minimap Zoom: fixed offsets `0x264` / `0x1A8` and node IDs in [NaviMap.cs](Sundries/NaviMap.cs); drop them if ClientStructs now maps the zoom
  - [ ] Controller navigation in any window (the `PadDevice.Update` hooks in [PadNav.cs](shared/Controller/PadNav.cs) and each plugin's `PadBlocker`)
  - [ ] **Flick Wheel** opens and runs an entry
  - [ ] **Job Profiles**: job switch applies, mount roulette (`ActionManager.UseAction` hook)
  - [ ] **GlamKit**: Compare As (`AgentItemComp.CompareItem` hook), Keep for Glam borders, Gear Selection toggle
  - [ ] **Commendable**: summary after a duty (`ActionEffectHandler.Receive` hook)
  - [ ] **Retainer Cooldown** HUD icon, **Chocobo Barding** `/cbarding job`
  - [ ] **Grounded**: a flying mount jumps instead of taking off in a flight zone (`Control.GetFlightAllowedStatus` hook),
        and `/grounded on` mid-flight lands you (`TerritoryInfo.FlyingDisabled`)

## API level bump (new Dalamud.NET.Sdk major)

- [ ] Change `Dalamud.NET.Sdk/<version>` in every plugin's `.csproj`
- [ ] Restore with `dotnet restore --force-evaluate` so each `packages.lock.json` updates
- [ ] If the .NET version changed: `dotnet-version` in [publish.yml](.github/workflows/publish.yml) and
      `TargetFramework` in [Replay.csproj](Commendable/Replay/Replay.csproj)
- [ ] Read the Dalamud API changelog for removed or renamed services

## If it came with a game patch

- [ ] **ClueMage**: run [update-spells.ps1](ClueMage/data/update-spells.ps1) for new Blue Magic spells and check what it couldn't read
- [ ] **Hunt Map**: update `marks.json` from ffxiv-huntmaps-maker for new marks
- [ ] **Commendable**: add new raise or targeted actions to [Registry.cs](Commendable/Registry.cs), then replay saved duties with the Replay tool
- [ ] **Icon Atlas**: extend [Ranges.cs](IconAtlas/Ranges.cs) for new icon ranges
- [ ] **PlaceFinder**, **Hunt Map**, **ClueMage**: map previews and markers on new zones

## Publish

- [ ] Push to `main` and check the Actions run publishes every plugin to `repo.json`
