import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { addDays } from '@/features/profile/calendar';
import { mockSignedIn } from '@/mocks/auth';
import { MOCK_BLOGGER_ID, MOCK_COMPANY_ID, mockBalance } from '@/mocks/payments';
import { mockVerifiedBlogger } from '@/mocks/profiles';
import { server } from '@/mocks/server';
import { mockReply, mockTask } from '@/mocks/tasks';
import { startSession } from '@/shared/auth';
import { todayInTashkent } from '@/shared/lib/date';
import { preloadPage, renderApp } from '@/test/renderApp';

preloadPage(() => import('./TaskFormPage'));

async function signIn(email: string) {
  mockSignedIn(email);
  await startSession();
}

async function fillCompany(user: ReturnType<typeof userEvent.setup>) {
  await user.type(await screen.findByLabelText('Название'), 'Kofe Lab');
  await user.type(screen.getByLabelText('Сфера'), 'Кофейни');
  await user.type(screen.getByLabelText('Телефон для связи'), '+998 90 123 45 67');
  await user.click(screen.getByRole('button', { name: 'Создать профиль' }));
  await screen.findByText('Профиль создан.');
}

describe('задания: компания', () => {
  it('размещает задание: сумма в минимальных единицах, деньги не списываются', async () => {
    const user = userEvent.setup();
    let sent: Record<string, unknown> | null = null;
    server.events.on('request:start', async ({ request }) => {
      if (request.method === 'POST' && request.url.endsWith('/api/tasks')) sent = (await request.clone().json()) as Record<string, unknown>;
    });
    await signIn('company@example.com');
    renderApp('/company');
    await fillCompany(user);
    await user.click(screen.getByRole('link', { name: 'Задания' }));
    await user.click(await screen.findByRole('link', { name: 'Новое задание' }));

    await user.click(await screen.findByRole('button', { name: 'Разместить задание' }));
    expect(await screen.findByText('Выберите тематику.')).toBeInTheDocument();
    expect(sent).toBeNull();

    await user.type(screen.getByLabelText('Что рекламируете'), 'Открываем кафе в Ташкенте');
    await user.type(screen.getByLabelText('Задача блогеру'), 'Покажите зал, меню и кофе, адрес в конце поста.');
    await user.selectOptions(screen.getByLabelText('Площадка'), 'instagram');
    await user.selectOptions(screen.getByLabelText('Формат'), 'video');
    await user.selectOptions(screen.getByLabelText('Тематика'), 'food');
    await user.clear(screen.getByLabelText('Сколько нужно блогеров'));
    await user.type(screen.getByLabelText('Сколько нужно блогеров'), '5');
    await user.type(screen.getByLabelText('Бюджет на всех, сум'), '3000000');
    expect(screen.getByLabelText('Бюджет на всех, сум')).toHaveValue('3 000 000');
    const until = addDays(todayInTashkent(), 7);
    await user.type(screen.getByLabelText('Реклама должна выйти до'), until);
    expect(screen.getByText(/сейчас деньги не списываются/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Разместить задание' }));

    // Форма отправлена — вопроса «Уйти без сохранения?» нет, сразу страница задания.
    expect(await screen.findByRole('heading', { level: 1, name: 'Открываем кафе в Ташкенте' })).toBeInTheDocument();
    expect(screen.getByText('Ждём отклики')).toBeInTheDocument();
    expect(sent).toMatchObject({
      platform: 'instagram',
      format: 'video',
      topic: 'food',
      bloggersNeeded: 5,
      budget: { amount: '300000000', currency: 'UZS' },
      publishBy: until,
      keepDays: null,
    });
    server.events.removeAllListeners();
  });

  it('без телефона в профиле — объяснение и ссылка на профиль', async () => {
    const user = userEvent.setup();
    server.use(http.post('/api/tasks', () => HttpResponse.json({ status: 409, title: 'Укажите телефон для связи в своём профиле.', code: 'order.company_phone_required' }, { status: 409, headers: { 'Content-Type': 'application/problem+json' } })));
    await signIn('company@example.com');
    renderApp('/tasks/new');
    await user.type(await screen.findByLabelText('Что рекламируете'), 'Открываем кафе');
    await user.type(screen.getByLabelText('Задача блогеру'), 'Покажите зал, меню и кофе, адрес в конце.');
    await user.selectOptions(screen.getByLabelText('Тематика'), 'food');
    await user.type(screen.getByLabelText('Бюджет на всех, сум'), '1000000');
    await user.type(screen.getByLabelText('Реклама должна выйти до'), addDays(todayInTashkent(), 3));
    await user.click(screen.getByRole('button', { name: 'Разместить задание' }));
    expect(await screen.findByRole('link', { name: 'Заполнить профиль компании' })).toHaveAttribute('href', '/company');
  });

  it('сравнивает отклики и выбирает блогера: заказ появляется сразу, деньги замораживаются', async () => {
    const user = userEvent.setup();
    mockBalance(MOCK_COMPANY_ID, 1_000_000);
    const task = mockTask({ bloggersNeeded: 1 });
    mockReply(task.id, { handle: 'dear_one', sums: 900_000, views: 30_000 });
    mockReply(task.id, { handle: 'cheap_one', sums: 400_000, views: 5_000, message: 'Живу рядом с кафе.' });
    await signIn('company@example.com');
    renderApp('/tasks');

    const row = await screen.findByRole('link', { name: /Открываем кафе/ });
    expect(within(row).getByText('Ждут решения: 2')).toBeInTheDocument();
    await user.click(row);

    const replies = await screen.findByRole('region', { name: 'Отклики' });
    await user.selectOptions(await within(replies).findByLabelText('Порядок'), 'price');
    expect(within(replies).getAllByRole('link', { name: /^@/ }).map((link) => link.textContent)).toEqual(['@cheap_one', '@dear_one']);
    const cheap = within(replies).getByLabelText('Отклик @cheap_one');
    expect(within(cheap).getByText('Живу рядом с кафе.')).toBeInTheDocument();
    expect(within(cheap).getByText('со слов блогера')).toBeInTheDocument();

    await user.click(within(cheap).getByRole('button', { name: 'Выбрать' }));
    const dialog = await screen.findByRole('dialog', { name: 'Выбрать @cheap_one?' });
    expect(within(dialog).getByText(/заморозятся на балансе/)).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: /^Выбрать за 400\s000\sсум$/ }));

    expect(await screen.findByRole('heading', { name: 'Блогер взял заказ' })).toBeInTheDocument();
    await user.click(screen.getByRole('link', { name: 'Открыть задание' }));
    expect(await screen.findByText('Блогеры выбраны')).toBeInTheDocument();
    expect(await screen.findByText('Отклонённые: 1')).toBeInTheDocument();
  });

  it('не хватает денег: предупреждение до выбора, заказ ждёт оплаты', async () => {
    const user = userEvent.setup();
    const task = mockTask();
    mockReply(task.id, { handle: 'one', sums: 700_000 });
    await signIn('company@example.com');
    renderApp(`/tasks/${task.id}`);
    await user.click(await screen.findByRole('button', { name: 'Выбрать' }));
    const dialog = await screen.findByRole('dialog', { name: 'Выбрать @one?' });
    expect(await within(dialog).findByText(/не хватает/)).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: /^Выбрать за/ }));
    expect(await screen.findByRole('heading', { name: 'Блогер принял заявку — оплатите' })).toBeInTheDocument();
  });

  it('отклоняет отклик и закрывает задание', async () => {
    const user = userEvent.setup();
    const task = mockTask();
    mockReply(task.id, { handle: 'one', sums: 700_000 });
    mockReply(task.id, { handle: 'two', sums: 600_000 });
    await signIn('company@example.com');
    renderApp(`/tasks/${task.id}`);
    await user.click(within(await screen.findByLabelText('Отклик @one')).getByRole('button', { name: 'Отклонить' }));
    expect(await screen.findByText('Отклонённые: 1')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Закрыть задание' }));
    const dialog = await screen.findByRole('dialog', { name: 'Закрыть задание?' });
    expect(within(dialog).getByText(/получат отказ/)).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Закрыть задание' }));
    expect(await screen.findByText('Закрыто')).toBeInTheDocument();
    expect(await screen.findByText('Отклонённые: 2')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Выбрать' })).not.toBeInTheDocument();
  });
});

describe('задания: блогер', () => {
  it('фильтрует ленту и откликается своей ценой и свободным днём', async () => {
    const user = userEvent.setup();
    mockVerifiedBlogger(MOCK_BLOGGER_ID);
    mockTask();
    mockTask({ title: 'Новая коллекция пальто', platform: 'instagram', format: 'video', topic: 'fashion' });
    await signIn('blogger@example.com');
    renderApp('/tasks');

    expect(await screen.findByText('Новая коллекция пальто')).toBeInTheDocument();
    expect(screen.getByText('Сегодня можно отправить ещё 10 новых откликов.')).toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText('Тематика'), 'food');
    await waitFor(() => expect(screen.queryByText('Новая коллекция пальто')).not.toBeInTheDocument());
    await user.click(screen.getByRole('link', { name: /Открываем кафе/ }));

    await user.click(await screen.findByRole('button', { name: 'Отправить отклик' }));
    expect(screen.getByText('Укажите цену в сумах.')).toBeInTheDocument();
    await user.type(screen.getByLabelText('Ваша цена, сум'), '5000000');
    await user.click(screen.getByRole('button', { name: 'Отправить отклик' }));
    expect(screen.getByText(/больше всего бюджета/)).toBeInTheDocument();
    await user.clear(screen.getByLabelText('Ваша цена, сум'));
    await user.type(screen.getByLabelText('Ваша цена, сум'), '600000');
    await user.selectOptions(screen.getByLabelText('День выхода'), addDays(todayInTashkent(), 3));
    await user.type(screen.getByLabelText('Сообщение компании'), 'Пишу о кофейнях.');
    await user.click(screen.getByRole('button', { name: 'Отправить отклик' }));

    expect(await screen.findByText('Ждём решения компании')).toBeInTheDocument();
    expect(screen.getByText('Пишу о кофейнях.')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Изменить' }));
    await user.clear(await screen.findByLabelText('Ваша цена, сум'));
    await user.type(screen.getByLabelText('Ваша цена, сум'), '550000');
    await user.click(screen.getByRole('button', { name: 'Сохранить' }));
    expect(await screen.findByText(/^550\s000\sсум$/)).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Забрать отклик' }));
    expect(await screen.findByRole('heading', { name: 'Откликнуться' })).toBeInTheDocument();
  });

  it('без подтверждённой площадки — что сделать, вместо формы', async () => {
    const channel = mockVerifiedBlogger(MOCK_BLOGGER_ID).channels[0];
    if (!channel) throw new Error('Нет площадки');
    mockVerifiedBlogger(MOCK_BLOGGER_ID, { ownership: { ...channel.ownership, status: 'pending' } });
    const task = mockTask();
    await signIn('blogger@example.com');
    renderApp(`/tasks/${task.id}`);
    expect(await screen.findByRole('link', { name: 'Подтвердить площадку' })).toHaveAttribute('href', '/blogger/channels');
    expect(screen.queryByLabelText('Ваша цена, сум')).not.toBeInTheDocument();
  });

  it('нет свободных дней до срока — ссылка на календарь', async () => {
    mockVerifiedBlogger(MOCK_BLOGGER_ID, { availability: [] });
    const task = mockTask();
    await signIn('blogger@example.com');
    renderApp(`/tasks/${task.id}`);
    expect(await screen.findByRole('link', { name: 'Отметить свободные даты' })).toHaveAttribute('href', '/blogger/calendar');
    expect(screen.getByRole('button', { name: 'Отправить отклик' })).toBeDisabled();
  });

  it('в «Моих откликах» видно, чем закончилось; закрытое задание не принимает новых', async () => {
    const user = userEvent.setup();
    mockVerifiedBlogger(MOCK_BLOGGER_ID);
    const task = mockTask({ state: 'closed' });
    const other = mockTask({ title: 'Чужое закрытое', state: 'closed' });
    mockReply(task.id, { handle: 'aziz_tech', sums: 600_000, userId: MOCK_BLOGGER_ID }).state = 'declined';
    await signIn('blogger@example.com');
    const { router } = renderApp('/tasks');
    await user.click(await screen.findByRole('button', { name: 'Мои отклики' }));
    expect(await screen.findByText('Выбрали не вас')).toBeInTheDocument();
    await router.navigate(`/tasks/${other.id}`);
    expect(await screen.findByRole('heading', { name: 'Отклики больше не принимаются' })).toBeInTheDocument();
  });
});
