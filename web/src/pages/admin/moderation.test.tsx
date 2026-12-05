import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockSignedIn } from '@/mocks/auth';
import { startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

async function openQueue() {
  mockSignedIn('admin@example.com', 'mfa');
  await startSession();
  renderApp('/admin');
  return (await screen.findByRole('link', { name: /@dilnoza\.eats/ })).closest('li') as HTMLElement;
}

describe('модерация владения аккаунтами', () => {
  it('подтверждение убирает заявку из очереди', async () => {
    const user = userEvent.setup();
    const item = await openQueue();
    expect(within(item).getByText('PB-X7B3ND')).toBeInTheDocument();

    await user.click(within(item).getByRole('button', { name: 'Подтвердить @dilnoza.eats' }));
    expect(await screen.findByText('Очередь пуста')).toBeInTheDocument();
  });

  it('отклонение требует причину', async () => {
    const user = userEvent.setup();
    const item = await openQueue();

    await user.click(within(item).getByRole('button', { name: 'Отклонить @dilnoza.eats' }));
    const dialog = await screen.findByRole('dialog', { name: 'Отклонить @dilnoza.eats?' });
    await user.click(within(dialog).getByRole('button', { name: 'Отклонить' }));
    expect(within(dialog).getByLabelText('Причина для блогера')).toHaveAccessibleDescription(/Напишите блогеру/);

    await user.type(within(dialog).getByLabelText('Причина для блогера'), 'Кода нет в описании профиля');
    await user.click(within(dialog).getByRole('button', { name: 'Отклонить' }));
    expect(await screen.findByText('Очередь пуста')).toBeInTheDocument();
  });
});
