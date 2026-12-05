import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { MOCK_PASSWORD, MOCK_RECOVERY } from '@/mocks/auth';
import { server } from '@/mocks/server';
import { getSession, startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

const asGuest = () => startSession();

async function fillLogin(email: string, password = MOCK_PASSWORD) {
  const user = userEvent.setup();
  await user.type(await screen.findByLabelText('Почта'), email);
  await user.type(screen.getByLabelText('Пароль'), password);
  await user.click(screen.getByRole('button', { name: 'Войти' }));
  return user;
}

describe('вход', () => {
  it('ведёт блогера в его кабинет', async () => {
    await asGuest();
    renderApp('/login');

    await fillLogin('blogger@example.com');

    expect(await screen.findByRole('heading', { name: 'Профиль блогера' })).toBeInTheDocument();
  });

  it('возвращает на страницу, с которой отправили на вход', async () => {
    await asGuest();
    const { router } = renderApp('/account/security');

    await waitFor(() => expect(router.state.location.pathname).toBe('/login'));
    expect(router.state.location.search).toBe('?returnTo=%2Faccount%2Fsecurity');
    await fillLogin('company@example.com');

    expect(await screen.findByRole('heading', { name: 'Безопасность' })).toBeInTheDocument();
  });

  it('игнорирует внешний returnTo (open redirect)', async () => {
    await asGuest();
    const { router } = renderApp('/login?returnTo=//evil.com');

    await fillLogin('blogger@example.com');

    await waitFor(() => expect(router.state.location.pathname).toBe('/blogger'));
  });

  it('неверный пароль — понятное сообщение без подсказки, есть ли такая почта', async () => {
    await asGuest();
    renderApp('/login');

    await fillLogin('blogger@example.com', 'not-the-password');

    expect(await screen.findByText('Неверная почта или пароль.')).toBeInTheDocument();
  });

  it('ошибку сервера по полю показывает у этого поля', async () => {
    await asGuest();
    server.use(
      http.post('/api/auth/login', () =>
        HttpResponse.json(
          { status: 400, title: 'Проверьте поля формы.', code: 'validation.failed', errors: { email: ['Такой адрес нельзя использовать.'] } },
          { status: 400 },
        ),
      ),
    );
    renderApp('/login');

    await fillLogin('blogger@example.com');

    const field = await screen.findByLabelText('Почта');
    await waitFor(() => expect(field).toHaveAccessibleDescription('Такой адрес нельзя использовать.'));
    expect(field).toHaveAttribute('aria-invalid', 'true');
  });

  it('при блокировке говорит, сколько ждать', async () => {
    await asGuest();
    server.use(
      http.post('/api/auth/login', () =>
        HttpResponse.json(
          { status: 429, title: 'Слишком много неудачных попыток. Вход временно закрыт.', code: 'auth.locked_out' },
          { status: 429, headers: { 'Retry-After': '600' } },
        ),
      ),
    );
    renderApp('/login');

    await fillLogin('blogger@example.com');

    expect(await screen.findByText(/Попробуйте через 10 мин/)).toBeInTheDocument();
  });

  it('с неподтверждённой почтой предлагает отправить письмо ещё раз', async () => {
    await asGuest();
    server.use(
      http.post('/api/auth/login', () =>
        HttpResponse.json(
          { status: 403, title: 'Подтвердите почту: ссылка в письме.', code: 'auth.email_not_confirmed' },
          { status: 403 },
        ),
      ),
    );
    renderApp('/login');

    const user = await fillLogin('blogger@example.com');
    await user.click(await screen.findByRole('button', { name: 'Отправить письмо ещё раз' }));

    expect(await screen.findByRole('button', { name: 'Письмо отправлено' })).toBeDisabled();
  });

  it('админ входит со вторым фактором и попадает в админку', async () => {
    await asGuest();
    renderApp('/login');

    const user = await fillLogin('admin@example.com');
    expect(await screen.findByRole('heading', { name: 'Код подтверждения' })).toBeInTheDocument();

    await user.type(screen.getByLabelText('Код из приложения'), '000000');
    await user.click(screen.getByRole('button', { name: 'Подтвердить' }));
    expect(await screen.findByText(/Неверный код/)).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Нет доступа к приложению' }));
    await user.type(screen.getByLabelText('Код восстановления'), MOCK_RECOVERY);
    await user.click(screen.getByRole('button', { name: 'Подтвердить' }));

    expect(await screen.findByRole('heading', { name: 'Подтверждение аккаунтов' })).toBeInTheDocument();
  });
});

describe('регистрация', () => {
  it('без согласий не отправляет форму, с согласиями ведёт на «проверьте почту»', async () => {
    await asGuest();
    const user = userEvent.setup();
    renderApp('/register');

    await user.click(await screen.findByLabelText(/Компания/));
    await user.type(screen.getByLabelText('Почта'), 'new@example.com');
    await user.type(screen.getByLabelText('Пароль'), 'long-enough-password');
    await user.click(screen.getByRole('button', { name: 'Создать аккаунт' }));

    expect(await screen.findByText('Без согласия с соглашением зарегистрироваться нельзя.')).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Регистрация' })).toBeInTheDocument();

    await user.click(screen.getByLabelText(/пользовательское соглашение/));
    await user.click(screen.getByLabelText(/обработку персональных данных/));
    await user.click(screen.getByRole('button', { name: 'Создать аккаунт' }));

    expect(await screen.findByRole('heading', { name: 'Проверьте почту' })).toBeInTheDocument();
    expect(screen.getByText('new@example.com')).toBeInTheDocument();
  });

  it('отправляет версии документов, которые показал', async () => {
    await asGuest();
    let sent: Record<string, unknown> | null = null;
    server.use(
      http.post('/api/auth/register', async ({ request }) => {
        sent = (await request.json()) as Record<string, unknown>;
        return new HttpResponse(null, { status: 202 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/register');

    await user.type(await screen.findByLabelText('Почта'), 'new@example.com');
    await user.type(screen.getByLabelText('Пароль'), 'long-enough-password');
    await user.click(await screen.findByLabelText(/пользовательское соглашение/));
    await user.click(screen.getByLabelText(/обработку персональных данных/));
    await user.click(screen.getByRole('button', { name: 'Создать аккаунт' }));

    await waitFor(() =>
      expect(sent).toEqual({
        email: 'new@example.com',
        password: 'long-enough-password',
        accountType: 'blogger',
        acceptedTermsVersion: '2026-12-01',
        acceptedPrivacyVersion: '2026-12-01',
        acceptMarketing: false,
      }),
    );
  });
});

describe('ссылки из писем', () => {
  const token = 'Q2hlY2tpbmctdGhlLXRva2VuLWZyb20tdGhlLWVtYWls';

  it('подтверждает почту по токену из фрагмента и убирает его из адреса', async () => {
    await asGuest();
    const { router } = renderApp(`/confirm-email#token=${token}`);

    expect(await screen.findByRole('heading', { name: 'Почта подтверждена' })).toBeInTheDocument();
    expect(router.state.location.hash).toBe('');
  });

  it('устаревшая ссылка подтверждения предлагает новое письмо', async () => {
    await asGuest();
    renderApp('/confirm-email#token=expired-aaaaaaaaaaaaaaaaaaaaaaaa');

    expect(await screen.findByRole('heading', { name: 'Ссылка не сработала' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Отправить письмо' })).toBeInTheDocument();
  });

  it('новый пароль по ссылке ведёт ко входу с пояснением', async () => {
    await asGuest();
    const user = userEvent.setup();
    renderApp(`/reset-password#token=${token}`);

    await user.type(await screen.findByLabelText('Новый пароль'), 'brand-new-password');
    await user.type(screen.getByLabelText('Повторите пароль'), 'brand-new-password');
    await user.click(screen.getByRole('button', { name: 'Сохранить пароль' }));

    expect(await screen.findByText(/Пароль изменён, все устройства отключены/)).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Вход' })).toBeInTheDocument();
  });

  it('повторённый пароль должен совпадать', async () => {
    await asGuest();
    const user = userEvent.setup();
    renderApp(`/reset-password#token=${token}`);

    await user.type(await screen.findByLabelText('Новый пароль'), 'brand-new-password');
    await user.type(screen.getByLabelText('Повторите пароль'), 'brand-new-passwor');
    await user.click(screen.getByRole('button', { name: 'Сохранить пароль' }));

    expect(await screen.findByText('Пароли не совпадают.')).toBeInTheDocument();
  });
});

describe('доступ по ролям', () => {
  it('блогер в админке видит объяснение и ссылку в свой кабинет', async () => {
    await asGuest();
    renderApp('/login?returnTo=/admin');

    await fillLogin('blogger@example.com');

    const notice = await screen.findByText('Этот раздел для другой роли');
    expect(within(notice.closest('.state') as HTMLElement).getByRole('link', { name: 'Перейти в свой кабинет' })).toHaveAttribute(
      'href',
      '/blogger',
    );
    expect(getSession().status).toBe('authenticated');
  });
});
