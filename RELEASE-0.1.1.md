**Pre-release. Experimental: small sums only. Community test of atomic swaps.**

BCN P2P 0.1.1 adds **atomic swaps BCN ↔ BTC and BCN ↔ LTC** through BasicSwap: no arbitrator, the coins move by
cryptography alone. Escrow trades stay as in 0.1.0.

- **One archive:** BasicSwap with the BCN module is inside (`basicswap` folder). In the app: *Create offer → Enable
  atomic swaps*. The first time a window sets it up (downloads Particl, Litecoin and Bitcoin Core, about 150 MB,
  checked by signatures) and shows a **recovery phrase: write it down**. Then BasicSwap runs in its own minimized
  window and starts together with the app; keep that window open while swaps run.
- **Swap limits for the test:** at most **20 000 BCN per swap** and **20 swaps in 24 hours**. Escrow trades keep
  50 000 BCN / 50 trades; swaps count there too.
- **How long:** a swap takes about an hour (20 BCN confirmations). If the other side disappears, your coins come back
  after the 24-hour lock.
- **Checked on the main network on 02.12.2026:** 0.01 LTC ↔ 500 BCN completed; a second swap that stopped halfway was
  refunded automatically.
- **Risks:** the BCN part of BasicSwap has not been independently reviewed; use only sums you can lose. The Windows
  build of the Bytecoin programs (3.5.1 with the bcn-p2p patches, as in 0.1.0) is not reproducible yet.
- **Also new:** offers load right after the start with a progress view; `data\startup.log` for slow starts.
- **New interface:** the connected wallet on every page, a clearer Wallet tab (balances and swap wallets in one table, with buttons to start or stop BasicSwap), trades with a step bar, and a summary card with the limits when creating an offer.

**Download:** `BCNP2P-0.1.1-win-portable.zip` (Windows 10/11 x64, 44 MB): unpack and run `BCNP2P.exe`. Not signed:
compare with `SHA256SUMS`. README in all 8 languages inside.

<details><summary>Español</summary>

**Versión preliminar. Experimental: solo sumas pequeñas. Prueba comunitaria de swaps atómicos.**

BCN P2P 0.1.1 añade **swaps atómicos BCN ↔ BTC y BCN ↔ LTC** mediante BasicSwap: sin árbitro, las monedas se mueven
solo por criptografía. Las operaciones con escrow siguen como en 0.1.0.

- **Un solo archivo:** BasicSwap con el módulo BCN viene dentro (carpeta `basicswap`). En la app: *Crear oferta →
  Activar swaps atómicos*. La primera vez una ventana lo configura (descarga Particl, Litecoin y Bitcoin Core, unos
  150 MB, comprobados por firmas) y muestra una **frase de recuperación: anótela**. Después BasicSwap funciona en su
  propia ventana minimizada y arranca junto con la app; manténgala abierta mientras haya swaps.
- **Límites de swaps en la prueba:** como máximo **20 000 BCN por swap** y **20 swaps en 24 horas**. El escrow mantiene
  50 000 BCN / 50 operaciones; los swaps también cuentan ahí.
- **Duración:** un swap tarda cerca de una hora (20 confirmaciones de BCN). Si la otra parte desaparece, sus monedas
  vuelven tras el bloqueo de 24 horas.
- **Comprobado en la red principal el 02.12.2026:** 0,01 LTC ↔ 500 BCN completado; un segundo swap detenido a medias se
  reembolsó automáticamente.
- **Riesgos:** la parte de BCN en BasicSwap no ha tenido revisión independiente; use solo sumas que pueda perder. La
  compilación para Windows de los programas de Bytecoin (3.5.1 con los parches de bcn-p2p, como en 0.1.0) aún no es
  reproducible.
- **También nuevo:** las ofertas cargan justo al inicio con indicador de progreso; `data\startup.log` para inicios lentos.
- **Nueva interfaz:** el monedero conectado en cada página, una pestaña Monedero más clara (saldos y monederos de swap en una tabla, con botones para iniciar o detener BasicSwap), operaciones con barra de pasos y una tarjeta de resumen con los límites al crear una oferta.

**Descarga:** `BCNP2P-0.1.1-win-portable.zip` (Windows 10/11 x64, 44 MB): descomprima y ejecute `BCNP2P.exe`. Sin firma:
compruebe con `SHA256SUMS`.
</details>

<details><summary>Bahasa Indonesia</summary>

**Pra-rilis. Eksperimental: hanya jumlah kecil. Uji komunitas swap atomik.**

BCN P2P 0.1.1 menambahkan **swap atomik BCN ↔ BTC dan BCN ↔ LTC** melalui BasicSwap: tanpa arbiter, koin berpindah
hanya dengan kriptografi. Transaksi escrow tetap seperti di 0.1.0.

- **Satu arsip:** BasicSwap dengan modul BCN sudah ada di dalamnya (folder `basicswap`). Di aplikasi: *Buat penawaran →
  Aktifkan swap atomik*. Pertama kali sebuah jendela menyiapkannya (mengunduh Particl, Litecoin, dan Bitcoin Core,
  sekitar 150 MB, diperiksa dengan tanda tangan) dan menampilkan **frasa pemulihan: catat**. Setelah itu BasicSwap
  berjalan di jendelanya sendiri yang diperkecil dan ikut mulai bersama aplikasi; biarkan terbuka selama swap berjalan.
- **Batas swap selama uji:** maksimal **20 000 BCN per swap** dan **20 swap dalam 24 jam**. Escrow tetap 50 000 BCN /
  50 transaksi; swap juga dihitung di sana.
- **Durasi:** satu swap sekitar satu jam (20 konfirmasi BCN). Jika pihak lain menghilang, koin Anda kembali setelah
  kunci 24 jam.
- **Diuji di jaringan utama 02.12.2026:** 0,01 LTC ↔ 500 BCN selesai; swap kedua yang berhenti di tengah dikembalikan
  otomatis.
- **Risiko:** bagian BCN di BasicSwap belum ditinjau secara independen; gunakan hanya jumlah yang siap Anda relakan.
  Build Windows program Bytecoin (3.5.1 dengan patch bcn-p2p, seperti di 0.1.0) belum dapat direproduksi.
- **Juga baru:** penawaran dimuat segera saat mulai dengan indikator; `data\startup.log` untuk awal yang lambat.
- **Antarmuka baru:** dompet yang terhubung di setiap halaman, tab Dompet yang lebih jelas (saldo dan dompet swap dalam satu tabel, dengan tombol untuk memulai atau menghentikan BasicSwap), transaksi dengan bilah langkah, dan kartu ringkasan berisi batas saat membuat penawaran.

**Unduh:** `BCNP2P-0.1.1-win-portable.zip` (Windows 10/11 x64, 44 MB): ekstrak dan jalankan `BCNP2P.exe`. Tanpa tanda
tangan: cocokkan dengan `SHA256SUMS`.
</details>

<details><summary>Português</summary>

**Pré-lançamento. Experimental: só valores pequenos. Teste comunitário de swaps atômicos.**

O BCN P2P 0.1.1 adiciona **swaps atômicos BCN ↔ BTC e BCN ↔ LTC** via BasicSwap: sem árbitro, as moedas se movem só
por criptografia. As negociações com escrow continuam como na 0.1.0.

- **Um só arquivo:** o BasicSwap com o módulo BCN vem dentro (pasta `basicswap`). No app: *Criar oferta → Ativar swaps
  atômicos*. Na primeira vez uma janela o configura (baixa Particl, Litecoin e Bitcoin Core, cerca de 150 MB, conferidos
  por assinaturas) e mostra uma **frase de recuperação: anote**. Depois o BasicSwap roda na sua própria janela
  minimizada e inicia junto com o app; mantenha-a aberta enquanto houver swaps.
- **Limites de swaps no teste:** no máximo **20 000 BCN por swap** e **20 swaps em 24 horas**. O escrow mantém
  50 000 BCN / 50 negociações; os swaps também contam ali.
- **Duração:** um swap leva cerca de uma hora (20 confirmações de BCN). Se o outro lado sumir, as suas moedas voltam
  depois do bloqueio de 24 horas.
- **Verificado na rede principal em 02.12.2026:** 0,01 LTC ↔ 500 BCN concluído; um segundo swap parado no meio foi
  reembolsado automaticamente.
- **Riscos:** a parte de BCN no BasicSwap não teve revisão independente; use só valores que você pode perder. A versão
  para Windows dos programas do Bytecoin (3.5.1 com os patches do bcn-p2p, como na 0.1.0) ainda não é reproduzível.
- **Também novo:** as ofertas carregam logo no início com indicador de progresso; `data\startup.log` para inícios lentos.
- **Nova interface:** a carteira conectada em cada página, uma aba Carteira mais clara (saldos e carteiras de swap numa tabela, com botões para iniciar ou parar o BasicSwap), negociações com barra de etapas e um cartão de resumo com os limites ao criar uma oferta.

**Download:** `BCNP2P-0.1.1-win-portable.zip` (Windows 10/11 x64, 44 MB): descompacte e rode `BCNP2P.exe`. Sem
assinatura: confira com `SHA256SUMS`.
</details>

<details><summary>Türkçe</summary>

**Ön sürüm. Deneysel: yalnızca küçük tutarlar. Atomik takasların topluluk testi.**

BCN P2P 0.1.1, BasicSwap üzerinden **BCN ↔ BTC ve BCN ↔ LTC atomik takas** ekler: hakem yok, coinler yalnızca
kriptografiyle hareket eder. Emanetli (escrow) işlemler 0.1.0'daki gibi kalır.

- **Tek arşiv:** BCN modüllü BasicSwap içinde (`basicswap` klasörü). Uygulamada: *İlan oluştur → Atomik takası
  etkinleştir*. İlk seferde bir pencere onu kurar (Particl, Litecoin ve Bitcoin Core'u indirir, yaklaşık 150 MB,
  imzalarla denetlenir) ve bir **kurtarma ifadesi gösterir: yazın**. Sonra BasicSwap kendi simge durumundaki
  penceresinde çalışır ve uygulamayla birlikte başlar; takaslar sürerken açık tutun.
- **Test için takas sınırları:** takas başına en fazla **20 000 BCN** ve **24 saatte 20 takas**. Escrow 50 000 BCN /
  50 işlemde kalır; takaslar orada da sayılır.
- **Süre:** bir takas yaklaşık bir saat sürer (20 BCN onayı). Karşı taraf kaybolursa coinleriniz 24 saatlik kilitten
  sonra geri döner.
- **Ana ağda 02.12.2026'da denendi:** 0,01 LTC ↔ 500 BCN tamamlandı; yarıda duran ikinci bir takas otomatik iade edildi.
- **Riskler:** BasicSwap'in BCN kısmı bağımsız olarak incelenmedi; yalnızca kaybedebileceğiniz tutarları kullanın.
  Bytecoin programlarının Windows derlemesi (0.1.0'daki gibi bcn-p2p yamalı 3.5.1) henüz yeniden üretilebilir değil.
- **Ayrıca yeni:** teklifler açılışta ilerleme göstergesiyle hemen yüklenir; yavaş açılışlar için `data\startup.log`.
- **Yeni arayüz:** her sayfada bağlı cüzdan, daha açık bir Cüzdan sekmesi (bakiyeler ve takas cüzdanları tek tabloda, BasicSwap'i başlatma veya durdurma düğmeleriyle), adım çubuklu işlemler ve ilan oluştururken sınırları gösteren bir özet kartı.

**İndir:** `BCNP2P-0.1.1-win-portable.zip` (Windows 10/11 x64, 44 MB): açın ve `BCNP2P.exe`'yi çalıştırın. İmzasız:
`SHA256SUMS` ile karşılaştırın.
</details>

<details><summary>Українська</summary>

**Попередній випуск. Експериментально: лише малі суми. Тест атомарних свопів спільнотою.**

BCN P2P 0.1.1 додає **атомарні свопи BCN ↔ BTC і BCN ↔ LTC** через BasicSwap: без арбітра, монети переходять лише
завдяки криптографії. Угоди з ескроу лишаються як у 0.1.0.

- **Один архів:** BasicSwap з модулем BCN уже всередині (тека `basicswap`). У застосунку: *Створити оголошення →
  Увімкнути атомарні свопи*. Першого разу окреме вікно його налаштує (завантажить Particl, Litecoin і Bitcoin Core,
  близько 150 МБ, з перевіркою підписів) і покаже **фразу відновлення: запишіть її**. Далі BasicSwap працює у власному
  згорнутому вікні й запускається разом із застосунком; не закривайте це вікно, поки йдуть свопи.
- **Ліміти свопів на час тесту:** не більше **20 000 BCN за своп** і **20 свопів за 24 години**. Для ескроу лишається
  50 000 BCN / 50 угод; свопи там теж рахуються.
- **Скільки триває:** своп займає близько години (20 підтверджень BCN). Якщо інша сторона зникне, ваші монети
  повернуться після 24-годинного блокування.
- **Перевірено в основній мережі 02.12.2026:** 0,01 LTC ↔ 500 BCN завершено; другий своп, що зупинився посередині,
  автоматично повернув кошти.
- **Ризики:** BCN-частину BasicSwap ще ніхто незалежно не перевіряв; використовуйте лише суми, які можете втратити.
  Windows-збірка програм Bytecoin (3.5.1 з патчами bcn-p2p, як у 0.1.0) поки не відтворювана.
- **Також нове:** оголошення завантажуються одразу після запуску з індикатором; `data\startup.log` для повільних запусків.
- **Новий інтерфейс:** підключений гаманець на кожній сторінці, зрозуміліша вкладка «Гаманець» (баланси й гаманці свопів в одній таблиці, з кнопками запуску й зупинки BasicSwap), угоди зі смугою кроків і картка «Підсумок» із лімітами при створенні оголошення.

**Завантаження:** `BCNP2P-0.1.1-win-portable.zip` (Windows 10/11 x64, 44 МБ): розпакуйте й запустіть `BCNP2P.exe`.
Без підпису: звірте з `SHA256SUMS`.
</details>

<details><summary>Tiếng Việt</summary>

**Bản phát hành trước. Thử nghiệm: chỉ số tiền nhỏ. Cộng đồng kiểm thử hoán đổi nguyên tử.**

BCN P2P 0.1.1 thêm **hoán đổi nguyên tử BCN ↔ BTC và BCN ↔ LTC** qua BasicSwap: không có trọng tài, coin chỉ di chuyển
nhờ mật mã. Giao dịch ký quỹ (escrow) giữ nguyên như 0.1.0.

- **Một gói duy nhất:** BasicSwap có mô-đun BCN đã nằm sẵn bên trong (thư mục `basicswap`). Trong ứng dụng: *Tạo tin
  đăng → Bật hoán đổi nguyên tử*. Lần đầu một cửa sổ sẽ cài đặt (tải Particl, Litecoin và Bitcoin Core, khoảng 150 MB,
  kiểm tra bằng chữ ký) và hiển thị **cụm từ khôi phục: hãy ghi lại**. Sau đó BasicSwap chạy trong cửa sổ thu nhỏ riêng
  và khởi động cùng ứng dụng; giữ cửa sổ đó mở khi đang hoán đổi.
- **Giới hạn hoán đổi khi kiểm thử:** tối đa **20 000 BCN mỗi lần** và **20 lần trong 24 giờ**. Escrow vẫn là
  50 000 BCN / 50 giao dịch; hoán đổi cũng được tính vào đó.
- **Thời gian:** một lần hoán đổi mất khoảng một giờ (20 xác nhận BCN). Nếu bên kia biến mất, coin của bạn quay về sau
  thời hạn khóa 24 giờ.
- **Đã kiểm tra trên mạng chính ngày 02.12.2026:** 0,01 LTC ↔ 500 BCN hoàn tất; một lần hoán đổi thứ hai dừng giữa chừng
  đã được hoàn tiền tự động.
- **Rủi ro:** phần BCN của BasicSwap chưa được xem xét độc lập; chỉ dùng số tiền bạn có thể mất. Bản dựng Windows của
  các chương trình Bytecoin (3.5.1 kèm bản vá bcn-p2p, như 0.1.0) chưa tái lập được.
- **Cũng mới:** tin đăng tải ngay khi khởi động kèm chỉ báo tiến trình; `data\startup.log` cho lần khởi động chậm.
- **Giao diện mới:** ví đã kết nối trên mọi trang, thẻ Ví rõ ràng hơn (số dư và ví hoán đổi trong một bảng, có nút khởi động hoặc dừng BasicSwap), giao dịch có thanh các bước, và thẻ tóm tắt kèm giới hạn khi tạo tin đăng.

**Tải về:** `BCNP2P-0.1.1-win-portable.zip` (Windows 10/11 x64, 44 MB): giải nén và chạy `BCNP2P.exe`. Chưa ký: đối
chiếu với `SHA256SUMS`.
</details>

<details><summary>中文</summary>

**预发布版。实验性：仅限小额。原子互换社区测试。**

BCN P2P 0.1.1 通过 BasicSwap 新增 **BCN ↔ BTC 和 BCN ↔ LTC 原子互换**：无需仲裁人，币仅靠密码学转移。托管（escrow）
交易与 0.1.0 相同。

- **单一压缩包：** 带 BCN 模块的 BasicSwap 已包含在内（`basicswap` 文件夹）。在应用中：*创建报价 → 启用原子互换*。
  首次使用时会有一个窗口进行设置（下载 Particl、Litecoin 和 Bitcoin Core，约 150 MB，经签名校验），并显示
  **恢复短语：请抄写下来**。之后 BasicSwap 在自己的最小化窗口中运行，并随应用一起启动；互换进行期间请勿关闭该窗口。
- **测试期间的互换限额：** 每次最多 **20 000 BCN**，24 小时内最多 **20 次**。托管交易仍为 50 000 BCN / 50 笔；互换也计入其中。
- **耗时：** 一次互换约一小时（20 个 BCN 确认）。若对方消失，您的币会在 24 小时锁定期后退回。
- **2026 年 12 月 2 日已在主网验证：** 0.01 LTC ↔ 500 BCN 完成；另一笔中途停止的互换已自动退款。
- **风险：** BasicSwap 中的 BCN 部分尚未经过独立审查；只使用您能承受损失的金额。Bytecoin 程序的 Windows 版本
  （与 0.1.0 相同，3.5.1 加 bcn-p2p 补丁）尚不可复现构建。
- **其他新内容：** 启动后立即加载报价并显示进度；启动缓慢时可查看 `data\startup.log`。
- **新界面：** 每个页面都显示已连接的钱包；更清晰的钱包页（余额和互换钱包在同一表格中，并可启动或停止 BasicSwap）；带步骤条的交易；创建广告时的摘要卡片显示限额。

**下载：** `BCNP2P-0.1.1-win-portable.zip`（Windows 10/11 x64，44 MB）：解压后运行 `BCNP2P.exe`。未签名：请与
`SHA256SUMS` 核对。
</details>
