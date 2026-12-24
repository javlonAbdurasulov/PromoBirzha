import { http, HttpResponse } from 'msw';
import type { components } from '@/shared/api/schema';
import { caller, json, problem, unauthorized } from './auth';
import { attachFiles, attachmentOf, seedReadyFile } from './files';
import { completedOrdersOf, MOCK_BLOGGER_ID, MOCK_COMPANY_ID, orderFor } from './payments';

/** Заглушки отчёта по рекламе (ADR 0038): те же сроки, что на сервере. Состояние в памяти. */
type S = components['schemas'];
type Period = 'day' | 'week';

const HOUR = 3_600_000;
const DAY = 24 * HOUR;
const OPENS: Record<Period, number> = { day: DAY, week: 7 * DAY };
const CLOSES: Record<Period, number> = { day: 3 * DAY, week: 14 * DAY };

let numbers = new Map<string, { views: number; fileIds: string[]; submittedAt: string; correctedAt: string | null }>();

export function resetReportMocks(): void {
  numbers = new Map();
}

/** Для тестов и демо: блогер уже прислал цифру. */
export function mockReport(orderId: string, period: Period, views: number, { fileIds = [], hoursAgo = 48 }: { fileIds?: string[]; hoursAgo?: number } = {}): void {
  numbers.set(`${orderId}:${period}`, { views, fileIds, submittedAt: new Date(Date.now() - hoursAgo * HOUR).toISOString(), correctedAt: null });
}

export function seedDemoReports(): void {
  const done = completedOrdersOf(MOCK_COMPANY_ID).find((order) => order.publishedAt);
  if (done) mockReport(done.id, 'day', 12_480, { fileIds: [seedReadyFile(MOCK_BLOGGER_ID, 'reportProof', 'Просмотры за сутки.png', 'image/png')], hoursAgo: 150 });
}

function respond(order: S['OrderResponse'], side: 'company' | 'blogger'): S['AdReportResponse'] {
  if (!order.publishedAt) return { orderId: order.id, periods: [] };
  const published = Date.parse(order.publishedAt);
  const accepts = ['published', 'completed', 'disputed'].includes(order.status);
  const periods: Period[] = order.format === 'story' ? ['day'] : ['day', 'week'];
  return {
    orderId: order.id,
    periods: periods.map((period) => {
      const number = numbers.get(`${order.id}:${period}`);
      const opens = published + OPENS[period];
      const closes = published + CLOSES[period];
      const now = Date.now();
      const state = number ? 'submitted' : !accepts || now >= closes ? 'missed' : now >= opens ? 'open' : 'upcoming';
      const correctable = number !== undefined && now < Date.parse(number.submittedAt) + DAY;
      return {
        period,
        state,
        opensAt: new Date(opens).toISOString(),
        closesAt: new Date(closes).toISOString(),
        views: number?.views ?? null,
        submittedAt: number?.submittedAt ?? null,
        correctedAt: number?.correctedAt ?? null,
        canSubmit: accepts && side === 'blogger' && (state === 'open' || correctable),
        screenshots: (number?.fileIds ?? []).map(attachmentOf).filter((file) => file !== null),
      };
    }),
  };
}

const notFound = () => problem(404, 'order.not_found', 'Заказ не найден.');

export const reportHandlers = [
  http.get('/api/orders/:orderId/report', ({ request, params }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const found = orderFor(String(params['orderId']), who.user.me.id);
    return found ? HttpResponse.json(respond(found.order, found.side)) : notFound();
  }),
  http.put('/api/orders/:orderId/report/:period', async ({ request, params }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const found = orderFor(String(params['orderId']), who.user.me.id);
    const period = String(params['period']);
    if (!found || found.side !== 'blogger' || (period !== 'day' && period !== 'week')) return notFound();
    const body = await json(request);
    const views = Number(body['views']);
    const fileIds = (body['fileIds'] as string[] | null) ?? [];
    const slot = respond(found.order, 'blogger').periods.find((item) => item.period === period);
    if (!slot?.canSubmit) return problem(409, 'report.too_early', 'Срок ещё не прошёл: цифры можно прислать позже.');
    const day = numbers.get(`${found.order.id}:day`);
    if (period === 'week' && day && views < day.views) {
      const message = `За 7 дней не может быть меньше, чем за 24 часа: там ${day.views.toLocaleString('ru-RU')}.`;
      return problem(400, 'validation.failed', 'Проверьте поля формы.', { views: [message] });
    }
    const key = `${found.order.id}:${period}`;
    const failed = attachFiles(who.user.me.id, fileIds, 'reportProof', key);
    if (failed) return failed;
    const previous = numbers.get(key);
    const now = new Date().toISOString();
    numbers.set(key, { views, fileIds, submittedAt: previous?.submittedAt ?? now, correctedAt: previous ? now : null });
    return HttpResponse.json(respond(found.order, 'blogger'));
  }),
];
