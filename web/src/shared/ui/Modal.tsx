import { X } from 'lucide-react';
import { useEffect, useId, useRef, type ReactNode } from 'react';
import { Button } from './Button';

export interface ModalProps {
  open: boolean;
  title: string;
  onClose: () => void;
  children: ReactNode;
  actions?: ReactNode;
  /** Широкая модалка — для большого календаря и таблиц. */
  wide?: boolean;
}

/**
 * Модалка на нативном <dialog>: браузер сам держит фокус внутри, закрывает по Esc
 * и делает остальную страницу недоступной для клавиатуры и экранного читателя.
 */
export function Modal({ open, title, onClose, children, actions, wide = false }: ModalProps) {
  const ref = useRef<HTMLDialogElement>(null);
  const titleId = useId();

  useEffect(() => {
    const dialog = ref.current;
    if (!dialog) return;
    if (open && !dialog.open) {
      // jsdom не реализует showModal — в тестах откатываемся на атрибут open.
      if (typeof dialog.showModal === 'function') dialog.showModal();
      else dialog.setAttribute('open', '');
    }
    if (!open && dialog.open) {
      if (typeof dialog.close === 'function') dialog.close();
      else dialog.removeAttribute('open');
    }
  }, [open]);

  return (
    <dialog
      ref={ref}
      className={wide ? 'modal modal--wide' : 'modal'}
      aria-labelledby={titleId}
      onCancel={(event) => {
        event.preventDefault();
        onClose();
      }}
      onClick={(event) => {
        if (event.target === ref.current) onClose();
      }}
    >
      {open && (
        <>
          <div className="modal__head">
            <h2 id={titleId} className="modal__title">
              {title}
            </h2>
            <Button variant="ghost" className="modal__close" onClick={onClose} aria-label="Закрыть">
              <X size={20} strokeWidth={1.75} aria-hidden="true" />
            </Button>
          </div>
          <div className="modal__body">
            {children}
            {actions && <div className="modal__actions">{actions}</div>}
          </div>
        </>
      )}
    </dialog>
  );
}
