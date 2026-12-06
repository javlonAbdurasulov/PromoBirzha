import { Download, FileText, Film, ImageOff } from 'lucide-react';
import type { Attachment } from '@/shared/api/types';
import { formatSize, kindOf } from './filePolicy';
import { useFileLink } from './useFileLink';
import './files.css';

/** Картинка закрытого файла: сначала короткая ссылка, потом сама картинка прямо из хранилища. */
function ImageTile({ file }: { file: Attachment }) {
  const link = useFileLink(file.id);
  const label = `Открыть ${file.fileName} (${formatSize(Number(file.size))}) в новой вкладке`;

  if (link.isError) {
    return (
      <span className="attachment-tile attachment-tile--broken" role="img" aria-label={`${file.fileName}: не удалось загрузить`}>
        <ImageOff size={20} strokeWidth={1.75} aria-hidden="true" />
      </span>
    );
  }
  if (!link.url) return <span className="attachment-tile attachment-tile--loading" aria-label={`${file.fileName}: загружается`} role="img" />;

  return (
    <a className="attachment-tile" href={link.url} target="_blank" rel="noopener noreferrer" onClick={link.open} aria-label={label}>
      <img src={link.url} alt="" loading="lazy" />
    </a>
  );
}

/** Видео — сразу плеер: модератору нужно досмотреть запись экрана, а не скачивать её. */
function VideoTile({ file }: { file: Attachment }) {
  const link = useFileLink(file.id);
  return (
    <figure className="attachment-video">
      {link.url ? (
        <video src={link.url} controls preload="metadata" aria-label={file.fileName} />
      ) : (
        <span className="attachment-tile attachment-tile--loading" role="img" aria-label={`${file.fileName}: загружается`} />
      )}
      <figcaption>
        <Film size={14} strokeWidth={1.75} aria-hidden="true" /> {file.fileName}, {formatSize(Number(file.size))}
      </figcaption>
    </figure>
  );
}

/** Документ — ссылкой на скачивание: PDF хранилище отдаёт файлом, а не открывает в браузере. */
function FileChip({ file }: { file: Attachment }) {
  const link = useFileLink(file.id, { download: true });
  const content = (
    <>
      <FileText size={16} strokeWidth={1.75} aria-hidden="true" />
      <span className="attachment-chip__name">{file.fileName}</span>
      <span className="attachment-chip__size">{formatSize(Number(file.size))}</span>
      <Download size={14} strokeWidth={1.75} aria-hidden="true" />
    </>
  );

  if (!link.url) {
    return (
      <span className="attachment-chip attachment-chip--waiting" aria-label={`${file.fileName}: ${link.isError ? 'не удалось получить ссылку' : 'готовим ссылку'}`}>
        {content}
      </span>
    );
  }
  return (
    <a className="attachment-chip" href={link.url} onClick={link.open} aria-label={`Скачать ${file.fileName} (${formatSize(Number(file.size))})`}>
      {content}
    </a>
  );
}

/** Вложения сообщения или заявки: картинки плиткой, видео плеером, документы ссылками. */
export function Attachments({ files, className }: { files: Attachment[]; className?: string }) {
  if (files.length === 0) return null;
  const images = files.filter((file) => kindOf(file.contentType) === 'image');
  const videos = files.filter((file) => kindOf(file.contentType) === 'video');
  const documents = files.filter((file) => kindOf(file.contentType) === 'pdf');

  return (
    <div className={['attachments', className].filter(Boolean).join(' ')}>
      {images.length > 0 && (
        <div className="attachments__images">
          {images.map((file) => (
            <ImageTile key={file.id} file={file} />
          ))}
        </div>
      )}
      {videos.map((file) => (
        <VideoTile key={file.id} file={file} />
      ))}
      {documents.length > 0 && (
        <div className="attachments__docs">
          {documents.map((file) => (
            <FileChip key={file.id} file={file} />
          ))}
        </div>
      )}
    </div>
  );
}
