import { toNumber } from '@/shared/api/required';
import type { AdReportPeriod } from '@/shared/api/types';
import { pluralWord } from '@/shared/lib/format';
import { formatMoment } from './orderText';

const VIEWS = { one: 'просмотр', few: 'просмотра', many: 'просмотров' };
const number = new Intl.NumberFormat('ru-RU');

export const PERIOD_LABEL: Record<AdReportPeriod['period'], string> = { day: 'Через 24 часа', week: 'Через 7 дней' };

/** «12 480 просмотров»: в отчёте цифра целиком, как на счётчике, без «≈» и «тыс.». */
export function viewsText(period: AdReportPeriod): string | null {
  const views = toNumber(period.views);
  return views === null ? null : `${number.format(views)} ${pluralWord(views, VIEWS)}`;
}

/** Откуда цифра и когда: платформа её не проверяет, и это написано рядом. */
export function sourceText(period: AdReportPeriod): string {
  const proof = period.screenshots.length > 0 ? 'Со слов блогера, есть скриншот' : 'Со слов блогера, без скриншота';
  const at = period.submittedAt ? `, прислано ${formatMoment(period.submittedAt)}` : '';
  const corrected = period.correctedAt ? `, исправлено ${formatMoment(period.correctedAt)}` : '';
  return `${proof}${at}${corrected}`;
}

/** Цифры ещё нет: почему и когда ждать. */
export function waitingText(period: AdReportPeriod, blogger: boolean): string {
  if (period.state === 'missed') return blogger ? 'Вы не прислали цифру вовремя.' : 'Блогер не прислал цифру.';
  if (period.state === 'open') return `Ждём цифру от блогера, до ${formatMoment(period.closesAt)}.`;
  return blogger ? `Можно будет прислать ${formatMoment(period.opensAt)}. Мы напомним.` : `Попросим блогера ${formatMoment(period.opensAt)}.`;
}
