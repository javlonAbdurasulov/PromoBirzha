import { ArrowLeft, ImagePlus, Trash2 } from 'lucide-react';
import { useEffect, useRef, useState } from 'react';
import { describeError } from '@/features/auth/serverErrors';
import { FilePickButton } from '@/features/files/FilePickButton';
import { MAX_GALLERY, rulesText } from '@/features/files/filePolicy';
import { shrinkImage } from '@/features/files/shrinkImage';
import { UploadList } from '@/features/files/UploadList';
import { useUploads } from '@/features/files/useUploads';
import { profileApi } from '@/features/profile/profileApi';
import type { OwnBloggerProfile } from '@/shared/api/types';
import { Button, useToast } from '@/shared/ui';
import { useProfileCache } from './useProfileCache';

/**
 * Галерея аккаунта (ADR 0030): до пяти скриншотов — как выглядит лента, примеры постов, сторис.
 * Каждый проверенный файл сразу добавляется в профиль; порядок можно поменять, первый — главный.
 */
export function GallerySection({ profile }: { profile: OwnBloggerProfile }) {
  const cache = useProfileCache();
  const toast = useToast();
  const gallery = profile.gallery ?? [];
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  // Файлы готовы по одному, а сохраняем галерею целиком — по очереди и от последнего ответа сервера.
  const latest = useRef(gallery.map((image) => image.fileId));
  const galleryKey = gallery.map((image) => image.fileId).join(',');
  useEffect(() => {
    latest.current = galleryKey ? galleryKey.split(',') : [];
  }, [galleryKey]);
  const queue = useRef<Promise<void>>(Promise.resolve());

  const save = (fileIds: string[], done?: string) => {
    queue.current = queue.current.then(async () => {
      setSaving(true);
      setError(null);
      try {
        const saved = await profileApi.setGallery(fileIds);
        latest.current = (saved.gallery ?? []).map((image) => image.fileId);
        cache.setProfile(saved);
        if (done) toast.show(done, 'success');
      } catch (failure) {
        setError(describeError(failure));
      } finally {
        setSaving(false);
      }
    });
    return queue.current;
  };

  const uploads = useUploads('gallery', {
    max: Math.max(0, MAX_GALLERY - gallery.length),
    onInvalid: setError,
    onReady: (upload) => {
      if (!upload.fileId) return;
      const fileId = upload.fileId;
      void save([...latest.current.filter((id) => id !== fileId), fileId], 'Картинка добавлена в галерею.').then(() => uploads.remove(upload.key));
    },
  });

  const move = (index: number) => {
    const ids = [...latest.current];
    const [item] = ids.splice(index, 1);
    if (!item) return;
    ids.splice(index - 1, 0, item);
    void save(ids);
  };

  const full = gallery.length + uploads.items.length >= MAX_GALLERY;

  return (
    <section className="gallery-own" aria-labelledby="gallery-title">
      <h3 id="gallery-title" className="media__title">
        Галерея аккаунта
      </h3>
      <p className="media__hint">
        До {MAX_GALLERY} скриншотов: как выглядит ваша лента, удачные посты или сторис. Заказчик увидит их в профиле. {rulesText('gallery')}.
      </p>
      {gallery.length > 0 && (
        <ul className="gallery-own__list">
          {gallery.map((image, index) => (
            <li key={image.fileId} className="gallery-own__item">
              <img src={image.url} alt={`Картинка ${index + 1} из галереи`} loading="lazy" />
              <div className="gallery-own__actions">
                {index > 0 && (
                  <Button variant="ghost" icon={<ArrowLeft size={16} strokeWidth={1.75} />} aria-label={`Сдвинуть картинку ${index + 1} левее`} onClick={() => move(index)} disabled={saving} />
                )}
                <Button
                  variant="ghost"
                  icon={<Trash2 size={16} strokeWidth={1.75} />}
                  aria-label={`Убрать картинку ${index + 1}`}
                  disabled={saving}
                  onClick={() => void save(latest.current.filter((id) => id !== image.fileId), 'Картинка убрана из галереи.')}
                 />
              </div>
            </li>
          ))}
        </ul>
      )}
      <UploadList uploads={uploads} label="Картинки для галереи" />
      {error && (
        <p className="media__error" role="alert">
          {error}
        </p>
      )}
      {!full && (
        <div>
          <FilePickButton
            purpose="gallery"
            multiple
            inputLabel="Галерея: выбрать картинки"
            icon={<ImagePlus size={16} strokeWidth={1.75} />}
            onFiles={(files) => {
              setError(null);
              void Promise.all(files.map((file) => shrinkImage('gallery', file))).then((ready) => uploads.add(ready));
            }}
          >
            Добавить картинки
          </FilePickButton>
        </div>
      )}
    </section>
  );
}
