# 🧩 Streamer.bot Plugin Center (`sbot_plugin_center`)

🌐 **Idiomas:** [🇩🇪 Deutsch](README.de.md) · [🇺🇸 English](README.en.md) · [🇪🇸 Español](README.es.md) · [🇫🇷 Français](README.fr.md) · **🇧🇷 Português (BR)** · [🇹🇷 Türkçe](README.tr.md) · [🇳🇱 Nederlands](README.nl.md) · [🇵🇱 Polski](README.pl.md)

![Streamer.bot](https://img.shields.io/badge/Streamer.bot-v1.0.7%2B-blueviolet)
![C#](https://img.shields.io/badge/C%23-7.3%20%2F%20.NET%204.8-blue)
![Idiomas](https://img.shields.io/badge/Idiomas-8%20%2B%20custom-brightgreen)
![Version](https://img.shields.io/badge/Version-v1.4.0-0284c7)
![License](https://img.shields.io/badge/License-Apache--2.0-lightgrey)

**Gerenciador de plugins e instalador em 1 clique** para todos os plugins públicos `neoshadow02/sbot_*` **e repositórios de terceiros** no **Streamer.bot v1.0.7+**, com **GUI WPF multilíngue em modo escuro**, detecção automática de plugins instalados, **downloads verificados por SHA-256** e troca instantânea **`Stable` ↔ `DEV`**.

---

## ✨ Destaques

- **🖥️ GUI WPF multilíngue (6 abas):** Detecta automaticamente o idioma do Windows (`de`, `en`, `es`, `fr`, `pt-br`, `tr`, `nl`, `pl`; padrão `en`) com troca ao vivo.
  1. **1. Plugin Center** *(Catálogo, fontes personalizadas e variáveis globais)*
  2. **2. Detalhes e Ações** *(Instalação, atualização segura, reversão, desinstalação e GUI do plugin)*
  3. **3. Idioma e Textos** *(8 idiomas + `custom` e aplicação do idioma a todos os plugins `sbot_*`)*
  4. **4. Atualização e Canal** *(Auto-updater `Stable` / `Dev`, banner de status e token GitHub DPAPI)*
  5. **5. Sistema e Status** *(Status ao vivo 1s, debug, pastas e limpeza de cache)*
  6. **6. Changelog** *(Commits Dev e Releases do GitHub)*
- **🔐 Segurança:** Verificação estrita `SHA256SUMS` e validação `SBAE`.

---

## 🚀 Instalação rápida

1. Copie [`import.sb`](../import.sb) → **Streamer.bot** → **Import** → **Ctrl+V** → **Import**.
2. Abra **`[Plugin Center] - Core - Main Engine`** → **Execute C# Code** → **References** → **Find Refs** → **Save and Compile**.
3. Abra **`[Plugin Center] - Settings GUI - Open GUI`** → clique direito em **Test Trigger** → **Test Trigger**.
4. Ative `!pcUpdate` e `!pcGetUpdate` em **Commands**.

Use [`update.sb`](../update.sb) para atualizações seguras. Catálogo: [`plugins.json`](../plugins.json).

---

## 📄 Licença

Lançado sob a licença **Apache-2.0** — veja [`LICENSE`](../LICENSE).
