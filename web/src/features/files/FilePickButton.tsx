import { useRef, type ReactNode } from 'react';
import type { FilePurpose } from '@/shared/api/types';
import { Button, type ButtonProps } from '@/shared/ui';
import { acceptFor } from './filePolicy';

interface FilePickButtonProps extends Omit<ButtonProps, 'onClick' | 'children'> {
  purpose: FilePurpose;
  multiple?: boolean;
  onFiles: (files: File[]) => void;
  children: ReactNode;
  /** Имя для поля выбора файла (видят экранные читатели и тесты), по умолчанию — текст кнопки. */
  inputLabel: string;
}

/** Кнопка «Выбрать файл». Поле выбора спрятано; после выбора очищается — тот же файл можно выбрать снова. */
export function FilePickButton({ purpose, multiple = false, onFiles, children, inputLabel, ...button }: FilePickButtonProps) {
  const input = useRef<HTMLInputElement>(null);

  return (
    <>
      <Button variant="secondary" {...button} onClick={() => input.current?.click()}>
        {children}
      </Button>
      <input
        ref={input}
        type="file"
        className="visually-hidden"
        tabIndex={-1}
        aria-label={inputLabel}
        accept={acceptFor(purpose)}
        multiple={multiple}
        disabled={button.disabled}
        onChange={(event) => {
          const files = event.currentTarget.files ? [...event.currentTarget.files] : [];
          event.currentTarget.value = '';
          if (files.length > 0) onFiles(files);
        }}
      />
    </>
  );
}
