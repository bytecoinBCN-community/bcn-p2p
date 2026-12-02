BCN P2P 0.1.1 - pertukaran BCN antarpengguna, versi EKSPERIMENTAL (hanya jumlah kecil)

KOIN SUNGGUHAN. Skema escrow belum ditinjau oleh kriptografer independen. Gunakan hanya jumlah yang siap Anda tanggung jika hilang.
Batas untuk saat ini: maksimal 50 000 BCN per transaksi dan 50 transaksi dalam 24 jam (aplikasi dan arbiter sama-sama memeriksanya).
Jumlah terkecil tergantung koin lainnya (jumlah terkecil yang bisa dikirim jaringannya); aplikasi memberi tahu jika terlalu kecil.

1. Ekstrak folder ke tempat yang bisa ditulisi lalu jalankan BCNP2P.exe (Windows 10/11 x64).
   Berkas tidak ditandatangani, jadi Windows memperingatkan penerbit tak dikenal. Cocokkan arsip dengan SHA256SUMS terlebih dahulu.
2. Pasang BCN Wallet 1.1.2 atau lebih baru (https://github.com/bytecoinBCN-community/bcn-wallet), buka dompet lalu aktifkan
   Pengaturan -> Izinkan BCN P2P (meminta kata sandi dompet). Setelah itu BCN P2P mengirim deposit dari dompet tersebut
   selama dompet terbuka, dari alamat PERTAMA-nya. Menonaktifkannya atau menutup dompet mencabut akses.
   Gunakan dompet BARU yang terpisah, hanya berisi jumlah yang akan Anda perdagangkan.
   (Atau jalankan walletd Anda sendiri dan isi alamatnya di BCN P2P -> Pengaturan -> walletd Anda (RPC).)
3. BCN P2P -> Pengaturan -> Periksa: node, dompet, dan arbiter harus bertanda centang.
4. Buat penawaran atau ambil penawaran. BCN penjual masuk ke escrow 2-dari-3; pembeli membayar dengan koin lain ke alamat
   penjual yang ditampilkan di transaksi; penjual melepas BCN. Tekan "Saya sudah bayar" hanya setelah pembayaran benar-benar terkirim.

- Koin: BTC, XMR, LTC, ETH, USDT-TRC20, USDT-TON, GRAM. Periksa alamat dan jaringan koin lainnya dengan teliti.
- Tanpa biaya. Kedua pihak harus membiarkan aplikasi terbuka. Satu blok BCN sekitar 2 menit; deposit terkonfirmasi dalam 20-30 menit.
- Penawaran berlaku 24 jam. Sengketa diputuskan oleh seseorang (arbiter komunitas), jadi jawaban bisa memakan waktu.
- Kunci dan transaksi ada di folder "data"; rahasianya tidak dienkripsi. Cadangkan; jangan pernah dibagikan.
- Aplikasi terhubung ke node.bytecoin.community, p2p.bytecoin.community (relai pesan), serta HitBTC dan CoinGecko
  untuk kurs BCN (Pengaturan -> Kurs BCN untuk mematikannya).
- Swap atomik BCN <-> BTC/LTC (eksperimental, uji komunitas): tanpa arbiter, tetapi perlu BasicSwap sendiri dengan
  modul BCN (BasicSwap-BCN-0.1.0-win64.zip di halaman GitHub yang sama; Prepare.cmd sekali, lalu Start.cmd).
  Isi http://127.0.0.1:12700 di Pengaturan -> BasicSwap. Batas: 20 000 BCN per swap, 20 swap dalam 24 jam.
  Satu swap memakan sekitar satu jam (20 konfirmasi BCN); biarkan BasicSwap berjalan sampai selesai.

walletd.exe dan bcn-escrow.exe: Bytecoin 3.5.1 (https://github.com/bcndev/bytecoin, LGPL-3.0) dengan patch di
source-patches. Teks lisensi ada di licenses. Kode: https://github.com/bytecoinBCN-community/bcn-p2p
