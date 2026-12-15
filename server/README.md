# BDO Tunnel sunucu kurulumu

Bu betikler Ubuntu 24.04 için `wg-bdo` arayüzünü kurar. Üretim Docker uygulamalarının kurallarına dokunmaz; yalnızca WireGuard için belirtilen iptables kurallarını ekler ve kaldırır.

## Kurulum

1. Sunucuda bu dizini gözden geçirip `sudo bash setup.sh` çalıştırın.
2. Oracle Cloud VCN Security List üzerinde sunucuya gelen **UDP 51820** trafiğine izin verin. Sunucu tarafındaki iptables kuralı bu bulut güvenlik kuralının yerini tutmaz.
3. Bir arkadaş için `sudo bash add-peer.sh arkadas1` çalıştırın. Çıktıdaki profili güvenli bir yoldan iletin. Profil özel anahtar içerir; paylaşım sonrası dosyayı güvenli tutun. Profildeki `Endpoint` sunucunun genel IPv4 adresinden kendiliğinden alınır; farklıysa `SERVER_ENDPOINT=alanadi:51820 sudo -E bash add-peer.sh arkadas1` ile verin.
4. Eşleri `sudo bash list-peers.sh` ile listeleyin; `sudo bash remove-peer.sh arkadas1` ile kaldırın.
5. Sunucuyu kaldırmak için `sudo bash uninstall.sh` çalıştırın.

Kurulum `wg-quick@wg-bdo` hizmetini etkinleştirip başlatır. Betikler VM üzerinde çalıştırılmak üzere verilmiştir; önce içeriği inceleyin. `uninstall.sh` yalnızca bu WireGuard yapılandırmasını, ona ait istemci dosyalarını ve betiğin eklediği sysctl ayar dosyasını siler.

## Saydam TCP proxy (isteğe bağlı)

`proxy/setup-proxy.sh` betiği, `wg-bdo` üzerinden gelen TCP bağlantılarını `SO_ORIGINAL_DST` ile asıl hedeflerine aktaran ayrı bir split-TCP proxy hizmeti kurar. Yalnızca tünel istemcilerinin oyun TCP trafiğine uygulanır; UDP mevcut WireGuard yönlendirme yolunu kullanmaya devam eder. Kurulum ve kaldırma betikleri yalnızca proxy hizmetinin eklediği kuralları yönetir. Önce `proxy/` içeriğini inceleyin; VM'de `sudo bash proxy/setup-proxy.sh` ile kurun, `sudo bash proxy/proxy-status.sh` ile durumu görün ve `sudo bash proxy/remove-proxy.sh` ile kaldırın. Yerel relay testi Linux'ta `python3 server/proxy/test_proxy.py` ile çalıştırılır.

## Kullanım izleme ve ntfy uzaktan kontrol

`monitor/setup-monitor.sh` betiğini VM'de sudo ile çalıştırmadan önce inceleyin. `bdo-monitor.service` her 30 saniyede WireGuard eşlerini izler; bağlantı, 30 günlük trafik, günlük 23:55 özeti ve eşik uyarılarını mevcut `/etc/vm-backup/vm.env` içindeki `NTFY_URL` konusuna yollar. Komut konusu ve rastgele erişim anahtarı `/etc/bdo-monitor/monitor.env` dosyasına 0600 izinle yazılır; bu dosyanın değerlerini telefondan komut göndermek için güvenli biçimde kullanın. URL ve anahtar günlüklerde gösterilmez.

Bildirimdeki **Bağlantıyı kes** ve **Durum** düğmeleri komut konusuna HTTPS POST yollar. Komut biçimi `<token> durum`, `liste`, `kullanim`, `kes <ad>` veya `ac <ad>` şeklindedir. `kullanim`, her eş için bugünü, son 7 günü ve toplamı gösterir. `durum` engelli eşleri `engelli` olarak listeler; durum yanıtında eş başına işlem düğmesi bulunmaz. Başarılı `kes` bildirimi **Engeli kaldır** düğmesi taşır. Sadece yapılandırmada bilinen küçük harfli eş adları kabul edilir; `sahip` varsayılan olarak uzaktan engellenemez. Engelleme eş bloğunu `/etc/wireguard/bdo-disabled/` içine taşır ve canlı arayüzden çıkarır; açma dosyaya geri koyup `wg syncconf` uygular. `sudo block-peer.sh <ad>`, `sudo unblock-peer.sh <ad>`, `sudo usage.sh [ad]` elle kullanım içindir. Kaldırmak için `sudo monitor/remove-monitor.sh` çalıştırılır.

Komut tokenı, ntfy'nin tek dokunuşlu HTTP eylemi tasarımı nedeniyle bildirim konusuna giden eylem gövdesinde yer alır. Bu, bildirim konusuna erişebilen kişinin eylemi görüp komut tokenını öğrenebileceği anlamına gelir; ntfy konu erişimini gizli tutun. Tokenı ve komut konusunu yenilemek için `sudo bash monitor/rotate-token.sh` çalıştırın; monitor hizmeti otomatik yeniden başlar. Yenilemeden sonra eski eylemler çalışmaz.

**Kendi ntfy sunucusu (2026-11-23):** VM'de `/etc/izleme/bdo.env` varsa (ayrı bir ntfy kurulum betiği yazar: `BDO_NTFY_URL`, `BDO_NTFY_TOKEN`, `BDO_BUTON_TOKEN`) bildirimler `ntfy.mertkan.dev/bdo`, komutlar `ntfy.mertkan.dev/bdo-komut` konusuna gider. Sunucu deny-all: `bdo` konusunu yalnız `mert` okur; butonlar yalnız `bdo-komut`'a yazabilen ayrı token taşır. Böylece peer adları ve komut tokenı herkese açık ntfy.sh'te görünmez. "wg-bdo / TCP proxy kapandı-açıldı" uyarıları VM'den bağımsız kanal olarak ntfy.sh'e de (peer adı ve buton olmadan) gider. Dosya yoksa eski davranış (ntfy.sh + `NTFY_CMD_TOPIC`) sürer. Taşımadan sonra `rotate-token.sh` ile eski, ntfy.sh'te görünmüş tokenı yenileyin.

`python3 -m unittest discover -s server/monitor -v` izleyicinin saf mantık testlerini herhangi bir işletim sisteminde çalıştırır.
