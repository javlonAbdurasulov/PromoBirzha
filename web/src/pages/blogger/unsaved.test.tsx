import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockSignedIn } from '@/mocks/auth';
import { mockOwnProfile } from '@/mocks/profiles';
import { startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

const BLOGGER_ID = '0190f7a4-0000-7000-8000-000000000001';

async function openProfile() {
  mockOwnProfile(BLOGGER_ID);
  mockSignedIn('blogger@example.com');
  await startSession();
  return renderApp('/blogger');
}

describe('несохранённая анкета', () => {
  it('рядом с анкетой видно, что правки не сохранены; после сохранения пометка уходит', async () => {
    const user = userEvent.setup();
    await openProfile();

    await screen.findByRole('button', { name: 'Сохранить анкету' });
    expect(screen.queryByText('Есть несохранённые изменения')).not.toBeInTheDocument();

    await user.click(screen.getByRole('checkbox', { name: 'Узбекский' }));
    expect(screen.getByText('Есть несохранённые изменения')).toBeInTheDocument();
    expect(screen.getByText('Не забудьте сохранить')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Сохранить анкету' }));
    expect(await screen.findByText('Анкета сохранена.')).toBeInTheDocument();
    expect(screen.queryByText('Есть несохранённые изменения')).not.toBeInTheDocument();
  });

  it('уйти не сохранив нельзя молча: спрашиваем, «Остаться» оставляет правки', async () => {
    const user = userEvent.setup();
    const { router } = await openProfile();

    await screen.findByRole('button', { name: 'Сохранить анкету' });
    await user.click(screen.getByRole('checkbox', { name: 'Узбекский' }));

    const nav = screen.getByRole('navigation', { name: 'Разделы кабинета' });
    await user.click(within(nav).getByRole('link', { name: 'Статистика' }));
    const dialog = await screen.findByRole('dialog', { name: 'Изменения не сохранены' });
    expect(router.state.location.pathname).toBe('/blogger');

    await user.click(within(dialog).getByRole('button', { name: 'Остаться' }));
    expect(router.state.location.pathname).toBe('/blogger');
    expect(screen.getByRole('checkbox', { name: 'Узбекский' })).toBeChecked();

    await user.click(within(nav).getByRole('link', { name: 'Статистика' }));
    await user.click(within(await screen.findByRole('dialog', { name: 'Изменения не сохранены' })).getByRole('button', { name: 'Уйти без сохранения' }));
    await waitFor(() => expect(router.state.location.pathname).toBe('/blogger/stats'));
  });
});
