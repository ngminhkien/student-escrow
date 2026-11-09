import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
import { readFile } from "node:fs/promises";
import { network } from "hardhat";

// The marketplace (plan 4.2) against a running API, SQL and local node: a request, offers, picking one, and the order
// that follows through escrow to completion with a document delivery. Run on a fresh chain without demo:seed and a throwaway
// database, Development settings (mock payments, Jobs:AllowMinutes). Links Hardhat wallet 0 as the Admin and only Arbiter.
const base = process.env.ESCROW_API_URL ?? "http://localhost:5180";
assert.ok(["localhost", "127.0.0.1"].includes(new URL(base).hostname), "Smoke only supports a local API");
const password = "DemoPassword123!";
const VND = 100_000_000_000_000n; // wei per VND at 1 ETH = 10.000 ₫
const pdf = new TextEncoder().encode("%PDF-1.7\n1 0 obj<<>>endobj\ntrailer<<>>\nstartxref\n0\n%%EOF");
const zip = Buffer.from("UEsDBBQAAAAAAKGYRl1YeXccKgAAACoAAAAKAAAAaW5kZXguaHRtbDwhZG9jdHlwZSBodG1sPjxoMT5TdHVkZW50RXNjcm93IGRlbW88L2gxPlBLAQIUABQAAAAAAKGYRl1YeXccKgAAACoAAAAKAAAAAAAAAAAAAACAAQAAAABpbmRleC5odG1sUEsFBgAAAAABAAEAOAAAAFIAAAAAAA==", "base64");

async function request(path: string, token?: string, method = "GET", body?: unknown, expected = 200): Promise<any> {
  const multipart = body instanceof FormData;
  const response = await fetch(`${base}/api${path}`, { method,
    headers: { ...(token ? { Authorization: `Bearer ${token}` } : {}), ...(!multipart && body ? { "Content-Type": "application/json" } : {}) },
    body: body ? multipart ? body : JSON.stringify(body) : undefined, signal: AbortSignal.timeout(60000) });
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
  assert.equal(connection.networkName, "localhost");
  const manifest = JSON.parse(await readFile(new URL("local/latest.json", import.meta.url), "utf8"));
  const signers = await ethers.getSigners();
  const run = randomUUID();
  const register = async (role: string, external = false) => {
    const auth = await request("/auth/register", undefined, "POST", { email: `jobs.${run}.${role}@example.test`, fullName: `Jobs ${role}`, password, useExternalWallet: external }, 201);
    return { token: auth.accessToken as string, address: (await request("/wallets/me", auth.accessToken)).address as string };
  };
  const kyc = (token: string) => request("/kyc/submissions", token, "POST",
    { fullName: "Jobs Smoke", studentNumber: "DEMO-SV-123", documentReference: "DEMO-DOCUMENT-PASS", selfieReference: "DEMO-SELFIE-PASS" });

  // Hardhat wallet 0 deployed the contract, so it is the Admin; approving it makes it the platform's only Arbiter.
  // One account per database holds wallet 0, so a rerun signs in to it instead of registering again.
  const adminEmail = "jobs.admin@example.test";
  const login = await fetch(`${base}/api/auth/login`, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ email: adminEmail, password }) });
  const admin = { token: login.ok ? (await login.json()).accessToken as string
    : (await request("/auth/register", undefined, "POST", { email: adminEmail, fullName: "Jobs admin", password, useExternalWallet: true }, 201)).accessToken as string };
  if (!(await request("/wallets/me", admin.token)).linked) {
    const challenge = await request("/wallets/challenges", admin.token, "POST", { address: signers[0].address, chainId: 31337 });
    await request("/wallets/link", admin.token, "POST", { challengeId: challenge.challengeId, signature: await signers[0].signMessage(challenge.message) });
  }
  const [buyer, seller, rival, unverified] = [await register("buyer"), await register("seller"), await register("rival"), await register("unverified")];
  const escrow: any = await ethers.getContractAt("Escrow", manifest.contractAddress, signers[0]);
  for (const actor of [buyer, seller, rival]) await (await escrow.setWalletVerified(actor.address, true)).wait();
  await (await escrow.setArbiterApproved(signers[0].address, true)).wait();
  await until("the Arbiter list", () => request("/orders/arbiters", buyer.token), (rows: any[]) => rows.some(row => row.address.toLowerCase() === signers[0].address.toLowerCase()));
  for (const actor of [buyer, seller, rival]) await kyc(actor.token);
  const settings = await request("/jobs/settings", buyer.token);
  assert.equal(settings.allowMinutes, true, "Run the API with Development settings");

  // The request: no Seller, no price, no money yet.
  const job = await request("/jobs", buyer.token, "POST", { title: `Báo cáo ${run}`, description: "Báo cáo 10 trang về blockchain", acceptanceCriteria: "Đủ 10 trang, có tài liệu tham khảo",
    productType: "document", category: "documents", budgetVnd: 30_000, duration: 2, reviewDuration: 1, durationUnit: "days" }, 201);
  assert.equal(job.status, "Open");
  assert.equal((await request("/jobs", admin.token, "POST", { ...job, budgetVnd: null }, 403)).code, "ARBITER_NOT_ALLOWED");
  assert.equal((await request(`/jobs/${job.id}/offer`, admin.token, "PUT", { priceVnd: 20_000, duration: 2 }, 403)).code, "ARBITER_NOT_ALLOWED");
  assert.equal((await request(`/jobs/${job.id}/offer`, buyer.token, "PUT", { priceVnd: 20_000, duration: 2 }, 409)).code, "OWN_JOB");
  assert.equal((await request(`/jobs/${job.id}/offer`, seller.token, "PUT", { priceVnd: 20_050, duration: 2 }, 400)).code, "INVALID_PRICE");
  await request(`/jobs/${job.id}/offer`, seller.token, "PUT", { priceVnd: 20_000, duration: 1, message: "Xong trong 1 ngày" });
  await request(`/jobs/${job.id}/offer`, rival.token, "PUT", { priceVnd: 35_000, duration: 1 });
  const seen = await request(`/jobs/${job.id}`, buyer.token);
  assert.deepEqual(seen.offers.map((offer: any) => [offer.priceVnd, offer.overBudget]), [[20_000, false], [35_000, true]]);
  const rivalView = await request(`/jobs/${job.id}`, rival.token);
  assert.equal(rivalView.offerCount, 2);
  assert.deepEqual(rivalView.offers.map((offer: any) => offer.priceVnd), [35_000], "A Seller sees only its own offer");
  assert.ok((await request("/jobs?productType=document", unverified.token)).some((row: any) => row.id === job.id));
  console.log("PASS request, private offers, Arbiter and price checks");

  // Picking: the offer becomes a sealed draft with the Admin as Arbiter; the rival's offer closes.
  const terms = await request("/orders/terms", buyer.token);
  const chosen = seen.offers.find((offer: any) => offer.priceVnd === 20_000);
  const before = Math.floor(Date.now() / 1000);
  const picked = await request(`/jobs/${job.id}/offers/${chosen.id}/accept`, buyer.token, "POST", { acceptedTermsVersion: terms.version, priceVnd: 20_000, duration: 1 });
  assert.equal(picked.status, "Assigned");
  assert.deepEqual(picked.offers.map((offer: any) => offer.status), ["Accepted", "Closed"]);
  assert.equal((await request(`/jobs/${job.id}`, rival.token)).draftId, null);
  await request(`/orders/${picked.draftId}`, rival.token, "GET", undefined, 404);
  const view = await request(`/orders/${picked.draftId}`, buyer.token);
  assert.equal(view.draft.amountWei, (20_000n * VND).toString());
  assert.equal(view.draft.productType, "document");
  assert.equal(view.draft.arbiter.toLowerCase(), signers[0].address.toLowerCase());
  assert.equal(view.draft.seller.toLowerCase(), seller.address.toLowerCase());
  assert.equal(view.draft.reviewWindow, 86_400);
  assert.ok(view.draft.deliveryDeadline >= before + 86_400, "The deadline counts from the pick");
  assert.equal(JSON.parse(view.draft.termsJson).productType, "document");
  assert.equal((await request(`/jobs/${job.id}/offer`, rival.token, "PUT", { priceVnd: 10_000, duration: 1 }, 409)).code, "JOB_NOT_OPEN");
  console.log("PASS picking drafts the order with the offer's terms");

  // From here the usual escrow flow, with a document delivery.
  const deposit = await request("/wallets/deposits", buyer.token, "POST", { amountVnd: 50_000, reference: randomUUID() });
  await request(`/wallets/deposits/${deposit.id}/mock-payment`, buyer.token, "POST", { outcome: "Succeeded" });
  const id = picked.draftId as string;
  const state = (token: string, wanted: string) => until(wanted, () => request(`/orders/${id}`, token), (value: any) => value.chain?.state === wanted && value.syncStatus === "Ready");
  const act = (token: string, action: string) => request(`/orders/${id}/actions`, token, "POST", { action, acceptedTermsVersion: action === "accept" ? terms.version : undefined });
  await act(buyer.token, "create"); await state(buyer.token, "Created");
  await act(seller.token, "accept"); await state(buyer.token, "Accepted");
  await act(buyer.token, "deposit"); await state(buyer.token, "Funded");
  const upload = (bytes: Uint8Array, name: string, expected = 200) => {
    const form = new FormData(); form.append("kind", "product"); form.append("file", new Blob([bytes as Uint8Array<ArrayBuffer>]), name);
    return request(`/orders/${id}/files`, seller.token, "POST", form, expected);
  };
  assert.equal((await upload(new Uint8Array(zip), "code.zip", 400)).code, "INVALID_FILE_FORMAT", "A document order refuses a ZIP");
  assert.equal((await upload(new TextEncoder().encode("MZ not a pdf"), "report.pdf", 400)).code, "INVALID_FILE_FORMAT");
  await upload(pdf, "report.pdf");
  await act(seller.token, "deliver"); await state(buyer.token, "Delivered");
  await act(buyer.token, "confirm"); await state(buyer.token, "Completed");
  const paid = await until("the payout", () => request("/wallets/account", seller.token), (value: any) => BigInt(value.balanceWei) > 0n);
  assert.equal(BigInt(paid.balanceWei) / VND, 19_800n, "Seller receives the offer price minus 1%");
  console.log("PASS escrow from the picked offer to completion with a PDF delivery");
} finally {
  await connection.close();
}
