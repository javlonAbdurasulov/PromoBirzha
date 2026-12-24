import { BadgeCheck, ExternalLink, Play } from 'lucide-react';
import { useState } from 'react';
import { PLATFORM_LABEL } from '@/features/profile/labels';
import { youTubeId } from '@/features/profile/portfolioApi';
import { toNumber } from '@/shared/api/required';
import type { PortfolioItem, ProfileStory } from '@/shared/api/types';
import { formatCompact, compactWord } from '@/shared/lib/format';

const VIEWS = { one: 'просмотр', few: 'просмотра', many: 'просмотров' };
const monthYear = new Intl.DateTimeFormat('ru-RU', { month: 'long', year: 'numeric' });

/**
 * «Лучшие работы» в профиле (ADR 0029). Плеер YouTube открывается только по нажатию — страница не тянет
 * чужие скрипты заранее; остальные площадки открываются у себя. Работы из сделок — с отметкой.
 */
export function PortfolioGrid({ items }: { items: readonly PortfolioItem[] }) {
  if (items.length === 0) return null;
  return (
    <section className="public__section" aria-labelledby="public-works">
      <h2 id="public-works">Лучшие работы</h2>
      <ul className="public-works">
        {items.map((item) => (
          <Work key={item.id} item={item} />
        ))}
      </ul>
    </section>
  );
}

function Work({ item }: { item: PortfolioItem }) {
  const [playing, setPlaying] = useState(false);
  const video = youTubeId(item.url);
  const views = toNumber(item.views);
  const platform = PLATFORM_LABEL[item.platform];

  return (
    <li className="public-work">
      <div className="public-work__media">
        {playing && video ? (
          <iframe
            src={`https://www.youtube-nocookie.com/embed/${video}?autoplay=1`}
            title={item.caption}
            allow="autoplay; encrypted-media; picture-in-picture"
            allowFullScreen
            referrerPolicy="strict-origin-when-cross-origin"
          />
        ) : (
          <>
            {item.coverUrl ? (
              <img src={item.coverUrl} alt="" loading="lazy" />
            ) : (
              <span className="public-work__placeholder" aria-hidden="true">
                {platform}
              </span>
            )}
            {video && (
              <button type="button" className="public-work__play" onClick={() => setPlaying(true)} aria-label={`Смотреть: ${item.caption}`}>
                <Play size={22} strokeWidth={2} aria-hidden="true" />
              </button>
            )}
          </>
        )}
      </div>
      <div className="public-work__body">
        <p className="public-work__caption">{item.caption}</p>
        {item.fromDeal ? (
          <p className="public-work__deal">
            <BadgeCheck size={14} strokeWidth={2} aria-hidden="true" />
            Сделка через сайт{item.dealOn ? `, ${monthYear.format(new Date(`${item.dealOn}T12:00:00`))}` : ''}
          </p>
        ) : (
          views !== null && (
            <p className="public-work__meta">
              ≈ {formatCompact(views, 0)} {compactWord(views, VIEWS)} — со слов блогера
            </p>
          )
        )}
        <a className="public-work__link" href={item.url} target="_blank" rel="noopener noreferrer">
          Открыть в {platform}
          <ExternalLink size={13} strokeWidth={1.75} aria-hidden="true" />
        </a>
      </div>
    </li>
  );
}

const STORY: readonly { key: keyof ProfileStory; title: string }[] = [
  { key: 'audience', title: 'Моя аудитория' },
  { key: 'brands', title: 'С кем работал' },
  { key: 'notAdvertising', title: 'Что не рекламирую' },
  { key: 'workStyle', title: 'Как работаю' },
];

/** «Подробнее о блогере» — блоки, которые блогер заполнил сам. Пустые не показываем. */
export function StorySection({ story }: { story: ProfileStory | null | undefined }) {
  const blocks = STORY.filter(({ key }) => story?.[key]);
  if (!story || blocks.length === 0) return null;
  return (
    <section className="public__section" aria-labelledby="public-story">
      <h2 id="public-story">Подробнее о блогере</h2>
      <dl className="public-story">
        {blocks.map(({ key, title }) => (
          <div key={key}>
            <dt>{title}</dt>
            <dd>{story[key]}</dd>
          </div>
        ))}
      </dl>
    </section>
  );
}
