# GhostDPI 👻

[GoodbyeDPI](https://github.com/ValdikSS/GoodbyeDPI) için modern Windows arayüzü ve kurulum paketi. DPI tabanlı engellemeleri aşmak için tek tıkla start/stop paneli.

[![sürüm](https://img.shields.io/github/v/release/mehmetenesturan/ghostdpi?label=s%C3%BCr%C3%BCm&color=5865F2)](https://github.com/mehmetenesturan/ghostdpi/releases/latest)
[![CI](https://github.com/mehmetenesturan/ghostdpi/actions/workflows/ci.yml/badge.svg)](https://github.com/mehmetenesturan/ghostdpi/actions/workflows/ci.yml)
![platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-informational)

## 📥 İndir

**[En son sürümü indir → Releases](https://github.com/mehmetenesturan/ghostdpi/releases/latest)**

`GhostDPI-Setup.exe`'yi indir, çalıştır, kur. Masaüstündeki GhostDPI kısayolunu aç, **START**'a bas. Uygulama internet sağlayıcına uygun yöntemi ilk başlatmada kendisi bulur.

> ⚠️ SmartScreen "Windows korudu" derse: **Ek bilgi → Yine de çalıştır**. Uygulama imzasız olduğu için normaldir; kaynak kodu bu depoda açık. Eski sürüm kuruluysa üzerine kurman yeterli, ayarların korunur.

### Önce temizlik (GoodbyeDPI'dan geçiş ya da sıfırlama)

Daha önce GoodbyeDPI kurduysan ya da GhostDPI'ı sıfırlamak istiyorsan:

1. **Temizle:** **[GhostDPI-Temizlik.cmd](https://github.com/mehmetenesturan/ghostdpi/releases/latest/download/GhostDPI-Temizlik.cmd)** dosyasını indir, Discord'u kapat, çift tıkla ve yönetici iznini onayla. Bulduğu servisleri, WinDivert sürücüsünü, başlangıç kayıtlarını ve GoodbyeDPI klasörlerini listeler; `E` yazıp onaylayınca hepsini siler. Onay vermeden hiçbir şey silinmez.
2. **Kur:** **[GhostDPI-Setup.exe](https://github.com/mehmetenesturan/ghostdpi/releases/latest/download/GhostDPI-Setup.exe)** dosyasını indir ve çalıştır. Temizlik betiği kurulum yapmaz.

> ⚠️ Kurulu bir GhostDPI varsa temizlik onu da **ayarlarıyla birlikte** kaldırır. Güncellemek için temizlik gerekmez, yeni `GhostDPI-Setup.exe`'yi üzerine kur. Hiçbir şeyi değiştirmeden ne bulduğunu görmek için: `GhostDPI-Temizlik.cmd /test`

## Özellikler

- 🎛️ **Tek buton**: ana ekranda sadece START/STOP. İlk başlatmada çalışan yöntem **otomatik bulunur**; ayar sürerken buton İPTAL olur.
- 🩺 **Kendini onarma**: koruma açıkken bağlantı koparsa ya da ağ değişirse yöntem kendiliğinden yeniden bulunur.
- 🌐 **DNS yedeği**: Yandex, OpenDNS, Quad9, AdGuard (standart dışı portlarda). Erişilebilen otomatik seçilir.
- 🚀 **Korumayı başlat**: elle, Windows açılınca (panel kapalıyken bile) ya da Discord açılınca.
- 👻 **Sistem tepsisi**: simgenin rengi durumu gösterir (yeşil açık, kırmızı kapalı, turuncu bağlantı sorunu). Tıklayınca panel açılır.
- 🔁 **Oturumla başlat**: zamanlanmış görevle, UAC sorusu olmadan tepside açılır.
- 🎯 **Üç kapsam**: *Sadece Discord* · *Discord + tarayıcı* · *Tüm internet*
- 🩻 **Tanılama raporu**: tek tuşla panoya; sorun bildirirken ekle. Kişisel bilgi içermez.
- ⚔️ **Çakışma uyarısı**: başka bir GoodbyeDPI/zapret çalışıyorsa söyler.
- 🔄 **Güncelleme kontrolü**, 📜 **işlem günlüğü** (`%APPDATA%\GhostDPI\ghostdpi.log`), 🌙 **koyu/açık tema**, yüksek DPI ekran desteği.

## Koruma kapsamı

| Kapsam | Neyi kapsar |
|---|---|
| **Sadece Discord** | Discord'un adresleri (uygulamada ve tarayıcıda) |
| **Discord + tarayıcı** | Discord'un adresleri + tarayıcıda açılan bütün siteler. Oyunların ve diğer programların bağlantılarına dokunmaz |
| **Tüm internet** | Bütün programların bütün web bağlantıları |

DNS yönlendirmesi her kapsamda bütün bilgisayar için geçerlidir. Tarayıcın tanınmıyorsa `C:\Program Files\GhostDPI\browser-list.txt` dosyasına programın adını (ör. `tarayicim.exe`) ekleyip korumayı kapat-aç; güncelleme bu dosyayı yeniler.

## DPI yöntemleri

Otomatik ayar önce kayıtlı yöntemi, sonra aşağıdaki sırayı dener; hiçbiri çalışmazsa aynı sırayı DNS yönlendirmesi olmadan tekrarlar.

| Sıra | Yöntem | goodbyedpi parametreleri |
|---|---|---|
| 1 | Standart - TTL 5 | `-5 --set-ttl 5` |
| 2 | TTL 3 (Superonline alternatif) | `--set-ttl 3` |
| 3 | Auto-TTL | `-5` |
| 4 | Mod 9 (QUIC kapalı) | `-9` |
| 5 | Wrong-SEQ (Superonline) | `-6` |
| 6 | Wrong-Checksum | `-7` |
| 7 | Wrong-SEQ + Checksum | `-8` |
| 8 | Agresif (eski yöntem) | `-4 --set-ttl 5` |

*Sadece Discord* kapsamında `--blacklist discord-blacklist.txt`, *Discord + tarayıcı* kapsamında buna ek olarak `--app-list browser-list.txt` eklenir. DNS yönlendirmesi örneğin Yandex için `--dns-addr 77.88.8.8 --dns-port 1253 --dnsv6-addr 2a02:6b8::feed:0ff --dnsv6-port 1253` olur.

## Sorun giderme

- **"Eksik dosya" / "goodbyedpi dosyaları bulunamadı"**: antivirüs WinDivert dosyalarını silmiş olabilir. GhostDPI'ı yeniden kur ve `C:\Program Files\GhostDPI` klasörünü antivirüs istisnalarına ekle.
- **"Hiçbir yöntem Discord'u açamadı"**: o ağda engel IP düzeyinde olabilir (GoodbyeDPI bunu aşamaz). Başka bir ağda dene; olmazsa Ayarlar → **Tanılama Raporu** al ve issue aç.
- **"goodbyedpi başlar başlamaz kapandı"**: başka bir DPI aracı (GoodbyeDPI, zapret) çalışıyor olabilir; kapatıp tekrar dene.
- Komut satırı: `GhostDPI.exe --diag rapor.txt` tanılama raporu yazar. `GhostDPI.exe --selftest sonuc.txt` (panel kapalıyken) tüm yöntemleri bu ağda dener, hangilerinin çalıştığını yazar ve servisi eski haline getirir.

## Nasıl çalışır

Panel `goodbyedpi.exe`'yi **GhostDPI** adlı bir Windows servisi olarak yönetir (Win32 servis API'si ile). Her başlatmada servis komutu seçili yöntem, kapsam ve DNS ile karşılaştırılır, farklıysa güncellenir. Başarı ölçümü Discord uç noktalarına doğrudan TLS bağlantısıyla yapılır.

GoodbyeDPI bağlantıyı hangi programın açtığını bilmez, yalnızca alan adına bakar. *Discord + tarayıcı* kapsamı bu yüzden `goodbyedpi-browser.exe` ile çalışır: aynı GoodbyeDPI kaynağı + `--app-list` seçeneği (`engine/`). Bu seçenek, her isteğin sahibi olan programı Windows'un bağlantı tablosundan bulup listeyle karşılaştırır. Diğer iki kapsam değiştirilmemiş `goodbyedpi.exe`'yi kullanır.

## Derleme (geliştirici)

Gereksinimler: Windows 10/11 x64, [.NET SDK 10](https://dotnet.microsoft.com/download) (`winget install Microsoft.DotNet.SDK.10`), [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`), git ve MinGW-w64 gcc (`goodbyedpi-browser.exe` için). Uygulama .NET Framework 4.8'i hedefler (Windows'ta hazır).

```powershell
.\build.ps1                 # derle + test + GoodbyeDPI indir (hash doğrulamalı) + kurulum paketi
.\build.ps1 -SkipInstaller  # sadece derle + test
dotnet test                 # testler
```

Çıktılar: `src\GhostDpi\bin\Release\net48\GhostDPI.exe`, `dist\GhostDPI-Setup.exe`. Testler arayüzün dört ölçekte ekran görüntülerini `TestResults\screens` altına yazar. Canlı ağ testleri için `GHOSTDPI_LIVE=1`.

Sürüm numarası tek yerde: `Directory.Build.props`. `v*` etiketi atılınca GitHub Actions kurulum paketini derleyip Release'i yayınlar.

## Proje yapısı

```
src/GhostDpi/Core      saf mantık: yöntemler, DNS, ayarlar, otomatik ayar, kendini onarma
src/GhostDpi/Net       TLS yoklama, DNS istemcisi
src/GhostDpi/Platform  Windows servisi, görev zamanlayıcı, çakışma tespiti
src/GhostDpi/Ui        pencereler
tests/                 xUnit testleri
installer/             Inno Setup betiği
engine/                GoodbyeDPI'a eklenen program filtresi (yama + kaynak)
scripts/               ikon üretici, GoodbyeDPI indirici, engine derleme ve testi, kaldırma betiği
tools/                 kullanıcıya verilen temizlik betiği
```

## Lisanslar

GoodbyeDPI (Apache 2.0) ve WinDivert (LGPL/GPL) kendi lisanslarına tabidir; `licenses/` klasörü kurulumla birlikte gelir. `goodbyedpi-browser.exe`, GoodbyeDPI 0.2.3rc3'ün `engine/` klasöründeki yamayla değiştirilmiş halidir. Bunun dışında bu depo yalnızca arayüz ve paketleme kodunu içerir.
