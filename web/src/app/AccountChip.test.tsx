import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockSignedIn } from '@/mocks/auth';
import { startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

describe('меню аккаунта в шапке', () => {
  it('открывает разделы кабинета и закрывается после перехода', async () => {
    const user = userEvent.setup();
    mockSignedIn('company@example.com');
    await startSession();
    const { router } = renderApp('/catalog');

    const chip = await screen.findByRole('button', { name: 'Аккаунт: Компания' });
    expect(chip).toHaveAttribute('aria-expanded', 'false');
    await user.click(chip);

    const menu = screen.getByRole('navigation', { name: 'Меню аккаунта' });
    expect(within(menu).getByText('company@example.com')).toBeInTheDocument();
    for (const name of ['Профиль компании', 'Реквизиты', 'Уведомления', 'Безопасность', 'Мои данные']) {
      expect(within(menu).getByRole('link', { name })).toBeInTheDocument();
    }

    await user.click(within(menu).getByRole('link', { name: 'Безопасность' }));
    await waitFor(() => expect(router.state.location.pathname).toBe('/account/security'));
    expect(chip).toHaveAttribute('aria-expanded', 'false');
  });

  it('закрывается по Escape и выходит из аккаунта', async () => {
    const user = userEvent.setup();
    mockSignedIn('blogger@example.com');
    await startSession();
    const { router } = renderApp('/catalog');

    const chip = await screen.findByRole('button', { name: /^Аккаунт:/ });
    await user.click(chip);
    expect(screen.getByRole('navigation', { name: 'Меню аккаунта' })).toBeVisible();
    await user.keyboard('{Escape}');
    expect(chip).toHaveAttribute('aria-expanded', 'false');
    expect(chip).toHaveFocus();

    await user.click(chip);
    await user.click(within(screen.getByRole('navigation', { name: 'Меню аккаунта' })).getByRole('button', { name: 'Выйти' }));
    await waitFor(() => expect(router.state.location.pathname).toBe('/'));
    expect(await screen.findByRole('link', { name: 'Войти' })).toBeInTheDocument();
  });
});
