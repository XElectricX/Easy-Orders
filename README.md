# Easy Orders

A quality-of-life mod for **Torpedia** (requires **Torpedo Loader**).

**Double-click** the **Harvest**, **Salvage**, or **Stow** button on the top bar — or **double-press** its keybind — to queue every visible target on screen at once. Things hidden in fog of war or already queued are skipped automatically.

---

## Quick Install

1. Install **Torpedo Loader** (`v1` or newer).
2. Download `EasyOrders-*.zip` from **Releases** and extract the `easy_orders` folder into:
   ```text
   Documents\My Games\Torpedia\Mods\easy_orders
   ```
3. Launch Torpedia with Torpedo Loader, open **Mods** on the main menu, enable **Easy Orders**, and click **Restart**.

---

## Settings (`EasyOrders.ini`)

A default [`EasyOrders.ini`](EasyOrders.ini) is created automatically in your `easy_orders` folder on first launch (and is preserved when you update the mod). Change any option to `true` or `false` to turn features on or off:

```ini
[EasyOrders]
EnableHarvest = true
EnableSalvage = true
EnableStow = true
ShowToasts = true
```

Changes apply when you restart the game (or immediately with the `easyorders_reload` command in the `\` console).

---

## Troubleshooting

- Open the in-game `\` console and run `modinfo easy_orders` to check that Easy Orders loaded cleanly (`status=LOADED`).
- Check `<GameDir>\ModLoader\ModLoader.log` for errors or config warnings.

---

## Developer Info

### Order Rules & Console Commands
- **Harvest**: Mirrors `AreaOrder.QueueHarvest` (`TerrainManager.Features` and dead harvestable `Creature.Corpses`).
- **Salvage**: Mirrors `AreaOrder.QueueSalvage` (wrecked `Structure.CanSalvage` and unstored salvageable `Pile` items).
- **Stow**: Mirrors `AreaOrder.QueueStow` (unstored, stowable, carryable loose `Item`s; excludes `Pile` and `TooHeavyToCarry`).
- **Guards**: Skips on Main Menu, World Map, or Grid Base Editor; works while running or paused.
- **Console commands (`\`)**: `easyharvest`, `easysalvage`, `easystow`, `easyorders_reload`.

### Building from Source
Requires **Torpedo Loader**'s `sdk/` folder (`Torpedia.ModSdk.props` / `Torpedia.ModSdk.targets`) and the extracted reference assemblies in `Torpedo-Loader/extracted/`.

- Side-by-side with `Torpedo-Loader` (`..\Torpedo-Loader\sdk\` exists):
  ```powershell
  dotnet build -c Release
  ```
- Standalone checkout (point `TorpediaSdkDir` at your local `Torpedo-Loader/sdk` folder):
  ```powershell
  dotnet build -c Release -p:TorpediaSdkDir="C:\path\to\Torpedo-Loader\sdk"
  ```
- Build and copy straight into your live `Mods\` folder:
  ```powershell
  dotnet build -c Release -p:DeployMod=true
  ```

Compiled output is staged in `dist/easy_orders/`. Run `.\package_release.ps1` to build and package `dist/EasyOrders-v<version>.zip` (e.g. `EasyOrders-v1.zip`) for GitHub Releases.

### Project Layout
```text
Easy-Orders/
├── mod.toml                    # Torpedia mod manifest (id = "easy_orders")
├── EasyOrders.csproj           # MSBuild project (imports Torpedia.ModSdk)
├── EasyOrders.ini              # Default configuration template
├── src/
│   ├── EasyOrdersMod.cs        # TorpediaMod entrypoint & console commands
│   ├── EasyOrdersConfig.cs     # EasyOrders.ini reader & default file generator
│   ├── OrderTriggerPatches.cs  # Harmony patches (button double-click & keybind double-press)
│   └── VisibleOrderQueuer.cs   # Camera bounds, fog-of-war filtering & task queuing
├── package_release.ps1         # Local release build & zip packager
├── LICENSE                     # PolyForm Noncommercial License 1.0.0
└── README.md
```

---

## License

Licensed under the [PolyForm Noncommercial License 1.0.0](LICENSE).
