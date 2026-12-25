# Değişiklikler

## v3.2

### Üçüncü kapsam: Discord + tarayıcı
- Ayarlar'daki **Koruma kapsamı** artık üç seçenekli: **Sadece Discord**, **Discord + tarayıcı**, **Tüm internet**.
- **Discord + tarayıcı**, Discord'a ek olarak tarayıcıda açtığın bütün siteleri kapsar. Oyunların ve diğer programların bağlantılarına dokunmaz.
- Tanınan tarayıcılar: Chrome, Edge, Firefox, Brave, Opera (GX dahil), Vivaldi, Yandex, Chromium, Arc, Zen, LibreWolf, Waterfox, Floorp, Thorium. Liste kurulum klasöründeki `browser-list.txt` dosyasında.
- Otomatik ayar bu kapsamda da diğer siteleri bozan yöntemi seçmez.
- *Sadece Discord* ve *Tüm internet* eskisi gibi çalışır; güncelleyince seçili kapsamın değişmez.

## v3.1

### Daha fazla ağda çalışır
- **8 DPI yöntemi** (önceden 4): GoodbyeDPI-Turkey'in tüm ön ayarları eklendi (`--set-ttl 3`, `-9`, `-7`, `-8`). Otomatik ayar önce kayıtlı yöntemi, sonra Türkiye için en olası sırayı dener.
- **DNS yedeği:** Yandex'e ulaşılamazsa OpenDNS, Quad9 ya da AdGuard otomatik seçilir; hiçbiri çalışmazsa yöntemler DNS yönlendirmesi olmadan da denenir. Ayarlardan elle de seçilebilir.
- **Doğru ölçüm:** Bağlantı testi artık discord.com, gateway.discord.gg ve cdn.discordapp.com'a TLS el sıkışmasıyla bakıyor. Önbellek ve proxy yüzünden "çalışıyor" ya da "çalışmıyor" diye yanılmıyor.
- İnternet hiç yoksa yöntemler boşuna denenmiyor; "Tüm internet" modunda diğer siteleri bozan yöntem seçilmiyor.
- DNS yönlendirmesini engelleyen bir ağda (otel, iş yeri, bazı mobil operatörler) koruma tüm interneti bozarsa bu fark ediliyor: uygun yöntem DNS'siz yeniden bulunuyor, bulunamazsa internet çalışsın diye koruma kapatılıyor.

### Yeni özellikler
- **Kendini onarma:** Koruma açıkken bağlantı koparsa ya da ağ değişirse (ev/iş/mobil) çalışan yöntem kendiliğinden yeniden bulunur ve bildirim gösterilir. Ayarlardan kapatılabilir.
- **Korumayı başlat:** Elle / Windows açılınca / Discord açılınca. "Windows açılınca" seçilirse panel açık olmasa da koruma çalışır.
- **Tanılama raporu:** Ayarlar'da tek tuşla servis, dosya, DNS ve bağlantı durumu panoya kopyalanır (kişisel bilgi içermez).
- **Çakışma uyarısı:** Başka bir GoodbyeDPI/zapret çalışıyorsa söylenir ve tek tıkla durdurulabilir.
- Otomatik ayar sırasında yuvarlak buton **İPTAL**'e döner.

### Düzeltmeler
- Windows ile başlatma görevi uygulamayı **72 saat sonra kapatıyordu** ve pilde hiç başlatmıyordu. Görev ilk açılışta kendiliğinden düzeltilir.
- Otomatik ayar başarısız olunca servis çalışmayan son yöntemle açık kalıyordu. Artık eski haline döner.
- "Discord açılınca başlat" açıkken STOP'a basınca koruma 2 saniye sonra kendiliğinden yeniden açılıyordu.
- Güncelleme sırasında servis silinip varsayılan ayarla yeniden kuruluyordu; seçtiğin yöntem korunur, koruma açıksa güncellemeden sonra yine açık olur.
- %125 ve üzeri ekran ölçeğinde yazılar kırpılıyordu; küçük ekranlarda (ör. 1366×768) pencere artık ekrana sığacak kadar küçülüyor.
- Program iki kez açılınca iki tepsi simgesi oluşuyordu.
- Güncelleme kontrolü ağ hatasında "Güncelsin" diyordu.
- Hata mesajları anlaşılır Türkçe açıklamalar oldu (ör. antivirüsün sildiği dosyalar).
- ARM64 Windows'a artık kurulmuyor (WinDivert sürücüsü yok).

## v3.0

İlk sürüm.
