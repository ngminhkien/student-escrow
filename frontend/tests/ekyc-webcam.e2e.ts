import { test, expect } from "@playwright/test";
import type { Page } from "@playwright/test";
import { existsSync } from "node:fs";

// Chrome's fake camera shows a test pattern with no face: enough to prove the model loads from this server and the
// challenge is fetched and shown. Doing the challenges needs a real face (hand test, plan 12.5).
test.use({ launchOptions: { args: ["--use-fake-device-for-media-stream", "--use-fake-ui-for-media-stream"] }, permissions: ["camera"] });

const network = { status: "Ready", deploymentId: "ekyc-test", chainId: "31337", contractAddress: "0x4444444444444444444444444444444444444444", deploymentBlock: 1, deploymentBlockHash: "0x" + "ab".repeat(32), syncedBlock: 1, latestBlock: 1, message: null };
const session = (email: string) => ({ accessToken: "token", tokenType: "Bearer", expiresAt: "2099-01-01T00:00:00Z", user: { id: "u1", fullName: "Nguyễn Văn Thử", email, createdAt: "2026-12-07T00:00:00Z" } });
const draft = { status: "DRAFT", isMock: false, reasonCode: null, maskedStudentNumber: null, method: null, fullName: "Nguyễn Văn Thử", dateOfBirth: "2000-03-15", cccdLast4: "0001", qrRead: true, flags: null };

async function rpc(page: Page) {
  await page.route("**/rpc", async route => {
    const body = route.request().postDataJSON();
    const answer = (item: { id: number; method: string }) => ({ jsonrpc: "2.0", id: item.id, result: item.method === "eth_chainId" ? "0x7a69" : item.method === "eth_call" ? "0x" + "0".repeat(63) + "1" : "0x2" });
    await route.fulfill({ json: Array.isArray(body) ? body.map(answer) : answer(body) });
  });
}

test("the face model loads locally and the server's challenge order is shown", async ({ page }) => {
  test.skip(!existsSync(new URL("../public/mediapipe/face_landmarker.task", import.meta.url)), "Run npm run models:face first.");
  const external: string[] = [];
  let challenges = 0;
  page.on("request", request => { const url = new URL(request.url()); if (!["127.0.0.1", "localhost"].includes(url.hostname)) external.push(url.href); });
  await rpc(page);
  await page.route("**/api/**", route => {
    const path = new URL(route.request().url()).pathname;
    if (path.endsWith("/auth/login")) return route.fulfill({ json: session("thu@example.test") });
    if (path.endsWith("/kyc/ekyc/liveness")) { challenges++; return route.fulfill({ json: { token: "t", actions: ["right", "blink", "left"], expiresAt: "2099-01-01T00:00:00Z" } }); }
    return route.fulfill({ json: path.endsWith("/health/blockchain") ? network
      : path.endsWith("/wallets/me") ? { linked: true, address: "0x1111111111111111111111111111111111111111", chainId: 31337, custodial: true }
      : path.endsWith("/kyc/me") ? draft
      : path.endsWith("/wallets/account") ? { balanceWei: "0", lockedWei: "0" }
      : [] });
  });
  await page.goto("/");
  await page.getByLabel("Email", { exact: true }).fill("thu@example.test");
  await page.getByLabel("Mật khẩu", { exact: true }).fill("123456");
  await page.getByRole("button", { name: "Đăng nhập", exact: true }).click();
  await page.getByRole("button", { name: "Tài khoản", exact: true }).click();
  await page.getByRole("button", { name: "Tiếp tục xác minh", exact: true }).click();

  await page.getByRole("button", { name: "Bắt đầu", exact: true }).click({ timeout: 60000 });
  const actions = page.getByRole("list", { name: "Thử thách" });
  await expect(actions.getByRole("listitem")).toHaveText(["Quay mặt sang phải", "Chớp mắt", "Quay mặt sang trái"]);
  await expect(page.getByRole("status").filter({ hasText: "Không thấy khuôn mặt" })).toBeVisible();
  expect(challenges).toBe(1);
  expect(external).toEqual([]);
});
