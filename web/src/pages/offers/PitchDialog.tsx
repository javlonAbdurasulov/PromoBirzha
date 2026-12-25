import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { describeError } from '@/features/auth/serverErrors';
import { pitchesApi, pitchKeys } from '@/features/offers/pitchesApi';
import { dayOptions } from '@/features/offers/pitchText';
import { offerKeys } from '@/features/offers/offersApi';
import { useOpenDays } from '@/features/offers/useOpenDays';
import { moneyFromSums } from '@/features/payments/paymentsApi';
import { formatLabel, PLATFORM_FORMATS, PLATFORM_LABEL } from '@/features/profile/labels';
import { groupDigits, minorToSums, sumsToMinor } from '@/features/profile/money';
import { profileApi, profileKeys } from '@/features/profile/profileApi';
import { ApiError } from '@/shared/api/problem';
import type { AdFormatCode, Offer } from '@/shared/api/types';
import { formatMoney } from '@/shared/money/formatMoney';
import { Button, FormAlert, Modal, Select, Skeleton, TextArea, TextField } from '@/shared/ui';
import '../public/public.css';

type Errors = Partial<Record<'title' | 'text' | 'price' | 'publishOn' | 'keepDays', string>>;

interface Props {
  companyProfileId: string;
  companyName: string;
  /** Предложение компании, на которое блогер отвечает ценой: задача уже описана в нём (ADR 0041). */
  offer?: Offer;
  onClose: () => void;
}

/** Блогер предлагает компании рекламу: площадка, формат, своя цена и день — сразу или потом (ADR 0040, 0041). */
export function PitchDialog({ companyProfileId, companyName, offer, onClose }: Props) {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  // Один ключ на попытку: повторное нажатие или обрыв связи не отправят второе предложение.
  const [requestId] = useState(() => crypto.randomUUID());
  const profile = useQuery({ queryKey: profileKeys.blogger, queryFn: profileApi.ownBlogger });
  const [channelId, setChannelId] = useState('');
  const [wanted, setWanted] = useState<AdFormatCode | null>(null);
  const [title, setTitle] = useState('');
  const [text, setText] = useState('');
  const [price, setPrice] = useState(offer?.budget ? groupDigits(minorToSums(offer.budget.amount)) : '');
  const [day, setDay] = useState('');
  const [keepDays, setKeepDays] = useState('');
  const [message, setMessage] = useState('');
  const [errors, setErrors] = useState<Errors>({});

  const channels = (profile.data?.channels ?? []).filter((channel) => channel.ownership.status === 'verified' && channel.adsAllowed);
  const channel = channels.find((item) => item.id === channelId) ?? channels[0];
  const formats = channel ? PLATFORM_FORMATS[channel.platform] : [];
  const format = wanted && formats.includes(wanted) ? wanted : formats[0];
  const { days } = useOpenDays(profile.data?.id, channel?.id, format);
  const chosenDay = days.includes(day) ? day : '';

  const create = useMutation({
    mutationFn: () =>
      pitchesApi.create({
        requestId,
        companyProfileId,
        channelId: channel?.id ?? '',
        format: format ?? 'post',
        ...(offer ? { offerId: offer.id, title: null, text: null, message: message.trim() || null } : { title: title.trim(), text: text.trim() }),
        price: moneyFromSums(price),
        publishOn: chosenDay || null,
        keepDays: keepDays.trim() ? Number(keepDays) : null,
      }),
    onSuccess: (pitch) => {
      queryClient.setQueryData(pitchKeys.one(pitch.id), pitch);
      void queryClient.invalidateQueries({ queryKey: pitchKeys.list });
      if (offer) void queryClient.invalidateQueries({ queryKey: offerKeys.all });
      void navigate(`/pitches/${pitch.id}`);
    },
  });

  const submit = () => {
    const next: Errors = {};
    if (!offer && title.trim().length < 5) next.title = 'Коротко, что предлагаете: от 5 символов.';
    if (!offer && text.trim().length < 20) next.text = 'Опишите подробнее: от 20 символов.';
    if (sumsToMinor(price) === null) next.price = 'Укажите цену в сумах.';
    if (keepDays.trim() && !(/^\d+$/.test(keepDays.trim()) && Number(keepDays) >= 1 && Number(keepDays) <= 365)) next.keepDays = 'От 1 до 365 или оставьте пустым.';
    setErrors(next);
    if (Object.keys(next).length === 0) create.mutate();
  };

  const server = create.error instanceof ApiError ? create.error.fieldErrors : {};
  const errorOf = (field: keyof Errors) => errors[field] ?? server[field]?.[0];
  const known = (['title', 'text', 'price', 'publishOn', 'keepDays'] as const).some((field) => server[field]);

  return (
    <Modal
      open
      title={offer ? `Ваша цена для ${companyName}` : `Предложить рекламу: ${companyName}`}
      onClose={onClose}
      actions={
        <>
          <Button variant="secondary" onClick={onClose}>
            Отмена
          </Button>
          <Button loading={create.isPending} loadingLabel="Отправляем" disabled={!channel} onClick={submit}>
            Отправить
          </Button>
        </>
      }
    >
      {profile.isPending ? (
        <Skeleton height={320} />
      ) : !channel ? (
        <FormAlert>
          <span>{profile.isError ? describeError(profile.error) : 'Предлагать рекламу можно на подтверждённой площадке. Добавьте и подтвердите свою.'}</span>
          <Link to="/blogger/channels">Площадки и цены</Link>
        </FormAlert>
      ) : (
        <div className="order-dialog">
          <p className="order-dialog__money">Компания может согласиться, назвать свои условия или отказаться. Когда договоритесь, заказ появится сам.</p>
          {offer && (
            <p>
              «{offer.title}». {offer.budget ? `Бюджет компании: ${formatMoney(offer.budget)}, можно назвать свою цену.` : 'Компания не указала бюджет: цену называете вы.'}
            </p>
          )}
          {!offer && (<><TextField
            label="Что предлагаете"
            hint="Например: обзор вашего нового меню"
            maxLength={120}
            value={title}
            error={errorOf('title')}
            onChange={(event) => setTitle(event.target.value)}
          />
          <TextArea
            label="Подробности"
            hint="Что снимете или напишете и почему это подойдёт компании"
            rows={4}
            maxLength={2000}
            value={text}
            error={errorOf('text')}
            onChange={(event) => setText(event.target.value)}
          /></>)}
          {channels.length > 1 && (
            <Select
              label="Площадка"
              value={channel.id}
              options={channels.map((item) => ({ value: item.id, label: `${PLATFORM_LABEL[item.platform]} @${item.handle}` }))}
              onChange={(event) => setChannelId(event.target.value)}
            />
          )}
          {formats.length > 1 ? (
            <Select
              label="Формат"
              value={format ?? ''}
              options={formats.map((code) => ({ value: code, label: formatLabel(channel.platform, code) }))}
              onChange={(event) => setWanted(event.target.value as AdFormatCode)}
            />
          ) : (
            <p className="order-dialog__money">
              {formatLabel(channel.platform, format ?? 'post')}, @{channel.handle}
            </p>
          )}
          <TextField
            label="Ваша цена, сум"
            hint="Вся сумма идёт через сайт. Сбор платформы спишется с вашего баланса после выплаты"
            inputMode="numeric"
            value={price}
            error={errorOf('price')}
            onChange={(event) => setPrice(groupDigits(event.target.value))}
          />
          <Select
            label="День выхода"
            hint={days.length > 0 ? 'Ваши свободные даты. Не знаете — оставьте на потом, день выберете вместе' : 'Свободных дат сейчас нет — день выберете вместе с компанией'}
            value={chosenDay}
            error={errorOf('publishOn')}
            options={dayOptions(days)}
            onChange={(event) => setDay(event.target.value)}
          />
          <TextField label="Не удалять, дней" hint="Необязательно" inputMode="numeric" value={keepDays} error={errorOf('keepDays')} onChange={(event) => setKeepDays(event.target.value)} />
          {offer && <TextArea label="Сообщение компании" hint="Необязательно: что входит в цену" rows={2} maxLength={300} value={message} onChange={(event) => setMessage(event.target.value)} />}
          {create.isError && !known && <FormAlert>{describeError(create.error)}</FormAlert>}
        </div>
      )}
    </Modal>
  );
}
