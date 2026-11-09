import { useEffect, useState } from "react";
import type { JobOffer, JobPost, RunAction } from "../../domain/types";
import { myJobs, myOffers, searchJobs } from "../../services/jobs";
import { errorMessage } from "../../infrastructure/wallet/transactions";
import { durationText, formatPrice, JOB_STATUS_LABELS, OFFER_STATUS_LABELS, parsePriceVnd } from "../../domain/jobs";
import { PRODUCT_TYPES } from "../../domain/product";
import { StatusBadge } from "../../shared/ui/StatusBadge";
import { Icon } from "../../shared/ui/Icon";
import JobDetail from "./JobDetail";
import JobForm from "./JobForm";

export type JobPageProps = { token: string; busy: boolean; run: RunAction; revision: number; onOpenOrder: (draftId: string) => void };

function useLoad<T>(load: (signal: AbortSignal) => Promise<T>, deps: unknown[]) {
  const [value, setValue] = useState<T | null>(null);
  const [error, setError] = useState("");
  const [reload, setReload] = useState(0);
  useEffect(() => {
    const controller = new AbortController();
    load(controller.signal).then(result => { setValue(result); setError(""); })
      .catch(failure => { if (!controller.signal.aborted) setError(errorMessage(failure)); });
    return () => controller.abort();
  }, [...deps, reload]);
  return { value, error, refresh: () => setReload(item => item + 1) };
}

function JobCards({ jobs, open }: { jobs: JobPost[]; open: (id: string) => void }) {
  return <ul className="job-list">{jobs.map(job => <li key={job.id} className="job-card">
    <div className="job-card-head"><h3>{job.title}</h3><StatusBadge status={job.status} label={JOB_STATUS_LABELS[job.status]} /></div>
    <p className="job-card-meta">{PRODUCT_TYPES.find(item => item.value === job.productType)?.label.replace(/ \(.*\)$/, "")} · {job.budgetVnd ? `Ngân sách ${formatPrice(job.budgetVnd)}` : "Chưa nêu ngân sách"} · {durationText(job.duration, job.durationUnit)} · {job.offerCount} đề xuất{job.mine ? "" : ` · ${job.buyerName}`}</p>
    <p className="job-card-text">{job.description.length > 220 ? job.description.slice(0, 220) + "…" : job.description}</p>
    <div className="row">{job.myOffer && <StatusBadge status={job.myOffer.status} label={`Đề xuất của bạn: ${OFFER_STATUS_LABELS[job.myOffer.status]}`} />}
      <button className="secondary" onClick={() => open(job.id)} aria-label={`Xem yêu cầu ${job.title}`}>Xem chi tiết</button></div>
  </li>)}</ul>;
}

// Sàn: open requests from other Buyers, searchable.
export function MarketPage(props: JobPageProps) {
  const [selected, setSelected] = useState("");
  const [creating, setCreating] = useState(false);
  const [filter, setFilter] = useState({ q: "", productType: "", maxBudget: "" });
  const [applied, setApplied] = useState(filter);
  const list = useLoad(signal => searchJobs(props.token, { q: applied.q, productType: applied.productType, maxBudgetVnd: parsePriceVnd(applied.maxBudget) }, signal),
    [props.token, props.revision, applied]);
  if (creating) return <JobForm token={props.token} busy={props.busy} run={props.run} onCancel={() => setCreating(false)} onCreated={job => { setCreating(false); setSelected(job.id); list.refresh(); }} />;
  if (selected) return <JobDetail {...props} id={selected} onBack={() => { setSelected(""); list.refresh(); }} />;
  return <section className="panel" aria-label="Sàn giao dịch">
    <div className="section-heading"><div><h2>Yêu cầu đang mở</h2><span className="small muted">Gửi đề xuất cho yêu cầu phù hợp, hoặc đăng yêu cầu của bạn.</span></div>
      <div className="row"><button className="secondary" onClick={list.refresh}><Icon name="refresh" size={16} />Tải lại</button><button onClick={() => setCreating(true)}><Icon name="plus" size={17} />Đăng yêu cầu</button></div></div>
    <form className="job-filter" role="search" onSubmit={event => { event.preventDefault(); setApplied(filter); }}>
      <label>Tìm kiếm<input value={filter.q} onChange={event => setFilter({ ...filter, q: event.target.value })} placeholder="Tiêu đề hoặc mô tả" /></label>
      <label>Sản phẩm<select value={filter.productType} onChange={event => setFilter({ ...filter, productType: event.target.value })}><option value="">Tất cả</option>{PRODUCT_TYPES.map(item => <option key={item.value} value={item.value}>{item.label.replace(/ \(.*\)$/, "")}</option>)}</select></label>
      <label>Ngân sách tối đa (VND)<input inputMode="numeric" value={filter.maxBudget} onChange={event => setFilter({ ...filter, maxBudget: event.target.value })} placeholder="Không giới hạn" /></label>
      <button className="secondary"><Icon name="search" size={16} />Lọc</button>
    </form>
    {list.error && <p className="banner" role="alert">{list.error}</p>}
    {!list.value && !list.error && <p role="status">Đang tải yêu cầu…</p>}
    {list.value && !list.value.length && <div className="empty-state"><Icon name="market" size={28} /><h3>Chưa có yêu cầu nào phù hợp</h3></div>}
    {!!list.value?.length && <JobCards jobs={list.value} open={setSelected} />}
  </section>;
}

function OfferRows({ offers, open }: { offers: JobOffer[]; open: (id: string) => void }) {
  return <ul className="job-list">{offers.map(offer => <li key={offer.id} className="job-card">
    <div className="job-card-head"><h3>{offer.jobTitle}</h3><StatusBadge status={offer.status} label={OFFER_STATUS_LABELS[offer.status]} /></div>
    <p className="job-card-meta">{formatPrice(offer.priceVnd)} · {durationText(offer.duration, offer.durationUnit)} · Yêu cầu: {JOB_STATUS_LABELS[offer.jobStatus]}</p>
    <button className="secondary" onClick={() => open(offer.jobPostId)} aria-label={`Xem yêu cầu ${offer.jobTitle}`}>Xem chi tiết</button>
  </li>)}</ul>;
}

// Công việc: the requests I posted and the offers I sent.
export function WorkPage(props: JobPageProps) {
  const [view, setView] = useState<"posted" | "offers">("posted");
  const [selected, setSelected] = useState("");
  const [creating, setCreating] = useState(false);
  const posted = useLoad(signal => myJobs(props.token, signal), [props.token, props.revision]);
  const offers = useLoad(signal => myOffers(props.token, signal), [props.token, props.revision]);
  const refresh = () => { posted.refresh(); offers.refresh(); };
  if (creating) return <JobForm token={props.token} busy={props.busy} run={props.run} onCancel={() => setCreating(false)} onCreated={job => { setCreating(false); setSelected(job.id); refresh(); }} />;
  if (selected) return <JobDetail {...props} id={selected} onBack={() => { setSelected(""); refresh(); }} onChanged={refresh} />;
  const current = view === "posted" ? posted : offers;
  return <section className="panel" aria-label="Công việc của tôi">
    <div className="section-heading"><h2>{view === "posted" ? "Yêu cầu tôi đăng" : "Đề xuất tôi gửi"}</h2>
      <div className="row"><button className="secondary" onClick={refresh}><Icon name="refresh" size={16} />Tải lại</button>{view === "posted" && <button onClick={() => setCreating(true)}><Icon name="plus" size={17} />Đăng yêu cầu</button>}</div></div>
    <div className="order-workspace-tabs" role="group" aria-label="Loại công việc">
      <button className={view === "posted" ? "" : "secondary"} aria-pressed={view === "posted"} onClick={() => setView("posted")}>Yêu cầu tôi đăng</button>
      <button className={view === "offers" ? "" : "secondary"} aria-pressed={view === "offers"} onClick={() => setView("offers")}>Đề xuất tôi gửi</button>
    </div>
    {current.error && <p className="banner" role="alert">{current.error}</p>}
    {!current.value && !current.error && <p role="status">Đang tải…</p>}
    {view === "posted" && posted.value && (posted.value.length ? <JobCards jobs={posted.value} open={setSelected} />
      : <div className="empty-state"><Icon name="briefcase" size={28} /><h3>Bạn chưa đăng yêu cầu nào</h3></div>)}
    {view === "offers" && offers.value && (offers.value.length ? <OfferRows offers={offers.value} open={setSelected} />
      : <div className="empty-state"><Icon name="briefcase" size={28} /><h3>Bạn chưa gửi đề xuất nào</h3><p className="muted">Tìm yêu cầu phù hợp ở tab Sàn.</p></div>)}
  </section>;
}
