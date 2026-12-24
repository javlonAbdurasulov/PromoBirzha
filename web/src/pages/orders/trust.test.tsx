import { act, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { mockSignedIn } from '@/mocks/auth';
import { mockMessage, mockOrder } from '@/mocks/payments';
import { DEMO_BLOGGER_ID } from '@/mocks/profiles';
import { server } from '@/mocks/server';
import { mockReviews } from '@/mocks/trust';
import { startSession } from '@/shared/auth';
import { fakeHub } from '@/test/fakeHub';
import { preloadPage, renderApp } from '@/test/renderApp';

preloadPage(() => import('./OrderPage'));

async function signIn(email: string, amr: 'pwd' | 'mfa' = 'pwd') {
  mockSignedIn(email, amr);
  await startSession();
}

const published = () =>
  mockOrder({
    status: 'published',
    publicationUrl: 'https://t.me/dilnoza_eats/120',
    autoCompleteAt: new Date(Date.now() + 72 * 3_600_000).toISOString(),
  });

describe('переписка заказа', () => {
  it('компания пишет блогеру, сообщение появляется в ленте', async () => {
    const user = userEvent.setup();
    const order = mockOrder();
    await signIn('company@example.com');
    renderApp(`/orders/${order.id}`);

    expect(await screen.findByText(/Здесь можно уточнить задачу/)).toBeInTheDocument();
    await user.type(screen.getByLabelText('Сообщение'), 'Логотип пришлём завтра утром.');
    await user.keyboard('{Enter}');
    const list = await screen.findByRole('list', { name: 'Сообщения' });
    expect(await within(list).findByText('Логотип пришлём завтра утром.')).toBeInTheDocument();
    expect(within(list).getByText('Вы')).toBeInTheDocument();
    expect(screen.getByLabelText('Сообщение')).toHaveValue('');
  });

  it('у блогера счётчик непрочитанных, который гаснет, когда он открыл заказ', async () => {
    const user = userEvent.setup();
    const order = mockOrder();
    mockMessage(order.id, 'company', 'Логотип пришлём завтра утром.');
    await signIn('blogger@example.com');
    renderApp('/orders');

    const row = await screen.findByRole('link', { name: /Kofe Lab/ });
    expect(within(row).getByText(/новое сообщение/)).toBeInTheDocument();
    expect(await screen.findByRole('link', { name: /^Заказы, ждут вашего действия:\s*1, непрочитанных сообщений:\s*1$/ })).toBeInTheDocument();

    await user.click(row);
    expect(await screen.findByText('Логотип пришлём завтра утром.')).toBeInTheDocument();
    expect(within(screen.getByRole('list', { name: 'Сообщения' })).getByText('Kofe Lab')).toBeInTheDocument();
    expect(await screen.findByRole('link', { name: /^Заказы, ждут вашего действия:\s*1$/ })).toBeInTheDocument();
  });

  it('новое сообщение приходит само, без перезагрузки', async () => {
    const order = mockOrder();
    await signIn('blogger@example.com');
    renderApp(`/orders/${order.id}`);
    expect(await screen.findByText(/задать вопрос заказчику/)).toBeInTheDocument();
    expect(fakeHub().watched.has(order.id)).toBe(true);

    const message = mockMessage(order.id, 'company', 'Можно сдвинуть пост на час позже?');
    act(() => fakeHub().emit('messageAdded', message));

    expect(await screen.findByText('Можно сдвинуть пост на час позже?')).toBeInTheDocument();
  });

  it('неотправленное сообщение остаётся в ленте и уходит по кнопке «Повторить»', async () => {
    const user = userEvent.setup();
    const order = mockOrder();
    await signIn('company@example.com');
    server.use(http.post('/api/orders/:orderId/messages', () => HttpResponse.error(), { once: true }));
    renderApp(`/orders/${order.id}`);

    await user.type(await screen.findByLabelText('Сообщение'), 'Пришлите черновик поста');
    await user.click(screen.getByRole('button', { name: 'Отправить' }));
    expect(await screen.findByText(/Не отправлено/)).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByText('Пришлите черновик поста')).toBeInTheDocument();
    expect(screen.queryByText(/Не отправлено/)).not.toBeInTheDocument();
    expect(screen.getAllByText('Пришлите черновик поста')).toHaveLength(1);
  });

  it('пустое сообщение не отправляется', async () => {
    const user = userEvent.setup();
    const order = mockOrder();
    await signIn('company@example.com');
    renderApp(`/orders/${order.id}`);

    await user.click(await screen.findByRole('button', { name: 'Отправить' }));
    expect(screen.getByRole('alert')).toHaveTextContent('Напишите сообщение или приложите файл.');
  });
});

describe('спор', () => {
  it('компания открывает спор: оплата заморожена до решения модератора', async () => {
    const user = userEvent.setup();
    const order = published();
    await signIn('company@example.com');
    renderApp(`/orders/${order.id}`);

    await user.click(await screen.findByRole('button', { name: 'Не согласна с постом' }));
    const dialog = await screen.findByRole('dialog', { name: 'Открыть спор по посту?' });
    await user.type(within(dialog).getByLabelText('Что не так с постом'), 'плохо');
    await user.click(within(dialog).getByRole('button', { name: 'Открыть спор' }));
    expect(within(dialog).getByText(/от 10 символов/)).toBeInTheDocument();

    await user.type(within(dialog).getByLabelText('Что не так с постом'), ': пост удалили через час после выхода.');
    await user.click(within(dialog).getByRole('button', { name: 'Открыть спор' }));
    expect(await screen.findByRole('heading', { name: 'Спор у модератора' })).toBeInTheDocument();
    expect(screen.getByText('плохо: пост удалили через час после выхода.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Подтвердить пост' })).not.toBeInTheDocument();
  });

  it('блогер видит причину спора', async () => {
    const order = mockOrder({ status: 'disputed', disputeReason: 'Пост удалили через час после выхода.' });
    await signIn('blogger@example.com');
    renderApp(`/orders/${order.id}`);

    expect(await screen.findByRole('heading', { name: 'Заказчик не согласен с постом' })).toBeInTheDocument();
    expect(screen.getByText('Пост удалили через час после выхода.')).toBeInTheDocument();
  });

  it('модератор разбирает спор и возвращает деньги компании', async () => {
    const user = userEvent.setup();
    const order = mockOrder({
      status: 'disputed',
      publicationUrl: 'https://t.me/dilnoza_eats/120',
      disputeReason: 'Пост удалили через час после выхода.',
    });
    mockMessage(order.id, 'blogger', 'Пост на месте, вот скриншот.');
    await signIn('admin@example.com', 'mfa');
    renderApp('/admin');

    const disputes = await screen.findByRole('region', { name: 'Споры по заказам' });
    expect(await within(disputes).findByText('Пост удалили через час после выхода.')).toBeInTheDocument();
    await user.click(within(disputes).getByRole('link', { name: 'Разобрать' }));

    expect(await screen.findByText('Пост на месте, вот скриншот.')).toBeInTheDocument();
    await user.type(screen.getByLabelText('Сообщение'), 'Пришлите, пожалуйста, ссылку ещё раз.');
    await user.click(screen.getByRole('button', { name: 'Отправить' }));
    expect(await screen.findByText('Пришлите, пожалуйста, ссылку ещё раз.')).toBeInTheDocument();
    expect(screen.getByText('Модератор (вы)')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Вынести решение' }));
    expect(screen.getByText('Выберите, кому уходят деньги.')).toBeInTheDocument();
    await user.click(screen.getByRole('radio', { name: /Вернуть деньги компании/ }));
    await user.type(screen.getByLabelText('Комментарий для обеих сторон'), 'Пост удалён раньше срока, деньги возвращены.');
    await user.click(screen.getByRole('button', { name: 'Вынести решение' }));

    const confirm = await screen.findByRole('dialog', { name: 'Решение окончательное' });
    expect(within(confirm).getByText(/Компании вернутся 1\s200\s000\sсум/)).toBeInTheDocument();
    await user.click(within(confirm).getByRole('button', { name: 'Подтвердить решение' }));

    expect(await screen.findByText('Спор решён, стороны получили решение.')).toBeInTheDocument();
    expect(await screen.findByText('Споров нет')).toBeInTheDocument();
  });

  it('модератор без второго фактора не видит спор', async () => {
    const order = mockOrder({ status: 'disputed', disputeReason: 'Пост не по задаче.' });
    await signIn('admin@example.com', 'pwd');
    renderApp(`/admin/disputes/${order.id}`);
    expect(await screen.findByText('Нужен вход с кодом из приложения')).toBeInTheDocument();
  });

  it('стороны видят решение модератора', async () => {
    const order = mockOrder({
      status: 'refunded',
      disputeReason: 'Пост удалили через час после выхода.',
      resolution: 'Пост удалён раньше срока, деньги возвращены.',
      closedAt: new Date().toISOString(),
    });
    await signIn('blogger@example.com');
    renderApp(`/orders/${order.id}`);

    expect(await screen.findByRole('heading', { name: 'Деньги возвращены по спору' })).toBeInTheDocument();
    expect(screen.getByText('Решение модератора: деньги заказчику')).toBeInTheDocument();
    expect(screen.getByText('Пост удалён раньше срока, деньги возвращены.')).toBeInTheDocument();
  });
});

describe('отзывы и рейтинг', () => {
  it('компания оценивает блогера после выполненного заказа, рейтинг появляется в профиле', async () => {
    const user = userEvent.setup();
    const order = mockOrder({ status: 'published', bloggerProfileId: DEMO_BLOGGER_ID });
    await signIn('company@example.com');
    renderApp(`/orders/${order.id}`);

    await user.click(await screen.findByRole('button', { name: 'Подтвердить пост' }));
    expect(await screen.findByRole('heading', { name: 'Оцените работу блогера' })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Оставить отзыв' }));
    expect(screen.getByText('Поставьте оценку от 1 до 5.')).toBeInTheDocument();

    await user.click(screen.getByRole('radio', { name: '4 — хорошо' }));
    await user.type(screen.getByLabelText('Отзыв, если хотите'), 'Пост вышел вовремя, охват как обещали.');
    await user.click(screen.getByRole('button', { name: 'Оставить отзыв' }));
    expect(await screen.findByText('Вы оставили отзыв, он виден в профиле блогера.')).toBeInTheDocument();

    await user.click(screen.getByRole('link', { name: '@dilnoza_eats' }));
    expect(await screen.findByText(/из 5 — 1 отзыв, 1 выполненная сделка/)).toBeInTheDocument();
    await user.click(screen.getByRole('tab', { name: /^Отзывы/ }));
    const reviews = screen.getByRole('region', { name: /Отзывы компаний/ });
    expect(within(reviews).getByText('Пост вышел вовремя, охват как обещали.')).toBeInTheDocument();
    expect(within(reviews).getByRole('img', { name: 'Оценка 4 из 5' })).toBeInTheDocument();
    // Итог над списком — как в шапке профиля, чтобы не листать вверх.
    expect(within(reviews).getByRole('img', { name: 'Средняя оценка 4,0 из 5' })).toBeInTheDocument();
    expect(within(reviews).getByText('1 отзыв, 1 выполненная сделка')).toBeInTheDocument();
  });

  it('у нового блогера — «новый на платформе», а не ноль звёзд', async () => {
    await startSession();
    renderApp(`/bloggers/${DEMO_BLOGGER_ID}?tab=reviews`);
    expect(await screen.findByText('Новый на платформе, сделок пока нет')).toBeInTheDocument();
    expect(screen.getByText(/Отзывов пока нет/)).toBeInTheDocument();
  });

  it('все отзывы листаются по страницам', async () => {
    const user = userEvent.setup();
    mockReviews(DEMO_BLOGGER_ID, [5, 5, 4, 5, 3, 5, 4, 5, 5, 5, 4, 5]);
    await startSession();
    renderApp(`/bloggers/${DEMO_BLOGGER_ID}?tab=reviews`);

    const reviews = await screen.findByRole('region', { name: /Отзывы компаний/ });
    expect(within(reviews).getAllByRole('listitem')).toHaveLength(3);
    await user.click(within(reviews).getByRole('button', { name: 'Все отзывы (12)' }));
    expect(await within(reviews).findByText('Компания 10')).toBeInTheDocument();
    expect(within(reviews).getAllByRole('listitem')).toHaveLength(10);
    await user.click(within(reviews).getByRole('button', { name: 'Следующие' }));
    expect(await within(reviews).findByText('Компания 1')).toBeInTheDocument();
    expect(within(reviews).getAllByRole('listitem')).toHaveLength(2);
  });

  it('блогер оценивает заказчика', async () => {
    const user = userEvent.setup();
    const order = mockOrder({ status: 'completed', closedAt: new Date().toISOString() });
    await signIn('blogger@example.com');
    renderApp(`/orders/${order.id}`);

    expect(await screen.findByRole('heading', { name: 'Оцените заказчика' })).toBeInTheDocument();
    await user.click(screen.getByRole('radio', { name: '5 — отлично' }));
    await user.click(screen.getByRole('button', { name: 'Оставить отзыв' }));
    expect(await screen.findByText('Вы оставили отзыв, он виден на странице компании.')).toBeInTheDocument();
  });
});
