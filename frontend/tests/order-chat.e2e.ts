import { test, expect } from "@playwright/test";
import type { Page } from "@playwright/test";

const account = "0x1111111111111111111111111111111111111111";
const seller = "0x2222222222222222222222222222222222222222";
const arbiter = "0x3333333333333333333333333333333333333333";
const network = { status: "Ready", chainId: "31337", deploymentId: "chat", deploymentBlock: 1, deploymentBlockHash: "0x" + "ab".repeat(32), contractAddress: "0x4444444444444444444444444444444444444444", abi: [], rpcUrl: "/rpc" };
const id = "00000000-0000-0000-0000-000000000007";
const draft = { id, deploymentId: network.deploymentId, buyer: account, seller, arbiter, description: "Làm trang web", acceptanceCriteria: "Chạy được", amountWei: "10000000000000000", deliveryDeadline: 4102444800, reviewWindow: 86400, clientReference: "0x" + "cd".repeat(32), termsHash: "0x" + "ef".repeat(32), termsJson: "{}", standardTermsVersion: "2026-11-05", createdAt: "2026-11-05T00:00:00Z" };
const view = (state: string) => ({ draft, chain: { orderId: "1", state, sellerNetWei: "0", platformFeeWei: "0", buyerRefundWei: "0" }, termsMatch: true, syncStatus: "Ready", lastIndexedBlock: 1, checkedAt: "2026-11-05T00:00:00Z", files: [], deliveryFileMatchesChain: false,
  parties: { buyer: { fullName: "Bên Mua", email: "bu***@x.y" }, seller: { fullName: "Bên Bán", email: "se***@x.y" }, arbiter: { fullName: "Trọng Tài", email: "ar***@x.y" } } });
const message = (seq: number, mine: boolean, text: string) => ({ seq, senderRole: mine ? "Buyer" : "Seller", mine, text, file: null, chainBlock: seq * 10, createdAt: new Date(Date.UTC(2026, 10, 5, 8, seq)).toISOString() });

type Chat = { role: string; state: string; canSend: boolean; messages: any[]; events: { name: string; blockNumber: number; logIndex: number; addendum?: boolean }[]; addenda?: any[]; dispute?: any; amendments?: any[]; previews?: any[] };

const addendum = (overrides: Record<string, unknown> = {}) => ({ id: "a1", proposerRole: "Seller", mine: false, canDecide: true, amountWei: "2000000000000000", description: "Thêm trang quản trị", acceptanceCriteria: "Đăng nhập được", deliveryDays: 3, status: "Pending", draftId: null, chainBlock: 1, createdAt: "2026-11-05T08:00:00Z", expiresAt: "2026-11-06T08:00:00Z", ...overrides });

const amendment = (overrides: Record<string, unknown> = {}) => ({ id: "m1", draftId: id, proposerRole: "Seller", mine: false, canDecide: true, title: "Đổi sang React", content: "Dùng React thay Vue", status: "Pending", number: null, previousHash: null, hash: null, chainBlock: 1, createdAt: "2026-11-05T08:00:00Z", expiresAt: "2026-11-06T08:00:00Z", decidedAt: null, ...overrides });
const preview = (overrides: Record<string, unknown> = {}) => ({ id: "v1", draftId: id, round: 3, fileId: "f1", fileName: "trang-chu.png", note: "Bản cuối", status: "Pending", buyerNote: null, canDecide: true, canRequestChanges: false, revisionRounds: 2, chainBlock: 1, createdAt: "2026-11-05T08:00:00Z", decidedAt: null, ...overrides });

async function open(page: Page, chat: Chat, options: { wallet?: string; fail?: () => boolean; dossier?: unknown } = {}) {
  const asks: string[] = [];
  const posted: unknown[] = [];
  await page.addInitScript(({ wallet }) => {
    sessionStorage.setItem("escrow.session", JSON.stringify({ accessToken: "chat", expiresAt: "2099-01-01T00:00:00Z", user: { id: "user", fullName: "Người dùng", email: "user@example.test" } }));
    (window as any).ethereum = { async request({ method }: { method: string }) {
      if (method === "eth_chainId") return "0x7a69";
      if (method === "eth_accounts" || method === "eth_requestAccounts") return [wallet];
      throw new Error(`Unexpected wallet request ${method}`);
    } };
  }, { wallet: options.wallet ?? account });
  await page.route("**/api/**", route => {
    const url = new URL(route.request().url());
    const path = url.pathname;
    if (path.endsWith(`/orders/${id}/chat`)) {
      if (route.request().method() === "POST") {
        const body = route.request().postDataJSON();
        posted.push(body);
        const saved = message(chat.messages.length + 1, true, body.text);
        chat.messages.push(saved);
        return route.fulfill({ json: saved });
      }
      asks.push(url.search);
      if (options.fail?.()) return route.fulfill({ status: 500, json: { code: "X", message: "Lỗi" } });
      const after = Number(url.searchParams.get("afterSeq") ?? 0);
      return route.fulfill({ json: { role: chat.role, state: chat.state, canSend: chat.canSend, latestSeq: chat.messages.length, messages: chat.messages.filter(item => item.seq > after), events: chat.events, addenda: chat.addenda, dispute: chat.dispute ?? null, amendments: chat.amendments, previews: chat.previews } });
    }
    if (path.includes("/addenda")) {
      const body = route.request().postDataJSON();
      posted.push(body);
      if (path.endsWith("/decision")) { const card = chat.addenda!.find(item => path.includes(item.id)); card.status = body.accept ? "Accepted" : "Rejected"; card.canDecide = false; if (body.accept) card.draftId = "00000000-0000-0000-0000-000000000008"; return route.fulfill({ json: card }); }
      const card = addendum({ mine: true, canDecide: false, amountWei: "5000000000000000", description: body.description, acceptanceCriteria: body.acceptanceCriteria, deliveryDays: body.deliveryDays });
      (chat.addenda ??= []).push(card);
      return route.fulfill({ json: card });
    }
    if (path.includes("/amendments")) {
      const body = route.request().postDataJSON();
      posted.push(body);
      if (path.endsWith("/decision")) { const card = chat.amendments!.find(item => path.includes(item.id)); Object.assign(card, body.accept ? { status: "Accepted", number: 1, hash: "0x" + "77".repeat(32), previousHash: draft.termsHash } : { status: "Rejected" }, { canDecide: false }); return route.fulfill({ json: card }); }
      const card = amendment({ id: "m2", mine: true, canDecide: false, proposerRole: "Buyer", title: body.title, content: body.content });
      (chat.amendments ??= []).push(card);
      return route.fulfill({ json: card });
    }
    if (path.includes("/previews/")) {
      const body = route.request().postDataJSON();
      posted.push(body);
      const card = chat.previews!.find(item => path.includes(item.id));
      Object.assign(card, { status: body.approve ? "Approved" : "ChangesRequested", buyerNote: body.note ?? null, canDecide: false, canRequestChanges: false });
      return route.fulfill({ json: card });
    }
    if (path.endsWith("/contract")) return route.fulfill({ json: { roomId: id, role: chat.role, parties: view("Funded").parties, generatedAt: "2026-12-10T08:00:00Z",
      orders: [{ id, kind: null, sequence: null, state: chat.state, description: draft.description, acceptanceCriteria: draft.acceptanceCriteria, amountWei: draft.amountWei,
        deliveryDeadline: draft.deliveryDeadline, reviewWindow: draft.reviewWindow, productType: "source", license: "license", deliverables: "Mã nguồn và README", supportDays: 30,
        revisionRounds: 2, standardTermsVersion: "2026-12-v4", termsHash: draft.termsHash, currentHash: "0x" + "77".repeat(32),
        amendments: (chat.amendments ?? []).filter(item => item.status === "Accepted"), previews: chat.previews ?? [] }] } });
    if (path.endsWith("/evidence-requests")) {
      const body = route.request().postDataJSON();
      posted.push(body);
      const saved = { seq: chat.messages.length + 1, senderRole: "System", mine: true, text: body.text, file: null, chainBlock: 99, createdAt: "2026-11-05T09:00:00Z",
        kind: "evidence-request", requestedFrom: body.requestedFrom, dueAt: "2099-01-01T00:00:00Z" };
      chat.messages.push(saved);
      return route.fulfill({ json: saved });
    }
    if (path.endsWith("/dispute-dossier")) return options.dossier ? route.fulfill({ json: options.dossier }) : route.fulfill({ status: 404, json: { code: "X", message: "Không có" } });
    if (path.endsWith("/chat/read")) return route.fulfill({ status: 204 });
    if (path.endsWith("/chat/unread")) return route.fulfill({ json: [] });
    return route.fulfill({ json: path.endsWith("/health/blockchain") ? network : path.endsWith("/wallets/me") ? { linked: true, address: options.wallet ?? account, chainId: 31337, custodial: false, kycStatus: "VERIFIED" }
      : path.endsWith("/orders") ? [view(chat.state)] : path.endsWith("/arbiters") || path.endsWith("/events") ? [] : view(chat.state) });
  });
  await page.route("**/rpc", route => {
    const input = route.request().postDataJSON();
    const answer = (r: any) => ({ jsonrpc: "2.0", id: r.id, result: r.method === "eth_chainId" ? "0x7a69" : "0x0" });
    return route.fulfill({ json: Array.isArray(input) ? input.map(answer) : answer(input) });
  });
  await page.goto(`/?order=${id}`);
  return { asks, posted };
}

test("the parties see messages and verified chain events in one thread, and new messages arrive by polling", async ({ page }) => {
  const chat: Chat = { role: "Buyer", state: "Funded", canSend: true, messages: [message(1, true, "Chào bạn"), message(2, false, "Chào, mình nhận việc")],
    events: [{ name: "Deposited", blockNumber: 15, logIndex: 0 }, { name: "PayoutDeferred", blockNumber: 16, logIndex: 0 }] };
  const { asks } = await open(page, chat);
  const log = page.getByRole("log", { name: "Tin nhắn" });
  await expect(log).toContainText("Chào bạn");
  await expect(log).toContainText("Bên Bán · Seller");
  await expect(log).toContainText("Buyer đã ký quỹ");
  await expect(log).not.toContainText("PayoutDeferred");
  // Block 15 falls between the message anchored at block 10 and the one at block 20, whatever the clocks say.
  const thread = (await log.innerText());
  expect(thread.indexOf("Chào bạn")).toBeLessThan(thread.indexOf("Buyer đã ký quỹ"));
  expect(thread.indexOf("Buyer đã ký quỹ")).toBeLessThan(thread.indexOf("Chào, mình nhận việc"));

  chat.messages.push(message(3, false, "Tin mới đến"));
  await expect(log).toContainText("Tin mới đến", { timeout: 8000 });
  expect(asks[0]).toBe("");
  expect(asks.some(search => search === "?afterSeq=2")).toBe(true);
});

test("sending keeps Shift+Enter as a new line and does not send an empty message", async ({ page }) => {
  const chat: Chat = { role: "Buyer", state: "Created", canSend: true, messages: [], events: [] };
  const { posted } = await open(page, chat);
  const box = page.getByLabel("Nội dung tin nhắn");
  await expect(box).toBeVisible();
  await box.press("Enter");
  expect(posted).toEqual([]);
  await box.fill("Dòng 1");
  await box.press("Shift+Enter");
  await expect(box).toHaveValue("Dòng 1\n");
  await box.pressSequentially("Dòng 2");
  await box.press("Enter");
  await expect(page.getByRole("log", { name: "Tin nhắn" })).toContainText("Dòng 2");
  await expect(box).toHaveValue("");
  expect(posted).toEqual([{ text: "Dòng 1\nDòng 2" }]);
  await expect(page.getByText("Đính kèm", { exact: true })).toHaveCount(0);
});

test("a finished order is read only", async ({ page }) => {
  await open(page, { role: "Buyer", state: "Completed", canSend: false, messages: [message(1, true, "Đã xong")], events: [] });
  await expect(page.getByRole("log", { name: "Tin nhắn" })).toContainText("Đã xong");
  await expect(page.getByText("Cuộc trò chuyện chỉ còn để đọc")).toBeVisible();
  await expect(page.getByLabel("Nội dung tin nhắn")).toHaveCount(0);
});

test("the Arbiter is not given the chat before a dispute", async ({ page }) => {
  const { asks } = await open(page, { role: "Arbiter", state: "Funded", canSend: false, messages: [], events: [] }, { wallet: arbiter });
  await expect(page.getByText("Arbiter chỉ vào trò chuyện khi đơn có tranh chấp.")).toBeVisible();
  await expect(page.getByRole("log", { name: "Tin nhắn" })).toHaveCount(0);
  expect(asks).toEqual([]);
});

test("a failed poll shows a notice, keeps the messages and recovers", async ({ page }) => {
  let failing = false;
  const chat: Chat = { role: "Buyer", state: "Funded", canSend: true, messages: [message(1, true, "Vẫn còn đây")], events: [] };
  await open(page, chat, { fail: () => failing });
  const log = page.getByRole("log", { name: "Tin nhắn" });
  await expect(log).toContainText("Vẫn còn đây");
  failing = true;
  await expect(page.getByText("Chưa cập nhật được tin nhắn")).toBeVisible({ timeout: 8000 });
  await expect(log).toContainText("Vẫn còn đây");
  failing = false;
  chat.messages.push(message(2, false, "Đã kết nối lại"));
  await expect(log).toContainText("Đã kết nối lại", { timeout: 15000 });
  await expect(page.getByText("Chưa cập nhật được tin nhắn")).toHaveCount(0);
});

test("a party proposes extra work on a funded order from the chat", async ({ page }) => {
  const { posted } = await open(page, { role: "Buyer", state: "Funded", canSend: true, messages: [], events: [] });
  await page.getByRole("button", { name: "Đề xuất đơn phát sinh" }).click();
  const form = page.getByRole("form", { name: "Đề xuất đơn phát sinh" });
  await form.getByLabel("Giá (₫)").fill("1050");
  await form.getByLabel("Mô tả phần việc thêm").fill("Thêm trang quản trị");
  await form.getByLabel("Tiêu chí nghiệm thu").fill("Đăng nhập được");
  await form.getByRole("button", { name: "Gửi đề xuất" }).click();
  await expect(form.getByRole("alert")).toContainText("bội số của 100");
  expect(posted).toEqual([]);
  await form.getByLabel("Giá (₫)").fill("50.000");
  await form.getByRole("button", { name: "Gửi đề xuất" }).click();
  await expect.poll(() => posted).toEqual([{ priceVnd: 50000, deliveryDays: 3, description: "Thêm trang quản trị", acceptanceCriteria: "Đăng nhập được" }]);
  await expect(form).toHaveCount(0);
  const card = page.getByRole("article", { name: "Đề xuất đơn phát sinh" });
  await expect(card).toContainText("Bạn đề xuất");
  await expect(card.getByRole("button", { name: "Đồng ý" })).toHaveCount(0);
});

test("the other party accepts a proposal and can open the new order", async ({ page }) => {
  const { posted } = await open(page, { role: "Buyer", state: "Funded", canSend: true, messages: [], events: [{ name: "Deposited", blockNumber: 1, logIndex: 0, addendum: true }], addenda: [addendum()] });
  await expect(page.getByText("Đơn liên kết: Buyer đã ký quỹ.")).toBeVisible();
  const card = page.getByRole("article", { name: "Đề xuất đơn phát sinh" });
  await expect(card).toContainText("Seller đề xuất · Đang chờ trả lời");
  await card.getByRole("button", { name: "Đồng ý" }).click();
  await expect.poll(() => posted).toEqual([{ accept: true }]);
  await expect(card).toContainText("Đã đồng ý");
  await expect(card.getByRole("link", { name: "Mở đơn phát sinh" })).toHaveAttribute("href", "?order=00000000-0000-0000-0000-000000000008");
  await expect(card.getByRole("button", { name: "Đồng ý" })).toHaveCount(0);
});

for (const state of ["Created", "Accepted", "Delivered", "Disputed"]) test(`extra work cannot be proposed while the order is ${state}`, async ({ page }) => {
  await open(page, { role: "Buyer", state, canSend: true, messages: [], events: [] });
  await expect(page.getByRole("textbox", { name: "Nội dung tin nhắn" })).toBeVisible();
  await expect(page.getByRole("button", { name: "Đề xuất đơn phát sinh" })).toHaveCount(0);
});

test("extra work is offered only on source code orders", async ({ page }) => {
  (draft as any).productType = "document";
  try {
    await open(page, { role: "Buyer", state: "Funded", canSend: true, messages: [], events: [] });
    await expect(page.getByRole("textbox", { name: "Nội dung tin nhắn" })).toBeVisible();
    await expect(page.getByRole("button", { name: "Đề xuất đơn phát sinh" })).toHaveCount(0);
  } finally { delete (draft as any).productType; }
});

test("during a dispute the Arbiter only reads, and asks for evidence through a system message with a deadline", async ({ page }) => {
  const opened = { seq: 1, senderRole: "System", mine: false, text: "Buyer mở tranh chấp. Lý do: File không đúng yêu cầu. Mô tả: Thiếu âm thanh", file: null, chainBlock: 10,
    createdAt: "2026-11-05T08:00:00Z", kind: "dispute-opened", requestedFrom: null, dueAt: null };
  const { posted } = await open(page, { role: "Arbiter", state: "Disputed", canSend: false, messages: [opened, message(2, false, "Mình đã giao đủ")], events: [] }, { wallet: arbiter });
  const log = page.getByRole("log", { name: "Tin nhắn" });
  await expect(log.getByRole("article", { name: "Tranh chấp đã được mở" })).toContainText("File không đúng yêu cầu");
  await expect(page.getByText("Arbiter chỉ đọc cuộc trò chuyện")).toBeVisible();
  await expect(page.getByLabel("Nội dung tin nhắn")).toHaveCount(0);

  await page.getByRole("button", { name: "Yêu cầu bổ sung bằng chứng" }).click();
  const form = page.getByRole("form", { name: "Yêu cầu bổ sung bằng chứng" });
  await form.getByLabel("cả Buyer và Seller").check();
  await form.getByLabel("Cần nộp gì").fill("Video chạy thử có âm thanh");
  await form.getByLabel(/Hạn nộp/).fill("48");
  await form.getByRole("button", { name: "Gửi yêu cầu" }).click();
  await expect.poll(() => posted).toEqual([{ requestedFrom: "Both", text: "Video chạy thử có âm thanh", dueHours: 48 }]);
  const card = log.getByRole("article", { name: "Yêu cầu bổ sung bằng chứng" });
  await expect(card).toContainText("Gửi tới cả Buyer và Seller");
  await expect(card).toContainText("Hạn nộp: ");
});

test("a party sees the Arbiter's evidence request addressed to it", async ({ page }) => {
  const request = { seq: 1, senderRole: "System", mine: false, text: "Gửi lịch sử commit", file: null, chainBlock: 10, createdAt: "2026-11-05T08:00:00Z",
    kind: "evidence-request", requestedFrom: "Seller", dueAt: "2099-01-01T00:00:00Z" };
  await open(page, { role: "Seller", state: "Disputed", canSend: true, messages: [request], events: [] });
  const card = page.getByRole("article", { name: "Yêu cầu bổ sung bằng chứng" });
  await expect(card).toContainText("Gửi lịch sử commit");
  await expect(card).toContainText("nút “Đính kèm”");
  await expect(page.getByRole("button", { name: "Yêu cầu bổ sung bằng chứng" })).toHaveCount(0);
});

test("after the ruling is signed, both parties read its reason right after the Resolved event", async ({ page }) => {
  const dispute = { openedByRole: "Buyer", reason: "wrong_requirements", reasonLabel: "File không đúng yêu cầu", detail: "Thiếu âm thanh", createdAt: "2026-11-05T08:00:00Z",
    rulingSellerShareBps: 7000, rulingText: "Phần chơi chính đạt, thiếu âm thanh nên Buyer được hoàn 30%.", ruledAt: "2026-11-05T09:00:00Z", rulingMatchesChain: true };
  await open(page, { role: "Buyer", state: "Resolved", canSend: false, messages: [message(1, true, "Mong Arbiter xem giúp")], dispute,
    events: [{ name: "Disputed", blockNumber: 5, logIndex: 0 }, { name: "Resolved", blockNumber: 30, logIndex: 0 }] });
  const log = page.getByRole("log", { name: "Tin nhắn" });
  const card = log.getByRole("article", { name: "Phán quyết của Arbiter" });
  await expect(card).toContainText("Seller nhận 70% · Buyer được hoàn 30%");
  await expect(card).toContainText("thiếu âm thanh nên Buyer được hoàn 30%");
  await expect(card).not.toContainText("khác tỷ lệ");
  const thread = await log.innerText();
  expect(thread.indexOf("Arbiter đã phân xử")).toBeLessThan(thread.indexOf("Phán quyết của Arbiter"));
});

test("a ruling whose share differs from the chain payment is flagged", async ({ page }) => {
  const dispute = { openedByRole: "", reason: "", reasonLabel: "Không ghi lý do", detail: "", createdAt: "2026-11-05T08:00:00Z",
    rulingSellerShareBps: 7000, rulingText: "Chia theo mức độ hoàn thành của bản giao.", ruledAt: "2026-11-05T09:00:00Z", rulingMatchesChain: false };
  await open(page, { role: "Seller", state: "Resolved", canSend: false, messages: [], dispute, events: [{ name: "Resolved", blockNumber: 30, logIndex: 0 }] });
  await expect(page.getByRole("article", { name: "Phán quyết của Arbiter" })).toContainText("khác tỷ lệ ghi trong phán quyết");
});

test("the Arbiter's dossier lists the reason, file hashes against the chain and who downloaded what", async ({ page }) => {
  const dossier = { state: "Disputed", description: "Làm game", acceptanceCriteria: "Có âm thanh", category: "programming", productType: "source", amountWei: "10000000000000000",
    deliveryDeadline: 4102444800, reviewWindow: 86400, reviewDeadline: 4102531200, deliveryHash: "0x" + "ab".repeat(32), standardTermsVersion: "2026-11-05", termsHash: "0x" + "ef".repeat(32), jobTitle: "Game 2D",
    dispute: { openedByRole: "Buyer", reason: "wrong_requirements", reasonLabel: "File không đúng yêu cầu", detail: "Thiếu âm thanh", createdAt: "2026-11-05T08:00:00Z", rulingSellerShareBps: null, rulingText: null, ruledAt: null },
    files: [{ id: "f1", kind: "product", fileName: "game.zip", length: 3, sha256: "0x" + "ab".repeat(32), uploadedByRole: "Seller", createdAt: "2026-11-05T07:00:00Z", matchesDeliveryHash: true }],
    downloads: [{ fileName: "game.zip", kind: "product", role: "Buyer", downloadedAt: "2026-11-05T07:30:00Z" }],
    events: [{ name: "Disputed", blockNumber: 12, transactionHash: "0x01", blockTimestamp: 1762329600 }], addenda: [], messageCount: 3, evidenceRequestCount: 1 };
  await open(page, { role: "Arbiter", state: "Disputed", canSend: false, messages: [], events: [] }, { wallet: arbiter, dossier });
  const panel = page.getByRole("region", { name: "Hồ sơ tranh chấp" });
  await expect(panel).toContainText("Buyer · File không đúng yêu cầu");
  await expect(panel).toContainText("khớp hash bàn giao trên chain");
  await expect(panel).toContainText("Buyer tải game.zip");
  await expect(panel).toContainText("Từ yêu cầu trên sàn: Game 2D");
  await expect(panel).toContainText("3 tin, trong đó 1 yêu cầu bổ sung bằng chứng");
});

test("GĐ 11: a party proposes an amendment, the other agrees, and the combined contract lists it with its hash", async ({ page }) => {
  const chat: Chat = { role: "Buyer", state: "Funded", canSend: true, messages: [], events: [], amendments: [amendment()] };
  const { posted } = await open(page, chat);
  const log = page.getByRole("log", { name: "Tin nhắn" });
  await expect(log).toContainText("Phụ lục: Đổi sang React");
  await page.getByRole("button", { name: "Đồng ý phụ lục" }).click();
  await expect(log).toContainText("Phụ lục số 1: Đổi sang React");
  await expect(log).toContainText("Hash: 0x77777777");

  await page.getByRole("button", { name: "Đề xuất phụ lục điều chỉnh" }).click();
  const form = page.getByRole("form", { name: "Đề xuất phụ lục điều chỉnh" });
  await form.getByLabel("Tiêu đề").fill("Thêm dark mode");
  await form.getByLabel("Nội dung điều chỉnh").fill("Có nút chuyển giao diện tối");
  await form.getByRole("button", { name: "Gửi phụ lục" }).click();
  await expect(log).toContainText("Phụ lục: Thêm dark mode");
  expect(posted).toEqual([{ accept: true }, { title: "Thêm dark mode", content: "Có nút chuyển giao diện tối" }]);

  await page.getByRole("button", { name: "Xem hợp đồng tổng hợp" }).click();
  const sheet = page.getByRole("region", { name: "Hợp đồng tổng hợp" });
  await expect(sheet).toContainText("Seller giữ quyền, Buyer được sử dụng");
  await expect(sheet).toContainText("Đổi sang React");
  await expect(sheet).toContainText("0x" + "77".repeat(32));
  await expect(sheet.getByRole("button", { name: "In / Lưu PDF" })).toBeEnabled();
});

test("GĐ 11: once the agreed change requests are used up the Buyer can only approve a preview", async ({ page }) => {
  const chat: Chat = { role: "Buyer", state: "Funded", canSend: true, messages: [], events: [], previews: [preview()] };
  const { posted } = await open(page, chat);
  const card = page.getByRole("article", { name: "Bản xem trước" });
  await expect(card).toContainText("Bản xem trước vòng 3");
  await card.getByLabel("Ghi chú cho Seller").fill("Còn lệch nút");
  await expect(card.getByRole("button", { name: "Yêu cầu sửa" })).toBeDisabled();
  await expect(card).toContainText("Đã dùng hết 2 lần yêu cầu sửa");
  await card.getByRole("button", { name: "Đạt" }).click();
  await expect(card).toContainText("Buyer đã duyệt");
  expect(posted).toEqual([{ approve: true, note: "Còn lệch nút" }]);
});
