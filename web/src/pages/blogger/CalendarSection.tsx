import { useMutation } from '@tanstack/react-query';
import { useMemo, useState } from 'react';
import { addDays, compressDays, expandRanges, formatRange, monthDays, todayIn } from '@/features/profile/calendar';
import { profileApi } from '@/features/profile/profileApi';
import { ApiError } from '@/shared/api/problem';
import type { OwnBloggerProfile } from '@/shared/api/types';
import { parseDateOnly } from '@/shared/lib/date';
import { Button, Card, FormAlert, useToast } from '@/shared/ui';
import { useProfileCache } from './useProfileCache';

const MONTHS_SHOWN = 3;
const WEEKDAYS = ['Пн', 'Вт', 'Ср', 'Чт', 'Пт', 'Сб', 'Вс'];
const monthTitle = new Intl.DateTimeFormat('ru-RU', { month: 'long', year: 'numeric' });
const dayTitle = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', weekday: 'long' });

/** Свободные даты. Сетка сбрасывается, только когда на сервере поменялись сами даты. */
export function CalendarSection({ profile }: { profile: OwnBloggerProfile }) {
  return <Calendar key={JSON.stringify(profile.availability)} profile={profile} />;
}

function firstOfNextMonth(day: string): string {
  const date = parseDateOnly(day);
  return addDays(day, monthDays(day).length - date.getDate() + 1);
}

function Calendar({ profile }: { profile: OwnBloggerProfile }) {
  const toast = useToast();
  const cache = useProfileCache();
  const today = todayIn(profile.timeZone);
  const initial = useMemo(() => expandRanges(profile.availability), [profile.availability]);
  // Дни за пределами трёх видимых месяцев остаются в наборе: их не теряем при сохранении.
  const [days, setDays] = useState<Set<string>>(() => new Set(initial));

  const months = useMemo(() => {
    const list: string[] = [today];
    let current = today;
    for (let i = 1; i < MONTHS_SHOWN; i++) {
      current = firstOfNextMonth(current);
      list.push(current);
    }
    return list;
  }, [today]);

  const upcoming = (set: Set<string>) => [...set].filter((day) => day >= today).sort();
  const changed = upcoming(days).join() !== upcoming(initial).join();
  const ranges = compressDays(upcoming(days));

  const save = useMutation({
    mutationFn: () => profileApi.replaceAvailability({ ranges, version: profile.version }),
    onSuccess: (updated) => {
      cache.setProfile(updated);
      toast.show('Свободные даты сохранены.', 'success');
    },
  });

  const conflict = save.error instanceof ApiError && save.error.status === 409;

  const toggle = (day: string) =>
    setDays((current) => {
      const next = new Set(current);
      if (next.has(day)) next.delete(day);
      else next.add(day);
      return next;
    });

  return (
    <Card className="cabinet__section" aria-labelledby="calendar-title">
      <div className="cabinet__section-head">
        <div>
          <h2 id="calendar-title">Свободные даты</h2>
          <p className="cabinet__text">
            Отметьте дни, когда готовы выпустить рекламу. Заказчик выберет дату только из них. Даты — по вашему часовому поясу.
          </p>
        </div>
      </div>

      {save.isError && (
        <FormAlert>
          {conflict ? (
            <>
              <strong>Профиль изменился в другой вкладке.</strong>
              <span>Загрузите свежую версию и отметьте даты заново.</span>
              <Button variant="secondary" onClick={() => void cache.reload()}>
                Загрузить свежую версию
              </Button>
            </>
          ) : (
            <span>{save.error instanceof ApiError ? save.error.message : 'Не удалось сохранить даты.'}</span>
          )}
        </FormAlert>
      )}

      <div className="calendar">
        {months.map((anyDay) => {
          const cells = monthDays(anyDay);
          return (
            <section key={anyDay} className="calendar__month" aria-label={monthTitle.format(parseDateOnly(anyDay))}>
              <h3 className="calendar__title">{monthTitle.format(parseDateOnly(anyDay))}</h3>
              <div className="calendar__grid" role="group">
                {WEEKDAYS.map((name) => (
                  <span key={name} className="calendar__weekday" aria-hidden="true">
                    {name}
                  </span>
                ))}
                {cells.map((cell, index) => {
                  const past = cell.day < today;
                  const free = days.has(cell.day);
                  return (
                    <button
                      key={cell.day}
                      type="button"
                      className="calendar__day"
                      style={index === 0 ? { gridColumnStart: cell.weekday + 1 } : undefined}
                      aria-pressed={free}
                      aria-label={dayTitle.format(parseDateOnly(cell.day))}
                      disabled={past}
                      onClick={() => toggle(cell.day)}
                    >
                      {Number(cell.day.slice(8))}
                    </button>
                  );
                })}
              </div>
            </section>
          );
        })}
      </div>

      <div className="calendar__summary">
        {ranges.length === 0 ? (
          <p className="cabinet__text">Свободных дат нет — заказчики не смогут предложить вам сделку.</p>
        ) : (
          <p className="cabinet__text">
            Свободны: {ranges.slice(0, 6).map(formatRange).join(', ')}
            {ranges.length > 6 && ` и ещё ${ranges.length - 6}`}
          </p>
        )}
        <div className="cabinet__actions">
          <Button disabled={!changed} loading={save.isPending} loadingLabel="Сохраняем" onClick={() => save.mutate()}>
            Сохранить даты
          </Button>
          {changed && (
            <Button variant="ghost" onClick={() => setDays(new Set(initial))}>
              Отменить изменения
            </Button>
          )}
        </div>
      </div>
    </Card>
  );
}
