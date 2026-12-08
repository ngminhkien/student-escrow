import { useEffect, useState } from "react";
import { decideKyc, getKycDetail, getKycImage, getKycQueue } from "../../services/admin";
import { errorMessage } from "../../infrastructure/wallet/transactions";
import { StatusBadge } from "../../shared/ui/StatusBadge";
import { Copyable } from "../../shared/ui/CopyButton";
import { flagLabels, formatDate } from "../kyc/EkycPage";
import type { KycAdminDetail, KycAdminRow, RunAction } from "../../domain/types";

const TABS = [["PENDING", "Chờ duyệt"], ["VERIFIED", "Đã duyệt"], ["REJECTED", "Đã từ chối"]] as const;
const IMAGE_LABELS: Record<string, string> = { front: "CCCD mặt trước", back: "CCCD mặt sau", selfie: "Ảnh chân dung" };
const METHODS: Record<string, string> = { Upload: "Tải ảnh lên (phương án B)", Webcam: "Webcam có thử thách (phương án A)" };
const time = (value: string | null) => value ? new Date(value).toLocaleString("vi-VN") : "—";
const isRow = (value: unknown): value is KycAdminRow => !!value && typeof value === "object" && typeof (value as KycAdminRow).id === "string" && typeof (value as KycAdminRow).status === "string";

// Decrypted on the server for the Admin only; held as a blob URL and released when the panel closes.
function KycImage({ token, id, name }: { token: string; id: string; name: string }) {
  const [url, setUrl] = useState("");
  const [error, setError] = useState("");
  useEffect(() => {
    const controller = new AbortController();
    let created = "";
    getKycImage(token, id, name, controller.signal)
      .then(bytes => { created = URL.createObjectURL(new Blob([bytes], { type: "image/jpeg" })); setUrl(created); })
      .catch(failure => { if (!controller.signal.aborted) setError(errorMessage(failure)); });
    return () => { controller.abort(); if (created) URL.revokeObjectURL(created); };
  }, [token, id, name]);
  return <figure className="kyc-image"><figcaption>{IMAGE_LABELS[name] ?? name}</figcaption>
    {url ? <a href={url} target="_blank" rel="noreferrer"><img src={url} alt={IMAGE_LABELS[name] ?? name} /></a> : <p className="muted">{error || "Đang tải ảnh…"}</p>}</figure>;
}

function Detail({ token, id, busy, run, onDone }: { token: string; id: string; busy: boolean; run: RunAction; onDone: () => void }) {
  const [detail, setDetail] = useState<KycAdminDetail | null>(null);
  const [error, setError] = useState("");
  const [note, setNote] = useState("");
  useEffect(() => {
    const controller = new AbortController();
    getKycDetail(token, id, controller.signal).then(value => {
      if (!isRow(value?.submission) || !Array.isArray(value.images) || !Array.isArray(value.log)) throw new Error("Phản hồi không hợp lệ.");
      setDetail(value); setError("");
    }).catch(failure => { if (!controller.signal.aborted) setError(errorMessage(failure)); });
    return () => controller.abort();
  }, [token, id]);
  if (error) return <p className="banner" role="alert">{error}</p>;
  if (!detail) return <p className="muted">Đang tải hồ sơ…</p>;
  const s = detail.submission;
  const decide = (approve: boolean) => void run(approve ? "Duyệt hồ sơ KYC" : "Từ chối hồ sơ KYC", async () => {
    setDetail(await decideKyc(token, id, approve, note)); setNote(""); onDone();
  });
  const flags = flagLabels(s.flags);
  const noteOk = note.trim().length >= 5 && note.trim().length <= 500;
  return <div className="kyc-detail">
    <dl className="kyc-facts">
      <dt>Tài khoản</dt><dd>{s.accountName} · {s.email}</dd>
      <dt>Họ tên trên CCCD</dt><dd>{s.fullName}</dd>
      <dt>Ngày sinh</dt><dd>{formatDate(s.dateOfBirth)}{s.age !== null && ` (${s.age} tuổi)`}</dd>
      <dt>Số CCCD</dt><dd>•••• •••• {s.cccdLast4}</dd>
      <dt>Cách đọc</dt><dd>{s.qrRead ? "Mã QR" : "Nhập tay"}</dd>
      <dt>Ảnh khuôn mặt</dt><dd>{s.method ? METHODS[s.method] ?? s.method : "—"}</dd>
      {s.matchScore !== null && <><dt>Điểm so khuôn mặt</dt><dd>{s.matchScore.toFixed(3)} (ngưỡng {s.matchThreshold?.toFixed(3) ?? "—"})</dd></>}
      {s.spoofScore !== null && <><dt>Điểm người thật</dt><dd>{s.spoofScore.toFixed(3)}</dd></>}
      {detail.walletAddress && <><dt>Ví</dt><dd><Copyable value={detail.walletAddress} label="ví của tài khoản" /></dd></>}
      <dt>Gửi lúc</dt><dd>{time(s.submittedAt)}</dd>
    </dl>
    {flags.length > 0 && <div className="banner"><strong>Cần chú ý</strong><ul>{flags.map(flag => <li key={flag}>{flag}</li>)}</ul></div>}
    {detail.images.length > 0
      ? <div className="kyc-images">{detail.images.map(name => <KycImage key={name} token={token} id={id} name={name} />)}</div>
      : <p className="muted">{detail.imagesDeletedAt ? `Ảnh đã xoá lúc ${time(detail.imagesDeletedAt)}, sau khi có quyết định.` : "Không có ảnh."}</p>}
    {s.status === "PENDING" && <div className="kyc-decision">
      <label>Lý do (bắt buộc khi từ chối, 5–500 ký tự; người dùng sẽ thấy)<textarea value={note} maxLength={500} rows={3} onChange={event => setNote(event.target.value)} /></label>
      <div className="row"><button disabled={busy || (note.trim().length > 0 && !noteOk)} onClick={() => decide(true)}>Duyệt</button>
        <button className="secondary" disabled={busy || !noteOk} onClick={() => decide(false)}>Từ chối</button></div>
      <p className="muted">Quyết định xoá ngay ảnh CCCD và ảnh chân dung. Duyệt xong, xác minh ví trên chain ở bảng tài khoản bên dưới.</p>
    </div>}
    {detail.reviewNote && s.status !== "PENDING" && <p>Ghi chú: {detail.reviewNote}</p>}
    {detail.log.length > 0 && <><h4>Nhật ký duyệt</h4><ul className="kyc-log">{detail.log.map((entry, index) =>
      <li key={index}>{time(entry.at)} · <StatusBadge status={entry.decision} /> · {entry.adminEmail ?? "Hệ thống"}{entry.note && ` · ${entry.note}`}</li>)}</ul></>}
  </div>;
}

export default function AdminKycQueue({ token, busy, run, revision }: { token: string; busy: boolean; run: RunAction; revision: number }) {
  const [status, setStatus] = useState<string>("PENDING");
  const [rows, setRows] = useState<KycAdminRow[] | null>(null);
  const [error, setError] = useState("");
  const [open, setOpen] = useState<string | null>(null);
  const [reload, setReload] = useState(0);
  useEffect(() => {
    const controller = new AbortController();
    getKycQueue(token, status, controller.signal).then(value => {
      if (!Array.isArray(value) || !value.every(isRow)) throw new Error("Phản hồi không hợp lệ.");
      setRows(value); setError("");
    }).catch(failure => { if (!controller.signal.aborted) setError(errorMessage(failure)); });
    return () => controller.abort();
  }, [token, status, revision, reload]);
  return <section className="panel admin-kyc" aria-labelledby="admin-kyc-title">
    <div className="section-heading"><div><p className="page-eyebrow">XÁC MINH DANH TÍNH</p><h2 id="admin-kyc-title">Hồ sơ eKYC</h2>
      <p className="muted">Hồ sơ tải ảnh lên, nhập tay hoặc có điểm lưng chừng chờ Admin quyết định.</p></div></div>
    <div className="row" role="tablist">{TABS.map(([value, label]) =>
      <button key={value} role="tab" aria-selected={status === value} className={status === value ? "" : "secondary"} onClick={() => { setStatus(value); setOpen(null); setRows(null); }}>{label}</button>)}</div>
    {error && <p className="banner" role="alert">{error}</p>}
    {rows && rows.length === 0 && <p className="muted">Không có hồ sơ.</p>}
    {rows && rows.length > 0 && <ul className="kyc-queue">{rows.map(row => <li key={row.id}>
      <button className="kyc-row" aria-expanded={open === row.id} onClick={() => setOpen(open === row.id ? null : row.id)}>
        <span><strong>{row.fullName}</strong> · {row.email}</span>
        <span>{row.age !== null ? `${row.age} tuổi` : ""}{row.flags ? " · cần chú ý" : ""} · {time(row.reviewedAt ?? row.submittedAt)}</span>
      </button>
      {open === row.id && <Detail token={token} id={row.id} busy={busy} run={run} onDone={() => setReload(value => value + 1)} />}
    </li>)}</ul>}
  </section>;
}
