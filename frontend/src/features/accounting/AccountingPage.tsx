import { useEffect, useState } from "react";
import type { Reconciliation, RunAction } from "../../domain/types";
import { formatVnd, WEI_PER_VND } from "../../domain/money";
import { getReconciliation } from "../../services/accounting";
import { errorMessage } from "../../wallet";
import WithdrawalQueue from "./WithdrawalQueue";
import BankTransactionQueue from "./BankTransactionQueue";

const display = (vnd: number) => formatVnd(BigInt(vnd) * WEI_PER_VND);

// Real money in and out of the platform's bank account. canAct is true for the Accountant; the Admin gets the same view read-only.
export default function AccountingPage({ token, busy, run, revision, canAct }: { token: string; busy: boolean; run: RunAction; revision: number; canAct: boolean }) {
  return <>
    <ReconciliationSummary token={token} revision={revision} />
    <WithdrawalQueue token={token} busy={busy} run={run} revision={revision} canAct={canAct} />
    <BankTransactionQueue token={token} busy={busy} run={run} revision={revision} canAct={canAct} />
  </>;
}

function ReconciliationSummary({ token, revision }: { token: string; revision: number }) {
  const [value, setValue] = useState<Reconciliation | null>(null);
  const [error, setError] = useState("");
  useEffect(() => {
    const controller = new AbortController();
    getReconciliation(token, controller.signal).then(next => { setValue(next); setError(""); })
      .catch(failure => { if (!controller.signal.aborted) setError(errorMessage(failure)); });
    return () => controller.abort();
  }, [token, revision]);
  return <section className="panel reconciliation" aria-label="Đối soát">
    <div className="section-heading"><div><p className="page-eyebrow">ĐỐI SOÁT</p><h2>Tiền ngân hàng và số dư người dùng</h2>
      <p className="muted">Tiền nền tảng đang giữ trong ngân hàng phải bằng số đang nợ người dùng, sau khi trừ các khoản giải thích được bên dưới.</p></div></div>
    {error && <p role="alert" className="banner">{error}</p>}
    {value && <div className="reconciliation-grid">
      <dl><dt>Tiền vào qua ngân hàng</dt><dd>{display(value.bankIn)}</dd>
        <dt>trong đó bán ETH cho ví MetaMask</dt><dd>{display(value.bankInToWallets)}</dd>
        <dt>Đã chuyển trả người rút</dt><dd>{display(value.withdrawalsPaid)}</dd>
        <dt>Mua ETH của ví MetaMask (ngoài bảng)</dt><dd>{display(value.withdrawalsToWallets)}</dd>
        <dt>Đang giữ cho người dùng sổ cái</dt><dd><strong>{display(value.bankHeld)}</strong></dd></dl>
      <dl><dt>Số dư khả dụng</dt><dd>{display(value.ledgerBalances)}</dd>
        <dt>Đang ký quỹ trong đơn</dt><dd>{display(value.lockedInOrders)}</dd>
        <dt>Yêu cầu rút đang chờ</dt><dd>{display(value.withdrawalsPending)}</dd>
        <dt>Tổng nợ người dùng</dt><dd><strong>{display(value.owed)}</strong></dd>
        <dt>ETH Kế toán đã mua (của nền tảng)</dt><dd>{display(value.accountantHolds)}</dd></dl>
      <dl><dt>Chênh lệch</dt><dd>{display(value.gap)}</dd>
        <dt>Ghi có không qua ngân hàng (Admin, giả lập)</dt><dd>{display(value.nonBankCredits)}</dd>
        <dt>Rời sổ cái qua đơn (phí, trả ví MetaMask)</dt><dd>{display(value.leftThroughOrders)}</dd>
        <dt>Chưa giải thích được</dt><dd data-testid="reconciliation-unexplained" className={value.unexplained === 0 ? "ledger-in" : "ledger-out"}><strong>{display(value.unexplained)}</strong></dd></dl>
    </div>}
    {value && value.bankUnresolved > 0 && <p className="banner" role="status">Còn {display(value.bankUnresolved)} tiền về chưa khớp yêu cầu nạp, chưa tính vào bảng trên.</p>}
  </section>;
}
