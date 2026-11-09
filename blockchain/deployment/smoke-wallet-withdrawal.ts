import assert from "node:assert/strict";
import { createHash, randomUUID } from "node:crypto";
import { readFile } from "node:fs/promises";
import { network } from "hardhat";

// MetaMask withdrawals (D12) against a running API, SQL and local node: a MetaMask user sells ETH to the Accountant through an escrow order.
// Run on a fresh chain without demo:seed and a throwaway database, with CustodialWallet__ImportHardhatWallets off and
// Roles__AccountantEmail = ESCROW_ACCOUNTANT_EMAIL. Links Hardhat wallets 0 (Admin and Arbiter) and 7 (the seller of ETH).
const base = process.env.ESCROW_API_URL ?? "http://localhost:5180";
assert.ok(["localhost", "127.0.0.1"].includes(new URL(base).hostname), "Smoke only supports a local API");
const password = "DemoPassword123!";
const accountantEmail = process.env.ESCROW_ACCOUNTANT_EMAIL ?? "accountantAdmin@gmail.com";
const VND = 100_000_000_000_000n; // wei per VND at 1 ETH = 10.000 ₫

async function request(path: string, token?: string, method = "GET", body?: unknown, expected = 200): Promise<any> {
  const response = await fetch(`${base}/api${path}`, { method,
    headers: { ...(token ? { Authorization: `Bearer ${token}` } : {}), ...(body ? { "Content-Type": "application/json" } : {}) },
    body: body ? JSON.stringify(body) : undefined, signal: AbortSignal.timeout(60000) });
  const text = await response.text();
  assert.equal(response.status, expected, `${method} ${path}: ${text}`);
  return text && (response.headers.get("content-type") ?? "").includes("json") ? JSON.parse(text) : text;
}
const sleep = (ms: number) => new Promise(resolve => setTimeout(resolve, ms));
async function until<T>(what: string, read: () => Promise<T>, done: (value: T) => boolean): Promise<T> {
  for (let attempt = 0; attempt < 60; attempt++) {
    const value = await read();
    if (done(value)) return value;
    await sleep(500);
  }
  throw new Error(`Timed out waiting for ${what}`);
}

const connection = await network.create();
try {
  const { ethers } = connection;
  const provider = ethers.provider;
  assert.equal(connection.networkName, "localhost");
  const manifest = JSON.parse(await readFile(new URL("local/latest.json", import.meta.url), "utf8"));
  const signers = await ethers.getSigners();
  const run = randomUUID();

  async function signIn(email: string, fullName: string, external = false) {
    const login = await fetch(`${base}/api/auth/login`, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ email, password }) });
    if (login.ok) return (await login.json()).accessToken as string;
    return (await request("/auth/register", undefined, "POST", { email, fullName, password, useExternalWallet: external }, 201)).accessToken as string;
  }
  async function selfHeld(email: string, signer: any) {
    const token = await signIn(email, "Wallet Withdraw", true);
    if (!(await request("/wallets/me", token)).linked) {
      const challenge = await request("/wallets/challenges", token, "POST", { address: signer.address, chainId: 31337 });
      await request("/wallets/link", token, "POST", { challengeId: challenge.challengeId, signature: await signer.signMessage(challenge.message) });
    }
    return token;
  }

  const admin = await selfHeld(`wallet-withdraw.${run}.admin@example.test`, signers[0]);
  const seller = signers[7];
  const user = await selfHeld(`wallet-withdraw.${run}.user@example.test`, seller);
  const accountant = await signIn(accountantEmail, "Kế toán");
  const accountantWallet = await request("/wallets/me", accountant);
  assert.equal(accountantWallet.custodial, true, "The Accountant signs its steps with a custodial key");
  const escrow: any = await ethers.getContractAt("Escrow", manifest.contractAddress, signers[0]);
  for (const address of [seller.address, accountantWallet.address]) await (await escrow.setWalletVerified(address, true)).wait();
  await (await escrow.setArbiterApproved(signers[0].address, true)).wait();
  const terms = await request("/orders/terms", user);
  const form = (amountVnd: number, extra: object = {}) => ({ amountVnd, reference: randomUUID(), bankName: "MB Bank", accountNumber: "0009876543",
    accountName: "tran thi b", acceptedTermsVersion: terms.version, ...extra });
  const mine = async (id: string) => (await request("/wallets/withdrawals", user)).find((row: any) => row.id === id);
  const waitChain = (id: string, state: string) => until(`${id} ${state}`, () => mine(id), row => row?.chainState === state);
  const asUser = escrow.connect(seller);
  let gasWei = 0n;
  async function signed(transaction: Promise<any>) {
    const receipt = await (await transaction).wait();
    gasWei += receipt.gasUsed * receipt.gasPrice;
    return receipt;
  }
  async function onChain(row: any) {
    const order = (await request(`/orders/${row.draftId}`, user)).draft;
    await signed(asUser.createOrder(order.seller, order.arbiter, order.amountWei, order.clientReference, order.termsHash, order.deliveryDeadline, order.reviewWindow));
    await until("accept", async () => {
      const response = await fetch(`${base}/api/wallets/withdrawals/${row.id}/accept`, { method: "POST", headers: { Authorization: `Bearer ${user}` } });
      return response.status;
    }, status => status === 200);
    return waitChain(row.id, "Accepted");
  }
  async function funded(row: any) {
    const accepted = await onChain(row);
    const view = await request(`/orders/${row.draftId}`, user);
    await signed(asUser.deposit(view.chain.orderId, { value: BigInt(view.draft.amountWei) }));
    return { ...(await waitChain(row.id, "Funded")), orderId: view.chain.orderId, accepted };
  }

  // Before anything moves: steps of 100 VND, the terms, and nothing to pay until the ETH is locked.
  assert.equal((await request("/wallets/withdrawals", user, "POST", form(50_050), 400)).code, "WITHDRAWAL_AMOUNT_STEP");
  assert.equal((await request("/wallets/withdrawals", user, "POST", form(50_000, { acceptedTermsVersion: "old" }), 400)).code, "TERMS_NOT_ACCEPTED");
  const before = await request("/accounting/reconciliation", accountant);
  const sale = await request("/wallets/withdrawals", user, "POST", form(50_000));
  assert.ok(sale.draftId, "A MetaMask withdrawal is backed by an escrow order");
  assert.equal(sale.chainState, null);
  assert.equal(sale.amountWei, (50_000n * VND).toString());
  const draft = (await request(`/orders/${sale.draftId}`, user)).draft;
  assert.equal(draft.isWithdrawal, true);
  assert.equal(draft.seller.toLowerCase(), accountantWallet.address.toLowerCase());
  assert.equal(draft.arbiter.toLowerCase(), signers[0].address.toLowerCase());
  assert.equal(draft.reviewWindow, 900);
  const chainNow = Number(BigInt((await provider.send("eth_getBlockByNumber", ["pending", false])).timestamp));
  assert.ok(draft.deliveryDeadline >= chainNow + 880 && draft.deliveryDeadline <= chainNow + 920, "The deadline is 15 minutes of chain time");
  assert.ok(!(await request("/orders", user)).some((view: any) => view.draft.id === sale.draftId), "Withdrawals stay off the order list");
  assert.ok((await request("/orders", admin)).some((view: any) => view.draft.id === sale.draftId), "The Arbiter still finds it to settle a dispute");
  assert.equal((await request(`/orders/${sale.draftId}/risk`, admin, "GET", undefined, 409)).code, "RISK_NOT_APPLICABLE");
  assert.equal((await request(`/accounting/withdrawals/${sale.id}/pay`, accountant, "POST", { bankReference: "FT26310099" }, 409)).code, "WITHDRAWAL_NOT_FUNDED");
  assert.equal((await request(`/wallets/withdrawals/${sale.id}/accept`, user, "POST", undefined, 409)).code, "ORDER_NOT_ON_CHAIN");
  console.log("PASS checks, sealed sell order, kept off orders and risk");

  // The full round: create, Accountant accepts, lock, Accountant transfers and records, user confirms.
  const locked = await funded(sale);
  assert.equal(locked.status, "Pending");
  assert.equal((await request(`/wallets/withdrawals/${sale.id}/cancel`, user, "POST", undefined, 409)).code, "WITHDRAWAL_ALREADY_FINAL");
  const queue = await request("/accounting/withdrawals?status=Pending", accountant);
  assert.ok(queue.some((row: any) => row.id === sale.id && row.chainState === "Funded" && row.draftId === sale.draftId));
  await request(`/accounting/withdrawals/${sale.id}/pay`, admin, "POST", { bankReference: "FT26310099" }, 403);
  assert.equal((await request(`/accounting/withdrawals/${sale.id}/pay`, accountant, "POST", { bankReference: "FT26310099" })).status, "Paid");
  await waitChain(sale.id, "Delivered");
  const delivered = await escrow.getOrder(locked.orderId);
  assert.equal(delivered.deliveryHash, "0x" + createHash("sha256").update("FT26310099").digest("hex"), "The bank reference is on chain as the delivery hash");
  const accountantBefore = BigInt((await request("/wallets/account", accountant)).balanceWei);
  await signed(asUser.confirmReceipt(locked.orderId));
  await waitChain(sale.id, "Completed");
  const accountantAfter = await until("Accountant payout", async () => BigInt((await request("/wallets/account", accountant)).balanceWei), value => value > accountantBefore);
  assert.equal(accountantAfter - accountantBefore, 49_500n * VND, "The Accountant receives the ETH less the 1% fee, both platform money");
  const after = await request("/accounting/reconciliation", accountant);
  assert.equal(after.withdrawalsToWallets - before.withdrawalsToWallets, 50_000);
  assert.equal(after.accountantHolds - before.accountantHolds, 49_500);
  assert.equal(after.withdrawalsPaid, before.withdrawalsPaid, "Custodial withdrawals are unchanged");
  assert.equal(after.ledgerBalances, before.ledgerBalances, "No user is owed anything for a MetaMask withdrawal");
  assert.equal(after.unexplained, before.unexplained);
  const stats = await request("/analytics/summary?source=chain", admin);
  assert.equal(stats.fundedOrderCount, 0, "Withdrawals are not marketplace orders");
  console.log(`PASS one round: sold 5 ETH for 50.000 ₫, user gas ${ethers.formatEther(gasWei)} ETH for 3 signatures`);

  // Accountant rejects before the ETH is locked: the order is cancelled on chain and nothing moves.
  const refused = await request("/wallets/withdrawals", user, "POST", form(20_000));
  await onChain(refused);
  assert.equal((await request(`/accounting/withdrawals/${refused.id}/reject`, accountant, "POST", { reason: "Sai tên chủ tài khoản" })).status, "Rejected");
  await waitChain(refused.id, "Cancelled");
  // The user cancels one that never reached the chain.
  const dropped = await request("/wallets/withdrawals", user, "POST", form(10_000));
  assert.equal((await request(`/wallets/withdrawals/${dropped.id}/cancel`, user, "POST")).status, "Cancelled");
  console.log("PASS reject before funding cancels on chain; cancel before the chain");

  // No transfer by the deadline: the user takes the ETH back and the row closes by itself.
  const late = await funded(await request("/wallets/withdrawals", user, "POST", form(30_000)));
  const ethBefore = await provider.getBalance(seller.address);
  await provider.send("evm_increaseTime", [901]);
  await provider.send("evm_mine", []);
  assert.equal((await request(`/accounting/withdrawals/${late.id}/pay`, accountant, "POST", { bankReference: "FT26310100" }, 409)).code, "CHAIN_REVERTED_DeadlinePassed");
  const refund = await signed(asUser.refundIfExpired(late.orderId));
  assert.equal(await provider.getBalance(seller.address), ethBefore + 30_000n * VND - refund.gasUsed * refund.gasPrice);
  const closed = await until("refund settles the row", () => mine(late.id), row => row?.status === "Cancelled");
  assert.equal(closed.chainState, "Refunded");
  console.log("PASS deadline passed: the ETH comes back and the row closes");
  console.log("Wallet withdrawal smoke checks passed");
} finally {
  await connection.close();
}
