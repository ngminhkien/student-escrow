import { useEffect, useState } from "react";
import type { FormEvent } from "react";
import type { JobOffer, JobPost, RunAction } from "../../domain/types";
import { acceptOffer, closeJob, getJob, submitOffer, withdrawOffer } from "../../services/jobs";
import { errorMessage } from "../../infrastructure/wallet/transactions";
import { durationText, formatPrice, JOB_STATUS_LABELS, OFFER_STATUS_LABELS, parsePriceVnd } from "../../domain/jobs";
import { PRODUCT_TYPES } from "../../domain/product";
import { categoryLabel } from "../../domain/analytics";
import StandardTermsPanel, { useStandardTerms } from "../orders/StandardTermsPanel";
import { StatusBadge } from "../../shared/ui/StatusBadge";
import { Icon } from "../../shared/ui/Icon";
import SellerProfileCard from "./SellerProfileCard";

export type JobDetailProps = {
  token: string; id: string; busy: boolean; run: RunAction; revision: number;
  onBack: () => void; onOpenOrder: (draftId: string) => void; onChanged?: () => void;
};

const when = (value: string) => new Date(value).toLocaleString("vi-VN");

// A request seen by its Buyer (every offer, pick one) or by a Seller (send, change or withdraw their own offer).
export default function JobDetail({ token, id, busy, run, revision, onBack, onOpenOrder, onChanged }: JobDetailProps) {
  const [job, setJob] = useState<JobPost | null>(null);
  const [error, setError] = useState("");
  const [reload, setReload] = useState(0);
  useEffect(() => {
    const controller = new AbortController();
    getJob(token, id, controller.signal).then(value => { setJob(value); setError(""); })
      .catch(failure => { if (!controller.signal.aborted) setError(errorMessage(failure)); });
    return () => controller.abort();
  }, [token, id, revision, reload]);
  const changed = (value: JobPost) => { setJob(value); onChanged?.(); };
  const refresh = () => setReload(value => value + 1);

  if (error && !job) return <section className="panel" aria-label="Chi tiết yêu cầu"><p className="banner" role="alert">{error}</p><button className="secondary" onClick={onBack}>Quay lại</button></section>;
  if (!job) return <p role="status">Đang tải yêu cầu…</p>;
  const product = PRODUCT_TYPES.find(item => item.value === job.productType)?.label ?? job.productType;
  return <section className="panel job-detail" aria-label="Chi tiết yêu cầu">
    <nav className="trade-navigation"><button className="text-button" onClick={onBack}><span aria-hidden="true">←</span> Quay lại danh sách</button>
      <button className="secondary compact-button" onClick={refresh}><Icon name="refresh" size={15} />Tải lại</button></nav>
    <div className="section-heading"><div><p className="page-eyebrow">YÊU CẦU CỦA {job.mine ? "BẠN" : job.buyerName.toUpperCase()}</p><h2>{job.title}</h2></div>
      <StatusBadge status={job.status} label={JOB_STATUS_LABELS[job.status]} /></div>
    <dl className="job-facts">
      <div><dt>Sản phẩm</dt><dd data-testid="job-product">{product}</dd></div>
      <div><dt>Loại dịch vụ</dt><dd>{categoryLabel(job.category)}</dd></div>
      <div><dt>Ngân sách tham khảo</dt><dd>{job.budgetVnd ? formatPrice(job.budgetVnd) : "Chưa nêu"}</dd></div>
      <div><dt>Thời gian mong muốn</dt><dd>{durationText(job.duration, job.durationUnit)}</dd></div>
      <div><dt>Thời gian nghiệm thu</dt><dd>{durationText(job.reviewDuration, job.durationUnit)}</dd></div>
      <div><dt>{job.status === "Open" ? "Nhận đề xuất đến" : "Đóng lúc"}</dt><dd>{when(job.expiresAt)}</dd></div>
      <div><dt>Số đề xuất</dt><dd data-testid="job-offer-count">{job.offerCount}</dd></div>
    </dl>
    <h3>Mô tả</h3><p className="pre-wrap">{job.description}</p>
    <h3>Tiêu chí nghiệm thu</h3><p className="pre-wrap">{job.acceptanceCriteria}</p>
    {job.draftId && <p className="banner" role="status">Đơn đã được tạo từ yêu cầu này. <button onClick={() => onOpenOrder(job.draftId!)}>Mở đơn</button></p>}
    {job.mine ? <BuyerOffers job={job} token={token} busy={busy} run={run} onChanged={changed} onOpenOrder={onOpenOrder} />
      : <SellerOffer job={job} token={token} busy={busy} run={run} onChanged={changed} />}
  </section>;
}

function BuyerOffers({ job, token, busy, run, onChanged, onOpenOrder }: { job: JobPost; token: string; busy: boolean; run: RunAction; onChanged: (job: JobPost) => void; onOpenOrder: (id: string) => void }) {
  const [picking, setPicking] = useState<JobOffer | null>(null);
  const [profileOf, setProfileOf] = useState<string | null>(null);
  const [agreed, setAgreed] = useState(false);
  const standard = useStandardTerms(token);
  const open = job.status === "Open";
  function pick() {
    const offer = picking;
    if (!offer || !standard.terms || !agreed) return;
    void run("Chọn đề xuất", async () => {
      const value = await acceptOffer(token, job.id, offer.id, { acceptedTermsVersion: standard.terms!.version, priceVnd: offer.priceVnd, duration: offer.duration });
      setPicking(null); onChanged(value);
      if (value.draftId) onOpenOrder(value.draftId);
    });
  }
  return <section className="job-offers" aria-label="Đề xuất đã nhận">
    <div className="section-heading"><h3>Đề xuất đã nhận</h3>
      {open && <button className="secondary" disabled={busy} onClick={() => void run("Đóng yêu cầu", async () => onChanged(await closeJob(token, job.id)))}>Đóng yêu cầu</button>}</div>
    {!job.offers.length && <p className="muted">Chưa có đề xuất nào.{open && " Seller sẽ thấy yêu cầu này trên Sàn."}</p>}
    {!!job.offers.length && <ul className="offer-list">{job.offers.map(offer => <li key={offer.id} className="offer-card" aria-label={`Đề xuất của ${offer.sellerName}`}>
      <div className="offer-head"><strong>{offer.sellerName}</strong><StatusBadge status={offer.status} label={OFFER_STATUS_LABELS[offer.status]} /></div>
      <p className="offer-price"><strong>{formatPrice(offer.priceVnd)}</strong> · {durationText(offer.duration, offer.durationUnit)}
        {offer.overBudget && <span className="over-budget" data-testid="over-budget">Vượt ngân sách</span>}</p>
      {offer.message && <p className="pre-wrap">{offer.message}</p>}
      <button type="button" className="secondary compact-button" aria-expanded={profileOf === offer.id} onClick={() => setProfileOf(value => value === offer.id ? null : offer.id)}>{profileOf === offer.id ? "Ẩn hồ sơ Seller" : "Xem hồ sơ Seller"}</button>
      {profileOf === offer.id && <SellerProfileCard token={token} jobId={job.id} offerId={offer.id} />}
      {open && offer.status === "Pending" && <button disabled={busy} onClick={() => { setPicking(offer); setAgreed(false); }}>Chọn đề xuất này</button>}
      {offer.status === "Accepted" && offer.draftId && <button className="secondary" onClick={() => onOpenOrder(offer.draftId!)}>Mở đơn</button>}
    </li>)}</ul>}
    {picking && open && <div className="offer-confirm" role="group" aria-label="Xác nhận chọn đề xuất">
      <h3>Chọn {picking.sellerName} với giá {formatPrice(picking.priceVnd)}</h3>
      <p className="muted">Hệ thống tạo bản nháp đơn với giá và thời gian này, Arbiter là Admin của nền tảng. Hạn giao tính từ bây giờ. Các đề xuất khác sẽ đóng. Bạn chưa cần có tiền, chỉ cần khi ký quỹ.</p>
      <StandardTermsPanel {...standard} agreed={agreed} onAgree={setAgreed} label="Tôi đã đọc và đồng ý với các điều khoản giao dịch trên." />
      <div className="row"><button disabled={busy || !agreed || !standard.terms} onClick={pick}>Xác nhận chọn và tạo đơn</button><button className="secondary" onClick={() => setPicking(null)}>Hủy</button></div>
    </div>}
  </section>;
}

function SellerOffer({ job, token, busy, run, onChanged }: { job: JobPost; token: string; busy: boolean; run: RunAction; onChanged: (job: JobPost) => void }) {
  const mine = job.myOffer;
  const [price, setPrice] = useState(mine ? String(mine.priceVnd) : job.budgetVnd ? String(job.budgetVnd) : "");
  const [error, setError] = useState("");
  const editable = job.status === "Open" && (!mine || mine.status === "Pending" || mine.status === "Withdrawn");
  const maxDuration = job.durationUnit === "minutes" ? 600 : 90;
  function send(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const data = new FormData(event.currentTarget);
    const priceVnd = parsePriceVnd(price);
    if (priceVnd === null) { setError("Giá phải từ 1.000 ₫ đến 10.000.000 ₫ và là bội số của 100 ₫."); return; }
    setError("");
    void run(mine && mine.status === "Pending" ? "Cập nhật đề xuất" : "Gửi đề xuất", async () => onChanged(await submitOffer(token, job.id,
      { priceVnd, duration: Number(data.get("duration")), message: String(data.get("message") ?? "") })));
  }
  const over = (() => { const value = parsePriceVnd(price); return value !== null && job.budgetVnd !== null && value > job.budgetVnd; })();
  return <section className="job-offers" aria-label="Đề xuất của bạn">
    <h3>Đề xuất của bạn</h3>
    {mine && <p>Trạng thái: <StatusBadge status={mine.status} label={OFFER_STATUS_LABELS[mine.status]} /> · {formatPrice(mine.priceVnd)} · {durationText(mine.duration, mine.durationUnit)}</p>}
    <p className="muted">Chỉ người đăng yêu cầu và bạn thấy giá, thời gian và lời nhắn. Seller khác chỉ thấy số lượng đề xuất.</p>
    {editable ? <form className="offer-form" onSubmit={send} aria-label="Gửi đề xuất">
      <div className="grid three">
        <label>Giá đề xuất (VND)<input name="price" inputMode="numeric" required value={price} onChange={event => setPrice(event.target.value)} aria-invalid={!!error} /></label>
        <label>Thời gian giao ({job.durationUnit === "minutes" ? "phút" : "ngày"})<input name="duration" type="number" required min={1} max={maxDuration} step={1} defaultValue={mine?.duration ?? job.duration} /></label>
      </div>
      {over && <p className="muted" role="note">Giá cao hơn ngân sách tham khảo; Buyer sẽ thấy đề xuất được đánh dấu vượt ngân sách.</p>}
      <label>Lời nhắn cho Buyer<textarea name="message" maxLength={2000} rows={3} defaultValue={mine?.message ?? ""} placeholder="Kinh nghiệm, cách làm, điều cần hỏi thêm…" /></label>
      {error && <p role="alert">{error}</p>}
      <div className="row"><button disabled={busy}>{mine && mine.status === "Pending" ? "Cập nhật đề xuất" : "Gửi đề xuất"}</button>
        {mine?.status === "Pending" && <button type="button" className="secondary" disabled={busy} onClick={() => void run("Rút đề xuất", async () => onChanged(await withdrawOffer(token, job.id)))}>Rút đề xuất</button>}</div>
    </form> : !mine && <p className="muted">Yêu cầu không còn nhận đề xuất.</p>}
  </section>;
}
