# charon9584-QuestNavHud

A lightweight, native-style in-raid quest objective compass HUD for **SPT 5.0** (EFT 1.3.5 / Unity 6 / BepInEx 6 IL2CPP).

- **GUID**: `com.charon9584.questnavhud`
- **Author**: `charon9584`
- **Type**: Standalone, client-only BepInEx 6 (IL2CPP) plugin

## Features

- **Manual Quest Tracking Toggle**: Adds a small tracking dot to the top-left corner of each trader avatar on the **Tasks** screen.
  - **Black dot (Inactive)**: HUD stays in translucent standby mode.
  - **Green dot (Active)**: Activates directional arrow, live distance, and quest name toward the nearest incomplete objective on the current map.
- **Dynamic Scene Resolution (Vanilla & Custom Mods)**: Indexes scene triggers (`TriggerWithId`), `QuestLocationObject`, and dedicated quest loot (`Item.QuestItem == true`) once on raid start (`Priority.Last`), automatically supporting both vanilla quests and custom trader/zone mods (such as WTT-based quests) with no hardcoded coordinate tables.
- **Smart Objective Filtering**:
  - **Navigates**: Beacon/marker placement (`ConditionPlaceBeacon`), item stashing/repairing (`ConditionLeaveItemAtLocation`), zone visits/exploration (`ConditionVisitPlace`, `ConditionInZone`, pure visit `ConditionCounterCreator`), flare zones (`ConditionLaunchFlare`), location triggers (`ConditionLocationTrigger`), `QuestLocationObject`, and dedicated quest item pickups (`ConditionFindItem` where `QuestItem == true`).
  - **Automatically Ignores (Standby)**: Quests for other maps, combat/elimination objectives (`ConditionKills`, `ConditionHit`, `ConditionShots`), item handover conditions (`ConditionHandoverItem`), and regular loot collection (`QuestItem == false`).
- **Native UI Layer Integration**: Mounted inside EFT's native `CommonUI` canvas at the BattleUI layer — renders naturally behind the Inventory/Tasks overlay when pressing `TAB` (configurable) and disappears immediately on `ESC` menu / settings / post-raid screens.
- **Zero-Scan Performance**: Single one-time index on raid start, zero `FindObjectsOfType` polling during gameplay, pre-cached distance strings, dirty-checked TMP updates, and negligible per-frame overhead.
- **Full F12 Customization (Auto EN / 中文)**: Real-time sliders and toggles for scale, radar box size, quest name font size, screen offsets, individual frame/ring/background opacities, colors, and independent display toggles (game time, distance, quest name). Defaults to English and automatically switches F12 labels/descriptions to Chinese when the EFT client language is set to Chinese (while keeping stable English config keys).

## Compatibility

- **Client-only** BepInEx 6 (IL2CPP) plugin — no server mod required.
- Built and tested for **SPT 5.0.0** (EFT 1.3.5.48982 / Unity 6 / .NET 10).
- *Fika*: Client-side read-only design should be broadly compatible for zone objectives, but has not been tested on a Fika setup yet.

## Installation

1. Download `charon9584-QuestNavHud-1.0.0.7z`.
2. Extract directly into your SPT root folder so the files land at:
   ```text
   <SPT Root>\BepInEx\plugins\charon9584-QuestNavHud\charon9584-QuestNavHud.dll
   <SPT Root>\BepInEx\plugins\charon9584-QuestNavHud\LICENSE
   ```
3. Launch the game. Open the **Tasks** tab to click the dot on any quest avatar, and press **F12** to customize appearance and layout.

## Building from Source

Requires **.NET 10 SDK** and an SPT 5.0 installation that has been launched at least once (so `BepInEx\interop\` is generated).

```powershell
dotnet build QuestNavHud.csproj -c Release -p:GameRoot="C:\Path\To\Your\SPT"
```

Alternatively, create a local `Directory.Build.props.user` (git-ignored):

```xml
<Project>
  <PropertyGroup>
    <GameRoot>C:\Path\To\Your\SPT</GameRoot>
  </PropertyGroup>
</Project>
```

Then run:

```powershell
dotnet build QuestNavHud.csproj -c Release
```

The compiled DLL will be output to `bin\Release\charon9584-QuestNavHud.dll`.

## License

MIT License — see [LICENSE](LICENSE).
