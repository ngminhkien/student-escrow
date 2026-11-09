import { useEffect, useRef, useState } from "react";
import type { FormEvent } from "react";
import type { BankPayment, Deposit, DepositStatus, RunAction } from "../../domain/types";
import { DEPOSIT_MAX_VND, DEPOSIT_MIN_VND, formatEthAmount, formatVnd, parseDepositVnd, WEI_PER_VND } from "../../domain/money";
import { cancelDeposit, createDeposit, listDeposits, payMockDeposit, retryDepositPayout } from "../../services/account";
import { formatDate } from "../../shared/format";
import { errorMessage } from "../../wallet";
import { Copyable } from "../../shared/ui/CopyButton";
import { TxHash } from "../chain/ReceiptLink";

const PRESETS = [10_000, 50_000, 100_000, 500_000];
const POLL_MS = 3000;
const isBank = (deposit: Deposit) => deposit.gateway === "sepay" || deposit.gateway === "sepay-manual";
const statusLabels: Record<DepositStatus, string> = { Pending: "Đang chờ", Succeeded: "Thành công", Failed: "Thất bại", Cancelled: "Đã hủy", Expired: "Hết hạn" };
const display = (vnd: number) => formatVnd(BigInt(vnd) * WEI_PER_VND);
const code = (deposit: Deposit) => deposit.id.slice(0, 8).toUpperCase();
const QUEUED_MESSAGE = "Đã nhận thanh toán nhưng chưa gửi được ETH vào ví. Bấm Gửi lại ETH khi blockchain sẵn sàng.";
const LEDGER_QUEUED_MESSAGE = "Đã cộng vào số dư nhưng ETH chưa được ghi lên chain. Bấm Gửi lại ETH khi blockchain sẵn sàng.";
const UNKNOWN_MESSAGE = "Đã nhận thanh toán nhưng chưa rõ ETH đã đến ví chưa. Hệ thống không tự gửi lại để tránh trả hai lần. Hãy kiểm tra số dư ví và liên hệ hỗ trợ nếu chưa nhận được.";
const statusText = (deposit: Deposit, selfHeld: boolean) => deposit.payoutStatus === "Sent" ? selfHeld ? "Đã gửi vào ví" : statusLabels[deposit.status] : deposit.payoutStatus === "Queued" ? "Chờ gửi ETH" : deposit.payoutStatus === "Sending" ? "Cần kiểm tra" : statusLabels[deposit.status];

// walletAddress is set for a self-held wallet, which has only the ETH it receives. A custodial wallet also has a ledger balance.
export default function DepositPanel({ token, busy, run, revision, walletAddress = null }: { token: string; busy: boolean; run: RunAction; revision: number; walletAddress?: string | null }) {
  const [amount, setAmount] = useState("");
  const [deposits, setDeposits] = useState<Deposit[] | null>(null);
  const [loadError, setLoadError] = useState("");
  const [error, setError] = useState("");
  const [result, setResult] = useState("");
  // Kept across retries so a lost response cannot open a second request; a different amount is a different request.
  const reference = useRef(crypto.randomUUID());
  useEffect(() => {
    const controller = new AbortController();
    listDeposits(token, controller.signal).then(value => { setDeposits(value); setLoadError(""); })
      .catch(failure => { if (!controller.signal.aborted) setLoadError(errorMessage(failure)); });
    return () => controller.abort();
  }, [token, revision]);
  const active = deposits?.find(item => item.status === "Pending");
  // A bank deposit's ETH is sent by the server on its own, so only the simulator needs a retry button.
  const unsent = deposits?.find(item => item.payoutStatus === "Queued" && item.gateway === "mock");
  // Bank money arrives outside the app: watch the request until the transfer is seen and the ETH has left.
  const watching = deposits?.some(item => isBank(item) && (item.status === "Pending" || item.payoutStatus === "Queued"));
  const watched = useRef<string | null>(null);
  const pendingBank = active && isBank(active) ? active.id : null;
  useEffect(() => {
    if (pendingBank) watched.current = pendingBank;
  }, [pendingBank]);
  useEffect(() => {
    if (!watching) return;
    const controller = new AbortController();
    const timer = window.setInterval(() => {
      if (document.hidden) return;
      listDeposits(token, controller.signal).then(next => {
        const id = watched.current;
        const done = id ? next.find(item => item.id === id) : undefined;
        if (done && done.status !== "Pending" && done.payoutStatus !== "Queued") {
          watched.current = null;
          if (done.status === "Succeeded") reportPayout(done);
          else if (done.status === "Expired") setResult(`Yêu cầu nạp đã hết hạn. ${unchanged} Nếu bạn đã chuyển khoản, Kế toán sẽ đối soát và ghi có thủ công.`);
        }
        setDeposits(next);
      }).catch(() => undefined);
    }, POLL_MS);
    return () => { controller.abort(); window.clearInterval(timer); };
  }, [watching, token]);
  const unchanged = walletAddress ? "Ví của bạn không thay đổi." : "Số dư không thay đổi.";
  const attempt = (label: string, action: () => Promise<void>) => {
    setError(""); setResult("");
    return run(label, async () => {
      try { await action(); }
      catch (failure) { setError(errorMessage(failure)); throw failure; }
    }, { inlineError: true });
  };
  const replace = (next: Deposit) => setDeposits(previous => [next, ...(previous ?? []).filter(item => item.id !== next.id)]);
  function changeAmount(value: string) {
    setAmount(value); setError(""); reference.current = crypto.randomUUID();
  }
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    void attempt("Tạo yêu cầu nạp", async () => {
      const created = await createDeposit(token, { amountVnd: parseDepositVnd(amount), reference: reference.current });
      replace(created); setAmount(""); reference.current = crypto.randomUUID();
      if (isBank(created)) watched.current = created.id;
    });
  }
  const pay = (deposit: Deposit, outcome: "Succeeded" | "Failed") => void attempt("Thanh toán giả lập", async () => {
    const paid = await payMockDeposit(token, deposit.id, outcome);
    replace(paid);
    if (paid.status !== "Succeeded") setResult(`Thanh toán thất bại. ${unchanged}`);
    else reportPayout(paid);
  });
  const reportPayout = (deposit: Deposit) => {
    if (deposit.payoutStatus === "Queued") setError(walletAddress ? QUEUED_MESSAGE : LEDGER_QUEUED_MESSAGE);
    else if (deposit.payoutStatus === "Sending") setError(UNKNOWN_MESSAGE);
    else {
      const hash = deposit.payoutTransactionHash ? ` Mã giao dịch: ${deposit.payoutTransactionHash}` : "";
      setResult(walletAddress ? `Đã gửi ${formatEthAmount(deposit.amountWei)} vào ví của bạn.${hash}` : `Đã nạp ${display(deposit.amountVnd)} vào số dư.${hash}`);
    }
  };
  const retry = (deposit: Deposit) => void attempt("Gửi lại ETH", async () => {
    const next = await retryDepositPayout(token, deposit.id);
    replace(next); reportPayout(next);
  });
  const cancel = (deposit: Deposit) => void attempt("Hủy yêu cầu nạp", async () => {
    replace(await cancelDeposit(token, deposit.id));
    setResult(`Đã hủy yêu cầu nạp. ${unchanged}`);
  });

  return <section className="panel deposit-panel" aria-label="Nạp tiền"><h2>Nạp tiền</h2>
    {active?.payment ? <BankTransfer deposit={active} payment={active.payment} busy={busy} selfHeld={!!walletAddress} onCancel={() => cancel(active)} />
    : active && isBank(active) ? <p className="banner" role="alert">Yêu cầu {code(active)} đang chờ chuyển khoản nhưng máy chủ đã tắt SePay. Liên hệ Kế toán trước khi chuyển tiền.</p>
    : deposits?.some(item => isBank(item) && item.payoutStatus === "Queued") ? <p className="deposit-result" role="status">Đã nhận chuyển khoản, đang gửi ETH…</p>
    : active ? <div className="mock-gateway" role="group" aria-label="Cổng thanh toán giả lập">
      <p className="mock-gateway-badge">Cổng thanh toán giả lập</p>
      <p className="small muted">Bản demo: không có tiền thật nào được chuyển. Bạn tự chọn kết quả thanh toán.</p>
      <dl><dt>Mã yêu cầu</dt><dd className="mono">{code(active)}</dd><dt>Số tiền</dt><dd data-testid="deposit-amount"><strong>{display(active.amountVnd)}</strong></dd>{walletAddress && active.payoutAddress && <><dt>ETH nhận được</dt><dd>{formatEthAmount(active.amountWei)}</dd><dt>Ví nhận</dt><dd><Copyable value={active.payoutAddress} label="ví nhận" /></dd></>}<dt>Hết hạn lúc</dt><dd>{formatDate(active.expiresAt)}</dd></dl>
      <div className="mock-gateway-actions">
        <button type="button" disabled={busy} onClick={() => pay(active, "Succeeded")}>Thanh toán thành công</button>
        <button type="button" className="secondary" disabled={busy} onClick={() => pay(active, "Failed")}>Thanh toán thất bại</button>
        <button type="button" className="secondary" disabled={busy} onClick={() => cancel(active)}>Hủy yêu cầu</button>
      </div>
    </div> : <form className="deposit-form" onSubmit={submit}>
      <label>Số tiền (VND)<input name="depositAmount" inputMode="numeric" autoComplete="off" required value={amount} onChange={event => changeAmount(event.target.value)} placeholder="100.000" /></label>
      <div className="deposit-presets" role="group" aria-label="Chọn nhanh số tiền">{PRESETS.map(value => <button key={value} type="button" className="secondary" disabled={busy} onClick={() => changeAmount(String(value))}>{display(value)}</button>)}</div>
      <p className="small muted">Mỗi lần nạp từ {display(DEPOSIT_MIN_VND)} đến {display(DEPOSIT_MAX_VND)}. Yêu cầu có hiệu lực 15 phút.</p>
      {walletAddress && <p className="small muted">ETH được gửi thẳng vào ví <Copyable value={walletAddress} label="ví của bạn" /> theo tỷ giá cố định, không qua sổ cái. Bạn trả phí gas từ số ETH này, nên hãy nạp dư một ít.</p>}
      <button disabled={busy || !amount.trim()}>Tiếp tục</button>
    </form>}
    {unsent && !active && <button type="button" className="secondary" disabled={busy} onClick={() => retry(unsent)}>Gửi lại ETH</button>}
    {error && <p className="banner" role="alert">{error}</p>}
    {result && <p className="deposit-result" role="status">{result}</p>}
    {loadError && <p className="banner" role="alert">Chưa tải được lịch sử nạp: {loadError}</p>}
    {!!deposits?.length && <div className="deposit-history"><h3>Yêu cầu gần đây</h3><div className="order-list"><table className="ledger-table"><thead><tr><th>Thời gian</th><th>Mã</th><th>Số tiền</th><th>Trạng thái</th></tr></thead><tbody>{deposits.map(item => <tr key={item.id}>
      <td data-label="Thời gian">{formatDate(item.createdAt)}</td><td data-label="Mã" className="mono small">{code(item)}</td>
      <td data-label="Số tiền" className="amount">{display(item.amountVnd)}</td><td data-label="Trạng thái">{statusText(item, !!walletAddress)}{item.payoutTransactionHash && <div className="small"><TxHash hash={item.payoutTransactionHash} /></div>}</td>
    </tr>)}</tbody></table></div></div>}
  </section>;
}

function remaining(expiresAt: string, now: number) {
  const seconds = Math.max(0, Math.floor((Date.parse(expiresAt) - now) / 1000));
  return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, "0")}`;
}

// Real money: the user transfers from their own bank app, and SePay tells the server when it arrives.
function BankTransfer({ deposit, payment, busy, selfHeld, onCancel }: { deposit: Deposit; payment: BankPayment; busy: boolean; selfHeld: boolean; onCancel: () => void }) {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => { const timer = window.setInterval(() => setNow(Date.now()), 1000); return () => window.clearInterval(timer); }, []);
  const left = remaining(deposit.expiresAt, now);
  return <div className="bank-transfer" role="group" aria-label="Chuyển khoản ngân hàng">
    <img className="bank-qr" src={payment.qrUrl} width={240} height={240} alt={`Mã QR chuyển ${display(deposit.amountVnd)} với nội dung ${payment.code}`} />
    <div className="bank-transfer-info">
      <p className="mock-gateway-badge">Chuyển khoản ngân hàng</p>
      <p className="small muted">Quét mã QR bằng app ngân hàng, hoặc chuyển tay với đúng số tiền và nội dung bên dưới. Số dư được cộng tự động khi ngân hàng báo tiền về.</p>
      <dl>
        <dt>Ngân hàng</dt><dd>{payment.bankName || "—"}</dd>
        <dt>Số tài khoản</dt><dd><Copyable value={payment.accountNumber} label="số tài khoản" /></dd>
        <dt>Chủ tài khoản</dt><dd>{payment.accountName}</dd>
        <dt>Số tiền</dt><dd data-testid="deposit-amount"><strong>{display(deposit.amountVnd)}</strong></dd>
        <dt>Nội dung</dt><dd data-testid="deposit-code"><Copyable value={payment.code} label="nội dung chuyển khoản" /></dd>
        {selfHeld && <><dt>ETH nhận được</dt><dd>{formatEthAmount(deposit.amountWei)}</dd></>}
        <dt>Còn lại</dt><dd className="mono" aria-live="off">{left}</dd>
      </dl>
      <p className="small">Nhập <strong>đúng nội dung {payment.code}</strong> và <strong>đúng số tiền</strong>. Chuyển sai sẽ không được cộng tự động mà phải chờ Kế toán đối soát.</p>
      <p className="small muted" role="status">Đang chờ tiền về…</p>
      <div className="mock-gateway-actions"><button type="button" className="secondary" disabled={busy} onClick={onCancel}>Hủy yêu cầu</button></div>
    </div>
  </div>;
}
