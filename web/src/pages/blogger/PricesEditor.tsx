import { useState, type FormEvent } from 'react';
import { describeError } from '@/features/auth/serverErrors';
import { formatLabel } from '@/features/profile/labels';
import { groupDigits, minorToSums, sumsToMinor } from '@/features/profile/money';
import { profileApi } from '@/features/profile/profileApi';
import { toNumber } from '@/shared/api/required';
import type { AdFormatCode, OwnChannel, PriceItem } from '@/shared/api/types';
import { Button, Checkbox, FormAlert, TextField, useToast } from '@/shared/ui';
import { useProfileCache } from './useProfileCache';

interface Row {
  format: AdFormatCode;
  enabled: boolean;
  sums: string;
  pinHours: string;
  keepDays: string;
}

const MARKET_CURRENCY = 'UZS';

/** Прайс площадки: по строке на каждый формат, который у неё есть. Цена в сумах, условия — рядом. */
export function PricesEditor({ channel, formats, onDone }: { channel: OwnChannel; formats: readonly AdFormatCode[]; onDone: () => void }) {
  const toast = useToast();
  const cache = useProfileCache();
  const [saving, setSaving] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  const [invalid, setInvalid] = useState<Set<AdFormatCode>>(new Set());
  const [rows, setRows] = useState<Row[]>(() =>
    formats.map((format) => {
      const price = channel.prices.find((p) => p.format === format);
      return {
        format,
        enabled: price !== undefined,
        sums: price ? groupDigits(minorToSums(price.price.amount)) : '',
        pinHours: price ? String(toNumber(price.pinHours) ?? '') : '',
        keepDays: price ? String(toNumber(price.keepDays) ?? '') : '',
      };
    }),
  );

  const update = (format: AdFormatCode, patch: Partial<Row>) =>
    setRows((current) => current.map((row) => (row.format === format ? { ...row, ...patch } : row)));

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    setFormError(null);

    const wrong = new Set<AdFormatCode>();
    const prices: PriceItem[] = [];
    for (const row of rows.filter((r) => r.enabled)) {
      const amount = sumsToMinor(row.sums);
      if (amount === null) {
        wrong.add(row.format);
        continue;
      }
      prices.push({
        format: row.format,
        price: { amount, currency: MARKET_CURRENCY },
        pinHours: row.pinHours === '' ? null : Number(row.pinHours),
        keepDays: row.keepDays === '' ? null : Number(row.keepDays),
        note: null,
      });
    }

    setInvalid(wrong);
    if (wrong.size > 0) {
      setFormError('Укажите цену целым числом сумов, больше нуля.');
      return;
    }

    setSaving(true);
    try {
      cache.setChannel(await profileApi.replacePrices(channel.id, prices));
      toast.show('Цены сохранены.', 'success');
      onDone();
    } catch (error) {
      setFormError(describeError(error));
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
                  value={row.sums}
                  error={invalid.has(row.format) ? 'Целое число сумов' : undefined}
                  onChange={(event) => update(row.format, { sums: groupDigits(event.target.value) })}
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
