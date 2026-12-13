import type { OwnBloggerProfile } from '@/shared/api/types';
import { profileCompleteness } from './completeness';

const NOW = new Date('2026-12-13T09:00:00Z');

const base: OwnBloggerProfile = {
  id: 'p',
  displayName: 'Азиз',
  niche: 'IT',
  topics: [],
  city: null,
  about: null,
  hasVerifiedChannel: false,
  version: 1,
  availability: [],
  channels: [],
  primaryChannelChosen: false,
};

describe('заполненность профиля', () => {
  it('пустая анкета — 0%, первым советуем фото', () => {
    const { percent, items } = profileCompleteness(base, NOW);
    expect(percent).toBe(0);
    expect(items.find((item) => !item.done)?.key).toBe('avatar');
  });

  it('каждый пункт — равная доля; прошедшие даты и старые цифры не засчитываются', () => {
    const profile: OwnBloggerProfile = {
      ...base,
      avatarUrl: '/a.jpg',
      coverUrl: '/c.jpg',
      about: 'Обзоры гаджетов',
      topics: ['tech'],
      city: 'Ташкент',
      availability: [{ from: '2026-12-01', to: '2026-12-05' }],
      channels: [
        {
          id: 'c',
          platform: 'telegram',
          handle: 'aziz',
          url: 'https://t.me/aziz',
          adsAllowed: true,
          stats: { subscribers: 1000, averageViews: null, statsPeriodDays: null, statsPostsCount: null, statsUpdatedAt: '2026-10-01T00:00:00Z', statsLevel: 'declared' },
          ownership: { status: 'verified', code: 'PB-1', requestedAt: null, rejectReason: null },
          prices: [],
        },
      ],
    };
    const { percent, items } = profileCompleteness(profile, NOW);
    expect(items.filter((item) => !item.done).map((item) => item.key)).toEqual(['languages', 'price', 'dates', 'fresh']);
    expect(percent).toBe(64);
  });
});
