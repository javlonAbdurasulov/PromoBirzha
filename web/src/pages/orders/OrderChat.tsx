import { useInfiniteQuery, useQueryClient } from '@tanstack/react-query';
import { FileText, Paperclip, RotateCcw } from 'lucide-react';
import { useEffect, useId, useLayoutEffect, useRef, useState, type FormEvent, type KeyboardEvent } from 'react';
import { describeError } from '@/features/auth/serverErrors';
import { Attachments } from '@/features/files/Attachments';
import { acceptFor, MAX_MESSAGE_FILES } from '@/features/files/filePolicy';
import { UploadList } from '@/features/files/UploadList';
import { useUploads } from '@/features/files/useUploads';
import { chatClosedReason, type ChatViewer } from '@/features/orders/chatRules';
import { appendMessage, refreshOrder } from '@/features/orders/orderLive';
import { orderKeys, ordersApi } from '@/features/orders/ordersApi';
import { toNumber } from '@/shared/api/required';
import type { Order, OrderMessage, OrderSide } from '@/shared/api/types';
import { useHubStatus, watchOrder } from '@/shared/realtime/orderHub';
import { Button, Card, FormAlert, Skeleton } from '@/shared/ui';
import { PLATFORM_TIME_ZONE, tashkentDayOf } from '@/shared/lib/date';

const MAX_LENGTH = 2000;
/** Без живого соединения переписка подтягивается опросом. */
const POLL_MS = 15_000;

interface Pending {
  clientId: string;
  text: string;
  fileIds: string[];
  /** Имена вложений — показать в ленте, пока сообщение отправляется. */
  fileNames: string[];
  failed: string | null;
}

const time = new Intl.DateTimeFormat('ru-RU', { hour: '2-digit', minute: '2-digit', timeZone: PLATFORM_TIME_ZONE });
const dayTime = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit', timeZone: PLATFORM_TIME_ZONE });

function when(iso: string): string {
  const date = new Date(iso);
  return tashkentDayOf(date) === tashkentDayOf(new Date()) ? time.format(date) : dayTime.format(date);
}

/**
 * Переписка внутри заказа. Новые сообщения приходят сразу через хаб; без соединения — раз в 15 секунд.
 * Неотправленное сообщение остаётся в ленте с кнопкой «Повторить» и тем же clientId — сервер не задвоит его.
 */
export function OrderChat({ order, viewer }: { order: Order; viewer: ChatViewer }) {
  const queryClient = useQueryClient();
  const titleId = useId();
  const listRef = useRef<HTMLOListElement>(null);
  const hub = useHubStatus();
  const [text, setText] = useState('');
  const [pending, setPending] = useState<Pending[]>([]);
  const [error, setError] = useState<string | null>(null);
  const closed = chatClosedReason(order, viewer);
  const fileInput = useRef<HTMLInputElement>(null);
  // Модератор файлы не прикладывает: загружать могут только стороны заказа.
  const canAttach = viewer !== 'staff';
  const uploads = useUploads('chatAttachment', { max: MAX_MESSAGE_FILES, onInvalid: setError });

  useEffect(() => watchOrder(order.id), [order.id]);

  const messages = useInfiniteQuery({
    queryKey: orderKeys.messages(order.id),
    queryFn: ({ pageParam }) => ordersApi.messages(order.id, pageParam),
    initialPageParam: null as string | null,
    // Страницы идут от новых к старым: следующая — сообщения раньше самого раннего из загруженных.
    getNextPageParam: (last) => (last.hasMore ? (last.items[0]?.id ?? null) : null),
    refetchInterval: hub === 'live' ? false : POLL_MS,
  });

  const items = messages.data ? [...messages.data.pages].reverse().flatMap((page) => page.items) : [];
  const lastId = items.at(-1)?.id;
  const unread = toNumber(order.unreadMessages) ?? 0;

  // Видим ленту — значит, прочитали. Модератор отметки не ставит: у него нет «своих» непрочитанных.
  useEffect(() => {
    if (viewer === 'staff' || !lastId || unread === 0) return;
    void ordersApi
      .markRead(order.id)
      .then(() => refreshOrder(queryClient, order.id))
      .catch(() => undefined);
  }, [viewer, lastId, unread, order.id, queryClient]);

  // Новое сообщение внизу — прокручиваем к нему, если человек и так был внизу ленты.
  const stickToBottom = useRef(true);
  useLayoutEffect(() => {
    const list = listRef.current;
    if (list && stickToBottom.current) list.scrollTop = list.scrollHeight;
  }, [lastId, pending.length]);

  const deliver = async (item: Pending) => {
    try {
      const message = await ordersApi.send(order.id, item.clientId, item.text, item.fileIds);
      appendMessage(queryClient, message);
      setPending((list) => list.filter((p) => p.clientId !== item.clientId));
      void refreshOrder(queryClient, order.id);
    } catch (failure) {
      setPending((list) => list.map((p) => (p.clientId === item.clientId ? { ...p, failed: describeError(failure) } : p)));
    }
  };

  const submit = (event?: FormEvent) => {
    event?.preventDefault();
    const clean = text.trim();
    if (uploads.busy) {
      setError('Дождитесь, пока файлы загрузятся и пройдут проверку.');
      return;
    }
    if (uploads.blocked) {
      setError('Уберите файлы, которые не загрузились, или загрузите их заново.');
      return;
    }
    const ready = uploads.items.filter((upload) => upload.stage === 'ready' && upload.fileId);
    if (clean.length === 0 && ready.length === 0) {
      setError('Напишите сообщение или приложите файл.');
      return;
    }
    if (clean.length > MAX_LENGTH) {
      setError(`Сообщение — не длиннее ${MAX_LENGTH} символов.`);
      return;
    }
    setError(null);
    const item: Pending = {
      clientId: crypto.randomUUID(),
      text: clean,
      fileIds: ready.map((upload) => upload.fileId as string),
      fileNames: ready.map((upload) => upload.name),
      failed: null,
    };
    setPending((list) => [...list, item]);
    setText('');
    uploads.clear();
    stickToBottom.current = true;
    void deliver(item);
  };

  const retry = (item: Pending) => {
    setPending((list) => list.map((p) => (p.clientId === item.clientId ? { ...p, failed: null } : p)));
    void deliver({ ...item, failed: null });
  };

  // Enter отправляет, Shift+Enter — новая строка, как в мессенджерах.
  const onKeyDown = (event: KeyboardEvent<HTMLTextAreaElement>) => {
    if (event.key === 'Enter' && !event.shiftKey && !event.nativeEvent.isComposing) {
      event.preventDefault();
      submit();
    }
  };

  return (
    <Card className="order__section chat" aria-labelledby={titleId}>
      <div className="chat__head">
        <h2 id={titleId}>Переписка</h2>
        {hub !== 'live' && !messages.isPending && <span className="chat__offline">Новые сообщения — с задержкой до 15 секунд</span>}
      </div>

      {messages.isPending ? (
        <Skeleton height={120} />
      ) : messages.isError ? (
        <FormAlert>
          Не удалось загрузить переписку.{' '}
          <button type="button" className="link-button" onClick={() => void messages.refetch()}>
            Повторить
          </button>
        </FormAlert>
      ) : (
        <>
          {messages.hasNextPage && (
            <Button
              variant="ghost"
              className="chat__older"
              loading={messages.isFetchingNextPage}
              loadingLabel="Загружаем"
              onClick={() => void messages.fetchNextPage()}
            >
              Показать более ранние
            </Button>
          )}
          {items.length === 0 && pending.length === 0 ? (
            <p className="chat__empty">{emptyText(viewer)}</p>
          ) : (
            <ol
              ref={listRef}
              className="chat__list"
              aria-label="Сообщения"
              aria-live="polite"
              onScroll={(event) => {
                const list = event.currentTarget;
                stickToBottom.current = list.scrollHeight - list.scrollTop - list.clientHeight < 48;
              }}
            >
              {items.map((message) => (
                <Message key={message.id} message={message} order={order} viewer={viewer} />
              ))}
              {pending.map((item) => (
                <li key={item.clientId} className="chat__msg chat__msg--mine chat__msg--pending">
                  <span className="chat__author">Вы</span>
                  {item.text && <p className="chat__text">{item.text}</p>}
                  {item.fileNames.length > 0 && (
                    <ul className="chat__pending-files" aria-label="Вложения">
                      {item.fileNames.map((name, index) => (
                        <li key={`${index}-${name}`}>
                          <FileText size={14} strokeWidth={1.75} aria-hidden="true" /> {name}
                        </li>
                      ))}
                    </ul>
                  )}
                  {item.failed ? (
                    <span className="chat__failed">
                      Не отправлено: {item.failed}{' '}
                      <button type="button" className="link-button" onClick={() => retry(item)}>
                        <RotateCcw size={13} strokeWidth={2} aria-hidden="true" /> Повторить
                      </button>
                    </span>
                  ) : (
                    <span className="chat__time">отправляется…</span>
                  )}
                </li>
              ))}
            </ol>
          )}
        </>
      )}

      {closed ? (
        <p className="chat__closed">{closed}</p>
      ) : (
        <form className={`chat__form${canAttach ? ' chat__form--attach' : ''}`} onSubmit={submit} noValidate>
          {canAttach && <UploadList uploads={uploads} label="Вложения к сообщению" />}
          {canAttach && (
            <>
              <button
                type="button"
                className="icon-button chat__attach"
                onClick={() => fileInput.current?.click()}
                aria-label="Приложить файл"
                title={`Фото или PDF, до ${MAX_MESSAGE_FILES} файлов`}
              >
                <Paperclip size={18} strokeWidth={1.75} aria-hidden="true" />
              </button>
              <input
                ref={fileInput}
                type="file"
                className="visually-hidden"
                tabIndex={-1}
                aria-label="Файлы к сообщению"
                accept={acceptFor('chatAttachment')}
                multiple
                onChange={(event) => {
                  const files = event.currentTarget.files ? [...event.currentTarget.files] : [];
                  event.currentTarget.value = '';
                  setError(null);
                  uploads.add(files);
                }}
              />
            </>
          )}
          <label className="visually-hidden" htmlFor={`${titleId}-text`}>
            Сообщение
          </label>
          <textarea
            id={`${titleId}-text`}
            className="field__control field__control--multiline chat__input"
            rows={2}
            maxLength={MAX_LENGTH}
            placeholder={viewer === 'staff' ? 'Сообщение обеим сторонам от модератора' : 'Сообщение'}
            value={text}
            aria-invalid={error ? true : undefined}
            onChange={(event) => setText(event.target.value)}
            onKeyDown={onKeyDown}
          />
          <Button type="submit">Отправить</Button>
          {error && (
            <span className="field__error chat__error" role="alert">
              {error}
            </span>
          )}
        </form>
      )}
    </Card>
  );
}

function emptyText(viewer: ChatViewer): string {
  if (viewer === 'company') return 'Здесь можно уточнить задачу, прислать макет или ссылку. Блогер увидит сообщение сразу.';
  if (viewer === 'blogger') return 'Здесь можно задать вопрос заказчику по задаче. Он увидит сообщение сразу.';
  return 'Стороны ещё не переписывались.';
}

function authorName(side: OrderSide, order: Order, viewer: ChatViewer): string {
  if (side === 'staff') return viewer === 'staff' ? 'Модератор (вы)' : 'Модератор';
  if (side === viewer) return 'Вы';
  // Блогер в сделке — аккаунт, на котором выходит реклама; имя и фамилия — только в его профиле.
  return side === 'company' ? order.companyName : `@${order.handle}`;
}

function Message({ message, order, viewer }: { message: OrderMessage; order: Order; viewer: ChatViewer }) {
  const mine = message.side === viewer;
  return (
    <li className={`chat__msg${mine ? ' chat__msg--mine' : ''}${message.side === 'staff' ? ' chat__msg--staff' : ''}`}>
      <span className="chat__author">{authorName(message.side, order, viewer)}</span>
      {message.text && <p className="chat__text">{message.text}</p>}
      <Attachments files={message.attachments} className="chat__files" />
      <time className="chat__time" dateTime={message.createdAt}>
        {when(message.createdAt)}
      </time>
    </li>
  );
}
