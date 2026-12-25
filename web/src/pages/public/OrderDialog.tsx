import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useMemo, useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { describeError } from '@/features/auth/serverErrors';
import { priceWithoutAddons } from '@/features/orders/addons';
import { orderKeys, ordersApi } from '@/features/orders/ordersApi';
import { freeDays, slotsFor, slotsText } from '@/features/profile/slots';
import type { ShownPrice } from '@/features/profile/personalPrices';
import { priceOnline, priceTerms } from '@/features/profile/stats';
import { ApiError } from '@/shared/api/problem';
import { toNumber } from '@/shared/api/required';
import type { Order, PublicBloggerProfile, PublicChannel } from '@/shared/api/types';
import { useSession } from '@/shared/auth';
import { formatOnDate, formatWeekdayDayMonth, todayInTashkent } from '@/shared/lib/date';
import { formatMoney } from '@/shared/money/formatMoney';
import { Button, FormAlert, Modal, Select, TextArea, TextField } from '@/shared/ui';

const BRIEF_MIN = 10;
const BRIEF_MAX = 2000;
const TOPIC_MIN = 3;
const TOPIC_MAX = 120;
const MAX_DAYS = 60;

interface OrderDialogProps {
  profile: PublicBloggerProfile;
  channel: PublicChannel;
  price: ShownPrice;
  /** День, выбранный в большом календаре мест. */
  initialDay?: string;
  /** Повторяем прошлый заказ (ADR 0037): тема и задача — из него, день и цена — сегодняшние. */
  previous?: Order | undefined;
  onClose: () => void;
}

/**
 * Заявка на размещение (ADR 0022): день из свободных, что рекламируем, задача блогеру, цена из прайса.
 * Деньги не списываются, пока блогер не примет заявку, — об этом сказано до кнопки.
 */
export function OrderDialog({ profile, channel, price, initialDay, previous, onClose }: OrderDialogProps) {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const session = useSession();
  const role = session.status === 'authenticated' ? session.user.role : null;
  // Один ключ на попытку: повторное нажатие или обрыв связи не создадут второй заказ.
  const [requestId] = useState(() => crypto.randomUUID());
  const [day, setDay] = useState(initialDay ?? '');
  const [topic, setTopic] = useState(previous?.topic ?? '');
  const [brief, setBrief] = useState(previous?.brief ?? '');
  const [errors, setErrors] = useState<{ day?: string; topic?: string; brief?: string }>({});

  // Только дни, где у блогера ещё есть место для этого формата (ADR 0023).
  const slots = useMemo(() => slotsFor(profile, channel.id, price, todayInTashkent()), [profile, channel.id, price]);
  const days = useMemo(() => freeDays(slots).slice(0, MAX_DAYS), [slots]);
  const several = (toNumber(price.dailyLimit) ?? 1) > 1 || [...slots.values()].some((slot) => slot.total > 1);

  const online = priceOnline(price);

  const create = useMutation({
    mutationFn: () =>
      ordersApi.create({ requestId, channelId: channel.id, format: price.format, publishOn: day, topic: topic.trim(), brief: brief.trim() }),
    onSuccess: async (order) => {
      await queryClient.invalidateQueries({ queryKey: orderKeys.list });
      void navigate(`/orders/${order.id}`);
    },
  });

  const submit = () => {
    const next: { day?: string; topic?: string; brief?: string } = {};
    if (!day) next.day = 'Выберите день выхода.';
    if (topic.trim().length < TOPIC_MIN) next.topic = 'Коротко напишите, что рекламируете.';
    if (brief.trim().length < BRIEF_MIN) next.brief = `Опишите задачу: от ${BRIEF_MIN} символов.`;
    setErrors(next);
    if (Object.keys(next).length === 0) create.mutate();
  };

  const serverError = create.error instanceof ApiError ? create.error : null;

  return (
    <Modal
      open
      title="Заявка на размещение"
      onClose={onClose}
      actions={
        <>
          <Button variant="secondary" onClick={onClose}>
            Отмена
          </Button>
          <Button loading={create.isPending} loadingLabel="Отправляем" disabled={days.length === 0} onClick={submit}>
            Отправить заявку
          </Button>
        </>
      }
    >
      <div className="order-dialog">
        <p className="order-dialog__what">
          {profile.displayName}: <strong>{priceTerms(channel.platform, price)}</strong> в @{channel.handle}
        </p>

        {price.usual && (
          <p className="order-dialog__money">
            Блогер дал вам персональную цену: {formatMoney(price.price)} вместо {formatMoney(price.usual)}.
          </p>
        )}

        {previous && (
          <p className="order-dialog__money">
            Тема и задача — из заказа {formatOnDate(previous.publishOn)}. Проверьте их: ссылки и промокоды могли устареть.
            {(priceWithoutAddons(previous).amount !== price.price.amount || previous.format !== price.format) &&
              ` Тогда цена была ${formatMoney(priceWithoutAddons(previous))}, сейчас — ${formatMoney(price.price)}.`}
          </p>
        )}

        {days.length === 0 ? (
          <FormAlert>У блогера нет свободных мест для этого формата. Загляните позже.</FormAlert>
        ) : (
          <Select
            label="День выхода"
            placeholder="Выберите день"
            value={day}
            error={errors.day}
            options={days.map((d) => {
              const daySlots = slots.get(d);
              return { value: d, label: several && daySlots ? `${formatWeekdayDayMonth(d)} — ${slotsText(daySlots)}` : formatWeekdayDayMonth(d) };
            })}
            onChange={(event) => setDay(event.target.value)}
          />
        )}

        <TextField
          label="Что рекламируете"
          hint="Коротко, например: кофейня, новое сезонное меню"
          maxLength={TOPIC_MAX}
          value={topic}
          error={errors.topic ?? serverError?.fieldErrors['topic']?.[0]}
          onChange={(event) => setTopic(event.target.value)}
        />

        <TextArea
          label="Задача блогеру"
          hint="Что рассказать, ссылки, промокод, что нельзя говорить"
          rows={5}
          maxLength={BRIEF_MAX}
          value={brief}
          error={errors.brief ?? serverError?.fieldErrors['brief']?.[0]}
          onChange={(event) => setBrief(event.target.value)}
        />

        <p className="order-dialog__money">
          Сейчас деньги не списываются. Блогер увидит тематику, задачу и ваш телефон из профиля и ответит в течение 48
          часов. Когда он примет заявку, {formatMoney(online)} заморозятся на балансе до выхода поста. Если на балансе не хватит, у
          вас будет 24 часа пополнить и оплатить.
        </p>
        {price.cash && (
          <p className="order-dialog__money">
            Цена {formatMoney(price.price)}: через сайт — {formatMoney(online)}, остальные {formatMoney(price.cash)} блогер берёт
            наличными — их вы передаёте ему сами, платформа эту часть не гарантирует.
          </p>
        )}
        <p className="order-dialog__money">
          Блогер отметит публикацию пометкой «Реклама» и названием вашей компании (или вашим @аккаунтом) — этого требует закон о рекламе.
        </p>

        {serverError && !serverError.fieldErrors['brief'] && !serverError.fieldErrors['topic'] && (
          <FormAlert>
            <span>{describeError(serverError)}</span>
            {(serverError.code === 'order.company_profile_required' || serverError.code === 'order.company_phone_required') && (
              <Link to={role === 'blogger' ? '/blogger' : '/company'}>{role === 'blogger' ? 'Заполнить анкету' : 'Заполнить профиль компании'}</Link>
            )}
          </FormAlert>
        )}
      </div>
    </Modal>
  );
}
