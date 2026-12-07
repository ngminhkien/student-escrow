import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { network } from "hardhat";

// Hand-test data for the coming stages (plan section 12): fixed accounts and source-code orders left in every state the
// next stages build on. Run after demo-run against the demo database, with the API in mock-payment mode
// (scripts/demo-run.ps1 -Seed does both). Accounts are reused on a rerun; each run adds a new set of orders.
const base = process.env.ESCROW_API_URL ?? "http://localhost:5180";
assert.ok(["localhost", "127.0.0.1"].includes(new URL(base).hostname), "Seeding only supports a local API");
const password = "123456";
const VND = 100_000_000_000_000n; // wei per VND at 1 ETH = 10.000 ₫
const DAY = 86_400;
const zip = Buffer.from("UEsDBBQAAAAAAKGYRl1YeXccKgAAACoAAAAKAAAAaW5kZXguaHRtbDwhZG9jdHlwZSBodG1sPjxoMT5TdHVkZW50RXNjcm93IGRlbW88L2gxPlBLAQIUABQAAAAAAKGYRl1YeXccKgAAACoAAAAKAAAAAAAAAAAAAACAAQAAAABpbmRleC5odG1sUEsFBgAAAAABAAEAOAAAAFIAAAAAAA==", "base64");

async function request(path: string, token?: string, method = "GET", body?: unknown, expected: number | number[] = 200): Promise<any> {
  const multipart = body instanceof FormData;
  const response = await fetch(`${base}/api${path}`, { method,
    headers: { ...(token ? { Authorization: `Bearer ${token}` } : {}), ...(!multipart && body ? { "Content-Type": "application/json" } : {}) },
    body: body ? multipart ? body : JSON.stringify(body) : undefined, signal: AbortSignal.timeout(60000) });
  const text = await response.text();
  assert.ok([expected].flat().includes(response.status), `${method} ${path} -> ${response.status}: ${text}`);
  return text && (response.headers.get("content-type") ?? "").includes("json") ? JSON.parse(text) : text;
}
const sleep = (ms: number) => new Promise(resolve => setTimeout(resolve, ms));
async function until<T>(what: string, read: () => Promise<T>, done: (value: T) => boolean): Promise<T> {
  for (let attempt = 0; attempt < 120; attempt++) {
    const value = await read();
    if (done(value)) return value;
    await sleep(500);
  }
  throw new Error(`Timed out waiting for ${what}`);
}

type Actor = { email: string; name: string; token: string; address: string };

const connection = await network.create();
try {
  const { ethers } = connection;
  assert.equal(connection.networkName, "localhost");
  const health = await request("/health/blockchain");
  assert.equal(health.status, "Ready", "Start the API (demo-run) before seeding");
  const signers = await ethers.getSigners();

  const account = async (key: string, name: string): Promise<Actor> => {
    const email = `seed.${key}@example.test`;
    const login = await fetch(`${base}/api/auth/login`, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ email, password }) });
    const token = login.ok ? (await login.json()).accessToken as string
      : (await request("/auth/register", undefined, "POST", { email, fullName: name, password, useExternalWallet: false }, 201)).accessToken as string;
    const wallet = await request("/wallets/me", token);
    return { email, name, token, address: wallet.address as string };
  };
  const buyer = await account("buyer", "Nguyễn Văn Mua");
  const buyer2 = await account("buyer2", "Trần Thị Đặt");
  const seller = await account("seller", "Lê Văn Bán");
  const seller2 = await account("seller2", "Phạm Thị Code");
  const actors = [buyer, buyer2, seller, seller2];

  // Mock KYC, then the on-chain flag the order checks. Hardhat wallet 0 deployed the contract, so it is the Admin.
  for (const actor of actors) {
    await request("/kyc/submissions", actor.token, "POST", { fullName: actor.name, studentNumber: "DEMO-SV-123",
      documentReference: "DEMO-DOCUMENT-PASS", selfieReference: "DEMO-SELFIE-PASS" }, [200, 409]);
  }
  const manifest = JSON.parse(await readFile(new URL("local/latest.json", import.meta.url), "utf8"));
  const escrow: any = await ethers.getContractAt("Escrow", manifest.contractAddress, signers[0]);
  for (const actor of actors) if (!(await escrow.verifiedWallets(actor.address))) await (await escrow.setWalletVerified(actor.address, true)).wait();
  const arbiters = await until("an approved Arbiter", () => request("/orders/arbiters", buyer.token), (rows: any[]) => rows.length > 0);
  const arbiter = arbiters[0].address as string;
  console.log(`OK accounts (mật khẩu ${password}): ${actors.map(actor => actor.email).join(", ")}; Arbiter ${arbiter}`);

  // Money through the simulated gateway: the API must run with Payments:MockEnabled.
  for (const actor of [buyer, buyer2]) {
    for (let i = 0; i < 2; i++) {
      const deposit = await request("/wallets/deposits", actor.token, "POST", { amountVnd: 500_000, reference: crypto.randomUUID() });
      await request(`/wallets/deposits/${deposit.id}/mock-payment`, actor.token, "POST", { outcome: "Succeeded" }, [200, 204]);
    }
    await until(`ETH for ${actor.email}`, () => request("/wallets/account", actor.token), (value: any) => BigInt(value.balanceWei) >= 900_000n * VND);
  }
  console.log("OK each Buyer has 1.000.000 ₫");

  const terms = await request("/orders/terms", buyer.token);
  const chainNow = async () => (await ethers.provider.getBlock("latest"))!.timestamp;
  const stamp = new Date().toISOString().slice(5, 16).replace("T", " ");
  const order = async (from: Actor, to: Actor, priceVnd: bigint, title: string, criteria: string, days = 5) => {
    const draft = await request("/orders", from.token, "POST", { sellerEmail: to.email, arbiter, acceptedTermsVersion: terms.version,
      category: "programming", productType: "source", description: `[Seed ${stamp}] ${title}`, acceptanceCriteria: criteria,
      amountWei: (priceVnd * VND).toString(), deliveryDeadline: (await chainNow()) + days * DAY, reviewWindow: 2 * DAY }, [200, 201]);
    const id = (draft.draft?.id ?? draft.id) as string;
    const state = (wanted: string) => until(`${title}: ${wanted}`, () => request(`/orders/${id}`, from.token),
      (value: any) => value.chain?.state === wanted && value.syncStatus === "Ready");
    const act = (actor: Actor, action: string) => request(`/orders/${id}/actions`, actor.token, "POST",
      { action, acceptedTermsVersion: action === "accept" ? terms.version : undefined });
    return { id, title, state, act,
      create: async () => { await act(from, "create"); await state("Created"); },
      accept: async () => { await act(to, "accept"); await state("Accepted"); },
      fund: async () => { await act(from, "deposit"); await state("Funded"); },
      deliver: async () => {
        const form = new FormData(); form.append("kind", "product"); form.append("file", new Blob([new Uint8Array(zip)]), "source.zip");
        await request(`/orders/${id}/files`, to.token, "POST", form);
        await act(to, "deliver"); await state("Delivered");
      },
      confirm: async () => { await act(from, "confirm"); await state("Completed"); },
      dispute: async (reason: string, detail: string) => {
        await request(`/orders/${id}/dispute`, from.token, "POST", { reason, detail });
        await act(from, "dispute"); await state("Disputed");
      } };
  };
  const report: string[] = [];
  const note = (state: string, item: { id: string; title: string }, use: string) => report.push(`${state.padEnd(10)} ${item.title} -> ${use} (/orders/${item.id})`);

  const created = await order(buyer, seller, 60_000n, "Website bán hàng mini (chờ Seller chấp nhận)", "Có giỏ hàng; có trang quản trị sản phẩm");
  await created.create();
  note("Created", created, "thử hủy đơn, Seller chấp nhận");

  const funded = await order(buyer, seller, 150_000n, "Ứng dụng quản lý thư viện (đã ký quỹ)",
    "Đăng nhập; mượn/trả sách; tìm kiếm theo tên; README hướng dẫn chạy", 7);
  await funded.create(); await funded.accept(); await funded.fund();
  await request(`/orders/${funded.id}/addenda`, seller.token, "POST", { priceVnd: 40_000, deliveryDays: 3,
    description: "Thêm xuất báo cáo Excel danh sách sách đang mượn", acceptanceCriteria: "Xuất file .xlsx đúng cột: mã sách, tên, người mượn, hạn trả" }, [200, 201]);
  note("Funded", funded, "GĐ 6 có sẵn 1 đề xuất phát sinh chờ Buyer; GĐ 11 phụ lục điều chỉnh, bản xem trước");

  const delivered = await order(buyer, seller, 80_000n, "API REST quản lý sinh viên (đã bàn giao)", "CRUD sinh viên; có Swagger; có script tạo DB");
  await delivered.create(); await delivered.accept(); await delivered.fund(); await delivered.deliver();
  note("Delivered", delivered, "Buyer xác nhận hoặc mở tranh chấp");

  const disputed = await order(buyer2, seller2, 120_000n, "Game 2D né chướng ngại vật bằng Unity (đang tranh chấp)", "Chạy được trên Windows; có điểm số; có âm thanh");
  await disputed.create(); await disputed.accept(); await disputed.fund(); await disputed.deliver(); await disputed.dispute("wrong_requirements", "Bản giao không có âm thanh và không lưu điểm cao như tiêu chí nghiệm thu.");
  await request(`/orders/${disputed.id}/chat`, buyer2.token, "POST", { text: "Bản giao không có âm thanh và không lưu điểm cao như tiêu chí." });
  note("Disputed", disputed, "GĐ 7 tranh chấp qua chat, Admin phân xử");

  const completed = await order(buyer2, seller, 50_000n, "Script tự động sao lưu (đã hoàn tất)", "Sao lưu thư mục theo lịch; ghi log");
  await completed.create(); await completed.accept(); await completed.fund(); await completed.deliver(); await completed.confirm();
  note("Completed", completed, "GĐ 11 đơn bảo hành; lịch sử Seller cho điểm rủi ro");

  const job = await request("/jobs", buyer2.token, "POST", { title: `[Seed ${stamp}] Chatbot hỏi đáp quy chế học vụ`,
    description: "Chatbot web trả lời câu hỏi về quy chế học vụ từ file PDF", acceptanceCriteria: "Trả lời đúng 8/10 câu hỏi mẫu; có giao diện web",
    productType: "source", category: "programming", budgetVnd: 200_000, duration: 7, reviewDuration: 2, durationUnit: "days" }, 201);
  await request(`/jobs/${job.id}/offer`, seller2.token, "PUT", { priceVnd: 180_000, duration: 6, message: "Đã làm chatbot tương tự" });
  report.push(`Open       Yêu cầu trên sàn có 1 đề xuất từ ${seller2.email} -> GĐ 13 gợi ý tiêu chí, lọc bài đăng (/jobs/${job.id})`);

  console.log("\nDữ liệu test đã tạo:");
  for (const line of report) console.log("  " + line);
} finally {
  await connection.close();
}
