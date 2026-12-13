import { ImagePlus, RotateCcw, Trash2 } from 'lucide-react';
import { useState, type ReactNode } from 'react';
import { describeError } from '@/features/auth/serverErrors';
import { Button } from '@/shared/ui';
import { FilePickButton } from './FilePickButton';
import { rulesText } from './filePolicy';
import { shrinkImage } from './shrinkImage';
import { useUploads, type Upload } from './useUploads';
import './files.css';

interface MediaUploaderProps {
  purpose: 'avatar' | 'cover' | 'companyLogo' | 'portfolioCover';
  title: string;
  /** Что это за картинка и где её увидят. */
  hint: string;
  /** Текущая картинка: адрес из профиля или null. */
  currentUrl: string | null;
  /** Что показать, пока картинки нет: инициалы, пустую обложку. */
  placeholder: ReactNode;
  shape: 'round' | 'wide' | 'square';
  /** Привязать проверенный файл к профилю (null — убрать картинку). */
  save: (fileId: string | null) => Promise<void>;
}

function progressText(upload: Upload | undefined, saving: boolean): string | null {
  if (saving) return 'Сохраняем';
  if (!upload) return null;
  if (upload.stage === 'uploading') return `Загружается, ${Math.round(upload.progress * 100)} %`;
  if (upload.stage === 'checking') return 'Проверяем файл';
  return null;
}

/**
 * Фото профиля, обложка, логотип: выбрать → предпросмотр сразу, пока файл грузится и проверяется →
 * картинка в профиле. Старая картинка остаётся на месте, пока новая не прошла проверку.
 */
export function MediaUploader({ purpose, title, hint, currentUrl, placeholder, shape, save }: MediaUploaderProps) {
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const uploads = useUploads(purpose, {
    max: 1,
    onReady: (upload) => void attach(upload),
    onInvalid: setError,
  });
  const upload = uploads.items[0];

  async function attach(ready: Upload) {
    if (!ready.fileId) return;
    setSaving(true);
    try {
      await save(ready.fileId);
      uploads.clear();
    } catch (failure) {
      setError(describeError(failure));
    } finally {
      setSaving(false);
    }
  }

  const pick = async (files: File[]) => {
    setError(null);
    uploads.clear();
    const [file] = files;
    if (!file) return;
    // Фото с телефона — мегабайты; в профиле и каталоге столько не нужно: уменьшаем до загрузки (ADR 0028).
    uploads.add([await shrinkImage(purpose, file)]);
  };

  const removeCurrent = async () => {
    setError(null);
    setSaving(true);
    try {
      await save(null);
    } catch (failure) {
      setError(describeError(failure));
    } finally {
      setSaving(false);
    }
  };

  const progress = progressText(upload, saving);
  const failed = upload && (upload.stage === 'failed' || upload.stage === 'rejected') ? upload : null;
  // Новая картинка видна сразу, пока грузится; не прошла проверку — снова показываем прежнюю.
  const fresh = upload && !failed ? upload.previewUrl : null;
  const preview = fresh ?? currentUrl;
  const busy = saving || uploads.busy;

  return (
    <div className={`media media--${shape}`}>
      <div className="media__frame" aria-busy={busy || undefined}>
        {preview ? <img className="media__image" src={preview} alt={fresh ? `${title}: новая, ещё загружается` : `${title}: текущая`} /> : placeholder}
        {progress && (
          <span className="media__progress" aria-hidden="true">
            <span style={{ width: `${Math.round((upload?.progress ?? 1) * 100)}%` }} />
          </span>
        )}
      </div>
      <div className="media__body">
        <h3 className="media__title">{title}</h3>
        <p className="media__hint">
          {hint} {rulesText(purpose)}.
        </p>
        <p className="media__status" aria-live="polite">
          {progress}
        </p>
        {(error || failed) && (
          <p className="media__error" role="alert">
            {error ?? failed?.error}
          </p>
        )}
        <div className="media__actions">
          <FilePickButton
            purpose={purpose}
            onFiles={(files) => void pick(files)}
            disabled={busy}
            icon={<ImagePlus size={16} strokeWidth={1.75} />}
            inputLabel={`${title}: выбрать файл`}
          >
            {currentUrl ? 'Заменить' : 'Загрузить'}
          </FilePickButton>
          {failed?.stage === 'failed' && (
            <Button variant="ghost" icon={<RotateCcw size={16} strokeWidth={1.75} />} onClick={() => uploads.retry(failed.key)}>
              Повторить
            </Button>
          )}
          {currentUrl && !upload && (
            <Button
              variant="ghost"
              icon={<Trash2 size={16} strokeWidth={1.75} />}
              onClick={() => void removeCurrent()}
              disabled={busy}
              aria-label={`Убрать: ${title.toLowerCase()}`}
            >
              Убрать
            </Button>
          )}
        </div>
      </div>
    </div>
  );
}
