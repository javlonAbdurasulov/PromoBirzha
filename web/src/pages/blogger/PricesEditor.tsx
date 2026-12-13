import { useQuery } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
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
import { Button, Checkbox, FormAlert, TextField, useToast } from '@/shared/ui';
import { useProfileCache } from './useProfileCache';

interface Row {
  format: AdFormatCode;
  enabled: boolean;
  sums: string;
  pinHours: string;
  keepDays: string;
  /** Сколько таких реклам блогер берёт в этом аккаунте за день (ADR 0023). */
  daily: string;
  /** Блогер берёт часть цены наличными у компании (ADR 0021). */
  withCash: boolean;
  cashSums: string;
  /** Ссылка на прошлую рекламу в этом формате (ADR 0030). */
  example: string;
}

const MARKET_CURRENCY = 'UZS';
const MAX_DAILY = 20;

/** Через сайт останется: «1 000 000» − «400 000» = «600 000». Только для подсказки при вводе; итог считает сервер. */
function onlineHint(row: Row): string | null {
  const price = row.sums.replace(/\D/g, '');
  const cash = row.cashSums.replace(/\D/g, '');
  if (!price || !cash) return null;
  const left = BigInt(price) - BigInt(cash);
  return left > 0n ? `Через сайт: ${groupDigits(left.toString())} сум — под защитой платформы` : 'Наличными — меньше полной цены';
}

/**
 * Прайс площадки: по строке на каждый формат, который у неё есть. Цена в сумах, условия — рядом.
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
  const [exampleErrors, setExampleErrors] = useState<Partial<Record<AdFormatCode, string>>>({});
  const [rows, setRows] = useState<Row[]>(() =>
    formats.map((format) => {
      const price = channel.prices.find((p) => p.format === format);
      return {
        format,
        enabled: price !== undefined,
        sums: price ? groupDigits(minorToSums(price.price.amount)) : '',
        pinHours: price ? String(toNumber(price.pinHours) ?? '') : '',
        keepDays: price ? String(toNumber(price.keepDays) ?? '') : '',
        daily: String(toNumber(price?.dailyLimit) ?? 1),
        withCash: Boolean(price?.cash),
        cashSums: price?.cash ? groupDigits(minorToSums(price.cash.amount)) : '',
        example: price?.exampleUrl ?? '',
      };
    }),
  );

  const update = (format: AdFormatCode, patch: Partial<Row>) =>
    setRows((current) => current.map((row) => (row.format === format ? { ...row, ...patch } : row)));

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    setFormError(null);

    const wrong = new Set<AdFormatCode>();
    const wrongCash: Partial<Record<AdFormatCode, string>> = {};
    const wrongDaily = new Set<AdFormatCode>();
    const enabled = rows.filter((r) => r.enabled);
    const prices: PriceItem[] = [];
    for (const row of enabled) {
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
        exampleUrl: row.example.trim() || null,
      });
    }

    const wrongExample: Partial<Record<AdFormatCode, string>> = {};
    for (const row of enabled) {
      const example = row.example.trim();
      if (example && !/^https:\/\/\S+$/i.test(example)) wrongExample[row.format] = 'Ссылка вида https://…';
    }
    setExampleErrors(wrongExample);
    setInvalid(wrong);
    setCashErrors(wrongCash);
    setDailyErrors(wrongDaily);
    if (wrong.size > 0) {
      setFormError('Укажите цену целым числом сумов, больше нуля.');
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

    if (Object.keys(wrongExample).length > 0) {
      setFormError('Проверьте ссылку на пример.');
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
      {formError && <FormAlert>{formError}</FormAlert>}
      {rows.map((row) => {
        const label = formatLabel(channel.platform, row.format);
        return (
          <fieldset key={row.format} className="prices-editor__row">
            <legend className="visually-hidden">{label}</legend>
            <Checkbox label={label} checked={row.enabled} onChange={(event) => update(row.format, { enabled: event.target.checked })} />
            {row.enabled && (
              <div className="prices-editor__fields">
                <TextField
                  label="Цена, сум"
                  inputMode="numeric"
                  {...hintFor(row.format)}
                  value={row.sums}
                  error={invalid.has(row.format) ? 'Целое число сумов' : undefined}
                  onChange={(event) => update(row.format, { sums: groupDigits(event.target.value) })}
                />
                <TextField
                  label="Реклам в день"
                  hint="Сколько таких реклам вы берёте в этом аккаунте за один день"
                  inputMode="numeric"
                  value={row.daily}
                  error={dailyErrors.has(row.format) ? `От 1 до ${MAX_DAILY}` : undefined}
                  onChange={(event) => update(row.format, { daily: event.target.value.replace(/\D/g, '').slice(0, 2) })}
                />
                {row.format !== 'story' && (
                  <TextField
                    label="Закреп, часов"
                    hint="0 — без закрепа"
                    inputMode="numeric"
                    value={row.pinHours}
                    onChange={(event) => update(row.format, { pinHours: event.target.value.replace(/\D/g, '').slice(0, 3) })}
                  />
                )}
                {row.format !== 'story' && (
                  <TextField
                    label="Не удалять, дней"
                    hint="0 — не удалять никогда"
                    inputMode="numeric"
                    value={row.keepDays}
                    onChange={(event) => update(row.format, { keepDays: event.target.value.replace(/\D/g, '').slice(0, 3) })}
                  />
                )}
              </div>
            )}
            {row.enabled && (
              <div className="prices-editor__cash">
                <Checkbox
                  label="Часть цены — наличными от заказчика"
                  checked={row.withCash}
                  onChange={(event) => update(row.format, { withCash: event.target.checked })}
                />
                <TextField
                  label="Пример такой рекламы — ссылка"
                  hint="По желанию: прошлая реклама в этом формате на этой площадке. Заказчик увидит ссылку «Пример» рядом с ценой"
                  type="url"
                  inputMode="url"
                  maxLength={300}
                  value={row.example}
                  error={exampleErrors[row.format]}
                  onChange={(event) => update(row.format, { example: event.target.value })}
                />
                {row.withCash && (
                  <TextField
                    label="Из цены наличными, сум"
                    hint={onlineHint(row) ?? 'Наличные платформа не гарантирует: в спорах решается только оплата через сайт'}
                    inputMode="numeric"
                    value={row.cashSums}
                    error={cashErrors[row.format]}
                    onChange={(event) => {
                      update(row.format, { cashSums: groupDigits(event.target.value) });
                      setCashErrors((current) => ({ ...current, [row.format]: undefined }));
                    }}
                  />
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
      </div>
    </form>
  );
}

const BLOGGERS = { one: 'блогер', few: 'блогера', many: 'блогеров' };

/** «У похожих блогеров обычно 800 000 – 1 500 000 сум (12 блогеров, 24–96 тыс. подписчиков)». */
function priceHintText(hint: PriceHint): string {
  const from = formatCompact(toNumber(hint.subscribersFrom) ?? 0, 0);
  const to = formatCompact(toNumber(hint.subscribersTo) ?? 0, 0);
  return `У похожих блогеров обычно ${formatPrice(hint.from)} – ${formatPrice(hint.to)} (${plural(toNumber(hint.bloggers) ?? 0, BLOGGERS)}, ${from}–${to} подписчиков)`;
}
