import { useEffect, useState } from "react";
import type { ChangeEvent, FormEvent } from "react";
import { getContract, startWarranty, uploadOrderFile } from "../../services/orders";
import { date, short, states } from "../../domain/rules";
import { errorMessage } from "../../wallet";
import type { Amendment, ContractView, Draft, Preview } from "../../domain/types";
import Money from "../../shared/ui/Money";

// GĐ 11 (plan 12.3): software terms, amendments, previews, warranty and milestones. None of it changes the escrow contract on chain.
export const LICENSES: Record<string, string> = { transfer: "Chuyển quyền sở hữu cho Buyer", license: "Seller giữ quyền, Buyer được sử dụng" };
const AMENDMENT_STATUS: Record<Amendment["status"], string> = { Pending: "Đang chờ trả lời", Accepted: "Đã đồng ý", Rejected: "Đã từ chối", Expired: "Đã hết hạn" };
const PREVIEW_STATUS: Record<Preview["status"], string> = { Pending: "Chờ Buyer xem", Approved: "Buyer đã duyệt", ChangesRequested: "Buyer yêu cầu sửa" };
const when = (value: string) => new Date(value).toLocaleString("vi-VN", { hour: "2-digit", minute: "2-digit", day: "2-digit", month: "2-digit" });

export function kindTitle(kind?: string | null, sequence?: number | null) {
  return kind === "Milestone" ? `Mốc ${sequence ?? ""}`.trim() : kind === "Warranty" ? "Bảo hành" : kind === "Addendum" ? "Phát sinh" : "Đơn chính";
}

// Where an order sits in its group: extra work, a later milestone or the warranty all link back to the first order.
export function OrderKindLabel({ draft }: { draft: Draft }) {
  if (draft.kind === "Milestone" && !draft.parentDraftId) return <span className="addendum-label">Mốc 1 của đơn chia mốc</span>;
  if (!draft.parentDraftId) return null;
  const text = draft.kind === "Milestone" ? `Mốc ${draft.sequence} của đơn #${short(draft.parentDraftId)}`
    : draft.kind === "Warranty" ? `Bảo hành của đơn #${short(draft.parentDraftId)}` : `Phát sinh của đơn #${short(draft.parentDraftId)}`;
  return <a className="addendum-label" href={`?order=${draft.parentDraftId}`}>{text}</a>;
}

export function SoftwareTerms({ draft }: { draft: Draft }) {
  if (draft.revisionRounds == null) return null;
  return <>
    <dt>Quyền với sản phẩm</dt><dd>{LICENSES[draft.license ?? "transfer"]}</dd>
    <dt>Vòng sửa</dt><dd>{draft.revisionRounds} lần yêu cầu sửa bản xem trước</dd>
    <dt>Hỗ trợ sau bàn giao</dt><dd>{draft.supportDays ? `${draft.supportDays} ngày` : "Không"}</dd>
    {draft.deliverables && <><dt>Danh sách bàn giao</dt><dd className="pre-wrap">{draft.deliverables}</dd></>}
  </>;
}

export function AmendmentCard({ item, busy, decide }: { item: Amendment; busy: boolean; decide: (accept: boolean) => void }) {
  return <article className="addendum-card" aria-label="Phụ lục điều chỉnh">
    <header><strong>Phụ lục{item.number ? ` số ${item.number}` : ""}: {item.title}</strong><span className="muted">{item.mine ? "Bạn đề xuất" : `${item.proposerRole} đề xuất`} · {AMENDMENT_STATUS[item.status]}</span></header>
    <p className="chat-text">{item.content}</p>
    {item.status === "Pending" && <p className="small muted">Không đổi số tiền và hạn giao. Hết hạn lúc {when(item.expiresAt)}.</p>}
    {item.hash && <p className="mono small" title={item.hash}>Hash: {short(item.hash)} · nối với {short(item.previousHash ?? "")}</p>}
    {item.canDecide && <div className="row"><button type="button" className="compact-button" disabled={busy} onClick={() => decide(true)}>Đồng ý phụ lục</button><button type="button" className="secondary compact-button" disabled={busy} onClick={() => decide(false)}>Từ chối</button></div>}
  </article>;
}

export function AmendmentForm({ busy, propose }: { busy: boolean; propose: (input: { title: string; content: string }) => Promise<void> }) {
  const [open, setOpen] = useState(false);
  if (!open) return <button type="button" className="secondary compact-button addendum-open" onClick={() => setOpen(true)}>Đề xuất phụ lục điều chỉnh</button>;
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const data = new FormData(event.currentTarget);
    void propose({ title: String(data.get("title") ?? "").trim(), content: String(data.get("content") ?? "").trim() }).then(() => setOpen(false)).catch(() => undefined);
  }
  return <form className="addendum-form" aria-label="Đề xuất phụ lục điều chỉnh" onSubmit={submit}>
    <h4>Phụ lục điều chỉnh</h4>
    <p className="small muted">Điều chỉnh phạm vi, tiêu chí nghiệm thu hoặc công nghệ của đơn này. Không đổi số tiền và hạn giao; muốn thêm việc có tiền riêng thì dùng đơn phát sinh. Bên kia có 24 giờ để đồng ý.</p>
    <label>Tiêu đề<input name="title" maxLength={200} required placeholder="Đổi sang React" /></label>
    <label>Nội dung điều chỉnh<textarea name="content" rows={3} maxLength={4000} required /></label>
    <div className="row"><button type="submit" className="compact-button" disabled={busy}>Gửi phụ lục</button><button type="button" className="secondary compact-button" disabled={busy} onClick={() => setOpen(false)}>Đóng</button></div>
  </form>;
}

export function PreviewCard({ item, busy, open, answer }: { item: Preview; busy: boolean; open: (item: Preview) => void; answer: (approve: boolean, note: string) => void }) {
  const [note, setNote] = useState("");
  return <article className="addendum-card" aria-label="Bản xem trước">
    <header><strong>Bản xem trước vòng {item.round}</strong><span className="muted">{PREVIEW_STATUS[item.status]}</span></header>
    <button type="button" className="chat-file" onClick={() => open(item)}>{item.fileName}</button>
    {item.note && <p className="chat-text">{item.note}</p>}
    {item.buyerNote && <p className="small"><strong>Buyer:</strong> {item.buyerNote}</p>}
    {item.canDecide && <>
      <label className="small">Ghi chú cho Seller<textarea rows={2} maxLength={2000} value={note} onChange={event => setNote(event.target.value)} /></label>
      <div className="row">
        <button type="button" className="compact-button" disabled={busy} onClick={() => answer(true, note)}>Đạt</button>
        <button type="button" className="secondary compact-button" disabled={busy || !item.canRequestChanges || !note.trim()} onClick={() => answer(false, note)}>Yêu cầu sửa</button>
      </div>
      {!item.canRequestChanges && <p className="small muted">Đã dùng hết {item.revisionRounds} lần yêu cầu sửa theo điều khoản.</p>}
    </>}
  </article>;
}

export function PreviewForm({ token, draftId, busy, submit }: { token: string; draftId: string; busy: boolean; submit: (input: { fileId: string; note?: string }) => Promise<void> }) {
  const [open, setOpen] = useState(false);
  const [note, setNote] = useState("");
  const [error, setError] = useState("");
  const [sending, setSending] = useState(false);
  if (!open) return <button type="button" className="secondary compact-button addendum-open" onClick={() => setOpen(true)}>Gửi bản xem trước</button>;
  async function choose(event: ChangeEvent<HTMLInputElement>) {
    const file = event.currentTarget.files?.[0];
    event.currentTarget.value = "";
    if (!file) return;
    if (!/\.(png|jpe?g|pdf)$/i.test(file.name) || !file.size || file.size > 5_000_000) { setError("Chọn ảnh PNG, JPG hoặc PDF, tối đa 5 MB."); return; }
    setSending(true); setError("");
    try {
      const data = new FormData();
      data.set("kind", "preview");
      data.set("file", file);
      const saved = await uploadOrderFile(token, draftId, data);
      await submit({ fileId: saved.id, note: note.trim() || undefined });
      setOpen(false); setNote("");
    } catch (failure) { setError(errorMessage(failure)); }
    finally { setSending(false); }
  }
  return <div className="addendum-form" aria-label="Gửi bản xem trước">
    <h4>Bản xem trước</h4>
    <p className="small muted">Ảnh chụp màn hình hoặc PDF để Buyer xem trước khi bạn bàn giao trên blockchain. Không thay cho bàn giao, không đổi hạn giao.</p>
    <label>Ghi chú<textarea rows={2} maxLength={2000} value={note} onChange={event => setNote(event.target.value)} /></label>
    {error && <p className="banner" role="alert">{error}</p>}
    <div className="row">
      <label className={busy || sending ? "button compact-button is-disabled" : "button compact-button"}>{sending ? "Đang gửi…" : "Chọn tệp và gửi"}<input className="sr-only" type="file" accept=".png,.jpg,.jpeg,.pdf" disabled={busy || sending} onChange={event => void choose(event)} /></label>
      <button type="button" className="secondary compact-button" disabled={sending} onClick={() => setOpen(false)}>Đóng</button>
    </div>
  </div>;
}

// The Seller copies the main order's product into the warranty order, then delivers it the usual way.
export function WarrantyStart({ token, draftId, onStarted }: { token: string; draftId: string; onStarted: () => void }) {
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");
  async function start() {
    setBusy(true); setMessage("");
    try { await startWarranty(token, draftId); setMessage("Đã gắn sản phẩm của đơn chính. Bấm xác nhận bàn giao để bắt đầu tính thời gian bảo hành."); onStarted(); }
    catch (failure) { setMessage(errorMessage(failure)); }
    finally { setBusy(false); }
  }
  return <div className="warranty-start">
    <p className="small">Đơn bảo hành: sau khi đơn chính hoàn tất, gắn sản phẩm đã giao rồi xác nhận bàn giao. Thời gian nghiệm thu của đơn này là thời gian bảo hành.</p>
    <button type="button" className="compact-button" disabled={busy} onClick={() => void start()}>Bắt đầu bảo hành</button>
    {message && <p className="small" role="status">{message}</p>}
  </div>;
}

// Plan 12.3 B. Printing with the browser gives the PDF.
export function ContractPanel({ token, orderId, revision }: { token: string; orderId: string; revision: string }) {
  const [open, setOpen] = useState(false);
  const [contract, setContract] = useState<ContractView | null>(null);
  const [error, setError] = useState("");
  useEffect(() => {
    if (!open) return;
    const controller = new AbortController();
    getContract(token, orderId, controller.signal).then(value => { setContract(value); setError(""); })
      .catch(failure => { if (!controller.signal.aborted) setError(errorMessage(failure)); });
    return () => controller.abort();
  }, [open, token, orderId, revision]);
  useEffect(() => {
    const done = () => document.body.classList.remove("print-contract");
    window.addEventListener("afterprint", done);
    return () => { window.removeEventListener("afterprint", done); done(); };
  }, []);
  function print() { document.body.classList.add("print-contract"); window.print(); }
  if (!open) return <button type="button" className="secondary compact-button" onClick={() => setOpen(true)}>Xem hợp đồng tổng hợp</button>;
  const party = (role: "buyer" | "seller" | "arbiter") => contract?.parties[role] ? `${contract.parties[role]!.fullName} (${contract.parties[role]!.maskedEmail})` : "—";
  return <section className="contract-sheet" aria-label="Hợp đồng tổng hợp">
    <div className="section-heading"><h3>Hợp đồng tổng hợp</h3><div className="row no-print"><button type="button" className="compact-button" disabled={!contract} onClick={print}>In / Lưu PDF</button><button type="button" className="secondary compact-button" onClick={() => setOpen(false)}>Đóng</button></div></div>
    {error && <p className="banner" role="alert">{error}</p>}
    {!contract && !error && <p className="muted" role="status">Đang tải hợp đồng…</p>}
    {contract && <>
      <p className="small muted">Bản demo của môn học, không phải văn bản pháp lý. Lập lúc {new Date(contract.generatedAt).toLocaleString("vi-VN")}. Hợp đồng hiện hành của mỗi đơn = điều khoản gốc + các phụ lục đã đồng ý theo thứ tự; số tiền và hạn giao luôn theo blockchain.</p>
      <dl className="contract-parties"><dt>Buyer</dt><dd>{party("buyer")}</dd><dt>Seller</dt><dd>{party("seller")}</dd><dt>Arbiter</dt><dd>{party("arbiter")}</dd></dl>
      {contract.orders.map(order => <article key={order.id} className="contract-order">
        <h4>{kindTitle(order.kind, order.sequence)} · {states[order.state] ?? order.state} · <Money wei={order.amountWei} /></h4>
        <p className="pre-wrap">{order.description}</p>
        <dl>
          <dt>Tiêu chí nghiệm thu</dt><dd className="pre-wrap">{order.acceptanceCriteria}</dd>
          <dt>Hạn giao</dt><dd>{date(order.deliveryDeadline)}</dd>
          <dt>Thời gian nghiệm thu</dt><dd>{order.reviewWindow} giây</dd>
          {order.revisionRounds != null && <><dt>Quyền với sản phẩm</dt><dd>{LICENSES[order.license ?? "transfer"]}</dd><dt>Vòng sửa / hỗ trợ</dt><dd>{order.revisionRounds} vòng · {order.supportDays ? `${order.supportDays} ngày hỗ trợ` : "không hỗ trợ"}</dd></>}
          {order.deliverables && <><dt>Danh sách bàn giao</dt><dd className="pre-wrap">{order.deliverables}</dd></>}
          <dt>Điều khoản chuẩn</dt><dd>{order.standardTermsVersion}</dd>
          <dt>Hash điều khoản (trên chain)</dt><dd className="mono small">{order.termsHash}</dd>
          <dt>Hash hợp đồng hiện hành</dt><dd className="mono small">{order.currentHash}</dd>
        </dl>
        {order.amendments.length > 0 && <><h5>Phụ lục</h5><ol>{order.amendments.map(item => <li key={item.id}><strong>{item.title}</strong> ({item.proposerRole} đề xuất, đồng ý {item.decidedAt ? when(item.decidedAt) : ""}): {item.content}<br /><span className="mono small">{item.hash}</span></li>)}</ol></>}
        {order.previews.length > 0 && <><h5>Bản xem trước</h5><ul>{order.previews.map(item => <li key={item.id}>Vòng {item.round}: {item.fileName} · {PREVIEW_STATUS[item.status]}{item.buyerNote ? ` · Buyer: ${item.buyerNote}` : ""}</li>)}</ul></>}
      </article>)}
    </>}
  </section>;
}
