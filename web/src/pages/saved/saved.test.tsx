import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { mockSignedIn } from '@/mocks/auth';
import { MOCK_COMPANY_ID, mockOrder } from '@/mocks/payments';
import { allProfiles, DEMO_BLOGGER_ID } from '@/mocks/profiles';
import { mockSaved } from '@/mocks/saved';
import { server } from '@/mocks/server';
import { startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

async function signIn(email = 'company@example.com') {
  mockSignedIn(email);
  await startSession();
}

const completed = (patch = {}) =>
  mockOrder({
    status: 'completed',
    closedAt: new Date().toISOString(),
    bloggerProfileId: DEMO_BLOGGER_ID,
    topic: 'Кофейня, новое меню',
    brief: 'Расскажите о сезонном меню, ссылка в конце.',
    price: { amount: '90000000', currency: 'UZS' },
    ...patch,
  });

describe('мои блогеры', () => {
  it('сердце в каталоге добавляет в избранное, в списке — цена с площадкой и форматом; там же убирается', async () => {
    const user = userEvent.setup();
    await signIn();
    renderApp('/catalog');
    const heart = await screen.findByRole('button', { name: 'В избранное: @dilnoza_eats' });
    expect(heart).toHaveAttribute('aria-pressed', 'false');
    await user.click(heart);
    await waitFor(() => expect(heart).toHaveAttribute('aria-pressed', 'true'));

    await user.click(screen.getByRole('link', { name: 'Мои блогеры' }));
    const list = await screen.findByRole('list', { name: 'Избранные' });
    expect(within(list).getByRole('heading', { name: /@dilnoza_eats/ })).toBeInTheDocument();
    expect(within(list).getByText(/^Telegram: Пост в канале/)).toBeInTheDocument();

    await user.click(within(list).getByRole('button', { name: 'В избранное: @dilnoza_eats' }));
    expect(await screen.findByText('В избранном пока никого')).toBeInTheDocument();
  });

  it('сервер отказал — сердце возвращается, причина в сообщении', async () => {
    const user = userEvent.setup();
    server.use(
      http.put('/api/my-bloggers/saved/:id', () =>
        HttpResponse.json({ status: 409, title: 'В избранном может быть не больше 200 блогеров.', detail: 'В избранном может быть не больше 200 блогеров.', code: 'saved.too_many' }, { status: 409, headers: { 'Content-Type': 'application/problem+json' } }),
      ),
    );
    await signIn();
    renderApp(`/bloggers/${DEMO_BLOGGER_ID}`);
    await user.click(await screen.findByRole('button', { name: 'В избранное' }));
    expect(await screen.findByText(/не больше 200 блогеров/)).toBeInTheDocument();
    expect(await screen.findByRole('button', { name: 'В избранное' })).toHaveAttribute('aria-pressed', 'false');
  });

  it('гостю сердце не показываем', async () => {
    await startSession();
    renderApp(`/bloggers/${DEMO_BLOGGER_ID}`);
    expect(await screen.findByRole('heading', { level: 1, name: '@dilnoza_eats' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'В избранное' })).not.toBeInTheDocument();
  });

  it('повторяет заказ: тема и задача вписаны, новая цена видна, остаётся выбрать день', async () => {
    const user = userEvent.setup();
    completed();
    await signIn();
    const { router } = renderApp('/my-bloggers');
    // Избранных нет, а работа была — открыта вкладка «Уже работали».
    const list = await screen.findByRole('list', { name: 'Уже работали' });
    expect(within(list).getByText(/^1 сделка с вами, последняя — /)).toBeInTheDocument();
    await user.click(within(list).getByRole('link', { name: 'Повторить заказ: @dilnoza_eats' }));

    const dialog = await screen.findByRole('dialog', { name: 'Заявка на размещение' });
    expect(within(dialog).getByLabelText('Что рекламируете')).toHaveValue('Кофейня, новое меню');
    expect(within(dialog).getByLabelText('Задача блогеру')).toHaveValue('Расскажите о сезонном меню, ссылка в конце.');
    expect(within(dialog).getByText(/Тогда цена была 900\s000\sсум, сейчас — 1\s200\s000\sсум/)).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Отправить заявку' }));
    expect(within(dialog).getByText('Выберите день выхода.')).toBeInTheDocument();
    const day = within(dialog).getAllByRole('option')[1];
    if (!day) throw new Error('Нет свободных дней');
    await user.selectOptions(within(dialog).getByLabelText('День выхода'), day);
    await user.click(within(dialog).getByRole('button', { name: 'Отправить заявку' }));
    await waitFor(() => expect(router.state.location.pathname).toMatch(/^\/orders\//));
  });

  it('блогер сменил @имя — площадку находим по её id', async () => {
    const channel = allProfiles().find((profile) => profile.id === DEMO_BLOGGER_ID)?.channels.find((item) => item.platform === 'telegram');
    if (!channel) throw new Error('Нет площадки');
    const order = completed({ handle: 'old_name', channelId: channel.id });
    await signIn();
    renderApp(`/bloggers/${DEMO_BLOGGER_ID}?tab=prices&repeat=${order.id}`);
    expect(await screen.findByRole('dialog', { name: 'Заявка на размещение' })).toBeInTheDocument();
  });

  it('заявка закрылась до оплаты — не пишем, что деньги вернулись, и предлагаем повторить', async () => {
    const order = completed({ status: 'expired', paymentDue: true });
    await signIn();
    renderApp(`/orders/${order.id}`);
    expect(await screen.findByRole('link', { name: 'Повторить заказ' })).toBeInTheDocument();
    expect(screen.getByText('Деньги не списывались.')).toBeInTheDocument();
    expect(screen.queryByText(/вернулись на ваш баланс/)).not.toBeInTheDocument();
  });

  it('закрыли окно повтора — профиль остаётся, окно само не возвращается', async () => {
    const user = userEvent.setup();
    const order = completed();
    await signIn();
    const { router } = renderApp(`/orders/${order.id}`);
    await user.click(await screen.findByRole('link', { name: 'Повторить заказ' }));
    const dialog = await screen.findByRole('dialog', { name: 'Заявка на размещение' });
    await user.click(within(dialog).getByRole('button', { name: 'Отмена' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(router.state.location.search).toBe('?tab=prices');
  });

  it('формат больше не продаётся — объясняем и подставляем задачу к другому', async () => {
    const user = userEvent.setup();
    const order = completed({ platform: 'instagram', format: 'post', handle: 'dilnoza.eats' });
    await signIn();
    renderApp(`/bloggers/${DEMO_BLOGGER_ID}?tab=prices&repeat=${order.id}`);
    expect(await screen.findByText(/сейчас не продаёт/)).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: /^Заказать: Пост в канале/ }));
    expect(within(await screen.findByRole('dialog')).getByLabelText('Что рекламируете')).toHaveValue('Кофейня, новое меню');
  });

  it('избранное у каждого своё', async () => {
    mockSaved(MOCK_COMPANY_ID, DEMO_BLOGGER_ID);
    await signIn('blogger@example.com');
    renderApp('/my-bloggers');
    expect(await screen.findByText('В избранном пока никого')).toBeInTheDocument();
  });
});
