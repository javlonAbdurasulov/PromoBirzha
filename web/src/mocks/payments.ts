import { http, HttpResponse } from 'msw';
import type { components } from '@/shared/api/schema';
import { caller, json, problem, str, unauthorized } from './auth';
import { attachFiles, attachmentOf } from './files';
import { personalPriceFor, resetPersonalPrices } from './personalPrices';
import { DEMO_COMPANY_ID, findChannelOwner } from './profiles';
import { addReview, hasReview, recordDeal, resetTrustMocks } from './trust';

/**
 * Заглушки баланса, заказов и выплат. Деньги — BigInt в минимальных единицах, как на сервере.
 * Состояние в памяти; resetPaymentMocks() — между тестами, mockBalance() — задать баланс в тесте.
 */
type S = components['schemas'];
type Order = S['OrderResponse'];

const CURRENCY = 'UZS';
/** Фиксированный сбор платформы за размещение: 12 000 сум (ADR 0021). */
const PLATFORM_FEE = 1_200_000n;
const MIN_TOP_UP = 1_000_000n;
const MIN_PAYOUT = 5_000_000n;

let balances = new Map<string, bigint>();
let operations = new Map<string, S['OperationResponse'][]>();
let topUps = new Map<string, { owner: string; body: S['TopUpResponse'] }>();
let orders: { body: Order; companyUserId: string; bloggerUserId: string; requestId: string }[] = [];
let messages: { body: S['MessageResponse']; authorUserId: string; clientId: string }[] = [];
let readMarks = new Map<string, string>();
let payouts: { owner: string; email: string; body: S['PayoutResponse']; requisites: S['PayoutRequisites']; requestId: string }[] = [];
let counter = 0;
let methods: NonNullable<S['PaymentMethod']>[] = ['payme', 'click', 'sandbox'];
let reports: S['ReconciliationReportResponse'][] = [];

const newId = () => `0190f7a4-5555-7000-8000-${String(++counter).padStart(12, '0')}`;
const money = (amount: bigint): S['MoneyDto'] => ({ amount: amount.toString(), currency: CURRENCY });
const now = () => new Date().toISOString();
/** Сколько по заказу идёт через сайт: полная цена без наличной части. */
const onlineOf = (order: Order) => BigInt((order.onlinePart ?? order.price).amount);
/** Деньги по заказу: часть через сайт, наличная часть, сбор и итог блогеру на баланс. */
function orderMoney(price: bigint, cash: bigint) {
  const online = price - cash;
  return {
    price: money(price),
    cashPart: cash > 0n ? money(cash) : null,
    onlinePart: money(online),
    platformFee: money(PLATFORM_FEE),
    bloggerPayout: money(online - PLATFORM_FEE),
  };
}

/** Пост вышел: на баланс блогера — часть через сайт, отдельной строкой — сбор. */
function release(entry: (typeof orders)[number]) {
  move(entry.bloggerUserId, onlineOf(entry.body), 'orderIncome', entry.body.id);
  move(entry.bloggerUserId, -PLATFORM_FEE, 'platformFee', entry.body.id);
}
const balance = (userId: string) => balances.get(userId) ?? 0n;

export function resetPaymentMocks(): void {
  balances = new Map();
  operations = new Map();
  topUps = new Map();
  orders = [];
  payouts = [];
  messages = [];
  readMarks = new Map();
  counter = 0;
  methods = ['payme', 'click', 'sandbox'];
  reports = [];
  resetTrustMocks();
  resetPersonalPrices();
}

/** Для тестов: на балансе пользователя столько-то сумов. */
export function mockBalance(userId: string, sums: number): void {
  balances.set(userId, BigInt(sums) * 100n);
}

/** Для тестов: какие способы оплаты включены на сервере (порядок — как в настройках). */
export function mockPaymentMethods(list: NonNullable<S['PaymentMethod']>[]): void {
  methods = list;
}

/** Для тестов: Payme или Click сообщили об оплате (или возврате), чек зарегистрирован или ещё нет. */
export function mockSettleTopUp(topUpId: string, outcome: 'succeeded' | 'refunded' | 'failed', receipt = true): void {
  const topUp = topUps.get(topUpId);
  if (!topUp) throw new Error(`Нет пополнения ${topUpId}`);
  const amount = BigInt(topUp.body.amount.amount);
  if (outcome === 'succeeded' && topUp.body.status === 'pending') move(topUp.owner, amount, 'topUp', null, topUpId);
  if (outcome === 'refunded' && topUp.body.status === 'succeeded') move(topUp.owner, -amount, 'topUpRefund', null, topUpId);
  topUp.body = {
    ...topUp.body,
    status: outcome,
    receiptUrl: outcome !== 'failed' && receipt ? `https://ofd.soliq.uz/check?t=MOCK&r=${topUpId.slice(-4)}` : null,
    refundReceiptUrl: outcome === 'refunded' && receipt ? `https://ofd.soliq.uz/check?t=MOCK&r=R${topUpId.slice(-4)}` : null,
  };
}

/** Последнее созданное пополнение — тестам удобно не вытаскивать id из адреса. */
export function lastTopUpId(): string {
  const ids = [...topUps.keys()];
  const last = ids.at(-1);
  if (!last) throw new Error('Пополнений нет');
  return last;
}

function move(userId: string, delta: bigint, kind: S['OperationKind'], orderId: string | null = null, topUpId: string | null = null) {
  const after = balance(userId) + delta;
  balances.set(userId, after);
  const list = operations.get(userId) ?? [];
  list.unshift({ id: newId(), kind, amount: money(delta), balanceAfter: money(after), orderId, createdAt: now(), topUpId });
  operations.set(userId, list);
}

const validation = (field: string, message: string) => problem(400, 'validation.failed', 'Проверьте поля формы.', { [field]: [message] });

function parseAmount(body: Record<string, unknown>, min: bigint): bigint | Response {
  const amount = body['amount'] as S['MoneyDto'] | undefined;
  if (!amount || !/^\d+$/.test(amount.amount) || amount.currency !== CURRENCY) return validation('amount', 'Сумма в минимальных единицах, UZS.');
  const value = BigInt(amount.amount);
  if (value % 100n !== 0n) return validation('amount', 'Только целые суммы, без тийинов.');
  if (value < min) return validation('amount', `Не меньше ${(min / 100n).toString()} сум.`);
  return value;
}

function withOrder(request: Request, id: string, side: 'company' | 'blogger' | 'any') {
  const who = caller(request);
  if (!who) return { error: unauthorized() } as const;
  const found = orders.find(
    (o) =>
      o.body.id === id &&
      ((side !== 'blogger' && o.companyUserId === who.user.me.id) || (side !== 'company' && o.bloggerUserId === who.user.me.id)),
  );
  return found ? ({ order: found, who } as const) : ({ error: problem(404, 'order.not_found', 'Заказ не найден.') } as const);
}

type Entry = (typeof orders)[number];

const sideOf = (entry: Entry, userId: string): 'company' | 'blogger' | null =>
  entry.companyUserId === userId ? 'company' : entry.bloggerUserId === userId ? 'blogger' : null;

/** Заказ глазами участника: непрочитанные сообщения и можно ли оставить отзыв — у каждого свои. */
function view(entry: Entry, userId: string): Order {
  const side = sideOf(entry, userId);
  const readAt = readMarks.get(`${entry.body.id}:${userId}`) ?? '';
  const unread = messages.filter((m) => m.body.orderId === entry.body.id && m.authorUserId !== userId && m.body.createdAt > readAt).length;
  const reviewed = side !== null && hasReview(entry.body.id, side);
  return {
    ...entry.body,
    addons: (entry.body.addons ?? []).map((addon) => (addon.state === 'offered' && entry.body.status !== 'accepted' ? { ...addon, state: 'lapsed' as const } : addon)),
    viewerSide: side ?? 'staff',
    unreadMessages: side === null ? 0 : unread,
    reviewedByMe: reviewed,
    canReview: side !== null && entry.body.status === 'completed' && !reviewed,
  };
}

const isStaff = (who: NonNullable<ReturnType<typeof caller>>) =>
  (who.user.me.role === 'admin' || who.user.me.role === 'moderator') && who.amr === 'mfa';

let clock = 0;
/** Время сообщений строго растёт даже внутри одной миллисекунды — иначе порядок в тестах плавает. */
const tick = () => new Date(Math.max(Date.now(), clock + 1)).toISOString();

const wrongStatus = () => problem(409, 'order.wrong_status', 'Заказ уже изменился — на странице показано, что с ним сейчас.');

function close(entry: (typeof orders)[number], status: S['OrderState'], reason: string | null) {
  const held = !entry.body.paymentDue;
  entry.body = { ...entry.body, status, closeReason: reason, closedAt: now() };
  if (held) move(entry.companyUserId, onlineOf(entry.body), 'orderRefund', entry.body.id);
}

/** Как на сервере: в истории нет заморозок с возвратом, а заморозка показывается, когда заказ выполнен. */
function visible(operation: S['OperationResponse']): boolean {
  if (operation.kind === 'orderRefund') return false;
  if (operation.kind !== 'orderPayment') return true;
  return orders.some((o) => o.body.id === operation.orderId && o.body.status === 'completed');
}

const addonClosed = () => problem(409, 'addon.wrong_order_status', 'Допы можно предлагать и принимать, пока заказ в работе: после оплаты и до ссылки на пост.');
const notEnough = () => problem(409, 'payments.insufficient_funds', 'На балансе не хватает денег. Пополните баланс и повторите.');

/** Для тестов и демо: доп в заказе. */
export function mockAddon(overrides: Partial<S['OrderAddonResponse']> = {}): S['OrderAddonResponse'] {
  return { id: newId(), side: 'blogger', text: 'Сторис на следующий день', price: money(20_000_000n), state: 'offered', createdAt: now(), answeredAt: null, ...overrides };
}

export const paymentHandlers = [
  http.get('/api/wallet', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const me = who.user.me.id;
    const held = orders
      .filter((o) => o.companyUserId === me && !o.body.paymentDue && ['awaitingBlogger', 'accepted', 'published', 'disputed'].includes(o.body.status))
      .reduce((sum, o) => sum + onlineOf(o.body), 0n);
    const expected = orders
      .filter((o) => o.bloggerUserId === me && ['accepted', 'published'].includes(o.body.status))
      .reduce((sum, o) => sum + BigInt(o.body.bloggerPayout.amount), 0n);
    const inProgress = payouts
      .filter((p) => p.owner === me && p.body.status === 'requested')
      .reduce((sum, p) => sum + BigInt(p.body.amount.amount), 0n);
    const body: S['WalletResponse'] = {
      available: money(balance(me)),
      inOrders: money(held + expected),
      payoutsInProgress: money(inProgress),
      platformFee: money(PLATFORM_FEE),
      minTopUp: money(MIN_TOP_UP),
      minPayout: money(MIN_PAYOUT),
      methods,
      held: money(held),
      expected: money(expected),
    };
    return HttpResponse.json(body);
  }),

  http.get('/api/wallet/operations', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const page = Number(new URL(request.url).searchParams.get('page') ?? 1);
    const all = (operations.get(who.user.me.id) ?? []).filter(visible);
    const body: S['OperationsPageResponse'] = { items: all.slice((page - 1) * 20, page * 20), total: all.length, page, pageSize: 20 };
    return HttpResponse.json(body);
  }),

  http.post('/api/wallet/top-ups', async ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    if (who.user.me.role !== 'company' && who.user.me.role !== 'blogger') return new HttpResponse(null, { status: 403 });
    const request_ = await json(request);
    const amount = parseAmount(request_, MIN_TOP_UP);
    if (amount instanceof Response) return amount;
    const method = (request_['method'] as NonNullable<S['PaymentMethod']> | undefined) ?? methods[0] ?? 'sandbox';
    if (!methods.includes(method)) return validation('method', 'Способ оплаты недоступен.');
    const id = newId();
    const provider = method === 'payme' ? 'Payme' : method === 'click' ? 'Click' : 'Sandbox';
    const paymentUrl =
      method === 'payme'
        ? `https://test.paycom.uz/${btoa(`m=mock;ac.top_up=${id};a=${amount.toString()}`)}`
        : method === 'click'
          ? `https://my.click.uz/services/pay?service_id=1&merchant_id=1&amount=${(amount / 100n).toString()}.00&transaction_param=${id}`
          : `http://localhost:5173/wallet/top-ups/${id}`;
    const body: S['TopUpResponse'] = { id, amount: money(amount), status: 'pending', provider, paymentUrl, createdAt: now() };
    topUps.set(id, { owner: who.user.me.id, body });
    return HttpResponse.json(body, { status: 201 });
  }),

  http.get('/api/wallet/top-ups', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const mine = [...topUps.values()].filter((t) => t.owner === who.user.me.id).map((t) => t.body);
    return HttpResponse.json(mine.reverse().slice(0, 50));
  }),

  http.get('/api/admin/payments/reconciliation', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    if (!isStaff(who)) return new HttpResponse(null, { status: 403 });
    return HttpResponse.json(reports);
  }),

  http.post('/api/admin/payments/reconciliation', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    if (!isStaff(who) || who.user.me.role !== 'admin') return new HttpResponse(null, { status: 403 });
    const stuck = [...topUps.values()].filter((t) => t.body.status === 'succeeded' && t.body.provider !== 'Sandbox' && !t.body.receiptUrl);
    const report: S['ReconciliationReportResponse'] = {
      id: newId(),
      ranAt: now(),
      trigger: 'staff',
      checkedPayments: [...topUps.values()].filter((t) => t.body.provider !== 'Sandbox').length,
      cleanedUp: 0,
      issueCount: stuck.length,
      issues: stuck.map((t) => `Чек оплаты ${t.body.id} (${t.body.provider}) не зарегистрирован больше суток.`),
    };
    reports = [report, ...reports];
    return HttpResponse.json(report);
  }),

  http.get('/api/wallet/top-ups/:topUpId', ({ request, params }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const topUp = topUps.get(str(params['topUpId']));
    return topUp && topUp.owner === who.user.me.id
      ? HttpResponse.json(topUp.body)
      : problem(404, 'payments.top_up_not_found', 'Пополнение не найдено.');
  }),

  http.post('/api/wallet/top-ups/:topUpId/sandbox-complete', ({ request, params }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const topUp = topUps.get(str(params['topUpId']));
    if (!topUp || topUp.owner !== who.user.me.id || topUp.body.provider !== 'Sandbox')
      return problem(404, 'payments.top_up_not_found', 'Пополнение не найдено.');
    if (topUp.body.status === 'pending') {
      topUp.body = { ...topUp.body, status: 'succeeded' };
      move(topUp.owner, BigInt(topUp.body.amount.amount), 'topUp');
    }
    return HttpResponse.json(topUp.body);
  }),

  http.post('/api/wallet/payouts', async ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const body = await json(request);
    const requestId = str(body['requestId']);
    const existing = payouts.find((p) => p.owner === who.user.me.id && p.requestId === requestId);
    if (existing) return HttpResponse.json(existing.body, { status: 201 });
    const amount = parseAmount(body, MIN_PAYOUT);
    if (amount instanceof Response) return amount;
    const requisites = body['requisites'] as S['PayoutRequisites'];
    if (!/^\d{20}$/.test(requisites.accountNumber)) return validation('requisites.accountNumber', 'Расчётный счёт — 20 цифр.');
    if (balance(who.user.me.id) < amount) return problem(409, 'payments.insufficient_funds', 'На балансе не хватает денег.');
    move(who.user.me.id, -amount, 'payout');
    const payout: S['PayoutResponse'] = {
      id: newId(),
      amount: money(amount),
      status: 'requested',
      requisites: `Счёт •••• ${requisites.accountNumber.slice(-4)}, ${requisites.bankName}`,
      rejectReason: null,
      createdAt: now(),
      processedAt: null,
    };
    payouts.push({ owner: who.user.me.id, email: who.user.me.email, body: payout, requisites, requestId });
    return HttpResponse.json(payout, { status: 201 });
  }),

  http.get('/api/wallet/payouts', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    return HttpResponse.json(payouts.filter((p) => p.owner === who.user.me.id).map((p) => p.body).reverse());
  }),

  http.get('/api/orders', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const me = who.user.me.id;
    return HttpResponse.json(orders.filter((o) => o.companyUserId === me || o.bloggerUserId === me).map((o) => view(o, me)).reverse());
  }),

  http.get('/api/orders/:orderId', ({ request, params }) => {
    const found = withOrder(request, str(params['orderId']), 'any');
    return 'error' in found ? found.error : HttpResponse.json(view(found.order, found.who.user.me.id));
  }),

  http.post('/api/orders', async ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    if (who.user.me.role !== 'company' && who.user.me.role !== 'blogger') return new HttpResponse(null, { status: 403 });
    const body = await json(request);
    const requestId = str(body['requestId']);
    const repeat = orders.find((o) => o.companyUserId === who.user.me.id && o.requestId === requestId);
    if (repeat) return HttpResponse.json(repeat.body, { status: 201 });

    const owner = findChannelOwner(str(body['channelId']));
    if (owner && owner.userId === who.user.me.id) return problem(409, 'order.own_channel', 'Это ваш собственный аккаунт — заказать рекламу у себя нельзя.');
    if (!owner) return problem(404, 'channel.not_found', 'Площадка не найдена.');
    const format = body['format'] as S['AdFormatCode'];
    const price = owner.channel.prices.find((p) => p.format === format);
    if (!price) return problem(409, 'order.format_not_sold', 'Блогер не продаёт этот формат на этой площадке.');
    const topic = str(body['topic']).trim();
    if (topic.length < 3) return validation('topic', 'Коротко напишите, что рекламируете: от 3 до 120 символов.');
    const brief = str(body['brief']).trim();
    if (brief.length < 10) return validation('brief', 'Опишите задачу блогеру: от 10 символов.');

    // Заявка без денег (ADR 0022): замораживаем, когда блогер примет.
    const own = who.user.me.role === 'company' ? personalPriceFor(DEMO_COMPANY_ID, owner.channel.id, format) : null;
    const cash = price.cash && !own ? BigInt(price.cash.amount) : 0n;

    const order: Order = {
      id: newId(),
      status: 'awaitingBlogger',
      companyProfileId: DEMO_COMPANY_ID,
      companyName: who.user.me.role === 'blogger' ? '@aziz_tech' : 'Kofe Lab',
      customerIsBlogger: who.user.me.role === 'blogger',
      bloggerProfileId: owner.profile.id,
      bloggerName: owner.profile.displayName,
      platform: owner.channel.platform,
      handle: owner.channel.handle,
      channelUrl: owner.channel.url,
      format,
      ...orderMoney(BigInt((own ?? price.price).amount), cash),
      pinHours: price.pinHours,
      keepDays: price.keepDays,
      publishOn: str(body['publishOn']),
      topic,
      companyPhone: '+998901234567',
      paymentDue: true,
      payBy: null,
      brief,
      publicationUrl: null,
      closeReason: null,
      createdAt: now(),
      respondBy: new Date(Date.now() + 48 * 3_600_000).toISOString(),
      acceptedAt: null,
      publishedAt: null,
      autoCompleteAt: null,
      closedAt: null,
      disputeReason: null,
      resolution: null,
      unreadMessages: 0,
      canReview: false,
      reviewedByMe: false,
    };
    orders.push({ body: order, companyUserId: who.user.me.id, bloggerUserId: owner.userId, requestId });
    return HttpResponse.json(order, { status: 201 });
  }),

  http.post('/api/orders/:orderId/accept', ({ request, params }) => {
    const found = withOrder(request, str(params['orderId']), 'blogger');
    if ('error' in found) return found.error;
    if (found.order.body.status !== 'awaitingBlogger') return wrongStatus();
    const entry = found.order;
    const amount = onlineOf(entry.body);
    if (!entry.body.paymentDue) {
      entry.body = { ...entry.body, status: 'accepted', acceptedAt: now() };
    } else if (balance(entry.companyUserId) >= amount) {
      move(entry.companyUserId, -amount, 'orderPayment', entry.body.id);
      entry.body = { ...entry.body, status: 'accepted', acceptedAt: now(), paymentDue: false };
    } else {
      entry.body = {
        ...entry.body,
        status: 'awaitingPayment',
        acceptedAt: now(),
        payBy: new Date(Date.now() + 24 * 3_600_000).toISOString(),
      };
    }
    return HttpResponse.json(view(entry, found.who.user.me.id));
  }),

  http.post('/api/orders/:orderId/pay', ({ request, params }) => {
    const found = withOrder(request, str(params['orderId']), 'company');
    if ('error' in found) return found.error;
    const entry = found.order;
    if (entry.body.status !== 'awaitingPayment') return wrongStatus();
    const amount = onlineOf(entry.body);
    if (balance(entry.companyUserId) < amount) {
      return problem(409, 'payments.insufficient_funds', 'На балансе не хватает денег. Пополните баланс и повторите.');
    }
    move(entry.companyUserId, -amount, 'orderPayment', entry.body.id);
    entry.body = { ...entry.body, status: 'accepted', paymentDue: false, payBy: null };
    return HttpResponse.json(view(entry, found.who.user.me.id));
  }),

  http.post('/api/orders/:orderId/addons', async ({ request, params }) => {
    const found = withOrder(request, str(params['orderId']), 'any');
    if ('error' in found) return found.error;
    const entry = found.order;
    if (entry.body.status !== 'accepted') return addonClosed();
    const body = (await request.json()) as S['OfferAddonRequest'];
    const side = sideOf(entry, found.who.user.me.id) ?? 'company';
    if (!body.price) return validation('price', 'Укажите сумму больше нуля.');
    if (side === 'company' && balance(entry.companyUserId) < BigInt(body.price.amount)) return notEnough();
    const addon: S['OrderAddonResponse'] = { id: newId(), side, text: str(body.text).trim(), price: body.price, state: 'offered', createdAt: now(), answeredAt: null };
    entry.body = { ...entry.body, addons: [...(entry.body.addons ?? []), addon] };
    return HttpResponse.json(view(entry, found.who.user.me.id));
  }),

  http.post('/api/orders/:orderId/addons/:addonId/:action', ({ request, params }) => {
    const found = withOrder(request, str(params['orderId']), 'any');
    if ('error' in found) return found.error;
    const entry = found.order;
    const addon = (entry.body.addons ?? []).find((item) => item.id === params['addonId']);
    if (!addon) return problem(404, 'addon.not_found', 'Доп не найден.');
    if (entry.body.status !== 'accepted') return addonClosed();
    if (addon.state !== 'offered') return problem(409, 'addon.already_answered', 'На этот доп уже ответили или его забрали — на странице показано, что с ним сейчас.');
    const state = params['action'] === 'accept' ? 'accepted' : params['action'] === 'decline' ? 'declined' : 'withdrawn';
    let money = {};
    if (state === 'accepted') {
      const amount = BigInt(addon.price.amount);
      if (balance(entry.companyUserId) < amount) return notEnough();
      move(entry.companyUserId, -amount, 'orderPayment', entry.body.id);
      money = orderMoney(BigInt(entry.body.price.amount) + amount, entry.body.cashPart ? BigInt(entry.body.cashPart.amount) : 0n);
    }
    entry.body = { ...entry.body, ...money, addons: (entry.body.addons ?? []).map((item) => (item === addon ? { ...item, state, answeredAt: now() } : item)) };
    return HttpResponse.json(view(entry, found.who.user.me.id));
  }),

  http.post('/api/orders/:orderId/decline', async ({ request, params }) => {
    const found = withOrder(request, str(params['orderId']), 'blogger');
    if ('error' in found) return found.error;
    const reason = str((await json(request))['reason']).trim();
    if (reason.length < 3) return validation('reason', 'Коротко объясните заказчику причину.');
    if (found.order.body.status !== 'awaitingBlogger') return wrongStatus();
    close(found.order, 'declined', reason);
    return HttpResponse.json(view(found.order, found.who.user.me.id));
  }),

  http.post('/api/orders/:orderId/cancel', async ({ request, params }) => {
    const found = withOrder(request, str(params['orderId']), 'company');
    if ('error' in found) return found.error;
    const reason = (await json(request))['reason'];
    if (found.order.body.status !== 'awaitingBlogger' && found.order.body.status !== 'accepted') return wrongStatus();
    close(found.order, 'cancelled', typeof reason === 'string' ? reason : null);
    return HttpResponse.json(view(found.order, found.who.user.me.id));
  }),

  http.post('/api/orders/:orderId/publish', async ({ request, params }) => {
    const found = withOrder(request, str(params['orderId']), 'blogger');
    if ('error' in found) return found.error;
    const url = str((await json(request))['url']).trim();
    if (!/^https:\/\/(t\.me|telegram\.me|(www\.)?instagram\.com|(www\.)?tiktok\.com|(www\.)?youtube\.com|youtu\.be)\//.test(url)) {
      return validation('url', 'Ссылка на пост на площадке, начинается с https://.');
    }
    if (found.order.body.status !== 'accepted') return wrongStatus();
    found.order.body = {
      ...found.order.body,
      status: 'published',
      publicationUrl: url,
      publishedAt: now(),
      autoCompleteAt: new Date(Date.now() + 72 * 3_600_000).toISOString(),
    };
    return HttpResponse.json(view(found.order, found.who.user.me.id));
  }),

  http.post('/api/orders/:orderId/confirm', ({ request, params }) => {
    const found = withOrder(request, str(params['orderId']), 'company');
    if ('error' in found) return found.error;
    if (found.order.body.status !== 'published') return wrongStatus();
    found.order.body = { ...found.order.body, status: 'completed', closedAt: now() };
    release(found.order);
    recordDeal(found.order.body.bloggerProfileId, found.order.body.companyProfileId);
    return HttpResponse.json(view(found.order, found.who.user.me.id));
  }),

  http.get('/api/orders/:orderId/messages', ({ request, params }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const entry = orders.find((o) => o.body.id === params['orderId']);
    if (!entry || (sideOf(entry, who.user.me.id) === null && !isStaff(who))) return problem(404, 'order.not_found', 'Заказ не найден.');
    const before = new URL(request.url).searchParams.get('before');
    let list = messages.filter((m) => m.body.orderId === entry.body.id).map((m) => m.body);
    const anchor = before ? list.find((m) => m.id === before) : undefined;
    if (anchor) list = list.filter((m) => m.createdAt < anchor.createdAt);
    const page = list.slice(-50);
    const body: S['MessagesPageResponse'] = { items: page, hasMore: list.length > page.length };
    return HttpResponse.json(body);
  }),

  http.post('/api/orders/:orderId/messages', async ({ request, params }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const entry = orders.find((o) => o.body.id === params['orderId']);
    const side = entry ? sideOf(entry, who.user.me.id) : null;
    if (!entry || (side === null && !isStaff(who))) return problem(404, 'order.not_found', 'Заказ не найден.');
    if (side === null && entry.body.status !== 'disputed') {
      return problem(403, 'order.chat_staff_only_in_dispute', 'Модератор пишет в переписку только во время спора.');
    }
    const body = await json(request);
    const clientId = str(body['clientId']);
    const repeat = messages.find((m) => m.authorUserId === who.user.me.id && m.clientId === clientId);
    if (repeat) return HttpResponse.json(repeat.body, { status: 201 });
    const text = str(body['text']).trim();
    const fileIds = [...new Set((body['fileIds'] as string[] | null | undefined) ?? [])];
    if (fileIds.length > 5) return validation('fileIds', 'Не больше 5 файлов в одном сообщении.');
    if (text.length > 2000 || (text.length === 0 && fileIds.length === 0)) {
      return validation('text', 'Сообщение — от 1 до 2000 символов.');
    }
    const id = newId();
    const failed = attachFiles(who.user.me.id, fileIds, 'chatAttachment', `message:${id}`);
    if (failed) return failed;
    const createdAt = tick();
    clock = Date.parse(createdAt);
    const attachments = fileIds.map((fileId) => attachmentOf(fileId)).filter((file) => file !== null);
    const message: S['MessageResponse'] = { id, orderId: entry.body.id, side: side ?? 'staff', text, createdAt, attachments };
    messages.push({ body: message, authorUserId: who.user.me.id, clientId });
    readMarks.set(`${entry.body.id}:${who.user.me.id}`, createdAt);
    return HttpResponse.json(message, { status: 201 });
  }),

  http.post('/api/orders/:orderId/messages/read', ({ request, params }) => {
    const found = withOrder(request, str(params['orderId']), 'any');
    if ('error' in found) return found.error;
    const last = messages.filter((m) => m.body.orderId === found.order.body.id).at(-1);
    if (last) readMarks.set(`${found.order.body.id}:${found.who.user.me.id}`, last.body.createdAt);
    return new HttpResponse(null, { status: 204 });
  }),

  http.post('/api/orders/:orderId/dispute', async ({ request, params }) => {
    const found = withOrder(request, str(params['orderId']), 'company');
    if ('error' in found) return found.error;
    const reason = str((await json(request))['reason']).trim();
    if (reason.length < 10 || reason.length > 900) return validation('reason', 'Опишите, что не так с постом: от 10 до 900 символов.');
    if (found.order.body.status !== 'published') return wrongStatus();
    found.order.body = { ...found.order.body, status: 'disputed', disputeReason: reason, autoCompleteAt: null };
    return HttpResponse.json(view(found.order, found.who.user.me.id));
  }),

  http.post('/api/orders/:orderId/review', async ({ request, params }) => {
    const found = withOrder(request, str(params['orderId']), 'any');
    if ('error' in found) return found.error;
    const entry = found.order;
    const side = sideOf(entry, found.who.user.me.id) ?? 'company';
    if (entry.body.status !== 'completed') return problem(409, 'review.order_not_completed', 'Отзыв можно оставить только по выполненному заказу.');
    if (hasReview(entry.body.id, side)) return problem(409, 'review.already_written', 'Вы уже оставили отзыв по этому заказу.');
    const body = await json(request);
    const rating = Number(body['rating']);
    if (!Number.isInteger(rating) || rating < 1 || rating > 5) return validation('rating', 'Оценка — от 1 до 5.');
    const text = typeof body['text'] === 'string' && body['text'].trim() ? body['text'].trim() : null;
    if (text && text.length > 1000) return validation('text', 'Отзыв — не длиннее 1000 символов.');
    const review = addReview({
      orderId: entry.body.id,
      side,
      targetProfileId: side === 'company' ? entry.body.bloggerProfileId : entry.body.companyProfileId,
      authorName: side === 'company' ? entry.body.companyName : `@${entry.body.handle}`,
      rating,
      text,
    });
    return HttpResponse.json(review, { status: 201 });
  }),

  http.get('/api/admin/disputes', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    if (!isStaff(who)) return new HttpResponse(null, { status: 403 });
    return HttpResponse.json(orders.filter((o) => o.body.status === 'disputed').map((o) => o.body));
  }),

  http.get('/api/admin/disputes/:orderId', ({ request, params }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    if (!isStaff(who)) return new HttpResponse(null, { status: 403 });
    const entry = orders.find((o) => o.body.id === params['orderId']);
    return entry ? HttpResponse.json(entry.body) : problem(404, 'order.not_found', 'Заказ не найден.');
  }),

  http.post('/api/admin/disputes/:orderId/resolve', async ({ request, params }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    if (!isStaff(who)) return new HttpResponse(null, { status: 403 });
    const entry = orders.find((o) => o.body.id === params['orderId']);
    if (!entry) return problem(404, 'order.not_found', 'Заказ не найден.');
    const body = await json(request);
    const comment = str(body['comment']).trim();
    if (comment.length < 10) return validation('comment', 'Объясните решение: от 10 символов.');
    if (entry.body.status !== 'disputed') return problem(409, 'order.not_disputed', 'Спор уже решён.');
    if (body['decision'] === 'blogger') {
      entry.body = { ...entry.body, status: 'completed', resolution: comment, closedAt: now() };
      release(entry);
      recordDeal(entry.body.bloggerProfileId, entry.body.companyProfileId);
    } else {
      entry.body = { ...entry.body, status: 'refunded', resolution: comment, closedAt: now() };
      move(entry.companyUserId, onlineOf(entry.body), 'orderRefund', entry.body.id);
    }
    return HttpResponse.json(entry.body);
  }),

  http.get('/api/admin/payouts', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const status = new URL(request.url).searchParams.get('status');
    const body: S['StaffPayoutResponse'][] = payouts
      .filter((p) => !status || p.body.status === status)
      .map((p) => ({
        id: p.body.id,
        userId: p.owner,
        email: p.email,
        amount: p.body.amount,
        status: p.body.status,
        requisites: p.requisites,
        bankReference: null,
        rejectReason: p.body.rejectReason,
        createdAt: p.body.createdAt,
        processedAt: p.body.processedAt,
      }));
    return HttpResponse.json(body);
  }),

  ...(['paid', 'reject'] as const).map((action) =>
    http.post(`/api/admin/payouts/:payoutId/${action}`, async ({ request, params }) => {
      const who = caller(request);
      if (!who) return unauthorized();
      const payout = payouts.find((p) => p.body.id === params['payoutId']);
      if (!payout) return problem(404, 'payments.payout_not_found', 'Заявка на выплату не найдена.');
      if (payout.body.status !== 'requested') return problem(409, 'payments.payout_already_processed', 'Заявка уже обработана.');
      const body = await json(request);
      if (action === 'paid') {
        payout.body = { ...payout.body, status: 'paid', processedAt: now() };
      } else {
        payout.body = { ...payout.body, status: 'rejected', rejectReason: str(body['reason']), processedAt: now() };
        move(payout.owner, BigInt(payout.body.amount.amount), 'payoutReturned');
      }
      return new HttpResponse(null, { status: 204 });
    }),
  ),

  http.get('/api/admin/ledger/check', () => HttpResponse.json({ balanced: true, accountsSum: 0, mismatchedAccounts: 0 })),
];

/** Компания выбрала отклик на задание (ADR 0036): заказ сразу принят; не хватило денег — ждёт оплаты. */
export function placeTaskOrder(input: { task: S['AdTaskResponse']; reply: S['TaskReplyResponse']; bloggerProfileId: string; bloggerUserId: string }): Order {
  const { task, reply } = input;
  const price = BigInt(reply.price.amount);
  const paid = balance(MOCK_COMPANY_ID) >= price;
  const order = mockOrder({
    status: paid ? 'accepted' : 'awaitingPayment',
    companyName: task.company.name,
    companyProfileId: task.company.profileId,
    bloggerProfileId: input.bloggerProfileId,
    handle: reply.handle,
    platform: task.platform,
    format: task.format,
    ...orderMoney(price, 0n),
    pinHours: null,
    keepDays: task.keepDays,
    publishOn: reply.publishOn,
    topic: task.title,
    brief: task.brief,
    acceptedAt: now(),
    paymentDue: !paid,
    taskId: task.id,
    viewerSide: 'company',
  });
  if (paid) move(MOCK_COMPANY_ID, -price, 'orderPayment', order.id);
  const entry = orders.find((o) => o.body.id === order.id);
  if (entry) entry.bloggerUserId = input.bloggerUserId;
  return order;
}

/** Договорились о цене в предложении блогера (ADR 0040): как на сервере — сразу принятый или ждущий оплаты заказ. */
export function placePitchOrder(pitch: S['PitchResponse'], side: 'company' | 'blogger'): Order {
  const price = BigInt(pitch.price.amount);
  const paid = balance(MOCK_COMPANY_ID) >= price;
  const order = mockOrder({
    status: paid ? 'accepted' : 'awaitingPayment',
    companyName: pitch.company.name,
    companyProfileId: pitch.company.profileId,
    bloggerProfileId: pitch.blogger.profileId,
    handle: pitch.handle,
    platform: pitch.platform,
    format: pitch.format,
    ...orderMoney(price, 0n),
    pinHours: null,
    keepDays: pitch.keepDays,
    publishOn: pitch.publishOn ?? '',
    topic: pitch.title,
    brief: pitch.text,
    acceptedAt: now(),
    paymentDue: !paid,
    pitchId: pitch.id,
    viewerSide: side,
  });
  if (paid) move(MOCK_COMPANY_ID, -price, 'orderPayment', order.id);
  return order;
}

/** Выполненные заказы заказчика, новые сверху. */
export const completedOrdersOf = (userId: string) =>
  orders.filter((o) => o.companyUserId === userId && o.body.status === 'completed').map((o) => o.body).sort((a, b) => b.id.localeCompare(a.id));

/** Заказ для заглушек отчёта: сам заказ и чей он для этого человека. */
export function orderFor(orderId: string, userId: string): { order: Order; side: 'company' | 'blogger' } | null {
  const entry = orders.find((o) => o.body.id === orderId);
  const side = entry ? sideOf(entry, userId) : null;
  return entry && side ? { order: entry.body, side } : null;
}

export const orderStateOf = (orderId: string) => orders.find((o) => o.body.id === orderId)?.body.status ?? null;

export const MOCK_COMPANY_ID = '0190f7a4-0000-7000-8000-000000000002';
export const MOCK_BLOGGER_ID = '0190f7a4-0000-7000-8000-000000000001';

/** Для тестов: готовый заказ между company@example.com и blogger@example.com. */
export function mockOrder(overrides: Partial<Order> = {}): Order {
  const price = 120_000_000n;
  const order: Order = {
    id: newId(),
    status: 'awaitingBlogger',
    companyProfileId: DEMO_COMPANY_ID,
    companyName: 'Kofe Lab',
    bloggerProfileId: '0190f7a4-1111-7000-8000-000000000001',
    bloggerName: 'Дилноза Каримова',
    platform: 'telegram',
    handle: 'dilnoza_eats',
    channelUrl: 'https://t.me/dilnoza_eats',
    format: 'post',
    ...orderMoney(price, 0n),
    pinHours: 24,
    keepDays: 7,
    publishOn: new Date(Date.now() + 3 * 86_400_000).toISOString().slice(0, 10),
    brief: 'Расскажите о сезонном меню, ссылка на сайт в конце поста.',
    topic: 'Кофейня, сезонное меню',
    companyPhone: '+998901234567',
    customerIsBlogger: false,
    paymentDue: (overrides.status ?? 'awaitingBlogger') === 'awaitingBlogger' || overrides.status === 'awaitingPayment',
    payBy: overrides.status === 'awaitingPayment' ? new Date(Date.now() + 24 * 3_600_000).toISOString() : null,
    publicationUrl: null,
    closeReason: null,
    createdAt: now(),
    respondBy: new Date(Date.now() + 48 * 3_600_000).toISOString(),
    acceptedAt: null,
    publishedAt: null,
    autoCompleteAt: null,
    closedAt: null,
    disputeReason: null,
    resolution: null,
    unreadMessages: 0,
    canReview: false,
    reviewedByMe: false,
    ...overrides,
  };
  orders.push({ body: order, companyUserId: MOCK_COMPANY_ID, bloggerUserId: MOCK_BLOGGER_ID, requestId: order.id });
  return order;
}

/** Для тестов: заявка блогера на выплату. */
export function mockPayout(sums = 600_000): S['PayoutResponse'] {
  const requisites = { recipient: 'Каримова Дилноза', bankName: 'Kapitalbank', mfo: '01158', accountNumber: '20208000905123454821' };
  const payout: S['PayoutResponse'] = {
    id: newId(),
    amount: money(BigInt(sums) * 100n),
    status: 'requested',
    requisites: 'Счёт •••• 4821, Kapitalbank',
    rejectReason: null,
    createdAt: now(),
    processedAt: null,
  };
  payouts.push({ owner: MOCK_BLOGGER_ID, email: 'blogger@example.com', body: payout, requisites, requestId: payout.id });
  return payout;
}

/** Для тестов: сообщение в переписке заказа от компании или блогера из mockOrder. */
export function mockMessage(orderId: string, side: 'company' | 'blogger', text: string): S['MessageResponse'] {
  const createdAt = tick();
  clock = Date.parse(createdAt);
  const message: S['MessageResponse'] = { id: newId(), orderId, side, text, createdAt, attachments: [] };
  messages.push({ body: message, authorUserId: side === 'company' ? MOCK_COMPANY_ID : MOCK_BLOGGER_ID, clientId: message.id });
  return message;
}

/**
 * Для `npm run dev:mocks`: заказы между company@example.com и blogger@example.com во всех состояниях,
 * чтобы экран «Заказы» было видно с обеих сторон — срочные, ждущие, запланированные и закрытые.
 */
export function seedDemoOrders(): void {
  if (orders.length > 0) return;
  const day = (shift: number) => new Date(Date.now() + 5 * 3_600_000 + shift * 86_400_000).toISOString().slice(0, 10);
  // Полночь дня выхода по Ташкенту: до неё блогер отвечает на заявку.
  const midnight = (date: string) => new Date(`${date}T00:00:00+05:00`).toISOString();
  const hoursFromNow = (hours: number) => new Date(Date.now() + hours * 3_600_000).toISOString();
  const ago = (days: number) => new Date(Date.now() - days * 86_400_000).toISOString();

  mockOrder({ companyName: 'Non Uyi', publishOn: day(1), respondBy: midnight(day(1)), topic: 'Пекарня, утренние скидки' });
  mockOrder({ companyName: 'Yashil Bog', publishOn: day(6), respondBy: midnight(day(6)), topic: 'Садовый центр, весенние саженцы' });
  mockOrder({ companyName: 'Toza Suv', status: 'awaitingPayment', publishOn: day(3), payBy: hoursFromNow(20), acceptedAt: ago(0.2) });
  mockOrder({ companyName: 'Shirin Shokolad', status: 'accepted', paymentDue: false, publishOn: day(0), acceptedAt: ago(2) });
  const planned = mockOrder({ status: 'accepted', paymentDue: false, publishOn: day(4), acceptedAt: ago(1), addons: [mockAddon(), mockAddon({ side: 'company', text: 'Закреп на сутки дольше', price: money(10_000_000n) })] });
  mockMessage(planned.id, 'company', 'Здравствуйте! Логотип пришлём завтра утром.');
  mockOrder({
    companyName: 'Oltin Choy',
    status: 'published',
    paymentDue: false,
    publishOn: day(-1),
    publicationUrl: 'https://t.me/dilnoza_eats/120',
    publishedAt: ago(1.1),
    autoCompleteAt: hoursFromNow(48),
  });
  mockOrder({ companyName: 'Non Uyi', status: 'completed', paymentDue: false, publishOn: day(-8), publicationUrl: 'https://t.me/dilnoza_eats/118', publishedAt: ago(7.5), closedAt: ago(7), canReview: true });
  mockOrder({ companyName: 'Toza Suv', status: 'declined', publishOn: day(-8), closedAt: ago(9), closeReason: 'В этот день уже есть интеграция.' });
  mockOrder({ companyName: 'Yashil Bog', status: 'expired', publishOn: day(-12), closedAt: ago(12) });
}
