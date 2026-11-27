import { useState } from "react";
import type { FormEvent } from "react";
import { JOB_MAX_DAYS, parsePriceVnd } from "../../domain/jobs";
import { short } from "../../domain/rules";
import type { Addendum, ProposeAddendumRequest } from "../../domain/types";
import Money from "../../shared/ui/Money";

const STATUS: Record<Addendum["status"], string> = { Pending: "Đang chờ trả lời", Accepted: "Đã đồng ý", Rejected: "Đã từ chối", Expired: "Đã hết hạn" };
const expiry = (value: string) => new Date(value).toLocaleString("vi-VN", { hour: "2-digit", minute: "2-digit", day: "2-digit", month: "2-digit" });

export function ParentOrderLabel({ parentId }: { parentId: string }) {
  return <a className="addendum-label" href={`?order=${parentId}`}>Phát sinh của đơn #{short(parentId)}</a>;
}

export function AddendumCard({ item, busy, decide }: { item: Addendum; busy: boolean; decide: (accept: boolean) => void }) {
  return <article className="addendum-card" aria-label="Đề xuất đơn phát sinh">
    <header><strong>Đề xuất đơn phát sinh</strong><span className="muted">{item.mine ? "Bạn đề xuất" : `${item.proposerRole} đề xuất`} · {STATUS[item.status]}</span></header>
    <p className="addendum-terms"><Money wei={item.amountWei} /> · giao trong {item.deliveryDays} ngày kể từ khi đồng ý</p>
    <p className="chat-text">{item.description}</p>
    <p className="small"><strong>Tiêu chí nghiệm thu:</strong> {item.acceptanceCriteria}</p>
    {item.status === "Pending" && <p className="small muted">Hết hạn lúc {expiry(item.expiresAt)}.</p>}
    {item.canDecide && <>
      <p className="small muted">Đồng ý sẽ tạo một đơn mới chạy song song, đơn gốc giữ nguyên. Sau đó Buyer tạo đơn trên chain, Seller chấp nhận và Buyer ký quỹ.</p>
      <div className="row"><button type="button" className="compact-button" disabled={busy} onClick={() => decide(true)}>Đồng ý</button><button type="button" className="secondary compact-button" disabled={busy} onClick={() => decide(false)}>Từ chối</button></div>
    </>}
    {item.draftId && <a className="button secondary compact-button" href={`?order=${item.draftId}`}>Mở đơn phát sinh</a>}
  </article>;
}

export function AddendumForm({ busy, propose }: { busy: boolean; propose: (input: ProposeAddendumRequest) => Promise<void> }) {
  const [open, setOpen] = useState(false);
  const [error, setError] = useState("");
  if (!open) return <button type="button" className="secondary compact-button addendum-open" onClick={() => setOpen(true)}>Đề xuất đơn phát sinh</button>;
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const data = new FormData(event.currentTarget);
    const priceVnd = parsePriceVnd(String(data.get("price") ?? ""));
    if (priceVnd === null) { setError("Giá phải từ 1.000 ₫ đến 10.000.000 ₫ và là bội số của 100 ₫."); return; }
    setError("");
    void propose({ priceVnd, deliveryDays: Number(data.get("days")), description: String(data.get("description") ?? ""), acceptanceCriteria: String(data.get("criteria") ?? "") })
      .then(() => setOpen(false)).catch(() => undefined);
  }
  return <form className="addendum-form" aria-label="Đề xuất đơn phát sinh" onSubmit={submit}>
    <h4>Đề xuất đơn phát sinh</h4>
    <p className="small muted">Phần việc thêm là một đơn riêng, có tiền và hạn giao riêng. Đơn gốc giữ nguyên, kể cả hạn giao. Bên kia có 24 giờ để trả lời.</p>
    <div className="grid two">
      <label>Giá (₫)<input name="price" inputMode="numeric" required placeholder="50000" /></label>
      <label>Số ngày giao<input name="days" type="number" min={1} max={JOB_MAX_DAYS} required defaultValue={3} /></label>
    </div>
    <label>Mô tả phần việc thêm<textarea name="description" rows={2} maxLength={4000} required /></label>
    <label>Tiêu chí nghiệm thu<textarea name="criteria" rows={2} maxLength={4000} required /></label>
    {error && <p className="banner" role="alert">{error}</p>}
    <div className="row"><button type="submit" className="compact-button" disabled={busy}>Gửi đề xuất</button><button type="button" className="secondary compact-button" disabled={busy} onClick={() => setOpen(false)}>Đóng</button></div>
  </form>;
}
