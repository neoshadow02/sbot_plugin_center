# 🧩 Streamer.bot Plugin Center (`sbot_plugin_center`)

🌐 **Talen:** [🇩🇪 Deutsch](README.de.md) · [🇺🇸 English](README.en.md) · [🇪🇸 Español](README.es.md) · [🇫🇷 Français](README.fr.md) · [🇧🇷 Português (BR)](README.pt-br.md) · [🇹🇷 Türkçe](README.tr.md) · **🇳🇱 Nederlands** · [🇵🇱 Polski](README.pl.md)

![Streamer.bot](https://img.shields.io/badge/Streamer.bot-v1.0.7%2B-blueviolet)
![C#](https://img.shields.io/badge/C%23-7.3%20%2F%20.NET%204.8-blue)
![Talen](https://img.shields.io/badge/Talen-8%20%2B%20custom-brightgreen)
![Version](https://img.shields.io/badge/Version-v1.4.0-0284c7)
![License](https://img.shields.io/badge/License-Apache--2.0-lightgrey)

Centrale **pluginbeheerder & 1-klik-installer** voor alle openbare `neoshadow02/sbot_*`-plugins **en externe repositories** in **Streamer.bot v1.0.7+** met een **meertalige Dark-Mode WPF GUI**, automatische detectie van geïnstalleerde plugins, **SHA-256 geverifieerde downloads** en **`Stable` ↔ `DEV`-kanaalswitch**.

---

## ✨ Hoogtepunten

- **🖥️ Meertalige WPF-instellingen-GUI (6 tabbladen):** Detecteert automatisch de Windows-taal (`de`, `en`, `es`, `fr`, `pt-br`, `tr`, `nl`, `pl`; fallback `en`) met live taalwissel.
  1. **1. Plugin Center** *(Catalogus, eigen bronnen en globale variabelen)*
  2. **2. Details & Acties** *(Installatie, veilige update, rollback, verwijderen en plugin-GUI)*
  3. **3. Taal & Teksten** *(8 talen + `custom` en taal toepassen op alle geïnstalleerde `sbot_*`-plugins)*
  4. **4. Update & Kanaal** *(`Stable` / `Dev`-updater, statusbanner en DPAPI GitHub-token)*
  5. **5. Systeem & Status** *(1s live status, debug-logging, mappen en cache wissen)*
  6. **6. Changelog** *(GitHub Dev-commits & Releases)*
- **🔐 Beveiliging:** Strikte `SHA256SUMS`-controle en `SBAE`-validatie.

---

## 🚀 Snelle installatie

1. Kopieer [`import.sb`](../import.sb) → **Streamer.bot** → **Import** → **Ctrl+V** → **Import**.
2. Open **`[Plugin Center] - Core - Main Engine`** → **Execute C# Code** → **References** → **Find Refs** → **Save and Compile**.
3. Open **`[Plugin Center] - Settings GUI - Open GUI`** → rechtsklik **Test Trigger** → **Test Trigger**.
4. Schakel `!pcUpdate` en `!pcGetUpdate` in onder **Commands**.

Gebruik [`update.sb`](../update.sb) voor veilige updates. Catalogus: [`plugins.json`](../plugins.json).

---

## 📄 Licentie

Uitgebracht onder de **Apache-2.0**-licentie — zie [`LICENSE`](../LICENSE).
