# 🧩 Streamer.bot Plugin Center (`sbot_plugin_center`)

🌐 **Sprachen:** **🇩🇪 Deutsch** · [🇺🇸 English](README.en.md) · [🇪🇸 Español](README.es.md) · [🇫🇷 Français](README.fr.md) · [🇧🇷 Português (BR)](README.pt-br.md) · [🇹🇷 Türkçe](README.tr.md) · [🇳🇱 Nederlands](README.nl.md) · [🇵🇱 Polski](README.pl.md)

![Streamer.bot](https://img.shields.io/badge/Streamer.bot-v1.0.7%2B-blueviolet)
![C#](https://img.shields.io/badge/C%23-7.3%20%2F%20.NET%204.8-blue)
![Sprachen](https://img.shields.io/badge/Sprachen-8%20%2B%20custom-brightgreen)
![Version](https://img.shields.io/badge/Version-v1.4.0-0284c7)
![License](https://img.shields.io/badge/License-Apache--2.0-lightgrey)

Zentraler **Plugin-Manager & 1-Klick-Installer** für sämtliche **öffentlichen (`public`)** `neoshadow02/sbot_*`-Plugins **sowie beliebige Fremdrepositories** in **Streamer.bot v1.0.7+** mit nativer **mehrsprachiger WPF Dark-Mode GUI**, automatischer Erkennung lokal installierter Plugins, **SHA-256-verifiziertem Download** und direktem **`Stable` ↔ `DEV`-Kanal-Switch**.

---

## ✨ Highlights

- **🖥️ Native Dark-Mode Mehrsprachige WPF Settings-GUI (6 Tabs):** Startet automatisch in deiner Windows-Anzeigesprache (`de`, `en`, `es`, `fr`, `pt-br`, `tr`, `nl`, `pl`; Fallback `en`), merkt sich deine Auswahl und nutzt Englisch als GUI-Basis im `custom`-Modus (Rechtsklick → *Test Trigger* auf `[Plugin Center] - Settings GUI - Open GUI`):
  1. **1. Plugin Center** *(Sub-Tabs: **📦 Plugin-Katalog & Lokal**, **🌐 Sources / Katalog** & **🔧 Erweitert (Variablen)**)*
  2. **2. Details & Aktionen** *(Detailansicht pro Plugin, `import.sb`-Neuinstallation, `update.sb`-Safe-Update, Rollback auf Stable & direkter Start der Plugin-Settings-GUI)*
  3. **3. Sprache & Texte** *(8 Sprachen + `custom`, Live-GUI-Sprachumschaltung, Vorlagen-Übernahme, klickbare Platzhalter & zentrale Sprachübernahme für alle `sbot_*`-Plugins)*
  4. **4. Update & Kanal** *(Selbst-Updater für `sbot_plugin_center`: `Stable` / `Dev`, 3-Farben-Ampel, Rollback & DPAPI-verschlüsseltes GitHub-Token)*
  5. **5. System & Status** *(1s-Live-Status, Debug-Logging, Ablagepfade & Cache-Reset)*
  6. **6. Changelog** *(Asynchroner GitHub-Verlauf für `Dev-Commits` & `Releases`)*
- **🌐 Strikter Public-Only-Filter:** Abgleich von [`plugins.json`](../plugins.json) gegen die GitHub API.
- **🔗 Fremdrepositories einbinden:** Einzel-Repos (`https://github.com/owner/sbot_plugin`) oder komplette Owner-Accounts (`https://github.com/owner`) scannen.
- **🔐 Supply-Chain-Sicherheit:** Strikte `SHA256SUMS`-Prüfung und `SBAE`-Validierung vor dem Kopieren in die Zwischenablage.

---

## 🚀 Schnellstart & Installation

1. Kopiere den String aus [`import.sb`](../import.sb) → **Streamer.bot** → **Import** → **Strg+V** → **Import**.
2. Öffne **`[Plugin Center] - Core - Main Engine`** → **Execute C# Code** → **References** → **Find Refs** → **Save and Compile**.
3. Öffne **`[Plugin Center] - Settings GUI - Open GUI`** → Rechtsklick **Test Trigger** → **Test Trigger**.
4. Aktiviere unter **Commands** die Befehle `!pcUpdate` und `!pcGetUpdate`.

Für reguläre Updates nutze [`update.sb`](../update.sb).

---

## 🔄 Update-Befehle

| Befehl | Berechtigung | Beschreibung |
| :--- | :--- | :--- |
| `!pcUpdate [stable\|dev]` | **Nur Broadcaster** | Prüft im aktiven bzw. angegebenen Kanal gegen GitHub (15s Cooldown) |
| `!pcGetUpdate` | **Nur Broadcaster** | Lädt `update.sb` inkl. SHA-256-Prüfung & kopiert in die Zwischenablage |
| `!pcGetUpdate force` | **Nur Broadcaster** | Erzwingt den Download auch wenn bereits aktuell |
| `!pcGetUpdate force full` | **Nur Broadcaster** | Lädt das komplette `import.sb` herunter |
| `!pcGetUpdate stable` | **Nur Broadcaster** | **Rollback auf Stable:** Lädt das neueste Stable-Release |

---

## 📄 Lizenz

Veröffentlicht unter der **Apache-2.0**-Lizenz — siehe [`LICENSE`](../LICENSE).
