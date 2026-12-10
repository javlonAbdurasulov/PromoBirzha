import { useLocation } from 'react-router';

/** Куда вернуться и как это место назвать: «Каталог», «Заказы». */
export interface BackTarget {
  to: string;
  label: string;
}

export function readBack(state: unknown): BackTarget | null {
  if (typeof state !== 'object' || state === null || !('back' in state)) return null;
  const back = (state as { back: unknown }).back;
  if (typeof back !== 'object' || back === null) return null;
  const { to, label } = back as Record<string, unknown>;
  // Только адрес внутри сайта: «//host» — это уже чужой сайт.
  if (typeof to !== 'string' || typeof label !== 'string' || !to.startsWith('/') || to.startsWith('//')) return null;
  return { to, label };
}

/**
 * state для ссылки «вглубь»: открытая страница покажет «← {label}» и вернёт сюда же, вместе с фильтрами из адреса.
 * `<Link to="/bloggers/1" state={back}>`.
 */
export function useBackState(label: string): { back: BackTarget } {
  const location = useLocation();
  return { back: { to: `${location.pathname}${location.search}`, label } };
}
