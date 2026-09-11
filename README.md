# GhostDPI 👻

[GoodbyeDPI](https://github.com/ValdikSS/GoodbyeDPI) için modern Windows arayüzü ve kurulum paketi. DPI tabanlı engellemeleri aşmak için tek tıkla start/stop paneli.

![sürüm](https://img.shields.io/badge/s%C3%BCr%C3%BCm-3.0-5865F2)
![platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-informational)

## 📥 İndir

**[En son sürümü indir → Releases](https://github.com/mehmetenesturan/ghostdpi/releases/latest)**

`GhostDPI-Setup.exe`'yi indir, çalıştır, yolu seç, kur. Bitti - masaüstündeki GhostDPI kısayolunu aç, **START**'a bas. Uygulama internet sağlayıcına uygun DPI yöntemini ilk başlatmada kendisi bulur.

> ⚠️ SmartScreen "Windows korudu" derse: **Ek bilgi → Yine de çalıştır**. Uygulama imzasız olduğu için normaldir; kaynak kodu bu depoda açık.

## Özellikler

- 🎛️ **Tek buton** - ana ekranda sadece START/STOP; ilk başlatmada ISS'e uygun DPI yöntemi **otomatik bulunur** (Türk Telekom / Superonline / Vodafone farkı kullanıcıya sorulmaz)
- ⚙️ **Ayarlar penceresi** - gelişmiş her şey burada: kapsam, yöntem, otomasyon, test, günlük
- 👻 **Sistem tepsisi** - pencere kapatılınca tepsiye küçülür, ikon rengi durumu gösterir (yeşil/kırmızı)
- 🚀 **Windows ile başlatma** - zamanlanmış görevle UAC sorusu olmadan tepside başlar
- 🎯 **İki kapsam** - *Sadece Discord* (blacklist) · *Tüm internet*
- 🤖 **Otomatik mod** - Discord açılınca servis başlar, kapanınca durur
- 🔄 **Güncelleme kontrolü** - açılışta GitHub Releases denetlenir, yeni sürüm banner'ı çıkar
- 🔍 **DPI yöntemleri** - `-5 --set-ttl 5` (standart), `-5` (auto-TTL), `-6` (wrong-seq), `-4 --set-ttl 5` (agresif); elle veya otomatik seçim
- 📡 **Bağlantı testi** + 📜 **işlem günlüğü** (`%APPDATA%\GhostDPI\ghostdpi.log`)
- 🌙 **Dark / Light tema** - tercih hatırlanır
- 📦 **Next-next kurulum** - Inno Setup tabanlı, masaüstü kısayolu ile

## Kurulum (son kullanıcı)

`GhostDPI-Setup.exe` çalıştır → yol seç → kur. Kurulum servisi otomatik oluşturur.
Masaüstündeki **GhostDPI** kısayolu paneli açar.

> SmartScreen uyarısı çıkarsa: "Ek bilgi → Yine de çalıştır". İmzasız derleme + WinDivert sürücüsü nedeniyle normaldir.

## Derleme (geliştirici)

Gereksinimler: Windows 10/11 x64, .NET Framework 4.x (Windows'ta hazır), [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`).

1. [goodbyedpi-0.2.3rc3-turkey](https://github.com/cagritaskn/GoodbyeDPI-Turkey) paketini indir
2. `installer/GhostDPI.iss` içindeki `SrcDir` yolunu o klasöre çevir
3. Derle:

```powershell
.\build.ps1                 # exe + installer
.\build.ps1 -SkipInstaller  # sadece exe
```

Çıktılar: `bin\GhostDPI.exe`, `dist\GhostDPI-Setup.exe`

## Proje yapısı

```
src/         C# WinForms kaynak (panel uygulaması)
scripts/     ikon üretici + servis kur/kaldır cmd'leri
installer/   Inno Setup betiği
assets/      üretilen ikon
build.ps1    tek komut derleme
```

## Nasıl çalışır

Panel, `goodbyedpi.exe`'yi **GhostDPI** adlı bir Windows servisi olarak yönetir
(`sc create/config/start/stop`). Mod değişince servis parametreleri yeniden yazılır:

| Mod | Parametreler |
|---|---|
| Discord | `-5 --set-ttl 5 --blacklist discord-blacklist.txt --dns-addr 77.88.8.8 --dns-port 1253 ...` |
| Genel | aynısı, blacklist'siz |

## Lisanslar

GoodbyeDPI (Apache 2.0) ve WinDivert (LGPL/GPL) kendi lisanslarına tabidir - `licenses/` klasörü kurulumla birlikte gelir. Bu depo yalnızca arayüz ve paketleme kodunu içerir.
