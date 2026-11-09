import { api } from "../infrastructure/http/client";
import type { AccountingRole, BankTransaction, BankTransactionStatus, Reconciliation, Withdrawal, WithdrawalStatus } from "../domain/types";

// A person's own withdrawals.
export const listWithdrawals = (token: string, signal?: AbortSignal): Promise<Withdrawal[]> => api("/wallets/withdrawals", token, "GET", undefined, signal);
export const createWithdrawal = (token: string, input: { amountVnd: number; reference: string; bankName: string; accountNumber: string; accountName: string; acceptedTermsVersion?: string }): Promise<Withdrawal> =>
  api("/wallets/withdrawals", token, "POST", input);
// MetaMask: once createOrder is on chain, the Accountant accepts the sell order so the ETH can be locked.
export const acceptWalletWithdrawal = (token: string, id: string): Promise<Withdrawal> => api(`/wallets/withdrawals/${id}/accept`, token, "POST");
export const cancelWithdrawal = (token: string, id: string): Promise<Withdrawal> => api(`/wallets/withdrawals/${id}/cancel`, token, "POST");

// Staff queues. The Admin may read them; only the Accountant may act on them.
export const getAccountingRole = (token: string, signal?: AbortSignal): Promise<AccountingRole> => api("/accounting/role", token, "GET", undefined, signal);
export const listWithdrawalQueue = (token: string, status: WithdrawalStatus | null, signal?: AbortSignal): Promise<Withdrawal[]> =>
  api(`/accounting/withdrawals${status ? `?status=${status}` : ""}`, token, "GET", undefined, signal);
export const payWithdrawal = (token: string, id: string, bankReference: string): Promise<Withdrawal> => api(`/accounting/withdrawals/${id}/pay`, token, "POST", { bankReference });
export const rejectWithdrawal = (token: string, id: string, reason: string): Promise<Withdrawal> => api(`/accounting/withdrawals/${id}/reject`, token, "POST", { reason });
export const listBankTransactions = (token: string, status: BankTransactionStatus | null, signal?: AbortSignal): Promise<BankTransaction[]> =>
  api(`/accounting/bank-transactions${status ? `?status=${status}` : ""}`, token, "GET", undefined, signal);
export const resolveBankTransaction = (token: string, id: string, input: { action: "credit" | "dismiss"; email?: string; note: string }): Promise<BankTransaction> =>
  api(`/accounting/bank-transactions/${id}/resolve`, token, "POST", input);
export const getReconciliation = (token: string, signal?: AbortSignal): Promise<Reconciliation> => api("/accounting/reconciliation", token, "GET", undefined, signal);
