import type { PublicBloggerProfile } from '@/shared/api/types';

/** Есть ли что показать во вкладке «Обзор» (ADR 0030): видео, галерея, аудитория или рассказ о себе. */
export function hasOverview(profile: PublicBloggerProfile): boolean {
  const story = profile.story;
  return Boolean(
    profile.introVideoUrl ||
      (profile.gallery ?? []).length > 0 ||
      profile.channels.some((channel) => channel.audience) ||
      (story && (story.audience || story.brands || story.notAdvertising || story.workStyle)),
  );
}
