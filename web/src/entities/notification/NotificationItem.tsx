import { BadgeCheck, MessageSquareText, Package, Wallet } from 'lucide-react';
import type { ReactNode } from 'react';
import { Link } from 'react-router';
import { formatWhen, KIND_TITLE, notificationHref } from './notificationText';
import type { AppNotification, NotificationKind } from '@/shared/api/types';
import './notification.css';

const ICON: Record<NotificationKind, ReactNode> = {
  orders: <Package size={16} strokeWidth={1.75} aria-hidden="true" />,
  messages: <MessageSquareText size={16} strokeWidth={1.75} aria-hidden="true" />,
  money: <Wallet size={16} strokeWidth={1.75} aria-hidden="true" />,
  profile: <BadgeCheck size={16} strokeWidth={1.75} aria-hidden="true" />,
};

export interface NotificationItemProps {
  notification: AppNotification;
  /** Нажали — отметить прочитанным и, например, закрыть панель. Переход по ссылке делает сам Link. */
  onOpen: (notification: AppNotification) => void;
  /** compact — в панели колокольчика: текст в две строки. */
  compact?: boolean;
}

/** Одно уведомление: что случилось, когда и куда перейти. Непрочитанное — с бирюзовой нитью слева. */
export function NotificationItem({ notification, onOpen, compact = false }: NotificationItemProps) {
  const classes = ['notice', !notification.read && 'notice--unread', compact && 'notice--compact'].filter(Boolean).join(' ');
  return (
    <Link className={classes} to={notificationHref(notification.link)} onClick={() => onOpen(notification)}>
      <span className={`notice__icon notice__icon--${notification.kind}`}>{ICON[notification.kind]}</span>
      <span className="notice__body">
        <span className="notice__title">
          {!notification.read && <span className="visually-hidden">Новое:</span>}
          {!notification.read && ' '}
          {notification.title}
        </span>{' '}
        <span className="notice__text">{notification.text}</span>{' '}
        <span className="notice__meta">
          {KIND_TITLE[notification.kind]}, <time dateTime={notification.createdAt}>{formatWhen(notification.createdAt)}</time>
        </span>
      </span>
    </Link>
  );
}
