/** Хранилище не приняло файл. expired — ссылка для загрузки устарела, нужна новая. */
export class StorageUploadError extends Error {
  readonly expired: boolean;

  constructor(message: string, expired: boolean) {
    super(message);
    this.name = 'StorageUploadError';
    this.expired = expired;
  }
}

/** Эти заголовки браузер ставит сам; попытка задать их руками даёт предупреждение в консоли. */
const BROWSER_HEADERS = new Set(['content-length', 'host', 'connection']);

/**
 * PUT файла напрямую в хранилище по подписанной ссылке, мимо нашего API. Через XMLHttpRequest, а не fetch:
 * только он сообщает, сколько уже отправлено, — без этого прогресса видео на 100 МБ выглядит зависшим.
 * Токен входа сюда не передаём: ссылка подписана сама.
 */
export function putFile(
  url: string,
  headers: Record<string, string>,
  file: Blob,
  onProgress: (share: number) => void,
  signal: AbortSignal,
): Promise<void> {
  return new Promise((resolve, reject) => {
    if (signal.aborted) {
      reject(new DOMException('Загрузка отменена', 'AbortError'));
      return;
    }

    const xhr = new XMLHttpRequest();
    xhr.open('PUT', url);
    for (const [name, value] of Object.entries(headers)) {
      if (!BROWSER_HEADERS.has(name.toLowerCase())) xhr.setRequestHeader(name, value);
    }

    xhr.upload.onprogress = (event) => {
      if (event.lengthComputable && event.total > 0) onProgress(Math.min(1, event.loaded / event.total));
    };
    xhr.onload = () => {
      if (xhr.status >= 200 && xhr.status < 300) {
        onProgress(1);
        resolve();
        return;
      }
      // S3 отвечает 403, когда подпись истекла (ссылка живёт 15 минут), — тогда загрузку начинаем заново.
      reject(
        xhr.status === 403
          ? new StorageUploadError('Ссылка для загрузки устарела. Нажмите «Повторить» — загрузим заново.', true)
          : new StorageUploadError('Хранилище не приняло файл. Попробуйте ещё раз.', false),
      );
    };
    xhr.onerror = () => reject(new StorageUploadError('Связь прервалась во время загрузки. Проверьте интернет и повторите.', false));
    xhr.onabort = () => reject(new DOMException('Загрузка отменена', 'AbortError'));

    signal.addEventListener('abort', () => xhr.abort(), { once: true });
    xhr.send(file);
  });
}
