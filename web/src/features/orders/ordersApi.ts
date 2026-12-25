import { api } from '@/shared/api/client';
import { required } from '@/shared/api/required';
import type { components } from '@/shared/api/schema';
import type { AdFormatCode, AdReport, AdReportPeriod, DisputeDecision, MessagesPage, Order, OrderMessage, Review } from '@/shared/api/types';

type Schemas = components['schemas'];

export const orderKeys = {
  all: ['orders'] as const,
  list: ['orders', 'list'] as const,
  one: (id: string) => ['orders', id] as const,
  report: (id: string) => ['orders', id, 'report'] as const,
  messages: (id: string) => ['orders', id, 'messages'] as const,
};

export const disputeKeys = {
  all: ['disputes'] as const,
  one: (id: string) => ['disputes', id] as const,
};

const path = (orderId: string) => ({ params: { path: { orderId } } });

export interface NewOrder {
  requestId: string;
  channelId: string;
  format: AdFormatCode;
  publishOn: string;
  /** Что рекламируете, коротко: по этому блогер решает, подходит ли ему заявка. */
  topic: string;
  brief: string;
}

export const ordersApi = {
  list: async (): Promise<Order[]> => required((await api.GET('/api/orders')).data),

  get: async (orderId: string): Promise<Order> => required((await api.GET('/api/orders/{orderId}', path(orderId))).data),

  create: async (order: NewOrder): Promise<Order> => required((await api.POST('/api/orders', { body: order })).data),

  accept: async (orderId: string): Promise<Order> =>
    required((await api.POST('/api/orders/{orderId}/accept', path(orderId))).data),

  /** Оплатить заявку, которую блогер принял, когда на балансе не хватало денег. */
  pay: async (orderId: string): Promise<Order> => required((await api.POST('/api/orders/{orderId}/pay', path(orderId))).data),

  decline: async (orderId: string, reason: string): Promise<Order> =>
    required((await api.POST('/api/orders/{orderId}/decline', { ...path(orderId), body: { reason } })).data),

  cancel: async (orderId: string, reason: string | null): Promise<Order> =>
    required((await api.POST('/api/orders/{orderId}/cancel', { ...path(orderId), body: { reason } })).data),

  publish: async (orderId: string, url: string): Promise<Order> =>
    required((await api.POST('/api/orders/{orderId}/publish', { ...path(orderId), body: { url } })).data),

  confirm: async (orderId: string): Promise<Order> =>
    required((await api.POST('/api/orders/{orderId}/confirm', path(orderId))).data),

  dispute: async (orderId: string, reason: string): Promise<Order> =>
    required((await api.POST('/api/orders/{orderId}/dispute', { ...path(orderId), body: { reason } })).data),

  /** Предложить доп (ADR 0044): что ещё сделать и за сколько. Сумма — в сумах из поля. */
  offerAddon: async (orderId: string, addon: Schemas['OfferAddonRequest']): Promise<Order> =>
    required((await api.POST('/api/orders/{orderId}/addons', { ...path(orderId), body: addon })).data),

  answerAddon: async (orderId: string, addonId: string, action: 'accept' | 'decline' | 'withdraw'): Promise<Order> => {
    const params = { params: { path: { orderId, addonId } } };
    if (action === 'accept') return required((await api.POST('/api/orders/{orderId}/addons/{addonId}/accept', params)).data);
    if (action === 'decline') return required((await api.POST('/api/orders/{orderId}/addons/{addonId}/decline', params)).data);
    return required((await api.POST('/api/orders/{orderId}/addons/{addonId}/withdraw', params)).data);
  },

  review: async (orderId: string, rating: number, text: string | null): Promise<Review> =>
    required((await api.POST('/api/orders/{orderId}/review', { ...path(orderId), body: { rating, text } })).data),

  /** Отчёт по рекламе (ADR 0038): просмотры через 24 часа и 7 дней со слов блогера. */
  report: async (orderId: string): Promise<AdReport> => required((await api.GET('/api/orders/{orderId}/report', path(orderId))).data),

  submitReport: async (orderId: string, period: AdReportPeriod['period'], views: number, fileIds: string[]): Promise<AdReport> =>
    required((await api.PUT('/api/orders/{orderId}/report/{period}', { params: { path: { orderId, period } }, body: { views, fileIds } })).data),

  /** Последние 50 сообщений; before — id самого раннего из уже загруженных, чтобы получить более старые. */
  messages: async (orderId: string, before: string | null): Promise<MessagesPage> =>
    required(
      (await api.GET('/api/orders/{orderId}/messages', { params: { path: { orderId }, query: before ? { before } : {} } })).data,
    ),

  /** Текст можно не писать, если есть вложения (id проверенных файлов, до 5). */
  send: async (orderId: string, clientId: string, text: string, fileIds: string[] = []): Promise<OrderMessage> =>
    required(
      (
        await api.POST('/api/orders/{orderId}/messages', {
          ...path(orderId),
          body: { clientId, text: text || null, ...(fileIds.length > 0 && { fileIds }) },
        })
      ).data,
    ),

  markRead: async (orderId: string): Promise<void> => {
    await api.POST('/api/orders/{orderId}/messages/read', path(orderId));
  },
};

export const disputesApi = {
  list: async (): Promise<Order[]> => required((await api.GET('/api/admin/disputes')).data),

  get: async (orderId: string): Promise<Order> => required((await api.GET('/api/admin/disputes/{orderId}', path(orderId))).data),

  resolve: async (orderId: string, decision: DisputeDecision, comment: string): Promise<Order> =>
    required((await api.POST('/api/admin/disputes/{orderId}/resolve', { ...path(orderId), body: { decision, comment } })).data),
};
