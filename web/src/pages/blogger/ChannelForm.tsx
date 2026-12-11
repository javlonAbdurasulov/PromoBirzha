import { zodResolver } from '@hookform/resolvers/zod';
import { useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { z } from 'zod';
import { applyServerErrors } from '@/features/auth/serverErrors';
import { describeHandleProblem, normalizeHandle } from '@/features/profile/handle';
import { HANDLE_HINT, PLATFORM_LABEL, STATS_PERIODS } from '@/features/profile/labels';
import { profileApi } from '@/features/profile/profileApi';
import { toNumber } from '@/shared/api/required';
import type { Market, OwnChannel, PlatformCode } from '@/shared/api/types';
import { Button, FormAlert, Modal, Select, TextField } from '@/shared/ui';

const count = z.string().trim().regex(/^\d{0,10}$/, { error: 'Только цифры, без пробелов.' });

const schema = z
  .object({
    platform: z.enum(['telegram', 'instagram', 'tikTok', 'youTube'], { error: 'Выберите площадку.' }),
    handle: z.string().trim().min(1, { error: 'Вставьте ссылку на аккаунт или его имя.' }),
    subscribers: count.min(1, { error: 'Сколько у вас подписчиков?' }),
    averageViews: count,
    statsPeriodDays: z.string(),
    statsPostsCount: count,
  })
  .superRefine((form, ctx) => {
    // Адрес проверяем по правилам выбранной площадки — тем же текстом, что вернул бы сервер.
    const handleProblem = describeHandleProblem(form.platform, form.handle);
    if (handleProblem) ctx.addIssue({ code: 'custom', path: ['handle'], message: handleProblem });
    // Средние просмотры без периода и числа публикаций ничего не значат — как и на сервере.
    if (form.averageViews === '') return;
    if (form.statsPeriodDays === '') {
      ctx.addIssue({ code: 'custom', path: ['statsPeriodDays'], message: 'За какой период посчитаны просмотры?' });
    }
    if (form.statsPostsCount === '' || Number(form.statsPostsCount) < 1) {
      ctx.addIssue({ code: 'custom', path: ['statsPostsCount'], message: 'По скольким публикациям?' });
    }
  });

type Form = z.infer<typeof schema>;

const FIELDS = ['platform', 'handle', 'subscribers', 'averageViews', 'statsPeriodDays', 'statsPostsCount'] as const;

const text = (value: number | string | null | undefined) => (toNumber(value) ?? '').toString();

interface ChannelFormProps {
  market: Market;
  channel: OwnChannel | null;
  onClose: () => void;
  onSaved: (channel: OwnChannel) => void;
}

/** Добавление и правка площадки. Площадку у существующей записи не меняют: Telegram не станет YouTube. */
export function ChannelForm({ market, channel, onClose, onSaved }: ChannelFormProps) {
  const [formError, setFormError] = useState<string | null>(null);
  const {
    register,
    handleSubmit,
    setError,
    control,
    formState: { errors, isSubmitting },
  } = useForm<Form>({
    resolver: zodResolver(schema),
    defaultValues: {
      platform: channel?.platform ?? 'telegram',
      handle: channel ? channel.url : '',
      subscribers: text(channel?.stats.subscribers),
      averageViews: text(channel?.stats.averageViews),
      statsPeriodDays: text(channel?.stats.statsPeriodDays) || '30',
      statsPostsCount: text(channel?.stats.statsPostsCount),
    },
  });
  const platform = useWatch({ control, name: 'platform' }) as PlatformCode;
  const handleInput = useWatch({ control, name: 'handle' });
  const understood = normalizeHandle(platform, handleInput ?? '');

  const onSubmit = handleSubmit(async (form) => {
    setFormError(null);
    const withViews = form.averageViews !== '';
    const body = {
      platform: form.platform,
      handle: form.handle,
      subscribers: Number(form.subscribers),
      averageViews: withViews ? Number(form.averageViews) : null,
      statsPeriodDays: withViews ? Number(form.statsPeriodDays) : null,
      statsPostsCount: withViews ? Number(form.statsPostsCount) : null,
    };
    try {
      onSaved(channel ? await profileApi.updateChannel(channel.id, body) : await profileApi.addChannel(body));
    } catch (error) {
      setFormError(applyServerErrors(error, setError, FIELDS));
    }
  });

  const handleChanged = channel !== null;

  return (
    <Modal
      open
      title={channel ? `${PLATFORM_LABEL[channel.platform]}: изменить` : 'Новая площадка'}
      onClose={onClose}
      actions={
        <>
          <Button variant="secondary" onClick={onClose}>
            Отмена
          </Button>
          <Button type="submit" form="channel-form" loading={isSubmitting} loadingLabel="Сохраняем">
            {channel ? 'Сохранить' : 'Добавить'}
          </Button>
        </>
      }
    >
      <form id="channel-form" className="cabinet__form" onSubmit={onSubmit} noValidate>
        {formError && <FormAlert>{formError}</FormAlert>}
        {!channel && (
          <Select
            label="Площадка"
            options={market.platforms.map((p) => ({
              value: p.code,
              label: p.adsAllowed ? PLATFORM_LABEL[p.code] : `${PLATFORM_LABEL[p.code]} — реклама на рынке запрещена`,
            }))}
            error={errors.platform?.message}
            {...register('platform')}
          />
        )}
        <TextField
          label="Аккаунт"
          hint={
            understood
              ? `Будет: @${understood}${channel && understood !== channel.handle ? ' — новое имя, владение проверят заново' : ''}`
              : handleChanged
                ? 'Новое имя аккаунта — новая проверка владения'
                : HANDLE_HINT[platform]
          }
          // Телефон не должен «исправлять» имя аккаунта: заглавная буква, автозамена, пробел вместо _.
          autoComplete="off"
          autoCapitalize="none"
          autoCorrect="off"
          spellCheck={false}
          error={errors.handle?.message}
          {...register('handle')}
        />
        <TextField label="Подписчики" inputMode="numeric" error={errors.subscribers?.message} {...register('subscribers')} />
        <fieldset className="cabinet__fieldset">
          <legend>Средние просмотры одной публикации</legend>
          <p className="cabinet__text">Возьмите из статистики площадки. Изменённые цифры снова помечаются «со слов блогера».</p>
          <div className="cabinet__grid cabinet__grid--three">
            <TextField label="Просмотры" inputMode="numeric" error={errors.averageViews?.message} {...register('averageViews')} />
            <Select
              label="За период"
              options={STATS_PERIODS.map((days) => ({ value: String(days), label: `${days} дней` }))}
              error={errors.statsPeriodDays?.message}
              {...register('statsPeriodDays')}
            />
            <TextField
              label="По скольким публикациям"
              inputMode="numeric"
              error={errors.statsPostsCount?.message}
              {...register('statsPostsCount')}
            />
          </div>
        </fieldset>
      </form>
    </Modal>
  );
}
