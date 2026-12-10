import { useEffect, useState } from "react";
import { calibrateKyc, getKycScores, getKycThresholds, saveKycThresholds } from "../../services/admin";
import type { CalibrationPersonInput } from "../../services/admin";
import { errorMessage } from "../../infrastructure/wallet/transactions";
import { fitImage } from "../../infrastructure/images";
import { StatusBadge } from "../../shared/ui/StatusBadge";
import { flagLabels } from "../kyc/EkycPage";
import type { CalibrationResult, FaceThresholds, KycScoreRow, RunAction, ThresholdState } from "../../domain/types";

// Plan 12.5, 12d: the face thresholds in force, a tool that scores the team's own photos to suggest new ones, and the
// scores of attempts already made. Calibration photos are scored in memory on the server and never stored.
const FIELDS: { key: keyof FaceThresholds; label: string; hint: string }[] = [
  { key: "matchPassAt", label: "Duyệt ngay khi điểm khớp ≥", hint: "So khuôn mặt webcam với ảnh trên CCCD (cosine, cùng người thường 0,4–0,8, khác người gần 0)." },
  { key: "matchRejectBelow", label: "Từ chối khi điểm khớp <", hint: "Thấp hơn mức này coi là người khác." },
  { key: "livePassAt", label: "Duyệt ngay khi điểm người thật ≥", hint: "0 = ảnh in hoặc màn hình, 1 = người thật trước camera." },
  { key: "liveRejectBelow", label: "Từ chối khi điểm người thật <", hint: "Thấp hơn mức này coi là ảnh giả." },
  { key: "sameSessionAt", label: "Cùng một người suốt phiên khi ≥", hint: "So khung cuối và khung chớp mắt với khung đầu; thấp hơn là đổi người giữa chừng." },
  { key: "frontalWithin", label: "Nhìn thẳng: lệch tối đa", hint: "Hướng mặt 0,5 là nhìn thẳng; khung đầu và cuối phải lệch không quá mức này." },
  { key: "turnAt", label: "Quay mặt: lệch tối thiểu", hint: "Khung quay trái/phải phải lệch khỏi 0,5 ít nhất mức này, đúng chiều." },
  { key: "blinkRatio", label: "Chớp mắt: độ mở mắt ≤ tỷ lệ", hint: "Khung chớp mắt phải có độ mở mắt nhỏ hơn tỷ lệ này so với lúc nhìn thẳng." }
];
const MAX_SIDE = 2000;
const score = (value: number | null | undefined) => value === null || value === undefined ? "—" : value.toFixed(3);
const time = (value: string) => new Date(value).toLocaleString("vi-VN");

// The server keeps photos at 2000 px, so calibration photos are sent at that size.
const shrink = (file: File) => fitImage(file, MAX_SIDE);

type Person = { label: string; card: File | null; photos: File[] };
const emptyPerson = (): Person => ({ label: "", card: null, photos: [] });

function Rules({ t }: { t: FaceThresholds }) {
  return <div className="kyc-rules">
    <h3>Server quyết định thế nào (với bước webcam)</h3>
    <ol>
      <li><strong>Duyệt ngay</strong> khi điểm người thật ≥ {score(t.livePassAt)}, điểm khớp CCCD ≥ {score(t.matchPassAt)}, và hồ sơ không có điểm nào cần chú ý (nhập tay, khác tên, ảnh mờ…).</li>
      <li><strong>Từ chối ngay</strong> khi điểm người thật &lt; {score(t.liveRejectBelow)} (ảnh in, màn hình), điểm khớp &lt; {score(t.matchRejectBelow)} (người khác), hoặc khuôn mặt đổi giữa các khung. Người dùng làm lại từ ảnh CCCD.</li>
      <li><strong>Cho làm lại bước webcam</strong> khi server không thấy đủ thử thách (quay trái, quay phải, chớp mắt, nhìn thẳng). Không cần tải lại CCCD, lượt đó không được lưu.</li>
      <li><strong>Chờ Admin</strong> với mọi trường hợp còn lại, kèm điểm số.</li>
      <li><strong>Ảnh tải lên</strong> thay cho webcam luôn chờ Admin; mô hình chỉ cho điểm tham khảo.</li>
    </ol>
  </div>;
}

export default function AdminKycCalibration({ token, busy, run }: { token: string; busy: boolean; run: RunAction }) {
  const [state, setState] = useState<ThresholdState | null>(null);
  const [form, setForm] = useState<Record<keyof FaceThresholds, string> | null>(null);
  const [note, setNote] = useState("");
  const [scores, setScores] = useState<KycScoreRow[]>([]);
  const [people, setPeople] = useState<Person[]>([emptyPerson(), emptyPerson()]);
  const [fakes, setFakes] = useState<File[]>([]);
  const [result, setResult] = useState<CalibrationResult | null>(null);
  const [error, setError] = useState("");
  const [reload, setReload] = useState(0);

  const fill = (t: FaceThresholds) => setForm(Object.fromEntries(FIELDS.map(({ key }) => [key, String(t[key])])) as Record<keyof FaceThresholds, string>);
  useEffect(() => {
    const controller = new AbortController();
    Promise.all([getKycThresholds(token, controller.signal), getKycScores(token, controller.signal)]).then(([next, rows]) => {
      if (!next?.current || !next.defaults || !Array.isArray(next.history)) throw new Error("Phản hồi ngưỡng eKYC không hợp lệ.");
      setState(next); fill(next.current); setScores(Array.isArray(rows) ? rows : []); setError("");
    }).catch(failure => { if (!controller.signal.aborted) setError(errorMessage(failure)); });
    return () => controller.abort();
  }, [token, reload]);

  const parsed = form && Object.fromEntries(FIELDS.map(({ key }) => [key, Number(form[key].replace(",", "."))])) as FaceThresholds;
  const valid = !!parsed && FIELDS.every(({ key }) => Number.isFinite(parsed[key]));
  const save = () => parsed && void run("Lưu ngưỡng eKYC", async () => {
    try { const next = await saveKycThresholds(token, parsed, note); setState(next); fill(next.current); setNote(""); setError(""); }
    catch (failure) { setError(errorMessage(failure)); throw failure; }
  }, { inlineError: true });
  const ready = people.some(person => person.label.trim() && (person.card || person.photos.length)) || fakes.length > 0;
  const calibrate = () => void run("So khớp ảnh hiệu chỉnh", async () => {
    try {
      const inputs: CalibrationPersonInput[] = [];
      for (const person of people.filter(item => item.label.trim() || item.card || item.photos.length))
        inputs.push({ label: person.label, card: person.card && await shrink(person.card),
          photos: await Promise.all(person.photos.map(async photo => ({ name: photo.name, blob: await shrink(photo) }))) });
      const fakeInputs = await Promise.all(fakes.map(async fake => ({ name: fake.name, blob: await shrink(fake) })));
      setResult(await calibrateKyc(token, inputs, fakeInputs)); setError("");
    } catch (failure) { setError(errorMessage(failure)); throw failure; }
  }, { inlineError: true });
  const update = (index: number, change: Partial<Person>) => setPeople(list => list.map((person, i) => i === index ? { ...person, ...change } : person));

  return <section className="panel admin-kyc-calibration" aria-labelledby="kyc-calibration-title">
    <div className="section-heading"><div><p className="page-eyebrow">XÁC MINH DANH TÍNH</p><h2 id="kyc-calibration-title">Hiệu chỉnh ngưỡng eKYC</h2>
      <p className="muted">Ngưỡng quyết định tự động của mô hình khuôn mặt. Đổi ở đây áp dụng ngay cho lượt kế tiếp, không cần khởi động lại.</p></div></div>
    {error && <p className="banner" role="alert">{error}</p>}
    {state && !state.modelsReady && <p className="banner" role="status">Máy chủ chưa cài mô hình khuôn mặt: mọi hồ sơ đang chờ Admin. Chạy <code>scripts/fetch-kyc-models.ps1</code> rồi khởi động lại API.</p>}
    {state && <Rules t={state.current} />}

    {form && state && <form className="kyc-thresholds" onSubmit={event => { event.preventDefault(); save(); }}>
      <h3>Ngưỡng đang dùng</h3>
      <p className="muted">{state.fromAdmin && state.history[0] ? `Do ${state.history[0].adminEmail ?? "Admin"} đặt lúc ${time(state.history[0].at)}.` : "Giá trị mặc định trong appsettings (Kyc:Face)."}</p>
      <div className="kyc-threshold-grid">{FIELDS.map(({ key, label, hint }) =>
        <label key={key} title={hint}>{label}<input inputMode="decimal" value={form[key]} onChange={event => setForm({ ...form, [key]: event.target.value })} />
          <small className="muted">{hint}</small></label>)}</div>
      <label>Ghi chú (không bắt buộc)<input value={note} maxLength={500} onChange={event => setNote(event.target.value)} /></label>
      <div className="row"><button disabled={busy || !valid}>Lưu ngưỡng</button>
        <button type="button" className="secondary" disabled={busy} onClick={() => fill(state.defaults)}>Điền giá trị mặc định</button></div>
      {state.history.length > 0 && <details><summary>Lịch sử thay đổi ({state.history.length})</summary><ul className="kyc-log">{state.history.map((entry, index) =>
        <li key={index}>{time(entry.at)} · {entry.adminEmail ?? "Admin"} · khớp ≥ {score(entry.thresholds.matchPassAt)} / &lt; {score(entry.thresholds.matchRejectBelow)} · người thật ≥ {score(entry.thresholds.livePassAt)} / &lt; {score(entry.thresholds.liveRejectBelow)}{entry.note && ` · ${entry.note}`}</li>)}</ul></details>}
    </form>}

    <div className="kyc-calibration-tool">
      <h3>So khớp ảnh của nhóm để đề xuất ngưỡng</h3>
      <p className="muted">Mỗi người: ảnh mặt trước CCCD và 1–5 ảnh khuôn mặt chụp bằng webcam hoặc điện thoại. Thêm ảnh giả (chụp lại ảnh in hoặc màn hình có mặt người) để đo điểm người thật. Ảnh chỉ được chấm điểm trong bộ nhớ, không lưu lại.</p>
      {people.map((person, index) => <fieldset key={index} className="kyc-person"><legend>Người {index + 1}</legend>
        <label>Tên ngắn<input value={person.label} maxLength={40} onChange={event => update(index, { label: event.target.value })} /></label>
        <label>Ảnh mặt trước CCCD<input type="file" accept="image/*" aria-label={`CCCD người ${index + 1}`} onChange={event => update(index, { card: event.target.files?.[0] ?? null })} /></label>
        <label>Ảnh khuôn mặt (tối đa 5)<input type="file" accept="image/*" multiple aria-label={`Ảnh khuôn mặt người ${index + 1}`} onChange={event => update(index, { photos: Array.from(event.target.files ?? []).slice(0, 5) })} /></label>
        {people.length > 1 && <button type="button" className="secondary" onClick={() => setPeople(list => list.filter((_, i) => i !== index))}>Bỏ người này</button>}
      </fieldset>)}
      <div className="row">{people.length < 10 && <button type="button" className="secondary" onClick={() => setPeople(list => [...list, emptyPerson()])}>Thêm người</button>}</div>
      <label>Ảnh giả: ảnh in hoặc màn hình (tối đa 10)<input type="file" accept="image/*" multiple aria-label="Ảnh giả" onChange={event => setFakes(Array.from(event.target.files ?? []).slice(0, 10))} /></label>
      <div className="row"><button type="button" disabled={busy || !ready} onClick={calibrate}>Chấm điểm và đề xuất</button></div>
    </div>

    {result && <div className="kyc-calibration-result">
      <h3>Kết quả</h3>
      <div className="table-scroll"><table>
        <thead><tr><th>Người</th><th>Ảnh</th><th>Số mặt</th><th>Người thật</th><th>Khớp CCCD của mình</th><th>Cao nhất với CCCD người khác</th></tr></thead>
        <tbody>{result.people.flatMap(person => person.photos.length === 0
          ? [<tr key={person.label}><td>{person.label}</td><td colSpan={5}>{person.cardFace ? "Chỉ có CCCD" : "Không thấy khuôn mặt trên CCCD"}</td></tr>]
          : person.photos.map((photo, index) => <tr key={`${person.label}-${index}`}><td>{person.label}{!person.cardFace && " (không thấy mặt trên CCCD)"}</td><td>{photo.name}</td><td>{photo.faces}</td>
            <td>{score(photo.live)}</td><td>{score(photo.genuine)}</td><td>{score(photo.bestImpostor)}{photo.bestImpostorOf && ` (${photo.bestImpostorOf})`}</td></tr>))}
          {result.fakes.map((fake, index) => <tr key={`fake-${index}`}><td>Ảnh giả</td><td>{fake.name}</td><td>{fake.faces}</td><td>{score(fake.live)}</td><td>—</td><td>—</td></tr>)}</tbody>
      </table></div>
      <ul className="kyc-spread">
        <li>Cùng người: {result.suggestion.genuine.count} cặp, thấp nhất {score(result.suggestion.genuine.min)}, cao nhất {score(result.suggestion.genuine.max)}</li>
        <li>Khác người: {result.suggestion.impostor.count} cặp, cao nhất {score(result.suggestion.impostor.max)}</li>
        <li>Người thật: {result.suggestion.real.count} ảnh, thấp nhất {score(result.suggestion.real.min)}</li>
        <li>Ảnh giả: {result.suggestion.fake.count} ảnh, cao nhất {score(result.suggestion.fake.max)}</li>
      </ul>
      <p><strong>Đề xuất:</strong> duyệt khi khớp ≥ {score(result.suggestion.thresholds.matchPassAt)}, từ chối khi khớp &lt; {score(result.suggestion.thresholds.matchRejectBelow)};
        duyệt khi người thật ≥ {score(result.suggestion.thresholds.livePassAt)}, từ chối khi &lt; {score(result.suggestion.thresholds.liveRejectBelow)}.</p>
      {result.suggestion.notes.length > 0 && <ul>{result.suggestion.notes.map(item => <li key={item}>{item}</li>)}</ul>}
      <div className="row"><button type="button" className="secondary" onClick={() => { fill(result.suggestion.thresholds); setNote("Theo đề xuất hiệu chỉnh"); }}>Điền ngưỡng đề xuất vào ô trên</button></div>
    </div>}

    <details className="kyc-scores"><summary>Điểm các lượt eKYC đã chạy ({scores.length})</summary>
      {scores.length === 0 ? <p className="muted">Chưa có lượt nào có điểm.</p> : <div className="table-scroll"><table>
        <thead><tr><th>Lúc</th><th>Tài khoản</th><th>Cách</th><th>Kết quả</th><th>Người thật</th><th>Khớp</th><th>Cần chú ý</th></tr></thead>
        <tbody>{scores.map(row => <tr key={row.id}><td>{time(row.at)}</td><td>{row.email}</td><td>{row.method === "Webcam" ? "Webcam" : "Tải ảnh"}</td>
          <td><StatusBadge status={row.status} />{row.reasonCode && ` · ${row.reasonCode}`}</td>
          <td>{score(row.live)}</td><td>{score(row.match)}</td><td>{flagLabels(row.flags).join("; ") || "—"}</td></tr>)}</tbody>
      </table></div>}
      <div className="row"><button type="button" className="secondary" onClick={() => setReload(value => value + 1)}>Tải lại</button></div>
    </details>
  </section>;
}
