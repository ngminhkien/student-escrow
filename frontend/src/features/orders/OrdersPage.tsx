import { useEffect, useRef, useState } from "react";
import type { OrdersProps } from "./types";
import { useOrders } from "./useOrders";
import { useOrderDetail } from "./useOrderDetail";
import DraftForm from "./DraftForm";
import OrderList from "./OrderList";
import { useChatUnread } from "./useOrderChat";
import OrderDetail from "./OrderDetail";
import { sameAddress } from "../../domain/rules";
import { Icon } from "../../shared/ui/Icon";
import { isAdminAccount } from "../../domain/access";
import { getOrderRisks } from "../../services/analytics";
import type { OrderRisk } from "../../domain/analytics";
const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
export default function OrdersPage(props: OrdersProps) {
  const [selected, setSelected] = useState(() => new URLSearchParams(location.search).get("order") ?? "");
  const [showCreate, setShowCreate] = useState(() => new URLSearchParams(location.search).get("create") === "1");
  const [openError, setOpenError] = useState("");
  const [workspaceChoice, setWorkspaceChoice] = useState<"buyer" | "seller" | "arbiter" | null>(null);
  const listScroll = useRef(0);
  const heading = useRef<HTMLHeadingElement>(null);
  const orders = useOrders(props.session.accessToken, props.network.deploymentId, props.revision);
  const unread = useChatUnread(props.session.accessToken);
  const detail = useOrderDetail(props.session.accessToken, uuid.test(selected) ? selected : "", props.network.deploymentId, props.revision);
  const roleOf = (draft: { buyer: string; seller: string; arbiter: string }) => sameAddress(props.account, draft.seller) ? "seller" : sameAddress(props.account, draft.arbiter) ? "arbiter" : "buyer";
  const workspace = props.arbiterOnly ? "arbiter" : workspaceChoice ?? (detail.view ? roleOf(detail.view.draft) : orders.rows.some(row => sameAddress(props.account, row.draft.buyer)) ? "buyer" : orders.rows[0] ? roleOf(orders.rows[0].draft) : "buyer");
  const isDisputed = (row: { chain?: { state: string } | null }) => row.chain?.state === "Disputed";
  const roleOrders = orders.rows.filter(row => sameAddress(props.account, row.draft[workspace]));
  // What is waiting for a ruling comes first.
  const visibleOrders = workspace === "arbiter" ? [...roleOrders.filter(isDisputed), ...roleOrders.filter(row => !isDisputed(row))] : roleOrders;
  // GĐ 9: risk levels beside each order, for the Admin only. Advisory; a failure just leaves the column empty.
  const admin = isAdminAccount(props.session);
  const [risks, setRisks] = useState<Record<string, OrderRisk>>({});
  const riskKey = admin ? visibleOrders.filter(row => !row.draft.isWithdrawal).slice(0, 100).map(row => `${row.draft.id}:${row.chain?.state ?? ""}`).join(",") : "";
  useEffect(() => {
    if (!riskKey) { setRisks({}); return; }
    const controller = new AbortController();
    getOrderRisks(props.session.accessToken, riskKey.split(",").map(item => item.split(":")[0]), controller.signal)
      .then(value => { if (value && typeof value === "object") setRisks(value); }).catch(() => { if (!controller.signal.aborted) setRisks({}); });
    return () => controller.abort();
  }, [props.session.accessToken, riskKey]);
  function choose(id: string, create = false) {
    if (!selected && !showCreate) listScroll.current = window.scrollY;
    if (id) setWorkspaceChoice(null);
    setSelected(id); setShowCreate(create); setOpenError("");
    const url = new URL(location.href);
    url.searchParams.delete("order"); url.searchParams.delete("create");
    if (id) url.searchParams.set("order", id);
    if (create) url.searchParams.set("create", "1");
    history.pushState(null, "", url.pathname + url.search + url.hash);
  }
  useEffect(() => {
    const navigate = () => { const params = new URLSearchParams(location.search); setSelected(params.get("order") ?? ""); setShowCreate(params.get("create") === "1"); setOpenError(""); };
    window.addEventListener("popstate", navigate); return () => window.removeEventListener("popstate", navigate);
  }, []);
  useEffect(() => { if (!selected) { heading.current?.focus({ preventScroll: true }); window.scrollTo(0, showCreate ? 0 : listScroll.current); } }, [selected, showCreate]);
  function refresh() { orders.refresh(); detail.refresh(); }
  return <>
    <div hidden={!!selected || showCreate}>
      <section className="panel orders-workspace">
        <div className="section-heading"><div><h2 ref={heading} tabIndex={-1}>{workspace === "seller" ? "Đơn bán của bạn" : workspace === "arbiter" ? "Đơn cần phân xử" : "Đơn hàng của bạn"}</h2><span className="small muted">{visibleOrders.length}{orders.hasMore ? "+" : ""} giao dịch đã tải{workspace === "arbiter" && ` · ${roleOrders.filter(isDisputed).length} đang chờ phân xử`}</span></div>
          <div className="row"><button className="secondary" disabled={orders.loading} onClick={refresh}><Icon name="refresh" size={16} />Tải lại đơn</button>{workspace === "buyer" && <button disabled={props.busy || !props.canSign || props.network.status !== "Ready"} onClick={() => choose("", true)}><Icon name="plus" size={17} />Tạo bản nháp</button>}</div>
        </div>
        {!props.arbiterOnly && <div className="order-workspace-tabs" role="group" aria-label="Vai trò giao dịch">{(["buyer", "seller", ...(orders.rows.some(row => sameAddress(props.account, row.draft.arbiter)) ? ["arbiter" as const] : [])] as const).map(role => <button key={role} className={workspace === role ? "" : "secondary"} aria-pressed={workspace === role} disabled={props.busy} onClick={() => { setWorkspaceChoice(role); setOpenError(""); }}>{role === "buyer" ? "Đơn tôi mua" : role === "seller" ? "Đơn tôi bán" : "Đơn tôi phân xử"}</button>)}</div>}
        {orders.error && <p className="banner" role="alert">{orders.error} <button className="secondary" onClick={orders.refresh}>Thử lại</button></p>}
        {orders.loading && <p role="status">Đang tải đơn…</p>}
        {!orders.loading && !orders.error && !visibleOrders.length && <div className="empty-state"><Icon name="orders" size={28} /><h3>{workspace === "seller" ? "Chưa có đơn bán" : workspace === "arbiter" ? "Chưa có đơn nào chọn bạn làm Arbiter" : "Chưa có đơn hàng"}</h3></div>}
        {!!visibleOrders.length && <OrderList orders={visibleOrders} account={props.account} selected={selected} choose={choose} unread={unread} risks={admin ? risks : undefined} />}
        {orders.hasMore && <button className="secondary" disabled={orders.loading} onClick={orders.more}>Xem thêm 50 đơn</button>}
        <details><summary>Mở bằng mã đơn</summary><form className="inline-form" onSubmit={event => { event.preventDefault(); const id = String(new FormData(event.currentTarget).get("id") ?? "").trim(); if (uuid.test(id)) choose(id); else setOpenError("Mã đơn phải là UUID hợp lệ của bản nháp."); }}><label>Mã bản nháp<input name="id" required placeholder="xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx" aria-invalid={!!openError} aria-describedby="open-order-error" /></label><button className="secondary">Mở mã đơn</button></form><p id="open-order-error" role={openError ? "alert" : undefined}>{openError}</p></details>
      </section>
    </div>
    {(selected || showCreate) && <nav className="trade-navigation" aria-label="Điều hướng giao dịch"><button className="text-button" onClick={() => choose("")}><span aria-hidden="true">←</span> Quay lại đơn hàng</button><span className="small muted">{showCreate ? "Tạo giao dịch" : "Chi tiết giao dịch"}</span><button className="secondary compact-button" disabled={props.busy || detail.loading} onClick={refresh}><Icon name="refresh" size={15} />Tải lại</button></nav>}
    {showCreate && !selected && !props.arbiterOnly && <section className="panel"><h2 ref={heading} tabIndex={-1}>Tạo giao dịch mới</h2><DraftForm {...props} onCreated={id => { choose(id); refresh(); }} /></section>}
    {selected && !uuid.test(selected) && <p role="alert" className="banner">Mã đơn trong đường dẫn không hợp lệ.</p>}
    {detail.error && <p role="alert" className="banner">{detail.error} <button className="secondary" onClick={detail.refresh}>Tải lại chi tiết</button></p>}
    {detail.loading && !detail.view && <p role="status">Đang tải chi tiết đơn…</p>}
    {detail.view && <OrderDetail key={`${props.session.user.id}|${detail.view.draft.id}`} {...props} view={detail.view} onRefresh={refresh} />}
  </>;
}
