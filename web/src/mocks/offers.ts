import { http, HttpResponse } from 'msw';
import type { components } from '@/shared/api/schema';
import { caller, json, problem, str, unauthorized } from './auth';
import { MOCK_BLOGGER_ID, MOCK_COMPANY_ID } from './payments';
import { allProfiles, DEMO_BLOGGER_ID, DEMO_COMPANY_ID } from './profiles';
import { trustFor } from './trust';

/** Заглушки предложений (ADR 0039): те же правила, что на сервере. Состояние в памяти. */
type S = components['schemas'];
type Side = 'company' | 'blogger';

interface Entry {
  body: S['OfferResponse'];
  companyUserId: string;
  bloggerUserId: string;
  requestId: string;
  messages: S['OfferMessageResponse'][];
  clientIds: string[];
  readAt: Record<Side, number>;
}

const DAY = 86_400_000;
let offers: Entry[] = [];
let counter = 0;
const newId = () => `0190f7a4-9999-7000-8000-${String(++counter).padStart(12, '0')}`;

export function resetOfferMocks(): void {
  offers = [];
  counter = 0;
}

/** Для тестов и демо: предложение от company@example.com для blogger@example.com. */
export function mockOffer(patch: Partial<S['OfferResponse']> = {}, daysAgo = 1): S['OfferResponse'] {
  const created = Date.now() - daysAgo * DAY;
  const blogger = allProfiles().find((p) => p.id === (patch.blogger?.profileId ?? DEMO_BLOGGER_ID));
  const body: S['OfferResponse'] = {
    id: newId(),
    viewerSide: 'company',
    state: 'sent',
    kind: 'ambassador',
    title: 'Лицо кофейни на полгода',
    text: 'Ищем блогера, который любит кофе и часто бывает в центре. Два поста и несколько сторис в месяц, кофе и десерты — за наш счёт.',
    budget: null,
    createdAt: new Date(created).toISOString(),
    respondBy: new Date(created + 14 * DAY).toISOString(),
    answeredAt: null,
    declineReason: null,
    company: { profileId: DEMO_COMPANY_ID, name: 'Kofe Lab', industry: 'Кофейни', city: 'Ташкент', logoUrl: null, phone: '+998901234567', trust: trustFor(DEMO_COMPANY_ID) },
    blogger: {
      profileId: blogger?.id ?? DEMO_BLOGGER_ID,
      displayName: blogger?.displayName ?? 'Дилноза Каримова',
      handle: blogger?.channels[0]?.handle ?? null,
      niche: blogger?.niche ?? 'Еда и рестораны',
      avatarUrl: null,
      phone: null,
    },
    unread: 0,
    isNew: false,
    pitchId: null,
    ...patch,
  };
  offers.push({ body, companyUserId: MOCK_COMPANY_ID, bloggerUserId: MOCK_BLOGGER_ID, requestId: body.id, messages: [], clientIds: [], readAt: { company: Date.now(), blogger: 0 } });
  return body;
}

/** Для тестов и демо: сообщение от одной из сторон. */
export function mockOfferMessage(offerId: string, side: Side, text: string): void {
  offers.find((o) => o.body.id === offerId)?.messages.push({ id: newId(), side, text, createdAt: new Date(Date.now() + ++counter).toISOString() });
}

/** Блогер ответил ценой (ADR 0041): разговор открывается, как после «Интересно». */
export function answerOfferMock(offerId: string): S['OfferResponse'] | null {
  const entry = offers.find((o) => o.body.id === offerId);
  if (!entry || !['sent', 'interested'].includes(view(entry, 'blogger').state)) return null;
  entry.body = { ...entry.body, state: 'interested' };
  return entry.body;
}

export function seedDemoOffers(): void {
  mockOffer({ budget: { amount: '1200000000', currency: 'UZS' } });
  const talk = mockOffer({ kind: 'videoIntegration', title: 'Рассказ о доставке в ролике про завтраки', state: 'interested', text: 'Полминуты в ролике о завтраках: как заказать и как быстро привозим. Сценарий на ваше усмотрение.' }, 5);
  mockOfferMessage(talk.id, 'company', 'Здравствуйте! Когда выходит следующий ролик?');
  mockOffer({ kind: 'banner', title: 'Ссылка на меню в описании канала', state: 'declined', text: 'На месяц, картинку и ссылку пришлём сами.', declineReason: 'В описании держу только свои проекты.' }, 20);
}

const sideOf = (entry: Entry, userId: string): Side | null => (entry.companyUserId === userId ? 'company' : entry.bloggerUserId === userId ? 'blogger' : null);

function view(entry: Entry, side: Side): S['OfferResponse'] {
  const { body } = entry;
  const talk = body.state === 'interested';
  const state = body.state === 'sent' && Date.parse(body.respondBy) <= Date.now() ? 'expired' : body.state;
  return {
    ...body,
    state,
    viewerSide: side,
    company: { ...body.company, phone: talk && side === 'blogger' ? body.company.phone : null },
    blogger: { ...body.blogger, phone: talk && side === 'company' ? body.blogger.phone : null },
    unread: entry.messages.filter((m) => m.side !== side && Date.parse(m.createdAt) > entry.readAt[side]).length,
    isNew: side === 'blogger' && state === 'sent' && entry.readAt.blogger === 0,
  };
}

const notFound = () => problem(404, 'offer.not_found', 'Предложение не найдено.');
const changed = () => problem(409, 'offer.changed', 'Предложение уже изменилось — на странице показано, что с ним сейчас.');
const hidden = (entry: Entry, side: Side) => side === 'blogger' && entry.body.state === 'withdrawn';

function find(request: Request, id: unknown): { error: Response } | { entry: Entry; side: Side } {
  const who = caller(request);
  if (!who) return { error: unauthorized() };
  const entry = offers.find((o) => o.body.id === id);
  const side = entry ? sideOf(entry, who.user.me.id) : null;
  return entry && side && !hidden(entry, side) ? { entry, side } : { error: notFound() };
}

/** Действие одной из сторон: из какого состояния в какое. */
const action = (name: string, by: Side | 'any', from: S['OfferState'], to: S['OfferState']) =>
  http.post(`/api/offers/:id/${name}`, async ({ request, params }) => {
    const found = find(request, params['id']);
    if ('error' in found) return found.error;
    const { entry, side } = found;
    if (by !== 'any' && side !== by) return new HttpResponse(null, { status: 403 });
    if (view(entry, side).state !== from) return changed();
    const reason = name === 'decline' ? str((await json(request))['reason']) || null : entry.body.declineReason;
    entry.body = { ...entry.body, state: to, declineReason: reason };
    return HttpResponse.json(view(entry, side));
  });

export const offerHandlers = [
  http.get('/api/offers', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    return HttpResponse.json(
      offers.flatMap((entry) => {
        const side = sideOf(entry, who.user.me.id);
        return side && !hidden(entry, side) ? [view(entry, side)] : [];
      }),
    );
  }),
  http.post('/api/offers', async ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const body = (await json(request)) as unknown as S['CreateOfferRequest'];
    if (offers.some((o) => o.companyUserId === who.user.me.id && o.body.blogger.profileId === body.bloggerProfileId && Date.parse(o.body.createdAt) > Date.now() - 30 * DAY)) {
      return problem(409, 'offer.too_soon', 'Этому блогеру вы уже писали. Новое предложение можно отправить через 30 дней после прошлого.');
    }
    const profile = allProfiles().find((p) => p.id === body.bloggerProfileId);
    if (!profile) return problem(404, 'profile.not_found', 'Профиль не найден.');
    const offer = mockOffer({ kind: body.kind, title: body.title ?? '', text: body.text ?? '', budget: body.budget ?? null }, 0);
    return HttpResponse.json(offer, { status: 201 });
  }),
  http.get('/api/offers/:id', ({ request, params }) => {
    const found = find(request, params['id']);
    return 'error' in found ? found.error : HttpResponse.json(view(found.entry, found.side));
  }),
  action('interested', 'blogger', 'sent', 'interested'),
  action('decline', 'blogger', 'sent', 'declined'),
  action('withdraw', 'company', 'sent', 'withdrawn'),
  action('close', 'any', 'interested', 'closed'),
  http.get('/api/offers/:id/messages', ({ request, params }) => {
    const found = find(request, params['id']);
    return 'error' in found ? found.error : HttpResponse.json(found.entry.messages);
  }),
  http.post('/api/offers/:id/messages', async ({ request, params }) => {
    const found = find(request, params['id']);
    if ('error' in found) return found.error;
    const { entry, side } = found;
    if (entry.body.state !== 'interested') return problem(409, 'offer.chat_closed', 'Писать можно, когда блогер ответил «Интересно» и разговор не завершён.');
    const body = await json(request);
    const clientId = str(body['clientId']);
    const known = entry.clientIds.indexOf(clientId);
    if (known === -1) {
      mockOfferMessage(entry.body.id, side, str(body['text']).trim());
      entry.clientIds.push(clientId);
    }
    return HttpResponse.json(entry.messages.at(-1));
  }),
  http.post('/api/offers/:id/read', ({ request, params }) => {
    const found = find(request, params['id']);
    if ('error' in found) return found.error;
    found.entry.readAt[found.side] = Date.now() + 1_000;
    return new HttpResponse(null, { status: 204 });
  }),
];
