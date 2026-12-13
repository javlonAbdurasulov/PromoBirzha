import { BadgeCheck, Zap } from 'lucide-react';
import type { BadgeCode } from '@/shared/api/types';
import { BADGES, PUBLIC_BADGES } from './badges';

const ICONS: Partial<Record<BadgeCode, typeof Zap>> = { reliable: BadgeCheck, fastResponder: Zap };

/** Значки для заказчика рядом с доверием: «Надёжный», «Быстро отвечает». Правило — во всплывающей подсказке. */
export function BadgeChips({ badges, className }: { badges: readonly BadgeCode[] | undefined; className?: string }) {
  const shown = (badges ?? []).filter((code) => PUBLIC_BADGES.includes(code));
  if (shown.length === 0) return null;
  return (
    <ul className={`badge-chips${className ? ` ${className}` : ''}`} aria-label="Значки">
      {shown.map((code) => {
        const Icon = ICONS[code] ?? BadgeCheck;
        return (
          <li key={code} className={`badge-chip badge-chip--${code}`} title={BADGES[code].rule}>
            <Icon size={13} strokeWidth={2} aria-hidden="true" />
            {BADGES[code].label}
          </li>
        );
      })}
    </ul>
  );
}
