import { useMutation } from '@tanstack/react-query';
import { useMemo, useState } from 'react';
import { MonthCalendar } from '@/entities';
import { addDays, compressDays, expandRanges } from '@/features/profile/calendar';
import { formatLabel } from '@/features/profile/labels';
import { profileApi } from '@/features/profile/profileApi';
import { ApiError } from '@/shared/api/problem';
import { toNumber } from '@/shared/api/required';
import type { AdFormatCode, OwnBloggerProfile } from '@/shared/api/types';
import { daysBetween, formatWeekdayDayMonth, todayInTashkent } from '@/shared/lib/date';
import { plural } from '@/shared/lib/format';
import { Button, Card, FormAlert, Select, UnsavedMark, useToast, useUnsavedChanges } from '@/shared/ui';
import { useProfileCache } from './useProfileCache';

/** Как и на сервере: отмечать можно на год вперёд, не больше 200 отдельных периодов. */
const HORIZON_DAYS = 365;
const MAX_RANGES = 200;
const DAYS = { one: 'день', few: 'дня', many: 'дней' };
const DAYS_DATIVE = { one: 'дню', few: 'дням', many: 'дням' };
const MAX_DAILY = 20;

/** Формат площадки с ценой: для него можно задать «реклам в день» на отдельные дни. */
interface PricedFormat {
  key: string;
  channelId: string;
  format: AdFormatCode;
  label: string;
  usual: number;
  special: Map<string, number>;
}

function pricedFormats(profile: OwnBloggerProfile): PricedFormat[] {
  return profile.channels.flatMap((channel) =>
    channel.prices.map((price) => ({
      key: `${channel.id}:${price.format}`,
      channelId: channel.id,
      format: price.format,
      label: `@${channel.handle} · ${formatLabel(channel.platform, price.format)}`,
      usual: toNumber(price.dailyLimit) ?? 1,
      special: new Map((price.dayLimits ?? []).map((limit) => [limit.day, toNumber(limit.dailyLimit) ?? 1])),
    })),
  );
}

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
  useUnsavedChanges(changed);

  // Для какого формата показываем и меняем «реклам в день» по дням.
  const formats = pricedFormats(profile);
  const [formatKey, setFormatKey] = useState(formats[0]?.key ?? '');
  const chosenFormat = formats.find((f) => f.key === formatKey) ?? formats[0];
  const notes = new Map(
    [...(chosenFormat?.special ?? [])].map(([day, limit]) => [day, { short: `${limit} в день`, full: `реклам в этот день: ${limit}` }]),
  );

  return (
    <Card className="cabinet__section" aria-labelledby="calendar-title">
      <div>
        <div className="form-title-row">
          <h2 id="calendar-title">Календарь</h2>
          <UnsavedMark dirty={changed} />
        </div>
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
        onSelectedChange={(update) => setSelected((picked) => update(picked))}
        label="Свободные даты"
        notes={notes}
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

      {chosenFormat && (
        <DayLimitPanel
          profile={profile}
          formats={formats}
          current={chosenFormat}
          onFormatChange={setFormatKey}
          selected={selected}
          onApplied={() => setSelected(new Set())}
        />
      )}

      <div className="calendar__summary">
        <p className="cabinet__text">
          {nearest
            ? `Свободно ${plural(freeDays.length, DAYS)}, ближайший — ${formatWeekdayDayMonth(nearest)}.`
            : 'Свободных дней нет — компании не смогут предложить вам сделку.'}
        </p>
        {changed && <p className="unsaved-mark">Не забудьте сохранить даты</p>}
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

/**
 * «Реклам в день» на выбранные дни: обычно столько, сколько в прайсе, но на отдельные дни можно меньше или больше.
 * Применяется сразу, отдельно от свободных дат. Уже принятые заказы не меняются.
 */
function DayLimitPanel({
  profile,
  formats,
  current,
  onFormatChange,
  selected,
  onApplied,
}: {
  profile: OwnBloggerProfile;
  formats: PricedFormat[];
  current: PricedFormat;
  onFormatChange: (key: string) => void;
  selected: ReadonlySet<string>;
  onApplied: () => void;
}) {
  const toast = useToast();
  const cache = useProfileCache();
  const [limit, setLimit] = useState('');
  const today = todayInTashkent();
  const days = [...selected].filter((day) => day >= today).sort();

  const apply = useMutation({
    mutationFn: () =>
      profileApi.setDayLimit({
        channelId: current.channelId,
        format: current.format,
        days,
        dailyLimit: limit === '' ? null : Number(limit),
        version: profile.version,
      }),
    onSuccess: (updated) => {
      cache.setProfile(updated);
      const what = limit === '' ? `как в прайсе (${current.usual})` : `по ${limit}`;
      toast.show(`${current.label}: ${plural(days.length, DAYS)} — ${what} в день.`, 'success');
      setLimit('');
      onApplied();
    },
  });
  const conflict = apply.error instanceof ApiError && apply.error.status === 409;

  const options = [
    { value: '', label: `Как в прайсе — ${current.usual}` },
    ...Array.from({ length: MAX_DAILY }, (_, index) => String(index + 1))
      .filter((value) => Number(value) !== current.usual)
      .map((value) => ({ value, label: value })),
  ];
  const upcoming = [...current.special.keys()].filter((day) => day >= today).sort();

  return (
    <section className="day-limits" aria-labelledby="day-limits-title">
      <h3 id="day-limits-title">Сколько реклам в выбранные дни</h3>
      <p className="cabinet__text">
        Обычно — столько, сколько указано в прайсе. Если в какой-то день можете взять меньше или больше, выделите эти дни
        в календаре и выберите число. Сохраняется сразу; уже принятые заказы не меняются.
      </p>
      <div className="day-limits__row">
        {formats.length > 1 && (
          <Select
            label="Площадка и формат"
            value={current.key}
            options={formats.map((f) => ({ value: f.key, label: `${f.label} — ${f.usual} в день` }))}
            onChange={(event) => onFormatChange(event.target.value)}
          />
        )}
        <Select
          label={formats.length > 1 ? 'Реклам в день' : `${current.label}: реклам в день`}
          value={limit}
          options={options}
          onChange={(event) => setLimit(event.target.value)}
        />
        <Button variant="secondary" disabled={days.length === 0} loading={apply.isPending} loadingLabel="Сохраняем" onClick={() => apply.mutate()}>
          {days.length === 0 ? 'Выберите дни в календаре' : `Применить к ${plural(days.length, DAYS_DATIVE)}`}
        </Button>
      </div>
      {apply.isError && (
        <FormAlert>
          {conflict ? (
            <>
              <strong>Профиль изменился в другой вкладке.</strong>
              <Button variant="secondary" onClick={() => void cache.reload()}>
                Загрузить свежую версию
              </Button>
            </>
          ) : (
            <span>{apply.error instanceof ApiError ? apply.error.message : 'Не удалось сохранить.'}</span>
          )}
        </FormAlert>
      )}
      <p className="cabinet__text">
        {upcoming.length === 0
          ? `Особых дней нет: каждый свободный день — ${current.usual} в день.`
          : `Особые дни: ${upcoming
              .slice(0, 6)
              .map((day) => `${formatWeekdayDayMonth(day)} — ${current.special.get(day)}`)
              .join(', ')}${upcoming.length > 6 ? ` и ещё ${upcoming.length - 6}` : ''}. В календаре они подписаны под датой.`}
      </p>
    </section>
  );
}
