import { useEffect, useId } from 'react';

/**
 * Несохранённые правки в формах кабинета.
 * Форма сообщает «у меня есть правки» (`useUnsavedChanges`), один `UnsavedChangesGuard` на кабинет
 * спрашивает перед уходом со страницы. Один на всех — потому что в React Router активен только один блокер.
 */
const dirtyForms = new Set<string>();
const listeners = new Set<() => void>();

export function subscribeUnsaved(listener: () => void) {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}
export function hasUnsaved() {
  return dirtyForms.size > 0;
}
function mark(id: string, dirty: boolean) {
  if (dirty === dirtyForms.has(id)) return;
  if (dirty) dirtyForms.add(id);
  else dirtyForms.delete(id);
  listeners.forEach((listener) => listener());
}
/** Забыть правки: человек сам решил уйти без сохранения. */
export function discardUnsaved() {
  if (dirtyForms.size === 0) return;
  dirtyForms.clear();
  listeners.forEach((listener) => listener());
}

let askLeave: (() => Promise<boolean>) | null = null;
/** Окно-вопрос регистрирует себя здесь, чтобы спросить и не из-за перехода. */
export function setLeaveAsker(ask: (() => Promise<boolean>) | null) {
  askLeave = ask;
}
/** Спросить до действия, которое уведёт со страницы не переходом (например, «Выйти»). true — можно уходить. */
export function confirmLeaveIfUnsaved(): Promise<boolean> {
  if (!hasUnsaved() || !askLeave) return Promise.resolve(true);
  return askLeave();
}

/** Форма сообщает, есть ли в ней несохранённые правки. Ушли со страницы — правки забываются. */
export function useUnsavedChanges(dirty: boolean) {
  const id = useId();
  useEffect(() => {
    mark(id, dirty);
  }, [id, dirty]);
  useEffect(() => () => mark(id, false), [id]);
}
