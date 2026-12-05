import { act, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockSignedIn } from '@/mocks/auth';
import { mockAuditEntry, mockNotification, mockTelegramUnavailable } from '@/mocks/notifications';
import { MOCK_BLOGGER_ID } from '@/mocks/payments';
import { startSession } from '@/shared/auth';
import { fakeHub } from '@/test/fakeHub';
import { renderApp } from '@/test/renderApp';

async function signInBlogger() {
  mockSignedIn('blogger@example.com');
  await startSession();
}

describe('колокольчик', () => {
  it('показывает непрочитанные, открывает панель и по нажатию ведёт по ссылке, отметив прочитанным', async () => {
    const user = userEvent.setup();
    mockNotification(MOCK_BLOGGER_ID, { kind: 'money', title: 'Выплата отправлена', text: '600 000 сум на счёт •••• 4821.', link: 'wallet' });
    mockNotification(MOCK_BLOGGER_ID, { title: 'Старое', read: true });
    await signInBlogger();
    const { router } = renderApp('/orders');

    const bell = await screen.findByRole('button', { name: 'Уведомления, непрочитанных: 1' });
    expect(bell).toHaveAttribute('aria-expanded', 'false');
    await user.click(bell);
    const panel = screen.getByRole('region', { name: 'Последние уведомления' });
    expect(within(panel).getByText('Старое')).toBeInTheDocument();

    await user.click(within(panel).getByRole('link', { name: /Выплата отправлена/ }));
    await waitFor(() => expect(router.state.location.pathname).toBe('/wallet'));
    expect(await screen.findByRole('button', { name: 'Уведомления' })).toHaveAttribute('aria-expanded', 'false');
  });

  it('новое уведомление из хаба сразу прибавляется к счётчику, повтор события — нет', async () => {
    await signInBlogger();
    renderApp('/orders');
    await screen.findByRole('button', { name: 'Уведомления' });

    const pushed = {
      id: '0190f7a4-7777-7000-8000-000000000999',
      kind: 'messages' as const,
      title: 'Новое сообщение от Kofe Lab',
      text: 'Логотип пришлём завтра.',
      link: 'orders/0190f7a4-5555-7000-8000-000000000001',
      createdAt: new Date().toISOString(),
      read: false,
    };
    act(() => fakeHub().emit('notificationAdded', pushed));
    act(() => fakeHub().emit('notificationAdded', pushed));
    expect(await screen.findByRole('button', { name: 'Уведомления, непрочитанных: 1' })).toBeInTheDocument();
  });

  it('«Прочитать все» обнуляет счётчик, Escape закрывает панель', async () => {
    const user = userEvent.setup();
    mockNotification(MOCK_BLOGGER_ID);
    mockNotification(MOCK_BLOGGER_ID, { title: 'Второй заказ' });
    await signInBlogger();
    renderApp('/orders');

    await user.click(await screen.findByRole('button', { name: 'Уведомления, непрочитанных: 2' }));
    await user.click(screen.getByRole('button', { name: 'Прочитать все' }));
    expect(await screen.findByRole('button', { name: 'Уведомления' })).toBeInTheDocument();

    await user.keyboard('{Escape}');
    expect(screen.getByRole('button', { name: 'Уведомления' })).toHaveAttribute('aria-expanded', 'false');
    expect(screen.getByRole('button', { name: 'Уведомления' })).toHaveFocus();
  });
});

describe('страница уведомлений', () => {
  it('без уведомлений приглашает настроить каналы', async () => {
    await signInBlogger();
    renderApp('/notifications');
    expect(await screen.findByText('Уведомлений пока нет')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Настройки' })).toHaveAttribute('href', '/settings/notifications');
  });

  it('показывает все уведомления и отмечает их прочитанными', async () => {
    const user = userEvent.setup();
    mockNotification(MOCK_BLOGGER_ID, { title: 'Новый заказ от Kofe Lab' });
    await signInBlogger();
    renderApp('/notifications');

    expect(await screen.findByText('Непрочитанных: 1.', { exact: false })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /Новое: Новый заказ от Kofe Lab/ })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Прочитать все' }));
    expect(await screen.findByText('Всё прочитано.', { exact: false })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /^Новый заказ от Kofe Lab/ })).toBeInTheDocument();
  });
});

describe('настройки уведомлений', () => {
  it('сохраняет, что присылать на почту и в Telegram', async () => {
    const user = userEvent.setup();
    await signInBlogger();
    renderApp('/settings/notifications');

    const messagesByEmail = await screen.findByRole('checkbox', { name: 'Сообщения: на почту' });
    expect(messagesByEmail).not.toBeChecked();
    expect(screen.getByRole('checkbox', { name: 'Заказы: на почту' })).toBeChecked();
    const save = screen.getByRole('button', { name: 'Сохранить' });
    expect(save).toBeDisabled();

    await user.click(messagesByEmail);
    await user.click(screen.getByRole('checkbox', { name: 'Деньги: в Telegram' }));
    expect(save).toBeEnabled();
    await user.click(save);

    expect(await screen.findByText('Настройки уведомлений сохранены.')).toBeInTheDocument();
    expect(screen.getByRole('checkbox', { name: 'Сообщения: на почту' })).toBeChecked();
    expect(screen.getByRole('checkbox', { name: 'Деньги: в Telegram' })).not.toBeChecked();
    expect(screen.getByRole('button', { name: 'Сохранить' })).toBeDisabled();
  });

  it(
    'подключает Telegram одноразовой ссылкой и отключает его',
    async () => {
      const user = userEvent.setup();
      await signInBlogger();
      renderApp('/settings/notifications');

      expect(await screen.findByText('Не подключён')).toBeInTheDocument();
      await user.click(screen.getByRole('button', { name: 'Подключить Telegram' }));

      const open = await screen.findByRole('link', { name: 'Открыть Telegram' });
      expect(open.getAttribute('href')).toMatch(/^https:\/\/t\.me\/promobirzha_bot\?start=/);
      expect(open).toHaveAttribute('rel', 'noopener noreferrer');

      // Заглушка считает, что человек нажал «Start»; страница узнаёт об этом следующим опросом.
      expect(await screen.findByText('Подключён', {}, { timeout: 6000 })).toBeInTheDocument();
      expect(screen.getByText(/^@dilnoza_k/)).toBeInTheDocument();
      expect(screen.queryByRole('link', { name: 'Открыть Telegram' })).not.toBeInTheDocument();

      await user.click(screen.getByRole('button', { name: 'Отключить' }));
      expect(await screen.findByText('Не подключён')).toBeInTheDocument();
    },
    10_000,
  );

  it('честно говорит, если Telegram на сервере не настроен', async () => {
    mockTelegramUnavailable();
    await signInBlogger();
    renderApp('/settings/notifications');
    expect(await screen.findByText(/Уведомления в Telegram пока недоступны/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Подключить Telegram' })).not.toBeInTheDocument();
  });
});

describe('журнал действий в админке', () => {
  it('админ видит, кто и что сделал, и фильтрует по действию', async () => {
    const user = userEvent.setup();
    mockAuditEntry();
    mockAuditEntry({
      action: 'dispute.resolved',
      targetType: 'order',
      targetId: '0190f7a4-5555-7000-8000-000000000077',
      details: 'Оплата блогеру. Пост провисел неделю.',
    });
    mockSignedIn('admin@example.com', 'mfa');
    await startSession();
    renderApp('/admin');

    const journal = await screen.findByRole('region', { name: 'Журнал действий сотрудников' });
    const entries = await within(journal).findByRole('list');
    expect(within(entries).getByText('Спор решён')).toBeInTheDocument();
    expect(within(entries).getByText('Выплата отмечена переведённой')).toBeInTheDocument();
    expect(within(entries).getAllByText('admin@example.com', { exact: false })).toHaveLength(2);
    expect(within(entries).getByRole('link', { name: 'Заказ …00000077' })).toHaveAttribute(
      'href',
      '/admin/disputes/0190f7a4-5555-7000-8000-000000000077',
    );

    await user.selectOptions(within(journal).getByLabelText('Действие'), 'payout.rejected');
    expect(await within(journal).findByText('За выбранное время таких действий нет')).toBeInTheDocument();
    await user.click(within(journal).getByRole('button', { name: 'Сбросить фильтры' }));
    expect(within(await within(journal).findByRole('list')).getByText('Спор решён')).toBeInTheDocument();
  });
});
