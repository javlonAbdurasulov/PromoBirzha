import type { AdFormatCode, PlatformCode } from '@/shared/api/types';

export const PLATFORM_LABEL: Record<PlatformCode, string> = {
  telegram: 'Telegram',
  instagram: 'Instagram',
  tikTok: 'TikTok',
  youTube: 'YouTube',
};

/** Что значит формат на конкретной площадке: «пост в канале», «Reels». */
export function formatLabel(platform: PlatformCode, format: AdFormatCode): string {
  if (format === 'story') return 'Сторис';
  if (format === 'post') return platform === 'telegram' ? 'Пост в канале' : 'Пост в ленте';
  switch (platform) {
    case 'instagram':
      return 'Reels';
    case 'tikTok':
      return 'Видео в TikTok';
    case 'youTube':
      return 'Интеграция в видео';
    default:
      return 'Видео';
  }
}

/** Подсказка для поля «аккаунт» — каким бывает адрес на площадке. */
export const HANDLE_HINT: Record<PlatformCode, string> = {
  telegram: 'Ссылка t.me/… или @имя канала',
  instagram: 'Ссылка instagram.com/… или @имя',
  tikTok: 'Ссылка tiktok.com/@… или @имя',
  youTube: 'Ссылка youtube.com/@… или @имя канала',
};

export const STATS_PERIODS = [7, 14, 30, 60, 90] as const;

/** Часовые поля, которые встречаются у блогеров рынка. Полный список IANA в выпадающем списке не нужен. */
export const TIME_ZONES = [
  { value: 'Asia/Tashkent', label: 'Ташкент (UTC+5)' },
  { value: 'Asia/Samarkand', label: 'Самарканд (UTC+5)' },
  { value: 'Asia/Almaty', label: 'Алматы (UTC+5)' },
  { value: 'Asia/Bishkek', label: 'Бишкек (UTC+6)' },
  { value: 'Europe/Moscow', label: 'Москва (UTC+3)' },
  { value: 'Asia/Dubai', label: 'Дубай (UTC+4)' },
  { value: 'Europe/Istanbul', label: 'Стамбул (UTC+3)' },
] as const;
