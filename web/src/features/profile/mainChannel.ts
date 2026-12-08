import type { OwnBloggerProfile, PublicBloggerProfile } from '@/shared/api/types';

type WithChannels = Pick<OwnBloggerProfile | PublicBloggerProfile, 'primaryChannelId'> & {
  channels: readonly { id: string; handle: string; platform: OwnBloggerProfile['channels'][number]['platform'] }[];
};

/**
 * Основной аккаунт блогера — как на сервере: выбранный, иначе первый в списке.
 * Под ним блогер виден в шапке, переписке и отзывах; имя и фамилия — только в профиле.
 */
export function mainChannelOf<T extends WithChannels>(profile: T): T['channels'][number] | null {
  return profile.channels.find((channel) => channel.id === profile.primaryChannelId) ?? profile.channels[0] ?? null;
}
