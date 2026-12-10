import { fitImage } from "../infrastructure/images";
import { api } from "../infrastructure/http/client";
import type { Deposit, Kyc, KycSubmission, LivenessChallenge, ManualCccd, LinkedWallet, Session, WalletAccount, WalletChallenge, WalletChallengeRequest, WalletLinkRequest } from "../domain/types";

export const getProfile = (token: string, signal?: AbortSignal): Promise<Session["user"]> => api("/users/me", token, "GET", undefined, signal);
export const getLinkedWallet = (token: string, signal?: AbortSignal): Promise<LinkedWallet> => api("/wallets/me", token, "GET", undefined, signal);
export const getWalletAccount = (token: string, signal?: AbortSignal): Promise<WalletAccount> => api("/wallets/account", token, "GET", undefined, signal);
export const listDeposits = (token: string, signal?: AbortSignal): Promise<Deposit[]> => api("/wallets/deposits", token, "GET", undefined, signal);
export const createDeposit = (token: string, input: { amountVnd: number; reference: string }): Promise<Deposit> => api("/wallets/deposits", token, "POST", input);
export const cancelDeposit = (token: string, id: string): Promise<Deposit> => api(`/wallets/deposits/${id}/cancel`, token, "POST");
export const payMockDeposit = (token: string, id: string, outcome: "Succeeded" | "Failed"): Promise<Deposit> => api(`/wallets/deposits/${id}/mock-payment`, token, "POST", { outcome });
export const retryDepositPayout = (token: string, id: string): Promise<Deposit> => api(`/wallets/deposits/${id}/payout`, token, "POST");
export const getKyc = (token: string, signal?: AbortSignal): Promise<Kyc> => api("/kyc/me", token, "GET", undefined, signal);
export const createWalletChallenge = (token: string, input: WalletChallengeRequest, signal?: AbortSignal): Promise<WalletChallenge> => api("/wallets/challenges", token, "POST", input, signal);
export const linkWallet = (token: string, input: WalletLinkRequest, signal?: AbortSignal): Promise<LinkedWallet> => api("/wallets/link", token, "POST", input, signal);
export const submitKyc = (token: string, input: KycSubmission, signal?: AbortSignal): Promise<Kyc> => api("/kyc/submissions", token, "POST", input, signal);

// eKYC step 1: both sides of the CCCD; the typed details are sent only after the QR could not be read.
// Cards are sent at up to 3000 px: the QR is small on a card, so it needs more pixels than the 2000 px the server keeps.
export async function submitCccd(token: string, front: File, back: File, manual?: ManualCccd): Promise<Kyc> {
  const data = new FormData();
  data.append("front", await fitImage(front, 3000)); data.append("back", await fitImage(back, 3000));
  if (manual) { data.append("number", manual.number); data.append("fullName", manual.fullName); data.append("dateOfBirth", manual.dateOfBirth); }
  return api("/kyc/ekyc/document", token, "POST", data);
}
export async function submitSelfie(token: string, selfie: File): Promise<Kyc> {
  const data = new FormData();
  data.append("selfie", await fitImage(selfie, 2000));
  return api("/kyc/ekyc/selfie", token, "POST", data);
}
// eKYC option A: the server picks and signs the challenges, then takes the frames recorded while they were done.
export const startLiveness = (token: string): Promise<LivenessChallenge> => api("/kyc/ekyc/liveness", token, "POST");
export function submitWebcam(token: string, ticket: string, frames: Blob[]): Promise<Kyc> {
  const data = new FormData();
  data.append("token", ticket);
  frames.forEach((frame, index) => data.append("frames", frame, `frame-${index + 1}.jpg`));
  return api("/kyc/ekyc/webcam", token, "POST", data);
}
