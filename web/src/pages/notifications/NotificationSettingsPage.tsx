import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { KIND_HINT, KIND_TITLE, KINDS } from '@/entities/notification/notificationText';
import { describeError } from '@/features/auth/serverErrors';
import { notificationKeys, notificationsApi } from '@/features/notifications/notificationsApi';
import { ApiError } from '@/shared/api/problem';
import type { NotificationKind, NotificationSettings } from '@/shared/api/types';
import { Button, Card, ErrorState, FormAlert, Skeleton, useToast } from '@/shared/ui';
import { TelegramSection } from './TelegramSection';
import './notifications.css';

type Channel = 'email' | 'telegram';

const field = (channel: Channel, kind: NotificationKind) =>
  `${channel}${kind[0]?.toUpperCase()}${kind.slice(1)}` as keyof NotificationSettings;

/** Куда присылать уведомления: в приложении — всегда, почтой и в Telegram — по категориям. */
export function NotificationSettingsPage() {
  const settings = useQuery({ queryKey: notificationKeys.settings, queryFn: notificationsApi.settings });
  const telegram = useQuery({ queryKey: notificationKeys.telegram, queryFn: notificationsApi.telegram });

  return (
    <div className="page nsettings">
      <div>
        <h1 className="page__title">Уведомления</h1>
        <p className="page__lead">
          Колокольчик на сайте показывает всё. Выберите, что ещё присылать на почту и в Telegram, чтобы не пропустить заказ.
        </p>
      </div>

      <Card level="panel" className="nsettings__section" aria-labelledby="channels-title">
        <div>
          <h2 id="channels-title">Что и куда присылать</h2>
          <p className="nsettings__text">Письма о входе, смене пароля и почты приходят всегда — их отключить нельзя.</p>
        </div>
        {settings.isPending && <Skeleton height={200} />}
        {settings.isError && (
          <ErrorState
            error={settings.error instanceof ApiError ? settings.error : new ApiError('unexpected', 'Не удалось загрузить настройки.')}
            onRetry={() => void settings.refetch()}
          />
        )}
        {settings.data && <ChannelsForm initial={settings.data} telegramLinked={telegram.data?.linked ?? false} />}
      </Card>

      <TelegramSection />
    </div>
  );
}

function ChannelsForm({ initial, telegramLinked }: { initial: NotificationSettings; telegramLinked: boolean }) {
  const queryClient = useQueryClient();
  const toast = useToast();
  const [value, setValue] = useState(initial);
  const dirty = KINDS.some((kind) =>
    (['email', 'telegram'] as const).some((c) => (value[field(c, kind)] ?? true) !== (initial[field(c, kind)] ?? true)),
  );

  const save = useMutation({
    mutationFn: () => notificationsApi.saveSettings(value),
    onSuccess: (saved) => {
      queryClient.setQueryData(notificationKeys.settings, saved);
      toast.show('Настройки уведомлений сохранены.', 'success');
    },
  });

  const toggle = (channel: Channel, kind: NotificationKind) =>
    setValue((current) => ({ ...current, [field(channel, kind)]: !(current[field(channel, kind)] ?? true) }));

  return (
    <form
      className="nsettings__section"
      onSubmit={(event) => {
        event.preventDefault();
        save.mutate();
      }}
    >
      <table className="nsettings__table">
        <thead>
          <tr>
            <th scope="col">Категория</th>
            <th scope="col">На сайте</th>
            <th scope="col">Почта</th>
            <th scope="col">Telegram</th>
          </tr>
        </thead>
        <tbody>
          {KINDS.map((kind) => (
            <tr key={kind}>
              <th scope="row">
                <span className="nsettings__kind">
                  {KIND_TITLE[kind]}
                  <small>{KIND_HINT[kind]}</small>
                </span>
              </th>
              <td className="nsettings__always">всегда</td>
              {(['email', 'telegram'] as const).map((channel) => (
                <td key={channel}>
                  <input
                    type="checkbox"
                    className="nsettings__box"
                    checked={value[field(channel, kind)] ?? true}
                    onChange={() => toggle(channel, kind)}
                    aria-label={`${KIND_TITLE[kind]}: ${channel === 'email' ? 'на почту' : 'в Telegram'}`}
                  />
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>

      {!telegramLinked && (
        <p className="nsettings__text">Галочки в колонке Telegram заработают, когда вы подключите Telegram ниже.</p>
      )}
      {save.isError && <FormAlert>{describeError(save.error)}</FormAlert>}
      <div className="nsettings__foot">
        <Button type="submit" disabled={!dirty} loading={save.isPending} loadingLabel="Сохраняем">
          Сохранить
        </Button>
        {dirty && (
          <Button variant="ghost" onClick={() => setValue(initial)}>
            Отменить изменения
          </Button>
        )}
      </div>
    </form>
  );
}
