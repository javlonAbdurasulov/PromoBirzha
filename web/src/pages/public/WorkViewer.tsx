import { ChevronLeft, ChevronRight, ExternalLink, X } from 'lucide-react';
import { useEffect, useLayoutEffect, useRef, useState, type KeyboardEvent } from 'react';
import { appLink, embedOf, INSTAGRAM_HEAD, reportedHeight, type Embed } from '@/features/profile/embeds';
import { PLATFORM_LABEL } from '@/features/profile/labels';
import type { PortfolioItem } from '@/shared/api/types';
import { DealMark } from './DealMark';
import type { Place } from './LiveWork';

interface WorkViewerProps {
  items: readonly PortfolioItem[];
  index: number;
  /** Высота кадра Instagram относительно ширины. */
  ratio: number;
  /** Куда поставить живое окно Instagram из карточки: просмотр только держит для него место. */
  onPlace: (place: Place) => void;
  onChange: (index: number) => void;
  onClose: () => void;
}

/** Просмотр работы поверх профиля (ADR 0046): видео с площадки по ссылке, справа — комментарий блогера и кнопка. */
export function WorkViewer({ items, index, ratio, onPlace, onChange, onClose }: WorkViewerProps) {
  const ref = useRef<HTMLDivElement>(null);
  const close = useRef<HTMLButtonElement>(null);
  const item = items[index];

  // Не <dialog>: он закрыл бы собой живое окно Instagram, которое остаётся в карточке. Поэтому фокус и прокрутку держим сами.
  useEffect(() => {
    const before = document.activeElement;
    const root = document.documentElement;
    const overflow = root.style.overflow;
    root.style.overflow = 'hidden';
    close.current?.focus();
    return () => {
      root.style.overflow = overflow;
      if (before instanceof HTMLButtonElement) before.focus();
    };
  }, []);

  if (!item) return null;
  const platform = PLATFORM_LABEL[item.platform];
  const embed = embedOf(item.url);
  const link = appLink(item.url, item.platform);
  const go = (step: number) => onChange((index + step + items.length) % items.length);

  return (
    <div
      ref={ref}
      className="viewer"
      role="dialog"
      aria-modal="true"
      aria-label={`Работа ${index + 1} из ${items.length}, ${platform}`}
      onKeyDown={(event) => {
        if (event.key === 'Escape') onClose();
        if (event.key === 'Tab') keepFocus(event, ref.current);
        if (items.length < 2) return;
        if (event.key === 'ArrowLeft') go(-1);
        if (event.key === 'ArrowRight') go(1);
      }}
    >
      <button ref={close} type="button" className="viewer__round viewer__close" onClick={onClose} aria-label="Закрыть">
        <X size={22} strokeWidth={2} aria-hidden="true" />
      </button>
      <div className="viewer__stage">
        {embed?.shape === 'instagram' ? (
          <LivePlace key={item.id} ratio={ratio} onPlace={onPlace} />
        ) : embed ? (
          <EmbedFrame key={item.id} embed={embed} title={item.caption || `Видео в ${platform}`} />
        ) : (
          <div className="viewer__frame viewer__frame--vertical viewer__none">
            {item.coverUrl && <img src={item.coverUrl} alt="" />}
            {!item.coverUrl && <p>Это видео открывается только в {platform}.</p>}
          </div>
        )}
        <div className="viewer__info">
          <DealMark item={item} />
          {item.caption && (
            <div>
              <p className="viewer__label">Комментарий блогера</p>
              <p className="viewer__comment">{item.caption}</p>
            </div>
          )}
          <a className="btn btn--primary viewer__open" href={link.href} {...(link.newTab ? { target: '_blank', rel: 'noopener noreferrer' } : {})}>
            <ExternalLink size={18} strokeWidth={1.75} aria-hidden="true" />
            <span className="btn__label">Посмотреть в {platform}</span>
          </a>
          {embed && <p className="viewer__label">Не запускается? Посмотрите в {platform}.</p>}
        </div>
      </div>
      {items.length > 1 && (
        <>
          <button type="button" className="viewer__round viewer__prev" onClick={() => go(-1)} aria-label="Предыдущая работа">
            <ChevronLeft size={26} strokeWidth={2} aria-hidden="true" />
          </button>
          <button type="button" className="viewer__round viewer__next" onClick={() => go(1)} aria-label="Следующая работа">
            <ChevronRight size={26} strokeWidth={2} aria-hidden="true" />
          </button>
        </>
      )}
    </div>
  );
}

function keepFocus(event: KeyboardEvent, root: HTMLElement | null) {
  const stops = [...(root?.querySelectorAll<HTMLElement>('button, a[href]') ?? [])];
  const edge = event.shiftKey ? stops[0] : stops.at(-1);
  if (document.activeElement !== edge) return;
  event.preventDefault();
  (event.shiftKey ? stops.at(-1) : stops[0])?.focus();
}

/** Пустое место под окно Instagram: сообщаем его координаты, окно встаёт сюда из карточки. */
function LivePlace({ ratio, onPlace }: { ratio: number; onPlace: (place: Place) => void }) {
  const ref = useRef<HTMLDivElement>(null);

  useLayoutEffect(() => {
    const element = ref.current;
    if (!element) return;
    const measure = () => {
      const { left, top, width } = element.getBoundingClientRect();
      const height = Math.round(INSTAGRAM_HEAD + width * ratio);
      element.style.height = `${height}px`;
      onPlace({ left, top: element.getBoundingClientRect().top || top, width, height });
    };
    measure();
    window.addEventListener('resize', measure);
    // На низком экране просмотр прокручивается — окно едет вместе с ним.
    document.addEventListener('scroll', measure, true);
    return () => {
      window.removeEventListener('resize', measure);
      document.removeEventListener('scroll', measure, true);
    };
  }, [ratio, onPlace]);

  return <div ref={ref} className="viewer__frame viewer__frame--instagram" />;
}

function EmbedFrame({ embed, title }: { embed: Embed; title: string }) {
  const frame = useRef<HTMLIFrameElement>(null);
  const [reported, setReported] = useState<number | null>(null);

  useEffect(() => {
    // Высоту поста сообщает только Telegram; остальные плееры занимают всё место.
    if (embed.shape !== 'telegram') return;
    const listen = (event: MessageEvent) => {
      if (event.origin !== embed.origin || event.source !== frame.current?.contentWindow) return;
      const height = reportedHeight(event.data);
      if (height !== null) setReported(height);
    };
    window.addEventListener('message', listen);
    return () => window.removeEventListener('message', listen);
  }, [embed]);

  return (
    <div className={`viewer__frame viewer__frame--${embed.shape}`} style={reported === null ? undefined : { height: reported }}>
      <iframe
        ref={frame}
        src={embed.src}
        title={title}
        allow="autoplay; encrypted-media; fullscreen; picture-in-picture"
        allowFullScreen
        referrerPolicy="strict-origin-when-cross-origin"
      />
    </div>
  );
}
