import { Play } from 'lucide-react';
import { useState } from 'react';
import { PLATFORM_LABEL } from '@/features/profile/labels';
import type { PortfolioItem, ProfileStory } from '@/shared/api/types';
import { DealMark } from './DealMark';
import { WorkViewer } from './WorkViewer';

/**
 * «Лучшие работы» в профиле (ADR 0029, 0046): обложка, площадка и комментарий блогера. Видео открывается поверх страницы
 * и только по нажатию — до него чужие скрипты не грузятся.
 */
export function PortfolioGrid({ items }: { items: readonly PortfolioItem[] }) {
  const [open, setOpen] = useState<number | null>(null);
  if (items.length === 0) return null;
  return (
    <section className="public__section" aria-labelledby="public-works">
      <h2 id="public-works">Лучшие работы</h2>
      <ul className="public-works">
        {items.map((item, index) => {
          const platform = PLATFORM_LABEL[item.platform];
          return (
            <li key={item.id} className="public-work">
              <button type="button" className="public-work__media" onClick={() => setOpen(index)} aria-label={`Смотреть: ${item.caption || `работа ${index + 1}`}, ${platform}`}>
                {item.coverUrl && <img src={item.coverUrl} alt="" loading="lazy" />}
                <span className="public-work__platform">{platform}</span>
                <span className="public-work__play">
                  <Play size={22} strokeWidth={2} fill="currentColor" aria-hidden="true" />
                </span>
              </button>
              <DealMark item={item} />
              {item.caption && <p className="public-work__caption">{item.caption}</p>}
            </li>
          );
        })}
      </ul>
      {open !== null && <WorkViewer items={items} index={open} onChange={setOpen} onClose={() => setOpen(null)} />}
    </section>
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
