import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { mockSignedIn } from '@/mocks/auth';
import { MOCK_COMPANY_ID, mockBalance, mockOrder } from '@/mocks/payments';
import { server } from '@/mocks/server';
import { startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

describe('заказ при обрыве связи', () => {
  it('ответ не дошёл, а заявка уже принята — страница перечитывает заказ и не предлагает принять снова', async () => {
    const user = userEvent.setup();
    mockBalance(MOCK_COMPANY_ID, 2_000_000);
    const order = mockOrder();
    // Сервер принял заявку, но ответ потерялся по дороге.
    server.use(
      http.post('/api/orders/:orderId/accept', () => {
        Object.assign(order, { status: 'accepted', acceptedAt: new Date().toISOString(), paymentDue: false });
        return HttpResponse.error();
      }),
    );
    mockSignedIn('blogger@example.com');
    await startSession();
    renderApp(`/orders/${order.id}`);

    await user.click(await screen.findByRole('button', { name: 'Принять заявку' }));

    // Кнопка «Принять» исчезла: на экране уже настоящее состояние заказа.
    expect(await screen.findByText('Принят, ждём пост', undefined, { timeout: 5_000 })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Принять заявку' })).not.toBeInTheDocument();
  });

  it('действие опередили (409) — заказ тоже перечитывается', async () => {
    const user = userEvent.setup();
    mockBalance(MOCK_COMPANY_ID, 2_000_000);
    const order = mockOrder();
    server.use(
      http.post('/api/orders/:orderId/accept', () => {
        Object.assign(order, { status: 'cancelled' });
        return HttpResponse.json(
          { status: 409, title: 'Заказ уже изменился — на странице показано, что с ним сейчас.', code: 'order.wrong_status' },
          { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
        );
      }),
    );
    mockSignedIn('blogger@example.com');
    await startSession();
    renderApp(`/orders/${order.id}`);

    await user.click(await screen.findByRole('button', { name: 'Принять заявку' }));

    expect((await screen.findAllByText('Отменён', undefined, { timeout: 5_000 })).length).toBeGreaterThan(0);
    expect(screen.queryByRole('button', { name: 'Принять заявку' })).not.toBeInTheDocument();
  });
});
