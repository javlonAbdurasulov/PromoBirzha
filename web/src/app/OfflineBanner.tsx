import { WifiOff } from 'lucide-react';
import { useSyncExternalStore } from 'react';

function subscribe(onChange: () => void) {
  window.addEventListener('online', onChange);
  window.addEventListener('offline', onChange);
  return () => {
    window.removeEventListener('online', onChange);
    window.removeEventListener('offline', onChange);
  };
}

const isOnline = () => navigator.onLine;

/**
 * Пропал интернет — говорим сразу, а не после непонятной ошибки. Списки остаются на экране и сами обновятся,
 * когда связь вернётся; кнопки действий честно ответят «нет связи», а не будут крутиться вечно.
 */
export function OfflineBanner() {
  const online = useSyncExternalStore(subscribe, isOnline, () => true);
  if (online) return null;
  return (
    <div className="offline-banner" role="status">
      <WifiOff size={16} strokeWidth={1.75} aria-hidden="true" />
      Нет интернета. Показываем то, что уже загрузилось; оплаты, заявки и сообщения не отправятся, пока связь не вернётся.
    </div>
  );
}
