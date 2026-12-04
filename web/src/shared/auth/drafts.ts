/**
 * Черновики форм (профиль, отклик) живут в sessionStorage под префиксом.
 * При выходе удаляются все: следующий человек за этим компьютером не увидит чужих данных.
 */
const PREFIX = 'promobirzha:draft:';

export function saveDraft(key: string, value: unknown): void {
  try {
    sessionStorage.setItem(PREFIX + key, JSON.stringify(value));
  } catch {
    // Хранилище недоступно (приватный режим) — черновик просто не сохранится.
  }
}

export function readDraft<T>(key: string): T | null {
  try {
    const raw = sessionStorage.getItem(PREFIX + key);
    return raw === null ? null : (JSON.parse(raw) as T);
  } catch {
    return null;
  }
}

export function clearDrafts(): void {
  for (const storage of [sessionStorage, localStorage]) {
    try {
      const keys: string[] = [];
      for (let i = 0; i < storage.length; i++) {
        const key = storage.key(i);
        if (key?.startsWith(PREFIX)) keys.push(key);
      }
      keys.forEach((key) => storage.removeItem(key));
    } catch {
      // Хранилище недоступно — чистить нечего.
    }
  }
}
