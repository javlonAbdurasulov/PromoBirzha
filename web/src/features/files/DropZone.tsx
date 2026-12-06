import { Upload as UploadIcon } from 'lucide-react';
import { useState, type DragEvent, type ReactNode } from 'react';
import type { FilePurpose } from '@/shared/api/types';
import { FilePickButton } from './FilePickButton';
import { rulesText } from './filePolicy';
import './files.css';

interface DropZoneProps {
  purpose: FilePurpose;
  onFiles: (files: File[]) => void;
  /** Подпись кнопки выбора. */
  label: string;
  /** Что именно загружать — над правилами про типы и размер. */
  children?: ReactNode;
  disabled?: boolean;
}

/** Выбор нескольких файлов: кнопкой или перетаскиванием. Кнопка остаётся главным способом — перетаскивание дополняет. */
export function DropZone({ purpose, onFiles, label, children, disabled = false }: DropZoneProps) {
  const [over, setOver] = useState(false);

  const onDragOver = (event: DragEvent<HTMLDivElement>) => {
    if (disabled || !event.dataTransfer.types.includes('Files')) return;
    event.preventDefault();
    event.dataTransfer.dropEffect = 'copy';
    setOver(true);
  };

  const onDrop = (event: DragEvent<HTMLDivElement>) => {
    if (disabled) return;
    event.preventDefault();
    setOver(false);
    const files = [...event.dataTransfer.files];
    if (files.length > 0) onFiles(files);
  };

  return (
    <div className={`dropzone${over ? ' dropzone--over' : ''}`} onDragOver={onDragOver} onDragLeave={() => setOver(false)} onDrop={onDrop}>
      {children}
      <p className="dropzone__text">Перетащите файлы сюда или выберите. {rulesText(purpose)}.</p>
      <FilePickButton purpose={purpose} multiple onFiles={onFiles} disabled={disabled} icon={<UploadIcon size={16} strokeWidth={1.75} />} inputLabel={label}>
        {label}
      </FilePickButton>
    </div>
  );
}
