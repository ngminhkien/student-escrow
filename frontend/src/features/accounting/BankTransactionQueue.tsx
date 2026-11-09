import { useEffect, useState } from "react";
import type { FormEvent } from "react";
import { listBankTransactions, resolveBankTransaction } from "../../services/accounting";
import { errorMessage } from "../../wallet";
import { formatDate } from "../../shared/format";
import type { BankTransaction, BankTransactionStatus, RunAction } from "../../domain/types";

const labels: Record<BankTransactionStatus, string> = { Matched: "Đã khớp", Unmatched: "Chờ đối soát", Ignored: "Bỏ qua", Resolved: "Đã xử lý" };
const vnd = (amount: number) => `${amount.toLocaleString("vi-VN")} ₫`;

// Money SePay reported that could not be tied to an open deposit request: a wrong code, a wrong amount or a late transfer.
// It reached the bank account, so the Accountant either credits it to the right account or records how it was returned.
// The Admin sees the same list without the actions.
export default function BankTransactionQueue({ token, busy, run, revision, canAct }: { token: string; busy: boolean; run: RunAction; revision: number; canAct: boolean }) {
  const [rows, setRows] = useState<BankTransaction[] | null>(null);
  const [all, setAll] = useState(false);
  const [error, setError] = useState("");
  const [open, setOpen] = useState<string | null>(null);
  const [tick, setTick] = useState(0);
  useEffect(() => {
    const controller = new AbortController();
    listBankTransactions(token, all ? null : "Unmatched", controller.signal).then(value => { setRows(value); setError(""); })
      .catch(failure => { if (!controller.signal.aborted) setError(errorMessage(failure)); });
    return () => controller.abort();
  }, [token, revision, all, tick]);
  function resolve(event: FormEvent<HTMLFormElement>, row: BankTransaction) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const action = String(form.get("action")) as "credit" | "dismiss";
    const email = String(form.get("email") ?? "").trim();
    const note = String(form.get("note") ?? "").trim();
    void run(action === "credit" ? "Ghi có giao dịch ngân hàng" : "Đóng giao dịch ngân hàng", async () => {
      await resolveBankTransaction(token, row.id, { action, email: action === "credit" ? email : undefined, note });
      setOpen(null); setTick(value => value + 1);
    });
  }
  return <section className="panel admin-bank" aria-label="Đối soát chuyển khoản">
    <div className="section-heading"><div><p className="page-eyebrow">ĐỐI SOÁT CHUYỂN KHOẢN</p><h2>Tiền về chưa khớp yêu cầu</h2>
      <p className="muted">Chuyển khoản SePay báo về nhưng sai mã, sai số tiền hoặc quá hạn. {canAct ? "Ghi có cho đúng tài khoản, hoặc đóng lại sau khi đã hoàn tiền qua ngân hàng." : "Kế toán xử lý các giao dịch này; Admin chỉ xem."}</p></div>
      <label className="inline-check"><input type="checkbox" checked={all} onChange={event => setAll(event.target.checked)} /> Hiện tất cả</label></div>
    {error && <p role="alert" className="banner">{error}</p>}
    {rows && !rows.length && <p className="muted">{all ? "Chưa có giao dịch ngân hàng nào." : "Không có giao dịch nào chờ đối soát."}</p>}
    {!!rows?.length && <div className="order-list"><table className="ledger-table"><thead><tr><th>Thời gian</th><th>Số tiền</th><th>Nội dung</th><th>Trạng thái</th><th></th></tr></thead><tbody>{rows.map(row => <tr key={row.id}>
      <td data-label="Thời gian">{formatDate(row.receivedAt)}<div className="small muted mono">SePay #{row.sepayId}</div></td>
      <td data-label="Số tiền" className="amount">{row.transferType === "in" ? "+" : "−"}{vnd(row.amount)}</td>
      <td data-label="Nội dung" className="small">{row.content || "—"}{row.code && <div className="mono">{row.code}</div>}</td>
      <td data-label="Trạng thái">{labels[row.status]}{row.reason && row.status !== "Matched" && <div className="small muted">{row.reason}</div>}{row.note && <div className="small">Ghi chú: {row.note}</div>}</td>
      <td data-label="">{canAct && row.status === "Unmatched" && (open === row.id
        ? <form className="bank-resolve" onSubmit={event => resolve(event, row)} aria-label={`Xử lý giao dịch SePay ${row.sepayId}`}>
            <label><input type="radio" name="action" value="credit" defaultChecked /> Ghi có {vnd(row.amount)} cho</label>
            <input name="email" type="email" placeholder="email tài khoản" aria-label="Email tài khoản nhận" />
            <label><input type="radio" name="action" value="dismiss" /> Đã xử lý ngoài app</label>
            <input name="note" required maxLength={500} placeholder="Ghi chú (bắt buộc)" aria-label="Ghi chú xử lý" />
            <div className="mock-gateway-actions"><button disabled={busy}>Xác nhận</button><button type="button" className="secondary" onClick={() => setOpen(null)}>Đóng</button></div>
          </form>
        : <button className="secondary compact-button" disabled={busy} onClick={() => setOpen(row.id)}>Xử lý</button>)}</td>
    </tr>)}</tbody></table></div>}
  </section>;
}
