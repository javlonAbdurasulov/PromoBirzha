import { MediaUploader } from '@/features/files/MediaUploader';
import { profileApi } from '@/features/profile/profileApi';
import type { OwnBloggerProfile } from '@/shared/api/types';
import { initials } from '@/shared/lib/format';
import { Card, useToast } from '@/shared/ui';
import { GallerySection } from './GallerySection';
import { IntroVideoSection } from './IntroVideoSection';
import { useProfileCache } from './useProfileCache';

/** Фото профиля, обложка, галерея аккаунта и видео-визитка (ADR 0030). Фото видно в каталоге рядом с именем, обложка — вверху публичного профиля. */
export function MediaSection({ profile }: { profile: OwnBloggerProfile }) {
  const cache = useProfileCache();
  const toast = useToast();

  const saver = (apply: (fileId: string | null) => Promise<OwnBloggerProfile>, done: string, removed: string) => async (fileId: string | null) => {
    cache.setProfile(await apply(fileId));
    toast.show(fileId ? done : removed, 'success');
  };

  return (
    <Card className="cabinet__section" aria-labelledby="media-title">
      <h2 id="media-title">Фото, галерея и видео</h2>
      <MediaUploader
        purpose="avatar"
        shape="round"
        title="Фото профиля"
        hint="Видно в каталоге рядом с именем: лицо или логотип блога читаются лучше пейзажа."
        currentUrl={profile.avatarUrl ?? null}
        placeholder={<span className="avatar-placeholder">{initials(profile.displayName)}</span>}
        save={saver(profileApi.setAvatar, 'Фото профиля обновлено.', 'Фото профиля убрано.')}
      />
      <MediaUploader
        purpose="cover"
        shape="wide"
        title="Обложка"
        hint="Широкая картинка вверху профиля, лучше 1600 × 400 без мелкого текста."
        currentUrl={profile.coverUrl ?? null}
        placeholder={<span className="cover-placeholder" />}
        save={saver(profileApi.setCover, 'Обложка обновлена.', 'Обложка убрана.')}
      />
      <GallerySection profile={profile} />
      <IntroVideoSection profile={profile} />
    </Card>
  );
}
