import { useQueryClient } from '@tanstack/react-query';
import { profileKeys } from '@/features/profile/profileApi';
import type { OwnBloggerProfile, OwnChannel } from '@/shared/api/types';

/**
 * Ответ сервера — новое состояние профиля: кладём его в кэш сразу, без повторного запроса.
 * Площадка возвращается одна — подменяем её в списке. Версию профиля обновляем перезапросом:
 * сервер поменял её вместе с площадкой.
 */
export function useProfileCache() {
  const queryClient = useQueryClient();

  return {
    setProfile: (profile: OwnBloggerProfile) => queryClient.setQueryData(profileKeys.blogger, profile),
    setChannel: (channel: OwnChannel) => {
      queryClient.setQueryData<OwnBloggerProfile | null>(profileKeys.blogger, (current) => {
        if (!current) return current;
        const exists = current.channels.some((c) => c.id === channel.id);
        return {
          ...current,
          channels: exists ? current.channels.map((c) => (c.id === channel.id ? channel : c)) : [...current.channels, channel],
        };
      });
      void queryClient.invalidateQueries({ queryKey: profileKeys.blogger });
    },
    removeChannel: (channelId: string) => {
      queryClient.setQueryData<OwnBloggerProfile | null>(profileKeys.blogger, (current) =>
        current ? { ...current, channels: current.channels.filter((c) => c.id !== channelId) } : current,
      );
      void queryClient.invalidateQueries({ queryKey: profileKeys.blogger });
    },
    reload: () => queryClient.invalidateQueries({ queryKey: profileKeys.blogger }),
  };
}
