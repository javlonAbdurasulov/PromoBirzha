import type { PlatformCode } from '@/shared/api/types';
import { PLATFORM_LABEL } from './labels';

/**
 * Разбор адреса аккаунта — тот же, что на сервере (`PlatformRules.ParseHandle`): форма сразу показывает,
 * как поняли адрес, и объясняет, что не так, без похода на сервер. Сервер всё равно проверяет сам.
 */

const HOSTS: Record<PlatformCode, readonly string[]> = {
  instagram: ['instagram.com', 'www.instagram.com'],
  tikTok: ['tiktok.com', 'www.tiktok.com', 'm.tiktok.com'],
  youTube: ['youtube.com', 'www.youtube.com', 'm.youtube.com'],
  telegram: ['t.me', 'telegram.me'],
};

const PATTERN: Record<PlatformCode, RegExp> = {
  telegram: /^[a-z][a-z0-9_]{4,31}$/,
  youTube: /^[a-z0-9_.-]{3,30}$/,
  instagram: /^[a-z0-9_.]{2,30}$/,
  tikTok: /^[a-z0-9_.]{2,30}$/,
};

// Невидимые знаки приходят при копировании ссылки из приложений.
const INVISIBLE = /[\u00AD\u200B-\u200F\u202A-\u202E\u2060\uFEFF]/g;
const URL_PREFIX = /^(?:https?:\/\/)?([a-z0-9.-]+\.[a-z]{2,})\//i;

type Parsed = { handle: string } | { problem: 'empty' | 'foreignHost' | 'youTubeChannelId' | 'spaces' | 'pattern' };

function parse(platform: PlatformCode, input: string): Parsed {
  let value = input.replace(INVISIBLE, '').trim();
  if (!value) return { problem: 'empty' };

  const url = URL_PREFIX.exec(value);
  if (url) {
    const host = (url[1] ?? '').toLowerCase();
    if (!HOSTS[platform].includes(host)) return { problem: 'foreignHost' };
    const segments = (value.slice(url[0].length).split(/[?#]/, 1)[0] ?? '').split('/').filter(Boolean);
    value = segments[0] ?? '';
    if ((platform === 'telegram' && value === 's') || (platform === 'youTube' && (value === 'c' || value === 'user'))) {
      value = segments[1] ?? '';
    } else if (platform === 'youTube' && value === 'channel') {
      return { problem: 'youTubeChannelId' };
    }
  }

  value = value.replace(/^@+/, '').toLowerCase();
  if (/\s/.test(value)) return { problem: 'spaces' };
  return PATTERN[platform].test(value) ? { handle: value } : { problem: 'pattern' };
}

/** Имя аккаунта в нижнем регистре без @ или null. */
export function normalizeHandle(platform: PlatformCode, input: string): string | null {
  const parsed = parse(platform, input);
  return 'handle' in parsed ? parsed.handle : null;
}

/** Что не так с адресом — для поля формы; null, если всё верно. Тексты те же, что у сервера. */
export function describeHandleProblem(platform: PlatformCode, input: string): string | null {
  const parsed = parse(platform, input);
  if ('handle' in parsed) return null;
  const name = PLATFORM_LABEL[platform];
  switch (parsed.problem) {
    case 'empty':
      return `Вставьте ссылку на аккаунт ${name} или его имя.`;
    case 'foreignHost':
      return `Это ссылка не на ${name}. Выберите другую площадку или вставьте ссылку на аккаунт ${name}.`;
    case 'youTubeChannelId':
      return 'Нужна ссылка с именем канала: youtube.com/@имя. Её видно на странице канала под названием.';
    case 'spaces':
      return 'В имени аккаунта не бывает пробелов. Проверьте, не исправил ли телефон текст сам.';
    case 'pattern':
      if (platform === 'telegram') return 'Имя канала Telegram — от 5 до 32 знаков: латинские буквы, цифры и _. Например: t.me/tashkent_food.';
      if (platform === 'youTube')
        return 'Имя канала YouTube — от 3 до 30 знаков: латинские буквы, цифры, точка, _ и -. Например: youtube.com/@tashkent_food.';
      return `Имя аккаунта ${name} — от 2 до 30 знаков: латинские буквы, цифры, точка и _. Например: @tashkent_food.`;
  }
}
