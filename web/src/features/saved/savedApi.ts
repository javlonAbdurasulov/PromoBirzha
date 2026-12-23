import { api } from '@/shared/api/client';
import { required } from '@/shared/api/required';
import type { MyBlogger } from '@/shared/api/types';

export const savedKeys = {
  all: ['my-bloggers'] as const,
  list: ['my-bloggers', 'list'] as const,
  ids: ['my-bloggers', 'ids'] as const,
};

const path = (profileId: string) => ({ params: { path: { profileId } } });

export const savedApi = {
  list: async (): Promise<MyBlogger[]> => required((await api.GET('/api/my-bloggers')).data),
  ids: async (): Promise<string[]> => required((await api.GET('/api/my-bloggers/saved')).data),
  save: async (profileId: string): Promise<void> => {
    await api.PUT('/api/my-bloggers/saved/{profileId}', path(profileId));
  },
  remove: async (profileId: string): Promise<void> => {
    await api.DELETE('/api/my-bloggers/saved/{profileId}', path(profileId));
  },
};

/** Профиль блогера с открытой заявкой по прошлому заказу: тема и задача уже вписаны, день и цена — сегодняшние. */
export const repeatLink = (profileId: string, orderId: string) => `/bloggers/${profileId}?tab=prices&repeat=${orderId}`;
