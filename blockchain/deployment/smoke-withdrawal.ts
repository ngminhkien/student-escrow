import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";

// Withdrawals and the Accountant's queues over HTTP, against a running API with the mock gateway on.
// Start the API with Roles__AccountantEmail set to ESCROW_ACCOUNTANT_EMAIL; the account is registered here if it does not exist yet.
// Plain Node, no chain access: the API itself needs the local node only to answer readiness.
const base = process.env.ESCROW_API_URL ?? "http://localhost:5180";
assert.ok(["localhost", "127.0.0.1"].includes(new URL(base).hostname), "Smoke only supports a local API");
const password = "DemoPassword123!";
const accountantEmail = process.env.ESCROW_ACCOUNTANT_EMAIL ?? "accountantAdmin@gmail.com";

async function request(path: string, token?: string, method = "GET", body?: unknown, expected = 200): Promise<any> {
  const response = await fetch(`${base}/api${path}`, { method,
    headers: { ...(token ? { Authorization: `Bearer ${token}` } : {}), ...(body ? { "Content-Type": "application/json" } : {}) },
    body: body ? JSON.stringify(body) : undefined, signal: AbortSignal.timeout(60000) });
  const text = await response.text();
  assert.equal(response.status, expected, `${method} ${path}: ${text}`);
  return text && (response.headers.get("content-type") ?? "").includes("json") ? JSON.parse(text) : text;
}
async function signIn(email: string, fullName: string) {
  const login = await fetch(`${base}/api/auth/login`, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ email, password }) });
  if (login.ok) return (await login.json()).accessToken as string;
  return (await request("/auth/register", undefined, "POST", { email, fullName, password }, 201)).accessToken as string;
}
const kyc = (token: string) => request("/kyc/submissions", token, "POST",
  { fullName: "Withdraw Smoke", studentNumber: "DEMO-SV-123", documentReference: "DEMO-DOCUMENT-PASS", selfieReference: "DEMO-SELFIE-PASS" });
const balance = async (token: string) => Number((await request("/wallets/account", token)).balanceVnd);
const form = (amountVnd: number) => ({ amountVnd, reference: randomUUID(), bankName: "MB Bank", accountNumber: "0001234567", accountName: "nguyen van a" });

const run = randomUUID();
const accountant = await signIn(accountantEmail, "Kế toán");
const user = await signIn(`withdraw.${run}@example.test`, "Withdraw Smoke");
const outsider = await signIn(`withdraw.${run}.outsider@example.test`, "Withdraw Outsider");
assert.deepEqual(await request("/accounting/role", accountant), { accountant: true, admin: false });
assert.deepEqual(await request("/accounting/role", user), { accountant: false, admin: false });

// No KYC, no withdrawal; nothing leaves the balance.
const deposit = await request("/wallets/deposits", user, "POST", { amountVnd: 100_000, reference: randomUUID() });
await request(`/wallets/deposits/${deposit.id}/mock-payment`, user, "POST", { outcome: "Succeeded" });
assert.equal(await balance(user), 100_000);
assert.equal((await request("/wallets/withdrawals", user, "POST", form(9_999), 400)).code, "WITHDRAWAL_AMOUNT_OUT_OF_RANGE");
assert.equal((await request("/wallets/withdrawals", user, "POST", { ...form(10_000), accountNumber: "12ab" }, 400)).code, "VALIDATION_ERROR");
assert.equal((await request("/wallets/withdrawals", user, "POST", form(100_001), 409)).code, "INSUFFICIENT_BALANCE");
console.log("PASS KYC, limits, form and balance checks");

// A repeat of the same request debits once; cancelling returns the money.
const first = form(60_000);
const created = await request("/wallets/withdrawals", user, "POST", first);
assert.equal((await request("/wallets/withdrawals", user, "POST", first)).id, created.id);
assert.equal(created.accountName, "NGUYEN VAN A");
assert.equal(await balance(user), 40_000);
await request(`/wallets/withdrawals/${created.id}/cancel`, outsider, "POST", undefined, 404);
assert.equal((await request(`/wallets/withdrawals/${created.id}/cancel`, user, "POST")).status, "Cancelled");
assert.equal(await balance(user), 100_000);
console.log("PASS repeat once, cancel returns the money");

// Only the Accountant pays; staff lists include the owner's email; a paid request cannot be cancelled.
const before = await request("/accounting/reconciliation", accountant);
const paid = await request("/wallets/withdrawals", user, "POST", form(50_000));
await request(`/accounting/withdrawals/${paid.id}/pay`, user, "POST", { bankReference: "FT26310001" }, 403);
await request("/accounting/withdrawals", user, "GET", undefined, 403);
await request("/accounting/reconciliation", outsider, "GET", undefined, 403);
const queue = await request("/accounting/withdrawals?status=Pending", accountant);
assert.ok(queue.some((row: any) => row.id === paid.id && row.email === `withdraw.${run}@example.test`));
assert.equal((await request(`/accounting/withdrawals/${paid.id}/pay`, accountant, "POST", { bankReference: "FT26310001" })).status, "Paid");
assert.equal((await request(`/wallets/withdrawals/${paid.id}/cancel`, user, "POST", undefined, 409)).code, "WITHDRAWAL_ALREADY_FINAL");
const rejected = await request("/wallets/withdrawals", user, "POST", form(20_000));
assert.equal((await request(`/accounting/withdrawals/${rejected.id}/reject`, accountant, "POST", { reason: "Sai tên chủ tài khoản" })).status, "Rejected");
assert.equal(await balance(user), 50_000);
const after = await request("/accounting/reconciliation", accountant);
assert.equal(after.withdrawalsPaid - before.withdrawalsPaid, 50_000);
assert.equal(after.ledgerBalances - before.ledgerBalances, -50_000);
assert.equal(after.unexplained, before.unexplained, "A round of withdrawals must not change the unexplained figure");
const entries = (await request("/wallets/account", user)).entries.map((entry: any) => entry.type);
assert.equal(entries.filter((type: string) => type === "Withdrawal").length, 3);
assert.equal(entries.filter((type: string) => type === "WithdrawalReturn").length, 2);
console.log("PASS Accountant pays and rejects, others are refused, reconciliation holds");

// The Accountant keeps platform money: it cannot withdraw it or join an ordinary order.
await kyc(accountant).catch(() => undefined);
assert.equal((await request("/wallets/withdrawals", accountant, "POST", form(10_000), 403)).code, "ACCOUNTANT_CANNOT_WITHDRAW");
assert.equal((await request("/orders", user, "POST", { sellerEmail: accountantEmail, arbiter: "0x" + "1".repeat(40), acceptedTermsVersion: "x",
  description: "x", acceptanceCriteria: "x", amountWei: "1", deliveryDeadline: 4102444800, reviewWindow: 300 }, 403)).code, "ACCOUNTANT_NOT_ALLOWED");
console.log("PASS the Accountant cannot withdraw or trade");
console.log("Withdrawal smoke checks passed");
