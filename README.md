# BDO Tunnel

Black Desert Online veya seçtiğiniz uygulamaların öğrendiği IPv4 sunucu ağlarını Oracle Frankfurt WireGuard tüneline yönlendirir. Uygulama tabanlı yönlendirme işletim sistemi rotalarıyla çalışır; gerçek işlem başına filtreleme yapmaz. **Tam tünel** seçeneği tüm IPv4 trafiğini yönlendirir ve DNS ayarlarını değiştirmez.

## Kurulum

1. Sunucu yöneticisi `server/README.md` adımlarını VM'de uygular ve Oracle VCN güvenlik listesinde UDP 51820 girişini açar.
2. Her kullanıcı için WireGuard istemci profilini oluşturup güvenli biçimde iletin. Profil özel anahtar içerir; herkese açık paylaşmayın.
3. Arkadaşlarınız güncel sürümü [Releases](https://github.com/mrttkan/bdo-tunnel/releases/latest) sayfasından indirir (`BdoTunnel-vX.zip`). Profiller exe ile dağıtılmaz; her kullanıcı yalnız kendi `.conf` dosyasını kullanır ve bu dosya `%ProgramData%\BdoTunnel` altında saklandığı için güncellemede yeniden eklemek gerekmez. Uygulamayı yönetici izniyle açıp **Profil ekle** ile `.conf` dosyasını içe aktarın. WireGuard yüklü değilse ekrandaki kurulum düğmesini kullanın.
4. **Uygulamalar** sekmesinden çalışan programı seçin veya `.exe` dosyasını bulun. Oyun bağlantıları gözlendikçe sunucu ağları uygulama için kaydedilir ve tünel açıkken yeni ağlar anında yönlendirilir.
5. Oyun sunucusu kaçarsa **Ayarlar → Tam tünel** seçeneğini kullanın. Elle eklenen IPv4/CIDR ağları ve paylaşım araçları **Gelişmiş** sekmesindedir. Öğrenilen uygulama ağlarını `apps.json` olarak içe veya dışa aktarabilirsiniz.

Yeni bir sunucu ilk kez öğrenilirken oyun bağlantısı bir kez yenilenebilir. Günlük dosyası `%ProgramData%\BdoTunnel\log.txt` konumundadır; profil veya özel anahtarı paylaşmayın.

## Arkadaşlar için hızlı başlangıç

`BdoTunnel.exe` dosyasını çalıştırın, size iletilen profili ekleyin, **BlackDesert64.exe** uygulamasını seçin ve **AÇ** düğmesine basın. Tünel yalnızca öğrenilen sunucu IP ağlarını kullanır. Sunucuya ulaşılamıyorsa `Günlük` sekmesindeki hata metnini paylaşın; profil dosyasını göndermeyin.
