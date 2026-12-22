# 🧩 Streamer.bot Plugin Center (`sbot_plugin_center`)

🌐 **Idiomas:** [🇩🇪 Deutsch](README.de.md) · [🇺🇸 English](README.en.md) · **🇪🇸 Español** · [🇫🇷 Français](README.fr.md) · [🇧🇷 Português (BR)](README.pt-br.md) · [🇹🇷 Türkçe](README.tr.md) · [🇳🇱 Nederlands](README.nl.md) · [🇵🇱 Polski](README.pl.md)

![Streamer.bot](https://img.shields.io/badge/Streamer.bot-v1.0.7%2B-blueviolet)
![C#](https://img.shields.io/badge/C%23-7.3%20%2F%20.NET%204.8-blue)
![Idiomas](https://img.shields.io/badge/Idiomas-8%20%2B%20custom-brightgreen)
![Version](https://img.shields.io/badge/Version-v1.4.0-0284c7)
![License](https://img.shields.io/badge/License-Apache--2.0-lightgrey)

**Gestor de plugins e instalador en 1 clic** para todos los plugins públicos `neoshadow02/sbot_*` **y repositorios de terceros** en **Streamer.bot v1.0.7+**, con **interfaz WPF multilingüe en modo oscuro**, detección automática de plugins locales, **descargas verificadas con SHA-256** y cambio instantáneo **`Stable` ↔ `DEV`**.

---

## ✨ Características

- **🖥️ Interfaz WPF multilingüe (6 pestañas):** Detecta automáticamente el idioma de Windows (`de`, `en`, `es`, `fr`, `pt-br`, `tr`, `nl`, `pl`; respaldo `en`) y permite cambiar el idioma en vivo.
  1. **1. Plugin Center** *(Catálogo, fuentes personalizadas y variables globales)*
  2. **2. Detalles y Acciones** *(Instalación, actualización segura, reversión, desinstalación y ajustes del plugin)*
  3. **3. Idioma y Textos** *(8 idiomas + `custom` y sincronización de idioma para todos los plugins `sbot_*`)*
  4. **4. Actualización y Canal** *(Auto-actualizador `Stable` / `Dev`, banner de estado y token GitHub DPAPI)*
  5. **5. Sistema y Estado** *(Estado en vivo 1s, depuración, carpetas y limpieza de caché)*
  6. **6. Historial** *(Commits Dev y Releases desde GitHub)*
- **🔐 Seguridad:** Verificación estricta de `SHA256SUMS` y validación `SBAE`.

---

## 🚀 Instalación rápida

1. Copia [`import.sb`](../import.sb) → **Streamer.bot** → **Import** → **Ctrl+V** → **Import**.
2. Abre **`[Plugin Center] - Core - Main Engine`** → **Execute C# Code** → **References** → **Find Refs** → **Save and Compile**.
3. Abre **`[Plugin Center] - Settings GUI - Open GUI`** → clic derecho en **Test Trigger** → **Test Trigger**.
4. Activa `!pcUpdate` y `!pcGetUpdate` en **Commands**.

Para actualizaciones seguras usa [`update.sb`](../update.sb). Catálogo oficial: [`plugins.json`](../plugins.json).

---

## 📄 Licencia

Publicado bajo licencia **Apache-2.0** — ver [`LICENSE`](../LICENSE).
