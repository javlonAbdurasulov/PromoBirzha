import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { delay, http } from 'msw';
import { mockSignedIn } from '@/mocks/auth';
import { mockOrder } from '@/mocks/payments';
import { server } from '@/mocks/server';
import { startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

const WAIT = { timeout: 4000 };

async function openOrder(email: string) {
  const order = mockOrder();
  mockSignedIn(email);
  await startSession();
  renderApp(`/orders/${order.id}`);
  await screen.findByRole('heading', { name: 'Переписка' });
  return order;
}

describe('вложения в переписке', () => {
  it('компания отправляет макет без текста — в ленте ссылка на скачивание', async () => {
    const user = userEvent.setup();
    await openOrder('company@example.com');

    await user.upload(screen.getByLabelText('Файлы к сообщению'), new File(['%PDF-1.7 макет'], 'Макет поста.pdf', { type: 'application/pdf' }));
    const pending = screen.getByRole('list', { name: 'Вложения к сообщению' });
    expect(await within(pending).findByText(/Готово/, undefined, WAIT)).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Отправить' }));
    const list = await screen.findByRole('list', { name: 'Сообщения' });
    expect(await within(list).findByRole('link', { name: /Скачать Макет поста\.pdf/ }, WAIT)).toHaveAttribute(
      'href',
      expect.stringContaining('/mock-storage/'),
    );
    expect(screen.queryByRole('list', { name: 'Вложения к сообщению' })).not.toBeInTheDocument();
  });

  it('пока файл грузится, отправить нельзя; лишний файл не берём', async () => {
    const user = userEvent.setup();
    // Хранилище «думает» бесконечно — файлы так и остаются в загрузке.
    server.use(
      http.put('/mock-storage/:fileId', async () => {
        await delay('infinite');
      }),
    );
    await openOrder('company@example.com');

    const files = Array.from({ length: 6 }, (_, index) => new File([new Uint8Array(10)], `фото-${index + 1}.png`, { type: 'image/png' }));
    await user.upload(screen.getByLabelText('Файлы к сообщению'), files);
    expect(await screen.findByText('Можно добавить ещё 5 — лишние не взяли.')).toBeInTheDocument();
    expect(within(screen.getByRole('list', { name: 'Вложения к сообщению' })).getAllByRole('listitem')).toHaveLength(5);

    await user.click(screen.getByRole('button', { name: 'Отправить' }));
    expect(screen.getByText('Дождитесь, пока файлы загрузятся и пройдут проверку.')).toBeInTheDocument();
  });

  it('модератор вложения не прикладывает', async () => {
    const order = mockOrder({ status: 'disputed', disputeReason: 'Пост удалён раньше срока' });
    mockSignedIn('admin@example.com', 'mfa');
    await startSession();
    renderApp(`/admin/disputes/${order.id}`);
    await screen.findByRole('heading', { name: 'Переписка' });
    expect(screen.queryByLabelText('Файлы к сообщению')).not.toBeInTheDocument();
  });
});
