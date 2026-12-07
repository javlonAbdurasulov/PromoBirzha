import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MOCK_PASSWORD, mockDeleteBlocked, mockSignedIn } from '@/mocks/auth';
import { getSession, startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';
import { fileNameOf } from '@/features/auth/authApi';

async function openSecurity(email = 'blogger@example.com') {
  mockSignedIn(email);
  await startSession();
  const view = renderApp('/account/security');
  await screen.findByRole('heading', { name: 'Ваши данные' });
  return view;
}

describe('свои данные', () => {
  it('скачивает JSON-файл под именем, которое дал сервер', async () => {
    const user = userEvent.setup();
    const created: Blob[] = [];
    const clicked: string[] = [];
    URL.createObjectURL = vi.fn((blob: Blob) => {
      created.push(blob);
      return 'blob:mock';
    });
    URL.revokeObjectURL = vi.fn();
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
      clicked.push(this.download);
    });
    await openSecurity();

    await user.click(screen.getByRole('button', { name: 'Скачать мои данные' }));

    await waitFor(() => expect(clicked).toEqual(['promobirzha-data-2026-12-07.json']));
    const [file] = created;
    if (!file) throw new Error('Файл не создан');
    expect(JSON.parse(await file.text())).toMatchObject({ account: { email: 'blogger@example.com' } });
    expect(await screen.findByText('Файл с вашими данными сохранён.')).toBeInTheDocument();
    click.mockRestore();
  });

  it('удаление просит пароль и после него выходит из аккаунта', async () => {
    const user = userEvent.setup();
    const { router } = await openSecurity();

    await user.click(screen.getByRole('button', { name: 'Удалить аккаунт' }));
    const dialog = await screen.findByRole('dialog', { name: 'Удалить аккаунт?' });
    await user.type(within(dialog).getByLabelText('Пароль'), 'not-my-password');
    await user.click(within(dialog).getByRole('button', { name: 'Удалить навсегда' }));
    await waitFor(() => expect(within(dialog).getByLabelText('Пароль')).toHaveAccessibleDescription('Неверный пароль.'));

    await user.clear(within(dialog).getByLabelText('Пароль'));
    await user.type(within(dialog).getByLabelText('Пароль'), MOCK_PASSWORD);
    await user.click(within(dialog).getByRole('button', { name: 'Удалить навсегда' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/login'));
    expect(await screen.findByText('Аккаунт удалён. Письмо об этом отправили на вашу почту.')).toBeInTheDocument();
    expect(getSession().status).toBe('anonymous');
  });

  it('объясняет, почему удалить нельзя, и оставляет в аккаунте', async () => {
    const user = userEvent.setup();
    mockDeleteBlocked('account.balance_not_empty', 'На кошельке остались деньги. Выведите их, потом удаляйте аккаунт.');
    await openSecurity('company@example.com');

    await user.click(screen.getByRole('button', { name: 'Удалить аккаунт' }));
    const dialog = await screen.findByRole('dialog', { name: 'Удалить аккаунт?' });
    await user.type(within(dialog).getByLabelText('Пароль'), MOCK_PASSWORD);
    await user.click(within(dialog).getByRole('button', { name: 'Удалить навсегда' }));

    expect(await within(dialog).findByText('На кошельке остались деньги. Выведите их, потом удаляйте аккаунт.')).toBeInTheDocument();
    expect(getSession().status).toBe('authenticated');
  });

  it('у сотрудника нет кнопки удаления', async () => {
    await openSecurity('admin@example.com');
    expect(screen.queryByRole('button', { name: 'Удалить аккаунт' })).not.toBeInTheDocument();
    expect(screen.getByText('Аккаунт сотрудника удаляет администратор.')).toBeInTheDocument();
  });

  it('имя файла берётся из заголовка в обоих вариантах', () => {
    expect(fileNameOf("attachment; filename=a.json; filename*=UTF-8''%D0%B4.json")).toBe('д.json');
    expect(fileNameOf('attachment; filename="b.json"')).toBe('b.json');
    expect(fileNameOf(null)).toBe('promobirzha-data.json');
  });
});
