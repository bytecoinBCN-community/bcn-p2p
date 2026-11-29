import sys
sys.path.insert(0, sys.argv[1])
from basicswap.chainparams import Coins, chainparams, scriptless_coins
print(Coins.BCN, chainparams[Coins.BCN]["ticker"], "scriptless:", Coins.BCN in scriptless_coins)
from basicswap.interface.bcn.bcn import BCNInterface
print("import BCNInterface OK", BCNInterface.coin_type())
