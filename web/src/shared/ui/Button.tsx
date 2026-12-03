import type { ButtonHTMLAttributes, ReactNode } from 'react';
import { Spinner } from './Spinner';

type Variant = 'primary' | 'secondary' | 'ghost' | 'danger';

export interface ButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: Variant;
  /** Пока идёт запрос: кнопка заблокирована, ширина не меняется — защита от двойного «Оплатить». */
  loading?: boolean;
  /** Подпись для экранного читателя на время загрузки, например «Отправляем отклик». */
  loadingLabel?: string;
  icon?: ReactNode;
  fullWidth?: boolean;
}

export function Button({
  variant = 'primary',
  loading = false,
  loadingLabel = 'Выполняется',
  icon,
  fullWidth = false,
  disabled,
  type = 'button',
  className,
  children,
  ...rest
}: ButtonProps) {
  const classes = ['btn', `btn--${variant}`, fullWidth && 'btn--full', className].filter(Boolean).join(' ');
  return (
    <button {...rest} type={type} className={classes} disabled={disabled || loading} aria-busy={loading || undefined}>
      <span className="btn__label">
        {icon}
        {children}
      </span>
      {loading && (
        <span className="btn__spinner">
          <Spinner size={18} label={loadingLabel} />
        </span>
      )}
    </button>
  );
}
