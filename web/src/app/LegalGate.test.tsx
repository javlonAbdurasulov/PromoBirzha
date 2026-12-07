import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockNewTermsEdition, mockSignedIn } from '@/mocks/auth';
import { startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

describe('новая редакция документов', () => {
  it('закрывает кабинет, пока человек не примет новую оферту', async () => {
    const user = userEvent.setup();
    mockNewTermsEdition('2027-02-01');
    mockSignedIn('company@example.com');
    await startSession();
    renderApp('/notifications');

    const heading = await screen.findByRole('heading', { name: 'Мы обновили документы' });
    const card = heading.closest<HTMLElement>('.reconsent__card');
    if (!card) throw new Error('Нет карточки согласия');
    expect(within(card).getByRole('link', { name: 'Пользовательское соглашение' })).toHaveAttribute('href', '/legal/terms');
    expect(within(card).getByText(/от 1 февраля 2027/)).toBeInTheDocument();
    expect(within(card).queryByRole('link', { name: 'Политика обработки персональных данных' })).not.toBeInTheDocument();

    const accept = screen.getByRole('button', { name: 'Принять и продолжить' });
    expect(accept).toBeDisabled();
    await user.click(screen.getByLabelText('Я прочитал(а) новую редакцию и принимаю её'));
    await user.click(accept);

    await waitFor(() => expect(screen.queryByRole('heading', { name: 'Мы обновили документы' })).not.toBeInTheDocument());
    expect(await screen.findByRole('heading', { name: 'Уведомления' })).toBeInTheDocument();
  });

  it('раздел «Безопасность» открыт и без согласия — чтобы можно было удалить аккаунт', async () => {
    mockNewTermsEdition('2027-02-01');
    mockSignedIn('blogger@example.com');
    await startSession();
    renderApp('/account/security');

    expect(await screen.findByRole('heading', { name: 'Безопасность' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Удалить аккаунт' })).toBeInTheDocument();
  });
});
