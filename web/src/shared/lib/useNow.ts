import { useEffect, useState } from 'react';

/** Текущее время, которое обновляется раз в `stepMs`: «осталось 5 ч» не застывает, пока страница открыта. */
export function useNow(stepMs = 60_000): Date {
  const [now, setNow] = useState(() => new Date());
  useEffect(() => {
    const timer = window.setInterval(() => setNow(new Date()), stepMs);
    return () => window.clearInterval(timer);
  }, [stepMs]);
  return now;
}
