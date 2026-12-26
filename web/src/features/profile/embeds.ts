import type { PlatformCode } from '@/shared/api/types';
import { youTubeId } from './portfolioApi';

/** Чем показать работу на сайте (ADR 0046). shape — форма окна: по ней его размер до загрузки плеера. */
export interface Embed {
  src: string;
  origin: string;
  shape: 'instagram' | 'vertical' | 'wide' | 'telegram';
}

/** Окно площадки для ссылки. null — встроить нельзя (короткая ссылка, профиль): остаётся кнопка «Посмотреть в …». */
export function embedOf(url: string): Embed | null {
  const youTube = youTubeId(url);
  if (youTube) {
    const origin = 'https://www.youtube-nocookie.com';
    return { src: `${origin}/embed/${youTube}?autoplay=1&playsinline=1&rel=0`, origin, shape: url.includes('/shorts/') ? 'vertical' : 'wide' };
  }
  let parsed: URL;
  try {
    parsed = new URL(url);
  } catch {
    return null;
  }
  const host = parsed.hostname.replace(/^www\.|^m\./, '');
  if (host === 'instagram.com') {
    // Ссылка бывает и с именем аккаунта: instagram.com/name/reel/КОД.
    const [, kind, code] = parsed.pathname.match(/^\/(?:[\w.]+\/)?(p|reels?|tv)\/([\w-]{5,40})(?:\/|$)/) ?? [];
    const origin = 'https://www.instagram.com';
    return kind && code ? { src: `${origin}/${kind === 'reels' ? 'reel' : kind}/${code}/embed/`, origin, shape: 'instagram' } : null;
  }
  if (host === 'tiktok.com') {
    const id = parsed.pathname.match(/\/(?:video|photo)\/(\d{8,25})/)?.[1];
    const origin = 'https://www.tiktok.com';
    return id ? { src: `${origin}/player/v1/${id}?autoplay=1&rel=0&music_info=0&description=0`, origin, shape: 'vertical' } : null;
  }
  if (host === 't.me' || host === 'telegram.me') {
    const [, channel, post] = parsed.pathname.match(/^\/(?:s\/)?([a-z]\w{3,31})\/(\d+)\/?$/i) ?? [];
    const origin = 'https://t.me';
    return channel && post ? { src: `${origin}/${channel}/${post}?embed=1&dark=1`, origin, shape: 'telegram' } : null;
  }
  return null;
}

/** Шапка окна Instagram (аккаунт и «Посмотреть профиль») и его белый низ: лайки, иконки, поле комментария. */
export const INSTAGRAM_HEAD = 54;
export const INSTAGRAM_FOOT = 154;

/** Вертикальный рилс Instagram рисует в кадре 4:5 с полосами по бокам: само видео занимает эту долю ширины. */
export const INSTAGRAM_TALL = 1.25;

/**
 * Высота кадра относительно ширины — по высоте, которую сообщило окно: белый низ в кадр не входит.
 * Разница до 40 px с 4:5 — это скрытые автором лайки, видео не режем. Фото и горизонтальное видео ниже.
 */
export function instagramRatio(width: number, reported: number): number {
  const frame = reported - INSTAGRAM_HEAD - INSTAGRAM_FOOT;
  return width <= 0 || frame >= width * INSTAGRAM_TALL - 40 || frame < 80 ? INSTAGRAM_TALL : frame / width;
}

/** Обложка с YouTube по номеру ролика; запасная есть у любого видео. */
export function youTubeCover(url: string): { src: string; fallback: string } | null {
  const id = youTubeId(url);
  return id ? { src: `https://i.ytimg.com/vi/${id}/hq720.jpg`, fallback: `https://i.ytimg.com/vi/${id}/mqdefault.jpg` } : null;
}

/** Высота, которую окно Instagram или Telegram сообщает странице. null — сообщение о другом. */
export function reportedHeight(data: unknown): number | null {
  try {
    const message = (typeof data === 'string' ? JSON.parse(data) : data) as { type?: string; event?: string; height?: unknown; details?: { height?: unknown } } | null;
    const height = message?.type === 'MEASURE' ? message.details?.height : message?.event === 'resize' ? message.height : null;
    return typeof height === 'number' && height > 0 && height < 5000 ? height : null;
  } catch {
    return null;
  }
}

/**
 * Куда ведёт «Посмотреть в …». На айфоне и для остальных площадок обычная ссылка сама открывает приложение. На андроиде Chrome
 * может открыть Instagram вкладкой, поэтому просим приложение явно; его нет — откроется сайт в браузере по умолчанию.
 */
export function appLink(url: string, platform: PlatformCode, userAgent: string = navigator.userAgent): { href: string; newTab: boolean } {
  if (platform !== 'instagram' || !/Android/i.test(userAgent) || !/Chrome\//.test(userAgent)) return { href: url, newTab: true };
  const address = url.replace(/^https:\/\//, '').replace(/#.*$/, '');
  return {
    href: `intent://${address}#Intent;scheme=https;package=com.instagram.android;S.browser_fallback_url=${encodeURIComponent(url)};end`,
    newTab: false,
  };
}
