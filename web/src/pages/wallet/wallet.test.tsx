import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockSignedIn } from '@/mocks/auth';
import { MOCK_BLOGGER_ID, mockBalance } from '@/mocks/payments';
import { startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

async function openWallet(email: string) {
  mockSignedIn(email);
  await startSession();
  renderApp('/wallet');
  await screen.findByText('Доступно');
}

describe('баланс', () => {
  it('компания пополняет баланс через тестовую оплату', async () => {
    const user = userEvent.setup();
    await openWallet('company@example.com');

    await user.type(screen.getByLabelText('Сумма, сум'), '500');
    await user.click(screen.getByRole('button', { name: 'Перейти к оплате' }));
    expect(await screen.findByText('Не меньше 10 000 сум, целым числом.')).toBeInTheDocument();

    await user.clear(screen.getByLabelText('Сумма, сум'));
    await user.type(screen.getByLabelText('Сумма, сум'), '500000');
    expect(screen.getByLabelText('Сумма, сум')).toHaveValue('500 000');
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

  it('блогер выводит деньги на расчётный счёт; реквизиты проверяются до отправки', async () => {
    const user = userEvent.setup();
    mockBalance(MOCK_BLOGGER_ID, 900_000);
    await openWallet('blogger@example.com');

    expect(screen.getByText('Комиссия платформы')).toBeInTheDocument();
    await user.type(screen.getByLabelText('Сумма, сум'), '1000000');
    await user.type(screen.getByLabelText('МФО банка'), '123');
    await user.type(screen.getByLabelText('Расчётный счёт'), '8600123456789012');
    await user.click(screen.getByRole('button', { name: 'Заказать выплату' }));

    expect(await screen.findByText('Больше, чем доступно на балансе.')).toBeInTheDocument();
    expect(screen.getByText('МФО — 5 цифр.')).toBeInTheDocument();
    expect(screen.getByText('Расчётный счёт — 20 цифр.')).toBeInTheDocument();

    await user.clear(screen.getByLabelText('Сумма, сум'));
    await user.type(screen.getByLabelText('Сумма, сум'), '600000');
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
