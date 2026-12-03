import type { HTMLAttributes } from 'react';

export interface CardProps extends HTMLAttributes<HTMLDivElement> {
  /** panel — главный блок экрана (крупнее радиус, глубже тень); card — второстепенный. */
  level?: 'card' | 'panel';
}

export function Card({ level = 'card', className, ...rest }: CardProps) {
  const classes = ['card', level === 'panel' && 'card--panel', className].filter(Boolean).join(' ');
  return <div {...rest} className={classes} />;
}
