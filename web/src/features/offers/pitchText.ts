import { formatLabel, PLATFORM_LABEL } from '@/features/profile/labels';
import type { Status } from '@/features/tasks/taskText';
import type { Pitch } from '@/shared/api/types';
import { formatWeekdayDayMonth } from '@/shared/lib/date';

/** Что с предложением — глазами того, кто смотрит. */
export function pitchStatus(pitch: Pitch): Status {
  const mine = pitch.closedBy === pitch.viewerSide;
  switch (pitch.state) {
    case 'open':
      return pitch.myTurn ? { tone: 'mine', label: 'Ждёт вашего ответа' } : { tone: 'theirs', label: 'Ждём ответа' };
    case 'accepted':
      return { tone: 'done', label: 'Договорились' };
    case 'declined':
      return { tone: 'closed', label: mine ? 'Вы отказались' : pitch.viewerSide === 'blogger' ? 'Компания отказалась' : 'Блогер передумал' };
    case 'expired':
      return { tone: 'closed', label: 'Срок ответа вышел' };
  }
}

/** «Telegram, пост в канале» */
export function pitchWhere(pitch: Pick<Pitch, 'platform' | 'format'>): string {
  const format = formatLabel(pitch.platform, pitch.format);
  return `${PLATFORM_LABEL[pitch.platform]}, ${/^[А-Я]/.test(format) ? format.charAt(0).toLowerCase() + format.slice(1) : format}`;
}

export const LATER = 'Договоримся позже';

/** «вт, 5 января» или что день ещё не выбрали. */
export const pitchDay = (day: string | null | undefined): string => (day ? formatWeekdayDayMonth(day) : 'Ещё не выбран');

/** Варианты для выбора дня: первым — оставить на потом. */
export const dayOptions = (days: readonly string[]) => [{ value: '', label: LATER }, ...days.map((value) => ({ value, label: formatWeekdayDayMonth(value) }))];
