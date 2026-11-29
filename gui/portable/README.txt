BCN P2P - TEST PREVIEW (testnet only)

English
1. Unpack the folder anywhere you can write to, and run BCNP2P.exe (Windows 10/11 x64).
   The file is not signed, so Windows warns about an unknown publisher. Check the archive against SHA256SUMS.txt first.
2. Settings -> Get test BCN. The coins can be spent in about 10 minutes.
3. Create an offer or take one. Do NOT send real coins: in this test, "paid" is confirmed with any text as the transaction hash.
- Testnet coins have no value. The escrow scheme has not been reviewed by an independent cryptographer. Do not use mainnet.
- Both sides must keep the app open. A block takes about 2 minutes; a deposit needs about 10 minutes of confirmations.
- Disputes are decided by a person, so an answer can take time.
- The app connects to p2p-test.bytecoin.community, and to HitBTC and CoinGecko for the rate (Settings -> BCN rate turns this off).
- Keys, trades and the test wallet are in the "data" folder; its secrets are not encrypted. Do not share it.
- The test stand may be reset at any time.

Українська
1. Розпакуйте теку туди, де можна записувати файли, і запустіть BCNP2P.exe (Windows 10/11 x64).
   Файл не підписано, тому Windows попередить про невідомого видавця. Спершу звірте архів із SHA256SUMS.txt.
2. Налаштування -> Отримати тестові BCN. Монети доступні приблизно за 10 хвилин.
3. Створіть оголошення або прийміть чуже. НЕ надсилайте справжніх монет: у цьому тесті оплату підтверджують будь-яким текстом замість хешу транзакції.
- Тестові монети нічого не варті. Схему ескроу не перевіряв незалежний криптограф. Не вмикайте основну мережу.
- Застосунок має бути відкритий в обох сторін. Блок виходить приблизно за 2 хвилини, депозит підтверджується близько 10 хвилин.
- Спори вирішує людина, відповідь може затриматись.
- Застосунок з'єднується з p2p-test.bytecoin.community, а для курсу - з HitBTC і CoinGecko (вимикається: Налаштування -> Курс BCN).
- Ключі, угоди й тестовий гаманець лежать у теці "data", секрети там не зашифровано. Не передавайте її нікому.
- Тестовий стенд можуть будь-коли почати з нуля.

walletd.exe and bcn-escrow.exe: Bytecoin 3.5.1 (https://github.com/bcndev/bytecoin, LGPL-3.0) with the patches in source-patches.
Licence texts are in licenses.
