import { test, expect } from "@playwright/test";
import type { Page } from "@playwright/test";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { WEI_PER_VND, WITHDRAWAL_MAX_VND, WITHDRAWAL_MIN_VND } from "../src/domain/money";

const account = "0x1111111111111111111111111111111111111111";
const network = { status: "Ready", deploymentId: "bank-test", chainId: "31337", contractAddress: "0x4444444444444444444444444444444444444444", deploymentBlock: 1, deploymentBlockHash: "0x" + "ab".repeat(32), lastIndexedBlock: 1, checkedAt: "2099-01-01T00:00:00Z" };
const wei = (vnd: number) => (BigInt(vnd) * WEI_PER_VND).toString();
const bankRow = (id: string, sepayId: number, amount: number, reason: string) => ({ id, sepayId, transferType: "in", amount, code: null, content: "chuyen tien " + sepayId, transactionDate: "2026-11-06 10:00:00", receivedAt: "2026-11-06T03:00:00Z", status: "Unmatched", reason, depositRequestId: null, resolvedAt: null, note: null as string | null });
const withdrawal = (id: string, amountVnd: number, extra: Record<string, unknown> = {}) => ({ id, amountVnd, amountWei: wei(amountVnd), status: "Pending", bankName: "MB Bank", accountNumber: "0001234567", accountName: "NGUYEN VAN A", createdAt: "2026-11-06T03:00:00Z", processedAt: null, bankReference: null, reason: null, email: "buyer@example.test", fullName: "Buyer Test", ...extra });
const reconciliation = { bankIn: 300000, bankInToWallets: 0, bankUnresolved: 200000, withdrawalsPaid: 0, withdrawalsPending: 80000, ledgerBalances: 220000, lockedInOrders: 0, bankHeld: 300000, owed: 300000, gap: 0, nonBankCredits: 0, leftThroughOrders: 0, unexplained: 0, withdrawalsToWallets: 0, accountantHolds: 0 };
const accountant = { email: "ketoan@studentescrow.test", role: { accountant: true, admin: false } };

type Call = { id: string; body: unknown };

async function fixture(page: Page, options: { email: string; role: { accountant: boolean; admin: boolean }; balanceVnd?: number }) {
  const bank = [bankRow("b1", 101, 150000, "Số tiền chuyển 150.000 ₫ khác số tiền yêu cầu 200.000 ₫."), bankRow("b2", 102, 50000, "Nội dung chuyển khoản không có mã nạp.")];
  const queue: Record<string, unknown>[] = [withdrawal("w1", 50000), withdrawal("w2", 30000)];
  const own: Record<string, unknown>[] = [];
  let balance = options.balanceVnd ?? 0;
  const calls = { resolves: [] as Call[], pays: [] as Call[], rejects: [] as Call[], creates: [] as Record<string, unknown>[], cancels: [] as string[] };
  await page.addInitScript(email => {
    sessionStorage.setItem("escrow.session", JSON.stringify({ accessToken: "token", expiresAt: "2099-01-01T00:00:00Z", user: { id: "u", fullName: "Test User", email } }));
    (window as any).ethereum = { isMetaMask: true, on() {}, removeListener() {}, request: async ({ method }: { method: string }) => { if (method === "eth_accounts") return []; if (method === "eth_chainId") return "0x7a69"; throw new Error("no"); } };
  }, options.email);
  await page.route("**/rpc", async route => {
    const body = route.request().postDataJSON();
    const answer = (item: { id: number; method: string }) => ({ jsonrpc: "2.0", id: item.id, result: item.method === "eth_chainId" ? "0x7a69" : item.method === "eth_call" ? "0x" + "0".repeat(63) + "1" : "0x2" });
    await route.fulfill({ json: Array.isArray(body) ? body.map(answer) : answer(body) });
  });
  await page.route("**/api/**", route => {
    const request = route.request();
    const url = new URL(request.url());
    const path = url.pathname;
    const status = url.searchParams.get("status");
    const resolved = path.match(/bank-transactions\/(\w+)\/resolve$/);
    if (resolved) {
      const body = request.postDataJSON(); calls.resolves.push({ id: resolved[1], body });
      const item = bank.find(entry => entry.id === resolved[1])!; item.status = "Resolved"; item.note = body.note;
      return route.fulfill({ json: item });
    }
    const handled = path.match(/accounting\/withdrawals\/(\w+)\/(pay|reject)$/);
    if (handled) {
      const body = request.postDataJSON(); (handled[2] === "pay" ? calls.pays : calls.rejects).push({ id: handled[1], body });
      const item = queue.find(entry => entry.id === handled[1])!;
      Object.assign(item, handled[2] === "pay" ? { status: "Paid", bankReference: body.bankReference } : { status: "Rejected", reason: body.reason });
      return route.fulfill({ json: item });
    }
    const cancelled = path.match(/wallets\/withdrawals\/(\w+)\/cancel$/);
    if (cancelled) {
      calls.cancels.push(cancelled[1]);
      const item = own.find(entry => entry.id === cancelled[1])!; item.status = "Cancelled"; balance += item.amountVnd as number;
      return route.fulfill({ json: item });
    }
    if (path.endsWith("/wallets/withdrawals") && request.method() === "POST") {
      const body = request.postDataJSON(); calls.creates.push(body);
      const created = withdrawal("w9", body.amountVnd, { bankName: body.bankName, accountNumber: body.accountNumber, accountName: String(body.accountName).toUpperCase(), email: null, fullName: null });
      own.unshift(created); balance -= body.amountVnd;
      return route.fulfill({ json: created });
    }
    return route.fulfill({ json: path.endsWith("/health/blockchain") ? network
      : path.endsWith("/accounting/role") ? options.role
      : path.endsWith("/accounting/bank-transactions") ? status ? bank.filter(entry => entry.status === status) : bank
      : path.endsWith("/accounting/withdrawals") ? status ? queue.filter(entry => entry.status === status) : queue
      : path.endsWith("/accounting/reconciliation") ? reconciliation
      : path.endsWith("/wallets/withdrawals") ? own
      : path.endsWith("/wallets/me") ? { linked: true, address: account, chainId: 31337, custodial: true }
      : path.endsWith("/admin/accounts") ? { accounts: [], ledgerTotalWei: "0", ledgerTotalVnd: "0", treasuryWei: "0", contractWei: "0" }
      : path.endsWith("/wallets/account") ? { custodial: true, address: account, balanceWei: wei(balance), balanceVnd: String(balance), lockedWei: "0", lockedVnd: "0", vndPerEth: 10000, entries: [] }
      : path.endsWith("/kyc/me") ? { status: "VERIFIED", isMock: true, reasonCode: null, maskedStudentNumber: "DEMO-***456" }
      : [] });
  });
  return calls;
}
const nav = (page: Page) => page.getByRole("navigation", { name: "Chức năng" });

test("the Accountant lands on the accounting workspace and never sees orders", async ({ page }) => {
  await fixture(page, accountant);
  await page.goto("/");
  await expect(nav(page).getByRole("button", { name: "Kế toán" })).toHaveAttribute("aria-current", "page");
  await expect(nav(page).getByRole("button", { name: "Đơn hàng" })).toHaveCount(0);
  await expect(page.getByTestId("reconciliation-unexplained")).toHaveText("0 ₫");
  await expect(page.getByRole("region", { name: "Đối soát", exact: true })).toContainText("200.000 ₫ tiền về chưa khớp");
});

test("the Accountant credits an unmatched transfer to an account by email", async ({ page }) => {
  const calls = await fixture(page, accountant);
  await page.goto("/");
  const section = page.getByRole("region", { name: "Đối soát chuyển khoản" });
  await expect(section).toContainText("khác số tiền yêu cầu");
  await section.getByRole("row", { name: /101/ }).getByRole("button", { name: "Xử lý" }).click();
  const form = section.getByRole("form", { name: "Xử lý giao dịch SePay 101" });
  await form.getByLabel("Email tài khoản nhận").fill("buyer@example.test");
  await form.getByLabel("Ghi chú xử lý").fill("Chuyển thiếu, ghi có đúng số nhận được");
  await form.getByRole("button", { name: "Xác nhận" }).click();
  await expect.poll(() => calls.resolves).toEqual([{ id: "b1", body: { action: "credit", email: "buyer@example.test", note: "Chuyển thiếu, ghi có đúng số nhận được" } }]);
  await expect(section.getByRole("row", { name: /101/ })).toHaveCount(0);
  await expect(section).toContainText("102");
});

test("the Accountant records a paid withdrawal and rejects another", async ({ page }) => {
  const calls = await fixture(page, accountant);
  await page.goto("/");
  const section = page.getByRole("region", { name: "Yêu cầu rút tiền" });
  await expect(section).toContainText("0001234567");
  await section.getByRole("row").filter({ hasText: "50.000 ₫" }).getByRole("button", { name: "Xử lý" }).click();
  let form = section.getByRole("form", { name: "Xử lý yêu cầu rút của buyer@example.test" });
  await form.getByLabel("Mã giao dịch hoặc lý do").fill("FT26310001");
  await form.getByRole("button", { name: "Xác nhận" }).click();
  await expect.poll(() => calls.pays).toEqual([{ id: "w1", body: { bankReference: "FT26310001" } }]);
  await section.getByRole("row").filter({ hasText: "30.000 ₫" }).getByRole("button", { name: "Xử lý" }).click();
  form = section.getByRole("form", { name: "Xử lý yêu cầu rút của buyer@example.test" });
  await form.getByLabel(/Từ chối/).check();
  await form.getByLabel("Mã giao dịch hoặc lý do").fill("Sai tên chủ tài khoản");
  await form.getByRole("button", { name: "Xác nhận" }).click();
  await expect.poll(() => calls.rejects).toEqual([{ id: "w2", body: { reason: "Sai tên chủ tài khoản" } }]);
  await expect(section).toContainText("Không có yêu cầu rút nào đang chờ.");
});

test("the Admin sees the accounting queues but cannot act on them", async ({ page }) => {
  await fixture(page, { email: "viego.hvnh@gmail.com", role: { accountant: false, admin: true } });
  await page.goto("/");
  await nav(page).getByRole("button", { name: "Kế toán" }).click();
  await expect(page.getByRole("region", { name: "Yêu cầu rút tiền" })).toContainText("Admin chỉ xem");
  await expect(page.getByRole("region", { name: "Đối soát chuyển khoản" })).toContainText("150.000 ₫");
  await expect(page.getByRole("button", { name: "Xử lý" })).toHaveCount(0);
  // The bank queue left the admin page with the move.
  await nav(page).getByRole("button", { name: "Quản trị" }).click();
  await expect(page.getByRole("region", { name: "Đối soát chuyển khoản" })).toHaveCount(0);
});

test("an ordinary account has no accounting tab", async ({ page }) => {
  await fixture(page, { email: "buyer@example.test", role: { accountant: false, admin: false } });
  await page.goto("/");
  await expect(nav(page).getByRole("button", { name: "Đơn hàng" })).toBeVisible();
  await expect(nav(page).getByRole("button", { name: "Kế toán" })).toHaveCount(0);
});

test("a custodial user withdraws to a bank account and can cancel while it is pending", async ({ page }) => {
  const calls = await fixture(page, { email: "buyer@example.test", role: { accountant: false, admin: false }, balanceVnd: 200000 });
  await page.goto("/");
  await page.getByRole("button", { name: "Ví", exact: true }).click();
  const panel = page.getByRole("region", { name: "Rút tiền" });
  await panel.getByLabel("Số tiền (VND)").fill("9.000");
  await panel.getByLabel("Ngân hàng").fill("MB Bank");
  await panel.getByLabel("Số tài khoản").fill("0001234567");
  await panel.getByLabel("Tên chủ tài khoản").fill("nguyen van a");
  await panel.getByRole("button", { name: "Gửi yêu cầu rút" }).click();
  await expect(panel.getByRole("alert")).toContainText("từ 10.000 ₫ đến 5.000.000 ₫");
  expect(calls.creates).toEqual([]);
  await panel.getByLabel("Số tiền (VND)").fill("80.000");
  await panel.getByRole("button", { name: "Gửi yêu cầu rút" }).click();
  await expect.poll(() => calls.creates.length).toBe(1);
  expect(calls.creates[0]).toMatchObject({ amountVnd: 80000, bankName: "MB Bank", accountNumber: "0001234567", accountName: "nguyen van a" });
  expect(calls.creates[0].reference).toMatch(/^[0-9a-f-]{36}$/);
  await expect(panel.getByRole("status")).toContainText("Đã trừ 80.000 ₫");
  await expect(page.getByTestId("ledger-balance")).toContainText("120.000 ₫");
  await expect(panel.locator(".deposit-history")).toContainText("Chờ chuyển khoản");
  await panel.getByRole("button", { name: "Hủy" }).click();
  await expect.poll(() => calls.cancels).toEqual(["w9"]);
  await expect(panel.locator(".deposit-history")).toContainText("Đã hủy");
  await expect(page.getByTestId("ledger-balance")).toContainText("200.000 ₫");
});

test("withdrawal limits match the server", () => {
  const server = readFileSync(resolve("../backend/StudentEscrow.Application/Wallets/WithdrawalContracts.cs"), "utf8");
  const literal = (value: number) => value.toLocaleString("en-US").replace(/,/g, "_");
  expect(server).toContain(`MinVnd = ${literal(WITHDRAWAL_MIN_VND)};`);
  expect(server).toContain(`MaxVnd = ${literal(WITHDRAWAL_MAX_VND)};`);
});
