import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { CircleCheck, Send } from 'lucide-react';
import { useEffect, useState } from 'react';
import { describeError } from '@/features/auth/serverErrors';
import { notificationKeys, notificationsApi } from '@/features/notifications/notificationsApi';
import { ApiError } from '@/shared/api/problem';
import type { TelegramLink } from '@/shared/api/types';
import { Button, Card, ErrorState, FormAlert, Skeleton, useToast } from '@/shared/ui';
import { PLATFORM_TIME_ZONE } from '@/shared/lib/date';

const clock = new Intl.DateTimeFormat('ru-RU', { hour: '2-digit', minute: '2-digit', timeZone: PLATFORM_TIME_ZONE });
const since = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', year: 'numeric', timeZone: PLATFORM_TIME_ZONE });

/** Пока ждём «Start» в боте, спрашиваем сервер раз в 3 секунды: привязка случается в Telegram, не на сайте. */
const WAIT_POLL_MS = 3_000;

/**
 * Подключение Telegram одноразовой ссылкой: сайт выдаёт ссылку на бота, человек нажимает «Start»,
 * бот связывает чат с аккаунтом. Код в ссылке действует 10 минут и только один раз.
 */
export function TelegramSection() {
  const queryClient = useQueryClient();
  const toast = useToast();
  const [link, setLink] = useState<TelegramLink | null>(null);
  const status = useQuery({ queryKey: notificationKeys.telegram, queryFn: notificationsApi.telegram });
  const linked = status.data?.linked ?? false;

  useEffect(() => {
    if (!link) return;
    let active = true;
    const timer = setInterval(() => {
      void (async () => {
        try {
          const next = await queryClient.fetchQuery({ queryKey: notificationKeys.telegram, queryFn: notificationsApi.telegram, staleTime: 0 });
          if (!active || !next.linked) return;
          setLink(null);
          toast.show('Telegram подключён: уведомления придут в чат с ботом.', 'success');
        } catch {
          // Сеть моргнула — спросим в следующий раз.
        }
      })();
    }, WAIT_POLL_MS);
    return () => {
      active = false;
      clearInterval(timer);
    };
  }, [link, queryClient, toast]);

  const create = useMutation({ mutationFn: notificationsApi.telegramLink, onSuccess: setLink });
  const unlink = useMutation({
    mutationFn: notificationsApi.unlinkTelegram,
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: notificationKeys.telegram });
      toast.show('Telegram отключён. Уведомления туда больше не придут.', 'success');
    },
  });

  return (
    <Card className="telegram" aria-labelledby="telegram-title">
      <div className="telegram__head">
        <div>
          <h2 id="telegram-title">Telegram</h2>
          <p className="nsettings__text">
            Бот присылает уведомления в личный чат. Отвечать на заказы и писать в переписку по-прежнему нужно на сайте.
          </p>
        </div>
        {status.data?.available && (
          <span className={linked ? 'telegram__state telegram__state--on' : 'telegram__state'}>
            {linked && <CircleCheck size={14} strokeWidth={2} aria-hidden="true" />}
            {linked ? 'Подключён' : 'Не подключён'}
          </span>
        )}
      </div>

      {status.isPending && <Skeleton height={56} />}
      {status.isError && (
        <ErrorState
          error={status.error instanceof ApiError ? status.error : new ApiError('unexpected', 'Не удалось узнать, подключён ли Telegram.')}
          onRetry={() => void status.refetch()}
        />
      )}

      {status.data && !status.data.available && (
        <p className="nsettings__text">Уведомления в Telegram пока недоступны. Почта и колокольчик на сайте работают.</p>
      )}

      {status.data?.available && linked && (
        <div className="telegram__actions">
          <p>
            {status.data.username ? `@${status.data.username}` : 'Ваш чат'}
            {status.data.linkedAt && `, с ${since.format(new Date(status.data.linkedAt))}`}
          </p>
          <Button variant="secondary" loading={unlink.isPending} loadingLabel="Отключаем" onClick={() => unlink.mutate()}>
            Отключить
          </Button>
        </div>
      )}

      {status.data?.available && !linked && !link && (
        <div className="telegram__actions">
          <Button icon={<Send size={16} strokeWidth={1.75} />} loading={create.isPending} loadingLabel="Готовим ссылку" onClick={() => create.mutate()}>
            Подключить Telegram
          </Button>
        </div>
      )}

      {status.data?.available && !linked && link && (
        <div className="telegram__steps" role="status">
          <ol>
            <li>Откройте чат с ботом{status.data.botUsername ? ` @${status.data.botUsername}` : ''} по кнопке ниже.</li>
            <li>Нажмите «Start» — бот ответит, что всё готово, а здесь появится «Подключён».</li>
          </ol>
          <div className="telegram__actions">
            <a className="btn btn--primary" href={link.url} target="_blank" rel="noopener noreferrer">
              <span className="btn__label">
                <Send size={16} strokeWidth={1.75} aria-hidden="true" />
                Открыть Telegram
              </span>
            </a>
            <span className="nsettings__text">Ссылка действует до {clock.format(new Date(link.expiresAt))} и только один раз.</span>
            <Button variant="ghost" loading={create.isPending} loadingLabel="Готовим ссылку" onClick={() => create.mutate()}>
              Новая ссылка
            </Button>
          </div>
        </div>
      )}

      {(create.isError || unlink.isError) && <FormAlert>{describeError(create.error ?? unlink.error)}</FormAlert>}
    </Card>
  );
}
