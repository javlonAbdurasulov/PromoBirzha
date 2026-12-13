import { useEffect, useRef, useState } from 'react';
import type { components } from '@/shared/api/schema';
import { groupDigits } from '@/features/profile/money';
import type { CatalogFilters } from '@/features/catalog/catalogFilters';
import { TOPICS } from '@/features/catalog/topics';
import { LANGUAGES } from '@/features/profile/languages';
import { toDateOnly } from '@/shared/lib/date';
import { Button, Checkbox, Select, TextField } from '@/shared/ui';

type FacetValue = components['schemas']['FacetValue'];

const TYPING_DELAY_MS = 400;

interface FiltersPanelProps {
  id: string;
  /** На телефоне панель раскрывается кнопкой; на широком экране видна всегда. */
  open: boolean;
  filters: CatalogFilters;
  cities: FacetValue[];
  onChange: (patch: Partial<CatalogFilters>) => void;
  onClear: () => void;
}

/**
 * Фильтры применяются сразу: списки и галочка — по выбору, поля ввода — когда человек перестал печатать.
 * Кнопки «Показать» нет: результат и так обновляется на глазах.
 */
export function FiltersPanel({ id, open, filters, cities, onChange, onClear }: FiltersPanelProps) {
  const today = toDateOnly(new Date());
  const cityOptions = [
    { value: '', label: 'Любой' },
    ...cities.map((c) => ({ value: c.value, label: c.value })),
    ...(filters.city && !cities.some((c) => c.value.toLowerCase() === filters.city.toLowerCase())
      ? [{ value: filters.city, label: filters.city }]
      : []),
  ];

  return (
    <form
      id={id}
      className="catalog-filters"
      data-open={open || undefined}
      aria-label="Фильтры"
      onSubmit={(event) => event.preventDefault()}
    >
      <DebouncedField
        label="Поиск"
        hint="Имя, слова из профиля или @аккаунт"
        value={filters.q}
        onCommit={(q) => onChange({ q })}
        type="search"
      />

      <Select
        label="Тематика"
        value={filters.topic}
        options={[{ value: '', label: 'Любая' }, ...TOPICS.map((t) => ({ value: t.code, label: t.label }))]}
        onChange={(event) => onChange({ topic: event.target.value as CatalogFilters['topic'] })}
      />

      <Select
        label="Язык контента"
        value={filters.language}
        options={[{ value: '', label: 'Любой' }, ...LANGUAGES.map((l) => ({ value: l.code, label: l.label }))]}
        onChange={(event) => onChange({ language: event.target.value as CatalogFilters['language'] })}
      />

      <Select label="Город" value={filters.city} options={cityOptions} onChange={(event) => onChange({ city: event.target.value })} />

      <DebouncedField
        label="Просмотров от"
        value={filters.minViews}
        numeric
        onCommit={(minViews) => onChange({ minViews })}
      />
      <DebouncedField
        label="Подписчиков от"
        value={filters.minSubscribers}
        numeric
        onCommit={(minSubscribers) => onChange({ minSubscribers })}
      />
      <DebouncedField
        label="Цена до, сум"
        value={filters.maxPriceSums}
        numeric
        onCommit={(maxPriceSums) => onChange({ maxPriceSums })}
      />

      <fieldset className="catalog-filters__dates">
        <legend>Свободен для размещения</legend>
        <TextField
          label="С"
          type="date"
          min={today}
          value={filters.freeFrom}
          onChange={(event) => onChange({ freeFrom: event.target.value })}
        />
        <TextField
          label="По"
          type="date"
          min={filters.freeFrom || today}
          value={filters.freeTo}
          onChange={(event) => onChange({ freeTo: event.target.value })}
        />
      </fieldset>

      <Checkbox
        label="Только подтверждённые аккаунты"
        checked={filters.verifiedOnly}
        onChange={(event) => onChange({ verifiedOnly: event.target.checked })}
      />

      <Button variant="ghost" onClick={onClear}>
        Сбросить фильтры
      </Button>
    </form>
  );
}

interface DebouncedFieldProps {
  label: string;
  hint?: string;
  value: string;
  numeric?: boolean;
  type?: 'search' | 'text';
  onCommit: (value: string) => void;
}

/** Поле, которое меняет фильтр после паузы в наборе — без запроса на каждую букву. */
function DebouncedField({ label, hint, value, numeric = false, type = 'text', onCommit }: DebouncedFieldProps) {
  const shown = (raw: string) => (numeric ? groupDigits(raw) : raw);
  const [draft, setDraft] = useState(() => shown(value));
  const [synced, setSynced] = useState(value);
  const commit = useRef(onCommit);

  useEffect(() => {
    commit.current = onCommit;
  });

  // Фильтр сменился снаружи (сброс, «назад» в браузере) — показываем новое значение.
  if (value !== synced) {
    setSynced(value);
    setDraft(shown(value));
  }

  useEffect(() => {
    const clean = numeric ? draft.replace(/\D/g, '') : draft;
    if (clean === value) return;
    const timer = window.setTimeout(() => {
      setSynced(clean);
      commit.current(clean);
    }, TYPING_DELAY_MS);
    return () => window.clearTimeout(timer);
  }, [draft, numeric, value]);

  return (
    <TextField
      label={label}
      {...(hint ? { hint } : {})}
      {...(numeric ? { inputMode: 'numeric' as const } : {})}
      type={type}
      value={draft}
      onChange={(event) => setDraft(shown(event.target.value))}
    />
  );
}
