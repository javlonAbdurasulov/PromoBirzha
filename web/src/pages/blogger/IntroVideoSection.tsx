import { Film, RotateCcw, Trash2 } from 'lucide-react';
import { useState } from 'react';
import { describeError } from '@/features/auth/serverErrors';
import { FilePickButton } from '@/features/files/FilePickButton';
import { checkFile, MAX_INTRO_SECONDS, rulesText, videoDuration } from '@/features/files/filePolicy';
import { useUploads } from '@/features/files/useUploads';
import { profileApi } from '@/features/profile/profileApi';
import type { OwnBloggerProfile } from '@/shared/api/types';
import { Button, useToast } from '@/shared/ui';
import { useProfileCache } from './useProfileCache';

function stageText(stage: string, progress: number): string | null {
  if (stage === 'uploading') return `Загружается, ${Math.round(progress * 100)} %`;
  if (stage === 'checking') return 'Проверяем видео';
  return null;
}

/**
 * Видео-визитка (ADR 0030): до 30 секунд о себе и своей аудитории. Длину проверяем сразу в браузере,
 * сервер проверит её ещё раз по самому файлу.
 */
export function IntroVideoSection({ profile }: { profile: OwnBloggerProfile }) {
  const cache = useProfileCache();
  const toast = useToast();
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const current = profile.introVideoUrl ?? null;

  const save = async (fileId: string | null) => {
    setSaving(true);
    setError(null);
    try {
      cache.setProfile(await profileApi.setIntroVideo(fileId));
      toast.show(fileId ? 'Видео-визитка в профиле.' : 'Видео-визитка убрана.', 'success');
    } catch (failure) {
      setError(describeError(failure));
    } finally {
      setSaving(false);
    }
  };

  const uploads = useUploads('introVideo', {
    max: 1,
    onInvalid: setError,
    onReady: (upload) => {
      if (!upload.fileId) return;
      void save(upload.fileId).then(() => uploads.clear());
    },
  });
  const upload = uploads.items[0];
  const failed = upload && (upload.stage === 'failed' || upload.stage === 'rejected') ? upload : null;
  const progress = upload ? stageText(upload.stage, upload.progress) : null;

  const pick = async (files: File[]) => {
    setError(null);
    uploads.clear();
    const [file] = files;
    if (!file) return;
    const wrong = checkFile('introVideo', file);
    if (wrong) {
      setError(wrong);
      return;
    }
    const seconds = await videoDuration(file);
    if (seconds !== null && seconds > MAX_INTRO_SECONDS + 0.5) {
      setError(`Видео длится ${Math.round(seconds)} секунд, а можно до ${MAX_INTRO_SECONDS}. Обрежьте его и загрузите снова.`);
      return;
    }
    uploads.add([file]);
  };

  return (
    <section className="intro-own" aria-labelledby="intro-title">
      <h3 id="intro-title" className="media__title">
        Видео-визитка
      </h3>
      <p className="media__hint">
        До {MAX_INTRO_SECONDS} секунд: кто вы, о чём блог и кто вас смотрит. Заказчик увидит его вверху профиля. {rulesText('introVideo')}.
      </p>
      {current && (
        <video className="intro-own__video" src={current} controls preload="none" aria-label="Ваша видео-визитка" />
      )}
      <p className="media__status" aria-live="polite">
        {saving ? 'Сохраняем' : progress}
      </p>
      {(error || failed) && (
        <p className="media__error" role="alert">
          {error ?? failed?.error}
        </p>
      )}
      <div className="media__actions">
        <FilePickButton
          purpose="introVideo"
          inputLabel="Видео-визитка: выбрать файл"
          icon={<Film size={16} strokeWidth={1.75} />}
          disabled={saving || uploads.busy}
          onFiles={(files) => void pick(files)}
        >
          {current ? 'Заменить видео' : 'Загрузить видео'}
        </FilePickButton>
        {failed?.stage === 'failed' && (
          <Button variant="ghost" icon={<RotateCcw size={16} strokeWidth={1.75} />} onClick={() => uploads.retry(failed.key)}>
            Повторить
          </Button>
        )}
        {current && !upload && (
          <Button variant="ghost" icon={<Trash2 size={16} strokeWidth={1.75} />} onClick={() => void save(null)} disabled={saving}>
            Убрать видео
          </Button>
        )}
      </div>
    </section>
  );
}
