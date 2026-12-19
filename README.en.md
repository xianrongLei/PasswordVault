[**English**](README.en.md) | [简体中文](README.md)

# PasswordVault

A **Windows-native, local-first, fully offline** password manager — the WPF GUI and a local HTTP API share one single core, and **AI agents can safely retrieve passwords through scoped token authorization**.

Single-file exe, zero runtime installs, your data lives on your own disk.

![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0078D4)
![.NET](https://img.shields.io/badge/.NET%2010-LTS-512BD4)
![Tests](https://img.shields.io/badge/tests-170%20passed-4c1?logo=xunit)
![Encryption](https://img.shields.io/badge/encryption-Argon2id%20%2B%20AES--256--GCM-green)
![Zero cloud](https://img.shields.io/badge/cloud-0-orange)

## Screenshots

| Main window (list + detail) | Record editor |
|---|---|
| <img src="assets/screenshots/main_en.png" width="430"> | <img src="assets/screenshots/edit_en.png" width="280"> |

| Settings (incl. data-dir migration) | Agent token creation | Quick search (Ctrl+Shift+P) |
|---|---|---|
| <img src="assets/screenshots/settings_en.png" width="260"> | <img src="assets/screenshots/token_en.png" width="230"> | <img src="assets/screenshots/search_en.png" width="280"> |

*Chinese screenshots [here](README.md).*

## 🤖 Native AI Agent Access (the headline feature)

Most password managers either lock agents out entirely or hand them a master-password-level skeleton key. PasswordVault gives agents a **least-privilege local API**:

- **Listens on `127.0.0.1` only** — never exposed to the LAN; Host-header validation blocks DNS rebinding, no wildcard CORS, request rate limiting, `Cache-Control: no-store`.
- **7 fine-grained scopes**: `vault:status / search / read / reveal / write / delete / admin`. Tokens for agents default to **read-only** — they can find accounts and reveal secrets, but cannot delete, modify, or manage tokens.
- **An agent can never unlock the vault**: unlocking requires typing the master password in the GUI. While locked, every token gets `VAULT_LOCKED` — even malware on your machine holding a stolen token can't read a locked vault.
- **Tokens are stored as hashes only**: the plaintext is shown exactly once at creation; a leaked token can only be revoked and re-created, never derived from the database.
- **Self-service CLI provisioning** (for unattended setups):

  ```bash
  PasswordVault.exe --create-token "My Agent" --scopes vault:search,vault:read,vault:reveal
  ```

Agent-side integration is just a Bearer token:

```bash
BASE=http://127.0.0.1:18765/api/v1
curl -H "Authorization: Bearer $TOKEN" "$BASE/search?q=github"
curl -H "Authorization: Bearer $TOKEN" "$BASE/passwords/<id>"
curl -X POST -H "Authorization: Bearer $TOKEN" "$BASE/secrets/<id>/reveal"
```

<details>
<summary>Full route table</summary>

| Method | Route | Required scope |
|---|---|---|
| GET | `/health` | none (liveness only) |
| GET | `/vault/status` | status |
| GET | `/search?q=&category=&tag=&favorites=` | search |
| GET | `/passwords/{id}` | read |
| POST | `/secrets/{id}/reveal` | reveal |
| POST / PUT | `/passwords`, `/passwords/{id}` | write |
| DELETE | `/passwords/{id}` | delete |
| GET / POST / DELETE | `/tokens`, `/tokens/{id}` | admin |
| POST | `/vault/lock` | admin |

</details>

## 🔐 Security Model

| Layer | Implementation |
|---|---|
| Key derivation | Argon2id (memory/iteration tuned to spec benchmarks) |
| Key architecture | Master password → KEK → wrapped DEK (envelope encryption: changing the master password never re-encrypts data) |
| Data encryption | Whole record JSON → AES-256-GCM; **the database file contains zero plaintext** (titles, URLs and notes included) |
| Clipboard | Auto-clear N seconds after copying a password; on Windows 11 22H2+ the system clipboard history (Win+V) is purged too |
| Audit | Every CRUD / unlock / token call is logged locally; logs never contain password plaintext |
| Dependencies | Fully pinned versions + `packages.lock.json`; no hand-rolled crypto, only vetted libraries |

## ✨ Features

- Dark theme (follow-system / light / dark, instant switch), **bilingual UI (English / 中文, follow-system or forced, instant switch)**, full keyboard shortcuts, tray-resident with silent autostart
- Categories / tags / favorites / live search / `Ctrl+Shift+P` quick-search overlay
- Password generator (length / character sets / avoid look-alike characters), **master password change** (verifies the old one and rotates the key wrap instantly — records are never re-encrypted)
- Bulk delete (multi-select, single transaction), CSV import (Bitwarden / Chrome formats, with preview), `.pvb` encrypted backups
- **Configurable data directory**: migrate to any drive (NAS / cloud-synced folder) right from Settings — not hard-coded to AppData
- Idle auto-lock (including a "never lock" option) + lock-on-Windows-lock integration

## 📦 Download & Install

Grab a build from [Releases](../../releases):

- **PasswordVault-Setup-x.y.z.exe** — installer (per-user, no admin required; optional desktop icon & autostart)
- **PasswordVault-x.y.z-portable-win-x64.zip** — portable, unzip and run (.NET self-contained, no runtime needed)

Set your master password on first launch. **The master password cannot be recovered** — forget it and the only way is to reset the vault.

## 🛠️ Build from Source

Requires Windows 10/11 x64 + [.NET 10 SDK](https://dotnet.microsoft.com/).

```bash
dotnet restore          # all dependency versions pinned (packages.lock.json)
dotnet build -c Release
dotnet test  -c Release # 170 tests
dotnet publish src/PasswordVault.Desktop -c Release -r win-x64 \
    --self-contained true -p:PublishSingleFile=true -o publish
```

## 🗂️ Project Layout

```
src/
  PasswordVault.Core/           # Domain models, interfaces, config (no UI / no SQLite deps)
  PasswordVault.Security/       # Argon2id, AES-GCM, envelope encryption, key management
  PasswordVault.Infrastructure/ # SQLite (Dapper), repositories, backup, import, config loading
  PasswordVault.Api/            # ASP.NET Core Minimal API (embedded in the same process)
  PasswordVault.WinRT/          # Windows 11 clipboard-history purge projection
  PasswordVault.Desktop/        # WPF GUI (one process, three entry points: GUI + API + CLI)
tests/                          # 4 test projects, 170 cases
docs/                           # User manual, architecture docs
plan.md / start.md              # Technical spec / development discipline
```

Architectural red line: GUI and API share one Core business layer — **there is no second implementation**; the GUI never touches SQL directly, the API never bypasses repositories.

## 🗺️ Roadmap

- [ ] MCP server (agent access without HTTP)
- [ ] Browser extension autofill
- [ ] DPAPI passwordless quick-unlock (Windows Hello style)
- [ ] Multi-device sync (merge protocol over `.pvb` encrypted backups)

## 📄 License

[MIT](LICENSE)
