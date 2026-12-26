import { ChevronLeft, ChevronRight, ExternalLink, X } from 'lucide-react';
import { useEffect, useRef, useState } from 'react';
import { appLink, embedOf, INSTAGRAM_FOOT, instagramVisible, reportedHeight, type Embed } from '@/features/profile/embeds';
import { PLATFORM_LABEL } from '@/features/profile/labels';
import type { PortfolioItem } from '@/shared/api/types';
import { DealMark } from './DealMark';

interface WorkViewerProps {
  items: readonly PortfolioItem[];
  index: number;
  onChange: (index: number) => void;
  onClose: () => void;
}

/** Просмотр работы поверх профиля (ADR 0046): видео с площадки по ссылке, справа — комментарий блогера и кнопка. */
export function WorkViewer({ items, index, onChange, onClose }: WorkViewerProps) {
  const ref = useRef<HTMLDialogElement>(null);
  const item = items[index];

  useEffect(() => {
    const dialog = ref.current;
    if (!dialog || dialog.open) return;
    // jsdom не реализует showModal — в тестах откатываемся на атрибут open.
    if (typeof dialog.showModal === 'function') dialog.showModal();
    else dialog.setAttribute('open', '');
  }, []);

  if (!item) return null;
  const platform = PLATFORM_LABEL[item.platform];
  const embed = embedOf(item.url);
  const link = appLink(item.url, item.platform);
  const go = (step: number) => onChange((index + step + items.length) % items.length);

  return (
    <dialog
      ref={ref}
      className="viewer"
      aria-label={`Работа ${index + 1} из ${items.length}, ${platform}`}
      onCancel={(event) => {
        event.preventDefault();
        onClose();
      }}
      onKeyDown={(event) => {
        if (items.length < 2) return;
        if (event.key === 'ArrowLeft') go(-1);
        if (event.key === 'ArrowRight') go(1);
      }}
    >
      <button type="button" className="viewer__round viewer__close" onClick={onClose} aria-label="Закрыть">
        <X size={22} strokeWidth={2} aria-hidden="true" />
      </button>
      <div className="viewer__stage">
        {embed ? (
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
    </dialog>
  );
}

function EmbedFrame({ embed, title }: { embed: Embed; title: string }) {
  const box = useRef<HTMLDivElement>(null);
  const frame = useRef<HTMLIFrameElement>(null);
  const [width, setWidth] = useState(0);
  const [reported, setReported] = useState<number | null>(null);

  useEffect(() => {
    const element = box.current;
    if (!element) return;
    const measure = () => setWidth(element.clientWidth);
    measure();
    window.addEventListener('resize', measure);
    const listen = (event: MessageEvent) => {
      if (event.origin !== embed.origin || event.source !== frame.current?.contentWindow) return;
      const height = reportedHeight(event.data);
      if (height !== null) setReported(height);
    };
    window.addEventListener('message', listen);
    return () => {
      window.removeEventListener('resize', measure);
      window.removeEventListener('message', listen);
    };
  }, [embed.origin]);

  // Окно Instagram выше видимой части ровно на его белый низ; у остальных плеер занимает всё место.
  const visible = embed.shape === 'instagram' && width > 0 ? instagramVisible(width, reported) : embed.shape === 'telegram' ? reported : null;
  const inner = visible !== null && embed.shape === 'instagram' ? Math.max(reported ?? 0, visible + INSTAGRAM_FOOT) : null;

  return (
    <div ref={box} className={`viewer__frame viewer__frame--${embed.shape}`} style={visible === null ? undefined : { height: visible }}>
      <iframe
        ref={frame}
        src={embed.src}
        title={title}
        style={inner === null ? undefined : { height: inner }}
        scrolling={embed.shape === 'instagram' ? 'no' : undefined}
        allow="autoplay; encrypted-media; fullscreen; picture-in-picture"
        allowFullScreen
        referrerPolicy="strict-origin-when-cross-origin"
      />
    </div>
  );
}
