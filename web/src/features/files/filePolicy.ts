import type { FilePurpose } from '@/shared/api/types';

/**
 * Какие файлы куда можно загрузить — те же правила, что на сервере (Domain/Files/FilePolicy).
 * Проверяем заранее, чтобы не гнать в хранилище видео на 300 МБ и не ждать отказа. Сервер всё равно проверит
 * и сам файл: по первым байтам, а не по расширению.
 */

const MB = 1024 * 1024;

const JPEG = 'image/jpeg';
const PNG = 'image/png';
const WEBP = 'image/webp';
const MP4 = 'video/mp4';
const PDF = 'application/pdf';

const images = (max: number) => ({ [JPEG]: max, [PNG]: max, [WEBP]: max });

const LIMITS: Record<FilePurpose, Record<string, number>> = {
  avatar: images(5 * MB),
  companyLogo: images(5 * MB),
  cover: images(8 * MB),
  statsProof: { ...images(10 * MB), [MP4]: 100 * MB },
  chatAttachment: { ...images(10 * MB), [PDF]: 20 * MB },
  portfolioCover: images(5 * MB),
  gallery: images(8 * MB),
  reportProof: images(10 * MB),
  introVideo: { [MP4]: 150 * MB },
};

/** Сколько файлов за раз: в заявке на проверку статистики и в одном сообщении (как на сервере). */
export const MAX_STATS_FILES = 10;
export const MAX_MESSAGE_FILES = 5;
/** Скриншотов к одной цифре отчёта (ADR 0038). */
export const MAX_REPORT_FILES = 3;
/** Галерея аккаунта (ADR 0030) и длина видео-визитки — до минуты (ADR 0034). */
export const MAX_GALLERY = 5;
export const MAX_INTRO_SECONDS = 60;

const BY_EXTENSION: Record<string, string> = {
  jpg: JPEG,
  jpeg: JPEG,
  png: PNG,
  webp: WEBP,
  mp4: MP4,
  pdf: PDF,
};

const LABEL: Record<string, string> = { [JPEG]: 'JPG', [PNG]: 'PNG', [WEBP]: 'WebP', [MP4]: 'MP4', [PDF]: 'PDF' };

export type FileKind = 'image' | 'video' | 'pdf';

/** Тип файла для сервера. Браузер иногда пишет image/jpg или ничего — тогда смотрим на расширение. */
export function contentTypeOf(file: Pick<File, 'name' | 'type'>): string {
  const type = file.type.toLowerCase();
  if (type === 'image/jpg' || type === 'image/pjpeg') return JPEG;
  if (type) return type;
  const extension = file.name.split('.').pop()?.toLowerCase() ?? '';
  return BY_EXTENSION[extension] ?? '';
}

export function kindOf(contentType: string): FileKind {
  if (contentType === MP4) return 'video';
  if (contentType === PDF) return 'pdf';
  return 'image';
}

/** Для атрибута accept у выбора файла: и типы, и расширения — некоторые системы смотрят только на одно. */
export function acceptFor(purpose: FilePurpose): string {
  const types = Object.keys(LIMITS[purpose]);
  const extensions = Object.entries(BY_EXTENSION)
    .filter(([, type]) => types.includes(type))
    .map(([extension]) => `.${extension}`);
  return [...types, ...extensions].join(',');
}

const sizeFormat = new Intl.NumberFormat('ru-RU', { maximumFractionDigits: 1 });

/** «840 КБ», «2,4 МБ». */
export function formatSize(bytes: number): string {
  if (bytes < MB) return `${Math.max(1, Math.round(bytes / 1024))} КБ`;
  return `${sizeFormat.format(bytes / MB)} МБ`;
}

function joinOr(items: string[]): string {
  if (items.length <= 1) return items.join('');
  return `${items.slice(0, -1).join(', ')} или ${items.at(-1)}`;
}

/** Подсказка под выбором файла: «JPG, PNG или WebP до 5 МБ». Разные пределы — по отдельности. */
export function rulesText(purpose: FilePurpose): string {
  const groups = new Map<number, string[]>();
  for (const [type, max] of Object.entries(LIMITS[purpose])) {
    groups.set(max, [...(groups.get(max) ?? []), LABEL[type] ?? type]);
  }
  return [...groups.entries()].map(([max, labels]) => `${joinOr(labels)} до ${formatSize(max)}`).join(', ');
}

/** null — файл подходит; иначе — что не так, понятным текстом. */
export function checkFile(purpose: FilePurpose, file: Pick<File, 'name' | 'type' | 'size'>): string | null {
  const type = contentTypeOf(file);
  const max = LIMITS[purpose][type];
  if (max === undefined) return `«${file.name}» — такой файл сюда не подходит. Можно: ${rulesText(purpose)}.`;
  if (file.size === 0) return `«${file.name}» — пустой файл.`;
  if (file.size > max) return `«${file.name}» больше ${formatSize(max)}. Уменьшите файл и загрузите снова.`;
  return null;
}

/**
 * Длина видео в секундах — по метаданным, которые читает сам браузер. null — браузер не смог прочитать
 * (тогда решит сервер: он тоже смотрит длину и не пропустит видео длиннее минуты).
 */
export function videoDuration(file: File): Promise<number | null> {
  if (typeof URL.createObjectURL !== 'function' || typeof document === 'undefined') return Promise.resolve(null);
  return new Promise((resolve) => {
    const url = URL.createObjectURL(file);
    const video = document.createElement('video');
    const done = (value: number | null) => {
      URL.revokeObjectURL(url);
      resolve(value);
    };
    const timer = setTimeout(() => done(null), 5000);
    video.preload = 'metadata';
    video.onloadedmetadata = () => {
      clearTimeout(timer);
      done(Number.isFinite(video.duration) ? video.duration : null);
    };
    video.onerror = () => {
      clearTimeout(timer);
      done(null);
    };
    video.src = url;
  });
}
