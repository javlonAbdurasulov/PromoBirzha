import type { PaymentMethod, TopUp, TopUpState } from '@/shared/api/types';

/** Способы оплаты так, как их называет человек: система и чем в ней платят. */
export const METHOD_TITLE: Record<PaymentMethod, string> = {
  payme: 'Payme',
  click: 'Click',
  sandbox: 'Тестовая оплата',
};

export const METHOD_HINT: Record<PaymentMethod, string> = {
  payme: 'Карта Uzcard или Humo, приложение Payme',
  click: 'Карта Uzcard или Humo, приложение Click',
  sandbox: 'Без денег — только для проверки сценария',
};

/** Сервер присылает имя способа в пополнении как в настройках: «Payme», «Click», «Sandbox». */
export function methodOf(topUp: Pick<TopUp, 'provider'>): PaymentMethod {
  const name = topUp.provider.toLowerCase();
  return name === 'payme' || name === 'click' ? name : 'sandbox';
}

export const TOP_UP_STATE: Record<TopUpState, string> = {
  pending: 'Ждёт оплаты',
  succeeded: 'Зачислено',
  failed: 'Не оплачено',
  refunded: 'Возвращено',
};

/** Способы из ответа баланса без пустых значений; если сервер ничего не прислал — только тестовый. */
export function availableMethods(methods: readonly (PaymentMethod | null)[] | undefined): PaymentMethod[] {
  const list = (methods ?? []).filter((m): m is PaymentMethod => m !== null);
  return list.length > 0 ? list : ['sandbox'];
}
