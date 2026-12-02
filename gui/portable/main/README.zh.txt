BCN P2P 0.1.1 - 点对点 BCN 交易，实验版本（仅限小额）

真实币种。托管方案尚未经过独立密码学专家审查。请只使用您能承受损失的金额。
当前限额：每笔交易最多 50 000 BCN，24 小时内最多 50 笔交易（应用和仲裁员都会检查）。
最小金额取决于另一种币（其网络能发送的最小数额）；金额过小时应用会提示。

1. 将文件夹解压到可写入的位置，运行 BCNP2P.exe（Windows 10/11 x64）。
   该文件未签名，Windows 会提示发布者未知。请先用 SHA256SUMS 核对压缩包。
2. 安装 BCN Wallet 1.1.2 或更新版本（https://github.com/bytecoinBCN-community/bcn-wallet），打开钱包，
   开启 设置 -> 允许 BCN P2P（会要求输入钱包密码）。此后钱包打开期间，BCN P2P 从该钱包的第一个地址发送押金。
   关闭该选项或关闭钱包即可收回权限。
   请使用一个新的、单独的钱包，只存放您打算交易的金额。
   （或运行您自己的 walletd，并在 BCN P2P -> 设置 -> 您的 walletd（RPC）中填写其地址。）
3. BCN P2P -> 设置 -> 检查：节点、钱包和仲裁员都应显示勾号。
4. 创建挂单或接受挂单。卖方的 BCN 进入 2/3 托管；买方用另一种币付款到交易中显示的卖方地址；卖方放行 BCN。
   只有在真正付款之后才点击"我已付款"。

- 币种：BTC、XMR、LTC、ETH、USDT-TRC20、USDT-TON、GRAM。请仔细核对另一种币的地址和网络。
- 无手续费。双方都必须保持应用打开。一个 BCN 区块约 2 分钟；押金约 20-30 分钟确认。
- 挂单有效期 24 小时。争议由一个人（社区仲裁员）裁决，答复可能需要时间。
- 密钥和交易保存在 "data" 文件夹中，其中的机密未加密。请备份，切勿分享。
- 应用会连接 node.bytecoin.community、p2p.bytecoin.community（消息中继），并连接 HitBTC 和 CoinGecko 获取 BCN 汇率
  （设置 -> BCN 汇率 可关闭）。
- BCN <-> BTC/LTC 原子互换（实验性，社区测试）：无需仲裁人，但需要自己运行带 BCN 模块的 BasicSwap
  （同一 GitHub 页面上的 BasicSwap-BCN-0.1.0-win64.zip；先运行一次 Prepare.cmd，之后运行 Start.cmd）。
  在 设置 -> BasicSwap 中填写 http://127.0.0.1:12700。限额：每次最多 20 000 BCN，24 小时内最多 20 次。
  一次互换约需一小时（20 个 BCN 确认）；在完成前请保持 BasicSwap 运行。

walletd.exe 和 bcn-escrow.exe：Bytecoin 3.5.1（https://github.com/bcndev/bytecoin，LGPL-3.0），附 source-patches 中的补丁。
许可证文本见 licenses 文件夹。源代码：https://github.com/bytecoinBCN-community/bcn-p2p
