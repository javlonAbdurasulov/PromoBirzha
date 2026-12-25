import { useQuery } from '@tanstack/react-query';
import { addDays } from '@/features/profile/calendar';
import { profileApi, profileKeys } from '@/features/profile/profileApi';
import { freeDays, slotsFor } from '@/features/profile/slots';
import type { AdFormatCode, PublicBloggerProfile } from '@/shared/api/types';
import { todayInTashkent } from '@/shared/lib/date';

const HORIZON_DAYS = 90;

/** Дни площадки, куда ещё помещается реклама формата: отмечены свободными и не заняты заказами. Формата может не быть в прайсе — тогда место одно. */
export function openDays(profile: PublicBloggerProfile, channelId: string, format: AdFormatCode, last = addDays(todayInTashkent(), HORIZON_DAYS)): string[] {
  const listed = profile.channels.find((channel) => channel.id === channelId)?.prices.find((price) => price.format === format);
  const price = listed ?? { format, dailyLimit: 1 };
  return freeDays(slotsFor(profile, channelId, price, todayInTashkent())).filter((day) => day <= last);
}

/** Дни из публичного профиля: занятость там видна и самому блогеру, и компании. */
export function useOpenDays(profileId: string | undefined, channelId: string | undefined, format: AdFormatCode | undefined, last?: string) {
  const profile = useQuery({
    queryKey: profileKeys.publicBlogger(profileId ?? ''),
    queryFn: () => profileApi.publicBlogger(profileId ?? ''),
    enabled: Boolean(profileId),
  });
  const days = profile.data && channelId && format ? openDays(profile.data, channelId, format, last) : [];
  return { days, isPending: profile.isPending && Boolean(profileId), error: profile.error };
}
