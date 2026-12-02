**Pre-release. Experimental: small sums only. Community test of atomic swaps.**

BCN P2P 0.1.1 adds **atomic swaps BCN ↔ BTC and BCN ↔ LTC** through BasicSwap: no arbitrator, the coins move by
cryptography alone. Escrow trades stay as in 0.1.0.

- **Swap limits for the test:** at most **20 000 BCN per swap** and **20 swaps in 24 hours**. Escrow trades keep
  50 000 BCN / 50 trades; swaps count there too.
- **You need your own BasicSwap with the BCN module:** download `BasicSwap-BCN-0.1.0-win64.zip`, unpack it, run
  `Prepare.cmd` once (it prints your recovery phrase: write it down), then `Start.cmd`. In BCN P2P enter
  `http://127.0.0.1:12700` in *Settings → BasicSwap*.
- **How long:** a swap takes about an hour (20 BCN confirmations). Keep BasicSwap and BCN P2P running until it ends;
  if the other side disappears, your coins come back after the 24-hour lock.
- **Checked on the main network on 02.12.2026:** 0.01 LTC ↔ 500 BCN completed; a second swap that stopped halfway was
  refunded automatically.
- **Risks:** the BCN part of BasicSwap has not been independently reviewed; use only sums you can lose.
- **Also new:** offers load right after the start with a progress view; `data\startup.log` for slow starts.

**Downloads** (Windows 10/11 x64, not signed: compare with `SHA256SUMS`):
- `BCNP2P-0.1.1-win-portable.zip`: the app (README in 8 languages inside).
- `BasicSwap-BCN-0.1.0-win64.zip`: BasicSwap 0.19.2 + BCN module + bytecoin 3.5.1-p3, Python and GnuPG included.

<details><summary>Español</summary>

**Versión preliminar. Experimental: solo sumas pequeñas. Prueba comunitaria de swaps atómicos.**

BCN P2P 0.1.1 añade **swaps atómicos BCN ↔ BTC y BCN ↔ LTC** mediante BasicSwap: sin árbitro, las monedas se mueven
solo por criptografía. Las operaciones con escrow siguen como en 0.1.0.

- **Límites de swaps en la prueba:** como máximo **20 000 BCN por swap** y **20 swaps en 24 horas**. El escrow mantiene
  50 000 BCN / 50 operaciones; los swaps también cuentan ahí.
- **Necesita su propio BasicSwap con el módulo BCN:** descargue `BasicSwap-BCN-0.1.0-win64.zip`, descomprímalo, ejecute
  `Prepare.cmd` una vez (muestra su frase de recuperación: anótela) y luego `Start.cmd`. En BCN P2P indique
  `http://127.0.0.1:12700` en *Ajustes → BasicSwap*.
- **Duración:** un swap tarda cerca de una hora (20 confirmaciones de BCN). Mantenga BasicSwap y BCN P2P en marcha hasta
  el final; si la otra parte desaparece, sus monedas vuelven tras el bloqueo de 24 horas.
- **Comprobado en la red principal el 02.12.2026:** 0,01 LTC ↔ 500 BCN completado; un segundo swap detenido a medias se
  reembolsó automáticamente.
- **Riesgos:** la parte de BCN en BasicSwap no ha tenido revisión independiente; use solo sumas que pueda perder.
- **También nuevo:** las ofertas cargan justo al inicio con indicador de progreso; `data\startup.log` para inicios lentos.

**Descargas** (Windows 10/11 x64, sin firma: compruebe con `SHA256SUMS`): `BCNP2P-0.1.1-win-portable.zip` (la app) y
`BasicSwap-BCN-0.1.0-win64.zip` (BasicSwap 0.19.2 + módulo BCN + bytecoin 3.5.1-p3, con Python y GnuPG).
</details>

<details><summary>Bahasa Indonesia</summary>

**Pra-rilis. Eksperimental: hanya jumlah kecil. Uji komunitas swap atomik.**

BCN P2P 0.1.1 menambahkan **swap atomik BCN ↔ BTC dan BCN ↔ LTC** melalui BasicSwap: tanpa arbiter, koin berpindah
hanya dengan kriptografi. Transaksi escrow tetap seperti di 0.1.0.

- **Batas swap selama uji:** maksimal **20 000 BCN per swap** dan **20 swap dalam 24 jam**. Escrow tetap 50 000 BCN /
  50 transaksi; swap juga dihitung di sana.
- **Perlu BasicSwap sendiri dengan modul BCN:** unduh `BasicSwap-BCN-0.1.0-win64.zip`, ekstrak, jalankan `Prepare.cmd`
  sekali (menampilkan frasa pemulihan Anda: catat), lalu `Start.cmd`. Di BCN P2P isi `http://127.0.0.1:12700` pada
  *Pengaturan → BasicSwap*.
- **Durasi:** satu swap sekitar satu jam (20 konfirmasi BCN). Biarkan BasicSwap dan BCN P2P berjalan sampai selesai;
  jika pihak lain menghilang, koin Anda kembali setelah kunci 24 jam.
- **Diuji di jaringan utama 02.12.2026:** 0,01 LTC ↔ 500 BCN selesai; swap kedua yang berhenti di tengah dikembalikan
  otomatis.
- **Risiko:** bagian BCN di BasicSwap belum ditinjau secara independen; gunakan hanya jumlah yang siap Anda relakan.
- **Juga baru:** penawaran dimuat segera saat mulai dengan indikator; `data\startup.log` untuk awal yang lambat.

**Unduhan** (Windows 10/11 x64, tanpa tanda tangan: cocokkan dengan `SHA256SUMS`): `BCNP2P-0.1.1-win-portable.zip`
(aplikasi) dan `BasicSwap-BCN-0.1.0-win64.zip` (BasicSwap 0.19.2 + modul BCN + bytecoin 3.5.1-p3, termasuk Python dan GnuPG).
</details>

<details><summary>Português</summary>

**Pré-lançamento. Experimental: só valores pequenos. Teste comunitário de swaps atômicos.**

O BCN P2P 0.1.1 adiciona **swaps atômicos BCN ↔ BTC e BCN ↔ LTC** via BasicSwap: sem árbitro, as moedas se movem só
por criptografia. As negociações com escrow continuam como na 0.1.0.

- **Limites de swaps no teste:** no máximo **20 000 BCN por swap** e **20 swaps em 24 horas**. O escrow mantém
  50 000 BCN / 50 negociações; os swaps também contam ali.
- **É preciso ter o seu próprio BasicSwap com o módulo BCN:** baixe `BasicSwap-BCN-0.1.0-win64.zip`, descompacte, rode
  `Prepare.cmd` uma vez (ele mostra a sua frase de recuperação: anote) e depois `Start.cmd`. No BCN P2P informe
  `http://127.0.0.1:12700` em *Configurações → BasicSwap*.
- **Duração:** um swap leva cerca de uma hora (20 confirmações de BCN). Mantenha o BasicSwap e o BCN P2P abertos até o
  fim; se o outro lado sumir, as suas moedas voltam depois do bloqueio de 24 horas.
- **Verificado na rede principal em 02.12.2026:** 0,01 LTC ↔ 500 BCN concluído; um segundo swap parado no meio foi
  reembolsado automaticamente.
- **Riscos:** a parte de BCN no BasicSwap não teve revisão independente; use só valores que você pode perder.
- **Também novo:** as ofertas carregam logo no início com indicador de progresso; `data\startup.log` para inícios lentos.

**Downloads** (Windows 10/11 x64, sem assinatura: confira com `SHA256SUMS`): `BCNP2P-0.1.1-win-portable.zip` (o app) e
`BasicSwap-BCN-0.1.0-win64.zip` (BasicSwap 0.19.2 + módulo BCN + bytecoin 3.5.1-p3, com Python e GnuPG).
</details>

<details><summary>Türkçe</summary>

**Ön sürüm. Deneysel: yalnızca küçük tutarlar. Atomik takasların topluluk testi.**

BCN P2P 0.1.1, BasicSwap üzerinden **BCN ↔ BTC ve BCN ↔ LTC atomik takas** ekler: hakem yok, coinler yalnızca
kriptografiyle hareket eder. Emanetli (escrow) işlemler 0.1.0'daki gibi kalır.

- **Test için takas sınırları:** takas başına en fazla **20 000 BCN** ve **24 saatte 20 takas**. Escrow 50 000 BCN /
  50 işlemde kalır; takaslar orada da sayılır.
- **BCN modüllü kendi BasicSwap'iniz gerekir:** `BasicSwap-BCN-0.1.0-win64.zip` dosyasını indirip açın, bir kez
  `Prepare.cmd` çalıştırın (kurtarma ifadenizi gösterir: not edin), sonra `Start.cmd`. BCN P2P'de *Ayarlar → BasicSwap*
  alanına `http://127.0.0.1:12700` yazın.
- **Süre:** bir takas yaklaşık bir saat sürer (20 BCN onayı). Bitene kadar BasicSwap ve BCN P2P'yi açık tutun; karşı taraf
  kaybolursa coinleriniz 24 saatlik kilitten sonra geri döner.
- **Ana ağda 02.12.2026'da denendi:** 0,01 LTC ↔ 500 BCN tamamlandı; yarıda duran ikinci bir takas otomatik iade edildi.
- **Riskler:** BasicSwap'in BCN kısmı bağımsız olarak incelenmedi; yalnızca kaybedebileceğiniz tutarları kullanın.
- **Ayrıca yeni:** teklifler açılışta ilerleme göstergesiyle hemen yüklenir; yavaş açılışlar için `data\startup.log`.

**İndirmeler** (Windows 10/11 x64, imzasız: `SHA256SUMS` ile karşılaştırın): `BCNP2P-0.1.1-win-portable.zip` (uygulama)
ve `BasicSwap-BCN-0.1.0-win64.zip` (BasicSwap 0.19.2 + BCN modülü + bytecoin 3.5.1-p3, Python ve GnuPG dahil).
</details>

<details><summary>Українська</summary>

**Попередній випуск. Експериментально: лише малі суми. Тест атомарних свопів спільнотою.**

BCN P2P 0.1.1 додає **атомарні свопи BCN ↔ BTC і BCN ↔ LTC** через BasicSwap: без арбітра, монети переходять лише
завдяки криптографії. Угоди з ескроу лишаються як у 0.1.0.

- **Ліміти свопів на час тесту:** не більше **20 000 BCN за своп** і **20 свопів за 24 години**. Для ескроу лишається
  50 000 BCN / 50 угод; свопи там теж рахуються.
- **Потрібен власний BasicSwap з модулем BCN:** завантажте `BasicSwap-BCN-0.1.0-win64.zip`, розпакуйте, один раз
  запустіть `Prepare.cmd` (він покаже фразу відновлення: запишіть її), далі `Start.cmd`. У BCN P2P впишіть
  `http://127.0.0.1:12700` у *Налаштування → BasicSwap*.
- **Скільки триває:** своп займає близько години (20 підтверджень BCN). Тримайте BasicSwap і BCN P2P увімкненими до
  кінця; якщо інша сторона зникне, ваші монети повернуться після 24-годинного блокування.
- **Перевірено в основній мережі 02.12.2026:** 0,01 LTC ↔ 500 BCN завершено; другий своп, що зупинився посередині,
  автоматично повернув кошти.
- **Ризики:** BCN-частину BasicSwap ще ніхто незалежно не перевіряв; використовуйте лише суми, які можете втратити.
- **Також нове:** оголошення завантажуються одразу після запуску з індикатором; `data\startup.log` для повільних запусків.

**Завантаження** (Windows 10/11 x64, без підпису: звірте з `SHA256SUMS`): `BCNP2P-0.1.1-win-portable.zip` (застосунок)
і `BasicSwap-BCN-0.1.0-win64.zip` (BasicSwap 0.19.2 + модуль BCN + bytecoin 3.5.1-p3, з Python і GnuPG).
</details>

<details><summary>Tiếng Việt</summary>

**Bản phát hành trước. Thử nghiệm: chỉ số tiền nhỏ. Cộng đồng kiểm thử hoán đổi nguyên tử.**

BCN P2P 0.1.1 thêm **hoán đổi nguyên tử BCN ↔ BTC và BCN ↔ LTC** qua BasicSwap: không có trọng tài, coin chỉ di chuyển
nhờ mật mã. Giao dịch ký quỹ (escrow) giữ nguyên như 0.1.0.

- **Giới hạn hoán đổi khi kiểm thử:** tối đa **20 000 BCN mỗi lần** và **20 lần trong 24 giờ**. Escrow vẫn là
  50 000 BCN / 50 giao dịch; hoán đổi cũng được tính vào đó.
- **Cần BasicSwap riêng có mô-đun BCN:** tải `BasicSwap-BCN-0.1.0-win64.zip`, giải nén, chạy `Prepare.cmd` một lần (nó
  hiển thị cụm từ khôi phục: hãy ghi lại), sau đó `Start.cmd`. Trong BCN P2P nhập `http://127.0.0.1:12700` vào
  *Cài đặt → BasicSwap*.
- **Thời gian:** một lần hoán đổi mất khoảng một giờ (20 xác nhận BCN). Giữ BasicSwap và BCN P2P chạy đến khi xong; nếu
  bên kia biến mất, coin của bạn quay về sau thời hạn khóa 24 giờ.
- **Đã kiểm tra trên mạng chính ngày 02.12.2026:** 0,01 LTC ↔ 500 BCN hoàn tất; một lần hoán đổi thứ hai dừng giữa chừng
  đã được hoàn tiền tự động.
- **Rủi ro:** phần BCN của BasicSwap chưa được xem xét độc lập; chỉ dùng số tiền bạn có thể mất.
- **Cũng mới:** tin đăng tải ngay khi khởi động kèm chỉ báo tiến trình; `data\startup.log` cho lần khởi động chậm.

**Tải về** (Windows 10/11 x64, chưa ký: đối chiếu với `SHA256SUMS`): `BCNP2P-0.1.1-win-portable.zip` (ứng dụng) và
`BasicSwap-BCN-0.1.0-win64.zip` (BasicSwap 0.19.2 + mô-đun BCN + bytecoin 3.5.1-p3, có sẵn Python và GnuPG).
</details>

<details><summary>中文</summary>

**预发布版。实验性：仅限小额。原子互换社区测试。**

BCN P2P 0.1.1 通过 BasicSwap 新增 **BCN ↔ BTC 和 BCN ↔ LTC 原子互换**：无需仲裁人，币仅靠密码学转移。托管（escrow）
交易与 0.1.0 相同。

- **测试期间的互换限额：** 每次最多 **20 000 BCN**，24 小时内最多 **20 次**。托管交易仍为 50 000 BCN / 50 笔；互换也计入其中。
- **需要自己运行带 BCN 模块的 BasicSwap：** 下载 `BasicSwap-BCN-0.1.0-win64.zip` 并解压，先运行一次 `Prepare.cmd`
  （它会显示您的恢复短语：请抄写下来），之后运行 `Start.cmd`。在 BCN P2P 的 *设置 → BasicSwap* 中填写 `http://127.0.0.1:12700`。
- **耗时：** 一次互换约一小时（20 个 BCN 确认）。在完成前请保持 BasicSwap 和 BCN P2P 运行；若对方消失，您的币会在 24 小时锁定期后退回。
- **2026 年 12 月 2 日已在主网验证：** 0.01 LTC ↔ 500 BCN 完成；另一笔中途停止的互换已自动退款。
- **风险：** BasicSwap 中的 BCN 部分尚未经过独立审查；只使用您能承受损失的金额。
- **其他新内容：** 启动后立即加载报价并显示进度；启动缓慢时可查看 `data\startup.log`。

**下载**（Windows 10/11 x64，未签名：请与 `SHA256SUMS` 核对）：`BCNP2P-0.1.1-win-portable.zip`（应用）和
`BasicSwap-BCN-0.1.0-win64.zip`（BasicSwap 0.19.2 + BCN 模块 + bytecoin 3.5.1-p3，内含 Python 和 GnuPG）。
</details>
