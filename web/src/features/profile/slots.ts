import { toNumber } from '@/shared/api/required';
import type { PriceInfo, PublicBloggerProfile } from '@/shared/api/types';
import { expandRanges } from './calendar';

/** Что из прайса нужно для мест в дне. */
type Limits = Pick<PriceInfo, 'format'> & Partial<Pick<PriceInfo, 'dailyLimit' | 'dayLimits'>>;

/** Места в дне для одной площадки и формата: сколько свободно из скольких (ADR 0023). */
export interface DaySlots {
  free: number;
  total: number;
}

/**
 * Свободные места по дням для площадки и формата: день отмечен свободным у этой площадки и блогер ещё может взять
 * рекламу этого формата (сколько в день — задаёт сам блогер, занятое считает сервер). Сегодня — тоже можно, прошлое — нет.
 */
export function slotsFor(profile: PublicBloggerProfile, channelId: string, price: Limits, today: string): Map<string, DaySlots> {
  const limitOn = dailyLimitOn(price);
  const taken = new Map<string, number>();
  for (const booked of profile.booked ?? []) {
    if (booked.channelId === channelId && booked.format === price.format) taken.set(booked.day, toNumber(booked.taken) ?? 0);
  }

  // Даты у каждой площадки свои (ADR 0033); старый ответ без дат площадки — общие даты профиля.
  const channel = profile.channels.find((c) => c.id === channelId);
  const slots = new Map<string, DaySlots>();
  for (const day of expandRanges(channel?.availability ?? profile.availability)) {
    if (day < today) continue;
    const total = limitOn(day);
    slots.set(day, { free: Math.max(0, total - (taken.get(day) ?? 0)), total });
  }
  return slots;
}

/** Дни, где есть хотя бы одно место, по порядку. */
export const freeDays = (slots: ReadonlyMap<string, DaySlots>): string[] =>
  [...slots].filter(([, day]) => day.free > 0).map(([day]) => day).sort();

/** «свободно 2 из 3» или «мест нет». */
export const slotsText = (slots: DaySlots): string => (slots.free > 0 ? `свободно ${slots.free} из ${slots.total}` : 'мест нет');

/** Сколько реклам формата блогер берёт в день: особое число на этот день, иначе из прайса. */
export function dailyLimitOn(price: Omit<Limits, 'format'>): (day: string) => number {
  const usual = Math.max(1, toNumber(price.dailyLimit) ?? 1);
  const special = new Map((price.dayLimits ?? []).map((limit) => [limit.day, toNumber(limit.dailyLimit) ?? usual]));
  return (day) => special.get(day) ?? usual;
}

/** У формата есть дни, где реклам в день не столько, сколько в прайсе. */
export const hasSpecialDays = (price: PriceInfo): boolean => (price.dayLimits ?? []).length > 0;
