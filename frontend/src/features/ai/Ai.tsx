import { useEffect, useState } from "react";
import { getAiStatus, hideJob, moderateJobs, suggestCriteria, summarizeDispute } from "../../services/ai";
import type { DisputeSummary, ModerationResult } from "../../services/ai";
import { errorMessage } from "../../infrastructure/wallet/transactions";

// GĐ 13 (plan 12.4). Every AI result is a suggestion a person reads and edits; the buttons hide when AI is off.
export function useAiEnabled(token: string) {
  const [enabled, setEnabled] = useState(false);
  useEffect(() => {
    const controller = new AbortController();
    getAiStatus(token, controller.signal).then(value => setEnabled(!!value?.enabled)).catch(() => setEnabled(false));
    return () => controller.abort();
  }, [token]);
  return enabled;
}

const PRIVACY = "Chỉ nội dung công việc được gửi cho AI (Google Gemini); tên, email, số điện thoại, số CCCD, số tài khoản, ví và liên kết được che trước khi gửi.";

export function AiCriteriaButton({ token, read, apply }: { token: string; read: () => { title: string; description?: string; productType?: string; category?: string }; apply: (text: string) => void }) {
  const enabled = useAiEnabled(token);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");
  if (!enabled) return null;
  async function run() {
    const input = read();
    if (!input.title.trim()) { setMessage("Nhập tiêu đề hoặc nội dung công việc trước."); return; }
    setBusy(true); setMessage("");
    try {
      const value = await suggestCriteria(token, input);
      apply(value.criteria.map(item => `- ${item}`).join("\n"));
      setMessage(value.notice);
    } catch (failure) { setMessage(errorMessage(failure)); }
    finally { setBusy(false); }
  }
  return <div className="ai-assist">
    <button type="button" className="secondary compact-button" disabled={busy} onClick={() => void run()}>{busy ? "AI đang gợi ý…" : "Gợi ý tiêu chí bằng AI"}</button>
    <p className="small muted">{message || PRIVACY}</p>
  </div>;
}

export function DisputeSummaryPanel({ token, orderId }: { token: string; orderId: string }) {
  const enabled = useAiEnabled(token);
  const [summary, setSummary] = useState<DisputeSummary | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  if (!enabled) return null;
  async function run(refresh: boolean) {
    setBusy(true); setError("");
    try { setSummary(await summarizeDispute(token, orderId, refresh)); }
    catch (failure) { setError(errorMessage(failure)); }
    finally { setBusy(false); }
  }
  const list = (title: string, items: string[]) => items.length > 0 && <><h5>{title}</h5><ul className="small">{items.map((item, index) => <li key={index}>{item}</li>)}</ul></>;
  return <section className="ai-summary" aria-label="Tóm tắt tranh chấp bằng AI">
    <div className="section-heading"><h4>Tóm tắt bằng AI</h4>
      <button type="button" className="secondary compact-button" disabled={busy} onClick={() => void run(!!summary)}>{busy ? "Đang tóm tắt…" : summary ? "Tóm tắt lại" : "Tóm tắt tranh chấp"}</button></div>
    {error && <p className="banner" role="alert">{error}</p>}
    {summary ? <>
      <p>{summary.summary}</p>
      {list("Buyer nêu", summary.buyerPoints)}
      {list("Seller nêu", summary.sellerPoints)}
      {list("Đối chiếu tiêu chí", summary.criteriaCheck)}
      {list("Nên hỏi thêm", summary.openQuestions)}
      <p className="small muted">{summary.notice}</p>
    </> : <p className="small muted">{PRIVACY} AI không đưa ra phán quyết hay tỷ lệ chia tiền.</p>}
  </section>;
}

const CATEGORY: Record<string, string> = { exam: "Bài thi đang diễn ra", copyright: "Vi phạm bản quyền", crack: "Bẻ khoá, cheat", attack: "Công cụ tấn công, mã độc",
  offplatform: "Giao dịch ngoài sàn", personal: "Dữ liệu cá nhân người khác", other: "Khác" };

export function AdminModeration({ token }: { token: string }) {
  const enabled = useAiEnabled(token);
  const [result, setResult] = useState<ModerationResult | null>(null);
  const [hidden, setHidden] = useState<string[]>([]);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  if (!enabled) return null;
  async function act(action: () => Promise<void>) {
    setBusy(true); setError("");
    try { await action(); } catch (failure) { setError(errorMessage(failure)); } finally { setBusy(false); }
  }
  return <section className="panel admin-panel" aria-label="Kiểm duyệt yêu cầu bằng AI">
    <div className="section-heading"><div><p className="page-eyebrow">GĐ 13</p><h2>Kiểm duyệt yêu cầu bằng AI</h2>
      <p className="muted">AI đọc tối đa 20 yêu cầu đang mở mới nhất và đánh dấu bài có dấu hiệu vi phạm. Admin xem lại rồi mới ẩn. {PRIVACY}</p></div>
      <button type="button" disabled={busy} onClick={() => void act(async () => { setResult(await moderateJobs(token)); setHidden([]); })}>{busy ? "Đang kiểm tra…" : "Kiểm tra bằng AI"}</button></div>
    {error && <p className="banner" role="alert">{error}</p>}
    {result && <>
      <p>Đã kiểm tra {result.checked} yêu cầu, đánh dấu {result.flags.length}.</p>
      {result.flags.length > 0 && <ul className="moderation-list">{result.flags.map(flag => <li key={flag.jobId}>
        <strong>{flag.title}</strong> · {CATEGORY[flag.category] ?? flag.category}<br /><span className="small">{flag.reason}</span><br />
        {hidden.includes(flag.jobId) ? <span className="small">Đã ẩn.</span>
          : <button type="button" className="secondary compact-button" disabled={busy} onClick={() => void act(async () => { await hideJob(token, flag.jobId); setHidden(list => [...list, flag.jobId]); })}>Ẩn yêu cầu này</button>}
      </li>)}</ul>}
      <p className="small muted">{result.notice}</p>
    </>}
  </section>;
}
