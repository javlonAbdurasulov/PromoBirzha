import { api } from '@/shared/api/client';
import { required } from '@/shared/api/required';
import type { MoneyAmount, MyPrice, PersonalPrice, PriceInfo, PublicChannel, SetPersonalPrice } from '@/shared/api/types';

export const personalPriceKeys = {
  given: ['personal-prices'] as const,
  mine: (profileId: string) => ['my-prices', profileId] as const,
};

export const personalPricesApi = {
  /** Блогер: цены, которые он дал своим заказчикам. */
  given: async (): Promise<PersonalPrice[]> => required((await api.GET('/api/blogger/personal-prices')).data),
  set: async (body: SetPersonalPrice): Promise<PersonalPrice> => required((await api.PUT('/api/blogger/personal-prices', { body })).data),
  remove: async (priceId: string): Promise<void> => {
    await api.DELETE('/api/blogger/personal-prices/{priceId}', { params: { path: { priceId } } });
  },
  /** Заказчик: цены этого блогера именно для него. */
  mine: async (profileId: string): Promise<MyPrice[]> => required((await api.GET('/api/my-prices/{profileId}', { params: { path: { profileId } } })).data),
};

/** Цена формата для смотрящего; usual — цена в прайсе, если ему блогер продаёт дешевле. */
export type ShownPrice = PriceInfo & { usual?: MoneyAmount };
export type ShownChannel = Omit<PublicChannel, 'prices'> & { prices: ShownPrice[] };

/** Подставляет персональные цены в прайс. Наличной части в них нет: всё через сайт. */
export const withMyPrices = (channels: readonly PublicChannel[], mine: readonly MyPrice[]): ShownChannel[] =>
  channels.map((channel) => ({
    ...channel,
    prices: channel.prices.map((price) => {
      const own = mine.find((item) => item.channelId === channel.id && item.format === price.format);
      return own ? { ...price, price: own.price, online: own.price, cash: null, usual: price.price } : price;
    }),
  }));
