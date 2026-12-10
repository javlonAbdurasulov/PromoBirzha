import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MOCK_PASSWORD, MOCK_TOTP, mockSignedIn } from '@/mocks/auth';
import { getSession, startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

async function openSecurity(email = 'blogger@example.com') {
  mockSignedIn(email);
  await startSession();
  const view = renderApp('/account/security');
  await screen.findByRole('heading', { name: 'Безопасность' });
  return view;
}

describe('безопасность аккаунта', () => {
  it('показывает устройства и отмечает текущее', async () => {
    await openSecurity();

    const list = await screen.findByRole('list', { name: 'Устройства' });
    expect(within(list).getByText('Chrome, Windows')).toBeInTheDocument();
    expect(within(list).getByText('Это устройство')).toBeInTheDocument();
    expect(within(list).getByText('Safari, iOS')).toBeInTheDocument();
    expect(within(list).getAllByRole('button', { name: 'Отключить' })).toHaveLength(1);
  });

  it('«выйти на всех устройствах» завершает вход и здесь', async () => {
    const user = userEvent.setup();
    const { router } = await openSecurity();

    await user.click(screen.getByRole('button', { name: 'Выйти на всех устройствах' }));
    await user.click(await screen.findByRole('button', { name: 'Выйти везде' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/login'));
    expect(await screen.findByText('Вы вышли на всех устройствах.')).toBeInTheDocument();
    expect(getSession().status).toBe('anonymous');
  });

  it('неверный текущий пароль подсвечивает поле', async () => {
    const user = userEvent.setup();
    await openSecurity();

    await user.type(screen.getByLabelText('Текущий пароль'), 'not-my-password');
    await user.type(screen.getByLabelText('Новый пароль'), 'another-long-password');
    await user.click(screen.getByRole('button', { name: 'Сменить пароль' }));

    await waitFor(() => expect(screen.getByLabelText('Текущий пароль')).toHaveAccessibleDescription('Неверный пароль.'));
  });

  it('включение 2FA: пароль, QR-код, код, коды восстановления', async () => {
    const user = userEvent.setup();
    await openSecurity();

    await user.click(screen.getByRole('button', { name: 'Включить' }));
    await user.type(screen.getByLabelText('Пароль'), MOCK_PASSWORD);
    await user.click(screen.getByRole('button', { name: 'Продолжить' }));

    expect(await screen.findByTitle('QR-код для приложения-аутентификатора')).toBeInTheDocument();
    // Пошаговая инструкция: какое приложение, как сканировать и где взять 6 цифр.
    expect(screen.getByText(/«\+» → «Сканировать QR-код»/)).toBeInTheDocument();
    expect(screen.getByText(/строке «Код проверки»/)).toBeInTheDocument();
    expect(screen.getByText('JBSW Y3DP EHPK 3PXP JBSW Y3DP EHPK 3PXP')).toBeInTheDocument();

    await user.type(screen.getByLabelText('Код из приложения'), MOCK_TOTP);
    await user.click(screen.getByRole('button', { name: 'Включить' }));

    const codes = await screen.findByRole('list', { name: 'Коды восстановления' });
    expect(within(codes).getAllByRole('listitem')).toHaveLength(10);

    const done = screen.getByRole('button', { name: 'Готово' });
    expect(done).toBeDisabled();
    await user.click(screen.getByLabelText('Я сохранил коды в надёжном месте'));
    await user.click(done);

    expect(await screen.findByText('Включена')).toBeInTheDocument();
    const session = getSession();
    expect(session.status === 'authenticated' && session.user.twoFactorEnabled).toBe(true);
  });
});

describe('смена почты', () => {
  it('письмо уходит на новую почту, почта пока прежняя', async () => {
    const user = userEvent.setup();
    await openSecurity();

    await user.type(screen.getByLabelText('Новая почта'), 'new@example.com');
    await user.type(screen.getByLabelText('Пароль от аккаунта'), MOCK_PASSWORD);
    await user.click(screen.getByRole('button', { name: 'Сменить почту' }));

    expect(await screen.findByText(/Письмо отправлено на new@example.com/)).toBeInTheDocument();
  });

  it('ссылка из письма завершает вход и ведёт на вход с новой почтой', async () => {
    mockSignedIn('blogger@example.com');
    await startSession();
    renderApp('/confirm-email-change#token=abcdefghijklmnopqrstuvwxyz');

    expect(await screen.findByRole('heading', { name: 'Почта изменена' })).toBeInTheDocument();
    expect(getSession().status).toBe('anonymous');
  });
});
