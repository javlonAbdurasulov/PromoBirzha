import { MessageSquareText, Receipt, ShieldCheck, Image as ImageIcon } from 'lucide-react';
import type { ReactNode } from 'react';
import type { StatsVerification } from './types';

const LEVELS: Record<StatsVerification, { text: string; hint: string; icon: ReactNode }> = {
  declared: {
    text: 'со слов блогера',
    hint: 'Блогер указал цифру сам, платформа её ещё не проверяла.',
    icon: <MessageSquareText size={14} strokeWidth={1.75} aria-hidden="true" />,
  },
  screenshots: {
    text: 'по скриншотам',
    hint: 'Модератор сверил цифру со скриншотами и записью экрана статистики.',
    icon: <ImageIcon size={14} strokeWidth={1.75} aria-hidden="true" />,
  },
  verified: {
    text: 'проверено платформой',
    hint: 'Платформа сама получает статистику с площадки и регулярно её обновляет.',
    icon: <ShieldCheck size={14} strokeWidth={1.75} aria-hidden="true" />,
  },
  deals: {
    text: 'подтверждено сделками',
    hint: 'Столько в среднем набирала реклама, размещённая через ПромоБиржу.',
    icon: <Receipt size={14} strokeWidth={1.75} aria-hidden="true" />,
  },
};

/** Откуда взялась цифра охвата. Показывается рядом с цифрой всегда. */
export function VerificationBadge({ level }: { level: StatsVerification }) {
  const { text, hint, icon } = LEVELS[level];
  return (
    <span className={`verify verify--${level}`} title={hint}>
      {icon}
      {text}
    </span>
  );
}
