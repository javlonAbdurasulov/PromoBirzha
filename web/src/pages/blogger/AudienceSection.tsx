import { Plus, Trash2, Users } from 'lucide-react';
import { useState } from 'react';
import { describeError } from '@/features/auth/serverErrors';
import {
  AGE_GROUPS,
  audienceLevelText,
  audienceLines,
  draftOf,
  MAX_CITIES,
  parseDraft,
  type AudienceDraft,
} from '@/features/profile/audience';
import { PLATFORM_LABEL } from '@/features/profile/labels';
import { profileApi } from '@/features/profile/profileApi';
import type { OwnChannel } from '@/shared/api/types';
import { Button, FormAlert, TextField, useToast } from '@/shared/ui';
import { useProfileCache } from './useProfileCache';

/**
 * Аудитория площадки (ADR 0030): пол, возраст, до трёх городов — переписать из статистики площадки.
 * Сначала «со слов блогера»; сверить со скриншотами можно в заявке на проверку охватов.
 */
export function AudienceSection({ channel }: { channel: OwnChannel }) {
  const [editing, setEditing] = useState(false);
  const audience = channel.audience ?? null;

  if (editing) return <AudienceForm channel={channel} onDone={() => setEditing(false)} />;

  return (
    <div className="audience-own">
      {audience ? (
        <>
          <p className="audience-own__title">
            Аудитория <span className="channel__meta">— {audienceLevelText(audience)}</span>
          </p>
          <dl className="audience-lines">
            {audienceLines(audience.audience).map((line) => (
              <div key={line.label}>
                <dt>{line.label}</dt>
                <dd>{line.value}</dd>
              </div>
            ))}
          </dl>
        </>
      ) : (
        <p className="channel__meta">
          Аудитория не указана. Заказчики чаще выбирают, когда видят, кто читает: пол, возраст и города из статистики площадки.
        </p>
      )}
      <div>
        <Button variant="secondary" icon={<Users size={16} strokeWidth={1.75} />} onClick={() => setEditing(true)}>
          {audience ? 'Изменить аудиторию' : 'Указать аудиторию'}
        </Button>
      </div>
    </div>
  );
}

function AudienceForm({ channel, onDone }: { channel: OwnChannel; onDone: () => void }) {
  const cache = useProfileCache();
  const toast = useToast();
  const [draft, setDraft] = useState<AudienceDraft>(() => draftOf(channel.audience?.audience));
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const titleId = `audience-${channel.id}`;

  const save = async (remove: boolean) => {
    setError(null);
    const parsed = remove ? { audience: null } : parseDraft(draft);
    if ('error' in parsed) {
      setError(parsed.error);
      return;
    }
    setSaving(true);
    try {
      cache.setChannel(await profileApi.setAudience(channel.id, parsed.audience));
      toast.show(remove ? 'Аудитория убрана.' : 'Аудитория сохранена. Заказчики видят её с пометкой «со слов блогера».', 'success');
      onDone();
    } catch (failure) {
      setError(describeError(failure));
    } finally {
      setSaving(false);
    }
  };

  const setCity = (index: number, patch: Partial<AudienceDraft['cities'][number]>) =>
    setDraft((d) => ({ ...d, cities: d.cities.map((city, i) => (i === index ? { ...city, ...patch } : city)) }));

  return (
    <form
      className="audience-form"
      aria-labelledby={titleId}
      noValidate
      onSubmit={(event) => {
        event.preventDefault();
        void save(false);
      }}
    >
      <h3 id={titleId} className="stats-proof__title">
        Аудитория {PLATFORM_LABEL[channel.platform]} @{channel.handle}
      </h3>
      <p className="stats-proof__text">
        Перепишите цифры из статистики площадки. Возраст и города — по желанию. После сохранения у цифр будет пометка «со слов блогера».
      </p>
      {error && <FormAlert>{error}</FormAlert>}
      <TextField
        label="Женщин, %"
        inputMode="numeric"
        hint="Мужчин посчитаем сами: 100 минус это число"
        value={draft.femalePercent}
        onChange={(event) => {
          const value = event.currentTarget.value;
          setDraft((d) => ({ ...d, femalePercent: value }));
        }}
      />
      <fieldset className="audience-form__group">
        <legend>Возраст, % — по желанию</legend>
        <div className="audience-form__ages">
          {AGE_GROUPS.map((group, index) => (
            <TextField
              key={group}
              label={group}
              inputMode="numeric"
              value={draft.ages[index] ?? ''}
              onChange={(event) => {
                const value = event.currentTarget.value;
                setDraft((d) => ({ ...d, ages: d.ages.map((age, i) => (i === index ? value : age)) }));
              }}
            />
          ))}
        </div>
      </fieldset>
      <fieldset className="audience-form__group">
        <legend>Города, % — до {MAX_CITIES}, по желанию</legend>
        {draft.cities.map((city, index) => (
          <div className="audience-form__city" key={index}>
            <TextField label={`Город ${index + 1}`} value={city.name} maxLength={60} onChange={(event) => setCity(index, { name: event.currentTarget.value })} />
            <TextField
              label={`Доля, % (город ${index + 1})`}
              inputMode="numeric"
              value={city.percent}
              onChange={(event) => setCity(index, { percent: event.currentTarget.value })}
            />
            <Button
              variant="ghost"
              icon={<Trash2 size={16} strokeWidth={1.75} />}
              aria-label={`Убрать город ${index + 1}`}
              onClick={() => setDraft((d) => ({ ...d, cities: d.cities.filter((_, i) => i !== index) }))}
            >
              Убрать
            </Button>
          </div>
        ))}
        {draft.cities.length < MAX_CITIES && (
          <div>
            <Button
              variant="ghost"
              icon={<Plus size={16} strokeWidth={1.75} />}
              onClick={() => setDraft((d) => ({ ...d, cities: [...d.cities, { name: '', percent: '' }] }))}
            >
              Добавить город
            </Button>
          </div>
        )}
      </fieldset>
      <div className="stats-proof__actions">
        <Button type="submit" loading={saving} loadingLabel="Сохраняем">
          Сохранить аудиторию
        </Button>
        {channel.audience && (
          <Button variant="ghost" onClick={() => void save(true)} disabled={saving}>
            Убрать аудиторию
          </Button>
        )}
        <Button variant="secondary" onClick={onDone} disabled={saving}>
          Отмена
        </Button>
      </div>
    </form>
  );
}
