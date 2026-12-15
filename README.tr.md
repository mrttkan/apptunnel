# AppTunnel

Windows için kendi sunucunuzda çalışan, uygulama bazlı WireGuard bölünmüş tüneli (split tunnel): bir uygulama seçin, AppTunnel onun konuştuğu sunucuları öğrensin ve yalnızca o trafiği kendi sunucunuzdan geçirsin.

[![CI](https://github.com/mrttkan/apptunnel/actions/workflows/ci.yml/badge.svg)](https://github.com/mrttkan/apptunnel/actions/workflows/ci.yml) [![Release](https://img.shields.io/badge/release-v1.0.0-8b1d3f)](https://github.com/mrttkan/apptunnel/releases/latest) [![License: MIT](https://img.shields.io/github/license/mrttkan/apptunnel?color=blue)](LICENSE) ![Windows client](https://img.shields.io/badge/client-Windows-0078D6?logo=windows&logoColor=white) ![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white) ![WireGuard](https://img.shields.io/badge/WireGuard-88171A?logo=wireguard&logoColor=white)

[English](README.md) · [Kullanım rehberi](docs/usage.md) · [Sunucu kurulumu](server/README.md) · [Son kullanıcı kurulumu (KURULUM.txt)](KURULUM.txt) · [Sürümler](https://github.com/mrttkan/apptunnel/releases/latest)

<p align="center">
  <img src="docs/screenshots/main.png" width="620" alt="AppTunnel ana penceresi: tünel durumu, öğrenilen bağlantılar ve ping">
</p>

## Nasıl çalışır?

```mermaid
flowchart LR
  A[Watched app] -->|connections| L[Learner]
  L -->|IPv4 prefixes| R[OS routes]
  R -->|only learned prefixes| W[WireGuard tunnel]
  W --> S[Your Ubuntu server]
  S -->|optional split-TCP relay| I[Internet]
  A -.->|everything else| D[Direct route]
```

AppTunnel, seçtiğiniz uygulamaların etkin TCP bağlantılarını izler ve bağlandıkları uzak IPv4 ağ öneklerini (prefix) kaydeder. Windows yönlendirme tablosunu güncellerken yalnızca kendi oluşturduğu rotalarla fark hesabı yapar; o anda açık bir bağlantısı bulunan yeni bir öneki bağlantı kapanana kadar bekletir, böylece canlı oturumlar ortada kopmaz. WireGuard profilindeki sunucu uç noktası (endpoint) tünel rotalarının dışında bırakılır, böylece tünel kendi üzerine dönmez. Sorun giderme amacıyla tüm trafiği geçirmek isterseniz *Ayarlar* sekmesinden *Tam tünel* seçeneğini açabilirsiniz.

## Hızlı başlangıç

### Sunucu (Ubuntu 24.04)

1. Kurulum betiğini sunucunun genel IPv4 adresi veya alan adıyla çalıştırın (örneğin `203.0.113.10` veya `vpn.example.com`):
   ```bash
   sudo ./server/setup.sh <public-ip-or-hostname>
   ```
   İlk çalıştırmada `/etc/apptunnel/apptunnel.env` dosyasını oluşturur ve `wg-quick@wg-apptunnel` hizmetini başlatır.
2. Bulut sağlayıcınızın güvenlik duvarında (firewall / security list) **UDP 51820** (veya yapılandırdığınız `WG_PORT`) portunu açın.
3. Bir istemci profili oluşturun:
   ```bash
   sudo ./server/add-peer.sh alice
   ```
   Çıktıdaki `.conf` dosyasını kullanıcıya güvenli bir yoldan iletin.
4. *(İsteğe bağlı)* Sunucuda saydam split-TCP rölesini kurun:
   ```bash
   sudo ./server/proxy/setup-proxy.sh
   ```

Yapılandırma anahtarları, eş yönetimi ve kaldırma için [server/README.md](server/README.md) dosyasına bakın.

### İstemci (Windows)

1. [Sürümler](https://github.com/mrttkan/apptunnel/releases/latest) sayfasından `AppTunnel.exe` (veya sürüm zip paketini) indirin ve kurulu değilse [WireGuard for Windows](https://www.wireguard.com/install/) yükleyin.
2. `AppTunnel.exe` dosyasını yönetici olarak çalıştırın (Windows rotalarını ve WireGuard hizmetini yönetmek için gereklidir).
3. *Profil ekle* düğmesine basıp `.conf` dosyanızı seçin (veya *Profil yapıştır* ile yapıştırın).
4. *Uygulamalar* sekmesinden çalışan bir uygulama veya `.exe` seçin ya da *Sunucu listesi* sekmesindeki *apps.json içe/dışa aktar* düğmesiyle [`examples/apps/*.json`](examples/apps/) içinden hazır bir örnek yükleyin.
5. *BAĞLAN* düğmesine basın ve durumun *TÜNELDE* olmasını bekleyin.

Birden fazla uygulamayı yönetme, elle önek ekleme ve `apps.json` içe/dışa aktarma için [docs/usage.md](docs/usage.md) dosyasına bakın.

## Sınırlar (açıkça)

- **Fiziksel RTT'yi düşürmez.** Tünel araya bir durak ekler; faydası, yoğun İSS rotalarının etrafından dolaşmak ve kayıplı son mil bağlantılarında isteğe bağlı split-TCP rölesi kullanmaktır.
- **Yalnızca IPv4.** IPv6 trafiği tünellenmez.
- **Yalnızca Windows istemcisi.** macOS veya Linux masaüstü istemcisi yoktur.
- **İmzasız yürütülebilir dosya.** Windows SmartScreen ilk açılışta uyarır (*Daha fazla bilgi → Yine de çalıştır*). Dosyayı sürüm notlarındaki SHA-256 özetiyle doğrulayabilirsiniz:
  ```powershell
  Get-FileHash AppTunnel.exe -Algorithm SHA256
  ```

## Farkı nedir?

Klasik SOCKS/HTTP vekil sunucu araçları uygulamanın proxy desteği sunmasını ister; tam cihaz VPN'leri ise ilgisiz indirmeler dâhil tüm trafiği uzak sunucuya taşır. AppTunnel yalnızca seçtiğiniz uygulamanın kullandığı IPv4 öneklerini öğrenip kendi WireGuard sunucunuza yönlendirir, geri kalan tüm trafik doğrudan bağlantınızda kalır.

## Güvenlik

- İstemci profilleri (`.conf`) özel anahtar içerir; sürüm paketlerine eklenmez ve git deposuna konmaz.
- Sunucu, tünel eşlerinden özel/ayrılmış IPv4 aralıklarına (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`, `169.254.0.0/16`, `100.64.0.0/10`) ve giden SMTP portlarına (`25`, `465`, `587`) giden trafiği engeller.
- İsteğe bağlı split-TCP proxy yalnızca WireGuard sunucu tünel adresini dinler (varsayılan `10.66.66.1:15820`).
- Güvenlik açığı bildirimi ve kapsam için [SECURITY.md](SECURITY.md) dosyasına bakın.

## Geliştirme

İstemci için Windows'ta .NET 10 SDK, sunucu testleri için Python 3 ve Bash, isteğe bağlı Rust proxy için Rust araç zinciri gerekir:

```powershell
dotnet test AppTunnel.sln -p:NuGetAudit=false
```

```bash
python -m unittest discover -s server/proxy -v
bash server/test_lib.sh
cd server/proxy-rs && cargo test --locked
```

Yönetici yetkisi veya rota değişikliği olmadan arayüzü denemek için `-c DryRun --demo-data` ile derleyip çalıştırabilirsiniz. Ayrıntılar için [CONTRIBUTING.md](CONTRIBUTING.md); proje yapısı ve kurallar için [AGENTS.md](AGENTS.md).

## Tarihçe

AppTunnel tek bir oyun için geliştirilen BDO Tunnel olarak başladı; o sürüm [`bdo` dalında](../../tree/bdo) duruyor.

## Lisans

[MIT](LICENSE)
