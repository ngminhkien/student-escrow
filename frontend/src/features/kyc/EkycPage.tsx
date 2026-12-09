import { useEffect, useState } from "react";
import type { FormEvent } from "react";
import { getKyc, submitCccd, submitSelfie } from "../../services/account";
import { ApiError } from "../../infrastructure/http/errors";
import { errorMessage } from "../../infrastructure/wallet/transactions";
import { StatusBadge } from "../../shared/ui/StatusBadge";
import { Icon } from "../../shared/ui/Icon";
import WebcamCheck from "./WebcamCheck";
import type { Kyc, ManualCccd, RunAction } from "../../domain/types";

const ACCEPT = "image/jpeg,image/png,image/webp";

export const KYC_FLAGS: Record<string, string> = {
  "manual-entry": "Nhập tay vì không đọc được QR",
  "name-mismatch": "Tên trên CCCD khác tên tài khoản",
  edges: "Ảnh có thể bị cắt mất góc thẻ",
  "blurry-frames": "Có khung hình webcam bị mờ",
  "card-face-missing": "Không tìm thấy khuôn mặt trên ảnh CCCD",
  "selfie-face-missing": "Không tìm thấy khuôn mặt trong ảnh chân dung",
  "selfie-several-faces": "Ảnh chân dung có nhiều người",
  "match-low": "Khuôn mặt chưa khớp rõ với ảnh trên CCCD",
  "live-low": "Chưa chắc là người thật trước camera",
  "live-unknown": "Không đo được điểm người thật",
  "models-missing": "Máy chủ chưa cài mô hình khuôn mặt",
  "face-check-error": "Lỗi khi chạy mô hình khuôn mặt"
};
export const flagLabels = (flags?: string | null) => (flags ?? "").split(",").filter(Boolean).map(flag => KYC_FLAGS[flag] ?? flag);

export function formatDate(value?: string | null) {
  if (!value) return "—";
  const [y, m, d] = value.slice(0, 10).split("-");
  return `${d}/${m}/${y}`;
}

function Preview({ file, alt }: { file: File | null; alt: string }) {
  const [url, setUrl] = useState("");
  useEffect(() => {
    if (!file) { setUrl(""); return; }
    const next = URL.createObjectURL(file);
    setUrl(next);
    return () => URL.revokeObjectURL(next);
  }, [file]);
  return url ? <img className="ekyc-preview" src={url} alt={alt} /> : <div className="ekyc-preview empty" aria-hidden="true"><Icon name="upload" size={28} /></div>;
}

// Plan 12.5: shown right after sign-up and from the account page. Step 1 reads the CCCD; step 2 takes the face.
export default function EkycPage({ token, busy, run, onClose, onChange }: { token: string; busy: boolean; run: RunAction; onClose: () => void; onChange?: (kyc: Kyc) => void }) {
  const [kyc, setKyc] = useState<Kyc | null>(null);
  const [loadError, setLoadError] = useState("");
  const [error, setError] = useState("");
  const [front, setFront] = useState<File | null>(null);
  const [back, setBack] = useState<File | null>(null);
  const [selfie, setSelfie] = useState<File | null>(null);
  const [manual, setManual] = useState(false);
  const [retake, setRetake] = useState(false);
  // Option A (webcam challenges) first; option B (uploaded selfie) when the camera cannot be used or the user prefers it.
  const [upload, setUpload] = useState(false);
  const [fallbackReason, setFallbackReason] = useState("");

  useEffect(() => {
    const controller = new AbortController();
    getKyc(token, controller.signal).then(value => { setKyc(value); setLoadError(""); })
      .catch(failure => { if (!controller.signal.aborted) setLoadError(errorMessage(failure)); });
    return () => controller.abort();
  }, [token]);

  const update = (value: Kyc) => { setKyc(value); onChange?.(value); setError(""); setRetake(false); };

  function sendCard(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!front || !back) return;
    const data = new FormData(event.currentTarget);
    const typed: ManualCccd | undefined = manual ? { number: String(data.get("number") ?? "").trim(), fullName: String(data.get("fullName") ?? "").trim(), dateOfBirth: String(data.get("dateOfBirth") ?? "") } : undefined;
    void run("Gửi ảnh CCCD", async () => {
      try { update(await submitCccd(token, front, back, typed)); setManual(false); }
      catch (failure) {
        if (failure instanceof ApiError && failure.code === "QR_UNREADABLE") setManual(true);
        setError(errorMessage(failure));
        throw failure;
      }
    }, { inlineError: true });
  }

  function sendSelfie(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!selfie) return;
    void run("Gửi ảnh chân dung", async () => {
      try { update(await submitSelfie(token, selfie)); }
      catch (failure) { setError(errorMessage(failure)); throw failure; }
    }, { inlineError: true });
  }

  const status = kyc?.status ?? "NOT_SUBMITTED";
  const showCard = status === "NOT_SUBMITTED" || status === "REJECTED" || (status === "DRAFT" && retake);
  const flags = flagLabels(kyc?.flags);

  return <section className="panel ekyc-page" aria-labelledby="ekyc-title">
    <div className="section-heading"><div><p className="page-eyebrow">XÁC MINH DANH TÍNH</p><h2 id="ekyc-title">Xác minh bằng CCCD</h2>
      <p className="muted">Bắt buộc đủ 18 tuổi. Mỗi CCCD chỉ dùng cho một tài khoản.</p></div>
      <span className="surface-icon"><Icon name="shield" size={26} /></span></div>
    <ol className="ekyc-steps" aria-label="Các bước">
      <li className={status === "NOT_SUBMITTED" || status === "REJECTED" ? "current" : "done"}>1 · Ảnh CCCD</li>
      <li className={status === "DRAFT" ? "current" : status === "PENDING" || status === "VERIFIED" ? "done" : ""}>2 · Ảnh chân dung</li>
      <li className={status === "PENDING" ? "current" : status === "VERIFIED" ? "done" : ""}>3 · Kết quả</li>
    </ol>
    {loadError && <p className="banner" role="alert">{loadError}</p>}
    {kyc && <p>Trạng thái: <StatusBadge status={status} /></p>}

    {status === "REJECTED" && <div className="banner" role="status"><strong>Hồ sơ trước bị từ chối{kyc?.reasonLabel ? `: ${kyc.reasonLabel}` : ""}.</strong>
      {kyc?.reviewNote && <p>Lý do của Admin: {kyc.reviewNote}</p>}
      {kyc?.reasonCode !== "UNDERAGE" && <p>Bạn có thể gửi lại.</p>}</div>}

    {(status === "DRAFT" || status === "PENDING" || status === "VERIFIED") && kyc && <dl className="ekyc-read">
      <dt>Họ tên trên CCCD</dt><dd>{kyc.fullName}</dd>
      <dt>Ngày sinh</dt><dd>{formatDate(kyc.dateOfBirth)}</dd>
      <dt>Số CCCD</dt><dd>•••• •••• {kyc.cccdLast4}</dd>
      <dt>Cách đọc</dt><dd>{kyc.qrRead ? "Đọc từ mã QR" : "Nhập tay"}</dd>
      {flags.length > 0 && <><dt>Cần Admin xem</dt><dd><ul>{flags.map(flag => <li key={flag}>{flag}</li>)}</ul></dd></>}
    </dl>}

    {showCard && kyc && <form className="ekyc-form" onSubmit={sendCard}>
      <h3>Bước 1: Ảnh hai mặt CCCD</h3>
      <p className="muted">Chụp bằng điện thoại, đặt thẻ trên nền tối, đủ sáng, thấy đủ 4 góc và mã QR rõ nét. Không chụp qua màn hình.</p>
      <div className="ekyc-pair">
        <label>Mặt trước (có mã QR)<input type="file" name="front" accept={ACCEPT} required onChange={event => setFront(event.target.files?.[0] ?? null)} /><Preview file={front} alt="Xem trước mặt trước CCCD" /></label>
        <label>Mặt sau<input type="file" name="back" accept={ACCEPT} required onChange={event => setBack(event.target.files?.[0] ?? null)} /><Preview file={back} alt="Xem trước mặt sau CCCD" /></label>
      </div>
      {manual && <fieldset className="ekyc-manual"><legend>Nhập thông tin trên CCCD</legend>
        <p className="muted">Không đọc được mã QR. Bạn có thể chụp lại, hoặc nhập thông tin dưới đây; hồ sơ nhập tay luôn được Admin duyệt.</p>
        <label>Số CCCD<input name="number" inputMode="numeric" pattern="[0-9]{12}" maxLength={12} required autoComplete="off" /></label>
        <label>Họ tên như trên thẻ<input name="fullName" minLength={2} maxLength={100} required autoComplete="off" /></label>
        <label>Ngày sinh<input name="dateOfBirth" type="date" required /></label>
      </fieldset>}
      {error && <p className="banner" role="alert">{error}</p>}
      <div className="row"><button disabled={busy || !front || !back}>{manual ? "Gửi ảnh và thông tin" : "Gửi ảnh CCCD"}</button>
        {status === "DRAFT" && <button type="button" className="secondary" onClick={() => setRetake(false)}>Huỷ</button>}</div>
    </form>}

    {status === "DRAFT" && !retake && !upload && <section className="ekyc-form" aria-labelledby="ekyc-webcam-title">
      <h3 id="ekyc-webcam-title">Bước 2: Kiểm tra khuôn mặt bằng webcam</h3>
      <p className="muted">Ngồi nơi đủ sáng, bỏ kính râm và khẩu trang, đưa mặt vào khung. Bấm Bắt đầu rồi làm lần lượt 3 thử thách hiện trên màn hình: quay trái, quay phải, chớp mắt (thứ tự ngẫu nhiên). Hệ thống giữ 5 khung hình.</p>
      <WebcamCheck token={token} busy={busy} run={run} onDone={update} onFallback={reason => { setUpload(true); setFallbackReason(reason); setError(""); }} />
      <div className="row"><button type="button" className="secondary" disabled={busy} onClick={() => { setRetake(true); setError(""); }}>Chụp lại CCCD</button></div>
    </section>}

    {status === "DRAFT" && !retake && upload && <form className="ekyc-form" onSubmit={sendSelfie}>
      <h3>Bước 2: Ảnh chân dung</h3>
      {fallbackReason && <p className="banner" role="status">{fallbackReason}</p>}
      <p className="muted">Chụp thẳng mặt, đủ sáng, không đeo kính râm hay khẩu trang. Ảnh tải lên không được tự duyệt: Admin sẽ so với ảnh trên CCCD.</p>
      <label>Ảnh chân dung<input type="file" name="selfie" accept={ACCEPT} capture="user" required onChange={event => setSelfie(event.target.files?.[0] ?? null)} /><Preview file={selfie} alt="Xem trước ảnh chân dung" /></label>
      {error && <p className="banner" role="alert">{error}</p>}
      <div className="row"><button disabled={busy || !selfie}>Gửi ảnh chân dung</button>
        <button type="button" className="secondary" disabled={busy} onClick={() => { setUpload(false); setFallbackReason(""); setError(""); }}>Dùng webcam</button>
        <button type="button" className="secondary" disabled={busy} onClick={() => { setRetake(true); setError(""); }}>Chụp lại CCCD</button></div>
    </form>}

    {status === "PENDING" && <p role="status">Hồ sơ đang chờ Admin duyệt. Bạn vẫn dùng được các chức năng không cần xác minh.</p>}
    {status === "VERIFIED" && <p role="status">Danh tính đã được xác minh. Để tạo và ký quỹ đơn, Admin còn cần xác minh ví của bạn trên chain.</p>}

    <p className="muted ekyc-privacy">Trình duyệt chỉ hướng dẫn các thử thách; 5 khung hình được gửi lên máy chủ, nơi các mô hình chạy ngay trên máy (không gửi ra Internet) kiểm tra lại thử thách, chống ảnh giả và so khuôn mặt với ảnh trên CCCD. Đạt rõ ràng thì được xác minh ngay; lưng chừng thì chờ Admin. Ảnh được mã hoá và xoá ngay khi có kết quả. Hệ thống chỉ giữ họ tên, ngày sinh và 4 số cuối CCCD; không lưu đặc trưng khuôn mặt. Bản demo: các bước kiểm tra chưa được chứng nhận.</p>
    <div className="row"><button type="button" className="secondary" onClick={onClose}>{status === "NOT_SUBMITTED" || status === "DRAFT" ? "Để sau" : "Đóng"}</button></div>
  </section>;
}
