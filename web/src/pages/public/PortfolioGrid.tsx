import { Maximize2, Play } from 'lucide-react';
import { useCallback, useEffect, useState, type CSSProperties } from 'react';
import { embedOf, INSTAGRAM_TALL, youTubeCover, type Embed } from '@/features/profile/embeds';
import { PLATFORM_LABEL } from '@/features/profile/labels';
import type { PortfolioItem, ProfileStory } from '@/shared/api/types';
import { DealMark } from './DealMark';
import { LiveWork, type Place } from './LiveWork';
import { WorkViewer } from './WorkViewer';

/**
 * «Лучшие работы» в профиле (ADR 0029, 0046): обложка, площадка и комментарий блогера; видео открывается поверх страницы.
 * Обложку берём с площадки, если блогер не поставил свою. Instagram в карточке — живое окно: одно нажатие, и видео играет.
 */
export function PortfolioGrid({ items }: { items: readonly PortfolioItem[] }) {
  const [open, setOpen] = useState<number | null>(null);
  const [place, setPlace] = useState<Place | null>(null);
  const [ratios, setRatios] = useState<Record<string, number>>({});
  // Закрыли просмотр — окно загружаем заново: иначе видео продолжит играть в карточке.
  const [stops, setStops] = useState<Record<string, number>>({});

  const show = useCallback(
    (next: number | null) => {
      const current = open === null ? undefined : items[open];
      if (current) setStops((all) => ({ ...all, [current.id]: (all[current.id] ?? 0) + 1 }));
      setPlace(null);
      setOpen(next);
    },
    [items, open],
  );
  const saveRatio = useCallback((id: string, ratio: number) => setRatios((all) => (all[id] === ratio ? all : { ...all, [id]: ratio })), []);

  // Нажатие внутри чужого окна странице не сообщают, но фокус уходит в него — по нему и открываем просмотр.
  useEffect(() => {
    if (open !== null) return;
    const check = () => {
      const work = document.activeElement instanceof HTMLIFrameElement ? document.activeElement.dataset['work'] : undefined;
      if (work !== undefined) show(Number(work));
    };
    const later = () => window.setTimeout(check, 0);
    window.addEventListener('blur', later);
    // Safari на айфоне не всегда шлёт blur.
    const timer = window.setInterval(check, 400);
    return () => {
      window.removeEventListener('blur', later);
      window.clearInterval(timer);
    };
  }, [open, show]);

  if (items.length === 0) return null;
  const opened = open === null ? undefined : items[open];

  return (
    <section className="public__section" aria-labelledby="public-works">
      <h2 id="public-works">Лучшие работы</h2>
      <ul className="public-works">
        {items.map((item, index) => {
          const platform = PLATFORM_LABEL[item.platform];
          const name = `${item.caption || `работа ${index + 1}`}, ${platform}`;
          const embed = embedOf(item.url);
          const live = embed?.shape === 'instagram';
          const shape = tileShape(embed, ratios[item.id]);
          return (
            <li key={item.id} className={`public-work${shape > 1.2 ? ' public-work--wide' : ''}`} style={{ '--shape': shape } as CSSProperties}>
              {live ? (
                <div className="public-work__media">
                  <LiveWork
                    key={stops[item.id] ?? 0}
                    embed={embed}
                    title={item.caption || `Видео в ${platform}`}
                    index={index}
                    ratio={ratios[item.id] ?? INSTAGRAM_TALL}
                    place={open === index ? place : null}
                    onRatio={(ratio) => saveRatio(item.id, ratio)}
                  />
                  {/* Своя обложка лежит сверху, но нажатие пропускает в окно Instagram. */}
                  {item.coverUrl && open !== index && (
                    <span className="public-work__own">
                      <img src={item.coverUrl} alt="" loading="lazy" />
                      <PlayMark />
                    </span>
                  )}
                  <span className="public-work__platform">{platform}</span>
                  <button type="button" className="public-work__expand" onClick={() => show(index)} aria-label={`Открыть: ${name}`}>
                    <Maximize2 size={16} strokeWidth={2} aria-hidden="true" />
                  </button>
                </div>
              ) : (
                <button type="button" className="public-work__media" onClick={() => show(index)} aria-label={`Смотреть: ${name}`}>
                  <Cover item={item} />
                  <span className="public-work__platform">{platform}</span>
                  <PlayMark />
                </button>
              )}
              <DealMark item={item} />
              {item.caption && <p className="public-work__caption">{item.caption}</p>}
            </li>
          );
        })}
      </ul>
      {open !== null && opened && (
        <WorkViewer items={items} index={open} ratio={ratios[opened.id] ?? INSTAGRAM_TALL} onPlace={setPlace} onChange={show} onClose={() => show(null)} />
      )}
    </section>
  );
}

/** Форма карточки — как у самого видео (ширина к высоте), чтобы обложку не резать и не добавлять полос. */
function tileShape(embed: Embed | null, instagram = INSTAGRAM_TALL): number {
  if (embed?.shape === 'wide') return 16 / 9;
  return embed?.shape === 'instagram' && instagram !== INSTAGRAM_TALL ? 1 / instagram : 9 / 16;
}

function PlayMark() {
  return (
    <span className="public-work__play">
      <Play size={22} strokeWidth={2} fill="currentColor" aria-hidden="true" />
    </span>
  );
}

/** Обложка: своя, иначе кадр с YouTube или сам пост Telegram. У TikTok взять неоткуда — остаётся фон. */
function Cover({ item }: { item: PortfolioItem }) {
  const [failed, setFailed] = useState(0);
  if (item.coverUrl) return <img src={item.coverUrl} alt="" loading="lazy" />;
  const youTube = youTubeCover(item.url);
  if (youTube && failed < 2) {
    return (
      <img
        src={failed ? youTube.fallback : youTube.src}
        alt=""
        loading="lazy"
        onError={() => setFailed((count) => count + 1)}
        // Большого кадра нет — YouTube присылает серую заглушку 120×90.
        onLoad={(event) => event.currentTarget.naturalWidth === 120 && setFailed((count) => count + 1)}
      />
    );
  }
  const embed = embedOf(item.url);
  if (embed?.shape === 'telegram') return <iframe className="public-work__post" src={embed.src} title="" aria-hidden="true" tabIndex={-1} loading="lazy" />;
  return null;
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
