import { Check, CircleAlert } from 'lucide-react';
import { useId } from 'react';
import { MAX_TOPICS, TOPICS } from '@/features/catalog/topics';
import type { TopicCode } from '@/shared/api/types';

interface TopicPickerProps {
  value: readonly TopicCode[];
  onChange: (next: TopicCode[]) => void;
  error?: string | undefined;
}

/**
 * Тематики из общего списка — кнопками-переключателями, до трёх. По ним заказчики находят блогера в поиске.
 * Выбрали три — остальные кнопки неактивны, пока одну не снимут: так понятнее, чем ошибка после нажатия.
 */
export function TopicPicker({ value, onChange, error }: TopicPickerProps) {
  const id = useId();
  const hintId = `${id}-hint`;
  const errorId = `${id}-error`;
  const full = value.length >= MAX_TOPICS;

  const toggle = (code: TopicCode) =>
    onChange(value.includes(code) ? value.filter((c) => c !== code) : full ? [...value] : [...value, code]);

  return (
    <fieldset className="topic-picker" aria-describedby={[hintId, error && errorId].filter(Boolean).join(' ')}>
      <legend className="field__label">Тематики</legend>
      <span id={hintId} className="field__hint">
        {`От 1 до ${MAX_TOPICS}. По ним вас находят в поиске на главной и в каталоге. Выбрано: ${value.length} из ${MAX_TOPICS}`}
      </span>
      <ul className="topic-picker__list">
        {TOPICS.map(({ code, label, icon: Icon }) => {
          const on = value.includes(code);
          return (
            <li key={code}>
              <button
                type="button"
                className="topic-picker__item"
                aria-pressed={on}
                disabled={!on && full}
                onClick={() => toggle(code)}
              >
                {on ? <Check size={16} strokeWidth={2} aria-hidden="true" /> : <Icon size={16} strokeWidth={1.75} aria-hidden="true" />}
                {label}
              </button>
            </li>
          );
        })}
      </ul>
      {error && (
        <span id={errorId} className="field__error" role="alert">
          <CircleAlert size={16} strokeWidth={1.75} aria-hidden="true" />
          {error}
        </span>
      )}
    </fieldset>
  );
}
