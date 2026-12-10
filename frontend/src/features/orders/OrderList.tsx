import { useMemo, useState } from "react";
import type { OrderView } from "../../domain/types";
import { date, short, states } from "../../domain/rules";
import Money from "../../shared/ui/Money";
import { Icon } from "../../shared/ui/Icon";
import StatusBadge from "../../shared/ui/StatusBadge";
import { OrderKindLabel } from "./OrderContract";
import { riskLevelText, type OrderRisk } from "../../domain/analytics";
// risks is given only to the Admin (GĐ 9); everyone else never sees a risk column or filter.
export default function OrderList({ orders, selected, choose, unread = {}, risks }: { orders: OrderView[]; account: string; selected: string; choose: (id: string) => void; unread?: Record<string, number>; risks?: Record<string, OrderRisk> }) {
  const [search, setSearch] = useState("");
  const [state, setState] = useState("");
  const [level, setLevel] = useState("");
  const filtered = useMemo(() => orders.filter(order => { const draft = order.draft; return (!state || (order.chain?.state ?? "Draft") === state) && (!level || risks?.[draft.id]?.level === level) && (!search.trim() || [draft.id, draft.description, draft.buyer, draft.seller, draft.arbiter, order.parties?.buyer?.fullName ?? "", order.parties?.seller?.fullName ?? "", order.parties?.arbiter?.fullName ?? ""].some(value => value.toLocaleLowerCase("vi").includes(search.trim().toLocaleLowerCase("vi")))); }), [orders, search, state, level, risks]);
  return <><div className="orders-toolbar"><div className="grid three">
    <label>Tìm trong các đơn đã tải<input type="search" value={search} onChange={event => setSearch(event.target.value)} placeholder="Nội dung, mã đơn, đối tác, địa chỉ ví" /></label>
    <label>Trạng thái<select value={state} onChange={event => setState(event.target.value)}><option value="">Tất cả trạng thái</option>{Object.entries(states).map(([key, value]) => <option key={key} value={key}>{value}</option>)}</select></label>
    {risks && <label>Mức rủi ro (tham khảo)<select value={level} onChange={event => setLevel(event.target.value)}><option value="">Tất cả mức</option>{Object.entries(riskLevelText).map(([key, value]) => <option key={key} value={key}>{value}</option>)}</select></label>}
  </div></div>
  {!filtered.length ? <div className="empty-state"><span className="empty-state-mark"><Icon name="search" size={25} /></span><h3>Không có đơn phù hợp bộ lọc</h3><p>Thử thay đổi nội dung tìm kiếm hoặc trạng thái.</p><button className="secondary" onClick={() => { setSearch(""); setState(""); setLevel(""); }}>Xóa bộ lọc</button></div> : <div className="order-list"><table className="orders-table"><thead><tr><th>Nội dung</th><th>Số tiền</th><th>Trạng thái</th>{risks && <th>Rủi ro</th>}<th>Hạn giao</th><th><span className="sr-only">Thao tác</span></th></tr></thead><tbody>{filtered.map(order => <tr key={order.draft.id} className={selected === order.draft.id ? "selected" : ""}>
    <td data-label="Nội dung"><a className="order-description" href={`?order=${order.draft.id}`} onClick={event => { if (!event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey && event.button === 0) { event.preventDefault(); choose(order.draft.id); } }}>{order.draft.description}</a>{!!unread[order.draft.id] && order.draft.id !== selected && <span className="chat-badge" aria-label={`${unread[order.draft.id]} tin nhắn chưa đọc`}>{unread[order.draft.id] > 99 ? "99+" : unread[order.draft.id]}</span>}{(order.draft.parentDraftId || order.draft.kind) && <div className="small"><OrderKindLabel draft={order.draft} /></div>}<div className="mono small" title={order.draft.id}>{short(order.draft.id)}</div></td><td data-label="Số tiền" className="amount"><Money wei={order.draft.amountWei} /></td><td data-label="Trạng thái"><StatusBadge status={order.chain?.state ?? "Draft"} label={states[order.chain?.state ?? "Draft"]} />{order.syncStatus !== "Ready" && <div className="small">{order.syncStatus}</div>}</td>{risks && <td data-label="Rủi ro">{risks[order.draft.id] ? <span className={`risk-level risk-${risks[order.draft.id].level.toLowerCase()}`} title={risks[order.draft.id].reasons.join("; ")}>{riskLevelText[risks[order.draft.id].level]}{risks[order.draft.id].score !== null && ` ${risks[order.draft.id].score}`}</span> : <span className="small muted">—</span>}</td>}<td data-label="Hạn giao">{date(order.draft.deliveryDeadline)}</td><td><button className="secondary" aria-label={`Mở đơn ${order.draft.description}`} onClick={() => choose(order.draft.id)}>Mở<Icon name="arrow" size={15} /></button></td>
  </tr>)}</tbody></table></div>}</>;
}
