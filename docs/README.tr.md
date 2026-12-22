# 🧩 Streamer.bot Plugin Center (`sbot_plugin_center`)

🌐 **Diller:** [🇩🇪 Deutsch](README.de.md) · [🇺🇸 English](README.en.md) · [🇪🇸 Español](README.es.md) · [🇫🇷 Français](README.fr.md) · [🇧🇷 Português (BR)](README.pt-br.md) · **🇹🇷 Türkçe** · [🇳🇱 Nederlands](README.nl.md) · [🇵🇱 Polski](README.pl.md)

![Streamer.bot](https://img.shields.io/badge/Streamer.bot-v1.0.7%2B-blueviolet)
![C#](https://img.shields.io/badge/C%23-7.3%20%2F%20.NET%204.8-blue)
![Diller](https://img.shields.io/badge/Diller-8%20%2B%20custom-brightgreen)
![Version](https://img.shields.io/badge/Version-v1.4.0-0284c7)
![License](https://img.shields.io/badge/License-Apache--2.0-lightgrey)

**Streamer.bot v1.0.7+** için tüm herkese açık `neoshadow02/sbot_*` eklentileri **ve üçüncü taraf depoları** için merkezi **eklenti yöneticisi ve tek tıkla yükleyici** — yerel **çok dilli Koyu Mod WPF arayüzü**, otomatik kurulu eklenti algılama, **SHA-256 doğrulamalı indirme** ve **`Stable` ↔ `DEV` kanal geçişi** ile.

---

## ✨ Öne Çıkanlar

- **🖥️ Çok Dilli WPF Ayarlar Arayüzü (6 Sekme):** Windows dilini otomatik algılar (`de`, `en`, `es`, `fr`, `pt-br`, `tr`, `nl`, `pl`; yedek `en`) ve canlı dil geçişi sunar.
  1. **1. Plugin Center** *(Katalog, özel kaynaklar ve genel değişken düzenleyici)*
  2. **2. Ayrıntılar ve İşlemler** *(Kurulum, güvenli güncelleme, geri dönüş, kaldırma ve eklenti ayarları)*
  3. **3. Dil ve Metinler** *(8 dil + `custom` ve tüm kurulu `sbot_*` eklentilerine tek tıkla dil uygulama)*
  4. **4. Güncelleme ve Kanal** *(`Stable` / `Dev` güncelleyici, durum bandı ve DPAPI GitHub tokeni)*
  5. **5. Sistem ve Durum** *(1sn canlı durum, hata ayıklama, klasörler ve önbellek temizleme)*
  6. **6. Değişiklikler** *(GitHub Dev Commitleri ve Sürümler)*
- **🔐 Güvenlik:** Katı `SHA256SUMS` ve `SBAE` doğrulaması.

---

## 🚀 Hızlı Kurulum

1. [`import.sb`](../import.sb) içeriğini kopyalayın → **Streamer.bot** → **Import** → **Ctrl+V** → **Import**.
2. **`[Plugin Center] - Core - Main Engine`** → **Execute C# Code** → **References** → **Find Refs** → **Save and Compile**.
3. **`[Plugin Center] - Settings GUI - Open GUI`** → **Test Trigger** sağ tık → **Test Trigger**.
4. **Commands** altında `!pcUpdate` ve `!pcGetUpdate` komutlarını etkinleştirin.

Güvenli güncellemeler için [`update.sb`](../update.sb) kullanın. Katalog: [`plugins.json`](../plugins.json).

---

## 📄 Lisans

**Apache-2.0** lisansı altında yayınlanmıştır — bkz. [`LICENSE`](../LICENSE).
