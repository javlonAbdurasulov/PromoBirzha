import { ChevronLeft, ChevronRight } from 'lucide-react';
import { useEffect, useRef, useState, type KeyboardEvent, type PointerEvent } from 'react';
import { daysBetween, parseDateOnly, toDateOnly } from '@/shared/lib/date';
import './calendar.css';

const WEEKDAYS = ['Пн', 'Вт', 'Ср', 'Чт', 'Пт', 'Сб', 'Вс'];
const monthTitle = new Intl.DateTimeFormat('ru-RU', { month: 'long', year: 'numeric' });
const dayTitle = new Intl.DateTimeFormat('ru-RU', { weekday: 'long', day: 'numeric', month: 'long' });

export interface MonthCalendarProps {
  /** «Сегодня» по Ташкенту: прошлые дни показаны, но недоступны. */
  today: string;
  /** Последний день, который можно отметить (горизонт календаря). */
  lastDay: string;
  /** Свободные дни. Остальные — заняты. */
  free: ReadonlySet<string>;
  /** Сколько месяцев видно рядом. На узком экране они встают друг под другом. */
  months?: number;
  /** Выбранные дни. Без `onSelectedChange` календарь только показывает даты. */
  selected?: ReadonlySet<string>;
  onSelectedChange?: (update: (current: Set<string>) => Set<string>) => void;
  label: string;
  /** Места по дням (ADR 0023): под датой — «2 из 3», день без мест показан занятым. */
  slots?: ReadonlyMap<string, { free: number; total: number }>;
  /** Щелчок по дню со свободным местом (только в режиме просмотра). */
  onPick?: (day: string) => void;
  /** Крупные клетки — для большого календаря во весь экран. */
  large?: boolean;
  /**
   * Короткая пометка под датой (например, «1 в день» у дня с особым числом реклам) и её полный текст для экранного читателя.
   * Без `slots`: там под датой уже места.
   */
  notes?: ReadonlyMap<string, { short: string; full: string }>;
  /** С какого месяца открыть (любой день месяца). По умолчанию — текущий. */
  initialMonth?: string;
  /** Листнули месяц: первый день левого видимого месяца — чтобы другой календарь открылся там же. */
  onMonthChange?: (firstDay: string) => void;
}

function shiftDays(day: string, count: number): string {
  const date = parseDateOnly(day);
  date.setDate(date.getDate() + count);
  return toDateOnly(date);
}

/** Первое число месяца через `offset` месяцев от месяца дня `day`. */
function monthStart(day: string, offset: number): string {
  const date = parseDateOnly(day);
  return toDateOnly(new Date(date.getFullYear(), date.getMonth() + offset, 1));
}

function monthsBetween(from: string, to: string): number {
  const a = parseDateOnly(from);
  const b = parseDateOnly(to);
  return (b.getFullYear() - a.getFullYear()) * 12 + b.getMonth() - a.getMonth();
}

function daysOfMonth(first: string): string[] {
  const start = parseDateOnly(first);
  const days: string[] = [];
  for (const date = new Date(start); date.getMonth() === start.getMonth(); date.setDate(date.getDate() + 1)) {
    days.push(toDateOnly(date));
  }
  return days;
}

/**
 * Календарь свободных дат по месяцам. Свободный день залит цветом и подписан словами — не только цветом.
 * В режиме выбора: щелчок выбирает день, протягивание мышью — несколько подряд, Shift+щелчок — диапазон,
 * стрелки ходят по дням, пробел и Enter выбирают.
 */
export function MonthCalendar({
  today,
  lastDay,
  free,
  months = 2,
  selected,
  onSelectedChange,
  label,
  slots,
  onPick,
  large = false,
  notes,
  initialMonth,
  onMonthChange,
}: MonthCalendarProps) {
  const selectable = Boolean(onSelectedChange);
  const maxOffset = Math.max(0, monthsBetween(today, lastDay) - (months - 1));
  const [offset, setOffsetState] = useState(() =>
    initialMonth ? Math.min(maxOffset, Math.max(0, monthsBetween(today, initialMonth))) : 0,
  );
  const setOffset = (update: (value: number) => number) => {
    const next = update(offset);
    setOffsetState(next);
    onMonthChange?.(monthStart(today, next));
  };
  const rootRef = useRef<HTMLDivElement>(null);
  const drag = useRef<{ mode: 'add' | 'remove' } | null>(null);
  const anchor = useRef<string | null>(null);
  const skipClick = useRef(false);
  const [focusDay, setFocusDay] = useState<string | null>(null);
  const pendingFocus = useRef<string | null>(null);

  const visible = Array.from({ length: months }, (_, index) => monthStart(today, offset + index));
  const firstVisible = visible[0] ?? today;
  const lastVisible = shiftDays(monthStart(today, offset + months), -1);

  const inRange = (day: string) => day >= today && day <= lastDay;
  // Roving tabindex: в календарь попадаем одним Tab — на последний день, где был фокус, иначе на первый доступный.
  const tabbable =
    focusDay && focusDay >= firstVisible && focusDay <= lastVisible && inRange(focusDay)
      ? focusDay
      : (visible.flatMap(daysOfMonth).find(inRange) ?? null);

  const apply = (days: string[], mode: 'add' | 'remove' | 'toggle') =>
    onSelectedChange?.((current) => {
      const next = new Set(current);
      for (const day of days) {
        if (!inRange(day)) continue;
        const add = mode === 'add' || (mode === 'toggle' && !next.has(day));
        if (add) next.add(day);
        else next.delete(day);
      }
      return next;
    });

  // Мышь отпустили где угодно — протягивание закончено.
  useEffect(() => {
    const stop = () => {
      drag.current = null;
    };
    window.addEventListener('pointerup', stop);
    window.addEventListener('pointercancel', stop);
    return () => {
      window.removeEventListener('pointerup', stop);
      window.removeEventListener('pointercancel', stop);
    };
  }, []);

  // Стрелкой ушли за край месяца — после перелистывания фокус встаёт на нужный день.
  useEffect(() => {
    const day = pendingFocus.current;
    if (!day) return;
    pendingFocus.current = null;
    rootRef.current?.querySelector<HTMLButtonElement>(`[data-day="${day}"]`)?.focus();
  }, [offset]);

  const onPointerDown = (event: PointerEvent<HTMLButtonElement>, day: string) => {
    if (event.pointerType !== 'mouse' || event.button !== 0 || !inRange(day)) return;
    skipClick.current = true;
    if (event.shiftKey && anchor.current) {
      apply(daysBetween(anchor.current, day), 'add');
      return;
    }
    const mode = selected?.has(day) ? 'remove' : 'add';
    drag.current = { mode };
    anchor.current = day;
    apply([day], mode);
  };

  const onPointerMove = (event: PointerEvent<HTMLDivElement>) => {
    if (!drag.current) return;
    // elementFromPoint есть не везде (например, в тестовой среде) — тогда просто не протягиваем.
    const target = document.elementFromPoint?.(event.clientX, event.clientY)?.closest<HTMLElement>('[data-day]');
    const day = target?.dataset['day'];
    if (day) apply([day], drag.current.mode);
  };

  // Касание и клавиатура приходят сюда; мышь уже обработана в pointerdown.
  const onClick = (shiftKey: boolean, day: string) => {
    if (skipClick.current) {
      skipClick.current = false;
      return;
    }
    if (shiftKey && anchor.current) apply(daysBetween(anchor.current, day), 'add');
    else apply([day], 'toggle');
    anchor.current = day;
  };

  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    const step = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -7, ArrowDown: 7 }[event.key];
    const current = (event.target as HTMLElement).dataset['day'];
    if (step === undefined || !current) return;
    event.preventDefault();
    const next = shiftDays(current, step);
    if (!inRange(next)) return;
    setFocusDay(next);
    if (next < firstVisible || next > lastVisible) {
      pendingFocus.current = next;
      setOffset((value) => Math.min(maxOffset, Math.max(0, value + (next < firstVisible ? -1 : 1))));
      return;
    }
    rootRef.current?.querySelector<HTMLButtonElement>(`[data-day="${next}"]`)?.focus();
  };

  return (
    <div
      ref={rootRef}
      className={`mcal${selectable ? ' mcal--selectable' : ''}${large ? ' mcal--large' : ''}${onPick ? ' mcal--pickable' : ''}`}
      role="group"
      aria-label={label}
      onPointerMove={selectable ? onPointerMove : undefined}
      onKeyDown={selectable ? onKeyDown : undefined}
    >
      <div className="mcal__nav">
        <button
          type="button"
          className="mcal__arrow"
          aria-label="Предыдущий месяц"
          disabled={offset === 0}
          onClick={() => setOffset((value) => Math.max(0, value - 1))}
        >
          <ChevronLeft size={18} strokeWidth={1.75} aria-hidden="true" />
        </button>
        <button
          type="button"
          className="mcal__arrow"
          aria-label="Следующий месяц"
          disabled={offset >= maxOffset}
          onClick={() => setOffset((value) => Math.min(maxOffset, value + 1))}
        >
          <ChevronRight size={18} strokeWidth={1.75} aria-hidden="true" />
        </button>
      </div>

      <div className="mcal__months">
        {visible.map((first) => (
          <section key={first} className="mcal__month" aria-label={monthTitle.format(parseDateOnly(first))}>
            <h3 className="mcal__title">{monthTitle.format(parseDateOnly(first))}</h3>
            <div className="mcal__grid">
              {WEEKDAYS.map((name) => (
                <span key={name} className="mcal__weekday" aria-hidden="true">
                  {name}
                </span>
              ))}
              {daysOfMonth(first).map((day, index) => {
                const date = parseDateOnly(day);
                const daySlots = slots?.get(day);
                const isFree = slots ? (daySlots?.free ?? 0) > 0 : free.has(day);
                const available = inRange(day);
                const isSelected = selected?.has(day) ?? false;
                const className = [
                  'mcal__day',
                  isFree && available ? 'is-free' : '',
                  isSelected ? 'is-selected' : '',
                  day === today ? 'is-today' : '',
                  available ? '' : 'is-out',
                ]
                  .filter(Boolean)
                  .join(' ');
                const status = !available
                  ? 'недоступно'
                  : daySlots
                    ? daySlots.free > 0
                      ? `свободно ${daySlots.free} из ${daySlots.total}`
                      : 'мест нет'
                    : isFree
                      ? 'свободно'
                      : 'занято';
                const content = (
                  <>
                    {date.getDate()}
                    {daySlots && available && (
                      <small className="mcal__slots" aria-hidden="true">
                        {daySlots.free} из {daySlots.total}
                      </small>
                    )}
                    {!daySlots && available && notes?.has(day) && (
                      <small className="mcal__slots mcal__note" aria-hidden="true">
                        {notes.get(day)?.short}
                      </small>
                    )}
                  </>
                );
                const note = !daySlots && available ? notes?.get(day) : undefined;
                const name = `${dayTitle.format(date)}, ${status}${note ? `, ${note.full}` : ''}`;
                const style = index === 0 ? { gridColumnStart: ((date.getDay() + 6) % 7) + 1 } : undefined;

                return selectable ? (
                  <button
                    key={day}
                    type="button"
                    data-day={day}
                    className={className}
                    style={style}
                    aria-label={name}
                    aria-pressed={isSelected}
                    disabled={!available}
                    tabIndex={day === tabbable ? 0 : -1}
                    onPointerDown={(event) => onPointerDown(event, day)}
                    onClick={(event) => onClick(event.shiftKey, day)}
                    onFocus={() => setFocusDay(day)}
                  >
                    {content}
                  </button>
                ) : onPick && isFree && available ? (
                  <button key={day} type="button" className={className} style={style} aria-label={name} onClick={() => onPick(day)}>
                    {content}
                  </button>
                ) : (
                  <span key={day} className={className} style={style} role="img" aria-label={name}>
                    {content}
                  </span>
                );
              })}
            </div>
          </section>
        ))}
      </div>

      <ul className="mcal__legend" aria-label="Обозначения">
        <li>
          <span className="mcal__swatch mcal__swatch--free" aria-hidden="true" />
          свободно
        </li>
        <li>
          <span className="mcal__swatch" aria-hidden="true" />
          занято
        </li>
        {selectable && (
          <li>
            <span className="mcal__swatch mcal__swatch--selected" aria-hidden="true" />
            выбрано
          </li>
        )}
      </ul>
    </div>
  );
}
