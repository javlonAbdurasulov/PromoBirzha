import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Laptop, LogOut } from 'lucide-react';
import { useState } from 'react';
import { authApi } from '@/features/auth/authApi';
import { describeError } from '@/features/auth/serverErrors';
import { describeDevice } from '@/features/auth/userAgent';
import { ApiError } from '@/shared/api/problem';
import type { SessionInfo } from '@/shared/api/types';
import { signedOutEverywhere } from '@/shared/auth';
import { Button, Card, ErrorState, Modal, Skeleton, useToast } from '@/shared/ui';
import { PLATFORM_TIME_ZONE } from '@/shared/lib/date';

const SESSIONS_KEY = ['auth', 'sessions'] as const;

const lastSeen = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit', timeZone: PLATFORM_TIME_ZONE });

export function SessionsSection() {
  const queryClient = useQueryClient();
  const toast = useToast();
  const [confirmAll, setConfirmAll] = useState(false);
  const sessions = useQuery({ queryKey: SESSIONS_KEY, queryFn: authApi.sessions });

  const revoke = useMutation({
    mutationFn: authApi.revokeSession,
    onSuccess: () => {
      toast.show('Устройство отключено.', 'success');
      void queryClient.invalidateQueries({ queryKey: SESSIONS_KEY });
    },
    onError: (error) => toast.show(describeError(error), 'error'),
  });

  const logoutAll = useMutation({
    mutationFn: authApi.logoutAll,
    onSuccess: () => {
      setConfirmAll(false);
      // Страница защищённая: после выхода охрана сама отправит на вход, а там будет это пояснение.
      signedOutEverywhere('Вы вышли на всех устройствах.');
    },
    onError: (error) => toast.show(describeError(error), 'error'),
  });

  return (
    <Card className="security__section" aria-labelledby="sessions-title">
      <div className="security__head">
        <div>
          <h2 id="sessions-title">Устройства</h2>
          <p className="security__text">Где сейчас выполнен вход. Незнакомое устройство — отключите его и смените пароль.</p>
        </div>
        <Button variant="danger" onClick={() => setConfirmAll(true)} icon={<LogOut size={16} strokeWidth={1.75} />}>
          Выйти на всех устройствах
        </Button>
      </div>

      {sessions.isPending && <Skeleton height={120} />}
      {sessions.isError && (
        <ErrorState
          title="Не удалось загрузить устройства"
          error={sessions.error instanceof ApiError ? sessions.error : new ApiError('unexpected', describeError(sessions.error))}
          onRetry={() => void sessions.refetch()}
        />
      )}
      {sessions.data && (
        <ul className="devices" aria-label="Устройства">
          {sessions.data.map((item) => (
            <DeviceRow
              key={item.id}
              session={item}
              revoking={revoke.isPending && revoke.variables === item.id}
              onRevoke={() => revoke.mutate(item.id)}
            />
          ))}
        </ul>
      )}

      <Modal
        open={confirmAll}
        title="Выйти на всех устройствах?"
        onClose={() => setConfirmAll(false)}
        actions={
          <>
            <Button variant="secondary" onClick={() => setConfirmAll(false)}>
              Отмена
            </Button>
            <Button variant="danger" loading={logoutAll.isPending} loadingLabel="Выходим" onClick={() => logoutAll.mutate()}>
              Выйти везде
            </Button>
          </>
        }
      >
        <p>Сессии на всех телефонах и компьютерах завершатся, включая этот. Чтобы продолжить работу, войдите заново.</p>
      </Modal>
    </Card>
  );
}

function DeviceRow({ session, revoking, onRevoke }: { session: SessionInfo; revoking: boolean; onRevoke: () => void }) {
  return (
    <li className="device">
      <span className="device__icon" aria-hidden="true">
        <Laptop size={20} strokeWidth={1.75} />
      </span>
      <div className="device__body">
        <span className="device__name">
          {describeDevice(session.userAgent)}
          {session.current && <span className="device__current">Это устройство</span>}
        </span>
        <span className="device__meta">Активность: {lastSeen.format(new Date(session.lastSeenAt))}</span>
        {session.ipAddress && <span className="device__meta">IP-адрес: {session.ipAddress}</span>}
      </div>
      {!session.current && (
        <Button variant="ghost" onClick={onRevoke} loading={revoking} loadingLabel="Отключаем">
          Отключить
        </Button>
      )}
    </li>
  );
}
