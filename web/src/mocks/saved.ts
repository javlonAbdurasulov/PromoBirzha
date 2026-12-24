import { http, HttpResponse } from 'msw';
import type { components } from '@/shared/api/schema';
import { caller, problem, unauthorized } from './auth';
import { staticItems } from './catalog';
import { completedOrdersOf } from './payments';
import { allProfiles, ownBloggerOf } from './profiles';
import { trustFor } from './trust';

/** Заглушки «Моих блогеров» (ADR 0037): избранное в памяти, прошлые заказы — из заглушек заказов. */
type S = components['schemas'];

let saved: { userId: string; profileId: string; at: string }[] = [];

export function resetSavedMocks(): void {
  saved = [];
}

/** Для тестов и демо: эти блогеры уже в избранном. */
export function mockSaved(userId: string, ...profileIds: string[]): void {
  for (const profileId of profileIds) saved.push({ userId, profileId, at: new Date().toISOString() });
}

function row(profileId: string, userId: string): S['MyBloggerResponse'] | null {
  const orders = completedOrdersOf(userId).filter((order) => order.bloggerProfileId === profileId);
  const own = {
    savedAt: saved.find((s) => s.userId === userId && s.profileId === profileId)?.at ?? null,
    dealsTogether: orders.length,
    lastOrderId: orders[0]?.id ?? null,
    lastOrderOn: orders[0]?.publishOn ?? null,
  };
  const profile = allProfiles().find((p) => p.id === profileId);
  if (profile) {
    const channel = profile.channels.find((c) => c.prices.length > 0) ?? profile.channels[0];
    return {
      profileId,
      displayName: profile.displayName,
      niche: profile.niche,
      city: profile.city,
      avatarUrl: null,
      channel: channel
        ? {
            platform: channel.platform,
            handle: channel.handle,
            url: channel.url,
            subscribers: channel.stats.subscribers,
            averageViews: channel.stats.averageViews,
            statsPeriodDays: channel.stats.statsPeriodDays,
            statsLevel: channel.stats.statsLevel,
            ownershipVerified: channel.ownership.status === 'verified',
          }
        : null,
      price: channel?.prices[0] ?? null,
      nextFreeDate: channel?.availability?.[0]?.from ?? null,
      trust: trustFor(profileId),
      ...own,
    };
  }
  const item = staticItems('telegram', 'post').find((i) => i.profileId === profileId);
  if (!item) return null;
  return {
    profileId,
    displayName: item.displayName,
    niche: item.niche,
    city: item.city,
    avatarUrl: null,
    channel: item.channel,
    price: item.price,
    nextFreeDate: item.nextFreeDate,
    trust: item.trust,
    ...own,
  };
}

export const savedHandlers = [
  http.get('/api/my-bloggers', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const userId = who.user.me.id;
    const ids = new Set([...saved.filter((s) => s.userId === userId).map((s) => s.profileId), ...completedOrdersOf(userId).map((o) => o.bloggerProfileId)]);
    return HttpResponse.json([...ids].map((id) => row(id, userId)).filter((item) => item !== null));
  }),
  http.get('/api/my-bloggers/saved', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    return HttpResponse.json(saved.filter((s) => s.userId === who.user.me.id).map((s) => s.profileId));
  }),
  http.put('/api/my-bloggers/saved/:profileId', ({ request, params }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const profileId = String(params['profileId']);
    if (ownBloggerOf(who.user.me.id)?.id === profileId) return problem(409, 'saved.self', 'Это ваш собственный профиль.');
    if (!saved.some((s) => s.userId === who.user.me.id && s.profileId === profileId)) mockSaved(who.user.me.id, profileId);
    return new HttpResponse(null, { status: 204 });
  }),
  http.delete('/api/my-bloggers/saved/:profileId', ({ request, params }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    saved = saved.filter((s) => s.userId !== who.user.me.id || s.profileId !== params['profileId']);
    return new HttpResponse(null, { status: 204 });
  }),
];
