import { useEffect, useState } from "react";
import type { FormEvent } from "react";
import type { RunAction, Withdrawal } from "../../domain/types";
import { formatVnd, WEI_PER_VND } from "../../domain/money";
import { listWithdrawalQueue, payWithdrawal, rejectWithdrawal } from "../../services/accounting";
import { runOrderAction } from "../../services/orders";
import { date, states } from "../../domain/rules";
import { pendingTimestamp } from "../../wallet";
import { formatDate } from "../../shared/format";
import { Copyable } from "../../shared/ui/CopyButton";
import { errorMessage } from "../../wallet";
import { withdrawalLabels } from "../account/WithdrawalPanel";

const display = (vnd: number) => formatVnd(BigInt(vnd) * WEI_PER_VND);

// The Accountant transfers the money from the platform's bank account by hand, then records the bank's reference here.
// A MetaMask withdrawal (draftId set) is paid only once the user's ETH is locked in the contract, and before the order's deadline:
// recording the reference signs markDelivered, and a transfer after the deadline would let the user take the ETH back as well.
const minutesLeft = (deadline: number | null | undefined, now: number) => deadline && now ? Math.max(0, Math.floor((deadline - now) / 60)) : null;
export default function WithdrawalQueue({ token, busy, run, revision, canAct }: { token: string; busy: boolean; run: RunAction; revision: number; canAct: boolean }) {
  const [rows, setRows] = useState<Withdrawal[] | null>(null);
  const [all, setAll] = useState(false);
  const [error, setError] = useState("");
  const [open, setOpen] = useState<string | null>(null);
  const [tick, setTick] = useState(0);
  const [chainTime, setChainTime] = useState(0);
  const waiting = !!rows?.length && rows.some(row => row.draftId && ["Created", "Accepted", "Funded", "Delivered"].includes(row.chainState ?? ""));
  useEffect(() => {
    if (!waiting) return;
    const refresh = () => { setTick(value => value + 1); pendingTimestamp().then(setChainTime).catch(() => undefined); };
    refresh();
    const timer = setInterval(refresh, 5000);
    return () => clearInterval(timer);
  }, [waiting]);
  useEffect(() => {
    const controller = new AbortController();
    listWithdrawalQueue(token, all ? null : "Pending", controller.signal).then(value => { setRows(value); setError(""); })
      .catch(failure => { if (!controller.signal.aborted) setError(errorMessage(failure)); });
    return () => controller.abort();
  }, [token, revision, all, tick]);
  function finish(event: FormEvent<HTMLFormElement>, row: Withdrawal) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const action = String(form.get("action"));
    const text = String(form.get("text") ?? "").trim();
    void run(action === "pay" ? "Xác nhận đã chuyển khoản" : "Từ chối yêu cầu rút", async () => {
      if (action === "pay") await payWithdrawal(token, row.id, text);
      else await rejectWithdrawal(token, row.id, text);
      setOpen(null); setTick(value => value + 1);
    });
  }
  const claim = (row: Withdrawal) => void run("Nhận ETH sau hạn phản hồi", async () => {
    await runOrderAction(token, row.draftId!, "claim", {});
    setTick(value => value + 1);
  });
  // Why a MetaMask row cannot be paid yet; null when it can.
  function payBlocked(row: Withdrawal): string | null {
    if (!row.draftId) return null;
    if (row.chainState !== "Funded") return row.chainState === "Created" || row.chainState === "Accepted" || !row.chainState
      ? "Chờ người dùng khóa ETH vào hợp đồng. Chưa chuyển khoản." : "Đơn bán ETH không còn ở bước chuyển khoản.";
    const left = minutesLeft(row.deliveryDeadline, chainTime);
    if (left !== null && left < 2) return "Sắp hết hạn chuyển khoản. Không chuyển nữa; từ chối để người dùng lấy lại ETH.";
    return null;
  }
  return <section className="panel admin-bank" aria-label="Yêu cầu rút tiền">
    <div className="section-heading"><div><p className="page-eyebrow">RÚT TIỀN</p><h2>Yêu cầu rút chờ chuyển khoản</h2>
      <p className="muted">{canAct ? "Chuyển đúng số tiền tới tài khoản người dùng, rồi nhập mã giao dịch ngân hàng. Từ chối thì số tiền tự về lại số dư của họ." : "Kế toán xử lý các yêu cầu này; Admin chỉ xem."}</p></div>
      <label className="inline-check"><input type="checkbox" checked={all} onChange={event => setAll(event.target.checked)} /> Hiện tất cả</label></div>
    {error && <p role="alert" className="banner">{error}</p>}
    {rows && !rows.length && <p className="muted">{all ? "Chưa có yêu cầu rút nào." : "Không có yêu cầu rút nào đang chờ."}</p>}
    {!!rows?.length && <div className="order-list"><table className="ledger-table"><thead><tr><th>Thời gian</th><th>Người rút</th><th>Số tiền</th><th>Chuyển tới</th><th>Trạng thái</th><th></th></tr></thead><tbody>{rows.map(row => <tr key={row.id}>
      <td data-label="Thời gian">{formatDate(row.createdAt)}</td>
      <td data-label="Người rút" className="small">{row.fullName}<div className="muted">{row.email}</div></td>
      <td data-label="Số tiền" className="amount">{display(row.amountVnd)}</td>
      <td data-label="Chuyển tới" className="small">{row.bankName}<div><Copyable value={row.accountNumber} label="số tài khoản" /></div><div>{row.accountName}</div></td>
      <td data-label="Trạng thái">{withdrawalLabels[row.status]}{row.draftId && <div className="small muted">Ví MetaMask · Đơn bán ETH: {row.chainState ? states[row.chainState] : "chưa tạo trên chain"}
          {row.chainState === "Funded" && <> · hạn chuyển {date(row.deliveryDeadline)}{minutesLeft(row.deliveryDeadline, chainTime) !== null && <> (còn {minutesLeft(row.deliveryDeadline, chainTime)} phút)</>}</>}</div>}{row.bankReference && <div className="small mono">Mã GD: {row.bankReference}</div>}{row.reason && <div className="small muted">{row.reason}</div>}</td>
      <td data-label="">{canAct && row.draftId && row.status === "Paid" && row.chainState === "Delivered" && !!row.reviewDeadline && chainTime > row.reviewDeadline
        && <button className="secondary compact-button" disabled={busy} onClick={() => claim(row)}>Nhận ETH sau hạn</button>}
        {canAct && row.status === "Pending" && (open === row.id
        ? <form className="bank-resolve" onSubmit={event => finish(event, row)} aria-label={`Xử lý yêu cầu rút của ${row.email}`}>
            {payBlocked(row) && <p className="small muted">{payBlocked(row)}</p>}
            <label><input type="radio" name="action" value="pay" defaultChecked={!payBlocked(row)} disabled={!!payBlocked(row)} /> Đã chuyển {display(row.amountVnd)}</label>
            <label><input type="radio" name="action" value="reject" defaultChecked={!!payBlocked(row)} /> {row.draftId ? "Từ chối, người dùng giữ hoặc lấy lại ETH" : "Từ chối, hoàn lại số dư"}</label>
            <input name="text" required maxLength={500} placeholder="Mã giao dịch ngân hàng hoặc lý do từ chối" aria-label="Mã giao dịch hoặc lý do" />
            <div className="mock-gateway-actions"><button disabled={busy}>Xác nhận</button><button type="button" className="secondary" onClick={() => setOpen(null)}>Đóng</button></div>
          </form>
        : <button className="secondary compact-button" disabled={busy} onClick={() => setOpen(row.id)}>Xử lý</button>)}</td>
    </tr>)}</tbody></table></div>}
  </section>;
}
