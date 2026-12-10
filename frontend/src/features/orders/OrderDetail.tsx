import { useState } from "react";
import { date, eth, states } from "../../domain/rules";
import { formatVnd } from "../../domain/money";
import type { OrderView } from "../../domain/types";
import type { OrdersProps } from "./types";
import OrderActions from "./OrderActions";
import OrderFiles from "./OrderFiles";
import OrderEvents from "./OrderEvents";
import { useEffect, useRef } from "react";
import OrderWorkflow from "./OrderWorkflow";
import { Icon } from "../../shared/ui/Icon";
import OrderRules from "./OrderRules";
import OrderRisk from "./OrderRisk";
import OrderChat from "./OrderChat";
import OrderDossier from "./OrderDossier";
import { sameAddress } from "../../domain/rules";
import { isAdminAccount } from "../../domain/access";
import { Copyable } from "../../shared/ui/CopyButton";
import { product, PRODUCT_TYPES } from "../../domain/product";
import { ContractPanel, OrderKindLabel, SoftwareTerms, WarrantyStart } from "./OrderContract";
export default function OrderDetail(props: OrdersProps & { view: OrderView; onRefresh: () => void }) {
  const { view, chainTime } = props;
  const draft = view.draft;
  const region = useRef<HTMLElement>(null);
  useEffect(() => { region.current?.focus({ preventScroll: true }); region.current?.scrollIntoView({ block: "start" }); }, []);
  const [blockedHash, setBlockedHash] = useState(() => sessionStorage.getItem("escrow.hash-mismatch." + props.session.user.id + "." + draft.id) === "1");
  const [copyNotice, setCopyNotice] = useState("");
  // On a phone the chat is its own pane instead of a column (plan 4.4).
  const [pane, setPane] = useState<"work" | "chat">("work");
  // Orders made from a request carry its title as the first line.
  const [title, ...body] = draft.description.split(/\r?\n/);
  const details = body.join("\n").trim();
  async function copyId() {
    try { await navigator.clipboard.writeText(draft.id); setCopyNotice("Đã sao chép mã đơn."); }
    catch { setCopyNotice("Chưa thể sao chép tự động. Bạn có thể chọn và sao chép mã đơn ở trên."); }
  }
  function blockHash() { setBlockedHash(true); sessionStorage.setItem("escrow.hash-mismatch." + props.session.user.id + "." + draft.id, "1"); }
  return <section ref={region} tabIndex={-1} className="panel order-detail" aria-label="Chi tiết đơn">
    <div className="section-heading detail-heading"><div><p className="page-eyebrow">GIAO DỊCH {view.chain ? `#${view.chain.orderId}` : "MỚI"}</p><h2>{title}</h2><OrderKindLabel draft={draft} /></div><strong data-testid="order-state">{states[view.chain?.state ?? "Draft"]}</strong></div>
    <div className="order-id-row"><p className="mono small">Mã đơn: {draft.id}</p><button className="secondary compact-button" disabled={props.busy} onClick={() => void copyId()}><Icon name="copy" size={15} />Sao chép mã đơn</button></div>
    {copyNotice && <p className="muted" role="status">{copyNotice}</p>}
    <OrderWorkflow view={view} account={props.account} chainTime={chainTime} />
    {view.chain && !view.termsMatch && <p role="alert" className="banner">Điều khoản trên chain không khớp bản nháp. Các thao tác với đơn này bị khóa.</p>}
    {view.syncStatus === "Archived" && <p className="banner">Đơn thuộc deployment cũ. Bạn vẫn xem và tải file được; hãy tạo đơn mới để demo tiếp.</p>}
    {blockedHash && <p role="alert" className="banner">Hash file sản phẩm trả về sau khi tải lên không khớp byte gốc. Ký bàn giao đã bị khóa.</p>}
    <div className="order-pane-switch" role="group" aria-label="Khu vực của đơn">
      <button className={pane === "work" ? "" : "secondary"} aria-pressed={pane === "work"} onClick={() => setPane("work")}>Đơn hàng</button>
      <button className={pane === "chat" ? "" : "secondary"} aria-pressed={pane === "chat"} onClick={() => setPane("chat")}>Trò chuyện</button>
    </div>
    <div className="order-zones" data-pane={pane}><div className="order-work">
    {details && <p className="pre-wrap order-description">{details}</p>}
    <div className="order-detail-layout"><div className="order-delivery-main">
      {view.chain && ["Completed", "Resolved", "Refunded"].includes(view.chain.state) ? <>
        <OrderActions {...props} blockedHash={blockedHash} /><OrderFiles {...props} onHashMismatch={blockHash} />
      </> : <>{draft.kind === "Warranty" && view.chain?.state === "Funded" && sameAddress(draft.seller, props.account) && !view.files.some(file => file.kind === "product")
        && <WarrantyStart token={props.session.accessToken} draftId={draft.id} onStarted={props.onRefresh} />}
        <OrderFiles {...props} onHashMismatch={blockHash} /><OrderActions {...props} blockedHash={blockedHash} /></>}
    </div><aside className="order-summary" aria-label="Tóm tắt thỏa thuận"><p className="page-eyebrow">THỎA THUẬN CỦA HAI BÊN</p><h3>Số tiền ký quỹ</h3><p className="summary-amount">{formatVnd(draft.amountWei)}</p><p className="muted" data-testid="summary-eth">{eth(draft.amountWei)} ETH</p>
      <dl>{!draft.isWithdrawal && <><dt>Sản phẩm</dt><dd data-testid="summary-product">{PRODUCT_TYPES.find(item => item.value === (product(draft).document ? "document" : "source"))!.label}</dd></>}<dt>Hạn giao</dt><dd>{date(draft.deliveryDeadline)}</dd><dt>Khoảng phản hồi</dt><dd>{draft.reviewWindow} giây từ khi bàn giao</dd><dt>Hạn phản hồi</dt><dd>{date(view.chain?.reviewDeadline)}</dd><SoftwareTerms draft={draft} /></dl>
      <div className="summary-terms"><h3>Tiêu chí nghiệm thu</h3><p className="pre-wrap">{draft.acceptanceCriteria}</p></div>
      <details><summary>Các bên tham gia</summary><dl>{(["buyer", "seller", "arbiter"] as const).map(role => <div key={role}><dt>{role === "buyer" ? "Buyer" : role === "seller" ? "Seller" : "Arbiter"}</dt><dd>{view.parties?.[role] && <>{view.parties[role]!.fullName} · {view.parties[role]!.maskedEmail}<br /></>}<Copyable value={draft[role]} label={`ví ${role === "buyer" ? "Buyer" : role === "seller" ? "Seller" : "Arbiter"}`} /></dd></div>)}</dl></details>
      {draft.isWithdrawal && <p className="banner" role="note">Đơn rút tiền: người dùng bán ETH cho Kế toán để nhận VND. Không có file bàn giao; hash bàn giao là SHA-256 của mã giao dịch ngân hàng.</p>}
      {sameAddress(draft.arbiter, props.account) && ["Disputed", "Resolved"].includes(view.chain?.state ?? "") && <OrderDossier token={props.session.accessToken} orderId={draft.id} revision={`${view.chain?.state}|${view.files.length}|${props.revision}`} />}
      {isAdminAccount(props.session) && !draft.isWithdrawal && <OrderRisk token={props.session.accessToken} orderId={draft.id} state={view.chain?.state ?? "Draft"} isArbiter={sameAddress(draft.arbiter, props.account)} />}
      {!draft.isWithdrawal && <ContractPanel token={props.session.accessToken} orderId={draft.id} revision={`${view.chain?.state}|${props.revision}`} />}
      <OrderRules />
    </aside></div>
    <div className="order-diagnostics"><details><summary>Chi tiết đồng bộ</summary><p>Đồng bộ worker: <strong>{view.syncStatus}</strong></p><p>Block đã lập chỉ mục: {view.lastIndexedBlock} · Mã đơn trên chain: {view.chain?.orderId ?? "chưa có"}</p><p>Thời gian blockchain: {date(chainTime)}</p></details>
      <details><summary>Hash và nội dung điều khoản</summary><p className="mono small">Reference: {draft.clientReference}</p><p className="mono small">SHA-256: {draft.termsHash}</p><pre>{draft.termsJson}</pre></details>
    </div>
    <details className="order-history"><summary>Lịch sử giao dịch</summary><OrderEvents token={props.session.accessToken} id={draft.id} deploymentId={props.network.deploymentId} revision={props.revision} /></details>
    </div><div className="order-chat-zone">
    {sameAddress(draft.arbiter, props.account) && !["Disputed", "Resolved"].includes(view.chain?.state ?? "")
      ? <p className="muted order-chat-note">Arbiter chỉ vào trò chuyện khi đơn có tranh chấp.</p>
      : <OrderChat key={draft.id} token={props.session.accessToken} view={view} onFilesChanged={props.onRefresh} />}
    </div></div>
  </section>;
}

