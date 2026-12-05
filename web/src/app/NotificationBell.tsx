import { Bell, Settings } from 'lucide-react';
import { useEffect, useId, useRef, useState } from 'react';
import { Link } from 'react-router';
import { NotificationItem } from '@/entities/notification/NotificationItem';
import { useMarkRead, useNotifications } from '@/features/notifications/useNotifications';
import { Button, Skeleton } from '@/shared/ui';

/** Сколько последних уведомлений видно в панели; остальные — на странице «Уведомления». */
const PANEL_LIMIT = 6;

/**
 * Колокольчик в шапке: счётчик непрочитанных и панель с последними уведомлениями.
 * Панель — раскрывающийся блок, а не меню: внутри ссылки и кнопки, Tab ходит по ним как обычно.
 */
export function NotificationBell() {
  const { query, items, unread } = useNotifications();
  const markRead = useMarkRead();
  const [open, setOpen] = useState(false);
  const panelId = useId();
  const rootRef = useRef<HTMLDivElement>(null);
  const buttonRef = useRef<HTMLButtonElement>(null);

  useEffect(() => {
    if (!open) return;
    const onPointer = (event: PointerEvent) => {
      if (!rootRef.current?.contains(event.target as Node)) setOpen(false);
    };
    const onKey = (event: KeyboardEvent) => {
      if (event.key !== 'Escape') return;
      setOpen(false);
      buttonRef.current?.focus();
    };
    document.addEventListener('pointerdown', onPointer);
    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('pointerdown', onPointer);
      document.removeEventListener('keydown', onKey);
    };
  }, [open]);

  const label = unread > 0 ? `Уведомления, непрочитанных: ${unread}` : 'Уведомления';

  return (
    <div className="bell" ref={rootRef}>
      <button
        ref={buttonRef}
        type="button"
        className="bell__button"
        aria-label={label}
        aria-expanded={open}
        aria-controls={panelId}
        onClick={() => setOpen((value) => !value)}
      >
        <Bell size={18} strokeWidth={1.75} aria-hidden="true" />
        {unread > 0 && (
          <span className="bell__count" aria-hidden="true">
            {unread > 99 ? '99+' : unread}
          </span>
        )}
      </button>

      <section id={panelId} className="bell__panel" hidden={!open} aria-label="Последние уведомления">
        {open && (
          <>
        <header className="bell__head">
          <h2 className="bell__title">Уведомления</h2>
          {unread > 0 && (
            <Button variant="ghost" className="bell__all" onClick={() => markRead.mutate(null)}>
              Прочитать все
            </Button>
          )}
        </header>

        {query.isPending && <Skeleton height={72} />}
        {query.isError && <p className="bell__empty">Не удалось загрузить уведомления. Откройте страницу уведомлений, чтобы повторить.</p>}
        {query.isSuccess && items.length === 0 && (
          <p className="bell__empty">Здесь появятся новые заказы, сообщения и движения денег.</p>
        )}
        {items.length > 0 && (
          <ul className="bell__list">
            {items.slice(0, PANEL_LIMIT).map((notification) => (
              <li key={notification.id}>
                <NotificationItem
                  compact
                  notification={notification}
                  onOpen={(opened) => {
                    if (!opened.read) markRead.mutate([opened.id]);
                    setOpen(false);
                  }}
                />
              </li>
            ))}
          </ul>
        )}

        <footer className="bell__foot">
          <Link to="/notifications" onClick={() => setOpen(false)}>
            Все уведомления
          </Link>
          <Link to="/settings/notifications" className="bell__settings" onClick={() => setOpen(false)}>
            <Settings size={14} strokeWidth={1.75} aria-hidden="true" />
            Куда присылать
          </Link>
        </footer>
          </>
        )}
      </section>
    </div>
  );
}
