# 🧩 Streamer.bot Plugin Center (`sbot_plugin_center`)

🌐 **Langues :** [🇩🇪 Deutsch](README.de.md) · [🇺🇸 English](README.en.md) · [🇪🇸 Español](README.es.md) · **🇫🇷 Français** · [🇧🇷 Português (BR)](README.pt-br.md) · [🇹🇷 Türkçe](README.tr.md) · [🇳🇱 Nederlands](README.nl.md) · [🇵🇱 Polski](README.pl.md)

![Streamer.bot](https://img.shields.io/badge/Streamer.bot-v1.0.7%2B-blueviolet)
![C#](https://img.shields.io/badge/C%23-7.3%20%2F%20.NET%204.8-blue)
![Langues](https://img.shields.io/badge/Langues-8%20%2B%20custom-brightgreen)
![Version](https://img.shields.io/badge/Version-v1.4.0-0284c7)
![License](https://img.shields.io/badge/License-Apache--2.0-lightgrey)

**Gestionnaire de plugins & installateur en 1 clic** pour tous les plugins publics `neoshadow02/sbot_*` **et dépôts tiers** dans **Streamer.bot v1.0.7+**, avec **interface WPF multilingue en mode sombre**, détection automatique des plugins locaux, **téléchargements vérifiés SHA-256** et bascule **`Stable` ↔ `DEV`**.

---

## ✨ Points forts

- **🖥️ Interface WPF multilingue (6 onglets) :** Détecte automatiquement la langue Windows (`de`, `en`, `es`, `fr`, `pt-br`, `tr`, `nl`, `pl` ; défaut `en`) avec changement en direct.
  1. **1. Plugin Center** *(Catalogue, sources personnalisées et éditeur de variables globales)*
  2. **2. Détails & Actions** *(Installation, mise à jour sûre, retour arrière, désinstallation et ouverture GUI)*
  3. **3. Langue & Textes** *(8 langues + `custom` et application de la langue à tous les plugins `sbot_*`)*
  4. **4. Mise à jour & Canal** *(Auto-updater `Stable` / `Dev`, bannière d'état et jeton GitHub DPAPI)*
  5. **5. Système & Statut** *(Statut en direct 1s, debug, dossiers et vidage du cache)*
  6. **6. Changelog** *(Commits Dev et Releases depuis GitHub)*
- **🔐 Sécurité :** Vérification stricte `SHA256SUMS` et validation `SBAE`.

---

## 🚀 Installation rapide

1. Copiez [`import.sb`](../import.sb) → **Streamer.bot** → **Import** → **Ctrl+V** → **Import**.
2. Ouvrez **`[Plugin Center] - Core - Main Engine`** → **Execute C# Code** → **References** → **Find Refs** → **Save and Compile**.
3. Ouvrez **`[Plugin Center] - Settings GUI - Open GUI`** → clic droit **Test Trigger** → **Test Trigger**.
4. Activez `!pcUpdate` et `!pcGetUpdate` dans **Commands**.

Utilisez [`update.sb`](../update.sb) pour les mises à jour sûres. Catalogue : [`plugins.json`](../plugins.json).

---

## 📄 Licence

Publié sous licence **Apache-2.0** — voir [`LICENSE`](../LICENSE).
