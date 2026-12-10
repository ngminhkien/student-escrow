import { useEffect, useState } from "react";
import { getDisputeDossier } from "../../services/orders";
import { errorMessage } from "../../wallet";
import { date } from "../../domain/rules";
import type { DisputeDossier } from "../../domain/types";
import Money from "../../shared/ui/Money";
import { DisputeSummaryPanel } from "../ai/Ai";

const when = (value: string) => new Date(value).toLocaleString("vi-VN", { hour: "2-digit", minute: "2-digit", day: "2-digit", month: "2-digit", year: "numeric" });
const kindText: Record<string, string> = { product: "Sản phẩm", evidence: "Bằng chứng" };
const statusText: Record<string, string> = { Pending: "Đang chờ", Accepted: "Đã đồng ý", Rejected: "Đã từ chối", Expired: "Hết hạn" };

// The Arbiter's view of one dispute (plan 4.9). The advisory risk score stays in its own Admin-only panel.
export default function OrderDossier({ token, orderId, revision }: { token: string; orderId: string; revision: string }) {
  const [dossier, setDossier] = useState<DisputeDossier | null>(null);
  const [error, setError] = useState("");
  useEffect(() => {
    const controller = new AbortController();
    getDisputeDossier(token, orderId, controller.signal).then(value => {
      // A side panel must never take the order page down with it.
      if (!Array.isArray(value?.files) || !Array.isArray(value?.downloads) || !Array.isArray(value?.events) || !Array.isArray(value?.addenda) || typeof value?.termsHash !== "string")
        throw new Error("Phản hồi không hợp lệ.");
      setDossier(value); setError("");
    })
      .catch(failure => { if (!controller.signal.aborted) { setDossier(null); setError(errorMessage(failure)); } });
    return () => controller.abort();
  }, [token, orderId, revision]);
  return <section className="order-dossier" aria-label="Hồ sơ tranh chấp">
    <h3>Hồ sơ tranh chấp</h3>
    <DisputeSummaryPanel token={token} orderId={orderId} />
    {error && <p className="small muted" role="status">Chưa tải được hồ sơ: {error}</p>}
    {!error && !dossier && <p className="small muted">Đang tải hồ sơ…</p>}
    {dossier && <>
      <h4>Lý do tranh chấp</h4>
      {dossier.dispute?.openedByRole
        ? <p><strong>{dossier.dispute.openedByRole} · {dossier.dispute.reasonLabel}</strong><br /><span className="pre-wrap">{dossier.dispute.detail}</span></p>
        : <p className="small muted">Bên mở tranh chấp chưa ghi lý do.</p>}
      {dossier.dispute?.rulingText && <p className="small"><strong>Phán quyết đã ghi:</strong> Seller {(dossier.dispute.rulingSellerShareBps ?? 0) / 100}% · {dossier.dispute.rulingText}</p>}

      <h4>Thỏa thuận gốc</h4>
      {dossier.jobTitle && <p className="small">Từ yêu cầu trên sàn: <strong>{dossier.jobTitle}</strong></p>}
      <dl className="dossier-terms">
        <dt>Số tiền</dt><dd><Money wei={dossier.amountWei} /></dd>
        <dt>Hạn giao</dt><dd>{date(dossier.deliveryDeadline)}</dd>
        <dt>Hạn phản hồi</dt><dd>{date(dossier.reviewDeadline ?? undefined)}</dd>
        <dt>Điều khoản</dt><dd>Bản {dossier.standardTermsVersion} · <span className="mono small">{dossier.termsHash.slice(0, 18)}…</span></dd>
      </dl>
      <details><summary>Mô tả và tiêu chí nghiệm thu</summary><p className="pre-wrap small">{dossier.description}</p><p className="pre-wrap small"><strong>Tiêu chí:</strong> {dossier.acceptanceCriteria}</p></details>
      {dossier.addenda.length > 0 && <details><summary>Đề xuất phát sinh ({dossier.addenda.length})</summary><ul className="small">{dossier.addenda.map((item, index) => <li key={index}>{item.proposerRole} · <Money wei={item.amountWei} /> · {statusText[item.status] ?? item.status}: {item.description}</li>)}</ul></details>}

      <h4>File và hash</h4>
      {dossier.files.length === 0 ? <p className="small muted">Chưa có file nào.</p> : <ul className="dossier-list small">{dossier.files.map(file => <li key={file.id}>
        <strong>{kindText[file.kind] ?? file.kind}</strong> · {file.fileName} · {file.uploadedByRole} · {when(file.createdAt)}<br />
        <span className="mono">SHA-256 {file.sha256.slice(0, 18)}…</span>
        {file.matchesDeliveryHash === true && <span> · khớp hash bàn giao trên chain</span>}
        {file.matchesDeliveryHash === false && <strong className="dossier-warn"> · KHÔNG khớp hash bàn giao trên chain</strong>}
      </li>)}</ul>}

      <h4>Lịch sử tải file</h4>
      {dossier.downloads.length === 0 ? <p className="small muted">Chưa ai tải file của đơn.</p> : <ul className="dossier-list small">{dossier.downloads.map((item, index) => <li key={index}>{item.role} tải {item.fileName} ({kindText[item.kind] ?? item.kind}) lúc {when(item.downloadedAt)}</li>)}</ul>}

      <h4>Sự kiện trên blockchain</h4>
      <ul className="dossier-list small">{dossier.events.map(item => <li key={item.transactionHash + item.name}>{item.name} · block {item.blockNumber}{item.blockTimestamp ? ` · ${date(item.blockTimestamp)}` : ""}</li>)}</ul>
      <p className="small muted">Trò chuyện: {dossier.messageCount} tin, trong đó {dossier.evidenceRequestCount} yêu cầu bổ sung bằng chứng.</p>
    </>}
  </section>;
}
