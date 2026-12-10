import { useEffect, useRef, useState } from "react";
import { address } from "../../rules";
import { contractAt, errorMessage, sendTransaction } from "../../wallet";
import type { NetworkStatus, RunAction, TxRecord } from "../../types";
import { Icon } from "../../shared/ui/Icon";
import { setKycAdmin as saveKycAdmin, setWalletVerification } from "../../services/admin";
import AdminAccounts from "./AdminAccounts";
import AdminKycQueue from "./AdminKycQueue";
import AdminKycCalibration from "./AdminKycCalibration";
import { AdminModeration } from "../ai/Ai";
import { Copyable } from "../../shared/ui/CopyButton";

export interface AdminPageProps {
  account: string; canSign: boolean; network: NetworkStatus; busy: boolean; run: RunAction; record: (tx: TxRecord) => void; revision: number; custodial?: boolean; token?: string;
}
export default function AdminPage({ account, canSign, network, busy, run, record, revision, custodial, token }: AdminPageProps) {
  const [kycAdmin, setKycAdmin] = useState(false);
  const [owner, setOwner] = useState(false);
  const [target, setTarget] = useState("");
  const [lookup, setLookup] = useState<{ address: string; verified: boolean; kycAdmin: boolean } | null>(null);
  const [role, setRole] = useState("");
  const [error, setError] = useState("");
  const mounted = useRef(false);
  const currentScope = useRef("");
  const scopeGeneration = useRef(0);
  const scope = JSON.stringify([account, network.deploymentId, network.status, target]);
  if (currentScope.current !== scope) scopeGeneration.current++;
  currentScope.current = scope;
  useEffect(() => { mounted.current = true; return () => { mounted.current = false; lookupGeneration.current++; }; }, []);
  const lookupGeneration = useRef(0);
  useEffect(() => { lookupGeneration.current++; setLookup(null); }, [account, network.deploymentId, network.status]);
  // Roles are cleared only when the wallet or chain changes. Clearing them after every action (revision) unmounted the
  // eKYC panels and threw away what the Admin was typing; a refresh then simply confirms or updates them.
  const roleScope = useRef("");
  useEffect(() => {
    let stopped = false;
    const scopeKey = JSON.stringify([account, network.status, network.deploymentId]);
    if (roleScope.current !== scopeKey) { roleScope.current = scopeKey; setKycAdmin(false); setOwner(false); }
    if (network.status !== "Ready" || !account) return;
    const refresh = async () => {
      try {
        const contract = contractAt(network);
        const [kycRole, adminRole] = await Promise.all([contract.KYC_ADMIN_ROLE(), contract.DEFAULT_ADMIN_ROLE()]);
        const [kyc, admin] = await Promise.all([contract.hasRole(kycRole, account), contract.hasRole(adminRole, account)]);
        if (!stopped) { setKycAdmin(kyc); setOwner(admin); setRole(kycRole); setError(""); }
      } catch (failure) { if (!stopped) setError(errorMessage(failure)); }
    };
    void refresh(); const timer = setInterval(() => void refresh(), 10000);
    return () => { stopped = true; clearInterval(timer); };
  }, [account, network.status, network.deploymentId, revision]);
  async function inspect() {
    const generation = ++lookupGeneration.current;
    const value = address(target);
    const contract = contractAt(network);
    const [verified, admin] = await Promise.all([contract.verifiedWallets(value), contract.hasRole(await contract.KYC_ADMIN_ROLE(), value)]);
    if (generation === lookupGeneration.current) setLookup({ address: value, verified, kycAdmin: admin });
  }
  async function verify(value: boolean) {
    const assertScope = actionGuard();
    if (custodial && token) await setWalletVerification(token, address(target), value);
    else await sendTransaction(account, network.deploymentId!, "setWalletVerified", [address(target), value], record, assertScope);
    if (mounted.current && currentScope.current === scope) await inspect();
  }
  async function changeRole(grant: boolean) {
    const assertScope = actionGuard();
    if (custodial && token) await saveKycAdmin(token, address(target), grant);
    else await sendTransaction(account, network.deploymentId!, grant ? "grantRole" : "revokeRole", [role, address(target)], record, assertScope);
    if (mounted.current && currentScope.current === scope) await inspect();
  }
  function actionGuard() {
    const expectedScope = scope;
    const expectedGeneration = scopeGeneration.current;
    return () => {
      if (!mounted.current || currentScope.current !== expectedScope || scopeGeneration.current !== expectedGeneration)
        throw new Error("Ví, mạng hoặc địa chỉ quản lý đã thay đổi. Vui lòng bắt đầu lại.");
    };
  }
  const ready = canSign && network.status === "Ready" && !busy;
  return <>{token && kycAdmin && <AdminKycQueue token={token} busy={busy} run={run} revision={revision} />}{token && kycAdmin && <AdminKycCalibration token={token} busy={busy} run={run} />}{token && kycAdmin && <AdminModeration token={token} />}{token && kycAdmin && <AdminAccounts token={token} busy={busy} run={run} revision={revision} custodial={!!custodial} account={account} canSign={canSign} deploymentId={network.deploymentId ?? ""} record={record} />}<section className="panel admin-panel"><div className="section-heading"><div><p className="page-eyebrow">QUẢN LÝ QUYỀN GIAO DỊCH</p><h2>Quản trị xác minh</h2><p className="muted">Tra cứu, xác minh và quản lý ví được phép tham gia giao dịch.</p></div><span className="surface-icon"><Icon name="shield" size={26} /></span></div>
    <dl className="permission-grid"><div className="permission-wallet"><dt>Ví đang chọn</dt><dd className="mono">{account ? <Copyable value={account} label="ví đang chọn" /> : "Chưa kết nối"}</dd></div><div><dt>KYC Admin</dt><dd><span className="permission-indicator" aria-hidden="true"><Icon name={kycAdmin ? "check" : "close"} size={15} /></span>{kycAdmin ? "Có" : "Không"}</dd></div><div><dt>Quản trị phân quyền</dt><dd><span className="permission-indicator" aria-hidden="true"><Icon name={owner ? "check" : "close"} size={15} /></span>{owner ? "Có" : "Không"}</dd></div></dl>
    {error && <p role="alert">{error}</p>}
    <div className="admin-target"><p className="page-eyebrow">TRA CỨU VÍ</p><label>Địa chỉ ví cần quản lý<input value={target} onChange={e => { lookupGeneration.current++; setTarget(e.target.value); setLookup(null); }} placeholder="Nhập địa chỉ ví 0x…" spellCheck={false} /></label>
    <div className="row"><button className={lookup ? "secondary" : undefined} disabled={busy || network.status !== "Ready" || !target} onClick={() => void run("Tra cứu ví", inspect)}><Icon name="search" size={17} />Tra cứu</button>
      <button disabled={!ready || !kycAdmin || !target || !lookup} onClick={() => void run("Xác minh ví on-chain", () => verify(true))}>Xác minh ví</button>
      <button className="secondary" disabled={!ready || !kycAdmin || !target || !lookup} onClick={() => void run("Thu hồi xác minh", () => verify(false))}>Thu hồi xác minh</button></div>
    {lookup && <p className="banner"><Copyable value={lookup.address} label="ví đang tra cứu" /><br />Xác minh: {lookup.verified ? "Có" : "Không"} · KYC Admin: {lookup.kycAdmin ? "Có" : "Không"}</p>}
    </div>
    <p className="muted">Tra cứu địa chỉ để xem quyền và trạng thái hiện tại trước khi thay đổi. Xác minh là giao dịch cần gas. Thu hồi chặn tạo/nạp đơn mới, không ngăn thanh toán các đơn đã Funded.</p>
    <details><summary>Phân quyền KYC Admin</summary><p>Ví có DEFAULT_ADMIN_ROLE có thể cấp/thu hồi quyền xác minh cho ví khác.</p>
      <div className="row"><button disabled={!ready || !owner || !target || !role || !lookup} onClick={() => void run("Cấp quyền KYC Admin", () => changeRole(true))}>Cấp quyền KYC Admin</button>
        <button className="secondary" disabled={!ready || !owner || !target || !role || !lookup} onClick={() => void run("Thu hồi quyền KYC Admin", () => changeRole(false))}>Thu hồi quyền KYC Admin</button></div>
    </details>
  </section></>;
}
