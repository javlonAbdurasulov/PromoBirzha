import { toNumber } from '@/shared/api/required';
import type { AdTask, TaskReply } from '@/shared/api/types';
import { parseDateOnly } from '@/shared/lib/date';
import { plural } from '@/shared/lib/format';
import { formatMoney } from '@/shared/money/formatMoney';
import { formatLabel, PLATFORM_LABEL } from '../profile/labels';

const FOR_BLOGGERS = { one: 'блогера', few: 'блогеров', many: 'блогеров' };
const REPLIES = { one: 'отклик', few: 'отклика', many: 'откликов' };
const dayMonth = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long' });

/** Как в списках: тон ярлыка (`order-status--…`) и подпись. */
export interface Status {
  tone: 'mine' | 'theirs' | 'planned' | 'done' | 'closed';
  label: string;
}

/** «30 декабря» */
export const taskDay = (day: string) => dayMonth.format(parseDateOnly(day));

/** «3 000 000 сум на 5 блогеров» — бюджет всегда на всех, поэтому рядом сразу на скольких. */
const budgetFor = (task: AdTask) => `на ${plural(toNumber(task.bloggersNeeded) ?? 1, FOR_BLOGGERS)}`;
const neededText = (task: AdTask) => `нужно блогеров: ${toNumber(task.bloggersNeeded) ?? 1}`;
/** Без бюджета цену называют блогеры (ADR 0041): тогда рядом — сколько их нужно. */
export const budgetParts = (task: AdTask): [string, string] => (task.budget ? [formatMoney(task.budget), budgetFor(task)] : ['Цену называет блогер', neededText(task)]);
export const budgetText = (task: AdTask) => (task.budget ? budgetParts(task).join(' ') : `Цену называет блогер, ${neededText(task)}`);

export const repliesText = (task: AdTask) => {
  const count = toNumber(task.replies) ?? 0;
  return count === 0 ? 'откликов пока нет' : plural(count, REPLIES);
};

/** «Telegram, пост в канале» */
export function whereText(task: AdTask): string {
  const format = formatLabel(task.platform, task.format);
  // Названия форматов с латиницы (Reels) и «Видео в TikTok» с маленькой буквы не пишем.
  return `${PLATFORM_LABEL[task.platform]}, ${/^[А-Я]/.test(format) ? format.charAt(0).toLowerCase() + format.slice(1) : format}`;
}

/** Состояние задания для компании-владельца. */
export function taskStatus(task: AdTask): Status {
  const waiting = toNumber(task.waiting) ?? 0;
  switch (task.state) {
    case 'open':
      return waiting > 0 ? { tone: 'mine', label: `Ждут решения: ${waiting}` } : { tone: 'theirs', label: 'Ждём отклики' };
    case 'filled':
      return { tone: 'done', label: 'Блогеры выбраны' };
    case 'closed':
      return { tone: 'closed', label: 'Закрыто' };
    case 'expired':
      return { tone: 'closed', label: 'Срок вышел' };
  }
}

/** Что с откликом — словами блогера. */
export function replyStatus(reply: TaskReply, task: AdTask): Status {
  switch (reply.state) {
    case 'sent':
      return task.state === 'open' ? { tone: 'theirs', label: 'Ждём решения компании' } : { tone: 'closed', label: 'Срок задания вышел' };
    case 'chosen':
      return { tone: 'done', label: 'Вас выбрали' };
    case 'declined':
      return { tone: 'closed', label: 'Выбрали не вас' };
    case 'withdrawn':
      return { tone: 'closed', label: 'Вы забрали отклик' };
  }
}
