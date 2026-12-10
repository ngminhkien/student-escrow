import { test, expect } from "@playwright/test";
import type { Page, Request } from "@playwright/test";

// Mocked API: covers the screens of plan 12.5 without real photos. Image checks and QR reading are tested in .NET.
const network = { status: "Ready", deploymentId: "ekyc-test", chainId: "31337", contractAddress: "0x4444444444444444444444444444444444444444", deploymentBlock: 1, deploymentBlockHash: "0x" + "ab".repeat(32), syncedBlock: 1, latestBlock: 1, message: null };
const session = (email: string) => ({ accessToken: "token", tokenType: "Bearer", expiresAt: "2099-01-01T00:00:00Z", user: { id: "u1", fullName: "Nguyễn Văn Thử", email, createdAt: "2026-12-07T00:00:00Z" } });
const photo = (name: string) => ({ name, mimeType: "image/jpeg", buffer: Buffer.from([0xff, 0xd8, 0xff, 0xd9]) });
const draft = { status: "DRAFT", isMock: false, reasonCode: null, maskedStudentNumber: null, method: null, fullName: "Nguyễn Văn Thử", dateOfBirth: "2000-03-15", cccdLast4: "0001", qrRead: false, flags: "manual-entry" };

async function rpc(page: Page) {
  await page.route("**/rpc", async route => {
    const body = route.request().postDataJSON();
    const answer = (item: { id: number; method: string }) => ({ jsonrpc: "2.0", id: item.id, result: item.method === "eth_chainId" ? "0x7a69" : item.method === "eth_call" ? "0x" + "0".repeat(63) + "1" : "0x2" });
    await route.fulfill({ json: Array.isArray(body) ? body.map(answer) : answer(body) });
  });
}

test("sign-up opens eKYC: unreadable QR asks for typed details, then the selfie sends it for review", async ({ page }) => {
  const posts: { path: string; body: string }[] = [];
  let kyc: Record<string, unknown> = { status: "NOT_SUBMITTED", isMock: false, reasonCode: null, maskedStudentNumber: null };
  await rpc(page);
  await page.route("**/api/**", route => {
    const request = route.request();
    const path = new URL(request.url()).pathname;
    if (path.endsWith("/auth/register")) return route.fulfill({ status: 201, json: session("thu@example.test") });
    if (path.endsWith("/kyc/ekyc/document")) {
      const body = request.postDataBuffer()?.toString("latin1") ?? "";
      posts.push({ path, body });
      if (!body.includes('name="number"'))
        return route.fulfill({ status: 422, json: { code: "QR_UNREADABLE", message: "Không đọc được mã QR trên CCCD. Chụp lại rõ mã QR, hoặc nhập thông tin để Admin duyệt." } });
      kyc = draft;
      return route.fulfill({ json: kyc });
    }
    if (path.endsWith("/kyc/ekyc/selfie")) {
      posts.push({ path, body: request.postDataBuffer()?.toString("latin1") ?? "" });
      kyc = { ...draft, status: "PENDING", method: "Upload" };
      return route.fulfill({ json: kyc });
    }
    return route.fulfill({ json: path.endsWith("/health/blockchain") ? network
      : path.endsWith("/wallets/me") ? { linked: true, address: "0x1111111111111111111111111111111111111111", chainId: 31337, custodial: true }
      : path.endsWith("/kyc/me") ? kyc
      : path.endsWith("/wallets/account") ? { balanceWei: "0", lockedWei: "0" }
      : [] });
  });
  await page.goto("/");
  await page.getByRole("button", { name: "Chưa có tài khoản? Đăng ký" }).click();
  await page.getByLabel("Họ tên", { exact: true }).fill("Nguyễn Văn Thử");
  await page.getByLabel("Email", { exact: true }).fill("thu@example.test");
  await page.getByLabel("Mật khẩu", { exact: true }).fill("123456");
  await page.getByRole("button", { name: "Đăng ký", exact: true }).click();

  await expect(page.getByRole("heading", { name: "Xác minh bằng CCCD" })).toBeVisible();
  await expect(page.getByText("Ảnh được mã hoá và xoá ngay khi có kết quả", { exact: false })).toBeVisible();
  const send = page.getByRole("button", { name: "Gửi ảnh CCCD", exact: true });
  await expect(send).toBeDisabled();
  await page.getByLabel("Mặt trước (có mã QR)").setInputFiles(photo("front.jpg"));
  await page.getByLabel("Mặt sau").setInputFiles(photo("back.jpg"));
  await send.click();
  await expect(page.getByRole("alert")).toContainText("Không đọc được mã QR");
  await expect(page.getByRole("group", { name: "Nhập thông tin trên CCCD" })).toBeVisible();
  await page.getByLabel("Số CCCD").fill("001099000001");
  await page.getByLabel("Họ tên như trên thẻ").fill("Nguyễn Văn Thử");
  await page.getByLabel("Ngày sinh").fill("2000-03-15");
  await page.getByRole("button", { name: "Gửi ảnh và thông tin", exact: true }).click();

  await expect(page.getByText("Nhập tay vì không đọc được QR", { exact: true })).toBeVisible();
  await expect(page.getByText("•••• •••• 0001", { exact: true })).toBeVisible();
  expect(posts[1].body).toContain('name="front"');
  expect(posts[1].body).toContain("001099000001");
  // Option A comes first; this browser has no camera, so it offers the upload instead.
  await expect(page.getByRole("heading", { name: "Bước 2: Kiểm tra khuôn mặt bằng webcam" })).toBeVisible();
  await page.getByRole("button", { name: "Tải ảnh chân dung lên thay thế", exact: true }).click();
  await expect(page.getByText("Ảnh tải lên không được tự duyệt", { exact: false })).toBeVisible();
  await page.getByLabel("Ảnh chân dung").setInputFiles(photo("selfie.jpg"));
  await page.getByRole("button", { name: "Gửi ảnh chân dung", exact: true }).click();
  await expect(page.getByText("Hồ sơ đang chờ Admin duyệt.", { exact: false })).toBeVisible();
  expect(posts.at(-1)!.body).toContain('name="selfie"');

  await page.getByRole("button", { name: "Đóng", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Xác minh danh tính", exact: true })).toBeVisible();
  await expect(page.getByText("Chờ Admin duyệt", { exact: true })).toBeVisible();
  await expect(page.getByRole("button", { name: "Xác minh danh tính", exact: true })).toHaveCount(0);
});

test("a large phone photo of the CCCD is shrunk in the browser before it is sent", async ({ page }) => {
  // Over 10 MB the server answers before the upload ends and the browser only reports a lost connection.
  let body = "";
  await rpc(page);
  await page.route("**/api/**", route => {
    const request = route.request();
    const path = new URL(request.url()).pathname;
    if (path.endsWith("/auth/register")) return route.fulfill({ status: 201, json: session("lon@example.test") });
    if (path.endsWith("/kyc/ekyc/document")) { body = request.postDataBuffer()?.toString("latin1") ?? ""; return route.fulfill({ json: { ...draft, flags: null, qrRead: true } }); }
    return route.fulfill({ json: path.endsWith("/health/blockchain") ? network
      : path.endsWith("/wallets/me") ? { linked: true, address: "0x1111111111111111111111111111111111111111", chainId: 31337, custodial: true }
      : path.endsWith("/kyc/me") ? { status: "NOT_SUBMITTED", isMock: false, reasonCode: null, maskedStudentNumber: null }
      : path.endsWith("/wallets/account") ? { balanceWei: "0", lockedWei: "0" }
      : [] });
  });
  await page.goto("/");
  const wide = Buffer.from(await page.evaluate(async () => {
    const canvas = Object.assign(document.createElement("canvas"), { width: 4500, height: 300 });
    const context = canvas.getContext("2d")!;
    const gradient = context.createLinearGradient(0, 0, 4500, 0);
    gradient.addColorStop(0, "#335"); gradient.addColorStop(1, "#ccd");
    context.fillStyle = gradient; context.fillRect(0, 0, 4500, 300);
    const blob = await new Promise<Blob>(resolve => canvas.toBlob(value => resolve(value!), "image/png"));
    const url = await new Promise<string>(resolve => { const reader = new FileReader(); reader.onload = () => resolve(String(reader.result)); reader.readAsDataURL(blob); });
    return url.slice(url.indexOf(",") + 1);
  }), "base64");
  await page.getByRole("button", { name: "Chưa có tài khoản? Đăng ký" }).click();
  await page.getByLabel("Họ tên", { exact: true }).fill("Nguyễn Văn Thử");
  await page.getByLabel("Email", { exact: true }).fill("lon@example.test");
  await page.getByLabel("Mật khẩu", { exact: true }).fill("123456");
  await page.getByRole("button", { name: "Đăng ký", exact: true }).click();
  await page.getByLabel("Mặt trước (có mã QR)").setInputFiles({ name: "front.png", mimeType: "image/png", buffer: wide });
  await page.getByLabel("Mặt sau").setInputFiles({ name: "back.png", mimeType: "image/png", buffer: wide });
  await page.getByRole("button", { name: "Gửi ảnh CCCD", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Bước 2: Kiểm tra khuôn mặt bằng webcam" })).toBeVisible();
  expect(body).toContain('filename="front.jpg"');
  expect(body).toContain('filename="back.jpg"');
  expect(body).toContain("Content-Type: image/jpeg");
  expect(body).not.toContain("front.png");
});

test("a rejected attempt shows the Admin's reason and can be sent again; logging in does not open eKYC", async ({ page }) => {
  await rpc(page);
  await page.route("**/api/**", route => {
    const path = new URL(route.request().url()).pathname;
    if (path.endsWith("/auth/login")) return route.fulfill({ json: session("thu@example.test") });
    return route.fulfill({ json: path.endsWith("/health/blockchain") ? network
      : path.endsWith("/wallets/me") ? { linked: true, address: "0x1111111111111111111111111111111111111111", chainId: 31337, custodial: true }
      : path.endsWith("/kyc/me") ? { status: "REJECTED", isMock: false, reasonCode: "ADMIN_REJECTED", reasonLabel: "Admin từ chối", reviewNote: "Ảnh chân dung bị lóa", maskedStudentNumber: null }
      : path.endsWith("/wallets/account") ? { balanceWei: "0", lockedWei: "0" }
      : [] });
  });
  await page.goto("/");
  await page.getByLabel("Email", { exact: true }).fill("thu@example.test");
  await page.getByLabel("Mật khẩu", { exact: true }).fill("123456");
  await page.getByRole("button", { name: "Đăng nhập", exact: true }).click();
  await expect(page.getByRole("button", { name: "Đăng xuất", exact: true })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Xác minh bằng CCCD" })).toHaveCount(0);
  await page.getByRole("button", { name: "Tài khoản", exact: true }).click();
  await expect(page.getByText("Lý do của Admin: Ảnh chân dung bị lóa", { exact: true })).toBeVisible();
  await page.getByRole("button", { name: "Xác minh danh tính", exact: true }).click();
  await expect(page.getByText("Hồ sơ trước bị từ chối: Admin từ chối.", { exact: true })).toBeVisible();
  await expect(page.getByLabel("Mặt trước (có mã QR)")).toBeVisible();
});

test("the Admin sees the pending attempt with its images and must give a reason to reject", async ({ page }) => {
  const decisions: { approve: boolean; note: string | null }[] = [];
  const imageRequests: string[] = [];
  const row = { id: "k1", email: "thu@example.test", accountName: "Nguyễn Văn Thử", fullName: "Nguyễn Văn Thử", dateOfBirth: "2000-03-15", age: 26, cccdLast4: "0001", qrRead: false, method: "Upload", flags: "manual-entry", status: "PENDING", reasonCode: null, livenessPassed: null, spoofScore: null, matchScore: null, matchThreshold: null, submittedAt: "2026-12-07T03:00:00Z", reviewedAt: null };
  let pending = true;
  await page.addInitScript(() => {
    sessionStorage.setItem("escrow.session", JSON.stringify({ accessToken: "admin", expiresAt: "2099-01-01T00:00:00Z", user: { id: "a", fullName: "Admin", email: "viego.hvnh@gmail.com" } }));
  });
  await rpc(page);
  await page.route("**/api/**", route => {
    const request: Request = route.request();
    const url = new URL(request.url());
    const path = url.pathname;
    if (path.includes("/admin/kyc/k1/images/")) { imageRequests.push(path.split("/").at(-1)!); return route.fulfill({ body: Buffer.from([0xff, 0xd8, 0xff, 0xd9]), contentType: "image/jpeg" }); }
    if (path.endsWith("/admin/kyc/k1/decision")) {
      const body = request.postDataJSON(); decisions.push(body);
      pending = false;
      return route.fulfill({ json: { submission: { ...row, status: body.approve ? "VERIFIED" : "REJECTED" }, walletAddress: null, reviewNote: body.note, images: [], imagesDeletedAt: "2026-12-07T04:00:00Z", log: [] } });
    }
    if (path.endsWith("/admin/kyc/k1")) return route.fulfill({ json: { submission: row, walletAddress: "0x2222222222222222222222222222222222222222", reviewNote: null, images: ["back", "front", "selfie"], imagesDeletedAt: null, log: [] } });
    if (path.endsWith("/admin/kyc")) return route.fulfill({ json: url.searchParams.get("status") === "PENDING" && pending ? [row] : [] });
    return route.fulfill({ json: path.endsWith("/health/blockchain") ? network
      : path.endsWith("/wallets/me") ? { linked: true, address: "0x1111111111111111111111111111111111111111", chainId: 31337, custodial: true }
      : path.endsWith("/admin/accounts") ? { accounts: [], ledgerTotalWei: "0", ledgerTotalVnd: "0", treasuryWei: "0", contractWei: "0" }
      : path.endsWith("/wallets/account") ? { balanceWei: "0", lockedWei: "0" }
      : [] });
  });
  await page.goto("/");
  await page.getByRole("button", { name: "Quản trị", exact: true }).click();
  const queue = page.getByRole("region", { name: "Hồ sơ eKYC" });
  await expect(queue).toBeVisible();
  await queue.getByRole("button", { name: /Nguyễn Văn Thử/ }).click();
  await expect(queue.getByText("Nhập tay vì không đọc được QR", { exact: true })).toBeVisible();
  await expect(queue.getByText("26 tuổi", { exact: false }).first()).toBeVisible();
  await expect(queue.getByRole("img", { name: "Ảnh chân dung" })).toBeVisible();
  expect(imageRequests.sort()).toEqual(["back", "front", "selfie"]);

  const reject = queue.getByRole("button", { name: "Từ chối", exact: true });
  await expect(reject).toBeDisabled();
  await queue.getByLabel(/Lý do/).fill("Ảnh chân dung bị lóa");
  await expect(reject).toBeEnabled();
  await reject.click();
  await expect.poll(() => decisions.length).toBe(1);
  expect(decisions[0]).toEqual({ approve: false, note: "Ảnh chân dung bị lóa" });
  await expect(queue.getByText("Không có hồ sơ.", { exact: true })).toBeVisible();
});

test("the Admin sees webcam frames labelled by the challenge order", async ({ page }) => {
  const row = { id: "k2", email: "cam@example.test", accountName: "Lê Thị Cam", fullName: "Lê Thị Cam", dateOfBirth: "2001-05-02", age: 25, cccdLast4: "0002", qrRead: true, method: "Webcam", challenge: "blink,left,right", flags: "blurry-frames", status: "PENDING", reasonCode: null, livenessPassed: null, spoofScore: null, matchScore: null, matchThreshold: null, submittedAt: "2026-12-08T03:00:00Z", reviewedAt: null };
  const frames = ["back", "frame-1", "frame-2", "frame-3", "frame-4", "frame-5", "front"];
  await page.addInitScript(() => {
    sessionStorage.setItem("escrow.session", JSON.stringify({ accessToken: "admin", expiresAt: "2099-01-01T00:00:00Z", user: { id: "a", fullName: "Admin", email: "viego.hvnh@gmail.com" } }));
  });
  await rpc(page);
  await page.route("**/api/**", route => {
    const url = new URL(route.request().url());
    const path = url.pathname;
    if (path.includes("/admin/kyc/k2/images/")) return route.fulfill({ body: Buffer.from([0xff, 0xd8, 0xff, 0xd9]), contentType: "image/jpeg" });
    if (path.endsWith("/admin/kyc/k2")) return route.fulfill({ json: { submission: row, walletAddress: null, reviewNote: null, images: frames, imagesDeletedAt: null, log: [] } });
    if (path.endsWith("/admin/kyc")) return route.fulfill({ json: url.searchParams.get("status") === "PENDING" ? [row] : [] });
    return route.fulfill({ json: path.endsWith("/health/blockchain") ? network
      : path.endsWith("/wallets/me") ? { linked: true, address: "0x1111111111111111111111111111111111111111", chainId: 31337, custodial: true }
      : path.endsWith("/admin/accounts") ? { accounts: [], ledgerTotalWei: "0", ledgerTotalVnd: "0", treasuryWei: "0", contractWei: "0" }
      : path.endsWith("/wallets/account") ? { balanceWei: "0", lockedWei: "0" }
      : [] });
  });
  await page.goto("/");
  await page.getByRole("button", { name: "Quản trị", exact: true }).click();
  const queue = page.getByRole("region", { name: "Hồ sơ eKYC" });
  await queue.getByRole("button", { name: /Lê Thị Cam/ }).click();
  await expect(queue.getByText("Webcam có thử thách (phương án A)", { exact: true })).toBeVisible();
  await expect(queue.getByText("chớp mắt → quay trái → quay phải", { exact: true })).toBeVisible();
  await expect(queue.getByText("Có khung hình webcam bị mờ", { exact: true })).toBeVisible();
  for (const label of ["Webcam 1: nhìn thẳng (đầu)", "Webcam 2: chớp mắt", "Webcam 3: quay trái", "Webcam 4: quay phải", "Webcam 5: nhìn thẳng (cuối)"])
    await expect(queue.getByRole("img", { name: label })).toBeVisible();
});

test("the Admin sees what the server's face models measured on each frame", async ({ page }) => {
  const row = { id: "k3", email: "mai@example.test", accountName: "Trần Mai", fullName: "Trần Mai", dateOfBirth: "2000-01-01", age: 26, cccdLast4: "0003", qrRead: true, method: "Webcam", challenge: "left,blink,right", flags: "match-low", status: "PENDING", reasonCode: null, livenessPassed: true, spoofScore: 0.96, matchScore: 0.33, matchThreshold: 0.45, submittedAt: "2026-12-09T03:00:00Z", reviewedAt: null };
  const faceReport = JSON.stringify({ model: "scrfd-10g+arcface-w600k-r50+2d106+minifasnet-v2-v1se", card: { faces: 1 },
    frames: [{ faces: 1, yaw: 0.51, eye: 0.36, live: 0.95 }, { faces: 1, yaw: 0.81, eye: null, live: null }, { faces: 1, yaw: 0.5, eye: 0.11, live: null }, { faces: 1, yaw: 0.2, eye: null, live: null }, { faces: 1, yaw: 0.49, eye: 0.35, live: 0.97 }],
    problems: [], same: { "frame-5": 0.82, "frame-3": 0.78 }, live: 0.96, match: 0.33,
    thresholds: { matchPassAt: 0.45, matchRejectBelow: 0.2, livePassAt: 0.7, liveRejectBelow: 0.3 } });
  await page.addInitScript(() => {
    sessionStorage.setItem("escrow.session", JSON.stringify({ accessToken: "admin", expiresAt: "2099-01-01T00:00:00Z", user: { id: "a", fullName: "Admin", email: "viego.hvnh@gmail.com" } }));
  });
  await rpc(page);
  await page.route("**/api/**", route => {
    const url = new URL(route.request().url());
    const path = url.pathname;
    if (path.includes("/admin/kyc/k3/images/")) return route.fulfill({ body: Buffer.from([0xff, 0xd8, 0xff, 0xd9]), contentType: "image/jpeg" });
    if (path.endsWith("/admin/kyc/k3")) return route.fulfill({ json: { submission: row, walletAddress: null, reviewNote: null, images: ["front"], imagesDeletedAt: null, log: [], faceReport, modelVersion: "x" } });
    if (path.endsWith("/admin/kyc")) return route.fulfill({ json: url.searchParams.get("status") === "PENDING" ? [row] : [] });
    return route.fulfill({ json: path.endsWith("/health/blockchain") ? network
      : path.endsWith("/wallets/me") ? { linked: true, address: "0x1111111111111111111111111111111111111111", chainId: 31337, custodial: true }
      : path.endsWith("/admin/accounts") ? { accounts: [], ledgerTotalWei: "0", ledgerTotalVnd: "0", treasuryWei: "0", contractWei: "0" }
      : path.endsWith("/wallets/account") ? { balanceWei: "0", lockedWei: "0" }
      : [] });
  });
  await page.goto("/");
  await page.getByRole("button", { name: "Quản trị", exact: true }).click();
  const queue = page.getByRole("region", { name: "Hồ sơ eKYC" });
  await queue.getByRole("button", { name: /Trần Mai/ }).click();
  await expect(queue.getByText("0.330 (ngưỡng 0.450)", { exact: true })).toBeVisible();
  await expect(queue.getByText("Khuôn mặt chưa khớp rõ với ảnh trên CCCD", { exact: true })).toBeVisible();
  const table = queue.getByRole("table");
  await expect(table.getByRole("row", { name: /Webcam 3: chớp mắt/ })).toContainText("0.110");
  await expect(table.getByRole("row", { name: /Webcam 3: chớp mắt/ })).toContainText("0.780");
  await expect(table.getByRole("row", { name: /Webcam 2: quay trái/ })).toContainText("0.810");
});

test("the Admin reads the rules, calibrates with the team's photos and saves new thresholds", async ({ page }) => {
  const defaults = { matchPassAt: 0.45, matchRejectBelow: 0.2, livePassAt: 0.7, liveRejectBelow: 0.3, sameSessionAt: 0.35, frontalWithin: 0.15, turnAt: 0.12, blinkRatio: 0.7 };
  const suggested = { ...defaults, matchPassAt: 0.38, matchRejectBelow: 0.31, livePassAt: 0.5, liveRejectBelow: 0.45 };
  const png = Buffer.from("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=", "base64");
  let saved: { thresholds: typeof defaults; note: string | null } | null = null;
  let calibrationBody = "";
  await page.addInitScript(() => {
    sessionStorage.setItem("escrow.session", JSON.stringify({ accessToken: "admin", expiresAt: "2099-01-01T00:00:00Z", user: { id: "a", fullName: "Admin", email: "viego.hvnh@gmail.com" } }));
  });
  await rpc(page);
  await page.route("**/api/**", route => {
    const request = route.request();
    const path = new URL(request.url()).pathname;
    if (path.endsWith("/admin/kyc/thresholds") && request.method() === "PUT") {
      saved = request.postDataJSON();
      return route.fulfill({ json: { current: saved!.thresholds, defaults, fromAdmin: true, modelsReady: true, history: [{ thresholds: saved!.thresholds, adminEmail: "viego.hvnh@gmail.com", note: saved!.note, at: "2026-12-10T03:00:00Z" }] } });
    }
    if (path.endsWith("/admin/kyc/thresholds")) return route.fulfill({ json: { current: defaults, defaults, fromAdmin: false, modelsReady: true, history: [] } });
    if (path.endsWith("/admin/kyc/scores")) return route.fulfill({ json: [{ id: "s1", email: "an@example.test", method: "Webcam", status: "VERIFIED", reasonCode: null, livenessPassed: true, live: 0.96, match: 0.58, flags: null, at: "2026-12-10T02:00:00Z" }] });
    if (path.endsWith("/admin/kyc/calibration")) {
      calibrationBody = request.postDataBuffer()?.toString("latin1") ?? "";
      return route.fulfill({ json: { current: defaults, fakes: [{ name: "man-hinh.png", faces: 1, live: 0.04 }],
        people: [{ label: "An", cardFace: true, photos: [{ name: "an.png", faces: 1, live: 0.95, genuine: 0.61, bestImpostor: 0.12, bestImpostorOf: "Bình" }] },
          { label: "Bình", cardFace: true, photos: [{ name: "binh.png", faces: 1, live: 0.9, genuine: 0.36, bestImpostor: 0.28, bestImpostorOf: "An" }] }],
        suggestion: { thresholds: suggested, genuine: { count: 2, min: 0.36, max: 0.61, mean: 0.485 }, impostor: { count: 2, min: 0.12, max: 0.28, mean: 0.2 },
          real: { count: 2, min: 0.9, max: 0.95, mean: 0.925 }, fake: { count: 1, min: 0.04, max: 0.04, mean: 0.04 },
          notes: ["1/2 ảnh cùng người có điểm khớp dưới ngưỡng duyệt 0.380: sẽ chờ Admin thay vì được duyệt ngay."] } } });
    }
    if (path.endsWith("/admin/kyc")) return route.fulfill({ json: [] });
    return route.fulfill({ json: path.endsWith("/health/blockchain") ? network
      : path.endsWith("/wallets/me") ? { linked: true, address: "0x1111111111111111111111111111111111111111", chainId: 31337, custodial: true }
      : path.endsWith("/admin/accounts") ? { accounts: [], ledgerTotalWei: "0", ledgerTotalVnd: "0", treasuryWei: "0", contractWei: "0" }
      : path.endsWith("/wallets/account") ? { balanceWei: "0", lockedWei: "0" }
      : [] });
  });
  await page.goto("/");
  await page.getByRole("button", { name: "Quản trị", exact: true }).click();
  const panel = page.getByRole("region", { name: "Hiệu chỉnh ngưỡng eKYC" });
  await expect(panel.getByText("Giá trị mặc định trong appsettings (Kyc:Face).")).toBeVisible();
  await expect(panel.getByRole("listitem").filter({ hasText: "Duyệt ngay" })).toContainText("0.700");

  await panel.getByLabel("Tên ngắn").first().fill("An");
  await panel.getByLabel("CCCD người 1").setInputFiles({ name: "cccd-an.png", mimeType: "image/png", buffer: png });
  await panel.getByLabel("Ảnh khuôn mặt người 1").setInputFiles({ name: "an.png", mimeType: "image/png", buffer: png });
  await panel.getByLabel("Tên ngắn").nth(1).fill("Bình");
  await panel.getByLabel("CCCD người 2").setInputFiles({ name: "cccd-binh.png", mimeType: "image/png", buffer: png });
  await panel.getByLabel("Ảnh giả", { exact: true }).setInputFiles({ name: "man-hinh.png", mimeType: "image/png", buffer: png });
  await panel.getByRole("button", { name: "Chấm điểm và đề xuất", exact: true }).click();
  await expect(panel.getByRole("row", { name: /An an\.png/ })).toContainText("0.120 (Bình)");
  await expect(panel.getByText(/sẽ chờ Admin thay vì được duyệt ngay/)).toBeVisible();
  for (const field of ["label-0", "card-0", "photo-0", "label-1", "card-1", "fake"]) expect(calibrationBody).toContain(`name="${field}"`);

  await panel.getByRole("button", { name: "Điền ngưỡng đề xuất vào ô trên", exact: true }).click();
  await expect(panel.getByLabel("Duyệt ngay khi điểm khớp ≥")).toHaveValue("0.38");
  await panel.getByRole("button", { name: "Lưu ngưỡng", exact: true }).click();
  await expect.poll(() => saved?.thresholds.matchPassAt).toBe(0.38);
  expect(saved!.note).toBe("Theo đề xuất hiệu chỉnh");
  await expect(panel.getByText(/Do viego\.hvnh@gmail\.com đặt lúc/)).toBeVisible();
  await panel.getByText(/Điểm các lượt eKYC đã chạy/).click();
  await expect(panel.getByRole("row", { name: /an@example\.test/ })).toContainText("0.580");
});
