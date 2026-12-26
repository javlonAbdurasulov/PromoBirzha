import { useMutation } from '@tanstack/react-query';
import { Copy, Tag } from 'lucide-react';
import { useMemo, useState } from 'react';
import { Link } from 'react-router';
import { MonthCalendar } from '@/entities';
import { addDays, compressDays, expandRanges } from '@/features/profile/calendar';
import { formatLabel, PLATFORM_LABEL } from '@/features/profile/labels';
import { profileApi } from '@/features/profile/profileApi';
import { ApiError } from '@/shared/api/problem';
import { toNumber } from '@/shared/api/required';
import type { AdFormatCode, OwnBloggerProfile, OwnChannel } from '@/shared/api/types';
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

/** Свободные даты площадки «как было на сервере»: старый ответ без дат у площадки — общие даты профиля. */
const savedDaysOf = (profile: OwnBloggerProfile, channel: OwnChannel) => expandRanges(channel.availability ?? profile.availability);

/**
 * Свободные даты — у каждой площадки свои (ADR 0033): в Instagram блогер может быть свободен, а в Telegram — нет.
 * Сетка сбрасывается, только когда на сервере поменялись сами даты.
 */
export function CalendarSection({ profile }: { profile: OwnBloggerProfile }) {
  if (profile.channels.length === 0) {
    return (
      <Card className="cabinet__section" aria-labelledby="calendar-title">
        <h2 id="calendar-title">Календарь</h2>
        <p className="cabinet__text">
          Свободные даты задаются для каждой площадки отдельно. Сначала добавьте площадку в разделе «Площадки и цены».
        </p>
        <div>
          <Link className="btn btn--secondary" to="/blogger/channels">
            <span className="btn__label">К площадкам</span>
          </Link>
        </div>
      </Card>
    );
  }
  const savedKey = JSON.stringify([profile.availability, profile.channels.map((channel) => [channel.id, channel.availability])]);
  return <Calendar key={savedKey} profile={profile} />;
}

function Calendar({ profile }: { profile: OwnBloggerProfile }) {
  const toast = useToast();
  const cache = useProfileCache();
  const today = todayInTashkent();
  const lastDay = addDays(today, HORIZON_DAYS);
  const channels = profile.channels;
  const upcoming = (set: ReadonlySet<string>) => [...set].filter((day) => day >= today && day <= lastDay).sort();

  const initial = useMemo(() => new Map(channels.map((channel) => [channel.id, savedDaysOf(profile, channel)])), [channels, profile]);
  // Черновик дат по каждой площадке: можно переключаться между площадками, не теряя отмеченного.
  const [drafts, setDrafts] = useState<Map<string, Set<string>>>(() => new Map([...initial].map(([id, days]) => [id, new Set(days)])));
  // Открываем на основной площадке; у неё нет цен — на первой, где даты можно отмечать.
  const [channelId, setChannelId] = useState(() => {
    const primary = channels.find((c) => c.id === profile.primaryChannelId) ?? channels[0];
    return (primary && hasPrices(primary) ? primary : (channels.find(hasPrices) ?? primary))?.id ?? '';
  });
  const [selected, setSelected] = useState<Set<string>>(() => new Set());
  const [copyFrom, setCopyFrom] = useState('');

  const channel = channels.find((c) => c.id === channelId) ?? (channels[0] as OwnChannel);
  // Без цены площадку не заказать, поэтому и свободные даты у неё не отмечаем: сначала прайс.
  const priced = hasPrices(channel);
  const days = drafts.get(channel.id) ?? new Set<string>();
  const draftOf = (id: string) => upcoming(drafts.get(id) ?? new Set());
  const changedIds = channels.filter((c) => draftOf(c.id).join() !== upcoming(initial.get(c.id) ?? new Set()).join()).map((c) => c.id);
  const changed = changedIds.length > 0;
  const freeDays = draftOf(channel.id);
  const tooFragmented = channels.find((c) => compressDays(draftOf(c.id)).length > MAX_RANGES);

  const setDays = (update: (current: Set<string>) => Set<string>) =>
    setDrafts((all) => new Map(all).set(channel.id, update(all.get(channel.id) ?? new Set())));

  /**
   * Сохраняются все площадки с изменениями. Площадки с одинаковыми датами — одним запросом («применить ко всем»):
   * каждый ответ — новая версия профиля, следующий запрос идёт уже с ней.
   */
  const save = useMutation({
    mutationFn: async () => {
      const groups = new Map<string, string[]>();
      for (const id of changedIds) groups.set(draftOf(id).join(), [...(groups.get(draftOf(id).join()) ?? []), id]);
      let version = profile.version;
      let updated: OwnBloggerProfile | null = null;
      for (const ids of groups.values()) {
        const first = ids[0] ?? '';
        updated = await profileApi.replaceAvailability({ ranges: compressDays(draftOf(first)), version, channelIds: ids });
        version = updated.version;
      }
      return updated;
    },
    onSuccess: (updated) => {
      if (updated) cache.setProfile(updated);
      toast.show(changedIds.length > 1 ? `Свободные даты сохранены: ${plural(changedIds.length, CHANNELS)}.` : 'Свободные даты сохранены.', 'success');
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

  const others = channels.filter((c) => c.id !== channel.id);
  const source = others.find((c) => c.id === copyFrom) ?? others[0];
  const copyHere = () => {
    if (!source) return;
    setDrafts((all) => new Map(all).set(channel.id, new Set(all.get(source.id) ?? [])));
    setSelected(new Set());
    toast.show(`Даты ${channelName(source)} скопированы в ${channelName(channel)}. Не забудьте сохранить.`, 'success');
  };
  const applyToAll = () => {
    setDrafts((all) => new Map(channels.map((c) => [c.id, new Set(all.get(hasPrices(c) ? channel.id : c.id) ?? [])])));
    const skipped = channels.filter((c) => !hasPrices(c)).map(channelName);
    toast.show(
      skipped.length > 0
        ? `Даты ${channelName(channel)} применены к площадкам с ценами. Без цен пропущены: ${skipped.join(', ')}. Не забудьте сохранить.`
        : `Даты ${channelName(channel)} применены ко всем площадкам. Не забудьте сохранить.`,
      'success',
    );
  };

  const nearest = freeDays[0];
  const count = selected.size;
  useUnsavedChanges(changed);

  // Для какого формата показываем и меняем «реклам в день» по дням — форматы выбранной площадки.
  const formats = pricedFormats(profile).filter((f) => f.channelId === channel.id);
  const [formatKey, setFormatKey] = useState('');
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
          У каждой площадки свои свободные дни: компания выберет день выхода рекламы только из них. Выделите дни щелчком
          или протяните мышью, Shift+щелчок — диапазон. Потом скажите, что с ними сделать. Время — ташкентское.
        </p>
      </div>

      {channels.length > 1 && (
        <div className="calendar-channels" role="group" aria-label="Чьи даты показать">
          {channels.map((c) => {
            const free = draftOf(c.id).length;
            return (
              <button
                key={c.id}
                type="button"
                className="calendar-channels__item"
                aria-pressed={c.id === channel.id}
                onClick={() => {
                  setChannelId(c.id);
                  setSelected(new Set());
                  setFormatKey('');
                }}
              >
                <span className="calendar-channels__name">{channelName(c)}</span>
                <span className="calendar-channels__meta">
                  {!hasPrices(c) ? 'цена не указана' : freeText(free)}
                  {changedIds.includes(c.id) && <span className="calendar-channels__dirty"> · не сохранено</span>}
                </span>
              </button>
            );
          })}
        </div>
      )}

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

      {!priced && <NoPrices channel={channel} free={freeDays.length} />}

      {priced && (
        <>
          <MonthCalendar
            today={today}
            lastDay={lastDay}
            free={days}
            selected={selected}
            onSelectedChange={(update) => setSelected((picked) => update(picked))}
            label={`Свободные даты: ${channelName(channel)}`}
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

          {source && (
            <section className="calendar-copy" aria-labelledby="calendar-copy-title">
              <h3 id="calendar-copy-title">Как у другой площадки</h3>
              <p className="cabinet__text">
                Отметили дни в одной площадке — перенесите их в другую или сразу во все. Даты меняются здесь, на сервер уйдут
                по кнопке «Сохранить даты».
              </p>
              <div className="calendar-copy__row">
                {others.length > 1 ? (
                  <Select
                    label={`Взять даты для ${channelName(channel)} с площадки`}
                    value={source.id}
                    options={others.map((c) => ({ value: c.id, label: `${channelName(c)} — ${freeText(draftOf(c.id).length)}` }))}
                    onChange={(event) => setCopyFrom(event.target.value)}
                  />
                ) : null}
                <Button variant="secondary" icon={<Copy size={16} strokeWidth={1.75} />} onClick={copyHere}>
                  {`Сделать как в ${channelName(source)}`}
                </Button>
                <Button variant="ghost" onClick={applyToAll}>
                  {`Даты ${channelName(channel)} — всем площадкам`}
                </Button>
              </div>
            </section>
          )}
        </>
      )}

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
        {priced && (
          <p className="cabinet__text">
            {nearest
              ? `${channelName(channel)}: свободно ${plural(freeDays.length, DAYS)}, ближайший — ${formatWeekdayDayMonth(nearest)}.`
              : `${channelName(channel)}: свободных дней нет — заказать рекламу здесь не смогут.`}
          </p>
        )}
        {changed && (
          <p className="unsaved-mark">
            Не забудьте сохранить даты{channels.length > 1 ? `: ${channels.filter((c) => changedIds.includes(c.id)).map(channelName).join(', ')}` : ''}
          </p>
        )}
        {tooFragmented && (
          <FormAlert>
            {channelName(tooFragmented)}: слишком много отдельных периодов ({compressDays(draftOf(tooFragmented.id)).length}). Объедините соседние
            дни — не больше {MAX_RANGES} периодов.
          </FormAlert>
        )}
        <div className="cabinet__actions">
          <Button disabled={!changed || Boolean(tooFragmented)} loading={save.isPending} loadingLabel="Сохраняем" onClick={() => save.mutate()}>
            {changedIds.length > 1 ? `Сохранить даты (${plural(changedIds.length, CHANNELS)})` : 'Сохранить даты'}
          </Button>
          {changed && (
            <Button
              variant="ghost"
              onClick={() => {
                setDrafts(new Map([...initial].map(([id, saved]) => [id, new Set(saved)])));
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

const CHANNELS = { one: 'площадка', few: 'площадки', many: 'площадок' };

/** «Telegram @tashkent_food» — так площадка названа в кнопках и подсказках календаря. */
const channelName = (channel: OwnChannel) => `${PLATFORM_LABEL[channel.platform]} @${channel.handle}`;

const hasPrices = (channel: OwnChannel) => channel.prices.length > 0;

const freeText = (count: number) => (count === 0 ? 'нет свободных дней' : `свободно ${plural(count, DAYS)}`);

/** Вместо календаря у площадки без цен: почему даты отметить нельзя и куда идти. */
function NoPrices({ channel, free }: { channel: OwnChannel; free: number }) {
  return (
    <section className="cabinet-hint" role="status">
      <Tag className="cabinet-hint__icon" size={22} strokeWidth={1.75} aria-hidden="true" />
      <div>
        <h3 className="cabinet-hint__title">
          {channel.adsAllowed ? `Сначала укажите цену для ${channelName(channel)}` : `Реклама в ${channelName(channel)} недоступна`}
        </h3>
        <p className="cabinet__text">
          {channel.adsAllowed
            ? 'Без цены заказчик не сможет заказать здесь рекламу, поэтому свободные даты пока не отметить. Добавьте цену хотя бы для одного формата и возвращайтесь.'
            : 'Реклама на этой площадке запрещена на рынке, поэтому свободные даты для неё не нужны.'}
          {free > 0 ? ` Раньше вы отметили ${plural(free, DAYS)}: отметки сохранятся.` : ''}
        </p>
      </div>
      {channel.adsAllowed && (
        <Link className="btn btn--primary" to="/blogger/channels">
          <span className="btn__label">Указать цену</span>
        </Link>
      )}
    </section>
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
