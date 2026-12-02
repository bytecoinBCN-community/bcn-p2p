BCN P2P 0.1.1 - troca de BCN entre pessoas, versão EXPERIMENTAL (só valores pequenos)

MOEDAS REAIS. O esquema de escrow ainda não foi revisado por um criptógrafo independente. Use só valores que pode perder.
Limites por enquanto: no máximo 50 000 BCN por negociação e 50 negociações em 24 horas (o app e o árbitro verificam).
O valor mínimo depende da outra moeda (o mínimo que a rede dela consegue enviar); o app avisa se for pequeno demais.

1. Descompacte a pasta onde puder gravar arquivos e execute BCNP2P.exe (Windows 10/11 x64).
   O arquivo não é assinado, então o Windows avisa sobre um editor desconhecido. Confira antes o arquivo com SHA256SUMS.
2. Instale o BCN Wallet 1.1.2 ou mais novo (https://github.com/bytecoinBCN-community/bcn-wallet), abra uma carteira e ative
   Configurações -> Permitir BCN P2P (pede a senha da carteira). A partir daí o BCN P2P envia os depósitos dessa carteira
   enquanto ela estiver aberta, do seu PRIMEIRO endereço. Desativar ou fechar a carteira retira o acesso.
   Use uma carteira NOVA e separada, só com o que pretende negociar.
   (Ou rode seu próprio walletd e informe o endereço em BCN P2P -> Configurações -> Seu walletd (RPC).)
3. BCN P2P -> Configurações -> Verificar: o nó, a carteira e o árbitro devem ter uma marca.
4. Crie uma oferta ou aceite uma. Os BCN do vendedor vão para um escrow 2 de 3; o comprador paga com a outra moeda no
   endereço do vendedor mostrado na negociação; o vendedor libera os BCN. Clique em "Já paguei" só depois de enviar de fato.

- Moedas: BTC, XMR, LTC, ETH, USDT-TRC20, USDT-TON, GRAM. Confira com cuidado o endereço e a rede da outra moeda.
- Sem taxa. Os dois lados precisam manter o app aberto. Um bloco de BCN leva cerca de 2 minutos; um depósito é confirmado em 20-30 minutos.
- Uma oferta fica aberta 24 horas. Disputas são decididas por uma pessoa (o árbitro da comunidade); a resposta pode demorar.
- Chaves e negociações ficam na pasta "data"; os segredos não são criptografados. Faça cópia; nunca compartilhe.
- O app se conecta a node.bytecoin.community, p2p.bytecoin.community (o relay de mensagens) e ao HitBTC e CoinGecko
  para a cotação do BCN (Configurações -> Cotação do BCN desativa isso).
- Swaps atômicos BCN <-> BTC/LTC (experimental, teste da comunidade): sem árbitro. O BasicSwap vem neste arquivo
  (pasta basicswap): Criar oferta -> Ativar swaps atômicos. Na primeira vez uma janela o configura (baixa Particl,
  Litecoin e Bitcoin Core, cerca de 150 MB) e mostra uma FRASE DE RECUPERAÇÃO: anote. Depois ele roda na sua própria
  janela minimizada; mantenha-a aberta enquanto houver swaps. Limites: 20 000 BCN por swap, 20 swaps em 24 horas.
  Um swap leva cerca de uma hora (20 confirmações de BCN).

walletd.exe e bcn-escrow.exe: Bytecoin 3.5.1 (https://github.com/bcndev/bytecoin, LGPL-3.0) com os patches de
source-patches. Os textos das licenças estão em licenses. Código: https://github.com/bytecoinBCN-community/bcn-p2p
