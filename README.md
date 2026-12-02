# OrionClient

A custom Windows Roblox launcher and client optimizer with a **Liquid Glass Black & White** aesthetic, built on [OrionClient](https://github.com/N3XT3R1337/OrionClient) / [Bloxstrap](https://github.com/bloxstraplabs/bloxstrap).

## Features

- **Liquid Glass Black & White UI** — Frosted dark glass surfaces, specular 1px white borders, pure monochrome white primary actions, and themed loading/updating/launching dialogs.
- **Lunar-Style Launch Dock & Right-Shift Mods Overlay** — Bottom launch bar with FPS profile cycler, quick-launch button, and an in-launcher `R-Shift` Mods Overlay for toggling FPS Unlocker, Performance HUD, Multi-Instance, Discord RPC, D3D11, and Launch Optimizer.
- **Roblox Account Avatars & Multi-Account Vault** — Live Roblox headshot avatars in the sidebar, header, and dashboard, with DPAPI-encrypted multi-account management.
- **Multi-Instance** — Run multiple Roblox clients simultaneously.
- **FPS Unlocker & Presets** — Built-in `FramerateCap` and FastFlag control for uncapped or monitor-matched frame rates.
- **Hardware Optimizer** — Auto-detect CPU/GPU/RAM tier and generate tuned FastFlag presets.
- **Session & Performance Overlay** — Track playtime, server history, and live FPS/CPU/RAM/Ping overlay.
- **Server Browser & FastFlag Editor** — Public server filtering and full FastFlag management.

---

## Building

Requires **.NET 8 SDK** and Windows 10 or later.

```powershell
dotnet build OrionClient.sln -c Release
```

Output: `OrionClient/bin/Release/net8.0-windows/OrionClient.exe`

## Publishing a Release (self-contained single exe)

```powershell
dotnet publish OrionClient/OrionClient.csproj -c Release -r win-x64 -p:PublishSingleFile=true --self-contained true
```

Output: `OrionClient/bin/Release/net8.0-windows/win-x64/publish/OrionClient.exe`

## License

MIT License. See [LICENSE](LICENSE) and [LICENSE.Bloxstrap](LICENSE.Bloxstrap).
