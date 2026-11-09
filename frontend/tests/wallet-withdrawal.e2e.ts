import { test, expect } from "@playwright/test";
import type { Page } from "@playwright/test";
import { sha256, toUtf8Bytes } from "ethers";
import { WEI_PER_VND } from "../src/domain/money";

// MetaMask withdrawals: the user's panel and the Accountant's queue. Nothing here signs; the real chain steps run in smoke:wallet-withdrawal.
const account = "0x7777777777777777777777777777777777777777";
const network = { status: "Ready", deploymentId: "wallet-withdraw", chainId: "31337", contractAddress: "0x4444444444444444444444444444444444444444", deploymentBlock: 1, deploymentBlockHash: "0x" + "ab".repeat(32), lastIndexedBlock: 1, checkedAt: "2099-01-01T00:00:00Z" };
const text = "1. Phạm vi\nÁp dụng cho mọi đơn.";
const terms = { version: "2026-11-v2", title: "Điều khoản giao dịch", text, hash: sha256(toUtf8Bytes(text)) };
const now = 2_000_000_000;
const wei = (vnd: number) => (BigInt(vnd) * WEI_PER_VND).toString();
const row = (id: string, amountVnd: number, extra: Record<string, unknown> = {}) => ({ id, amountVnd, amountWei: wei(amountVnd), status: "Pending", bankName: "MB Bank",
  accountNumber: "0009876543", accountName: "TRAN THI B", createdAt: "2026-11-06T03:00:00Z", processedAt: null, bankReference: null, reason: null,
  email: "seller@example.test", fullName: "Wallet Seller", draftId: "d-" + id, chainState: null, deliveryDeadline: now + 900, reviewDeadline: null, ...extra });
const reconciliation = { bankIn: 0, bankInToWallets: 0, bankUnresolved: 0, withdrawalsPaid: 0, withdrawalsPending: 0, ledgerBalances: 0, lockedInOrders: 0, bankHeld: 0, owed: 0,
  gap: 0, nonBankCredits: 0, leftThroughOrders: 0, unexplained: 0, withdrawalsToWallets: 50000, accountantHolds: 49500 };

async function fixture(page: Page, options: { email: string; accountant?: boolean; rows: Record<string, unknown>[]; balanceEth?: bigint }) {
  const calls = { creates: [] as Record<string, unknown>[], pays: [] as string[], actions: [] as { id: string; body: unknown }[] };
  await page.addInitScript(email => {
    sessionStorage.setItem("escrow.session", JSON.stringify({ accessToken: "token", expiresAt: "2099-01-01T00:00:00Z", user: { id: "u", fullName: "Test User", email } }));
    (window as any).ethereum = { isMetaMask: true, on() {}, removeListener() {}, request: async ({ method }: { method: string }) => { if (method === "eth_accounts") return []; if (method === "eth_chainId") return "0x7a69"; throw new Error("no"); } };
  }, options.email);
  const balance = "0x" + ((options.balanceEth ?? 5n) * 10n ** 18n).toString(16);
  await page.route("**/rpc", async route => {
    const body = route.request().postDataJSON();
    const answer = (item: { id: number; method: string }) => ({ jsonrpc: "2.0", id: item.id, result: item.method === "eth_chainId" ? "0x7a69"
      : item.method === "eth_getBalance" ? balance
      : item.method === "eth_getBlockByNumber" ? { number: null, timestamp: "0x" + (now + 1000).toString(16) }
      : item.method === "eth_call" ? "0x" + "0".repeat(63) + "1" : "0x2" });
    await route.fulfill({ json: Array.isArray(body) ? body.map(answer) : answer(body) });
  });
  await page.route("**/api/**", route => {
    const request = route.request();
    const path = new URL(request.url()).pathname;
    const action = path.match(/orders\/([\w-]+)\/actions$/);
    if (action) { calls.actions.push({ id: action[1], body: request.postDataJSON() }); return route.fulfill({ json: { transactionHash: "0x" + "c".repeat(64) } }); }
    const paid = path.match(/accounting\/withdrawals\/(\w+)\/pay$/);
    if (paid) { calls.pays.push(paid[1]); return route.fulfill({ json: options.rows.find(item => item.id === paid[1]) }); }
    if (path.endsWith("/wallets/withdrawals") && request.method() === "POST") {
      const body = request.postDataJSON(); calls.creates.push(body);
      const created = row("w9", body.amountVnd, { email: null, fullName: null });
      options.rows.unshift(created);
      return route.fulfill({ json: created });
    }
    return route.fulfill({ json: path.endsWith("/health/blockchain") ? network
      : path.endsWith("/accounting/role") ? { accountant: !!options.accountant, admin: false }
      : path.endsWith("/accounting/withdrawals") ? options.rows
      : path.endsWith("/accounting/bank-transactions") ? []
      : path.endsWith("/accounting/reconciliation") ? reconciliation
      : path.endsWith("/wallets/withdrawals") ? options.rows
      : path.endsWith("/orders/terms") ? terms
      : path.endsWith("/wallets/me") ? { linked: true, address: account, chainId: 31337, custodial: !!options.accountant }
      : path.endsWith("/wallets/account") ? { custodial: true, address: account, balanceWei: "0", balanceVnd: "0", lockedWei: "0", lockedVnd: "0", vndPerEth: 10000, entries: [] }
      : path.endsWith("/kyc/me") ? { status: "VERIFIED", isMock: true, reasonCode: null, maskedStudentNumber: "DEMO-***456" }
      : [] });
  });
  return calls;
}

test("a MetaMask user sells ETH for VND within what the wallet can spare", async ({ page }) => {
  const rows: Record<string, unknown>[] = [];
  const calls = await fixture(page, { email: "seller@example.test", rows });
  await page.goto("/");
  await page.getByRole("button", { name: "Ví", exact: true }).click();
  const panel = page.getByRole("region", { name: "Rút tiền" });
  await expect(panel).toContainText("bán ETH cho nền tảng qua một đơn ký quỹ");
  // 5 ETH less the 0.01 ETH gas reserve.
  await expect(panel.getByTestId("wallet-sellable")).toHaveText("49.900 ₫");
  const submit = panel.getByRole("button", { name: "Tạo yêu cầu bán ETH" });
  await expect(submit).toBeDisabled();
  await panel.getByLabel("Số tiền (VND)").fill("10.050");
  await panel.getByLabel("Ngân hàng").fill("MB Bank");
  await panel.getByLabel("Số tài khoản").fill("0009876543");
  await panel.getByLabel("Tên chủ tài khoản").fill("tran thi b");
  await panel.getByLabel(/Tôi đồng ý bán ETH/).check();
  await submit.click();
  await expect(panel.getByRole("alert")).toContainText("bội số 100 ₫");
  await panel.getByLabel("Số tiền (VND)").fill("50.000");
  await submit.click();
  await expect(panel.getByRole("alert")).toContainText("tối đa 49.900 ₫");
  expect(calls.creates).toEqual([]);
  await panel.getByLabel("Số tiền (VND)").fill("40.000");
  await submit.click();
  await expect.poll(() => calls.creates.length).toBe(1);
  expect(calls.creates[0]).toMatchObject({ amountVnd: 40000, acceptedTermsVersion: "2026-11-v2", accountName: "tran thi b" });
  await expect(panel.getByRole("status")).toContainText("Làm tiếp các bước ký trong MetaMask");
  const steps = panel.locator(".wallet-withdrawal-steps");
  await expect(steps).toContainText("Bước 1/3");
  await expect(steps.getByRole("button", { name: "Ký tạo đơn bán ETH" })).toBeVisible();
});

test("each chain state shows the user the step that is theirs", async ({ page }) => {
  const reference = "FT26310099";
  const rows = [
    row("w1", 30000, { chainState: "Funded", deliveryDeadline: now + 900 - 2000 }),
    row("w2", 20000, { chainState: "Delivered", status: "Paid", bankReference: reference, reviewDeadline: now + 1600 }),
    row("w3", 10000, { chainState: "Completed", status: "Paid", bankReference: "FT1" }),
  ];
  await fixture(page, { email: "seller@example.test", rows });
  await page.goto("/");
  await page.getByRole("button", { name: "Ví", exact: true }).click();
  const panel = page.getByRole("region", { name: "Rút tiền" });
  const line = (amount: string) => panel.getByRole("row").filter({ hasText: amount });
  await expect(line("30.000 ₫")).toContainText("quá hạn chuyển khoản");
  await expect(line("30.000 ₫").getByRole("button", { name: "Lấy lại ETH" })).toBeVisible();
  await expect(line("20.000 ₫")).toContainText(reference);
  await expect(line("20.000 ₫").getByRole("button", { name: "Xác nhận đã nhận tiền" })).toBeDisabled();
  await expect(line("20.000 ₫").getByRole("button", { name: "Chưa nhận được, mở tranh chấp" })).toBeVisible();
  await expect(line("10.000 ₫")).toContainText("Hoàn tất");
});

test("the Accountant pays a MetaMask withdrawal only once its ETH is locked, and claims after the review window", async ({ page }) => {
  const rows = [
    row("w1", 30000, { chainState: "Accepted" }),
    row("w2", 50000, { chainState: "Funded", deliveryDeadline: now + 1600 }),
    row("w3", 20000, { chainState: "Delivered", status: "Paid", bankReference: "FT26310001", reviewDeadline: now + 500 }),
  ];
  const calls = await fixture(page, { email: "ketoan@studentescrow.test", accountant: true, rows });
  await page.goto("/");
  const section = page.getByRole("region", { name: "Yêu cầu rút tiền" });
  await expect(section.getByRole("row").filter({ hasText: "50.000 ₫" })).toContainText("còn 10 phút");
  await section.getByRole("row").filter({ hasText: "30.000 ₫" }).getByRole("button", { name: "Xử lý" }).click();
  let form = section.getByRole("form", { name: "Xử lý yêu cầu rút của seller@example.test" });
  await expect(form).toContainText("Chờ người dùng khóa ETH");
  await expect(form.getByLabel(/Đã chuyển/)).toBeDisabled();
  await form.getByRole("button", { name: "Đóng" }).click();
  await section.getByRole("row").filter({ hasText: "50.000 ₫" }).getByRole("button", { name: "Xử lý" }).click();
  form = section.getByRole("form", { name: "Xử lý yêu cầu rút của seller@example.test" });
  await expect(form.getByLabel(/Đã chuyển/)).toBeChecked();
  await form.getByLabel("Mã giao dịch hoặc lý do").fill("FT26310002");
  await form.getByRole("button", { name: "Xác nhận" }).click();
  await expect.poll(() => calls.pays).toEqual(["w2"]);
  await section.getByRole("row").filter({ hasText: "20.000 ₫" }).getByRole("button", { name: "Nhận ETH sau hạn" }).click();
  await expect.poll(() => calls.actions).toEqual([{ id: "d-w3", body: { action: "claim" } }]);
  await expect(page.getByRole("region", { name: "Đối soát", exact: true })).toContainText("49.500 ₫");
});
