import { useQueryClient } from '@tanstack/react-query';
import { useRef } from 'react';
import { Link, type LinkProps } from 'react-router';
import { prefersSavingData } from '@/shared/lib/network';
import { profileApi, profileKeys } from './profileApi';

/** Мышь задержалась на ссылке — значит, вероятно, нажмут. Пролёт мимо по списку ничего не грузит. */
const HOVER_DELAY_MS = 150;
/** Как и у страницы профиля: свежий профиль повторно не запрашиваем. */
const FRESH_MS = 30_000;

type ProfileLinkProps = Omit<LinkProps, 'to' | 'onMouseEnter' | 'onMouseLeave' | 'onFocus' | 'onTouchStart'> & { profileId: string };

/**
 * Ссылка на профиль блогера, которая начинает загружать профиль чуть раньше нажатия:
 * при наведении мыши, при касании пальцем (касание приходит раньше «клика» на телефоне) и при фокусе с клавиатуры.
 * К моменту перехода ответ уже в кэше или в пути — страница открывается без ожидания (ADR 0027).
 */
export function ProfileLink({ profileId, ...props }: ProfileLinkProps) {
  const queryClient = useQueryClient();
  const timer = useRef<number | undefined>(undefined);

  const prefetch = () => {
    window.clearTimeout(timer.current);
    if (prefersSavingData()) return;
    void queryClient.prefetchQuery({
      queryKey: profileKeys.publicBlogger(profileId),
      queryFn: () => profileApi.publicBlogger(profileId),
      staleTime: FRESH_MS,
    });
  };

  return (
    <Link
      {...props}
      to={`/bloggers/${profileId}`}
      onMouseEnter={() => {
        window.clearTimeout(timer.current);
        timer.current = window.setTimeout(prefetch, HOVER_DELAY_MS);
      }}
      onMouseLeave={() => window.clearTimeout(timer.current)}
      onFocus={prefetch}
      onTouchStart={prefetch}
    />
  );
}
