# 🏛️ Project Sanctuary Server v2.1.0

**A 100% Local, Unrestricted, Zero-Telemetry Sovereign Fantasy & Companion Roleplay Server.**

Built as a private, self-hosted alternative to cloud companion platforms (PolyBuzz, Character.ai, Chai) where **your chats, characters, memories, diaries, portraits, and voices stay strictly on your own hardware** — never filtered by a cloud host, never logged, never sold, and never harvested to train third-party models.

---

## ✨ What's New in v2.1.0 (Sovereign Fantasy Overhaul)

- **Native Bare-Metal Sovereign Stack (Zero Python)**:
  - **Native `haven-cpp` Hot-Swap**: Live `POST /v1/models/load` hot-swapping, auto model directory registration, active model + hardware backend telemetry, and tuned DRY / Min-P / `repetition_penalty` streaming samplers.
  - **Zero-Python Offline Voice**: Routes natively to **[Vocal Forge](https://github.com/ash-forge/vocal-forge)** (`:18940`) and **Haven Voice**, preserving custom forged voice IDs verbatim via `/api/voice/voices`.
- **Deep Fantasy Roleplay Architecture**:
  - **5 Modular Unrestricted RP Modes**: `FantasyRpg`, `SlowBurn`, `DevotedPartner`, `SliceOfLife`, and `CardPure` — full creative freedom on your own hardware while faithfully honoring every character sheet and setting.
  - **Depth-Injected Author's Note**: Spliced directly into the conversation window at configurable depth (`0–8`) for laser-sharp pacing and tone control.
  - **2-Hop Recursive Lorebook Engine**: Multi-turn keyword + secondary-keyword scanning with recursive world-lore chaining and Tavern V2/V3 `character_book` import/export.
  - **Live PAD Affect, Dynamic Scene State & 5-Tier XP Progression**: Automatic `[SCENE: location | outfit | activity]` tracking and evolving emotional state per character.
  - **64-Bit HMB Chapter Chronicles**: Token-budgeted context packing + rolling chapter distillation anchored permanently into `sanctuary.hmb` (`HAVENMEM` v2, 128-dim semantic recall, zero SQLite).
- **RP Craft Studio (Web UI & Android Glass)**:
  - **Non-Destructive Swipes (`‹ 1/N ›`)**: Regenerate and switch across alternate takes seamlessly in `.hmb` plus Tavern V2/V3 `alternate_greetings`.
  - **Story Threads & Exact-Message Forking (`📖` / `🌿`)**: Run multiple story branches per character or fork a brand-new timeline from any turn.
  - **Director Whisper (`🎬 OOC`) & 5 Writing Styles**: Out-of-character scene direction + `VividNovel`, `ActionRpg`, `SlowBurnProse`, `SnappyChat`, and `Unchained` presets + `▶ Continue`.
- **Async Diffusion Studio & 1-Click Fantasy Forge**:
  - **Non-Blocking Async Scene Rendering**: Chat streams back immediately while `haven-diff-server` (`:1235`) renders in the background (`GET /api/chat/render/{jobId}`) and hot-swaps finished art directly into Chat and Gallery.
  - **Per-Character LoRA Consistency Lock**: Lock a Diffusion Forge LoRA + weight per companion card for consistent portraits and scene illustrations.
  - **1-Click Fantasy Character Forge**: Manifest a complete companion (card, alternate greetings, starter lorebooks, RP config, voice, and optional portrait) from a single concept prompt.
- **Bundled Android Glass Companion (`v2.1.0`)**:
  - Visit `/sanctuary-glass.apk` on your running server (or grab it from [project-sanctuary-android-glass](https://github.com/ash-forge/project-sanctuary-android-glass/releases)) for full mobile parity with Swipes, Threads/Forks, Director OOC, and Async Scene pop-in.
- **Zero-Trust Privacy & Security**:
  - **PBKDF2-SHA256 Privacy Vault PIN Lock**: Protects all private APIs, backups, and `/uploads/` media (`HTTP 423 Locked`).
  - **SSRF-Hardened LoRA Downloader** & **Zero-Telemetry Headers** (`Referrer-Policy: no-referrer`, `X-Content-Type-Options: nosniff`, `X-Frame-Options: SAMEORIGIN`).

---

## 🚀 Quick Start

### Option 1 — Prebuilt Release (Zero Prerequisites)
Download the latest release from **[GitHub Releases](https://github.com/ash-forge/sanctuary-server/releases)**:
- **Windows Installer**: `SanctuaryServer-Setup-v2.1.0-win-x64.exe` (self-contained .NET 10, no SDK needed)
- **Windows Portable**: `SanctuaryServer-v2.1.0-win-x64.zip` → run `sanctuary-server.exe --open`
- **Linux Portable**: `SanctuaryServer-v2.1.0-linux-x64.zip` → unzip and run `./sanctuary-server`

Open **`http://127.0.0.1:5200`** in your desktop or mobile browser.

### Option 2 — Run From Source (.NET 10 SDK)
```bash
cp appsettings.example.json appsettings.json
dotnet run
```

### Build Release Packages Locally
```powershell
pwsh -File .\publish.ps1 -Version 2.1.0
```

### Optional Environment Overrides
- `ASPNETCORE_URLS`: Override listen URL/port (e.g. `http://127.0.0.1:5200`).
- `SANCTUARY_HMB_PATH`: Override 64-bit `.hmb` binary vault location (defaults to `%APPDATA%/SanctuaryServer/sanctuary.hmb`).

---

## 🔗 Ecosystem
Part of the **[Ash Forge](https://github.com/ash-forge)** & **Haven Sovereign AI** ecosystem:
- **Forge your own weights**: [Mind Forge](https://github.com/ash-forge/mind-forge) (LLMs) · [Diffusion Forge](https://github.com/ash-forge/diffusion-forge) (Images/LoRAs) · [Vocal Forge](https://github.com/ash-forge/vocal-forge) (Voices) · [Avatar Forge](https://github.com/ash-forge/avatar-forge) (3D VRMs)
- **Mobile Client**: [Sanctuary Glass Android](https://github.com/ash-forge/project-sanctuary-android-glass)
- **Deploy weights in 1 click**: Drop GGUF/SafeTensors into `~/HavenSuite/models/` via [Ash Forge](https://github.com/ash-forge/ash-forge) and Sanctuary picks them up automatically.
