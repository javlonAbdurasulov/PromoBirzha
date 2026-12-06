import { FileText, Film, RotateCcw, X } from 'lucide-react';
import { formatSize } from './filePolicy';
import type { Upload, Uploads } from './useUploads';
import './files.css';

function stageText(upload: Upload): string {
  switch (upload.stage) {
    case 'uploading':
      return upload.progress > 0 ? `Загружается, ${Math.round(upload.progress * 100)} %` : 'Загружается';
    case 'checking':
      return 'Проверяем файл';
    case 'ready':
      return 'Готово';
    default:
      return upload.error ?? 'Не получилось';
  }
}

export function UploadThumb({ upload }: { upload: Pick<Upload, 'kind' | 'previewUrl'> }) {
  if (upload.previewUrl) return <img className="upload__thumb" src={upload.previewUrl} alt="" />;
  const Icon = upload.kind === 'video' ? Film : FileText;
  return (
    <span className="upload__thumb upload__thumb--icon" aria-hidden="true">
      <Icon size={20} strokeWidth={1.75} />
    </span>
  );
}

/**
 * Список загрузок: что за файл, сколько отправлено, проверка, итог. Ошибка — тут же, у файла,
 * с «Повторить»; отклонённый проверкой файл повторять бессмысленно — только убрать.
 */
export function UploadList({ uploads, label = 'Файлы' }: { uploads: Uploads; label?: string }) {
  if (uploads.items.length === 0) return null;

  return (
    <ul className="uploads" aria-label={label}>
      {uploads.items.map((upload) => {
        const failed = upload.stage === 'failed' || upload.stage === 'rejected';
        return (
          <li key={upload.key} className={`upload upload--${upload.stage}`}>
            <UploadThumb upload={upload} />
            <div className="upload__body">
              <span className="upload__name">{upload.name}</span>
              <span className="upload__meta" role={failed ? 'alert' : undefined}>
                {formatSize(upload.size)}, {stageText(upload)}
              </span>
              {(upload.stage === 'uploading' || upload.stage === 'checking') && (
                <span
                  className={`upload__bar${upload.stage === 'checking' ? ' upload__bar--checking' : ''}`}
                  role="progressbar"
                  aria-label={`Загрузка ${upload.name}`}
                  aria-valuemin={0}
                  aria-valuemax={100}
                  aria-valuenow={upload.stage === 'checking' ? undefined : Math.round(upload.progress * 100)}
                >
                  <span style={{ width: `${Math.round(upload.progress * 100)}%` }} />
                </span>
              )}
            </div>
            <div className="upload__actions">
              {upload.stage === 'failed' && (
                <button type="button" className="icon-button" onClick={() => uploads.retry(upload.key)} aria-label={`Повторить загрузку ${upload.name}`}>
                  <RotateCcw size={16} strokeWidth={1.75} aria-hidden="true" />
                </button>
              )}
              <button type="button" className="icon-button" onClick={() => uploads.remove(upload.key)} aria-label={`Убрать ${upload.name}`}>
                <X size={16} strokeWidth={1.75} aria-hidden="true" />
              </button>
            </div>
          </li>
        );
      })}
    </ul>
  );
}
