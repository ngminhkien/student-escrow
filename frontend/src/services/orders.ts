import { api, downloadFile } from "../infrastructure/http/client";
import type { Amendment, ContractView, Preview, DisputeDossier, DisputeCase, DisputeReason, EvidenceRequest, Addendum, ProposeAddendumRequest, Arbiter, ChainEvent, ChatMessage, ChatPage, ChatUnread, CreateOrderRequest, OrderAction, OrderFile, OrderView, PartyLookup, StandardTerms } from "../domain/types";

const segment = (id: string) => encodeURIComponent(id);
const offset = (skip: number) => Math.max(0, Math.floor(Number.isFinite(skip) ? skip : 0));
export const listOrders = (token: string, skip = 0, signal?: AbortSignal): Promise<OrderView[]> => api(`/orders?skip=${offset(skip)}`, token, "GET", undefined, signal);
export const getOrder = (token: string, id: string, signal?: AbortSignal): Promise<OrderView> => api(`/orders/${segment(id)}`, token, "GET", undefined, signal);
export const createOrder = (token: string, input: CreateOrderRequest, signal?: AbortSignal): Promise<OrderView> => api("/orders", token, "POST", input, signal);
export const runOrderAction = (token: string, id: string, action: OrderAction, options: { sellerShareBps?: number; acceptedTermsVersion?: string } = {}, signal?: AbortSignal): Promise<{ transactionHash: string }> => api(`/orders/${segment(id)}/actions`, token, "POST", { action, ...options }, signal);
export const getStandardTerms = (token: string, version?: string, signal?: AbortSignal): Promise<StandardTerms> => api(`/orders/terms${version ? `?version=${encodeURIComponent(version)}` : ""}`, token, "GET", undefined, signal);
export const listArbiters = (token: string, signal?: AbortSignal): Promise<Arbiter[]> => api("/orders/arbiters", token, "GET", undefined, signal);
export const findParty = (token: string, email: string, signal?: AbortSignal): Promise<PartyLookup> => api("/orders/party-lookup", token, "POST", { email }, signal);
export const getOrderEvents = (token: string, id: string, skip = 0, signal?: AbortSignal): Promise<ChainEvent[]> => api(`/orders/${segment(id)}/events?skip=${offset(skip)}`, token, "GET", undefined, signal);
export const uploadOrderFile = (token: string, id: string, data: FormData, signal?: AbortSignal): Promise<OrderFile> => api(`/orders/${segment(id)}/files`, token, "POST", data, signal);
export const downloadOrderFile = (token: string, id: string, fileId: string, signal?: AbortSignal): Promise<Uint8Array<ArrayBuffer>> => downloadFile(`/orders/${segment(id)}/files/${segment(fileId)}`, token, signal);
export function getChat(token: string, id: string, cursor: { afterSeq?: number; beforeSeq?: number } = {}, signal?: AbortSignal): Promise<ChatPage> {
  const query = new URLSearchParams();
  if (cursor.afterSeq !== undefined) query.set("afterSeq", String(cursor.afterSeq));
  if (cursor.beforeSeq !== undefined) query.set("beforeSeq", String(cursor.beforeSeq));
  const search = query.toString();
  return api(`/orders/${segment(id)}/chat${search ? `?${search}` : ""}`, token, "GET", undefined, signal);
}
export const sendChatMessage = (token: string, id: string, input: { text?: string; fileId?: string }, signal?: AbortSignal): Promise<ChatMessage> => api(`/orders/${segment(id)}/chat`, token, "POST", input, signal);
export const proposeAddendum = (token: string, id: string, input: ProposeAddendumRequest): Promise<Addendum> => api(`/orders/${segment(id)}/addenda`, token, "POST", input);
export const decideAddendum = (token: string, id: string, addendumId: string, accept: boolean): Promise<Addendum> => api(`/orders/${segment(id)}/addenda/${segment(addendumId)}/decision`, token, "POST", { accept });
export const proposeAmendment = (token: string, id: string, input: { title: string; content: string }): Promise<Amendment> => api(`/orders/${segment(id)}/amendments`, token, "POST", input);
export const decideAmendment = (token: string, id: string, amendmentId: string, accept: boolean): Promise<Amendment> => api(`/orders/${segment(id)}/amendments/${segment(amendmentId)}/decision`, token, "POST", { accept });
export const submitPreview = (token: string, id: string, input: { fileId: string; note?: string }): Promise<Preview> => api(`/orders/${segment(id)}/previews`, token, "POST", input);
export const decidePreview = (token: string, id: string, previewId: string, input: { approve: boolean; note?: string }): Promise<Preview> => api(`/orders/${segment(id)}/previews/${segment(previewId)}/decision`, token, "POST", input);
export const startWarranty = (token: string, id: string): Promise<OrderFile> => api(`/orders/${segment(id)}/warranty/start`, token, "POST");
export const getContract = (token: string, id: string, signal?: AbortSignal): Promise<ContractView> => api(`/orders/${segment(id)}/contract`, token, "GET", undefined, signal);
export const openDispute = (token: string, id: string, input: { reason: DisputeReason; detail: string }): Promise<DisputeCase> => api(`/orders/${segment(id)}/dispute`, token, "POST", input);
export const requestEvidence = (token: string, id: string, input: EvidenceRequest): Promise<ChatMessage> => api(`/orders/${segment(id)}/evidence-requests`, token, "POST", input);
export const recordRuling = (token: string, id: string, input: { sellerShareBps: number; text: string }): Promise<DisputeCase> => api(`/orders/${segment(id)}/ruling`, token, "POST", input);
export const getDisputeDossier = (token: string, id: string, signal?: AbortSignal): Promise<DisputeDossier> => api(`/orders/${segment(id)}/dispute-dossier`, token, "GET", undefined, signal);
export const markChatRead = (token: string, id: string, seq: number, signal?: AbortSignal): Promise<void> => api(`/orders/${segment(id)}/chat/read`, token, "POST", { seq }, signal);
export const getChatUnread = (token: string, signal?: AbortSignal): Promise<ChatUnread[]> => api("/orders/chat/unread", token, "GET", undefined, signal);
