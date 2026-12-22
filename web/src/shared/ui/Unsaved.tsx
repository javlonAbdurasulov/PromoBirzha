import { useEffect, useState, useSyncExternalStore } from 'react';
import { useBlocker } from 'react-router';
import { Button } from './Button';
import { Modal } from './Modal';
import { discardUnsaved, hasUnsaved, setLeaveAsker, subscribeUnsaved } from './unsavedStore';

/** Пометка рядом с заголовком формы: правки есть, но ещё не сохранены. */
export function UnsavedMark({ dirty, text = 'Есть несохранённые изменения' }: { dirty: boolean; text?: string }) {
  return (
    <span className="unsaved-mark" role="status">
      {dirty && (
        <>
          <span className="unsaved-mark__dot" aria-hidden="true" />
          {text}
        </>
      )}
    </span>
  );
}

/** Спрашивает перед уходом, пока в какой-то форме есть несохранённые правки: и внутри сайта, и при закрытии вкладки. */
export function UnsavedChangesGuard() {
  const unsaved = useSyncExternalStore(subscribeUnsaved, hasUnsaved, hasUnsaved);
  // Спрашиваем хранилище в момент перехода: после «Сохранить» форма уводит со страницы раньше, чем перерисуется это окно.
  const blocker = useBlocker(({ currentLocation, nextLocation }) => hasUnsaved() && currentLocation.pathname !== nextLocation.pathname);

  useEffect(() => {
    if (!unsaved) return;
    const onBeforeUnload = (event: BeforeUnloadEvent) => {
      event.preventDefault();
    };
    window.addEventListener('beforeunload', onBeforeUnload);
    return () => window.removeEventListener('beforeunload', onBeforeUnload);
  }, [unsaved]);

  // Вопрос не из-за перехода, а перед действием (выход из аккаунта).
  const [asked, setAsked] = useState<((leave: boolean) => void) | null>(null);
  useEffect(() => {
    setLeaveAsker(() => new Promise<boolean>((resolve) => setAsked(() => resolve)));
    return () => setLeaveAsker(null);
  }, []);

  const stay = () => {
    asked?.(false);
    setAsked(null);
    blocker.reset?.();
  };
  const leave = () => {
    discardUnsaved();
    asked?.(true);
    setAsked(null);
    blocker.proceed?.();
  };

  return (
    <Modal
      open={blocker.state === 'blocked' || asked !== null}
      title="Изменения не сохранены"
      onClose={stay}
      actions={
        <>
          <Button variant="secondary" onClick={leave}>
            Уйти без сохранения
          </Button>
          <Button onClick={stay}>Остаться</Button>
        </>
      }
    >
      <p>Если уйти сейчас, правки пропадут. Останьтесь и нажмите «Сохранить» — или уйдите без них.</p>
    </Modal>
  );
}
