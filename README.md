# VClone

![Banner](docs/images/banner.png)

An experimental GTA V singleplayer mod that brings the GTA VI-style key-cloning mechanic into GTA V Story Mode, so you can steal parked cars quietly instead of smashing the window every time.

> [!WARNING]
> **Singleplayer only.** Do not use this in GTA Online, FiveM, or any multiplayer environment.
> GTA Online uses BattlEye and script-hook detection, so running client mods online will get your account flagged or permanently suspended. Always remove `VClone.dll` and ScriptHook files from your `scripts/` folder before launching Online.

## Features

- **Key Cloning Minigame:** Walk up to a parked car and clone the key fob instead of smashing the window. Keep the signal aligned until the ring fills up.
- **Character Progression:** Franklin starts with the cloner. Michael and Trevor have to dial `555` on their phone to track down the hardware first.
- **Classic:** Old cars use physical turn keys, so you can't clone them.
- **Witnesses & Hot Zones:** Cloning keys in front of people or too close to police stations & the Epsilon building will get you a 1-star wanted level.
- **LSIA Chop Shop:** Bring cloned cars to the spot right outside LSIA Customs to fence them for cash.
  - Payout depends on vehicle class, health, and how many times you crashed it on the way.
  - If you repair the car within 5 minutes of cloning it, the buyer won't take it.
  - 15-minute real-time cooldown between sales.
  - Protagonist personal vehicles can't be sold.

## Preview

![Key Cloning](docs/images/clone.gif)

![Selling at LSIA Customs](docs/images/selling.gif)

## Requirements

- Grand Theft Auto V Legacy Edition
- [ScriptHookV](http://www.dev-c.com/gtav/scripthookv/)
- [ScriptHookVDotNet](https://github.com/scripthookvdotnet/scripthookvdotnet) (v3)

## Installation

1. Build the project (`dotnet build --no-restore -c Release`) or grab `VClone.dll` from releases.
2. Drop `VClone.dll` into your `GTA V/scripts/` folder.
3. Launch Story Mode.

## Disclaimer

This is an experimental hobby project made for anyone who can't meet the requirements to play GTA VI yet. Since it's a side project, expect a few bugs here and there.
