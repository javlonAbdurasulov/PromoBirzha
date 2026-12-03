import { CalendarSearch, Check, Copy, TriangleAlert } from 'lucide-react';
import { useState, type ReactNode } from 'react';
import type { ApiError } from '@/shared/api/problem';
import { Button } from './Button';

/** Правило проекта: у каждого экрана три состояния — загрузка, пусто, ошибка. */

export interface EmptyStateProps {
  title: string;
  description?: string;
  icon?: ReactNode;
  action?: ReactNode;
}

/** Пустой экран — это приглашение к действию, а не грустная картинка. */
export function EmptyState({ title, description, icon, action }: EmptyStateProps) {
  return (
    <div className="state">
      <span className="state__icon" aria-hidden="true">
        {icon ?? <CalendarSearch size={22} strokeWidth={1.75} />}
      </span>
      <h3 className="state__title">{title}</h3>
      {description && <p className="state__text">{description}</p>}
      {action && <div className="state__actions">{action}</div>}
    </div>
  );
}

export interface ErrorStateProps {
  error: ApiError;
  title?: string;
  onRetry?: () => void;
}

/** Ошибка с кодом для поддержки: это traceId, по которому запрос находится в Seq. */
export function ErrorState({ error, title = 'Не удалось получить данные', onRetry }: ErrorStateProps) {
  const [copied, setCopied] = useState(false);

  const copyCode = async () => {
    if (!error.traceId) return;
    try {
      await navigator.clipboard.writeText(error.traceId);
      setCopied(true);
    } catch {
      setCopied(false);
    }
  };

  return (
    <div className="state state--error" role="alert">
      <span className="state__icon" aria-hidden="true">
        <TriangleAlert size={22} strokeWidth={1.75} />
      </span>
      <h3 className="state__title">{title}</h3>
      <p className="state__text">{error.message}</p>
      {error.traceId && (
        <p className="state__code">
          Код для поддержки: <code>{error.traceId}</code>
        </p>
      )}
      <div className="state__actions">
        {onRetry && (
          <Button variant="secondary" onClick={onRetry}>
            Попробовать ещё раз
          </Button>
        )}
        {error.traceId && (
          <Button
            variant="ghost"
            onClick={copyCode}
            icon={copied ? <Check size={16} strokeWidth={1.75} /> : <Copy size={16} strokeWidth={1.75} />}
          >
            {copied ? 'Код скопирован' : 'Скопировать код'}
          </Button>
        )}
      </div>
    </div>
  );
}
