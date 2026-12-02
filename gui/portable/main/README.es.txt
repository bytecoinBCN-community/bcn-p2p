BCN P2P 0.1.1 - intercambio de BCN entre personas, versión EXPERIMENTAL (solo sumas pequeñas)

MONEDAS REALES. Ningún criptógrafo independiente ha revisado aún el esquema de escrow. Use solo sumas que pueda perder.
Límites por ahora: como máximo 50 000 BCN por operación y 50 operaciones en 24 horas (los comprueban la app y el árbitro).
La suma mínima depende de la otra moneda (lo mínimo que su red puede enviar); la app avisa si es demasiado pequeña.

1. Descomprima la carpeta donde pueda escribir archivos y ejecute BCNP2P.exe (Windows 10/11 x64).
   El archivo no está firmado, así que Windows avisa de un editor desconocido. Compruebe antes el archivo con SHA256SUMS.
2. Instale BCN Wallet 1.1.2 o posterior (https://github.com/bytecoinBCN-community/bcn-wallet), abra un monedero y active
   Ajustes -> Permitir BCN P2P (pide la contraseña del monedero). Desde entonces BCN P2P envía los depósitos desde
   ese monedero mientras esté abierto, desde su PRIMERA dirección. Desactivarlo o cerrar el monedero retira el acceso.
   Use un monedero NUEVO y separado, solo con lo que piensa intercambiar.
   (O ejecute su propio walletd e indique su dirección en BCN P2P -> Ajustes -> Su walletd (RPC).)
3. BCN P2P -> Ajustes -> Comprobar: el nodo, el monedero y el árbitro deben tener una marca.
4. Cree una oferta o acepte una. Los BCN del vendedor van a un escrow 2 de 3; el comprador paga con la otra moneda a la
   dirección del vendedor que muestra la operación; el vendedor libera los BCN. Pulse "He pagado" solo tras enviar de verdad el pago.

- Monedas: BTC, XMR, LTC, ETH, USDT-TRC20, USDT-TON, GRAM. Compruebe con cuidado la dirección y la red de la otra moneda.
- Sin comisión. Ambas partes deben tener la app abierta. Un bloque de BCN tarda unos 2 minutos; un depósito se confirma en 20-30 minutos.
- Una oferta dura 24 horas. Las disputas las resuelve una persona (el árbitro de la comunidad), la respuesta puede tardar.
- Las claves y operaciones están en la carpeta "data"; sus secretos no están cifrados. Haga una copia; no la comparta nunca.
- La app se conecta a node.bytecoin.community, p2p.bytecoin.community (el relé de mensajes) y a HitBTC y CoinGecko
  para el precio de BCN (Ajustes -> Cotización de BCN lo desactiva).
- Swaps atómicos BCN <-> BTC/LTC (experimental, prueba de la comunidad): sin árbitro. BasicSwap viene en este archivo
  (carpeta basicswap): Crear oferta -> Activar swaps atómicos. La primera vez una ventana lo configura (descarga
  Particl, Litecoin y Bitcoin Core, unos 150 MB) y muestra una FRASE DE RECUPERACIÓN: anótela. Luego funciona en su
  propia ventana minimizada; manténgala abierta mientras haya swaps. Límites: 20 000 BCN por swap, 20 swaps en
  24 horas. Un swap tarda cerca de una hora (20 confirmaciones de BCN).

walletd.exe y bcn-escrow.exe: Bytecoin 3.5.1 (https://github.com/bcndev/bytecoin, LGPL-3.0) con los parches de
source-patches. Los textos de las licencias están en licenses. Código: https://github.com/bytecoinBCN-community/bcn-p2p
