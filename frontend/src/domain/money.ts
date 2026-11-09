import { formatEther } from "ethers";

// Fixed demo rate, not a market price. backend ExchangeRate.cs repeats these values; rules.unit.ts fails if they differ.
export const VND_PER_ETH = 10_000n;
export const WEI_PER_VND = 100_000_000_000_000n;
const MAX_VND = 10n ** 24n; // keeps wei under 10^38, the SQL decimal(38,0) columns

// backend DepositLimits repeats these; the server's check is the one that counts.
export const DEPOSIT_MIN_VND = 1_000;
export const DEPOSIT_MAX_VND = 500_000;
// backend WithdrawalLimits repeats these.
export const WITHDRAWAL_MIN_VND = 10_000;
export const WITHDRAWAL_MAX_VND = 5_000_000;
// MetaMask withdrawals sell ETH in steps of 100 VND, and the wallet keeps some ETH back for the gas of three signatures.
export const WALLET_WITHDRAWAL_STEP_VND = 100;
export const WALLET_GAS_RESERVE_WEI = 10n ** 16n;

const grouped = (value: bigint) => value.toString().replace(/\B(?=(\d{3})+(?!\d))/g, ".");

export function vndToWei(input: string): string {
  const digits = input.trim().replace(/[.,\s]/g, "");
  if (!/^[1-9]\d*$/.test(digits)) throw new Error("Nhập số tiền VND là số nguyên dương.");
  const vnd = BigInt(digits);
  if (vnd >= MAX_VND) throw new Error("Số tiền nằm ngoài giới hạn.");
  return (vnd * WEI_PER_VND).toString();
}
function parseVndInRange(input: string, min: number, max: number, what: string): number {
  const digits = input.trim().replace(/[.,\s]/g, "");
  if (!/^[1-9]\d*$/.test(digits)) throw new Error("Nhập số tiền VND là số nguyên dương.");
  const vnd = BigInt(digits);
  if (vnd < BigInt(min) || vnd > BigInt(max)) throw new Error(`Số tiền ${what} phải từ ${grouped(BigInt(min))} ₫ đến ${grouped(BigInt(max))} ₫.`);
  return Number(vnd);
}
export const parseDepositVnd = (input: string) => parseVndInRange(input, DEPOSIT_MIN_VND, DEPOSIT_MAX_VND, "nạp");
export const parseWithdrawalVnd = (input: string) => parseVndInRange(input, WITHDRAWAL_MIN_VND, WITHDRAWAL_MAX_VND, "rút");
export function parseWalletWithdrawalVnd(input: string): number {
  const vnd = parseWithdrawalVnd(input);
  if (vnd % WALLET_WITHDRAWAL_STEP_VND !== 0) throw new Error(`Ví MetaMask bán ETH theo bội số ${WALLET_WITHDRAWAL_STEP_VND} ₫.`);
  return vnd;
}
// The most a MetaMask wallet can sell: its balance less the gas reserve, rounded down to a step.
export function sellableVnd(balanceWei: bigint): number {
  const spare = balanceWei - WALLET_GAS_RESERVE_WEI;
  if (spare <= 0n) return 0;
  const step = BigInt(WALLET_WITHDRAWAL_STEP_VND);
  return Number(spare / WEI_PER_VND / step * step);
}
// Truncates: showing a balance higher than what can be spent would be worse than hiding a fraction of a dong.
export function formatVnd(wei: string | bigint): string {
  const amount = BigInt(wei);
  const negative = amount < 0n;
  const absolute = negative ? -amount : amount;
  const vnd = absolute / WEI_PER_VND;
  if (vnd === 0n && absolute > 0n) return `${negative ? "> -" : "< "}1 ₫`;
  return `${negative ? "-" : ""}${grouped(vnd)} ₫`;
}
export const formatEthAmount = (wei: string | bigint) => `${formatEther(wei)} ETH`;
