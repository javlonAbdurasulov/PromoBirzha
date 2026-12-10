import { toNumber } from '@/shared/api/required';
import type { PriceInfo, PublicBloggerProfile } from '@/shared/api/types';
import { expandRanges } from './calendar';

/** Места в дне для одной площадки и формата: сколько свободно из скольких (ADR 0023). */
export interface DaySlots {
  free: number;
  total: number;
}

/**
 * Свободные места по дням для площадки и формата: день отмечен у блогера свободным и он ещё может взять
 * рекламу этого формата (сколько в день — задаёт сам блогер, занятое считает сервер). Сегодня и раньше — не в счёт.
 */
export function slotsFor(profile: PublicBloggerProfile, channelId: string, price: PriceInfo, today: string): Map<string, DaySlots> {
  const total = Math.max(1, toNumber(price.dailyLimit) ?? 1);
  const taken = new Map<string, number>();
  for (const booked of profile.booked ?? []) {
    if (booked.channelId === channelId && booked.format === price.format) taken.set(booked.day, toNumber(booked.taken) ?? 0);
  }

  const slots = new Map<string, DaySlots>();
  for (const day of expandRanges(profile.availability)) {
    if (day <= today) continue;
    slots.set(day, { free: Math.max(0, total - (taken.get(day) ?? 0)), total });
  }
  return slots;
}

/** Дни, где есть хотя бы одно место, по порядку. */
export const freeDays = (slots: ReadonlyMap<string, DaySlots>): string[] =>
  [...slots].filter(([, day]) => day.free > 0).map(([day]) => day).sort();

/** «свободно 2 из 3» или «мест нет». */
export const slotsText = (slots: DaySlots): string => (slots.free > 0 ? `свободно ${slots.free} из ${slots.total}` : 'мест нет');
