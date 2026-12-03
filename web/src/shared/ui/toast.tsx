import { CircleAlert, CircleCheck, Info, X } from 'lucide-react';
import { useCallback, useMemo, useRef, useState, type ReactNode } from 'react';
import { ToastContext, type ToastTone } from './toastContext';

interface ToastItem {
  id: number;
  tone: ToastTone;
  text: string;
}

const AUTO_HIDE_MS = 5000;

const ICONS: Record<ToastTone, ReactNode> = {
  info: <Info size={20} strokeWidth={1.75} />,
  success: <CircleCheck size={20} strokeWidth={1.75} />,
  error: <CircleAlert size={20} strokeWidth={1.75} />,
};

export function ToastProvider({ children }: { children: ReactNode }) {
  const [items, setItems] = useState<ToastItem[]>([]);
  const nextId = useRef(1);

  const dismiss = useCallback((id: number) => {
    setItems((current) => current.filter((item) => item.id !== id));
  }, []);

  const show = useCallback(
    (text: string, tone: ToastTone = 'info') => {
      const id = nextId.current++;
      setItems((current) => [...current, { id, tone, text }]);
      window.setTimeout(() => dismiss(id), AUTO_HIDE_MS);
    },
    [dismiss],
  );

  const api = useMemo(() => ({ show }), [show]);

  return (
    <ToastContext.Provider value={api}>
      {children}
      <div className="toasts" role="region" aria-label="Уведомления" aria-live="polite">
        {items.map((item) => (
          <div key={item.id} className={`toast toast--${item.tone}`} role={item.tone === 'error' ? 'alert' : 'status'}>
            <span className="toast__icon" aria-hidden="true">
              {ICONS[item.tone]}
            </span>
            <span className="toast__text">{item.text}</span>
            <button type="button" className="toast__close" onClick={() => dismiss(item.id)} aria-label="Скрыть уведомление">
              <X size={16} strokeWidth={1.75} aria-hidden="true" />
            </button>
          </div>
        ))}
      </div>
    </ToastContext.Provider>
  );
}
