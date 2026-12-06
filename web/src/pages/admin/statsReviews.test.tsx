import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockSignedIn } from '@/mocks/auth';
import { server } from '@/mocks/server';
import { startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

async function openQueue() {
  mockSignedIn('admin@example.com', 'mfa');
  await startSession();
  renderApp('/admin');
  const section = (await screen.findByRole('heading', { name: 'Проверка охватов' })).closest('section, .moderation') as HTMLElement;
  return within(section).findByRole('link', { name: /@dilnoza_eats/ }).then((link) => link.closest('li') as HTMLElement);
}

describe('проверка охватов модератором', () => {
  it('видно, что изменилось, и скриншоты; подтверждённые цифры уходят на сервер', async () => {
    const user = userEvent.setup();
    let sent: Record<string, unknown> | null = null;
    server.events.on('request:start', async ({ request }) => {
      if (request.url.endsWith('/approve') && request.url.includes('stats-reviews')) sent = (await request.clone().json()) as Record<string, unknown>;
    });
    const item = await openQueue();

    const table = within(item).getByRole('table', { name: /Цифры @dilnoza_eats/ });
    const views = within(table).getByRole('row', { name: /Средние просмотры/ });
    expect(within(views).getByText('12 400')).toBeInTheDocument();
    expect(within(views).getByText(/13 100/)).toHaveTextContent('(изменилось)');
    expect(within(item).getByText('На втором скриншоте — охваты каждого поста за месяц.')).toBeInTheDocument();
    expect(await within(item).findByRole('link', { name: /Открыть статистика-30-дней\.png/ })).toHaveAttribute('href', expect.stringContaining('/mock-storage/'));

    await user.click(within(item).getByRole('button', { name: 'Подтвердить охваты @dilnoza_eats' }));
    const dialog = await screen.findByRole('dialog', { name: 'Подтвердить охваты @dilnoza_eats' });
    // Модератор видит на скриншоте 13 000, а не 13 100, — правит перед подтверждением.
    await user.clear(within(dialog).getByLabelText('Средние просмотры'));
    await user.type(within(dialog).getByLabelText('Средние просмотры'), '13000');
    await user.click(within(dialog).getByRole('button', { name: 'Подтвердить' }));

    expect(await screen.findByText('Заявок на проверку охватов нет')).toBeInTheDocument();
    expect(sent).toEqual({ subscribers: 49100, averageViews: 13000, statsPeriodDays: 30, statsPostsCount: 24 });
    server.events.removeAllListeners();
  });

  it('отклонение — только с причиной для блогера', async () => {
    const user = userEvent.setup();
    const item = await openQueue();

    await user.click(within(item).getByRole('button', { name: 'Отклонить охваты @dilnoza_eats' }));
    const dialog = await screen.findByRole('dialog', { name: 'Отклонить охваты @dilnoza_eats?' });
    await user.click(within(dialog).getByRole('button', { name: 'Отклонить' }));
    expect(within(dialog).getByLabelText('Причина для блогера')).toHaveAccessibleDescription(/Напишите блогеру/);

    await user.type(within(dialog).getByLabelText('Причина для блогера'), 'На скриншоте не виден период');
    await user.click(within(dialog).getByRole('button', { name: 'Отклонить' }));
    expect(await screen.findByText('Заявок на проверку охватов нет')).toBeInTheDocument();
  });
});
