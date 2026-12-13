import type { OwnBloggerProfile } from '@/shared/api/types';
import { todayInTashkent } from '@/shared/lib/date';
import { statsAreStale } from './stats';

export interface CompletenessItem {
  key: string;
  label: string;
  /** Зачем это заказчику — одной фразой. */
  why: string;
  done: boolean;
  /** Раздел кабинета, где это заполняют. */
  to: string;
}

/**
 * Насколько заполнен профиль (ADR 0028): простой список того, что заказчик видит в профиле и по чему выбирает.
 * Процент — доля выполненных пунктов, без весов: блогер сразу видит, что добавить.
 */
export function profileCompleteness(profile: OwnBloggerProfile, now: Date = new Date()): { percent: number; items: CompletenessItem[] } {
  const today = todayInTashkent(now);
  const priced = profile.channels.some((channel) => channel.prices.length > 0);
  const items: CompletenessItem[] = [
    { key: 'avatar', label: 'Фото профиля', why: 'Строку с фото замечают в каталоге.', done: Boolean(profile.avatarUrl), to: '/blogger' },
    { key: 'cover', label: 'Обложка', why: 'Первое, что видит заказчик в профиле.', done: Boolean(profile.coverUrl), to: '/blogger' },
    { key: 'about', label: 'О себе', why: 'Чем полезна реклама у вас и какая аудитория.', done: Boolean(profile.about?.trim()), to: '/blogger' },
    { key: 'topics', label: 'Тематики', why: 'По ним вас находят в каталоге и на главной.', done: profile.topics.length > 0, to: '/blogger' },
    { key: 'city', label: 'Город', why: 'Заказчики часто ищут блогеров своего города.', done: Boolean(profile.city?.trim()), to: '/blogger' },
    {
      key: 'languages',
      label: 'Язык контента',
      why: 'Заказчики выбирают блогеров по языку аудитории.',
      done: (profile.languages ?? []).length > 0,
      to: '/blogger',
    },
    { key: 'channel', label: 'Площадка', why: 'Без площадки вас нет в каталоге.', done: profile.channels.length > 0, to: '/blogger/channels' },
    { key: 'price', label: 'Цена хотя бы одного формата', why: 'В каталоге показываются только блогеры с ценой.', done: priced, to: '/blogger/channels' },
    {
      key: 'dates',
      label: 'Свободные даты',
      why: 'Заказчик выбирает день выхода только из отмеченных.',
      done: profile.availability.some((range) => range.to >= today),
      to: '/blogger/calendar',
    },
    {
      key: 'ownership',
      label: 'Подтверждённый аккаунт',
      why: 'Такие аккаунты стоят в каталоге выше.',
      done: profile.channels.some((channel) => channel.ownership.status === 'verified'),
      to: '/blogger/channels',
    },
    {
      key: 'fresh',
      label: 'Свежие цифры охвата',
      why: 'Цифрам старше 30 дней заказчики доверяют меньше.',
      done: profile.channels.length > 0 && profile.channels.every((channel) => !statsAreStale(channel.stats, now)),
      to: '/blogger/channels',
    },
  ];
  const done = items.filter((item) => item.done).length;
  return { percent: Math.round((done / items.length) * 100), items };
}
