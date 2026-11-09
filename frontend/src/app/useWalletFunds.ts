import { useEffect, useState } from "react";
import { formatEther, formatUnits } from "ethers";
import { rpc } from "../infrastructure/wallet/useWallet";
import { pollWhileVisible } from "../shared/pollWhileVisible";

export function useWalletFunds(account: string, enabled: boolean, revision: number) {
  const [value, setValue] = useState<{ account: string; balance: string; gasPrice: string; error: string } | null>(null);
  useEffect(() => {
    if (!account || !enabled) return;
    let active = true;
    async function refresh() {
      try {
        const [balance, gasPrice] = await Promise.all([rpc.getBalance(account, "pending"), rpc.send("eth_gasPrice", [])]);
        if (active) setValue({ account, balance: formatEther(balance), gasPrice: formatUnits(BigInt(gasPrice), "gwei"), error: "" });
      } catch {
        if (active) setValue({ account, balance: "—", gasPrice: "—", error: "Chưa đọc được số dư và giá gas. Kiểm tra kết nối mạng local." });
      }
    }
    const stop = pollWhileVisible(refresh, 15000);
    return () => { active = false; stop(); };
  }, [account, enabled, revision]);
  return enabled && value?.account === account ? value : null;
}
