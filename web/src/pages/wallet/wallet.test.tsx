import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockSignedIn } from '@/mocks/auth';
import { lastTopUpId, MOCK_BLOGGER_ID, MOCK_COMPANY_ID, mockBalance, mockOrder, mockPaymentMethods, mockSettleTopUp } from '@/mocks/payments';
import { startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

async function openWallet(email: string) {
  mockSignedIn(email);
  await startSession();
  renderApp('/wallet');
  await screen.findByText('Доступно');
}

async function historySection(): Promise<HTMLElement> {
  const heading = await screen.findByRole('heading', { name: 'Пополнения и чеки' });
  const section = heading.closest<HTMLElement>('.wallet__section');
  if (!section) throw new Error('Нет раздела пополнений');
  return section;
}

describe('баланс', () => {
  it('«В заказах» раскрывается списком: какому блогеру и сколько заморожено', async () => {
    const user = userEvent.setup();
    mockBalance(MOCK_COMPANY_ID, 1_000_000);
    mockOrder({ status: 'accepted' });
    mockOrder({ status: 'awaitingBlogger' });
    await openWallet('company@example.com');

    await user.click(screen.getByRole('button', { name: 'По каким заказам' }));
    const held = await screen.findByRole('list', { name: 'Заморожено в заказах' });
    expect(within(held).getAllByRole('listitem')).toHaveLength(1);
    expect(within(held).getByRole('link', { name: /@dilnoza_eats/ })).toBeInTheDocument();
    expect(within(held).getByText(/Принят, ждём пост/)).toBeInTheDocument();
    expect(within(held).getByText(/1\s200\s000\sсум/)).toBeInTheDocument();
  });

  it('компания пополняет баланс через тестовую оплату', async () => {
    const user = userEvent.setup();
    await openWallet('company@example.com');

    await user.type(screen.getByLabelText('Сумма, сум'), '500');
    await user.click(screen.getByRole('button', { name: 'Перейти к оплате' }));
    expect(await screen.findByText('Не меньше 10 000 сум, целым числом.')).toBeInTheDocument();

    await user.clear(screen.getByLabelText('Сумма, сум'));
    await user.type(screen.getByLabelText('Сумма, сум'), '500000');
    expect(screen.getByLabelText('Сумма, сум')).toHaveValue('500 000');
    await user.click(screen.getByRole('radio', { name: /Тестовая оплата/ }));
    await user.click(screen.getByRole('button', { name: 'Перейти к оплате' }));

    expect(await screen.findByRole('heading', { name: 'Пополнение баланса' })).toBeInTheDocument();
    expect(screen.getByText(/Тестовый режим/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: /^Оплатить 500\s000\sсум$/ }));
    expect(await screen.findByText('Деньги на балансе. Можно заказывать размещение.')).toBeInTheDocument();

    await user.click(screen.getByRole('link', { name: 'К балансу' }));
    const summary = await screen.findByRole('region', { name: 'Баланс' });
    await waitFor(() => expect(within(summary).getByText('500 000 сум')).toBeInTheDocument());
    expect(await screen.findByText('Пополнение')).toBeInTheDocument();
  });

  it('компания платит через Payme: уходит на его страницу, возвращается к статусу и чеку', async () => {
    const user = userEvent.setup();
    await openWallet('company@example.com');

    expect(screen.getByRole('radio', { name: /Payme/ })).toBeChecked();
    expect(screen.getByRole('radio', { name: /Click/ })).toBeInTheDocument();
    await user.type(screen.getByLabelText('Сумма, сум'), '300000');
    await user.click(screen.getByRole('button', { name: 'Перейти к оплате' }));

    const pay = await screen.findByRole('link', { name: 'Оплатить в Payme' });
    expect(pay.getAttribute('href')).toMatch(/^https:\/\/test\.paycom\.uz\//);
    expect(screen.getByText('Ждём подтверждение от Payme.')).toBeInTheDocument();
    expect(screen.queryByText(/Тестовый режим/)).not.toBeInTheDocument();

    // Payme сообщил об оплате, чек ещё не пришёл.
    mockSettleTopUp(lastTopUpId(), 'succeeded', false);
    await user.click(screen.getByRole('button', { name: 'Проверить оплату' }));
    expect(await screen.findByText('Деньги на балансе. Можно заказывать размещение.')).toBeInTheDocument();
    expect(screen.getByText(/Электронный чек появится здесь/)).toBeInTheDocument();

    mockSettleTopUp(lastTopUpId(), 'succeeded');
    await user.click(screen.getByRole('link', { name: 'К балансу' }));
    const history = await historySection();
    expect(within(history).getByText('Зачислено')).toBeInTheDocument();
    expect(within(history).getByText(/Payme/)).toBeInTheDocument();
    expect(within(history).getByRole('link', { name: /^Чек/ }).getAttribute('href')).toMatch(/^https:\/\/ofd\.soliq\.uz\//);

    // Тот же чек — у строки «Пополнение» в истории движений по балансу.
    const operations = (await screen.findByRole('heading', { name: 'История' })).closest<HTMLElement>('.wallet__section');
    if (!operations) throw new Error('Нет раздела истории');
    expect(await within(operations).findByRole('link', { name: /^Чек/ })).toHaveAttribute('href', expect.stringMatching(/^https:\/\/ofd\.soliq\.uz\//));
  });

  it('возврат через Click показан в истории с чеком возврата', async () => {
    const user = userEvent.setup();
    await openWallet('company@example.com');
    await user.click(screen.getByRole('radio', { name: /Click/ }));
    await user.type(screen.getByLabelText('Сумма, сум'), '200000');
    await user.click(screen.getByRole('button', { name: 'Перейти к оплате' }));
    expect(await screen.findByRole('link', { name: 'Оплатить в Click' })).toHaveAttribute(
      'href',
      expect.stringContaining('https://my.click.uz/services/pay'),
    );

    mockSettleTopUp(lastTopUpId(), 'succeeded');
    mockSettleTopUp(lastTopUpId(), 'refunded');
    await user.click(screen.getByRole('button', { name: 'Проверить оплату' }));
    expect(await screen.findByText(/Оплату вернули через Click/)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /Чек возврата/ })).toBeInTheDocument();

    await user.click(screen.getByRole('link', { name: 'К балансу' }));
    const history = await historySection();
    expect(within(history).getByText('Возвращено')).toBeInTheDocument();
    expect(await screen.findByText('Возврат оплаты пополнения')).toBeInTheDocument();
  });

  it('один способ оплаты — без выбора', async () => {
    mockPaymentMethods(['click']);
    await openWallet('company@example.com');
    expect(screen.queryByRole('radio')).not.toBeInTheDocument();
    expect(screen.getByText(/На каждую оплату приходит/)).toBeInTheDocument();
  });

  it('блогер выводит деньги на расчётный счёт; реквизиты проверяются до отправки', async () => {
    const user = userEvent.setup();
    mockBalance(MOCK_BLOGGER_ID, 900_000);
    await openWallet('blogger@example.com');

    expect(screen.getByText('Сбор платформы')).toBeInTheDocument();
    expect(screen.getByText(/12\s000\sсум за размещение/)).toBeInTheDocument();
    // Блогер тоже может пополнить баланс — чтобы заказывать рекламу у других (ADR 0023).
    expect(screen.getByRole('heading', { name: 'Пополнить баланс' })).toBeInTheDocument();
    const payout = screen.getByRole('heading', { name: 'Вывести на счёт' }).closest<HTMLElement>('.wallet__section');
    if (!payout) throw new Error('Нет раздела вывода');
    await user.type(within(payout).getByLabelText('Сумма, сум'), '1000000');
    await user.type(screen.getByLabelText('МФО банка'), '123');
    await user.type(screen.getByLabelText('Расчётный счёт'), '8600123456789012');
    await user.click(screen.getByRole('button', { name: 'Заказать выплату' }));

    expect(await screen.findByText('Больше, чем доступно на балансе.')).toBeInTheDocument();
    expect(screen.getByText('МФО — 5 цифр.')).toBeInTheDocument();
    expect(screen.getByText('Расчётный счёт — 20 цифр.')).toBeInTheDocument();

    await user.clear(within(payout).getByLabelText('Сумма, сум'));
    await user.type(within(payout).getByLabelText('Сумма, сум'), '600000');
    await user.type(screen.getByLabelText('Получатель'), 'Каримова Дилноза');
    await user.type(screen.getByLabelText('Банк'), 'Kapitalbank');
    await user.clear(screen.getByLabelText('МФО банка'));
    await user.type(screen.getByLabelText('МФО банка'), '01158');
    await user.clear(screen.getByLabelText('Расчётный счёт'));
    await user.type(screen.getByLabelText('Расчётный счёт'), '20208000905123454821');
    expect(screen.getByLabelText('Расчётный счёт')).toHaveValue('2020 8000 9051 2345 4821');
    await user.click(screen.getByRole('button', { name: 'Заказать выплату' }));

    expect(await screen.findByText(/Заявка на выплату принята/)).toBeInTheDocument();
    expect(await screen.findByText('Ждёт перевода')).toBeInTheDocument();
    expect(screen.getByText(/Счёт •••• 4821, Kapitalbank/)).toBeInTheDocument();
  });

  it('без денег вывести нельзя — и это сказано словами', async () => {
    await openWallet('blogger@example.com');
    expect(screen.getByText(/Вывести можно от 50 000 сум/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Заказать выплату' })).not.toBeInTheDocument();
  });
});
