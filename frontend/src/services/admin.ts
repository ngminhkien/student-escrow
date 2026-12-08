import { api, downloadFile } from "../infrastructure/http/client";
import type { AdminAccounts, AdminChainOrder, KycAdminDetail, KycAdminRow, WalletAccount } from "../domain/types";

export const getAdminAccounts = (token: string, signal?: AbortSignal): Promise<AdminAccounts> => api("/admin/accounts", token, "GET", undefined, signal);
export const getAdminChainOrders = (token: string, signal?: AbortSignal): Promise<AdminChainOrder[]> => api("/admin/chain-orders", token, "GET", undefined, signal);
export const setWalletVerification = (token: string, address: string, verified: boolean): Promise<{ transactionHash: string }> => api("/admin/wallets/verification", token, "POST", { address, verified });
export const setKycAdmin = (token: string, address: string, grant: boolean): Promise<{ transactionHash: string }> => api("/admin/wallets/kyc-admin", token, "POST", { address, grant });
export const setArbiterApproval = (token: string, address: string, approved: boolean): Promise<{ transactionHash: string }> => api("/admin/arbiters", token, "POST", { address, approved });
export const creditWallet = (token: string, input: { address: string; amountVnd: number; reference: string; note?: string }): Promise<WalletAccount> => api("/admin/wallets/credits", token, "POST", input);

export const getKycQueue = (token: string, status: string, signal?: AbortSignal): Promise<KycAdminRow[]> => api(`/admin/kyc?status=${encodeURIComponent(status)}`, token, "GET", undefined, signal);
export const getKycDetail = (token: string, id: string, signal?: AbortSignal): Promise<KycAdminDetail> => api(`/admin/kyc/${encodeURIComponent(id)}`, token, "GET", undefined, signal);
export const getKycImage = (token: string, id: string, name: string, signal?: AbortSignal): Promise<Uint8Array<ArrayBuffer>> => downloadFile(`/admin/kyc/${encodeURIComponent(id)}/images/${encodeURIComponent(name)}`, token, signal);
export const decideKyc = (token: string, id: string, approve: boolean, note: string): Promise<KycAdminDetail> => api(`/admin/kyc/${encodeURIComponent(id)}/decision`, token, "POST", { approve, note: note.trim() || null });
