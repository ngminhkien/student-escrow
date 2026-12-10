import { api } from "../infrastructure/http/client";

// GĐ 13. backend Application/Ai/AiContracts.cs. The server strips personal data before anything reaches the AI provider.
export type AiStatus = { enabled: boolean; provider: string };
export type CriteriaSuggestion = { criteria: string[]; notice: string };
export type DisputeSummary = { summary: string; buyerPoints: string[]; sellerPoints: string[]; criteriaCheck: string[]; openQuestions: string[]; notice: string; generatedAt: string };
export type ModerationResult = { checked: number; flags: { jobId: string; title: string; flagged: boolean; category: string; reason: string }[]; notice: string };

export const getAiStatus = (token: string, signal?: AbortSignal): Promise<AiStatus> => api("/ai/status", token, "GET", undefined, signal);
export const suggestCriteria = (token: string, input: { title: string; description?: string; productType?: string; category?: string }): Promise<CriteriaSuggestion> =>
  api("/ai/criteria", token, "POST", input);
export const summarizeDispute = (token: string, id: string, refresh = false): Promise<DisputeSummary> =>
  api(`/ai/orders/${encodeURIComponent(id)}/dispute-summary${refresh ? "?refresh=true" : ""}`, token, "POST");
export const moderateJobs = (token: string): Promise<ModerationResult> => api("/ai/moderation/jobs", token, "POST");
export const hideJob = (token: string, id: string): Promise<void> => api(`/ai/moderation/jobs/${encodeURIComponent(id)}/hide`, token, "POST");
