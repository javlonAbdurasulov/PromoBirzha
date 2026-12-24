import type { QueryClient } from '@tanstack/react-query';
import { api } from '@/shared/api/client';
import { required } from '@/shared/api/required';
import type { CreateOffer, Offer, OfferMessage } from '@/shared/api/types';

export const offerKeys = {
  all: ['offers'] as const,
  list: ['offers', 'list'] as const,
  one: (id: string) => ['offers', 'one', id] as const,
  messages: (id: string) => ['offers', 'messages', id] as const,
};

const path = (offerId: string) => ({ params: { path: { offerId } } });

export const offersApi = {
  list: async (): Promise<Offer[]> => required((await api.GET('/api/offers')).data),
  get: async (offerId: string): Promise<Offer> => required((await api.GET('/api/offers/{offerId}', path(offerId))).data),
  create: async (body: CreateOffer): Promise<Offer> => required((await api.POST('/api/offers', { body })).data),
  interested: async (offerId: string): Promise<Offer> => required((await api.POST('/api/offers/{offerId}/interested', path(offerId))).data),
  decline: async (offerId: string, reason: string | null): Promise<Offer> =>
    required((await api.POST('/api/offers/{offerId}/decline', { ...path(offerId), body: { reason } })).data),
  withdraw: async (offerId: string): Promise<Offer> => required((await api.POST('/api/offers/{offerId}/withdraw', path(offerId))).data),
  close: async (offerId: string): Promise<Offer> => required((await api.POST('/api/offers/{offerId}/close', path(offerId))).data),
  messages: async (offerId: string): Promise<OfferMessage[]> => required((await api.GET('/api/offers/{offerId}/messages', path(offerId))).data),
  send: async (offerId: string, clientId: string, text: string): Promise<OfferMessage> =>
    required((await api.POST('/api/offers/{offerId}/messages', { ...path(offerId), body: { clientId, text } })).data),
  markRead: async (offerId: string): Promise<void> => {
    await api.POST('/api/offers/{offerId}/read', path(offerId));
  },
};

/** Предложение изменилось: свежий ответ — в страницу, список перечитать. */
export function storeOffer(queryClient: QueryClient, offer: Offer): void {
  queryClient.setQueryData(offerKeys.one(offer.id), offer);
  void queryClient.invalidateQueries({ queryKey: offerKeys.list });
}
