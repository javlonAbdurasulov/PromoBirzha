import type { AccountRole, Order, OrderAddon } from '@/shared/api/types';

const LABEL: Record<OrderAddon['state'], string> = {
  offered: 'Ждёт ответа',
  accepted: 'Принят',
  declined: 'Отказались',
  withdrawn: 'Забрали',
  lapsed: 'Закрылся без ответа',
};

export const addonLabel = (addon: OrderAddon, side: AccountRole): string =>
  addon.state === 'offered' ? (addon.side === side ? 'Ждём ответа' : 'Ответьте') : LABEL[addon.state];

/** Допы, на которые должен ответить смотрящий. */
export const addonsToAnswer = (order: Order, side: AccountRole): OrderAddon[] =>
  order.status === 'accepted' && (side === 'company' || side === 'blogger')
    ? (order.addons ?? []).filter((addon) => addon.state === 'offered' && addon.side !== side)
    : [];

export const hasOpenAddons = (order: Order) => (order.addons ?? []).some((addon) => addon.state === 'offered');
export const hasAcceptedAddons = (order: Order) => (order.addons ?? []).some((addon) => addon.state === 'accepted');

/** Цена заказа без допов: с ней сравнивают сегодняшний прайс при повторе. */
export function priceWithoutAddons(order: Order): Order['price'] {
  const added = (order.addons ?? []).reduce((sum, addon) => (addon.state === 'accepted' ? sum + BigInt(addon.price.amount) : sum), 0n);
  return { ...order.price, amount: (BigInt(order.price.amount) - added).toString() };
}
