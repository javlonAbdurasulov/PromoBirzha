import { useMutation } from '@tanstack/react-query';
import { useMemo, useState } from 'react';
import { MonthCalendar } from '@/entities';
import { addDays, compressDays, expandRanges } from '@/features/profile/calendar';
import { profileApi } from '@/features/profile/profileApi';
import { ApiError } from '@/shared/api/problem';
import type { OwnBloggerProfile } from '@/shared/api/types';
import { daysBetween, formatWeekdayDayMonth, todayInTashkent } from '@/shared/lib/date';
import { plural } from '@/shared/lib/format';
import { Button, Card, FormAlert, useToast } from '@/shared/ui';
import { useProfileCache } from './useProfileCache';

/** Как и на сервере: отмечать можно на год вперёд, не больше 200 отдельных периодов. */
const HORIZON_DAYS = 365;
const MAX_RANGES = 200;
const DAYS = { one: 'день', few: 'дня', many: 'дней' };

/** Свободные даты. Сетка сбрасывается, только когда на сервере поменялись сами даты. */
export function CalendarSection({ profile }: { profile: OwnBloggerProfile }) {
  return <Calendar key={JSON.stringify(profile.availability)} profile={profile} />;
}

function Calendar({ profile }: { profile: OwnBloggerProfile }) {
  const toast = useToast();
  const cache = useProfileCache();
  const today = todayInTashkent();
  const lastDay = addDays(today, HORIZON_DAYS);
  const initial = useMemo(() => expandRanges(profile.availability), [profile.availability]);
  const [days, setDays] = useState<Set<string>>(() => new Set(initial));
  const [selected, setSelected] = useState<Set<string>>(() => new Set());

  const upcoming = (set: ReadonlySet<string>) => [...set].filter((day) => day >= today && day <= lastDay).sort();
  const freeDays = upcoming(days);
  const changed = freeDays.join() !== upcoming(initial).join();
  const ranges = compressDays(freeDays);
  const tooFragmented = ranges.length > MAX_RANGES;

  const save = useMutation({
    mutationFn: () => profileApi.replaceAvailability({ ranges, version: profile.version }),
    onSuccess: (updated) => {
      cache.setProfile(updated);
      toast.show('Свободные даты сохранены.', 'success');
    },
  });
  const conflict = save.error instanceof ApiError && save.error.status === 409;

  /** Применить действие к выбранным дням и снять выбор: результат сразу виден в календаре. */
  const act = (next: (current: Set<string>, picked: ReadonlySet<string>) => Set<string>) => {
    setDays((current) => next(current, selected));
    setSelected(new Set());
  };
  const markFree = () =>
    act((current, picked) => {
      const next = new Set(current);
      for (const day of picked) next.add(day);
      return next;
    });
  const markBusy = () =>
    act((current, picked) => {
      const next = new Set(current);
      for (const day of picked) next.delete(day);
      return next;
    });
  // «Все, кроме выбранных» — на весь горизонт: с сегодняшнего дня на год вперёд.
  const allFreeExcept = () => act((_, picked) => new Set(daysBetween(today, lastDay).filter((day) => !picked.has(day))));
  const allBusyExcept = () => act((_, picked) => new Set(picked));

  const nearest = freeDays[0];
  const count = selected.size;

  return (
    <Card className="cabinet__section" aria-labelledby="calendar-title">
      <div>
        <h2 id="calendar-title">Календарь</h2>
        <p className="cabinet__text">
          Залитые дни — свободные: компания выберет день выхода рекламы только из них. Выделите дни щелчком или протяните
          мышью, Shift+щелчок — диапазон. Потом скажите, что с ними сделать. Время — ташкентское.
        </p>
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

      <MonthCalendar
        today={today}
        lastDay={lastDay}
        free={days}
        selected={selected}
        onSelectedChange={(update) => setSelected((current) => update(current))}
        label="Свободные даты"
      />

      <div className="calendar-actions" role="group" aria-label="Что сделать с выбранными днями">
        <p className="calendar-actions__count" aria-live="polite">
          {count === 0 ? 'Выберите дни в календаре' : `Выбрано: ${plural(count, DAYS)}`}
        </p>
        <div className="calendar-actions__buttons">
          <Button variant="secondary" disabled={count === 0} onClick={markFree}>
            Сделать свободными
          </Button>
          <Button variant="secondary" disabled={count === 0} onClick={markBusy}>
            Сделать занятыми
          </Button>
          <Button variant="ghost" disabled={count === 0} onClick={allFreeExcept}>
            Свободны все, кроме выбранных
          </Button>
          <Button variant="ghost" disabled={count === 0} onClick={allBusyExcept}>
            Заняты все, кроме выбранных
          </Button>
          {count > 0 && (
            <Button variant="ghost" onClick={() => setSelected(new Set())}>
              Снять выбор
            </Button>
          )}
        </div>
        <p className="cabinet__text">«Все» — с сегодняшнего дня на год вперёд.</p>
      </div>

      <div className="calendar__summary">
        <p className="cabinet__text">
          {nearest
            ? `Свободно ${plural(freeDays.length, DAYS)}, ближайший — ${formatWeekdayDayMonth(nearest)}.`
            : 'Свободных дней нет — компании не смогут предложить вам сделку.'}
        </p>
        {tooFragmented && (
          <FormAlert>
            Слишком много отдельных периодов ({ranges.length}). Объедините соседние дни — не больше {MAX_RANGES} периодов.
          </FormAlert>
        )}
        <div className="cabinet__actions">
          <Button
            disabled={!changed || tooFragmented}
            loading={save.isPending}
            loadingLabel="Сохраняем"
            onClick={() => save.mutate()}
          >
            Сохранить даты
          </Button>
          {changed && (
            <Button
              variant="ghost"
              onClick={() => {
                setDays(new Set(initial));
                setSelected(new Set());
              }}
            >
              Отменить изменения
            </Button>
          )}
        </div>
      </div>
    </Card>
  );
}
