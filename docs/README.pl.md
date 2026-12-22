# 🧩 Streamer.bot Plugin Center (`sbot_plugin_center`)

🌐 **Języki:** [🇩🇪 Deutsch](README.de.md) · [🇺🇸 English](README.en.md) · [🇪🇸 Español](README.es.md) · [🇫🇷 Français](README.fr.md) · [🇧🇷 Português (BR)](README.pt-br.md) · [🇹🇷 Türkçe](README.tr.md) · [🇳🇱 Nederlands](README.nl.md) · **🇵🇱 Polski**

![Streamer.bot](https://img.shields.io/badge/Streamer.bot-v1.0.7%2B-blueviolet)
![C#](https://img.shields.io/badge/C%23-7.3%20%2F%20.NET%204.8-blue)
![Języki](https://img.shields.io/badge/J%C4%99zyki-8%20%2B%20custom-brightgreen)
![Version](https://img.shields.io/badge/Version-v1.4.0-0284c7)
![License](https://img.shields.io/badge/License-Apache--2.0-lightgrey)

Centralny **menedżer wtyczek i instalator jednym kliknięciem** dla wszystkich publicznych wtyczek `neoshadow02/sbot_*` **oraz własnych repozytoriów** w **Streamer.bot v1.0.7+** z natywnym **wielojęzycznym interfejsem WPF w trybie ciemnym**, automatycznym wykrywaniem lokalnych wtyczek, **pobieraniem weryfikowanym przez SHA-256** oraz przełącznikiem **`Stable` ↔ `DEV`**.

---

## ✨ Najważniejsze funkcje

- **🖥️ Wielojęzyczny interfejs WPF (6 zakładek):** Automatycznie wykrywa język systemu Windows (`de`, `en`, `es`, `fr`, `pt-br`, `tr`, `nl`, `pl`; domyślnie `en`) z przełączaniem na żywo.
  1. **1. Plugin Center** *(Katalog, własne źródła i edytor zmiennych globalnych)*
  2. **2. Szczegóły i Akcje** *(Instalacja, bezpieczna aktualizacja, przywracanie Stable, odinstalowanie i otwieranie GUI wtyczki)*
  3. **3. Język i Teksty** *(8 języków + `custom` oraz zastosowanie języka do wszystkich zainstalowanych wtyczek `sbot_*`)*
  4. **4. Aktualizacja i Kanał** *(Auto-updater `Stable` / `Dev`, baner statusu i token GitHub DPAPI)*
  5. **5. System i Status** *(Status na żywo 1s, debugowanie, foldery i czyszczenie pamięci podręcznej)*
  6. **6. Zmiany** *(Commity Dev i wydania GitHub)*
- **🔐 Bezpieczeństwo:** Ścisła weryfikacja `SHA256SUMS` i walidacja `SBAE`.

---

## 🚀 Szybka instalacja

1. Skopiuj [`import.sb`](../import.sb) → **Streamer.bot** → **Import** → **Ctrl+V** → **Import**.
2. Otwórz **`[Plugin Center] - Core - Main Engine`** → **Execute C# Code** → **References** → **Find Refs** → **Save and Compile**.
3. Otwórz **`[Plugin Center] - Settings GUI - Open GUI`** → prawy klik **Test Trigger** → **Test Trigger**.
4. Włącz `!pcUpdate` i `!pcGetUpdate` w sekcji **Commands**.

Do bezpiecznych aktualizacji używaj [`update.sb`](../update.sb). Katalog: [`plugins.json`](../plugins.json).

---

## 📄 Licencja

Udostępniono na licencji **Apache-2.0** — zobacz [`LICENSE`](../LICENSE).
