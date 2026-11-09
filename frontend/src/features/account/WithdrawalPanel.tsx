import { useEffect, useRef, useState } from "react";
import type { FormEvent } from "react";
import type { RunAction, Withdrawal, WithdrawalStatus } from "../../domain/types";
import { formatVnd, parseWalletWithdrawalVnd, parseWithdrawalVnd, sellableVnd, WALLET_WITHDRAWAL_STEP_VND, WEI_PER_VND, WITHDRAWAL_MAX_VND, WITHDRAWAL_MIN_VND } from "../../domain/money";
import { states } from "../../domain/rules";
import { cancelWithdrawal, createWithdrawal, listWithdrawals } from "../../services/accounting";
import { formatDate } from "../../shared/format";
import { errorMessage, rpc } from "../../wallet";
import StandardTermsPanel, { useStandardTerms } from "../orders/StandardTermsPanel";
import WalletWithdrawalSteps from "./WalletWithdrawalSteps";

export const withdrawalLabels: Record<WithdrawalStatus, string> = { Pending: "Chờ chuyển khoản", Paid: "Đã chuyển", Rejected: "Bị từ chối", Cancelled: "Đã hủy" };
const display = (vnd: number) => formatVnd(BigInt(vnd) * WEI_PER_VND);
// Common Vietnamese banks, offered as suggestions. Any name is accepted.
const BANKS = ["MB Bank", "Vietcombank", "VietinBank", "BIDV", "Agribank", "Techcombank", "ACB", "VPBank", "TPBank", "Sacombank", "VIB", "HDBank"];
// A MetaMask row still has a step for someone while its order is not settled.
const active = (row: Withdrawal) => !!row.draftId && row.status !== "Cancelled" && !["Cancelled", "Refunded", "Completed", "Resolved"].includes(row.chainState ?? "");

// Custodial balances: the amount leaves the balance as soon as the request is sent, and comes back if the Accountant rejects it
// or the user cancels while it is still pending.
// MetaMask (walletAddress set): the request is an escrow order selling ETH to the Accountant; WalletWithdrawalSteps walks through it.
export default function WithdrawalPanel({ token, busy, run, revision, walletAddress = null, canSign = false }: {
  token: string; busy: boolean; run: RunAction; revision: number; walletAddress?: string | null; canSign?: boolean;
}) {
  const [rows, setRows] = useState<Withdrawal[] | null>(null);
  const [loadError, setLoadError] = useState("");
  const [error, setError] = useState("");
  const [result, setResult] = useState("");
  const [tick, setTick] = useState(0);
  const [balanceWei, setBalanceWei] = useState<bigint | null>(null);
  const [agreed, setAgreed] = useState(false);
  const metaMask = !!walletAddress;
  const terms = useStandardTerms(token);
  // Kept across retries of the same form, so a lost response cannot debit twice.
  const reference = useRef(crypto.randomUUID());
  useEffect(() => {
    const controller = new AbortController();
    listWithdrawals(token, controller.signal).then(value => { setRows(value); setLoadError(""); })
      .catch(failure => { if (!controller.signal.aborted) setLoadError(errorMessage(failure)); });
    return () => controller.abort();
  }, [token, revision, tick]);
  useEffect(() => {
    if (!walletAddress) return;
    let stop = false;
    rpc.getBalance(walletAddress).then(value => { if (!stop) setBalanceWei(value); }).catch(() => { if (!stop) setBalanceWei(null); });
    return () => { stop = true; };
  }, [walletAddress, revision, tick]);
  // The chain moves on without this page: the worker syncs, the Accountant pays, deadlines pass.
  const waiting = !!rows?.length && rows.some(active);
  useEffect(() => {
    if (!waiting) return;
    const timer = setInterval(() => setTick(value => value + 1), 5000);
    return () => clearInterval(timer);
  }, [waiting]);
  const attempt = (label: string, action: () => Promise<void>) => {
    setError(""); setResult("");
    return run(label, async () => {
      try { await action(); }
      catch (failure) { setError(errorMessage(failure)); throw failure; }
    }, { inlineError: true });
  };
  const replace = (next: Withdrawal) => setRows(previous => [next, ...(previous ?? []).filter(item => item.id !== next.id)]);
  const maximum = balanceWei === null ? null : sellableVnd(balanceWei);
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = event.currentTarget;
    const data = new FormData(form);
    void attempt("Tạo yêu cầu rút", async () => {
      const amount = String(data.get("amount") ?? "");
      const amountVnd = metaMask ? parseWalletWithdrawalVnd(amount) : parseWithdrawalVnd(amount);
      if (metaMask) {
        if (!agreed || !terms.terms) throw new Error("Bạn cần đọc và đồng ý với điều khoản giao dịch trước khi bán ETH.");
        if (maximum !== null && amountVnd > maximum) throw new Error(`Ví chỉ bán được tối đa ${display(maximum)}, phần còn lại giữ để trả phí gas.`);
      }
      const created = await createWithdrawal(token, {
        amountVnd, reference: reference.current,
        bankName: String(data.get("bankName") ?? "").trim(), accountNumber: String(data.get("accountNumber") ?? "").trim(),
        accountName: String(data.get("accountName") ?? "").trim(), ...(metaMask ? { acceptedTermsVersion: terms.terms!.version } : {})
      });
      replace(created); form.reset(); setAgreed(false); reference.current = crypto.randomUUID();
      setResult(metaMask ? `Đã tạo yêu cầu bán ETH lấy ${display(created.amountVnd)}. Làm tiếp các bước ký trong MetaMask ở lịch sử bên dưới.`
        : `Đã trừ ${display(created.amountVnd)} khỏi số dư. Kế toán sẽ chuyển khoản và cập nhật trạng thái.`);
    });
  }
  const cancel = (row: Withdrawal) => void attempt("Hủy yêu cầu rút", async () => {
    replace(await cancelWithdrawal(token, row.id));
    setResult(`Đã hủy yêu cầu rút. ${display(row.amountVnd)} đã về lại số dư.`);
  });
  const minutes = 15;
  return <section className="panel withdrawal-panel" aria-label="Rút tiền"><h2>Rút tiền về ngân hàng</h2>
    {metaMask && <p className="muted">Ví MetaMask rút bằng cách bán ETH cho nền tảng qua một đơn ký quỹ: bạn khóa ETH vào hợp đồng, Kế toán chuyển VND
      trong {minutes} phút, rồi bạn xác nhận đã nhận tiền để ETH chuyển cho nền tảng. Kế toán không chuyển đúng hạn thì bạn lấy lại ETH.
      Bạn ký 3 lần và tự trả phí gas.</p>}
    <form className="withdrawal-form" onSubmit={submit} onChange={() => { reference.current = crypto.randomUUID(); }}>
      <label>Số tiền (VND)<input name="amount" inputMode="numeric" autoComplete="off" required placeholder="100.000" /></label>
      <label>Ngân hàng<input name="bankName" list="withdrawal-banks" required minLength={2} maxLength={100} autoComplete="off" /></label>
      <datalist id="withdrawal-banks">{BANKS.map(bank => <option key={bank} value={bank} />)}</datalist>
      <label>Số tài khoản<input name="accountNumber" inputMode="numeric" required pattern="[0-9]{6,20}" title="6 đến 20 chữ số" autoComplete="off" /></label>
      <label>Tên chủ tài khoản<input name="accountName" required minLength={2} maxLength={100} autoComplete="off" placeholder="NGUYEN VAN A" /></label>
      <p className="small muted">{metaMask
        ? <>Mỗi lần bán từ {display(WITHDRAWAL_MIN_VND)} đến {display(WITHDRAWAL_MAX_VND)}, theo bội số {display(WALLET_WITHDRAWAL_STEP_VND)}.
            {maximum !== null && <> Ví bán được tối đa <strong data-testid="wallet-sellable">{display(maximum)}</strong>; phần còn lại giữ để trả gas.</>}</>
        : <>Mỗi lần rút từ {display(WITHDRAWAL_MIN_VND)} đến {display(WITHDRAWAL_MAX_VND)}. Số tiền bị trừ ngay khi gửi yêu cầu; nếu bị từ chối hoặc bạn hủy khi còn chờ, tiền về lại số dư.</>}</p>
      {metaMask && <details className="applied-terms"><summary>Điều khoản giao dịch</summary><StandardTermsPanel {...terms} /></details>}
      {metaMask && <label className="checkbox"><input type="checkbox" checked={agreed} disabled={!terms.terms} onChange={event => setAgreed(event.target.checked)} />Tôi đồng ý bán ETH theo điều khoản giao dịch và tỷ giá cố định.</label>}
      <button disabled={busy || (metaMask && !agreed)}>{metaMask ? "Tạo yêu cầu bán ETH" : "Gửi yêu cầu rút"}</button>
    </form>
    {error && <p className="banner" role="alert">{error}</p>}
    {result && <p className="deposit-result" role="status">{result}</p>}
    {loadError && <p className="banner" role="alert">Chưa tải được lịch sử rút: {loadError}</p>}
    {!!rows?.length && <div className="deposit-history"><h3>Yêu cầu rút gần đây</h3><div className="order-list"><table className="ledger-table"><thead><tr><th>Thời gian</th><th>Số tiền</th><th>Tài khoản nhận</th><th>Trạng thái</th><th></th></tr></thead><tbody>{rows.map(row => <tr key={row.id}>
      <td data-label="Thời gian">{formatDate(row.createdAt)}</td>
      <td data-label="Số tiền" className="amount">{display(row.amountVnd)}</td>
      <td data-label="Tài khoản nhận" className="small">{row.bankName} · <span className="mono">{row.accountNumber}</span><div>{row.accountName}</div></td>
      <td data-label="Trạng thái">{withdrawalLabels[row.status]}{row.chainState && <div className="small muted">Đơn bán ETH: {states[row.chainState]}</div>}{row.bankReference && <div className="small mono">Mã GD: {row.bankReference}</div>}{row.reason && <div className="small muted">{row.reason}</div>}
        {row.draftId && walletAddress && <WalletWithdrawalSteps token={token} row={row} account={walletAddress} canSign={canSign} busy={busy} run={run} onChanged={() => setTick(value => value + 1)} />}</td>
      <td data-label="">{!row.draftId && row.status === "Pending" && <button className="secondary compact-button" disabled={busy} onClick={() => cancel(row)}>Hủy</button>}</td>
    </tr>)}</tbody></table></div></div>}
  </section>;
}
