# 🧩 Streamer.bot Plugin Center (`sbot_plugin_center`)

🌐 **Languages:** [🇩🇪 Deutsch](README.de.md) · **🇺🇸 English** · [🇪🇸 Español](README.es.md) · [🇫🇷 Français](README.fr.md) · [🇧🇷 Português (BR)](README.pt-br.md) · [🇹🇷 Türkçe](README.tr.md) · [🇳🇱 Nederlands](README.nl.md) · [🇵🇱 Polski](README.pl.md)

![Streamer.bot](https://img.shields.io/badge/Streamer.bot-v1.0.7%2B-blueviolet)
![C#](https://img.shields.io/badge/C%23-7.3%20%2F%20.NET%204.8-blue)
![Languages](https://img.shields.io/badge/Languages-8%20%2B%20custom-brightgreen)
![Version](https://img.shields.io/badge/Version-v1.4.0-0284c7)
![License](https://img.shields.io/badge/License-Apache--2.0-lightgrey)

Central **plugin manager & 1-click installer** for all **public** `neoshadow02/sbot_*` plugins **and custom third-party repositories** in **Streamer.bot v1.0.7+** with a native **multilingual Dark-Mode WPF GUI**, automatic local plugin detection, **SHA-256 verified downloads**, and instant **`Stable` ↔ `DEV` channel switching**.

---

## ✨ Highlights

- **🖥️ Native Dark-Mode Multilingual WPF Settings GUI (6 Tabs):** Auto-detects Windows UI language (`de`, `en`, `es`, `fr`, `pt-br`, `tr`, `nl`, `pl`; fallback `en`), remembers your saved choice, and uses English as GUI base in `custom` mode:
  1. **1. Plugin Center** *(Catalog & Local, Custom Sources & Advanced Variables)*
  2. **2. Details & Actions** *(Install, Safe Update, Rollback, Uninstall & Open Plugin GUI)*
  3. **3. Language & Texts** *(8 languages + `custom`, live GUI switch & broadcast language to all installed `sbot_*` plugins)*
  4. **4. Update & Channel** *(Self-updater for `Stable` / `Dev`, 3-color banner, rollback & DPAPI GitHub token)*
  5. **5. System & Status** *(1s live status, debug logging, storage paths & cache reset)*
  6. **6. Changelog** *(Async GitHub `Dev Commits` & `Releases`)*
- **🔐 Supply-Chain Security:** Strict `SHA256SUMS` verification & `SBAE` validation before clipboard copy.

---

## 🚀 Quick Start & Installation

1. Copy the import string from [`import.sb`](../import.sb) → **Streamer.bot** → **Import** → **Ctrl+V** → **Import**.
2. Open **`[Plugin Center] - Core - Main Engine`** → **Execute C# Code** → **References** → **Find Refs** → **Save and Compile**.
3. Open **`[Plugin Center] - Settings GUI - Open GUI`** → right-click **Test Trigger** → **Test Trigger**.
4. Enable `!pcUpdate` and `!pcGetUpdate` under **Commands**.

Use [`update.sb`](../update.sb) for safe updates. See [`plugins.json`](../plugins.json) for the official catalog.

---

## 🔄 Update Commands

| Command | Permission | Description |
| :--- | :--- | :--- |
| `!pcUpdate [stable\|dev]` | **Broadcaster only** | Checks active or specified channel against GitHub (15s cooldown) |
| `!pcGetUpdate` | **Broadcaster only** | Downloads `update.sb` with SHA-256 check & copies to clipboard |
| `!pcGetUpdate force` | **Broadcaster only** | Forces download even if already up to date |
| `!pcGetUpdate force full` | **Broadcaster only** | Downloads full `import.sb` |
| `!pcGetUpdate stable` | **Broadcaster only** | **Rollback to Stable:** Downloads latest stable release |

---

## 📄 License

Released under the **Apache-2.0** license — see [`LICENSE`](../LICENSE).
