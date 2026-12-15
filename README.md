# 🏛️ Project Sanctuary Server v2.0

**A 100% Local, Sovereign, Zero-Telemetry Companion & Fantasy Roleplay Server.**

Built as a private, self-hosted alternative to cloud companion platforms (PolyBuzz, Character.ai, Chai) where **your chats, characters, memories, diaries, portraits, and voices stay strictly on your own hardware** — never logged, never sold, and never harvested to train third-party models.

---

## ✨ What's New in v2.0

- **Zero-SQLite Native 64-Bit HMB Binary Vault (`sanctuary.hmb`)**:
  - **Zero External NuGet Dependencies**: Completely replaced SQLite with a pure C# 64-bit **`HAVENMEM` v2 (`0x00020000`)** binary engine (`HmbVaultEngine`) — 100% byte-for-byte binary-compatible with `haven-cpp`, `haven-server-cs`, and `hmb-core.js`.
  - **128-Dim Semantic Vector Recall**: Companion memories live natively in HMB cognitive partitions (`CORE_IDENTITY`, `EPISODIC`, `SEMANTIC`, `EMOTIONAL`) with cosine similarity + salience scoring, plus autonomic `[REMEMBER: CATEGORY | Title | Content]` tag support and `/api/hmb/search`.
  - **Atomic Crash-Safe Persistence**: All cards, conversations, lorebooks, diaries, gallery metadata, settings, and PBKDF2 PIN hashes persist atomically in a single portable `.hmb` file.
- **Bare-Metal Sovereign AI Integration**:
  - **LLM Runtime**: Auto-connects to **[haven-cpp](https://github.com/ssfdre38/haven-cpp)** (`:11436`), local `llama-server` (`:11438`), or **[Haven Server CS](https://github.com/ssfdre38/haven-server-cs)** (`:18799`) via OpenAI-compatible `/v1/chat/completions`, with **real-time SSE token streaming** (`/api/chat/stream`).
  - **Diffusion & Instant Selfies**: Auto-connects to **haven-diff-server** (`:1235`) with structured LoRA injection, plus automatic discovery of checkpoints & LoRAs forged in **[Ash Forge / Diffusion Forge](https://github.com/ash-forge/ash-forge)** (`~/HavenSuite/models/`), keeping legacy `sd-server` (`:7860`) as fallback.
  - **100% Offline Voice TTS**: Zero cloud TTS calls — routes strictly through local **Vocal Forge / Haven Voice**, local Kokoro-ONNX (`~/HavenSuite/models/voices`), or on-device OS speech synthesis.
- **Zero-Trust Privacy & Security**:
  - **PBKDF2-SHA256 Privacy Vault PIN Lock**: Lock all private API routes, database backups, and `/uploads/` media with a salted PIN + rate-limited lockout (`HTTP 423 Locked` while locked).
  - **Hardened LoRA Downloader**: HTTPS-only with DNS-resolved SSRF protection (blocks loopback, RFC1918, CGNAT, and link-local ranges) and strict filename containment.
  - **Zero-Telemetry Response Headers**: `Referrer-Policy: no-referrer`, `X-Content-Type-Options: nosniff`, `X-Frame-Options: SAMEORIGIN`.
- **Deep Companion Continuity & Roleplay UX**:
  - **Active 64-Bit HMB Memory Recall**: Extracts deduplicated personal facts/preferences per character into native `.hmb` cognitive partitions and semantically recalls them into every conversation, with full View/Add/Delete UI.
  - **Full Message Controls**: Live streaming bubbles, **Regenerate**, **Edit**, **Delete**, and **1-Click Offline Voice** playback.
  - **Tavern V1/V2/V3 Card Support**: Drag-and-drop PNG/JSON import, 1-click JSON export, clone, Fantasy Matrix builder, Lorebooks, Group Roleplay, Secret Diary, Wardrobe, and VRM Stage.
  - **Mobile-Ready Web UI**: Responsive slide-out drawer, `100dvh` safe-area layout, and touch-friendly composer for phones and tablets.

---

## 🚀 Quick Start

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/)
- Any local sovereign model runtime (recommended: **[Ash Forge](https://ash-forge.com)** / **haven-cpp** + **haven-diff-server**, or local `llama-server`)

### Run Locally
```bash
cp appsettings.example.json appsettings.json
dotnet run
```
Open **`http://127.0.0.1:5200`** in your desktop or mobile browser.

### Optional Environment Overrides
- `ASPNETCORE_URLS`: Override listen URL/port (e.g. `http://127.0.0.1:5200`).
- `SANCTUARY_HMB_PATH`: Override 64-bit `.hmb` binary vault location (defaults to `%APPDATA%/SanctuaryServer/sanctuary.hmb`).

---

## 🔗 Ecosystem
Part of the **[Ash Forge](https://github.com/ash-forge)** & **Haven Sovereign AI** ecosystem:
- **Forge your own weights**: [Mind Forge](https://github.com/ash-forge/mind-forge) (LLMs) · [Diffusion Forge](https://github.com/ash-forge/diffusion-forge) (Images/LoRAs) · [Vocal Forge](https://github.com/ash-forge/vocal-forge) (Voices) · [Avatar Forge](https://github.com/ash-forge/avatar-forge) (3D VRMs)
- **Deploy weights in 1 click**: Drop GGUF/SafeTensors into `~/HavenSuite/models/` via [Ash Forge](https://github.com/ash-forge/ash-forge) and Sanctuary picks them up automatically.
