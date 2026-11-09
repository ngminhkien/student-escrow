import type { LinkedWallet, RunAction, Session, WalletAccount } from "../../domain/types";
import { formatEthAmount, formatVnd, VND_PER_ETH, WEI_PER_VND } from "../../domain/money";
import { sameAddress } from "../../domain/rules";
import { Icon } from "../../shared/ui/Icon";
import DepositPanel from "./DepositPanel";
import WithdrawalPanel from "./WithdrawalPanel";
import WalletLedger from "./WalletLedger";

// Ví: balance, deposits, withdrawals and history, split from Tài khoản (plan 4.4).
export default function WalletPage({ session, linked, ledger, account, canSign, busy, run, revision, goToAccount }: {
  session: Session; linked: LinkedWallet | null; ledger?: WalletAccount | null; account: string; canSign: boolean;
  busy: boolean; run: RunAction; revision: number; goToAccount: () => void;
}) {
  if (!linked) return <p role="status">Đang tải ví…</p>;
  if (!linked.linked || !linked.address) return <section className="panel" aria-label="Ví"><div className="empty-state"><Icon name="wallet" size={28} /><h3>Chưa liên kết ví</h3>
    <p className="muted">Liên kết ví ở trang Tài khoản trước khi nạp hoặc rút.</p><button onClick={goToAccount}>Đến trang Tài khoản</button></div></section>;
  const ready = linked.custodial ? !!ledger : true;
  return <div className="wallet-page">
    {linked.custodial && ledger && <section className="panel wallet-balance" aria-label="Số dư ví">
      <dl><dt>Số dư khả dụng</dt><dd data-testid="ledger-balance"><strong>{formatVnd(ledger.balanceWei)}</strong> <span className="muted">{formatEthAmount(ledger.balanceWei)}</span></dd>
        <dt>Đang ký quỹ</dt><dd>{formatVnd(ledger.lockedWei)}</dd><dt>Tỷ giá cố định</dt><dd>1 ETH = {formatVnd(VND_PER_ETH * WEI_PER_VND)}</dd></dl>
    </section>}
    {ready && <DepositPanel token={session.accessToken} busy={busy} run={run} revision={revision} walletAddress={linked.custodial ? null : linked.address} />}
    {ready && <WithdrawalPanel token={session.accessToken} busy={busy} run={run} revision={revision} walletAddress={linked.custodial ? null : linked.address} canSign={canSign && sameAddress(account, linked.address)} />}
    {linked.custodial && ledger && <WalletLedger account={ledger} />}
  </div>;
}
