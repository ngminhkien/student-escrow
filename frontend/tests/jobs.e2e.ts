import { test, expect } from "@playwright/test";
import type { Page } from "@playwright/test";
import { parseEther, sha256, toUtf8Bytes } from "ethers";

// The marketplace (plan 4.2): requests, offers and picking one, against a mocked API. Custodial accounts, so no MetaMask.
const account = "0x1111111111111111111111111111111111111111";
const seller = "0x2222222222222222222222222222222222222222";
const network = { status: "Ready", deploymentId: "jobs-test", chainId: "31337", contractAddress: "0x4444444444444444444444444444444444444444", deploymentBlock: 1, deploymentBlockHash: "0x" + "ab".repeat(32), lastIndexedBlock: 2, checkedAt: "2099-01-01T00:00:00Z" };
const text = "1. Phạm vi\nĐiều khoản thử.";
const terms = { version: "2026-11-v3", title: "Điều khoản", text, hash: sha256(toUtf8Bytes(text)) };
const draftId = "00000000-0000-0000-0000-0000000000d1";
const draft = { id: draftId, deploymentId: network.deploymentId, buyer: account, seller, arbiter: "0x3333333333333333333333333333333333333333", amountWei: parseEther("45").toString(),
  description: "Slide bảo vệ\n\n20 slide tiếng Việt", acceptanceCriteria: "Đủ 20 slide", deliveryDeadline: 2000000000, reviewWindow: 172800, clientReference: "0x" + "11".repeat(32),
  termsJson: "", termsHash: "", standardTermsVersion: "2026-11-v3", createdAt: "2026-01-01T00:00:00Z", productType: "document" };
const accountView = { custodial: true, address: account, balanceWei: "0", balanceVnd: "0", lockedWei: "0", lockedVnd: "0", vndPerEth: 10000, entries: [] };

type Offer = Record<string, unknown> & { id: string; priceVnd: number; duration: number; status: string };
function job(mine: boolean, offers: Offer[], extra: Record<string, unknown> = {}) {
  return { id: "job-1", title: "Slide bảo vệ", description: "20 slide tiếng Việt", acceptanceCriteria: "Đủ 20 slide", productType: "document", category: "documents",
    budgetVnd: 400000, duration: 5, reviewDuration: 2, durationUnit: "days", status: "Open", createdAt: "2026-11-07T00:00:00Z", expiresAt: "2026-11-14T00:00:00Z",
    buyerName: "Buyer Test", mine, offerCount: 2, myOffer: mine ? null : offers[0] ?? null, draftId: null as string | null, offers, ...extra };
}
const offer = (id: string, sellerName: string, priceVnd: number, status = "Pending"): Offer => ({ id, jobPostId: "job-1", jobTitle: "Slide bảo vệ", jobStatus: "Open", sellerName,
  priceVnd, duration: 4, durationUnit: "days", message: "Làm trong 4 ngày", status, overBudget: priceVnd > 400000, createdAt: "2026-11-07T00:00:00Z", updatedAt: "2026-11-07T00:00:00Z", draftId: null });

async function fixture(page: Page, options: { mine: boolean; email?: string; allowMinutes?: boolean; ai?: boolean }) {
  const posted: { path: string; method: string; body: unknown }[] = [];
  const searches: string[] = [];
  let current = job(options.mine, options.mine ? [offer("o1", "Seller A", 380000), offer("o2", "Seller B", 450000)] : []);
  await page.addInitScript(({ email }) => {
    sessionStorage.setItem("escrow.session", JSON.stringify({ accessToken: "jobs", expiresAt: "2099-01-01T00:00:00Z", user: { id: "jobs", fullName: "Jobs test", email } }));
    (window as any).ethereum = { isMetaMask: true, request: async () => { throw new Error("MetaMask must not be used"); } };
  }, { email: options.email ?? "buyer@example.test" });
  await page.route("**/rpc", async route => {
    const body = route.request().postDataJSON();
    const answer = (item: { id: number; method: string }) => ({ jsonrpc: "2.0", id: item.id, result:
      item.method === "eth_chainId" ? "0x7a69" : item.method === "eth_call" ? "0x" + "0".repeat(63) + "1"
      : item.method === "eth_getBlockByNumber" ? { number: "0x2", hash: network.deploymentBlockHash, parentHash: network.deploymentBlockHash, timestamp: "0x6553f100", nonce: "0x0000000000000000", difficulty: "0x0", gasLimit: "0x1c9c380", gasUsed: "0x0", miner: account, extraData: "0x", transactions: [], baseFeePerGas: "0x1" }
      : item.method === "eth_blockNumber" ? "0x2" : "0x0" });
    await route.fulfill({ json: Array.isArray(body) ? body.map(answer) : answer(body) });
  });
  await page.route("**/api/**", route => {
    const request = route.request();
    const url = new URL(request.url());
    const path = url.pathname;
    const method = request.method();
    if (path.endsWith("/ai/status")) return route.fulfill({ json: { enabled: !!options.ai, provider: "Google Gemini" } });
    if (path.endsWith("/ai/criteria")) { posted.push({ path, method, body: request.postDataJSON() }); return route.fulfill({ json: { criteria: ["Có 20 slide", "Đúng mẫu của khoa"], notice: "Gợi ý do AI tạo, chỉ để tham khảo." } }); }
    if (path.includes("/api/jobs")) {
      if (method !== "GET") posted.push({ path, method, body: request.postDataJSON() });
      if (path.endsWith("/seller")) return route.fulfill({ json: { fullName: "Seller B", memberSince: "2026-12-01T00:00:00Z", kycVerified: true, orders: 5, completed: 3, disputed: 1,
        refunded: 1, cancelled: 0, active: 1, completionPercent: 60, completedVolumeWei: "30000000000000000000", recent: [{ category: "web", productType: "source", state: "Completed", amountWei: "10000000000000000000" }] } });
      if (path.endsWith("/jobs/settings")) return route.fulfill({ json: { allowMinutes: !!options.allowMinutes, openMinutes: options.allowMinutes ? 30 : 10080 } });
      if (path.endsWith("/jobs/mine")) return route.fulfill({ json: options.mine ? [current] : [] });
      if (path.endsWith("/jobs/offers")) return route.fulfill({ json: current.myOffer ? [current.myOffer] : [] });
      if (path.endsWith("/api/jobs") && method === "GET") { searches.push(url.search); return route.fulfill({ json: [current] }); }
      if (path.endsWith("/api/jobs") && method === "POST") { current = job(true, [], { title: (request.postDataJSON() as { title: string }).title, offerCount: 0 }); return route.fulfill({ status: 201, json: current }); }
      if (path.endsWith("/offer") && method === "PUT") {
        const body = request.postDataJSON() as { priceVnd: number; duration: number };
        const mineOffer = { ...offer("o3", "Jobs test", body.priceVnd), duration: body.duration };
        current = { ...current, myOffer: mineOffer, offers: [mineOffer], offerCount: 3 };
        return route.fulfill({ json: current });
      }
      if (path.endsWith("/accept")) {
        current = { ...current, status: "Assigned", draftId, offers: current.offers.map(item => ({ ...item, status: item.id === "o2" ? "Accepted" : "Closed", draftId: item.id === "o2" ? draftId : null })) };
        return route.fulfill({ json: current });
      }
      return route.fulfill({ json: current });
    }
    if (path.endsWith("/orders/terms")) return route.fulfill({ json: terms });
    if (path.includes("/chat")) return route.fulfill({ json: path.endsWith("/unread") ? [] : { messages: [], latestSeq: 0, lastReadSeq: 0, role: "Buyer", canSend: true } });
    if (path.endsWith("/accounting/role")) return route.fulfill({ json: { accountant: false, admin: false } });
    return route.fulfill({ json: path.endsWith("/health/blockchain") ? network
      : path.endsWith("/wallets/me") ? { linked: true, address: account, chainId: 31337, custodial: true }
      : path.endsWith("/wallets/account") ? accountView
      : path.endsWith("/wallets/deposits") || path.endsWith("/wallets/withdrawals") ? []
      : path.endsWith("/kyc/me") ? { status: "VERIFIED", isMock: true, reasonCode: null, maskedStudentNumber: "DEMO-***456" }
      : path.endsWith("/orders") ? [] : path.endsWith("/events") ? []
      : { draft, chain: null, termsMatch: false, syncStatus: "Ready", files: [], deliveryFileMatchesChain: false, lastIndexedBlock: 2, checkedAt: "2099-01-01T00:00:00Z" } });
  });
  return { posted, searches };
}

const nav = (page: Page, name: string) => page.getByRole("navigation", { name: "Chức năng" }).getByRole("button", { name, exact: true });

test("a Buyer posts a request with a reference budget; minutes exist only where the server allows them", async ({ page }) => {
  const { posted } = await fixture(page, { mine: false, allowMinutes: true });
  await page.goto("/");
  await nav(page, "Sàn").click();
  await page.getByRole("button", { name: "Đăng yêu cầu", exact: true }).click();
  const form = page.getByRole("region", { name: "Đăng yêu cầu" });
  await expect(form).toContainText("30 phút");
  await form.getByLabel("Tiêu đề").fill("Slide bảo vệ");
  await form.getByLabel("Sản phẩm bàn giao").selectOption("document");
  await expect(form.getByLabel("Tiêu chí nghiệm thu")).toHaveValue(/Một file PDF, DOCX hoặc PPTX/);
  await form.getByLabel("Mô tả công việc").fill("20 slide tiếng Việt");
  await form.getByLabel("Ngân sách tham khảo", { exact: false }).fill("400.050");
  await form.getByRole("button", { name: "Đăng yêu cầu", exact: true }).click();
  await expect(form.getByRole("alert")).toContainText("bội số của 100");
  expect(posted).toHaveLength(0);
  await form.getByLabel("Ngân sách tham khảo", { exact: false }).fill("400.000");
  await form.getByLabel("Đơn vị thời gian").selectOption("minutes");
  await form.getByLabel("Thời gian giao mong muốn (phút)").fill("45");
  await form.getByRole("button", { name: "Đăng yêu cầu", exact: true }).click();
  await expect.poll(() => posted.length).toBe(1);
  expect(posted[0].body).toMatchObject({ title: "Slide bảo vệ", productType: "document", category: "documents", budgetVnd: 400000, duration: 45, durationUnit: "minutes" });
  await expect(page.getByRole("region", { name: "Chi tiết yêu cầu" })).toContainText("Slide bảo vệ");
});

test("without minute mode the form offers days only", async ({ page }) => {
  await fixture(page, { mine: false });
  await page.goto("/");
  await nav(page, "Sàn").click();
  await page.getByRole("button", { name: "Đăng yêu cầu", exact: true }).click();
  await expect(page.getByLabel("Thời gian giao mong muốn (ngày)")).toBeVisible();
  await expect(page.getByLabel("Đơn vị thời gian")).toHaveCount(0);
});

test("a Seller filters the market and sends an offer in whole hundreds; over budget is flagged, not refused", async ({ page }) => {
  const { posted, searches } = await fixture(page, { mine: false });
  await page.goto("/");
  await nav(page, "Sàn").click();
  await page.getByRole("search").getByLabel("Sản phẩm").selectOption("document");
  await page.getByRole("search").getByRole("button", { name: "Lọc" }).click();
  await expect.poll(() => searches.at(-1)).toContain("productType=document");
  await page.getByRole("button", { name: "Xem yêu cầu Slide bảo vệ" }).click();
  const detail = page.getByRole("region", { name: "Chi tiết yêu cầu" });
  await expect(detail.getByTestId("job-product")).toContainText("Tài liệu");
  // Other Sellers' offers are not shown, only how many there are.
  await expect(detail.getByTestId("job-offer-count")).toHaveText("2");
  await expect(detail.getByRole("list")).toHaveCount(0);
  const form = detail.getByRole("form", { name: "Gửi đề xuất" });
  await form.getByLabel("Giá đề xuất (VND)").fill("450.050");
  await form.getByRole("button", { name: "Gửi đề xuất" }).click();
  await expect(form.getByRole("alert")).toContainText("bội số của 100");
  await form.getByLabel("Giá đề xuất (VND)").fill("450.000");
  await expect(form.getByRole("note")).toContainText("vượt ngân sách");
  await form.getByLabel("Thời gian giao (ngày)").fill("4");
  await form.getByLabel("Lời nhắn cho Buyer").fill("Làm trong 4 ngày");
  await form.getByRole("button", { name: "Gửi đề xuất" }).click();
  await expect.poll(() => posted.length).toBe(1);
  expect(posted[0]).toMatchObject({ method: "PUT", path: "/api/jobs/job-1/offer", body: { priceVnd: 450000, duration: 4, message: "Làm trong 4 ngày" } });
  await expect(detail.getByRole("button", { name: "Cập nhật đề xuất" })).toBeVisible();
  await expect(detail.getByRole("button", { name: "Rút đề xuất" })).toBeVisible();

  await nav(page, "Công việc").click();
  await page.getByRole("button", { name: "Đề xuất tôi gửi" }).click();
  await expect(page.getByRole("region", { name: "Công việc của tôi" })).toContainText("450.000 ₫");
});

test("the Buyer picks an offer after agreeing to the terms and lands on the new order", async ({ page }) => {
  const { posted } = await fixture(page, { mine: true });
  await page.goto("/");
  await nav(page, "Công việc").click();
  await page.getByRole("button", { name: "Xem yêu cầu Slide bảo vệ" }).click();
  const offers = page.getByRole("region", { name: "Đề xuất đã nhận" });
  await expect(offers.getByRole("listitem")).toHaveCount(2);
  await expect(offers.getByRole("listitem", { name: "Đề xuất của Seller B" }).getByTestId("over-budget")).toBeVisible();
  await expect(offers.getByRole("listitem", { name: "Đề xuất của Seller A" }).getByTestId("over-budget")).toHaveCount(0);
  await offers.getByRole("listitem", { name: "Đề xuất của Seller B" }).getByRole("button", { name: "Chọn đề xuất này" }).click();
  const confirm = page.getByRole("group", { name: "Xác nhận chọn đề xuất" });
  const pick = confirm.getByRole("button", { name: "Xác nhận chọn và tạo đơn" });
  await expect(pick).toBeDisabled();
  await confirm.getByLabel("Tôi đã đọc và đồng ý", { exact: false }).check();
  await pick.click();
  await expect.poll(() => posted.length).toBe(1);
  expect(posted[0]).toMatchObject({ path: "/api/jobs/job-1/offers/o2/accept", body: { acceptedTermsVersion: terms.version, priceVnd: 450000, duration: 4 } });
  await expect(page.getByRole("region", { name: "Chi tiết đơn", exact: true })).toBeVisible();
  expect(new URL(page.url()).searchParams.get("order")).toBe(draftId);
  // The request title heads the order; the description follows it.
  await expect(page.getByRole("heading", { name: "Slide bảo vệ", level: 2 })).toBeVisible();
});

test("the order page keeps the chat beside the work on desktop and in its own pane on a phone", async ({ page }) => {
  await fixture(page, { mine: true });
  await page.goto(`/?order=${draftId}`);
  const chat = page.getByRole("region", { name: "Trò chuyện trong đơn" });
  const summary = page.getByLabel("Tóm tắt thỏa thuận");
  await expect(chat).toBeVisible();
  const [chatBox, summaryBox] = [await chat.boundingBox(), await summary.boundingBox()];
  expect(chatBox!.x).toBeGreaterThan(summaryBox!.x + summaryBox!.width - 1);
  await page.setViewportSize({ width: 375, height: 800 });
  await expect(chat).toBeHidden();
  await expect(summary).toBeVisible();
  await page.getByRole("group", { name: "Khu vực của đơn" }).getByRole("button", { name: "Trò chuyện" }).click();
  await expect(chat).toBeVisible();
  await expect(summary).toBeHidden();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
});

test("the wallet has its own tab and the Admin, as Arbiter, has no marketplace", async ({ page }) => {
  await fixture(page, { mine: false });
  await page.goto("/");
  await nav(page, "Ví").click();
  await expect(page.getByRole("region", { name: "Nạp tiền" })).toBeVisible();
  await nav(page, "Tài khoản").click();
  await expect(page.getByRole("region", { name: "Nạp tiền" })).toHaveCount(0);
  await expect(page.getByText("Nạp, rút và lịch sử số dư nằm ở tab Ví.")).toBeVisible();
});

test("the Admin sees no Sàn, Công việc or Ví", async ({ page }) => {
  await fixture(page, { mine: false, email: "viego.hvnh@gmail.com" });
  await page.goto("/");
  await expect(nav(page, "Phân xử")).toBeVisible();
  for (const name of ["Sàn", "Công việc", "Ví"]) await expect(nav(page, name)).toHaveCount(0);
});

test("GĐ 8: the Buyer opens a Seller's record from the offer before choosing", async ({ page }) => {
  await fixture(page, { mine: true });
  await page.goto("/");
  await nav(page, "Công việc").click();
  await page.getByRole("button", { name: "Xem yêu cầu Slide bảo vệ" }).click();
  const offer = page.getByRole("region", { name: "Đề xuất đã nhận" }).getByRole("listitem", { name: "Đề xuất của Seller B" });
  await offer.getByRole("button", { name: "Xem hồ sơ Seller" }).click();
  const profile = offer.getByLabel("Hồ sơ Seller B");
  await expect(profile).toContainText("Đã xác minh danh tính");
  await expect(profile).toContainText("60%");
  await expect(profile).toContainText("Hoàn thành");
  await offer.getByRole("button", { name: "Ẩn hồ sơ Seller" }).click();
  await expect(profile).toHaveCount(0);
});

test("GĐ 13: AI suggests acceptance criteria only when it is on, and the Buyer can still edit them", async ({ page }) => {
  const { posted } = await fixture(page, { mine: false, ai: true });
  await page.goto("/");
  await nav(page, "Sàn").click();
  await page.getByRole("button", { name: "Đăng yêu cầu", exact: true }).click();
  const form = page.getByRole("region", { name: "Đăng yêu cầu" });
  await expect(form).toContainText("được che trước khi gửi");
  await form.getByRole("button", { name: "Gợi ý tiêu chí bằng AI" }).click();
  await expect(form).toContainText("Nhập tiêu đề");
  expect(posted).toHaveLength(0);
  await form.getByLabel("Tiêu đề").fill("Slide bảo vệ");
  await form.getByLabel("Mô tả công việc").fill("20 slide");
  await form.getByRole("button", { name: "Gợi ý tiêu chí bằng AI" }).click();
  await expect(form.getByLabel("Tiêu chí nghiệm thu")).toHaveValue("- Có 20 slide\n- Đúng mẫu của khoa");
  expect(posted[0]).toMatchObject({ path: "/api/ai/criteria", body: { title: "Slide bảo vệ", description: "20 slide", productType: "source" } });
  await expect(form).toContainText("chỉ để tham khảo");
});

test("GĐ 13: with AI off there is no AI button", async ({ page }) => {
  await fixture(page, { mine: false });
  await page.goto("/");
  await nav(page, "Sàn").click();
  await page.getByRole("button", { name: "Đăng yêu cầu", exact: true }).click();
  await expect(page.getByRole("region", { name: "Đăng yêu cầu" }).getByLabel("Tiêu đề")).toBeVisible();
  await expect(page.getByRole("button", { name: "Gợi ý tiêu chí bằng AI" })).toHaveCount(0);
});
