import { useCallback, useEffect, useRef, useState } from 'react';
import { describeError } from '@/features/auth/serverErrors';
import { ApiError } from '@/shared/api/problem';
import type { FilePurpose, StartUpload, StoredFileInfo } from '@/shared/api/types';
import { checkFile, contentTypeOf, kindOf, type FileKind } from './filePolicy';
import { filesApi } from './filesApi';
import { putFile, StorageUploadError } from './putFile';

/** Что видит человек: файл грузится, проверяется, готов, не загрузился (можно повторить) или отклонён проверкой. */
export type UploadStage = 'uploading' | 'checking' | 'ready' | 'failed' | 'rejected';

export interface Upload {
  key: string;
  name: string;
  size: number;
  contentType: string;
  kind: FileKind;
  /** Предпросмотр картинки до загрузки (object URL). null — не картинка или браузер не умеет. */
  previewUrl: string | null;
  stage: UploadStage;
  /** Доля отправленного, 0…1. */
  progress: number;
  /** id файла на сервере — появляется после начала загрузки. */
  fileId: string | null;
  /** Почему не получилось: для failed и rejected. */
  error: string | null;
}

/** С какого шага продолжать: повтор не начинает всё заново, если ссылка ещё жива или файл уже в хранилище. */
type Step = 'start' | 'put' | 'complete' | 'poll';

interface Job {
  file: File;
  step: Step;
  started: StartUpload | null;
  controller: AbortController | null;
}

export interface UseUploadsOptions {
  /** Сколько файлов можно держать одновременно (вместе с уже загруженными). */
  max?: number;
  /** Файл прошёл проверку. */
  onReady?: (upload: Upload) => void;
  /** Файл не подошёл ещё до загрузки: тип, размер, лимит количества. */
  onInvalid?: (message: string) => void;
}

/** Проверка обычно занимает секунды; дольше трёх минут ждать незачем — даём повторить. */
const CHECK_TIMEOUT_MS = 3 * 60_000;
const POLL_DELAYS_MS = [400, 800, 1200, 2000, 3000];

let sequence = 0;

function sleep(ms: number, signal: AbortSignal): Promise<void> {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(resolve, ms);
    signal.addEventListener(
      'abort',
      () => {
        clearTimeout(timer);
        reject(new DOMException('Загрузка отменена', 'AbortError'));
      },
      { once: true },
    );
  });
}

function previewOf(file: File, kind: FileKind): string | null {
  if (kind !== 'image' || typeof URL.createObjectURL !== 'function') return null;
  return URL.createObjectURL(file);
}

function release(upload: Upload) {
  if (upload.previewUrl && typeof URL.revokeObjectURL === 'function') URL.revokeObjectURL(upload.previewUrl);
}

/** Ссылка для загрузки жива ещё хотя бы минуту — иначе берём новую. */
function linkAlive(started: StartUpload): boolean {
  return new Date(started.expiresAt).getTime() - Date.now() > 60_000;
}

/**
 * Очередь загрузок: проверка до отправки → ссылка от API → PUT в хранилище с прогрессом → «готово» →
 * ожидание проверки (тип по содержимому, метаданные, антивирус). Каждый файл идёт сам по себе:
 * сбой одного не останавливает остальные, «Повторить» продолжает с упавшего шага.
 */
export function useUploads(purpose: FilePurpose, options: UseUploadsOptions = {}) {
  const [items, setItems] = useState<Upload[]>([]);
  const jobs = useRef(new Map<string, Job>());
  const itemsRef = useRef<Upload[]>([]);
  const optionsRef = useRef(options);

  useEffect(() => {
    optionsRef.current = options;
  });

  useEffect(() => {
    itemsRef.current = items;
  }, [items]);

  // Ушли со страницы — останавливаем отправку и освобождаем предпросмотры.
  useEffect(() => {
    const running = jobs.current;
    return () => {
      for (const job of running.values()) job.controller?.abort();
      running.clear();
      itemsRef.current.forEach(release);
    };
  }, []);

  const update = useCallback((key: string, patch: Partial<Upload>) => {
    setItems((list) => list.map((item) => (item.key === key ? { ...item, ...patch } : item)));
  }, []);

  /** Ответ сервера о файле: готов или отклонён — конец пути; true, если ждать больше нечего. */
  const settle = useCallback(
    (key: string, info: StoredFileInfo): boolean => {
      if (info.status === 'ready') {
        update(key, { stage: 'ready', progress: 1, error: null });
        const ready = itemsRef.current.find((item) => item.key === key);
        if (ready) optionsRef.current.onReady?.({ ...ready, stage: 'ready', fileId: info.id, error: null });
        return true;
      }
      if (info.status === 'rejected') {
        update(key, { stage: 'rejected', error: info.rejectMessage ?? 'Файл не прошёл проверку.' });
        return true;
      }
      return false;
    },
    [update],
  );

  const run = useCallback(
    async (key: string) => {
      const job = jobs.current.get(key);
      if (!job) return;
      const controller = new AbortController();
      job.controller = controller;
      const { signal } = controller;
      const contentType = contentTypeOf(job.file);

      try {
        if (job.step === 'put' && job.started && !linkAlive(job.started)) job.step = 'start';
        update(key, { stage: 'uploading', error: null, progress: job.step === 'start' || job.step === 'put' ? 0 : 1 });

        if (job.step === 'start') {
          job.started = await filesApi.start(purpose, job.file.name, contentType, job.file.size);
          job.step = 'put';
          update(key, { fileId: job.started.id });
        }
        const started = job.started;
        if (!started) throw new Error('Нет ссылки для загрузки.');
        if (signal.aborted) return;

        if (job.step === 'put') {
          await putFile(started.uploadUrl, started.uploadHeaders, job.file, (progress) => update(key, { progress }), signal);
          job.step = 'complete';
        }

        if (job.step === 'complete') {
          const info = await filesApi.complete(started.id);
          job.step = 'poll';
          if (settle(key, info)) return;
        }

        update(key, { stage: 'checking', progress: 1 });
        const since = Date.now();
        for (let attempt = 0; ; attempt++) {
          await sleep(POLL_DELAYS_MS[Math.min(attempt, POLL_DELAYS_MS.length - 1)] ?? 3000, signal);
          if (settle(key, await filesApi.get(started.id))) return;
          if (Date.now() - since > CHECK_TIMEOUT_MS) {
            throw new Error('Проверка файла затянулась. Нажмите «Повторить», чтобы узнать результат.');
          }
        }
      } catch (error) {
        if (signal.aborted || (error instanceof DOMException && error.name === 'AbortError')) return;
        if (error instanceof StorageUploadError && error.expired) job.step = 'start';
        // Сервер не нашёл файл в хранилище — отправим его ещё раз по той же ссылке (или по новой, если устарела).
        if (error instanceof ApiError && error.code === 'file.not_uploaded') job.step = 'put';
        const message =
          error instanceof StorageUploadError || (error instanceof Error && !(error instanceof ApiError))
            ? error.message
            : describeError(error);
        update(key, { stage: 'failed', error: message });
      }
    },
    [purpose, settle, update],
  );

  const add = useCallback(
    (files: Iterable<File>) => {
      const list = [...files];
      const max = optionsRef.current.max ?? Infinity;
      const room = max - itemsRef.current.length;
      if (list.length > room) {
        optionsRef.current.onInvalid?.(
          room <= 0 ? `Больше файлов добавить нельзя: не больше ${max}.` : `Можно добавить ещё ${room} — лишние не взяли.`,
        );
      }

      const added: Upload[] = [];
      for (const file of list.slice(0, Math.max(0, room))) {
        const problem = checkFile(purpose, file);
        if (problem) {
          optionsRef.current.onInvalid?.(problem);
          continue;
        }
        const contentType = contentTypeOf(file);
        const kind = kindOf(contentType);
        const key = `upload-${++sequence}`;
        jobs.current.set(key, { file, step: 'start', started: null, controller: null });
        added.push({
          key,
          name: file.name,
          size: file.size,
          contentType,
          kind,
          previewUrl: previewOf(file, kind),
          stage: 'uploading',
          progress: 0,
          fileId: null,
          error: null,
        });
      }
      if (added.length === 0) return;

      itemsRef.current = [...itemsRef.current, ...added];
      setItems((current) => [...current, ...added]);
      for (const upload of added) void run(upload.key);
    },
    [purpose, run],
  );

  const retry = useCallback(
    (key: string) => {
      if (!jobs.current.has(key)) return;
      void run(key);
    },
    [run],
  );

  const remove = useCallback((key: string) => {
    jobs.current.get(key)?.controller?.abort();
    jobs.current.delete(key);
    const removed = itemsRef.current.find((item) => item.key === key);
    if (removed) release(removed);
    itemsRef.current = itemsRef.current.filter((item) => item.key !== key);
    setItems((list) => list.filter((item) => item.key !== key));
  }, []);

  /** Всё отправлено (сообщение, заявка) — очищаем список. */
  const clear = useCallback(() => {
    for (const job of jobs.current.values()) job.controller?.abort();
    jobs.current.clear();
    itemsRef.current.forEach(release);
    itemsRef.current = [];
    setItems([]);
  }, []);

  const readyIds = items.flatMap((item) => (item.stage === 'ready' && item.fileId ? [item.fileId] : []));
  const busy = items.some((item) => item.stage === 'uploading' || item.stage === 'checking');
  const blocked = items.some((item) => item.stage === 'failed' || item.stage === 'rejected');

  return { items, add, retry, remove, clear, readyIds, busy, blocked };
}

export type Uploads = ReturnType<typeof useUploads>;
