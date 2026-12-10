import { useEffect, useRef, useState } from "react";
import type { FormEvent } from "react";
import type { DurationUnit, JobPost, RunAction } from "../../domain/types";
import { createJob, jobSettings } from "../../services/jobs";
import { CRITERIA_TEMPLATES, PRODUCT_TYPES } from "../../domain/product";
import type { ProductType } from "../../domain/product";
import { ORDER_CATEGORIES } from "../../domain/analytics";
import { AiCriteriaButton } from "../ai/Ai";
import { JOB_MAX_DAYS, JOB_MAX_MINUTES, JOB_MAX_REVIEW_DAYS, parsePriceVnd } from "../../domain/jobs";

// The Buyer describes the work; Sellers answer with offers. No Seller, price or money is needed yet (plan 4.2).
export default function JobForm({ token, busy, run, onCreated, onCancel }: { token: string; busy: boolean; run: RunAction; onCreated: (job: JobPost) => void; onCancel: () => void }) {
  const [productType, setProductType] = useState<ProductType>("source");
  const [unit, setUnit] = useState<DurationUnit>("days");
  const form = useRef<HTMLFormElement>(null);
  const [allowMinutes, setAllowMinutes] = useState(false);
  const [openMinutes, setOpenMinutes] = useState(7 * 24 * 60);
  const [error, setError] = useState("");
  useEffect(() => {
    const controller = new AbortController();
    jobSettings(token, controller.signal).then(value => { setAllowMinutes(value.allowMinutes); setOpenMinutes(value.openMinutes); }).catch(() => undefined);
    return () => controller.abort();
  }, [token]);
  const minutes = unit === "minutes";
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const data = new FormData(event.currentTarget);
    const budgetText = String(data.get("budget") ?? "").trim();
    const budgetVnd = budgetText ? parsePriceVnd(budgetText) : null;
    if (budgetText && budgetVnd === null) { setError("Ngân sách phải từ 1.000 ₫ đến 10.000.000 ₫ và là bội số của 100 ₫."); return; }
    setError("");
    void run("Đăng yêu cầu", async () => onCreated(await createJob(token, {
      title: String(data.get("title") ?? ""), description: String(data.get("description") ?? ""), acceptanceCriteria: String(data.get("criteria") ?? ""),
      productType, category: String(data.get("category") ?? "other"), budgetVnd,
      duration: Number(data.get("duration")), reviewDuration: Number(data.get("review")), durationUnit: unit
    })));
  }
  const open = openMinutes % 1440 === 0 ? `${openMinutes / 1440} ngày` : `${openMinutes} phút`;
  return <section className="panel" aria-label="Đăng yêu cầu">
    <h2>Đăng yêu cầu mới</h2>
    <p className="muted">Yêu cầu nhận đề xuất trong {open}, sau đó tự đóng. Ngân sách chỉ để tham khảo. Khi bạn chọn một đề xuất, hệ thống tạo đơn ký quỹ với giá và thời gian của đề xuất đó.</p>
    <form ref={form} onSubmit={submit}>
      <label>Tiêu đề<input name="title" required maxLength={120} placeholder="Làm slide bảo vệ đồ án" /></label>
      <div className="grid three">
        <label>Sản phẩm bàn giao<select name="productType" value={productType} onChange={event => setProductType(event.target.value as ProductType)}>{PRODUCT_TYPES.map(item => <option key={item.value} value={item.value}>{item.label}</option>)}</select></label>
        <label>Loại dịch vụ<select name="category" defaultValue={productType === "document" ? "documents" : "programming"} key={productType}>{ORDER_CATEGORIES.map(item => <option key={item.value} value={item.value}>{item.label}</option>)}</select></label>
        <label>Ngân sách tham khảo (VND, không bắt buộc)<input name="budget" inputMode="numeric" placeholder="500000" /></label>
      </div>
      <label>Mô tả công việc<textarea name="description" required maxLength={3800} rows={5} placeholder="Phạm vi, yêu cầu, tài liệu tham khảo…" /></label>
      <label>Tiêu chí nghiệm thu<textarea key={productType} name="criteria" required maxLength={4000} rows={5} defaultValue={CRITERIA_TEMPLATES[productType]} /></label>
      <AiCriteriaButton token={token} read={() => { const data = new FormData(form.current!);
        return { title: String(data.get("title") ?? ""), description: String(data.get("description") ?? ""), productType, category: String(data.get("category") ?? "") }; }}
        apply={text => { const box = form.current?.elements.namedItem("criteria"); if (box instanceof HTMLTextAreaElement) box.value = text; }} />
      <div className="grid three">
        {allowMinutes && <label>Đơn vị thời gian<select name="unit" value={unit} onChange={event => setUnit(event.target.value as DurationUnit)}><option value="days">Ngày</option><option value="minutes">Phút (chế độ thử)</option></select></label>}
        <label>Thời gian giao mong muốn ({minutes ? "phút" : "ngày"})<input key={unit + "d"} name="duration" type="number" required min={1} max={minutes ? JOB_MAX_MINUTES : JOB_MAX_DAYS} step={1} defaultValue={minutes ? 30 : 7} /></label>
        <label>Thời gian nghiệm thu ({minutes ? "phút" : "ngày"})<input key={unit + "r"} name="review" type="number" required min={1} max={minutes ? JOB_MAX_MINUTES : JOB_MAX_REVIEW_DAYS} step={1} defaultValue={minutes ? 10 : 3} /></label>
      </div>
      {error && <p role="alert">{error}</p>}
      <div className="row"><button disabled={busy}>Đăng yêu cầu</button><button type="button" className="secondary" onClick={onCancel}>Hủy</button></div>
    </form>
  </section>;
}
