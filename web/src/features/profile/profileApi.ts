import { api } from '@/shared/api/client';
import { ApiError } from '@/shared/api/problem';
import { required } from '@/shared/api/required';
import type { components } from '@/shared/api/schema';
import type {
  CompanyProfile,
  Market,
  OwnBloggerProfile,
  OwnChannel,
  ApproveStatsReview,
  AudienceInfo,
  PendingOwnership,
  PendingStatsReview,
  PriceItem,
  PublicBloggerProfile,
  PublicCompanyProfile,
  SaveChannel,
  StatsReview,
  SubmitStatsReview,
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
  publicCompany: (id: string) => ['companies', id] as const,
  moderation: ['moderation', 'ownership'] as const,
  statsModeration: ['moderation', 'stats-reviews'] as const,
};

const review = (reviewId: string) => ({ params: { path: { reviewId } } });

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

  setPrimaryChannel: async (channelId: string): Promise<OwnBloggerProfile> =>
    required((await api.PUT('/api/blogger/profile/primary-channel', { body: { channelId } })).data),

  replacePrices: async (channelId: string, prices: PriceItem[]): Promise<OwnChannel> =>
    required((await api.PUT('/api/blogger/channels/{channelId}/prices', { ...path(channelId), body: { prices } })).data),

  /** Цифры прежние — сдвинуть только дату «цифры на …». */
  confirmStatsActual: async (channelId: string): Promise<OwnChannel> =>
    required((await api.POST('/api/blogger/channels/{channelId}/stats-actual', path(channelId))).data),

  requestOwnershipCheck: async (channelId: string): Promise<OwnChannel> =>
    required((await api.POST('/api/blogger/channels/{channelId}/ownership-check', path(channelId))).data),

  replaceAvailability: async (body: Schemas['ReplaceAvailabilityRequest']): Promise<OwnBloggerProfile> =>
    required((await api.PUT('/api/blogger/availability', { body })).data),

  /** «Реклам в день» на выбранные дни для формата площадки; dailyLimit = null — как в прайсе. */
  setDayLimit: async (body: Schemas['SetDayLimitRequest']): Promise<OwnBloggerProfile> =>
    required((await api.PUT('/api/blogger/day-limits', { body })).data),

  /** Фото профиля и обложка: id проверенного файла или null — убрать. */
  setAvatar: async (fileId: string | null): Promise<OwnBloggerProfile> =>
    required((await api.PUT('/api/blogger/profile/avatar', { body: { fileId } })).data),

  setCover: async (fileId: string | null): Promise<OwnBloggerProfile> =>
    required((await api.PUT('/api/blogger/profile/cover', { body: { fileId } })).data),

  /** Галерея целиком, в порядке показа (ADR 0030). */
  setGallery: async (fileIds: string[]): Promise<OwnBloggerProfile> =>
    required((await api.PUT('/api/blogger/profile/gallery', { body: { fileIds } })).data),

  setIntroVideo: async (fileId: string | null): Promise<OwnBloggerProfile> =>
    required((await api.PUT('/api/blogger/profile/intro-video', { body: { fileId } })).data),

  /** Аудитория со слов блогера; null — убрать. */
  setAudience: async (channelId: string, audience: AudienceInfo | null): Promise<OwnChannel> =>
    required((await api.PUT('/api/blogger/channels/{channelId}/audience', { ...path(channelId), body: { audience } })).data),

  submitStatsReview: async (channelId: string, body: SubmitStatsReview): Promise<StatsReview> =>
    required((await api.POST('/api/blogger/channels/{channelId}/stats-reviews', { ...path(channelId), body })).data),

  publicBlogger: async (profileId: string): Promise<PublicBloggerProfile> =>
    required((await api.GET('/api/bloggers/{profileId}', { params: { path: { profileId } } })).data),

  /** Страница компании для блогеров — только для вошедших (ADR 0035). */
  publicCompany: async (profileId: string): Promise<PublicCompanyProfile> =>
    required((await api.GET('/api/companies/{profileId}', { params: { path: { profileId } } })).data),

  ownCompany: (): Promise<CompanyProfile | null> => orNull(async () => required((await api.GET('/api/company/profile')).data)),

  saveCompany: async (body: Schemas['SaveCompanyProfileRequest']): Promise<CompanyProfile> =>
    required((await api.PUT('/api/company/profile', { body })).data),

  saveRequisites: async (body: Schemas['SaveCompanyRequisitesRequest']): Promise<CompanyProfile> =>
    required((await api.PUT('/api/company/requisites', { body })).data),

  setLogo: async (fileId: string | null): Promise<CompanyProfile> =>
    required((await api.PUT('/api/company/profile/logo', { body: { fileId } })).data),

  pendingOwnership: async (): Promise<PendingOwnership[]> => required((await api.GET('/api/moderation/ownership')).data),

  approveOwnership: async (channelId: string): Promise<void> => {
    await api.POST('/api/moderation/ownership/{channelId}/approve', path(channelId));
  },

  rejectOwnership: async (channelId: string, reason: string): Promise<void> => {
    await api.POST('/api/moderation/ownership/{channelId}/reject', { ...path(channelId), body: { reason } });
  },

  pendingStatsReviews: async (): Promise<PendingStatsReview[]> => required((await api.GET('/api/moderation/stats-reviews')).data),

  approveStatsReview: async (reviewId: string, body: ApproveStatsReview): Promise<void> => {
    await api.POST('/api/moderation/stats-reviews/{reviewId}/approve', { ...review(reviewId), body });
  },

  rejectStatsReview: async (reviewId: string, reason: string): Promise<void> => {
    await api.POST('/api/moderation/stats-reviews/{reviewId}/reject', { ...review(reviewId), body: { reason } });
  },
};
