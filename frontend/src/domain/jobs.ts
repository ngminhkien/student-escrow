import type { DurationUnit, JobStatus, OfferStatus } from "./types";
import { formatVnd, WEI_PER_VND } from "./money";

// backend Application/Jobs/JobContracts.cs JobLimits. Prices are whole hundreds so the 1% fee is whole đồng.
export const JOB_PRICE_STEP_VND = 100;
export const JOB_MIN_PRICE_VND = 1_000;
export const JOB_MAX_PRICE_VND = 10_000_000;
export const JOB_MAX_DAYS = 90;
export const JOB_MAX_REVIEW_DAYS = 14;
export const JOB_MAX_MINUTES = 600;

export const JOB_STATUS_LABELS: Record<JobStatus, string> = { Open: "Đang nhận đề xuất", Assigned: "Đã chọn Seller", Closed: "Đã đóng", Expired: "Hết hạn", Hidden: "Admin đã ẩn" };
export const OFFER_STATUS_LABELS: Record<OfferStatus, string> = { Pending: "Đang chờ", Accepted: "Được chọn", Withdrawn: "Đã rút", Closed: "Không được chọn" };

export const durationText = (value: number, unit: DurationUnit) => `${value} ${unit === "minutes" ? "phút" : "ngày"}`;

// Whole đồng typed with or without thousands separators. Null when it is not a valid price.
export function parsePriceVnd(text: string): number | null {
  const digits = text.replace(/[.,\s₫]/g, "");
  if (!/^\d{1,9}$/.test(digits)) return null;
  const value = Number(digits);
  return value >= JOB_MIN_PRICE_VND && value <= JOB_MAX_PRICE_VND && value % JOB_PRICE_STEP_VND === 0 ? value : null;
}

export const formatPrice = (vnd: number) => formatVnd(BigInt(vnd) * WEI_PER_VND);
