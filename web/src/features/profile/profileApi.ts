import { api } from '@/shared/api/client';
import { ApiError } from '@/shared/api/problem';
import { required } from '@/shared/api/required';
import type { components } from '@/shared/api/schema';
import type {
  CompanyProfile,
  Market,
  OwnBloggerProfile,
  OwnChannel,
  PendingOwnership,
  PriceItem,
  PublicBloggerProfile,
  SaveChannel,
} from '@/shared/api/types';

type Schemas = components['schemas'];

/** 404 «профиль ещё не заполнен» — не ошибка, а состояние: показываем форму создания. */
async function orNull<T>(load: () => Promise<T>): Promise<T | null> {
  try {
    return await load();
  } catch (error) {
    if (error instanceof ApiError && error.status === 404) return null;
    throw error;
  }
}

const path = (channelId: string) => ({ params: { path: { channelId } } });

export const profileKeys = {
  market: ['market'] as const,
  blogger: ['blogger', 'profile'] as const,
  company: ['company', 'profile'] as const,
  publicBlogger: (id: string) => ['bloggers', id] as const,
  moderation: ['moderation', 'ownership'] as const,
};

export const profileApi = {
  market: async (): Promise<Market> => required((await api.GET('/api/market')).data),

  ownBlogger: (): Promise<OwnBloggerProfile | null> =>
    orNull(async () => required((await api.GET('/api/blogger/profile')).data)),

  saveBlogger: async (body: Schemas['SaveBloggerProfileRequest']): Promise<OwnBloggerProfile> =>
    required((await api.PUT('/api/blogger/profile', { body })).data),

  addChannel: async (body: SaveChannel): Promise<OwnChannel> => required((await api.POST('/api/blogger/channels', { body })).data),

  updateChannel: async (channelId: string, body: SaveChannel): Promise<OwnChannel> =>
    required((await api.PUT('/api/blogger/channels/{channelId}', { ...path(channelId), body })).data),

  removeChannel: async (channelId: string): Promise<void> => {
    await api.DELETE('/api/blogger/channels/{channelId}', path(channelId));
  },

  replacePrices: async (channelId: string, prices: PriceItem[]): Promise<OwnChannel> =>
    required((await api.PUT('/api/blogger/channels/{channelId}/prices', { ...path(channelId), body: { prices } })).data),

  requestOwnershipCheck: async (channelId: string): Promise<OwnChannel> =>
    required((await api.POST('/api/blogger/channels/{channelId}/ownership-check', path(channelId))).data),

  replaceAvailability: async (body: Schemas['ReplaceAvailabilityRequest']): Promise<OwnBloggerProfile> =>
    required((await api.PUT('/api/blogger/availability', { body })).data),

  publicBlogger: async (profileId: string): Promise<PublicBloggerProfile> =>
    required((await api.GET('/api/bloggers/{profileId}', { params: { path: { profileId } } })).data),

  ownCompany: (): Promise<CompanyProfile | null> => orNull(async () => required((await api.GET('/api/company/profile')).data)),

  saveCompany: async (body: Schemas['SaveCompanyProfileRequest']): Promise<CompanyProfile> =>
    required((await api.PUT('/api/company/profile', { body })).data),

  pendingOwnership: async (): Promise<PendingOwnership[]> => required((await api.GET('/api/moderation/ownership')).data),

  approveOwnership: async (channelId: string): Promise<void> => {
    await api.POST('/api/moderation/ownership/{channelId}/approve', path(channelId));
  },

  rejectOwnership: async (channelId: string, reason: string): Promise<void> => {
    await api.POST('/api/moderation/ownership/{channelId}/reject', { ...path(channelId), body: { reason } });
  },
};
