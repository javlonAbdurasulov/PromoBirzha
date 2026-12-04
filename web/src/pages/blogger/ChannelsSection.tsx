import { useMutation } from '@tanstack/react-query';
import { Plus } from 'lucide-react';
import { useState } from 'react';
import { describeError } from '@/features/auth/serverErrors';
import { PLATFORM_LABEL } from '@/features/profile/labels';
import { profileApi } from '@/features/profile/profileApi';
import type { Market, OwnBloggerProfile, OwnChannel } from '@/shared/api/types';
import { Button, Card, EmptyState, Modal, useToast } from '@/shared/ui';
import { ChannelForm } from './ChannelForm';
import { ChannelRow } from './ChannelRow';
import { useProfileCache } from './useProfileCache';

const MAX_CHANNELS = 10;

type Editing = { kind: 'add' } | { kind: 'edit'; channel: OwnChannel } | null;

/** Площадки блогера: одна площадка — одна строка, как в каталоге. */
export function ChannelsSection({ profile, market }: { profile: OwnBloggerProfile; market: Market }) {
  const toast = useToast();
  const cache = useProfileCache();
  const [editing, setEditing] = useState<Editing>(null);
  const [removing, setRemoving] = useState<OwnChannel | null>(null);

  const remove = useMutation({
    mutationFn: profileApi.removeChannel,
    onSuccess: (_, channelId) => {
      cache.removeChannel(channelId);
      setRemoving(null);
      toast.show('Площадка удалена.', 'success');
    },
    onError: (error) => toast.show(describeError(error), 'error'),
  });

  return (
    <Card className="cabinet__section" aria-labelledby="channels-title">
      <div className="cabinet__section-head">
        <div>
          <h2 id="channels-title">Площадки и цены</h2>
          <p className="cabinet__text">
            Охваты — средние просмотры одной публикации за выбранный период. Пока их не проверили, заказчик видит пометку «со
            слов блогера».
          </p>
        </div>
        {profile.channels.length < MAX_CHANNELS && (
          <Button variant="secondary" icon={<Plus size={16} strokeWidth={1.75} />} onClick={() => setEditing({ kind: 'add' })}>
            Добавить площадку
          </Button>
        )}
      </div>

      {profile.channels.length === 0 ? (
        <EmptyState
          title="Пока нет ни одной площадки"
          description="Добавьте канал или аккаунт, где размещаете рекламу: Telegram, Instagram, TikTok или YouTube."
          action={<Button onClick={() => setEditing({ kind: 'add' })}>Добавить площадку</Button>}
        />
      ) : (
        <ul className="channels" aria-label="Площадки">
          {profile.channels.map((channel) => (
            <ChannelRow
              key={channel.id}
              channel={channel}
              market={market}
              onEdit={() => setEditing({ kind: 'edit', channel })}
              onRemove={() => setRemoving(channel)}
            />
          ))}
        </ul>
      )}

      {editing && (
        <ChannelForm
          market={market}
          channel={editing.kind === 'edit' ? editing.channel : null}
          onClose={() => setEditing(null)}
          onSaved={(channel) => {
            cache.setChannel(channel);
            setEditing(null);
            toast.show(editing.kind === 'add' ? 'Площадка добавлена. Подтвердите, что аккаунт ваш.' : 'Площадка обновлена.', 'success');
          }}
        />
      )}

      <Modal
        open={removing !== null}
        title="Удалить площадку?"
        onClose={() => setRemoving(null)}
        actions={
          <>
            <Button variant="secondary" onClick={() => setRemoving(null)}>
              Отмена
            </Button>
            <Button variant="danger" loading={remove.isPending} loadingLabel="Удаляем" onClick={() => removing && remove.mutate(removing.id)}>
              Удалить
            </Button>
          </>
        }
      >
        {removing && (
          <p>
            {PLATFORM_LABEL[removing.platform]} @{removing.handle} пропадёт из профиля вместе с ценами. Если аккаунт был подтверждён,
            подтверждать придётся заново.
          </p>
        )}
      </Modal>
    </Card>
  );
}
