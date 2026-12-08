import { useEffect, useRef, useState } from "react";
import { getLinkedWallet, getKyc, createWalletChallenge, linkWallet } from "../../services/account";
import EkycPage, { flagLabels, formatDate } from "../kyc/EkycPage";
import { StatusBadge } from "../../shared/ui/StatusBadge";
import { assertWallet, contractAt, errorMessage, injected } from "../../wallet";
import { sameAddress } from "../../rules";
import type { Kyc, LinkedWallet, NetworkStatus, RunAction, Session, WalletAccount } from "../../types";
import { Icon } from "../../shared/ui/Icon";
import { Copyable } from "../../shared/ui/CopyButton";
import { formatEthAmount, formatVnd, VND_PER_ETH, WEI_PER_VND } from "../../domain/money";

export interface AccountPageProps {
  session: Session; account: string; canSign: boolean; network: NetworkStatus; busy: boolean; run: RunAction;
  onLinked: (wallet: LinkedWallet) => void; revision: number;
  chooseWallet?: () => Promise<void>; ledger?: WalletAccount | null;
  ekycOpen?: boolean; setEkycOpen?: (open: boolean) => void;
}
export default function AccountPage({ session, account, canSign, network, busy, run, onLinked, revision, chooseWallet, ledger, ekycOpen = false, setEkycOpen }: AccountPageProps) {
  const [wallet, setWallet] = useState<LinkedWallet | null>(null);
  const [kyc, setKyc] = useState<Kyc | null>(null);
  const [verified, setVerified] = useState<boolean | null>(null);
  const [error, setError] = useState("");
  const currentIdentity = useRef({ token: session.accessToken, account });
  currentIdentity.current = { token: session.accessToken, account };
  const linkLifecycle = useRef({ generation: 0, mounted: false });
  const linkRequests = useRef(new Set<AbortController>());
  useEffect(() => {
    linkLifecycle.current.mounted = true;
    linkLifecycle.current.generation++;
    return () => {
      linkLifecycle.current.mounted = false;
      linkLifecycle.current.generation++;
      linkRequests.current.forEach(controller => controller.abort());
      linkRequests.current.clear();
    };
  }, [session.accessToken]);
  useEffect(() => { setWallet(null); setKyc(null); setVerified(null); setError(""); }, [session.accessToken]);
  useEffect(() => { setVerified(null); }, [network.deploymentId, network.status]);
  useEffect(() => {
    let stop = false;
    const controller = new AbortController();
    let timer: ReturnType<typeof setTimeout>;
    async function refresh() {
      try {
        const [linked, status] = await Promise.all([getLinkedWallet(session.accessToken, controller.signal),
          getKyc(session.accessToken, controller.signal)]);
        if (stop) return;
        setWallet(linked); onLinked(linked); setKyc(status); setError("");
        if (linked.address && network.status === "Ready") {
          const value = await contractAt(network).verifiedWallets(linked.address) as boolean;
          if (!stop) setVerified(value);
        } else setVerified(null);
      } catch (failure) { if (!stop) { setError(errorMessage(failure)); setVerified(null); } }
      if (!stop) timer = setTimeout(() => void refresh(), 15000);
    }
    void refresh();
    return () => { stop = true; controller.abort(); clearTimeout(timer); };
  }, [session.accessToken, network.deploymentId, network.status, revision, onLinked]);
  async function link() {
    const expected = account;
    const token = session.accessToken;
    const generation = linkLifecycle.current.generation;
    const selectedProvider = injected();
    const controller = new AbortController();
    function assertCurrent() {
      if (!linkLifecycle.current.mounted || linkLifecycle.current.generation !== generation ||
        currentIdentity.current.token !== token || !sameAddress(currentIdentity.current.account, expected))
        throw new Error("Phiên hoặc tài khoản đã thay đổi. Vui lòng bắt đầu liên kết lại.");
      if (!selectedProvider || selectedProvider !== injected())
        throw new Error("Ví đang hoạt động đã thay đổi. Vui lòng bắt đầu liên kết lại.");
    }
    linkRequests.current.add(controller);
    try {
      assertCurrent();
      const provider = await assertWallet(expected, selectedProvider);
      assertCurrent();
      const challenge = await createWalletChallenge(token, { address: expected, chainId: 31337 }, controller.signal);
      assertCurrent();
      const expiresAt = new Date(challenge.expiresAt).getTime();
      if (challenge.chainId !== 31337 || !sameAddress(challenge.address, expected) || !Number.isFinite(expiresAt) || expiresAt <= Date.now()) throw new Error("Challenge không hợp lệ hoặc đã hết hạn.");
      await assertWallet(expected, selectedProvider);
      assertCurrent();
      const signer = await provider.getSigner(expected);
      assertCurrent();
      await assertWallet(expected, selectedProvider);
      assertCurrent();
      const signature = await signer.signMessage(challenge.message);
      assertCurrent();
      await assertWallet(expected, selectedProvider);
      assertCurrent();
      if (expiresAt <= Date.now()) throw new Error("Challenge đã hết hạn. Vui lòng bắt đầu liên kết lại.");
      const linked = await linkWallet(token, { challengeId: challenge.challengeId, signature }, controller.signal);
      assertCurrent();
      setWallet(linked); onLinked(linked);
    } finally {
      linkRequests.current.delete(controller);
    }
  }
  if (ekycOpen) return <EkycPage token={session.accessToken} busy={busy} run={run} onClose={() => setEkycOpen?.(false)} onChange={setKyc} />;
  return <div className="account-page"><div className="workflow-strip"><span>01 · Đăng nhập</span><span>02 · {wallet?.custodial ? "Ví đã sẵn sàng" : "Liên kết ví"}</span><span>03 · Xác minh on-chain</span></div><section className="panel profile-card"><div className="profile-initial" aria-hidden="true">{session.user.fullName.slice(0, 1).toUpperCase()}</div><div><p className="page-eyebrow">TÀI KHOẢN CỦA BẠN</p><h2>{session.user.fullName}</h2><p className="muted">{session.user.email}</p></div></section><div className="grid account-grid">
    <section className="panel"><div className="card-heading"><span className="surface-icon"><Icon name="wallet" size={23} /></span><div><h2>{wallet?.custodial ? "Ví của bạn" : "Liên kết ví"}</h2><p className="muted">Một tài khoản, một địa chỉ ví cố định.</p></div></div>
      {error && <p role="alert">{error}</p>}
      <dl><dt>Ví liên kết</dt><dd>{wallet?.address ? <Copyable value={wallet.address} label="ví liên kết" /> : "Chưa liên kết"}</dd><dt>Mạng của ví liên kết</dt><dd>{wallet?.chainId ?? "—"}</dd></dl>
      {!wallet?.custodial && <dl><dt>Ví đang chọn trong MetaMask</dt><dd>{account ? <Copyable value={account} label="ví đang chọn" /> : "Chưa kết nối"}</dd></dl>}
      {wallet?.custodial && ledger && <dl><dt>Số dư khả dụng</dt><dd data-testid="ledger-balance"><strong>{formatVnd(ledger.balanceWei)}</strong> <span className="muted">{formatEthAmount(ledger.balanceWei)}</span></dd><dt>Đang ký quỹ</dt><dd>{formatVnd(ledger.lockedWei)}</dd><dt>Tỷ giá cố định</dt><dd>1 ETH = {formatVnd(VND_PER_ETH * WEI_PER_VND)}</dd></dl>}
      {!wallet?.linked && <><p>Chọn ví bạn muốn dùng và ký xác nhận một lần. Chữ ký liên kết không chuyển ETH và không tốn gas. Sau khi liên kết, bạn nạp được ETH vào ví ngay tại trang này.</p>
        {chooseWallet && <button className="secondary" disabled={busy} onClick={() => void run("Chọn ví MetaMask", chooseWallet)}>Đổi ví MetaMask</button>}{" "}
        <button disabled={busy || !canSign || !wallet} onClick={() => void run("Liên kết ví", link)}>Ký và liên kết ví</button></>}
      {wallet?.linked && (wallet.custodial
        ? <p>Hệ thống tạo và giữ ví này cho bạn. Giao dịch được ký khi bạn bấm thao tác, không cần MetaMask; phí gas do nền tảng chi trả.</p>
        : <p>Ví đã liên kết cố định. Khi đăng nhập, ứng dụng tự kiểm tra và yêu cầu chọn đúng ví này. Bạn có thể bấm “Đồng bộ ví” để kiểm tra lại bất cứ lúc nào.</p>)}
      <hr /><h3>Xác minh on-chain</h3><p>{verified === null ? "Chưa đọc được trạng thái contract." : verified ? "Đã được Admin xác minh trên contract hiện tại." : "Chưa được Admin xác minh trên contract hiện tại."}</p>
      <p className="muted">Buyer và Seller cần xác minh on-chain để tạo/nạp đơn. Xác minh danh tính không tự cấp quyền này. Sau khi deploy lại, Admin cần xác minh lại.</p>
    </section>
    <section className="panel"><div className="card-heading"><span className="surface-icon"><Icon name="shield" size={23} /></span><div><h2>Xác minh danh tính</h2><p className="muted">CCCD và ảnh chân dung, bắt buộc đủ 18 tuổi.</p></div></div>
      <p>Trạng thái: <StatusBadge status={kyc?.status ?? "Đang tải"} />{kyc?.reasonLabel && ` · ${kyc.reasonLabel}`}</p>
      {kyc?.fullName && kyc.status !== "REJECTED" && <dl><dt>Họ tên trên CCCD</dt><dd>{kyc.fullName}</dd><dt>Ngày sinh</dt><dd>{formatDate(kyc.dateOfBirth)}</dd>{kyc.cccdLast4 && <><dt>Số CCCD</dt><dd>•••• •••• {kyc.cccdLast4}</dd></>}</dl>}
      {kyc?.status === "REJECTED" && kyc.reviewNote && <p>Lý do của Admin: {kyc.reviewNote}</p>}
      {kyc?.status === "PENDING" && <p>Đang chờ Admin duyệt.{flagLabels(kyc.flags).length > 0 && ` Cần xem: ${flagLabels(kyc.flags).join("; ")}.`}</p>}
      {kyc?.isMock && <p className="muted">Hồ sơ mẫu tạo bằng dữ liệu test.</p>}
      <p className="muted">Xác minh danh tính chưa cấp quyền giao dịch: Admin còn cần xác minh ví của bạn trên chain.</p>
      {kyc && kyc.status !== "VERIFIED" && kyc.status !== "PENDING" && <button disabled={busy} onClick={() => setEkycOpen?.(true)}>{kyc.status === "DRAFT" ? "Tiếp tục xác minh" : "Xác minh danh tính"}</button>}
    </section>
  </div>{wallet?.linked && <p className="muted account-wallet-note">Nạp, rút và lịch sử số dư nằm ở tab Ví.</p>}</div>;
}
