import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockSignedIn } from '@/mocks/auth';
import { mockSettleTopUp } from '@/mocks/payments';
import { startSession } from '@/shared/auth';
import { api } from '@/shared/api/client';
import { renderApp } from '@/test/renderApp';

describe('сверка платежей в админке', () => {
  it('администратор запускает сверку и видит расхождения словами', async () => {
    const user = userEvent.setup();
    // Компания оплатила через Payme, а чек так и не пришёл.
    mockSignedIn('company@example.com');
    await startSession();
    const created = await api.POST('/api/wallet/top-ups', { body: { amount: { amount: '30000000', currency: 'UZS' }, method: 'payme' } });
    mockSettleTopUp(created.data?.id ?? '', 'succeeded', false);

    mockSignedIn('admin@example.com', 'mfa');
    await startSession();
    renderApp('/admin');

    const panel = (await screen.findByRole('heading', { name: 'Сверка платежей' })).closest<HTMLElement>('.moderation');
    if (!panel) throw new Error('Нет панели сверки');
    expect(await within(panel).findByText('Сверка ещё не запускалась.')).toBeInTheDocument();

    await user.click(within(panel).getByRole('button', { name: 'Сверить сейчас' }));
    expect(await within(panel).findByText(/\(вручную\): расхождений 1\. Не делайте выплаты/)).toBeInTheDocument();
    expect(within(panel).getByText(/не зарегистрирован больше суток/)).toBeInTheDocument();
    expect(within(panel).getByText('Проверено оплат: 1. Закрыто по сроку: 0.')).toBeInTheDocument();
  });

  it('модератор видит отчёты, но запускать сверку не может', async () => {
    mockSignedIn('moderator@example.com', 'mfa');
    await startSession();
    renderApp('/admin');

    const heading = await screen.findByRole('heading', { name: 'Сверка платежей' });
    expect(heading).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Сверить сейчас' })).not.toBeInTheDocument();
  });
});
