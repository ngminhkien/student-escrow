import { useEffect, useState } from "react";
import type { ReactNode } from "react";
import { sha256, toUtf8Bytes } from "ethers";
import type { OrderView, RunAction, TxRecord, Withdrawal } from "../../domain/types";
import { formatEthAmount, formatVnd } from "../../domain/money";
import { date, sameAddress } from "../../domain/rules";
import { acceptWalletWithdrawal, cancelWithdrawal } from "../../services/accounting";
import { getOrder } from "../../services/orders";
import { ApiError } from "../../infrastructure/http/errors";
import { errorMessage, pendingTimestamp, sendTransaction } from "../../wallet";
import { TxHash } from "../chain/ReceiptLink";

const wait = (ms: number) => new Promise(resolve => setTimeout(resolve, ms));

// The user's three signatures for a MetaMask withdrawal: create the sell order, lock the ETH, confirm the VND arrived.
// The Accountant accepts in between (the backend signs it); deadlines come from the contract, so they are checked against chain time.
export default function WalletWithdrawalSteps({ token, row, account, canSign, busy, run, onChanged }: {
  token: string; row: Withdrawal; account: string; canSign: boolean; busy: boolean; run: RunAction; onChanged: () => void;
}) {
  const [chainTime, setChainTime] = useState(0);
  const [error, setError] = useState("");
  const [transaction, setTransaction] = useState<TxRecord | null>(null);
  const [received, setReceived] = useState(false);
  useEffect(() => {
    let stop = false;
    const tick = () => pendingTimestamp().then(value => { if (!stop) setChainTime(value); }).catch(() => undefined);
    void tick();
    const timer = setInterval(tick, 10000);
    return () => { stop = true; clearInterval(timer); };
  }, []);
  const state = row.chainState ?? null;
  const expired = !!row.deliveryDeadline && chainTime > row.deliveryDeadline;
  const reviewOpen = !!row.reviewDeadline && chainTime > 0 && chainTime <= row.reviewDeadline;
  const left = (deadline?: number | null) => deadline && chainTime ? Math.max(0, Math.ceil((deadline - chainTime) / 60)) : null;

  // Re-read the sealed order before every signature: the wallet must be its Buyer and the amount the one requested.
  async function order(): Promise<OrderView> {
    const view = await getOrder(token, row.draftId!);
    if (!view.draft.isWithdrawal || !sameAddress(view.draft.buyer, account) || view.draft.amountWei !== row.amountWei)
      throw new Error("Đơn bán ETH không khớp yêu cầu rút hoặc ví MetaMask đang chọn. Tải lại trang.");
    return view;
  }
  async function sign(view: OrderView, method: string, args: unknown[]) {
    if (!canSign) throw new Error("Chọn đúng ví đã liên kết trong MetaMask và mạng local để ký.");
    await sendTransaction(account, view.draft.deploymentId, method, args, setTransaction);
  }
  // The backend sees the new order only after the worker syncs it, a few seconds after the receipt.
  async function accept() {
    for (let attempt = 0; ; attempt++) {
      try { await acceptWalletWithdrawal(token, row.id); return; }
      catch (failure) {
        if (!(failure instanceof ApiError && failure.code === "ORDER_NOT_ON_CHAIN") || attempt >= 14) throw failure;
        await wait(2000);
      }
    }
  }
  const step = (label: string, action: () => Promise<void>) => {
    setError("");
    return void run(label, async () => {
      try { await action(); }
      catch (failure) { setError(errorMessage(failure)); throw failure; }
      finally { onChanged(); }
    }, { inlineError: true });
  };
  const create = () => step("Tạo đơn bán ETH", async () => {
    const view = await order();
    if (!view.chain) {
      const d = view.draft;
      await sign(view, "createOrder", [d.seller, d.arbiter, d.amountWei, d.clientReference, d.termsHash, d.deliveryDeadline, d.reviewWindow]);
    }
    await accept();
  });
  const deposit = () => step("Khóa ETH vào hợp đồng", async () => {
    const view = await order();
    await sign(view, "deposit", [view.chain!.orderId, { value: BigInt(view.draft.amountWei) }]);
  });
  const chainCall = (label: string, method: string) => () => step(label, async () => {
    const view = await order();
    await sign(view, method, [view.chain!.orderId]);
  });
  const confirm = () => step("Xác nhận đã nhận tiền", async () => {
    const view = await order();
    // The Accountant put the hash of the bank reference on chain; the reference shown here must be that one.
    if (!row.bankReference || sha256(toUtf8Bytes(row.bankReference.trim())) !== view.chain?.deliveryHash)
      throw new Error("Mã giao dịch ngân hàng không khớp hash ghi trên blockchain. Đừng xác nhận; mở tranh chấp nếu chưa nhận được tiền.");
    await sign(view, "confirmReceipt", [view.chain.orderId]);
  });
  const cancel = () => step("Hủy yêu cầu rút", async () => { await cancelWithdrawal(token, row.id); });

  const amount = <strong>{formatVnd(row.amountWei)}</strong>;
  let body: ReactNode = null;
  if (row.status === "Cancelled" || state === "Cancelled" || state === "Refunded") body = null;
  else if (!state) body = row.status === "Pending" ? <>
    <p>Bước 1/3: ký tạo đơn bán {formatEthAmount(row.amountWei)} cho nền tảng. Kế toán sẽ nhận đơn ngay sau đó.</p>
    <div className="row"><button disabled={busy || !canSign} onClick={create}>Ký tạo đơn bán ETH</button>
      <button className="secondary" disabled={busy} onClick={cancel}>Hủy</button></div></> : null;
  else if (state === "Created") body = <>
    <p>Đơn đã có trên blockchain, đang chờ Kế toán nhận đơn.</p>
    <div className="row">{row.status === "Pending" && <button disabled={busy} onClick={() => step("Gửi đơn cho Kế toán", accept)}>Tiếp tục</button>}
      <button className="secondary" disabled={busy || !canSign} onClick={chainCall("Hủy đơn bán ETH", "cancelOrder")}>Hủy đơn</button></div></>;
  else if (state === "Accepted") body = <>
    <p>Bước 2/3: khóa {formatEthAmount(row.amountWei)} vào hợp đồng. ETH chỉ chuyển cho nền tảng khi bạn xác nhận đã nhận {amount}.</p>
    <div className="row">{row.status === "Pending" && <button disabled={busy || !canSign || expired} onClick={deposit}>Khóa {formatEthAmount(row.amountWei)}</button>}
      <button className="secondary" disabled={busy || !canSign} onClick={chainCall("Hủy đơn bán ETH", "cancelOrder")}>Hủy đơn</button></div></>;
  else if (state === "Funded") body = expired
    ? <><p>Đã quá hạn chuyển khoản mà Kế toán chưa xác nhận. Bạn lấy lại ETH đã khóa.</p>
        <button disabled={busy || !canSign} onClick={chainCall("Lấy lại ETH", "refundIfExpired")}>Lấy lại ETH</button></>
    : <p>Đã khóa ETH. Kế toán chuyển {amount} tới tài khoản của bạn trước {date(row.deliveryDeadline ?? undefined)}
        {left(row.deliveryDeadline) !== null && <> (còn khoảng {left(row.deliveryDeadline)} phút)</>}. Quá hạn thì bạn lấy lại được ETH.</p>;
  else if (state === "Delivered") body = <>
    <p>Kế toán báo đã chuyển {amount}{row.bankReference && <>, mã giao dịch <strong className="mono">{row.bankReference}</strong></>}. Kiểm tra tài khoản ngân hàng.
      {reviewOpen ? <> Bước 3/3: xác nhận trước {date(row.reviewDeadline ?? undefined)}; không xác nhận thì ETH tự về nền tảng sau hạn.</> : <> Đã hết hạn phản hồi.</>}</p>
    {reviewOpen && <><label className="checkbox"><input type="checkbox" checked={received} onChange={event => setReceived(event.target.checked)} />Tôi đã nhận đủ {formatVnd(row.amountWei)} vào tài khoản.</label>
      <div className="row"><button disabled={busy || !canSign || !received} onClick={confirm}>Xác nhận đã nhận tiền</button>
        <button className="secondary" disabled={busy || !canSign} onClick={chainCall("Mở tranh chấp", "raiseDispute")}>Chưa nhận được, mở tranh chấp</button></div></>}</>;
  else if (state === "Disputed") body = <p>Đang tranh chấp. Admin xem chứng từ và phân xử giữa bạn và Kế toán.</p>;
  else if (state === "Completed") body = <p>Hoàn tất: bạn đã nhận {amount}, ETH đã chuyển cho nền tảng.</p>;
  else if (state === "Resolved") body = <p>Admin đã phân xử đơn này.</p>;
  if (!body && !error) return null;
  return <div className="wallet-withdrawal-steps" aria-label="Các bước rút bằng ví MetaMask">
    {body}
    {transaction && <p className="small">Giao dịch: <TxHash hash={transaction.hash} /> · {transaction.status}</p>}
    {error && <p className="banner" role="alert">{error}</p>}
  </div>;
}
