BCN P2P 0.1.1 - sàn trao đổi BCN giữa người với người, bản THỬ NGHIỆM (chỉ số tiền nhỏ)

COIN THẬT. Cơ chế ký quỹ chưa được chuyên gia mật mã độc lập xem xét. Chỉ dùng số tiền bạn chấp nhận mất.
Giới hạn hiện tại: tối đa 50 000 BCN mỗi giao dịch và 50 giao dịch trong 24 giờ (cả ứng dụng và trọng tài đều kiểm tra).
Số tiền nhỏ nhất tùy coin còn lại (mức nhỏ nhất mạng của nó gửi được); ứng dụng sẽ báo nếu quá nhỏ.

1. Giải nén thư mục vào nơi có quyền ghi và chạy BCNP2P.exe (Windows 10/11 x64).
   Tệp chưa được ký nên Windows cảnh báo nhà phát hành không xác định. Hãy đối chiếu tệp nén với SHA256SUMS trước.
2. Cài BCN Wallet 1.1.2 trở lên (https://github.com/bytecoinBCN-community/bcn-wallet), mở ví và bật
   Cài đặt -> Cho phép BCN P2P (sẽ hỏi mật khẩu ví). Từ đó BCN P2P gửi tiền ký quỹ từ ví này khi ví đang mở,
   từ địa chỉ ĐẦU TIÊN của ví. Tắt tùy chọn hoặc đóng ví sẽ thu hồi quyền.
   Hãy dùng một ví MỚI, riêng biệt, chỉ chứa số tiền bạn định giao dịch.
   (Hoặc chạy walletd của bạn và nhập địa chỉ tại BCN P2P -> Cài đặt -> walletd của bạn (RPC).)
3. BCN P2P -> Cài đặt -> Kiểm tra: nút mạng, ví và trọng tài phải có dấu tích.
4. Tạo tin hoặc nhận tin. BCN của người bán vào ký quỹ 2-trên-3; người mua trả bằng coin kia vào địa chỉ người bán
   hiển thị trong giao dịch; người bán giải phóng BCN. Chỉ bấm "Tôi đã thanh toán" sau khi đã thực sự gửi tiền.

- Coin: BTC, XMR, LTC, ETH, USDT-TRC20, USDT-TON, GRAM. Kiểm tra kỹ địa chỉ và mạng của coin kia.
- Không phí. Cả hai bên phải giữ ứng dụng mở. Một khối BCN mất khoảng 2 phút; tiền ký quỹ được xác nhận trong 20-30 phút.
- Tin đăng có hiệu lực 24 giờ. Tranh chấp do một người (trọng tài cộng đồng) quyết định nên có thể mất thời gian.
- Khóa và giao dịch nằm trong thư mục "data"; bí mật không được mã hóa. Hãy sao lưu; đừng bao giờ chia sẻ.
- Ứng dụng kết nối tới node.bytecoin.community, p2p.bytecoin.community (relay tin nhắn), và HitBTC, CoinGecko để lấy
  tỷ giá BCN (Cài đặt -> Tỷ giá BCN để tắt).
- Hoán đổi nguyên tử BCN <-> BTC/LTC (thử nghiệm, cộng đồng kiểm thử): không cần trọng tài. BasicSwap có sẵn trong
  gói này (thư mục basicswap): Tạo tin đăng -> Bật hoán đổi nguyên tử. Lần đầu một cửa sổ sẽ cài đặt (tải Particl,
  Litecoin và Bitcoin Core, khoảng 150 MB) và hiển thị CỤM TỪ KHÔI PHỤC: hãy ghi lại. Sau đó nó chạy trong cửa sổ
  thu nhỏ riêng; giữ nó mở khi đang hoán đổi. Giới hạn: 20 000 BCN mỗi lần, 20 lần trong 24 giờ.
  Một lần hoán đổi mất khoảng một giờ (20 xác nhận BCN).

walletd.exe và bcn-escrow.exe: Bytecoin 3.5.1 (https://github.com/bcndev/bytecoin, LGPL-3.0) với các bản vá trong
source-patches. Văn bản giấy phép nằm trong licenses. Mã nguồn: https://github.com/bytecoinBCN-community/bcn-p2p
