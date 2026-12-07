import { useState } from "react";
import type { FormEvent } from "react";
import type { ChatMessage, DisputeCase, DisputeReason, EvidenceRequest } from "../../domain/types";

export const DISPUTE_REASONS: { value: DisputeReason; label: string }[] = [
  { value: "not_delivered", label: "Không giao hàng" },
  { value: "wrong_requirements", label: "File không đúng yêu cầu" },
  { value: "broken_or_missing", label: "File lỗi hoặc thiếu" },
  { value: "other", label: "Khác" }
];
const TARGET: Record<string, string> = { Buyer: "Buyer", Seller: "Seller", Both: "cả Buyer và Seller" };
const when = (value: string) => new Date(value).toLocaleString("vi-VN", { hour: "2-digit", minute: "2-digit", day: "2-digit", month: "2-digit", year: "numeric" });

// Messages only the system writes: nobody can type one, so they read as records rather than as someone's claim.
export function SystemMessageCard({ message, role }: { message: ChatMessage; role: string }) {
  if (message.kind === "evidence-request") {
    const due = message.dueAt ? new Date(message.dueAt) : null;
    const forMe = message.requestedFrom === "Both" || message.requestedFrom === role;
    const overdue = !!due && due.getTime() < Date.now();
    return <article className="dispute-card evidence-request" aria-label="Yêu cầu bổ sung bằng chứng">
      <header><strong>Arbiter yêu cầu bổ sung bằng chứng</strong><span className="muted">Gửi tới {TARGET[message.requestedFrom ?? ""] ?? message.requestedFrom}</span></header>
      <p className="chat-text">{message.text}</p>
      {due && <p className={overdue ? "small dispute-due overdue" : "small dispute-due"}>Hạn nộp: {when(message.dueAt!)}{overdue ? " (đã quá hạn)" : ""}</p>}
      {forMe && !overdue && <p className="small muted">Gửi bằng chứng ngay trong cuộc trò chuyện này: nút “Đính kèm” nhận ảnh PNG, JPG hoặc file PDF.</p>}
    </article>;
  }
  const title = message.kind === "dispute-opened" ? "Tranh chấp đã được mở" : message.kind === "ruling" ? "Phán quyết của Arbiter" : "Thông báo hệ thống";
  return <article className={`dispute-card ${message.kind ?? ""}`} aria-label={title}>
    <header><strong>{title}</strong><time className="muted" dateTime={message.createdAt}>{when(message.createdAt)}</time></header>
    <p className="chat-text">{message.text}</p>
  </article>;
}

export function EvidenceRequestForm({ busy, submit }: { busy: boolean; submit: (input: EvidenceRequest) => Promise<void> }) {
  const [open, setOpen] = useState(false);
  const [from, setFrom] = useState<EvidenceRequest["requestedFrom"]>("Seller");
  const [text, setText] = useState("");
  const [hours, setHours] = useState("24");
  const valid = text.trim().length >= 5 && Number(hours) >= 1 && Number(hours) <= 168;
  async function onSubmit(event: FormEvent) {
    event.preventDefault();
    if (!valid || busy) return;
    try { await submit({ requestedFrom: from, text: text.trim(), dueHours: Math.round(Number(hours)) }); setText(""); setOpen(false); }
    catch { /* The chat shows the failure. */ }
  }
  if (!open) return <div className="row"><button type="button" className="secondary compact-button" onClick={() => setOpen(true)}>Yêu cầu bổ sung bằng chứng</button></div>;
  return <form className="evidence-form" onSubmit={onSubmit} aria-label="Yêu cầu bổ sung bằng chứng">
    <fieldset><legend>Gửi yêu cầu tới</legend>
      {(["Buyer", "Seller", "Both"] as const).map(value => <label key={value} className="checkbox"><input type="radio" name="evidence-from" checked={from === value} onChange={() => setFrom(value)} />{TARGET[value]}</label>)}
    </fieldset>
    <label>Cần nộp gì<textarea rows={2} maxLength={2000} value={text} placeholder="Ví dụ: ảnh chụp màn hình bản giao chạy trên Windows, hoặc file PDF mô tả các bước kiểm tra." onChange={event => setText(event.target.value)} /></label>
    <label>Hạn nộp (giờ, tối đa 168)<input type="number" min={1} max={168} value={hours} onChange={event => setHours(event.target.value)} /></label>
    <div className="row"><button type="submit" className="compact-button" disabled={busy || !valid}>Gửi yêu cầu</button><button type="button" className="secondary compact-button" disabled={busy} onClick={() => setOpen(false)}>Hủy</button></div>
  </form>;
}

// Asked before the chain call, so the Arbiter knows the complaint before reading the chat.
export function DisputeForm({ busy, onCancel, onSubmit }: { busy: boolean; onCancel: () => void; onSubmit: (reason: DisputeReason, detail: string) => void }) {
  const [reason, setReason] = useState<DisputeReason | "">("");
  const [detail, setDetail] = useState("");
  const valid = !!reason && detail.trim().length >= 10;
  return <form className="dispute-form" aria-label="Mở tranh chấp" onSubmit={event => { event.preventDefault(); if (valid && !busy) onSubmit(reason as DisputeReason, detail.trim()); }}>
    <h3>Mở tranh chấp</h3>
    <p className="small muted">Tiền vẫn khóa trong hợp đồng. Arbiter sẽ đọc cuộc trò chuyện, xem file và có thể yêu cầu hai bên bổ sung bằng chứng trước khi phân xử.</p>
    <label>Lý do<select value={reason} onChange={event => setReason(event.target.value as DisputeReason)}><option value="">Chọn lý do</option>{DISPUTE_REASONS.map(item => <option key={item.value} value={item.value}>{item.label}</option>)}</select></label>
    <label>Mô tả vấn đề<textarea rows={3} maxLength={2000} value={detail} placeholder="Nêu cụ thể tiêu chí nào chưa đạt, ít nhất 10 ký tự." onChange={event => setDetail(event.target.value)} /></label>
    <div className="row"><button type="submit" disabled={busy || !valid}>Xác nhận mở tranh chấp</button><button type="button" className="secondary" disabled={busy} onClick={onCancel}>Quay lại</button></div>
  </form>;
}

// Shown once the chain says Resolved; the amounts themselves come from the chain, in the settlement card.
export function RulingCard({ dispute }: { dispute: DisputeCase }) {
  const seller = (dispute.rulingSellerShareBps ?? 0) / 100;
  return <article className="dispute-card ruling" aria-label="Phán quyết của Arbiter">
    <header><strong>Phán quyết của Arbiter</strong>{dispute.ruledAt && <time className="muted" dateTime={dispute.ruledAt}>{when(dispute.ruledAt)}</time>}</header>
    <p className="addendum-terms">Seller nhận {seller.toLocaleString("vi-VN")}% · Buyer được hoàn {(100 - seller).toLocaleString("vi-VN")}%</p>
    <p className="chat-text">{dispute.rulingText}</p>
    {dispute.rulingMatchesChain === false && <p className="small dispute-due overdue">Tỷ lệ thanh toán trên blockchain khác tỷ lệ ghi trong phán quyết. Số tiền thực tế theo blockchain.</p>}
  </article>;
}
