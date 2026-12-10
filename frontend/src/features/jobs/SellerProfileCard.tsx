import { useEffect, useState } from "react";
import { getSellerProfile } from "../../services/jobs";
import { errorMessage } from "../../infrastructure/wallet/transactions";
import { categoryLabel } from "../../domain/analytics";
import { states } from "../../domain/rules";
import type { SellerProfile } from "../../domain/types";
import Money from "../../shared/ui/Money";

// GĐ 8 (plan 6): helps the Buyer choose. Figures come from orders on the current chain, so they restart after each demo reset.
export default function SellerProfileCard({ token, jobId, offerId }: { token: string; jobId: string; offerId: string }) {
  const [profile, setProfile] = useState<SellerProfile | null>(null);
  const [error, setError] = useState("");
  useEffect(() => {
    const controller = new AbortController();
    getSellerProfile(token, jobId, offerId, controller.signal).then(setProfile).catch(failure => { if (!controller.signal.aborted) setError(errorMessage(failure)); });
    return () => controller.abort();
  }, [token, jobId, offerId]);
  if (error) return <p className="banner" role="alert">{error}</p>;
  if (!profile) return <p className="muted" role="status">Đang tải hồ sơ…</p>;
  return <div className="seller-profile" aria-label={`Hồ sơ ${profile.fullName}`}>
    <p className="small">{profile.kycVerified ? "Đã xác minh danh tính" : "Chưa xác minh danh tính"} · tham gia từ {new Date(profile.memberSince).toLocaleDateString("vi-VN")}</p>
    {profile.orders === 0 ? <p className="small muted">Chưa có đơn nào với vai trò Seller.</p> : <>
      <dl className="seller-stats">
        <div><dt>Tỷ lệ hoàn thành</dt><dd>{profile.completionPercent === null ? "Chưa có đơn kết thúc" : `${profile.completionPercent}%`}</dd></div>
        <div><dt>Hoàn thành</dt><dd>{profile.completed}</dd></div>
        <div><dt>Đang làm</dt><dd>{profile.active}</dd></div>
        <div><dt>Tranh chấp</dt><dd>{profile.disputed}</dd></div>
        <div><dt>Hoàn tiền</dt><dd>{profile.refunded}</dd></div>
        <div><dt>Đã nhận qua đơn hoàn thành</dt><dd><Money wei={profile.completedVolumeWei} /></dd></div>
      </dl>
      {profile.recent.length > 0 && <ul className="small">{profile.recent.map((item, index) => <li key={index}>{categoryLabel(item.category ?? "") || "Đơn"} · {states[item.state] ?? item.state} · <Money wei={item.amountWei} /></li>)}</ul>}
    </>}
    <p className="small muted">Tính từ các đơn trên blockchain hiện tại (hoàn thành ÷ đơn đã kết thúc có tiền: hoàn thành, phân xử, hoàn tiền).</p>
  </div>;
}
