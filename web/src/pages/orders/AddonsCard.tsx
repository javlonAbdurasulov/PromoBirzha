import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { Link } from 'react-router';
import { describeError } from '@/features/auth/serverErrors';
import { addonLabel } from '@/features/orders/addons';
import { orderKeys, ordersApi } from '@/features/orders/ordersApi';
import { moneyFromSums, walletKeys } from '@/features/payments/paymentsApi';
import { groupDigits, sumsToMinor } from '@/features/profile/money';
import { ApiError } from '@/shared/api/problem';
import type { AccountRole, Order, OrderAddon } from '@/shared/api/types';
import { formatMoney } from '@/shared/money/formatMoney';
import { Button, Card, FormAlert, Modal, TextField, useToast } from '@/shared/ui';

/** Допы к заказу (ADR 0044): «что + сумма». Предлагает любая сторона, соглашается другая, сумма добавляется к заказу. */
export function AddonsCard({ order, role }: { order: Order; role: AccountRole }) {
  const [offering, setOffering] = useState(false);
  const addons = order.addons ?? [];
  const party = role === 'company' || role === 'blogger';
  const working = order.status === 'accepted' && party;
  if (addons.length === 0 && !working) return null;

  return (
    <Card className="order__section" aria-labelledby="addons-title">
      <h2 id="addons-title">Допы</h2>
      {addons.length === 0 && (
        <p className="order__muted">
          Нужно что-то сверх заказа, например сторис или закреп подольше? Предложите доп с суммой.{' '}
          {role === 'blogger' ? 'Заказчик' : 'Блогер'} согласится — и сумма добавится к заказу.
        </p>
      )}
      {addons.length > 0 && (
        <ul className="addons">
          {addons.map((addon) => (
            <AddonRow key={addon.id} order={order} addon={addon} role={role} working={working} />
          ))}
        </ul>
      )}
      {working && (
        <div>
          <Button variant="secondary" onClick={() => setOffering(true)}>
            Предложить доп
          </Button>
        </div>
      )}
      {offering && <OfferAddonDialog order={order} role={role} onClose={() => setOffering(false)} />}
    </Card>
  );
}

function useOrderSaved(orderId: string) {
  const queryClient = useQueryClient();
  return (order: Order) => {
    queryClient.setQueryData(orderKeys.one(orderId), order);
    void queryClient.invalidateQueries({ queryKey: orderKeys.list });
    void queryClient.invalidateQueries({ queryKey: walletKeys.all });
  };
}

function AddonRow({ order, addon, role, working }: { order: Order; addon: OrderAddon; role: AccountRole; working: boolean }) {
  const toast = useToast();
  const saved = useOrderSaved(order.id);
  const own = addon.side === role;
  const amount = formatMoney(addon.price);
  const answer = useMutation({
    mutationFn: (action: 'accept' | 'decline' | 'withdraw') => ordersApi.answerAddon(order.id, addon.id, action),
    onSuccess: (next, action) => {
      saved(next);
      toast.show(action === 'accept' ? `Доп принят. ${amount} заморожены вместе с заказом.` : action === 'decline' ? 'Вы отказались от допа. Заказ не изменился.' : 'Доп забрали.', 'success');
    },
  });
  const noMoney = answer.error instanceof ApiError && answer.error.code === 'payments.insufficient_funds';
  const busy = (action: string) => answer.isPending && answer.variables === action;

  return (
    <li className="addon">
      <span className="addon__what">{addon.text}</span>
      <strong className="addon__price">{amount}</strong>
      <span className="order__muted addon__state">
        {addonLabel(addon, role)}, {addon.side === role ? 'предложили вы' : addon.side === 'company' ? 'предложил заказчик' : 'предложил блогер'}
      </span>
      {working && addon.state === 'offered' && (
        <div className="order__actions addon__actions">
          {own ? (
            <Button variant="ghost" loading={busy('withdraw')} loadingLabel="Забираем" onClick={() => answer.mutate('withdraw')}>
              Забрать доп
            </Button>
          ) : (
            <>
              <Button loading={busy('accept')} loadingLabel="Принимаем" onClick={() => answer.mutate('accept')}>
                {role === 'company' ? `Доплатить ${amount}` : 'Согласиться'}
              </Button>
              <Button variant="secondary" loading={busy('decline')} loadingLabel="Отказываемся" onClick={() => answer.mutate('decline')}>
                Отказаться
              </Button>
            </>
          )}
        </div>
      )}
      {answer.isError && (
        <FormAlert>
          <span>
            {describeError(answer.error)} {noMoney && <Link to="/wallet">Пополнить баланс</Link>}
          </span>
        </FormAlert>
      )}
    </li>
  );
}

function OfferAddonDialog({ order, role, onClose }: { order: Order; role: AccountRole; onClose: () => void }) {
  const toast = useToast();
  const saved = useOrderSaved(order.id);
  // Один ключ на попытку: обрыв связи или второе нажатие не создадут второй доп.
  const [requestId] = useState(() => crypto.randomUUID());
  const [text, setText] = useState('');
  const [price, setPrice] = useState('');
  const [errors, setErrors] = useState<{ text?: string; price?: string }>({});
  const offer = useMutation({
    mutationFn: () => ordersApi.offerAddon(order.id, { requestId, text: text.trim(), price: moneyFromSums(price) }),
    onSuccess: (next) => {
      saved(next);
      toast.show(`Доп отправлен. ${role === 'blogger' ? 'Заказчик' : 'Блогер'} ответит в этом заказе.`, 'success');
      onClose();
    },
  });
  const server = offer.error instanceof ApiError ? offer.error : null;

  const submit = () => {
    const next: { text?: string; price?: string } = {};
    if (text.trim().length < 3) next.text = 'Напишите, что нужно добавить: от 3 символов.';
    if (sumsToMinor(price) === null) next.price = 'Целое число сумов больше нуля.';
    setErrors(next);
    if (Object.keys(next).length === 0) offer.mutate();
  };

  return (
    <Modal
      open
      title="Предложить доп"
      onClose={onClose}
      actions={
        <>
          <Button variant="secondary" onClick={onClose}>
            Отмена
          </Button>
          <Button loading={offer.isPending} loadingLabel="Отправляем" onClick={submit}>
            Отправить
          </Button>
        </>
      }
    >
      <div className="order-dialog">
        <TextField
          label="Что добавить"
          hint="Например: сторис на следующий день"
          maxLength={200}
          value={text}
          error={errors.text ?? server?.fieldErrors['text']?.[0]}
          onChange={(event) => setText(event.target.value)}
        />
        <TextField
          label="Сумма, сум"
          hint="Сверх цены заказа, вся через сайт"
          inputMode="numeric"
          value={price}
          error={errors.price ?? server?.fieldErrors['price']?.[0]}
          onChange={(event) => setPrice(groupDigits(event.target.value))}
        />
        <p className="order-dialog__money">
          {role === 'blogger'
            ? 'Если заказчик согласится, сумма заморозится на платформе и придёт вам вместе с оплатой заказа.'
            : 'Если блогер согласится, сумма сразу спишется с баланса и заморозится до выхода поста.'}{' '}
          Ответить можно, пока блогер не прислал ссылку на пост.
        </p>
        {server && Object.keys(server.fieldErrors).length === 0 && (
          <FormAlert>
            <span>
              {describeError(server)} {server.code === 'payments.insufficient_funds' && <Link to="/wallet">Пополнить баланс</Link>}
            </span>
          </FormAlert>
        )}
        {offer.isError && !server && <FormAlert>{describeError(offer.error)}</FormAlert>}
      </div>
    </Modal>
  );
}
