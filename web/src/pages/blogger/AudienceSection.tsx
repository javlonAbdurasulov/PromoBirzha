import { Plus, Trash2, Users } from 'lucide-react';
import { useState } from 'react';
import { describeError } from '@/features/auth/serverErrors';
import {
  AGE_GROUPS,
  audienceLevelText,
  draftOf,
  LANGUAGES,
  MAX_CITIES,
  parseDraft,
  STATS_WHERE,
  sumOf,
  usesLanguages,
  type AudienceDraft,
} from '@/features/profile/audience';
import { AudienceView, GenderBar } from '@/features/profile/AudienceView';
import { PLATFORM_LABEL } from '@/features/profile/labels';
import { profileApi } from '@/features/profile/profileApi';
import type { OwnChannel } from '@/shared/api/types';
import { Button, FormAlert, TextField, useToast } from '@/shared/ui';
import { useProfileCache } from './useProfileCache';

/**
 * Аудитория площадки — то, что показывает статистика самой площадки (ADR 0030, 0033): у Instagram, TikTok и YouTube
 * пол, возраст их группами и до трёх городов; у Telegram — языки подписчиков (пол и возраст он не показывает).
 * Сначала «со слов блогера»; сверить со скриншотами можно в заявке на проверку охватов.
 */
export function AudienceSection({ channel }: { channel: OwnChannel }) {
  const [editing, setEditing] = useState(false);
  const audience = channel.audience ?? null;
  const telegram = usesLanguages(channel.platform);

  if (editing) return <AudienceForm channel={channel} onDone={() => setEditing(false)} />;

  return (
    <div className="audience-own">
      {audience ? (
        <>
          <p className="audience-own__title">
            Аудитория <span className="channel__meta">— {audienceLevelText(audience)}</span>
          </p>
          <AudienceView audience={audience.audience} />
        </>
      ) : (
        <p className="channel__meta">
          {telegram
            ? 'Аудитория не указана. Перепишите языки подписчиков из статистики канала — заказчик поймёт, на каком языке писать рекламу.'
            : 'Аудитория не указана. Заказчики чаще выбирают, когда видят, кто смотрит: пол, возраст и города из статистики площадки.'}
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

const share = (value: string) => (/^\d{1,3}$/.test(value.trim()) && Number(value) <= 100 ? Number(value) : null);

function AudienceForm({ channel, onDone }: { channel: OwnChannel; onDone: () => void }) {
  const cache = useProfileCache();
  const toast = useToast();
  const [draft, setDraft] = useState<AudienceDraft>(() => draftOf(channel.platform, channel.audience?.audience));
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const titleId = `audience-${channel.id}`;
  const telegram = usesLanguages(channel.platform);

  const save = async (remove: boolean) => {
    setError(null);
    const parsed = remove ? { audience: null } : parseDraft(channel.platform, draft);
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
        Перепишите цифры из статистики площадки. {STATS_WHERE[channel.platform]} После сохранения у цифр будет пометка
        «со слов блогера».
      </p>
      {error && <FormAlert>{error}</FormAlert>}
      {telegram ? <LanguagesFields draft={draft} setDraft={setDraft} /> : <PlatformFields channel={channel} draft={draft} setDraft={setDraft} />}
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

type SetDraft = (update: (draft: AudienceDraft) => AudienceDraft) => void;

/** «Сумма: 98 %» под долями: сразу видно, сходится ли со статистикой. */
function SumHint({ values }: { values: readonly string[] }) {
  if (values.every((value) => value.trim() === '')) return null;
  const sum = sumOf(values);
  const ok = sum >= 95 && sum <= 105;
  return (
    <p className={`audience-form__sum${ok ? ' audience-form__sum--ok' : ''}`} aria-live="polite">
      Сумма: {sum} %{ok ? '' : ' — должно быть около 100 %'}
    </p>
  );
}

/** Telegram: языки подписчиков из раздела «Языки» статистики канала. */
function LanguagesFields({ draft, setDraft }: { draft: AudienceDraft; setDraft: SetDraft }) {
  return (
    <fieldset className="audience-form__group">
      <legend>Языки подписчиков, %</legend>
      <p className="channel__meta">Пол, возраст и города Telegram не показывает — поэтому для канала только языки. Пустой язык не покажем.</p>
      <div className="audience-form__ages">
        {LANGUAGES.map((language) => (
          <TextField
            key={language.code}
            label={language.label}
            inputMode="numeric"
            value={draft.languages[language.code]}
            onChange={(event) => {
              const value = event.currentTarget.value;
              setDraft((d) => ({ ...d, languages: { ...d.languages, [language.code]: value } }));
            }}
          />
        ))}
      </div>
      <SumHint values={Object.values(draft.languages)} />
    </fieldset>
  );
}

/** Instagram, TikTok, YouTube: пол ползунком или числом (вторая доля считается сама), возраст группами площадки, города. */
function PlatformFields({ channel, draft, setDraft }: { channel: OwnChannel; draft: AudienceDraft; setDraft: SetDraft }) {
  const groups = AGE_GROUPS[channel.platform];
  const female = share(draft.female);
  const setFemale = (value: number | '') => setDraft((d) => ({ ...d, female: value === '' ? '' : String(value) }));
  const setCity = (index: number, patch: Partial<AudienceDraft['cities'][number]>) =>
    setDraft((d) => ({ ...d, cities: d.cities.map((city, i) => (i === index ? { ...city, ...patch } : city)) }));

  return (
    <>
      <fieldset className="audience-form__group">
        <legend>Пол</legend>
        <p className="channel__meta">Потяните ползунок или впишите любую из двух долей — вторая посчитается сама.</p>
        <input
          type="range"
          className="audience-form__slider"
          min={0}
          max={100}
          step={1}
          value={female ?? 50}
          aria-label="Доля женщин"
          aria-valuetext={female === null ? 'не указано' : `женщины ${female} %, мужчины ${100 - female} %`}
          onChange={(event) => setFemale(Number(event.currentTarget.value))}
        />
        <div className="audience-form__gender">
          <TextField
            label="Женщины, %"
            inputMode="numeric"
            value={draft.female}
            onChange={(event) => {
              const value = event.currentTarget.value;
              setDraft((d) => ({ ...d, female: value }));
            }}
          />
          <TextField
            label="Мужчины, %"
            inputMode="numeric"
            value={female === null ? '' : String(100 - female)}
            onChange={(event) => {
              const value = event.currentTarget.value.trim();
              const male = share(value);
              if (value === '') setFemale('');
              else if (male !== null) setFemale(100 - male);
            }}
          />
        </div>
        {female !== null && <GenderBar female={female} />}
      </fieldset>
      <fieldset className="audience-form__group">
        <legend>Возраст, % — по желанию, группы как в статистике {PLATFORM_LABEL[channel.platform]}</legend>
        <div className="audience-form__ages">
          {groups.map((group, index) => (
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
        <SumHint values={draft.ages} />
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
    </>
  );
}
