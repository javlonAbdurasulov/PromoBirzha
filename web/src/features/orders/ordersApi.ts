import { api } from '@/shared/api/client';
import { required } from '@/shared/api/required';
import type { AdFormatCode, Order } from '@/shared/api/types';

export const orderKeys = {
  all: ['orders'] as const,
  list: ['orders', 'list'] as const,
  one: (id: string) => ['orders', id] as const,
};

const path = (orderId: string) => ({ params: { path: { orderId } } });

export interface NewOrder {
  requestId: string;
  channelId: string;
  format: AdFormatCode;
  publishOn: string;
  brief: string;
}

export const ordersApi = {
  list: async (): Promise<Order[]> => required((await api.GET('/api/orders')).data),

  get: async (orderId: string): Promise<Order> => required((await api.GET('/api/orders/{orderId}', path(orderId))).data),

  create: async (order: NewOrder): Promise<Order> => required((await api.POST('/api/orders', { body: order })).data),

  accept: async (orderId: string): Promise<Order> =>
    required((await api.POST('/api/orders/{orderId}/accept', path(orderId))).data),

  decline: async (orderId: string, reason: string): Promise<Order> =>
    required((await api.POST('/api/orders/{orderId}/decline', { ...path(orderId), body: { reason } })).data),

  cancel: async (orderId: string, reason: string | null): Promise<Order> =>
    required((await api.POST('/api/orders/{orderId}/cancel', { ...path(orderId), body: { reason } })).data),

  publish: async (orderId: string, url: string): Promise<Order> =>
    required((await api.POST('/api/orders/{orderId}/publish', { ...path(orderId), body: { url } })).data),

  confirm: async (orderId: string): Promise<Order> =>
    required((await api.POST('/api/orders/{orderId}/confirm', path(orderId))).data),
};
