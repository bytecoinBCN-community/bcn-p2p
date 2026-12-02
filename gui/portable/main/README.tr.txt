BCN P2P 0.1.1 - kişiler arası BCN takası, DENEYSEL sürüm (yalnızca küçük tutarlar)

GERÇEK COİNLER. Emanet (escrow) şeması henüz bağımsız bir kriptograf tarafından incelenmedi. Yalnızca kaybetmeyi göze alabileceğiniz tutarları kullanın.
Şimdilik sınırlar: işlem başına en fazla 50 000 BCN ve 24 saatte 50 işlem (uygulama da hakem de denetler).
En küçük tutar diğer coine bağlıdır (ağının gönderebileceği en az miktar); tutar çok küçükse uygulama söyler.

1. Klasörü yazma izniniz olan bir yere açın ve BCNP2P.exe'yi çalıştırın (Windows 10/11 x64).
   Dosya imzalı değil, bu yüzden Windows bilinmeyen yayıncı uyarısı verir. Önce arşivi SHA256SUMS ile karşılaştırın.
2. BCN Wallet 1.1.2 veya daha yenisini kurun (https://github.com/bytecoinBCN-community/bcn-wallet), bir cüzdan açın ve
   Ayarlar -> BCN P2P'ye izin ver seçeneğini açın (cüzdan parolasını sorar). Bundan sonra BCN P2P, cüzdan açıkken teminatları
   bu cüzdanın İLK adresinden gönderir. Seçeneği kapatmak veya cüzdanı kapatmak erişimi geri alır.
   Yalnızca takas edeceğiniz tutarı tutan YENİ ve ayrı bir cüzdan kullanın.
   (Ya da kendi walletd'nizi çalıştırıp adresini BCN P2P -> Ayarlar -> walletd'niz (RPC) alanına yazın.)
3. BCN P2P -> Ayarlar -> Kontrol et: düğüm, cüzdan ve hakemin yanında onay işareti olmalı.
4. Bir ilan oluşturun veya birini alın. Satıcının BCN'leri 2/3 emanete gider; alıcı diğer coinle işlemde gösterilen satıcı
   adresine öder; satıcı BCN'leri serbest bırakır. "Ödedim" düğmesine yalnızca ödeme gerçekten gönderildikten sonra basın.

- Coinler: BTC, XMR, LTC, ETH, USDT-TRC20, USDT-TON, GRAM. Diğer coinin adresini ve ağını dikkatle kontrol edin.
- Ücret yok. İki taraf da uygulamayı açık tutmalı. Bir BCN bloğu yaklaşık 2 dakika sürer; teminat 20-30 dakikada onaylanır.
- İlan 24 saat açık kalır. Anlaşmazlıklara bir kişi (topluluk hakemi) karar verir, yanıt zaman alabilir.
- Anahtarlar ve işlemler "data" klasöründedir; gizli bilgiler şifrelenmez. Yedekleyin; asla paylaşmayın.
- Uygulama node.bytecoin.community, p2p.bytecoin.community (mesaj rölesi) ile ve BCN kuru için HitBTC ve CoinGecko ile
  bağlantı kurar (Ayarlar -> BCN kuru bunu kapatır).
- Atomik takas BCN <-> BTC/LTC (deneysel, topluluk testi): hakem yok. BasicSwap bu arşivin içinde (basicswap
  klasörü): İlan oluştur -> Atomik takası etkinleştir. İlk seferde bir pencere onu kurar (Particl, Litecoin ve
  Bitcoin Core'u indirir, yaklaşık 150 MB) ve bir KURTARMA İFADESİ gösterir: yazın. Sonra kendi simge durumundaki
  penceresinde çalışır; takaslar sürerken açık tutun. Sınırlar: takas başına 20 000 BCN, 24 saatte 20 takas.
  Bir takas yaklaşık bir saat sürer (20 BCN onayı).

walletd.exe ve bcn-escrow.exe: source-patches içindeki yamalarla Bytecoin 3.5.1 (https://github.com/bcndev/bytecoin,
LGPL-3.0). Lisans metinleri licenses klasöründedir. Kaynak: https://github.com/bytecoinBCN-community/bcn-p2p
