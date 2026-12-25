import { http, HttpResponse } from 'msw';
import type { components } from '@/shared/api/schema';
import { addDays, expandRanges } from '@/features/profile/calendar';
import { todayInTashkent } from '@/shared/lib/date';
import { caller, json, problem, str, unauthorized } from './auth';
import { MOCK_BLOGGER_ID, MOCK_COMPANY_ID, placePitchOrder } from './payments';
import { allProfiles, DEMO_BLOGGER_ID, DEMO_COMPANY_ID, ownBloggerOf } from './profiles';
import { answerOfferMock } from './offers';
import { trustFor } from './trust';

/** Заглушки предложений блогеров (ADR 0040): те же правила торга, что на сервере. Состояние в памяти. */
type S = components['schemas'];
type Pitch = S['PitchResponse'];
type Side = 'company' | 'blogger';

const DAY = 86_400_000;
let pitches: { body: Pitch; namedBy: Side; requestId: string }[] = [];
let counter = 0;
const newId = () => `0190f7a4-aaaa-7000-8000-${String(++counter).padStart(12, '0')}`;

export function resetPitchMocks(): void {
  pitches = [];
  counter = 0;
}

/** Для тестов и демо: blogger@example.com предлагает рекламу company@example.com. */
export function mockPitch(patch: Partial<Pitch> = {}): Pitch {
  const profile = ownBloggerOf(MOCK_BLOGGER_ID) ?? allProfiles().find((p) => p.id === DEMO_BLOGGER_ID);
  const channel = profile?.channels.find((c) => c.platform === 'telegram');
  const createdAt = new Date(Date.now() - DAY).toISOString();
  const price = patch.price ?? { amount: '150000000', currency: 'UZS' };
  const publishOn = patch.publishOn !== undefined ? patch.publishOn : ([...expandRanges(channel?.availability ?? [])].sort().find((day) => day > todayInTashkent()) ?? addDays(todayInTashkent(), 3));
  const body: Pitch = {
    id: newId(),
    viewerSide: 'company',
    state: 'open',
    myTurn: true,
    round: 1,
    title: 'Обзор вашего нового меню',
    text: 'Приду утром, попробую новинки и расскажу подписчикам, что понравилось. Два фото и ссылка на адрес.',
    channelId: channel?.id ?? newId(),
    platform: 'telegram',
    handle: channel?.handle ?? 'aziz_tech',
    format: 'post',
    price,
    publishOn,
    dayTaken: false,
    keepDays: 7,
    createdAt,
    respondBy: new Date(Date.now() + 6 * DAY).toISOString(),
    closedBy: null,
    declineReason: null,
    orderId: null,
    offerId: null,
    company: { profileId: DEMO_COMPANY_ID, name: 'Kofe Lab', industry: 'Кофейни', city: 'Ташкент', logoUrl: null, phone: null, trust: trustFor(DEMO_COMPANY_ID) },
    blogger: { profileId: profile?.id ?? DEMO_BLOGGER_ID, displayName: profile?.displayName ?? '', handle: channel?.handle ?? null, niche: profile?.niche ?? '', avatarUrl: null, phone: null },
    history: [{ round: 1, side: 'blogger', price, publishOn, message: null, createdAt }],
    ...patch,
  };
  pitches.push({ body, namedBy: 'blogger', requestId: body.id });
  return body;
}

export function seedDemoPitches(): void {
  mockPitch();
  const talked = mockPitch({ title: 'Розыгрыш трёх ужинов', text: 'Подписчики отмечают друга в комментариях, победителей выбираю через неделю. Ужины — от вас.', price: { amount: '200000000', currency: 'UZS' } });
  mockPitchTerms(talked.id, 'company', 1_600_000, 'Ужины за наш счёт, поэтому цена ниже.');
}

/** Для тестов и демо: сторона назвала другие условия. */
export const mockPitchTerms = (id: string, side: Side, sums: number, message: string | null = null) => {
  const pitch = pitches.find((p) => p.body.id === id);
  if (pitch) name(id, side, { amount: `${sums}00`, currency: 'UZS' }, pitch.body.publishOn, message);
};

function name(id: string, side: Side, price: S['MoneyDto'], publishOn: string | null, message: string | null) {
  const entry = pitches.find((p) => p.body.id === id);
  if (!entry) return;
  const round = Number(entry.body.round) + 1;
  entry.namedBy = side;
  entry.body = { ...entry.body, round, price, publishOn, dayTaken: false, history: [...entry.body.history, { round, side, price, publishOn, message, createdAt: new Date().toISOString() }] };
}

const view = (entry: (typeof pitches)[number], side: Side): Pitch => ({ ...entry.body, viewerSide: side, myTurn: entry.body.state === 'open' && entry.namedBy !== side });
const sideFor = (userId: string): Side | null => (userId === MOCK_COMPANY_ID ? 'company' : userId === MOCK_BLOGGER_ID ? 'blogger' : null);
const changed = () => problem(409, 'pitch.changed', 'Условия уже изменились — проверьте, что на странице сейчас.');

function find(request: Request, id: unknown) {
  const who = caller(request);
  if (!who) return { error: unauthorized() } as const;
  const entry = pitches.find((p) => p.body.id === id);
  const side = sideFor(who.user.me.id);
  return entry && side ? ({ entry, side } as const) : ({ error: problem(404, 'pitch.not_found', 'Предложение не найдено.') } as const);
}

export const pitchHandlers = [
  http.get('/api/pitches', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const side = sideFor(who.user.me.id);
    return HttpResponse.json(side ? pitches.map((entry) => view(entry, side)) : []);
  }),
  http.post('/api/pitches', async ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const body = (await json(request)) as unknown as S['CreatePitchRequest'];
    if (pitches.some((p) => p.body.state === 'open')) return problem(409, 'pitch.already_open', 'Этой компании вы уже отправили предложение. Дождитесь ответа.');
    const offer = body.offerId ? answerOfferMock(body.offerId) : null;
    if (body.offerId && !offer) return problem(409, 'pitch.offer_gone', 'На это предложение компании ответить уже нельзя — откройте его и посмотрите, что изменилось.');
    const pitch = mockPitch({ title: offer?.title ?? body.title ?? '', text: offer?.text ?? body.text ?? '', offerId: body.offerId ?? null, price: body.price, publishOn: body.publishOn ?? null, format: body.format, keepDays: body.keepDays ?? null });
    if (offer) offer.pitchId = pitch.id;
    return HttpResponse.json({ ...pitch, viewerSide: 'blogger', myTurn: false }, { status: 201 });
  }),
  http.get('/api/pitches/:id', ({ request, params }) => {
    const found = find(request, params['id']);
    return 'error' in found ? found.error : HttpResponse.json(view(found.entry, found.side));
  }),
  http.post('/api/pitches/:id/counter', async ({ request, params }) => {
    const found = find(request, params['id']);
    if ('error' in found) return found.error;
    const body = (await json(request)) as unknown as S['CounterPitchRequest'];
    if (!view(found.entry, found.side).myTurn || Number(body.round) !== Number(found.entry.body.round)) return changed();
    name(found.entry.body.id, found.side, body.price, body.publishOn ?? null, body.message ?? null);
    return HttpResponse.json(view(found.entry, found.side));
  }),
  http.post('/api/pitches/:id/accept', async ({ request, params }) => {
    const found = find(request, params['id']);
    if ('error' in found) return found.error;
    const { entry, side } = found;
    if (!view(entry, side).myTurn || Number((await json(request))['round']) !== Number(entry.body.round)) return changed();
    if (!entry.body.publishOn) return problem(409, 'pitch.day_required', 'Сначала выберите день выхода: без него заказ не создать.');
    const order = placePitchOrder(entry.body, side);
    entry.body = { ...entry.body, state: 'accepted', orderId: order.id };
    return HttpResponse.json(order);
  }),
  http.post('/api/pitches/:id/decline', async ({ request, params }) => {
    const found = find(request, params['id']);
    if ('error' in found) return found.error;
    if (found.entry.body.state !== 'open') return changed();
    found.entry.body = { ...found.entry.body, state: 'declined', closedBy: found.side, declineReason: str((await json(request))['reason']) || null };
    return HttpResponse.json(view(found.entry, found.side));
  }),
];
