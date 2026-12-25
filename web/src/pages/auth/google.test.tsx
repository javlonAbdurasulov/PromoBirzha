import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { browser } from '@/features/auth/google';
import { mockGoogle, mockNoPassword, mockSignedIn } from '@/mocks/auth';
import { server } from '@/mocks/server';
import { getSession, startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

const GOOGLE = 'https://accounts.google.com/o/oauth2/v2/auth?state=x';

/** Что фронт отправил серверу и куда ушёл. */
function watchGoogle() {
  mockGoogle(true);
  const seen: { body?: unknown; left: string[] } = { left: [] };
  vi.spyOn(browser, 'leaveTo').mockImplementation((url) => void seen.left.push(url));
  server.use(
    http.post('/api/auth/google/start', async ({ request }) => {
      seen.body = await request.json();
      return HttpResponse.json({ url: GOOGLE });
    }),
  );
  return seen;
}

describe('вход через Google', () => {
  afterEach(() => vi.restoreAllMocks());

  it('на сервере не настроен — кнопки нет', async () => {
    await startSession();
    renderApp('/login');
    await screen.findByLabelText('Почта');
    expect(screen.queryByRole('button', { name: 'Продолжить с Google' })).not.toBeInTheDocument();
  });

  it('со страницы входа уводит к Google и помнит, куда вернуть', async () => {
    const user = userEvent.setup();
    const seen = watchGoogle();
    await startSession();
    renderApp('/login?returnTo=%2Fcatalog');
    await user.click(await screen.findByRole('button', { name: 'Продолжить с Google' }));
    await waitFor(() => expect(seen.left).toEqual([GOOGLE]));
    expect(seen.body).toMatchObject({ returnTo: '/catalog' });
  });

  it('регистрация: без согласий не уводит, с ними передаёт роль и редакции документов', async () => {
    const user = userEvent.setup();
    const seen = watchGoogle();
    await startSession();
    renderApp('/register?as=company&google=new');
    expect(await screen.findByText(/Аккаунта с этой почтой Google ещё нет/)).toBeInTheDocument();
    const terms = await screen.findByRole('checkbox', { name: /пользовательское соглашение/ });
    await user.click(await screen.findByRole('button', { name: 'Продолжить с Google' }));
    await waitFor(() => expect(terms).toBeInvalid());
    expect(seen.left).toEqual([]);
    // Почту и пароль для Google заполнять не нужно — и ошибок у них нет.
    expect(screen.getByLabelText('Почта')).toBeValid();

    await user.click(terms);
    await user.click(screen.getByRole('checkbox', { name: /персональных данных/ }));
    await user.click(screen.getByRole('button', { name: 'Продолжить с Google' }));
    await waitFor(() => expect(seen.left).toEqual([GOOGLE]));
    expect(seen.body).toMatchObject({ accountType: 'company', acceptMarketing: false });
    expect((seen.body as { acceptedTermsVersion: string }).acceptedTermsVersion).toBeTruthy();
  });

  it('вернулись с отказом — видно, что произошло', async () => {
    await startSession();
    renderApp('/login?google=password');
    expect(await screen.findByText(/Google не может подтвердить, что эта почта ваша/)).toBeInTheDocument();
  });

  it('включён код из приложения — просит его, токен убирает из адреса', async () => {
    await startSession();
    const { router } = renderApp('/login#challenge=challenge.admin%40example.com');
    expect(await screen.findByRole('heading', { name: 'Код подтверждения' })).toBeInTheDocument();
    await waitFor(() => expect(router.state.location.hash).toBe(''));
  });

  it('аккаунт без пароля: вместо смены почты и кода — «Задать пароль»', async () => {
    const user = userEvent.setup();
    mockNoPassword('blogger@example.com');
    mockSignedIn('blogger@example.com');
    await startSession();
    expect(getSession().status).toBe('authenticated');
    renderApp('/account/security');
    await user.click(await screen.findByRole('button', { name: 'Задать пароль' }));
    expect(await screen.findByText(/Письмо отправлено на blogger@example.com/)).toBeInTheDocument();
    expect(screen.queryByLabelText('Новая почта')).not.toBeInTheDocument();
  });
});
