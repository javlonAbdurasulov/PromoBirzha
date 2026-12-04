import { CircleAlert, CircleCheck } from 'lucide-react';
import type { ReactNode } from 'react';

export interface FormAlertProps {
  tone?: 'error' | 'success';
  children: ReactNode;
}

/** Сообщение над формой: ошибка, не привязанная к полю, или итог действия. */
export function FormAlert({ tone = 'error', children }: FormAlertProps) {
  return (
    <div className={`form-alert form-alert--${tone}`} role={tone === 'error' ? 'alert' : 'status'}>
      {tone === 'error' ? (
        <CircleAlert size={20} strokeWidth={1.75} aria-hidden="true" />
      ) : (
        <CircleCheck size={20} strokeWidth={1.75} aria-hidden="true" />
      )}
      <div className="form-alert__text">{children}</div>
    </div>
  );
}
