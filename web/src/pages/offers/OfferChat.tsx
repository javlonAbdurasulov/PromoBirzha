import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect, useLayoutEffect, useRef, useState, type FormEvent, type KeyboardEvent } from 'react';
import { describeError } from '@/features/auth/serverErrors';
import { offerKeys, offersApi } from '@/features/offers/offersApi';
import { bloggerName } from '@/features/offers/offerText';
import { formatMoment } from '@/features/orders/orderText';
import type { Offer, OfferMessage } from '@/shared/api/types';
import { Button, Card, FormAlert, Skeleton } from '@/shared/ui';

/** Новые сообщения подтягиваются опросом: разговор о предложении не требует ответа в ту же секунду. */
const POLL_MS = 15_000;
const MAX_LENGTH = 2000;

/** Переписка по предложению. Не отправилось — текст остаётся в поле, повтор уходит с тем же ключом и не задвоится. */
export function OfferChat({ offer }: { offer: Offer }) {
  const queryClient = useQueryClient();
  const listRef = useRef<HTMLOListElement>(null);
  const [text, setText] = useState('');
  const [clientId, setClientId] = useState(() => crypto.randomUUID());
  const [empty, setEmpty] = useState(false);
  const open = offer.state === 'interested';
  const messages = useQuery({
    queryKey: offerKeys.messages(offer.id),
    queryFn: () => offersApi.messages(offer.id),
    refetchInterval: open ? POLL_MS : false,
  });
  const last = messages.data?.at(-1);

  useLayoutEffect(() => {
    const list = listRef.current;
    if (list) list.scrollTop = list.scrollHeight;
  }, [last?.id]);

  // Видим сообщение другой стороны — значит, прочитали: иначе о следующем не придёт уведомление.
  const incoming = open && last && last.side !== offer.viewerSide ? last.id : null;
  useEffect(() => {
    if (incoming) void offersApi.markRead(offer.id).catch(() => undefined);
  }, [incoming, offer.id]);

  const send = useMutation({
    mutationFn: (message: string) => offersApi.send(offer.id, clientId, message),
    onSuccess: (message) => {
      queryClient.setQueryData<OfferMessage[]>(offerKeys.messages(offer.id), (list = []) =>
        list.some((item) => item.id === message.id) ? list : [...list, message],
      );
      setText('');
      setClientId(crypto.randomUUID());
    },
  });

  const submit = (event?: FormEvent) => {
    event?.preventDefault();
    if (send.isPending) return;
    const clean = text.trim();
    setEmpty(clean.length === 0);
    if (clean) send.mutate(clean);
  };
  const onKeyDown = (event: KeyboardEvent<HTMLTextAreaElement>) => {
    if (event.key === 'Enter' && !event.shiftKey && !event.nativeEvent.isComposing) {
      event.preventDefault();
      submit();
    }
  };
  const author = (message: OfferMessage) =>
    message.side === offer.viewerSide ? 'Вы' : message.side === 'company' ? offer.company.name : bloggerName(offer);

  return (
    <Card className="order__section chat" aria-labelledby="offer-chat">
      <h2 id="offer-chat">Переписка</h2>
      {messages.isPending && <Skeleton height={120} />}
      {messages.isError && (
        <FormAlert>
          Не удалось загрузить переписку.{' '}
          <button type="button" className="link-button" onClick={() => void messages.refetch()}>
            Повторить
          </button>
        </FormAlert>
      )}
      {messages.isSuccess &&
        (messages.data.length === 0 ? (
          <p className="chat__empty">{open ? 'Напишите первым: предложите время для звонка или спросите об условиях.' : 'Сообщений не было.'}</p>
        ) : (
          <ol ref={listRef} className="chat__list" aria-label="Сообщения" aria-live="polite">
            {messages.data.map((message) => (
              <li key={message.id} className={`chat__msg${message.side === offer.viewerSide ? ' chat__msg--mine' : ''}`}>
                <span className="chat__author">{author(message)}</span>
                <p className="chat__text">{message.text}</p>
                <time className="chat__time" dateTime={message.createdAt}>
                  {formatMoment(message.createdAt)}
                </time>
              </li>
            ))}
          </ol>
        ))}
      {open && (
        <form className="chat__form" onSubmit={submit} noValidate>
          <label className="visually-hidden" htmlFor="offer-message">
            Сообщение
          </label>
          <textarea
            id="offer-message"
            className="field__control field__control--multiline chat__input"
            rows={2}
            maxLength={MAX_LENGTH}
            placeholder="Сообщение"
            value={text}
            aria-invalid={empty || send.isError ? true : undefined}
            onChange={(event) => setText(event.target.value)}
            onKeyDown={onKeyDown}
          />
          <Button type="submit" loading={send.isPending} loadingLabel="Отправляем">
            Отправить
          </Button>
          {(empty || send.isError) && (
            <span className="field__error chat__error" role="alert">
              {empty ? 'Напишите сообщение.' : describeError(send.error)}
            </span>
          )}
        </form>
      )}
    </Card>
  );
}
