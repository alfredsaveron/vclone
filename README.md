# VClone

![Banner](docs/images/banner.png)

<p align="center">
  <a href="https://github.com/alfredsaveron/vclone"><img src="https://cdn.jsdelivr.net/npm/@intergrav/devins-badges@3/assets/compact/available/github_46h.png" alt="GitHub"></a>
</p>

> [!WARNING]
> **Singleplayer only.** Please do not use this mod in GTA Online, FiveM, or any other multiplayer environment, it is strictly built for Story Mode.

> GTA Online uses BattlEye and script-hook detection, so running client mods online will almost certainly get your account flagged or permanently banned. Always remember to remove `VClone-alpha-v1.dll` (and your ScriptHook files) from the `scripts/` folder before playing GTA Online, just to be safe and clean.

A singleplayer GTA V mod that brings GTA VI's key-cloning mechanic into Los Santos, steal parked cars quietly, dodge witnesses, and fence hot rides at Los Santos International Airport Customs.

## Features

- **Key Cloning:** Clone parked cars quietly instead of smashing the window.
- **Unlock Progression:** Franklin starts with it; Michael & Trevor dial `555` to get the hardware/app.
- **Classic Cars:** Old cars use physical keys and can't be cloned.
- **Witnesses and Hot Zones:** Cloning near people, police stations, or the Epsilon building triggers 1 star.
- **LSIA Chop Shop:** Fence cloned cars outside LSIA Customs (payout scales with class, health & crashes; 15m cooldown; no quick-repair flips).

## Preview

<img src="docs/images/clone.gif" alt="Key Cloning" width="100%" />

<img src="docs/images/selling.gif" alt="Selling at LSIA Customs" width="100%" />

<p align="center">
  <img src="docs/images/requirements.png" alt="Requirements" width="680" />
</p>

- Grand Theft Auto V Legacy Edition
- [ScriptHookV](http://www.dev-c.com/gtav/scripthookv/)
- [ScriptHookVDotNet](https://github.com/scripthookvdotnet/scripthookvdotnet) (v3 / Nightly recommended)

<p align="center">
  <img src="docs/images/installation.png" alt="Installation" width="680" />
</p>

1. Build the project (`dotnet build --no-restore -c Release`) or grab `VClone-alpha-v1.dll` from releases.
2. Open your main `GTA V` folder and create a `scripts` folder if you don't already have one.
3. Drop `VClone-alpha-v1.dll` into `GTA V/scripts/`.
4. Launch Story Mode.

> [!IMPORTANT]
> This is an experimental hobby project made for anyone who can't meet the requirements to play GTA VI yet. **Since it's a side project, expect a few bugs here and there.**

## Credits

Typography generated with [VI Text Generator](https://vi-text-generator.vercel.app/)

## License

[GPL-3.0](LICENSE)
