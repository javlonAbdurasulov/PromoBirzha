import { useQuery } from '@tanstack/react-query';
import { Minus, Plus } from 'lucide-react';
import { useId, useState, type FormEvent } from 'react';
import { ApiError } from '@/shared/api/problem';
import { describeError } from '@/features/auth/serverErrors';
import { formatLabel } from '@/features/profile/labels';
import { groupDigits, minorToSums, sumsToMinor } from '@/features/profile/money';
import { profileApi } from '@/features/profile/profileApi';
import { statsApi, statsKeys } from '@/features/stats/statsApi';
import { toNumber } from '@/shared/api/required';
import type { AdFormatCode, OwnChannel, PriceHint, PriceItem } from '@/shared/api/types';
import { formatCompact, plural } from '@/shared/lib/format';
import { formatPrice } from '@/shared/money/formatMoney';
import { Button, FormAlert, TextField, UnsavedMark, useToast, useUnsavedChanges } from '@/shared/ui';
import { useProfileCache } from './useProfileCache';

interface Row {
  format: AdFormatCode;
  /** Цена в сумах. Пусто — формат не продаётся: галочки нет, цена и есть «продаю». */
  sums: string;
  pinHours: string;
  keepDays: string;
  /** Сколько таких реклам блогер берёт в этом аккаунте за день (ADR 0023). */
  daily: string;
  /** Блогер берёт часть цены наличными у компании (ADR 0021). */
  withCash: boolean;
  cashSums: string;
  /** Открыты поля «Закреп и срок». Нужны не всем, поэтому по умолчанию спрятаны. */
  showTerms: boolean;
}

const MARKET_CURRENCY = 'UZS';
const MAX_DAILY = 20;

const isSold = (row: Row) => row.sums.trim() !== '';

/** Через сайт останется: «1 000 000» − «400 000» = «600 000». Только для подсказки при вводе; итог считает сервер. */
function onlineHint(row: Row): string | null {
  const price = row.sums.replace(/\D/g, '');
  const cash = row.cashSums.replace(/\D/g, '');
  if (!price || !cash) return null;
  const left = BigInt(price) - BigInt(cash);
  return left > 0n ? `Через сайт: ${groupDigits(left.toString())} сум — под защитой платформы` : 'Наличными — меньше полной цены';
}

/** Что из строки сравнивать, чтобы понять, есть ли несохранённые правки. */
const snapshot = (rows: readonly Row[]) =>
  JSON.stringify(rows.map(({ sums, pinHours, keepDays, daily, withCash, cashSums }) => [sums, pinHours, keepDays, daily, withCash, cashSums]));

/**
 * Прайс площадки: у каждого формата сразу поле цены. Вписал цену — формат продаётся, пустое поле — нет.
 * Рядом «Реклам в день»; закреп, срок и наличная часть — по ссылке, они нужны не всем.
 * Если блогер хочет, часть цены он берёт наличными: цена остаётся полной, через сайт идёт остаток.
 */
export function PricesEditor({ channel, formats, onDone }: { channel: OwnChannel; formats: readonly AdFormatCode[]; onDone: () => void }) {
  const toast = useToast();
  // Цены у похожих блогеров — подсказка под полем цены (ADR 0028). Нет похожих — подсказки нет.
  const insights = useQuery({ queryKey: statsKeys.insights, queryFn: ({ signal }) => statsApi.insights(signal), staleTime: 5 * 60_000 });
  const hintFor = (format: AdFormatCode): { hint: string } | null => {
    const hint = insights.data?.priceHints.find((h) => h.channelId === channel.id && h.format === format);
    return hint ? { hint: priceHintText(hint) } : null;
  };
  const cache = useProfileCache();
  const [saving, setSaving] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  const [invalid, setInvalid] = useState<Set<AdFormatCode>>(new Set());
  const [cashErrors, setCashErrors] = useState<Partial<Record<AdFormatCode, string>>>({});
  const [dailyErrors, setDailyErrors] = useState<Set<AdFormatCode>>(new Set());
  // Поле, которое человек только что открыл ссылкой, получает фокус — не надо искать его глазами.
  const [focusKey, setFocusKey] = useState<string | null>(null);
  const [initial] = useState<Row[]>(() =>
    formats.map((format) => {
      const price = channel.prices.find((p) => p.format === format);
      const pinHours = price ? String(toNumber(price.pinHours) ?? '') : '';
      const keepDays = price ? String(toNumber(price.keepDays) ?? '') : '';
      return {
        format,
        sums: price ? groupDigits(minorToSums(price.price.amount)) : '',
        pinHours,
        keepDays,
        daily: String(toNumber(price?.dailyLimit) ?? 1),
        withCash: Boolean(price?.cash),
        cashSums: price?.cash ? groupDigits(minorToSums(price.cash.amount)) : '',
        showTerms: pinHours !== '' || keepDays !== '',
      };
    }),
  );
  const [rows, setRows] = useState<Row[]>(initial);
  const dirty = snapshot(rows) !== snapshot(initial);
  useUnsavedChanges(dirty);

  const update = (format: AdFormatCode, patch: Partial<Row>) =>
    setRows((current) => current.map((row) => (row.format === format ? { ...row, ...patch } : row)));

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    setFormError(null);

    const wrong = new Set<AdFormatCode>();
    const wrongCash: Partial<Record<AdFormatCode, string>> = {};
    const wrongDaily = new Set<AdFormatCode>();
    const prices: PriceItem[] = [];
    for (const row of rows.filter(isSold)) {
      const amount = sumsToMinor(row.sums);
      if (amount === null) {
        wrong.add(row.format);
        continue;
      }
      const daily = Number(row.daily);
      if (!Number.isInteger(daily) || daily < 1 || daily > MAX_DAILY) {
        wrongDaily.add(row.format);
        continue;
      }
      const cash = row.withCash ? sumsToMinor(row.cashSums) : null;
      if (row.withCash && (cash === null || BigInt(cash) >= BigInt(amount))) {
        wrongCash[row.format] = 'Целое число сумов, меньше полной цены';
        continue;
      }
      prices.push({
        format: row.format,
        price: { amount, currency: MARKET_CURRENCY },
        pinHours: row.pinHours === '' ? null : Number(row.pinHours),
        keepDays: row.keepDays === '' ? null : Number(row.keepDays),
        note: null,
        cash: cash === null ? null : { amount: cash, currency: MARKET_CURRENCY },
        dailyLimit: daily,
      });
    }

    setInvalid(wrong);
    setCashErrors(wrongCash);
    setDailyErrors(wrongDaily);
    if (wrong.size > 0) {
      setFormError('Цена — целое число сумов, больше нуля. Если формат не продаёте, оставьте поле пустым.');
      return;
    }
    if (wrongDaily.size > 0) {
      setFormError(`Реклам в день — целое число от 1 до ${MAX_DAILY}.`);
      return;
    }
    if (Object.keys(wrongCash).length > 0) {
      setFormError('Проверьте наличную часть: она должна быть меньше полной цены.');
      return;
    }

    setSaving(true);
    try {
      cache.setChannel(await profileApi.replacePrices(channel.id, prices));
      toast.show('Цены сохранены.', 'success');
      onDone();
    } catch (error) {
      // Сервер проверяет, что через сайт остаётся не меньше сбора, и называет сумму сбора.
      const fromServer: Partial<Record<AdFormatCode, string>> = {};
      if (error instanceof ApiError) {
        prices.forEach((price, index) => {
          const message = error.fieldErrors[`prices[${index}].cash`]?.[0];
          if (message) fromServer[price.format] = message;
        });
      }
      setCashErrors(fromServer);
      setFormError(Object.keys(fromServer).length > 0 ? 'Проверьте наличную часть.' : describeError(error));
    } finally {
      setSaving(false);
    }
  };

  return (
    <form className="prices-editor" onSubmit={submit} noValidate>
      <p className="prices-editor__intro">
        {rows.length > 1
          ? 'Впишите цену у форматов, которые продаёте. Пустое поле — формат не продаётся.'
          : 'Впишите цену — без неё заказчики не смогут выбрать эту площадку.'}{' '}
        «Реклам в день» — сколько таких реклам вы берёте в этом аккаунте за один день.
      </p>
      {formError && <FormAlert>{formError}</FormAlert>}
      {rows.map((row) => {
        const label = formatLabel(channel.platform, row.format);
        const sold = isSold(row);
        const hasTerms = row.format !== 'story';
        return (
          <fieldset key={row.format} className={['prices-editor__row', !sold && 'prices-editor__row--off'].filter(Boolean).join(' ')}>
            <legend className="visually-hidden">{label}</legend>
            <div className="prices-editor__main">
              <div className="field prices-editor__name" aria-hidden="true">
                <span className="field__label prices-editor__spacer">Формат</span>
                <span className="prices-editor__title">{label}</span>
              </div>
              <TextField
                label="Цена, сум"
                placeholder="Не продаю"
                inputMode="numeric"
                autoComplete="off"
                {...hintFor(row.format)}
                value={row.sums}
                error={invalid.has(row.format) ? 'Целое число сумов больше нуля' : undefined}
                onChange={(event) => {
                  update(row.format, { sums: groupDigits(event.target.value) });
                  setInvalid((current) => (current.has(row.format) ? new Set([...current].filter((f) => f !== row.format)) : current));
                }}
              />
              {sold && (
                <DailyStepper
                  format={label}
                  value={row.daily}
                  error={dailyErrors.has(row.format) ? `От 1 до ${MAX_DAILY}` : undefined}
                  onChange={(daily) => update(row.format, { daily })}
                />
              )}
            </div>

            {sold && hasTerms && row.showTerms && (
              <div className="prices-editor__extra">
                <div className="prices-editor__extra-head">
                  <span>Закреп и срок</span>
                  <Button variant="ghost" aria-label={`Убрать закреп и срок: ${label}`} onClick={() => update(row.format, { showTerms: false, pinHours: '', keepDays: '' })}>
                    Убрать
                  </Button>
                </div>
                <TextField
                  label="Закреп, часов"
                  hint="0 — без закрепа"
                  inputMode="numeric"
                  autoFocus={focusKey === `terms:${row.format}`}
                  value={row.pinHours}
                  onChange={(event) => update(row.format, { pinHours: event.target.value.replace(/\D/g, '').slice(0, 3) })}
                />
                <TextField
                  label="Не удалять, дней"
                  hint="0 — не удалять никогда"
                  inputMode="numeric"
                  value={row.keepDays}
                  onChange={(event) => update(row.format, { keepDays: event.target.value.replace(/\D/g, '').slice(0, 3) })}
                />
              </div>
            )}

            {sold && row.withCash && (
              <div className="prices-editor__extra prices-editor__extra--cash">
                <div className="prices-editor__extra-head">
                  <span>Часть цены — наличными от заказчика</span>
                  <Button
                    variant="ghost"
                    aria-label={`Убрать наличную часть: ${label}`}
                    onClick={() => {
                      update(row.format, { withCash: false, cashSums: '' });
                      setCashErrors((current) => ({ ...current, [row.format]: undefined }));
                    }}
                  >
                    Убрать
                  </Button>
                </div>
                <TextField
                  label="Из цены наличными, сум"
                  hint={onlineHint(row) ?? 'Наличные платформа не гарантирует: в спорах решается только оплата через сайт'}
                  inputMode="numeric"
                  autoComplete="off"
                  autoFocus={focusKey === `cash:${row.format}`}
                  value={row.cashSums}
                  error={cashErrors[row.format]}
                  onChange={(event) => {
                    update(row.format, { cashSums: groupDigits(event.target.value) });
                    setCashErrors((current) => ({ ...current, [row.format]: undefined }));
                  }}
                />
              </div>
            )}

            {sold && ((hasTerms && !row.showTerms) || !row.withCash) && (
              <div className="prices-editor__more">
                {hasTerms && !row.showTerms && (
                  <Button
                    variant="ghost"
                    icon={<Plus size={16} strokeWidth={1.75} aria-hidden="true" />}
                    aria-label={`Закреп и срок: ${label}`}
                    onClick={() => {
                      update(row.format, { showTerms: true });
                      setFocusKey(`terms:${row.format}`);
                    }}
                  >
                    Закреп и срок
                  </Button>
                )}
                {!row.withCash && (
                  <Button
                    variant="ghost"
                    icon={<Plus size={16} strokeWidth={1.75} aria-hidden="true" />}
                    aria-label={`Часть цены наличными: ${label}`}
                    onClick={() => {
                      update(row.format, { withCash: true });
                      setFocusKey(`cash:${row.format}`);
                    }}
                  >
                    Часть цены наличными
                  </Button>
                )}
              </div>
            )}
          </fieldset>
        );
      })}
      <div className="cabinet__actions">
        <Button type="submit" loading={saving} loadingLabel="Сохраняем">
          Сохранить цены
        </Button>
        <Button variant="ghost" onClick={onDone}>
          Отмена
        </Button>
        <UnsavedMark dirty={dirty} text="Не забудьте сохранить" />
      </div>
    </form>
  );
}

/** «Реклам в день»: − и + вместо набора с клавиатуры, но вписать число тоже можно. */
function DailyStepper({ format, value, error, onChange }: { format: string; value: string; error: string | undefined; onChange: (value: string) => void }) {
  const id = useId();
  const errorId = `${id}-error`;
  const count = Number(value) || 0;
  const step = (delta: number) => onChange(String(Math.min(MAX_DAILY, Math.max(1, count + delta))));
  return (
    <div className="field prices-editor__daily">
      <label className="field__label" htmlFor={id}>
        Реклам в день
      </label>
      <div className="stepper">
        <button type="button" className="stepper__btn" aria-label={`Меньше реклам в день: ${format}`} disabled={count <= 1} onClick={() => step(-1)}>
          <Minus size={16} strokeWidth={2} aria-hidden="true" />
        </button>
        <input
          id={id}
          className="field__control stepper__input"
          inputMode="numeric"
          autoComplete="off"
          value={value}
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? errorId : undefined}
          onChange={(event) => onChange(event.target.value.replace(/\D/g, '').slice(0, 2))}
        />
        <button type="button" className="stepper__btn" aria-label={`Больше реклам в день: ${format}`} disabled={count >= MAX_DAILY} onClick={() => step(1)}>
          <Plus size={16} strokeWidth={2} aria-hidden="true" />
        </button>
      </div>
      {error && (
        <span id={errorId} className="field__error" role="alert">
          {error}
        </span>
      )}
    </div>
  );
}

const BLOGGERS = { one: 'блогер', few: 'блогера', many: 'блогеров' };

/** «У похожих блогеров обычно 800 000 – 1 500 000 сум (12 блогеров, 24–96 тыс. подписчиков)». */
function priceHintText(hint: PriceHint): string {
  const from = formatCompact(toNumber(hint.subscribersFrom) ?? 0, 0);
  const to = formatCompact(toNumber(hint.subscribersTo) ?? 0, 0);
  return `У похожих блогеров обычно ${formatPrice(hint.from)} – ${formatPrice(hint.to)} (${plural(toNumber(hint.bloggers) ?? 0, BLOGGERS)}, ${from}–${to} подписчиков)`;
}
