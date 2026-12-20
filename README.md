# BirdLock

A lightweight, strictly client-side companion mod for **[VKTR/TargetLockOn](https://thunderstore.io/c/valheim/p/VKTR/TargetLockOn/)** under **MyrkForge** that lets you lock onto Valheim's ambient birds (**Crows** and **Seagulls**) on vanilla dedicated servers.

## Why This Mod Exists

Ambient birds in Valheim use `RandomFlyingBird` and `Destructible` rather than `Character`, so `TargetLockOn` skips them when scanning creatures. **BirdLock** bridges `RandomFlyingBird` instances directly into `TargetLockOn`'s lock-on, cycling, camera tracking, marker, and ballistic lead pipeline without ever injecting fake `Character` components or touching network ZDO state.

## Features

- **100% Client-Side & Vanilla Server Safe:** Zero server installation required, zero ZDO writes, and zero physics or prefab tampering.
- **Native TargetLockOn Integration:** Uses your existing `TargetLockOn` keybinds, gamepad right-stick lock/flick, target cycling, camera speed, lock marker style (Ring or Crosshair), ballistic lead, and trajectory arc.
- **Granular Filtering:** Toggle landed vs. flying birds, enable/disable Crows or Seagulls individually, and optionally override max bird lock distance.
- **Live Config Reload:** Edit `BepInEx/config/myrkforge.targetlockon.BirdLock.cfg` while in-game to apply changes immediately.

## Requirements

- [BepInExPack Valheim](https://thunderstore.io/c/valheim/p/denikson/BepInExPack_Valheim/)
- [VKTR/TargetLockOn](https://thunderstore.io/c/valheim/p/VKTR/TargetLockOn/) (`0.9.0+`)

## Support & Donations

All MyrkForge mods are, and always will be, 100% free and open-source.

- **[Ko-fi.com/MyrkForge](https://ko-fi.com/myrkforge)**

## Source Code & Issue Tracker

- **Source Repository:** [github.com/MyrkForge/BirdLock](https://github.com/MyrkForge/BirdLock)
- **Bug Reports & Feature Requests:** [github.com/MyrkForge/BirdLock/issues](https://github.com/MyrkForge/BirdLock/issues)

## AI Development Disclosure

Portions of code, scripts, and documentation for this project were developed with AI assistance and reviewed/tested by the maintainer.
