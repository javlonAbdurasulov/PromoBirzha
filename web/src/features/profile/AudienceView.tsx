import { toNumber } from '@/shared/api/required';
import type { AudienceInfo } from '@/shared/api/types';
import { ageShares, femaleOf, languageShares, type Share } from './audience';

/**
 * Аудитория площадки так, как её показывают сами соцсети (ADR 0033): пол — полосой женщины/мужчины,
 * возраст и языки — полосками по группам, города — строкой. Цифры те, что указал блогер, без расчётов сверху.
 */
export function AudienceView({ audience }: { audience: AudienceInfo }) {
  const female = femaleOf(audience);
  const ages = ageShares(audience);
  const languages = languageShares(audience);
  const cities = audience.cities ?? [];

  return (
    <div className="audience-view">
      {languages.length > 0 && <ShareBars label="Языки подписчиков" shares={languages} />}
      {female !== null && (
        <div className="audience-view__row">
          <span className="audience-view__label">Пол</span>
          <GenderBar female={female} />
        </div>
      )}
      {ages.length > 0 && <ShareBars label="Возраст" shares={ages} />}
      {cities.length > 0 && (
        <div className="audience-view__row">
          <span className="audience-view__label">Города</span>
          <span>{cities.map((city) => `${city.name} — ${toNumber(city.percent) ?? 0} %`).join(', ')}</span>
        </div>
      )}
    </div>
  );
}

/** Женщины и мужчины одной полосой — как в статистике Instagram и TikTok. */
export function GenderBar({ female }: { female: number }) {
  const male = 100 - female;
  return (
    <div className="gender-bar" role="img" aria-label={`женщины ${female} %, мужчины ${male} %`}>
      <span className="gender-bar__track" aria-hidden="true">
        <span className="gender-bar__female" style={{ width: `${female}%` }} />
      </span>
      <span className="gender-bar__legend" aria-hidden="true">
        <span>
          <i className="gender-bar__dot gender-bar__dot--female" />
          Женщины <b>{female} %</b>
        </span>
        <span>
          <i className="gender-bar__dot gender-bar__dot--male" />
          Мужчины <b>{male} %</b>
        </span>
      </span>
    </div>
  );
}

/** Доли по группам полосками; самая большая — во всю ширину, число рядом — настоящее. */
function ShareBars({ label, shares }: { label: string; shares: Share[] }) {
  const max = Math.max(1, ...shares.map((share) => share.percent));
  return (
    <div className="audience-view__row">
      <span className="audience-view__label">{label}</span>
      <ul className="share-bars" aria-label={label}>
        {shares.map((share) => (
          <li key={share.label}>
            <span className="share-bars__name">{share.label}</span>
            <span className="share-bars__bar" aria-hidden="true">
              <span style={{ width: `${(share.percent / max) * 100}%` }} />
            </span>
            <span className="share-bars__value">{share.percent} %</span>
          </li>
        ))}
      </ul>
    </div>
  );
}
