import { useId } from 'react';
import { formatDayMonthShort, formatWeekdayShort, parseDateOnly } from '@/shared/lib/date';
import { formatMoneyCompact, type Money } from '@/shared/money/formatMoney';
import './availability.css';

export type DayStatus = 'free' | 'hot' | 'booked';

export interface AvailabilityDay {
  /** Дата без времени (DateOnly по контракту): "2026-12-08". */
  date: string;
  status: DayStatus;
  /** Для «горящих» дат: цена со скидкой и размер скидки. */
  hotPrice?: Money;
  discountPercent?: number;
}

export interface AvailabilityPickerProps {
  days: AvailabilityDay[];
  value: string | null;
  onChange: (date: string) => void;
  legend?: string;
}

const STATUS_TEXT: Record<DayStatus, string> = {
  free: 'свободно',
  hot: 'скидка',
  booked: 'занято',
};

/**
 * Выбор даты выхода поста. В каждой клетке статус написан словами, занятые дни зачёркнуты
 * и недоступны. Под капотом — нативные радиокнопки: стрелки, Tab и экранный читатель работают сами.
 */
export function AvailabilityPicker({
  days,
  value,
  onChange,
  legend = 'Выберите дату выхода поста',
}: AvailabilityPickerProps) {
  const name = useId();
  const hotDay = days.find((day) => day.status === 'hot' && day.discountPercent !== undefined);

  return (
    <fieldset className="avail">
      <legend className="avail__legend">{legend}</legend>
      <div className="avail__days">
        {days.map((day) => {
          const id = `${name}-${day.date}`;
          const selected = value === day.date;
          const booked = day.status === 'booked';
          const label =
            day.status === 'hot' && day.hotPrice ? formatMoneyCompact(day.hotPrice).replace(/\s?сум$/, '') : STATUS_TEXT[day.status];

          return (
            <div key={day.date} className={`avail__day avail__day--${day.status}${selected ? ' is-selected' : ''}`}>
              <input
                id={id}
                className="avail__input"
                type="radio"
                name={name}
                value={day.date}
                checked={selected}
                disabled={booked}
                onChange={() => onChange(day.date)}
              />
              <label htmlFor={id} className="avail__cell">
                <span className="avail__weekday">{formatWeekdayShort(day.date)}</span>
                <span className="avail__number">{parseDateOnly(day.date).getDate()}</span>
                <span className="avail__status">{selected ? 'выбрано' : label}</span>
                <span className="visually-hidden">
                  {`, ${formatDayMonthShort(day.date)}, ${booked ? 'занято' : day.status === 'hot' ? `скидка ${day.discountPercent ?? ''}%` : 'свободно'}`}
                </span>
              </label>
            </div>
          );
        })}
      </div>
      {hotDay && (
        <p className="avail__note">
          {`${formatDayMonthShort(hotDay.date)} — скидка ${hotDay.discountPercent}%: блогер закрывает свободный день.`}
        </p>
      )}
    </fieldset>
  );
}
