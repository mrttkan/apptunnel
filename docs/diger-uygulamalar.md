# Başka uygulamaları tünelleme (örnek: Discord)

BDO Tunnel yalnızca Black Desert için değil. BDO ağları uygulamaya gömülü geliyor, ama **Sunucu listesi** sekmesine istediğiniz IPv4 ağlarını ekleyebilirsiniz. Tünel açıkken bu ağlara giden trafik de Frankfurt üzerinden gider. BDO ve eklediğiniz uygulama aynı tüneli birlikte kullanır, birbirini bozmaz.

> Tünelden geçen her şey profil sahibinin sunucusundan çıkar ve günlük kullanımınız sayılır. Yalnızca ihtiyacınız olan ağları ekleyin; tam tüneli sürekli açık bırakmayın.

## Discord

### 1. Ağları ekleyin

**Sunucu listesi** sekmesinde aşağıdaki satırları tek tek yazıp **Ekle**'ye basın:

| Ağ | Ne için |
|---|---|
| `162.159.128.0/19` | discord.com, sohbet bağlantısı, resimler (Cloudflare) |
| `66.22.192.0/18` | Sesli sohbet sunucuları (Discord'un kendi ağı) |
| `1.1.1.1/32` | DNS (Cloudflare), tünel üzerinden |
| `1.0.0.1/32` | Yedek DNS, tünel üzerinden |

### 2. DNS'i değiştirin

Discord'un adı internet sağlayıcısının DNS'inde engelli olabilir. Windows'ta **Ayarlar → Ağ ve İnternet → (bağlantınız) → DNS sunucusu ataması → Düzenle → El ile** yolunu izleyip IPv4 için `1.1.1.1` ve `1.0.0.1` yazın. 1. adımda eklediğimiz iki satır sayesinde DNS sorguları da tünelden gider.

### 3. Bağlanın

1. BDO Tunnel'da **BAĞLAN**'a basın ve yeşil **TÜNELDE** yazısını bekleyin.
2. Discord'u açın. Açıksa tamamen kapatıp (sistem tepsisinden **Discord'dan çık**) yeniden açın.

### Olmazsa

- Discord hâlâ bağlanamıyorsa ağ bağdaştırıcısında **IPv6**'yı kapatın. Uygulama yalnızca IPv4'ü tünelden geçirir.
- Sorun sürerse **Günlük** sekmesindeki metni profil sahibine gönderin. Profil (`.conf`) dosyanızı kimseyle paylaşmayın.

## Kullanım

Sesli sohbet saatte yaklaşık 30–50 MB harcar. Görüntülü görüşme ve yayın izlemek çok daha fazlasını harcar. Günlük kullanım profil sahibine bildirilir.
