import { ArrowLeft } from 'lucide-react';
import type { MouseEvent } from 'react';
import { Link, useLocation, useNavigate } from 'react-router';
import { readBack } from './backState';

interface BackLinkProps {
  /** Куда вести, если страницу открыли по прямой ссылке: раздел, в котором она лежит. */
  to: string;
  label: string;
}

/**
 * «← Каталог» над заголовком вложенной страницы. Нужна на телефоне и в приложении с главного экрана,
 * где нет кнопки браузера. Пришли со страницы сайта — возвращаемся назад по истории (с прокруткой и фильтрами),
 * открыли по ссылке — ведём в раздел `to`. Разделам верхнего уровня и окнам такая кнопка не нужна.
 */
export function BackLink({ to, label }: BackLinkProps) {
  const location = useLocation();
  const navigate = useNavigate();
  const back = readBack(location.state);
  const target = back ?? { to, label };
  const historyIndex = (window.history.state as { idx?: number } | null)?.idx ?? 0;

  const onClick = (event: MouseEvent<HTMLAnchorElement>) => {
    // Новая вкладка, ctrl/cmd-щелчок — пусть работает обычная ссылка.
    if (!back || historyIndex === 0 || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    void navigate(-1);
  };

  return (
    <Link className="back-link" to={target.to} onClick={onClick}>
      <ArrowLeft size={16} strokeWidth={1.75} aria-hidden="true" />
      {target.label}
    </Link>
  );
}
