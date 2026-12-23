import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Heart } from 'lucide-react';
import { describeError } from '@/features/auth/serverErrors';
import { profileApi, profileKeys } from '@/features/profile/profileApi';
import { useSession } from '@/shared/auth';
import { useToast } from '@/shared/ui';
import { savedApi, savedKeys } from './savedApi';
import './saved.css';

interface SaveButtonProps {
  profileId: string;
  /** Для подписи: «@dilnoza_eats». */
  name: string;
  /** В строке каталога — только сердце, в профиле — со словами. */
  withText?: boolean;
}

/**
 * Сердце «в избранное» (ADR 0037). Отмечается сразу, не дожидаясь сервера; не получилось — возвращается и объясняем почему.
 * Гостю, сотруднику и на своём профиле не показываем.
 */
export function SaveButton({ profileId, name, withText = false }: SaveButtonProps) {
  const session = useSession();
  const role = session.status === 'authenticated' ? session.user.role : null;
  const member = role === 'company' || role === 'blogger';
  const queryClient = useQueryClient();
  const toast = useToast();
  const ids = useQuery({ queryKey: savedKeys.ids, queryFn: savedApi.ids, enabled: member, staleTime: 60_000 });
  const own = useQuery({ queryKey: profileKeys.blogger, queryFn: profileApi.ownBlogger, enabled: role === 'blogger' });
  const saved = ids.data?.includes(profileId) ?? false;

  const toggle = useMutation({
    mutationFn: (save: boolean) => (save ? savedApi.save(profileId) : savedApi.remove(profileId)),
    onMutate: async (save) => {
      await queryClient.cancelQueries({ queryKey: savedKeys.ids });
      queryClient.setQueryData<string[]>(savedKeys.ids, (list = []) => (save ? [...list, profileId] : list.filter((id) => id !== profileId)));
    },
    onError: (error, save) => {
      queryClient.setQueryData<string[]>(savedKeys.ids, (list = []) => (save ? list.filter((id) => id !== profileId) : [...list, profileId]));
      toast.show(describeError(error), 'error');
    },
    onSettled: () => queryClient.invalidateQueries({ queryKey: savedKeys.all }),
  });

  if (!member || !ids.isSuccess || (role === 'blogger' && own.data?.id === profileId)) return null;

  return (
    <button
      type="button"
      className={`save-button${withText ? ' save-button--text' : ''}`}
      aria-pressed={saved}
      aria-label={withText ? undefined : `В избранное: ${name}`}
      title={withText ? undefined : saved ? 'Убрать из избранного' : 'В избранное'}
      disabled={toggle.isPending}
      onClick={() => toggle.mutate(!saved)}
    >
      <Heart size={20} strokeWidth={1.75} aria-hidden="true" />
      {withText && (saved ? 'В избранном' : 'В избранное')}
    </button>
  );
}
