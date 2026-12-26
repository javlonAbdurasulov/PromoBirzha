import { useEffect, useRef, type CSSProperties } from 'react';
import { INSTAGRAM_FOOT, INSTAGRAM_HEAD, INSTAGRAM_TALL, instagramRatio, reportedHeight, type Embed } from '@/features/profile/embeds';

export interface Place {
  left: number;
  top: number;
  width: number;
  height: number;
}

interface LiveWorkProps {
  embed: Embed;
  title: string;
  index: number;
  ratio: number;
  /** Место в просмотре поверх страницы; null — окно в карточке. */
  place: Place | null;
  onRatio: (ratio: number) => void;
}

/**
 * Окно Instagram прямо в карточке: обложку показывает сам Instagram, а первое нажатие попадает в его «Воспроизвести».
 * Дальше это же окно увеличиваем поверх страницы — перенос в другое место перезагрузил бы его, и пришлось бы нажимать снова.
 */
export function LiveWork({ embed, title, index, ratio, place, onRatio }: LiveWorkProps) {
  const frame = useRef<HTMLIFrameElement>(null);

  useEffect(() => {
    const listen = (event: MessageEvent) => {
      const own = frame.current;
      if (!own || event.origin !== embed.origin || event.source !== own.contentWindow) return;
      const height = reportedHeight(event.data);
      if (height !== null) onRatio(instagramRatio(own.clientWidth, height));
    };
    window.addEventListener('message', listen);
    return () => window.removeEventListener('message', listen);
  }, [embed.origin, onRatio]);

  // В карточке вертикальное видео занимает её целиком: боковые полосы и шапка уходят за край. У остальных сама карточка той же формы, что кадр.
  const tall = ratio === INSTAGRAM_TALL;
  // Ширина видео 9:16 внутри кадра 4:5 — 0,703 от окна; окно настолько же шире карточки.
  const scale = tall && !place ? 1 / (INSTAGRAM_TALL * (9 / 16)) : 1;
  const box: CSSProperties = place ? { position: 'fixed', ...place } : { inset: 0 };

  return (
    <div className={`live-work${place ? ' live-work--open' : ''}`} style={box}>
      <iframe
        ref={frame}
        src={embed.src}
        title={title}
        data-work={index}
        tabIndex={place ? 0 : -1}
        loading="lazy"
        scrolling="no"
        style={{
          top: place ? 0 : -INSTAGRAM_HEAD,
          left: `${((1 - scale) / 2) * 100}%`,
          width: `${scale * 100}%`,
          height: `calc(100% + ${(place ? 0 : INSTAGRAM_HEAD) + INSTAGRAM_FOOT + 16}px)`,
        }}
        allow="autoplay; encrypted-media; fullscreen; picture-in-picture"
        allowFullScreen
        referrerPolicy="strict-origin-when-cross-origin"
      />
    </div>
  );
}
