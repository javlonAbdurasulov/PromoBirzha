import { http, HttpResponse } from 'msw';
import type { components } from '@/shared/api/schema';
import { addDays, expandRanges } from '@/features/profile/calendar';
import { todayInTashkent } from '@/shared/lib/date';
import { caller, json, problem, str, unauthorized } from './auth';
import { MOCK_COMPANY_ID, orderStateOf, placeTaskOrder } from './payments';
import { DEMO_BLOGGER_ID, DEMO_COMPANY_ID, ownBloggerOf, ownCompanyOf } from './profiles';
import { trustFor } from './trust';

/** Заглушки заданий (ADR 0036): те же правила, что на сервере, состояние — в памяти. */
type S = components['schemas'];
type Task = S['AdTaskResponse'];
type Reply = S['TaskReplyResponse'];

const DAILY_LIMIT = 10;

let tasks: { body: Task; companyUserId: string; requestId: string }[] = [];
let replies: { taskId: string; userId: string; profileId: string; body: Reply }[] = [];
let counter = 0;
const newId = () => `0190f7a4-8888-7000-8000-${String(++counter).padStart(12, '0')}`;

export function resetTaskMocks(): void {
  tasks = [];
  replies = [];
  counter = 0;
}

const notFound = () => problem(404, 'task.not_found', 'Задание не найдено.');
const notOpen = () => problem(409, 'task.not_open', 'Задание уже закрыто.');
const decided = () => problem(409, 'task.reply_decided', 'Отклик уже изменился — на странице показано, что с ним сейчас.');
const invalid = (field: string, message: string) => problem(400, 'validation.failed', 'Проверьте поля формы.', { [field]: [message] });
const stateOf = (task: Task): Task['state'] => (task.state === 'open' && task.publishBy < todayInTashkent() ? 'expired' : task.state);

const replyBody = (entry: (typeof replies)[number]): Reply => ({
  ...entry.body,
  orderState: entry.body.orderId ? orderStateOf(entry.body.orderId) : null,
});

function view(task: Task, viewer: { id: string; role: string }): Task {
  const all = replies.filter((r) => r.taskId === task.id && r.body.state !== 'withdrawn');
  const mine = replies.find((r) => r.taskId === task.id && r.userId === viewer.id);
  return {
    ...task,
    state: stateOf(task),
    replies: all.length,
    waiting: viewer.role === 'company' ? all.filter((r) => r.body.state === 'sent').length : null,
    bloggersChosen: all.filter((r) => r.body.state === 'chosen').length,
    company: { ...task.company, trust: trustFor(task.company.profileId) },
    myReply: mine ? { ...replyBody(mine), blogger: null } : null,
  };
}

function withRole(request: Request, role: 'blogger' | 'company') {
  const who = caller(request);
  if (!who) return { error: unauthorized() } as const;
  if (who.user.me.role !== role) return { error: new HttpResponse(null, { status: 403 }) } as const;
  return { me: who.user.me } as const;
}

function ownTask(request: Request, id: unknown) {
  const who = withRole(request, 'company');
  if ('error' in who) return { error: who.error } as const;
  const task = tasks.find((t) => t.body.id === id && t.companyUserId === who.me.id);
  return task ? ({ me: who.me, task } as const) : ({ error: notFound() } as const);
}

/** Для тестов и демо: задание Kofe Lab (компания company@example.com). */
export function mockTask(patch: Partial<Task> = {}): Task {
  const body: Task = {
    id: newId(),
    state: 'open',
    title: 'Открываем кафе в Ташкенте',
    brief: 'Расскажите об открытии кафе на Чиланзаре: покажите зал, меню и кофе. В конце — адрес и промокод на первый заказ.',
    topic: 'food',
    platform: 'telegram',
    format: 'post',
    bloggersNeeded: 2,
    bloggersChosen: 0,
    budget: { amount: '300000000', currency: 'UZS' },
    keepDays: 7,
    publishBy: addDays(todayInTashkent(), 10),
    createdAt: new Date(Date.now() - counter * 3_600_000).toISOString(),
    closedAt: null,
    replies: 0,
    waiting: null,
    company: { profileId: DEMO_COMPANY_ID, name: 'Kofe Lab', industry: 'Кофейни', city: 'Ташкент', logoUrl: null, trust: trustFor(DEMO_COMPANY_ID) },
    myReply: null,
    ...patch,
  };
  tasks.push({ body, companyUserId: MOCK_COMPANY_ID, requestId: body.id });
  return body;
}

/** Для тестов и демо: на задание откликнулся блогер. */
export function mockReply(taskId: string, patch: { handle: string; sums: number; message?: string; views?: number; day?: number; userId?: string }): Reply {
  const body: Reply = {
    id: newId(),
    state: 'sent',
    channelId: newId(),
    handle: patch.handle,
    price: { amount: `${patch.sums}00`, currency: 'UZS' },
    publishOn: addDays(todayInTashkent(), patch.day ?? 3),
    message: patch.message ?? null,
    createdAt: new Date(Date.now() - 1_000_000 + counter * 1000).toISOString(),
    orderId: null,
    orderState: null,
    blogger: {
      profileId: DEMO_BLOGGER_ID,
      niche: 'Еда и рестораны',
      city: 'Ташкент',
      avatarUrl: null,
      channelUrl: `https://t.me/${patch.handle}`,
      stats: {
        subscribers: (patch.views ?? 12_000) * 4,
        averageViews: patch.views ?? 12_000,
        statsPeriodDays: 30,
        statsPostsCount: 18,
        statsUpdatedAt: new Date().toISOString(),
        statsLevel: 'declared',
      },
      trust: trustFor(DEMO_BLOGGER_ID),
    },
  };
  replies.push({ taskId, userId: patch.userId ?? `user-${patch.handle}`, profileId: DEMO_BLOGGER_ID, body });
  return body;
}

export function seedDemoTasks(): void {
  const cafe = mockTask();
  mockReply(cafe.id, { handle: 'tashkent_taste', sums: 700_000, views: 21_000, message: 'Живу на Чиланзаре, сниму открытие и утренний кофе. Пришлю черновик за день.' });
  mockReply(cafe.id, { handle: 'non_va_choy', sums: 450_000, views: 6_400, day: 5 });
  mockTask({ title: 'Набор на курсы английского', brief: 'Расскажите о наборе на январь, акцент на пробном уроке. Ссылка на запись — в конце.', topic: 'education', bloggersNeeded: 5, budget: { amount: '500000000', currency: 'UZS' }, keepDays: null });
  mockTask({ title: 'Новая коллекция пальто', brief: 'Примерка трёх пальто в Reels, отметка магазина и промокод на скидку.', topic: 'fashion', platform: 'instagram', format: 'video', bloggersNeeded: 1, budget: { amount: '200000000', currency: 'UZS' } });
}

export const taskHandlers = [
  http.post('/api/tasks', async ({ request }) => {
    const who = withRole(request, 'company');
    if ('error' in who) return who.error;
    const company = ownCompanyOf(who.me.id);
    if (!company) return problem(409, 'order.company_profile_required', 'Сначала заполните профиль: блогер увидит его в заявке.');
    if (!company.phone) return problem(409, 'order.company_phone_required', 'Укажите телефон для связи в своём профиле: блогер увидит его в заявке.');
    const body = (await json(request)) as unknown as S['CreateAdTaskRequest'];
    const repeat = tasks.find((t) => t.requestId === body.requestId);
    if (repeat) return HttpResponse.json(view(repeat.body, who.me), { status: 201 });
    const task = mockTask({
      title: body.title,
      brief: body.brief,
      topic: body.topic,
      platform: body.platform,
      format: body.format,
      bloggersNeeded: body.bloggersNeeded,
      budget: body.budget ?? null,
      publishBy: body.publishBy,
      keepDays: body.keepDays ?? null,
      company: { profileId: company.id, name: company.name, industry: company.industry, city: company.city, logoUrl: company.logoUrl ?? null, trust: trustFor(company.id) },
    });
    return HttpResponse.json(view(task, who.me), { status: 201 });
  }),

  http.get('/api/tasks', ({ request }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    const query = new URL(request.url).searchParams;
    const page = Number(query.get('page') ?? 1);
    const list = tasks
      .map((t) => t.body)
      .filter((t) => stateOf(t) === 'open')
      .filter((t) => (!query.get('platform') || t.platform === query.get('platform')) && (!query.get('topic') || t.topic === query.get('topic')));
    const sent = replies.filter((r) => r.userId === who.me.id).length;
    return HttpResponse.json({
      items: list.slice((page - 1) * 20, page * 20).map((t) => view(t, who.me)),
      total: list.length,
      page,
      pageSize: 20,
      repliesLeftToday: Math.max(0, DAILY_LIMIT - sent),
    });
  }),

  http.get('/api/tasks/mine', ({ request }) => {
    const who = withRole(request, 'company');
    if ('error' in who) return who.error;
    return HttpResponse.json(tasks.filter((t) => t.companyUserId === who.me.id).map((t) => view(t.body, who.me)));
  }),

  http.get('/api/tasks/replied', ({ request }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    return HttpResponse.json(tasks.filter((t) => replies.some((r) => r.taskId === t.body.id && r.userId === who.me.id)).map((t) => view(t.body, who.me)));
  }),

  http.get('/api/tasks/:taskId', ({ request, params }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const task = tasks.find((t) => t.body.id === params['taskId'] && (who.user.me.role !== 'company' || t.companyUserId === who.user.me.id));
    return task ? HttpResponse.json(view(task.body, who.user.me)) : notFound();
  }),

  http.post('/api/tasks/:taskId/close', ({ request, params }) => {
    const found = ownTask(request, params['taskId']);
    if ('error' in found) return found.error;
    if (stateOf(found.task.body) !== 'open') return notOpen();
    found.task.body = { ...found.task.body, state: 'closed', closedAt: new Date().toISOString() };
    declineWaiting(found.task.body.id);
    return HttpResponse.json(view(found.task.body, found.me));
  }),

  http.get('/api/tasks/:taskId/replies', ({ request, params }) => {
    const found = ownTask(request, params['taskId']);
    if ('error' in found) return found.error;
    return HttpResponse.json(replies.filter((r) => r.taskId === found.task.body.id && r.body.state !== 'withdrawn').map(replyBody));
  }),

  http.put('/api/tasks/:taskId/my-reply', async ({ request, params }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    const task = tasks.find((t) => t.body.id === params['taskId'])?.body;
    if (!task) return notFound();
    if (stateOf(task) !== 'open') return notOpen();
    const body = (await json(request)) as unknown as S['SaveTaskReplyRequest'];
    const profile = ownBloggerOf(who.me.id);
    const channel = profile?.channels.find((c) => c.id === body.channelId);
    if (!profile || !channel) return invalid('channelId', 'Выберите свою площадку, которая подходит заданию.');
    if (channel.ownership.status !== 'verified') return problem(409, 'task.channel_not_verified', 'Откликаться можно только с подтверждённой площадки.');
    if (!expandRanges(channel.availability ?? []).has(str(body.publishOn))) return invalid('publishOn', 'Этот день не отмечен свободным у площадки.');
    const existing = replies.find((r) => r.taskId === task.id && r.userId === who.me.id);
    if (existing && existing.body.state !== 'sent' && existing.body.state !== 'withdrawn') return decided();
    if (!existing && replies.filter((r) => r.userId === who.me.id).length >= DAILY_LIMIT) {
      return problem(409, 'task.daily_limit', `Сегодня вы уже отправили ${DAILY_LIMIT} откликов. Новые можно отправить завтра.`);
    }
    const saved: Reply = {
      id: existing?.body.id ?? newId(),
      state: 'sent',
      channelId: channel.id,
      handle: channel.handle,
      price: body.price,
      publishOn: body.publishOn,
      message: body.message ?? null,
      createdAt: existing?.body.createdAt ?? new Date().toISOString(),
      orderId: null,
      orderState: null,
      blogger: {
        profileId: profile.id,
        niche: profile.niche,
        city: profile.city,
        avatarUrl: null,
        channelUrl: channel.url,
        stats: channel.stats,
        trust: trustFor(profile.id),
      },
    };
    if (existing) existing.body = saved;
    else replies.push({ taskId: task.id, userId: who.me.id, profileId: profile.id, body: saved });
    return HttpResponse.json(view(task, who.me));
  }),

  http.delete('/api/tasks/:taskId/my-reply', ({ request, params }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    const task = tasks.find((t) => t.body.id === params['taskId'])?.body;
    const reply = replies.find((r) => r.taskId === params['taskId'] && r.userId === who.me.id);
    if (!task || !reply) return problem(404, 'task.reply_not_found', 'Отклик не найден.');
    if (reply.body.state !== 'sent') return decided();
    reply.body = { ...reply.body, state: 'withdrawn' };
    return HttpResponse.json(view(task, who.me));
  }),

  http.post('/api/tasks/:taskId/replies/:replyId/decline', ({ request, params }) => {
    const found = ownTask(request, params['taskId']);
    if ('error' in found) return found.error;
    const reply = replies.find((r) => r.body.id === params['replyId']);
    if (!reply) return problem(404, 'task.reply_not_found', 'Отклик не найден.');
    if (reply.body.state !== 'sent') return decided();
    reply.body = { ...reply.body, state: 'declined' };
    return new HttpResponse(null, { status: 204 });
  }),

  http.post('/api/tasks/:taskId/replies/:replyId/choose', ({ request, params }) => {
    const found = ownTask(request, params['taskId']);
    if ('error' in found) return found.error;
    const { task } = found;
    const reply = replies.find((r) => r.body.id === params['replyId']);
    if (!reply) return problem(404, 'task.reply_not_found', 'Отклик не найден.');
    if (stateOf(task.body) !== 'open') return notOpen();
    if (reply.body.state !== 'sent') return decided();
    const order = placeTaskOrder({ task: task.body, reply: reply.body, bloggerProfileId: reply.profileId, bloggerUserId: reply.userId });
    reply.body = { ...reply.body, state: 'chosen', orderId: order.id };
    const chosen = replies.filter((r) => r.taskId === task.body.id && r.body.state === 'chosen').length;
    if (chosen >= Number(task.body.bloggersNeeded)) {
      task.body = { ...task.body, state: 'filled', closedAt: new Date().toISOString() };
      declineWaiting(task.body.id);
    }
    return HttpResponse.json(order);
  }),
];

function declineWaiting(taskId: string) {
  for (const reply of replies) {
    if (reply.taskId === taskId && reply.body.state === 'sent') reply.body = { ...reply.body, state: 'declined' };
  }
}
