import type { FilePurpose } from '@/shared/api/types';
import { contentTypeOf } from './filePolicy';

/**
 * Самая длинная сторона фото, которое реально показываем (с запасом на экраны с плотными пикселями).
 * Фото с телефона — 4000 px и 3–5 МБ; аватар в каталоге — 48 px. Уменьшаем и сжимаем в WebP до загрузки (ADR 0028).
 */
const MAX_SIDE: Partial<Record<FilePurpose, number>> = {
  avatar: 512,
  companyLogo: 512,
  cover: 1920,
  portfolioCover: 1080,
  gallery: 1600,
};

const RASTER = new Set(['image/jpeg', 'image/png', 'image/webp']);

/**
 * Уменьшить фото перед загрузкой. Что-то не так (старый браузер, не картинка, WebP не умеет, вышло не меньше) —
 * отдаём исходный файл: сервер его примет, просто он тяжелее. Скриншоты статистики и вложения не трогаем —
 * там важна каждая цифра.
 */
export async function shrinkImage(purpose: FilePurpose, file: File, quality = 0.85): Promise<File> {
  const maxSide = MAX_SIDE[purpose];
  if (!maxSide || !RASTER.has(contentTypeOf(file)) || typeof createImageBitmap !== 'function') return file;
  try {
    const bitmap = await createImageBitmap(file, { imageOrientation: 'from-image' });
    const scale = Math.min(1, maxSide / Math.max(bitmap.width, bitmap.height));
    const width = Math.max(1, Math.round(bitmap.width * scale));
    const height = Math.max(1, Math.round(bitmap.height * scale));
    const canvas = document.createElement('canvas');
    canvas.width = width;
    canvas.height = height;
    const context = canvas.getContext('2d');
    if (!context) {
      bitmap.close();
      return file;
    }
    context.drawImage(bitmap, 0, 0, width, height);
    bitmap.close();
    const blob = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, 'image/webp', quality));
    // Safari старше 14 вместо WebP отдаёт PNG — тогда оставляем исходник.
    if (!blob || blob.type !== 'image/webp' || blob.size >= file.size) return file;
    const name = `${file.name.replace(/\.[^.]+$/, '') || 'photo'}.webp`;
    return new File([blob], name, { type: 'image/webp', lastModified: Date.now() });
  } catch {
    return file;
  }
}
