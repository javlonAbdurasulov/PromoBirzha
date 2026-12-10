import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useMemo, useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { describeError } from '@/features/auth/serverErrors';
import { orderKeys, ordersApi } from '@/features/orders/ordersApi';
import { paymentsApi, walletKeys } from '@/features/payments/paymentsApi';
import { expandRanges } from '@/features/profile/calendar';
import { priceOnline, priceTerms } from '@/features/profile/stats';
import { ApiError } from '@/shared/api/problem';
import type { PriceInfo, PublicBloggerProfile, PublicChannel } from '@/shared/api/types';
import { formatWeekdayDayMonth, todayInTashkent } from '@/shared/lib/date';
import { formatMoney } from '@/shared/money/formatMoney';
import { Button, FormAlert, Modal, Select, TextArea } from '@/shared/ui';

const BRIEF_MIN = 10;
const BRIEF_MAX = 2000;
const MAX_DAYS = 60;

interface OrderDialogProps {
  profile: PublicBloggerProfile;
  channel: PublicChannel;
  price: PriceInfo;
  onClose: () => void;
}

/**
 * Заказ размещения: день из свободных, задача блогеру, цена из прайса. Деньги замораживаются сразу —
 * об этом и о возврате сказано до кнопки, а не после.
 */
export function OrderDialog({ profile, channel, price, onClose }: OrderDialogProps) {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  // Один ключ на попытку: повторное нажатие или обрыв связи не создадут второй заказ.
  const [requestId] = useState(() => crypto.randomUUID());
  const [day, setDay] = useState('');
  const [brief, setBrief] = useState('');
  const [errors, setErrors] = useState<{ day?: string; brief?: string }>({});
  const wallet = useQuery({ queryKey: walletKeys.wallet, queryFn: paymentsApi.wallet });

  const days = useMemo(() => {
    const today = todayInTashkent();
    return [...expandRanges(profile.availability)].filter((d) => d > today).sort().slice(0, MAX_DAYS);
  }, [profile.availability]);

  const online = priceOnline(price);
  const notEnough = wallet.data ? BigInt(wallet.data.available.amount) < BigInt(online.amount) : false;

  const create = useMutation({
    mutationFn: () => ordersApi.create({ requestId, channelId: channel.id, format: price.format, publishOn: day, brief: brief.trim() }),
    onSuccess: async (order) => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: walletKeys.all }),
        queryClient.invalidateQueries({ queryKey: orderKeys.list }),
      ]);
      void navigate(`/orders/${order.id}`);
    },
  });

  const submit = () => {
    const next: { day?: string; brief?: string } = {};
    if (!day) next.day = 'Выберите день выхода.';
    if (brief.trim().length < BRIEF_MIN) next.brief = `Опишите задачу: от ${BRIEF_MIN} символов.`;
    setErrors(next);
    if (Object.keys(next).length === 0) create.mutate();
  };

  const serverError = create.error instanceof ApiError ? create.error : null;

  return (
    <Modal
      open
      title="Заказ размещения"
      onClose={onClose}
      actions={
        <>
          <Button variant="secondary" onClick={onClose}>
            Отмена
          </Button>
          <Button loading={create.isPending} loadingLabel="Оплачиваем" disabled={notEnough || days.length === 0} onClick={submit}>
            Оплатить {formatMoney(online)}
          </Button>
        </>
      }
    >
      <div className="order-dialog">
        <p className="order-dialog__what">
          {profile.displayName}: <strong>{priceTerms(channel.platform, price)}</strong> в @{channel.handle}
        </p>

        {days.length === 0 ? (
          <FormAlert>У блогера нет свободных дней. Загляните позже.</FormAlert>
        ) : (
          <Select
            label="День выхода"
            placeholder="Выберите день"
            value={day}
            error={errors.day}
            options={days.map((d) => ({ value: d, label: formatWeekdayDayMonth(d) }))}
            onChange={(event) => setDay(event.target.value)}
          />
        )}

        <TextArea
          label="Задача блогеру"
          hint="Что рассказать, ссылки, промокод, что нельзя говорить"
          rows={5}
          maxLength={BRIEF_MAX}
          value={brief}
          error={errors.brief ?? serverError?.fieldErrors['brief']?.[0]}
          onChange={(event) => setBrief(event.target.value)}
        />

        {price.cash ? (
          <p className="order-dialog__money">
            Цена {formatMoney(price.price)}. Через сайт — {formatMoney(online)}: спишутся с баланса и будут заморожены до выхода поста,
            вернутся, если блогер откажется или не ответит за 48 часов. Остальные {formatMoney(price.cash)} блогер берёт
            наличными — их вы передаёте ему сами, платформа эту часть не гарантирует.
          </p>
        ) : (
          <p className="order-dialog__money">
            {formatMoney(price.price)} спишутся с баланса и будут заморожены до выхода поста. Если блогер откажется или не ответит
            за 48 часов, деньги вернутся.
          </p>
        )}
        <p className="order-dialog__money">
          Блогер отметит публикацию пометкой «Реклама» и названием вашей компании — этого требует закон о рекламе.
        </p>

        {notEnough && wallet.data && (
          <FormAlert>
            <span>
              На балансе {formatMoney(wallet.data.available)} — не хватает. <Link to="/wallet">Пополнить баланс</Link>
            </span>
          </FormAlert>
        )}

        {serverError && !serverError.fieldErrors['brief'] && (
          <FormAlert>
            <span>{describeError(serverError)}</span>
            {serverError.code === 'order.company_profile_required' && <Link to="/company">Заполнить профиль компании</Link>}
            {serverError.code === 'payments.insufficient_funds' && <Link to="/wallet">Пополнить баланс</Link>}
          </FormAlert>
        )}
      </div>
    </Modal>
  );
}
