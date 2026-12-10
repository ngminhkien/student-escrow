import { api } from "../infrastructure/http/client";
import type { CreateJobRequest, JobOffer, JobPost, SellerProfile } from "../domain/types";

export type JobQuery = { q?: string; productType?: string; maxBudgetVnd?: number | null; skip?: number };
const query = (input: JobQuery) => {
  const params = new URLSearchParams();
  if (input.q?.trim()) params.set("q", input.q.trim());
  if (input.productType) params.set("productType", input.productType);
  if (input.maxBudgetVnd) params.set("maxBudgetVnd", String(input.maxBudgetVnd));
  if (input.skip) params.set("skip", String(input.skip));
  const text = params.toString();
  return text ? "?" + text : "";
};

export const searchJobs = (token: string, input: JobQuery, signal?: AbortSignal): Promise<JobPost[]> => api("/jobs" + query(input), token, "GET", undefined, signal);
export const myJobs = (token: string, signal?: AbortSignal): Promise<JobPost[]> => api("/jobs/mine", token, "GET", undefined, signal);
export const myOffers = (token: string, signal?: AbortSignal): Promise<JobOffer[]> => api("/jobs/offers", token, "GET", undefined, signal);
export const getJob = (token: string, id: string, signal?: AbortSignal): Promise<JobPost> => api(`/jobs/${id}`, token, "GET", undefined, signal);
export const createJob = (token: string, input: CreateJobRequest): Promise<JobPost> => api("/jobs", token, "POST", input);
export const closeJob = (token: string, id: string): Promise<JobPost> => api(`/jobs/${id}/close`, token, "POST");
export const submitOffer = (token: string, id: string, input: { priceVnd: number; duration: number; message: string }): Promise<JobPost> =>
  api(`/jobs/${id}/offer`, token, "PUT", input);
export const withdrawOffer = (token: string, id: string): Promise<JobPost> => api(`/jobs/${id}/offer/withdraw`, token, "POST");
// The figures the Buyer saw; the server refuses if the Seller changed the offer meanwhile.
export const acceptOffer = (token: string, id: string, offerId: string, input: { acceptedTermsVersion: string; priceVnd: number; duration: number }): Promise<JobPost> =>
  api(`/jobs/${id}/offers/${offerId}/accept`, token, "POST", input);
export const jobSettings = (token: string, signal?: AbortSignal): Promise<{ allowMinutes: boolean; openMinutes: number }> => api("/jobs/settings", token, "GET", undefined, signal);
export const getSellerProfile = (token: string, id: string, offerId: string, signal?: AbortSignal): Promise<SellerProfile> =>
  api(`/jobs/${encodeURIComponent(id)}/offers/${encodeURIComponent(offerId)}/seller`, token, "GET", undefined, signal);
