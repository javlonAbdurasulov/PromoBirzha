import { http, HttpResponse } from 'msw';
import type { components } from '@/shared/api/schema';
import { problem } from './auth';
import { staticItems } from './catalog';
import { type allProfiles, ownBloggerFor } from './profiles';

/** Заглушка статистики (ADR 0028): подборки главной из статичных блогеров каталога, кабинет — для демо-блогера. */
type S = components['schemas'];

const DAY = 86_400_000;

function highlights(): S['BloggerHighlightResponse'][] {
  return staticItems('telegram', 'post').map((item) => ({
    profileId: item.profileId,
    handle: item.channel.handle,
    platform: item.channel.platform,
    subscribers: item.channel.subscribers,
    topics: item.topics,
    city: item.city,
    avatarUrl: item.avatarUrl ?? null,
  }));
}

export function homeStats(): S['HomeStatsResponse'] {
  const all = highlights();
  const leaders = all.slice(0, 6).map((blogger, i) => ({ blogger, deals: 9 - i }));
  return {
    calculatedAt: new Date().toISOString(),
    counters: { bloggers: 128, completedDeals: 342, earnedOnline: { amount: '41250000000', currency: 'UZS' } },
    leadersPeriodDays: 30,
    leaders: leaders.slice(0, 4),
    topicLeaders: [
      { topic: 'tech', leaders: leaders.filter((l) => l.blogger.topics.includes('tech')) },
      { topic: 'beauty', leaders: leaders.filter((l) => l.blogger.topics.includes('beauty')) },
    ].filter((group) => group.leaders.length > 0) as S['TopicLeadersResponse'][],
    responsePeriodDays: 90,
    fastResponders: all.slice(3, 7).map((blogger, i) => ({ blogger, medianMinutes: 12 + i * 25, answered: 4 + i })),
    newcomersPeriodDays: 30,
    newcomers: all.slice(6, 10).map((blogger, i) => ({ blogger, joinedOn: new Date(Date.now() - (i + 1) * 2 * DAY).toISOString().slice(0, 10) })),
    popularPeriodDays: 7,
    popularTopics: [
      { topic: 'food', searches: 41 },
      { topic: 'beauty', searches: 33 },
      { topic: 'auto', searches: 20 },
    ],
  };
}

function insightsFor(profile: ReturnType<typeof allProfiles>[number]): S['BloggerInsightsResponse'] {
  const channel = profile.channels.find((c) => c.prices.length > 0);
  const price = channel?.prices[0];
  return {
    periodDays: 7,
    countersAvailable: true,
    profileVisitors: 34,
    searchImpressions: 210,
    place: channel && price
      ? { platform: channel.platform, format: price.format, place: 12, total: 128, topic: profile.topics[0] ?? null, topicPlace: profile.topics[0] ? 3 : null, topicTotal: profile.topics[0] ? 21 : null }
      : null,
    badges: [
      { code: 'firstDeal', earned: true, progress: 1, goal: 1 },
      { code: 'tenDeals', earned: false, progress: 4, goal: 10 },
      { code: 'fiftyDeals', earned: false, progress: 4, goal: 50 },
      { code: 'reliable', earned: false, progress: 4, goal: 5 },
      { code: 'fastResponder', earned: true, progress: 3, goal: 3 },
      { code: 'verifiedAccount', earned: profile.channels.some((c) => c.ownership.status === 'verified'), progress: null, goal: null },
    ],
    level: { code: 'experienced', completedDeals: 4, rating: 4.8, reviews: 3, next: 'pro', dealsToNext: 11, ratingForNext: 4.5, reviewsForNext: 5 },
    priceHints: channel && price
      ? [{ channelId: channel.id, format: price.format, from: { amount: '80000000', currency: 'UZS' }, to: { amount: '150000000', currency: 'UZS' }, bloggers: 12, subscribersFrom: 24_000, subscribersTo: 96_000 }]
      : [],
  };
}

export const statsHandlers = [
  http.get('/api/stats/home', () => HttpResponse.json(homeStats())),
  http.post('/api/bloggers/:profileId/views', () => new HttpResponse(null, { status: 204 })),
  http.get('/api/blogger/insights', ({ request }) => {
    const own = ownBloggerFor(request);
    if ('error' in own) return own.error;
    return own.profile ? HttpResponse.json(insightsFor(own.profile)) : problem(404, 'profile.not_found', 'Профиль ещё не заполнен.');
  }),
];
