import { http, HttpResponse } from 'msw';
import type { components } from '@/shared/api/schema';
import { caller, problem, unauthorized } from './auth';
import { findChannelOwner } from './profiles';

/** Заглушки персональных цен (ADR 0045). Состояние в памяти; resetPersonalPrices() — между тестами. */
type S = components['schemas'];
interface Given {
  id: string;
  bloggerUserId: string;
  customerProfileId: string;
  channelId: string;
  format: S['AdFormatCode'];
  price: S['MoneyDto'];
}
let given: Given[] = [];
let counter = 0;

export function resetPersonalPrices(): void {
  given = [];
}

const listedOf = (item: Given) => findChannelOwner(item.channelId)?.channel.prices.find((price) => price.format === item.format);
const applies = (item: Given) => {
  const listed = listedOf(item);
  return Boolean(listed && BigInt(item.price.amount) < BigInt(listed.price.amount));
};

/** Для тестов и демо: цена, которую блогер дал заказчику. */
export function mockPersonalPrice(input: Omit<Given, 'id' | 'format' | 'bloggerUserId'> & { bloggerUserId?: string; format?: Given['format'] }): Given {
  const item: Given = { bloggerUserId: findChannelOwner(input.channelId)?.userId ?? '', format: 'post', ...input, id: `0190f7a4-7777-7000-8000-${String(++counter).padStart(12, '0')}` };
  given = [...given.filter((x) => !(x.customerProfileId === item.customerProfileId && x.channelId === item.channelId && x.format === item.format)), item];
  return item;
}

/** Цена для заказа этого заказчика — если она действует. */
export const personalPriceFor = (customerProfileId: string, channelId: string, format: string): S['MoneyDto'] | null =>
  given.find((item) => item.customerProfileId === customerProfileId && item.channelId === channelId && item.format === format && applies(item))?.price ?? null;

function view(item: Given): S['PersonalPriceResponse'] {
  const channel = findChannelOwner(item.channelId)?.channel;
  return {
    id: item.id,
    customerProfileId: item.customerProfileId,
    channelId: item.channelId,
    platform: channel?.platform ?? 'telegram',
    handle: channel?.handle ?? '',
    format: item.format,
    price: item.price,
    listPrice: listedOf(item)?.price ?? null,
    active: applies(item),
  };
}

export const personalPriceHandlers = (customerProfileId: string) => [
  http.get('/api/blogger/personal-prices', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    return HttpResponse.json(given.filter((item) => item.bloggerUserId === who.user.me.id).map(view));
  }),
  http.put('/api/blogger/personal-prices', async ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const body = (await request.json()) as S['SetPersonalPriceRequest'];
    if (!body.price) return problem(400, 'validation.failed', 'Проверьте поля формы.', { price: ['Укажите цену.'] });
    const item = mockPersonalPrice({ bloggerUserId: who.user.me.id, customerProfileId: body.customerProfileId, channelId: body.channelId, format: body.format, price: body.price });
    return HttpResponse.json(view(item));
  }),
  http.delete('/api/blogger/personal-prices/:priceId', ({ params }) => {
    given = given.filter((item) => item.id !== params['priceId']);
    return new HttpResponse(null, { status: 204 });
  }),
  http.get('/api/my-prices/:profileId', ({ request, params }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const mine = who.user.me.role === 'company' ? given.filter((item) => item.customerProfileId === customerProfileId && applies(item)) : [];
    return HttpResponse.json(
      mine.filter((item) => findChannelOwner(item.channelId)?.profile.id === params['profileId']).map(({ channelId, format, price }) => ({ channelId, format, price })),
    );
  }),
];
